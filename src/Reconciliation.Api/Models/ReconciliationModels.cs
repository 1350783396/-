namespace Reconciliation.Api.Models;

public enum PlatformType
{
    Auto = 0,
    Douyin = 1,
    Pinduoduo = 2
}

public enum DatasetType
{
    Orders,
    Funds,
    AdSpend,
    SkuCost
}

public enum OrderReconcileType
{
    NormalCompleted,
    RefundOnlyUnshipped,
    ReturnRefundShipped,
    CrossPeriodRefundOnly,
    Unknown
}

public class FieldMappingRule
{
    public string TargetField { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool Required { get; set; }
    public string? SourceColumn { get; set; }
}

public class DatasetMappingConfig
{
    public DatasetType DatasetType { get; set; }
    public Dictionary<string, string> ColumnMap { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class MappingProfile
{
    public Dictionary<string, Dictionary<string, string>> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class HeaderInspectResult
{
    public string FileName { get; set; } = string.Empty;
    public DatasetType DatasetType { get; set; }
    public List<string> Headers { get; set; } = new();
    public Dictionary<string, string> SuggestedMapping { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<FieldMappingRule> TargetFields { get; set; } = new();
    public int SampleRowCount { get; set; }
}

public class OrderRow
{
    public string OrderId { get; set; } = string.Empty;
    public string SkuId { get; set; } = string.Empty;
    public string SkuName { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public int Quantity { get; set; } = 1;
    public decimal OrderAmount { get; set; }
    public decimal ActualPaidAmount { get; set; }
    public string OrderStatus { get; set; } = string.Empty;
    public string AfterSaleStatus { get; set; } = string.Empty;
    public string TrackingNumber { get; set; } = string.Empty;
    public DateTime? OrderTime { get; set; }
    public DateTime? ShipTime { get; set; }
    public decimal ShippingFee { get; set; }
}

public class FundRow
{
    public string OrderId { get; set; } = string.Empty;
    public string FlowType { get; set; } = string.Empty;
    public decimal IncomeAmount { get; set; }
    public decimal ExpenseAmount { get; set; }
    public decimal PlatformCommission { get; set; }
    public DateTime? SettlementTime { get; set; }
}

public class AdSpendRow
{
    public string SkuId { get; set; } = string.Empty;
    public string CampaignName { get; set; } = string.Empty;
    public decimal SpendAmount { get; set; }
    public DateTime? SpendDate { get; set; }
}

public class SkuCostRow
{
    public string SkuId { get; set; } = string.Empty;
    public string SkuName { get; set; } = string.Empty;
    public decimal UnitCost { get; set; }
    public decimal DefaultShippingFee { get; set; }
}

public class SkuProfitSummary
{
    public string SkuId { get; set; } = string.Empty;
    public string SkuName { get; set; } = string.Empty;
    public int TotalOrders { get; set; }
    public int TotalUnits { get; set; }
    public int CompletedUnits { get; set; }
    public int RefundOnlyUnshippedCount { get; set; }
    public int ReturnRefundShippedCount { get; set; }
    public decimal GrossSales { get; set; }
    public decimal RefundAmount { get; set; }
    public decimal NetSettledRevenue { get; set; }
    public decimal PlatformCommission { get; set; }
    public decimal ShippingCost { get; set; }
    public decimal AdSpend { get; set; }
    public decimal ProductCost { get; set; }
    public decimal NetProfit { get; set; }
    public decimal ProfitMarginPct { get; set; }
    public bool IsMissingCost { get; set; }
    public bool IsLossMakingBestseller { get; set; }
}

public class OrderReconcileDetail
{
    public string OrderId { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public string SkuId { get; set; } = string.Empty;
    public string SkuName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public OrderReconcileType ReconcileType { get; set; }
    public string ReconcileLabel { get; set; } = string.Empty;
    public DateTime? OrderTime { get; set; }
    public DateTime? SettlementTime { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal FundNetAmount { get; set; }
    public decimal RefundAmount { get; set; }
    public decimal PlatformCommission { get; set; }
    public decimal ShippingDeducted { get; set; }
    public decimal ProductCostDeducted { get; set; }
    public decimal AllocatedAdSpend { get; set; }
    public decimal OrderNetProfit { get; set; }
    public bool IsCrossPeriodRefund { get; set; }
    public bool IsMissingCost { get; set; }
    public string Remarks { get; set; } = string.Empty;
}

public class AlertItem
{
    public string Severity { get; set; } = "WARNING"; // CRITICAL, WARNING, INFO
    public string Category { get; set; } = string.Empty; // 亏损爆款红警, 跨期退款, 缺失成本SKU
    public string TargetId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public decimal ImpactAmount { get; set; }
}

public class ReconciliationOverview
{
    public string PeriodLabel { get; set; } = string.Empty;
    public int TotalOrderRows { get; set; }
    public int TotalFundRows { get; set; }
    public int TotalAdRows { get; set; }
    public int TotalSkuCount { get; set; }
    public int CompletedOrderCount { get; set; }
    public int RefundOnlyUnshippedCount { get; set; }
    public int ReturnRefundShippedCount { get; set; }
    public int CrossPeriodRefundCount { get; set; }
    public int MissingCostSkuCount { get; set; }
    public int LossMakingBestsellerCount { get; set; }
    public decimal TotalGrossSales { get; set; }
    public decimal TotalRefundAmount { get; set; }
    public decimal TotalFundNetSettled { get; set; }
    public decimal TotalPlatformCommission { get; set; }
    public decimal TotalShippingCost { get; set; }
    public decimal TotalAdSpend { get; set; }
    public decimal TotalProductCost { get; set; }
    public decimal TotalNetProfit { get; set; }
    public decimal OverallMarginPct { get; set; }
}

public class ReconciliationReport
{
    public string ReportId { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
    public ReconciliationOverview Overview { get; set; } = new();
    public List<SkuProfitSummary> SkuSummaries { get; set; } = new();
    public List<OrderReconcileDetail> OrderDetails { get; set; } = new();
    public List<AlertItem> Alerts { get; set; } = new();
}

public class LicenseStatusResponse
{
    public string MachineCode { get; set; } = string.Empty;
    public bool IsActivated { get; set; }
    public int TrialUsed { get; set; }
    public int TrialLimit { get; set; } = 3;
    public int TrialRemaining { get; set; }
    public string? ActivatedAt { get; set; }
    public string? Message { get; set; }
}

public class ActivateLicenseRequest
{
    public string LicenseKey { get; set; } = string.Empty;
}
