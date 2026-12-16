// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Utils;
using System.Windows;
using System.Windows.Media;
using Windows.Media.Control;
using static WindowsMediaController.MediaManager;

namespace FluentFlyoutWPF;

public partial class MainWindow
{
    public IReadOnlyList<MediaSession> GetSwitchableSessions()
    {
        return mediaManager.CurrentMediaSessions.Values.Where(IsSessionAllowed).ToList();
    }

    public void PinSession(string? sessionId)
    {
        SettingsManager.Current.PinnedSessionId = sessionId ?? string.Empty;
        var active = GetActiveMediaSession();
        if (active != null && !string.IsNullOrWhiteSpace(active.Id))
            _mediaCommandRouter.ObservePlayingSession(active.Id);

        RefreshFilteredMedia();
        SyncPanoTrackContext(active);

        if (IsVisible && active != null)
        {
            if (_seekBarEnabled && active.ControlSession != null)
            {
                var playbackStatus = active.ControlSession.GetPlaybackInfo().PlaybackStatus;
                var timeline = active.ControlSession.GetTimelineProperties();
                if (timeline.EndTime > TimeSpan.Zero)
                {
                    var position = timeline.Position;
                    if (playbackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing && timeline.LastUpdatedTime != default)
                        position += DateTimeOffset.Now - timeline.LastUpdatedTime;
                    UpdateSeekbarCurrentDuration(TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, timeline.EndTime.Ticks)));
                }
            }

            // Keep the flyout open after switching sources
            ShowMediaFlyout();
        }
    }

    internal void RefreshSessionPicker()
    {
        Dispatcher.Invoke(() =>
        {
            var validSessions = GetSwitchableSessions();
            bool show = validSessions.Count > 1;

            SessionPickerBorder.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            SessionPickerPanel.Items.Clear();

            int extraHeight = SettingsManager.Current.SeekbarEnabled && _mediaSessionSupportsSeekbar ? 36 : 0;
            int pickerHeight = show ? 36 : 0;
            Height = (SettingsManager.Current.CompactLayout ? 60 : 112) + extraHeight + pickerHeight;

            if (!show)
                return;

            var activeSession = GetActiveMediaSession();

            foreach (var session in validSessions)
            {
                bool isActive = activeSession != null && string.Equals(session.Id, activeSession.Id, StringComparison.OrdinalIgnoreCase);
                (string playerName, ImageSource? icon) = MediaPlayerData.GetAndCacheMediaPlayerData(session.Id);

                var playStatus = session.ControlSession?.GetPlaybackInfo()?.PlaybackStatus;
                bool isPlaying = playStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

                var btn = new System.Windows.Controls.Button
                {
                    Height = 26,
                    MinWidth = 60,
                    MaxWidth = 126,
                    Margin = new Thickness(2),
                    Padding = new Thickness(6, 0, 6, 0),
                    Focusable = false,
                    Opacity = isActive || isPlaying ? 1.0 : 0.6,
                    ToolTip = playerName,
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

                string shortName = playerName.Length > 12 ? playerName[..12] + "…" : playerName;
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
                        PinSession(clickedId);
                };

                SessionPickerPanel.Items.Add(btn);
            }
        });
    }

    private void ShowSessionSwitcherMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu
        {
            PlacementTarget = MediaIdButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top
        };

        PopulateSessionSwitcherMenu(menu);
        menu.IsOpen = true;
    }

    internal void PopulateSessionSwitcherMenu(System.Windows.Controls.ItemsControl menu)
    {
        var sessions = GetSwitchableSessions();
        string pinnedId = SettingsManager.Current.PinnedSessionId;
        string autoText = TryFindResource("SessionSwitcherAuto") as string ?? string.Empty;

        // Clear existing items and events
        foreach (var item in menu.Items.OfType<System.Windows.Controls.MenuItem>())
        {
            item.Click -= SessionMenuItem_Click;
        }
        menu.Items.Clear();

        var autoItem = new System.Windows.Controls.MenuItem
        {
            Header = autoText,
            IsCheckable = true,
            IsChecked = string.IsNullOrEmpty(pinnedId),
            Tag = string.Empty
        };
        autoItem.Click += SessionMenuItem_Click;
        menu.Items.Add(autoItem);
        menu.Items.Add(new System.Windows.Controls.Separator());

        foreach (var session in sessions)
        {
            string sessionId = session.Id ?? string.Empty;
            (string appName, ImageSource? appIcon) = MediaPlayerData.GetAndCacheMediaPlayerData(sessionId);

            string trackLabel = string.Empty;
            bool isPlaying = false;
            try
            {
                if (session.ControlSession != null)
                {
                    isPlaying = session.ControlSession.GetPlaybackInfo()?.PlaybackStatus
                        == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    var props = TryGetMediaProperties(session.ControlSession);
                    if (props != null && (!string.IsNullOrWhiteSpace(props.Title) || !string.IsNullOrWhiteSpace(props.Artist)))
                        trackLabel = string.IsNullOrWhiteSpace(props.Artist) ? props.Title : $"{props.Title} - {props.Artist}";
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to read properties for session {SessionId}", sessionId);
            }

            var item = new System.Windows.Controls.MenuItem
            {
                Header = appName,
                ToolTip = string.IsNullOrEmpty(trackLabel) ? sessionId : $"{trackLabel}\n{sessionId}",
                IsCheckable = true,
                IsChecked = sessionId == pinnedId,
                Tag = sessionId,
                FontWeight = isPlaying ? FontWeights.Bold : FontWeights.Normal
            };

            if (appIcon != null)
            {
                item.Icon = new System.Windows.Controls.Image
                {
                    Source = appIcon,
                    Width = 16,
                    Height = 16
                };
            }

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