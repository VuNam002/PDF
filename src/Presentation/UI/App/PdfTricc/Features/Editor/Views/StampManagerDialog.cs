using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Infrastructure.Stamps;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Quản lý dấu đã lưu: nhóm ở bên trái, các dấu bên phải; tạo, sửa, xoá.</summary>
internal sealed class StampManagerDialog(StampLibrary library, IReadOnlyList<string> fonts)
{
    private const double ListHeight = 360;

    private readonly HashSet<string> _picked = [];
    private readonly VerticalStackLayout _categories = new() { Spacing = 2 };
    private readonly FlexLayout _stamps = new() { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, AlignContent = Microsoft.Maui.Layouts.FlexAlignContent.Start, AlignItems = Microsoft.Maui.Layouts.FlexAlignItems.Start };
    private readonly VerticalStackLayout _empty = new() { Spacing = 12, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly ShadCheckbox _all = new() { Text = "Chọn tất cả", VerticalOptions = LayoutOptions.Center };
    private ShadButton? _rename;
    private ShadButton? _removeCategory;
    private ShadButton? _edit;
    private ShadButton? _delete;
    private string? _category; // null là mọi nhóm
    private bool _isUpdating;

    public static async Task ShowAsync(StampLibrary library, IReadOnlyList<string> fonts) => await new StampManagerDialog(library, fonts).RunAsync();

    private List<CustomStamp> Shown => [.. library.Stamps.Where(s => _category is null || s.Category == _category)];

    private async Task RunAsync()
    {
        var closed = new TaskCompletionSource();
        _rename = IconButton(LucideIcons.Pencil, "Đổi tên nhóm", RenameCategoryAsync);
        _removeCategory = IconButton(LucideIcons.Trash2, "Xoá nhóm", DeleteCategoryAsync);
        var tools = new HorizontalStackLayout { Spacing = 4, Children = { IconButton(LucideIcons.Plus, "Thêm nhóm", AddCategoryAsync), _rename, _removeCategory } };
        var left = new Grid { RowDefinitions = [new(new GridLength(40)), new(new GridLength(ListHeight))], Padding = new Thickness(6, 4) };
        left.Add(tools, 0, 0);
        left.Add(new ScrollView { Content = _categories }, 0, 1);
        var leftBox = new Border { Content = left, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 } };
        leftBox.SetToken(VisualElement.BackgroundColorProperty, ShadToken.Muted);

        _edit = TextButton("Sửa", EditAsync);
        _delete = TextButton("Xoá", DeleteAsync);
        var bar = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        bar.Add(_all, 0);
        bar.Add(_edit, 1);
        bar.Add(_delete, 2);
        bar.Add(TextButton("Tạo dấu", CreateAsync), 4);
        var none = Shad.Text("Chưa có dấu nào ở đây", 14, false, ShadToken.MutedForeground);
        none.HorizontalOptions = LayoutOptions.Center;
        _empty.Children.Add(none);
        _empty.Children.Add(TextButton("Tạo dấu", CreateAsync));
        var right = new Grid { RowDefinitions = [new(new GridLength(40)), new(new GridLength(ListHeight))] };
        right.Add(bar, 0, 0);
        right.Add(new ScrollView { Content = _stamps }, 0, 1);
        right.Add(_empty, 0, 1);

        var body = new Grid { ColumnDefinitions = [new(new GridLength(180)), new(GridLength.Star)], ColumnSpacing = 14 };
        body.Add(leftBox, 0);
        body.Add(right, 1);
        _all.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShadCheckbox.IsChecked) && !_isUpdating)
            {
                _picked.Clear();
                if (_all.IsChecked)
                {
                    _picked.UnionWith(Shown.Select(s => s.Id));
                }

                Refresh();
            }
        };
        Refresh();
        if (ShadDialog.Show(body, "Quản lý dấu", width: 740, dismissOnOutside: false) is { } handle)
        {
            handle.Closed += (_, _) => closed.TrySetResult();
            await closed.Task;
        }
    }

    private void Refresh()
    {
        if (_category is not null && !library.Categories.Contains(_category))
        {
            _category = null;
        }

        var shown = Shown;
        _picked.IntersectWith(shown.Select(s => s.Id));
        _categories.Children.Clear();
        _categories.Children.Add(CategoryRow("Tất cả", null, library.Stamps.Count));
        foreach (var category in library.Categories)
        {
            _categories.Children.Add(CategoryRow(category, category, library.Stamps.Count(s => s.Category == category)));
        }

        _stamps.Children.Clear();
        foreach (var stamp in shown)
        {
            _stamps.Children.Add(Cell(stamp));
        }

        _empty.IsVisible = shown.Count == 0;
        _isUpdating = true;
        _all.IsChecked = shown.Count > 0 && _picked.Count == shown.Count;
        _all.IsEnabled = shown.Count > 0;
        _isUpdating = false;
        ShowButtons();
    }

    private void ShowButtons()
    {
        _rename!.IsEnabled = _removeCategory!.IsEnabled = _category is not null;
        _edit!.IsEnabled = _picked.Count == 1;
        _delete!.IsEnabled = _picked.Count > 0;
    }

    private Border CategoryRow(string text, string? category, int count)
    {
        var isOn = category == _category;
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 6 };
        var name = Shad.Text(text, 13, isOn, isOn ? ShadToken.Primary : ShadToken.Foreground);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        grid.Add(name, 0);
        grid.Add(Shad.Text($"{count}", 12, false, ShadToken.MutedForeground), 1);
        return Shad.HoverRow(grid, () =>
        {
            _category = category;
            _picked.Clear();
            Refresh();
        });
    }

    private Border Cell(CustomStamp stamp)
    {
        var isOn = _picked.Contains(stamp.Id);
        var name = Shad.Text(stamp.Name, 12);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.HorizontalTextAlignment = TextAlignment.Center;
        var cell = new Border
        {
            WidthRequest = 154,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = 6,
            StrokeThickness = isOn ? 2 : ShadTheme.Hairline,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Colors.Transparent,
            Content = new VerticalStackLayout { Spacing = 4, InputTransparent = true, Children = { StampMenu.Paper(StampPictures.Thumbnail(library, stamp, 120, 70)), name } },
        };
        cell.SetTokenBrush(Border.StrokeProperty, isOn ? ShadToken.Primary : ShadToken.Border);
        ToolTipProperties.SetText(cell, $"{stamp.Name} ({stamp.Category})");
        SemanticProperties.SetDescription(cell, $"Dấu {stamp.Name}");
        Shad.OnTap(cell, () =>
        {
            if (!_picked.Remove(stamp.Id))
            {
                _picked.Add(stamp.Id);
            }

            Refresh();
        });
        return cell;
    }

    private async Task CreateAsync()
    {
        if (await StampDialog.ShowAsync(library, fonts) is { } made)
        {
            _category = library.Stamps.FirstOrDefault(s => s.Id == made.Stamp.Id)?.Category ?? _category;
        }
    }

    private async Task EditAsync()
    {
        if (library.Stamps.FirstOrDefault(s => _picked.Contains(s.Id)) is { } stamp)
        {
            await StampDialog.ShowAsync(library, fonts, stamp);
        }
    }

    private async Task DeleteAsync()
    {
        if (await ShadDialog.ConfirmAsync($"Xoá {_picked.Count} dấu?", "Dấu đã đóng trong các file không bị ảnh hưởng. Không lấy lại được dấu đã xoá.", "Xoá", destructive: true))
        {
            library.Delete([.. _picked]);
        }
    }

    private async Task AddCategoryAsync()
    {
        if (await AskNameAsync("Thêm nhóm", string.Empty) is { } name)
        {
            _category = library.AddCategory(name) ? name : Taken(name);
        }
    }

    private async Task RenameCategoryAsync()
    {
        if (_category is { } old && await AskNameAsync("Đổi tên nhóm", old) is { } name)
        {
            _category = library.RenameCategory(old, name) ? name : Taken(name);
        }
    }

    private string? Taken(string name)
    {
        Toaster.Warning("Đã có nhóm này", $"Nhóm “{name}” đã có, hãy đặt tên khác.");
        return _category;
    }

    private async Task DeleteCategoryAsync()
    {
        if (_category is not { } name)
        {
            return;
        }

        var count = Shown.Count;
        if (count == 0 || await ShadDialog.ConfirmAsync($"Xoá nhóm “{name}”?", $"{count} dấu trong nhóm cũng bị xoá và không lấy lại được. Dấu đã đóng trong các file không bị ảnh hưởng.", "Xoá", destructive: true))
        {
            library.DeleteCategory(name);
        }
    }

    private static async Task<string?> AskNameAsync(string title, string text)
    {
        var input = new Input { Text = text, MaxLength = 60 };
        return await FormDialog.ShowAsync(title, null, "Đồng ý", null, ("Tên nhóm", input)) == FormAnswer.Accept && input.Text?.Trim() is { Length: > 0 } name ? name : null;
    }

    private ShadButton TextButton(string text, Func<Task> run) => Hook(new ShadButton { Text = text, Variant = ButtonVariant.Outline, Size = ButtonSize.Sm, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center }, run);

    private ShadButton IconButton(string icon, string tip, Func<Task> run)
    {
        var button = new RibbonButton { Icon = icon, WidthRequest = 32, HeightRequest = 32, Padding = 0 };
        ToolTipProperties.SetText(button, tip);
        SemanticProperties.SetDescription(button, tip);
        return Hook(button, run);
    }

    private ShadButton Hook(ShadButton button, Func<Task> run)
    {
        button.Clicked += async (_, _) =>
        {
            try
            {
                await run();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Không đổi được kho con dấu");
                Toaster.Error("Không lưu được thay đổi", "Hãy thử lại.");
            }

            Refresh();
        };
        return button;
    }
}
