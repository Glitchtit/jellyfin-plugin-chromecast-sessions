using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ChromecastSessions;

/// <summary>
/// Keeps a Jellyfin session for every Chromecast that plays without anyone reporting it, so the dashboard lists it.
/// Fills in the session directly instead of reporting playback: that would also change watch history and reach plugins such as Trakt.
/// </summary>
public class CastSessions(
    CastTracker tracker,
    ISessionManager sessions,
    ILibraryManager library,
    IUserManager users,
    IDtoService dtos,
    ILogger<CastSessions> logger) : BackgroundService
{
    internal const string Client = "Chromecast";

    // Jellyfin refreshes open dashboards when a session was last active more than 10 seconds ago.
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    public async Task SyncAsync()
    {
        foreach (var cast in tracker.All)
        {
            var mine = sessions.Sessions.FirstOrDefault(s => s.Client == Client && Same(s.DeviceId, cast.DeviceId) && s.UserId == cast.UserId);
            var gone = tracker.State(cast) == CastState.Gone && tracker.Forget(cast);
            if (gone || ReportedByApp(cast) || Item(cast) is not { } item)
            {
                if (mine is not null)
                {
                    await sessions.ReportSessionEnded(mine.Id).ConfigureAwait(false);
                }

                continue;
            }

            // The app's device ID: Jellyfin files its transcoding details under that.
            var user = cast.UserId == Guid.Empty ? null : users.GetUserById(cast.UserId);
            var session = await sessions.LogSessionActivity(Client, "1.0", cast.DeviceId, Client, cast.Remote, user!).ConfigureAwait(false);
            if (session.NowPlayingItem?.Id != item.Id)
            {
                session.NowPlayingItem = dtos.GetBaseItemDto(item, new DtoOptions(false) { EnableImages = true });
                session.FullNowPlayingItem = item;
            }

            var paused = tracker.State(cast) == CastState.Paused;
            session.LastPlaybackCheckIn = DateTime.UtcNow;
            session.LastPausedDate = paused ? session.LastPausedDate ?? DateTime.UtcNow : null;
            session.PlayState.IsPaused = paused;
            session.PlayState.PositionTicks = cast.PositionTicks;
            session.PlayState.MediaSourceId = item.Id.ToString("N");
            session.PlayState.PlayMethod = cast.Transcoding ? PlayMethod.Transcode : PlayMethod.DirectPlay;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await SyncAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Updating the Chromecast sessions failed");
            }
        }
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The app that started it, or a Chromecast receiver that reports by itself, already shows this in the dashboard.</summary>
    private bool ReportedByApp(Cast cast) => sessions.Sessions.Any(s =>
        s.Client != Client && Same(s.DeviceId, cast.DeviceId) && s.NowPlayingItem is { } playing && (playing.Id == cast.ItemId || playing.Id == cast.MediaSourceId));

    /// <summary>The media source is the exact version that plays, when a movie has several.</summary>
    private BaseItem? Item(Cast cast) =>
        (cast.MediaSourceId == Guid.Empty ? null : library.GetItemById(cast.MediaSourceId)) ?? library.GetItemById(cast.ItemId);
}
