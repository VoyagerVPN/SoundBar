// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyout.Classes.Media;

internal readonly record struct ResolvedTrackCover<TCover>(
    TCover? Cover,
    int ThumbnailHash,
    bool IsGraceFallback) where TCover : class;

/// <summary>
/// Preserves the last decoded album cover per active media session so transient null thumbnails
/// emitted by Windows SMTC / Chromium players during pause, resume, or track changes never flash
/// a placeholder icon before the new artwork arrives.
/// </summary>
internal sealed class TrackCoverCache<TCover> where TCover : class
{
    public static readonly TimeSpan DefaultTrackChangeGracePeriod = TimeSpan.FromMilliseconds(1200);

    private readonly object _lock = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeSpan _trackChangeGracePeriod;

    private sealed record Entry(
        string Title,
        string Artist,
        TCover Cover,
        int ThumbnailHash,
        string? PendingTitle = null,
        string? PendingArtist = null,
        DateTimeOffset? PendingSince = null);

    public TrackCoverCache(Func<DateTimeOffset>? clock = null, TimeSpan? trackChangeGracePeriod = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _trackChangeGracePeriod = trackChangeGracePeriod ?? DefaultTrackChangeGracePeriod;
    }

    public ResolvedTrackCover<TCover> Resolve(
        string sessionId,
        string title,
        string artist,
        MediaPlaybackState playbackState,
        TCover? liveCover,
        int liveThumbnailHash)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return new ResolvedTrackCover<TCover>(liveCover, liveThumbnailHash, IsGraceFallback: false);

        lock (_lock)
        {
            if (liveCover != null)
            {
                _entries[sessionId] = new Entry(title, artist, liveCover, liveThumbnailHash);
                return new ResolvedTrackCover<TCover>(liveCover, liveThumbnailHash, IsGraceFallback: false);
            }

            if (playbackState is MediaPlaybackState.Closed or MediaPlaybackState.Stopped)
            {
                _entries.Remove(sessionId);
                return new ResolvedTrackCover<TCover>(null, 0, IsGraceFallback: false);
            }

            if (_entries.TryGetValue(sessionId, out var cached))
            {
                bool sameTrack = string.Equals(cached.Title, title, StringComparison.Ordinal)
                    && string.Equals(cached.Artist, artist, StringComparison.Ordinal);
                bool transientEmptyMetadata = string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(artist);

                if (sameTrack || transientEmptyMetadata)
                    return new ResolvedTrackCover<TCover>(cached.Cover, cached.ThumbnailHash, IsGraceFallback: false);

                // Track changed and new artwork hasn't arrived yet: keep the previous cover briefly
                // so the UI can crossfade straight into the new cover instead of flashing a placeholder.
                if (_trackChangeGracePeriod > TimeSpan.Zero)
                {
                    DateTimeOffset now = _clock();
                    bool samePendingTrack = string.Equals(cached.PendingTitle, title, StringComparison.Ordinal)
                        && string.Equals(cached.PendingArtist, artist, StringComparison.Ordinal)
                        && cached.PendingSince.HasValue;

                    DateTimeOffset pendingSince = samePendingTrack ? cached.PendingSince!.Value : now;
                    if (now - pendingSince < _trackChangeGracePeriod)
                    {
                        if (!samePendingTrack)
                        {
                            _entries[sessionId] = cached with
                            {
                                PendingTitle = title,
                                PendingArtist = artist,
                                PendingSince = pendingSince
                            };
                        }

                        return new ResolvedTrackCover<TCover>(cached.Cover, cached.ThumbnailHash, IsGraceFallback: true);
                    }
                }

                _entries.Remove(sessionId);
            }

            return new ResolvedTrackCover<TCover>(null, 0, IsGraceFallback: false);
        }
    }

    public void Prune(IEnumerable<string> activeSessionIds)
    {
        lock (_lock)
        {
            if (_entries.Count == 0)
                return;

            var active = new HashSet<string>(activeSessionIds, StringComparer.OrdinalIgnoreCase);
            foreach (string key in _entries.Keys.Where(k => !active.Contains(k)).ToList())
                _entries.Remove(key);
        }
    }
}
