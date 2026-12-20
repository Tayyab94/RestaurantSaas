using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>Printers, slip content and the print log (M10).</summary>
public interface IPrintService
{
    Task<IReadOnlyList<PrinterDto>> GetPrintersAsync(Guid branchId, CancellationToken ct = default);

    Task<Guid> SavePrinterAsync(SavePrinterRequest request, CancellationToken ct = default);

    Task DeletePrinterAsync(Guid id, CancellationToken ct = default);

    Task<PrintDocumentDto> GetTestSlipAsync(Guid printerId, CancellationToken ct = default);

    Task<IReadOnlyList<OrderTicketDto>> GetTicketsAsync(Guid orderId, CancellationToken ct = default);

    Task<PrintDocumentDto> GetKotAsync(Guid ticketId, CancellationToken ct = default);

    /// <summary>Cancel slips of one voided line (orderItemId) or of a cancelled order.</summary>
    Task<IReadOnlyList<PrintDocumentDto>> GetCancelSlipsAsync(Guid orderId, Guid? orderItemId, CancellationToken ct = default);

    Task<PrintDocumentDto> GetBillAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>The receipt of an invoice (M11). It is marked DUPLICATE when it was printed before.</summary>
    Task<PrintDocumentDto> GetInvoiceAsync(Guid invoiceId, CancellationToken ct = default);

    Task LogAsync(LogPrintRequest request, CancellationToken ct = default);
}
