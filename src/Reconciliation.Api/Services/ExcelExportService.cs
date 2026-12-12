using MiniExcelLibs;
using Reconciliation.Api.Models;

namespace Reconciliation.Api.Services;

public class ExcelExportService
{
    public byte[] ExportReportToXlsx(ReconciliationReport report)
    {
        var overviewRows = new List<Dictionary<string, object>>
        {
            new() { ["指标项"] = "对账主周期", ["数值"] = report.Overview.PeriodLabel },
            new() { ["指标项"] = "总订单行数", ["数值"] = report.Overview.TotalOrderRows },
            new() { ["指标项"] = "正常成交订单数", ["数值"] = report.Overview.CompletedOrderCount },
            new() { ["指标项"] = "仅退款(未发货·免运费)单数", ["数值"] = report.Overview.RefundOnlyUnshippedCount },
            new() { ["指标项"] = "退货退款(已发货·照扣运费)单数", ["数值"] = report.Overview.ReturnRefundShippedCount },
            new() { ["指标项"] = "跨期退款笔数", ["数值"] = report.Overview.CrossPeriodRefundCount },
            new() { ["指标项"] = "缺失成本SKU数", ["数值"] = report.Overview.MissingCostSkuCount },
            new() { ["指标项"] = "亏损爆款红警SKU数", ["数值"] = report.Overview.LossMakingBestsellerCount },
            new() { ["指标项"] = "买家实付总额(元)", ["数值"] = report.Overview.TotalGrossSales },
            new() { ["指标项"] = "退款总额(元)", ["数值"] = report.Overview.TotalRefundAmount },
            new() { ["指标项"] = "资金账单净回款(元)", ["数值"] = report.Overview.TotalFundNetSettled },
            new() { ["指标项"] = "平台佣金/服务费(元)", ["数值"] = report.Overview.TotalPlatformCommission },
            new() { ["指标项"] = "发出运费总成本(元)", ["数值"] = report.Overview.TotalShippingCost },
            new() { ["指标项"] = "推广费总消耗(元)", ["数值"] = report.Overview.TotalAdSpend },
            new() { ["指标项"] = "商品拿货总成本(元)", ["数值"] = report.Overview.TotalProductCost },
            new() { ["指标项"] = "最终真实净利润(元)", ["数值"] = report.Overview.TotalNetProfit },
            new() { ["指标项"] = "整体净利率(%)", ["数值"] = report.Overview.OverallMarginPct }
        };

        var skuRows = report.SkuSummaries.Select(s => new Dictionary<string, object>
        {
            ["SKU编码"] = s.SkuId,
            ["商品名称"] = s.SkuName,
            ["总订单数"] = s.TotalOrders,
            ["总件数"] = s.TotalUnits,
            ["成交件数"] = s.CompletedUnits,
            ["仅退款未发货"] = s.RefundOnlyUnshippedCount,
            ["退货退款已发货"] = s.ReturnRefundShippedCount,
            ["买家实付(元)"] = s.GrossSales,
            ["退款金额(元)"] = s.RefundAmount,
            ["净回款(元)"] = s.NetSettledRevenue,
            ["平台佣金(元)"] = s.PlatformCommission,
            ["发出运费(元)"] = s.ShippingCost,
            ["推广费(元)"] = s.AdSpend,
            ["商品成本(元)"] = s.ProductCost,
            ["真实净利润(元)"] = s.NetProfit,
            ["净利率(%)"] = s.ProfitMarginPct,
            ["缺失成本"] = s.IsMissingCost ? "是" : "否",
            ["亏损爆款红警"] = s.IsLossMakingBestseller ? "红警" : "正常"
        }).ToList();

        var orderRows = report.OrderDetails.Select(d => new Dictionary<string, object>
        {
            ["订单号"] = d.OrderId,
            ["平台"] = d.Platform,
            ["SKU编码"] = d.SkuId,
            ["商品名称"] = d.SkuName,
            ["数量"] = d.Quantity,
            ["对账分类"] = d.ReconcileLabel,
            ["下单时间"] = d.OrderTime?.ToString("yyyy-MM-dd HH:mm:ss") ?? "",
            ["结算时间"] = d.SettlementTime?.ToString("yyyy-MM-dd HH:mm:ss") ?? "",
            ["买家实付(元)"] = d.PaidAmount,
            ["资金净回款(元)"] = d.FundNetAmount,
            ["退款金额(元)"] = d.RefundAmount,
            ["平台佣金(元)"] = d.PlatformCommission,
            ["扣除发出运费(元)"] = d.ShippingDeducted,
            ["扣除商品成本(元)"] = d.ProductCostDeducted,
            ["分摊推广费(元)"] = d.AllocatedAdSpend,
            ["单笔净利润(元)"] = d.OrderNetProfit,
            ["跨期退款"] = d.IsCrossPeriodRefund ? "是" : "否",
            ["缺失成本"] = d.IsMissingCost ? "是" : "否",
            ["备注"] = d.Remarks
        }).ToList();

        var alertRows = report.Alerts.Select(a => new Dictionary<string, object>
        {
            ["级别"] = a.Severity,
            ["预警类型"] = a.Category,
            ["关联对象"] = a.TargetId,
            ["预警标题"] = a.Title,
            ["详细说明"] = a.Detail,
            ["影响金额(元)"] = a.ImpactAmount
        }).ToList();

        var sheets = new Dictionary<string, object>
        {
            ["总览看板"] = overviewRows,
            ["SKU真实利润明细"] = skuRows,
            ["订单对账明细"] = orderRows,
            ["异常预警清单"] = alertRows
        };

        using var ms = new MemoryStream();
        ms.SaveAs(sheets);
        return ms.ToArray();
    }
}
