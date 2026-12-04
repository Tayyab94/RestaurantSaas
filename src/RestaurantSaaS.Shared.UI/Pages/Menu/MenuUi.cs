using System.Text.RegularExpressions;
using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Shared.UI.Pages.Menu;

/// <summary>Small helpers shared by the menu screens.</summary>
public static partial class MenuUi
{
    public const string DefaultColor = "#adb5bd";

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColorRegex();

    /// <summary>A colour is put into a style attribute, so it is checked here even though the server checks it too.</summary>
    public static string SafeColor(string? value) => value is not null && HexColorRegex().IsMatch(value) ? value : DefaultColor;

    /// <summary>Top-level categories, each followed by its sub-categories (marked with a dash).</summary>
    public static IReadOnlyList<(Guid Id, string Label)> CategoryOptions(IReadOnlyList<MenuCategoryDto>? categories)
    {
        var options = new List<(Guid Id, string Label)>();

        if (categories is null)
        {
            return options;
        }

        foreach (var top in categories.Where(c => c.ParentId is null))
        {
            options.Add((top.Id, top.Name));

            foreach (var child in categories.Where(c => c.ParentId == top.Id))
            {
                options.Add((child.Id, "- " + child.Name));
            }
        }

        // A sub-category whose parent is missing from the list must not disappear.
        foreach (var orphan in categories.Where(c => c.ParentId is not null && categories.All(p => p.Id != c.ParentId)))
        {
            options.Add((orphan.Id, orphan.Name));
        }

        return options;
    }
}
