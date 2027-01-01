using PdfTricc.Application.Common.Models;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Xem trước chữ ký, dấu (UC04): chỉnh mức tách nền, kéo trên hình để cắt bớt, rồi sao chép.</summary>
internal static class SignatureDialog
{
    private const double MaxWidth = 560;
    private const double MaxHeight = 280;
    private const int DefaultLevel = 40;

    /// <summary>Hình đã tách nền; null nếu huỷ.</summary>
    /// <param name="extra">Lựa chọn thêm của nơi gọi, hiện dưới cùng.</param>
    public static async Task<PdfPicture?> ShowAsync(PdfPicture original, string acceptText = "Sao chép", int level = DefaultLevel, View? extra = null)
    {
        var done = new TaskCompletionSource<PdfPicture?>();
        OverlayHandle? handle = null;
        var source = original;
        var result = original;
        var version = 0;

        var image = new Image { Aspect = Aspect.Fill };
        var crop = new Border { IsVisible = false, InputTransparent = true, StrokeThickness = 2, BackgroundColor = Colors.Transparent, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start };
        crop.SetTokenBrush(Border.StrokeProperty, ShadToken.Primary);
        var preview = new Grid { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, BackgroundColor = Colors.White, Children = { image, crop } };
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = level };
        var levelText = new Label { FontSize = 13, WidthRequest = 90, HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center };
        var reset = new ShadButton { Text = "Bỏ cắt", Size = ButtonSize.Sm, Variant = ButtonVariant.Outline, IsEnabled = false };
        var cancel = new ShadButton { Text = "Huỷ", Variant = ButtonVariant.Outline };
        var accept = new ShadButton { Text = acceptText };

        async Task RefreshAsync()
        {
            var mine = ++version;
            var (from, value) = (source, (int)Math.Round(slider.Value));
            levelText.Text = value == 0 ? "Giữ nền" : $"{value}%";
            await Task.Delay(40); // đang kéo thanh trượt: chỉ tính lần cuối
            if (mine != version)
            {
                return;
            }

            var (picture, bmp) = await Task.Run(() =>
            {
                var clean = from.RemoveBackground(value);
                return (clean, clean.ToPreviewBmp());
            });
            if (mine != version)
            {
                return;
            }

            result = picture;
            var scale = Math.Min(MaxWidth / from.Width, MaxHeight / from.Height);
            (preview.WidthRequest, preview.HeightRequest) = (from.Width * scale, from.Height * scale);
            image.Source = ImageSource.FromStream(() => new MemoryStream(bmp));
        }

        Point? start = null;
        PdfRect Part(Point to)
        {
            var from = start ?? to;
            var (width, height) = (preview.Width, preview.Height);
            var (x1, x2) = (Math.Clamp(Math.Min(from.X, to.X), 0, width), Math.Clamp(Math.Max(from.X, to.X), 0, width));
            var (y1, y2) = (Math.Clamp(Math.Min(from.Y, to.Y), 0, height), Math.Clamp(Math.Max(from.Y, to.Y), 0, height));
            return new PdfRect(x1, y1, x2 - x1, y2 - y1);
        }

        void Drag(Point to)
        {
            if (start is null)
            {
                return;
            }

            var part = Part(to);
            crop.Margin = new Thickness(part.X, part.Y, 0, 0);
            (crop.WidthRequest, crop.HeightRequest) = (Math.Max(1, part.Width), Math.Max(1, part.Height));
            crop.IsVisible = true;
        }

        void Drop(Point to)
        {
            if (start is null)
            {
                return;
            }

            var part = Part(to);
            start = null;
            crop.IsVisible = false;
            if (part.Width >= 8 && part.Height >= 8)
            {
                source = source.Crop(new PdfRect(part.X / preview.Width, part.Y / preview.Height, part.Width / preview.Width, part.Height / preview.Height));
                reset.IsEnabled = true;
                RefreshAsync().FireAndForget();
            }
        }

#if WINDOWS
        preview.HandlerChanged += (_, _) =>
        {
            if (preview.Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement element)
            {
                return;
            }

            Point At(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
            {
                var position = e.GetCurrentPoint(element).Position;
                return new Point(position.X, position.Y);
            }

            element.PointerPressed += (_, e) =>
            {
                element.CapturePointer(e.Pointer);
                start = At(e);
            };
            element.PointerMoved += (_, e) => Drag(At(e));
            element.PointerReleased += (_, e) =>
            {
                Drop(At(e));
                element.ReleasePointerCapture(e.Pointer);
            };
            element.PointerCaptureLost += (_, _) =>
            {
                start = null;
                crop.IsVisible = false;
            };
        };
#endif
        slider.ValueChanged += (_, _) => RefreshAsync().FireAndForget();
        reset.Clicked += (_, _) =>
        {
            source = original;
            reset.IsEnabled = false;
            RefreshAsync().FireAndForget();
        };
        cancel.Clicked += (_, _) => handle?.Close();
        accept.Clicked += async (_, _) =>
        {
            accept.IsEnabled = false;
            version++;
            var (from, value) = (source, (int)Math.Round(slider.Value)); // thanh trượt vừa đổi thì hình xem trước có thể chưa kịp theo
            result = await Task.Run(() => from.RemoveBackground(value));
            done.TrySetResult(result);
            handle?.Close();
        };

        var controls = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 10 };
        controls.Add(new Label { Text = "Tách nền", FontSize = 13, VerticalOptions = LayoutOptions.Center }, 0);
        controls.Add(slider, 1);
        controls.Add(levelText, 2);
        controls.Add(reset, 3);
        var hint = new Label { Text = "Giấy ngả màu còn sót nền thì tăng mức tách nền, hoặc kéo về 0 để giữ nền. Dính chữ bên cạnh thì kéo khung trên hình để cắt.", FontSize = 13 };
        hint.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        var body = new VerticalStackLayout { Spacing = 12, Children = { new Grid { HeightRequest = MaxHeight, Children = { preview } }, controls, hint } };
        if (extra is not null)
        {
            body.Children.Add(extra);
        }

        await RefreshAsync();
        handle = ShadDialog.Show(
            body,
            "Chữ ký, dấu", null, new HorizontalStackLayout { Spacing = 8, Children = { cancel, accept } }, width: 620, dismissOnOutside: false);
        if (handle is null)
        {
            return null;
        }

        handle.Closed += (_, _) => done.TrySetResult(null);
        return await done.Task;
    }
}
