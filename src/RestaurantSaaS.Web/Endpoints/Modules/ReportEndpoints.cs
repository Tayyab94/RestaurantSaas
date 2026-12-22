using Microsoft.AspNetCore.Mvc;
using RestaurantSaaS.Application.Features.Reports;
using RestaurantSaaS.Application.Messaging;

namespace RestaurantSaaS.Web.Endpoints.Modules;

/// <summary>M12 Basic Reports. Thin endpoint: the handler checks the permission (Report.View).</summary>
public static class ReportEndpoints
{
    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/reports").WithTags("Reports");

        group.MapGet("/{kind}", async (string kind, Guid? branchId, DateOnly from, DateOnly to, [FromServices] IDispatcher dispatcher, CancellationToken ct) =>
            TypedResults.Ok(await dispatcher.SendAsync(new GetReportQuery(kind, branchId, from, to), ct)));

        return app;
    }
}
