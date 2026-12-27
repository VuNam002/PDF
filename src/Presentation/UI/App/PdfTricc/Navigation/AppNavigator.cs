using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc;

public sealed class AppNavigator(IToastService toast) : IAppNavigator
{
    public IToastService Toast { get; } = toast;

    public Task ShowAlertAsync(string title, string message, string close = "OK", MessageKind kind = MessageKind.Info) =>
        ShadDialog.AskAsync(title, message, IconFor(kind), (close, ButtonVariant.Default));

    public Task<bool> ConfirmAsync(string title, string message, string accept = "OK", string cancel = "Huỷ", bool destructive = false, MessageKind kind = MessageKind.Info) =>
        ShadDialog.ConfirmAsync(title, message, accept, cancel, destructive, IconFor(kind));

    public Task<bool?> AskSaveAsync(string title, string message) => ChooseAsync(title, message, "Lưu", "Không lưu", kind: MessageKind.Save);

    public async Task<bool?> ChooseAsync(string title, string message, string first, string second, string cancel = "Huỷ", MessageKind kind = MessageKind.Info) =>
        await ShadDialog.AskAsync(title, message, IconFor(kind), (first, ButtonVariant.Default), (second, ButtonVariant.Outline), (cancel, ButtonVariant.Outline)) switch
        {
            0 => true,
            1 => false,
            _ => null,
        };

    public async Task<string?> PromptPasswordAsync(string title, string message, string? error = null)
    {
        var done = new TaskCompletionSource<string?>();
        OverlayHandle? handle = null;
        var input = new Input { IsPassword = true, Placeholder = "Mật khẩu" };
        var body = new VerticalStackLayout { Spacing = 8, Children = { input } };
        if (error is not null)
        {
            body.Children.Add(new Label { Text = error, FontSize = 13, TextColor = ShadcnColors.Destructive });
        }

        var cancel = new ShadButton { Text = "Huỷ", Variant = ButtonVariant.Outline };
        var accept = new ShadButton { Text = "Mở khoá", IsEnabled = false };
        input.TextChanged += (_, e) => accept.IsEnabled = !string.IsNullOrEmpty(e.NewTextValue);
        void Accept()
        {
            if (!string.IsNullOrEmpty(input.Text))
            {
                done.TrySetResult(input.Text);
                handle?.Close();
            }
        }

        input.Completed += (_, _) => Accept();
        accept.Clicked += (_, _) => Accept();
        cancel.Clicked += (_, _) => handle?.Close();
        handle = ShadDialog.ShowMessage(title, message, IconFor(MessageKind.Password), body, accept, cancel);
        if (handle is null)
        {
            return null;
        }

        handle.Closed += (_, _) => done.TrySetResult(null);
        input.Loaded += (_, _) => input.Focus();
        return await done.Task;
    }

    internal static (string, Color) IconFor(MessageKind kind) => kind switch
    {
        MessageKind.Save => (LucideIcons.Save, ShadcnColors.AccentSky),
        MessageKind.Replace => (LucideIcons.TriangleAlert, ShadcnColors.AccentAmber),
        MessageKind.Restore => (LucideIcons.History, ShadcnColors.AccentEmerald),
        MessageKind.Signature => (LucideIcons.FileSignature, ShadcnColors.AccentPurple),
        MessageKind.LongText => (LucideIcons.WrapText, ShadcnColors.AccentIndigo),
        MessageKind.PageFull => (LucideIcons.FilePlus, ShadcnColors.AccentIndigo),
        MessageKind.Password => (LucideIcons.LockKeyhole, ShadcnColors.AccentAmber),
        MessageKind.License => (LucideIcons.KeyRound, ShadcnColors.AccentEmerald),
        MessageKind.About => ("pdf_logo.png", ShadcnColors.AccentRed),
        _ => (LucideIcons.Info, ShadcnColors.AccentSky),
    };
}
