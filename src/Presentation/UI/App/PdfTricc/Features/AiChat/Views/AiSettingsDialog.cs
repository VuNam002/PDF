using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Cài đặt trợ lý AI: chọn nhà cung cấp, tên model và nhập khóa API.</summary>
public sealed class AiSettingsDialog(IMcpHost mcpHost)
{
    private static readonly (AiProvider Provider, string Label)[] Providers =
    [
        (AiProvider.Claude, "Claude (Anthropic)"),
        (AiProvider.OpenAi, "ChatGPT (OpenAI)"),
        (AiProvider.Gemini, "Gemini (Google)"),
        (AiProvider.DeepSeek, "DeepSeek"),
        (AiProvider.Ollama, "Trên máy (Ollama)"),
    ];

    public async Task ShowAsync()
    {
        var provider = AiSettings.Provider;
        var key = await AiSettings.GetApiKeyAsync(provider) ?? string.Empty;
        OverlayHandle? handle = null;

        var picker = new Select { Title = "Nhà cung cấp" };
        foreach (var (_, label) in Providers)
        {
            picker.Items.Add(label);
        }

        picker.SelectedIndex = Math.Max(0, Array.FindIndex(Providers, p => p.Provider == provider));

        var model = new Select { Title = "Chọn model" };
        var savedModel = AiSettings.Model;
        AiProvider? modelFilledFor = null;

        void FillModels(AiProvider p, string? prefer)
        {
            model.Items.Clear();
            var items = new List<string>(ModelChoices(p));
            if (!string.IsNullOrWhiteSpace(prefer) && !items.Contains(prefer!))
            {
                items.Insert(0, prefer!); // model tự chọn trước đó vẫn giữ trong danh sách
            }

            foreach (var name in items)
            {
                model.Items.Add(name);
            }

            model.SelectedIndex = prefer is null ? 0 : Math.Max(0, items.IndexOf(prefer!));
        }

        var apiKey = new Input { Text = key, Placeholder = "Dán khóa API vào đây", IsPassword = true };
        var note = new Label { FontSize = 12 };
        note.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);

        AiProvider Chosen() => Providers[Math.Clamp(picker.SelectedIndex, 0, Providers.Length - 1)].Provider;

        var login = new ShadButton { Size = ButtonSize.Sm, Variant = ButtonVariant.Outline };
        login.Clicked += (_, _) =>
        {
            var chosen = Chosen();
            if (AiSettings.UseLogin(chosen))
            {
                AiSettings.SignOutLogin(chosen);
                AiSettings.RaiseChanged();
            }
            else if (chosen == AiProvider.Claude)
            {
                new ClaudeLoginDialog().ShowAsync().FireAndForget();
            }
            else
            {
                new ProviderLoginDialog(chosen).ShowAsync().FireAndForget();
            }

            handle?.Close();
        };

        var loginRow = new SettingRow { Title = "Đăng nhập tài khoản", Trailing = login };
        var keyRow = new SettingRow { Title = "Khóa API", Trailing = Wrap(apiKey, 220) };

        var keyLoadedFor = provider;
        async void ReloadKey(AiProvider p)
        {
            var value = await AiSettings.GetApiKeyAsync(p) ?? string.Empty;
            if (Chosen() == p)
            {
                apiKey.Text = value;
            }
        }

        void Sync()
        {
            var chosen = Chosen();
            var usingLogin = AiSettings.UseLogin(chosen);
            loginRow.IsVisible = AiSettings.LoginSupported(chosen);
            login.Text = usingLogin ? "Đăng xuất" : "Đăng nhập";
            keyRow.IsVisible = chosen != AiProvider.Ollama && !usingLogin;
            if (keyRow.IsVisible && keyLoadedFor != chosen)
            {
                keyLoadedFor = chosen;
                ReloadKey(chosen);
            }
            note.Text = chosen switch
            {
                AiProvider.Claude => usingLogin
                    ? "Đang dùng tài khoản Claude đã đăng nhập (gói Pro/Max)."
                    : "Lấy khóa ở console.anthropic.com, hoặc bấm Đăng nhập để dùng gói Claude Pro/Max.",
                AiProvider.OpenAi => usingLogin
                    ? "Đang dùng tài khoản ChatGPT đã đăng nhập (thử nghiệm)."
                    : "Lấy khóa ở platform.openai.com, hoặc bấm Đăng nhập để dùng tài khoản ChatGPT (thử nghiệm).",
                AiProvider.Gemini => usingLogin
                    ? "Đang dùng tài khoản Google đã đăng nhập (thử nghiệm)."
                    : "Lấy khóa miễn phí ở aistudio.google.com, hoặc bấm Đăng nhập bằng Google (thử nghiệm).",
                AiProvider.DeepSeek => "Lấy khóa ở platform.deepseek.com. Chat gọi mạng tới DeepSeek.",
                _ => "Cần cài Ollama (ollama.com) đang chạy và đã tải model (vd: ollama pull llama3.1). Chạy ngay trên máy, không cần mạng, không cần khóa.",
            };

            if (modelFilledFor != chosen)
            {
                FillModels(chosen, modelFilledFor is null ? savedModel : null); // lần đầu giữ model đã lưu; đổi nhà cung cấp thì về mặc định của họ
                modelFilledFor = chosen;
            }
        }

        picker.SelectedIndexChanged += (_, _) => Sync();
        Sync();

        var mcp = new ShadButton { Text = "Quản lý", Size = ButtonSize.Sm, Variant = ButtonVariant.Outline };
        mcp.Clicked += (_, _) => new McpServersDialog(mcpHost).ShowAsync().FireAndForget();

        var body = new Card
        {
            Padding = 0,
            Content = new VerticalStackLayout
            {
                Children =
                {
                    new SettingRow { Title = "Nhà cung cấp", Trailing = Wrap(picker, 220) },
                    new Separator(),
                    new SettingRow { Title = "Model", Trailing = Wrap(model, 220) },
                    new Separator(),
                    loginRow,
                    keyRow,
                    new Separator(),
                    new SettingRow { Title = "Máy chủ MCP", Trailing = mcp },
                    new Separator(),
                    new Grid { Padding = new Thickness(14, 8), Children = { note } },
                },
            },
        };

        var save = new ShadButton { Text = "Lưu" };
        save.Clicked += async (_, _) =>
        {
            var chosen = Chosen();
            AiSettings.Provider = chosen;
            AiSettings.Model = model.SelectedIndex >= 0 && model.SelectedIndex < model.Items.Count
                ? model.Items[model.SelectedIndex]
                : AiSettings.DefaultModel(chosen);
            if (chosen != AiProvider.Ollama && !AiSettings.UseLogin(chosen))
            {
                await AiSettings.SetApiKeyAsync(chosen, apiKey.Text ?? string.Empty);
            }

            AiSettings.RaiseChanged();
            handle?.Close();
        };

        handle = ShadDialog.Show(body, "Trợ lý AI", "Chọn AI và nhập khóa. Khóa được lưu mã hóa trên máy bạn.", save, width: 460);
    }

    private static string[] ModelChoices(AiProvider provider) => provider switch
    {
        AiProvider.Claude => ["claude-sonnet-4-5", "claude-opus-4-1", "claude-3-5-haiku-latest"],
        AiProvider.OpenAi => ["gpt-4o", "gpt-4o-mini", "gpt-4.1", "o4-mini"],
        AiProvider.Gemini => ["gemini-2.0-flash", "gemini-2.5-flash", "gemini-2.5-pro", "gemini-1.5-flash"],
        AiProvider.DeepSeek => ["deepseek-chat", "deepseek-reasoner"],
        _ => ["llama3.1", "llama3.2", "qwen2.5", "mistral"],
    };

    private static View Wrap(View control, double width)
    {
        control.WidthRequest = width;
        control.HorizontalOptions = LayoutOptions.End;
        return control;
    }
}
