using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;

namespace MyCoolPlayer.MainProject.Services.Playlists;

public static partial class PlaylistService
{
    static readonly Lock UsageSync = new();
    static Dictionary<string, int>? _usageCounts;
    static long _usageSavePending;

    static Dictionary<string, int> EnsureUsageMapLocked()
    {
        if (_usageCounts is not null)
            return _usageCounts;

        try
        {
            string raw = Settings.PlaylistUsageCountsJson.Value;
            _usageCounts = string.IsNullOrWhiteSpace(raw)
                ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                : JsonSerializer.Deserialize<Dictionary<string, int>>(raw) ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Log($"Failed to deserialize PlaylistUsageCountsJson; error={ex}", LogLevel.Warning, isRun: IsLogEnabled);
            _usageCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
        return _usageCounts;
    }

    /// <summary>Increments usage frequency for <paramref name="playlistId"/> so quick-access menus surface frequently used playlists first.</summary>
    /// <param name="playlistId">Identifier of the interacted playlist.</param>
    public static void RecordPlaylistUsage(string? playlistId)
    {
        if (string.IsNullOrWhiteSpace(playlistId))
            return;

        lock (UsageSync)
        {
            var map = EnsureUsageMapLocked();
            map[playlistId] = map.TryGetValue(playlistId, out int cur) ? cur + 1 : 1;
            Settings.PlaylistUsageCountsJson.Value = JsonSerializer.Serialize(map);
        }

        if (Interlocked.Exchange(ref _usageSavePending, 1) == 0)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(1200).ConfigureAwait(false);
                Interlocked.Exchange(ref _usageSavePending, 0);
                try { SettingsManager.SaveSettings(); }
                catch (Exception ex) { Log($"Deferred playlist usage save failed; error={ex}", LogLevel.Warning, isRun: IsLogEnabled); }
            });
        }
    }

    /// <summary>Returns the stored interaction count for a playlist.</summary>
    /// <param name="playlistId">Playlist identifier.</param>
    public static int GetPlaylistUsageCount(string? playlistId)
    {
        if (string.IsNullOrWhiteSpace(playlistId))
            return 0;

        lock (UsageSync)
        {
            var map = EnsureUsageMapLocked();
            return map.TryGetValue(playlistId, out int count) ? count : 0;
        }
    }

    /// <summary>Selects up to <paramref name="maxCount"/> quick-access playlists prioritized by track membership, hotkey slot, active status, and usage frequency.</summary>
    /// <param name="track">Optional target track whose existing memberships are prioritized.</param>
    /// <param name="maxCount">Maximum number of quick-access playlists to return.</param>
    /// <param name="remainingCount">Number of additional playlists omitted behind the "More..." expander.</param>
    public static List<PlaylistDocument> GetQuickAccessPlaylists(TrackItem? track, int maxCount, out int remainingCount)
    {
        int limit = Math.Clamp(maxCount, 1, 50);
        var all = Playlists;
        if (all.Count == 0)
        {
            remainingCount = 0;
            return [];
        }

        Dictionary<string, int> usageSnapshot;
        lock (UsageSync)
            usageSnapshot = new Dictionary<string, int>(EnsureUsageMapLocked(), StringComparer.OrdinalIgnoreCase);

        var activeId = ActivePlaylist?.Id;
        var scored = new List<(PlaylistDocument Pl, int Score, int Order)>(all.Count);
        for (int i = 0; i < all.Count; i++)
        {
            var pl = all[i];
            int score = 0;
            if (track is not null && pl.ContainsTrack(track))
                score += 100_000;
            if (activeId is not null && string.Equals(pl.Id, activeId, StringComparison.Ordinal))
                score += 50_000;
            if (pl.HotkeySlot.HasValue)
                score += 20_000 - pl.HotkeySlot.Value * 100;
            if (usageSnapshot.TryGetValue(pl.Id, out int uses))
                score += Math.Min(uses, 10_000) * 10;
            scored.Add((pl, score, i));
        }

        scored.Sort(static (a, b) =>
        {
            int cmp = b.Score.CompareTo(a.Score);
            return cmp != 0 ? cmp : a.Order.CompareTo(b.Order);
        });

        int take = Math.Min(limit, scored.Count);
        var result = new List<PlaylistDocument>(take);
        for (int i = 0; i < take; i++)
            result.Add(scored[i].Pl);

        remainingCount = Math.Max(0, scored.Count - take);
        return result;
    }

    /// <summary>Returns playlists excluded from the quick-access set, optionally filtered by <paramref name="query"/> and capped to prevent DOM overload.</summary>
    /// <param name="alreadyShown">Playlists already displayed in the quick-access group.</param>
    /// <param name="query">Optional substring filter.</param>
    /// <param name="maxResults">Maximum rows returned.</param>
    /// <param name="totalMatched">Total matching remaining playlists before capping.</param>
    public static List<PlaylistDocument> GetRemainingPlaylists(IReadOnlyList<PlaylistDocument> alreadyShown, string? query, int maxResults, out int totalMatched)
    {
        var shownIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < alreadyShown.Count; i++)
            shownIds.Add(alreadyShown[i].Id);

        string trimmed = query?.Trim() ?? string.Empty;
        var matches = new List<PlaylistDocument>();
        var all = Playlists;
        totalMatched = 0;

        for (int i = 0; i < all.Count; i++)
        {
            var pl = all[i];
            if (shownIds.Contains(pl.Id))
                continue;
            if (trimmed.Length > 0 && !pl.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                continue;
            totalMatched++;
            if (matches.Count < maxResults)
                matches.Add(pl);
        }

        return matches;
    }
}
