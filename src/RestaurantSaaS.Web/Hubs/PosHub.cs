using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Web.Hubs;

/// <summary>What the server can push to clients (kitchen, counter, waiters).</summary>
public interface IPosHubClient
{
    Task NotificationReceived(NotificationDto notification);
}

public static class HubGroups
{
    public static string User(Guid tenantId, Guid userId) => $"t:{tenantId:N}:user:{userId:N}";
}

/// <summary>
/// Real-time hub. Only signed-in users can connect. Each connection joins the group of its own user, taken from
/// the token, so a client can never ask for the messages of someone else.
/// </summary>
[Authorize]
public sealed class PosHub(ILicenseGate licenseGate) : Hub<IPosHubClient>
{
    public override async Task OnConnectedAsync()
    {
        try
        {
            await licenseGate.EnsureCanSellAsync(Context.ConnectionAborted);
        }
        catch (RestaurantSaaS.Application.Common.Exceptions.LicenseException ex)
        {
            throw new HubException(ex.Message);
        }

        if (Guid.TryParse(Context.User?.FindFirst("tenant_id")?.Value, out var tenantId)
            && Guid.TryParse(Context.User?.FindFirst("sub")?.Value, out var userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, HubGroups.User(tenantId, userId), Context.ConnectionAborted);
        }

        await base.OnConnectedAsync();
    }
}
