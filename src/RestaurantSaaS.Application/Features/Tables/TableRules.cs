using RestaurantSaaS.Domain.Entities;

namespace RestaurantSaaS.Application.Features.Tables;

/// <summary>Small shared rules of the Tables module.</summary>
internal static class TableRules
{
    public const string DefaultShape = "Square";

    public static readonly string[] Shapes = ["Square", "Round", "Rectangle"];

    public const int MaxCapacity = 100;

    public static bool IsShape(string? shape) => shape is not null && Shapes.Contains(shape);

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Tables sort by number the way people read it: T2 before T10.</summary>
    public static int NumberCompare(string a, string b)
    {
        var byLength = a.Length.CompareTo(b.Length);
        return byLength != 0 ? byLength : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
