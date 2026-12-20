using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed class RemotePrintService(RemoteApiClient api) : IPrintService
{
    private const string Root = "api/v1/printing";

    public async Task<IReadOnlyList<PrinterDto>> GetPrintersAsync(Guid branchId, CancellationToken ct = default) =>
        await api.GetAsync<List<PrinterDto>>($"{Root}/printers?branchId={branchId}", ct);

    public Task<Guid> SavePrinterAsync(SavePrinterRequest request, CancellationToken ct = default) =>
        api.PostAsync<Guid>($"{Root}/printers", request, authenticated: true, ct);

    public Task DeletePrinterAsync(Guid id, CancellationToken ct = default) =>
        api.DeleteAsync($"{Root}/printers/{id}", ct);

    public Task<PrintDocumentDto> GetTestSlipAsync(Guid printerId, CancellationToken ct = default) =>
        api.GetAsync<PrintDocumentDto>($"{Root}/printers/{printerId}/test", ct);

    public async Task<IReadOnlyList<OrderTicketDto>> GetTicketsAsync(Guid orderId, CancellationToken ct = default) =>
        await api.GetAsync<List<OrderTicketDto>>($"{Root}/orders/{orderId}/tickets", ct);

    public Task<PrintDocumentDto> GetKotAsync(Guid ticketId, CancellationToken ct = default) =>
        api.GetAsync<PrintDocumentDto>($"{Root}/tickets/{ticketId}", ct);

    public async Task<IReadOnlyList<PrintDocumentDto>> GetCancelSlipsAsync(Guid orderId, Guid? orderItemId, CancellationToken ct = default) =>
        await api.GetAsync<List<PrintDocumentDto>>(
            $"{Root}/orders/{orderId}/cancel-slips{(orderItemId is null ? "" : "?orderItemId=" + orderItemId)}", ct);

    public Task<PrintDocumentDto> GetBillAsync(Guid orderId, CancellationToken ct = default) =>
        api.GetAsync<PrintDocumentDto>($"{Root}/orders/{orderId}/bill", ct);

    public Task<PrintDocumentDto> GetInvoiceAsync(Guid invoiceId, CancellationToken ct = default) =>
        api.GetAsync<PrintDocumentDto>($"{Root}/invoices/{invoiceId}", ct);

    public Task LogAsync(LogPrintRequest request, CancellationToken ct = default) =>
        api.PostAsync($"{Root}/log", request, authenticated: true, ct);
}
