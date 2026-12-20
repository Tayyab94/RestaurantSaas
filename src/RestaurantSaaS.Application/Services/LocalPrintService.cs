using RestaurantSaaS.Application.Features.Printing;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

internal sealed class LocalPrintService(LocalExecutor executor) : IPrintService
{
    public Task<IReadOnlyList<PrinterDto>> GetPrintersAsync(Guid branchId, CancellationToken ct = default) =>
        executor.SendAsync(new GetPrintersQuery(branchId), ct);

    public Task<Guid> SavePrinterAsync(SavePrinterRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new SavePrinterCommand(request), ct);

    public async Task DeletePrinterAsync(Guid id, CancellationToken ct = default) =>
        await executor.SendAsync(new DeletePrinterCommand(id), ct);

    public Task<PrintDocumentDto> GetTestSlipAsync(Guid printerId, CancellationToken ct = default) =>
        executor.SendAsync(new GetTestSlipQuery(printerId), ct);

    public Task<IReadOnlyList<OrderTicketDto>> GetTicketsAsync(Guid orderId, CancellationToken ct = default) =>
        executor.SendAsync(new GetOrderTicketsQuery(orderId), ct);

    public Task<PrintDocumentDto> GetKotAsync(Guid ticketId, CancellationToken ct = default) =>
        executor.SendAsync(new GetKotSlipQuery(ticketId), ct);

    public Task<IReadOnlyList<PrintDocumentDto>> GetCancelSlipsAsync(Guid orderId, Guid? orderItemId, CancellationToken ct = default) =>
        executor.SendAsync(new GetCancelSlipsQuery(orderId, orderItemId), ct);

    public Task<PrintDocumentDto> GetBillAsync(Guid orderId, CancellationToken ct = default) =>
        executor.SendAsync(new GetBillSlipQuery(orderId), ct);

    public Task<PrintDocumentDto> GetInvoiceAsync(Guid invoiceId, CancellationToken ct = default) =>
        executor.SendAsync(new GetInvoiceSlipQuery(invoiceId), ct);

    public async Task LogAsync(LogPrintRequest request, CancellationToken ct = default) =>
        await executor.SendAsync(new LogPrintCommand(request), ct);
}
