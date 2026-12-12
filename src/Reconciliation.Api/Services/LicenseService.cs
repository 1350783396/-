using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Reconciliation.Api.Models;

namespace Reconciliation.Api.Services;

public class LicenseService
{
    public const int MaxFreeTrials = 3;

    // Must match scripts/keygen.py SECRET_KEY
    internal const string HmacSecret = "ECOM-RECON-2026-HMAC-SECRET-KEY-V1";

    private readonly string _storagePath;
    private readonly object _lock = new();
    private LicenseState _state;

    public LicenseService(string? storagePath = null)
    {
        var baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EcommerceReconciliation");
        Directory.CreateDirectory(baseDir);
        _storagePath = storagePath ?? Path.Combine(baseDir, "license.json");
        _state = LoadState();
    }

    public string GetMachineCode()
    {
        var mac = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetPhysicalAddress().GetAddressBytes().Length > 0)
            .Select(n => BitConverter.ToString(n.GetPhysicalAddress().GetAddressBytes()))
            .OrderBy(s => s, StringComparer.Ordinal)
            .FirstOrDefault() ?? "NO-MAC";

        var raw = $"{Environment.MachineName}|{Environment.UserName}|{Environment.OSVersion.Platform}|{Environment.ProcessorCount}|{mac}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        var hex = Convert.ToHexString(hash)[..16];
        return $"{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }

    public string ComputeExpectedKey(string machineCode)
    {
        var normalized = NormalizeMachineCode(machineCode);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(HmacSecret));
        var sig = hmac.ComputeHash(Encoding.UTF8.GetBytes($"RECON-PRO|{normalized}"));
        var hex = Convert.ToHexString(sig)[..20];
        return $"PRO-{hex[..5]}-{hex[5..10]}-{hex[10..15]}-{hex[15..20]}";
    }

    public bool VerifyKey(string machineCode, string licenseKey)
    {
        if (string.IsNullOrWhiteSpace(licenseKey))
        {
            return false;
        }

        var expected = ComputeExpectedKey(machineCode);
        var actualBytes = Encoding.UTF8.GetBytes(licenseKey.Trim().ToUpperInvariant());
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        return CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }

    public LicenseStatusResponse GetStatus()
    {
        lock (_lock)
        {
            var machineCode = GetMachineCode();
            var isActivated = !string.IsNullOrWhiteSpace(_state.LicenseKey) && VerifyKey(machineCode, _state.LicenseKey);
            var remaining = isActivated ? int.MaxValue : Math.Max(0, MaxFreeTrials - _state.TrialUsed);

            return new LicenseStatusResponse
            {
                MachineCode = machineCode,
                IsActivated = isActivated,
                TrialUsed = _state.TrialUsed,
                TrialLimit = MaxFreeTrials,
                TrialRemaining = isActivated ? MaxFreeTrials : remaining,
                ActivatedAt = isActivated ? _state.ActivatedAt : null,
                Message = isActivated
                    ? "已激活专业版，可无限次使用对账与导出功能。"
                    : remaining > 0
                        ? $"未激活，当前剩余免费试算次数：{remaining}/{MaxFreeTrials} 次。"
                        : "免费试算次数已用完（3/3），请输入离线激活卡密继续使用。"
            };
        }
    }

    public (bool Allowed, LicenseStatusResponse Status) TryConsumeTrialOrCheckLicense()
    {
        lock (_lock)
        {
            var machineCode = GetMachineCode();
            if (!string.IsNullOrWhiteSpace(_state.LicenseKey) && VerifyKey(machineCode, _state.LicenseKey))
            {
                return (true, GetStatus());
            }

            if (_state.TrialUsed >= MaxFreeTrials)
            {
                return (false, GetStatus());
            }

            _state.TrialUsed++;
            SaveState();
            return (true, GetStatus());
        }
    }

    public (bool Success, LicenseStatusResponse Status) Activate(string licenseKey)
    {
        lock (_lock)
        {
            var machineCode = GetMachineCode();
            if (!VerifyKey(machineCode, licenseKey))
            {
                var status = GetStatus();
                status.Message = "卡密校验失败：请确认卡密与当前机器码匹配。";
                return (false, status);
            }

            _state.LicenseKey = licenseKey.Trim().ToUpperInvariant();
            _state.ActivatedAt = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'");
            SaveState();

            var updated = GetStatus();
            updated.Message = "离线激活成功！已解锁全部无限次对账与导出权限。";
            return (true, updated);
        }
    }

    private static string NormalizeMachineCode(string code)
    {
        return code.Trim().ToUpperInvariant();
    }

    private LicenseState LoadState()
    {
        try
        {
            if (File.Exists(_storagePath))
            {
                var json = File.ReadAllText(_storagePath);
                return JsonSerializer.Deserialize<LicenseState>(json) ?? new LicenseState();
            }
        }
        catch
        {
            // Corrupted state resets safely to unactivated
        }

        return new LicenseState();
    }

    private void SaveState()
    {
        var dir = Path.GetDirectoryName(_storagePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        var json = JsonSerializer.Serialize(_state, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_storagePath, json);
    }

    private sealed class LicenseState
    {
        public string? LicenseKey { get; set; }
        public int TrialUsed { get; set; }
        public string? ActivatedAt { get; set; }
    }
}
