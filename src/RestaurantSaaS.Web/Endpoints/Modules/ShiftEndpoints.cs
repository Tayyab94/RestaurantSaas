using Microsoft.AspNetCore.Mvc;
using RestaurantSaaS.Application.Features.Cash;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Web.Endpoints.Modules;

/// <summary>M15 Shifts and day closing. Thin endpoints: the handlers check the permissions.</summary>
public static class ShiftEndpoints
{
    public static IEndpointRouteBuilder MapShiftEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/cash").WithTags("Cash");

        group.MapGet("/shifts", async (Guid branchId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetShiftOverviewQuery(branchId), ct)));

        group.MapPost("/shifts", async (OpenShiftRequest r, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
        {
            await dispatcher.SendAsync(new OpenShiftCommand(r), ct);
            return Results.NoContent();
        });

        group.MapPost("/use-shifts", async (bool enabled, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
        {
            await dispatcher.SendAsync(new SetUseShiftsCommand(enabled), ct);
            return Results.NoContent();
        });

        group.MapPost("/movements", async (CashMovementRequest r, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
        {
            await dispatcher.SendAsync(new AddCashMovementCommand(r), ct);
            return Results.NoContent();
        });

        group.MapPost("/shifts/close", async (CloseShiftRequest r, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new CloseShiftCommand(r), ct)));

        group.MapPost("/shifts/close-for-cashier", async (CloseShiftRequest r, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new CloseCashierShiftCommand(r), ct)));

        group.MapGet("/day", async (Guid branchId, DateOnly? date, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetDayCloseQuery(branchId, date), ct)));

        group.MapPost("/day/close", async (Guid branchId, DateOnly date, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new CloseDayCommand(branchId, date), ct)));

        group.MapPost("/day/reopen", async (ReopenDayRequest r, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new ReopenDayCommand(r), ct)));

        group.MapPost("/day/cutoff", async (int hour, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
        {
            await dispatcher.SendAsync(new SetDayCutoffCommand(hour), ct);
            return Results.NoContent();
        });

        return app;
    }
}
