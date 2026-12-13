namespace RestaurantSaaS.Shared.UI.Pages.Orders;

/// <summary>Small helpers and screen models shared by the order screens (M09).</summary>
public static class OrderUi
{
    public static string Money(decimal value) => value.ToString("N2");

    /// <summary>Qty without useless zeros: 2 not 2.000, 0.5 stays 0.5.</summary>
    public static string Qty(decimal value) => value.ToString("0.###");

    /// <summary>Order status as a CSS class, for the small coloured dot (the word is always shown too).</summary>
    public static string StatusClass(string status) => status switch
    {
        "Draft" => "status-reserved",
        "Held" => "status-billing",
        "Ready" or "Served" => "status-free",
        "Cancelled" => "status-cancelled",
        _ => "status-occupied",
    };

    public static string Elapsed(DateTime sinceUtc)
    {
        var span = DateTime.UtcNow - sinceUtc;

        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        return span.TotalMinutes < 60
            ? $"{(int)span.TotalMinutes} min"
            : $"{(int)span.TotalHours} h {span.Minutes:00} min";
    }
}

/// <summary>An add-on chosen for a cart line.</summary>
internal sealed record CartModifier(Guid Id, string Name, decimal Price, int Quantity);

/// <summary>A line of the order that is not sent to the kitchen yet. It lives on the screen until the order is saved.</summary>
internal sealed class CartLine
{
    public Guid Key { get; } = Guid.NewGuid();

    /// <summary>The id of the saved line, or null for a line that was never saved.</summary>
    public Guid? Id { get; set; }

    public Guid MenuItemId { get; set; }

    public Guid? VariantId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? VariantName { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal Quantity { get; set; } = 1;

    public string? Notes { get; set; }

    public List<CartModifier> Modifiers { get; set; } = [];

    public decimal Total => (UnitPrice + Modifiers.Sum(m => m.Price * m.Quantity)) * Quantity;
}
