using System.Text;
using PdfTricc.Application.Common.Models;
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
            var rows = PdfiumPageText.Rows(page);
            return [.. rows.SelectMany((row, id) => find.In(row.Text).Select(at =>
                new PdfTextMatch(pageIndex, id, at, find.Length, PdfiumPageText.PartOf(page, Pages[pageIndex], row, at, find.Length))))];
        }
        finally
        {
            ClosePage(_order[pageIndex], page);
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
                var editor = new PdfiumTextEditor(handle, context.PhysicalPage, page, size, _fonts, _lossySpacing.GetValueOrDefault(context.PhysicalPage, []), () => NearbyPages(index));
                (status, detail) = editor.Edit(PdfiumPageText.Lines(page, size, rows)[id], wanted!.Text, wanted.Change, fit, out var edit);
                if (edit is not null)
                {
                    edit.Apply(handle);
                    edits.Add(edit);
                    _lossySpacing.Remove(context.PhysicalPage);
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
                if (PdfiumItems.Transform(context with { LossySpacing = _lossySpacing.GetValueOrDefault(context.PhysicalPage, []) }, [item], item.Bounds, to) is not { } edit)
                {
                    UndoAll(edits);
                    return null;
                }

                edit.Apply(handle);
                edits.Add(edit);
                _lossySpacing.Remove(context.PhysicalPage);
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

            changed.ForEach(p => _lossySpacing.Remove(p));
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
            _lossySpacing.Remove(context.PhysicalPage);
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
