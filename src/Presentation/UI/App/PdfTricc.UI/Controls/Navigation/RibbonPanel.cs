namespace PdfTricc.UI.Controls;

/// <summary>
/// Các nhóm lệnh của một thẻ. Cửa sổ hẹp thì tự gọn từng bậc như Word, tính từ nhóm ngoài cùng bên phải: nút nhỏ chỉ còn biểu tượng,
/// rồi các nhóm sát lại, sau cùng nút lớn cũng chỉ còn biểu tượng. Tên lệnh vẫn hiện khi rê chuột.
/// </summary>
public class RibbonPanel : HorizontalStackLayout
{
    // Bề rộng thật của từng thẻ ở mỗi bậc; dùng chung để mở file sau là đúng ngay, không phải gọn dần từ đầu.
    private static readonly Dictionary<(string Panel, int Level), double> Widths = [];

    private readonly List<Action<bool>> _steps = [];
    private ScrollView? _view;
    private int _level;
    private IDispatcherTimer? _settle;

    public RibbonPanel()
    {
        Loaded += (_, _) => Attach();
        SizeChanged += (_, _) => RememberLater();
    }

    private string Key => StyleId ?? string.Empty;

    private void Attach()
    {
        if (_view is null)
        {
            for (var parent = Parent; parent is not null && _view is null; parent = parent.Parent)
            {
                _view = parent as ScrollView;
            }

            if (_view is null)
            {
                return;
            }

            _view.SizeChanged += (_, _) => Fit(measure: true);
            var groups = Children.OfType<RibbonGroup>().Reverse().ToList();
            foreach (var group in groups.Where(g => g.Buttons.Any(b => !b.IsLarge && b.HasLabel)))
            {
                _steps.Add(on => group.Compact(on, large: false));
            }

            _steps.Add(on => groups.ForEach(g => g.Tighten(on)));
            foreach (var group in groups.Where(g => g.Buttons.Any(b => b.IsLarge)))
            {
                _steps.Add(on => group.Compact(on, large: true));
            }
        }

        Fit();
        RememberLater();
    }

    // Biểu tượng nạp xong mới biết bề rộng thật, nên chờ thẻ thôi đổi cỡ rồi mới ghi lại.
    private void RememberLater()
    {
        if (_settle is null)
        {
            _settle = Dispatcher.CreateTimer();
            _settle.Interval = TimeSpan.FromMilliseconds(60);
            _settle.IsRepeating = false;
            _settle.Tick += (_, _) =>
            {
                if (IsVisible && Width > 0 && _view is not null)
                {
                    Widths[(Key, _level)] = Width;
                    Fit(measure: true);
                }
            };
        }

        _settle.Stop();
        _settle.Start();
    }

    /// <param name="measure">Gọn thử rồi đo luôn các bậc chưa biết; chỉ làm khi thẻ đã hiện đủ.</param>
    private void Fit(bool measure = false)
    {
        if (_view is not { Width: > 0 } view || !IsVisible)
        {
            return;
        }

        var level = 0;
        while (level < _steps.Count && Widths.TryGetValue((Key, level), out var width) && width > view.Width + 0.5)
        {
            level++;
        }

        for (; _level < level; _level++)
        {
            _steps[_level](true);
        }

        while (measure && _level == level && level < _steps.Count && !Widths.ContainsKey((Key, level)))
        {
            var width = Measure(double.PositiveInfinity, double.PositiveInfinity).Request.Width;
            Widths[(Key, level)] = width;
            if (width <= view.Width + 0.5)
            {
                return;
            }

            _steps[_level](true);
            level = ++_level;
        }

        for (; _level > level; _level--)
        {
            _steps[_level - 1](false);
        }
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(IsVisible) && _steps is not null)
        {
            Fit(); // cửa sổ có thể đã đổi cỡ trong lúc thẻ này ẩn
            RememberLater();
        }
    }
}
