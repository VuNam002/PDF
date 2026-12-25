using PdfTricc.Application.Common.Models;

namespace PdfTricc.Infrastructure.Tests;

public class PdfTextDraftTests
{
    private static readonly PdfTextStyle Style = new("Times New Roman", 12, false, false, 0);
    private static readonly PdfTextChange Bold = new(Bold: true);

    private static PdfTextDraft Existing(string text) => new(new PdfTextPlace([new PdfTextLine(0, text, 60, 100, 200, 14.4, Style)], 60, 111, Style), text);

    [Fact]
    public void Marked_words_keep_their_look_while_typing_around_them()
    {
        var draft = Existing("một hai ba");
        draft.Format(Bold, 4, 3);
        draft.Type("một và hai ba");
        Assert.Equal([new PdfTextSpan(7, 3, Bold)], draft.Spans);

        draft.Type("một và hai! ba"); // gõ tiếp sau chữ đậm thì vẫn đậm
        Assert.Equal([new PdfTextSpan(7, 4, Bold)], draft.Spans);
        Assert.True(draft.StyleAt(8, 0).Bold);
        Assert.False(draft.StyleAt(0, 3).Bold);
    }

    [Fact]
    public void Changes_add_up_and_no_selection_means_everything()
    {
        var draft = Existing("một hai");
        draft.Format(Bold, 0, 3);
        draft.Format(new PdfTextChange(Color: 0xFF0000), 0, 0);
        Assert.Equal([new PdfTextSpan(0, 3, new PdfTextChange(Bold: true, Color: 0xFF0000)), new PdfTextSpan(3, 4, new PdfTextChange(Color: 0xFF0000))], draft.Spans);
    }

    [Fact]
    public void New_text_without_selection_changes_its_base_look()
    {
        var draft = new PdfTextDraft(new PdfTextPlace([], 60, 100, Style), string.Empty);
        draft.Format(new PdfTextChange(Size: 20), 0, 0);
        draft.Type("chữ");
        Assert.Empty(draft.Spans);
        Assert.Equal(20, draft.Place.Style.Size);
    }

    [Fact]
    public void Undo_brings_back_the_look()
    {
        var draft = Existing("một hai");
        var history = new TypingHistory(draft.Text, draft.Look);
        draft.Format(Bold, 0, 3);
        history.Change(draft.Text, 1000, draft.Look);

        Assert.NotNull(history.Undo());
        draft.Restore(history.Text, history.Look!);
        Assert.Empty(draft.Spans);
        Assert.NotNull(history.Redo());
        draft.Restore(history.Text, history.Look!);
        Assert.Equal([new PdfTextSpan(0, 3, Bold)], draft.Spans);
        Assert.Null(history.Redo());
    }
}
