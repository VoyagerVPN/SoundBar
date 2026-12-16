// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Pano;
using FluentFlyout.Classes.Settings;
using System.Windows;
using Windows.Media.Control;
using static WindowsMediaController.MediaManager;

namespace FluentFlyoutWPF;

public partial class MainWindow
{
    private readonly PanoTrackContextSynchronizer _panoTrackContextSynchronizer = new();
    private PanoIntegrationMonitor? _panoMonitor;

    private void InitializePanoIntegration()
    {
        var processGateway = new PanoProcessGateway();
        var locator = new PanoInstallationLocator(processGateway, new PanoRegistryInstallReader());
        var logReader = new PanoLogTailReader();
        var pendingReader = new PanoPendingScrobbleReader();
        var changeWatcher = new PanoChangeWatcher();

        _panoMonitor = new PanoIntegrationMonitor(
            locator,
            processGateway,
            logReader,
            pendingReader,
            changeWatcher,
            () => SettingsManager.Current.PanoIntegrationEnabled,
            () => SettingsManager.Current.PanoExecutablePath);

        _panoMonitor.StatusChanged += PanoMonitor_StatusChanged;
        _panoTrackContextSynchronizer.Attach(_panoMonitor);
        _ = _panoMonitor.StartAsync();

        SyncPanoTrackContext(GetActiveMediaSession());
        ApplyPanoStatusToUi(_panoMonitor.CurrentStatus);
    }

    internal void OnPanoSettingsChanged()
    {
        _panoMonitor?.RequestRefresh();
        ApplyPanoStatusToUi(_panoMonitor?.CurrentStatus ?? PanoStatusSnapshot.Disabled);
        UpdateUILayout();
    }

    internal void OnPanoExecutablePathChanged()
    {
        _panoMonitor?.InvalidateInstallation();
    }

    internal async Task OpenOrFocusPanoAsync()
    {
        if (_panoMonitor == null)
            return;

        var result = await _panoMonitor.OpenOrFocusAsync();
        if (!result.Success && result.DetailsCode is PanoDetailsCode.NotInstalled or PanoDetailsCode.LaunchFailed)
        {
            string messageKey = result.DetailsCode == PanoDetailsCode.NotInstalled
                ? "PanoStatusNotInstalled"
                : "PanoLaunchFailed";
            string message = TryFindResource(messageKey)?.ToString() ?? "Pano Scrobbler could not be started";
            string title = TryFindResource("PanoLaunchErrorTitle")?.ToString() ?? "Pano Scrobbler";
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SyncPanoTrackContext(MediaSession? session)
    {
        if (_panoMonitor == null)
            return;

        if (session == null || !IsSessionAllowed(session) || session.ControlSession == null)
        {
            _panoTrackContextSynchronizer.Observe(null, null);
            return;
        }

        try
        {
            var props = TryGetMediaProperties(session.ControlSession);
            var playback = session.ControlSession.GetPlaybackInfo()?.PlaybackStatus;
            bool active = playback is GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;

            if (active)
                _panoTrackContextSynchronizer.Observe(props?.Artist, props?.Title);
            else
                _panoTrackContextSynchronizer.Observe(null, null);
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to sync track metadata to Pano monitor");
        }
    }

    private void PanoMonitor_StatusChanged(object? sender, PanoStatusSnapshot snapshot)
    {
        ApplyPanoStatusToUi(snapshot);
    }

    private void ApplyPanoStatusToUi(PanoStatusSnapshot snapshot)
    {
        Dispatcher.InvokeAsync(() =>
        {
            string tooltip = FormatPanoTooltip(snapshot);
            taskbarWindow?.Widget.UpdatePanoStatus(snapshot, tooltip);

            var settings = SettingsManager.Current;
            bool showFlyoutPano = settings.PanoIntegrationEnabled;
            bool inCorner = settings.PanoPositionInFlyout == 1;

            PanoStatusButtonLeft.Visibility = showFlyoutPano && !inCorner ? Visibility.Visible : Visibility.Collapsed;
            PanoStatusButtonCorner.Visibility = showFlyoutPano && inCorner ? Visibility.Visible : Visibility.Collapsed;

            PanoStatusButtonLeft.ToolTip = tooltip;
            PanoStatusButtonCorner.ToolTip = tooltip;

            Visibility errVis = snapshot.IsError ? Visibility.Visible : Visibility.Collapsed;
            Visibility okVis = snapshot.IsSubmitted ? Visibility.Visible : Visibility.Collapsed;

            PanoErrorDotLeft.Visibility = errVis;
            PanoErrorDotCorner.Visibility = errVis;
            PanoSuccessCheckLeft.Visibility = okVis;
            PanoSuccessCheckCorner.Visibility = okVis;
        });
    }

    private async void PanoStatusButton_Click(object sender, RoutedEventArgs e)
    {
        await OpenOrFocusPanoAsync();
    }

    internal static string FormatPanoTooltip(PanoStatusSnapshot snapshot)
    {
        string key = snapshot.DetailsCode switch
        {
            PanoDetailsCode.Disabled => "PanoStatusDisabled",
            PanoDetailsCode.NotInstalled => "PanoStatusNotInstalled",
            PanoDetailsCode.NotRunning => "PanoStatusNotRunning",
            PanoDetailsCode.Starting => "PanoStatusStarting",
            PanoDetailsCode.Running => "PanoStatusRunning",
            PanoDetailsCode.Waiting => "PanoStatusWaiting",
            PanoDetailsCode.Submitted => "PanoStatusSubmitted",
            PanoDetailsCode.Queued => "PanoStatusQueued",
            PanoDetailsCode.RecentOutOfMemory => "PanoStatusRecentOutOfMemory",
            PanoDetailsCode.LaunchFailed => "PanoLaunchFailed",
            _ => "PanoStatusUnavailable"
        };

        return Application.Current?.TryFindResource(key)?.ToString() ?? snapshot.DetailsCode.ToString();
    }

    private void DisposePanoIntegration()
    {
        if (_panoMonitor == null)
            return;

        _panoMonitor.StatusChanged -= PanoMonitor_StatusChanged;
        _panoTrackContextSynchronizer.Detach(_panoMonitor);
        _panoTrackContextSynchronizer.Dispose();
        try
        {
            _panoMonitor.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(1));
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Error disposing Pano monitor");
        }
        _panoMonitor = null;
    }
}
