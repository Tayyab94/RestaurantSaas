using System.Globalization;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed class RemoteBillingService(RemoteApiClient api) : IBillingService
{
    private const string Root = "api/v1/billing";

    public Task<BillDto> GetBillAsync(Guid orderId, CancellationToken ct = default) =>
        api.GetAsync<BillDto>($"{Root}/orders/{orderId}", ct);

    public Task SetBillingAsync(Guid orderId, bool on, CancellationToken ct = default) =>
        api.PostAsync($"{Root}/orders/{orderId}/billing?on={(on ? "true" : "false")}", null, authenticated: true, ct);

    public Task<BillDto> CreateInvoicesAsync(CreateInvoicesRequest request, CancellationToken ct = default) =>
        api.PostAsync<BillDto>($"{Root}/invoices", request, authenticated: true, ct);

    public Task<BillDto> CancelInvoiceAsync(Guid invoiceId, CancellationToken ct = default) =>
        api.PostAsync<BillDto>($"{Root}/invoices/{invoiceId}/cancel", null, authenticated: true, ct);

    public Task<PayInvoiceResultDto> PayAsync(PayInvoiceRequest request, CancellationToken ct = default) =>
        api.PostAsync<PayInvoiceResultDto>($"{Root}/pay", request, authenticated: true, ct);

    public async Task<PagedResult<InvoiceListItemDto>> GetInvoicesAsync(Guid branchId, DateOnly? date, string? search, int page, int pageSize, CancellationToken ct = default)
    {
        var query = $"branchId={branchId}&page={page}&pageSize={pageSize}";

        if (date is { } day)
        {
            query += $"&date={day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query += $"&search={Uri.EscapeDataString(search)}";
        }

        return await api.GetAsync<PagedResult<InvoiceListItemDto>>($"{Root}/invoices?{query}", ct);
    }
}
