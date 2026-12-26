using System.ComponentModel;

namespace PdfTricc;

/// <summary>Một tab ở mép trên cửa sổ: trang chủ hoặc một file đang mở.</summary>
public sealed partial class AppTab : ObservableObject
{
    private readonly string _title;

    [ObservableProperty]
    private bool _isActive;

    public AppTab(string route, string title, View view, EditorPageViewModel? editor = null)
    {
        (Route, _title, View, Editor) = (route, title, view, editor);
        if (editor is not null)
        {
            editor.PropertyChanged += OnEditorChanged;
        }
    }

    public string Route { get; }

    public View View { get; }

    /// <summary>null là tab không phải file.</summary>
    public EditorPageViewModel? Editor { get; }

    public string Title => Editor?.FileName ?? _title;

    /// <summary>Đường dẫn đầy đủ, hiện khi rê chuột: hai file cùng tên thì phân biệt nhờ nó.</summary>
    public string Tip => Editor?.CurrentPath ?? _title;

    public bool HasUnsavedChanges => Editor is { HasUnsavedChanges: true };

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditorPageViewModel.FileName) or nameof(EditorPageViewModel.HasUnsavedChanges))
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Tip));
            OnPropertyChanged(nameof(HasUnsavedChanges));
        }
    }
}
