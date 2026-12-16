// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Media;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Utils;
using System.Windows;
using System.Windows.Media;
using Windows.Media.Control;
using static WindowsMediaController.MediaManager;

namespace FluentFlyoutWPF;

public partial class MainWindow
{
    private MediaFlyoutStateMachine? _flyoutStateMachine;

    internal MediaFlyoutStateMachine FlyoutStateMachine =>
        _flyoutStateMachine ??= new MediaFlyoutStateMachine(BuildCurrentLayoutConfig());

    internal static MediaFlyoutLayoutConfig BuildCurrentLayoutConfig()
    {
        var s = SettingsManager.Current;
        return new MediaFlyoutLayoutConfig(
            CompactLayout: s.CompactLayout,
            RepeatEnabled: s.RepeatEnabled,
            ShuffleEnabled: s.ShuffleEnabled,
            PlayerInfoEnabled: s.PlayerInfoEnabled,
            PanoLeftVisible: s.PanoIntegrationEnabled && s.PanoPositionInFlyout == 0,
            SeekbarSettingEnabled: s.SeekbarEnabled,
            AlwaysDisplay: s.MediaFlyoutAlwaysDisplay);
    }

    public IReadOnlyList<MediaSession> GetSwitchableSessions()
    {
        return mediaManager.CurrentMediaSessions.Values.Where(IsSessionAllowed).ToList();
    }

    internal MediaFlyoutState SyncStateMachineFromMediaManager()
    {
        var allowed = GetSwitchableSessions();
        List<MediaSessionSnapshot> snapshots = new(allowed.Count);

        foreach (var session in allowed)
        {
            if (string.IsNullOrWhiteSpace(session.Id))
                continue;

            (string playerName, _) = MediaPlayerData.GetAndCacheMediaPlayerData(session.Id);
            string title = string.Empty;
            string artist = string.Empty;
            MediaPlaybackState playbackState = MediaPlaybackState.Closed;
            bool supportsSeekbar = false;
            TimeSpan position = TimeSpan.Zero;
            TimeSpan duration = TimeSpan.Zero;

            try
            {
                if (session.ControlSession != null)
                {
                    var info = session.ControlSession.GetPlaybackInfo();
                    if (info != null)
                        playbackState = (MediaPlaybackState)info.PlaybackStatus;

                    var props = TryGetMediaProperties(session.ControlSession);
                    if (props != null)
                    {
                        title = props.Title ?? string.Empty;
                        artist = props.Artist ?? string.Empty;
                    }

                    var timeline = session.ControlSession.GetTimelineProperties();
                    if (timeline != null)
                    {
                        duration = timeline.EndTime > TimeSpan.Zero ? timeline.EndTime : timeline.MaxSeekTime;
                        supportsSeekbar = timeline.MaxSeekTime.TotalSeconds >= 1.0 && duration > TimeSpan.Zero;
                        if (supportsSeekbar)
                        {
                            position = timeline.Position;
                            if (playbackState == MediaPlaybackState.Playing && timeline.LastUpdatedTime != default)
                                position += DateTimeOffset.Now - timeline.LastUpdatedTime;
                            position = TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, duration.Ticks));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Failed to snapshot media session {SessionId}", session.Id);
            }

            snapshots.Add(new MediaSessionSnapshot(
                Id: session.Id,
                PlayerName: string.IsNullOrWhiteSpace(playerName) ? session.Id : playerName,
                Title: title,
                Artist: artist,
                PlaybackState: playbackState,
                SupportsSeekbar: supportsSeekbar,
                Position: position,
                Duration: duration));
        }

        string? focusedId = mediaManager.GetFocusedSession()?.Id;
        FlyoutStateMachine.UpdateLayoutConfig(BuildCurrentLayoutConfig());
        var state = FlyoutStateMachine.OnSessionsUpdated(snapshots, focusedId);
        string targetPinned = state.PinnedSessionId ?? string.Empty;
        if (!string.Equals(SettingsManager.Current.PinnedSessionId, targetPinned, StringComparison.Ordinal))
            SettingsManager.Current.PinnedSessionId = targetPinned;
        return state;
    }

    public void PinSession(string? sessionId)
    {
        SyncStateMachineFromMediaManager();
        var state = FlyoutStateMachine.OnUserSelectedSession(sessionId ?? string.Empty);
        string targetPinned = state.PinnedSessionId ?? string.Empty;
        if (!string.Equals(SettingsManager.Current.PinnedSessionId, targetPinned, StringComparison.Ordinal))
            SettingsManager.Current.PinnedSessionId = targetPinned;

        var active = GetActiveMediaSession();
        if (active != null && !string.IsNullOrWhiteSpace(active.Id))
            _mediaCommandRouter.ObservePlayingSession(active.Id);

        ApplyFlyoutStateToUi(state, active);
        UpdateTaskbar();
        SyncPanoTrackContext(active);

        if (state.ShouldResetAutoHideTimer && active != null)
            ShowMediaFlyout();
    }

    internal void ApplyFlyoutStateToUi(MediaFlyoutState state, MediaSession? activeSession)
    {
        Dispatcher.Invoke(() =>
        {
            ApplyLayoutMetrics(state.Layout);
            RenderSessionPicker(state);

            if (activeSession != null)
                UpdateUI(activeSession);

            if (state.ShowSeekbar && state.ActiveSession is { } snap)
            {
                Seekbar.Maximum = snap.Duration.TotalSeconds;
                SeekbarMaxDuration.Text = snap.Duration.ToString(snap.Duration.Hours > 0 ? @"hh\:mm\:ss" : @"mm\:ss");
                UpdateSeekbarCurrentDuration(snap.Position);
            }
            else
            {
                Seekbar.Value = 0;
                SeekbarCurrentDuration.Text = "-:--";
                SeekbarMaxDuration.Text = "-:--";
            }

            if (activeSession?.ControlSession != null)
                HandlePlayBackState(activeSession.ControlSession.GetPlaybackInfo()?.PlaybackStatus);
            else
                HandlePlayBackState(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed);
        });
    }

    internal void ApplyLayoutMetrics(MediaFlyoutLayoutMetrics metrics)
    {
        bool sizeChanged = Math.Abs(Height - metrics.WindowHeight) > 0.5 || Math.Abs(Width - metrics.WindowWidth) > 0.5;
        Height = metrics.WindowHeight;
        Width = metrics.WindowWidth;
        BodyStackPanel.Width = metrics.BodyWidth;
        SongInfoStackPanel.Width = metrics.SongInfoWidth;

        if (SettingsManager.Current.CompactLayout)
        {
            BodyStackPanel.Orientation = System.Windows.Controls.Orientation.Horizontal;
            ControlsStackPanelContainer.Margin = new Thickness(2, 0, 0, 0);
            ControlsStackPanelContainer.Width = SettingsManager.Current.MediaFlyoutAlwaysDisplay ? 148 : 104;
            ControlsStackPanelContainer.HorizontalAlignment = HorizontalAlignment.Left;
            ControlsStackPanel.HorizontalAlignment = HorizontalAlignment.Left;
            MediaIdButton.Visibility = Visibility.Collapsed;
            SongImageBorder.Margin = new Thickness(0);
            SongImageBorder.Height = 36;
            SongInfoStackPanel.Margin = new Thickness(8, 0, 0, 0);
        }
        else
        {
            bool centerControlsWithSongInfo = SettingsManager.Current.CenterTitleArtist;
            BodyStackPanel.Orientation = System.Windows.Controls.Orientation.Vertical;
            ControlsStackPanelContainer.Margin = new Thickness(8, 8, 0, 0);
            ControlsStackPanelContainer.Width = double.NaN;
            ControlsStackPanelContainer.HorizontalAlignment = HorizontalAlignment.Stretch;
            ControlsStackPanel.HorizontalAlignment = centerControlsWithSongInfo ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            if (centerControlsWithSongInfo)
            {
                var (leftBal, rightBal) = MediaFlyoutLayoutCalculator.CalculateCenteredPlayBalance(
                    panoLeftVisible: SettingsManager.Current.PanoIntegrationEnabled && SettingsManager.Current.PanoPositionInFlyout == 0,
                    repeatEnabled: SettingsManager.Current.RepeatEnabled,
                    shuffleEnabled: SettingsManager.Current.ShuffleEnabled,
                    closeButtonVisible: false);
                ControlsStackPanel.Margin = new Thickness(leftBal, 0, rightBal, 0);
            }
            else
            {
                ControlsStackPanel.Margin = new Thickness(0);
            }
            // App indicator lives exclusively in the bottom session bar
            MediaIdButton.Visibility = Visibility.Collapsed;
            SongImageBorder.Margin = new Thickness(6);
            SongImageBorder.Height = 82;
            SongInfoStackPanel.Margin = new Thickness(8, 0, 0, 0);
        }

        var alignment = SettingsManager.Current.CenterTitleArtist ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        SongTitle.HorizontalAlignment = alignment;
        SongArtist.HorizontalAlignment = alignment;

        SeekbarWrapper.Visibility = metrics.ShowSeekbar ? Visibility.Visible : Visibility.Collapsed;
        SessionPickerBorder.Visibility = metrics.ShowSessionPicker ? Visibility.Visible : Visibility.Collapsed;

        if (sizeChanged)
        {
            volumeMixerWindow?.SyncPositionWithMediaFlyout();
            SyncDeviceSwitchFlyoutPosition();
        }
    }

    private void RenderSessionPicker(MediaFlyoutState state)
    {
        SessionPickerBorder.Visibility = state.ShowSessionPicker ? Visibility.Visible : Visibility.Collapsed;
        SessionPickerPanel.Items.Clear();

        if (!state.ShowSessionPicker)
            return;

        foreach (var session in state.Sessions)
        {
            bool isActive = string.Equals(session.Id, state.ActiveSessionId, StringComparison.OrdinalIgnoreCase);
            bool isPlaying = session.PlaybackState == MediaPlaybackState.Playing;
            (_, ImageSource? icon) = MediaPlayerData.GetAndCacheMediaPlayerData(session.Id);

            var btn = new System.Windows.Controls.Button
            {
                Height = 26,
                MinWidth = 60,
                MaxWidth = 126,
                Margin = new Thickness(2),
                Padding = new Thickness(6, 0, 6, 0),
                Focusable = false,
                Opacity = isActive || isPlaying ? 1.0 : 0.6,
                ToolTip = session.PlayerName,
                Tag = session.Id
            };

            if (isActive)
            {
                btn.BorderThickness = new Thickness(1);
                var accentBrush = TryFindResource("MicaWPF.Brushes.SystemAccentColorSecondary") as Brush;
                btn.BorderBrush = accentBrush;
                btn.Background = accentBrush is SolidColorBrush scb
                    ? new SolidColorBrush(scb.Color) { Opacity = 0.18 }
                    : Brushes.Transparent;
            }
            else
            {
                btn.BorderThickness = new Thickness(0);
                btn.Background = Brushes.Transparent;
            }

            var panel = new System.Windows.Controls.StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (icon != null)
            {
                panel.Children.Add(new System.Windows.Controls.Image
                {
                    Source = icon,
                    Width = 14,
                    Height = 14,
                    Margin = new Thickness(0, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            string shortName = session.PlayerName.Length > 12 ? session.PlayerName[..12] + "…" : session.PlayerName;
            panel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = shortName,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            });

            btn.Content = panel;
            btn.Click += (_, _) =>
            {
                if (btn.Tag is string clickedId)
                {
                    if (isActive && state.Sessions.Count == 1)
                        _ = TryOpenMediaPlayerAsync();
                    else if (isActive)
                        _ = TryOpenMediaPlayerAsync();
                    else
                        PinSession(clickedId);
                }
            };

            SessionPickerPanel.Items.Add(btn);
        }
    }

    internal void RefreshSessionPicker()
    {
        var state = SyncStateMachineFromMediaManager();
        Dispatcher.Invoke(() =>
        {
            ApplyLayoutMetrics(state.Layout);
            RenderSessionPicker(state);
        });
    }

    internal void PopulateSessionSwitcherMenu(System.Windows.Controls.ItemsControl menu)
    {
        var state = SyncStateMachineFromMediaManager();
        string autoText = TryFindResource("SessionSwitcherAuto") as string ?? "Automatic";

        foreach (var item in menu.Items.OfType<System.Windows.Controls.MenuItem>())
            item.Click -= SessionMenuItem_Click;
        menu.Items.Clear();

        var autoItem = new System.Windows.Controls.MenuItem
        {
            Header = autoText,
            IsCheckable = true,
            IsChecked = string.IsNullOrEmpty(state.PinnedSessionId),
            Tag = string.Empty
        };
        autoItem.Click += SessionMenuItem_Click;
        menu.Items.Add(autoItem);
        menu.Items.Add(new System.Windows.Controls.Separator());

        foreach (var session in state.Sessions)
        {
            (_, ImageSource? appIcon) = MediaPlayerData.GetAndCacheMediaPlayerData(session.Id);
            string trackLabel = string.IsNullOrWhiteSpace(session.Artist)
                ? session.Title
                : $"{session.Title} - {session.Artist}";

            var item = new System.Windows.Controls.MenuItem
            {
                Header = session.PlayerName,
                ToolTip = string.IsNullOrEmpty(trackLabel) ? session.Id : $"{trackLabel}\n{session.Id}",
                IsCheckable = true,
                IsChecked = string.Equals(session.Id, state.PinnedSessionId, StringComparison.OrdinalIgnoreCase),
                Tag = session.Id,
                FontWeight = session.PlaybackState == MediaPlaybackState.Playing ? FontWeights.Bold : FontWeights.Normal
            };

            if (appIcon != null)
                item.Icon = new System.Windows.Controls.Image { Source = appIcon, Width = 16, Height = 16 };

            item.Click += SessionMenuItem_Click;
            menu.Items.Add(item);
        }
    }

    private void SessionMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem { Tag: string sessionId }) return;
        PinSession(string.IsNullOrEmpty(sessionId) ? null : sessionId);
    }
}
