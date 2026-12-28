"""Vẽ biểu tượng loại file và logo của phần mềm. Cần pillow, fonttools và Microsoft Edge (để đổi SVG ra ảnh).

    python tools/make_icons.py

Sửa hình thì sửa ở đây rồi chạy lại, đừng sửa tay các file .svg, .png, .ico, .bmp.
Hình chỉ dùng path, rect, circle và gradient vì bộ đổi ảnh của MAUI không vẽ chắc chắn được các thứ khác.
"""
import io
import subprocess
import tempfile
from pathlib import Path

from fontTools.pens.boundsPen import BoundsPen
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
from fontTools.ttLib import TTFont
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
RES = ROOT / "src/Presentation/UI/App/PdfTricc/Resources"
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
FONT = TTFont(RES / "Fonts/OpenSans-Semibold.ttf")


class Drawing:
    """Khung vẽ 96 x 96."""

    def __init__(self):
        self.defs, self.body = [], []

    def grad(self, top, bottom, box):
        x0, y0, x1, y1 = box
        name = f"g{len(self.defs)}"
        self.defs.append(
            f'<linearGradient id="{name}" x1="{x0}" y1="{y0}" x2="{x1}" y2="{y1}" gradientUnits="userSpaceOnUse">'
            f'<stop offset="0" stop-color="{top}" /><stop offset="1" stop-color="{bottom}" /></linearGradient>')
        return f"url(#{name})"

    def rect(self, x, y, w, h, r, top, bottom=None):
        fill = self.grad(top, bottom, (x, y, x + w, y + h)) if bottom else top
        self.body.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{r}" ry="{r}" fill="{fill}" />')

    def path(self, d, top, bottom=None, box=(20, 4, 92, 92)):
        self.body.append(f'<path fill="{self.grad(top, bottom, box) if bottom else top}" d="{d}" />')

    def text(self, text, cx, cy, height, gap=0.0, weight=0.0):
        """Chữ đổi thành nét, chữ hoa cao `height`, tâm ở (cx, cy)."""
        glyphs, cmap = FONT.getGlyphSet(), FONT.getBestCmap()
        scale = height / FONT["OS/2"].sCapHeight
        x, parts, left, right = 0.0, [], None, 0.0
        for ch in text:
            bounds = BoundsPen(glyphs)
            glyphs[cmap[ord(ch)]].draw(bounds)
            left = bounds.bounds[0] if left is None else left
            right = x + bounds.bounds[2]
            parts.append((cmap[ord(ch)], x))
            x += glyphs[cmap[ord(ch)]].width + gap / scale
        start, base = cx - (left + right) / 2 * scale, cy + height / 2
        pen = SVGPathPen(glyphs, ntos=lambda v: f"{v:.2f}".rstrip("0").rstrip("."))
        for name, dx in parts:
            glyphs[name].draw(TransformPen(pen, (scale, 0, 0, -scale, start + dx * scale, base)))
        stroke = f' stroke="#FFFFFF" stroke-width="{weight}" stroke-linejoin="round"' if weight else ""
        self.body.append(f'<path fill="#FFFFFF"{stroke} d="{pen.getCommands()}" />')

    def badge(self, text, top, bottom, shade, width=46, height=20, gap=0.0, weight=1.0):
        """Thẻ chữ ở góc dưới trái, có viền tối mờ quanh thẻ thay cho bóng đổ."""
        y, h = 42, 46
        for grow, alpha in ((2.5, 0.06), (1.2, 0.12)):
            self.body.append(
                f'<rect x="{4 - grow}" y="{y - grow + 1}" width="{width + grow * 2}" height="{h + grow * 2}" '
                f'rx="{11 + grow}" ry="{11 + grow}" fill="{shade}" fill-opacity="{alpha}" />')
        self.rect(4, y, width, h, 11, top, bottom)
        self.text(text, 4 + width / 2, y + h / 2, height, gap, weight)

    def svg(self):
        return ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96" width="96" height="96">\n  <defs>\n    '
                + "\n    ".join(self.defs) + "\n  </defs>\n  " + "\n  ".join(self.body) + "\n</svg>\n")


PAGE = "M32,4 H66 L92,30 V80 A12,12 0 0 1 80,92 H32 A12,12 0 0 1 20,80 V16 A12,12 0 0 1 32,4 Z"
FOLD = "M66,4 L92,30 H75 A9,9 0 0 1 66,21 Z"


def word():
    d = Drawing()
    d.rect(20, 4, 72, 88, 13, "#2A7DE8", "#103F9E")
    d.rect(20, 4, 72, 60, 13, "#46A6F8", "#1D6FE0")
    d.rect(20, 4, 72, 32, 13, "#9BE0FF", "#4DB0FA")
    d.badge("W", "#2B7DE9", "#1340A0", "#0A2A6B")
    return d


def excel():
    d = Drawing()
    d.path("M33,4 H56 V48 H20 V17 A13,13 0 0 1 33,4 Z", "#5FD58A", "#2FB56C", (20, 4, 56, 48))
    d.path("M56,4 H79 A13,13 0 0 1 92,17 V48 H56 Z", "#C3F58C", "#74DB7E", (56, 4, 92, 48))
    d.path("M20,48 H56 V92 H33 A13,13 0 0 1 20,79 Z", "#168A4C", "#0B5A33", (20, 48, 56, 92))
    d.path("M56,48 H92 V79 A13,13 0 0 1 79,92 H56 Z", "#36BC6D", "#128245", (56, 48, 92, 92))
    d.badge("X", "#1C9A56", "#0A5C33", "#053A20")
    return d


def powerpoint():
    d = Drawing()
    d.path("M50,6 A42,42 0 1 0 92,48 H50 Z", "#FF9A5C", "#C8371B", (22, 10, 80, 90))
    d.path("M50,48 H92 A42,42 0 0 1 50,90 Z", "#F0603A", "#B52A17", (50, 48, 86, 90))
    d.path("M54,4 A40,40 0 0 1 94,44 H60 A6,6 0 0 1 54,38 Z", "#FFD79A", "#FF9A62", (54, 4, 92, 44))
    d.badge("P", "#E8562F", "#A82613", "#641206")
    return d


def pdf():
    d = Drawing()
    d.path(PAGE, "#FF8A7A", "#C4122F")
    d.path(FOLD, "#FFE1DC", "#FFB0A6", (66, 4, 88, 32))
    d.badge("PDF", "#EE3B3B", "#A30D26", "#5E0414", width=64, height=17, gap=0.4, weight=1.2)
    return d


def merge():
    """Hai trang chồng lên nhau."""
    d = Drawing()
    d.rect(38, 4, 54, 66, 12, "#FFC9C0", "#FF8F80")
    d.rect(20, 20, 58, 72, 12, "#FF7F6E", "#C4122F")
    d.badge("+", "#EE3B3B", "#A30D26", "#5E0414", weight=3)
    return d


def split():
    """Một trang tách làm hai nửa."""
    d = Drawing()
    d.path("M32,4 H66 L92,30 V42 H20 V16 A12,12 0 0 1 32,4 Z", "#FF9A8B", "#F0564F", (20, 4, 92, 42))
    d.path(FOLD, "#FFE1DC", "#FFB0A6", (66, 4, 88, 32))
    d.path("M20,54 H92 V80 A12,12 0 0 1 80,92 H32 A12,12 0 0 1 20,80 Z", "#E8384A", "#B00F2B", (20, 54, 92, 92))
    for x in (4, 24, 44, 64, 84):
        d.rect(x, 46, 10, 4, 2, "#8A97A8")
    return d


def image():
    d = Drawing()
    d.rect(6, 10, 84, 76, 14, "#B58CFF", "#5B3FD6")
    d.body.append('<circle cx="66" cy="33" r="9" fill="#FFE08A" />')
    d.path("M46,86 L67,54 Q71,48 76,53 L90,68 V72 A14,14 0 0 1 76,86 Z", "#8FE3FF", "#3C9DF2", (46, 48, 90, 86))
    d.path("M6,68 L29,41 Q34,35 39,41 L75,86 H20 A14,14 0 0 1 6,72 Z", "#E9F6FF", "#8CCBFF", (6, 36, 70, 86))
    return d


def text():
    d = Drawing()
    d.path(PAGE, "#A9BBD0", "#4A5F7A")
    d.path(FOLD, "#F2F6FA", "#C9D5E2", (66, 4, 88, 32))
    for y, w in ((40, 26), (53, 26), (66, 26), (79, 20)):
        d.rect(56, y - 2.5, w, 5, 2.5, "#FFFFFF")
    d.badge("T", "#5F7793", "#33475F", "#1B2838")
    return d


def scan():
    """Trang scan có lớp chữ đọc được (OCR)."""
    d = Drawing()
    d.path(PAGE, "#53D7C3", "#0E8C7A")
    d.path(FOLD, "#E0FBF5", "#ADEDE2", (66, 4, 88, 32))
    for y, w in ((24, 42), (33, 42), (42, 30)):
        d.rect(30, y - 2.5, w, 5, 2.5, "#FFFFFF")
    d.badge("OCR", "#14B5A2", "#0A7A6C", "#04463E", width=64, height=17, gap=0.4, weight=1.2)
    return d


def render(svgs):
    """Mỗi SVG thành một ảnh 1024 x 1024 nền trong."""
    cell = 1024
    with tempfile.TemporaryDirectory() as folder:
        page, shot = Path(folder, "a.html"), Path(folder, "a.png")
        # Mỗi hình nằm trong một <img> riêng nên tên gradient không đụng nhau.
        images = ""
        for i, svg in enumerate(svgs):
            Path(folder, f"{i}.svg").write_text(svg, encoding="utf-8")
            images += f'<img src="{i}.svg" width="{cell}" height="{cell}" style="display:block">'
        page.write_text(f'<body style="margin:0;background:transparent">{images}', encoding="utf-8")
        subprocess.run([EDGE, "--headless", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=1",
                        f"--user-data-dir={folder}/profile", "--default-background-color=00000000",
                        f"--window-size={cell},{cell * len(svgs)}", f"--screenshot={shot}", page.as_uri()],
                       check=True, capture_output=True, timeout=50)
        sheet = Image.open(io.BytesIO(shot.read_bytes())).convert("RGBA")
    return [sheet.crop((0, i * cell, cell, (i + 1) * cell)) for i in range(len(svgs))]


def put(canvas, logo, x, y, size):
    small = logo.resize((size, size), Image.LANCZOS)
    canvas.paste(small, (x, y), small)


def main():
    icons = {"file_word": word(), "file_excel": excel(), "file_powerpoint": powerpoint(),
             "file_pdf": pdf(), "file_image": image(), "file_text": text(),
             "file_merge": merge(), "file_split": split(),
             "file_scan": scan()}
    svgs = {name: d.svg() for name, d in icons.items()}
    for name, svg in svgs.items():
        (RES / f"Images/{name}.svg").write_text(svg, encoding="utf-8", newline="\n")
    for target in ("Images/pdf_logo.svg", "AppIcon/appicon.svg"):
        (RES / target).write_text(svgs["file_pdf"], encoding="utf-8", newline="\n")

    logo = render([svgs["file_pdf"]])[0]
    logo.save(RES / "AppIcon/appicon.png", optimize=True)
    logo.save(RES / "AppIcon/appicon.ico", sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])
    splash = Image.new("RGBA", (1024, 1024), (0, 0, 0, 0))
    put(splash, logo, 212, 212, 600)
    splash.save(RES / "Splash/splash.png", optimize=True)

    banner = Image.new("RGB", (493, 58), "white")
    put(banner, logo, 440, 8, 42)
    banner.save(ROOT / "installer/banner.bmp")
    dialog = Image.new("RGB", (493, 312), "white")
    dialog.paste((234, 241, 253), (0, 0, 162, 312))
    dialog.paste((37, 99, 235), (162, 0, 164, 312))
    put(dialog, logo, 29, 95, 104)
    dialog.save(ROOT / "installer/dialog.bmp")


if __name__ == "__main__":
    main()
