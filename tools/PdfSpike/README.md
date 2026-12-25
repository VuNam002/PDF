# Bước 0: thử sửa chữ bằng PDFium

Chương trình dòng lệnh để thử kỹ thuật, không thuộc `PdfTricc.sln`.

```powershell
dotnet run --project tools\PdfSpike -- list <pdf> <trang>
dotnet run --project tools\PdfSpike -- edit <pdf vào> <pdf ra> <trang> "<chữ có trong dòng>" "<cả dòng mới>" C:\Windows\Fonts\segoeui.ttf
```

## Điều rút ra (thử trên p.pdf, file xuất từ Chrome)

- Từng ký tự có thể là một đối tượng riêng. Phải tự gom thành dòng theo đường chân chữ, và ngắt khi khoảng hở lớn hơn cỡ chữ (sang ô khác của bảng).
- Font nhúng chỉ có ký tự đã dùng. Khi thiếu, `FPDFText_SetText` vẫn báo thành công và bỏ mất ký tự. Phải đọc lại chữ để phát hiện, rồi mới dùng font thay thế (BR05).
- PDFium nhúng nguyên font thay thế: thêm khoảng 560 KB với Segoe UI. Cần rút gọn font nếu muốn file nhẹ.
- `FPDFPage_GenerateContent` ghi lại nội dung cả trang (lớn hơn khoảng 3 lần trước khi nén). Ký tự khác lệch dưới 0,001 điểm.

## Chưa thử

- Dòng có nhiều kiểu chữ (đậm xen thường): chương trình đang từ chối.
- Font Type1, font không nhúng, font mã cũ (TCVN3/VNI), chữ xoay, chữ nằm trong form XObject.
- File thật của khách; mở bằng Adobe Reader.
