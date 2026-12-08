namespace RestaurantSaaS.Shared.UI.Pages.Tables;

/// <summary>Small helpers shared by the Tables screens.</summary>
public static class TableUi
{
    public static readonly string[] Shapes = ["Square", "Round", "Rectangle"];

    /// <summary>CSS class of a status. The status word is always shown as text too, never colour alone.</summary>
    public static string StatusClass(string status) => "status-" + status.ToLowerInvariant();

    public static string ShapeClass(string shape) => "shape-" + shape.ToLowerInvariant();

    /// <summary>How long a table has been in use, for example "12 min" or "1 h 05 min".</summary>
    public static string Elapsed(DateTime? sinceUtc)
    {
        if (sinceUtc is not { } since)
        {
            return string.Empty;
        }

        var span = DateTime.UtcNow - since;

        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        return span.TotalMinutes < 60
            ? $"{(int)span.TotalMinutes} min"
            : $"{(int)span.TotalHours} h {span.Minutes:00} min";
    }
}
