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
}
