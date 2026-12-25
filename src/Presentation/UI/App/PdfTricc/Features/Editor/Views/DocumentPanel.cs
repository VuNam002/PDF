using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Application.Common.Models;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Khung bên trái: mục lục, danh sách ghi chú hoặc file đính kèm. Đọc lại mỗi khi mở khung hoặc nội dung file đổi.</summary>
internal sealed class DocumentPanel : ContentView
{
    private const int Batch = 80; // danh sách dài thì tạo dần khi cuộn tới

    private readonly EditorPageViewModel _viewModel;
    private readonly Label _title = new() { FontSize = 14, FontFamily = ShadTheme.FontSemibold, VerticalOptions = LayoutOptions.Center };
    private readonly RibbonButton _add;
    private readonly VerticalStackLayout _list = new() { Padding = new Thickness(6, 0, 10, 8) };
    private readonly ScrollView _scroll;
    private IReadOnlyList<Func<View>> _rows = [];
    private int _made;
    private int _reading;

    public DocumentPanel(EditorPageViewModel viewModel)
    {
        _viewModel = viewModel;
        WidthRequest = 260;
        _add = Button(LucideIcons.MessageSquarePlus, "Thêm ghi chú: bấm vào chỗ cần đặt trên trang", () => viewModel.ChooseToolCommand.Execute(EditorTool.Note));
        var close = Button(LucideIcons.X, "Đóng khung này", () => viewModel.Side = SidePanel.None);
        var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)], Padding = new Thickness(14, 8, 6, 4), HeightRequest = 44 };
        top.Add(_title, 0);
        top.Add(_add, 1);
        top.Add(close, 2);
        _scroll = new ScrollView { Content = _list };
        _scroll.Scrolled += (_, e) =>
        {
            if (_made < _rows.Count && e.ScrollY + _scroll.Height > _list.Height - 200)
            {
                MakeRows();
            }
        };
        var grid = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        grid.Add(top, 0, 0);
        grid.Add(_scroll, 0, 1);
        Content = grid;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorPageViewModel.Side) or nameof(EditorPageViewModel.Document) or nameof(EditorPageViewModel.ContentVersion) or nameof(EditorPageViewModel.CanEdit))
            {
                ReloadAsync().FireAndForget();
            }
        };
    }

    private static RibbonButton Button(string icon, string tip, Action run)
    {
        var button = new RibbonButton { Icon = icon, WidthRequest = 28, HeightRequest = 28, Padding = 0 };
        ToolTipProperties.SetText(button, tip);
        button.Clicked += (_, _) => run();
        return button;
    }

    private async Task ReloadAsync()
    {
        var turn = ++_reading;
        await Task.Delay(50); // nhiều thay đổi liền nhau thì chỉ đọc một lần, sau khi file mới đã nạp xong
        if (turn != _reading || _viewModel.Document is not { } document || _viewModel.Side is not (SidePanel.Outline or SidePanel.Notes or SidePanel.Files))
        {
            return;
        }

        var side = _viewModel.Side;
        _title.Text = side switch { SidePanel.Outline => "Mục lục", SidePanel.Notes => "Ghi chú", _ => "File đính kèm" };
        _add.IsVisible = side == SidePanel.Notes && _viewModel.CanEdit;
        List<Func<View>> rows;
        string empty;
        try
        {
            switch (side)
            {
                case SidePanel.Outline:
                    rows = [.. (await document.ReadOutlineAsync()).Select(i => (Func<View>)(() => OutlineRow(i)))];
                    empty = "File này không có mục lục.";
                    break;
                case SidePanel.Notes:
                    rows = [.. (await _viewModel.ReadAllNotesAsync(() => turn != _reading)).Select(n => (Func<View>)(() => NoteRow(n.Page, n.Note)))];
                    empty = "Chưa có ghi chú nào.";
                    break;
                default:
                    rows = [.. (await document.ReadAttachmentsAsync()).Select(f => (Func<View>)(() => FileRow(f)))];
                    empty = "File này không có file đính kèm.";
                    break;
            }
        }
        catch (ObjectDisposedException)
        {
            return; // file vừa bị đóng trong lúc đọc
        }

        if (turn != _reading)
        {
            return;
        }

        if (side != SidePanel.Outline && rows.Count > 0)
        {
            _title.Text += $" ({rows.Count})";
        }

        _rows = rows;
        _made = 0;
        _list.Children.Clear();
        if (rows.Count == 0)
        {
            _list.Children.Add(Text(empty, 13, ShadToken.MutedForeground, new Thickness(8, 6)));
        }

        MakeRows();
    }

    private void MakeRows()
    {
        foreach (var make in _rows.Skip(_made).Take(Batch))
        {
            _list.Children.Add(make());
        }

        _made = Math.Min(_rows.Count, _made + Batch);
    }

    private View OutlineRow(PdfOutlineItem item)
    {
        var line = Columns(Text(item.Title.Length == 0 ? "(không tên)" : item.Title, 13, ShadToken.Foreground, new Thickness(Math.Min(item.Level, 8) * 14, 0, 0, 0)),
            Text(item.Page is { } number ? $"{number + 1}" : string.Empty, 12, ShadToken.MutedForeground));
        if (item.Page is not { } page)
        {
            line.Opacity = 0.5;
            return Row(line, null, "Mục này không dẫn tới trang nào");
        }

        return Row(line, () => _viewModel.JumpToAsync(page).FireAndForget());
    }

    private View NoteRow(int page, PdfNote note)
    {
        var text = Text(string.IsNullOrWhiteSpace(note.Text) ? "(ghi chú trống)" : note.Text.Trim(), 13, ShadToken.Foreground);
        text.MaxLines = 4;
        var words = new VerticalStackLayout { Spacing = 2, Children = { Text($"Trang {page + 1}", 12, ShadToken.MutedForeground), text } };
        var remove = Button(LucideIcons.Trash2, "Xoá ghi chú (Ctrl+Z để lấy lại)", () => _viewModel.DeleteNoteAsync(page, note).FireAndForget());
        remove.VerticalOptions = LayoutOptions.Start;
        remove.IsVisible = note.CanChange && _viewModel.CanEdit;
        return Row(Columns(words, remove), () => _viewModel.JumpToAsync(page).FireAndForget());
    }

    private View FileRow(PdfAttachment file)
    {
        var size = file.Size < 1_000_000 ? $"{file.Size / 1000.0:0.#} KB" : $"{file.Size / 1_000_000.0:0.##} MB";
        var words = new VerticalStackLayout { Spacing = 2, Children = { Text(file.Name.Length == 0 ? "(không tên)" : file.Name, 13, ShadToken.Foreground), Text(size, 12, ShadToken.MutedForeground) } };
        void Save() => _viewModel.SaveAttachmentAsync(file).FireAndForget();
        return Row(Columns(words, Button(LucideIcons.ArrowDownToLine, "Lưu ra thư mục", Save)), null);
    }

    private static Label Text(string text, double size, ShadToken color, Thickness margin = default)
    {
        var label = new Label { Text = text, FontSize = size, Margin = margin, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.WordWrap };
        label.SetToken(Label.TextColorProperty, color);
        return label;
    }

    private static Grid Columns(View left, View right)
    {
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        grid.Add(left, 0);
        grid.Add(right, 1);
        return grid;
    }

    private static Border Row(View content, Action? tap, string? tip = null)
    {
        var row = new Border { Content = content, Padding = new Thickness(8, 7), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 6 }, BackgroundColor = Colors.Transparent };
        if (tip is not null)
        {
            ToolTipProperties.SetText(row, tip);
        }

        if (tap is null)
        {
            return row;
        }

        var press = new TapGestureRecognizer();
        press.Tapped += (_, _) => tap();
        row.GestureRecognizers.Add(press);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => row.SetToken(BackgroundColorProperty, ShadToken.Hover);
        pointer.PointerExited += (_, _) => row.SetTransparent(BackgroundColorProperty);
        row.GestureRecognizers.Add(pointer);
        return row;
    }
}
