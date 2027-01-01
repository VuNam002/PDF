using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Infrastructure.Ai.Antigravity;
using PdfTricc.Infrastructure.Ai.ClaudeCode;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Cài đặt trợ lý AI: chọn nhà cung cấp, tên model và nhập khóa API.</summary>
public sealed class AiSettingsDialog(IMcpHost mcpHost, ExternalTools external)
{
    private static readonly (AiProvider Provider, string Label)[] Providers =
    [
        (AiProvider.ClaudeCode, "Claude Code (gói Claude)"),
        (AiProvider.Antigravity, "Gemini (tài khoản Google)"),
        (AiProvider.Claude, "Claude (Anthropic)"),
        (AiProvider.OpenAi, "ChatGPT (OpenAI)"),
        (AiProvider.Gemini, "Gemini (khóa API)"),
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
        var antigravityReady = false;

        void FillModels(AiProvider p, string? prefer, IEnumerable<string>? more = null)
        {
            model.Items.Clear();
            var items = new List<string>(AiSettings.ModelChoices(p).Concat(more ?? []));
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
            if (chosen == AiProvider.ClaudeCode)
            {
                if (ClaudeCodeCli.Find() is null)
                {
                    Browser.Default.OpenAsync(ClaudeCodeCli.InstallUrl, BrowserLaunchMode.SystemPreferred).FireAndForget();
                    return;
                }

                new ClaudeCodeLoginDialog().ShowAsync().FireAndForget();
            }
            else if (chosen == AiProvider.Antigravity)
            {
                if (AntigravityCli.Find() is null)
                {
                    Browser.Default.OpenAsync(AntigravityCli.InstallUrl, BrowserLaunchMode.SystemPreferred).FireAndForget();
                    return;
                }

                new AntigravityLoginDialog(otherAccount: antigravityReady).ShowAsync().FireAndForget();
            }
            else if (AiSettings.UseLogin(chosen))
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

        async Task CheckClaudeCodeAsync()
        {
            var installed = ClaudeCodeCli.Find() is not null;
            login.Text = installed ? "Đăng nhập" : "Cách cài";
            note.Text = installed ? "Đang xem Claude Code đã đăng nhập chưa…" : "Máy này chưa cài Claude Code. Cài xong thì mở lại cửa sổ này.";
            if (!installed)
            {
                return;
            }

            var signedIn = await ClaudeCodeCli.IsSignedInAsync();
            if (Chosen() == AiProvider.ClaudeCode)
            {
                login.Text = signedIn ? "Đổi tài khoản" : "Đăng nhập";
                note.Text = signedIn
                    ? "Claude Code trên máy đã đăng nhập, bấm Lưu là dùng được. Tính vào gói Claude của bạn, không cần khóa API. Claude chỉ dùng được công cụ PDF của app, không đụng tới file khác."
                    : "Bấm Đăng nhập để dùng gói Claude của bạn qua Claude Code, không cần khóa API.";
            }
        }

        async Task CheckAntigravityAsync()
        {
            var installed = AntigravityCli.Find() is not null;
            login.Text = installed ? "Đăng nhập" : "Cách cài";
            note.Text = installed ? "Đang xem Antigravity đã đăng nhập Google chưa…" : "Máy này chưa cài Antigravity CLI của Google. Cài xong thì mở lại cửa sổ này, hoặc chọn Gemini (khóa API).";
            if (!installed)
            {
                return;
            }

            antigravityReady = await AntigravityCli.IsSignedInAsync();
            if (Chosen() != AiProvider.Antigravity)
            {
                return;
            }

            login.Text = antigravityReady ? "Đổi tài khoản" : "Đăng nhập";
            note.Text = antigravityReady
                ? "Đã đăng nhập Google qua Antigravity, bấm Lưu là dùng được. Không cần khóa API. Gemini chỉ dùng được công cụ PDF của app, không đụng tới file khác."
                : "Bấm Đăng nhập để dùng Gemini bằng tài khoản Google qua Antigravity, không cần khóa API.";
            if (antigravityReady && await AntigravityCli.ListModelsAsync() is { Count: > 0 } names && Chosen() == AiProvider.Antigravity)
            {
                FillModels(AiProvider.Antigravity, model.SelectedIndex > 0 ? model.Items[model.SelectedIndex] : AiSettings.Provider == AiProvider.Antigravity ? savedModel : null, names);
            }
        }

        void Sync()
        {
            var chosen = Chosen();
            var usingLogin = AiSettings.UseLogin(chosen);
            loginRow.IsVisible = chosen is AiProvider.ClaudeCode or AiProvider.Antigravity || AiSettings.LoginSupported(chosen);
            login.Text = usingLogin ? "Đăng xuất" : "Đăng nhập";
            keyRow.IsVisible = chosen is not (AiProvider.Ollama or AiProvider.ClaudeCode or AiProvider.Antigravity) && !usingLogin;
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
                AiProvider.Gemini => "Lấy khóa miễn phí ở aistudio.google.com rồi dán vào ô Khóa API. Với khóa miễn phí, Google có thể dùng nội dung bạn gửi để cải thiện sản phẩm.",
                AiProvider.DeepSeek => "Lấy khóa ở platform.deepseek.com. Chat gọi mạng tới DeepSeek.",
                _ => "Cần cài Ollama (ollama.com) đang chạy và đã tải model (vd: ollama pull llama3.1). Chạy ngay trên máy, không cần mạng, không cần khóa.",
            };

            if (chosen == AiProvider.ClaudeCode)
            {
                CheckClaudeCodeAsync().FireAndForget();
            }
            else if (chosen == AiProvider.Antigravity)
            {
                CheckAntigravityAsync().FireAndForget();
            }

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

        var copy = new ShadButton { Text = "Chép cấu hình", Size = ButtonSize.Sm, Variant = ButtonVariant.Outline, IsVisible = external.IsAllowed };
        copy.Clicked += (_, _) =>
        {
            SystemClipboard.SetText(ExternalTools.ConfigJson);
            copy.Text = "Đã chép";
        };
        var allow = new ShadSwitch { IsToggled = external.IsAllowed, VerticalOptions = LayoutOptions.Center };
        allow.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShadSwitch.IsToggled))
            {
                external.IsAllowed = allow.IsToggled;
                copy.IsVisible = allow.IsToggled;
            }
        };
        var externalRow = new SettingRow
        {
            Title = "Cho ứng dụng khác dùng",
            Description = "Claude Desktop, Claude Code… mở và đổi loại file bằng phần mềm này. Luôn hỏi bạn trước.",
            Trailing = new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Children = { copy, allow } },
        };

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
                    externalRow,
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
            if (chosen is not (AiProvider.Ollama or AiProvider.ClaudeCode or AiProvider.Antigravity) && !AiSettings.UseLogin(chosen))
            {
                await AiSettings.SetApiKeyAsync(chosen, apiKey.Text ?? string.Empty);
            }

            AiSettings.RaiseChanged();
            handle?.Close();
        };

        handle = ShadDialog.Show(body, "Trợ lý AI", "Chọn AI và nhập khóa. Khóa được lưu mã hóa trên máy bạn.", save, width: 460);
    }

    private static View Wrap(View control, double width)
    {
        control.WidthRequest = width;
        control.HorizontalOptions = LayoutOptions.End;
        return control;
    }
}
