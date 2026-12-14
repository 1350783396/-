using System.Globalization;
using System.Text;
using MiniExcelLibs;
using MiniExcelLibs.Csv;
using Reconciliation.Api.Models;

namespace Reconciliation.Api.Services;

public class TabularReaderService
{
    static TabularReaderService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public List<string> ReadHeaders(Stream stream, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext == ".csv")
        {
            using var reader = OpenCsvReader(stream);
            var firstRow = MiniExcel.Query(reader.BaseStream, useHeaderRow: false, excelType: ExcelType.CSV, configuration: new CsvConfiguration
            {
                StreamReaderFunc = s => new StreamReader(s, reader.CurrentEncoding, leaveOpen: true)
            }).FirstOrDefault() as IDictionary<string, object>;

            return firstRow?.Values
                .Select(v => v?.ToString()?.Trim('\uFEFF', ' ', '\t', '\r', '\n') ?? string.Empty)
                .Where(v => !string.IsNullOrEmpty(v))
                .ToList() ?? new List<string>();
        }

        var xlsxFirst = MiniExcel.Query(stream, useHeaderRow: false, excelType: ExcelType.XLSX).FirstOrDefault() as IDictionary<string, object>;
        return xlsxFirst?.Values
            .Select(v => v?.ToString()?.Trim('\uFEFF', ' ', '\t', '\r', '\n') ?? string.Empty)
            .Where(v => !string.IsNullOrEmpty(v))
            .ToList() ?? new List<string>();
    }

    public IEnumerable<IDictionary<string, object>> StreamRows(Stream stream, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext == ".csv")
        {
            var encoding = DetectCsvEncoding(stream);
            stream.Position = 0;
            var config = new CsvConfiguration
            {
                StreamReaderFunc = s => new StreamReader(s, encoding, detectEncodingFromByteOrderMarks: true, leaveOpen: true)
            };
            foreach (var row in MiniExcel.Query(stream, useHeaderRow: true, excelType: ExcelType.CSV, configuration: config))
            {
                if (row is IDictionary<string, object> dict)
                {
                    yield return dict;
                }
            }
        }
        else
        {
            foreach (var row in MiniExcel.Query(stream, useHeaderRow: true, excelType: ExcelType.XLSX))
            {
                if (row is IDictionary<string, object> dict)
                {
                    yield return dict;
                }
            }
        }
    }

    public List<OrderRow> ParseOrders(Stream stream, string fileName, Dictionary<string, string> map)
    {
        var list = new List<OrderRow>();
        foreach (var row in StreamRows(stream, fileName))
        {
            var orderId = GetString(row, map, "OrderId");
            var skuId = GetString(row, map, "SkuId");
            if (string.IsNullOrWhiteSpace(orderId) && string.IsNullOrWhiteSpace(skuId)) continue;

            list.Add(new OrderRow
            {
                OrderId = orderId,
                SkuId = skuId,
                SkuName = GetString(row, map, "SkuName"),
                Platform = GetString(row, map, "Platform"),
                Quantity = Math.Max(1, GetInt(row, map, "Quantity", 1)),
                OrderAmount = GetDecimal(row, map, "OrderAmount"),
                ActualPaidAmount = GetDecimal(row, map, "ActualPaidAmount"),
                OrderStatus = GetString(row, map, "OrderStatus"),
                AfterSaleStatus = GetString(row, map, "AfterSaleStatus"),
                TrackingNumber = GetString(row, map, "TrackingNumber"),
                OrderTime = GetDateTime(row, map, "OrderTime"),
                ShipTime = GetDateTime(row, map, "ShipTime"),
                ShippingFee = GetDecimal(row, map, "ShippingFee")
            });
        }
        return list;
    }

    public List<FundRow> ParseFunds(Stream stream, string fileName, Dictionary<string, string> map)
    {
        var list = new List<FundRow>();
        foreach (var row in StreamRows(stream, fileName))
        {
            var orderId = GetString(row, map, "OrderId");
            if (string.IsNullOrWhiteSpace(orderId)) continue;

            list.Add(new FundRow
            {
                OrderId = orderId,
                FlowType = GetString(row, map, "FlowType"),
                IncomeAmount = GetDecimal(row, map, "IncomeAmount"),
                ExpenseAmount = Math.Abs(GetDecimal(row, map, "ExpenseAmount")),
                PlatformCommission = Math.Abs(GetDecimal(row, map, "PlatformCommission")),
                SettlementTime = GetDateTime(row, map, "SettlementTime")
            });
        }
        return list;
    }

    public List<AdSpendRow> ParseAdSpend(Stream stream, string fileName, Dictionary<string, string> map)
    {
        var list = new List<AdSpendRow>();
        foreach (var row in StreamRows(stream, fileName))
        {
            var skuId = GetString(row, map, "SkuId");
            if (string.IsNullOrWhiteSpace(skuId)) continue;

            list.Add(new AdSpendRow
            {
                SkuId = skuId,
                CampaignName = GetString(row, map, "CampaignName"),
                SpendAmount = Math.Abs(GetDecimal(row, map, "SpendAmount")),
                SpendDate = GetDateTime(row, map, "SpendDate")
            });
        }
        return list;
    }

    public List<SkuCostRow> ParseSkuCosts(Stream stream, string fileName, Dictionary<string, string> map)
    {
        var list = new List<SkuCostRow>();
        foreach (var row in StreamRows(stream, fileName))
        {
            var skuId = GetString(row, map, "SkuId");
            if (string.IsNullOrWhiteSpace(skuId)) continue;

            list.Add(new SkuCostRow
            {
                SkuId = skuId,
                SkuName = GetString(row, map, "SkuName"),
                UnitCost = GetDecimal(row, map, "UnitCost"),
                DefaultShippingFee = GetDecimal(row, map, "DefaultShippingFee")
            });
        }
        return list;
    }

    private static StreamReader OpenCsvReader(Stream stream)
    {
        var encoding = DetectCsvEncoding(stream);
        stream.Position = 0;
        return new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
    }

    private static Encoding DetectCsvEncoding(Stream stream)
    {
        var pos = stream.Position;
        var buffer = new byte[Math.Min(4096, (int)Math.Max(0, stream.Length - pos))];
        var read = stream.Read(buffer, 0, buffer.Length);
        stream.Position = pos;

        if (read >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
        {
            return Encoding.UTF8;
        }

        try
        {
            var utf8 = new UTF8Encoding(false, true);
            utf8.GetString(buffer, 0, read);
            return Encoding.UTF8;
        }
        catch
        {
            return Encoding.GetEncoding("GB18030");
        }
    }

    private static string? FindColumnKey(IDictionary<string, object> row, Dictionary<string, string> map, string targetField)
    {
        if (!map.TryGetValue(targetField, out var colName) || string.IsNullOrWhiteSpace(colName))
            return null;

        var cleanCol = colName.Trim('\uFEFF', ' ', '\t');
        return row.Keys.FirstOrDefault(k => string.Equals(k?.Trim('\uFEFF', ' ', '\t'), cleanCol, StringComparison.OrdinalIgnoreCase));
    }

    private static string GetString(IDictionary<string, object> row, Dictionary<string, string> map, string targetField)
    {
        var key = FindColumnKey(row, map, targetField);
        if (key == null || row[key] == null) return string.Empty;
        return row[key].ToString()?.Trim() ?? string.Empty;
    }

    private static decimal GetDecimal(IDictionary<string, object> row, Dictionary<string, string> map, string targetField)
    {
        var raw = GetString(row, map, targetField);
        if (string.IsNullOrWhiteSpace(raw) || raw == "-" || raw == "--") return 0m;

        raw = raw.Replace("¥", "").Replace("￥", "").Replace(",", "").Replace("元", "").Trim();
        return decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var val) ? val : 0m;
    }

    private static int GetInt(IDictionary<string, object> row, Dictionary<string, string> map, string targetField, int fallback = 0)
    {
        var raw = GetString(row, map, targetField);
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        raw = raw.Replace(",", "").Trim();
        return int.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var val) ? val : fallback;
    }

    private static DateTime? GetDateTime(IDictionary<string, object> row, Dictionary<string, string> map, string targetField)
    {
        var key = FindColumnKey(row, map, targetField);
        if (key == null || row[key] == null) return null;

        if (row[key] is DateTime dt) return dt;
        var raw = row[key].ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(raw)) return null;

        return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed)
            ? parsed
            : null;
    }
}
