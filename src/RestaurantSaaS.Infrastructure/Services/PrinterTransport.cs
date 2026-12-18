using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Infrastructure.Services;

public static class PrinterTransportRegistration
{
    /// <summary>enabled = false on a cloud server: it must not open connections to addresses typed by a business.</summary>
    public static IServiceCollection AddPrinterTransport(this IServiceCollection services, bool enabled)
    {
        services.AddSingleton<IPrinterTransport>(new PrinterTransport(enabled));
        return services;
    }
}

internal sealed class PrinterTransport(bool enabled) : IPrinterTransport
{
    private const int DefaultPort = 9100;

    public async Task SendAsync(PrinterDto printer, byte[] data, CancellationToken ct = default)
    {
        if (!enabled)
        {
            throw Failed("This server cannot reach your printer. Use Print / PDF.");
        }

        try
        {
            if (printer.ConnectionType == "Network")
            {
                await SendNetworkAsync(printer, data, ct);
            }
            else if (printer.ConnectionType == "Usb" && OperatingSystem.IsWindows())
            {
                var name = printer.Address ?? string.Empty;
                await Task.Run(() => WindowsRawPrinter.Send(name, data), ct);
            }
            else
            {
                throw Failed("This device cannot print to this kind of printer.");
            }
        }
        catch (Exception ex) when (ex is SocketException or IOException or Win32Exception or OperationCanceledException)
        {
            throw Failed($"Could not print on \"{printer.Name}\". Check that it is on and connected. ({ex.Message})");
        }
    }

    private static async Task SendNetworkAsync(PrinterDto printer, byte[] data, CancellationToken ct)
    {
        if (!IPAddress.TryParse(printer.Address, out var ip) || !IsLocal(ip))
        {
            throw Failed("The printer address must be a local network IP address, for example 192.168.1.50.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));

        using var client = new TcpClient(ip.AddressFamily);
        await client.ConnectAsync(ip, printer.Port ?? DefaultPort, timeout.Token);

        await using var stream = client.GetStream();
        await stream.WriteAsync(data, timeout.Token);
        await stream.FlushAsync(timeout.Token);
    }

    private static bool IsLocal(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        if (ip.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }

    private static ServiceException Failed(string message) => new("print_failed", message);
}

/// <summary>Sends bytes unchanged to an installed Windows printer (USB thermal printers).</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsRawPrinter
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfo
    {
        [MarshalAs(UnmanagedType.LPWStr)]
        public string Name;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? OutputFile;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string DataType;
    }

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string name, out IntPtr printer, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr printer);

    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int StartDocPrinter(IntPtr printer, int level, ref DocInfo info);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr printer, byte[] data, int count, out int written);

    public static void Send(string printerName, byte[] data)
    {
        if (!OpenPrinter(printerName, out var printer, IntPtr.Zero))
        {
            throw new Win32Exception();
        }

        try
        {
            var info = new DocInfo { Name = "RestoPOS slip", DataType = "RAW" };

            if (StartDocPrinter(printer, 1, ref info) == 0)
            {
                throw new Win32Exception();
            }

            try
            {
                if (!StartPagePrinter(printer) || !WritePrinter(printer, data, data.Length, out var written) || written != data.Length)
                {
                    throw new Win32Exception();
                }

                EndPagePrinter(printer);
            }
            finally
            {
                EndDocPrinter(printer);
            }
        }
        finally
        {
            ClosePrinter(printer);
        }
    }
}
