# PDF

**Tác giả: Vũ Hà Nam**

Ứng dụng desktop (Windows) viết bằng .NET MAUI trên .NET 8. Cấu trúc thư mục và giao diện lấy theo dự án `Forecasting_Tricc` (Clean Architecture + MVVM, theme kiểu shadcn). Phần mềm chỉnh sửa PDF cho nhân viên văn phòng, làm theo từng bước.

## Build và chạy

Cần .NET SDK 8.0.100 trở lên và workload `maui-windows` (`dotnet workload install maui-windows`).

```powershell
.\scripts\build.ps1
dotnet run --project src\Presentation\UI\App\PdfTricc
.\scripts\installer.ps1
```

`installer.ps1` xuất bản rồi đóng gói thành `artifacts\installer\PDF-<phiên bản>.exe` (bọc file `.msi` cùng tên), kèm `PDF-<phiên bản>.zip` (bộ cài và hướng dẫn) để gửi cho người dùng. Máy dựng cần WiX 5 (cài một lần):

```powershell
dotnet tool install --global wix --version 5.0.2
wix extension add -g WixToolset.UI.wixext/5.0.2
wix extension add -g WixToolset.Bal.wixext/5.0.2
```

Bộ cài dành cho từng tài khoản Windows, không cần quyền quản trị, máy khách không cần cài thêm gì. Ra bản mới thì tăng `Version` trong `Directory.Build.props`; bản mới tự thay bản cũ. Không đổi `UpgradeCode` trong `installer/PdfTricc.wxs`. Bộ cài chưa ký số nên Windows có thể cảnh báo khi mở file tải từ mạng.

## Cấu trúc

```
PDF/
├─ PdfTricc.sln
├─ Directory.Build.props, Directory.Packages.props, global.json
├─ scripts/                      build.ps1, publish.ps1, installer.ps1
├─ installer/                    Bộ cài WiX: PdfTricc.wxs, chữ tiếng Việt, hình
├─ licenses/                     Giấy phép các thành phần bên thứ ba, đi kèm bộ cài
├─ tests/Infrastructure.Tests/
└─ src/
   ├─ Common/Shared/             DTO dùng chung (trống)
   ├─ Core/Domain/               Lớp nền Entity, Event, ValueObject
   ├─ Core/Application/          MediatR, Behaviours, Exceptions, Interfaces (IPdfEngine)
   ├─ Infrastructure/            Cài đặt interface của Application (PDFium trong Pdf/)
   └─ Presentation/UI/App/
      ├─ PdfTricc/               App chính: Shell/, Navigation/, Configuration/, Features/, Platforms/, Resources/
      ├─ PdfTricc.CoreMVVM/      BaseView, BaseViewModel, IAppNavigator, IToastService
      ├─ PdfTricc.UI/            Theme và toàn bộ control dùng lại
      ├─ PdfTricc.Common/        Hằng số, route, thông điệp
      └─ PdfTricc.Utils/         Extension
```

## Tiến độ

| Bước | Nội dung | Trạng thái |
|---|---|---|
| 0 | Thử sửa chữ bằng PDFium (`tools/PdfSpike`) | Xong với file mẫu, chưa thử file thật của khách |
| 1 | Mở và xem file (UC01) | Xong |
| 2 | Lưu thành file mới, hoàn tác (UC07) | Xong |
| 3 | Ghép, xoá, xoay, đổi thứ tự trang (UC05, UC06) | Xong |
| 4 | Sửa chữ, đổi font, thêm chữ (UC02) | Xong, chưa thử file thật của khách |
| 5 | Chọn, cắt, sao chép, dán, kéo, đổi cỡ (UC03) | Xong, chưa thử file thật của khách |
| 6 | Chữ ký, dấu (UC04) | Xong, chưa thử bản scan thật và chưa in ra giấy |
| 7 | Che và gõ đè, khôi phục, in | Xong, chưa in thử bằng máy in thật |
| 8 | Giao diện kiểu Word, bộ cài đặt | Xong, chưa thử cài trên máy khác, chưa ký số |
| 9 | Các chức năng quen thuộc của Word (bảng dưới) | Xong, chưa thử file thật của khách |
| 10 | Trang chủ, chuyển đổi hàng loạt qua lại Word, Excel, PowerPoint, ảnh, chữ | Đã biên dịch; phần lõi đã thử trên file mẫu, chưa bấm thử hết trên giao diện |
| 11 | Nhận dạng chữ trong bản scan (OCR), ảnh sang PDF | Phần lõi đã thử trên file mẫu và bản scan thật, chưa bấm thử trên giao diện |
| 12 | Soạn tài liệu Word (.docx) | Trang soạn thảo (JavaScript) đã chạy thử trong Edge với dữ liệu mẫu; phần C# chưa biên dịch, chưa thử với file thật |

## Chức năng theo thẻ

| Thẻ | Có gì |
|---|---|
| Tệp | Mở, lưu, lưu thành, in, xuất ra ảnh PNG/JPG, Word, Excel và .txt (chỉ phần chữ), thông tin file và đếm từ |
| Trang chủ | Cắt, sao chép, dán (cả ảnh chụp màn hình), font, cỡ, đậm, nghiêng, gạch chân, gạch ngang, tô sáng, đổi hoa/thường, màu chữ, chổi định dạng, căn lề đoạn (trái, giữa, phải, đều), giãn dòng, gạch đầu dòng, đánh số, sửa chữ, thêm chữ, chữ ký/dấu, che và gõ đè, tìm, thay thế, chọn tất cả, tay kéo, chụp vùng thành ảnh |
| Chèn | Trang trắng, hình ảnh, bảng, khung, elip, đường thẳng, mũi tên, bút vẽ, ghi chú, liên kết, ngày tháng, ký hiệu |
| Bố trí | Số trang, đầu/chân trang, hình mờ, viền trang, căn chỉnh, dàn đều, xoay mục |
| Trang | Ghép thêm file, tách thành nhiều file (cũng có ở thẻ Trang chủ), trang trắng, xoay, xoá, nhân đôi, lưu trang ra file riêng |
| Xem | Thu phóng, vừa bề ngang, vừa cả trang, cuộn liền hoặc từng trang, hai trang cạnh nhau, tự cuộn, trình chiếu, toàn màn hình, tới trang, tìm |

Bên trái trang có bốn khung: các trang, mục lục, ghi chú, file đính kèm; bấm lại nút đang mở thì đóng khung. Thanh dưới có chuyển trang, ô số trang, quay lại trang vừa xem, kiểu xem và thanh kéo thu phóng.

## Phím tắt

| Phím | Việc |
|---|---|
| Ctrl+O, Ctrl+S, Ctrl+P, Ctrl+W | Mở, lưu, in, đóng tab |
| Ctrl+Tab, Ctrl+Shift+Tab | Sang tab kế tiếp, tab trước |
| Ctrl+Shift+S hoặc F12 | Lưu thành file mới |
| Ctrl+Z, Ctrl+Y hoặc Ctrl+Shift+Z | Hoàn tác, làm lại; lúc đang gõ thì lùi từng từ trong ô gõ |
| Ctrl+X, Ctrl+C, Ctrl+V, Ctrl+A | Cắt, sao chép, dán, chọn tất cả trên trang |
| Ctrl+D, Delete | Nhân đôi, xoá mục đang chọn; không chọn mục nào thì nhân đôi, xoá trang |
| Mũi tên, Shift+mũi tên | Nhích mục đang chọn 1 điểm, 10 điểm |
| Tab, Shift+Tab, F2 | Chọn mục kế tiếp, mục trước; sửa dòng chữ đang chọn, chữ đang bôi trên trang scan |
| Ctrl+B, Ctrl+I, Ctrl+U, Ctrl+K | Đậm, nghiêng, gạch chân, gắn liên kết |
| Ctrl+], Ctrl+[ | Tăng, giảm cỡ chữ |
| Ctrl+Shift+A, Ctrl+Shift+H | Đổi hoa/thường, tô sáng |
| Ctrl+Shift+C, Ctrl+Shift+V | Sao chép, áp dụng định dạng |
| Ctrl+L, Ctrl+E, Ctrl+R | Căn trái, giữa, phải |
| Ctrl+J | Căn đều hai bên |
| Ctrl+T, Ctrl+Enter | Thêm chữ, thêm trang trắng |
| Ctrl+F, Ctrl+H, F3, Shift+F3 | Tìm, thay thế, chỗ kế tiếp, chỗ trước |
| Page Up/Down, Ctrl+Home/End, Ctrl+G | Trang trước/sau, trang đầu/cuối, tới trang |
| Ctrl + / − / 0 / 1 / 2 | Phóng to, thu nhỏ, 100%, vừa cả trang, vừa bề ngang |
| F5, F11 | Trình chiếu, toàn màn hình |
| Ctrl+Shift+G, F1 | Thông tin file, bảng phím tắt |
| Esc | Đóng hộp thoại, thôi công cụ, bỏ chọn, đóng thanh tìm |

Trong tài liệu Word: Ctrl+N tạo mới, Ctrl+P in, Ctrl+K liên kết, Ctrl+D hộp thoại phông chữ, Ctrl+G các đề mục, Ctrl+Shift+C chép định dạng, Ctrl+Shift+V dán chỉ lấy chữ, Shift+F3 đổi hoa thường, Ctrl+Alt+F cước chú, Ctrl+Alt+M chú thích, Ctrl+Alt+1/2/3 tiêu đề, Ctrl+Enter ngắt trang, Ctrl+1/5/2 giãn dòng 1 / 1,5 / 2, Ctrl+Shift+L gạch đầu dòng, Tab và Shift+Tab đổi cấp danh sách, Ctrl+dấu cách bỏ định dạng. Các phím này khai báo ở `KEYS` trong `editor.js`.

Phím khai báo ở `App.xaml.cs` (`RegisterShortcuts`). Thêm phím thì thêm một dòng ở `ShortcutsDialog.cs` và ở bảng này.

## Ghi chú kỹ thuật

Soạn Word (`Features/WordDocs`): ô Word ở trang chủ, hoặc thả file .docx vào trang chủ. Mỗi file một tab.

- Vùng gõ là một khung WebView2 (`WordEditor`) chạy `Resources/Raw/word/editor.html`, không ra mạng được. Máy phải có WebView2 Runtime (Windows 11 có sẵn).
- `DocxFile` (`Core/Application/Common/Word/Docx`) đọc .docx thành HTML và ghép phần đã sửa vào lại file gốc. Khối không sửa được chép nguyên XML gốc; không sửa gì thì file ghi ra đúng từng byte.
- Chỉ xem, không sửa được nhưng vẫn giữ khi lưu: theo dõi thay đổi, trường tự động, cước chú có sẵn trong file, biểu đồ, SmartArt, hình vẽ, hộp chữ của Word, và phương trình có dạng mà `MathText` không đổi ra chữ gõ được. Người dùng xoá chúng thì hỏi trước khi ghi đè. Đầu trang, chân trang có hình hoặc bảng thì chỉ hiện chữ; sửa là thay bằng chữ, hình và bảng trong đó mất.
- Sao lưu tự động khi ngừng gõ khoảng 10 giây, dùng chung `RecoveryStore` với màn PDF; mở lại phần mềm sau khi bị tắt đột ngột thì hỏi khôi phục. Chia trang gần đúng, có thể lệch so với Word. Tài liệu trên 150 trang gõ sẽ chậm.
- Xuất PDF dùng Microsoft Word trên máy (`OfficeToPdf`); máy không có Word thì in thẳng từ trang soạn thảo (`WordEditor.ToPdfAsync`), khi đó cước chú và viền trang không có trong PDF.
- Thiết lập trang, đầu và chân trang, hình mờ, chú thích, cước chú, mục lục nằm ở `DocxFile.Extras.cs`; bên editor.js là biến `setup`. Chỉ thiết lập nào đổi mới được ghi vào file. Đổi đầu trang, chân trang là đổi cho cả tài liệu.
- Mục lục không tự chạy theo khi sửa chữ: bấm lại nút Mục lục để cập nhật.
- Dải công cụ xếp thẻ, nhóm, tên nút theo Word tiếng Việt: Tệp, Trang đầu, Chèn, Thiết kế, Bố trí, Tham khảo, Gửi thư, Xem lại, Xem, Trợ giúp, thêm thẻ Bảng. Ô “Cho tôi biết bạn muốn làm gì” lấy tên lệnh từ chú giải của nút.
- Hình dạng, SmartArt, biểu đồ, WordArt được vẽ thành ảnh (`DRAW` trong editor.js), cách vẽ ghi trong `docPr/@title` để bấm đúp là sửa lại được trong phần mềm; mở bằng Word chỉ là ảnh. Phương trình ghi đúng dạng của Word. Hộp văn bản là bảng một ô, video là liên kết, “Đối tượng” chỉ lấy chữ.
- Gửi thư: danh sách là file CSV (UTF-8), ô ghi «Tên cột», kết quả là mỗi người một file .docx (`DocxFile.Fill`).
- Chưa có so với Word: theo dõi thay đổi (chỉ xem), macro, trích dẫn và tài liệu tham khảo, chỉ mục, thước kẻ, kiểm tra chính tả, dịch, so sánh hai bản, tạo kiểu riêng, chữ chạy quanh hình, bản nháp và đại cương, phần bổ trợ, file .doc.

Trợ lý AI có ở mọi màn: màn PDF gắn sẵn trong `EditorPage`, các màn khác được `ChatDock` bọc lại khi tạo tab (`AppTab.Host`). Công cụ nằm ở các file `EditorPageViewModel.Chat*.cs`; cho Word ở `EditorPageViewModel.ChatWord.cs`, gọi hàm `assistant` trong editor.js; ở trang chủ và màn chuyển đổi trợ lý chỉ làm việc với file trên máy. Trợ lý đọc ảnh scan mỗi lần tối đa 4 trang và dừng khi `MemoryGuard` báo thiếu chỗ.

Trang chủ (`Features/Home`) hiện khi mở phần mềm; màn chỉnh sửa chỉ hiện khi mở một file (`EditorPageViewModel.ShowAsync` tự chuyển sang). Sửa PDF luôn mở hộp chọn file; về trang chủ mà file còn mở thì có nút Quay lại file đang mở. Đóng file thì về trang chủ.

- Mọi ô chuyển đổi ở trang chủ mở tab Chuyển đổi (`Features/Conversion`) với công cụ chọn sẵn. `FileConverter` chuyển một file mà không hỏi gì; `ConvertPageViewModel` chạy lần lượt cả danh sách, lỗi ghi ở dòng của file. File ra không bao giờ đè lên file có sẵn. Thêm công cụ thì thêm một `ConvertTool`, thêm loại file ra thì thêm `ConvertFormat` và nhánh xử lý trong `FileConverter`.
- Ảnh sang PDF (`ConvertKind.PicturesToPdf`): gộp mọi ảnh thành một file hoặc mỗi ảnh một file. Khi gộp mà một ảnh hỏng thì không tạo file.
- PDF sang Word có xem trước và chọn từng khối vẫn ở màn chỉnh sửa, thẻ Tệp, nút Word.
- Ghép và tách chỉ nằm trong màn chỉnh sửa: `OrganizeView` phủ lưới các trang (`PdfPagesView` với `CellWidth`) lên vùng xem; bấm khe giữa hai trang là chọn chỗ chèn hoặc chỗ cắt. Trạng thái ở `EditorPageViewModel.Organize.cs`.
- PDF sang Excel (`ExcelExport`): cột đoán từ các ô thẳng nhau, mỗi trang một sheet. Số không chắc cách đọc, như "1.234", để nguyên thành chữ.
- Word, Excel, PowerPoint sang PDF (`OfficeToPdf`) gọi Office đã cài trên máy qua COM, máy không có phần mềm nào thì trang chủ ẩn ô đó. Không dùng Word để mở PDF: nó đứng chờ ở cửa sổ ẩn.
- Không có thanh bên chung: trang chủ mở bằng nút + ở hàng tab, Cài đặt là màn con mở từ thẻ Tệp hoặc trang chủ.
- Dấu đã lưu nằm ở thư mục `con-dau` trong dữ liệu của app (`StampLibrary`): `con-dau.json` và mỗi dấu hình một file PNG, không mã hoá. Dấu chữ được vẽ lại lúc đóng (`StampRenderer`, Win2D) nên ngày giờ luôn là lúc đóng; lên trang là một hình trong suốt.
- Ctrl+F tìm cả lớp chữ ẩn của PDF scan “đọc được” và cụm từ xuống dòng, có chỗ nào hiện chỗ đó. Thay thế (Ctrl+H) ở lớp chữ ẩn là che chữ cũ bằng màu giấy rồi gõ đè, phần còn lại của dòng dời theo (dời nguyên hình) nên chữ mới giữ đúng cỡ, hết chỗ mới thu nhỏ; vị trí lấy từ lớp chữ ẩn chứ không nhận dạng lại ảnh; chữ cũ vẫn còn trong file, đừng dùng để giấu thông tin mật. Trang scan chưa có lớp chữ thì chưa tìm được.
- File gần đây lưu ở `gan-day.json` trong dữ liệu của app, chỉ có đường dẫn và giờ mở. Trang chủ hiện mỗi trang 10 file.

Phần đọc PDF: interface `IPdfEngine` ở Application, cài đặt bằng PDFium ở `Infrastructure/Pdf`. Màn hình ở `Features/Editor`. PDFium không an toàn đa luồng nên mọi lời gọi phải giữ `PdfiumEngine.Gate`.

Vẽ trang (`PdfiumRaster`): hình cỡ xem thường vẽ gấp đôi rồi thu lại, vì PDFium vẽ nét mảnh dày ít nhất một điểm ảnh làm dòng chấm ở mục lục dính thành vạch đen. Trang và dòng đang gõ (`PdfiumPreview`) phải vẽ cùng một cách.

Xem từng trang (`PdfPagesView.IsContinuous` là false): mọi trang vẫn có chỗ, các trang không hiện nằm hẳn ra ngoài vùng xem, nên lớp sửa chữ và lớp chọn không phải biết đang ở kiểu xem nào.

Thứ tự trang: `PdfiumDocument` giữ danh sách `_order` (trang trên màn hình là trang nào trong PDFium). Xoá, ghép, đổi chỗ chỉ đổi danh sách này nên hoàn tác được nguyên vẹn; khi lưu mới sắp xếp và xoá thật trên một bản sao. Thao tác sửa nội dung trang phải đổi chỉ số qua `_order` trước khi gọi PDFium.

Thêm một chức năng sửa: viết lớp kế thừa `PdfiumEdit` (có `Apply` và `Revert`), chạy qua `PdfiumDocument.ExecuteAsync`, và ở màn hình gọi qua `EditorPageViewModel.EditAsync`. Làm đúng như vậy thì hoàn tác, làm lại, cờ "Có thay đổi chưa lưu" và vẽ lại trang tự chạy.

Sửa chữ (`PdfiumTextEditor`): PDF không có khái niệm dòng, `PdfiumPageText` gộp các cụm chữ cùng đường chân thành dòng. Khi sửa chỉ thay cụm có chữ đổi, các dòng khác giữ nguyên. Những điều cần nhớ:

- PDFium lặng lẽ bỏ ký tự mà font nhúng không có. Vì vậy chỉ dùng font gốc cho ký tự đã thấy hiện bằng chính font đó; thiếu thì nhúng font Windows tương tự (`SystemFont`), mỗi font làm file lưu nặng thêm khoảng 0,5–1 MB. Danh sách phông là mọi font TrueType đã cài trong Windows, font đủ dấu tiếng Việt xếp trước; bỏ font ký hiệu, font cấm nhúng, font mã cũ và font nặng hơn 8 MB (chữ Hán).
- PDFium ghi lại cả trang khi sửa, và làm mất khoảng cách chữ căn đều (đã xử lý ở `PdfiumSpacing`), hình tô chuyển màu, ảnh nhúng thẳng trong nội dung. Mỗi lần sửa đều chạy thử trên bản sao và so ảnh; có gì khác ngoài vùng dòng đang sửa thì từ chối (`PdfTextStatus.Unsafe`).
- Dòng đang gõ do `PdfiumPreview` vẽ trên một bản sao của trang bằng đúng font của file, nên nhìn thấy sao thì ghi ra vậy; `TextEditOverlay.Live.cs` vẽ con trỏ và vùng bôi chọn. TextBox của Windows vẫn nhận phím nhưng ẩn đi. Dòng không vẽ trước được (chữ xoay) thì hiện ô gõ thường.
- Phím ↑ ↓ lúc đang gõ: nhận dòng này rồi sang dòng kế. Trong một đoạn văn thì ↑ ↓ đi qua các dòng của đoạn trước.
- Dồn chữ (`PdfParagraph`, `PdfiumTextEditor.Flow.cs`): các dòng liền nhau cùng font, cỡ, lề trái, khoảng cách và dòng trên đầy tới lề phải là một đoạn; có chữ khác nằm ngang hàng (mục lục, bảng, nhiều cột) thì vẫn sửa từng dòng. Dòng nào trước và sau chỗ sửa không đổi thì để yên. Chữ dài quá lề phải thì tự xuống dòng và đẩy nội dung bên dưới xuống (`PdfiumTextEditor.Push.cs`), kể cả bảng, hình, liên kết; chân trang và cột bên cạnh đứng yên. Trang hết chỗ thì hỏi thu nhỏ chữ hay đưa phần cuối sang trang mới. Bớt chữ thì nội dung bên dưới không được kéo lên.
- Ô phông chữ là `SearchSelect`: bấm vào là gõ được để lọc, mũi tên và Enter để chọn, Esc để đóng.
- Kiểu riêng từng phần chữ: `PdfTextDraft` giữ kiểu của từng ký tự đang gõ. Bôi đen rồi bấm chuột phải hiện `TextMenu`, một khung liền: hai hàng định dạng ở trên (phông, cỡ, đậm, nghiêng, màu theo `ColorPalette`), cắt, sao chép, dán ở dưới. Không bôi đen thì đổi kiểu cho cả dòng hoặc cả đoạn đang sửa.
- Trang đã sửa chữ được giữ mở tới khi đóng file để hoàn tác trên đúng các đối tượng cũ. Mở và đóng trang phải qua `OpenPage`, `ClosePage` của `PdfiumDocument`.
- Chưa sửa được: font mã cũ TCVN3/VNI, chữ trong khối lồng (form XObject).
- Ở màn hình, mọi thao tác mới phải gọi `CommitTextAsync` trước (đi qua `EditAsync` thì đã có sẵn).

Chọn, cắt, dán (`PdfiumItems`):

- Một mục là một dòng chữ hoặc một hình. Hình phủ gần hết trang (trang scan) không chọn được, để khỏi bấm nhầm nền. Nét vẽ (đường kẻ, khung, vệt tô sáng) chọn được bằng cách bấm đúng vào nét; trang bản vẽ có quá nhiều nét thì chỉ chọn được 2000 nét trên cùng.
- Trang scan có lớp chữ ẩn thì bôi chữ được như trong trình duyệt (`PdfInk`, `PickOverlay`): kéo chuột theo từng ký tự, bấm đúp lấy một từ, bấm ba lần lấy cả dòng, Ctrl+A lấy cả trang; rồi chép, tô sáng, gạch chân, gạch ngang. Vị trí lấy từ lớp chữ ẩn, không nhận dạng lại ảnh. Mỗi lần bôi trong một trang. Trang scan chưa có lớp chữ thì kéo chuột vẫn là kéo khung.
- Chuột phải vào chữ trong ảnh scan (đang bôi, đã tô sáng, hoặc một từ) có “Sửa chữ” (`EditorPageViewModel.PickEdit.cs`): che chữ cũ rồi gõ đè tại chỗ, điền sẵn chữ cũ, phông và cỡ dò theo nét trên ảnh, đổi được như Word. Sửa giữa dòng thì phần sau dời theo; bôi nhiều dòng của một đoạn thì gõ như đoạn văn (`PdfTextFrame`). Không đổi gì thì không che. Chữ cũ vẫn còn trong file.
- Dán chữ là dựng lại chữ thật, sửa tiếp được. Hình, và chữ không dựng lại được, dán ra thành khối (form XObject) nên giữ nguyên chất lượng, dán nhiều trang chỉ tốn chỗ một lần. Hình dán ra kéo được, xoá được.
- Nội dung đã sao chép chỉ dán được trong cùng file. Riêng chữ ký, dấu dán được sang file ở tab khác (`SharedClip`); chữ thì sang file khác thành chữ thường.
- `PdfPageItem.Objects` là số thứ tự trên trang, chỉ đúng tới lần sửa kế tiếp. Mọi thao tác đều chạy thử trên bản sao trước (`PdfiumTrial`).

Các chức năng kiểu Word:

- Tìm và thay thế (`PdfFind`) chỉ xét trong từng dòng, vì PDF không lưu đoạn văn. Chữ thay dài hơn thì được thu lại cho vừa, không tự xuống dòng.
- Gạch chân, gạch ngang, tô sáng là hình vẽ đặt cạnh chữ, sửa chữ sau đó thì chúng không tự dài ra.
- Số trang, đầu/chân trang, hình mờ, viền (`PdfiumMarks`) được đánh dấu riêng để lần sau thay hoặc bỏ được; chỉ bỏ được thứ do phần mềm này đặt.
- PDFium không mã hoá được nên màn chỉnh sửa chưa có chức năng đặt mật khẩu. Lõi có sẵn `PdfEncryptor` (AES-256) nhưng chưa màn nào dùng.

Nhận dạng chữ (`Infrastructure/Ocr`, `OcrPages`, `PdfiumHiddenText`), dùng ở màn chuyển đổi và trợ lý AI: Tesseract 5 chạy ngay trên máy, không cần mạng. Kết quả là lớp chữ ẩn nằm trên ảnh: tìm, chép, xuất ra được nhưng không sửa được; hình trang không đổi.

- Gọi thẳng DLL của Tesseract. Dữ liệu ngôn ngữ nạp qua bộ nhớ, vì Tesseract không mở được file trong thư mục có dấu tiếng Việt. DLL của Visual C++ đi kèm vì máy khách có thể chưa cài.
- Dữ liệu `vie` dùng một mình đọc được cả tiếng Anh, và đo được là đúng hơn `vie+eng`. Nền giấy được làm phẳng trước khi đọc (`PagePaper`), nhờ vậy ảnh chụp sáng tối không đều vẫn đọc được.
- Trang nằm ngang hoặc lộn ngược: hướng đang có mà đọc không chắc thì thử các hướng còn lại, nên những trang đó chậm hơn.
- `HollowFont` dựng font cho lớp chữ ẩn, chỉ nặng vài KB. Mỗi ký tự phải có khung, nếu không PDFium bỏ qua chữ trên trang xoay.
- Không đọc được chữ viết tay; chữ quá nhỏ trên bản vẽ và con dấu đè lên chữ thì hay sai. Trang PDFium không ghi lại nguyên vẹn được thì để nguyên và báo ra.

Giảm dung lượng (`PdfCompressor`, `PdfImageShrinker`), có ở lõi nhưng chưa màn nào dùng: làm trên bản không mã hoá mà PDFium vừa ghi, luôn lưu ra file khác.

- Ảnh nét hơn mức chọn thì thu lại và nén JPEG bằng `JpegEncoder` của Windows. Ảnh màu in ấn (CMYK), đen trắng 1 bit, JPEG 2000, bảng màu, trong suốt theo màu và ảnh chụp màn hình thì để nguyên.
- Luồng dữ liệu được nén lại, luồng giống nhau gộp làm một, đối tượng không ai dùng thì bỏ, đối tượng nhỏ gói vào object stream.
- Bản vẽ toàn nét vector gần như không giảm được. Giảm dưới 3% thì không tạo file.
- Lưu tiếp bản nhẹ bằng phần mềm thì PDFium tháo các gói ra nên file nặng lên một chút.

Che và gõ đè: chỉ phủ một hình chữ nhật màu giấy lên nội dung cũ, nội dung cũ vẫn còn trong file (BR06).

Khôi phục (`RecoveryStore`): sau khi ngừng sửa 10 giây thì ghi một bản sao lưu vào thư mục `khoi-phuc` trong dữ liệu của app trên máy; xoá khi đã lưu hoặc đóng file. File `.json` đi kèm được giữ mở suốt phiên, mở được nó nghĩa là phiên đó đã chết.

In (`PdfPrinter`): vẽ từng trang thành ảnh 300 dpi rồi gửi máy in. Trang vừa khổ giấy thì in đúng cỡ thật, to hơn thì thu nhỏ.

File mẫu cho test tạo bằng `python tools/make_test_pdfs.py` (cần `pymupdf`, chỉ dùng khi phát triển, không đi kèm phần mềm).

Mở nhiều file (`AppTabs`): mỗi file một tab, có riêng `EditorPage`, `EditorPageViewModel` và `RecoveryStore`, nên hai lớp sau không được đăng ký singleton. Mở file phải qua `AppTabs` (file đã mở thì chuyển tới tab của nó). Màn của tab khác chỉ ẩn đi, không gỡ ra. `TabStrip` vẽ hàng tab và chừa chỗ kéo cửa sổ. Nút + mở trang chủ, chọn file thì file thế chỗ tab đó.

Thanh công cụ (`EditorPage.xaml`) theo kiểu Word: `RibbonTabs`, `RibbonGroup`, `RibbonButton` trong `PdfTricc.UI`. Thẻ nào bấm tới mới được gắn vào màn hình, để mở file nhanh. Thêm một nút thì đặt vào nhóm đúng việc; việc hay dùng nhất để ở thẻ Trang chủ. Nhóm Phông chữ chỉ sáng khi đang gõ, đang chọn chữ hoặc sắp gõ chữ mới (`CanFormat`).

Giao diện lấy cảm hứng từ Adobe Acrobat, không dùng biểu tượng hay hình ảnh của Adobe (biểu tượng công cụ là bộ Lucide):

- Bảng màu ở `ShadcnColors.Light.cs`, `ShadcnColors.Dark.cs`. `Hover` là nền khi rê chuột, `Accent` là nền của thứ đang chọn.
- Biểu tượng loại file (PDF, Word, Excel, PowerPoint, ảnh, chữ) ở `AppIcons.cs`, tự vẽ theo phong cách Microsoft 365 bằng `python tools/make_icons.py`, không chép file hình của Microsoft.
- Màu riêng của từng biểu tượng công cụ ở `ToolTints.cs`; biểu tượng không khai báo thì dùng màu chữ.
- Hiệu ứng dùng chung ở `Motion.cs`, tự tắt khi người dùng tắt hiệu ứng trong Windows.
- Thanh công cụ nhanh nổi bên trái trang là `QuickBar` trong `EditorPage.xaml`.

Nhật ký nằm ở `%LOCALAPPDATA%\PDF\Logs`. Gỡ phần mềm không xoá nhật ký và bản sao lưu.

## Bản quyền

Dùng thử 14 ngày, sau đó cần mã kích hoạt cấp riêng cho từng máy; hết hạn thì chỉ còn xem và in. Không cần mạng.

- Mã gồm mã máy, ngày cấp, ngày hết hạn và chữ ký ECDSA P-256 (`Shared/Licensing/LicenseCode.cs`). App chỉ có khoá công khai.
- Tạo mã bằng `tools/TaoMa`. Khoá bí mật nằm ở `%USERPROFILE%\N_PDF-ban-quyen\khoa-bi-mat.pem`: phải sao lưu, không đưa lên GitHub, không gửi cho ai. Mất khoá thì phải đổi `LicenseCode.PublicKey` và cấp lại mọi mã.
- Quy tắc hạn dùng ở `Infrastructure/Licensing`. Thông tin lưu ở hai nơi (file `ban-quyen.dat` và registry), chỉnh lùi giờ máy không kéo dài được hạn.
- Chức năng mới có sửa hoặc xuất file thì chặn bằng `CanEdit` (màn chỉnh sửa) hoặc `LicenseDialog.AllowAsync()`.

### Làm rối code

Bản Release tự được làm rối bằng Obfuscar (`src/Directory.Build.targets`): đổi tên những gì không công khai và mã hoá chuỗi. Bản Debug giữ nguyên. Tắt tạm: `dotnet build -c Release -p:LamRoi=false`.

- Kiểu `private`/`internal` được ghi ra JSON hoặc tìm theo tên thì phải khai báo trong `LamRoiGiuKieu` ở `PdfTricc.csproj`, không thì bản Release chạy sai.
- Lỗi trong nhật ký của bản Release hiện tên đã rối. Tra lại tên gốc ở `obj/Release/.../lam-roi/ten-goc.txt` của từng dự án; giữ file này cho mỗi bản đã phát hành, đừng gửi kèm app.

## Sửa cho dự án của bạn

- Tên ứng dụng: `PdfTricc.Common/Const/AppConstants.cs` (`AppName`, `Author`, `AppInitials`); tên gói và phiên bản: `PdfTricc.csproj`.
- Logo: hàm `pdf()` trong `tools/make_icons.py`, dùng cho cả nền sáng và nền tối. Chạy lại file này thì `pdf_logo.svg`, `Resources/AppIcon`, `Resources/Splash` và hai ảnh `.bmp` trong `installer` đổi theo.

Thêm một màn hình:

1. Tạo `Features/<Tên>/Pages/<Tên>Page.xaml` kế thừa `core:BaseView`, kèm ViewModel kế thừa `BaseViewModel`.
2. Khai báo route trong `PdfTricc.Common/Const/RouteNames.cs`.
3. Đăng ký bằng `builder.AddView<...>(...)` trong `Configuration/ServiceRegistration.cs`.
4. Thêm `SidebarItem` vào `Shell/MainPage.xaml`.
