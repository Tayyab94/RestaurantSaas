using Microsoft.AspNetCore.Mvc;
using RestaurantSaaS.Application.Features.Tables;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Web.Endpoints.Modules;

/// <summary>M07 Tables and Floors. Thin endpoints: the handlers check the permissions.</summary>
public static class TableEndpoints
{
    public static IEndpointRouteBuilder MapTableEndpoints(this IEndpointRouteBuilder app)
    {
        // Floors
        app.MapGet("/tables/floors", async (Guid? branchId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetFloorsQuery(branchId), ct)))
            .WithTags("Tables");

        app.MapPost("/tables/floors", async (SaveFloorRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var id = await dispatcher.SendAsync(new SaveFloorCommand(r.Id, r.BranchId, r.Name, r.SortOrder, r.IsActive), ct);
                return Results.Ok(new { id });
            })
            .WithTags("Tables");

        app.MapDelete("/tables/floors/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new DeleteFloorCommand(id), ct);
                return Results.NoContent();
            })
            .WithTags("Tables");

        // Floor map
        app.MapGet("/tables/map", async (Guid branchId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetFloorMapQuery(branchId), ct)))
            .WithTags("Tables");

        // Tables
        app.MapGet("/tables", async (Guid? branchId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetTablesQuery(branchId), ct)))
            .WithTags("Tables");

        app.MapPost("/tables", async (SaveTableRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var id = await dispatcher.SendAsync(
                    new SaveTableCommand(r.Id, r.BranchId, r.FloorId, r.TableNumber, r.Name, r.Capacity, r.Shape), ct);
                return Results.Ok(new { id });
            })
            .WithTags("Tables");

        app.MapPost("/tables/bulk", async (AddTablesRequest r, IDispatcher dispatcher, CancellationToken ct) =>
                Results.Ok(await dispatcher.SendAsync(
                    new AddTablesCommand(r.BranchId, r.FloorId, r.Prefix, r.From, r.Count, r.Capacity, r.Shape), ct)))
            .WithTags("Tables");

        app.MapPut("/tables/{id:guid}/status", async (Guid id, SetTableStatusRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new SetTableStatusCommand(id, r.Status, r.IsTest), ct);
                return Results.NoContent();
            })
            .WithTags("Tables");

        app.MapDelete("/tables/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new DeleteTableCommand(id), ct);
                return Results.NoContent();
            })
            .WithTags("Tables");

        return app;
    }
}
