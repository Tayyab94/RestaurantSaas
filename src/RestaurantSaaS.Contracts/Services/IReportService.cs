using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>M12 Basic Reports. <c>branchId</c> null means all branches.</summary>
public interface IReportService
{
    Task<ReportDto> GetReportAsync(string kind, Guid? branchId, DateOnly from, DateOnly to, CancellationToken ct = default);
}
