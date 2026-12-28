// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes;
using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Tray;
using FluentFlyoutWPF.Classes;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;

namespace FluentFlyoutWPF;

public partial class MainWindow
{
    private readonly TrayAudioIconRenderer _trayIconRenderer = new();
    private TrayWheelHook? _trayWheelHook;

    private void InitializeTrayAudio()
    {
        AttachTrayAudioToVolumeMixer();

        _trayWheelHook = new TrayWheelHook(nIcon);
        _trayWheelHook.WheelScrolled += OnTrayIconWheelScrolled;
        _trayWheelHook.Start();

        RefreshTrayAudioIndicator();
    }

    private void AttachTrayAudioToVolumeMixer()
    {
        if (volumeMixerWindow == null)
            return;

        volumeMixerWindow.ViewModel.PropertyChanged -= OnVolumeViewModelChangedForTray;
        volumeMixerWindow.ViewModel.ActiveDeviceChanged -= OnActiveAudioDeviceChangedForTray;
        volumeMixerWindow.ViewModel.PropertyChanged += OnVolumeViewModelChangedForTray;
        volumeMixerWindow.ViewModel.ActiveDeviceChanged += OnActiveAudioDeviceChangedForTray;
    }

    private void DetachTrayAudioFromVolumeMixer()
    {
        if (volumeMixerWindow == null)
            return;

        volumeMixerWindow.ViewModel.PropertyChanged -= OnVolumeViewModelChangedForTray;
        volumeMixerWindow.ViewModel.ActiveDeviceChanged -= OnActiveAudioDeviceChangedForTray;
    }

    internal void RefreshTrayWheelCaches(bool iconRecreated)
    {
        if (iconRecreated)
            _trayWheelHook?.InvalidateIdentityCache();
        else
            _trayWheelHook?.RefreshTaskbarRects();
    }

    private void CleanupTrayAudio()
    {
        DetachTrayAudioFromVolumeMixer();

        if (_trayWheelHook != null)
        {
            _trayWheelHook.WheelScrolled -= OnTrayIconWheelScrolled;
            _trayWheelHook.Dispose();
            _trayWheelHook = null;
        }
    }

    private void OnActiveAudioDeviceChangedForTray(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _secondaryVolumeWindow?.HideIfDevice(AudioDeviceMonitor.Instance.GetDefaultRenderDeviceId());
            RefreshTrayAudioIndicator();
        });
    }

    private void OnVolumeViewModelChangedForTray(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModels.VolumeMixerViewModel.MasterVolume)
            or nameof(ViewModels.VolumeMixerViewModel.IsMasterMuted)
            or nameof(ViewModels.VolumeMixerViewModel.EndpointType)
            or nameof(ViewModels.VolumeMixerViewModel.DeviceName))
        {
            Dispatcher.InvokeAsync(() => RefreshTrayAudioIndicator());
        }
    }

    internal void RefreshAudioEndpointDisplay()
    {
        volumeMixerWindow?.ViewModel.RefreshEndpointMetadata();
        RefreshTrayAudioIndicator();
    }

    internal void RefreshTrayAudioIndicator(bool forceIconRedraw = false)
    {
        if (_isCleaningUp)
            return;

        if (forceIconRedraw)
            _trayIconRenderer.InvalidateCache();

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
        var (displayName, endpointType) = ResolveCurrentPlaybackInfo(vm.CurrentDeviceId, vm.DeviceName, vm.EndpointType);

        WindowsThemeDetector.GetWindowsTheme(out _, out var systemTheme);
        bool isDarkTaskbar = systemTheme == WindowsThemeDetector.ThemeMode.Dark;

        nIcon.Icon = _trayIconRenderer.Render(endpointType, percent, isMuted, isDarkTaskbar);

        string mutedLabel = TryFindResource("TrayIcon_MutedLabel")?.ToString() ?? "Muted";
        nIcon.TooltipText = TrayAudioLogic.FormatTooltip(displayName, percent, isMuted, mutedLabel);
    }

    private static (string DisplayName, AudioEndpointType EndpointType) ResolveCurrentPlaybackInfo(
        string? currentDeviceId,
        string fallbackFriendlyName,
        AudioEndpointType fallbackEndpointType)
    {
        // Resolve alias and icon override in-memory from SettingsManager (zero STA COM calls).
        if (!string.IsNullOrWhiteSpace(currentDeviceId))
        {
            var alias = SettingsManager.Current.AudioDeviceAliases
                .FirstOrDefault(a => string.Equals(a.DeviceId, currentDeviceId, StringComparison.OrdinalIgnoreCase));

            if (alias != null)
            {
                string name = !string.IsNullOrWhiteSpace(alias.Alias)
                    ? alias.Alias
                    : fallbackFriendlyName;
                AudioEndpointType type = alias.IconOverride ?? fallbackEndpointType;
                return (string.IsNullOrWhiteSpace(name) ? "SoundBar" : name, type);
            }
        }

        string fallback = string.IsNullOrWhiteSpace(fallbackFriendlyName) ? "SoundBar" : fallbackFriendlyName;
        return (fallback, fallbackEndpointType);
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

        if (SettingsManager.Current.TrayScrollFeedbackMode == 0)
        {
            volumeMixerWindow?.ShowFlyout(startExpanded: false);
        }
    }

    private void nIcon_MiddleClick(Wpf.Ui.Tray.Controls.NotifyIcon sender, RoutedEventArgs e)
    {
        var vm = volumeMixerWindow?.ViewModel;
        if (vm == null)
            return;

        vm.IsMasterMuted = !vm.IsMasterMuted;
        RefreshTrayAudioIndicator();

        if (SettingsManager.Current.TrayScrollFeedbackMode == 0)
        {
            volumeMixerWindow?.ShowFlyout(startExpanded: false);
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
