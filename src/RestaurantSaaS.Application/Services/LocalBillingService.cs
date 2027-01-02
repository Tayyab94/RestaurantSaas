using RestaurantSaaS.Application.Features.Billing;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

internal sealed class LocalBillingService(LocalExecutor executor) : IBillingService
{
    public Task<BillDto> GetBillAsync(Guid orderId, CancellationToken ct = default) =>
        executor.SendAsync(new GetBillQuery(orderId), ct);

    public async Task SetBillingAsync(Guid orderId, bool on, CancellationToken ct = default) =>
        await executor.SendAsync(new SetBillingCommand(orderId, on), ct);

    public Task<BillDto> CreateInvoicesAsync(CreateInvoicesRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new CreateInvoicesCommand(request), ct);

    public Task<BillDto> CancelInvoiceAsync(Guid invoiceId, CancellationToken ct = default) =>
        executor.SendAsync(new CancelInvoiceCommand(invoiceId), ct);

    public Task<PayInvoiceResultDto> PayAsync(PayInvoiceRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new PayInvoiceCommand(request), ct);

    public Task<PagedResult<InvoiceListItemDto>> GetInvoicesAsync(Guid branchId, DateOnly? date, string? search, int page, int pageSize, CancellationToken ct = default) =>
        executor.SendAsync(new GetInvoiceListQuery(branchId, date, search, page, pageSize), ct);
}
