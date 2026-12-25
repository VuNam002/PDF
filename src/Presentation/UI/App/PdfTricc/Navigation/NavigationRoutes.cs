namespace PdfTricc;

public sealed class NavigationRoutes
{
    public NavigationRoutes(IEnumerable<RouteRegistration> registrations)
    {
        foreach (var item in registrations)
        {
            Map(item.Route, item.Title, item.ViewType);
        }
    }

    private readonly Dictionary<string, (Type ViewType, string Title)> _routes = new(StringComparer.OrdinalIgnoreCase);

    public void Map(string route, string title, Type viewType) => _routes[route] = (viewType, title);

    public bool TryGet(string route, out Type viewType, out string title)
    {
        if (_routes.TryGetValue(route.TrimStart('/'), out var entry))
        {
            viewType = entry.ViewType;
            title = entry.Title;
            return true;
        }

        viewType = null!;
        title = string.Empty;
        return false;
    }
}
