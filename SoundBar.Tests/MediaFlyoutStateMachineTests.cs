// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Media;

namespace SoundBar.Tests;

public class MediaFlyoutStateMachineTests
{
    private static readonly MediaFlyoutLayoutConfig DefaultConfig = new(
        CompactLayout: false,
        RepeatEnabled: false,
        ShuffleEnabled: false,
        PlayerInfoEnabled: true,
        PanoLeftVisible: true,
        SeekbarSettingEnabled: true,
        AlwaysDisplay: false);

    private static MediaSessionSnapshot MakeSession(
        string id,
        string name,
        MediaPlaybackState state = MediaPlaybackState.Paused,
        bool supportsSeekbar = true,
        int durationSec = 240,
        int positionSec = 30) =>
        new(
            Id: id,
            PlayerName: name,
            Title: $"Track {id}",
            Artist: $"Artist {id}",
            PlaybackState: state,
            SupportsSeekbar: supportsSeekbar,
            Position: TimeSpan.FromSeconds(positionSec),
            Duration: TimeSpan.FromSeconds(durationSec));

    [Fact]
    public void SwitchBetweenSeekbarAndNonSeekbarPlayer_KeepsSessionPickerVisibleAndUpdatesHeight()
    {
        var fsm = new MediaFlyoutStateMachine(DefaultConfig);
        var yandex = MakeSession("yandex", "Яндекс Музыка", MediaPlaybackState.Playing, supportsSeekbar: true, durationSec: 243, positionSec: 53);
        var tube = MakeSession("tube", "Stream Tube", MediaPlaybackState.Paused, supportsSeekbar: false, durationSec: 0, positionSec: 0);

        fsm.OnSessionsUpdated([yandex, tube], systemFocusedSessionId: "yandex");
        var shown = fsm.OnShowRequested(toggleMode: false);

        Assert.Equal(MediaFlyoutPhase.Visible, shown.Phase);
        Assert.Equal("yandex", shown.ActiveSessionId);
        Assert.True(shown.ShowSessionPicker);
        Assert.True(shown.ShowSeekbar);
        Assert.Equal(
            MediaFlyoutLayoutCalculator.NormalBaseHeight
            + MediaFlyoutLayoutCalculator.SeekbarRowHeight
            + MediaFlyoutLayoutCalculator.SessionPickerRowHeight,
            shown.Layout.WindowHeight);

        // User switches to Stream Tube (no seekbar)
        var switchedToTube = fsm.OnUserSelectedSession("tube");

        Assert.Equal("tube", switchedToTube.ActiveSessionId);
        Assert.Equal("tube", switchedToTube.PinnedSessionId);
        Assert.True(switchedToTube.ShowSessionPicker);
        Assert.False(switchedToTube.ShowSeekbar);
        Assert.True(switchedToTube.ShouldResetAutoHideTimer);
        Assert.False(switchedToTube.ShouldStartOpenAnimation);
        Assert.Equal(
            MediaFlyoutLayoutCalculator.NormalBaseHeight
            + MediaFlyoutLayoutCalculator.SessionPickerRowHeight,
            switchedToTube.Layout.WindowHeight);

        // Subsequent session refresh while Yandex is still Playing must NOT steal pin or hide picker
        var afterTick = fsm.OnSessionsUpdated([yandex, tube], systemFocusedSessionId: "yandex");
        Assert.Equal("tube", afterTick.ActiveSessionId);
        Assert.True(afterTick.ShowSessionPicker);
        Assert.False(afterTick.ShowSeekbar);

        // User switches back to Yandex Music
        var backToYandex = fsm.OnUserSelectedSession("yandex");
        Assert.Equal("yandex", backToYandex.ActiveSessionId);
        Assert.True(backToYandex.ShowSessionPicker);
        Assert.True(backToYandex.ShowSeekbar);
        Assert.Equal(
            MediaFlyoutLayoutCalculator.NormalBaseHeight
            + MediaFlyoutLayoutCalculator.SeekbarRowHeight
            + MediaFlyoutLayoutCalculator.SessionPickerRowHeight,
            backToYandex.Layout.WindowHeight);
    }

    [Fact]
    public void NewlyPlayingSession_AutoUnpinsPausedPinnedSession()
    {
        var fsm = new MediaFlyoutStateMachine(DefaultConfig);
        var yandexPaused = MakeSession("yandex", "Яндекс Музыка", MediaPlaybackState.Paused);
        var tubePaused = MakeSession("tube", "Stream Tube", MediaPlaybackState.Paused);

        fsm.OnSessionsUpdated([yandexPaused, tubePaused], systemFocusedSessionId: "yandex");
        fsm.OnUserSelectedSession("tube");
        Assert.Equal("tube", fsm.Current.ActiveSessionId);

        // Now Yandex transitions from Paused -> Playing
        var yandexPlaying = yandexPaused with { PlaybackState = MediaPlaybackState.Playing };
        var updated = fsm.OnSessionsUpdated([yandexPlaying, tubePaused], systemFocusedSessionId: "yandex");

        Assert.Null(updated.PinnedSessionId);
        Assert.Equal("yandex", updated.ActiveSessionId);
        Assert.True(updated.ShowSessionPicker);
    }

    [Fact]
    public void ClosingOneOfTwoSessions_KeepsBottomBarForRemainingSessionWhenPlayerInfoEnabled()
    {
        var fsm = new MediaFlyoutStateMachine(DefaultConfig);
        var yandex = MakeSession("yandex", "Яндекс Музыка", MediaPlaybackState.Paused);
        var tube = MakeSession("tube", "Stream Tube", MediaPlaybackState.Paused);

        fsm.OnSessionsUpdated([yandex, tube], systemFocusedSessionId: "yandex");
        fsm.OnUserSelectedSession("tube");
        Assert.True(fsm.Current.ShowSessionPicker);

        var afterClose = fsm.OnSessionsUpdated([yandex], systemFocusedSessionId: "yandex");

        Assert.Null(afterClose.PinnedSessionId);
        Assert.Equal("yandex", afterClose.ActiveSessionId);
        Assert.True(afterClose.ShowSessionPicker);
        Assert.Equal(
            MediaFlyoutLayoutCalculator.NormalBaseHeight
            + MediaFlyoutLayoutCalculator.SeekbarRowHeight
            + MediaFlyoutLayoutCalculator.SessionPickerRowHeight,
            afterClose.Layout.WindowHeight);
    }

    [Fact]
    public void LifecycleTransitions_HiddenVisibleHidingHidden_AreDeterministic()
    {
        var fsm = new MediaFlyoutStateMachine(DefaultConfig);
        var yandex = MakeSession("yandex", "Яндекс Музыка", MediaPlaybackState.Playing);
        fsm.OnSessionsUpdated([yandex], "yandex");

        var s1 = fsm.OnShowRequested(toggleMode: false);
        Assert.Equal(MediaFlyoutPhase.Visible, s1.Phase);
        Assert.True(s1.ShouldStartOpenAnimation);

        var s2 = fsm.OnShowRequested(toggleMode: true);
        Assert.Equal(MediaFlyoutPhase.Hiding, s2.Phase);
        Assert.True(s2.ShouldStartCloseAnimation);

        var s3 = fsm.OnHideAnimationCompleted();
        Assert.Equal(MediaFlyoutPhase.Hidden, s3.Phase);

        // Re-showing while Hiding cancels hide cleanly
        fsm.OnShowRequested(toggleMode: false);
        fsm.OnHideRequested();
        var s4 = fsm.OnShowRequested(toggleMode: false);
        Assert.Equal(MediaFlyoutPhase.Visible, s4.Phase);
        Assert.True(s4.ShouldStartOpenAnimation);
    }

    [Fact]
    public void LayoutWidth_WithPanoAndPlayerInfo_FitsAllFourButtonsWithoutClipping()
    {
        var metrics = MediaFlyoutLayoutCalculator.Calculate(DefaultConfig, activeSessionSupportsSeekbar: true, sessionCount: 2);

        // Controls row without top MediaId: Pano(28+6) + Back(28) + Play(32+8) + Next(28+8) = 138px
        Assert.True(metrics.BodyWidth >= 200, $"BodyWidth {metrics.BodyWidth} is too narrow and will clip NextButton");
        Assert.True(metrics.WindowWidth >= 320);
    }

    [Theory]
    [InlineData(true, false, 180)]  // Top anchored, collapsed -> points DOWN (180°)
    [InlineData(true, true, 0)]     // Top anchored, expanded  -> points UP (0°)
    [InlineData(false, false, 0)]   // Bottom anchored, collapsed -> points UP (0°)
    [InlineData(false, true, 180)]  // Bottom anchored, expanded  -> points DOWN (180°)
    public void VolumeMixerChevronAngle_MatchesAnchorAndExpandedState(bool isTop, bool isExpanded, double expectedAngle)
    {
        Assert.Equal(expectedAngle, FluentFlyoutWPF.Windows.VolumeMixerWindow.ComputeChevronAngle(isTop, isExpanded));
    }

    [Fact]
    public void VolumeMixerSyncedTop_KeepsConstantGapWhenMediaFlyoutHeightChanges()
    {
        // Top-anchored: media at Top=16, Height shrinks 192 -> 156
        double topWithSeekbar = FluentFlyoutWPF.Windows.VolumeMixerWindow.ComputeSyncedTop(16, 192, 50, isTop: true, gap: 8);
        double topWithoutSeekbar = FluentFlyoutWPF.Windows.VolumeMixerWindow.ComputeSyncedTop(16, 156, 50, isTop: true, gap: 8);

        Assert.Equal(216, topWithSeekbar);
        Assert.Equal(180, topWithoutSeekbar);
        Assert.Equal(8, topWithoutSeekbar - (16 + 156));
    }

    [Fact]
    public void CenteredPlayBalance_OffsetsAsymmetricControlsSoPlayIsExactCenter()
    {
        // With Pano left (34px) + Back (28) + gap (8) = 70 vs Right: gap (8) + Next (28) = 36 => rightMargin = 34
        var (left1, right1) = MediaFlyoutLayoutCalculator.CalculateCenteredPlayBalance(
            panoLeftVisible: true, repeatEnabled: false, shuffleEnabled: false, closeButtonVisible: false);
        Assert.Equal(0, left1);
        Assert.Equal(34, right1);

        // Symmetric (no Pano left, no Repeat/Shuffle): 36 vs 36 => (0, 0)
        var (left2, right2) = MediaFlyoutLayoutCalculator.CalculateCenteredPlayBalance(
            panoLeftVisible: false, repeatEnabled: false, shuffleEnabled: false, closeButtonVisible: false);
        Assert.Equal(0, left2);
        Assert.Equal(0, right2);

        // Repeat + Shuffle on right (36 + 72 = 108) vs left (36) => leftMargin = 72
        var (left3, right3) = MediaFlyoutLayoutCalculator.CalculateCenteredPlayBalance(
            panoLeftVisible: false, repeatEnabled: true, shuffleEnabled: true, closeButtonVisible: false);
        Assert.Equal(72, left3);
        Assert.Equal(0, right3);
    }

    [Theory]
    [InlineData(0, 16, 900)]     // Bottom Left
    [InlineData(1, 800, 900)]    // Bottom Center
    [InlineData(2, 1584, 900)]   // Bottom Right
    [InlineData(3, 16, 16)]      // Top Left
    [InlineData(4, 800, 16)]     // Top Center
    [InlineData(5, 1584, 16)]    // Top Right
    public void DeviceSwitchWindowPosition_ComputesAllSixPositions(int position, double expectedLeft, double expectedTop)
    {
        var workArea = new System.Windows.Rect(0, 0, 1920, 1040);
        var (left, top) = FluentFlyoutWPF.Windows.DeviceSwitchWindow.ComputePosition(workArea, 320, 68, position);
        Assert.Equal(expectedLeft, left);
        Assert.Equal(expectedTop, top);
    }

    [Fact]
    public void DeviceSwitchStackedPosition_NeverOverlapsMediaAndVolumeFlyoutsAtTop()
    {
        var workArea = new System.Windows.Rect(0, 0, 1920, 1040);
        var visibleFlyouts = new[]
        {
            new System.Windows.Rect(16, 16, 334, 192), // Media Flyout (Bottom = 208)
            new System.Windows.Rect(16, 216, 334, 50)  // Volume Flyout (Bottom = 266)
        };

        var (left, top, width) = FluentFlyoutWPF.Windows.DeviceSwitchWindow.ComputeStackedPosition(
            workArea, defaultWidth: 334, height: 58, position: 3, visibleFlyouts, gap: 8);

        Assert.Equal(16, left);
        Assert.Equal(334, width);
        Assert.Equal(274, top); // 266 + 8 -> cleanly below Volume Flyout, zero overlap!
    }

    [Fact]
    public void DeviceSwitchStackedPosition_StacksAboveFlyoutsAtBottom()
    {
        var workArea = new System.Windows.Rect(0, 0, 1920, 1040);
        var visibleFlyouts = new[]
        {
            new System.Windows.Rect(16, 776, 334, 192), // Media Flyout
            new System.Windows.Rect(16, 718, 334, 50)   // Volume Flyout above Media
        };

        var (left, top, width) = FluentFlyoutWPF.Windows.DeviceSwitchWindow.ComputeStackedPosition(
            workArea, defaultWidth: 334, height: 58, position: 0, visibleFlyouts, gap: 8);

        Assert.Equal(16, left);
        Assert.Equal(334, width);
        Assert.Equal(652, top); // 718 - 58 - 8 -> cleanly above Volume Flyout!
    }

    [Fact]
    public void NavigationHistoryStack_SupportsBackForwardAndClearsForwardOnNewVisit()
    {
        var history = new FluentFlyoutWPF.Classes.Utils.NavigationHistoryStack<string>();
        history.Visit("Home");
        history.Visit("AudioDevices");
        history.Visit("Pano");

        Assert.True(history.CanGoBack);
        Assert.False(history.CanGoForward);

        Assert.Equal("AudioDevices", history.GoBack());
        Assert.Equal("Home", history.GoBack());
        Assert.Null(history.GoBack());

        Assert.Equal("AudioDevices", history.GoForward());
        history.Visit("System");
        Assert.False(history.CanGoForward);
        Assert.Equal("AudioDevices", history.GoBack());
    }

    [Fact]
    public void PlayingSessionBeatsStalePausedSystemFocus_WhenNotPinned()
    {
        var fsm = new MediaFlyoutStateMachine(DefaultConfig);
        var vivaldiPaused = MakeSession("vivaldi", "Vivaldi", MediaPlaybackState.Paused);
        var yandexPlaying = MakeSession("yandex", "Яндекс Музыка", MediaPlaybackState.Playing);

        var state = fsm.OnSessionsUpdated([vivaldiPaused, yandexPlaying], systemFocusedSessionId: "vivaldi");

        Assert.Null(state.PinnedSessionId);
        Assert.Equal("yandex", state.ActiveSessionId);
    }

    [Fact]
    public void SystemFocusedPlayingSession_WinsOverOtherPlayingSession()
    {
        var fsm = new MediaFlyoutStateMachine(DefaultConfig);
        var vivaldiPlaying = MakeSession("vivaldi", "Vivaldi", MediaPlaybackState.Playing);
        var yandexPlaying = MakeSession("yandex", "Яндекс Музыка", MediaPlaybackState.Playing);

        var first = fsm.OnSessionsUpdated([vivaldiPlaying, yandexPlaying], systemFocusedSessionId: "vivaldi");
        Assert.Equal("vivaldi", first.ActiveSessionId);

        var shifted = fsm.OnSessionsUpdated([vivaldiPlaying, yandexPlaying], systemFocusedSessionId: "yandex");
        Assert.Equal("yandex", shifted.ActiveSessionId);
    }

    [Fact]
    public void NewlyPlayingSession_AutoUnpinsEvenWhenSystemFocusLagsOnPausedSession()
    {
        var fsm = new MediaFlyoutStateMachine(DefaultConfig);
        var vivaldiPaused = MakeSession("vivaldi", "Vivaldi", MediaPlaybackState.Paused);
        var yandexPaused = MakeSession("yandex", "Яндекс Музыка", MediaPlaybackState.Paused);

        fsm.OnSessionsUpdated([vivaldiPaused, yandexPaused], systemFocusedSessionId: "vivaldi");
        fsm.OnUserSelectedSession("vivaldi");
        Assert.Equal("vivaldi", fsm.Current.PinnedSessionId);

        // Yandex starts playing while Windows SMTC focus still lags on paused Vivaldi
        var yandexPlaying = yandexPaused with { PlaybackState = MediaPlaybackState.Playing };
        var updated = fsm.OnSessionsUpdated([vivaldiPaused, yandexPlaying], systemFocusedSessionId: "vivaldi");

        Assert.Null(updated.PinnedSessionId);
        Assert.Equal("yandex", updated.ActiveSessionId);
    }

    [Fact]
    public void FocusedSessionSwitchBetweenPausedSessions_UpdatesActiveSession()
    {
        var fsm = new MediaFlyoutStateMachine(DefaultConfig);
        var vivaldiPaused = MakeSession("vivaldi", "Vivaldi", MediaPlaybackState.Paused);
        var yandexPaused = MakeSession("yandex", "Яндекс Музыка", MediaPlaybackState.Paused);

        var initial = fsm.OnSessionsUpdated([vivaldiPaused, yandexPaused], systemFocusedSessionId: "vivaldi");
        Assert.Equal("vivaldi", initial.ActiveSessionId);

        var focusChanged = fsm.OnSessionsUpdated([vivaldiPaused, yandexPaused], systemFocusedSessionId: "yandex");
        Assert.Equal("yandex", focusChanged.ActiveSessionId);
    }

    [Fact]
    public void TaskbarRenderSignature_DistinguishesDifferentSessionsWithSameMetadata()
    {
        var vivaldi = new TaskbarRenderSignature("vivaldi", "Song", "Artist", MediaPlaybackState.Paused, 0b1111, 12345, true);
        var yandex = new TaskbarRenderSignature("yandex", "Song", "Artist", MediaPlaybackState.Paused, 0b1111, 12345, true);
        var vivaldiPlaying = vivaldi with { PlaybackState = MediaPlaybackState.Playing };

        Assert.NotEqual(vivaldi, yandex);
        Assert.NotEqual(vivaldi, vivaldiPlaying);
        Assert.Equal(vivaldi, new TaskbarRenderSignature("vivaldi", "Song", "Artist", MediaPlaybackState.Paused, 0b1111, 12345, true));
    }

    [Fact]
    public void TrackCoverCache_PreservesCoverWhenThumbnailDropsTemporarilyOnPause()
    {
        DateTimeOffset now = new(2026, 12, 20, 23, 0, 0, TimeSpan.Zero);
        var cache = new TrackCoverCache<object>(() => now, TimeSpan.FromMilliseconds(1200));
        var cover = new object();
        var nextCover = new object();

        var initial = cache.Resolve("yandex", "Sinking Deep", "Waves Under Water", MediaPlaybackState.Playing, cover, 42);
        Assert.Same(cover, initial.Cover);
        Assert.Equal(42, initial.ThumbnailHash);
        Assert.False(initial.IsGraceFallback);

        // Player pauses and transiently drops thumbnail stream for the same track
        var pausedWithNullThumb = cache.Resolve("yandex", "Sinking Deep", "Waves Under Water", MediaPlaybackState.Paused, null, 0);
        Assert.Same(cover, pausedWithNullThumb.Cover);
        Assert.Equal(42, pausedWithNullThumb.ThumbnailHash);
        Assert.False(pausedWithNullThumb.IsGraceFallback);

        // Player transiently emits empty metadata during pause transition
        var transientEmpty = cache.Resolve("yandex", string.Empty, string.Empty, MediaPlaybackState.Paused, null, 0);
        Assert.Same(cover, transientEmpty.Cover);
        Assert.Equal(42, transientEmpty.ThumbnailHash);
        Assert.False(transientEmpty.IsGraceFallback);

        // New track starts before its artwork arrives: hold previous cover during grace window
        var pendingNewTrack = cache.Resolve("yandex", "Another Track", "Another Artist", MediaPlaybackState.Playing, null, 0);
        Assert.Same(cover, pendingNewTrack.Cover);
        Assert.True(pendingNewTrack.IsGraceFallback);

        // Still within grace window (500ms later) -> keeps cover without flashing placeholder
        now = now.AddMilliseconds(500);
        var stillPending = cache.Resolve("yandex", "Another Track", "Another Artist", MediaPlaybackState.Playing, null, 0);
        Assert.Same(cover, stillPending.Cover);
        Assert.True(stillPending.IsGraceFallback);

        // If real artwork arrives in time -> replaces immediately and clears grace flag
        var arrived = cache.Resolve("yandex", "Another Track", "Another Artist", MediaPlaybackState.Playing, nextCover, 84);
        Assert.Same(nextCover, arrived.Cover);
        Assert.Equal(84, arrived.ThumbnailHash);
        Assert.False(arrived.IsGraceFallback);

        // Track changes again to a coverless track: holds during grace, then clears once grace expires
        var coverlessPending = cache.Resolve("yandex", "No Cover Track", "Indie", MediaPlaybackState.Playing, null, 0);
        Assert.Same(nextCover, coverlessPending.Cover);
        Assert.True(coverlessPending.IsGraceFallback);

        now = now.AddMilliseconds(1250);
        var expired = cache.Resolve("yandex", "No Cover Track", "Indie", MediaPlaybackState.Playing, null, 0);
        Assert.Null(expired.Cover);
        Assert.Equal(0, expired.ThumbnailHash);
        Assert.False(expired.IsGraceFallback);
    }

    [Fact]
    public void TrackCoverCache_ClearsOnStopCloseAndPrune()
    {
        var cache = new TrackCoverCache<object>();
        var cover = new object();

        cache.Resolve("yandex", "Sinking Deep", "Waves Under Water", MediaPlaybackState.Playing, cover, 99);
        var stopped = cache.Resolve("yandex", "Sinking Deep", "Waves Under Water", MediaPlaybackState.Stopped, null, 0);
        Assert.Null(stopped.Cover);
        Assert.Equal(0, stopped.ThumbnailHash);

        cache.Resolve("vivaldi", "Track A", "Artist A", MediaPlaybackState.Playing, cover, 77);
        cache.Prune(["yandex"]);
        var afterPrune = cache.Resolve("vivaldi", "Track A", "Artist A", MediaPlaybackState.Paused, null, 0);
        Assert.Null(afterPrune.Cover);
    }

    [Fact]
    public void VolumeFlyout_ShouldCloseOnlyAfterDeadlineWhenMouseIsNotHovering()
    {
        Assert.False(FluentFlyoutWPF.Windows.VolumeMixerWindow.ShouldCloseFlyout(
            nowTick: 1000, hideDeadlineTick: 2000, mouseOverVolume: false, mouseOverMedia: false));
        Assert.False(FluentFlyoutWPF.Windows.VolumeMixerWindow.ShouldCloseFlyout(
            nowTick: 2500, hideDeadlineTick: 2000, mouseOverVolume: true, mouseOverMedia: false));
        Assert.False(FluentFlyoutWPF.Windows.VolumeMixerWindow.ShouldCloseFlyout(
            nowTick: 2500, hideDeadlineTick: 2000, mouseOverVolume: false, mouseOverMedia: true));
        Assert.True(FluentFlyoutWPF.Windows.VolumeMixerWindow.ShouldCloseFlyout(
            nowTick: 2000, hideDeadlineTick: 2000, mouseOverVolume: false, mouseOverMedia: false));
        Assert.True(FluentFlyoutWPF.Windows.VolumeMixerWindow.ShouldCloseFlyout(
            nowTick: 2500, hideDeadlineTick: 2000, mouseOverVolume: false, mouseOverMedia: false));
    }

    [Fact]
    public void WindowSlideAnimator_EasingCurvesAndModeNormalization_WorkCorrectly()
    {
        Assert.Equal(FluentFlyoutWPF.Classes.FlyoutAnimationMode.None, FluentFlyoutWPF.Classes.WindowSlideAnimator.NormalizeMode(0));
        Assert.Equal(FluentFlyoutWPF.Classes.FlyoutAnimationMode.EdgeSlide, FluentFlyoutWPF.Classes.WindowSlideAnimator.NormalizeMode(1));
        Assert.Equal(FluentFlyoutWPF.Classes.FlyoutAnimationMode.ClassicFade, FluentFlyoutWPF.Classes.WindowSlideAnimator.NormalizeMode(2));
        Assert.Equal(FluentFlyoutWPF.Classes.FlyoutAnimationMode.EdgeSlide, FluentFlyoutWPF.Classes.WindowSlideAnimator.NormalizeMode(99));

        Assert.Equal(0.0, FluentFlyoutWPF.Classes.WindowSlideAnimator.EvaluateCubicEaseOut(0.0), 6);
        Assert.Equal(0.875, FluentFlyoutWPF.Classes.WindowSlideAnimator.EvaluateCubicEaseOut(0.5), 6);
        Assert.Equal(1.0, FluentFlyoutWPF.Classes.WindowSlideAnimator.EvaluateCubicEaseOut(1.0), 6);

        Assert.Equal(0.0, FluentFlyoutWPF.Classes.WindowSlideAnimator.EvaluateCubicEaseIn(0.0), 6);
        Assert.Equal(0.125, FluentFlyoutWPF.Classes.WindowSlideAnimator.EvaluateCubicEaseIn(0.5), 6);
        Assert.Equal(1.0, FluentFlyoutWPF.Classes.WindowSlideAnimator.EvaluateCubicEaseIn(1.0), 6);
    }

    [Fact]
    public void WindowSlideAnimator_ComputeOffscreenAndMonitorClip_PreventsCrossMonitorBleed()
    {
        var workArea = new System.Windows.Rect(0, 0, 2560, 1400);

        // Top-Left (3): slides out past left edge with clean bezel margin (-334 - 8 = -342)
        var (offLeft, offTop) = FluentFlyoutWPF.Classes.WindowSlideAnimator.ComputeOffscreenPosition(
            workArea, restLeftPx: 16, restTopPx: 16, widthPx: 334, heightPx: 200, position: 3);
        Assert.Equal(-342, offLeft);
        Assert.Equal(16, offTop);

        // Halfway across left bezel (x = -120): left 120px clipped so nothing bleeds onto left display
        var halfClip = FluentFlyoutWPF.Classes.WindowSlideAnimator.ComputeMonitorClip(
            workArea, windowLeftPx: -120, windowTopPx: 16, widthPx: 334, heightPx: 200);
        Assert.True(halfClip.NeedsClip);
        Assert.Equal(120, halfClip.Left);
        Assert.Equal(334, halfClip.Right);

        // At resting position (x = 16): no clipping, native DWM rounded corners untouched
        var restClip = FluentFlyoutWPF.Classes.WindowSlideAnimator.ComputeMonitorClip(
            workArea, windowLeftPx: 16, windowTopPx: 16, widthPx: 334, heightPx: 200);
        Assert.False(restClip.NeedsClip);

        // Top-Right (5): slides out past right edge with clean bezel margin (2560 + 8 = 2568)
        var (rightOffLeft, rightOffTop) = FluentFlyoutWPF.Classes.WindowSlideAnimator.ComputeOffscreenPosition(
            workArea, restLeftPx: 2210, restTopPx: 16, widthPx: 334, heightPx: 200, position: 5);
        Assert.Equal(2568, rightOffLeft);
        Assert.Equal(16, rightOffTop);

        // Multi-monitor clip detection: DISPLAY2 starts at Y=815, so Top-Left (Y=16..216) needs NO clip,
        // while Bottom-Left (Y=1150..1350) DOES intersect DISPLAY2 and needs clipping.
        var monitors = new[]
        {
            new FluentFlyoutWPF.Classes.Utils.MonitorUtil.MonitorInfo
            {
                deviceId = "DISPLAY3",
                monitorArea = new System.Windows.Rect(0, 0, 2560, 1440),
                workArea = workArea
            },
            new FluentFlyoutWPF.Classes.Utils.MonitorUtil.MonitorInfo
            {
                deviceId = "DISPLAY2",
                monitorArea = new System.Windows.Rect(-1920, 815, 1920, 1200),
                workArea = new System.Windows.Rect(-1920, 815, 1920, 1160)
            }
        };

        Assert.False(FluentFlyoutWPF.Classes.WindowSlideAnimator.IntersectsAnotherMonitor(
            monitors, "DISPLAY3", new System.Windows.Rect(-334, 16, 350, 200)));
        Assert.True(FluentFlyoutWPF.Classes.WindowSlideAnimator.IntersectsAnotherMonitor(
            monitors, "DISPLAY3", new System.Windows.Rect(-334, 1150, 350, 200)));
    }
}
