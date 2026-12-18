using Microsoft.JSInterop;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services;

/// <summary>
/// Prints a slip: the browser draws it as a picture (so Urdu is correct), then it goes to the thermal
/// printer as ESC/POS, or to the print dialog (also used to save a PDF). Every try is logged.
/// </summary>
public sealed class SlipPrinter(IPrintService printing, IPrinterTransport transport, IJSRuntime js)
{
    /// <summary>The printer for a document type, or null when only the print dialog can be used.</summary>
    public async Task<PrinterDto?> FindAsync(Guid branchId, string documentType, CancellationToken ct = default)
    {
        var printers = (await printing.GetPrintersAsync(branchId, ct))
            .Where(p => p.ConnectionType != "Browser")
            .OrderByDescending(p => p.IsDefault)
            .ToList();

        var wanted = documentType == "Kot" ? "Kot" : "Receipt";

        // A small shop has one printer: the kitchen ticket then comes out of the receipt printer.
        return printers.FirstOrDefault(p => p.PrinterType == wanted)
            ?? (wanted == "Kot" ? printers.FirstOrDefault(p => p.PrinterType == "Receipt") : null);
    }

    /// <summary>printer = null opens the print dialog. printerId of the log follows the printer used.</summary>
    public async Task PrintAsync(PrintDocumentDto document, PrinterDto? printer, string? reason = null, CancellationToken ct = default)
    {
        try
        {
            if (printer is null || printer.ConnectionType == "Browser")
            {
                await js.InvokeVoidAsync("rsPrint.dialog", ct, document.Slip, 576);
                await LogAsync(document, printer, "Browser", reason, ct);
                return;
            }

            var width = printer.PaperWidthMm == 58 ? 384 : 576;
            var reference = await js.InvokeAsync<IJSStreamReference>("rsPrint.raster", ct, document.Slip, width);

            await using var stream = await reference.OpenReadStreamAsync(8_000_000, ct);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);

            await transport.SendAsync(printer, EscPos(buffer.ToArray(), width), ct);
            await LogAsync(document, printer, "Printed", reason, ct);
        }
        catch (ServiceException ex) when (ex.Code == "print_failed")
        {
            await LogAsync(document, printer, "Failed", reason, ct);
            throw;
        }
        catch (JSException)
        {
            throw new ServiceException("print_failed", "The slip could not be prepared. Reload the screen and try again.");
        }
    }

    private Task LogAsync(PrintDocumentDto d, PrinterDto? printer, string status, string? reason, CancellationToken ct) =>
        printing.LogAsync(
            new LogPrintRequest(d.BranchId, d.DocumentType, d.DocumentId, printer?.Id, status, d.IsReprint, d.IsCancelSlip, reason), ct);

    // Raster image (GS v 0) in small bands, because many printers have a small buffer; then feed and cut.
    private static byte[] EscPos(byte[] pixels, int width)
    {
        var bytesPerRow = width / 8;
        var rows = pixels.Length / bytesPerRow;
        var data = new List<byte>(pixels.Length + 256) { 0x1B, 0x40 };

        for (var top = 0; top < rows; top += 128)
        {
            var height = Math.Min(128, rows - top);
            data.AddRange([0x1D, 0x76, 0x30, 0x00, (byte)bytesPerRow, 0x00, (byte)height, 0x00]);
            data.AddRange(pixels.AsSpan(top * bytesPerRow, height * bytesPerRow));
        }

        data.AddRange([0x1B, 0x64, 0x04, 0x1D, 0x56, 0x42, 0x00]);
        return [.. data];
    }
}
