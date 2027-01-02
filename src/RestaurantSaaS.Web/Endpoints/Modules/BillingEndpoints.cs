using Microsoft.AspNetCore.Mvc;
using RestaurantSaaS.Application.Features.Billing;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Web.Endpoints.Modules;

/// <summary>M11 Billing and Payments. Thin endpoints: the handlers check the permissions and the license.</summary>
public static class BillingEndpoints
{
    public static IEndpointRouteBuilder MapBillingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/billing").WithTags("Billing");

        group.MapGet("/orders/{orderId:guid}", async (Guid orderId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetBillQuery(orderId), ct)));

        group.MapPost("/orders/{orderId:guid}/billing", async (Guid orderId, bool on, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
        {
            await dispatcher.SendAsync(new SetBillingCommand(orderId, on), ct);
            return Results.NoContent();
        });

        group.MapPost("/invoices", async (CreateInvoicesRequest r, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new CreateInvoicesCommand(r), ct)));

        group.MapPost("/invoices/{id:guid}/cancel", async (Guid id, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new CancelInvoiceCommand(id), ct)));

        group.MapPost("/pay", async (PayInvoiceRequest r, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new PayInvoiceCommand(r), ct)));

        group.MapGet("/invoices", async (Guid branchId, DateOnly? date, string? search, int? page, int? pageSize, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetInvoiceListQuery(branchId, date, search, page ?? 1, pageSize ?? 50), ct)));

        return app;
    }
}
