using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using Reconciliation.Api.Models;
using Reconciliation.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 200 * 1024 * 1024; // 200 MB
});

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 200 * 1024 * 1024;
});

builder.Services.AddSingleton<LicenseService>();
builder.Services.AddSingleton<MappingService>();
builder.Services.AddSingleton<TabularReaderService>();
builder.Services.AddSingleton<ReconciliationEngine>();
builder.Services.AddSingleton<ExcelExportService>();
builder.Services.AddSingleton<ConcurrentDictionary<string, ReconciliationReport>>();

var app = builder.Build();

// Resolve wwwroot beside the executable first, then current directory
var wwwrootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot");
if (!Directory.Exists(wwwrootPath))
{
    wwwrootPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
}

if (Directory.Exists(wwwrootPath))
{
    var fileProvider = new PhysicalFileProvider(wwwrootPath);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider });
}

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", time = DateTime.UtcNow }));

app.MapGet("/api/license/status", (LicenseService licenseService) =>
{
    return Results.Ok(licenseService.GetStatus());
});

app.MapPost("/api/license/activate", (ActivateLicenseRequest req, LicenseService licenseService) =>
{
    var (success, status) = licenseService.Activate(req.LicenseKey);
    return success ? Results.Ok(status) : Results.BadRequest(status);
});

app.MapGet("/api/mappings/{datasetType}", (string datasetType, MappingService mappingService) =>
{
    if (!Enum.TryParse<DatasetType>(datasetType, true, out var parsed))
        return Results.BadRequest(new { message = "未知的数据集类型" });

    return Results.Ok(new
    {
        datasetType = parsed.ToString(),
        rules = mappingService.GetTargetRules(parsed),
        savedMapping = mappingService.GetSavedMapping(parsed)
    });
});

app.MapPost("/api/mappings/{datasetType}", (string datasetType, Dictionary<string, string> mapping, MappingService mappingService) =>
{
    if (!Enum.TryParse<DatasetType>(datasetType, true, out var parsed))
        return Results.BadRequest(new { message = "未知的数据集类型" });

    mappingService.SaveMapping(parsed, mapping);
    return Results.Ok(new { message = "字段映射已持久化保存", savedMapping = mapping });
});

app.MapPost("/api/inspect-headers", async (HttpRequest request, TabularReaderService reader, MappingService mappingService) =>
{
    var form = await request.ReadFormAsync();
    var file = form.Files.GetFile("file");
    var typeStr = form["datasetType"].ToString();

    if (file == null || file.Length == 0)
        return Results.BadRequest(new { message = "请上传有效的文件" });

    if (!Enum.TryParse<DatasetType>(typeStr, true, out var datasetType))
        return Results.BadRequest(new { message = "缺少或无效的 datasetType" });

    await using var ms = new MemoryStream();
    await file.CopyToAsync(ms);
    ms.Position = 0;

    var headers = reader.ReadHeaders(ms, file.FileName);
    var suggested = mappingService.SuggestMapping(datasetType, headers);

    return Results.Ok(new HeaderInspectResult
    {
        FileName = file.FileName,
        DatasetType = datasetType,
        Headers = headers,
        SuggestedMapping = suggested,
        TargetFields = mappingService.GetTargetRules(datasetType)
    });
});

app.MapPost("/api/reconcile", async (
    HttpRequest request,
    LicenseService licenseService,
    MappingService mappingService,
    TabularReaderService reader,
    ReconciliationEngine engine,
    ConcurrentDictionary<string, ReconciliationReport> reportStore) =>
{
    var (allowed, licenseStatus) = licenseService.TryConsumeTrialOrCheckLicense();
    if (!allowed)
    {
        return Results.Json(new { message = licenseStatus.Message, license = licenseStatus }, statusCode: 402);
    }

    var form = await request.ReadFormAsync();
    var ordersFile = form.Files.GetFile("ordersFile");
    if (ordersFile == null || ordersFile.Length == 0)
        return Results.BadRequest(new { message = "必须上传订单明细表（CSV 或 XLSX）" });

    var fundsFile = form.Files.GetFile("fundsFile");
    var adSpendFile = form.Files.GetFile("adSpendFile");
    var skuCostFile = form.Files.GetFile("skuCostFile");

    var customMappingsJson = form["mappings"].ToString();
    Dictionary<string, Dictionary<string, string>>? customMappings = null;
    if (!string.IsNullOrWhiteSpace(customMappingsJson))
    {
        customMappings = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(
            customMappingsJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    async Task<List<T>> ParseFileAsync<T>(IFormFile? file, DatasetType type, Func<Stream, string, Dictionary<string, string>, List<T>> parser)
    {
        if (file == null || file.Length == 0) return new List<T>();
        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        ms.Position = 0;

        var headers = reader.ReadHeaders(ms, file.FileName);
        ms.Position = 0;

        var map = mappingService.SuggestMapping(type, headers);
        if (customMappings != null && customMappings.TryGetValue(type.ToString(), out var provided) && provided.Count > 0)
        {
            foreach (var kv in provided)
            {
                if (!string.IsNullOrWhiteSpace(kv.Value) && headers.Any(h => string.Equals(h, kv.Value.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    map[kv.Key] = kv.Value.Trim();
                }
            }
            mappingService.SaveMapping(type, map);
        }

        return parser(ms, file.FileName, map);
    }

    var orders = await ParseFileAsync(ordersFile, DatasetType.Orders, reader.ParseOrders);
    var funds = await ParseFileAsync(fundsFile, DatasetType.Funds, reader.ParseFunds);
    var ads = await ParseFileAsync(adSpendFile, DatasetType.AdSpend, reader.ParseAdSpend);
    var costs = await ParseFileAsync(skuCostFile, DatasetType.SkuCost, reader.ParseSkuCosts);

    var report = engine.Reconcile(orders, funds, ads, costs);
    reportStore[report.ReportId] = report;

    return Results.Ok(new
    {
        reportId = report.ReportId,
        generatedAt = report.GeneratedAt,
        overview = report.Overview,
        skuSummaries = report.SkuSummaries,
        alerts = report.Alerts,
        orderDetailsPreview = report.OrderDetails.Take(200).ToList(),
        totalOrderDetails = report.OrderDetails.Count,
        license = licenseService.GetStatus()
    });
});

app.MapPost("/api/reconcile/demo", (
    MappingService mappingService,
    TabularReaderService reader,
    ReconciliationEngine engine,
    ConcurrentDictionary<string, ReconciliationReport> reportStore) =>
{
    var mockDir = ResolveMockDataDirectory();
    if (mockDir == null)
    {
        return Results.NotFound(new { message = "未找到内置 mock_data 目录，请确认 mock_data 与程序在同一目录。" });
    }

    List<T> ParseMockFile<T>(string fileName, DatasetType type, Func<Stream, string, Dictionary<string, string>, List<T>> parser)
    {
        var fullPath = Path.Combine(mockDir, fileName);
        if (!File.Exists(fullPath)) return new List<T>();

        using var fs = File.OpenRead(fullPath);
        var headers = reader.ReadHeaders(fs, fileName);
        fs.Position = 0;

        // Demo always uses clean auto-matching so user's saved custom mappings never break built-in mock_data
        var map = mappingService.SuggestMapping(type, headers, useSavedProfile: false);
        return parser(fs, fileName, map);
    }

    var orders = ParseMockFile("orders_20k.csv", DatasetType.Orders, reader.ParseOrders);
    var funds = ParseMockFile("funds_20k.csv", DatasetType.Funds, reader.ParseFunds);
    var ads = ParseMockFile("ad_spend.csv", DatasetType.AdSpend, reader.ParseAdSpend);
    var costs = ParseMockFile("sku_costs.csv", DatasetType.SkuCost, reader.ParseSkuCosts);

    var report = engine.Reconcile(orders, funds, ads, costs);
    reportStore[report.ReportId] = report;

    return Results.Ok(new
    {
        isDemo = true,
        reportId = report.ReportId,
        generatedAt = report.GeneratedAt,
        overview = report.Overview,
        skuSummaries = report.SkuSummaries,
        alerts = report.Alerts,
        orderDetailsPreview = report.OrderDetails.Take(200).ToList(),
        totalOrderDetails = report.OrderDetails.Count
    });
});

app.MapGet("/api/reports/{reportId}/orders", (
    string reportId,
    int page,
    int pageSize,
    string? filter,
    string? search,
    ConcurrentDictionary<string, ReconciliationReport> reportStore) =>
{
    if (!reportStore.TryGetValue(reportId, out var report))
        return Results.NotFound(new { message = "报告不存在或已过期，请重新核算" });

    page = Math.Max(1, page);
    pageSize = Math.Clamp(pageSize <= 0 ? 50 : pageSize, 10, 500);

    IEnumerable<OrderReconcileDetail> query = report.OrderDetails;
    if (!string.IsNullOrWhiteSpace(filter) && filter != "all")
    {
        query = filter switch
        {
            "refundOnly" => query.Where(d => d.ReconcileType == OrderReconcileType.RefundOnlyUnshipped),
            "returnRefund" => query.Where(d => d.ReconcileType == OrderReconcileType.ReturnRefundShipped),
            "crossPeriod" => query.Where(d => d.IsCrossPeriodRefund),
            "missingCost" => query.Where(d => d.IsMissingCost),
            "loss" => query.Where(d => d.OrderNetProfit < 0),
            _ => query
        };
    }

    if (!string.IsNullOrWhiteSpace(search))
    {
        query = query.Where(d =>
            d.OrderId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            d.SkuId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            d.SkuName.Contains(search, StringComparison.OrdinalIgnoreCase));
    }

    var filtered = query.ToList();
    var items = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

    return Results.Ok(new
    {
        total = filtered.Count,
        page,
        pageSize,
        items
    });
});

app.MapGet("/api/reports/{reportId}/export", (
    string reportId,
    ConcurrentDictionary<string, ReconciliationReport> reportStore,
    ExcelExportService exporter) =>
{
    if (!reportStore.TryGetValue(reportId, out var report))
        return Results.NotFound(new { message = "报告不存在或已过期" });

    var bytes = exporter.ExportReportToXlsx(report);
    var fileName = $"电商对账利润底稿_{report.Overview.PeriodLabel}_{reportId}.xlsx";
    return Results.File(
        bytes,
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        fileName);
});

if (Directory.Exists(wwwrootPath))
{
    app.MapFallback(async context =>
    {
        var indexFile = Path.Combine(wwwrootPath, "index.html");
        if (File.Exists(indexFile))
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.SendFileAsync(indexFile);
        }
        else
        {
            context.Response.StatusCode = 404;
        }
    });
}

var url = Environment.GetEnvironmentVariable("ASPNETCORE_URLS")?.Split(';').FirstOrDefault() ?? "http://127.0.0.1:5188";
if (!app.Urls.Any())
{
    app.Urls.Add(url);
}

var autoOpen = !string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_AUTO_OPEN"), "false", StringComparison.OrdinalIgnoreCase);
var isDesktopMode = autoOpen && RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && !app.Environment.IsEnvironment("Testing");

// If already running on this port, open browser and exit cleanly without starting a duplicate instance
if (isDesktopMode && IsServerAlreadyRunning(url))
{
    OpenBrowser(url);
    return;
}

if (isDesktopMode)
{
    app.Start();
    OpenBrowser(url);

    var trayDone = new ManualResetEventSlim(false);
    var trayThread = new Thread(() =>
    {
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);

        using var trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "电商智能对账 & SKU利润核算台 (运行中)",
            Visible = true
        };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("打开对账工作台", null, (_, _) => OpenBrowser(url));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("退出程序", null, (_, _) =>
        {
            trayIcon.Visible = false;
            System.Windows.Forms.Application.ExitThread();
        });

        trayIcon.ContextMenuStrip = menu;
        trayIcon.DoubleClick += (_, _) => OpenBrowser(url);
        trayIcon.ShowBalloonTip(2500, "电商对账核算台已启动", "纯本地运行中，右键右下角托盘图标可重新打开或退出。", System.Windows.Forms.ToolTipIcon.Info);

        System.Windows.Forms.Application.Run();
        trayDone.Set();
    });
    trayThread.SetApartmentState(ApartmentState.STA);
    trayThread.IsBackground = true;
    trayThread.Start();

    trayDone.Wait();
    await app.StopAsync();
}
else
{
    app.Run();
}

static bool IsServerAlreadyRunning(string baseUrl)
{
    try
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(500) };
        using var resp = client.GetAsync($"{baseUrl.TrimEnd('/')}/api/health").GetAwaiter().GetResult();
        return resp.IsSuccessStatusCode;
    }
    catch
    {
        return false;
    }
}

static void OpenBrowser(string targetUrl)
{
    try
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = targetUrl,
            UseShellExecute = true
        });
    }
    catch
    {
        // Ignore browser launch errors
    }
}

static string? ResolveMockDataDirectory()
{
    var candidates = new[]
    {
        Path.Combine(AppContext.BaseDirectory, "mock_data"),
        Path.Combine(Directory.GetCurrentDirectory(), "mock_data")
    };

    foreach (var dir in candidates)
    {
        if (Directory.Exists(dir)) return dir;
    }

    var current = new DirectoryInfo(Directory.GetCurrentDirectory());
    for (int i = 0; i < 4 && current != null; i++)
    {
        var probe = Path.Combine(current.FullName, "mock_data");
        if (Directory.Exists(probe)) return probe;
        current = current.Parent;
    }

    return null;
}

public partial class Program { }
