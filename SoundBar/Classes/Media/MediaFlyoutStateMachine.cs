// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyout.Classes.Media;

internal enum MediaPlaybackState
{
    Closed = 0,
    Opened = 1,
    Changing = 2,
    Stopped = 3,
    Playing = 4,
    Paused = 5
}

internal enum MediaFlyoutPhase
{
    Hidden = 0,
    Visible = 1,
    Hiding = 2
}

internal sealed record MediaSessionSnapshot(
    string Id,
    string PlayerName,
    string Title,
    string Artist,
    MediaPlaybackState PlaybackState,
    bool SupportsSeekbar,
    TimeSpan Position,
    TimeSpan Duration);

internal sealed record MediaFlyoutLayoutConfig(
    bool CompactLayout,
    bool RepeatEnabled,
    bool ShuffleEnabled,
    bool PlayerInfoEnabled,
    bool PanoLeftVisible,
    bool SeekbarSettingEnabled,
    bool AlwaysDisplay);

internal sealed record MediaFlyoutLayoutMetrics(
    double WindowWidth,
    double WindowHeight,
    double BodyWidth,
    double SongInfoWidth,
    bool ShowSeekbar,
    bool ShowSessionPicker);

internal sealed record MediaFlyoutState(
    MediaFlyoutPhase Phase,
    IReadOnlyList<MediaSessionSnapshot> Sessions,
    string? PinnedSessionId,
    string? ActiveSessionId,
    MediaSessionSnapshot? ActiveSession,
    MediaFlyoutLayoutMetrics Layout,
    bool ShouldResetAutoHideTimer,
    bool ShouldStartOpenAnimation,
    bool ShouldStartCloseAnimation)
{
    public bool ShowSessionPicker => Layout.ShowSessionPicker;
    public bool ShowSeekbar => Layout.ShowSeekbar;
}

internal static class MediaFlyoutLayoutCalculator
{
    public const double NormalBaseWidth = 238;      // 310 - 72
    public const double NormalBaseBodyWidth = 122;  // 194 - 72
    public const double NormalBaseSongWidth = 110;  // 182 - 72
    public const double NormalBaseHeight = 114;
    public const double CompactBaseWidth = 400;
    public const double CompactBaseHeight = 60;
    public const double SeekbarRowHeight = 36;
    public const double SessionPickerRowHeight = 42;

    /// <summary>
    /// Computes horizontal balancing margins so that the Play/Pause button itself sits at the exact
    /// horizontal center of the controls area (instead of centering the asymmetric button group).
    /// </summary>
    public static (double LeftMargin, double RightMargin) CalculateCenteredPlayBalance(
        bool panoLeftVisible,
        bool repeatEnabled,
        bool shuffleEnabled,
        bool closeButtonVisible)
    {
        // Left of Play/Pause: [Pano (28+6)] + [Back (28)] + PlayLeftMargin(8)
        double leftOfPlay = (panoLeftVisible ? 34.0 : 0.0) + 28.0 + 8.0;
        // Right of Play/Pause: [Next (8+28)] + [Close (8+28)] + [Repeat (8+28)] + [Shuffle (8+28)]
        double rightOfPlay = 36.0
            + (closeButtonVisible ? 36.0 : 0.0)
            + (repeatEnabled ? 36.0 : 0.0)
            + (shuffleEnabled ? 36.0 : 0.0);

        double diff = leftOfPlay - rightOfPlay;
        return diff >= 0 ? (0.0, diff) : (-diff, 0.0);
    }

    public static MediaFlyoutLayoutMetrics Calculate(
        MediaFlyoutLayoutConfig config,
        bool activeSessionSupportsSeekbar,
        int sessionCount)
    {
        bool showSeekbar = config.SeekbarSettingEnabled && activeSessionSupportsSeekbar;
        bool showSessionPicker = sessionCount > 1 || (config.PlayerInfoEnabled && sessionCount >= 1);

        double extraHeight = (showSeekbar ? SeekbarRowHeight : 0)
            + (showSessionPicker ? SessionPickerRowHeight : 0);

        if (config.CompactLayout)
        {
            double songInfoWidth = config.AlwaysDisplay ? 146 : 182;
            return new MediaFlyoutLayoutMetrics(
                WindowWidth: CompactBaseWidth,
                WindowHeight: CompactBaseHeight + extraHeight,
                BodyWidth: 300,
                SongInfoWidth: songInfoWidth,
                ShowSeekbar: showSeekbar,
                ShowSessionPicker: showSessionPicker);
        }

        double extraWidth = 0;
        if (config.RepeatEnabled) extraWidth += 36;
        if (config.ShuffleEnabled) extraWidth += 36;
        if (config.PanoLeftVisible) extraWidth += 36;
        extraWidth = Math.Max(extraWidth, 96);

        return new MediaFlyoutLayoutMetrics(
            WindowWidth: NormalBaseWidth + extraWidth,
            WindowHeight: NormalBaseHeight + extraHeight,
            BodyWidth: NormalBaseBodyWidth + extraWidth,
            SongInfoWidth: NormalBaseSongWidth + extraWidth,
            ShowSeekbar: showSeekbar,
            ShowSessionPicker: showSessionPicker);
    }
}

/// <summary>
/// Deterministic finite state machine owning Media Flyout visibility, active/pinned session selection,
/// multi-session picker visibility, and window geometry invariants.
/// </summary>
internal sealed class MediaFlyoutStateMachine
{
    private readonly Dictionary<string, MediaPlaybackState> _previousPlaybackStates = new(StringComparer.OrdinalIgnoreCase);
    private MediaFlyoutPhase _phase = MediaFlyoutPhase.Hidden;
    private IReadOnlyList<MediaSessionSnapshot> _sessions = [];
    private string? _pinnedSessionId;
    private string? _systemFocusedSessionId;
    private MediaFlyoutLayoutConfig _layoutConfig;

    public MediaFlyoutStateMachine(MediaFlyoutLayoutConfig initialConfig)
    {
        _layoutConfig = initialConfig;
        Current = BuildState(resetTimer: false, startOpen: false, startClose: false);
    }

    public MediaFlyoutState Current { get; private set; }

    public MediaFlyoutState UpdateLayoutConfig(MediaFlyoutLayoutConfig config)
    {
        _layoutConfig = config;
        Current = BuildState(resetTimer: false, startOpen: false, startClose: false);
        return Current;
    }

    public MediaFlyoutState OnSessionsUpdated(
        IReadOnlyList<MediaSessionSnapshot> sessions,
        string? systemFocusedSessionId)
    {
        _sessions = sessions;
        _systemFocusedSessionId = systemFocusedSessionId;

        // If a different session *newly transitioned* into Playing, automatically follow it.
        // If no session newly started Playing, preserve the user's manual pin as long as it still exists.
        foreach (var session in sessions)
        {
            _previousPlaybackStates.TryGetValue(session.Id, out var prevState);
            if (session.PlaybackState == MediaPlaybackState.Playing && prevState != MediaPlaybackState.Playing)
            {
                if (!string.IsNullOrEmpty(_pinnedSessionId)
                    && !string.Equals(_pinnedSessionId, session.Id, StringComparison.OrdinalIgnoreCase))
                {
                    _pinnedSessionId = null;
                }
            }
        }

        _previousPlaybackStates.Clear();
        foreach (var session in sessions)
            _previousPlaybackStates[session.Id] = session.PlaybackState;

        if (!string.IsNullOrEmpty(_pinnedSessionId)
            && !sessions.Any(s => string.Equals(s.Id, _pinnedSessionId, StringComparison.OrdinalIgnoreCase)))
        {
            _pinnedSessionId = null;
        }

        Current = BuildState(resetTimer: false, startOpen: false, startClose: false);
        return Current;
    }

    public MediaFlyoutState OnUserSelectedSession(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            _pinnedSessionId = null;
        }
        else if (_sessions.Any(s => string.Equals(s.Id, sessionId, StringComparison.OrdinalIgnoreCase)))
        {
            _pinnedSessionId = sessionId;
        }

        bool keepOpen = _phase == MediaFlyoutPhase.Visible;
        Current = BuildState(resetTimer: keepOpen, startOpen: false, startClose: false);
        return Current;
    }

    public MediaFlyoutState OnShowRequested(bool toggleMode)
    {
        if (_sessions.Count == 0)
        {
            Current = BuildState(resetTimer: false, startOpen: false, startClose: false);
            return Current;
        }

        if (toggleMode && _phase == MediaFlyoutPhase.Visible)
        {
            _phase = MediaFlyoutPhase.Hiding;
            Current = BuildState(resetTimer: false, startOpen: false, startClose: true);
            return Current;
        }

        bool wasHiddenOrHiding = _phase != MediaFlyoutPhase.Visible;
        _phase = MediaFlyoutPhase.Visible;
        Current = BuildState(resetTimer: true, startOpen: wasHiddenOrHiding, startClose: false);
        return Current;
    }

    public MediaFlyoutState OnHideRequested()
    {
        if (_phase != MediaFlyoutPhase.Visible)
        {
            Current = BuildState(resetTimer: false, startOpen: false, startClose: false);
            return Current;
        }

        _phase = MediaFlyoutPhase.Hiding;
        Current = BuildState(resetTimer: false, startOpen: false, startClose: true);
        return Current;
    }

    public MediaFlyoutState OnHideAnimationCompleted()
    {
        if (_phase == MediaFlyoutPhase.Hiding)
            _phase = MediaFlyoutPhase.Hidden;

        Current = BuildState(resetTimer: false, startOpen: false, startClose: false);
        return Current;
    }

    private MediaFlyoutState BuildState(bool resetTimer, bool startOpen, bool startClose)
    {
        MediaSessionSnapshot? active = ResolveActiveSession();
        var layout = MediaFlyoutLayoutCalculator.Calculate(
            _layoutConfig,
            activeSessionSupportsSeekbar: active?.SupportsSeekbar ?? false,
            sessionCount: _sessions.Count);

        return new MediaFlyoutState(
            Phase: _phase,
            Sessions: _sessions,
            PinnedSessionId: _pinnedSessionId,
            ActiveSessionId: active?.Id,
            ActiveSession: active,
            Layout: layout,
            ShouldResetAutoHideTimer: resetTimer,
            ShouldStartOpenAnimation: startOpen,
            ShouldStartCloseAnimation: startClose);
    }

    private MediaSessionSnapshot? ResolveActiveSession()
    {
        if (_sessions.Count == 0)
            return null;

        if (!string.IsNullOrEmpty(_pinnedSessionId))
        {
            var pinned = _sessions.FirstOrDefault(s =>
                string.Equals(s.Id, _pinnedSessionId, StringComparison.OrdinalIgnoreCase));
            if (pinned != null)
                return pinned;
        }

        if (!string.IsNullOrEmpty(_systemFocusedSessionId))
        {
            var focused = _sessions.FirstOrDefault(s =>
                string.Equals(s.Id, _systemFocusedSessionId, StringComparison.OrdinalIgnoreCase));
            if (focused != null)
                return focused;
        }

        var playing = _sessions.FirstOrDefault(s => s.PlaybackState == MediaPlaybackState.Playing);
        return playing ?? _sessions[0];
    }
}
