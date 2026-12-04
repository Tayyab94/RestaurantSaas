using System.Text.RegularExpressions;

namespace RestaurantSaaS.Application.Features.Menu;

/// <summary>Small rules shared by the menu use cases.</summary>
internal static partial class MenuRules
{
    public const decimal MaxPrice = 10_000_000m;

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColorRegex();

    /// <summary>Empty is allowed (no colour). Otherwise #RRGGBB.</summary>
    public static bool IsHexColor(string? value) => string.IsNullOrWhiteSpace(value) || HexColorRegex().IsMatch(value.Trim());

    /// <summary>Trims the text; empty becomes null.</summary>
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>A picture sent as a data URI: PNG or JPEG, about 100 KB at most (the owner confirmed storing it in the item row).</summary>
internal static class ItemImageRules
{
    public const int MaxLength = 140_000;
    private const string PngPrefix = "data:image/png;base64,";
    private const string JpegPrefix = "data:image/jpeg;base64,";

    public static bool IsValid(string? dataUri)
    {
        if (string.IsNullOrEmpty(dataUri) || dataUri.Length > MaxLength)
        {
            return false;
        }

        var isPng = dataUri.StartsWith(PngPrefix, StringComparison.Ordinal);

        if (!isPng && !dataUri.StartsWith(JpegPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var base64 = dataUri[(dataUri.IndexOf(',') + 1)..];
        var buffer = new byte[base64.Length];

        if (!Convert.TryFromBase64String(base64, buffer, out var written) || written < 4)
        {
            return false;
        }

        // The first bytes must match the declared type.
        return isPng
            ? buffer[0] == 0x89 && buffer[1] == 0x50 && buffer[2] == 0x4E && buffer[3] == 0x47
            : buffer[0] == 0xFF && buffer[1] == 0xD8;
    }
}
