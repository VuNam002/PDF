using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

/// <summary>
/// Cột nút biểu tượng xếp dọc. Nền xanh của nút đang dùng là một mảng chung, bấm nút khác thì mảng đó trượt tới thay vì tắt chỗ này bật chỗ kia.
/// </summary>
public class RibbonRail : Grid
{
    private readonly BoxView _mark = new() { InputTransparent = true, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Start, Opacity = 0 };
    private readonly VerticalStackLayout _stack = new();
    private readonly List<RibbonButton> _buttons = [];
    private RibbonButton? _marked;
    private bool _waiting;

    public RibbonRail()
    {
        _mark.SetToken(BoxView.ColorProperty, ShadToken.Accent);
        base.Children.Add(_mark);
        base.Children.Add(_stack);
    }

    public double Spacing
    {
        get => _stack.Spacing;
        set => _stack.Spacing = value;
    }

    protected override void OnChildAdded(Element child)
    {
        base.OnChildAdded(child);
        if (child is RibbonButton button)
        {
            // Khai báo trong XAML là con trực tiếp cho gọn; chuyển vào cột xếp dọc nằm trên mảng nền.
            base.Children.Remove(button);
            _buttons.Add(button);
            _stack.Children.Add(button);
            button.HasOwnMark = false;
            button.SizeChanged += (_, _) => Dispatcher.Dispatch(() => Place(animate: false)); // cột dàn xong trước các nút bên trong
            button.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(RibbonButton.IsActive))
                {
                    Update();
                }
            };
        }
    }

    // Đổi công cụ là tắt nút cũ rồi bật nút mới: chờ xong cả hai.
    private void Update()
    {
        if (!_waiting)
        {
            _waiting = true;
            Dispatcher.Dispatch(() =>
            {
                _waiting = false;
                Place(animate: true);
            });
        }
    }

    private void Place(bool animate)
    {
        var next = _buttons.FirstOrDefault(b => b.IsActive);
        if (next is null)
        {
            _marked = null;
            Motion.Fade(_mark, show: false, animate);
            return;
        }

        if (next.Height <= 0)
        {
            return; // chưa dàn xong, SizeChanged của nút gọi lại
        }

        (_mark.WidthRequest, _mark.HeightRequest, _mark.CornerRadius) = (next.Width, next.Height, next.CornerRadius);
        Motion.Glide(_mark, next.Y, animate && _marked is not null);
        Motion.Fade(_mark, show: true, animate);
        _marked = next;
    }
}
