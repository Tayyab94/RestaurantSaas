using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>Billing and payments (M11): the bill of an order, split into invoices, payment and the invoice list.</summary>
public interface IBillingService
{
    Task<BillDto> GetBillAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>On: the tables of the order turn to Billing. Off: back to Occupied (only while nothing is invoiced).</summary>
    Task SetBillingAsync(Guid orderId, bool on, CancellationToken ct = default);

    Task<BillDto> CreateInvoicesAsync(CreateInvoicesRequest request, CancellationToken ct = default);

    /// <summary>Cancels an invoice that has no payment, so its lines can be billed again.</summary>
    Task<BillDto> CancelInvoiceAsync(Guid invoiceId, CancellationToken ct = default);

    Task<PayInvoiceResultDto> PayAsync(PayInvoiceRequest request, CancellationToken ct = default);

    Task<PagedResult<InvoiceListItemDto>> GetInvoicesAsync(Guid branchId, DateOnly? date, string? search, int page, int pageSize, CancellationToken ct = default);
}
