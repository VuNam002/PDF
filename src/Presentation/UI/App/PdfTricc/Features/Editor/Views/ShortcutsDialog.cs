namespace PdfTricc.Features.Editor.Views;

/// <summary>Bảng tra phím tắt (F1). Phím khai báo ở App.xaml.cs; thêm phím thì thêm một dòng ở đây và trong README.</summary>
internal static class ShortcutsDialog
{
    private static readonly (string Title, (string Keys, string Does)[] Rows)[] Groups =
    [
        ("File",
        [
            ("Ctrl+O", "Mở file"),
            ("Ctrl+S", "Lưu"),
            ("Ctrl+Shift+S  hoặc  F12", "Lưu thành file mới"),
            ("Ctrl+P", "In"),
            ("Ctrl+W", "Đóng tab đang xem"),
            ("Ctrl+Tab, Ctrl+Shift+Tab", "Sang tab kế tiếp, tab trước"),
            ("Ctrl+Shift+G", "Thông tin file, đếm từ"),
        ]),
        ("Sửa",
        [
            ("Ctrl+Z", "Hoàn tác, bấm nhiều lần để lùi nhiều bước"),
            ("Ctrl+Y  hoặc  Ctrl+Shift+Z", "Làm lại"),
            ("Ctrl+X, Ctrl+C, Ctrl+V", "Cắt, sao chép, dán"),
            ("Ctrl+D", "Nhân đôi mục đang chọn; không chọn gì thì nhân đôi trang"),
            ("Ctrl+A", "Chọn tất cả trên trang"),
            ("Tab, Shift+Tab", "Chọn mục kế tiếp, mục trước"),
            ("F2", "Sửa dòng chữ đang chọn"),
            ("Delete", "Xoá mục đang chọn; không chọn gì thì xoá trang"),
            ("Phím mũi tên", "Nhích mục đang chọn; giữ thêm Shift để đi xa hơn"),
            ("Esc", "Thôi công cụ, bỏ chọn, đóng thanh tìm"),
        ]),
        ("Chữ",
        [
            ("Ctrl+B, Ctrl+I, Ctrl+U", "Đậm, nghiêng, gạch chân"),
            ("Ctrl+]  và  Ctrl+[", "Tăng, giảm cỡ chữ"),
            ("Ctrl+Shift+A", "Đổi chữ thường, Hoa Đầu Từ, CHỮ HOA"),
            ("Ctrl+Shift+H", "Tô sáng màu vàng"),
            ("Ctrl+Shift+C, Ctrl+Shift+V", "Sao chép, áp dụng định dạng"),
            ("Ctrl+L, Ctrl+E, Ctrl+R", "Căn trái, giữa, phải"),
            ("Ctrl+J", "Căn đều hai bên"),
            ("Ctrl+K", "Gắn liên kết"),
            ("Ctrl+T", "Thêm chữ mới"),
        ]),
        ("Tìm và di chuyển",
        [
            ("Ctrl+F, Ctrl+H", "Tìm, thay thế"),
            ("F3, Shift+F3", "Chỗ tìm thấy kế tiếp, chỗ trước"),
            ("Page Down, Page Up", "Trang sau, trang trước"),
            ("Ctrl+Home, Ctrl+End", "Trang đầu, trang cuối"),
            ("Ctrl+G", "Tới trang"),
            ("Ctrl+Enter", "Thêm trang trắng"),
        ]),
        ("Xem",
        [
            ("Ctrl +, Ctrl −, Ctrl+lăn chuột", "Phóng to, thu nhỏ"),
            ("Bấm con lăn chuột", "Cuộn theo hướng đưa chuột, bấm lần nữa để dừng"),
            ("Ctrl+0", "Về 100%"),
            ("Ctrl+1, Ctrl+2", "Vừa cả trang, vừa bề ngang"),
            ("F5, F11", "Trình chiếu, toàn màn hình"),
            ("F1", "Bảng phím tắt này"),
        ]),
    ];

    public static Task ShowAsync()
    {
        var grid = new Grid { ColumnDefinitions = [new(new GridLength(170)), new(GridLength.Star)], RowSpacing = 6, ColumnSpacing = 12, Padding = new Thickness(0, 0, 14, 0) };
        foreach (var (title, rows) in Groups)
        {
            var top = Row();
            var heading = new Label { Text = title, FontSize = 14, FontAttributes = FontAttributes.Bold, Margin = new Thickness(0, top == 0 ? 0 : 10, 0, 0) };
            grid.Add(heading, 0, top);
            foreach (var (keys, does) in rows)
            {
                var row = Row();
                grid.Add(new Label { Text = keys, FontSize = 13 }, 0, row);
                grid.Add(new Label { Text = does, FontSize = 13, Opacity = 0.75 }, 1, row);
            }
        }

        return FormDialog.ShowAsync("Phím tắt", null, "Đóng", null, (string.Empty, new ScrollView { Content = grid, HeightRequest = 420 }));

        int Row()
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            return grid.RowDefinitions.Count - 1;
        }
    }
}
