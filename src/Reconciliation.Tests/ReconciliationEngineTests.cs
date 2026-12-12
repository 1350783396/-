using Reconciliation.Api.Models;
using Reconciliation.Api.Services;
using Xunit;

namespace Reconciliation.Tests;

public class ReconciliationEngineTests
{
    [Fact]
    public void Reconcile_DistinguishesRefundOnlyUnshipped_Vs_ReturnRefundShipped()
    {
        var engine = new ReconciliationEngine();

        var orders = new List<OrderRow>
        {
            new()
            {
                OrderId = "O1", SkuId = "SKU-A", SkuName = "商品A", Platform = "抖店", Quantity = 1,
                ActualPaidAmount = 100m, OrderStatus = "已关闭", AfterSaleStatus = "仅退款成功",
                TrackingNumber = "", ShipTime = null, ShippingFee = 4m,
                OrderTime = new DateTime(2026, 11, 10)
            },
            new()
            {
                OrderId = "O2", SkuId = "SKU-A", SkuName = "商品A", Platform = "拼多多", Quantity = 1,
                ActualPaidAmount = 100m, OrderStatus = "交易关闭", AfterSaleStatus = "退货退款成功",
                TrackingNumber = "SF123456", ShipTime = new DateTime(2026, 11, 11), ShippingFee = 4m,
                OrderTime = new DateTime(2026, 11, 10)
            }
        };

        var funds = new List<FundRow>
        {
            new() { OrderId = "O1", IncomeAmount = 100m, ExpenseAmount = 100m, SettlementTime = new DateTime(2026, 11, 10) },
            new() { OrderId = "O2", IncomeAmount = 100m, ExpenseAmount = 100m, SettlementTime = new DateTime(2026, 11, 15) }
        };

        var costs = new List<SkuCostRow>
        {
            new() { SkuId = "SKU-A", SkuName = "商品A", UnitCost = 30m, DefaultShippingFee = 4m }
        };

        var report = engine.Reconcile(orders, funds, Array.Empty<AdSpendRow>(), costs);

        var o1 = report.OrderDetails.Single(d => d.OrderId == "O1");
        var o2 = report.OrderDetails.Single(d => d.OrderId == "O2");

        Assert.Equal(OrderReconcileType.RefundOnlyUnshipped, o1.ReconcileType);
        Assert.Equal(0m, o1.ShippingDeducted);
        Assert.Equal(0m, o1.OrderNetProfit);

        Assert.Equal(OrderReconcileType.ReturnRefundShipped, o2.ReconcileType);
        Assert.Equal(4m, o2.ShippingDeducted);
        Assert.Equal(-4m, o2.OrderNetProfit);
    }

    [Fact]
    public void Reconcile_DetectsCrossPeriodRefunds_MissingCostSkus_And_LossMakingBestseller()
    {
        var engine = new ReconciliationEngine();

        var orders = new List<OrderRow>();
        var funds = new List<FundRow>();
        for (int i = 1; i <= 25; i++)
        {
            orders.Add(new OrderRow
            {
                OrderId = $"LOSS-{i}", SkuId = "SKU-LOSS", SkuName = "亏本爆款", Platform = "抖店", Quantity = 1,
                ActualPaidAmount = 20m, OrderStatus = "已完成", TrackingNumber = $"YT{i}",
                OrderTime = new DateTime(2026, 11, 5), ShipTime = new DateTime(2026, 11, 5), ShippingFee = 4m
            });
            funds.Add(new FundRow
            {
                OrderId = $"LOSS-{i}", IncomeAmount = 20m, PlatformCommission = 1m,
                SettlementTime = new DateTime(2026, 11, 7)
            });
        }

        // Add missing cost SKU order
        orders.Add(new OrderRow
        {
            OrderId = "MISS-1", SkuId = "SKU-NOCOST", SkuName = "无成本商品", Platform = "拼多多", Quantity = 1,
            ActualPaidAmount = 50m, OrderStatus = "已完成", TrackingNumber = "YT999",
            OrderTime = new DateTime(2026, 11, 6), ShipTime = new DateTime(2026, 11, 6), ShippingFee = 3.5m
        });

        // Add cross-period orphan refund in fund bill
        funds.Add(new FundRow
        {
            OrderId = "OLD-MONTH-999", FlowType = "跨期退款", ExpenseAmount = 88m,
            SettlementTime = new DateTime(2026, 11, 12)
        });

        var ads = new List<AdSpendRow>
        {
            new() { SkuId = "SKU-LOSS", SpendAmount = 500m }
        };

        var costs = new List<SkuCostRow>
        {
            new() { SkuId = "SKU-LOSS", SkuName = "亏本爆款", UnitCost = 15m, DefaultShippingFee = 4m }
        };

        var report = engine.Reconcile(orders, funds, ads, costs);

        Assert.Equal(1, report.Overview.LossMakingBestsellerCount);
        Assert.Equal(1, report.Overview.MissingCostSkuCount);
        Assert.Equal(1, report.Overview.CrossPeriodRefundCount);
        Assert.Contains(report.Alerts, a => a.Category == "亏损爆款红警" && a.TargetId == "SKU-LOSS");
        Assert.Contains(report.Alerts, a => a.Category == "缺失成本SKU" && a.TargetId == "SKU-NOCOST");
        Assert.Contains(report.Alerts, a => a.Category == "跨期退款");
    }

    [Fact]
    public void ExcelExportService_ProducesFourSheets()
    {
        var engine = new ReconciliationEngine();
        var report = engine.Reconcile(
            new[] { new OrderRow { OrderId = "O1", SkuId = "S1", ActualPaidAmount = 50m, OrderStatus = "已完成", TrackingNumber = "T1" } },
            new[] { new FundRow { OrderId = "O1", IncomeAmount = 50m } },
            Array.Empty<AdSpendRow>(),
            new[] { new SkuCostRow { SkuId = "S1", UnitCost = 20m, DefaultShippingFee = 3m } });

        var exporter = new ExcelExportService();
        var bytes = exporter.ExportReportToXlsx(report);

        Assert.NotNull(bytes);
        Assert.True(bytes.Length > 1000);

        using var ms = new MemoryStream(bytes);
        var sheetNames = MiniExcelLibs.MiniExcel.GetSheetNames(ms);
        Assert.Equal(4, sheetNames.Count);
        Assert.Contains("总览看板", sheetNames);
        Assert.Contains("SKU真实利润明细", sheetNames);
        Assert.Contains("订单对账明细", sheetNames);
        Assert.Contains("异常预警清单", sheetNames);
    }
}
