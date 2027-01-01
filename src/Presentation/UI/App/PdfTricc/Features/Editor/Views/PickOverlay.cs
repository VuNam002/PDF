using System.ComponentModel;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Pages;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Bôi chữ bằng chuột trên trang scan: kéo theo từng ký tự, bấm đúp lấy một từ, bấm ba lần lấy cả dòng.</summary>
internal sealed class PickOverlay
{
    private const int ClickTime = 450;

    private static readonly Color Shade = Color.FromRgba(38, 132, 255, 84);

    private readonly PdfPagesView _viewer;
    private readonly EditorPageViewModel _viewModel;
    private readonly List<BoxView> _bands = [];
    private (PdfInk Ink, int Page, PdfInkSpot From, PdfInkSpot To)? _drag; // chỗ bắt đầu; bấm đúp thì là cả từ
    private (PagePoint At, long Time, int Count) _click;
    private PagePoint? _pointer;

    public PickOverlay(PdfPagesView viewer, EditorPageViewModel viewModel)
    {
        (_viewer, _viewModel) = (viewer, viewModel);
        viewer.Arranged += (_, _) => Place();
        viewer.PageHovered += (_, at) => HoverAsync(at).FireAndForget();
        viewModel.PropertyChanged += OnViewModelChanged;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(EditorPageViewModel.Picked):
                Place();
                break;
            case nameof(EditorPageViewModel.Tool) or nameof(EditorPageViewModel.Document):
                _viewModel.Picked = null;
                _viewer.IsOverText = false;
                break;
        }
    }

    /// <summary>Bấm chuột xuống. false là chỗ đó không có chữ ẩn.</summary>
    public async Task<bool> PressAsync(PagePoint at)
    {
        _drag = null;
        var ink = await _viewModel.ReadInkAsync(at.Page);
        if (ink.At(at.X, at.Y) is not { } spot)
        {
            return false;
        }

        var again = Environment.TickCount64 - _click.Time < ClickTime && _click.At.Page == at.Page
            && Math.Max(Math.Abs(_click.At.X - at.X), Math.Abs(_click.At.Y - at.Y)) * _viewer.PixelsPerPoint < 4;
        _click = (at, Environment.TickCount64, again ? _click.Count + 1 : 1);
        var (from, to) = _click.Count switch
        {
            1 => (spot, spot),
            2 => ink.WordAt(spot, at.X, at.Y),
            _ => ink.RowAt(spot),
        };
        _drag = (ink, at.Page, from, to);
        Show(ink, at.Page, from, to);
        return true;
    }

    public void Drag(PagePoint at)
    {
        if (_drag is not var (ink, page, from, to))
        {
            return;
        }

        var now = ink.Near(from, at.X, at.Y);
        Show(ink, page, now.CompareTo(from) < 0 ? now : from, now.CompareTo(to) > 0 ? now : to);
    }

    private void Show(PdfInk ink, int page, PdfInkSpot from, PdfInkSpot to)
    {
        if (_viewModel.Picked is { } shown && shown.Page == page && shown.Pick.From == from && shown.Pick.To == to)
        {
            return;
        }

        _viewModel.Picked = ink.Pick(from, to) is { } pick ? new PickedText(page, pick) : null;
    }

    private async Task HoverAsync(PagePoint? at)
    {
        _pointer = at;
        if (at is not { } point || _viewModel.Tool != EditorTool.Select || _viewModel.IsBusy || !_viewModel.CanSelect)
        {
            _viewer.IsOverText = false;
            return;
        }

        var ink = await _viewModel.ReadInkAsync(point.Page);
        if (_pointer == at) // chuột chưa đi chỗ khác trong lúc đọc
        {
            _viewer.IsOverText = ink.At(point.X, point.Y) is not null;
        }
    }

    private void Place()
    {
        var picked = _viewModel.Picked;
        var count = picked?.Pick.Bands.Count ?? 0;
        while (_bands.Count > count)
        {
            _viewer.RemoveOverlay(_bands[^1]);
            _bands.RemoveAt(_bands.Count - 1);
        }

        while (_bands.Count < count)
        {
            _bands.Add(new BoxView { InputTransparent = true, ZIndex = 10, Color = Shade });
        }

        var scale = _viewer.PixelsPerPoint;
        for (var i = 0; i < count; i++)
        {
            var band = picked!.Pick.Bands[i];
            _viewer.PlaceOverlay(_bands[i], picked.Page, new Rect(band.X * scale, band.Y * scale, band.Width * scale, band.Height * scale));
        }
    }
}
