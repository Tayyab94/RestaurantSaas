using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>
/// Sends raw ESC/POS bytes from the machine that runs the screens: the desktop PC, or the web server
/// (on-premise). It is registered by the host, never called over HTTP.
/// </summary>
public interface IPrinterTransport
{
    /// <summary>Throws ServiceException("print_failed") when the printer cannot be reached.</summary>
    Task SendAsync(PrinterDto printer, byte[] data, CancellationToken ct = default);
}
