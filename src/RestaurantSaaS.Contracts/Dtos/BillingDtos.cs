namespace RestaurantSaaS.Contracts.Dtos;

// M11 Billing and Payments.

/// <summary>A line on a bill. OrderItemId is empty for a share of an equal split.</summary>
public sealed record BillLineDto(Guid? OrderItemId, string ItemName, string? VariantName, decimal Quantity, decimal Amount);

public sealed record BillPaymentDto(
    string MethodName, string MethodType, decimal Amount, decimal? Tendered, decimal? Change, string? ReferenceNo, DateTime PaidAt);

public sealed record InvoiceDto(
    Guid Id,
    string InvoiceNumber,
    string Status,
    string? SplitLabel,
    decimal SubTotal,
    decimal DiscountAmount,
    decimal ServiceCharge,
    decimal TaxAmount,
    decimal RoundOff,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal BalanceAmount,
    DateTime IssuedAt,
    int PrintCount,
    IReadOnlyList<BillLineDto> Lines,
    IReadOnlyList<BillPaymentDto> Payments);

public sealed record BillMethodDto(Guid Id, string Name, string MethodType, bool RequiresReference);

/// <summary>
/// The bill of one order. UnbilledLines are the lines that are not on any invoice yet.
/// Invoices are the invoices already made (an unpaid one can be paid or cancelled).
/// </summary>
public sealed record BillDto(
    Guid OrderId,
    Guid BranchId,
    string OrderNumber,
    string OrderStatus,
    string OrderType,
    string? TableLabel,
    string? CustomerName,
    string CurrencyCode,
    int DecimalPlaces,
    decimal SubTotal,
    decimal DiscountAmount,
    decimal ServiceCharge,
    decimal TaxAmount,
    decimal RoundOff,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal BalanceAmount,
    IReadOnlyList<BillLineDto> UnbilledLines,
    IReadOnlyList<InvoiceDto> Invoices,
    IReadOnlyList<BillMethodDto> Methods,
    bool CanSplitEqual);

/// <summary>Mode is Items (the lines in OrderItemIds) or Equal (Parts equal shares, 2 to 10).</summary>
public sealed record CreateInvoicesRequest(
    Guid OrderId, Guid ClientRequestId, string Mode, IReadOnlyList<Guid>? OrderItemIds, int? Parts);

/// <summary>Amount is what the customer hands over with this method. For cash it can be more than the amount due.</summary>
public sealed record PaymentLineRequest(Guid PaymentMethodId, decimal Amount, string? ReferenceNo);

public sealed record PayInvoiceRequest(Guid InvoiceId, Guid ClientRequestId, IReadOnlyList<PaymentLineRequest> Lines);

public sealed record PayInvoiceResultDto(BillDto Bill, Guid InvoiceId, decimal Applied, decimal Change, bool OrderCompleted);

public sealed record InvoiceListItemDto(
    Guid Id,
    string InvoiceNumber,
    Guid? OrderId,
    string? OrderNumber,
    string Status,
    string? SplitLabel,
    decimal TotalAmount,
    decimal PaidAmount,
    string CurrencyCode,
    DateTime IssuedAt,
    int PrintCount);
