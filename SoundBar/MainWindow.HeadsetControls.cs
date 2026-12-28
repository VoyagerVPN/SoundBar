// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Windows;

namespace FluentFlyoutWPF;

public partial class MainWindow
{
    // TODO: Commented out lines are heuristic checks for play/pause toggles that aren't completely reliable, so they are disabled for now. If a better method is found, they can be re-enabled.

    private ExternalVolumeMonitor? _externalVolumeMonitor;
    private SecondaryDeviceVolumeMonitor? _secondaryDeviceVolumeMonitor;
    private SecondaryVolumeWindow? _secondaryVolumeWindow;
    //private readonly Dictionary<string, GlobalSystemMediaTransportControlsSessionPlaybackStatus> _lastPlaybackStatuses = [];

    private void InitializeHeadsetControls()
    {
        //foreach (var session in mediaManager.CurrentMediaSessions.Values)
        //    UpdateLastPlaybackStatus(session);

        //mediaManager.OnAnyPlaybackStateChanged += HeadsetControls_OnPlaybackStateChanged;
        //mediaManager.OnAnySessionClosed += HeadsetControls_OnSessionClosed;

        _externalVolumeMonitor = new ExternalVolumeMonitor();
        _externalVolumeMonitor.ExternalVolumeChanged += HeadsetControls_OnExternalVolumeChanged;

        _secondaryDeviceVolumeMonitor = new SecondaryDeviceVolumeMonitor();
        _secondaryDeviceVolumeMonitor.SecondaryVolumeChanged += HeadsetControls_OnSecondaryDeviceVolumeChanged;
    }

    private void DisposeHeadsetControls()
    {
        //mediaManager.OnAnyPlaybackStateChanged -= HeadsetControls_OnPlaybackStateChanged;
        //mediaManager.OnAnySessionClosed -= HeadsetControls_OnSessionClosed;

        if (_externalVolumeMonitor != null)
        {
            _externalVolumeMonitor.ExternalVolumeChanged -= HeadsetControls_OnExternalVolumeChanged;
            _externalVolumeMonitor.Dispose();
            _externalVolumeMonitor = null;
        }

        if (_secondaryDeviceVolumeMonitor != null)
        {
            _secondaryDeviceVolumeMonitor.SecondaryVolumeChanged -= HeadsetControls_OnSecondaryDeviceVolumeChanged;
            _secondaryDeviceVolumeMonitor.Dispose();
            _secondaryDeviceVolumeMonitor = null;
        }

        if (_secondaryVolumeWindow?.IsLoaded == true)
            _secondaryVolumeWindow.Close();
        _secondaryVolumeWindow = null;
    }

    private void HeadsetControls_OnExternalVolumeChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!SettingsManager.Current.MediaFlyoutVolumeKeysExcluded)
                TryShowMediaFlyoutDebounced();

            ShowVolumeFlyout();
        });
    }

    private void HeadsetControls_OnSecondaryDeviceVolumeChanged(object? sender, SecondaryDeviceVolumeEventArgs e)
    {
        if (!SettingsManager.Current.VolumeControlEnabled)
            return;

        Dispatcher.BeginInvoke(() =>
        {
            if (_isCleaningUp || _secondaryDeviceVolumeMonitor == null)
                return;

            _secondaryVolumeWindow ??= new SecondaryVolumeWindow(_secondaryDeviceVolumeMonitor);
            _secondaryVolumeWindow.ShowSecondaryVolume(e);
        });
    }

    //    private void HeadsetControls_OnPlaybackStateChanged(MediaSession mediaSession, GlobalSystemMediaTransportControlsSessionPlaybackInfo? playbackInfo = null)
    //    {
    //        var (previousStatus, currentStatus) = UpdateLastPlaybackStatus(mediaSession, playbackInfo);

    //        bool isPlayPauseToggle =
    //            (previousStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing && currentStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused) ||
    //            (previousStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused && currentStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);

    //        if (!isPlayPauseToggle || LocalInputDetector.HadInputWithin(LocalInputGracePeriodMs))
    //            return;

    //        Dispatcher.BeginInvoke(() =>
    //        {
    //            if (GetActiveMediaSession()?.Id != mediaSession.Id)
    //                return;

    //#if DEBUG
    //            Logger.Debug("Play/pause without key press detected: " + mediaSession.Id + " " + currentStatus);
    //#endif
    //            TryShowMediaFlyoutDebounced();
    //        });
    //    }

    //    private void HeadsetControls_OnSessionClosed(MediaSession mediaSession)
    //    {
    //        lock (_lastPlaybackStatuses)
    //            _lastPlaybackStatuses.Remove(mediaSession.Id);
    //    }

    //    private (GlobalSystemMediaTransportControlsSessionPlaybackStatus? Previous, GlobalSystemMediaTransportControlsSessionPlaybackStatus? Current)
    //        UpdateLastPlaybackStatus(MediaSession mediaSession, GlobalSystemMediaTransportControlsSessionPlaybackInfo? playbackInfo = null)
    //    {
    //        // sometimes mediaSession.ControlSession can be null
    //        var currentStatus = playbackInfo?.PlaybackStatus ?? mediaSession.ControlSession?.GetPlaybackInfo()?.PlaybackStatus;
    //        if (currentStatus == null)
    //            return (null, null);

    //        lock (_lastPlaybackStatuses)
    //        {
    //            GlobalSystemMediaTransportControlsSessionPlaybackStatus? previousStatus =
    //                _lastPlaybackStatuses.TryGetValue(mediaSession.Id, out var lastStatus) ? lastStatus : null;

    //            _lastPlaybackStatuses[mediaSession.Id] = currentStatus.Value;
    //            return (previousStatus, currentStatus);
    //        }
    //    }
}