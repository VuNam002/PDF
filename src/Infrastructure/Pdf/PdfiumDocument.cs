using System.Buffers.Binary;
using System.Runtime.InteropServices;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

internal sealed partial class PdfiumDocument(IntPtr handle, GCHandle data, string path, IReadOnlyList<PdfPageSize> pages, string? password) : IPdfDocument
{
    // Tiêu đề BMP dài 54 byte, chừa thêm 2 vì PDFium sập nếu vùng điểm ảnh không căn theo 4 byte.
    private const int BmpHeader = 56;
    private const int MaxPixels = 24_000_000;

    private GCHandle _data = data;
    private readonly int _size = ((byte[])data.Target!).Length;
    private GCHandle _separated; // nội dung với tên phông đã tách, PDFium đọc từ đây thay cho _data
    private bool _fontsChecked;
    private PdfiumForm? _form = PdfiumForm.Load(handle);
    private readonly List<PdfiumEdit> _edits = []; // [0.._done) đang có hiệu lực, phần sau là các bước đã hoàn tác
    private int[] _order = [.. Enumerable.Range(0, pages.Count)]; // trang thứ i trên màn hình là trang nào trong PDFium
    private int _done;
    private int _saved; // vị trí trong _edits lúc lưu gần nhất; -1 khi không quay lại được bản đã lưu nữa
    private readonly Dictionary<int, IntPtr> _openPages = []; // trang đã sửa chữ: giữ mở để hoàn tác được trên đúng các đối tượng cũ
    private EmbeddedFonts _fonts = new(handle);
    private readonly Dictionary<int, PageLoss> _losses = []; // các trang mở để sửa mà PDFium chưa ghi lại lần nào
    private readonly List<PdfiumClip> _clips = [];
    private PdfiumPreview? _preview; // dòng đang gõ
    private bool _closed;

    public string Path { get; } = path;

    public IReadOnlyList<PdfPageSize> Pages { get; private set; } = pages;

    public bool CanEdit { get; init; }

    public bool CanCopy { get; init; }

    public bool CanPrint { get; init; }

    public bool IsSigned { get; init; }

    public bool IsProtected { get; init; }

    public bool CanChangeProtection { get; init; }

    public bool CanUndo => _done > 0;

    public bool CanRedo => _done < _edits.Count;

    public bool HasUnsavedChanges => _done != _saved;

    public Task RotatePagesAsync(IReadOnlyList<int> pages, int quarterTurns) =>
        ExecuteAsync(() => new RotatePages([.. Checked(pages).Select(i => _order[i])], quarterTurns, OpenPage, ClosePage));

    public Task DeletePagesAsync(IReadOnlyList<int> pages) => ExecuteAsync(() =>
    {
        var removed = Checked(pages).ToHashSet();
        return removed.Count < _order.Length
            ? Reorder([.. _order.Where((_, i) => !removed.Contains(i))])
            : throw new InvalidOperationException("File phải còn ít nhất một trang.");
    });

    public Task MovePagesAsync(IReadOnlyList<int> pages, int position) => ExecuteAsync(() =>
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)position, (uint)_order.Length);
        var moved = Checked(pages).ToHashSet();
        int[] Rest(int from, int to) => [.. Enumerable.Range(from, to - from).Where(i => !moved.Contains(i)).Select(i => _order[i])];
        int[] after = [.. Rest(0, position), .. moved.Order().Select(i => _order[i]), .. Rest(position, _order.Length)];
        return after.SequenceEqual(_order) ? null : Reorder(after);
    });

    public Task InsertPagesAsync(IPdfDocument source, IReadOnlyList<int> sourcePages, int position) => ExecuteAsync(() =>
    {
        var from = (PdfiumDocument)source;
        ObjectDisposedException.ThrowIf(from._closed, from);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)position, (uint)_order.Length);
        return from.CanCopy
            ? new InsertPages(SetOrder, _order, position, from.Handle, [.. from.Checked(sourcePages).Select(i => from._order[i])])
            : throw new InvalidOperationException("File nguồn cấm sao chép nội dung.");
    });

    public Task<PdfPageText> ReadTextAsync(int pageIndex) => Task.Run(async () =>
    {
        await PdfiumEngine.Gate.WaitAsync();
        try
        {
            if (_closed || pageIndex >= _order.Length || OpenPage(_order[pageIndex]) is not (not 0 and var page))
            {
                return new PdfPageText(PdfPageTextKind.Empty, []);
            }

            try
            {
                return PdfiumPageText.Read(page, Pages[pageIndex]);
            }
            finally
            {
                ClosePage(_order[pageIndex], page);
            }
        }
        finally
        {
            PdfiumEngine.Gate.Release();
        }
    });

    public Task<PdfTextResult> EditTextAsync(int pageIndex, PdfTextLine line, string text, PdfTextChange change, PdfTextFit fit = PdfTextFit.Ask) =>
        ChangeTextAsync(pageIndex, editor => (editor.Edit(line, text, change, fit, out var edit), edit));

    public Task<PdfTextPreview?> PreviewTextAsync(int pageIndex, PdfTextPlace place, string text, IReadOnlyList<PdfTextSpan> spans, int pixelWidth, PdfParagraphFormat? format = null) => ReadAsync<PdfTextPreview?>(() =>
    {
        if (!CanEdit || pageIndex >= _order.Length)
        {
            return null;
        }

        var context = KeepOpen(pageIndex);
        if (_preview?.IsFor(context, place) != true)
        {
            ClosePreview();
            _preview = PdfiumPreview.Open(context, place,
                new PdfiumTextEditor(handle, context.PhysicalPage, context.Page, context.Size, _fonts, context.Loss, () => NearbyPages(pageIndex)));
        }

        var (width, height) = PixelSize(context.Size, pixelWidth);
        try
        {
            return _preview?.Draw(text, spans, format, width, height);
        }
        catch (Exception ex) when (ex is MissingGlyphException or InvalidOperationException or ArgumentException)
        {
            return null; // không vẽ trước được thì ô gõ hiện chữ theo cách thường
        }
    });

    private void ClosePreview()
    {
        _preview?.Dispose();
        _preview = null;
    }

    public Task<PdfTextResult> WriteTextAsync(int pageIndex, PdfTextPlace place, string text, IReadOnlyList<PdfTextSpan> spans, PdfTextFit fit = PdfTextFit.Ask, PdfParagraphFormat? format = null) =>
        ChangeTextAsync(pageIndex, editor => (editor.Write(place, text, spans, fit, out var edit, format), edit));

    public Task<PdfTextResult> AddTextAsync(int pageIndex, double x, double y, string text, PdfTextStyle style, PdfTextFit fit = PdfTextFit.Ask) =>
        ChangeTextAsync(pageIndex, editor => (editor.Add(x, y, text, style, fit, null, out var edit), edit));

    public Task<PdfTextResult> CoverAsync(int pageIndex, PdfRect area, double x, double y, string text, PdfTextStyle style, PdfTextFit fit = PdfTextFit.Ask) =>
        ChangeTextAsync(pageIndex, editor => (editor.Add(x, y, text, style, fit, area, out var edit), edit));

    public async Task<IReadOnlyList<PdfTextResult>> CoverAsync(IReadOnlyList<PdfCover> covers)
    {
        var results = new List<PdfTextResult>();
        await ExecuteAsync(() =>
        {
            // Chỗ sau trên cùng trang phải nằm trên trang đã có chỗ trước, nên làm tới đâu áp dụng tới đó.
            var edits = new List<PdfiumEdit>();
            try
            {
                for (var i = 0; i < covers.Count; i++)
                {
                    var cover = covers[i];
                    if (cover.Patch is not null)
                    {
                        // Các dòng cùng trang ghi một lượt: mỗi lượt phải chạy thử trên bản sao của cả trang.
                        var patches = covers.Skip(i).TakeWhile(c => c.Page == cover.Page && c.Patch is not null).Select(c => c.Patch!).ToList();
                        var (status, patch) = Patch(cover.Page, patches);
                        if (patch is null && patches.Count > 1)
                        {
                            (status, patch) = Patch(cover.Page, patches = [cover.Patch]); // một dòng không ghi được thì các dòng kia vẫn ghi
                        }

                        results.AddRange(patches.Select(_ => status));
                        i += patches.Count - 1;
                        if (patch is not null)
                        {
                            patch.Apply(handle);
                            edits.Add(patch);
                            _losses.Remove(_order[cover.Page]);
                        }

                        continue;
                    }

                    var (_, physical, page, size, lossy) = KeepOpen(cover.Page);
                    var editor = new PdfiumTextEditor(handle, physical, page, size, _fonts, lossy, () => NearbyPages(cover.Page));
                    results.Add(editor.Add(cover.X, cover.Y, cover.Text, cover.Style, PdfTextFit.Shrink, cover.Area, out var edit));
                    if (edit is not null)
                    {
                        edit.Apply(handle);
                        edits.Add(edit);
                        _losses.Remove(physical);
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
        return results;
    }

    private (PdfTextResult, ChangeObjects?) Patch(int pageIndex, IReadOnlyList<PdfPatch> patches)
    {
        var context = KeepOpen(pageIndex);
        try
        {
            var edit = PdfiumPatch.Create(context, _fonts, new PdfiumTextEditor(handle, context.PhysicalPage, context.Page, context.Size, _fonts, context.Loss, () => NearbyPages(pageIndex)), patches);
            return (new PdfTextResult(edit is null ? PdfTextStatus.Unsafe : PdfTextStatus.Success), edit);
        }
        catch (MissingGlyphException ex)
        {
            return (new PdfTextResult(PdfTextStatus.MissingGlyph, ex.Message), null);
        }
    }

    public Task<IReadOnlyList<PdfRect>> ReadCoversAsync(int pageIndex) => ReadAsync<IReadOnlyList<PdfRect>>(() =>
    {
        if (pageIndex >= _order.Length || OpenPage(_order[pageIndex]) is not (not 0 and var page))
        {
            return [];
        }

        try
        {
            return PdfiumMarks.Covers(page, Pages[pageIndex]);
        }
        finally
        {
            ClosePage(_order[pageIndex], page);
        }
    });

    public Task<PdfInk> ReadInkAsync(int pageIndex) => ReadAsync(() =>
    {
        if (pageIndex >= _order.Length || OpenPage(_order[pageIndex]) is not (not 0 and var page))
        {
            return PdfInk.Empty;
        }

        try
        {
            return PdfiumPageText.Ink(page, Pages[pageIndex]);
        }
        finally
        {
            ClosePage(_order[pageIndex], page);
        }
    });

    public IReadOnlyList<int> PageIds => _order;

    private async Task<PdfTextResult> ChangeTextAsync(int pageIndex, Func<PdfiumTextEditor, (PdfTextResult, PdfiumEdit?)> change)
    {
        PdfTextResult? result = null;
        await ExecuteAsync(() =>
        {
            var (_, physical, page, size, lossy) = KeepOpen(pageIndex);
            var editor = new PdfiumTextEditor(handle, physical, page, size, _fonts, lossy, () => NearbyPages(pageIndex));
            (result, var edit) = change(editor);
            if (edit is not null)
            {
                _losses.Remove(physical); // sửa xong là nội dung trong file đã ở dạng thay
            }

            if (editor.Spill is null || edit is not ChangeObjects text)
            {
                return edit;
            }

            // Hết trang: phần cuối sang một trang mới, tính chung một bước hoàn tác.
            text.Apply(handle);
            var rest = editor.MoveSpill(text, extra => PageAfter(pageIndex, extra));
            if (rest is null)
            {
                text.Revert(handle);
                text.Dispose();
                result = new PdfTextResult(PdfTextStatus.Overflow);
                return null;
            }

            return new EditGroup([text, .. rest], applied: true);
        });
        return result!;
    }

    /// <summary>Thêm trang của file phụ <paramref name="extra"/> ngay sau trang này.</summary>
    private AppendPages PageAfter(int pageIndex, IntPtr extra) =>
        new(SetOrder, _order, pageIndex + 1, 1, (document, at) => FPDF_ImportPagesByIndex(document, extra, [0], 1, at));

    /// <summary>Mở trang để sửa và giữ mở tới khi đóng file, để hoàn tác được trên đúng các đối tượng cũ.</summary>
    private PageContext KeepOpen(int pageIndex)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)pageIndex, (uint)_order.Length);
        SeparateFonts();
        var physical = _order[pageIndex];
        var page = OpenPage(physical);
        if (page == IntPtr.Zero)
        {
            throw new InvalidOperationException("Trang bị hỏng, không sửa được.");
        }

        if (_openPages.TryAdd(physical, page))
        {
            _form?.PageLoaded(page);
            _losses[physical] = PageLoss.Find(handle, physical, Pages[pageIndex]);
            _losses[physical].Prevent(handle, page);
        }

        return new PageContext(handle, physical, page, Pages[pageIndex], _losses.GetValueOrDefault(physical, PageLoss.None));
    }

    /// <summary>
    /// Trước khi mở trang đầu tiên để sửa: có phông trùng tên thì mở lại từ bản đã tách tên. Lúc này chưa giữ đối tượng nào của file,
    /// các bước xoay, xếp trang đã làm vẫn hoàn tác được vì số thứ tự trang không đổi.
    /// </summary>
    private void SeparateFonts()
    {
        if (_fontsChecked)
        {
            return;
        }

        _fontsChecked = true;
        if (_openPages.Count > 0 || FontTwins.Separate(handle, _size) is not { } content)
        {
            return;
        }

        var pin = GCHandle.Alloc(content, GCHandleType.Pinned);
        var again = FPDF_LoadMemDocument64(pin.AddrOfPinnedObject(), (nuint)content.Length, password);
        if (again == IntPtr.Zero || FPDF_GetPageCount(again) != FPDF_GetPageCount(handle))
        {
            if (again != IntPtr.Zero)
            {
                FPDF_CloseDocument(again);
            }

            pin.Free();
            return;
        }

        _fonts.Close();
        _form?.Close();
        FPDF_CloseDocument(handle);
        handle = again;
        _separated = pin;
        _fonts = new EmbeddedFonts(handle);
        _form = PdfiumForm.Load(handle);
    }

    public Task<IReadOnlyList<PdfPageItem>> ReadItemsAsync(int pageIndex) => ReadAsync<IReadOnlyList<PdfPageItem>>(() =>
        pageIndex < _order.Length && KeepOpen(pageIndex) is var context ? PdfiumItems.Read(context.Page, context.Size) : []);

    public Task<bool> DeleteItemsAsync(int pageIndex, IReadOnlyList<PdfPageItem> items) =>
        ChangeItemsAsync(pageIndex, context => PdfiumItems.Delete(context, items));

    public Task<bool> TransformItemsAsync(int pageIndex, IReadOnlyList<PdfPageItem> items, PdfRect from, PdfRect to) =>
        ChangeItemsAsync(pageIndex, context => PdfiumItems.Transform(context, items, from, to));

    private async Task<bool> ChangeItemsAsync(int pageIndex, Func<PageContext, PdfiumEdit?> change)
    {
        var done = false;
        await ExecuteAsync(() =>
        {
            var context = KeepOpen(pageIndex);
            var edit = change(context);
            if (edit is not null)
            {
                _losses.Remove(context.PhysicalPage);
                done = true;
            }

            return edit;
        });
        return done;
    }

    public async Task<IReadOnlyList<int>> SetHiddenTextAsync(IReadOnlyList<(int Page, IReadOnlyList<OcrLine> Lines)> pages, Action<int>? done = null, CancellationToken cancellationToken = default)
    {
        var failed = new List<int>();
        await ExecuteAsync(() =>
        {
            var edits = new List<PdfiumEdit>();
            var changed = new List<int>();
            foreach (var (index, lines) in pages)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    edits.ForEach(e => e.Dispose());
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var context = KeepOpen(index);
                if (PdfiumHiddenText.Replace(context, _fonts, lines) is { } edit)
                {
                    edits.Add(edit);
                    changed.Add(context.PhysicalPage);
                }
                else
                {
                    failed.Add(index);
                }

                done?.Invoke(edits.Count + failed.Count);
            }

            changed.ForEach(p => _losses.Remove(p));
            return edits.Count switch { 0 => null, 1 => edits[0], _ => new EditGroup(edits) };
        });
        return failed;
    }

    public async Task<IReadOnlyList<int>> FlattenScanToTextAsync(IReadOnlyList<(int Page, IReadOnlyList<OcrLine> Lines)> pages, Action<int>? done = null, CancellationToken cancellationToken = default)
    {
        var failed = new List<int>();
        await ExecuteAsync(() =>
        {
            var edits = new List<PdfiumEdit>();
            var changed = new List<int>();
            foreach (var (index, lines) in pages)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    edits.ForEach(e => e.Dispose());
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var context = KeepOpen(index);
                if (PdfiumVisibleText.Replace(context, _fonts, lines) is { } edit)
                {
                    edits.Add(edit);
                    changed.Add(context.PhysicalPage);
                }
                else
                {
                    failed.Add(index);
                }

                done?.Invoke(edits.Count + failed.Count);
            }

            changed.ForEach(p => _losses.Remove(p));
            return edits.Count switch { 0 => null, 1 => edits[0], _ => new EditGroup(edits) };
        });
        return failed;
    }

    public Task<PdfClip> CopyItemsAsync(int pageIndex, IReadOnlyList<PdfPageItem> items) => ReadAsync<PdfClip>(() =>
        CanCopy ? Keep(PdfiumItems.Copy(KeepOpen(pageIndex), items)) : throw new InvalidOperationException("File cấm sao chép nội dung."));

    public Task<PdfClip> CopyPictureAsync(int pageIndex, PdfPicture picture) => ReadAsync<PdfClip>(() =>
        Keep(PdfiumItems.FromPicture(picture, _order[pageIndex])));

    private PdfiumClip Keep(PdfiumClip clip)
    {
        _clips.Add(clip);
        return clip;
    }

    public async Task<IReadOnlyList<PdfPageItem>?> PasteAsync(IReadOnlyList<int> pages, PdfClip clip, PdfRect? at = null, double nudge = 0)
    {
        IReadOnlyList<PdfPageItem>? first = null;
        await ExecuteAsync(() =>
        {
            var source = (PdfiumClip)clip;
            var edits = new List<PdfiumEdit>();
            var done = new List<int>();
            foreach (var index in Checked(pages))
            {
                var context = KeepOpen(index);
                var place = at ?? (source.SourcePage == context.PhysicalPage ? clip.Bounds with { X = clip.Bounds.X + nudge, Y = clip.Bounds.Y + nudge } : clip.Bounds);
                if (PdfiumItems.Paste(context, source, place.FitInside(context.Size), out var items) is not { } edit)
                {
                    edits.ForEach(e => e.Dispose());
                    first = null;
                    return null; // một trang không dán được thì không dán trang nào
                }

                edits.Add(edit);
                done.Add(context.PhysicalPage);
                first ??= items;
            }

            done.ForEach(p => _losses.Remove(p));
            return edits.Count == 1 ? edits[0] : new EditGroup(edits);
        });
        return first;
    }

    public Task<PdfPicture> CaptureAsync(int pageIndex, PdfRect area, double dpi = 400) => ReadAsync(() => Capture(pageIndex, area, dpi));

    private Task<T> ReadAsync<T>(Func<T> read) => Task.Run(async () =>
    {
        await PdfiumEngine.Gate.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            return read();
        }
        finally
        {
            PdfiumEngine.Gate.Release();
        }
    });

    private unsafe PdfPicture Capture(int pageIndex, PdfRect area, double dpi)
    {
        var size = Pages[pageIndex];
        var (x, y) = (Math.Clamp(area.X, 0, size.Width - 1), Math.Clamp(area.Y, 0, size.Height - 1));
        area = new PdfRect(x, y, Math.Clamp(area.Right - x, 1, size.Width - x), Math.Clamp(area.Bottom - y, 1, size.Height - y));
        var scale = Math.Min(dpi / 72, Math.Sqrt(MaxPixels / 2.0 / (area.Width * area.Height)));
        var (width, height) = (Math.Max(1, (int)(area.Width * scale)), Math.Max(1, (int)(area.Height * scale)));
        var (left, top) = (-(int)(area.X * scale), -(int)(area.Y * scale));
        var (pageWidth, pageHeight) = ((int)(size.Width * scale), (int)(size.Height * scale));
        var pixels = new byte[width * height * 4];
        var physical = _order[pageIndex];
        var page = OpenPage(physical);
        if (page == IntPtr.Zero)
        {
            throw new InvalidOperationException("Trang bị hỏng, không lấy được hình.");
        }

        var kept = _openPages.ContainsKey(physical);
        if (!kept)
        {
            _form?.PageLoaded(page);
        }

        fixed (byte* data = pixels)
        {
            var bitmap = FPDFBitmap_CreateEx(width, height, BitmapBgrx, (IntPtr)data, width * 4);
            FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
            FPDF_RenderPageBitmap(bitmap, page, left, top, pageWidth, pageHeight, 0, RenderAnnotations);
            _form?.Draw(bitmap, page, pageWidth, pageHeight, left, top);
            FPDFBitmap_Destroy(bitmap);
        }

        if (!kept)
        {
            _form?.PageClosing(page);
        }

        ClosePage(physical, page);
        for (var i = 3; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
        }

        return new PdfPicture(width, height, pixels, area);
    }

    private IEnumerable<IntPtr> NearbyPages(int pageIndex)
    {
        foreach (var index in Enumerable.Range(0, _order.Length).Where(i => i != pageIndex).OrderBy(i => Math.Abs(i - pageIndex)).Take(10))
        {
            var page = OpenPage(_order[index]);
            if (page != IntPtr.Zero)
            {
                try
                {
                    yield return page;
                }
                finally
                {
                    ClosePage(_order[index], page);
                }
            }
        }
    }

    private IntPtr OpenPage(int physical) => _openPages.TryGetValue(physical, out var page) ? page : FPDF_LoadPage(handle, physical);

    private void ClosePage(int physical, IntPtr page)
    {
        if (page != IntPtr.Zero && !_openPages.ContainsKey(physical))
        {
            FPDF_ClosePage(page);
        }
    }

    private IntPtr Handle => handle;

    private void SetOrder(int[] order) => _order = order;

    private ReorderPages Reorder(int[] after) => new(SetOrder, _order, after);

    private IReadOnlyList<int> Checked(IReadOnlyList<int> pages) =>
        pages.Count > 0 && pages.All(i => i >= 0 && i < _order.Length) ? pages : throw new ArgumentOutOfRangeException(nameof(pages));

    /// <summary>Thực hiện một thao tác sửa và ghi vào lịch sử. Mọi chức năng sửa đều phải đi qua đây để hoàn tác được.</summary>
    internal Task ExecuteAsync(PdfiumEdit edit) => ExecuteAsync(() => edit);

    // create chạy khi đã giữ khoá nên đọc được trạng thái mới nhất; trả về null nếu thao tác không làm đổi gì.
    private Task ExecuteAsync(Func<PdfiumEdit?> create) => EditAsync(() =>
    {
        if (!CanEdit)
        {
            throw new InvalidOperationException("File không cho chỉnh sửa.");
        }

        if (create() is not { } edit)
        {
            return;
        }

        edit.Apply(handle);
        if (_saved > _done)
        {
            _saved = -1;
        }

        _edits.Skip(_done).ToList().ForEach(e => e.Dispose());
        _edits.RemoveRange(_done, _edits.Count - _done);
        _edits.Add(edit);
        _done++;
    });

    public Task UndoAsync() => EditAsync(() =>
    {
        if (CanUndo)
        {
            _edits[_done - 1].Revert(handle);
            _done--;
        }
    });

    public Task RedoAsync() => EditAsync(() =>
    {
        if (CanRedo)
        {
            _edits[_done].Apply(handle);
            _done++;
        }
    });

    public Task<PdfSaveStatus> SaveAsync(string path) => Task.Run(async () =>
    {
        await PdfiumEngine.Gate.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            var status = PdfiumWriter.Save(path, output =>
            {
                if (_done == 0)
                {
                    // Chưa sửa gì thì chép nguyên từng byte: chữ ký số vẫn còn hiệu lực.
                    output.Write((byte[])_data.Target!);
                }
                else
                {
                    PdfiumWriter.WriteDocument(handle, _order, password, output);
                }
            });
            if (status == PdfSaveStatus.Success)
            {
                _saved = _done;
            }

            return status;
        }
        finally
        {
            PdfiumEngine.Gate.Release();
        }
    });

    public Task<PdfSaveStatus> SaveProtectedAsync(string path, PdfProtection? protection) => Task.Run(async () =>
    {
        if (!CanChangeProtection)
        {
            throw new InvalidOperationException("Phải mở bằng mật khẩu chủ sở hữu mới đổi được bảo vệ.");
        }

        if (protection is { AllowsAll: false, OwnerPassword.Length: 0 })
        {
            throw new ArgumentException("Cấm việc gì thì phải có mật khẩu chủ sở hữu.", nameof(protection));
        }

        byte[] plain;
        await PdfiumEngine.Gate.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            plain = PdfiumWriter.WriteUnprotected(handle, _order);
        }
        catch (IOException)
        {
            return PdfSaveStatus.Failed;
        }
        finally
        {
            PdfiumEngine.Gate.Release();
        }

        return PdfiumWriter.Save(path, output =>
        {
            if (protection is null)
            {
                output.Write(plain);
            }
            else
            {
                PdfEncryptor.Write(plain, protection, output);
            }
        });
    });

    public Task<PdfCompressed> CompressAsync(PdfCompression level, IJpegEncoder encoder, IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        if (!CanChangeProtection)
        {
            throw new InvalidOperationException("Phải mở bằng mật khẩu chủ sở hữu mới giảm được dung lượng.");
        }

        var plain = await ReadAsync(() => PdfiumWriter.WriteUnprotected(handle, _order));
        var compressor = new PdfCompressor(plain);
        if (level != PdfCompression.Lossless)
        {
            compressor.Replace(await new PdfImageShrinker(level, encoder).RunAsync(plain, compressor.Images, progress, cancellationToken));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var content = compressor.Write();
        await ReadAsync(() => Check(content)); // không bao giờ đưa ra một file mở không được
        progress?.Report(1);
        return new PdfCompressed(content, _done == 0 ? _size : plain.Length);
    }, cancellationToken);

    private unsafe bool Check(byte[] content)
    {
        fixed (byte* data = content)
        {
            var copy = FPDF_LoadMemDocument64((IntPtr)data, (nuint)content.Length, null);
            try
            {
                return copy != IntPtr.Zero && PdfiumEngine.ReadPages(copy).SequenceEqual(Pages) ? true : throw new IOException("Bản đã nén không mở lại được đúng.");
            }
            finally
            {
                if (copy != IntPtr.Zero)
                {
                    FPDF_CloseDocument(copy);
                }
            }
        }
    }

    // Chạy ngầm lúc người dùng đang xem: chỉ giữ PDFium trong lúc chép ra bộ nhớ, từng chặng ngắn, và ghi đĩa sau khi đã nhả.
    public async Task<PdfSaveStatus> BackupAsync(string path)
    {
        var content = new MemoryStream(_size);
        var order = await ReadAsync(() =>
        {
            PdfiumWriter.WriteDocument(handle, content);
            return PdfiumWriter.IsNaturalOrder(handle, _order) ? null : _order.ToArray();
        });
        if (order is not null)
        {
            var physical = content;
            content = new MemoryStream(_size);
            await Task.Run(async () =>
            {
                await PdfiumEngine.Gate.WaitAsync();
                try
                {
                    PdfiumWriter.WriteReordered(physical, order, password, content);
                }
                finally
                {
                    PdfiumEngine.Gate.Release();
                }
            });
        }

        return await Task.Run(() => PdfiumWriter.Save(path, content.WriteTo));
    }

    /// <summary>File này mở từ bản sao lưu: coi như đang có thay đổi chưa lưu.</summary>
    internal void MarkUnsaved() => _saved = -1;

    private Task EditAsync(Action action) => Task.Run(async () =>
    {
        await PdfiumEngine.Gate.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            ClosePreview(); // giữ các đối tượng trên trang, sắp đổi
            action();
            var sizes = PdfiumEngine.ReadPages(handle);
            Pages = Array.ConvertAll(_order, i => sizes[i]);
        }
        finally
        {
            PdfiumEngine.Gate.Release();
        }
    });

    public Task<byte[]?> RenderAsync(int pageIndex, int pixelWidth, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        await PdfiumEngine.Gate.WaitAsync(cancellationToken);
        try
        {
            return _closed || pageIndex >= Pages.Count ? null : Render(pageIndex, pixelWidth);
        }
        finally
        {
            PdfiumEngine.Gate.Release();
        }
    }, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await PdfiumEngine.Gate.WaitAsync();
        try
        {
            if (!_closed)
            {
                _closed = true;
                ClosePreview();
                _edits.ForEach(e => e.Dispose());
                foreach (var page in _openPages.Values)
                {
                    _form?.PageClosing(page);
                    FPDF_ClosePage(page);
                }

                _clips.ForEach(c => c.Close());
                _fonts.Close();
                _form?.Close();
                FPDF_CloseDocument(handle);
                _data.Free();
                if (_separated.IsAllocated)
                {
                    _separated.Free();
                }
            }
        }
        finally
        {
            PdfiumEngine.Gate.Release();
        }
    }

    // Phóng rất to thì giới hạn độ nét để không hết bộ nhớ; giao diện tự kéo giãn ảnh.
    private static (int Width, int Height) PixelSize(PdfPageSize size, int pixelWidth)
    {
        var ratio = size.Height / size.Width;
        var width = Math.Max(1, (int)Math.Min(pixelWidth, Math.Sqrt(MaxPixels / ratio)));
        return (width, Math.Clamp((int)Math.Round(width * ratio), 1, MaxPixels / width + 1));
    }

    private unsafe byte[]? Render(int pageIndex, int pixelWidth)
    {
        var (width, height) = PixelSize(Pages[pageIndex], pixelWidth);

        var physical = _order[pageIndex];
        var page = OpenPage(physical);
        if (page == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            if (!_openPages.ContainsKey(physical))
            {
                _form?.PageLoaded(page);
            }

            // PDFium vẽ thẳng vào phần điểm ảnh của tệp BMP (32 bit, từ trên xuống): không phải nén hay chép lại.
            var bmp = new byte[BmpHeader + width * height * 4];
            WriteHeader(bmp, width, height);
            fixed (byte* pixels = &bmp[BmpHeader])
            {
                if (!PdfiumRaster.Draw(page, width, height, 0, height, pixels, (bitmap, w, h) => _form?.Draw(bitmap, page, w, h)))
                {
                    return null;
                }
            }

            return bmp;
        }
        finally
        {
            if (!_openPages.ContainsKey(physical))
            {
                _form?.PageClosing(page);
            }

            ClosePage(physical, page);
        }
    }

    private static void WriteHeader(Span<byte> bmp, int width, int height)
    {
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp[2..], bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp[10..], BmpHeader);
        BinaryPrimitives.WriteInt32LittleEndian(bmp[14..], 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp[18..], width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp[22..], -height);
        BinaryPrimitives.WriteInt16LittleEndian(bmp[26..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(bmp[28..], 32);
    }
}
