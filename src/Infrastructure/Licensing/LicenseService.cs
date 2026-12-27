using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Shared.Licensing;

namespace PdfTricc.Infrastructure.Licensing;

/// <summary>Quy tắc dùng thử, kích hoạt và hết hạn. Ngày tính theo giờ máy, không cần mạng.</summary>
public sealed class LicenseService : ILicenseService
{
    private const int TrialDays = 14;

    private readonly object _gate = new();
    private readonly IDateTime _clock;
    private readonly LicenseStore _store;
    private readonly ulong _machine;
    private LicenseRecord _record;
    private LicenseCode? _license;

    /// <param name="file">File giữ thông tin bản quyền.</param>
    /// <param name="registryKey">Bản thứ hai, trong HKEY_CURRENT_USER.</param>
    public LicenseService(IDateTime clock, string file, string registryKey)
    {
        _clock = clock;
        _machine = ReadMachine();
        _store = new LicenseStore(file, registryKey, _machine);
        var today = DateOnly.FromDateTime(clock.Now);
        _record = _store.Load() ?? new LicenseRecord(today, today, string.Empty);
        _license = ReadOwn(_record.Code);
        _record = _record with
        {
            // Lần đầu chạy với giờ máy ở tương lai rồi chỉnh lại: không được dùng thử tới tận ngày đó.
            Started = _record.Started < today ? _record.Started : today,
            LastSeen = Later(today, _record.LastSeen),
        };
        _store.Save(_record);
    }

    public event EventHandler? Changed;

    public string MachineCode => LicenseCode.MachineText(_machine);

    public bool CanUse => State.Kind != LicenseKind.Expired;

    public LicenseState State
    {
        get
        {
            lock (_gate)
            {
                var today = Today();
                if (_license is { } license && (license.Expires is null || license.Expires >= today))
                {
                    return Until(LicenseKind.Licensed, license.Expires, today);
                }

                // Mã hết hạn thì thôi, không quay lại dùng thử.
                if (_license is null && today.DayNumber - _record.Started.DayNumber < TrialDays)
                {
                    return Until(LicenseKind.Trial, _record.Started.AddDays(TrialDays - 1), today);
                }

                return new LicenseState(LicenseKind.Expired, _license?.Expires, 0);
            }
        }
    }

    public ActivationResult Activate(string code)
    {
        if (LicenseCode.Read(code) is not { } license)
        {
            return ActivationResult.Invalid;
        }

        if (license.Machine != _machine)
        {
            return ActivationResult.OtherMachine;
        }

        lock (_gate)
        {
            var today = Today();
            var isNew = _license is null || license.Issued > _license.Issued;
            if (isNew)
            {
                // Giờ máy từng bị chỉnh nhầm tới tương lai: mã mới cấp cho mốc ngày đúng, nên bỏ mốc cũ.
                today = Later(DateOnly.FromDateTime(_clock.Now), license.Issued);
            }

            if (license.Expires < today)
            {
                return ActivationResult.Expired;
            }

            _license = license;
            _record = _record with { LastSeen = today, Code = code.ReplaceLineEndings(string.Empty).Replace("|", string.Empty).Trim() };
            _store.Save(_record);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return ActivationResult.Success;
    }

    private static LicenseState Until(LicenseKind kind, DateOnly? last, DateOnly today) =>
        new(kind, last, last is { } day ? day.DayNumber - today.DayNumber + 1 : 0);

    // Ngày của máy, nhưng không bao giờ lùi lại trước ngày đã từng thấy.
    private DateOnly Today()
    {
        var today = DateOnly.FromDateTime(_clock.Now);
        if (today > _record.LastSeen) // app để mở qua đêm
        {
            _record = _record with { LastSeen = today };
            _store.Save(_record);
        }

        return Later(today, _record.LastSeen);
    }

    private static DateOnly Later(DateOnly a, DateOnly b) => a > b ? a : b;

    private LicenseCode? ReadOwn(string code) => code.Length > 0 && LicenseCode.Read(code) is { } license && license.Machine == _machine ? license : null;

    // Mã này Windows tạo lúc cài, chỉ đổi khi cài lại Windows. Băm ra để không lộ mã thật; lấy 60 bit cho đủ ngắn mà đọc được.
    private static ulong ReadMachine()
    {
        var id = string.Empty;
        if (OperatingSystem.IsWindows())
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            id = key?.GetValue("MachineGuid") as string ?? string.Empty;
        }

        if (id.Length == 0)
        {
            id = Environment.MachineName;
        }

        return BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes($"N_PDF/may/{id}"))) >> 4;
    }
}
