namespace PdfTricc.Features.Home.Views;

/// <summary>Các ô cùng cỡ xếp từ trái sang, tự xuống hàng theo bề rộng.</summary>
internal sealed class TileGrid : Grid
{
    private readonly double _tileWidth;
    private IReadOnlyList<View> _tiles = [];
    private int _columns;

    public TileGrid(double tileWidth, double spacing)
    {
        _tileWidth = tileWidth;
        ColumnSpacing = RowSpacing = spacing;
        SizeChanged += (_, _) => Arrange(force: false);
    }

    public void SetTiles(IReadOnlyList<View> tiles)
    {
        _tiles = tiles;
        Arrange(force: true);
    }

    private void Arrange(bool force)
    {
        var columns = Math.Max(1, (int)((Width + ColumnSpacing) / (_tileWidth + ColumnSpacing)));
        if (Width <= 0 || (!force && columns == _columns))
        {
            return; // chưa biết bề rộng: SizeChanged sẽ gọi lại
        }

        _columns = columns;
        Children.Clear();
        ColumnDefinitions = [.. Enumerable.Range(0, columns).Select(_ => new ColumnDefinition(new GridLength(_tileWidth)))];
        RowDefinitions = [.. Enumerable.Range(0, (_tiles.Count + columns - 1) / columns).Select(_ => new RowDefinition(GridLength.Auto))];
        for (var i = 0; i < _tiles.Count; i++)
        {
            this.Add(_tiles[i], i % columns, i / columns);
        }
    }
}
