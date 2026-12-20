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

// FR-M11-05: the customer receipt of an invoice (UI/UX section 9). It uses the same slip, template and print code as the
// bill of M10. A receipt that was printed before is marked DUPLICATE.

[RequirePermission(Permissions.InvoiceView)]
public sealed record GetInvoiceSlipQuery(Guid InvoiceId) : IRequest<PrintDocumentDto>;

internal sealed class GetInvoiceSlipHandler(
    IApplicationDbContext db, PrintContextReader context, SettingStore settings, ILicenseGate license)
    : IRequestHandler<GetInvoiceSlipQuery, PrintDocumentDto>
{
    public async Task<PrintDocumentDto> HandleAsync(GetInvoiceSlipQuery request, CancellationToken ct)
    {
        var invoice = await db.Set<Invoice>().AsNoTracking().FirstOrDefaultAsync(i => i.Id == request.InvoiceId, ct)
            ?? throw new RequestRejectedException("invoice_not_found", "The invoice does not exist.");

        if (invoice.Status == InvoiceStatus.Void)
        {
            throw new RequestRejectedException("invoice_cancelled", "A cancelled invoice has no receipt.");
        }

        var order = invoice.OrderId is { } orderId
            ? await db.Set<Order>().AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct)
            : null;

        var lines = await db.Set<InvoiceItem>().AsNoTracking()
            .Where(i => i.InvoiceId == invoice.Id)
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .ToListAsync(ct);

        var orderItems = lines.Where(l => l.OrderItemId.HasValue).Select(l => l.OrderItemId!.Value).ToList();

        var menuIds = orderItems.Count == 0
            ? new Dictionary<Guid, Guid?>()
            : await db.Set<OrderItem>().AsNoTracking()
                .Where(i => orderItems.Contains(i.Id))
                .ToDictionaryAsync(i => i.Id, i => i.MenuItemId, ct);

        var modifiers = await db.Set<OrderItemModifier>().AsNoTracking()
            .Where(m => orderItems.Contains(m.OrderItemId))
            .Select(m => new { m.OrderItemId, m.ModifierName })
            .ToListAsync(ct);

        var payments = await db.Set<Payment>().AsNoTracking()
            .Where(p => p.InvoiceId == invoice.Id && p.Status == PaymentStatus.Completed)
            .OrderBy(p => p.PaidAt).ThenBy(p => p.PaymentNumber)
            .Select(p => new { p.PaymentMethod.Name, p.Amount, p.TenderedAmount, p.ChangeAmount, p.ReferenceNo })
            .ToListAsync(ct);

        var tables = await db.Set<OrderTable>().AsNoTracking()
            .Where(x => x.OrderId == invoice.OrderId)
            .Select(x => x.Table.TableNumber)
            .ToListAsync(ct);

        var cashier = await db.Set<User>().AsNoTracking()
            .Where(u => u.Id == invoice.CashierId)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var tenant = await db.Tenants.AsNoTracking().FirstAsync(x => x.Id == invoice.TenantId, ct);
        var branch = await db.Branches.AsNoTracking().FirstAsync(b => b.Id == invoice.BranchId, ct);
        var profile = await settings.GetAsync(
            null, [SettingKeys.BusinessAddress, SettingKeys.BusinessTaxNumber, SettingKeys.BusinessLogo], ct);

        var info = await context.ReadAsync(invoice.TenantId, DocumentType.Invoice, ct);
        var t = info.Text;

        var urduNames = new Dictionary<Guid, string>();

        if (info.Urdu)
        {
            var ids = menuIds.Values.Where(v => v.HasValue).Select(v => v!.Value).ToList();

            urduNames = await db.Set<MenuItem>().AsNoTracking()
                .Where(m => ids.Contains(m.Id) && m.NameUrdu != null && m.NameUrdu != "")
                .ToDictionaryAsync(m => m.Id, m => m.NameUrdu!, ct);
        }

        var isReprint = await db.Set<PrintLog>().AnyAsync(l => l.DocumentId == invoice.Id && l.Status != "Failed", ct);
        var places = CurrencyCatalog.Find(invoice.CurrencyCode)?.DecimalPlaces ?? 2;
        string Money(decimal value) => value.ToString("N" + places, CultureInfo.InvariantCulture);

        var slip = new SlipBuilder(info.Urdu);

        if (isReprint)
        {
            slip.Banner(t.Duplicate, 26);
            slip.Space(6);
        }

        if ((info.ShowTrialMark || invoice.IsTrialMarked) && (await license.GetStatusAsync(ct)).State == LicenseState.Trial)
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
        slip.Heading(t.Invoice);

        if (!string.IsNullOrWhiteSpace(invoice.SplitLabel))
        {
            slip.Note(invoice.SplitLabel);
        }

        slip.Space(6);

        var issued = info.Local(invoice.IssuedAt);
        slip.Meta(t.InvoiceNo, invoice.InvoiceNumber);

        if (order is not null)
        {
            slip.Meta(t.Order, order.OrderNumber);
        }

        slip.Meta(t.Date, issued.ToString("dd MMM yyyy", CultureInfo.InvariantCulture));
        slip.Meta(t.Time, issued.ToString("HH:mm", CultureInfo.InvariantCulture));

        if (order is not null)
        {
            slip.Meta(t.Type, order.OrderType == OrderOrderType.Takeaway
                ? $"{t.Takeaway} · {t.Token} {order.TokenNumber}"
                : $"{t.Table} {string.Join(", ", tables)}");
        }

        slip.Meta(t.Cashier, cashier);

        if (order is not null && !string.IsNullOrWhiteSpace(order.CustomerName))
        {
            slip.Meta(t.Customer, order.CustomerName);
        }

        slip.Space(4);
        slip.Rule("solid");
        slip.Columns(t.Qty, t.Item, t.Amount);
        slip.Rule("solid");

        foreach (var line in lines)
        {
            var menuId = line.OrderItemId is { } oi && menuIds.TryGetValue(oi, out var m) ? m : null;
            var name = menuId is { } id && urduNames.TryGetValue(id, out var urdu) ? urdu : line.ItemName;
            var variant = line.VariantName is null ? string.Empty : $" ({line.VariantName})";

            slip.Item(SlipBuilder.Number(line.Quantity), $"{name}{variant}", Money(line.LineTotal + line.DiscountAmount));

            if (line.OrderItemId is { } itemId)
            {
                var addOns = string.Join(", ", modifiers.Where(x => x.OrderItemId == itemId).Select(x => x.ModifierName));

                if (addOns.Length > 0)
                {
                    slip.Indented($"+ {addOns}");
                }

                if (line.Quantity != 1)
                {
                    slip.Indented($"{SlipBuilder.Number(line.Quantity)} x {Money(line.UnitPrice)}");
                }
            }

            slip.Space(4);
        }

        slip.Rule();
        slip.Row(t.Subtotal, Money(invoice.SubTotal));

        if (invoice.DiscountAmount > 0)
        {
            slip.Row(t.Discount, "-" + Money(invoice.DiscountAmount));
        }

        if (invoice.ServiceCharge > 0)
        {
            slip.Row(t.Service, Money(invoice.ServiceCharge));
        }

        if (invoice.TaxAmount > 0)
        {
            slip.Row(t.Tax, Money(invoice.TaxAmount));
        }

        if (invoice.DeliveryCharge > 0)
        {
            slip.Row(t.Delivery, Money(invoice.DeliveryCharge));
        }

        if (invoice.RoundOff != 0)
        {
            slip.Row(t.Rounding, Money(invoice.RoundOff));
        }

        slip.Space(6);
        slip.Total($"{t.Total} ({invoice.CurrencyCode})", Money(invoice.TotalAmount));
        slip.Space(6);

        // How it was paid.
        slip.Rule();

        foreach (var payment in payments)
        {
            slip.Row(payment.Name, Money(payment.Amount));

            if (!string.IsNullOrWhiteSpace(payment.ReferenceNo))
            {
                slip.Indented(payment.ReferenceNo);
            }
        }

        var received = payments.Where(p => p.TenderedAmount.HasValue).Sum(p => p.TenderedAmount!.Value);
        var change = payments.Sum(p => p.ChangeAmount ?? 0m);

        if (change > 0)
        {
            slip.Row(t.Received, Money(received));
            slip.Row(t.Change, Money(change));
        }

        if (invoice.BalanceAmount > 0)
        {
            slip.Row(t.Paid, Money(invoice.PaidAmount));
            slip.Row(t.Due, Money(invoice.BalanceAmount), bold: true);
        }

        slip.Space(4);
        slip.Note($"{t.Items}: {lines.Where(l => l.OrderItemId.HasValue).Sum(l => l.Quantity):0.###}");
        slip.Rule("double");
        slip.Space(4);
        slip.Heading(string.IsNullOrWhiteSpace(info.Footer) ? t.Thanks : info.Footer);
        slip.Space(4);
        slip.Note("RestoPOS");
        slip.Space(6);

        return new PrintDocumentDto("Invoice", invoice.Id, invoice.BranchId, isReprint, false, slip.Build());
    }
}
