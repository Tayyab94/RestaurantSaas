namespace RestaurantSaaS.Contracts.Dtos;

// M10 KOT and Invoice Printing.

public sealed record PrinterDto(
    Guid Id, Guid BranchId, string Name, string PrinterType, string ConnectionType,
    string? Address, int? Port, int PaperWidthMm, bool IsDefault);

public sealed record SavePrinterRequest(
    Guid? Id, Guid BranchId, string Name, string PrinterType, string ConnectionType,
    string? Address, int? Port, int PaperWidthMm, bool IsDefault);

/// <summary>
/// One row of a slip. Kind: "text", "rule" (Text = solid, dash or double), "image" (Text is a data URI),
/// "banner" (white text on black), "box" (framed Text and Right) or "space". Size is in printer dots.
/// Lead is a small first column, used for the quantity.
/// </summary>
public sealed record SlipLineDto(
    string Kind, string Text, string? Right, int Size, bool Bold, bool Center, int Indent, string? Lead = null);

public sealed record SlipDto(bool RightToLeft, IReadOnlyList<SlipLineDto> Lines);

/// <summary>A slip ready to print. DocumentType is Kot, Invoice or Report (test page).</summary>
public sealed record PrintDocumentDto(
    string DocumentType, Guid DocumentId, Guid BranchId, bool IsReprint, bool IsCancelSlip, SlipDto Slip);

public sealed record OrderTicketDto(Guid Id, string TicketNumber, DateTime SentAt, int ItemCount, bool Printed, bool Cancelled);

/// <summary>Status is Printed, Browser (print dialog or PDF) or Failed.</summary>
public sealed record LogPrintRequest(
    Guid BranchId, string DocumentType, Guid DocumentId, Guid? PrinterId, string Status,
    bool IsReprint, bool IsCancelSlip, string? Reason);
