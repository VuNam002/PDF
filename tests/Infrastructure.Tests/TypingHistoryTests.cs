using PdfTricc.Application.Common.Models;

namespace PdfTricc.Infrastructure.Tests;

public class TypingHistoryTests
{
    [Fact]
    public void Undoes_word_by_word_and_back()
    {
        var history = new TypingHistory("Văn");
        long now = 0;
        foreach (var text in new[] { "Văn ", "Văn A", "Văn An", "Văn An ", "Văn An B" })
        {
            history.Change(text, now += 100);
        }

        Assert.Equal("Văn An", history.Undo()?.Text);
        Assert.Equal("Văn", history.Undo()?.Text);
        Assert.Null(history.Undo());
        Assert.Equal("Văn An", history.Redo()?.Text);
        Assert.Equal("Văn An B", history.Redo()?.Text);
        Assert.Null(history.Redo());
    }

    // Unikey gõ "aa" thành: a, aa hoặc xoá a rồi thêm â.
    [Fact]
    public void Vietnamese_input_method_steps_are_one_step()
    {
        var history = new TypingHistory("Nguyễn Văn");
        long now = 0;
        foreach (var text in new[] { "Nguyễn aVăn", "Nguyễn Văn", "Nguyễn âVăn", "Nguyễn âuVăn" })
        {
            history.Change(text, now += 50);
        }

        var before = history.Undo();
        while (history.Text != "Nguyễn Văn" && history.Undo() is { } more)
        {
            before = more;
        }

        Assert.Equal("Nguyễn Văn", before?.Text);
    }

    [Fact]
    public void Pause_starts_a_new_step_and_caret_follows_the_change()
    {
        var history = new TypingHistory("abc");
        history.Change("aXbc", 0);
        history.Change("aXYbc", 5000);

        Assert.Equal(("aXbc", 2), history.Undo());
        Assert.Equal(("abc", 1), history.Undo());
        history.Change("abcd", 9000);
        Assert.Null(history.Redo());
    }
}
