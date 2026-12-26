using Microsoft.AspNetCore.Mvc;
using RestaurantSaaS.Application.Features.Kitchen;
using RestaurantSaaS.Application.Features.Notifications;
using RestaurantSaaS.Application.Messaging;

namespace RestaurantSaaS.Web.Endpoints.Modules;

/// <summary>M13 Live notifications and the small kitchen list. Thin endpoints: the handlers check the permissions.</summary>
public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/notifications/unread", async ([FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetUnreadNotificationsQuery(), ct)))
            .WithTags("Notifications");

        app.MapPost("/notifications/{id:guid}/read", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new MarkNotificationsReadCommand(id), ct);
                return Results.NoContent();
            })
            .WithTags("Notifications");

        app.MapPost("/notifications/read-all", async (IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new MarkNotificationsReadCommand(null), ct);
                return Results.NoContent();
            })
            .WithTags("Notifications");

        app.MapGet("/kitchen/tickets", async (Guid branchId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetKitchenTicketsQuery(branchId), ct)))
            .WithTags("Kitchen");

        app.MapPost("/kitchen/tickets/{id:guid}/ready", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new MarkTicketReadyCommand(id), ct);
                return Results.NoContent();
            })
            .WithTags("Kitchen");

        return app;
    }
}
