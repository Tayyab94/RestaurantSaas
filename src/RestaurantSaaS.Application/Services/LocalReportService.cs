using RestaurantSaaS.Application.Features.Reports;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

internal sealed class LocalReportService(LocalExecutor executor) : IReportService
{
    public Task<ReportDto> GetReportAsync(string kind, Guid? branchId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        executor.SendAsync(new GetReportQuery(kind, branchId, from, to), ct);
}
