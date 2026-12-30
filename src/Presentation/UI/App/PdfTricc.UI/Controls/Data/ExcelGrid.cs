using System.Globalization;
using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

/// <summary>Một dòng của <see cref="ExcelGrid"/>: các ô đã định dạng sẵn thành chuỗi.</summary>
/// <param name="Cells">Giá trị từng ô, theo thứ tự cột.</param>
/// <param name="IsAlt">Dòng chẵn, tô nền xen kẽ.</param>
/// <param name="Marked">Ô cần tô nổi (cùng chỉ số với <paramref name="Cells"/>), ví dụ ô có cộng dân số TOD; null = không có ô nào.</param>
public sealed record GridRow(string[] Cells, bool IsAlt = false, bool[]? Marked = null);

/// <summary>Kiểu một ô khi bảng hiển thị như Excel nguyên bản: màu ARGB, đậm/nghiêng, căn lề (0 mặc định, 1 trái, 2 giữa, 3 phải), xuống dòng, viền (bit 1 trái, 2 phải, 4 trên, 8 dưới).</summary>
public sealed record GridCellStyle(uint? Fill, uint? FontColor, bool Bold, bool Italic, byte HAlign, bool Wrap, byte Borders, string? FontName, float FontSize);

/// <summary>Vùng ô gộp (chỉ số từ 0, không tính cột số dòng).</summary>
/// <summary>Một ô tìm thấy: dòng, cột dữ liệu (không tính cột số dòng), địa chỉ kiểu Excel và chữ trong ô.</summary>
public sealed record GridFindHit(int Row, int Col, string Address, string Text);

public sealed record GridMerge(int Row, int Col, int RowSpan, int ColSpan);

/// <summary>Một "trang tính": tiêu đề cột, độ rộng, kiểu cột và các dòng.</summary>
public sealed class GridSheet
{
    /// <summary>Tên trang tính.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Tiêu đề cột.</summary>
    public string[] Headers { get; init; } = [];

    /// <summary>Độ rộng từng cột (điểm ảnh); 0 = chiếm phần còn lại.</summary>
    public double[] Widths { get; init; } = [];

    /// <summary>Cột số: căn phải.</summary>
    public bool[] Numeric { get; init; } = [];

    /// <summary>Các dòng dữ liệu.</summary>
    public IReadOnlyList<GridRow> Rows { get; init; } = [];

    /// <summary>Dòng tổng cố định ở cuối (tuỳ chọn).</summary>
    public string[]? Totals { get; init; }

    /// <summary>Số cột đầu đứng yên khi cuộn ngang (không tính cột số dòng).</summary>
    public int FrozenColumns { get; init; }

    /// <summary>Thêm cột số dòng bên trái và hàng chữ cột (A, B, C…) phía trên như Excel.</summary>
    public bool ExcelFrame { get; init; }

    /// <summary>Kiểu từng ô theo kiểu Excel nguyên bản (cùng chỉ số với <see cref="StyleIndex"/>); null = kiểu chung của tool.</summary>
    public IReadOnlyList<GridCellStyle>? CellStyles { get; init; }

    /// <summary>Chỉ số kiểu của từng ô: <c>StyleIndex[dòng][cột]</c>.</summary>
    public IReadOnlyList<int[]>? StyleIndex { get; init; }

    /// <summary>Các vùng ô gộp.</summary>
    public IReadOnlyList<GridMerge>? Merges { get; init; }

    /// <summary>Chiều cao từng dòng (điểm ảnh) theo Excel.</summary>
    public IReadOnlyList<double>? RowHeights { get; init; }

    /// <summary>Không thêm hàng chữ cột riêng: <see cref="Headers"/> đã là chữ cột (A, B, C…) của Excel.</summary>
    public bool HideLetterRow { get; init; }

    /// <summary>Toàn bộ bảng (tiêu đề, dòng, tổng) dạng văn bản phân tách bằng tab để dán thẳng vào Excel.</summary>
    public string ToTsv()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Join('\t', Headers));
        foreach (var row in Rows)
        {
            sb.AppendLine(string.Join('\t', row.Cells));
        }

        if (Totals is not null)
        {
            sb.AppendLine(string.Join('\t', Totals));
        }

        return sb.ToString();
    }

    public static string ColumnLetters(int index)
    {
        var s = string.Empty;
        for (var n = index + 1; n > 0; n = (n - 1) / 26)
        {
            s = (char)('A' + (n - 1) % 26) + s;
        }

        return s;
    }
}

/// <summary>
/// Lưới dữ liệu kiểu Excel, ảo hoá hoàn toàn: chỉ MỘT khung vẽ cỡ bằng vùng nhìn, mỗi lần cuộn chỉ vẽ các dòng và cột đang thấy
/// (tìm dòng đầu bằng tìm nhị phân trên toạ độ cộng dồn), nên chi phí không phụ thuộc số dòng/cột của dữ liệu.
/// Một <see cref="ScrollView"/> trong suốt đặt trên khung vẽ chỉ để lấy thanh cuộn, con lăn chuột và vị trí cuộn.
/// Tiêu đề, dòng tổng và các cột đầu đứng yên được vẽ cố định.
/// </summary>
public sealed class ExcelGrid : Border
{
    public const double RowHeight = 24;
    public const double FontSizeCell = 12;
    private const double RowNumberWidth = 44;
    private const double DefaultFlexWidth = 220;
    private const double LineHeight = RowHeight + 1;

    private enum Kind { Cell, Alt, Head, Total, Selected }

    public static readonly BindableProperty SheetProperty =
        BindableProperty.Create(nameof(Sheet), typeof(GridSheet), typeof(ExcelGrid), null,
            propertyChanged: (b, _, n) => ((ExcelGrid)b).Rebuild(n as GridSheet));

    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi-VN");

    private readonly GraphicsView _canvas;
    private readonly Painter _painter;
    private readonly Grid _spacer;
    private readonly ScrollView _scroll;
    private readonly Grid _root;

    private readonly Dictionary<(int Row, int Col), GridMerge> _anchors = [];
    private readonly Dictionary<(int Row, int Col), GridMerge> _covered = [];
    private readonly Dictionary<GridCellStyle, Microsoft.Maui.Graphics.Font> _fonts = [];
    private readonly Dictionary<(string Text, GridCellStyle Style), float> _naturalWidths = [];

    private GridSheet? _sheet;
    private double[] _colX = [];
    private double[] _colW = [];
    private double[] _rowY = [0];
    private double _totalWidth;
    private double _scrollX;
    private double _scrollY;
    private double _viewW;
    private double _viewH;
    private double _lettersH;
    private double _headerH;
    private double _footerH;
    private bool _scrollable;
    private (int Row, int Col) _selected = (-1, -1);

    public ExcelGrid()
    {
        Padding = new Thickness(0);
        StrokeThickness = ShadTheme.Hairline;
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(4, 4, 0, 0) };
        this.SetTokenBrush(StrokeProperty, ShadToken.GridLine);
        this.SetToken(BackgroundColorProperty, ShadToken.GridCell);

        _painter = new Painter(this);
        _canvas = new GraphicsView { Drawable = _painter };
        _canvas.SizeChanged += (_, _) => OnViewportChanged(_canvas.Width, _canvas.Height);

        // Nền gần như trong suốt (alpha 1/255) để ScrollView nhận con lăn chuột và cú bấm nhưng vẫn thấy khung vẽ phía dưới.
        _spacer = new Grid { BackgroundColor = Color.FromRgba(0f, 0f, 0f, 0.004f) };
        _spacer.GestureRecognizers.Add(CreateTap());
        _scroll = new ScrollView
        {
            Orientation = ScrollOrientation.Vertical,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Always,
            VerticalScrollBarVisibility = ScrollBarVisibility.Always,
            Content = _spacer,
        };
        _scroll.Scrolled += (_, e) =>
        {
            _scrollX = e.ScrollX;
            _scrollY = e.ScrollY;
            _canvas.Invalidate();
        };

        _root = new Grid();
        _root.Add(_canvas);
        _root.Add(_scroll);
        Content = _root;
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged += (_, _) => _canvas.Invalidate();
        }
    }

    public GridSheet? Sheet
    {
        get => (GridSheet?)GetValue(SheetProperty);
        set => SetValue(SheetProperty, value);
    }

    /// <summary>Đổi bảng (đổi tab, tính lại): kết quả tìm cũ không còn đúng.</summary>
    public event EventHandler? SheetChanged;

    public bool HasData => _sheet is { Rows.Count: > 0 };

    /// <summary>Ô đang chọn (dòng, cột dữ liệu), hoặc null nếu chưa chọn ô nào.</summary>
    public (int Row, int Col)? ActiveCell => _selected.Row >= 0 ? (_selected.Row, _selected.Col - Offset) : null;

    /// <summary>
    /// Tìm chữ trong mọi ô của bảng, theo thứ tự Excel (từng dòng, trái sang phải). Tìm rộng nhất có thể: không phân biệt
    /// hoa/thường, không phân biệt dấu tiếng Việt ("ha noi" khớp "Hà Nội"), chữ nằm ở bất kỳ đâu trong ô.
    /// Ký tự đại diện * và ? vẫn dùng được như Excel.
    /// </summary>
    public List<GridFindHit> Find(string text, int limit = 100_000)
    {
        var hits = new List<GridFindHit>();
        var sheet = _sheet;
        text = Fold(text.Trim());
        if (sheet is null || text.Length == 0)
        {
            return hits;
        }

        Func<string, bool> matches;
        if (text.Contains('*') || text.Contains('?'))
        {
            var pattern = System.Text.RegularExpressions.Regex.Escape(text).Replace("\\*", ".*").Replace("\\?", ".");
            var regex = new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(2));
            matches = cell => regex.IsMatch(cell);
        }
        else
        {
            matches = cell => cell.Contains(text, StringComparison.Ordinal);
        }

        for (var r = 0; r < sheet.Rows.Count && hits.Count < limit; r++)
        {
            var cells = sheet.Rows[r].Cells;
            for (var c = 0; c < cells.Length && hits.Count < limit; c++)
            {
                if (cells[c].Length == 0 || _covered.ContainsKey((r, c)) || !matches(Fold(cells[c])))
                {
                    continue;
                }

                var address = sheet.ExcelFrame
                    ? GridSheet.ColumnLetters(c) + (r + 1).ToString(CultureInfo.InvariantCulture)
                    : $"{(c < sheet.Headers.Length ? sheet.Headers[c] : "?")} · dòng {r + 1}";
                hits.Add(new GridFindHit(r, c, address, cells[c]));
            }
        }

        return hits;
    }

    /// <summary>Chuẩn hoá để so sánh: chữ thường, bỏ dấu tiếng Việt (đ → d). Chuỗi chỉ có ký tự ASCII thì chỉ cần hạ chữ thường.</summary>
    private static string Fold(string text)
    {
        var ascii = true;
        foreach (var ch in text)
        {
            if (ch > 127)
            {
                ascii = false;
                break;
            }
        }

        if (ascii)
        {
            return text.ToLowerInvariant();
        }

        var decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            sb.Append(ch is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(ch));
        }

        return sb.ToString();
    }

    /// <summary>Chọn một ô và cuộn tới khi nó đang nằm ngoài vùng nhìn thấy (cả dọc lẫn ngang).</summary>
    public void GoTo(int row, int col)
    {
        var sheet = _sheet;
        var i = col + Offset;
        if (sheet is null || row < 0 || row >= sheet.Rows.Count || i < 0 || i >= _colX.Length)
        {
            return;
        }

        _selected = (row, i);
        var bodyHeight = Math.Max(0, _viewH - _headerH - _footerH);
        var newY = _scrollY;
        var top = _rowY[row];
        var bottom = _rowY[row + 1];
        if (top < _scrollY || bottom > _scrollY + bodyHeight)
        {
            newY = Math.Max(0, top - (bodyHeight - (bottom - top)) / 2);
        }

        var newX = _scrollX;
        var frozen = FrozenCount;
        if (_scrollable && i >= frozen)
        {
            var frozenWidth = frozen > 0 ? _colX[frozen - 1] + _colW[frozen - 1] + 1 : 0;
            var left = _colX[i];
            if (left < _scrollX + frozenWidth || left + _colW[i] > _scrollX + _viewW)
            {
                newX = Math.Max(0, left - frozenWidth - 24);
            }
        }

        _canvas.Invalidate();
        if (Math.Abs(newX - _scrollX) > 0.5 || Math.Abs(newY - _scrollY) > 0.5)
        {
            _ = _scroll.ScrollToAsync(newX, newY, false);
        }
    }

    private int Offset => _sheet is { ExcelFrame: true } ? 1 : 0;

    private int FrozenCount => _sheet is null ? 0 : Math.Min(_sheet.FrozenColumns, _sheet.Headers.Length) + Offset;

    private TapGestureRecognizer CreateTap()
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, e) =>
        {
            if (e.GetPosition(_spacer) is { } p)
            {
                SelectAt(p.X, p.Y);
            }
        };
        return tap;
    }

    /// <summary>Chọn ô tại toạ độ trong vùng cuộn (toạ độ nội dung, chưa trừ vị trí cuộn).</summary>
    private void SelectAt(double x, double y)
    {
        if (_sheet is null || _sheet.Rows.Count == 0)
        {
            return;
        }

        var row = FirstRowAt(y);
        if (row >= _sheet.Rows.Count || y >= _rowY[^1])
        {
            return;
        }

        var screenX = x - _scrollX;
        var frozen = FrozenCount;
        for (var i = 0; i < _colX.Length; i++)
        {
            var left = i < frozen ? _colX[i] : _colX[i] - _scrollX;
            var probe = i < frozen ? screenX : screenX;
            if (probe >= left && probe < left + _colW[i])
            {
                if (i >= Offset)
                {
                    _selected = (row, i);
                    _canvas.Invalidate();
                }

                return;
            }
        }
    }

    /// <summary>Chỉ số dòng dữ liệu chứa toạ độ <paramref name="y"/> (tìm nhị phân trên toạ độ cộng dồn).</summary>
    private int FirstRowAt(double y)
    {
        int lo = 0, hi = _rowY.Length - 2;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (_rowY[mid] <= y)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return Math.Max(0, lo);
    }

    private void OnViewportChanged(double width, double height)
    {
        if (width <= 0 || height <= 0 || (Math.Abs(width - _viewW) < 0.5 && Math.Abs(height - _viewH) < 0.5))
        {
            return;
        }

        var widthChanged = Math.Abs(width - _viewW) >= 0.5;
        _viewW = width;
        _viewH = height;
        if (widthChanged)
        {
            Relayout();
        }

        _canvas.Invalidate();
    }

    private void Rebuild(GridSheet? sheet)
    {
        SheetChanged?.Invoke(this, EventArgs.Empty);
        _sheet = sheet;
        _selected = (-1, -1);
        _scrollX = 0;
        _scrollY = 0;
        _naturalWidths.Clear();
        _fonts.Clear();
        _anchors.Clear();
        _covered.Clear();
        if (sheet is null)
        {
            _scroll.IsVisible = false;
            _canvas.Invalidate();
            return;
        }

        var frame = sheet.ExcelFrame;
        _scrollable = frame || sheet.FrozenColumns > 0;
        _scroll.IsVisible = true;
        _scroll.Orientation = _scrollable ? ScrollOrientation.Both : ScrollOrientation.Vertical;
        _lettersH = frame && !sheet.HideLetterRow ? LineHeight : 0;
        _headerH = _lettersH + LineHeight;
        _footerH = sheet.Totals is not null ? LineHeight : 0;
        _scroll.Margin = new Thickness(0, _headerH, 0, _footerH);

        foreach (var m in sheet.Merges ?? [])
        {
            _anchors[(m.Row, m.Col)] = m;
            for (var rr = m.Row; rr < m.Row + m.RowSpan; rr++)
            {
                for (var cc = m.Col; cc < m.Col + m.ColSpan; cc++)
                {
                    if (rr != m.Row || cc != m.Col)
                    {
                        _covered[(rr, cc)] = m;
                    }
                }
            }
        }

        // Toạ độ cộng dồn của các dòng (chiều cao Excel nếu có), để tìm dòng đầu nhìn thấy bằng tìm nhị phân.
        var n = sheet.Rows.Count;
        _rowY = new double[n + 1];
        for (var i = 0; i < n; i++)
        {
            var h = sheet.RowHeights is { } hs && i < hs.Count ? hs[i] + 1 : LineHeight;
            _rowY[i + 1] = _rowY[i] + h;
        }

        _spacer.HeightRequest = Math.Max(1, _rowY[n]);
        _scroll.ScrollToAsync(0, 0, false);
        Relayout();
        _canvas.Invalidate();
    }

    /// <summary>Tính lại vị trí và độ rộng từng cột theo bề rộng khung nhìn.</summary>
    private void Relayout()
    {
        var sheet = _sheet;
        if (sheet is null)
        {
            return;
        }

        var offset = Offset;
        var count = sheet.Headers.Length + offset;
        var fixedSum = 0d;
        var flex = 0;
        for (var i = 0; i < count; i++)
        {
            var w = i < offset ? RowNumberWidth : sheet.Widths[i - offset];
            if (w > 0)
            {
                fixedSum += w + 1;
            }
            else
            {
                flex++;
            }
        }

        var flexWidth = _scrollable ? DefaultFlexWidth : Math.Max(60, (_viewW - fixedSum) / Math.Max(1, flex) - 1);
        _colX = new double[count];
        _colW = new double[count];
        var x = 0d;
        for (var i = 0; i < count; i++)
        {
            var w = i < offset ? RowNumberWidth : sheet.Widths[i - offset];
            _colW[i] = w > 0 ? w : flexWidth;
            _colX[i] = x;
            x += _colW[i] + 1;
        }

        _totalWidth = x;
        _spacer.WidthRequest = _scrollable ? _totalWidth : -1;
        _canvas.Invalidate();
    }

    /// <summary>Vẽ toàn bộ vùng nhìn: tiêu đề cố định, các dòng đang thấy, dòng tổng cố định.</summary>
    private sealed class Painter(ExcelGrid owner) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect) => owner.DrawAll(canvas, dirtyRect);
    }

    private void DrawAll(ICanvas canvas, RectF dirty)
    {
        // Nền ngoài bảng là màu ô thường; màu đường kẻ chỉ tô trong phạm vi bảng, để bảng ít cột/ít dòng không bị mảng xám.
        canvas.FillColor = ShadTheme.Current(ShadToken.GridCell);
        canvas.FillRectangle(dirty);
        canvas.FillColor = ShadTheme.Current(ShadToken.GridLine);
        var lineRight = (float)(_colX.Length == 0 ? dirty.Right : Math.Min(Math.Max(_totalWidth - _scrollX, 0), dirty.Right));
        var lineBottom = (float)(_footerH > 0 ? Math.Max(_viewH, dirty.Bottom) : Math.Min(_headerH + _rowY[^1] - _scrollY, Math.Max(_viewH, dirty.Bottom)));
        canvas.FillRectangle(0, 0, Math.Max(lineRight, 0), Math.Max(lineBottom, 0));
        var sheet = _sheet;
        if (sheet is null || _colX.Length == 0)
        {
            return;
        }

        var width = (float)Math.Max(_viewW, dirty.Width);
        var offset = Offset;

        // Hàng chữ cột (A, B, C…) và hàng tiêu đề: cố định phía trên, chỉ trượt ngang theo thanh cuộn.
        var y = 0f;
        if (_lettersH > 0)
        {
            var letters = new string[sheet.Headers.Length + offset];
            for (var i = 0; i < letters.Length; i++)
            {
                letters[i] = i < offset ? string.Empty : GridSheet.ColumnLetters(i - offset);
            }

            DrawPlainRow(canvas, letters, Kind.Head, bold: false, -1, false, y);
            y += (float)LineHeight;
        }

        DrawPlainRow(canvas, offset == 0 ? sheet.Headers : ["", .. sheet.Headers], Kind.Head, bold: true, -1, false, y);

        // Thân bảng: cắt theo vùng giữa tiêu đề và dòng tổng, chỉ vẽ các dòng giao với vùng đó.
        var bodyTop = (float)_headerH;
        var bodyHeight = (float)Math.Max(0, _viewH - _headerH - _footerH);
        canvas.SaveState();
        canvas.ClipRectangle(0, bodyTop, width, bodyHeight);
        var first = FirstRowAt(_scrollY);
        for (var r = first; r < sheet.Rows.Count; r++)
        {
            var top = _rowY[r] - _scrollY;
            if (top > bodyHeight)
            {
                break;
            }

            var height = (float)(_rowY[r + 1] - _rowY[r]);
            canvas.SaveState();
            canvas.Translate(0, bodyTop + (float)top);
            if (sheet.CellStyles is not null)
            {
                DrawExcelRow(canvas, sheet, r, height, width);
            }
            else
            {
                DrawPlainRow(canvas, BodyCells(sheet, r), Kind.Cell, bold: false, r, sheet.Rows[r].IsAlt, 0, sheet.Rows[r].Marked);
            }

            canvas.RestoreState();
        }

        canvas.RestoreState();

        if (sheet.Totals is not null)
        {
            DrawPlainRow(canvas, offset == 0 ? sheet.Totals : ["", .. sheet.Totals], Kind.Total, bold: true, -1, false, (float)(_viewH - _footerH));
        }
    }

    private string[] BodyCells(GridSheet sheet, int row) =>
        Offset == 0 ? sheet.Rows[row].Cells : [(row + 1).ToString(CultureInfo.InvariantCulture), .. sheet.Rows[row].Cells];

    /// <summary>Vẽ một dòng phẳng (tiêu đề, tổng hoặc dòng thường khi không có kiểu Excel) tại <paramref name="top"/>; cột đầu đứng yên.</summary>
    private void DrawPlainRow(ICanvas canvas, string[] cells, Kind baseKind, bool bold, int rowIndex, bool isAlt, float top, bool[]? marked = null)
    {
        var sheet = _sheet!;
        var offset = Offset;
        var frozen = FrozenCount;
        var (selRow, selCol) = _selected;
        canvas.FontSize = (float)FontSizeCell;
        canvas.Font = bold ? Microsoft.Maui.Graphics.Font.DefaultBold : Microsoft.Maui.Graphics.Font.Default;
        canvas.FontColor = ShadTheme.Current(ShadToken.GridText);

        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < _colX.Length && i < cells.Length; i++)
            {
                var isFrozen = i < frozen;
                if ((pass == 0) == isFrozen)
                {
                    continue;
                }

                var x = isFrozen ? _colX[i] : _colX[i] - _scrollX;
                if (!isFrozen && (x + _colW[i] < 0 || x > _viewW))
                {
                    continue;
                }

                var kind = baseKind;
                if (baseKind == Kind.Cell)
                {
                    kind = i < offset ? Kind.Head
                        : selRow == rowIndex && selCol == i ? Kind.Selected
                        : isAlt ? Kind.Alt : Kind.Cell;
                }

                canvas.FillColor = ShadTheme.Current(kind switch
                {
                    Kind.Head => ShadToken.GridHeader,
                    Kind.Total => ShadToken.GridTotal,
                    Kind.Alt => ShadToken.GridStripe,
                    Kind.Selected => ShadToken.GridSelected,
                    _ => ShadToken.GridCell,
                });
                var isMarked = marked is not null && i >= offset && i - offset < marked.Length && marked[i - offset];
                if (isMarked && kind != Kind.Selected)
                {
                    canvas.FillColor = Microsoft.Maui.Controls.Application.Current?.RequestedTheme == AppTheme.Dark
                        ? Color.FromArgb("#7C4A03") : Color.FromArgb("#FDE68A");
                }

                canvas.FillRectangle((float)x, top, (float)_colW[i], (float)RowHeight);

                if (!string.IsNullOrEmpty(cells[i]))
                {
                    var numeric = i >= offset && sheet.Numeric[i - offset];
                    var align = i < offset && baseKind == Kind.Cell ? HorizontalAlignment.Center
                        : numeric ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                    canvas.DrawString(cells[i], (float)x + 6, top, (float)_colW[i] - 12, (float)RowHeight,
                        align, VerticalAlignment.Center, TextFlow.ClipBounds);
                }
            }
        }
    }

    /// <summary>Vẽ một dòng đúng kiểu Excel (gốc toạ độ dòng ở (0,0)): màu nền, phông, căn lề, viền, ô gộp; luôn nền trắng chữ đen như trong Excel.</summary>
    private void DrawExcelRow(ICanvas canvas, GridSheet sheet, int rowIndex, float height, float width)
    {
        var styles = sheet.CellStyles!;
        var ids = sheet.StyleIndex![rowIndex];
        var frozen = FrozenCount;
        var offset = Offset;
        var (selRow, selCol) = _selected;
        var cells = sheet.Rows[rowIndex].Cells;
        var borders = new List<(double X, double W, byte Flags, bool Top, bool Bottom)>();

        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < _colX.Length; i++)
            {
                var isFrozen = i < frozen;
                if ((pass == 0) == isFrozen)
                {
                    continue;
                }

                var x = isFrozen ? _colX[i] : _colX[i] - _scrollX;
                var w = _colW[i];
                if (!isFrozen && (x + w < 0 || x > _viewW))
                {
                    continue;
                }

                var c = i - offset;
                if (c < 0)
                {
                    canvas.FillColor = ShadTheme.Current(ShadToken.GridHeader);
                    canvas.FillRectangle((float)x, 0, (float)w, height);
                    canvas.FontColor = ShadTheme.Current(ShadToken.GridText);
                    canvas.FontSize = (float)FontSizeCell;
                    canvas.Font = Microsoft.Maui.Graphics.Font.Default;
                    canvas.DrawString((rowIndex + 1).ToString(CultureInfo.InvariantCulture), (float)x, 0, (float)w, height, HorizontalAlignment.Center, VerticalAlignment.Center);
                    continue;
                }

                if (c >= ids.Length || c >= cells.Length)
                {
                    continue;
                }

                var style = styles[ids[c]];
                var text = cells[c];
                GridMerge? merge = null;
                if (_anchors.TryGetValue((rowIndex, c), out var anchor))
                {
                    merge = anchor;
                }
                else if (_covered.TryGetValue((rowIndex, c), out var cover))
                {
                    // Cùng dòng với ô đầu: ô đầu đã vẽ cả vùng. Dòng dưới của gộp dọc: chỉ cột đầu vẽ, các cột còn lại đã nằm trong đó.
                    if (cover.Row == rowIndex || c != cover.Col)
                    {
                        continue;
                    }

                    merge = cover;
                    style = styles[sheet.StyleIndex[cover.Row][cover.Col]];
                    text = sheet.Rows[cover.Row].Cells[cover.Col];
                }

                // Phần trên của vùng gộp dọc nằm ở các dòng khác: chữ căn giữa theo cả vùng, mỗi dòng chỉ lộ phần của mình.
                double offsetTop = 0, totalHeight = height;
                var mergeTop = true;
                var mergeBottom = true;
                if (merge is { RowSpan: > 1 } vm)
                {
                    offsetTop = _rowY[rowIndex] - _rowY[vm.Row];
                    totalHeight = _rowY[Math.Min(vm.Row + vm.RowSpan, _rowY.Length - 1)] - _rowY[vm.Row];
                    mergeTop = rowIndex == vm.Row;
                    mergeBottom = rowIndex == vm.Row + vm.RowSpan - 1;
                }

                if (merge is { ColSpan: > 1 } hm)
                {
                    var last = Math.Min(i + hm.ColSpan - 1, _colX.Length - 1);
                    w = _colX[last] + _colW[last] - _colX[i];
                    if (!isFrozen && x + w < 0)
                    {
                        continue;
                    }
                }

                var selected = selRow == rowIndex && selCol == i;
                canvas.FillColor = selected ? ShadTheme.Current(ShadToken.GridSelected)
                    : style.Fill is { } f ? Color.FromUint(f) : Colors.White;
                // Ô sát nhau, không chừa khe: dòng và cột liền một mảng màu như Excel.
                canvas.FillRectangle((float)x, 0, (float)w + 1, height);
                if (style.Fill is null && !selected)
                {
                    // Ô không tô nền thì có đường lưới mặc định mảnh, màu nhạt, như Excel.
                    canvas.FillColor = Color.FromArgb("#E1E1E1");
                    canvas.FillRectangle((float)(x + w), 0, 1, height);
                    canvas.FillRectangle((float)x, height - 1, (float)w + 1, 1);
                }

                if (text.Length > 0)
                {
                    DrawText(canvas, text, style, (float)x, (float)w, height, (float)offsetTop, (float)totalHeight);
                }

                var flags = merge is { } mg ? MergedBorders(sheet, mg) : style.Borders;
                if (flags != 0)
                {
                    borders.Add((x, w, flags, mergeTop, mergeBottom));
                }
            }

            // Viền của lượt này vẽ sau cùng, đè lên màu nền và đường lưới (mỗi cạnh là hình chữ nhật dày 1 điểm ảnh);
            // cột cố định vẽ ở lượt sau nên che cả viền của cột đang cuộn qua phía dưới.
            canvas.FillColor = Color.FromArgb("#1F1F1F");
            foreach (var (bx, bw, flags, top, bottom) in borders)
            {
                if ((flags & 1) != 0) canvas.FillRectangle((float)bx, 0, 1, height);
                if ((flags & 2) != 0) canvas.FillRectangle((float)(bx + bw), 0, 1, height);
                if ((flags & 4) != 0 && top) canvas.FillRectangle((float)bx, 0, (float)bw + 1, 1);
                if ((flags & 8) != 0 && bottom) canvas.FillRectangle((float)bx, height - 1, (float)bw + 1, 1);
            }

            borders.Clear();
        }
    }

    /// <summary>
    /// Viền của cả vùng gộp: Excel lưu viền từng cạnh trên các ô nằm ở rìa vùng (không phải chỉ ô đầu),
    /// nên gom: trái từ cột đầu, phải từ cột cuối, trên từ dòng đầu, dưới từ dòng cuối.
    /// </summary>
    private static byte MergedBorders(GridSheet sheet, GridMerge m)
    {
        var styles = sheet.CellStyles!;
        var index = sheet.StyleIndex!;
        var lastRow = Math.Min(m.Row + m.RowSpan - 1, index.Count - 1);
        byte flags = 0;
        for (var r = m.Row; r <= lastRow; r++)
        {
            var ids = index[r];
            var lastCol = Math.Min(m.Col + m.ColSpan - 1, ids.Length - 1);
            for (var c = m.Col; c <= lastCol; c++)
            {
                var b = styles[ids[c]].Borders;
                if (c == m.Col) flags |= (byte)(b & 1);
                if (c == lastCol) flags |= (byte)(b & 2);
                if (r == m.Row) flags |= (byte)(b & 4);
                if (r == lastRow) flags |= (byte)(b & 8);
            }
        }

        return flags;
    }

    /// <summary>Vẽ chữ một ô. Phông và độ rộng chữ được lưu đệm nên vẽ lại khi cuộn không phải tạo phông và đo chữ cho từng ô nữa.</summary>
    private void DrawText(ICanvas canvas, string text, GridCellStyle style, float x, float w, float height, float offsetTop, float totalHeight)
    {
        var size = (style.FontSize > 0 ? style.FontSize : 10f) * 4f / 3f;
        if (!_fonts.TryGetValue(style, out var font))
        {
            font = new Microsoft.Maui.Graphics.Font(style.FontName ?? "Segoe UI",
                style.Bold ? 700 : 400, style.Italic ? FontStyleType.Italic : FontStyleType.Normal);
            _fonts[style] = font;
        }

        canvas.Font = font;
        canvas.FontSize = size;
        canvas.FontColor = style.FontColor is { } fc ? Color.FromUint(fc) : Colors.Black;

        // Chữ số căn phải, chữ căn trái, trừ khi ô ghi rõ căn lề (như Excel: kiểu chung). Chỉ phân tích số khi cần.
        var align = style.HAlign switch
        {
            1 => HorizontalAlignment.Left,
            2 => HorizontalAlignment.Center,
            3 => HorizontalAlignment.Right,
            _ => LooksNumeric(text) ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        };
        canvas.SaveState();
        canvas.ClipRectangle(x, 0, w, height);
        if (style.Wrap)
        {
            canvas.DrawString(text, x + 2, -offsetTop, w - 4, totalHeight, align, VerticalAlignment.Center, TextFlow.ClipBounds);
        }
        else
        {
            // Một dòng: chữ dài hơn ô thì cắt, không xuống dòng. Chữ ngắn chắc chắn vừa ô thì khỏi đo.
            var fits = text.Length * size * 0.9f + 6 <= w - 4;
            var natural = fits ? 0f : NaturalWidth(canvas, text, style, font, size);
            var overflow = !fits && natural > w - 4;
            canvas.DrawString(text, x + 2, -offsetTop, fits ? w - 4 : Math.Max(w - 4, natural), totalHeight,
                overflow ? HorizontalAlignment.Left : align, VerticalAlignment.Center, TextFlow.OverflowBounds);
        }

        canvas.RestoreState();
    }

    private float NaturalWidth(ICanvas canvas, string text, GridCellStyle style, Microsoft.Maui.Graphics.Font font, float size)
    {
        if (!_naturalWidths.TryGetValue((text, style), out var width))
        {
            width = canvas.GetStringSize(text, font, size).Width + 6;
            _naturalWidths[(text, style)] = width;
        }

        return width;
    }

    private static bool LooksNumeric(string text)
    {
        var c = text[0];
        if (!(char.IsDigit(c) || c is '-' or '+' or '.' or ',' or '('))
        {
            return false;
        }

        return double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out _)
               || double.TryParse(text, NumberStyles.Any, VietnameseCulture, out _);
    }
}
