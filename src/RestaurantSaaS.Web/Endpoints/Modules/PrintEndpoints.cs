using Microsoft.AspNetCore.Mvc;
using RestaurantSaaS.Application.Features.Printing;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Web.Endpoints.Modules;

/// <summary>M10 Printing. The API gives slip content; the device that prints sends it to the printer.</summary>
public static class PrintEndpoints
{
    public static IEndpointRouteBuilder MapPrintEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/printing").WithTags("Printing");

        group.MapGet("/printers", async (Guid branchId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetPrintersQuery(branchId), ct)));

        group.MapPost("/printers", async (SavePrinterRequest r, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new SavePrinterCommand(r), ct)));

        group.MapDelete("/printers/{id:guid}", async (Guid id, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
        {
            await dispatcher.SendAsync(new DeletePrinterCommand(id), ct);
            return Results.NoContent();
        });

        group.MapGet("/printers/{id:guid}/test", async (Guid id, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetTestSlipQuery(id), ct)));

        group.MapGet("/orders/{orderId:guid}/tickets", async (Guid orderId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetOrderTicketsQuery(orderId), ct)));

        group.MapGet("/orders/{orderId:guid}/bill", async (Guid orderId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetBillSlipQuery(orderId), ct)));

        group.MapGet("/invoices/{id:guid}", async (Guid id, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetInvoiceSlipQuery(id), ct)));

        group.MapGet("/orders/{orderId:guid}/cancel-slips", async (Guid orderId, Guid? orderItemId, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetCancelSlipsQuery(orderId, orderItemId), ct)));

        group.MapGet("/tickets/{id:guid}", async (Guid id, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetKotSlipQuery(id), ct)));

        group.MapPost("/log", async (LogPrintRequest r, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
        {
            await dispatcher.SendAsync(new LogPrintCommand(r), ct);
            return Results.NoContent();
        });

        return app;
    }
}
