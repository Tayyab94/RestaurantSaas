using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Cash;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Features.Tables;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Orders;

// FR-M09-01 to FR-M09-05, FR-M09-08, FR-M09-09 (ORD-01 to ORD-05, ORD-10).
// One use case creates or changes an order. The screen keeps the cart in memory and sends it in one call, so a typical
// order needs few round trips. Prices are always taken from the menu on the server; the screen's prices are not trusted.

[RequirePermission(Permissions.OrderCreate)]
[RequireActiveLicense]
public sealed record SaveOrderCommand(SaveOrderRequest Order) : IRequest<OrderDto>;

internal sealed class SaveOrderValidator : AbstractValidator<SaveOrderCommand>
{
    public SaveOrderValidator()
    {
        RuleFor(x => x.Order).NotNull();

        When(x => x.Order is not null, () =>
        {
            RuleFor(x => x.Order.OrderType)
                .Must(t => string.Equals(t, "DineIn", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "Takeaway", StringComparison.OrdinalIgnoreCase))
                .WithMessage("The order type must be DineIn or Takeaway. Delivery orders come with a later module.");

            RuleFor(x => x.Order.Source)
                .Must(s => Enum.TryParse<OrderSource>(s, true, out var v) && Enum.IsDefined(v))
                .WithMessage("This order source does not exist.");

            RuleFor(x => x.Order.GuestCount).InclusiveBetween(1, 500).When(x => x.Order.GuestCount.HasValue);
            RuleFor(x => x.Order.CustomerName).MaximumLength(200);
            RuleFor(x => x.Order.CustomerPhone).MaximumLength(30);
            RuleFor(x => x.Order.Notes).MaximumLength(1000);

            RuleFor(x => x.Order.Lines)
                .NotNull()
                .Must(l => l is null || l.Count <= OrderRules.MaxLines)
                .WithMessage($"An order can have at most {OrderRules.MaxLines} lines.");

            RuleForEach(x => x.Order.Lines).ChildRules(line =>
            {
                line.RuleFor(l => l.Quantity).GreaterThan(0m).LessThanOrEqualTo(OrderRules.MaxQuantity);
                line.RuleFor(l => l.Notes).MaximumLength(300);
                line.RuleFor(l => l.OpenPrice).GreaterThan(0m).LessThanOrEqualTo(OrderRules.MaxPrice).When(l => l.OpenPrice.HasValue);
                line.RuleForEach(l => l.Modifiers).ChildRules(m => m.RuleFor(x => x.Quantity).InclusiveBetween(1, 10));
            }).When(x => x.Order.Lines is not null);
        });
    }
}

internal sealed class SaveOrderHandler(
    IApplicationDbContext db,
    ICurrentUser current,
    IClock clock,
    NumberSequenceService numbers,
    TableStatusService tableStatus,
    OrderTotalsService totals,
    AuditTrail audit) : IRequestHandler<SaveOrderCommand, OrderDto>
{
    private const string GroupDiscountPrefix = "Group discount";

    public async Task<OrderDto> HandleAsync(SaveOrderCommand command, CancellationToken ct)
    {
        var request = command.Order;

        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Orders belong to a business.");
        var userId = current.UserId
            ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var now = clock.UtcNow;

        if (!await db.Branches.AnyAsync(b => b.Id == request.BranchId, ct))
        {
            throw new RequestRejectedException("branch_not_found", "The branch does not exist.");
        }

        var type = Enum.Parse<OrderOrderType>(request.OrderType, true);
        var source = Enum.Parse<OrderSource>(request.Source, true);
        var isNew = request.OrderId is null;

        // A repeated request (for example a double tap) returns the first result and creates nothing new.
        if (isNew && request.ClientRequestId is { } clientRequestId)
        {
            var existingId = await db.Set<Order>().AsNoTracking()
                .Where(o => o.ClientRequestId == clientRequestId)
                .Select(o => (Guid?)o.Id)
                .FirstOrDefaultAsync(ct);

            if (existingId is { } found)
            {
                return await OrderReader.ReadAsync(db, found, ct);
            }
        }

        // ----- The customer (a blocked customer is refused) -----

        Customer? customer = null;

        if (request.CustomerId is { } customerId)
        {
            customer = await db.Set<Customer>().Include(c => c.Group).FirstOrDefaultAsync(c => c.Id == customerId, ct)
                ?? throw new RequestRejectedException("customer_not_found", "The customer does not exist.");
        }

        // ----- The order itself -----

        Order order;
        List<OrderItem> lines;
        List<OrderItemModifier> lineModifiers;
        List<OrderDiscount> discounts;
        var customerChanged = false;

        if (isNew)
        {
            if (request.Lines.Count == 0)
            {
                throw new RequestRejectedException("order_empty", "Add at least one item to the order.");
            }

            if (customer is { IsBlocked: true })
            {
                throw new RequestRejectedException("customer_blocked", "This customer is blocked. Choose another customer or continue without one.");
            }

            var tableIds = type == OrderOrderType.DineIn ? (request.TableIds ?? []).Distinct().ToList() : [];
            var tables = new List<RestaurantTable>();

            if (type == OrderOrderType.DineIn)
            {
                if (tableIds.Count == 0)
                {
                    throw new RequestRejectedException("table_required", "Choose a table for a dine-in order.");
                }

                tables = await db.Set<RestaurantTable>()
                    .Where(t => tableIds.Contains(t.Id) && t.BranchId == request.BranchId)
                    .ToListAsync(ct);

                if (tables.Count != tableIds.Count)
                {
                    throw new RequestRejectedException("table_not_found", "A table of this order does not exist in this branch.");
                }

                var busy = tables.FirstOrDefault(t => t.CurrentOrderId is not null || t.Status is TableStatus.Occupied or TableStatus.Billing);

                if (busy is not null)
                {
                    throw new RequestRejectedException("table_busy", $"Table {busy.TableNumber} already has an open order.");
                }
            }

            var businessDate = await OrderRules.BusinessDateAsync(db, tenantId, now, ct);

            if (await CashRules.IsDayClosedAsync(db, request.BranchId, businessDate, ct))
            {
                throw CashRules.DayClosed();
            }

            order = new Order
            {
                TenantId = tenantId,
                BranchId = request.BranchId,
                OrderNumber = await numbers.NextAsync(request.BranchId, DocumentKinds.Order, ct),
                ClientRequestId = request.ClientRequestId,
                BusinessDate = businessDate,
                OrderType = type,
                Source = source,
                Status = OrderStatus.Draft,
                TableId = tables.Count > 0 ? tables[0].Id : null,
                WaiterId = userId,
                OpenedAt = now,
            };

            // FR-M09-08: a takeaway order gets the next token of the day for the branch.
            if (type == OrderOrderType.Takeaway)
            {
                var lastToken = await db.Set<Order>().AsNoTracking()
                    .Where(o => o.BranchId == request.BranchId && o.BusinessDate == businessDate && o.TokenNumber != null)
                    .MaxAsync(o => o.TokenNumber, ct);

                order.TokenNumber = (lastToken ?? 0) + 1;
            }

            db.Set<Order>().Add(order);

            foreach (var table in tables)
            {
                db.Set<OrderTable>().Add(new OrderTable { TenantId = tenantId, BranchId = order.BranchId, OrderId = order.Id, TableId = table.Id });
                await tableStatus.OccupyAsync(table.Id, order.Id, ct);
            }

            OrderRules.AddHistory(db, order, string.Empty, OrderStatus.Draft, userId, now);

            lines = [];
            lineModifiers = [];
            discounts = [];
            customerChanged = customer is not null;

            if (customer is not null)
            {
                customer.LastOrderAt = now;
            }
        }
        else
        {
            order = await db.Set<Order>().FirstOrDefaultAsync(o => o.Id == request.OrderId, ct)
                ?? throw OrderRules.NotFound();

            if (order.BranchId != request.BranchId)
            {
                throw new RequestRejectedException("branch_mismatch", "This order belongs to another branch.");
            }

            if (order.Status == OrderStatus.Held)
            {
                throw new RequestRejectedException("order_held", "This order is on hold. Resume it first.");
            }

            if (order.Status is OrderStatus.Completed or OrderStatus.Cancelled or OrderStatus.PendingApproval)
            {
                throw new RequestRejectedException("order_closed", "This order can no longer be changed.");
            }

            await OrderLoader.RequireNotBilledAsync(db, order.Id, ct);

            if (order.OrderType != type)
            {
                throw new RequestRejectedException("order_type_fixed", "The type of an order cannot be changed.");
            }

            // Moving an order to another table is a later feature (table transfer).
            if (type == OrderOrderType.DineIn && request.TableIds is { Count: > 0 } wanted)
            {
                var have = await db.Set<OrderTable>().AsNoTracking().Where(t => t.OrderId == order.Id).Select(t => t.TableId).ToListAsync(ct);

                if (!have.ToHashSet().SetEquals(wanted))
                {
                    throw new RequestRejectedException("tables_fixed", "The tables of a running order cannot be changed here.");
                }
            }

            customerChanged = order.CustomerId != customer?.Id;

            if (customerChanged && customer is { IsBlocked: true })
            {
                throw new RequestRejectedException("customer_blocked", "This customer is blocked. Choose another customer or continue without one.");
            }

            lines = await db.Set<OrderItem>().Where(i => i.OrderId == order.Id).ToListAsync(ct);
            var lineIds = lines.Select(i => i.Id).ToList();
            lineModifiers = lineIds.Count == 0
                ? []
                : await db.Set<OrderItemModifier>().Where(m => lineIds.Contains(m.OrderItemId)).ToListAsync(ct);
            discounts = await db.Set<OrderDiscount>().Where(d => d.OrderId == order.Id).ToListAsync(ct);

            if (customerChanged && customer is not null)
            {
                customer.LastOrderAt = now;
            }
        }

        order.GuestCount = request.GuestCount;
        order.Notes = OrderRules.Clean(request.Notes);
        order.CustomerId = customer?.Id;
        order.CustomerName = customer?.Name ?? OrderRules.Clean(request.CustomerName);
        order.CustomerPhone = customer?.Phone ?? OrderRules.Clean(request.CustomerPhone);

        // ----- The lines that are not yet sent -----

        await ApplyLinesAsync(order, request, lines, lineModifiers, discounts, ct);

        // ----- Group discount of the customer (M08 stores it, the order applies it) -----

        if (customerChanged)
        {
            foreach (var old in discounts.Where(d => d.OrderItemId is null && d.Reason != null && d.Reason.StartsWith(GroupDiscountPrefix, StringComparison.Ordinal)).ToList())
            {
                db.Set<OrderDiscount>().Remove(old);
                discounts.Remove(old);
            }

            var percent = customer?.Group?.DiscountPercent ?? 0m;

            if (percent > 0m && discounts.All(d => d.OrderItemId is not null))
            {
                var row = new OrderDiscount
                {
                    TenantId = order.TenantId,
                    BranchId = order.BranchId,
                    OrderId = order.Id,
                    DiscountType = OrderDiscountType.Percent,
                    Value = percent,
                    Reason = $"{GroupDiscountPrefix}: {customer!.Group!.Name}",
                };

                db.Set<OrderDiscount>().Add(row);
                discounts.Add(row);
            }
        }

        await totals.RecalculateAsync(order, lines, discounts, ct);

        audit.Add(
            isNew ? "order.created" : "order.updated",
            "Order",
            order.Id,
            newValues: new { order.OrderNumber, OrderType = order.OrderType.ToString(), order.TokenNumber, Lines = lines.Count(l => !l.IsVoided), order.TotalAmount },
            branchId: order.BranchId);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw OrderRules.Changed();
        }

        return await OrderReader.ReadAsync(db, order.Id, ct);
    }

    private async Task ApplyLinesAsync(
        Order order,
        SaveOrderRequest request,
        List<OrderItem> lines,
        List<OrderItemModifier> lineModifiers,
        List<OrderDiscount> discounts,
        CancellationToken ct)
    {
        var incoming = request.Lines;
        var unsent = lines.Where(l => l.Status == OrderItemStatus.New && !l.IsVoided).ToList();

        var incomingIds = incoming.Where(l => l.Id.HasValue).Select(l => l.Id!.Value).ToList();

        if (incomingIds.Distinct().Count() != incomingIds.Count)
        {
            throw new RequestRejectedException("line_twice", "A line is listed twice.");
        }

        foreach (var id in incomingIds)
        {
            if (unsent.All(l => l.Id != id))
            {
                throw new RequestRejectedException("line_sent", "A line that was already sent to the kitchen cannot be edited. Void it and add a new one.");
            }
        }

        // Unsent lines that are missing from the request were removed on the screen.
        foreach (var gone in unsent.Where(l => !incomingIds.Contains(l.Id)).ToList())
        {
            RemoveLine(gone, lines, lineModifiers, discounts);
        }

        if (incoming.Count == 0)
        {
            return;
        }

        // Menu data for all incoming lines, loaded once.
        var itemIds = incoming.Select(l => l.MenuItemId).Distinct().ToList();

        var menu = (await db.Set<MenuItem>().AsNoTracking().Where(m => itemIds.Contains(m.Id)).ToListAsync(ct))
            .ToDictionary(m => m.Id);

        var variants = (await db.Set<ItemVariant>().AsNoTracking().Where(v => itemIds.Contains(v.MenuItemId)).ToListAsync(ct))
            .ToLookup(v => v.MenuItemId);

        var links = await db.Set<ItemModifierGroup>().AsNoTracking()
            .Where(l => itemIds.Contains(l.MenuItemId))
            .Select(l => new { l.MenuItemId, l.ModifierGroupId })
            .ToListAsync(ct);

        var groupIds = links.Select(l => l.ModifierGroupId).Distinct().ToList();

        var groups = groupIds.Count == 0
            ? new Dictionary<Guid, ModifierGroup>()
            : (await db.Set<ModifierGroup>().AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToListAsync(ct)).ToDictionary(g => g.Id);

        var choices = groupIds.Count == 0
            ? []
            : await db.Set<Modifier>().AsNoTracking().Where(m => groupIds.Contains(m.ModifierGroupId)).ToListAsync(ct);

        var stationIds = menu.Values.Where(m => m.StationId.HasValue).Select(m => m.StationId!.Value).Distinct().ToList();

        // A station of another branch is not used (the open point of M06: stations belong to a branch, items to the business).
        var branchStations = stationIds.Count == 0
            ? []
            : (await db.Set<Station>().AsNoTracking()
                .Where(s => s.BranchId == order.BranchId && stationIds.Contains(s.Id))
                .Select(s => s.Id)
                .ToListAsync(ct)).ToHashSet();

        var sort = lines.Count == 0 ? 0 : lines.Max(l => l.SortOrder);

        foreach (var l in incoming)
        {
            var item = menu.GetValueOrDefault(l.MenuItemId)
                ?? throw new RequestRejectedException("item_not_found", "An item of this order does not exist any more.");

            var existing = l.Id is { } lineId ? unsent.First(x => x.Id == lineId) : null;

            if (existing is null && (!item.IsActive || !item.IsAvailable))
            {
                throw new RequestRejectedException("item_unavailable", $"{item.Name} is not available now.");
            }

            // Size
            var itemVariants = variants[item.Id].ToList();
            ItemVariant? variant = null;

            if (itemVariants.Count > 0)
            {
                variant = l.VariantId is { } variantId ? itemVariants.FirstOrDefault(v => v.Id == variantId) : null;

                if (variant is null)
                {
                    throw new RequestRejectedException("variant_required", $"Choose a size for {item.Name}.");
                }
            }
            else if (l.VariantId is not null)
            {
                throw new RequestRejectedException("variant_invalid", $"{item.Name} has no sizes.");
            }

            // Price: always from the menu, except an open-price item where the waiter types it.
            decimal unitPrice;

            if (item.IsOpenPrice)
            {
                unitPrice = l.OpenPrice ?? throw new RequestRejectedException("price_required", $"Enter the price of {item.Name}.");
            }
            else
            {
                unitPrice = variant?.Price ?? item.BasePrice;
            }

            // Add-ons: they must belong to the item and respect each group's minimum and maximum.
            var wanted = l.Modifiers ?? [];

            if (wanted.GroupBy(m => m.ModifierId).Any(g => g.Count() > 1))
            {
                throw new RequestRejectedException("modifier_twice", $"An add-on of {item.Name} is listed twice.");
            }

            var itemGroupIds = links.Where(x => x.MenuItemId == item.Id).Select(x => x.ModifierGroupId).ToHashSet();
            var picked = new List<(Modifier Choice, int Quantity)>();

            foreach (var w in wanted)
            {
                var choice = choices.FirstOrDefault(c => c.Id == w.ModifierId && itemGroupIds.Contains(c.ModifierGroupId))
                    ?? throw new RequestRejectedException("modifier_invalid", $"An add-on does not belong to {item.Name}.");

                picked.Add((choice, w.Quantity));
            }

            foreach (var groupId in itemGroupIds)
            {
                if (!groups.TryGetValue(groupId, out var group))
                {
                    continue;
                }

                var count = picked.Count(p => p.Choice.ModifierGroupId == groupId);
                var min = Math.Max(group.MinSelect, group.IsRequired ? 1 : 0);

                if (count < min)
                {
                    throw new RequestRejectedException("modifier_required", $"Choose {group.Name} for {item.Name}.");
                }

                if (count > group.MaxSelect)
                {
                    throw new RequestRejectedException("modifier_too_many", $"Too many choices in {group.Name} for {item.Name} (at most {group.MaxSelect}).");
                }
            }

            // An unchanged line only keeps its note; nothing else is touched (so its discount stays).
            if (existing is not null && SameShape(existing, lineModifiers, item.Id, variant?.Id, unitPrice, l.Quantity, picked))
            {
                existing.Notes = OrderRules.Clean(l.Notes);
                continue;
            }

            OrderItem line;

            if (existing is null)
            {
                line = new OrderItem
                {
                    TenantId = order.TenantId,
                    BranchId = order.BranchId,
                    OrderId = order.Id,
                    Status = OrderItemStatus.New,
                    SortOrder = ++sort,
                };

                db.Set<OrderItem>().Add(line);
                lines.Add(line);
            }
            else
            {
                line = existing;

                foreach (var old in lineModifiers.Where(m => m.OrderItemId == line.Id).ToList())
                {
                    db.Set<OrderItemModifier>().Remove(old);
                    lineModifiers.Remove(old);
                }

                // A changed line loses its own discount; the manager applies it again on the new amount.
                foreach (var old in discounts.Where(d => d.OrderItemId == line.Id).ToList())
                {
                    db.Set<OrderDiscount>().Remove(old);
                    discounts.Remove(old);
                }

                line.DiscountAmount = 0m;
            }

            line.MenuItemId = item.Id;
            line.VariantId = variant?.Id;
            line.ItemName = item.Name;
            line.VariantName = variant?.Name;
            line.UnitPrice = unitPrice;
            line.CostPrice = variant?.CostPrice ?? item.CostPrice;
            line.Quantity = l.Quantity;
            line.Notes = OrderRules.Clean(l.Notes);
            line.StationId = item.StationId is { } stationId && branchStations.Contains(stationId) ? stationId : null;

            var rows = picked.Select(p => new OrderItemModifier
            {
                TenantId = order.TenantId,
                BranchId = order.BranchId,
                OrderItemId = line.Id,
                ModifierId = p.Choice.Id,
                ModifierName = p.Choice.Name,
                Price = p.Choice.Price,
                Quantity = p.Quantity,
            }).ToList();

            db.Set<OrderItemModifier>().AddRange(rows);
            lineModifiers.AddRange(rows);

            line.LineTotal = OrderRules.Gross(line.UnitPrice, line.Quantity, rows);
        }
    }

    private static bool SameShape(
        OrderItem line,
        List<OrderItemModifier> lineModifiers,
        Guid menuItemId,
        Guid? variantId,
        decimal unitPrice,
        decimal quantity,
        List<(Modifier Choice, int Quantity)> picked)
    {
        if (line.MenuItemId != menuItemId || line.VariantId != variantId || line.UnitPrice != unitPrice || line.Quantity != quantity)
        {
            return false;
        }

        var before = lineModifiers.Where(m => m.OrderItemId == line.Id)
            .Select(m => (m.ModifierId, m.Quantity)).OrderBy(x => x.ModifierId).ToList();
        var after = picked.Select(p => ((Guid?)p.Choice.Id, p.Quantity)).OrderBy(x => x.Item1).ToList();

        return before.SequenceEqual(after);
    }

    private void RemoveLine(OrderItem line, List<OrderItem> lines, List<OrderItemModifier> lineModifiers, List<OrderDiscount> discounts)
    {
        foreach (var m in lineModifiers.Where(m => m.OrderItemId == line.Id).ToList())
        {
            db.Set<OrderItemModifier>().Remove(m);
            lineModifiers.Remove(m);
        }

        foreach (var d in discounts.Where(d => d.OrderItemId == line.Id).ToList())
        {
            db.Set<OrderDiscount>().Remove(d);
            discounts.Remove(d);
        }

        db.Set<OrderItem>().Remove(line);
        lines.Remove(line);
    }
}
