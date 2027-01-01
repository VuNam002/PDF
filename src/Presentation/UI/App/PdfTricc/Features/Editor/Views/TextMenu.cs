using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Pages;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Bấm chuột phải thì hiện một khung liền: các hàng định dạng ở trên, các lệnh cắt, sao chép, dán ở dưới.</summary>
internal static class TextMenu
{
    private const double WideWidth = 304; 
    private const double PlainWidth = 230;
    private const double ButtonSize = 28;

    private static int _textColor = 0xFF0000;
    private static int _fillColor = 0xFFFF00;

    /// <param name="at">Chỗ bấm chuột, tính trong <paramref name="viewer"/>.</param>
    /// <param name="format">Có chữ để đổi kiểu; không thì chỉ hiện menu.</param>
    public static OverlayHandle? Show(View viewer, Point at, EditorPageViewModel viewModel, bool format, IEnumerable<MenuEntry> commands)
    {
        OverlayHandle? palette = null;
        var handle = ShadMenu.ShowContext(viewer, at, format ? Bar(viewModel, opened => palette = opened) : null, commands, format ? WideWidth : PlainWidth);
        if (handle is not null)
        {
            handle.Closed += (_, _) => palette?.Close();
        }

        return handle;
    }

    private static VerticalStackLayout Bar(EditorPageViewModel viewModel, Action<OverlayHandle?> opened)
    {
        var family = new SearchSelect { WidthRequest = 146, HeightRequest = 32, SearchPlaceholder = "Gõ tên phông…" };
        family.SetBinding(SearchSelect.ItemsSourceProperty, nameof(EditorPageViewModel.FontChoices));
        family.SetBinding(SearchSelect.SelectedItemProperty, nameof(EditorPageViewModel.TextFamily));
        family.Closed += (_, _) => viewModel.ReturnToText();
        var size = new Select { WidthRequest = 72, HeightRequest = 32 };
        size.SetBinding(Picker.ItemsSourceProperty, nameof(EditorPageViewModel.SizeChoices));
        size.SetBinding(Picker.SelectedItemProperty, nameof(EditorPageViewModel.TextSize));
        var top = new HorizontalStackLayout
        {
            Spacing = 3,
            Children = { family, size, Tool(LucideIcons.AArrowUp, "Tăng cỡ chữ", viewModel.GrowFontCommand), Tool(LucideIcons.AArrowDown, "Giảm cỡ chữ", viewModel.ShrinkFontCommand) },
        };

        var bottom = new HorizontalStackLayout { Spacing = 3 };
        bottom.Children.Add(Switch("B", FontAttributes.None, "Đậm", nameof(EditorPageViewModel.TextBold)));
        bottom.Children.Add(Switch("I", FontAttributes.Italic, "Nghiêng", nameof(EditorPageViewModel.TextItalic)));
        if (!viewModel.IsEditingText)
        {
            bottom.Children.Add(Tool(LucideIcons.Underline, "Gạch chân", viewModel.UnderlineCommand));
            bottom.Children.Add(Tool(LucideIcons.Strikethrough, "Gạch ngang", viewModel.StrikeCommand));
            bottom.Children.Add(Line());
            bottom.Children.Add(ColorButton(Tool(LucideIcons.Highlighter, "Tô sáng", null), "Bỏ tô", () => _fillColor, color =>
            {
                _fillColor = color ?? _fillColor;
                viewModel.HighlightAsync(color).FireAndForget();
            }, opened));
        }
        else
        {
            bottom.Children.Add(Line());
        }

        var letter = new ShadButton { Text = "A", Variant = ButtonVariant.Ghost, FontFamily = ShadTheme.FontSemibold, FontSize = 14, Padding = new Thickness(0, 0, 0, 4), CornerRadius = 4 };
        ToolTipProperties.SetText(letter, "Màu chữ");
        bottom.Children.Add(ColorButton(letter, "Tự động", () => _textColor, color =>
        {
            _textColor = color ?? _textColor;
            viewModel.TextStyle = viewModel.TextStyle with { Color = color ?? 0 };
        }, opened));
        var bar = new VerticalStackLayout { Spacing = 3, BindingContext = viewModel, Children = { top, bottom } };
        if (viewModel.Picked is null) // chữ trong ảnh scan: vào ô gõ rồi mới căn lề được
        {
            bar.Children.Add(Paragraph(viewModel));
        }

        return bar;
    }

    private static HorizontalStackLayout Paragraph(EditorPageViewModel viewModel)
    {
        RibbonButton Choice(string icon, string tip, System.Windows.Input.ICommand command, object value, string active)
        {
            var button = Tool(icon, tip, command);
            button.CommandParameter = value;
            button.SetBinding(RibbonButton.IsActiveProperty, active);
            return button;
        }

        var (align, list) = (viewModel.AlignTextCommand, viewModel.ToggleListCommand);
        return new HorizontalStackLayout
        {
            Spacing = 3,
            Children =
            {
                Choice(LucideIcons.AlignLeft, "Căn trái", align, PdfAlign.Left, nameof(EditorPageViewModel.IsAlignedLeft)),
                Choice(LucideIcons.AlignCenter, "Căn giữa", align, PdfAlign.Center, nameof(EditorPageViewModel.IsCentered)),
                Choice(LucideIcons.AlignRight, "Căn phải", align, PdfAlign.Right, nameof(EditorPageViewModel.IsAlignedRight)),
                Choice(LucideIcons.AlignJustify, "Căn đều hai bên", align, PdfAlign.Justify, nameof(EditorPageViewModel.IsJustified)),
                Line(),
                Choice(LucideIcons.List, "Gạch đầu dòng", list, PdfList.Bullet, nameof(EditorPageViewModel.IsBulleted)),
                Choice(LucideIcons.ListOrdered, "Đánh số", list, PdfList.Number, nameof(EditorPageViewModel.IsNumbered)),
            },
        };
    }

    private static RibbonButton Tool(string icon, string tip, System.Windows.Input.ICommand? command)
    {
        var button = new RibbonButton { Icon = icon, Command = command, WidthRequest = ButtonSize, HeightRequest = ButtonSize, Padding = 0, CornerRadius = 4 };
        ToolTipProperties.SetText(button, tip);
        return button;
    }

    private static Toggle Switch(string text, FontAttributes attributes, string tip, string property)
    {
        var toggle = new Toggle { Text = text, FontAttributes = attributes, WidthRequest = ButtonSize, HeightRequest = ButtonSize, MinimumWidthRequest = ButtonSize, MinimumHeightRequest = ButtonSize, Padding = 0, CornerRadius = 4 };
        toggle.SetBinding(Toggle.IsOnProperty, property);
        ToolTipProperties.SetText(toggle, tip);
        return toggle;
    }

    private static Separator Line() => new() { Orientation = ShadOrientation.Vertical, HeightRequest = 20, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(3, 0) };

    /// <summary>Nút màu hai phần: bấm nút là dùng màu ở vạch dưới, bấm mũi tên là mở bảng màu.</summary>
    private static HorizontalStackLayout ColorButton(Button main, string none, Func<int> last, Action<int?> pick, Action<OverlayHandle?> opened)
    {
        (main.WidthRequest, main.HeightRequest) = (ButtonSize, ButtonSize);
        (main.MinimumWidthRequest, main.MinimumHeightRequest) = (ButtonSize, ButtonSize);
        var bar = new BoxView { Color = ColorPalette.Rgb(last()), HeightRequest = 4, WidthRequest = 18, Margin = new Thickness(0, 0, 0, 2), HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.End, InputTransparent = true };
        main.Clicked += (_, _) => pick(last());
        var arrow = new RibbonButton { Icon = LucideIcons.ChevronDown, IconSize = 10, MinimumWidthRequest = 14, WidthRequest = 14, HeightRequest = ButtonSize, Padding = 0, CornerRadius = 4 };
        var button = new HorizontalStackLayout { Children = { new Grid { Children = { main, bar } }, arrow } };
        arrow.Clicked += (_, _) =>
        {
            OverlayHandle? palette = null;
            palette = Popover.ShowAt(button, ColorPalette.Build(none, color =>
            {
                palette?.Close();
                pick(color);
                bar.Color = ColorPalette.Rgb(last());
            }), ColorPalette.PanelWidth);
            opened(palette);
        };
        return button;
    }
}
