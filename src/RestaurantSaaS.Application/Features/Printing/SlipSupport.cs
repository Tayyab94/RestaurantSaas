using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;

namespace RestaurantSaaS.Application.Features.Printing;

internal sealed class SlipBuilder(bool rightToLeft)
{
    private const int Small = 20;
    private const int Normal = 24;
    private const int Large = 32;

    private readonly List<SlipLineDto> _lines = [];

    public static string Number(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public void Name(string text) => Add("text", text, null, 40, true, true, 0, null);

    public void Banner(string text, int size = 30) => Add("banner", text, null, size, true, true, 0, null);

    public void Heading(string text) => Add("text", text, null, 26, true, true, 0, null);

    public void Center(string text) => Add("text", text, null, Normal, false, true, 0, null);

    public void Note(string text) => Add("text", text, null, Small, false, true, 0, null);

    public void Text(string text) => Add("text", text, null, Normal, false, false, 0, null);

    public void Indented(string text, bool bold = false) => Add("text", text, null, Normal - 2, bold, false, 58, null);

    /// <summary>Label on one side, value on the other.</summary>
    public void Meta(string label, string value) => Add("text", label, value, Normal, false, false, 0, null);

    public void Row(string label, string value, bool bold = false) => Add("text", label, value, Normal, bold, false, 0, null);

    /// <summary>A bill line: quantity, name, amount.</summary>
    public void Item(string quantity, string name, string amount) => Add("text", name, amount, Normal, true, false, 0, quantity);

    /// <summary>A kitchen line: large quantity and name.</summary>
    public void KitchenItem(string quantity, string name) => Add("text", name, null, Large, true, false, 0, quantity);

    public void Columns(string lead, string name, string amount) => Add("text", name, amount, Small, true, false, 0, lead);

    public void Total(string label, string value) => Add("box", label, value, Large, true, false, 0, null);

    public void Rule(string style = "dash") => Add("rule", style, null, Normal, false, false, 0, null);

    public void Space(int dots = 10) => Add("space", string.Empty, null, dots, false, false, 0, null);

    public void Image(string dataUri) => Add("image", dataUri, null, Normal, false, true, 0, null);

    public SlipDto Build() => new(rightToLeft, _lines);

    private void Add(string kind, string text, string? right, int size, bool bold, bool center, int indent, string? lead) =>
        _lines.Add(new SlipLineDto(kind, text, right, size, bold, center, indent, lead));
}

/// <summary>The fixed words of a slip in one language.</summary>
internal sealed record SlipText(
    string Kot, string Duplicate, string Cancelled, string Order, string Table, string Takeaway, string Token,
    string Waiter, string Cashier, string Customer, string Bill, string TaxNo, string Subtotal, string Discount,
    string Service, string Tax, string Delivery, string Rounding, string Total,
    string Qty, string Item, string Amount, string Date, string Time, string Type, string Items, string Thanks,
    string NotInvoice, string KitchenOrder, string Ticket, string Phone,
    string Invoice, string InvoiceNo, string Received, string Change, string Due, string Paid)
{
    public static SlipText English { get; } = new(
        "KOT", "DUPLICATE", "CANCELLED", "Order No", "TABLE", "TAKEAWAY", "TOKEN", "Waiter", "Cashier", "Customer",
        "CUSTOMER BILL", "Tax No", "Subtotal", "Discount", "Service charge", "Tax", "Delivery", "Rounding", "GRAND TOTAL",
        "QTY", "ITEM", "AMOUNT", "Date", "Time", "Order type", "Items", "Thank you! Please visit us again.",
        "This is a bill, not a tax invoice", "KITCHEN ORDER", "Ticket", "Tel",
        "INVOICE", "Invoice No", "Received", "Change", "Balance due", "Paid");

    public static SlipText Urdu { get; } = new(
        "کچن آرڈر", "ڈپلیکیٹ", "منسوخ", "آرڈر نمبر", "میز", "ٹیک اوے", "ٹوکن", "ویٹر", "کیشیئر", "گاہک",
        "کسٹمر بل", "ٹیکس نمبر", "کل", "رعایت", "سروس چارج", "ٹیکس", "ڈیلیوری", "راؤنڈنگ", "کل رقم",
        "تعداد", "آئٹم", "رقم", "تاریخ", "وقت", "آرڈر کی قسم", "آئٹمز", "شکریہ! دوبارہ تشریف لائیں۔",
        "یہ بل ہے، ٹیکس انوائس نہیں", "کچن آرڈر", "ٹکٹ", "فون",
        "انوائس", "انوائس نمبر", "وصول", "واپس رقم", "بقایا رقم", "ادا شدہ");
}

internal sealed record PrintContext(
    bool Urdu, string? Header, string? Footer, bool ShowLogo, bool ShowTrialMark, TimeZoneInfo Zone)
{
    public SlipText Text => Urdu ? SlipText.Urdu : SlipText.English;

    public DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
}

/// <summary>
/// Picks the receipt template: the business language when there is one for it, else the only other template.
/// Without any template the business language and a logo are used.
/// </summary>
internal sealed class PrintContextReader(IApplicationDbContext db)
{
    public async Task<PrintContext> ReadAsync(Guid tenantId, DocumentType type, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => new { t.DefaultLanguage, t.TimeZone })
            .FirstAsync(ct);

        var templates = await db.Set<ReceiptTemplate>().AsNoTracking().Where(t => t.DocumentType == type).ToListAsync(ct);
        var template = templates.FirstOrDefault(t => t.Language == tenant.DefaultLanguage) ?? templates.FirstOrDefault();
        var language = template?.Language ?? tenant.DefaultLanguage;

        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(tenant.TimeZone, out var found) ? found : TimeZoneInfo.Utc;

        return new PrintContext(
            language == "ur", template?.HeaderText, template?.FooterText,
            template?.ShowLogo ?? true, template?.ShowTrialMark ?? false, zone);
    }
}
