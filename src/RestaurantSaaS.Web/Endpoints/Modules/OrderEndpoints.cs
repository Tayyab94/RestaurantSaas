using Microsoft.AspNetCore.Mvc;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Web.Endpoints.Modules;

/// <summary>M09 Order Taking. Thin endpoints: the handlers check the permissions and the license.</summary>
public static class OrderEndpoints
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        // Fixed paths first, so "open" or "reasons" is never read as an order id.
        app.MapGet("/orders/open", async (Guid branchId, string? status, string? search, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetOpenOrdersQuery(branchId, status, search), ct)))
            .WithTags("Orders");

        app.MapGet("/orders/reasons", async (string type, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetOrderReasonsQuery(type), ct)))
            .WithTags("Orders");

        app.MapGet("/orders/items/{menuItemId:guid}", async (Guid menuItemId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetPosItemDetailQuery(menuItemId), ct)))
            .WithTags("Orders");

        app.MapPost("/orders/discount", async (ApplyDiscountRequest r, IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new ApplyDiscountCommand(r), ct)))
            .WithTags("Orders");

        app.MapPost("/orders/void-item", async (VoidOrderItemRequest r, IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new VoidOrderItemCommand(r), ct)))
            .WithTags("Orders");

        app.MapPost("/orders/cancel", async (CancelOrderRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new CancelOrderCommand(r), ct);
                return Results.NoContent();
            })
            .WithTags("Orders");

        app.MapPost("/orders", async (SaveOrderRequest r, IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new SaveOrderCommand(r), ct)))
            .WithTags("Orders");

        app.MapGet("/orders/{id:guid}", async (Guid id, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetOrderQuery(id), ct)))
            .WithTags("Orders");

        app.MapPost("/orders/{id:guid}/send", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new SendToKitchenCommand(id), ct)))
            .WithTags("Orders");

        app.MapPost("/orders/{id:guid}/hold", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new HoldOrderCommand(id), ct)))
            .WithTags("Orders");

        app.MapPost("/orders/{id:guid}/resume", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new ResumeOrderCommand(id), ct)))
            .WithTags("Orders");

        return app;
    }
}
