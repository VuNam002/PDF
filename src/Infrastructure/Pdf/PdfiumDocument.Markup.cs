using System.Text;
using System.Text.RegularExpressions;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Các chức năng kiểu Word: tìm thay, đổi kiểu nhiều dòng, vẽ hình, nội dung lặp trên mọi trang, ghi chú, xuất trang.</summary>
internal sealed partial class PdfiumDocument
{
    private const double NoteSize = 20;

    public Task<IReadOnlyList<PdfTextMatch>> FindTextAsync(int pageIndex, PdfFind find) => ReadAsync<IReadOnlyList<PdfTextMatch>>(() =>
    {
        if (pageIndex >= _order.Length || OpenPage(_order[pageIndex]) is not (not 0 and var page))
        {
            return [];
        }

        try
        {
            var (rows, hidden) = (PdfiumPageText.Rows(page), PdfiumPageText.HiddenRows(page));
            return [.. Whole(rows, 0), .. Wrapped(rows, 0), .. Whole(hidden, PdfPageText.FirstHidden), .. Wrapped(hidden, PdfPageText.FirstHidden)];
        }
        finally
        {
            ClosePage(_order[pageIndex], page);
        }

        IEnumerable<PdfTextMatch> Whole(List<TextRow> rows, int first) => rows.SelectMany((row, i) => find.In(row.Text).Select(at =>
            new PdfTextMatch(pageIndex, first + i, at, find.Length, PdfiumPageText.PartOf(page, Pages[pageIndex], row, at, find.Length))));

        // Đoạn chữ xuống dòng: chỉ đo khung từng từ khi trang có đủ các từ cần tìm.
        IEnumerable<PdfTextMatch> Wrapped(List<TextRow> rows, int first)
        {
            var wanted = find.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (wanted.Length < 2 || !wanted.All(w => rows.Exists(r => (find with { Text = w, WholeWord = false }).In(r.Text).Any())))
            {
                return [];
            }

            var lines = rows.Select(row => new OcrLine([.. Regex.Matches(row.Text, @"\S+").Select(m => new OcrWord(m.Value, PdfiumPageText.PartOf(page, Pages[pageIndex], row, m.Index, m.Length)))], default, default, default, PdfiumPageText.ToLine(page, Pages[pageIndex], row, 0).Turn)).ToList();
            return OcrSearch.Wrapped(lines, find).Select(h => new PdfTextMatch(pageIndex, first + h.Order, h.At, h.Length, h.Box) { Parts = h.Parts });
        }
    });

    public async Task<PdfRewriteResult> RewriteTextAsync(IReadOnlyList<int> pages, IReadOnlyList<PdfPageItem>? items, Func<int, PdfTextLine, PdfTextRewrite?> rewrite, PdfTextFit fit)
    {
        var result = new PdfRewriteResult(0, 0, null, null, []);
        await ExecuteAsync(() =>
        {
            // Dòng sau phải tính trên trang đã sửa dòng trước, nên làm tới đâu áp dụng tới đó.
            var edits = new List<PdfiumEdit>();
            try
            {
                foreach (var index in Checked(pages))
                {
                    if (!RewritePage(index, items, rewrite, fit, edits, ref result))
                    {
                        UndoAll(edits);
                        return null;
                    }
                }
            }
            catch
            {
                UndoAll(edits);
                throw;
            }

            return edits.Count == 0 ? null : new EditGroup(edits, applied: true);
        });
        return result;
    }

    private bool RewritePage(int index, IReadOnlyList<PdfPageItem>? items, Func<int, PdfTextLine, PdfTextRewrite?> rewrite, PdfTextFit fit, List<PdfiumEdit> edits, ref PdfRewriteResult result)
    {
        var context = KeepOpen(index);
        var (page, size) = (context.Page, context.Size);
        var chosen = items?.Where(i => i.Kind == PdfItemKind.Text).SelectMany(i => i.Objects).ToHashSet();
        var rows = PdfiumPageText.Rows(page);
        var todo = rows.Zip(PdfiumPageText.Lines(page, size, rows))
            .Where(r => chosen is null || r.First.Runs.Any(run => chosen.Contains(run.Index)))
            .Select(r => (Anchor: r.First.First.Object, r.First.Text, Rewrite: rewrite(index, r.Second))).Where(r => r.Rewrite is not null).ToList();
        var touched = new HashSet<IntPtr>();
        foreach (var (anchor, text, wanted) in todo)
        {
            rows = PdfiumPageText.Rows(page);
            var id = rows.FindIndex(r => r.Runs.Any(run => run.Object == anchor));
            var status = PdfTextStatus.Unsafe;
            string? detail = null;
            if (id >= 0 && rows[id].Text == text) // dòng trước dài ra có thể đã dính vào dòng này
            {
                var editor = new PdfiumTextEditor(handle, context.PhysicalPage, page, size, _fonts, _losses.GetValueOrDefault(context.PhysicalPage, PageLoss.None), () => NearbyPages(index));
                (status, detail) = editor.Edit(PdfiumPageText.Lines(page, size, rows)[id], wanted!.Text, wanted.Change, fit, out var edit);
                if (edit is not null)
                {
                    edit.Apply(handle);
                    edits.Add(edit);
                    _losses.Remove(context.PhysicalPage);
                    touched.UnionWith(((ChangeObjects)edit).Touched);
                    result = result with { Changed = result.Changed + 1 };
                    continue;
                }
            }

            if (status == PdfTextStatus.Unchanged)
            {
                touched.Add(anchor);
            }
            else if (status == PdfTextStatus.Overflow)
            {
                result = new PdfRewriteResult(0, 0, status, detail, []);
                return false;
            }
            else
            {
                result = result with { Failed = result.Failed + 1, Problem = result.Problem ?? status, Detail = result.Detail ?? detail };
            }
        }

        result = result with { Items = [.. PdfiumItems.Read(page, size).Where(i => i.Kind == PdfItemKind.Text && i.Objects.Any(o => touched.Contains(FPDFPage_GetObject(page, o))))] };
        return true;
    }

    public async Task<PdfRewriteResult> FormatParagraphsAsync(int pageIndex, IReadOnlyList<PdfPageItem> items, PdfParagraphFormat format)
    {
        var result = new PdfRewriteResult(0, 0, null, null, []);
        await ExecuteAsync(() =>
        {
            var edits = new List<PdfiumEdit>();
            try
            {
                if (!FormatPage(pageIndex, items, format, edits, ref result))
                {
                    UndoAll(edits);
                    return null;
                }
            }
            catch
            {
                UndoAll(edits);
                throw;
            }

            return edits.Count == 0 ? null : new EditGroup(edits, applied: true);
        });
        return result;
    }

    // Sửa từ dưới lên: đoạn trên dài ra chỉ đẩy các đoạn đã xong, và chỉ phải tách sang trang mới một lần ở cuối.
    private bool FormatPage(int index, IReadOnlyList<PdfPageItem> items, PdfParagraphFormat format, List<PdfiumEdit> edits, ref PdfRewriteResult result)
    {
        var context = KeepOpen(index);
        var (page, size) = (context.Page, context.Size);
        var chosen = items.Where(i => i.Kind == PdfItemKind.Text).SelectMany(i => i.Objects).ToHashSet();
        var rows = PdfiumPageText.Rows(page);
        var lines = PdfiumPageText.Lines(page, size, rows);
        var groups = new List<IReadOnlyList<PdfTextLine>>();
        foreach (var line in lines.Where(l => rows[l.Id].Runs.Any(run => chosen.Contains(run.Index))).Select(l => PdfParagraph.OwnerOf(lines, l) ?? l))
        {
            if (!groups.Any(g => g.Any(l => l.Id == line.Id)))
            {
                groups.Add(PdfParagraph.Of(lines, line, size.Width));
            }
        }

        groups = [.. groups.OrderBy(g => Math.Round(g[0].Y)).ThenBy(g => g[0].X)];
        var number = groups.Count > 0 && format.List == PdfList.Number ? PdfParagraph.NumberFor(lines, groups[0][0], size.Width) : 1;
        IntPtr Anchor(PdfTextLine line) => rows[line.Id].First.Object;
        var measure = Editor();
        var ends = new HashSet<double>();
        var todo = groups.Select((g, i) => (
            Anchors: g.Select(Anchor).ToList(),
            Marker: PdfParagraph.MarkerOf(lines, g[0]) is { } marker ? Anchor(marker) : IntPtr.Zero,
            Number: number + i,
            Setting: measure.SettingOf(PlaceOf(g), trail: ends.Add(Math.Round(rows[g[^1].Id].First.Across))))).Reverse().ToList();

        var touched = new HashSet<IntPtr>();
        (double, IReadOnlySet<IntPtr>)? ground = null;
        (PdfiumTextEditor Editor, IReadOnlyList<IntPtr> Added)? last = null;
        var spilled = false;
        foreach (var (anchors, markerAnchor, order, setting) in todo)
        {
            var now = PdfiumPageText.Rows(page);
            var nowLines = PdfiumPageText.Lines(page, size, now);
            PdfTextLine? Found(IntPtr anchor) => now.FindIndex(r => r.Runs.Any(run => run.Object == anchor)) is >= 0 and var id ? nowLines[id] : null;
            var group = anchors.Select(Found).ToList();
            var marker = markerAnchor == IntPtr.Zero ? null : Found(markerAnchor);
            if (group.Contains(null) || group.Distinct().Count() < group.Count)
            {
                result = result with { Failed = result.Failed + 1, Problem = result.Problem ?? PdfTextStatus.Unsafe };
                continue;
            }

            var draft = new PdfTextDraft(PlaceOf(group!), PdfParagraph.Join(group!)) { Marker = marker };
            draft.Arrange(format, order);
            var editor = Editor();
            editor.Ground = ground;
            var (status, detail) = editor.Write(draft.Place, draft.Text, [], PdfTextFit.Wrap, out var edit, format, setting);
            ground = editor.Ground;
            if (edit is ChangeObjects change)
            {
                change.Apply(handle);
                edits.Add(change);
                _losses.Remove(context.PhysicalPage);
                touched.UnionWith(change.Added);
                spilled |= editor.Spill is not null;
                last = (editor, change.Added);
                result = result with { Changed = result.Changed + group.Count };
            }
            else if (status == PdfTextStatus.Unchanged)
            {
                touched.UnionWith(anchors);
            }
            else
            {
                result = result with { Failed = result.Failed + group.Count, Problem = result.Problem ?? status, Detail = result.Detail ?? detail };
            }
        }

        if (spilled && last is var (top, added) && ground is var (limit, _))
        {
            if (top.MoveSpill(added, limit, extra => PageAfter(index, extra)) is not { } rest)
            {
                result = new PdfRewriteResult(0, 0, PdfTextStatus.Overflow, null, []);
                return false;
            }

            edits.AddRange(rest);
        }

        result = result with { Items = [.. PdfiumItems.Read(page, size).Where(i => i.Kind == PdfItemKind.Text && i.Objects.Any(o => touched.Contains(FPDFPage_GetObject(page, o))))] };
        return true;

        PdfiumTextEditor Editor() => new(handle, context.PhysicalPage, page, size, _fonts, _losses.GetValueOrDefault(context.PhysicalPage, PageLoss.None), () => NearbyPages(index)) { Loose = groups.Count > 1 };

        static PdfTextPlace PlaceOf(IReadOnlyList<PdfTextLine> group) => new(group, group[0].X, group[0].Y, group[0].Style);
    }

    private void UndoAll(List<PdfiumEdit> edits)
    {
        foreach (var edit in Enumerable.Reverse(edits))
        {
            edit.Revert(handle);
            edit.Dispose();
        }

        edits.Clear();
    }

    public Task<bool> AddShapesAsync(int pageIndex, IReadOnlyList<PdfShape> shapes) =>
        ChangeItemsAsync(pageIndex, context => Shapes(context, shapes));

    private static ChangeObjects? Shapes(PageContext context, IReadOnlyList<PdfShape> shapes)
    {
        if (shapes.Count == 0 || !context.CanAppend)
        {
            return null;
        }

        var toPage = PdfiumItems.DisplayMatrix(context.Page, context.Size).Invert();
        return new ChangeObjects(context.Page, [], [.. shapes.Select(s => PdfiumShapes.Build(s, toPage))], []);
    }

    public async Task<bool> ArrangeItemsAsync(int pageIndex, IReadOnlyList<(PdfPageItem Item, PdfRect To)> places)
    {
        var done = false;
        await ExecuteAsync(() =>
        {
            var context = KeepOpen(pageIndex);
            var edits = new List<PdfiumEdit>();
            foreach (var (item, to) in places.Where(p => p.To != p.Item.Bounds))
            {
                if (PdfiumItems.Transform(context with { Loss = _losses.GetValueOrDefault(context.PhysicalPage, PageLoss.None) }, [item], item.Bounds, to) is not { } edit)
                {
                    UndoAll(edits);
                    return null;
                }

                edit.Apply(handle);
                edits.Add(edit);
                _losses.Remove(context.PhysicalPage);
            }

            done = true;
            return edits.Count == 0 ? null : new EditGroup(edits, applied: true);
        });
        return done;
    }

    public Task<bool> RotateItemsAsync(int pageIndex, IReadOnlyList<PdfPageItem> items, int quarterTurns) =>
        ChangeItemsAsync(pageIndex, context => PdfiumItems.Rotate(context, items, quarterTurns));

    public async Task<PdfMarkResult> MarkPagesAsync(PdfMarkKind kind, IReadOnlyList<int> pages, Func<int, PdfPageSize, PdfPageMark?> create)
    {
        var result = new PdfMarkResult(0, 0);
        await ExecuteAsync(() =>
        {
            var edits = new List<PdfiumEdit>();
            var changed = new List<int>();
            try
            {
                foreach (var index in Checked(pages))
                {
                    var mark = create(index, Pages[index]);
                    if (mark is null && !IsMarked(index, kind))
                    {
                        continue;
                    }

                    var context = KeepOpen(index);
                    if (PdfiumMarks.Replace(context, _fonts, kind, mark ?? new PdfPageMark([], [])) is { } edit)
                    {
                        edits.Add(edit);
                        changed.Add(context.PhysicalPage);
                    }
                    else
                    {
                        result = result with { Skipped = result.Skipped + 1 };
                    }
                }
            }
            catch (MissingGlyphException ex)
            {
                edits.ForEach(e => e.Dispose());
                result = new PdfMarkResult(0, 0, ex.Message);
                return null;
            }

            changed.ForEach(p => _losses.Remove(p));
            result = result with { Changed = edits.Count };
            return edits.Count == 0 ? null : new EditGroup(edits);
        });
        return result;
    }

    private bool IsMarked(int index, PdfMarkKind kind)
    {
        var page = OpenPage(_order[index]);
        try
        {
            return page != IntPtr.Zero && PdfiumMarks.Find(page, kind).Count > 0;
        }
        finally
        {
            ClosePage(_order[index], page);
        }
    }

    public Task InsertBlankPageAsync(int position, PdfPageSize size) => ExecuteAsync(() =>
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)position, (uint)_order.Length);
        return new AppendPages(SetOrder, _order, position, 1, (document, at) =>
        {
            var page = FPDFPage_New(document, at, size.Width, size.Height);
            FPDFPage_GenerateContent(page);
            FPDF_ClosePage(page);
        });
    });

    public Task DuplicatePagesAsync(IReadOnlyList<int> pages, int position) => ExecuteAsync(() =>
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)position, (uint)_order.Length);
        int[] physical = [.. Checked(pages).Select(i => _order[i])];
        return new AppendPages(SetOrder, _order, position, physical.Length, (document, at) =>
        {
            // Đi vòng qua một file tạm: ô biểu mẫu của bản sao thành nội dung thường, không đụng tới trang gốc.
            var copy = FPDF_CreateNewDocument();
            try
            {
                if (FPDF_ImportPagesByIndex(copy, document, physical, (uint)physical.Length, 0) == 0)
                {
                    throw new InvalidOperationException("Không nhân đôi được trang.");
                }

                new InsertPages(_ => { }, _order, 0, copy, [.. Enumerable.Range(0, physical.Length)]).Apply(document);
            }
            finally
            {
                FPDF_CloseDocument(copy);
            }
        });
    });

    public Task<IReadOnlyList<PdfNote>> ReadNotesAsync(int pageIndex) => ReadAsync<IReadOnlyList<PdfNote>>(() =>
    {
        if (pageIndex >= _order.Length || OpenPage(_order[pageIndex]) is not (not 0 and var page))
        {
            return [];
        }

        try
        {
            return [.. ChangeAnnotations.ReadNotes(page, Pages[pageIndex]).Select(n => n.Note)];
        }
        finally
        {
            ClosePage(_order[pageIndex], page);
        }
    });

    public Task AddNoteAsync(int pageIndex, double x, double y, string text) => ExecuteAsync(() =>
    {
        var context = KeepOpen(pageIndex);
        var area = new PdfRect(x, y, NoteSize, NoteSize).FitInside(context.Size);
        return new ChangeAnnotations(context.Page, [], [new NewAnnotation(ChangeAnnotations.NewId(), AnnotationText, ToPage(context, area), text)]);
    });

    public Task ChangeNoteAsync(int pageIndex, PdfNote note, string? text) => ExecuteAsync(() =>
    {
        var context = KeepOpen(pageIndex);
        if (ChangeAnnotations.ReadNotes(context.Page, context.Size).FirstOrDefault(n => n.Note.Id == note.Id) is not { Note: { CanChange: true } found } old)
        {
            throw new InvalidOperationException("Ghi chú này do chương trình khác tạo nên không sửa được ở đây.");
        }

        var before = new NewAnnotation(found.Id, AnnotationText, old.Area, found.Text);
        return text == found.Text ? null : new ChangeAnnotations(context.Page, [before], text is null ? [] : [before with { Value = text }]);
    });

    public async Task<bool> AddLinkAsync(int pageIndex, IReadOnlyList<PdfRect> areas, string address, IReadOnlyList<PdfShape> underline)
    {
        var done = false;
        await ExecuteAsync(() =>
        {
            var context = KeepOpen(pageIndex);
            var links = new ChangeAnnotations(context.Page, [], [.. areas.Select(a => new NewAnnotation(ChangeAnnotations.NewId(), AnnotationLink, ToPage(context, a), address))]);
            var shapes = Shapes(context, underline);
            if (shapes is null)
            {
                done = underline.Count == 0;
                return done ? links : null;
            }

            done = true;
            _losses.Remove(context.PhysicalPage);
            return new EditGroup([links, shapes]);
        });
        return done;
    }

    private static RectF ToPage(PageContext context, PdfRect area)
    {
        var toPage = PdfiumItems.DisplayMatrix(context.Page, context.Size).Invert();
        var (a, b) = (toPage.Map(area.X, area.Y), toPage.Map(area.Right, area.Bottom));
        return new RectF((float)Math.Min(a.X, b.X), (float)Math.Max(a.Y, b.Y), (float)Math.Max(a.X, b.X), (float)Math.Min(a.Y, b.Y));
    }

    public Task<PdfInfo> ReadInfoAsync() => ReadAsync(() =>
    {
        string Text(string tag)
        {
            var length = FPDF_GetMetaText(handle, tag, null, 0);
            var buffer = new byte[Math.Max(2, length)];
            FPDF_GetMetaText(handle, tag, buffer, length);
            return Encoding.Unicode.GetString(buffer, 0, buffer.Length - 2);
        }

        return new PdfInfo(Text("Title"), Text("Author"), Text("Subject"), Text("Creator"));
    });

    /// <summary>Ghi mỗi nhóm trang ra một file riêng. Không tính là đã lưu file đang mở.</summary>
    public Task<PdfSaveStatus> ExportPagesAsync(IReadOnlyList<(string Path, IReadOnlyList<int> Pages)> parts, IProgress<int>? progress = null) => Task.Run(async () =>
    {
        if (!CanCopy)
        {
            throw new InvalidOperationException("File cấm sao chép nội dung.");
        }

        using var buffer = new MemoryStream(_size);
        var orders = await ReadAsync(() =>
        {
            PdfiumWriter.WriteDocument(handle, buffer);
            return parts.Select(p => (p.Path, Order: Checked(p.Pages).Select(i => _order[i]).ToArray())).ToList();
        });
        for (var i = 0; i < orders.Count; i++)
        {
            await PdfiumEngine.Gate.WaitAsync();
            try
            {
                var status = PdfiumWriter.Save(orders[i].Path, output => PdfiumWriter.WriteReordered(buffer, orders[i].Order, password, output));
                if (status != PdfSaveStatus.Success)
                {
                    return status;
                }
            }
            finally
            {
                PdfiumEngine.Gate.Release();
            }

            progress?.Report(i + 1);
        }

        return PdfSaveStatus.Success;
    });
}
