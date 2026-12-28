using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;

namespace MyCoolPlayer.MainProject.Services.Playlists;

public static partial class PlaylistService
{
    static readonly Lock UsageSync = new();
    static Dictionary<string, int>? _usageCounts;

    static Dictionary<string, int> EnsureUsageMapLocked()
    {
        if (_usageCounts is not null)
            return _usageCounts;

        try
        {
            string rawJson = Settings.PlaylistUsageCountsJson.Value;
            _usageCounts = string.IsNullOrWhiteSpace(rawJson)
                ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                : JsonSerializer.Deserialize<Dictionary<string, int>>(rawJson) ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Log($"Failed to deserialize PlaylistUsageCountsJson; falling back to empty usage map; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
            _usageCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
        return _usageCounts;
    }

    /// <summary>Increments usage frequency for <paramref name="playlistId"/> and schedules a coalesced portable settings save.</summary>
    /// <param name="playlistId">Identifier of the interacted playlist.</param>
    public static void RecordPlaylistUsage(string? playlistId)
    {
        if (string.IsNullOrWhiteSpace(playlistId))
            return;

        lock (UsageSync)
        {
            var usageMap = EnsureUsageMapLocked();
            usageMap[playlistId] = usageMap.TryGetValue(playlistId, out int currentCount) ? currentCount + 1 : 1;
            Settings.PlaylistUsageCountsJson.Value = JsonSerializer.Serialize(usageMap);
        }

        ApplicationServices.ScheduleSaveSettings(900);
    }

    /// <summary>Returns the stored interaction count for <paramref name="playlistId"/>.</summary>
    /// <param name="playlistId">Playlist identifier.</param>
    /// <returns>Recorded interaction count, or <c>0</c> if none.</returns>
    public static int GetPlaylistUsageCount(string? playlistId)
    {
        if (string.IsNullOrWhiteSpace(playlistId))
            return 0;

        lock (UsageSync)
        {
            var usageMap = EnsureUsageMapLocked();
            return usageMap.TryGetValue(playlistId, out int count) ? count : 0;
        }
    }

    /// <summary>Selects up to <paramref name="maxCount"/> quick-access playlists prioritized by track membership, hotkey slot, active status, and usage frequency.</summary>
    /// <param name="track">Optional target track whose existing memberships are prioritized.</param>
    /// <param name="maxCount">Maximum number of quick-access playlists to return.</param>
    /// <param name="remainingCount">Number of additional playlists omitted behind the expander.</param>
    /// <returns>Prioritized quick-access playlist list.</returns>
    public static List<PlaylistDocument> GetQuickAccessPlaylists(TrackItem? track, int maxCount, out int remainingCount)
    {
        int limit = Math.Clamp(maxCount, 1, 50);
        var allPlaylists = Playlists;
        if (allPlaylists.Count == 0)
        {
            remainingCount = 0;
            return [];
        }

        Dictionary<string, int> usageSnapshot;
        lock (UsageSync)
            usageSnapshot = new Dictionary<string, int>(EnsureUsageMapLocked(), StringComparer.OrdinalIgnoreCase);

        string? activeId = ActivePlaylist?.Id;
        var scoredPlaylists = new List<(PlaylistDocument Playlist, int Score, int Order)>(allPlaylists.Count);
        for (int i = 0; i < allPlaylists.Count; i++)
        {
            var playlist = allPlaylists[i];
            int score = 0;
            if (track is not null && playlist.ContainsTrack(track))
                score += 100_000;
            if (activeId is not null && string.Equals(playlist.Id, activeId, StringComparison.Ordinal))
                score += 50_000;
            if (playlist.HotkeySlot.HasValue)
                score += 20_000 - playlist.HotkeySlot.Value * 100;
            if (usageSnapshot.TryGetValue(playlist.Id, out int useCount))
                score += Math.Min(useCount, 10_000) * 10;
            scoredPlaylists.Add((playlist, score, i));
        }

        scoredPlaylists.Sort(static (left, right) =>
        {
            int comparison = right.Score.CompareTo(left.Score);
            return comparison != 0 ? comparison : left.Order.CompareTo(right.Order);
        });

        int takeCount = Math.Min(limit, scoredPlaylists.Count);
        var quickList = new List<PlaylistDocument>(takeCount);
        for (int i = 0; i < takeCount; i++)
            quickList.Add(scoredPlaylists[i].Playlist);

        remainingCount = Math.Max(0, scoredPlaylists.Count - takeCount);
        return quickList;
    }

    /// <summary>Returns playlists excluded from the quick-access set, optionally filtered by <paramref name="query"/> and capped to prevent DOM bloat.</summary>
    /// <param name="alreadyShown">Playlists already displayed in the quick-access group.</param>
    /// <param name="query">Optional substring filter.</param>
    /// <param name="maxResults">Maximum rows returned.</param>
    /// <param name="totalMatched">Total matching remaining playlists before capping.</param>
    /// <returns>Filtered remaining playlist list.</returns>
    public static List<PlaylistDocument> GetRemainingPlaylists(IReadOnlyList<PlaylistDocument> alreadyShown, string? query, int maxResults, out int totalMatched)
    {
        var shownIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < alreadyShown.Count; i++)
            shownIds.Add(alreadyShown[i].Id);

        string trimmedQuery = query?.Trim() ?? string.Empty;
        var matchedPlaylists = new List<PlaylistDocument>();
        var allPlaylists = Playlists;
        totalMatched = 0;

        for (int i = 0; i < allPlaylists.Count; i++)
        {
            var playlist = allPlaylists[i];
            if (shownIds.Contains(playlist.Id))
                continue;
            if (trimmedQuery.Length > 0 && !playlist.Name.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
                continue;
            totalMatched++;
            if (matchedPlaylists.Count < maxResults)
                matchedPlaylists.Add(playlist);
        }

        return matchedPlaylists;
    }
}
