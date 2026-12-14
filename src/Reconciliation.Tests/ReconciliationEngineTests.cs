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

    [Fact]
    public void MappingService_PartialSavedMapping_StillAutoMatchesRemainingFields()
    {
        var tempMap = Path.Combine(Path.GetTempPath(), $"map_test_{Guid.NewGuid():N}.json");
        try
        {
            var svc = new MappingService(tempMap);
            // Save a partial/mismatched mapping like the user had
            svc.SaveMapping(DatasetType.Orders, new Dictionary<string, string> { ["SkuId"] = "不存在的列" });

            var headers = new[] { "\uFEFF主订单编号", "商家编码", "买家实付", "订单状态" };
            var merged = svc.SuggestMapping(DatasetType.Orders, headers, useSavedProfile: true);

            Assert.Equal("主订单编号", merged["OrderId"]);
            Assert.Equal("商家编码", merged["SkuId"]);
            Assert.Equal("买家实付", merged["ActualPaidAmount"]);
            Assert.Equal("订单状态", merged["OrderStatus"]);
        }
        finally
        {
            if (File.Exists(tempMap)) File.Delete(tempMap);
        }
    }

    [Fact]
    public void MockData_20kCsv_ReconcilesAllOrdersAndDetectsAllAlertTypes()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? mockDir = null;
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "mock_data");
            if (Directory.Exists(candidate))
            {
                mockDir = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(mockDir);

        var reader = new TabularReaderService();
        var mapping = new MappingService(Path.Combine(Path.GetTempPath(), $"map_20k_{Guid.NewGuid():N}.json"));
        var engine = new ReconciliationEngine();

        List<T> Load<T>(string file, DatasetType type, Func<Stream, string, Dictionary<string, string>, List<T>> parser)
        {
            using var fs = File.OpenRead(Path.Combine(mockDir!, file));
            var headers = reader.ReadHeaders(fs, file);
            fs.Position = 0;
            var map = mapping.SuggestMapping(type, headers, useSavedProfile: false);
            return parser(fs, file, map);
        }

        var orders = Load("orders_20k.csv", DatasetType.Orders, reader.ParseOrders);
        var funds = Load("funds_20k.csv", DatasetType.Funds, reader.ParseFunds);
        var ads = Load("ad_spend.csv", DatasetType.AdSpend, reader.ParseAdSpend);
        var costs = Load("sku_costs.csv", DatasetType.SkuCost, reader.ParseSkuCosts);

        Assert.Equal(20000, orders.Count);
        Assert.True(funds.Count > 20000);
        Assert.Equal(8, ads.Count);
        Assert.Equal(6, costs.Count);

        var report = engine.Reconcile(orders, funds, ads, costs);

        Assert.Equal(20000, report.Overview.TotalOrderRows);
        Assert.Equal(8, report.SkuSummaries.Count);
        Assert.True(report.Overview.CompletedOrderCount > 15000);
        Assert.True(report.Overview.RefundOnlyUnshippedCount > 1000);
        Assert.True(report.Overview.ReturnRefundShippedCount > 1000);
        Assert.True(report.Overview.LossMakingBestsellerCount >= 1);
        Assert.Equal(2, report.Overview.MissingCostSkuCount);
        Assert.True(report.Overview.CrossPeriodRefundCount >= 120);
        Assert.Contains(report.SkuSummaries, s => s.SkuId == "SKU-1002" && s.NetProfit < 0 && s.IsLossMakingBestseller);
    }
}
