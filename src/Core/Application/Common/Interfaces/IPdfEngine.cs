namespace PdfTricc.Application.Common.Interfaces;

/// <summary>Mở file PDF. Mọi hàm chạy ở luồng nền, gọi được từ giao diện.</summary>
public interface IPdfEngine
{
    /// <summary>Các font dùng được khi đổi font hoặc thêm chữ, đều đủ dấu tiếng Việt.</summary>
    IReadOnlyList<string> FontFamilies { get; }

    /// <summary>Không ném lỗi với các trường hợp thường gặp (sai mật khẩu, file hỏng…); xem <see cref="PdfOpenResult.Status"/>.</summary>
    Task<PdfOpenResult> OpenAsync(string path, string? password = null);

    /// <summary>File mới có một trang A4 trắng, chưa ghi ra đĩa. <paramref name="path"/> là tên sẽ gợi ý khi lưu.</summary>
    Task<IPdfDocument> CreateAsync(string path);

    /// <summary>File mới, mỗi ảnh một trang vừa khít ảnh, chưa ghi ra đĩa. <see cref="PdfPicture.Bounds"/> là cỡ trang.</summary>
    Task<IPdfDocument> CreateAsync(string path, IReadOnlyList<PdfPicture> pictures);

    /// <summary>Ghi file an toàn: hỏng giữa chừng không làm mất file cũ cùng tên.</summary>
    Task<PdfSaveStatus> WriteAsync(string path, byte[] content);

    /// <summary>Mở bản sao lưu do <see cref="IPdfDocument.BackupAsync"/> ghi (F15). File mở ra mang tên file gốc và đang có thay đổi chưa lưu.</summary>
    Task<PdfOpenResult> OpenBackupAsync(string backup, string originalPath, string? password = null);
}

/// <summary>Một file PDF đang mở. Nội dung đã nạp vào bộ nhớ nên không khoá file trên đĩa.</summary>
public interface IPdfDocument : IAsyncDisposable
{
    string Path { get; }

    /// <summary>Khổ từng trang (điểm, 1/72 inch), đã tính hướng xoay. Đọc lại sau mỗi lần sửa, hoàn tác, làm lại.</summary>
    IReadOnlyList<PdfPageSize> Pages { get; }

    /// <summary>File cho phép sửa nội dung, hoặc đã mở bằng mật khẩu chủ sở hữu (BR02).</summary>
    bool CanEdit { get; }

    /// <summary>File cho phép sao chép nội dung, hoặc đã mở bằng mật khẩu chủ sở hữu (BR02).</summary>
    bool CanCopy { get; }

    /// <summary>File cho phép in, hoặc đã mở bằng mật khẩu chủ sở hữu.</summary>
    bool CanPrint { get; }

    /// <summary>File đã được ký số (BR03).</summary>
    bool IsSigned { get; }

    /// <summary>File đang có mật khẩu hoặc giới hạn quyền.</summary>
    bool IsProtected { get; }

    /// <summary>File không được bảo vệ, hoặc đã mở bằng mật khẩu chủ sở hữu: được đặt, đổi, gỡ bảo vệ.</summary>
    bool CanChangeProtection { get; }

    bool CanUndo { get; }

    bool CanRedo { get; }

    /// <summary>Nội dung đang khác với lần lưu gần nhất (hoặc lúc mở, nếu chưa lưu). Hoàn tác về đúng bản đã lưu thì hết.</summary>
    bool HasUnsavedChanges { get; }

    /// <summary>Xoay thêm <paramref name="quarterTurns"/> lần 90° theo chiều kim đồng hồ (số âm là ngược chiều). Chỉ số trang từ 0.</summary>
    Task RotatePagesAsync(IReadOnlyList<int> pages, int quarterTurns);

    /// <summary>Không cho xoá hết: file phải còn ít nhất một trang (BR10).</summary>
    Task DeletePagesAsync(IReadOnlyList<int> pages);

    /// <summary>Đưa các trang tới trước trang đang ở <paramref name="position"/> (bằng số trang là cuối file), giữ thứ tự giữa chúng.</summary>
    Task MovePagesAsync(IReadOnlyList<int> pages, int position);

    /// <summary>Ghép trang từ file khác vào trước trang <paramref name="position"/>, giữ khổ giấy của trang nguồn (BR09). File nguồn phải cho sao chép (BR02); ghép xong đóng được ngay.</summary>
    Task InsertPagesAsync(IPdfDocument source, IReadOnlyList<int> sourcePages, int position);

    /// <summary>Các dòng chữ sửa được trên một trang.</summary>
    Task<PdfPageText> ReadTextAsync(int pageIndex);

    /// <summary>
    /// Sửa một dòng vừa đọc bằng <see cref="ReadTextAsync"/> (UC02); chữ rỗng là xoá dòng. Chỉ đổi file khi kết quả là
    /// <see cref="PdfTextStatus.Success"/>. Các dòng khác không bị dịch chuyển (BR04).
    /// </summary>
    Task<PdfTextResult> EditTextAsync(int pageIndex, PdfTextLine line, string text, PdfTextChange change, PdfTextFit fit = PdfTextFit.Ask);

    /// <summary>
    /// Hình của chữ đang gõ, vẽ bằng đúng font và vị trí sẽ ghi vào file; file không đổi. null là không vẽ trước được
    /// (chữ xoay, ký tự không font nào có).
    /// </summary>
    /// <param name="pixelWidth">Bề rộng cả trang, như <see cref="RenderAsync"/>.</param>
    Task<PdfTextPreview?> PreviewTextAsync(int pageIndex, PdfTextPlace place, string text, IReadOnlyList<PdfTextSpan> spans, int pixelWidth, PdfParagraphFormat? format = null);

    /// <summary>
    /// Ghi chữ vừa gõ: sửa dòng, sửa cả đoạn (chữ tự dồn qua các dòng) hoặc thêm chữ mới, tuỳ <paramref name="place"/>. Chữ tự xuống dòng ở lề
    /// phải và đẩy nội dung bên dưới xuống. Trang hết chỗ thì là <see cref="PdfTextStatus.Overflow"/>; với <see cref="PdfTextFit.Wrap"/> thì phần cuối sang một trang mới.
    /// </summary>
    Task<PdfTextResult> WriteTextAsync(int pageIndex, PdfTextPlace place, string text, IReadOnlyList<PdfTextSpan> spans, PdfTextFit fit = PdfTextFit.Ask, PdfParagraphFormat? format = null);

    /// <summary>Căn lề, giãn dòng, thêm bớt dấu đầu dòng cho các đoạn có chữ nằm trong <paramref name="items"/>. Hết trang thì phần cuối sang trang mới. Tính là một bước hoàn tác.</summary>
    Task<PdfRewriteResult> FormatParagraphsAsync(int pageIndex, IReadOnlyList<PdfPageItem> items, PdfParagraphFormat format);

    /// <summary>Thêm một dòng chữ mới, đầu đường chân chữ ở (<paramref name="x"/>, <paramref name="y"/>) tính như <see cref="PdfTextLine"/>.</summary>
    Task<PdfTextResult> AddTextAsync(int pageIndex, double x, double y, string text, PdfTextStyle style, PdfTextFit fit = PdfTextFit.Ask);

    /// <summary>
    /// Che một vùng bằng màu giấy xung quanh rồi gõ chữ lên (F14), tính là một bước hoàn tác; chữ được phép rỗng.
    /// Chỉ che bằng mắt: nội dung cũ vẫn còn trong file (BR06).
    /// </summary>
    Task<PdfTextResult> CoverAsync(int pageIndex, PdfRect area, double x, double y, string text, PdfTextStyle style, PdfTextFit fit = PdfTextFit.Ask);

    /// <summary>Che và gõ đè nhiều chỗ, tính chung là một bước hoàn tác; chữ dài quá thì thu nhỏ. Trả về kết quả từng chỗ, chỗ không làm được thì giữ nguyên.</summary>
    Task<IReadOnlyList<PdfTextResult>> CoverAsync(IReadOnlyList<PdfCover> covers);

    /// <summary>Các vùng đã bị che (F14) trên trang: chữ trong ảnh ở đó không còn nhìn thấy.</summary>
    Task<IReadOnlyList<PdfRect>> ReadCoversAsync(int pageIndex);

    /// <summary>Chữ bôi được trên trang scan, đã bỏ chữ bị che; rỗng nếu trang không có lớp chữ ẩn. Không nhận dạng lại ảnh.</summary>
    Task<PdfInk> ReadInkAsync(int pageIndex);

    /// <summary>Số riêng của từng trang, không đổi khi dời chỗ, để nhận ra trang cũ.</summary>
    IReadOnlyList<int> PageIds { get; }

    /// <summary>Các dòng chữ và hình chọn được trên trang, cái nằm trên đứng sau. Hình phủ gần hết trang (nền, trang scan) không tính.</summary>
    Task<IReadOnlyList<PdfPageItem>> ReadItemsAsync(int pageIndex);

    /// <summary>false là trang có thứ không ghi lại đúng được nên giữ nguyên, không xoá.</summary>
    Task<bool> DeleteItemsAsync(int pageIndex, IReadOnlyList<PdfPageItem> items);

    /// <summary>Dời và co giãn các mục sao cho khung <paramref name="from"/> thành <paramref name="to"/>. false như <see cref="DeleteItemsAsync"/>.</summary>
    Task<bool> TransformItemsAsync(int pageIndex, IReadOnlyList<PdfPageItem> items, PdfRect from, PdfRect to);

    Task<PdfClip> CopyItemsAsync(int pageIndex, IReadOnlyList<PdfPageItem> items);

    /// <summary>Lấy hình một vùng của trang (UC04).</summary>
    Task<PdfPicture> CaptureAsync(int pageIndex, PdfRect area, double dpi = 400);

    Task<PdfClip> CopyPictureAsync(int pageIndex, PdfPicture picture);

    /// <summary>
    /// Dán lên trên cùng của mỗi trang, luôn nằm trong khổ trang (BR07); mọi trang tính là một bước hoàn tác.
    /// Trả về các mục vừa dán ở trang đầu tiên, null nếu có trang không dán được (khi đó không trang nào đổi).
    /// </summary>
    /// <param name="at">Khung đích; null là cùng toạ độ với bản gốc.</param>
    /// <param name="nudge">Đặt lệch đi bao nhiêu nếu dán vào chính trang gốc.</param>
    Task<IReadOnlyList<PdfPageItem>?> PasteAsync(IReadOnlyList<int> pages, PdfClip clip, PdfRect? at = null, double nudge = 0);

    /// <summary>Các chỗ khớp trên một trang, từ trên xuống.</summary>
    Task<IReadOnlyList<PdfTextMatch>> FindTextAsync(int pageIndex, PdfFind find);

    /// <summary>
    /// Đổi chữ hoặc kiểu của nhiều dòng, tính là một bước hoàn tác. Dòng nào không đổi được thì giữ nguyên và đếm vào kết quả;
    /// riêng khi <paramref name="fit"/> là Ask mà có dòng quá dài thì không đổi dòng nào.
    /// </summary>
    /// <param name="items">Chỉ xét các mục này; null là mọi dòng của các trang.</param>
    /// <param name="rewrite">Nhận trang và dòng, trả về chữ và kiểu mới; null là bỏ qua dòng đó.</param>
    Task<PdfRewriteResult> RewriteTextAsync(IReadOnlyList<int> pages, IReadOnlyList<PdfPageItem>? items, Func<int, PdfTextLine, PdfTextRewrite?> rewrite, PdfTextFit fit);

    /// <summary>Vẽ thêm lên trên cùng của trang. false như <see cref="DeleteItemsAsync"/>.</summary>
    Task<bool> AddShapesAsync(int pageIndex, IReadOnlyList<PdfShape> shapes);

    /// <summary>Dời từng mục tới chỗ riêng của nó (căn chỉnh), tính là một bước hoàn tác.</summary>
    Task<bool> ArrangeItemsAsync(int pageIndex, IReadOnlyList<(PdfPageItem Item, PdfRect To)> places);

    Task<bool> RotateItemsAsync(int pageIndex, IReadOnlyList<PdfPageItem> items, int quarterTurns);

    /// <summary>Đặt số trang, đầu/chân trang, hình mờ hoặc viền; nội dung cùng loại đã đặt trước đó được thay. Trang nào nhận null thì chỉ bỏ nội dung cũ.</summary>
    Task<PdfMarkResult> MarkPagesAsync(PdfMarkKind kind, IReadOnlyList<int> pages, Func<int, PdfPageSize, PdfPageMark?> create);

    /// <summary>
    /// Đặt lớp chữ ẩn đọc được từ ảnh lên các trang, thay lớp chữ ẩn cũ; tính là một bước hoàn tác. Trả về các trang không đặt được.
    /// Huỷ giữa chừng thì không trang nào bị đổi.
    /// </summary>
    Task<IReadOnlyList<int>> SetHiddenTextAsync(IReadOnlyList<(int Page, IReadOnlyList<OcrLine> Lines)> pages, Action<int>? done = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Biến các trang ảnh scan thành chữ thật nhìn thấy, sửa được: xoá ảnh và lớp chữ ẩn, ghi chữ từ OCR. Mất con dấu, chữ ký; bố cục gần đúng.
    /// Tính là một bước hoàn tác. Trả về các trang không đổi được. Huỷ giữa chừng thì không trang nào bị đổi.
    /// </summary>
    Task<IReadOnlyList<int>> FlattenScanToTextAsync(IReadOnlyList<(int Page, IReadOnlyList<OcrLine> Lines)> pages, Action<int>? done = null, CancellationToken cancellationToken = default);

    Task InsertBlankPageAsync(int position, PdfPageSize size);

    /// <summary>Chép các trang rồi đặt bản sao vào trước trang ở <paramref name="position"/>.</summary>
    Task DuplicatePagesAsync(IReadOnlyList<int> pages, int position);

    Task<IReadOnlyList<PdfNote>> ReadNotesAsync(int pageIndex);

    Task AddNoteAsync(int pageIndex, double x, double y, string text);

    /// <summary>Sửa ghi chú, hoặc xoá nếu <paramref name="text"/> là null. Chỉ với ghi chú có <see cref="PdfNote.CanChange"/>.</summary>
    Task ChangeNoteAsync(int pageIndex, PdfNote note, string? text);

    /// <summary>Gắn địa chỉ web lên các vùng, kèm nét gạch chân.</summary>
    Task<bool> AddLinkAsync(int pageIndex, IReadOnlyList<PdfRect> areas, string address, IReadOnlyList<PdfShape> underline);

    Task<PdfInfo> ReadInfoAsync();

    /// <summary>Chữ, nét kẻ, ảnh của một trang kèm vị trí.</summary>
    Task<PdfPageLayout> ReadLayoutAsync(int pageIndex);

    /// <summary>Lấy một ảnh trên trang ra, giữ chất lượng gốc; null nếu không đọc được.</summary>
    Task<PdfImageFile?> ReadImageAsync(int pageIndex, int image);

    /// <summary>Vẽ một vùng của trang thành ảnh.</summary>
    /// <param name="withText">false là bỏ chữ, chỉ lấy hình và nền.</param>
    Task<PdfImageFile?> DrawAreaAsync(int pageIndex, PdfRect area, bool withText, bool withImages, double dpi = 220);

    /// <summary>Mục lục của file, theo thứ tự hiện ra; rỗng nếu file không có.</summary>
    Task<IReadOnlyList<PdfOutlineItem>> ReadOutlineAsync();

    Task<IReadOnlyList<PdfAttachment>> ReadAttachmentsAsync();

    /// <summary>Nội dung một file đính kèm, null nếu không đọc được.</summary>
    Task<byte[]?> ReadAttachmentAsync(int index);

    /// <summary>Ghi mỗi nhóm trang ra một file riêng, dừng ở file đầu tiên không ghi được. Không tính là đã lưu.</summary>
    Task<PdfSaveStatus> ExportPagesAsync(IReadOnlyList<(string Path, IReadOnlyList<int> Pages)> parts, IProgress<int>? progress = null);

    Task UndoAsync();

    Task RedoAsync();

    /// <summary>Ghi ra <paramref name="path"/>, đè lên nếu đã có. Không ném lỗi khi không ghi được; file cũ ở đó và các thay đổi đang có vẫn còn nguyên.</summary>
    Task<PdfSaveStatus> SaveAsync(string path);

    /// <summary>
    /// Ghi một bản có mật khẩu và quyền mới; <paramref name="protection"/> là null thì ghi bản không bảo vệ. File đang mở không đổi
    /// và vẫn tính là chưa lưu, nên không được ghi vào đúng file đang mở. Chữ ký số trong bản ghi ra mất hiệu lực.
    /// </summary>
    Task<PdfSaveStatus> SaveProtectedAsync(string path, PdfProtection? protection);

    /// <summary>
    /// Tạo một bản nhẹ hơn, gồm cả thay đổi chưa lưu; file đang mở không đổi. Bản này không có mật khẩu và chữ ký số mất hiệu lực.
    /// </summary>
    Task<PdfCompressed> CompressAsync(PdfCompression level, IJpegEncoder encoder, IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Ghi bản sao lưu để khôi phục khi máy tắt đột ngột; không tính là đã lưu.</summary>
    Task<PdfSaveStatus> BackupAsync(string path);

    /// <summary>Vẽ một trang (chỉ số từ 0) thành ảnh BMP rộng <paramref name="pixelWidth"/> điểm ảnh; null nếu file đã đóng hoặc trang không vẽ được.</summary>
    Task<byte[]?> RenderAsync(int pageIndex, int pixelWidth, CancellationToken cancellationToken = default);
}
