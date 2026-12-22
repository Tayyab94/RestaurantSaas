using System.Globalization;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed class RemoteReportService(RemoteApiClient api) : IReportService
{
    public Task<ReportDto> GetReportAsync(string kind, Guid? branchId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var query = $"from={from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}&to={to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

        if (branchId is { } branch)
        {
            query += $"&branchId={branch}";
        }

        return api.GetAsync<ReportDto>($"api/v1/reports/{Uri.EscapeDataString(kind)}?{query}", ct);
    }
}
