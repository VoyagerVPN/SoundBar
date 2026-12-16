// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes;
using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Tray;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Windows;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;

namespace FluentFlyoutWPF;

public partial class MainWindow
{
    private readonly TrayAudioIconRenderer _trayIconRenderer = new();
    private TrayWheelHook? _trayWheelHook;
    private TrayVolumePopupWindow? _trayVolumePopup;

    private void InitializeTrayAudio()
    {
        if (volumeMixerWindow != null)
        {
            volumeMixerWindow.ViewModel.PropertyChanged += OnVolumeViewModelChangedForTray;
        }

        _trayWheelHook = new TrayWheelHook(nIcon);
        _trayWheelHook.WheelScrolled += OnTrayIconWheelScrolled;
        _trayWheelHook.Start();

        RefreshTrayAudioIndicator();
    }

    private void CleanupTrayAudio()
    {
        if (volumeMixerWindow != null)
        {
            volumeMixerWindow.ViewModel.PropertyChanged -= OnVolumeViewModelChangedForTray;
        }

        if (_trayWheelHook != null)
        {
            _trayWheelHook.WheelScrolled -= OnTrayIconWheelScrolled;
            _trayWheelHook.Dispose();
            _trayWheelHook = null;
        }

        try
        {
            _trayVolumePopup?.Close();
            _trayVolumePopup = null;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to close TrayVolumePopupWindow during cleanup");
        }
    }

    private void OnVolumeViewModelChangedForTray(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModels.VolumeMixerViewModel.MasterVolume)
            or nameof(ViewModels.VolumeMixerViewModel.IsMasterMuted)
            or nameof(ViewModels.VolumeMixerViewModel.EndpointType)
            or nameof(ViewModels.VolumeMixerViewModel.DeviceName))
        {
            Dispatcher.InvokeAsync(RefreshTrayAudioIndicator);
        }
    }

    internal void RefreshTrayAudioIndicator()
    {
        if (_isCleaningUp)
            return;

        if (!SettingsManager.Current.DynamicAudioTrayIcon)
        {
            nIcon.TooltipText = "SoundBar";
            ThemeManager.UpdateTrayIcon();
            return;
        }

        var vm = volumeMixerWindow?.ViewModel;
        if (vm == null)
            return;

        int percent = (int)Math.Round(Math.Clamp(vm.MasterVolume, 0f, 1f) * 100f);
        bool isMuted = vm.IsMasterMuted || percent == 0;
        string displayName = ResolveCurrentPlaybackDisplayName(vm.DeviceName);
        AudioEndpointType endpointType = AudioDeviceMonitor.InferEndpointTypeFromName(displayName)
            ?? vm.EndpointType;

        WindowsThemeDetector.GetWindowsTheme(out _, out var systemTheme);
        bool isDarkTaskbar = systemTheme == WindowsThemeDetector.ThemeMode.Dark;

        nIcon.Icon = _trayIconRenderer.Render(endpointType, percent, isMuted, isDarkTaskbar);

        string mutedLabel = TryFindResource("TrayIcon_MutedLabel")?.ToString() ?? "Muted";
        // Suppress native Windows tray tooltip while our compact volume popup is visible so they never overlap
        nIcon.TooltipText = _trayVolumePopup?.IsPopupOpen == true
            ? string.Empty
            : TrayAudioLogic.FormatTooltip(displayName, percent, isMuted, mutedLabel);
    }

    private string ResolveCurrentPlaybackDisplayName(string fallbackFriendlyName)
    {
        try
        {
            var playbackDevices = AudioSwitchService.GetDevices(AudioDeviceKind.Playback);
            var active = playbackDevices?.FirstOrDefault(d => d.IsDefault);
            if (active != null && !string.IsNullOrWhiteSpace(active.DisplayName))
                return active.DisplayName;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Could not resolve playback alias for tray tooltip");
        }

        return string.IsNullOrWhiteSpace(fallbackFriendlyName) ? "SoundBar" : fallbackFriendlyName;
    }

    private void OnTrayIconWheelScrolled(int wheelDelta, Rect iconScreenRectPx)
    {
        var vm = volumeMixerWindow?.ViewModel;
        if (vm == null)
            return;

        int step = SettingsManager.Current.TrayScrollVolumeStep;
        var next = TrayAudioLogic.ComputeNextVolume(vm.MasterVolume, vm.IsMasterMuted, wheelDelta, step);

        if (next.ShouldUnmute)
            vm.IsMasterMuted = false;

        vm.MasterVolume = next.NewVolume;
        RefreshTrayAudioIndicator();
        ShowTrayVolumeFeedback(next.NewPercent, vm.IsMasterMuted, iconScreenRectPx);
    }

    private void nIcon_MiddleClick(Wpf.Ui.Tray.Controls.NotifyIcon sender, RoutedEventArgs e)
    {
        var vm = volumeMixerWindow?.ViewModel;
        if (vm == null)
            return;

        vm.IsMasterMuted = !vm.IsMasterMuted;
        RefreshTrayAudioIndicator();

        Rect? iconRect = _trayWheelHook != null && _trayWheelHook.TryGetIconScreenRect(out var rect)
            ? rect
            : null;
        int percent = (int)Math.Round(Math.Clamp(vm.MasterVolume, 0f, 1f) * 100f);
        ShowTrayVolumeFeedback(percent, vm.IsMasterMuted, iconRect);
    }

    private void ShowTrayVolumeFeedback(int volumePercent, bool isMuted, Rect? iconScreenRectPx)
    {
        var vm = volumeMixerWindow?.ViewModel;
        if (vm == null)
            return;

        switch (SettingsManager.Current.TrayScrollFeedbackMode)
        {
            case 0: // Full Volume Flyout
                volumeMixerWindow?.ShowFlyout(startExpanded: false);
                break;
            case 1: // Compact popup near tray icon
                if (_trayVolumePopup == null)
                {
                    _trayVolumePopup = new TrayVolumePopupWindow();
                    _trayVolumePopup.PopupVisibilityChanged += _ => Dispatcher.InvokeAsync(RefreshTrayAudioIndicator);
                }
                string popupLabel = ResolveCurrentPlaybackDisplayName(vm.DeviceName);
                AudioEndpointType popupEndpoint = AudioDeviceMonitor.InferEndpointTypeFromName(popupLabel)
                    ?? vm.EndpointType;
                _trayVolumePopup.ShowVolume(
                    popupEndpoint,
                    popupLabel,
                    volumePercent,
                    isMuted,
                    iconScreenRectPx);
                break;
            default: // Silent (icon + tooltip only)
                break;
        }
    }

    private void NotifyIconClassicSound_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("control.exe", "mmsys.cpl sounds") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to open classic Windows Sound dialog");
        }
    }

    private void NotifyIconSoundSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to open Windows Sound settings");
        }
    }
}
