namespace PdfTricc.CoreMVVM;

public interface INavigationHost
{
    void Show(string route, string title, View view);
}
