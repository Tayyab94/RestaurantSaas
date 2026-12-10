using Microsoft.AspNetCore.Mvc;
using RestaurantSaaS.Application.Features.Customers;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;

namespace RestaurantSaaS.Web.Endpoints.Modules;

/// <summary>M08 Customers. Thin endpoints: the handlers check the permissions.</summary>
public static class CustomerEndpoints
{
    public static IEndpointRouteBuilder MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        // Groups (fixed paths first, so "groups" is never read as a customer id)
        app.MapGet("/customers/groups", async ([FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetCustomerGroupsQuery(), ct)))
            .WithTags("Customers");

        app.MapPost("/customers/groups", async (SaveCustomerGroupRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var id = await dispatcher.SendAsync(new SaveCustomerGroupCommand(r.Id, r.Name, r.DiscountPercent, r.CreditAllowed), ct);
                return Results.Ok(new { id });
            })
            .WithTags("Customers");

        app.MapDelete("/customers/groups/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new DeleteCustomerGroupCommand(id), ct);
                return Results.NoContent();
            })
            .WithTags("Customers");

        // Lookup by phone or name
        app.MapGet("/customers/lookup", async (string term, int? max, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new LookupCustomersQuery(term, max ?? 10), ct)))
            .WithTags("Customers");

        // Customers
        app.MapGet("/customers", async (
                [AsParameters] PageRequest page,
                Guid? groupId,
                string? status,
                [FromServices] IDispatcher dispatcher,
                CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetCustomersPageQuery(page, groupId, status), ct)))
            .WithTags("Customers");

        app.MapGet("/customers/{id:guid}", async (Guid id, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetCustomerQuery(id), ct)))
            .WithTags("Customers");

        app.MapPost("/customers", async (SaveCustomerRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var id = await dispatcher.SendAsync(
                    new SaveCustomerCommand(r.Id, r.Name, r.Phone, r.Phone2, r.Email, r.GroupId, r.Birthday, r.Notes, r.IsBlocked, r.Addresses ?? []),
                    ct);
                return Results.Ok(new { id });
            })
            .WithTags("Customers");

        app.MapPut("/customers/{id:guid}/blocked", async (Guid id, SetCustomerBlockedRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new SetCustomerBlockedCommand(id, r.IsBlocked), ct);
                return Results.NoContent();
            })
            .WithTags("Customers");

        app.MapDelete("/customers/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new DeleteCustomerCommand(id), ct);
                return Results.NoContent();
            })
            .WithTags("Customers");

        return app;
    }
}
