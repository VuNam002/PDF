using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Editor.Views;

public enum FormAnswer
{
    Cancel,
    Accept,
    Remove,
}

internal static class FormDialog
{
    public static bool IsOpen => _open is not null;

    private static OverlayHandle? _open;
    public static void Cancel() => _open?.Close();

    public static async Task<FormAnswer> ShowAsync(string title, string? description, string accept, string? remove, params (string Label, View Input)[] fields)
    {
        var done = new TaskCompletionSource<FormAnswer>();
        OverlayHandle? handle = null;
        var body = new VerticalStackLayout { Spacing = 12 };
        foreach (var (label, input) in fields)
        {
            var field = new VerticalStackLayout { Spacing = 4 };
            if (label.Length > 0)
            {
                field.Children.Add(new Label { Text = label, FontSize = 13 });
            }

            field.Children.Add(input);
            body.Children.Add(field);
            if (input is Entry entry)
            {
                entry.Completed += (_, _) => Finish(FormAnswer.Accept);
            }
        }

        if (fields.Select(f => f.Input).FirstOrDefault(i => i is Entry or Microsoft.Maui.Controls.Editor) is { } first)
        {
            first.Loaded += (_, _) =>
            {
                first.Focus();
                if (first is Entry { Text.Length: > 0 } filled) 
                {
                    filled.CursorPosition = 0;
                    filled.SelectionLength = filled.Text.Length;
                }
            };
        }

        var footer = new HorizontalStackLayout { Spacing = 8 };
        if (remove is not null)
        {
            footer.Children.Add(Button(remove, ButtonVariant.Outline, FormAnswer.Remove));
        }

        if (accept != "Đóng")
        {
            footer.Children.Add(Button("Huỷ", ButtonVariant.Outline, FormAnswer.Cancel));
        }

        footer.Children.Add(Button(accept, ButtonVariant.Default, FormAnswer.Accept));
        handle = ShadDialog.Show(body, title, description, footer, width: 460, dismissOnOutside: false);
        if (handle is null)
        {
            return FormAnswer.Cancel;
        }

        _open = handle;
        handle.Closed += (_, _) =>
        {
            _open = null;
            done.TrySetResult(FormAnswer.Cancel);
        };
        return await done.Task;

        ShadButton Button(string text, ButtonVariant variant, FormAnswer answer)
        {
            var button = new ShadButton { Text = text, Variant = variant };
            button.Clicked += (_, _) => Finish(answer);
            return button;
        }

        void Finish(FormAnswer answer)
        {
            done.TrySetResult(answer);
            handle?.Close();
        }
    }

    public static Select Choice(int selected, params string[] items) => new() { ItemsSource = items, SelectedIndex = selected };
}
