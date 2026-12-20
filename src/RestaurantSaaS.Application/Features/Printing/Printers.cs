using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Printing;

// FR-M10-01: printer setup. FR-M10-05: the print log.

[RequirePermission(Permissions.OrderView)]
public sealed record GetPrintersQuery(Guid BranchId) : IRequest<IReadOnlyList<PrinterDto>>;

internal sealed class GetPrintersHandler(IApplicationDbContext db) : IRequestHandler<GetPrintersQuery, IReadOnlyList<PrinterDto>>
{
    public async Task<IReadOnlyList<PrinterDto>> HandleAsync(GetPrintersQuery request, CancellationToken ct)
    {
        var rows = await db.Set<Printer>().AsNoTracking()
            .Where(p => p.BranchId == request.BranchId)
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        return rows
            .Select(p => new PrinterDto(
                p.Id, p.BranchId, p.Name, p.PrinterType.ToString(), p.ConnectionType.ToString(),
                p.Address, p.Port, p.PaperWidthMm, p.IsDefault))
            .ToList();
    }
}

[RequirePermission(Permissions.SettingsManage)]
public sealed record SavePrinterCommand(SavePrinterRequest Printer) : IRequest<Guid>;

internal sealed class SavePrinterValidator : AbstractValidator<SavePrinterCommand>
{
    public SavePrinterValidator()
    {
        RuleFor(x => x.Printer.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Printer.PrinterType).Must(v => v is "Receipt" or "Kot").WithMessage("Choose Receipt or Kitchen printer.");
        RuleFor(x => x.Printer.ConnectionType).Must(v => v is "Network" or "Usb" or "Browser").WithMessage("Choose a connection.");
        RuleFor(x => x.Printer.PaperWidthMm).Must(v => v is 58 or 80).WithMessage("Paper width is 58 or 80 mm.");
        RuleFor(x => x.Printer.Address).MaximumLength(200);
        RuleFor(x => x.Printer.Address).NotEmpty().When(x => x.Printer.ConnectionType != "Browser")
            .WithMessage("Enter the IP address (network) or the Windows printer name (USB).");
        RuleFor(x => x.Printer.Port).InclusiveBetween(1, 65535).When(x => x.Printer.Port.HasValue);
    }
}

internal sealed class SavePrinterHandler(IApplicationDbContext db, ICurrentUser current, IClock clock, AuditTrail audit)
    : IRequestHandler<SavePrinterCommand, Guid>
{
    public async Task<Guid> HandleAsync(SavePrinterCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Printers belong to a business.");
        var r = request.Printer;
        var name = r.Name.Trim();

        if (!await db.Branches.AnyAsync(b => b.Id == r.BranchId, ct))
        {
            throw new RequestRejectedException("branch_not_found", "The branch does not exist.");
        }

        if (await db.Set<Printer>().AnyAsync(p => p.BranchId == r.BranchId && p.Name == name && p.Id != r.Id, ct))
        {
            throw new RequestRejectedException("printer_exists", "There is already a printer with this name.");
        }

        Printer printer;

        if (r.Id is null)
        {
            printer = new Printer { TenantId = tenantId, BranchId = r.BranchId };
            db.Set<Printer>().Add(printer);
        }
        else
        {
            printer = await db.Set<Printer>().FirstOrDefaultAsync(p => p.Id == r.Id && p.BranchId == r.BranchId, ct)
                ?? throw new RequestRejectedException("printer_not_found", "The printer does not exist.");
        }

        printer.Name = name;
        printer.PrinterType = Enum.Parse<PrinterPrinterType>(r.PrinterType);
        printer.ConnectionType = Enum.Parse<PrinterConnectionType>(r.ConnectionType);
        printer.Address = string.IsNullOrWhiteSpace(r.Address) ? null : r.Address.Trim();
        printer.Port = r.ConnectionType == "Network" ? r.Port ?? 9100 : null;
        printer.PaperWidthMm = r.PaperWidthMm;
        printer.CharsPerLine = r.PaperWidthMm == 58 ? 32 : 48;
        printer.IsDefault = r.IsDefault;

        // One default printer per branch and printer type.
        if (r.IsDefault)
        {
            var others = await db.Set<Printer>()
                .Where(p => p.BranchId == r.BranchId && p.PrinterType == printer.PrinterType && p.IsDefault && p.Id != printer.Id)
                .ToListAsync(ct);

            foreach (var other in others)
            {
                other.IsDefault = false;
            }
        }

        audit.Add(r.Id is null ? "printer.created" : "printer.updated", "Printer", printer.Id,
            newValues: new { printer.Name, r.PrinterType, r.ConnectionType, printer.Address }, branchId: r.BranchId);

        await OnboardingTick.DoneAsync(db, tenantId, current.UserId, clock.UtcNow, "printers", ct);
        await db.SaveChangesAsync(ct);
        return printer.Id;
    }
}

[RequirePermission(Permissions.SettingsManage)]
public sealed record DeletePrinterCommand(Guid Id) : IRequest<bool>;

internal sealed class DeletePrinterHandler(IApplicationDbContext db, AuditTrail audit) : IRequestHandler<DeletePrinterCommand, bool>
{
    public async Task<bool> HandleAsync(DeletePrinterCommand request, CancellationToken ct)
    {
        var printer = await db.Set<Printer>().FirstOrDefaultAsync(p => p.Id == request.Id, ct)
            ?? throw new RequestRejectedException("printer_not_found", "The printer does not exist.");

        db.Set<Printer>().Remove(printer);
        audit.Add("printer.deleted", "Printer", printer.Id, oldValues: new { printer.Name }, branchId: printer.BranchId);
        await db.SaveChangesAsync(ct);
        return true;
    }
}

[RequirePermission(Permissions.OrderView)]
public sealed record LogPrintCommand(LogPrintRequest Print) : IRequest<bool>;

internal sealed class LogPrintValidator : AbstractValidator<LogPrintCommand>
{
    public LogPrintValidator()
    {
        RuleFor(x => x.Print.DocumentType).Must(v => v is "Kot" or "Invoice" or "Report");
        RuleFor(x => x.Print.Status).Must(v => v is "Printed" or "Browser" or "Failed");
        RuleFor(x => x.Print.Reason).MaximumLength(200);
    }
}

internal sealed class LogPrintHandler(IApplicationDbContext db, ICurrentUser current, IClock clock)
    : IRequestHandler<LogPrintCommand, bool>
{
    /// <summary>Marks a log row of a cancel slip, so it does not count as a print of the ticket.</summary>
    public const string CancelSlip = "cancel-slip";

    public async Task<bool> HandleAsync(LogPrintCommand request, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Printing belongs to a business.");
        var r = request.Print;
        var now = clock.UtcNow;

        if (!await db.Branches.AnyAsync(b => b.Id == r.BranchId, ct))
        {
            throw new RequestRejectedException("branch_not_found", "The branch does not exist.");
        }

        if (r.PrinterId is { } printerId && !await db.Set<Printer>().AnyAsync(p => p.Id == printerId, ct))
        {
            throw new RequestRejectedException("printer_not_found", "The printer does not exist.");
        }

        var type = Enum.Parse<DocumentType>(r.DocumentType);

        db.Set<PrintLog>().Add(new PrintLog
        {
            TenantId = tenantId,
            BranchId = r.BranchId,
            DocumentType = type,
            DocumentId = r.DocumentId,
            PrinterId = r.PrinterId,
            PrintedBy = userId,
            PrintedAt = now,
            Status = r.Status,
            IsReprint = r.IsReprint,
            ReprintReason = r.IsCancelSlip ? CancelSlip : string.IsNullOrWhiteSpace(r.Reason) ? null : r.Reason.Trim(),
        });

        // M11: a printed receipt counts on its invoice. (The M10 bill logs the order id here, which matches no invoice.)
        if (type == DocumentType.Invoice && !r.IsCancelSlip && r.Status != "Failed")
        {
            var invoice = await db.Set<Invoice>().FirstOrDefaultAsync(i => i.Id == r.DocumentId, ct);

            if (invoice is not null)
            {
                invoice.PrintCount++;
            }
        }

        if (type == DocumentType.Kot && !r.IsCancelSlip && r.Status != "Failed")
        {
            var ticket = await db.Set<KitchenTicket>().FirstOrDefaultAsync(t => t.Id == r.DocumentId, ct);

            if (ticket is not null)
            {
                ticket.PrintedAt ??= now;
            }
        }

        await db.SaveChangesAsync(ct);
        return true;
    }
}
