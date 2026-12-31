using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public enum SheetSide
{
    Right,
    Left,
    Top,
    Bottom
}

public static class ShadDialog
{
    public static OverlayHandle? Show(View? body, string? title = null, string? description = null, View? footer = null, double width = 512, bool dismissOnOutside = true)
    {
        OverlayHandle? handle = null;
        var panel = BuildPanel(body, title, description, footer, () => handle?.Close(), width, showClose: true);
        handle = ShadOverlay.Show(panel, new OverlayOptions { Placement = OverlayPlacement.Center, Backdrop = true, DismissOnOutside = dismissOnOutside });
        return handle;
    }

    /// <summary>Xem một ảnh ở giữa cửa sổ, vừa khung; ảnh lớn hơn khung thì bấm vào để xem cỡ thật rồi cuộn. Esc, dấu X hoặc bấm ra ngoài là đóng.</summary>
    /// <param name="size">Cỡ thật của ảnh, tính theo đơn vị của màn hình.</param>
    public static OverlayHandle? ShowPicture(ImageSource source, Size size, string title)
    {
        if (ShadOverlay.GetHost() is not { Width: > 0 } host || size.IsZero)
        {
            return null;
        }

        const double edge = 16, head = 32;
        var (widest, tallest) = (Math.Max(200, (host.Width * 0.9) - (edge * 2)), Math.Max(150, (host.Height * 0.9) - (edge * 3) - head));
        var fit = Math.Min(1, Math.Min(widest / size.Width, tallest / size.Height));
        var picture = new Image { Source = source, Aspect = Aspect.AspectFit, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        var view = new ScrollView { Content = picture, Orientation = ScrollOrientation.Both, HorizontalOptions = LayoutOptions.Center };
        var isFull = false;
        void Resize()
        {
            var scale = isFull ? 1 : fit;
            (picture.WidthRequest, picture.HeightRequest) = (size.Width * scale, size.Height * scale);
            (view.WidthRequest, view.HeightRequest) = (Math.Min(widest, size.Width * scale), Math.Min(tallest, size.Height * scale));
        }

        Resize();
        var name = Shad.Text(title, 14, true);
        (name.LineBreakMode, name.MaxLines, name.VerticalOptions) = (LineBreakMode.MiddleTruncation, 1, LayoutOptions.Center);
        name.Margin = new Thickness(0, 0, 40, 0);
        if (fit < 1)
        {
            Shad.OnTap(picture, () =>
            {
                isFull = !isFull;
                Resize();
            });
            ToolTipProperties.SetText(picture, "Bấm để xem cỡ thật hoặc thu lại");
        }

        OverlayHandle? handle = null;
        var close = CloseButton(() => handle?.Close());
        (close.Margin, close.VerticalOptions) = (Thickness.Zero, LayoutOptions.Center);
        var grid = new Grid { RowDefinitions = [new(new GridLength(head)), new(GridLength.Auto)], RowSpacing = edge / 2, MinimumWidthRequest = 280 };
        grid.Add(name, 0, 0);
        grid.Add(close, 0, 0);
        grid.Add(view, 0, 1);
        handle = ShadOverlay.Show(Shad.Surface(grid, ShadToken.Background, 12, new Thickness(edge, edge / 2, edge, edge)), new OverlayOptions { Placement = OverlayPlacement.Center, Backdrop = true });
        return _question = handle;
    }

    private static OverlayHandle? _question;

    /// <summary>Phím Esc: đóng câu hỏi đang hiện như bấm Huỷ. false là không có câu hỏi nào.</summary>
    public static bool CancelQuestion()
    {
        if (_question is not { IsOpen: true } open)
        {
            return false;
        }

        open.Close();
        return true;
    }

    public static async Task<bool> ConfirmAsync(string title, string description, string actionText = "Tiếp tục", string cancelText = "Huỷ", bool destructive = false, (string Icon, Color Color)? icon = null) =>
        await AskAsync(title, description, icon ?? (destructive ? (LucideIcons.Trash2, ShadcnColors.Destructive) : null), (actionText, destructive ? ButtonVariant.Destructive : ButtonVariant.Default), (cancelText, ButtonVariant.Outline)) == 0;

    /// <summary>Xin phép làm một việc: việc đó nằm trong khung riêng để đọc kỹ trước khi bấm.</summary>
    public static async Task<bool> AllowAsync(string title, string action, (string Icon, Color Color) icon) =>
        await AskAsync(title, null, icon, Quote(action), ("Cho phép", ButtonVariant.Default), ("Từ chối", ButtonVariant.Outline)) == 0;

    /// <summary>
    /// Câu hỏi ngắn: biểu tượng, chữ, rồi các nút ở góc dưới phải. Enter là nút đầu (nút xoá, ghi đè thì phải tự bấm).
    /// Trả về số thứ tự nút đã bấm, -1 khi đóng bằng Esc.
    /// </summary>
    public static Task<int> AskAsync(string title, string? description, (string Icon, Color Color)? icon, params (string Text, ButtonVariant Variant)[] buttons) =>
        AskAsync(title, description, icon, null, buttons);

    private static async Task<int> AskAsync(string title, string? description, (string Icon, Color Color)? icon, View? body, params (string Text, ButtonVariant Variant)[] buttons)
    {
        var result = new TaskCompletionSource<int>();
        OverlayHandle? handle = null;
        var row = buttons.Select((b, i) =>
        {
            var button = new ShadButton { Text = b.Text, Variant = b.Variant };
            button.Clicked += (_, _) =>
            {
                result.TrySetResult(i);
                handle?.Close();
            };
            return button;
        }).ToArray();
        if (row[0].Variant != ButtonVariant.Destructive)
        {
            row[0].Loaded += (_, _) => row[0].Focus();
        }

        handle = ShowMessage(title, description, icon, body, row);
        if (handle is null)
        {
            return -1;
        }

        handle.Closed += (_, _) => result.TrySetResult(-1);
        return await result.Task;
    }

    /// <summary>Hộp thoại nhỏ: biểu tượng, tiêu đề, một câu ngắn, có thể thêm ô nhập, và các nút. Esc là đóng.</summary>
    public static OverlayHandle? ShowMessage(string title, string? description, (string Icon, Color Color)? icon, View? body, params ShadButton[] buttons)
    {
        // Nút chính nằm ngoài cùng bên phải, các nút còn lại lùi dần sang trái.
        var footer = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.End, Margin = new Thickness(24, 0, 24, 20) };
        foreach (var button in buttons.Reverse())
        {
            button.CornerRadius = 8;
            button.Padding = new Thickness(18, 8);
            button.MinimumWidthRequest = 92;
            footer.Children.Add(button);
        }

        var words = new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { Shad.Text(title, 18, true) } };
        if (!string.IsNullOrWhiteSpace(description))
        {
            var label = Shad.Text(description, 14, false, ShadToken.MutedForeground);
            label.LineHeight = 1.3;
            words.Children.Add(label);
        }

        if (body is not null)
        {
            body.Margin = new Thickness(0, 8, 0, 0);
            words.Children.Add(body);
        }

        var top = new Grid
        {
            Padding = new Thickness(24, 24, 24, 22),
            ColumnSpacing = 16,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
        };
        top.Add(words, 1);
        if (icon is { } picture)
        {
            top.Add(MessageIcon(picture.Icon, picture.Color));
        }
        else
        {
            top.ColumnSpacing = 0;
        }

        var panel = Shad.Surface(new VerticalStackLayout { Children = { top, footer } }, ShadToken.Card, 16, new Thickness(0));
        panel.WidthRequest = 440;
        return _question = ShadOverlay.Show(panel, new OverlayOptions { Placement = OverlayPlacement.Center, Backdrop = true, DismissOnOutside = false });
    }

    /// <summary>Biểu tượng giữa hai vòng tròn cùng màu nhạt dần ra ngoài; tên file ảnh thì hiện nguyên ảnh.</summary>
    private static View MessageIcon(string icon, Color color)
    {
        const double size = 48;
        if (icon.Contains('.'))
        {
            return new Image { Source = icon, WidthRequest = size, HeightRequest = size, VerticalOptions = LayoutOptions.Start };
        }

        var glyph = Shad.Icon(icon, 18);
        glyph.TextColor = color;
        var ring = Circle(size, 0.10f, Circle(36, 0.16f, glyph));
        ring.VerticalOptions = LayoutOptions.Start;
        return ring;

        Border Circle(double across, float strength, View content) => new()
        {
            WidthRequest = across,
            HeightRequest = across,
            Padding = 0,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = across / 2 },
            BackgroundColor = color.WithAlpha(strength),
            Content = content,
        };
    }

    /// <summary>Khung nền nhạt nêu rõ việc sắp làm, đặt dưới tiêu đề câu hỏi.</summary>
    private static Border Quote(string text)
    {
        var label = Shad.Text(text);
        label.LineHeight = 1.3;
        var box = new Border { Content = label, Padding = new Thickness(12, 10), StrokeThickness = 0, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 } };
        box.SetToken(VisualElement.BackgroundColorProperty, ShadToken.Muted);
        return box;
    }

    public static OverlayHandle? ShowSheet(View? body, SheetSide side = SheetSide.Right, string? title = null, string? description = null, View? footer = null, double size = 380, bool drawerHandle = false)
    {
        OverlayHandle? handle = null;
        var panel = BuildSheet(body, title, description, footer, () => handle?.Close(), side, size, drawerHandle);
        var placement = side switch
        {
            SheetSide.Left => OverlayPlacement.SheetLeft,
            SheetSide.Top => OverlayPlacement.SheetTop,
            SheetSide.Bottom => OverlayPlacement.SheetBottom,
            _ => OverlayPlacement.SheetRight
        };
        handle = ShadOverlay.Show(panel, new OverlayOptions { Placement = placement, Backdrop = true });
        return handle;
    }

    internal static Border BuildPanel(View? body, string? title, string? description, View? footer, Action close, double width, bool showClose)
    {
        var stack = new VerticalStackLayout { Spacing = 16 };
        AddHeader(stack, title, description);
        if (body is not null)
        {
            stack.Children.Add(body);
        }

        if (footer is not null)
        {
            footer.HorizontalOptions = LayoutOptions.End;
            stack.Children.Add(footer);
        }

        var grid = new Grid { Children = { stack } };
        if (showClose)
        {
            grid.Children.Add(CloseButton(close));
        }

        var panel = Shad.Surface(grid, ShadToken.Background, 16, new Thickness(24));
        panel.WidthRequest = width;
        panel.MaximumHeightRequest = 720;
        return panel;
    }

    internal static Border BuildSheet(View? body, string? title, string? description, View? footer, Action close, SheetSide side, double size, bool drawerHandle)
    {
        var stack = new VerticalStackLayout { Spacing = 16 };
        if (drawerHandle)
        {
            var grip = new BoxView { WidthRequest = 100, HeightRequest = 6, CornerRadius = 3, HorizontalOptions = LayoutOptions.Center };
            grip.SetToken(BoxView.ColorProperty, ShadToken.Muted);
            stack.Children.Add(grip);
        }

        AddHeader(stack, title, description);
        if (body is not null)
        {
            stack.Children.Add(new ScrollView { Content = body });
        }

        if (footer is not null)
        {
            stack.Children.Add(footer);
        }

        var grid = new Grid { Children = { stack } };
        if (!drawerHandle)
        {
            grid.Children.Add(CloseButton(close));
        }

        var panel = Shad.Surface(grid, ShadToken.Background, drawerHandle ? 12 : 0, new Thickness(24));
        if (side is SheetSide.Left or SheetSide.Right)
        {
            panel.WidthRequest = size;
        }
        else
        {
            panel.MaximumHeightRequest = size * 2;
        }

        return panel;
    }

    private static void AddHeader(VerticalStackLayout stack, string? title, string? description)
    {
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(description))
        {
            return;
        }

        var header = new VerticalStackLayout { Spacing = 6, Margin = new Thickness(0, 0, 32, 0) };
        if (!string.IsNullOrWhiteSpace(title))
        {
            header.Children.Add(Shad.Text(title, 18, true));
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            header.Children.Add(Shad.Text(description, 14, false, ShadToken.MutedForeground));
        }

        stack.Children.Add(header);
    }

    private static View CloseButton(Action close)
    {
        var button = new ShadButton
        {
            Text = ShadIcons.Close,
            FontFamily = ShadTheme.FontIcon,
            FontSize = 16,
            Variant = ButtonVariant.Ghost,
            Size = ButtonSize.Icon,
            WidthRequest = 28,
            HeightRequest = 28,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, -8, -8, 0)
        };
        button.Clicked += (_, _) => close();
        return button;
    }
}

public class Dialog : OverlayControl
{
    public static readonly BindableProperty DialogWidthProperty =
        BindableProperty.Create(nameof(DialogWidth), typeof(double), typeof(Dialog), 512d);

    public double DialogWidth
    {
        get => (double)GetValue(DialogWidthProperty);
        set => SetValue(DialogWidthProperty, value);
    }

    protected override OverlayHandle? Show() => ShadDialog.Show(Body, Title, Description, Footer, DialogWidth);
}

public class Sheet : OverlayControl
{
    public static readonly BindableProperty SideProperty =
        BindableProperty.Create(nameof(Side), typeof(SheetSide), typeof(Sheet), SheetSide.Right);

    public static readonly BindableProperty SizeProperty =
        BindableProperty.Create(nameof(Size), typeof(double), typeof(Sheet), 380d);

    public SheetSide Side
    {
        get => (SheetSide)GetValue(SideProperty);
        set => SetValue(SideProperty, value);
    }

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    protected override OverlayHandle? Show() => ShadDialog.ShowSheet(Body, Side, Title, Description, Footer, Size);
}

public class Drawer : OverlayControl
{
    protected override OverlayHandle? Show() => ShadDialog.ShowSheet(Body, SheetSide.Bottom, Title, Description, Footer, 320, drawerHandle: true);
}

public class AlertDialog : OverlayControl
{
    public static readonly BindableProperty ActionTextProperty =
        BindableProperty.Create(nameof(ActionText), typeof(string), typeof(AlertDialog), "Tiếp tục");

    public static readonly BindableProperty CancelTextProperty =
        BindableProperty.Create(nameof(CancelText), typeof(string), typeof(AlertDialog), "Huỷ");

    public static readonly BindableProperty IsDestructiveProperty =
        BindableProperty.Create(nameof(IsDestructive), typeof(bool), typeof(AlertDialog), false);

    public static readonly BindableProperty ActionCommandProperty =
        BindableProperty.Create(nameof(ActionCommand), typeof(System.Windows.Input.ICommand), typeof(AlertDialog), null);

    public static readonly BindableProperty ActionCommandParameterProperty =
        BindableProperty.Create(nameof(ActionCommandParameter), typeof(object), typeof(AlertDialog), null);

    public string ActionText
    {
        get => (string)GetValue(ActionTextProperty);
        set => SetValue(ActionTextProperty, value);
    }

    public string CancelText
    {
        get => (string)GetValue(CancelTextProperty);
        set => SetValue(CancelTextProperty, value);
    }

    public bool IsDestructive
    {
        get => (bool)GetValue(IsDestructiveProperty);
        set => SetValue(IsDestructiveProperty, value);
    }

    public System.Windows.Input.ICommand? ActionCommand
    {
        get => (System.Windows.Input.ICommand?)GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }

    public object? ActionCommandParameter
    {
        get => GetValue(ActionCommandParameterProperty);
        set => SetValue(ActionCommandParameterProperty, value);
    }

    public event EventHandler<bool>? Answered;

    protected override OverlayHandle? Show()
    {
        OverlayHandle? handle = null;
        var cancel = new ShadButton { Text = CancelText, Variant = ButtonVariant.Outline };
        var action = new ShadButton { Text = ActionText, Variant = IsDestructive ? ButtonVariant.Destructive : ButtonVariant.Default };
        cancel.Clicked += (_, _) =>
        {
            Answered?.Invoke(this, false);
            handle?.Close();
        };
        action.Clicked += (_, _) =>
        {
            Answered?.Invoke(this, true);
            if (ActionCommand?.CanExecute(ActionCommandParameter) == true)
            {
                ActionCommand.Execute(ActionCommandParameter);
            }

            handle?.Close();
        };

        var footer = new HorizontalStackLayout { Spacing = 8, Children = { cancel, action } };
        var panel = ShadDialog.BuildPanel(Body, Title, Description, footer, () => handle?.Close(), 512, showClose: false);
        handle = ShadOverlay.Show(panel, new OverlayOptions { Placement = OverlayPlacement.Center, Backdrop = true, DismissOnOutside = false });
        return handle;
    }
}
