namespace RestaurantSaaS.Contracts.Dtos;

// M12 Basic Reports. Every report is one small table, so the screen, the print and the Excel file share one shape.

/// <summary>The report names the API understands.</summary>
public static class ReportKinds
{
    public const string Daily = "daily";
    public const string Monthly = "monthly";
    public const string Items = "items";
    public const string Categories = "categories";
    public const string Payments = "payments";
    public const string Waiters = "waiters";
    public const string Tax = "tax";

    public static readonly IReadOnlyList<string> All = [Daily, Monthly, Items, Categories, Payments, Waiters, Tax];
}

/// <summary>Format is one of: text, money, qty, count, percent.</summary>
public sealed record ReportColumnDto(string Header, string Format, bool HasTotal);

/// <summary>A text cell has Text; a number cell has Number. Both empty means an empty cell.</summary>
public sealed record ReportCellDto(string? Text, decimal? Number);

public sealed record ReportRowDto(IReadOnlyList<ReportCellDto> Cells);

/// <summary>Proof that the report agrees with the invoices: the same figure taken straight from the invoices.</summary>
public sealed record ReportCheckDto(string Label, decimal ReportValue, decimal InvoiceValue, bool Matches);

public sealed record ReportDto(
    string Kind,
    string Title,
    DateOnly From,
    DateOnly To,
    string Scope,
    string Currency,
    int DecimalPlaces,
    IReadOnlyList<ReportColumnDto> Columns,
    IReadOnlyList<ReportRowDto> Rows,
    ReportRowDto? Totals,
    ReportCheckDto Check,
    IReadOnlyList<string> Notes);
