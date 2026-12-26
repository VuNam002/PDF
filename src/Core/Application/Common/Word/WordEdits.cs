using PdfTricc.Application.Common.Models;

namespace PdfTricc.Application.Common.Word;

/// <summary>Người dùng muốn một khối thành gì trong file Word; không có trong danh sách là để app tự quyết.</summary>
public enum WordChoice
{
    Drop,
    Table,
    Text,
    Picture,
    Normal,
    Heading1,
    Heading2,
    Heading3,
}

/// <summary>Áp các lựa chọn của người dùng lên nội dung đã đọc được. Khối được gọi tên bằng trang và chỗ của nó.</summary>
public static class WordEdits
{
    /// <param name="skipped">Các trang không đưa sang.</param>
    /// <param name="tables">false: mọi bảng thành chữ, trừ bảng đã được chọn riêng.</param>
    public static WordContent Apply(WordContent content, IReadOnlySet<int> skipped, IReadOnlyDictionary<(int Page, PdfRect Area), WordChoice> choices, bool tables = true)
    {
        var pages = content.Pages.Where(p => !skipped.Contains(p.Index)).Select((page, i) => page with
        {
            Index = i,
            Blocks = [.. page.Blocks.SelectMany(b => Change(b, page.Index))],
        }).ToList();
        return content with { Pages = pages };

        IEnumerable<WordBlock> Change(WordBlock block, int page)
        {
            if (block is WordColumns columns)
            {
                return [columns with { Columns = [.. columns.Columns.Select(c => c with { Blocks = [.. c.Blocks.SelectMany(b => Change(b, page))] })] }];
            }

            WordChoice? choice = choices.TryGetValue((page, block.Bounds), out var chosen) ? chosen : null;
            return (block, choice) switch
            {
                (_, WordChoice.Drop) => [],
                (_, WordChoice.Picture) when block is not WordPicture => [new WordPicture(block.Bounds, page, null) { Before = block.Before, IsChosen = true }],
                (WordTable { HasLines: true } table, WordChoice.Text) => TextOf(table),
                (WordTable { HasLines: true } table, null) when !tables => TextOf(table),
                (WordParagraph p, WordChoice.Normal) => [p with { Heading = 0 }],
                (WordParagraph p, WordChoice.Heading1 or WordChoice.Heading2 or WordChoice.Heading3) => [p with { Heading = choice.Value - WordChoice.Heading1 + 1 }],
                _ => [block],
            };
        }
    }

    /// <summary>Mọi khối có thể bấm vào của một trang; phần chia cột thì lấy các khối bên trong.</summary>
    public static IEnumerable<WordBlock> Blocks(WordPage page) =>
        page.Blocks.SelectMany(b => b is WordColumns c ? c.Columns.SelectMany(k => k.Blocks) : [b]);

    /// <summary>Mỗi hàng thành một dòng, các ô cách nhau bằng tab.</summary>
    private static IEnumerable<WordBlock> TextOf(WordTable table)
    {
        for (var r = 0; r < table.Rows; r++)
        {
            var (row, runs, tabs) = (r, new List<WordRun>(), new List<WordTab>());
            var spacing = 1.0;
            foreach (var cell in table.Cells.Where(c => c.Row == row).OrderBy(c => c.Column))
            {
                var texts = cell.Blocks.OfType<WordParagraph>().ToList();
                if (texts.Count == 0)
                {
                    continue;
                }

                if (cell.Bounds.X > table.X[0] + 1)
                {
                    runs.Add(new WordRun("\t", texts[0].Style));
                    tabs.Add(new WordTab(cell.Bounds.X, false, false));
                }

                foreach (var p in texts)
                {
                    spacing = p.Spacing;
                    if (p.Marker is { } marker)
                    {
                        runs.Add(new WordRun(marker.Text + " ", marker.Style));
                    }

                    foreach (var line in p.Lines)
                    {
                        runs.AddRange(line);
                        if (!runs[^1].Text.EndsWith(' '))
                        {
                            runs.Add(new WordRun(" ", runs[^1].Style));
                        }
                    }
                }
            }

            var bounds = new PdfRect(table.X[0], table.Y[r], table.Bounds.Width, table.Y[r + 1] - table.Y[r]);
            if (runs.Count > 0)
            {
                var baseline = table.Y[r] + runs[0].Style.Size;
                yield return new WordParagraph(bounds, [runs]) { Left = table.X[0], First = table.X[0], Tabs = tabs, Spacing = spacing, Baseline = baseline, LastBaseline = baseline, Before = r == 0 ? table.Before : 2 };
            }

            foreach (var other in table.Cells.Where(c => c.Row == row).SelectMany(c => c.Blocks).Where(b => b is not WordParagraph))
            {
                yield return other;
            }
        }
    }
}
