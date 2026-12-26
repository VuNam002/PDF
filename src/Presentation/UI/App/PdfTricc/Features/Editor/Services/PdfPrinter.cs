#if WINDOWS
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Printing;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using Windows.Graphics.DirectX;
using Windows.Graphics.Printing;

namespace PdfTricc.Features.Editor.Services;

/// <summary>In qua hộp thoại in của Windows, có xem trước (F16). Mỗi trang được vẽ thành ảnh nên bản in giống hệt trên màn hình.</summary>
internal sealed class PdfPrinter
{
    private const float PrintDpi = 300;
    private const float PreviewDpi = 150;
    private const double UnitsPerPoint = 96 / 72.0;

    private readonly IPdfDocument _document;
    private readonly string _name;
    private readonly TaskCompletionSource<int> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CanvasPrintDocument _source = new();
    private List<int> _pages;
    private int? _startAt;

    private PdfPrinter(IPdfDocument document, string name, int currentPage)
    {
        (_document, _name, _startAt) = (document, name, currentPage);
        _pages = [.. Enumerable.Range(0, document.Pages.Count)];
        _source.PrintTaskOptionsChanged += OnOptionsChanged;
        _source.Preview += OnPreview;
        _source.Print += OnPrint;
    }

    /// <summary>Số trang đã gửi tới máy in, 0 nếu người dùng huỷ.</summary>
    public static async Task<int> PrintAsync(IPdfDocument document, string name, int currentPage)
    {
        if (!PrintManager.IsSupported() || Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window window)
        {
            throw new InvalidOperationException("Máy này không mở được hộp thoại in.");
        }

        var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        var manager = PrintManagerInterop.GetForWindow(handle);
        var printer = new PdfPrinter(document, name, currentPage);
        manager.PrintTaskRequested += printer.OnRequested;
        try
        {
            return await PrintManagerInterop.ShowPrintUIForWindowAsync(handle) ? await printer._done.Task : 0;
        }
        finally
        {
            manager.PrintTaskRequested -= printer.OnRequested;
            printer._source.Dispose();
        }
    }

    private void OnRequested(PrintManager sender, PrintTaskRequestedEventArgs e)
    {
        var task = e.Request.CreatePrintTask(_name, request => request.SetSource(_source));
        var options = task.Options;
        options.Orientation = _document.Pages.Count(p => p.Width > p.Height) * 2 > _document.Pages.Count ? PrintOrientation.Landscape : PrintOrientation.Portrait;
        if (PaperFor(_document.Pages[0]) is { } paper)
        {
            options.MediaSize = paper;
        }

        options.PageRangeOptions.AllowAllPages = true;
        options.PageRangeOptions.AllowCurrentPage = true;
        options.PageRangeOptions.AllowCustomSetOfPages = true;
        options.DisplayedOptions.Clear();
        foreach (var option in new[]
        {
            StandardPrintTaskOptions.Copies, StandardPrintTaskOptions.CustomPageRanges, StandardPrintTaskOptions.Orientation,
            StandardPrintTaskOptions.Duplex, StandardPrintTaskOptions.ColorMode, StandardPrintTaskOptions.MediaSize,
        })
        {
            options.DisplayedOptions.Add(option);
        }

        task.Completed += (_, result) =>
        {
            if (result.Completion == PrintTaskCompletion.Failed)
            {
                _done.TrySetException(new InvalidOperationException("Máy in không nhận lệnh in. Kiểm tra máy in rồi thử lại."));
            }
            else
            {
                _done.TrySetResult(result.Completion == PrintTaskCompletion.Submitted ? _pages.Count : 0);
            }
        };
    }

    /// <summary>Khổ giấy đúng bằng trang, để không phải chọn lại mỗi lần in; null là khổ lạ, để máy in tự chọn.</summary>
    private static PrintMediaSize? PaperFor(PdfPageSize page)
    {
        (double Width, double Height, PrintMediaSize Paper)[] papers =
        [
            (595, 842, PrintMediaSize.IsoA4), (842, 1191, PrintMediaSize.IsoA3), (420, 595, PrintMediaSize.IsoA5),
            (612, 792, PrintMediaSize.NorthAmericaLetter), (612, 1008, PrintMediaSize.NorthAmericaLegal),
        ];
        var (width, height) = (Math.Min(page.Width, page.Height), Math.Max(page.Width, page.Height));
        return papers.Where(p => Math.Abs(p.Width - width) < 6 && Math.Abs(p.Height - height) < 6).Select(p => (PrintMediaSize?)p.Paper).FirstOrDefault();
    }

    private void OnOptionsChanged(CanvasPrintDocument sender, CanvasPrintTaskOptionsChangedEventArgs e)
    {
        _pages = Chosen(e.PrintTaskOptions);
        sender.SetPageCount((uint)_pages.Count);
        if (_startAt is { } start)
        {
            _startAt = null;
            e.NewPreviewPageNumber = (uint)start + 1; // mở ra là thấy ngay trang đang xem
        }
        else
        {
            e.NewPreviewPageNumber = Math.Clamp(e.CurrentPreviewPageNumber, 1, (uint)_pages.Count);
        }

        sender.InvalidatePreview();
    }

    /// <summary>Các trang người dùng chọn trong hộp thoại; không chọn gì hợp lệ thì là mọi trang.</summary>
    private List<int> Chosen(PrintTaskOptions options)
    {
        var count = _document.Pages.Count;
        var pages = options.CustomPageRanges
            .SelectMany(r => Enumerable.Range(r.FirstPageNumber, Math.Max(0, Math.Min(r.LastPageNumber, count) - r.FirstPageNumber + 1)))
            .Where(p => p >= 1 && p <= count).Select(p => p - 1).Distinct().ToList();
        return pages.Count > 0 ? pages : [.. Enumerable.Range(0, count)];
    }

    private async void OnPreview(CanvasPrintDocument sender, CanvasPreviewEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            if (e.PageNumber >= 1 && e.PageNumber <= _pages.Count)
            {
                using var picture = await RenderAsync(_pages[(int)e.PageNumber - 1], Math.Max(PreviewDpi, e.DrawingSession.Dpi));
                e.DrawingSession.Clear(Microsoft.UI.Colors.White);
                Draw(e.DrawingSession, picture, _pages[(int)e.PageNumber - 1], e.PrintTaskOptions.GetPageDescription(e.PageNumber));
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Không vẽ được bản xem trước khi in");
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void OnPrint(CanvasPrintDocument sender, CanvasPrintEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            _pages = Chosen(e.PrintTaskOptions);
            e.Dpi = PrintDpi;
            for (var i = 0; i < _pages.Count; i++)
            {
                using var picture = await RenderAsync(_pages[i], PrintDpi);
                using var session = e.CreateDrawingSession();
                Draw(session, picture, _pages[i], e.PrintTaskOptions.GetPageDescription((uint)i + 1));
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "In bị hỏng giữa chừng");
            _done.TrySetException(ex);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async Task<CanvasBitmap> RenderAsync(int page, float dpi)
    {
        var size = _document.Pages[page];
        var limit = _source.Device.MaximumBitmapSizeInPixels;
        var width = Math.Min(size.Width / 72 * dpi, limit * Math.Min(1, size.Width / size.Height) - 1);
        var bmp = await _document.RenderAsync(page, Math.Max(1, (int)width)) ?? throw new InvalidOperationException($"Không đọc được trang {page + 1}.");
        var data = BitConverter.ToInt32(bmp, 10);
        var (pixelWidth, pixelHeight) = (BitConverter.ToInt32(bmp, 18), Math.Abs(BitConverter.ToInt32(bmp, 22)));
        return CanvasBitmap.CreateFromBytes(_source, bmp.AsSpan(data, pixelWidth * pixelHeight * 4).ToArray(), pixelWidth, pixelHeight,
            DirectXPixelFormat.B8G8R8A8UIntNormalized, 96, CanvasAlphaMode.Ignore);
    }

    private void Draw(CanvasDrawingSession session, CanvasBitmap picture, int page, PrintPageDescription paper)
    {
        var size = _document.Pages[page];
        var (width, height) = (size.Width * UnitsPerPoint, size.Height * UnitsPerPoint);
        var (paperWidth, paperHeight) = (paper.PageSize.Width, paper.PageSize.Height);

        // Trang ngang trên giấy dọc (hoặc ngược lại) thì xoay cho nằm vừa giấy.
        var turned = width > height != paperWidth > paperHeight && Math.Abs(width - height) > 1;
        var (across, down) = turned ? (height, width) : (width, height);

        // Vừa khổ giấy thì in đúng cỡ thật; to hơn thì thu nhỏ vào vùng máy in in được.
        var scale = across > paperWidth + 4 || down > paperHeight + 4
            ? Math.Min(paper.ImageableRect.Width / across, paper.ImageableRect.Height / down)
            : 1;
        session.Transform = Matrix3x2.CreateRotation(turned ? -MathF.PI / 2 : 0) * Matrix3x2.CreateTranslation((float)(paperWidth / 2), (float)(paperHeight / 2));
        session.DrawImage(picture, new Windows.Foundation.Rect(-width * scale / 2, -height * scale / 2, width * scale, height * scale), picture.Bounds, 1, CanvasImageInterpolation.Linear); // kiểu mịn hơn làm máy in phóng ảnh lên rất nặng
    }
}
#endif
