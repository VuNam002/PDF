using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace PdfTricc.Infrastructure.Licensing;

/// <param name="Started">Ngày bắt đầu dùng thử.</param>
/// <param name="LastSeen">Ngày muộn nhất từng chạy app: chỉnh lùi giờ máy không làm hạn dùng dài ra.</param>
internal sealed record LicenseRecord(DateOnly Started, DateOnly LastSeen, string Code);
internal sealed class LicenseStore(string file, string registryKey, ulong machine)
{
    private const string ValueName = "State";

    private readonly byte[] _secret = SHA256.HashData(Encoding.UTF8.GetBytes($"N_PDF/ban-quyen/{machine:X16}"));
    public LicenseRecord? Load()
    {
        string?[] copies = [Try(() => File.Exists(file) ? File.ReadAllText(file) : null), Try(ReadRegistry)];
        var records = copies.Select(Parse).OfType<LicenseRecord>().ToList();
        if (records.Count == 0)
        {
            return copies.All(string.IsNullOrWhiteSpace) ? null : new LicenseRecord(DateOnly.MinValue, DateOnly.MinValue, string.Empty);
        }

        return new LicenseRecord(records.Min(r => r.Started), records.Max(r => r.LastSeen), records.Select(r => r.Code).FirstOrDefault(c => c.Length > 0) ?? string.Empty);
    }

    public void Save(LicenseRecord record)
    {
        var text = Format(record);
        Try(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
            return text;
        });
        Try(() =>
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Registry.CurrentUser.CreateSubKey(registryKey);
                key.SetValue(ValueName, text);
            }

            return text;
        });
    }

    private string? ReadRegistry()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var key = Registry.CurrentUser.OpenSubKey(registryKey);
        return key?.GetValue(ValueName) as string;
    }

    private string Format(LicenseRecord record)
    {
        var body = $"{record.Started:yyyyMMdd}|{record.LastSeen:yyyyMMdd}|{record.Code}";
        return $"{body}|{Sign(body)}";
    }

    private LicenseRecord? Parse(string? text)
    {
        if (text?.Split('|') is not [var started, var seen, var code, var mark]
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign($"{started}|{seen}|{code}")), Encoding.ASCII.GetBytes(mark.Trim()))
            || !DateOnly.TryParseExact(started, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(seen, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last))
        {
            return null;
        }

        return new LicenseRecord(from, last, code);
    }

    private string Sign(string body) => Convert.ToHexString(HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes(body)));

    private static string? Try(Func<string?> work)
    {
        try
        {
            return work();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
