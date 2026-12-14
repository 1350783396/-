using System.Text.Json;
using Reconciliation.Api.Models;

namespace Reconciliation.Api.Services;

public class MappingService
{
    private readonly string _storagePath;
    private readonly object _lock = new();
    private MappingProfile _profile;

    private static readonly Dictionary<DatasetType, List<(string Field, string Display, bool Required, string[] Aliases)>> Definitions = new()
    {
        [DatasetType.Orders] = new()
        {
            ("OrderId", "订单号", true, new[] { "订单号", "主订单编号", "子订单编号", "订单编号", "OrderId", "order_id" }),
            ("SkuId", "SKU编码", true, new[] { "SKU编码", "商家编码", "商品编码", "规格编码", "SkuId", "sku_id", "商品ID" }),
            ("SkuName", "商品/SKU名称", false, new[] { "商品名称", "规格名称", "SKU名称", "商品标题", "SkuName", "sku_name" }),
            ("Platform", "平台", false, new[] { "平台", "来源平台", "店铺平台", "Platform", "platform" }),
            ("Quantity", "购买数量", false, new[] { "商品数量", "购买数量", "数量", "成交件数", "Quantity", "qty" }),
            ("OrderAmount", "订单应付金额", false, new[] { "订单应付金额", "订单总金额", "商品总价", "OrderAmount", "order_amount" }),
            ("ActualPaidAmount", "实付金额", true, new[] { "实付金额", "买家实付", "用户实付金额", "实收金额", "ActualPaidAmount", "paid_amount" }),
            ("OrderStatus", "订单状态", true, new[] { "订单状态", "状态", "OrderStatus", "order_status" }),
            ("AfterSaleStatus", "售后状态", false, new[] { "售后状态", "退款状态", "退换货状态", "AfterSaleStatus", "after_sale_status" }),
            ("TrackingNumber", "快递单号", false, new[] { "快递单号", "物流单号", "运单号", "TrackingNumber", "tracking_no" }),
            ("OrderTime", "下单时间", false, new[] { "下单时间", "订单创建时间", "成交时间", "OrderTime", "order_time" }),
            ("ShipTime", "发货时间", false, new[] { "发货时间", "物流发货时间", "ShipTime", "ship_time" }),
            ("ShippingFee", "发出运费", false, new[] { "发出运费", "快递费", "运费成本", "ShippingFee", "shipping_fee" })
        },
        [DatasetType.Funds] = new()
        {
            ("OrderId", "关联订单号", true, new[] { "订单号", "关联订单号", "业务单号", "OrderId", "order_id" }),
            ("FlowType", "动账类型", true, new[] { "动账类型", "账务类型", "交易类型", "收支类型", "FlowType", "flow_type" }),
            ("IncomeAmount", "收入金额(+)", true, new[] { "收入金额", "入账金额", "货款收入", "收入", "IncomeAmount", "income_amount" }),
            ("ExpenseAmount", "支出/退款金额(-)", true, new[] { "支出金额", "退款金额", "扣款金额", "支出", "ExpenseAmount", "expense_amount" }),
            ("PlatformCommission", "平台佣金/服务费", false, new[] { "平台佣金", "技术服务费", "平台扣点", "手续费", "PlatformCommission", "commission" }),
            ("SettlementTime", "结算/动账时间", false, new[] { "动账时间", "结算时间", "入账时间", "发生时间", "SettlementTime", "settlement_time" })
        },
        [DatasetType.AdSpend] = new()
        {
            ("SkuId", "推广SKU编码", true, new[] { "SKU编码", "商品编码", "推广商品ID", "商家编码", "SkuId", "sku_id" }),
            ("CampaignName", "推广计划/渠道", false, new[] { "推广计划", "计划名称", "投放渠道", "CampaignName", "campaign" }),
            ("SpendAmount", "推广消耗金额", true, new[] { "消耗金额", "推广费用", "花费", "广告支出", "SpendAmount", "spend_amount" }),
            ("SpendDate", "消耗日期", false, new[] { "日期", "消耗日期", "统计日期", "SpendDate", "spend_date" })
        },
        [DatasetType.SkuCost] = new()
        {
            ("SkuId", "SKU编码", true, new[] { "SKU编码", "商家编码", "商品编码", "SkuId", "sku_id" }),
            ("SkuName", "SKU名称", false, new[] { "SKU名称", "商品名称", "规格名称", "SkuName", "sku_name" }),
            ("UnitCost", "拿货/生产单价", true, new[] { "采购成本", "单件成本", "拿货价", "成本价", "UnitCost", "unit_cost" }),
            ("DefaultShippingFee", "默认发出运费", false, new[] { "默认运费", "单件运费", "快递成本", "DefaultShippingFee", "default_shipping_fee" })
        }
    };

    public MappingService(string? storagePath = null)
    {
        var baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EcommerceReconciliation");
        Directory.CreateDirectory(baseDir);
        _storagePath = storagePath ?? Path.Combine(baseDir, "mappings.json");
        _profile = LoadProfile();
    }

    public List<FieldMappingRule> GetTargetRules(DatasetType type)
    {
        return Definitions[type]
            .Select(d => new FieldMappingRule
            {
                TargetField = d.Field,
                DisplayName = d.Display,
                Required = d.Required
            })
            .ToList();
    }

    public Dictionary<string, string> SuggestMapping(DatasetType type, IEnumerable<string> headers, bool useSavedProfile = true)
    {
        var headerList = headers
            .Select(h => (h ?? string.Empty).Trim('\uFEFF', ' ', '\t', '\r', '\n'))
            .Where(h => !string.IsNullOrEmpty(h))
            .ToList();
        var headerSet = new HashSet<string>(headerList, StringComparer.OrdinalIgnoreCase);
        var suggested = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 1. Check persisted user mapping first (when enabled)
        if (useSavedProfile)
        {
            lock (_lock)
            {
                if (_profile.Profiles.TryGetValue(type.ToString(), out var saved))
                {
                    foreach (var kv in saved)
                    {
                        var matchedHeader = headerList.FirstOrDefault(h => string.Equals(h, kv.Value?.Trim('\uFEFF', ' '), StringComparison.OrdinalIgnoreCase));
                        if (matchedHeader != null)
                        {
                            suggested[kv.Key] = matchedHeader;
                        }
                    }
                }
            }
        }

        // 2. Fill remaining fields using built-in Douyin / Pinduoduo aliases
        foreach (var def in Definitions[type])
        {
            if (suggested.ContainsKey(def.Field))
            {
                continue;
            }

            string? match = null;
            foreach (var alias in def.Aliases)
            {
                match = headerList.FirstOrDefault(h => string.Equals(h, alias, StringComparison.OrdinalIgnoreCase));
                if (match != null) break;
            }

            if (match == null)
            {
                foreach (var alias in def.Aliases)
                {
                    match = headerList.FirstOrDefault(h => h.Contains(alias, StringComparison.OrdinalIgnoreCase));
                    if (match != null) break;
                }
            }

            if (match != null && headerSet.Contains(match))
            {
                suggested[def.Field] = match;
            }
        }

        return suggested;
    }

    public void SaveMapping(DatasetType type, Dictionary<string, string> columnMap)
    {
        lock (_lock)
        {
            _profile.Profiles[type.ToString()] = new Dictionary<string, string>(columnMap, StringComparer.OrdinalIgnoreCase);
            var dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            var json = JsonSerializer.Serialize(_profile, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_storagePath, json);
        }
    }

    public Dictionary<string, string> GetSavedMapping(DatasetType type)
    {
        lock (_lock)
        {
            if (_profile.Profiles.TryGetValue(type.ToString(), out var saved))
            {
                return new Dictionary<string, string>(saved, StringComparer.OrdinalIgnoreCase);
            }
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private MappingProfile LoadProfile()
    {
        try
        {
            if (File.Exists(_storagePath))
            {
                var json = File.ReadAllText(_storagePath);
                return JsonSerializer.Deserialize<MappingProfile>(json) ?? new MappingProfile();
            }
        }
        catch
        {
            // Fallback cleanly
        }
        return new MappingProfile();
    }
}
