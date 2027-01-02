namespace RestaurantSaaS.Contracts.Dtos;

// M15 Shifts, cash and day closing.

public sealed record OpenShiftRequest(Guid BranchId, decimal OpeningCash, string? Notes, Guid ClientRequestId);

public sealed record CashMovementRequest(Guid BranchId, bool IsCashIn, decimal Amount, string Reason, Guid ClientRequestId);

public sealed record CloseShiftRequest(Guid ShiftId, decimal CountedCash, string? Notes);

public sealed record CashMovementDto(DateTime At, bool IsCashIn, decimal Amount, string Reason, string By);

public sealed record ShiftDto(
    Guid Id, string ShiftNumber, string CashierName, DateOnly BusinessDate, DateTime OpenedAt, DateTime? ClosedAt, bool IsOpen,
    decimal OpeningCash, decimal CashSales, decimal CashIn, decimal CashOut, decimal ExpectedCash,
    decimal? CountedCash, decimal? Difference, IReadOnlyList<CashMovementDto> Movements);

/// <summary>Mine is the open shift of the signed-in user. OpenShifts is filled only for users who may close the day.</summary>
public sealed record ShiftOverviewDto(bool UsesShifts, int DecimalPlaces, ShiftDto? Mine, IReadOnlyList<ShiftDto> OpenShifts, IReadOnlyList<ShiftDto> Recent);

/// <summary>Status is NotClosed, Closed or Reopened. Blockers must be empty before the day can be closed.</summary>
public sealed record DayCloseDto(
    DateOnly BusinessDate, DateOnly Today, string Status, string? ZReportNumber, int CutoffHour,
    IReadOnlyList<string> Blockers, ReportDto Report);

public sealed record ReopenDayRequest(Guid BranchId, DateOnly BusinessDate, string Reason);
