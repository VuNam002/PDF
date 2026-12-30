using System.ComponentModel;

namespace PdfTricc;

/// <summary>Một tab ở mép trên cửa sổ: trang chủ hoặc một file đang mở.</summary>
public sealed partial class AppTab : ObservableObject
{
    private readonly string _title;

    [ObservableProperty]
    private bool _isActive;

    public AppTab(string route, string title, View view, EditorPageViewModel? editor = null, WordPageViewModel? word = null, View? host = null)
    {
        (Route, _title, View, Editor, Word, Host) = (route, title, view, editor, word, host ?? view);
        if (editor is not null)
        {
            editor.PropertyChanged += OnEditorChanged;
        }

        if (word is not null)
        {
            word.PropertyChanged += OnEditorChanged;
        }
    }

    public string Route { get; }

    public View View { get; }

    /// <summary>Thứ gắn vào cửa sổ: chính <see cref="View"/>, hoặc khung bọc nó để có thêm trợ lý AI.</summary>
    public View Host { get; }

    /// <summary>null là tab không phải file PDF.</summary>
    public EditorPageViewModel? Editor { get; }

    /// <summary>null là tab không phải tài liệu Word.</summary>
    public WordPageViewModel? Word { get; }

    /// <summary>File đang mở trong tab; null là trang chủ, chuyển đổi hoặc file chưa lưu lần nào.</summary>
    public string? Path => Editor?.CurrentPath ?? Word?.CurrentPath;

    public string Title => Editor?.FileName ?? Word?.FileName ?? _title;

    /// <summary>Đường dẫn đầy đủ, hiện khi rê chuột: hai file cùng tên thì phân biệt nhờ nó.</summary>
    public string Tip => Path ?? Title;

    public bool HasUnsavedChanges => Editor is { HasUnsavedChanges: true } || Word is { HasUnsavedChanges: true };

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
