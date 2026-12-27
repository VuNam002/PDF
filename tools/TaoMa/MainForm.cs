using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using PdfTricc.Shared.Licensing;

namespace PdfTricc.TaoMa;

/// <summary>Dán mã máy của khách, chọn thời hạn, lấy mã kích hoạt. Mỗi mã đã tạo được ghi vào một file CSV mở bằng Excel.</summary>
internal sealed class MainForm : Form
{
    private static readonly (string Text, Func<DateOnly, DateOnly?> Until)[] Terms =
    [
        ("1 tháng", d => d.AddMonths(1)),
        ("6 tháng", d => d.AddMonths(6)),
        ("1 năm", d => d.AddYears(1)),
        ("2 năm", d => d.AddYears(2)),
        ("Vĩnh viễn", _ => null),
    ];

    private static readonly string LogPath = Path.Combine(KeyFile.Folder, "ma-da-cap.csv");

    private readonly ECDsa _key;
    private readonly TextBox _customer = new() { PlaceholderText = "Tên hoặc số điện thoại, để bạn nhớ" };
    private readonly TextBox _machine = new() { PlaceholderText = "XXXX-XXXX-XXXX", CharacterCasing = CharacterCasing.Upper };
    private readonly ComboBox _term = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _code = new() { ReadOnly = true, Multiline = true, Height = 110, BackColor = Color.White };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(460, 0), Margin = new Padding(3, 8, 3, 0) };

    public MainForm(ECDsa key)
    {
        _key = key;
        Text = "Tạo mã N_PDF";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        Font = new Font("Segoe UI", 10);
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(20);

        _term.Items.AddRange([.. Terms.Select(t => t.Text)]);
        _term.SelectedIndex = 2;
        _code.Font = new Font("Consolas", 10);

        var create = new Button
        {
            Text = "Tạo mã và chép",
            Height = 40,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0x02, 0x65, 0xDC),
            ForeColor = Color.White,
            Margin = new Padding(3, 14, 3, 14),
        };
        create.FlatAppearance.BorderSize = 0;
        create.Click += (_, _) => CreateCode();
        AcceptButton = create;

        var folder = new LinkLabel { Text = "Mở thư mục khoá và danh sách mã đã cấp", AutoSize = true, Margin = new Padding(3, 14, 3, 0) };
        folder.LinkClicked += (_, _) => Process.Start(new ProcessStartInfo(KeyFile.Folder) { UseShellExecute = true });

        var rows = new TableLayoutPanel { AutoSize = true, ColumnCount = 1 };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 470));
        foreach (var control in new Control[] { Caption("Khách hàng"), _customer, Caption("Mã máy khách gửi"), _machine, Caption("Thời hạn"), _term, create, Caption("Mã kích hoạt"), _code, _status, folder })
        {
            if (control is not (Label or LinkLabel))
            {
                control.Dock = DockStyle.Fill;
            }

            rows.Controls.Add(control);
        }

        Controls.Add(rows);
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 8, 3, 2) };

    private void CreateCode()
    {
        _code.Clear();
        if (LicenseCode.ReadMachine(_machine.Text) is not { } machine)
        {
            Say("Mã máy chưa đúng: phải đủ 12 chữ và số, dạng XXXX-XXXX-XXXX.", isError: true);
            _machine.Focus();
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Now);
        var until = Terms[_term.SelectedIndex].Until(today);
        var code = new LicenseCode(machine, today, until).ToText(_key);
        _code.Text = code;
        var term = until is { } day ? $"dùng tới {day:dd/MM/yyyy}" : "dùng vĩnh viễn";
        try
        {
            Record(LicenseCode.MachineText(machine), today, until, code);
            Clipboard.SetText(code);
            Say($"Đã chép mã, {term}. Dán gửi cho khách.", isError: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"Mã dùng được ({term}) nhưng chưa ghi vào danh sách. Hãy đóng file ma-da-cap.csv trong Excel rồi tạo lại.", isError: true);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Say($"Mã dùng được ({term}) nhưng chưa chép được. Hãy bôi đen mã ở trên rồi bấm Ctrl+C.", isError: true);
        }
    }

    private void Record(string machine, DateOnly issued, DateOnly? until, string code)
    {
        if (!File.Exists(LogPath))
        {
            File.WriteAllText(LogPath, "Ngày cấp,Khách hàng,Mã máy,Hết hạn,Mã kích hoạt\r\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        File.AppendAllText(LogPath, $"{issued:dd/MM/yyyy},{Cell(_customer.Text)},{machine},{(until is { } day ? day.ToString("dd/MM/yyyy") : "Vĩnh viễn")},{code}\r\n");
    }

    // Dấu = + - @ ở đầu ô thì Excel hiểu là công thức.
    private static string Cell(string text)
    {
        text = text.Trim();
        return $"\"{(text.Length > 0 && "=+-@".Contains(text[0]) ? "'" : string.Empty)}{text.Replace("\"", "\"\"")}\"";
    }

    private void Say(string text, bool isError)
    {
        _status.Text = text;
        _status.ForeColor = isError ? Color.FromArgb(0xD7, 0x37, 0x3F) : Color.FromArgb(0x0B, 0x7A, 0x55);
    }
}
