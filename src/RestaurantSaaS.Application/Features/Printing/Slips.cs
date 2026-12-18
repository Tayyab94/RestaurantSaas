using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Printing;

// FR-M10-02 to 04: what is written on the KOT, the bill and the test page (UI/UX section 9).

[RequirePermission(Permissions.SettingsManage)]
public sealed record GetTestSlipQuery(Guid PrinterId) : IRequest<PrintDocumentDto>;

[RequirePermission(Permissions.OrderView)]
public sealed record GetOrderTicketsQuery(Guid OrderId) : IRequest<IReadOnlyList<OrderTicketDto>>;

[RequirePermission(Permissions.OrderView)]
public sealed record GetKotSlipQuery(Guid TicketId) : IRequest<PrintDocumentDto>;

[RequirePermission(Permissions.OrderView)]
public sealed record GetCancelSlipsQuery(Guid OrderId, Guid? OrderItemId) : IRequest<IReadOnlyList<PrintDocumentDto>>;

[RequirePermission(Permissions.OrderView)]
public sealed record GetBillSlipQuery(Guid OrderId) : IRequest<PrintDocumentDto>;

internal sealed class GetTestSlipHandler(IApplicationDbContext db) : IRequestHandler<GetTestSlipQuery, PrintDocumentDto>
{
    public async Task<PrintDocumentDto> HandleAsync(GetTestSlipQuery request, CancellationToken ct)
    {
        var printer = await db.Set<Printer>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == request.PrinterId, ct)
            ?? throw new RequestRejectedException("printer_not_found", "The printer does not exist.");

        var slip = new SlipBuilder(false);
        slip.Banner("PRINTER TEST");
        slip.Space();
        slip.Center($"{printer.Name} · {printer.PaperWidthMm} mm");
        slip.Rule("double");
        slip.Item("2", "Zinger Burger", "1,200.00");
        slip.Indented("+ Extra cheese");
        slip.Rule();
        slip.Total("TOTAL", "1,200.00");
        slip.Space();
        slip.Center("یہ اردو کا ٹیسٹ ہے");
        slip.Note("ABCDEFGHIJKLMNOPQRSTUVWXYZ 0123456789");
        slip.Space(6);

        return new PrintDocumentDto("Report", printer.Id, printer.BranchId, false, false, slip.Build());
    }
}

internal sealed class GetOrderTicketsHandler(IApplicationDbContext db) : IRequestHandler<GetOrderTicketsQuery, IReadOnlyList<OrderTicketDto>>
{
    public async Task<IReadOnlyList<OrderTicketDto>> HandleAsync(GetOrderTicketsQuery request, CancellationToken ct)
    {
        var tickets = await db.Set<KitchenTicket>().AsNoTracking()
            .Where(t => t.OrderId == request.OrderId)
            .OrderBy(t => t.SentAt)
            .ToListAsync(ct);

        var ids = tickets.Select(t => t.Id).ToList();

        var counts = await db.Set<KitchenTicketItem>().AsNoTracking()
            .Where(i => ids.Contains(i.KitchenTicketId))
            .GroupBy(i => i.KitchenTicketId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        return tickets
            .Select(t => new OrderTicketDto(
                t.Id, t.TicketNumber, DateTime.SpecifyKind(t.SentAt, DateTimeKind.Utc), counts.GetValueOrDefault(t.Id),
                t.PrintedAt.HasValue, t.Status == KitchenTicketStatus.Cancelled))
            .ToList();
    }
}

internal sealed class GetKotSlipHandler(IApplicationDbContext db, KotWriter writer) : IRequestHandler<GetKotSlipQuery, PrintDocumentDto>
{
    public async Task<PrintDocumentDto> HandleAsync(GetKotSlipQuery request, CancellationToken ct)
    {
        var ticket = await db.Set<KitchenTicket>().AsNoTracking().FirstOrDefaultAsync(t => t.Id == request.TicketId, ct)
            ?? throw new RequestRejectedException("ticket_not_found", "The kitchen ticket does not exist.");

        var items = await db.Set<KitchenTicketItem>().AsNoTracking()
            .Where(i => i.KitchenTicketId == ticket.Id)
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .ToListAsync(ct);

        var isReprint = await db.Set<PrintLog>().AnyAsync(
            l => l.DocumentId == ticket.Id && l.Status != "Failed" && l.ReprintReason != LogPrintHandler.CancelSlip, ct);

        return await writer.WriteAsync(ticket, items, isReprint, cancelSlip: false, ct);
    }
}

internal sealed class GetCancelSlipsHandler(IApplicationDbContext db, KotWriter writer)
    : IRequestHandler<GetCancelSlipsQuery, IReadOnlyList<PrintDocumentDto>>
{
    public async Task<IReadOnlyList<PrintDocumentDto>> HandleAsync(GetCancelSlipsQuery request, CancellationToken ct)
    {
        var tickets = await db.Set<KitchenTicket>().AsNoTracking()
            .Where(t => t.OrderId == request.OrderId)
            .OrderBy(t => t.SentAt)
            .ToListAsync(ct);

        var ids = tickets.Select(t => t.Id).ToList();

        var items = await db.Set<KitchenTicketItem>().AsNoTracking()
            .Where(i => ids.Contains(i.KitchenTicketId) && i.IsCancelled)
            .ToListAsync(ct);

        if (request.OrderItemId is { } lineId)
        {
            items = items.Where(i => i.OrderItemId == lineId).ToList();
        }
        else
        {
            // Lines voided earlier already had their own cancel slip.
            var voided = await db.Set<OrderItem>().AsNoTracking()
                .Where(i => i.OrderId == request.OrderId && i.IsVoided)
                .Select(i => i.Id)
                .ToListAsync(ct);

            items = items.Where(i => !voided.Contains(i.OrderItemId)).ToList();
        }

        var slips = new List<PrintDocumentDto>();

        foreach (var ticket in tickets)
        {
            var own = items.Where(i => i.KitchenTicketId == ticket.Id).ToList();

            if (own.Count > 0)
            {
                slips.Add(await writer.WriteAsync(ticket, own, isReprint: false, cancelSlip: true, ct));
            }
        }

        return slips;
    }
}

/// <summary>Writes a KOT: no prices, quantity first, large items, add-ons and notes indented.</summary>
internal sealed class KotWriter(IApplicationDbContext db, PrintContextReader context)
{
    public async Task<PrintDocumentDto> WriteAsync(
        KitchenTicket ticket, IReadOnlyList<KitchenTicketItem> items, bool isReprint, bool cancelSlip, CancellationToken ct)
    {
        var order = await db.Set<Order>().AsNoTracking().FirstOrDefaultAsync(o => o.Id == ticket.OrderId, ct)
            ?? throw new RequestRejectedException("order_not_found", "The order does not exist.");

        var info = await context.ReadAsync(ticket.TenantId, DocumentType.Kot, ct);
        var t = info.Text;

        var waiter = await db.Users.AsNoTracking()
            .Where(u => u.Id == ticket.WaiterId)
            .Select(u => u.UserName)
            .FirstOrDefaultAsync(ct);

        // In Urdu the kitchen name of the menu is used when there is one.
        var urduNames = new Dictionary<Guid, string>();

        if (info.Urdu)
        {
            var lineIds = items.Select(i => i.OrderItemId).ToList();

            var rows = await (
                    from line in db.Set<OrderItem>().AsNoTracking()
                    join menu in db.Set<MenuItem>().AsNoTracking() on line.MenuItemId equals (Guid?)menu.Id
                    where lineIds.Contains(line.Id)
                    select new { line.Id, Name = menu.KitchenNameUrdu ?? menu.NameUrdu })
                .ToListAsync(ct);

            urduNames = rows.Where(r => !string.IsNullOrWhiteSpace(r.Name)).ToDictionary(r => r.Id, r => r.Name!);
        }

        var slip = new SlipBuilder(info.Urdu);

        if (cancelSlip)
        {
            slip.Banner(t.Cancelled, 40);
            slip.Space(6);
        }
        else if (isReprint)
        {
            slip.Banner(t.Duplicate, 30);
            slip.Space(6);
        }

        slip.Heading(t.KitchenOrder);

        if (!string.IsNullOrWhiteSpace(info.Header))
        {
            slip.Note(info.Header);
        }

        slip.Space(4);
        slip.Banner(order.OrderType == OrderOrderType.Takeaway
            ? $"{t.Takeaway}  ·  {t.Token} {order.TokenNumber}"
            : $"{t.Table} {ticket.TableName}", 44);
        slip.Space(4);
        slip.Meta($"{t.Ticket} / {t.Order}", $"{ticket.TicketNumber} / {order.OrderNumber}");
        slip.Meta(t.Time, info.Local(ticket.SentAt).ToString("HH:mm", CultureInfo.InvariantCulture));
        slip.Meta(t.Waiter, waiter ?? string.Empty);
        slip.Rule("double");

        foreach (var item in items)
        {
            var name = urduNames.GetValueOrDefault(item.OrderItemId) ?? item.ItemName;
            var variant = item.VariantName is null ? string.Empty : $" ({item.VariantName})";
            var mark = !cancelSlip && item.IsCancelled ? $"[{t.Cancelled}] " : string.Empty;

            slip.KitchenItem(SlipBuilder.Number(item.Quantity), $"{mark}{name}{variant}");

            if (!string.IsNullOrWhiteSpace(item.ModifiersText))
            {
                slip.Indented($"+ {item.ModifiersText}");
            }

            if (!string.IsNullOrWhiteSpace(item.Notes))
            {
                slip.Indented($"» {item.Notes}", bold: true);
            }

            slip.Space(6);
        }

        slip.Rule();
        slip.Note($"{t.Items}: {items.Sum(i => i.Quantity):0.###}");

        if (!string.IsNullOrWhiteSpace(info.Footer))
        {
            slip.Note(info.Footer);
        }

        slip.Space(6);

        return new PrintDocumentDto("Kot", ticket.Id, ticket.BranchId, isReprint, cancelSlip, slip.Build());
    }
}

/// <summary>
/// The customer bill, printed from the order. There is no invoice number or payment yet:
/// M11 creates the invoice and prints the final receipt with the same slip and print code.
/// </summary>
internal sealed class GetBillSlipHandler(
    IApplicationDbContext db, ICurrentUser current, IClock clock, PrintContextReader context,
    SettingStore settings, ILicenseGate license)
    : IRequestHandler<GetBillSlipQuery, PrintDocumentDto>
{
    public async Task<PrintDocumentDto> HandleAsync(GetBillSlipQuery request, CancellationToken ct)
    {
        var order = await db.Set<Order>().AsNoTracking().FirstOrDefaultAsync(o => o.Id == request.OrderId, ct)
            ?? throw new RequestRejectedException("order_not_found", "The order does not exist.");

        if (order.Status == OrderStatus.Cancelled)
        {
            throw new RequestRejectedException("order_cancelled", "A cancelled order has no bill.");
        }

        var lines = await db.Set<OrderItem>().AsNoTracking()
            .Where(i => i.OrderId == order.Id && !i.IsVoided)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
            .ToListAsync(ct);

        var lineIds = lines.Select(l => l.Id).ToList();

        var modifiers = await db.Set<OrderItemModifier>().AsNoTracking()
            .Where(m => lineIds.Contains(m.OrderItemId))
            .Select(m => new { m.OrderItemId, m.ModifierName })
            .ToListAsync(ct);

        var tables = await db.Set<OrderTable>().AsNoTracking()
            .Where(x => x.OrderId == order.Id)
            .Select(x => x.Table.TableNumber)
            .ToListAsync(ct);

        var tenant = await db.Tenants.AsNoTracking().FirstAsync(x => x.Id == order.TenantId, ct);
        var branch = await db.Branches.AsNoTracking().FirstAsync(b => b.Id == order.BranchId, ct);
        var profile = await settings.GetAsync(
            null, [SettingKeys.BusinessAddress, SettingKeys.BusinessTaxNumber, SettingKeys.BusinessLogo], ct);

        var info = await context.ReadAsync(order.TenantId, DocumentType.Invoice, ct);
        var t = info.Text;

        var urduNames = new Dictionary<Guid, string>();

        if (info.Urdu)
        {
            var menuIds = lines.Where(l => l.MenuItemId.HasValue).Select(l => l.MenuItemId!.Value).ToList();

            urduNames = await db.Set<MenuItem>().AsNoTracking()
                .Where(m => menuIds.Contains(m.Id) && m.NameUrdu != null && m.NameUrdu != "")
                .ToDictionaryAsync(m => m.Id, m => m.NameUrdu!, ct);
        }

        var isReprint = await db.Set<PrintLog>().AnyAsync(l => l.DocumentId == order.Id && l.Status != "Failed", ct);
        var places = CurrencyCatalog.Find(tenant.CurrencyCode)?.DecimalPlaces ?? 2;
        string Money(decimal value) => value.ToString("N" + places, CultureInfo.InvariantCulture);

        var slip = new SlipBuilder(info.Urdu);

        if (isReprint)
        {
            slip.Banner(t.Duplicate, 26);
            slip.Space(6);
        }

        if (info.ShowTrialMark && (await license.GetStatusAsync(ct)).State == LicenseState.Trial)
        {
            slip.Banner("TRIAL", 26);
            slip.Space(6);
        }

        var logo = profile.GetValueOrDefault(SettingKeys.BusinessLogo);

        if (info.ShowLogo && !string.IsNullOrEmpty(logo))
        {
            slip.Image(logo);
        }

        slip.Name(tenant.Name);
        slip.Space(4);

        var phone = branch.Phone ?? tenant.Phone;
        var taxNo = profile.GetValueOrDefault(SettingKeys.BusinessTaxNumber);

        foreach (var text in new[]
                 {
                     branch.Address ?? profile.GetValueOrDefault(SettingKeys.BusinessAddress),
                     string.IsNullOrWhiteSpace(phone) ? null : $"{t.Phone}: {phone}",
                     string.IsNullOrWhiteSpace(taxNo) ? null : $"{t.TaxNo}: {taxNo}",
                     info.Header,
                 })
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                slip.Note(text);
            }
        }

        slip.Rule("double");
        slip.Heading(t.Bill);
        slip.Note(t.NotInvoice);
        slip.Space(6);

        var printedAt = info.Local(clock.UtcNow);
        slip.Meta(t.Order, order.OrderNumber);
        slip.Meta(t.Date, printedAt.ToString("dd MMM yyyy", CultureInfo.InvariantCulture));
        slip.Meta(t.Time, printedAt.ToString("HH:mm", CultureInfo.InvariantCulture));
        slip.Meta(t.Type, order.OrderType == OrderOrderType.Takeaway
            ? $"{t.Takeaway} · {t.Token} {order.TokenNumber}"
            : $"{t.Table} {string.Join(", ", tables)}");
        slip.Meta(t.Cashier, current.UserName ?? string.Empty);

        if (!string.IsNullOrWhiteSpace(order.CustomerName))
        {
            slip.Meta(t.Customer, order.CustomerName);
        }

        slip.Space(4);
        slip.Rule("solid");
        slip.Columns(t.Qty, t.Item, t.Amount);
        slip.Rule("solid");

        foreach (var line in lines)
        {
            var name = line.MenuItemId is { } id && urduNames.TryGetValue(id, out var urdu) ? urdu : line.ItemName;
            var variant = line.VariantName is null ? string.Empty : $" ({line.VariantName})";

            slip.Item(SlipBuilder.Number(line.Quantity), $"{name}{variant}", Money(line.LineTotal + line.DiscountAmount));

            var addOns = string.Join(", ", modifiers.Where(m => m.OrderItemId == line.Id).Select(m => m.ModifierName));

            if (addOns.Length > 0)
            {
                slip.Indented($"+ {addOns}");
            }

            // The rate is useful when more than one was ordered.
            if (line.Quantity != 1)
            {
                slip.Indented($"{SlipBuilder.Number(line.Quantity)} x {Money(line.UnitPrice)}");
            }

            slip.Space(4);
        }

        slip.Rule();
        slip.Row(t.Subtotal, Money(order.SubTotal));

        if (order.DiscountAmount > 0)
        {
            slip.Row(t.Discount, "-" + Money(order.DiscountAmount));
        }

        if (order.ServiceCharge > 0)
        {
            slip.Row(t.Service, Money(order.ServiceCharge));
        }

        if (order.TaxAmount > 0)
        {
            slip.Row(t.Tax, Money(order.TaxAmount));
        }

        if (order.DeliveryCharge > 0)
        {
            slip.Row(t.Delivery, Money(order.DeliveryCharge));
        }

        if (order.RoundOff != 0)
        {
            slip.Row(t.Rounding, Money(order.RoundOff));
        }

        slip.Space(6);
        slip.Total($"{t.Total} ({tenant.CurrencyCode})", Money(order.TotalAmount));
        slip.Space(6);
        slip.Note($"{t.Items}: {lines.Sum(l => l.Quantity):0.###}");
        slip.Rule("double");
        slip.Space(4);
        slip.Heading(string.IsNullOrWhiteSpace(info.Footer) ? t.Thanks : info.Footer);
        slip.Space(4);
        slip.Note("RestoPOS");
        slip.Space(6);

        return new PrintDocumentDto("Invoice", order.Id, order.BranchId, isReprint, false, slip.Build());
    }
}
