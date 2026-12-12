using Reconciliation.Api.Models;

namespace Reconciliation.Api.Services;

public class ReconciliationEngine
{
    public const decimal DefaultFallbackShippingFee = 3.5m;
    public const int LossMakingBestsellerMinOrders = 20;

    public ReconciliationReport Reconcile(
        IReadOnlyList<OrderRow> orders,
        IReadOnlyList<FundRow> funds,
        IReadOnlyList<AdSpendRow> adSpends,
        IReadOnlyList<SkuCostRow> skuCosts)
    {
        var report = new ReconciliationReport();

        var costBySku = skuCosts
            .GroupBy(c => c.SkuId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var fundsByOrder = funds
            .GroupBy(f => f.OrderId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var adBySku = adSpends
            .GroupBy(a => a.SkuId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.SpendAmount), StringComparer.OrdinalIgnoreCase);

        // Determine primary order period (year-month with most orders) for cross-period refund detection
        var primaryMonth = orders
            .Where(o => o.OrderTime.HasValue)
            .GroupBy(o => new { o.OrderTime!.Value.Year, o.OrderTime!.Value.Month })
            .OrderByDescending(g => g.Count())
            .Select(g => (DateTime?)new DateTime(g.Key.Year, g.Key.Month, 1))
            .FirstOrDefault();

        var orderIdsInSheet = new HashSet<string>(orders.Select(o => o.OrderId), StringComparer.OrdinalIgnoreCase);

        // Count completed/shipped units per SKU for ad spend allocation
        var completedOrdersBySku = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var totalOrdersBySku = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var o in orders)
        {
            totalOrdersBySku[o.SkuId] = totalOrdersBySku.GetValueOrDefault(o.SkuId) + 1;
            var type = ClassifyOrder(o);
            if (type == OrderReconcileType.NormalCompleted)
            {
                completedOrdersBySku[o.SkuId] = completedOrdersBySku.GetValueOrDefault(o.SkuId) + 1;
            }
        }

        var missingCostSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orderDetails = new List<OrderReconcileDetail>(orders.Count);

        foreach (var o in orders)
        {
            var type = ClassifyOrder(o);
            fundsByOrder.TryGetValue(o.OrderId, out var orderFunds);

            decimal fundIncome = orderFunds?.Sum(f => f.IncomeAmount) ?? 0m;
            decimal fundExpense = orderFunds?.Sum(f => f.ExpenseAmount) ?? 0m;
            decimal commission = orderFunds?.Sum(f => f.PlatformCommission) ?? 0m;
            DateTime? settlementTime = orderFunds?.Where(f => f.SettlementTime.HasValue).Max(f => f.SettlementTime);

            // If fund bill isn't matched for a normal order, estimate from paid amount
            decimal fundNet = orderFunds != null && orderFunds.Count > 0
                ? fundIncome - fundExpense
                : (type == OrderReconcileType.NormalCompleted ? o.ActualPaidAmount : 0m);

            decimal refundAmt = type is OrderReconcileType.RefundOnlyUnshipped or OrderReconcileType.ReturnRefundShipped
                ? (fundExpense > 0 ? fundExpense : o.ActualPaidAmount)
                : 0m;

            var hasCost = costBySku.TryGetValue(o.SkuId, out var skuCost) && skuCost.UnitCost > 0;
            if (!hasCost && !string.IsNullOrWhiteSpace(o.SkuId))
            {
                missingCostSkus.Add(o.SkuId);
            }

            decimal unitShipping = o.ShippingFee > 0
                ? o.ShippingFee
                : (skuCost?.DefaultShippingFee > 0 ? skuCost.DefaultShippingFee : DefaultFallbackShippingFee);

            // Core business rule:
            // 1. 仅退款（未发货） -> 0 发出运费，0 商品成本
            // 2. 退货退款（已发货） -> 照扣发出运费！商品成本按退回计为 0（或仅损毁运费）
            // 3. 正常成交 -> 扣发出运费 + 商品拿货成本
            decimal shippingDeducted = type switch
            {
                OrderReconcileType.RefundOnlyUnshipped => 0m,
                OrderReconcileType.ReturnRefundShipped => unitShipping,
                OrderReconcileType.NormalCompleted => unitShipping,
                _ => 0m
            };

            decimal productCostDeducted = type == OrderReconcileType.NormalCompleted && hasCost
                ? skuCost!.UnitCost * o.Quantity
                : 0m;

            // Allocate SKU ad spend across completed orders (or all orders if none completed)
            decimal totalSkuAd = adBySku.GetValueOrDefault(o.SkuId);
            decimal allocatedAd = 0m;
            if (totalSkuAd > 0)
            {
                int denom = completedOrdersBySku.GetValueOrDefault(o.SkuId);
                if (denom > 0 && type == OrderReconcileType.NormalCompleted)
                {
                    allocatedAd = Math.Round(totalSkuAd / denom, 4);
                }
                else if (denom == 0)
                {
                    int allDenom = Math.Max(1, totalOrdersBySku.GetValueOrDefault(o.SkuId));
                    allocatedAd = Math.Round(totalSkuAd / allDenom, 4);
                }
            }

            bool isCrossPeriod = false;
            if (o.OrderTime.HasValue && settlementTime.HasValue)
            {
                if ((settlementTime.Value.Year != o.OrderTime.Value.Year || settlementTime.Value.Month != o.OrderTime.Value.Month)
                    && refundAmt > 0)
                {
                    isCrossPeriod = true;
                }
            }

            decimal orderProfit = fundNet - commission - shippingDeducted - productCostDeducted - allocatedAd;

            var label = type switch
            {
                OrderReconcileType.NormalCompleted => "正常成交",
                OrderReconcileType.RefundOnlyUnshipped => "仅退款(未发货·免运费)",
                OrderReconcileType.ReturnRefundShipped => "退货退款(已发货·照扣运费)",
                _ => "其他状态"
            };

            var remarks = new List<string>();
            if (isCrossPeriod) remarks.Add("跨期退款");
            if (!hasCost) remarks.Add("缺失SKU成本");
            if (orderFunds == null || orderFunds.Count == 0) remarks.Add("资金流水未匹配");

            orderDetails.Add(new OrderReconcileDetail
            {
                OrderId = o.OrderId,
                Platform = string.IsNullOrWhiteSpace(o.Platform) ? "未知" : o.Platform,
                SkuId = o.SkuId,
                SkuName = string.IsNullOrWhiteSpace(o.SkuName) ? (skuCost?.SkuName ?? o.SkuId) : o.SkuName,
                Quantity = o.Quantity,
                ReconcileType = type,
                ReconcileLabel = label,
                OrderTime = o.OrderTime,
                SettlementTime = settlementTime,
                PaidAmount = o.ActualPaidAmount,
                FundNetAmount = fundNet,
                RefundAmount = refundAmt,
                PlatformCommission = commission,
                ShippingDeducted = shippingDeducted,
                ProductCostDeducted = productCostDeducted,
                AllocatedAdSpend = allocatedAd,
                OrderNetProfit = Math.Round(orderProfit, 2),
                IsCrossPeriodRefund = isCrossPeriod,
                IsMissingCost = !hasCost,
                Remarks = string.Join("; ", remarks)
            });
        }

        // Detect cross-period refund records in funds whose OrderId does not exist in current order sheet
        var orphanRefundFunds = funds
            .Where(f => !orderIdsInSheet.Contains(f.OrderId) &&
                        (f.ExpenseAmount > 0 || f.FlowType.Contains("退", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        foreach (var orphan in orphanRefundFunds)
        {
            orderDetails.Add(new OrderReconcileDetail
            {
                OrderId = orphan.OrderId,
                Platform = "跨期资金账单",
                SkuId = "UNKNOWN",
                SkuName = "跨期历史订单退款",
                Quantity = 0,
                ReconcileType = OrderReconcileType.CrossPeriodRefundOnly,
                ReconcileLabel = "跨期退款(无当期订单)",
                SettlementTime = orphan.SettlementTime,
                FundNetAmount = orphan.IncomeAmount - orphan.ExpenseAmount,
                RefundAmount = orphan.ExpenseAmount,
                PlatformCommission = orphan.PlatformCommission,
                OrderNetProfit = Math.Round(orphan.IncomeAmount - orphan.ExpenseAmount - orphan.PlatformCommission, 2),
                IsCrossPeriodRefund = true,
                Remarks = "资金账单存在退款但当期订单表无此订单（典型跨期退款）"
            });
        }

        // Aggregate per SKU
        var skuSummaries = orderDetails
            .Where(d => d.SkuId != "UNKNOWN")
            .GroupBy(d => d.SkuId, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var skuId = g.Key;
                var totalOrders = g.Count();
                var totalUnits = g.Sum(x => x.Quantity);
                var completedUnits = g.Where(x => x.ReconcileType == OrderReconcileType.NormalCompleted).Sum(x => x.Quantity);
                var refundOnlyCount = g.Count(x => x.ReconcileType == OrderReconcileType.RefundOnlyUnshipped);
                var returnRefundCount = g.Count(x => x.ReconcileType == OrderReconcileType.ReturnRefundShipped);
                var grossSales = g.Sum(x => x.PaidAmount);
                var refundAmt = g.Sum(x => x.RefundAmount);
                var netSettled = g.Sum(x => x.FundNetAmount);
                var commission = g.Sum(x => x.PlatformCommission);
                var shipping = g.Sum(x => x.ShippingDeducted);
                var productCost = g.Sum(x => x.ProductCostDeducted);
                var adSpend = adBySku.GetValueOrDefault(skuId);
                var netProfit = netSettled - commission - shipping - productCost - adSpend;
                var margin = netSettled > 0 ? Math.Round(netProfit / netSettled * 100m, 2) : (netProfit < 0 ? -100m : 0m);
                var isMissingCost = missingCostSkus.Contains(skuId);
                var isLossBestseller = totalOrders >= LossMakingBestsellerMinOrders && netProfit < 0;

                return new SkuProfitSummary
                {
                    SkuId = skuId,
                    SkuName = g.Select(x => x.SkuName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? skuId,
                    TotalOrders = totalOrders,
                    TotalUnits = totalUnits,
                    CompletedUnits = completedUnits,
                    RefundOnlyUnshippedCount = refundOnlyCount,
                    ReturnRefundShippedCount = returnRefundCount,
                    GrossSales = Math.Round(grossSales, 2),
                    RefundAmount = Math.Round(refundAmt, 2),
                    NetSettledRevenue = Math.Round(netSettled, 2),
                    PlatformCommission = Math.Round(commission, 2),
                    ShippingCost = Math.Round(shipping, 2),
                    AdSpend = Math.Round(adSpend, 2),
                    ProductCost = Math.Round(productCost, 2),
                    NetProfit = Math.Round(netProfit, 2),
                    ProfitMarginPct = margin,
                    IsMissingCost = isMissingCost,
                    IsLossMakingBestseller = isLossBestseller
                };
            })
            .OrderByDescending(s => s.TotalOrders)
            .ToList();

        // Build alerts
        var alerts = new List<AlertItem>();

        foreach (var sku in skuSummaries.Where(s => s.IsLossMakingBestseller).OrderBy(s => s.NetProfit))
        {
            alerts.Add(new AlertItem
            {
                Severity = "CRITICAL",
                Category = "亏损爆款红警",
                TargetId = sku.SkuId,
                Title = $"{sku.SkuName} ({sku.SkuId}) 销量 {sku.TotalOrders} 单但净亏损 ¥{Math.Abs(sku.NetProfit):N2}",
                Detail = $"净回款 ¥{sku.NetSettledRevenue:N2}，推广费 ¥{sku.AdSpend:N2}，运费 ¥{sku.ShippingCost:N2}，货本 ¥{sku.ProductCost:N2}，净利率 {sku.ProfitMarginPct}%。",
                ImpactAmount = sku.NetProfit
            });
        }

        foreach (var skuId in missingCostSkus.OrderBy(x => x))
        {
            var summary = skuSummaries.FirstOrDefault(s => string.Equals(s.SkuId, skuId, StringComparison.OrdinalIgnoreCase));
            alerts.Add(new AlertItem
            {
                Severity = "WARNING",
                Category = "缺失成本SKU",
                TargetId = skuId,
                Title = $"SKU {skuId} 缺少拿货成本配置",
                Detail = $"涉及 {summary?.TotalOrders ?? 0} 笔订单，未扣除商品拿货成本，当前利润虚高，请补充 SKU 成本表。",
                ImpactAmount = summary?.NetSettledRevenue ?? 0m
            });
        }

        var crossPeriodDetails = orderDetails.Where(d => d.IsCrossPeriodRefund).ToList();
        if (crossPeriodDetails.Count > 0)
        {
            var totalCrossImpact = crossPeriodDetails.Sum(d => d.RefundAmount);
            alerts.Add(new AlertItem
            {
                Severity = "WARNING",
                Category = "跨期退款",
                TargetId = $"共 {crossPeriodDetails.Count} 笔",
                Title = $"检测到 {crossPeriodDetails.Count} 笔跨期退款，涉及退款金额 ¥{totalCrossImpact:N2}",
                Detail = "包含下单月份与退款结算月份跨月，或资金账单有退款但当期订单表缺失的订单。",
                ImpactAmount = -totalCrossImpact
            });
        }

        var totalNetSettled = orderDetails.Sum(d => d.FundNetAmount);
        var totalCommission = orderDetails.Sum(d => d.PlatformCommission);
        var totalShipping = orderDetails.Sum(d => d.ShippingDeducted);
        var totalProductCost = orderDetails.Sum(d => d.ProductCostDeducted);
        var totalAd = adSpends.Sum(a => a.SpendAmount);
        var totalNetProfit = totalNetSettled - totalCommission - totalShipping - totalProductCost - totalAd;

        report.Overview = new ReconciliationOverview
        {
            PeriodLabel = primaryMonth?.ToString("yyyy-MM") ?? DateTime.Now.ToString("yyyy-MM"),
            TotalOrderRows = orders.Count,
            TotalFundRows = funds.Count,
            TotalAdRows = adSpends.Count,
            TotalSkuCount = skuSummaries.Count,
            CompletedOrderCount = orderDetails.Count(d => d.ReconcileType == OrderReconcileType.NormalCompleted),
            RefundOnlyUnshippedCount = orderDetails.Count(d => d.ReconcileType == OrderReconcileType.RefundOnlyUnshipped),
            ReturnRefundShippedCount = orderDetails.Count(d => d.ReconcileType == OrderReconcileType.ReturnRefundShipped),
            CrossPeriodRefundCount = crossPeriodDetails.Count,
            MissingCostSkuCount = missingCostSkus.Count,
            LossMakingBestsellerCount = skuSummaries.Count(s => s.IsLossMakingBestseller),
            TotalGrossSales = Math.Round(orders.Sum(o => o.ActualPaidAmount), 2),
            TotalRefundAmount = Math.Round(orderDetails.Sum(d => d.RefundAmount), 2),
            TotalFundNetSettled = Math.Round(totalNetSettled, 2),
            TotalPlatformCommission = Math.Round(totalCommission, 2),
            TotalShippingCost = Math.Round(totalShipping, 2),
            TotalAdSpend = Math.Round(totalAd, 2),
            TotalProductCost = Math.Round(totalProductCost, 2),
            TotalNetProfit = Math.Round(totalNetProfit, 2),
            OverallMarginPct = totalNetSettled > 0 ? Math.Round(totalNetProfit / totalNetSettled * 100m, 2) : 0m
        };

        report.SkuSummaries = skuSummaries;
        report.OrderDetails = orderDetails;
        report.Alerts = alerts;
        return report;
    }

    public static OrderReconcileType ClassifyOrder(OrderRow order)
    {
        var status = $"{order.OrderStatus} {order.AfterSaleStatus}";
        bool hasRefundSignal = status.Contains("退", StringComparison.OrdinalIgnoreCase)
                               || status.Contains("取消", StringComparison.OrdinalIgnoreCase)
                               || status.Contains("关闭", StringComparison.OrdinalIgnoreCase);

        if (!hasRefundSignal)
        {
            return OrderReconcileType.NormalCompleted;
        }

        bool isShipped = !string.IsNullOrWhiteSpace(order.TrackingNumber)
                         || order.ShipTime.HasValue
                         || status.Contains("退货", StringComparison.OrdinalIgnoreCase)
                         || status.Contains("已发货", StringComparison.OrdinalIgnoreCase);

        if (isShipped)
        {
            return OrderReconcileType.ReturnRefundShipped;
        }

        return OrderReconcileType.RefundOnlyUnshipped;
    }
}
