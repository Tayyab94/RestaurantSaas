using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Domain.Entities;

namespace RestaurantSaaS.Application.Features.Settings;

// Document numbers (orders, invoices, payments, kitchen tickets, shifts).
// The format is fixed in code and the counter never resets: the database keeps (BranchId, Number) unique for all time,
// so a number must never be handed out twice. There is no screen for it (owner decision, 22 Dec 2026).

public sealed record DocumentKind(string Type, string Prefix, int Padding);

public static class DocumentKinds
{
    public const string Order = "Order";
    public const string Invoice = "Invoice";
    public const string Payment = "Payment";
    public const string Ticket = "Ticket";
    public const string Shift = "Shift";
    public const string ZReport = "ZReport";

    /// <summary>The documents that are numbered, with their fixed format.</summary>
    public static IReadOnlyList<DocumentKind> All { get; } =
    [
        new(Order, "ORD-", 5),
        new(Invoice, "INV-", 6),
        new(Payment, "PAY-", 6),
        new(Ticket, "KOT-", 4),
        new(Shift, "SH-", 4),
        new(ZReport, "Z-", 4),
    ];

    public static string Format(string prefix, long value, int padding) =>
        prefix + value.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(Math.Max(1, padding), '0');
}

/// <summary>
/// Hands out the next document number of a branch (M09 orders and tickets, M11 invoices and payments, M15 shifts).
/// It changes the row but does not save: the caller saves it in the same SaveChanges as the new document, so a failed
/// document does not burn a number. Two calls at the same moment hit the row's concurrency token; the second must retry.
/// </summary>
internal sealed class NumberSequenceService(IApplicationDbContext db, ICurrentUser current)
{
    private const int MaxSkips = 5000;

    public async Task<string> NextAsync(Guid branchId, string documentType, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Numbers belong to a business.");

        var kind = DocumentKinds.All.FirstOrDefault(k => k.Type == documentType)
            ?? throw new RequestRejectedException("unknown_document", "This document is not numbered.");

        var row = await db.Set<NumberSequence>().FirstOrDefaultAsync(n => n.BranchId == branchId && n.DocumentType == documentType, ct);

        if (row is null)
        {
            row = new NumberSequence
            {
                TenantId = tenantId,
                BranchId = branchId,
                DocumentType = documentType,
                CurrentValue = 0,
            };
            db.Set<NumberSequence>().Add(row);
        }

        // If a number is already taken (rows saved before this rule), the counter skips ahead to the first free number.
        for (var attempt = 0; attempt < MaxSkips; attempt++)
        {
            row.CurrentValue++;
            var number = DocumentKinds.Format(kind.Prefix, row.CurrentValue, kind.Padding);

            if (!await IsTakenAsync(branchId, documentType, number, ct))
            {
                return number;
            }
        }

        throw new RequestRejectedException("number_taken", "A free document number could not be found. Please contact support.");
    }

    /// <summary>Deleted rows are included: the unique index still counts them.</summary>
    private async Task<bool> IsTakenAsync(Guid branchId, string documentType, string number, CancellationToken ct)
    {
        switch (documentType)
        {
            case DocumentKinds.Order:
                return await db.Set<Order>().IgnoreQueryFilters().AnyAsync(x => x.BranchId == branchId && x.OrderNumber == number, ct);
            case DocumentKinds.Invoice:
                return await db.Set<Invoice>().IgnoreQueryFilters().AnyAsync(x => x.BranchId == branchId && x.InvoiceNumber == number, ct);
            case DocumentKinds.Payment:
                return await db.Set<Payment>().IgnoreQueryFilters().AnyAsync(x => x.BranchId == branchId && x.PaymentNumber == number, ct);
            case DocumentKinds.Ticket:
                return await db.Set<KitchenTicket>().IgnoreQueryFilters().AnyAsync(x => x.BranchId == branchId && x.TicketNumber == number, ct);
            case DocumentKinds.Shift:
                return await db.Set<Shift>().IgnoreQueryFilters().AnyAsync(x => x.BranchId == branchId && x.ShiftNumber == number, ct);
            case DocumentKinds.ZReport:
                return await db.Set<DayClosing>().IgnoreQueryFilters().AnyAsync(x => x.BranchId == branchId && x.ZReportNumber == number, ct);
            default:
                return false;
        }
    }
}
