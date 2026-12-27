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
        await AskAsync(title, description, icon, (actionText, destructive ? ButtonVariant.Destructive : ButtonVariant.Default), (cancelText, ButtonVariant.Outline)) == 0;

    /// <summary>
    /// Câu hỏi ngắn kiểu hộp thoại Windows: chữ ở trên, dải nút chia đều ở dưới. Enter là nút đầu (nút xoá, ghi đè thì phải tự bấm).
    /// Trả về số thứ tự nút đã bấm, -1 khi đóng bằng Esc.
    /// </summary>
    public static async Task<int> AskAsync(string title, string? description, (string Icon, Color Color)? icon, params (string Text, ButtonVariant Variant)[] buttons)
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

        handle = ShowMessage(title, description, icon, null, row);
        if (handle is null)
        {
            return -1;
        }

        handle.Closed += (_, _) => result.TrySetResult(-1);
        return await result.Task;
    }

    /// <summary>Hộp thoại nhỏ: biểu tượng, tiêu đề, một câu ngắn, có thể thêm ô nhập, và dải nút. Esc là đóng.</summary>
    public static OverlayHandle? ShowMessage(string title, string? description, (string Icon, Color Color)? icon, View? body, params ShadButton[] buttons)
    {
        var footer = new Grid { ColumnSpacing = 8, Padding = new Thickness(24, 16) };
        footer.SetToken(VisualElement.BackgroundColorProperty, ShadToken.Muted);
        foreach (var button in buttons)
        {
            button.CornerRadius = 6;
            button.Padding = new Thickness(8, 6);

            // Nút chữ dài được rộng hơn, còn lại đều nhau.
            footer.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(10, button.Text.Length), GridUnitType.Star)));
            footer.Add(button, footer.ColumnDefinitions.Count - 1);
        }

        if (buttons.Length == 1)
        {
            buttons[0].WidthRequest = 120;
            buttons[0].HorizontalOptions = LayoutOptions.End;
        }

        var words = new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { Shad.Text(title, 18, true) } };
        if (!string.IsNullOrWhiteSpace(description))
        {
            var label = Shad.Text(description);
            label.LineHeight = 1.25;
            words.Children.Add(label);
        }

        if (body is not null)
        {
            body.Margin = new Thickness(0, 10, 0, 0);
            words.Children.Add(body);
        }

        var top = new Grid
        {
            Padding = new Thickness(24, 22, 24, 24),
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

        var line = new BoxView { HeightRequest = 1 };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        var panel = Shad.Surface(new VerticalStackLayout { Children = { top, line, footer } }, ShadToken.Background, 8, new Thickness(0));
        panel.WidthRequest = 440;
        return _question = ShadOverlay.Show(panel, new OverlayOptions { Placement = OverlayPlacement.Center, Backdrop = true, DismissOnOutside = false });
    }

    /// <summary>Biểu tượng trên ô vuông cùng màu nhạt; tên file ảnh thì hiện nguyên ảnh.</summary>
    private static View MessageIcon(string icon, Color color)
    {
        const double size = 44;
        if (icon.Contains('.'))
        {
            return new Image { Source = icon, WidthRequest = size, HeightRequest = size, VerticalOptions = LayoutOptions.Start };
        }

        var glyph = Shad.Icon(icon, 18);
        glyph.TextColor = color;
        return new Border
        {
            WidthRequest = size,
            HeightRequest = size,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            BackgroundColor = color.WithAlpha(0.14f),
            VerticalOptions = LayoutOptions.Start,
            Content = glyph,
        };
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

        var panel = Shad.Surface(grid, ShadToken.Background, 8, new Thickness(24));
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
