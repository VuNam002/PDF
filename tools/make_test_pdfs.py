"""Tạo các file PDF mẫu cho test UC01 vào tests/Infrastructure.Tests/TestData (cần: pip install pymupdf)."""
from pathlib import Path
import pymupdf

OUT = Path(__file__).parent.parent / "tests/Infrastructure.Tests/TestData"
FONT = "C:/Windows/Fonts/times.ttf"
VIEW_ONLY = pymupdf.PDF_PERM_PRINT | pymupdf.PDF_PERM_ACCESSIBILITY


def sample(pages=3):
    doc = pymupdf.open()
    for i in range(pages):
        page = doc.new_page(width=595, height=842)
        page.insert_text((72, 100), f"Trang {i + 1}: hợp đồng, công văn tiếng Việt", fontname="tnr", fontfile=FONT, fontsize=16)
        page.draw_rect((72, 130, 272, 230), fill=(1, 0, 0))
    return doc


def save(doc, name, **options):
    doc.subset_fonts()
    doc.save(OUT / name, garbage=4, deflate=True, **options)


OUT.mkdir(parents=True, exist_ok=True)

doc = sample()
doc[1].set_rotation(90)
doc.new_page(width=842, height=1191)
save(doc, "thuong.pdf")

AES = pymupdf.PDF_ENCRYPT_AES_256
save(sample(), "mat-khau.pdf", encryption=AES, user_pw="mo123", owner_pw="chu456")
save(sample(), "cam-sua.pdf", encryption=AES, user_pw="", owner_pw="chu456", permissions=VIEW_ONLY)

# Chỉ có cấu trúc của chữ ký số (không phải chữ ký hợp lệ), đủ để kiểm tra việc nhận ra file đã ký.
for name, signed in (("ky-so.pdf", True), ("o-ky-trong.pdf", False)):
    doc = sample()
    page = doc[0]
    field, value, form = doc.get_new_xref(), doc.get_new_xref(), doc.get_new_xref()
    doc.update_object(value, "<</Type/Sig/Filter/Adobe.PPKLite/SubFilter/adbe.pkcs7.detached/ByteRange[0 10 20 10]/Contents<30820100>>>")
    doc.update_object(field, f"<</Type/Annot/Subtype/Widget/FT/Sig/T(ChuKy1)/Rect[300 100 450 150]/F 4/P {page.xref} 0 R{f'/V {value} 0 R' if signed else ''}>>")
    doc.update_object(form, f"<</Fields[{field} 0 R]/SigFlags 3>>")
    doc.xref_set_key(page.xref, "Annots", f"[{field} 0 R]")
    doc.xref_set_key(doc.pdf_catalog(), "AcroForm", f"{form} 0 R")
    save(doc, name)

doc = sample(1)
widget = pymupdf.Widget()
widget.field_name, widget.field_type, widget.field_value = "o1", pymupdf.PDF_WIDGET_TYPE_TEXT, "abc"
widget.rect, widget.fill_color = pymupdf.Rect(300, 300, 400, 340), (0, 0, 1)
doc[0].add_widget(widget)
save(doc, "bieu-mau.pdf")

# Các kiểu chữ cho UC02. Mỗi trang một tình huống, xem PdfiumTextTests.cs.
BOLD = "C:/Windows/Fonts/timesbd.ttf"
doc = pymupdf.open()


def put(page, x, y, text, bold=False, size=13, **options):
    font = pymupdf.Font(fontfile=BOLD if bold else FONT)
    page.insert_text((x, y), text, fontname="tnb" if bold else "tnr", fontfile=BOLD if bold else FONT, fontsize=size, **options)
    return x + font.text_length(text, size)


page = doc.new_page(width=595, height=842)  # 0: công văn, dòng có đậm xen thường, hàng của bảng
put(page, 72, 80, "CÔNG TY CỔ PHẦN TƯ VẤN", bold=True)
x = put(page, 72, 110, "Kính gửi: ")
x = put(page, x, 110, "Ông Nguyễn Văn An", bold=True)
put(page, x, 110, " và các phòng ban")
put(page, 72, 140, "Căn cứ hợp đồng số 15 ngày 20 tháng 3 năm 2026 giữa hai bên.")
put(page, 72, 158, "Dòng kế ngay bên dưới phải đứng yên khi sửa dòng trên.")
page.draw_rect((72, 190, 372, 214))
put(page, 78, 206, "Đơn giá")
put(page, 180, 206, "Số lượng", color=(1, 0, 0))
put(page, 280, 206, "Thành tiền")
put(page, 72, 300, "Chữ xoay dọc", rotate=90)
page = doc.new_page(width=595, height=842)  # 1: trang xoay
put(page, 72, 100, "Trang này bị xoay ngang")
page.set_rotation(90)
TEXT = b"""q 0.5 0 0 0.5 72 700 cm BT /helv 24 Tf 0.3 Tc 2 Tw [(The f) 20 (irst) -350 (justif) 15 (ied line)] TJ ET Q
BT /helv 12 Tf 1 0 0 1 72 680 Tm 90 Tz (Second narrow line) Tj 100 Tz 0 -20 Td (Third line) Tj 5 Ts (up) Tj ET
q 72 300 100 50 re W n BT /helv 40 Tf 60 310 Td (CLIPPED) Tj ET Q
BT /helv 12 Tf 2 Tr 0.4 w 72 640 Td (Fake bold) Tj ET
"""
page = doc.new_page(width=595, height=842)  # 2: căn đều bằng TJ, Tc, Tw như Word; chữ co ngang, chữ nâng lên, cắt hình, chữ giả đậm
page.insert_text((400, 800), "x", fontname="helv")
doc.update_stream(page.get_contents()[-1], TEXT)
page = doc.new_page(width=595, height=842)  # 3: scan có lớp chữ ẩn do OCR
pix = pymupdf.Pixmap(pymupdf.csGRAY, pymupdf.IRect(0, 0, 60, 80))
pix.set_rect(pix.irect, (200,))
page.insert_image(page.rect, pixmap=pix)
put(page, 72, 100, "Chữ ẩn", render_mode=3)
doc.new_page(width=595, height=842)  # 4: trang trống
inner = pymupdf.open()
put(inner.new_page(width=595, height=842), 72, 100, "Chữ trong khối lồng")
doc.new_page(width=595, height=842).show_pdf_page(pymupdf.Rect(0, 0, 595, 842), inner, 0)  # 5
page = doc.new_page(width=595, height=842)  # 6: như trang 2, thêm tô chuyển màu và ảnh nhúng thẳng mà PDFium không ghi lại được
page.insert_text((400, 800), "x", fontname="helv")
shading = doc.get_new_xref()
doc.update_object(shading, "<</ShadingType 2/ColorSpace/DeviceRGB/Coords[72 0 300 0]/Function<</FunctionType 2/Domain[0 1]/C0[1 1 0]/C1[0 0 1]/N 1>>/Extend[true true]>>")
resources = int(doc.xref_get_key(page.xref, "Resources")[1].split()[0])
doc.xref_set_key(resources, "Shading", f"<</Sh1 {shading} 0 R>>")
raw = TEXT + b"""q 72 400 228 40 re W n /Sh1 sh Q
q 60 0 0 60 400 400 cm BI /W 2 /H 2 /CS /G /BPC 8 ID \x00\x80\xc0\x40 EI Q"""
doc.update_stream(page.get_contents()[-1], raw)
doc.subset_fonts()
save(doc, "chu.pdf")

# Hình cho UC03, UC04, F14. Xem PdfiumItemTests.cs.
doc = pymupdf.open()


def picture(width, height, color):
    pix = pymupdf.Pixmap(pymupdf.csRGB, pymupdf.IRect(0, 0, width, height), color is None)
    if color is None:  # nửa trên trong suốt, nửa dưới xanh lá
        pix.set_rect(pix.irect, (0, 0, 0, 0))
        pix.set_rect(pymupdf.IRect(0, height // 2, width, height), (0, 160, 0, 255))
    else:
        pix.set_rect(pix.irect, color)
        pix.set_rect(pymupdf.IRect(0, 0, width // 4, height // 4), (255, 0, 0))
    return pix


page = doc.new_page(width=595, height=842)  # 0: chữ nằm trên hình, hình trong suốt, hình bị cắt khung
page.insert_image((100, 100, 300, 200), pixmap=picture(200, 100, (190, 210, 255)))
put(page, 120, 150, "Chữ đè lên hình")
page.insert_image((400, 400, 480, 440), pixmap=picture(80, 40, None))
page.insert_image((400, 500, 500, 600), pixmap=picture(100, 100, (255, 220, 120)))
stream = page.get_contents()[-1]
doc.update_stream(stream, b"q 420 260 50 60 re W n\n" + doc.xref_stream(stream) + b"\nQ")
put(page, 72, 700, "Dòng cuối trang để kiểm tra")
page = doc.new_page(width=300, height=300)  # 1: trang nhỏ
put(page, 20, 280, "Trang nhỏ")
page = doc.new_page(width=595, height=842)  # 2: trang xoay
put(page, 72, 100, "Trang xoay")
page.set_rotation(90)
page = doc.new_page(width=595, height=842)  # 3: chữ ký xanh, dấu đỏ trên giấy ngả màu
page.draw_rect(page.rect, color=None, fill=(0.95, 0.94, 0.9))
page.draw_circle((200, 200), 40, color=(0.85, 0.05, 0.1), width=4)
page.draw_bezier((180, 200), (230, 150), (240, 260), (290, 190), color=(0.05, 0.1, 0.6), width=2)
page = doc.new_page(width=595, height=842)  # 4: trang nhiều chữ để dán dấu lên
for i in range(30):
    put(page, 72, 80 + i * 20, "Nội dung hợp đồng phải đọc được dưới dấu và chữ ký.")
page = doc.new_page(width=595, height=842)  # 5: scan giấy ngả màu
pix = pymupdf.Pixmap(pymupdf.csRGB, pymupdf.IRect(0, 0, 595, 842), False)
pix.set_rect(pix.irect, (240, 232, 210))
pix.set_rect(pymupdf.IRect(100, 100, 300, 112), (20, 20, 20))
page.insert_image(page.rect, pixmap=pix)
doc.subset_fonts()
save(doc, "hinh.pdf")

(OUT / "hong.pdf").write_bytes(b"%PDF-1.7\n" + bytes(range(256)) * 8)
(OUT / "rong.pdf").write_bytes(b"")
