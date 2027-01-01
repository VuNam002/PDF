using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Kiểu của cả đoạn: căn lề, giãn dòng, gạch đầu dòng, đánh số.</summary>
public sealed partial class EditorPageViewModel
{
    private static readonly PdfParagraphFormat NoParagraph = new();

    /// <summary>Kiểu của đoạn đang gõ hoặc đoạn đầu tiên đang chọn; nút tương ứng sáng lên.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlignedLeft))]
    [NotifyPropertyChangedFor(nameof(IsCentered))]
    [NotifyPropertyChangedFor(nameof(IsAlignedRight))]
    [NotifyPropertyChangedFor(nameof(IsJustified))]
    [NotifyPropertyChangedFor(nameof(IsBulleted))]
    [NotifyPropertyChangedFor(nameof(IsNumbered))]
    private PdfParagraphFormat _paragraph = NoParagraph;

    public bool IsAlignedLeft => Paragraph.Align == PdfAlign.Left;

    public bool IsCentered => Paragraph.Align == PdfAlign.Center;

    public bool IsAlignedRight => Paragraph.Align == PdfAlign.Right;

    public bool IsJustified => Paragraph.Align == PdfAlign.Justify;

    public bool IsBulleted => Paragraph.List == PdfList.Bullet;

    public bool IsNumbered => Paragraph.List == PdfList.Number;

    public IReadOnlyList<double> SpacingChoices { get; } = [1, 1.15, 1.3, 1.5, 2];

    [RelayCommand]
    private Task AlignTextAsync(PdfAlign align) => FormatParagraphAsync(new PdfParagraphFormat(Align: align));

    [RelayCommand]
    private Task SpaceLinesAsync(double spacing) => FormatParagraphAsync(new PdfParagraphFormat(Spacing: spacing));

    /// <summary>Bấm lại kiểu đang dùng thì bỏ dấu đầu dòng.</summary>
    [RelayCommand]
    private Task ToggleListAsync(PdfList list) => FormatParagraphAsync(new PdfParagraphFormat(List: Paragraph.List == list ? PdfList.None : list));

    private async Task FormatParagraphAsync(PdfParagraphFormat change)
    {
        if (Editing is { } editing)
        {
            if (editing.Tail is not null)
            {
                Toast.Info("Đang sửa giữa dòng", "Muốn căn lề thì bôi trọn dòng hoặc trọn đoạn rồi sửa.");
                return;
            }

            if (!IsBusy)
            {
                editing.Draft.Arrange(change, editing.Number);
                ShowParagraph(editing);
                TextFormatted?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        if (!NeedText())
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (Document is not { } document || Selection is not { } selection || SelectedTexts is not { Count: > 0 } items)
            {
                return;
            }

            var pages = document.Pages.Count;
            var result = await document.FormatParagraphsAsync(selection.Page, items, change);
            if (result.Problem == PdfTextStatus.Overflow)
            {
                Toast.Warning("Trang không đủ chỗ", "Phần cuối trang không tách sang trang mới được, nên trang được giữ nguyên.");
                return;
            }

            ExplainFailed(result);
            if (result.Changed > 0)
            {
                AfterEdit(document, null);
                Selection = result.Items.Count == 0 ? null : new ItemSelection(selection.Page, result.Items);
                if (document.Pages.Count > pages)
                {
                    Toast.Info("Đã thêm một trang", "Trang hết chỗ nên phần cuối được đưa sang trang mới ngay sau.");
                }
            }
        }, "Không đổi được đoạn");
    }

    private void ShowParagraph(TextEditSession? editing) => Paragraph = editing is null
        ? NoParagraph
        : editing.Format.Then(editing.Draft.Look.Format ?? NoParagraph) with { List = editing.Draft.List };

    private void ShowParagraph(IReadOnlyList<PdfTextLine> lines, PdfTextLine line, int page)
    {
        if (Document is { } document && page < document.Pages.Count)
        {
            var width = document.Pages[page].Width;
            Paragraph = PdfParagraph.Read(lines, PdfParagraph.Of(lines, PdfParagraph.OwnerOf(lines, line) ?? line, width), width);
        }
    }
}
