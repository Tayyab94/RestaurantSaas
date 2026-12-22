using Microsoft.JSInterop;
using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Shared.UI.Services;

/// <summary>M12: print (the print dialog, "Save as PDF" gives the PDF) and Excel download of a report shown on screen.</summary>
public sealed class ReportFiles(IJSRuntime js)
{
    private const string ExcelType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Prints the element with this id (its rendered content) in a clean page.</summary>
    public async Task PrintAsync(string elementId, string title) =>
        await js.InvokeVoidAsync("rsReport.print", elementId, title);

    public async Task DownloadExcelAsync(ReportDto report)
    {
        var bytes = ReportWorkbook.Build(report);
        var name = $"{report.Kind}-report_{report.From:yyyy-MM-dd}_{report.To:yyyy-MM-dd}.xlsx";
        await js.InvokeVoidAsync("rsReport.download", name, Convert.ToBase64String(bytes), ExcelType);
    }
}
