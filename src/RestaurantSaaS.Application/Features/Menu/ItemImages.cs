using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Menu;

// FR-M06-01: the picture of an item. It is stored as a data URI in MenuItem.ImageUrl (PNG or JPEG, about 100 KB).
// It is read and written on its own so that lists and the editor never load it by accident.

[RequirePermission(Permissions.MenuView)]
public sealed record GetMenuItemImageQuery(Guid Id) : IRequest<string?>;

internal sealed class GetMenuItemImageHandler(IApplicationDbContext db) : IRequestHandler<GetMenuItemImageQuery, string?>
{
    public async Task<string?> HandleAsync(GetMenuItemImageQuery request, CancellationToken ct)
    {
        var found = await db.Set<MenuItem>().AsNoTracking()
            .Where(i => i.Id == request.Id)
            .Select(i => new { i.ImageUrl })
            .FirstOrDefaultAsync(ct)
            ?? throw new RequestRejectedException("menu_item_not_found", "The item does not exist.");

        return found.ImageUrl;
    }
}

[RequirePermission(Permissions.MenuManage)]
public sealed record SetMenuItemImageCommand(Guid Id, string? DataUri) : IRequest<bool>;

internal sealed class SetMenuItemImageValidator : AbstractValidator<SetMenuItemImageCommand>
{
    public SetMenuItemImageValidator()
    {
        RuleFor(x => x.DataUri)
            .Must(ItemImageRules.IsValid)
            .When(x => x.DataUri is not null)
            .WithMessage("Use a PNG or JPEG picture of about 100 KB or less.");
    }
}

internal sealed class SetMenuItemImageHandler(IApplicationDbContext db, AuditTrail audit)
    : IRequestHandler<SetMenuItemImageCommand, bool>
{
    public async Task<bool> HandleAsync(SetMenuItemImageCommand request, CancellationToken ct)
    {
        var item = await db.Set<MenuItem>().FirstOrDefaultAsync(i => i.Id == request.Id, ct)
            ?? throw new RequestRejectedException("menu_item_not_found", "The item does not exist.");

        item.ImageUrl = request.DataUri;

        // The picture itself is not written to the audit log.
        audit.Add(
            request.DataUri is null ? "menu.item.image_removed" : "menu.item.image_changed",
            "MenuItem",
            item.Id,
            newValues: new { item.Code, item.Name });

        await db.SaveChangesAsync(ct);
        return true;
    }
}
