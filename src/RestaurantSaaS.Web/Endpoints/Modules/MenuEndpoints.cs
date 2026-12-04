using Microsoft.AspNetCore.Mvc;
using RestaurantSaaS.Application.Features.Menu;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;

namespace RestaurantSaaS.Web.Endpoints.Modules;

/// <summary>M06 Menu Management. Thin endpoints: the handlers check the permissions.</summary>
public static class MenuEndpoints
{
    public static IEndpointRouteBuilder MapMenuEndpoints(this IEndpointRouteBuilder app)
    {
        // Categories
        app.MapGet("/menu/categories", async ([FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetMenuCategoriesQuery(), ct)))
            .WithTags("Menu");

        app.MapPost("/menu/categories", async (SaveMenuCategoryRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var id = await dispatcher.SendAsync(
                    new SaveMenuCategoryCommand(r.Id, r.ParentId, r.Name, r.NameUrdu, r.Code, r.ColorHex, r.SortOrder, r.IsActive), ct);
                return Results.Ok(new { id });
            })
            .WithTags("Menu");

        app.MapDelete("/menu/categories/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new DeleteMenuCategoryCommand(id), ct);
                return Results.NoContent();
            })
            .WithTags("Menu");

        // Kitchen stations
        app.MapGet("/menu/stations", async ([FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetStationsQuery(), ct)))
            .WithTags("Menu");

        app.MapPost("/menu/stations", async (SaveStationRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var id = await dispatcher.SendAsync(new SaveStationCommand(r.Id, r.BranchId, r.Name, r.NameUrdu, r.SortOrder), ct);
                return Results.Ok(new { id });
            })
            .WithTags("Menu");

        app.MapDelete("/menu/stations/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new DeleteStationCommand(id), ct);
                return Results.NoContent();
            })
            .WithTags("Menu");

        // Items
        app.MapGet("/menu/items", async (
                [AsParameters] PageRequest page,
                Guid? categoryId,
                string? status,
                [FromServices] IDispatcher dispatcher,
                CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetMenuItemsPageQuery(page, categoryId, status), ct)))
            .WithTags("Menu");

        app.MapGet("/menu/items/{id:guid}", async (Guid id, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetMenuItemQuery(id), ct)))
            .WithTags("Menu");

        app.MapPost("/menu/items", async (SaveMenuItemRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var id = await dispatcher.SendAsync(
                    new SaveMenuItemCommand(
                        r.Id, r.Code, r.Name, r.NameUrdu, r.KitchenName, r.KitchenNameUrdu, r.Description, r.CategoryId, r.StationId,
                        r.ItemType, r.BasePrice, r.CostPrice, r.TaxRateId, r.PriceIncludesTax, r.PrepTimeMinutes, r.AllowDiscount,
                        r.IsOpenPrice, r.IsActive, r.ShowOnPos, r.IsFavorite, r.SortOrder, r.ColorHex, r.Variants, r.ModifierGroupIds,
                        r.PriceChangeReason),
                    ct);
                return Results.Ok(new { id });
            })
            .WithTags("Menu");

        app.MapPut("/menu/items/{id:guid}/active", async (Guid id, SetMenuItemActiveRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new SetMenuItemActiveCommand(id, r.IsActive), ct);
                return Results.NoContent();
            })
            .WithTags("Menu");

        app.MapGet("/menu/items/{id:guid}/image", async (Guid id, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(new MenuItemImageDto(await dispatcher.SendAsync(new GetMenuItemImageQuery(id), ct))))
            .WithTags("Menu");

        app.MapPut("/menu/items/{id:guid}/image", async (Guid id, SetMenuItemImageRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new SetMenuItemImageCommand(id, r.DataUri), ct);
                return Results.NoContent();
            })
            .WithTags("Menu");

        app.MapGet("/menu/items/{id:guid}/price-history", async (Guid id, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetPriceHistoryQuery(id), ct)))
            .WithTags("Menu");

        // Modifier groups
        app.MapGet("/menu/modifier-groups", async ([FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetModifierGroupsQuery(), ct)))
            .WithTags("Menu");

        app.MapPost("/menu/modifier-groups", async (SaveModifierGroupRequest r, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var id = await dispatcher.SendAsync(
                    new SaveModifierGroupCommand(r.Id, r.Name, r.MinSelect, r.MaxSelect, r.IsRequired, r.Modifiers), ct);
                return Results.Ok(new { id });
            })
            .WithTags("Menu");

        app.MapDelete("/menu/modifier-groups/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
            {
                await dispatcher.SendAsync(new DeleteModifierGroupCommand(id), ct);
                return Results.NoContent();
            })
            .WithTags("Menu");

        // POS view and sample menu
        app.MapGet("/menu/pos", async ([FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new GetPosMenuQuery(), ct)))
            .WithTags("Menu");

        app.MapPost("/menu/sample", async ([FromServices] IDispatcher dispatcher, CancellationToken ct) =>
                TypedResults.Ok(await dispatcher.SendAsync(new CreateSampleMenuCommand(), ct)))
            .WithTags("Menu");

        return app;
    }
}
