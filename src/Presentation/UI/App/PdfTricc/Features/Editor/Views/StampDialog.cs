using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Pages;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Infrastructure.Stamps;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Tạo hoặc sửa một con dấu: dấu chữ và ngày, hoặc dấu từ hình ảnh; hình bên phải là đúng con dấu sẽ đóng.</summary>
internal sealed class StampDialog
{
    private const string TextTab = "Chữ và ngày";
    private const string PictureTab = "Hình ảnh";
    private const string NewCategory = "Nhóm mới";
    private const string Sample = "Nội dung dấu";
    private const double LabelWidth = 76;
    private const int RemoveLevel = 40;

    private static readonly int[] Colors5 = [CustomStamp.Green, CustomStamp.Blue, CustomStamp.Orange, CustomStamp.Red];
    private static readonly string[] Formats = ["dd/MM/yyyy", "dd/MM/yyyy HH:mm", "HH:mm dd/MM/yyyy", "'Ngày' dd 'tháng' MM 'năm' yyyy", "dd-MM-yyyy", "MM/dd/yyyy", "yyyy-MM-dd", "HH:mm"];
    private static readonly double[] Sizes = [8, 10, 12, 14, 16, 18, 20, 24, 28, 36, 48];
    private static readonly StampShape[] Shapes = [StampShape.Circle, StampShape.Rectangle, StampShape.ArrowRight, StampShape.ArrowLeft, StampShape.NotchRight, StampShape.NotchLeft];

    private readonly StampLibrary _library;
    private readonly CustomStamp? _old;
    private readonly TaskCompletionSource<(CustomStamp Stamp, PdfPicture Picture)?> _done = new();
    private readonly SegmentedControl _tabs = new() { ItemsSource = new[] { TextTab, PictureTab } };
    private readonly VerticalStackLayout _textPart = new() { Spacing = 10 };
    private readonly VerticalStackLayout _picturePart = new() { Spacing = 10 };
    private readonly HorizontalStackLayout _shapes = new() { Spacing = 6 };
    private readonly HorizontalStackLayout _colors = new() { Spacing = 10 };
    private readonly (Select Kind, Input Text, Select Format)[] _lines;
    private readonly SearchSelect _family = new() { HeightRequest = 34 };
    private readonly Select _size;
    private readonly ShadCheckbox _italic = new() { Text = "Nghiêng" };
    private readonly ShadButton _trim = new() { Text = "Cắt, tách nền…", Variant = ButtonVariant.Outline, IsEnabled = false };
    private readonly ShadCheckbox _keep = new() { Text = "Lưu dấu để dùng lại", IsChecked = true };
    private readonly Input _name = new() { Placeholder = "Tên dấu" };
    private readonly Select _category;
    private readonly Input _newCategory = new() { Placeholder = "Tên nhóm" };
    private readonly Image _preview = new() { Aspect = Aspect.AspectFit, Margin = 14 };
    private readonly Label _error = new() { FontSize = 13, VerticalOptions = LayoutOptions.Center };
    private readonly ShadButton _accept = new();

    private StampShape _shape = StampShape.Circle;
    private int _color = CustomStamp.Green;
    private PdfPicture? _original; // hình vừa chọn, chưa cắt và tách nền
    private PdfPicture? _picture; // hình sẽ đóng
    private bool _isNewPicture;
    private int _version;
    private OverlayHandle? _handle;

    private StampDialog(StampLibrary library, IReadOnlyList<string> fonts, CustomStamp? old)
    {
        (_library, _old) = (library, old);
        var now = DateTime.Now;
        _lines = [.. Enumerable.Range(0, CustomStamp.MaxLines).Select(i => (
            FormDialog.Choice(i switch { 0 => 1, 1 => 2, _ => 0 }, "Không", "Chữ", "Ngày giờ"),
            new Input { Placeholder = i == 0 ? Sample : string.Empty },
            FormDialog.Choice(0, [.. Formats.Select(f => now.ToString(f, CultureInfo.InvariantCulture))])))];
        _size = FormDialog.Choice(0, ["Cỡ tự động", .. Sizes.Select(s => $"{s:0}")]);
        _family.ItemsSource = fonts;
        _family.SelectedItem = fonts.Contains("Segoe UI") ? "Segoe UI" : fonts.FirstOrDefault();
        _category = FormDialog.Choice(library.Categories.Count > 0 ? 0 : -1, [.. library.Categories, NewCategory]);
        if (library.Categories.Count == 0)
        {
            (_category.SelectedIndex, _newCategory.Text) = (0, StampLibrary.DefaultCategory);
        }

        if (old is not null)
        {
            Fill(old);
        }

        _tabs.SelectedItem = old?.IsPicture == true ? PictureTab : TextTab;
        _accept.Text = old is null ? "Đồng ý" : "Lưu";
        _error.SetToken(Label.TextColorProperty, ShadToken.Destructive);
    }

    /// <summary>Con dấu vừa tạo (đã lưu nếu người dùng chọn lưu) và hình để đóng; null nếu huỷ.</summary>
    /// <param name="old">Dấu cần sửa; null là tạo mới.</param>
    public static Task<(CustomStamp Stamp, PdfPicture Picture)?> ShowAsync(StampLibrary library, IReadOnlyList<string> fonts, CustomStamp? old = null) =>
        new StampDialog(library, fonts, old).RunAsync();

    private bool IsPicture => Equals(_tabs.SelectedItem, PictureTab);

    private void Fill(CustomStamp old)
    {
        (_name.Text, _shape, _color) = (old.Name, old.Shape, old.Color);
        _category.SelectedIndex = Math.Max(0, _library.Categories.ToList().IndexOf(old.Category));
        if (old.IsPicture)
        {
            return;
        }

        _family.SelectedItem = old.Family;
        _italic.IsChecked = old.Italic;
        _size.SelectedIndex = old.Size is { } size ? Array.IndexOf(Sizes, size) + 1 : 0;
        for (var i = 0; i < _lines.Length; i++)
        {
            var line = i < old.Lines.Count ? old.Lines[i] : new StampLine(StampContent.None, string.Empty);
            _lines[i].Kind.SelectedIndex = (int)line.Content;
            if (line.Content == StampContent.Date)
            {
                _lines[i].Format.SelectedIndex = Math.Max(0, Array.IndexOf(Formats, line.Value));
            }
            else
            {
                _lines[i].Text.Text = line.Value;
            }
        }
    }

    private async Task<(CustomStamp Stamp, PdfPicture Picture)?> RunAsync()
    {
        BuildTextPart();
        BuildPicturePart();
        var form = new VerticalStackLayout { Spacing = 10, Children = { _tabs, _textPart, _picturePart, new Separator() } };
        if (_old is null)
        {
            form.Children.Add(_keep);
        }

        var category = new Grid { ColumnDefinitions = [new(new GridLength(130)), new(GridLength.Star)], ColumnSpacing = 8 };
        category.Add(_category, 0);
        category.Add(_newCategory, 1);
        var (nameRow, categoryRow) = (Row("Tên", _name), Row("Nhóm", category));
        form.Children.Add(nameRow);
        form.Children.Add(categoryRow);

        var paper = new Border { Content = _preview, HeightRequest = 200, StrokeThickness = ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = 6 }, BackgroundColor = Colors.White };
        paper.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
        var side = new VerticalStackLayout { Spacing = 8, Padding = 14, VerticalOptions = LayoutOptions.Center, Children = { Shad.Text("Xem trước", 13, true), paper } };
        var sideBox = new Border { Content = side, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 } };
        sideBox.SetToken(VisualElement.BackgroundColorProperty, ShadToken.Muted);
        var body = new Grid { ColumnDefinitions = [new(GridLength.Star), new(new GridLength(270))], ColumnSpacing = 18 };
        body.Add(new ScrollView { Content = form, MaximumHeightRequest = 440 }, 0); // cửa sổ thấp vẫn thấy hàng nút
        body.Add(sideBox, 1);

        _tabs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SegmentedControl.SelectedItem))
            {
                Refresh();
            }
        };
        _keep.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShadCheckbox.IsChecked))
            {
                nameRow.IsVisible = categoryRow.IsVisible = _keep.IsChecked;
            }
        };
        _category.SelectedIndexChanged += (_, _) => _newCategory.IsVisible = Equals(_category.SelectedItem, NewCategory);
        _newCategory.IsVisible = Equals(_category.SelectedItem, NewCategory);

        if (_old is { IsPicture: true } old)
        {
            _original = _picture = await StampPictures.DrawAsync(_library, old, 1);
            _trim.IsEnabled = true;
        }

        var cancel = new ShadButton { Text = "Huỷ", Variant = ButtonVariant.Outline };
        cancel.Clicked += (_, _) => _handle?.Close();
        _accept.Clicked += (_, _) => AcceptAsync().FireAndForget();
        var footer = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 8 };
        footer.Add(_error, 0);
        footer.Add(cancel, 1);
        footer.Add(_accept, 2);
        _handle = ShadDialog.Show(body, _old is null ? "Tạo dấu mới" : "Sửa dấu", null, footer, width: 740, dismissOnOutside: false);
        if (_handle is null)
        {
            return null;
        }

        _handle.Closed += (_, _) => _done.TrySetResult(null);
        Refresh();
        return await _done.Task;
    }

    private void BuildTextPart()
    {
        BuildShapes();
        BuildColors();
        _textPart.Children.Add(Row("Khung", _shapes));
        _textPart.Children.Add(Row("Màu", _colors));
        for (var i = 0; i < _lines.Length; i++)
        {
            var (kind, text, format) = _lines[i];
            var row = new Grid { ColumnDefinitions = [new(new GridLength(110)), new(GridLength.Star)], ColumnSpacing = 8 };
            row.Add(kind, 0);
            row.Add(text, 1);
            row.Add(format, 1);
            _textPart.Children.Add(Row($"Dòng {i + 1}", row));
            kind.SelectedIndexChanged += (_, _) => Refresh();
            text.TextChanged += (_, _) => Refresh();
            format.SelectedIndexChanged += (_, _) => Refresh();
        }

        var font = new Grid { ColumnDefinitions = [new(GridLength.Star), new(new GridLength(112)), new(GridLength.Auto)], ColumnSpacing = 8 };
        font.Add(_family, 0);
        font.Add(_size, 1);
        font.Add(_italic, 2);
        _textPart.Children.Add(Row("Phông", font));
        _size.SelectedIndexChanged += (_, _) => Refresh();
        _family.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SearchSelect.SelectedItem))
            {
                Refresh();
            }
        };
        RefreshOnCheck(_italic);
    }

    private void BuildPicturePart()
    {
        var pick = new ShadButton { Text = "Chọn hình…", Variant = ButtonVariant.Outline };
        pick.Clicked += (_, _) => PickPictureAsync().FireAndForget();
        _picturePart.Children.Add(Row("Hình", new HorizontalStackLayout { Spacing = 14, Children = { pick, _trim } }));
        ToolTipProperties.SetText(_trim, "Bỏ phần giấy trắng quanh con dấu, để không che chữ bên dưới khi đóng");
        _trim.Clicked += (_, _) => TrimAsync().FireAndForget();
    }

    private void RefreshOnCheck(ShadCheckbox check) => check.PropertyChanged += (_, e) =>
    {
        if (e.PropertyName == nameof(ShadCheckbox.IsChecked))
        {
            Refresh();
        }
    };

    private async Task PickPictureAsync()
    {
        try
        {
            if (await EditorPageViewModel.PickPictureFileAsync("Chọn hình con dấu") is not { } file)
            {
                return;
            }

            // Bỏ bản nén JPEG: dấu lưu ở PNG để giữ được phần trong suốt.
            _original = _picture = await ImageFiles.LoadAsync(file.FullPath) with { Jpeg = null };
            _isNewPicture = _trim.IsEnabled = true;
            if (string.IsNullOrWhiteSpace(_name.Text))
            {
                _name.Text = System.IO.Path.GetFileNameWithoutExtension(file.FileName);
            }

            Refresh();
            await TrimAsync(); // ảnh chụp hầu như lúc nào cũng còn nền giấy: mở luôn, không cần thì bấm Huỷ
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Không đọc được hình con dấu");
            _error.Text = "Không đọc được hình này.";
        }
    }

    /// <summary>Cắt và tách nền, luôn bắt đầu từ hình gốc; huỷ thì giữ hình đang có.</summary>
    private async Task TrimAsync()
    {
        if (_original is not { } original)
        {
            return;
        }

        var level = await Task.Run(() => StampPictures.IsCutOut(original)) ? 0 : RemoveLevel;
        if (await SignatureDialog.ShowAsync(original, "Dùng hình này", level) is { } picture)
        {
            _picture = picture;
            _isNewPicture = true;
            Refresh();
        }
    }

    private void BuildShapes()
    {
        _shapes.Children.Clear();
        foreach (var shape in Shapes)
        {
            View drawing = shape switch
            {
                StampShape.Circle => new Ellipse { WidthRequest = 16, HeightRequest = 16 },
                _ => new Polygon { Points = Outline(shape) },
            };
            ((Shape)drawing).StrokeThickness = 1.4;
            ((Shape)drawing).SetTokenBrush(Shape.StrokeProperty, shape == _shape ? ShadToken.Primary : ShadToken.Foreground);
            (drawing.HorizontalOptions, drawing.VerticalOptions, drawing.InputTransparent) = (LayoutOptions.Center, LayoutOptions.Center, true);
            var box = new Border { Content = drawing, WidthRequest = 34, HeightRequest = 28, StrokeThickness = shape == _shape ? 1.5 : ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = 6 }, BackgroundColor = Colors.Transparent };
            box.SetTokenBrush(Border.StrokeProperty, shape == _shape ? ShadToken.Primary : ShadToken.Border);
            var name = shape switch
            {
                StampShape.Circle => "Hình tròn",
                StampShape.Rectangle => "Hình chữ nhật",
                StampShape.ArrowRight => "Nhọn bên phải",
                StampShape.ArrowLeft => "Nhọn bên trái",
                StampShape.NotchRight => "Mũi tên sang phải",
                _ => "Mũi tên sang trái",
            };
            ToolTipProperties.SetText(box, name);
            SemanticProperties.SetDescription(box, name);
            Shad.OnTap(box, () =>
            {
                _shape = shape;
                BuildShapes();
                Refresh();
            });
            _shapes.Children.Add(box);
        }
    }

    private static PointCollection Outline(StampShape shape)
    {
        const double w = 20, h = 13, t = 5;
        return shape switch
        {
            StampShape.ArrowRight => [new(1, 1), new(w - t, 1), new(w, h / 2), new(w - t, h), new(1, h)],
            StampShape.ArrowLeft => [new(w, 1), new(t, 1), new(1, h / 2), new(t, h), new(w, h)],
            StampShape.NotchRight => [new(1, 1), new(w - t, 1), new(w, h / 2), new(w - t, h), new(1, h), new(t + 1, h / 2)],
            StampShape.NotchLeft => [new(w, 1), new(t, 1), new(1, h / 2), new(t, h), new(w, h), new(w - t - 1, h / 2)],
            _ => [new(1, 1), new(w, 1), new(w, h), new(1, h)],
        };
    }

    private void BuildColors()
    {
        _colors.Children.Clear();
        foreach (var color in Colors5)
        {
            _colors.Children.Add(Dot(ColorPalette.Rgb(color), color == _color, "Chọn màu này", _ => Pick(color)));
        }

        var isOther = !Colors5.Contains(_color);
        var wheel = new LinearGradientBrush([new(Colors.Red, 0), new(Colors.Gold, 0.3f), new(Colors.LimeGreen, 0.5f), new(Colors.DodgerBlue, 0.75f), new(Colors.Magenta, 1)], new Point(0, 0), new Point(1, 1));
        var other = Dot(isOther ? ColorPalette.Rgb(_color) : Colors.Transparent, isOther, "Màu khác", dot =>
        {
            OverlayHandle? palette = null;
            palette = Popover.ShowAt(dot, ColorPalette.Build("Đen", value =>
            {
                palette?.Close();
                Pick(value ?? 0);
            }), ColorPalette.PanelWidth);
        });
        if (!isOther)
        {
            other.Background = wheel;
        }

        _colors.Children.Add(other);

        void Pick(int color)
        {
            _color = color;
            BuildColors();
            Refresh();
        }
    }

    private static Border Dot(Color color, bool isOn, string tip, Action<View> pick)
    {
        var dot = new Border { WidthRequest = 22, HeightRequest = 22, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 11 }, BackgroundColor = color };
        if (isOn)
        {
            var check = Shad.Icon(LucideIcons.Check, 13);
            (check.TextColor, check.HorizontalOptions, check.VerticalOptions) = (color.GetLuminosity() > 0.75 ? Colors.Black : Colors.White, LayoutOptions.Center, LayoutOptions.Center);
            dot.Content = check;
        }

        ToolTipProperties.SetText(dot, tip);
        SemanticProperties.SetDescription(dot, tip);
        Shad.OnTap(dot, () => pick(dot));
        return dot;
    }

    private static Grid Row(string label, View input)
    {
        var row = new Grid { ColumnDefinitions = [new(new GridLength(LabelWidth)), new(GridLength.Star)] };
        row.Add(new Label { Text = label, FontSize = 13, VerticalOptions = LayoutOptions.Center }, 0);
        row.Add(input, 1);
        return row;
    }

    private CustomStamp Read(bool sample)
    {
        var lines = _lines.Select((l, i) => (StampContent)Math.Max(0, l.Kind.SelectedIndex) switch
        {
            StampContent.Date => new StampLine(StampContent.Date, Formats[Math.Max(0, l.Format.SelectedIndex)]),
            StampContent.Text => new StampLine(StampContent.Text, sample && i == 0 && string.IsNullOrWhiteSpace(l.Text.Text) ? Sample : l.Text.Text?.Trim() ?? string.Empty),
            _ => new StampLine(StampContent.None, string.Empty),
        }).ToList();
        var stamp = _old ?? new CustomStamp();
        return stamp with
        {
            IsPicture = IsPicture,
            Shape = _shape,
            Color = _color,
            Family = _family.SelectedItem ?? stamp.Family,
            Italic = _italic.IsChecked,
            Size = _size.SelectedIndex > 0 ? Sizes[_size.SelectedIndex - 1] : null,
            Lines = lines,
        };
    }

    private Task<PdfPicture?> DrawAsync(CustomStamp stamp, double scale)
    {
        return stamp.IsPicture ? Task.FromResult(_picture) : Task.Run<PdfPicture?>(() => StampRenderer.Draw(stamp, DateTime.Now, scale));
    }

    private void Refresh()
    {
        (_textPart.IsVisible, _picturePart.IsVisible) = (!IsPicture, IsPicture);
        foreach (var (kind, text, format) in _lines)
        {
            format.IsVisible = kind.SelectedIndex == (int)StampContent.Date;
            text.IsVisible = !format.IsVisible;
            text.IsEnabled = kind.SelectedIndex == (int)StampContent.Text;
        }

        _error.Text = string.Empty;
        ShowPreviewAsync(++_version).FireAndForget();
    }

    private async Task ShowPreviewAsync(int mine)
    {
        try
        {
            await Task.Delay(60); // đang gõ: chỉ vẽ lần cuối
            if (mine != _version)
            {
                return;
            }

            var picture = await DrawAsync(Read(sample: true), StampRenderer.PreviewScale);
            var image = picture is null ? null : await StampPictures.ToImageAsync(picture);
            if (mine == _version)
            {
                _preview.Source = image;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Không vẽ được hình xem trước của con dấu");
        }
    }

    private async Task AcceptAsync()
    {
        var stamp = Read(sample: false);
        if (stamp.IsPicture ? _picture is null : stamp.Texts(DateTime.Now).Count == 0)
        {
            _error.Text = stamp.IsPicture ? "Chưa chọn hình." : "Hãy gõ nội dung cho dấu.";
            return;
        }

        _accept.IsEnabled = false;
        try
        {
            var picture = (await DrawAsync(stamp, StampRenderer.PrintScale))!;
            if (_old is not null || _keep.IsChecked)
            {
                var category = Equals(_category.SelectedItem, NewCategory) ? _newCategory.Text ?? string.Empty : _category.SelectedItem as string ?? string.Empty;
                var name = _name.Text?.Trim() is { Length: > 0 } typed ? typed : stamp.IsPicture ? "Dấu hình ảnh" : stamp.Texts(DateTime.Now)[0];
                stamp = stamp with { Name = name, Category = category };
                var png = stamp.IsPicture && (_isNewPicture || _old?.IsPicture != true) ? await ImageFiles.ToPngAsync(picture) : null;
                _library.Save(stamp, png);
            }

            _done.TrySetResult((stamp, picture));
            _handle?.Close();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Không lưu được con dấu");
            _error.Text = "Không lưu được dấu. Hãy thử lại.";
            _accept.IsEnabled = true;
        }
    }
}
