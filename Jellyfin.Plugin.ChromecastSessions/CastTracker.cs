using System.Collections.Concurrent;

namespace Jellyfin.Plugin.ChromecastSessions;

public enum CastState
{
    Playing,
    Paused,
    Gone
}

/// <summary>What a Chromecast last asked for.</summary>
public record Cast(string DeviceId, Guid ItemId, Guid MediaSourceId, Guid UserId, string Remote, bool Transcoding, long? PositionTicks, DateTimeOffset LastSeen, int Open);

/// <summary>
/// Remembers the Chromecasts that are asking for video. Kept in memory only: after a restart the next request brings a stream back.
/// A Chromecast never says that it paused or stopped. While playing it asks every few seconds, so silence is first shown as a pause.
/// shortcut: an untranscoded file is one long download that stays open during a pause, so there a pause shows as playing.
/// </summary>
public class CastTracker(TimeProvider time)
{
    internal const int MaxCasts = 50;
    private static readonly TimeSpan PausedAfter = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan GoneAfter = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<string, Cast> _casts = new(StringComparer.OrdinalIgnoreCase);

    public ICollection<Cast> All => _casts.Values;

    public void Begin(Cast seen)
    {
        // Untranscoded video needs no sign-in in Jellyfin, so anyone could make up devices.
        if (_casts.Count >= MaxCasts && !_casts.ContainsKey(seen.DeviceId))
        {
            return;
        }

        var now = time.GetUtcNow();
        _casts.AddOrUpdate(
            seen.DeviceId,
            _ => seen with { LastSeen = now, Open = 1 },
            (_, old) => seen with { LastSeen = now, Open = old.Open + 1, PositionTicks = seen.PositionTicks ?? (old.ItemId == seen.ItemId ? old.PositionTicks : null) });
    }

    public void End(string deviceId)
    {
        while (_casts.TryGetValue(deviceId, out var old) && !_casts.TryUpdate(deviceId, old with { LastSeen = time.GetUtcNow(), Open = old.Open - 1 }, old))
        {
        }
    }

    public CastState State(Cast cast)
    {
        var silent = time.GetUtcNow() - cast.LastSeen;
        return cast.Open > 0 || silent < PausedAfter ? CastState.Playing : silent < GoneAfter ? CastState.Paused : CastState.Gone;
    }

    /// <summary>Forgets a cast, unless it asked for something in the meantime.</summary>
    public bool Forget(Cast cast) => _casts.TryRemove(KeyValuePair.Create(cast.DeviceId, cast));
}
