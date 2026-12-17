using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.ChromecastSessions;

/// <summary>Notices when a Chromecast asks Jellyfin for video. It never changes a request or its answer.</summary>
public class CastFilter(CastTracker tracker) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var cast = Read(context);
        if (cast is null)
        {
            await next().ConfigureAwait(false);
            return;
        }

        tracker.Begin(cast);
        try
        {
            await next().ConfigureAwait(false);
        }
        finally
        {
            tracker.End(cast.DeviceId);
        }
    }

    private static Cast? Read(ResourceExecutingContext context)
    {
        var request = context.HttpContext.Request;
        var controller = context.RouteData.Values["controller"] as string;
        if (controller is not ("DynamicHls" or "Videos")
            || !request.Headers.UserAgent.ToString().Contains("CrKey/", StringComparison.Ordinal)
            || !Guid.TryParse(context.RouteData.Values["itemId"] as string, out var itemId))
        {
            return null;
        }

        var address = context.HttpContext.Connection.RemoteIpAddress;
        var remote = (address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address)?.ToString() ?? string.Empty;
        var deviceId = request.Query["DeviceId"].ToString();
        _ = Guid.TryParse(request.Query["MediaSourceId"], out var mediaSourceId);
        _ = Guid.TryParse(context.HttpContext.User.FindFirstValue("Jellyfin-UserId"), out var userId);
        long? position = long.TryParse(request.Query["runtimeTicks"], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) ? ticks : null;
        return new Cast(deviceId.Length > 0 ? deviceId : "chromecast-" + remote, itemId, mediaSourceId, userId, remote, controller == "DynamicHls", position, default, 0);
    }
}
