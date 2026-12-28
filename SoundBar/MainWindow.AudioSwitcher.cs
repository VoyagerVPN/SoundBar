// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Windows;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace FluentFlyoutWPF;

public partial class MainWindow
{
    internal AudioSwitchService AudioSwitchService { get; } = new();
    private readonly GlobalHotkeyManager _hotkeyManager = new();
    private DeviceSwitchWindow? _deviceSwitchWindow;

    private void InitializeAudioSwitcher()
    {
        AudioSwitchService.DeviceSwitched += AudioSwitchService_DeviceSwitched;

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        _hotkeyManager.Attach(hwnd);
        ReapplyAudioSwitchHotkeys();
        ReapplyVolumeFlyoutHotkey();

        if (TrayContextMenu != null)
            TrayContextMenu.Opened += TrayContextMenu_Opened;
    }

    internal bool ReapplyVolumeFlyoutHotkey()
    {
        return _hotkeyManager.ApplyVolumeFlyoutHotkey(SettingsManager.Current.VolumeFlyoutShortcutEnabled);
    }

    internal (bool PlaybackOk, bool RecordingOk) ReapplyAudioSwitchHotkeys()
    {
        var settings = SettingsManager.Current;
        return _hotkeyManager.Apply(
            settings.AudioSwitchPlaybackHotkey,
            settings.AudioSwitchRecordingHotkey);
    }

    private bool HandleAudioSwitchHotKey(int hotkeyId)
    {
        if (hotkeyId == GlobalHotkeyManager.PlaybackHotkeyId)
        {
            AudioSwitchService.SwitchNext(AudioDeviceKind.Playback);
            return true;
        }

        if (hotkeyId == GlobalHotkeyManager.RecordingHotkeyId)
        {
            AudioSwitchService.SwitchNext(AudioDeviceKind.Recording);
            return true;
        }

        if (hotkeyId == GlobalHotkeyManager.VolumeFlyoutHotkeyId)
        {
            if (SettingsManager.Current.VolumeFlyoutShortcutEnabled)
            {
                var activeSession = GetActiveMediaSession();
                if (activeSession == null) ShowVolumeFlyout();
                else ShowMediaFlyout(withVolume: true);
            }
            return true;
        }

        return false;
    }

    private void AudioSwitchService_DeviceSwitched(object? sender, DeviceSwitchedEventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (e.Kind == AudioDeviceKind.Playback)
            {
                AudioDeviceMonitor.Instance.NotifyDefaultRenderDeviceChanged(e.Device.Id);
                volumeMixerWindow?.ViewModel.SyncDefaultDevice(e.Device.Id);
                _secondaryVolumeWindow?.HideIfDevice(e.Device.Id);
                RefreshTrayAudioIndicator();
            }

            _deviceSwitchWindow ??= new DeviceSwitchWindow();
            _deviceSwitchWindow.ShowDevice(e.Device);
        });
    }

    private void TrayContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        PopulateTrayDeviceMenu(NotifyIconPlaybackDevices, AudioDeviceKind.Playback);
        PopulateTrayDeviceMenu(NotifyIconRecordingDevices, AudioDeviceKind.Recording);
    }

    private void PopulateTrayDeviceMenu(MenuItem parentMenu, AudioDeviceKind kind)
    {
        parentMenu.Items.Clear();

        var connected = AudioSwitchService.GetDevices(kind).Where(d => d.IsConnected).ToList();
        if (connected.Count == 0)
        {
            parentMenu.Items.Add(new MenuItem
            {
                Header = TryFindResource("AudioSwitch_GroupEmpty")?.ToString() ?? "No devices",
                IsEnabled = false
            });
            return;
        }

        foreach (var device in connected)
        {
            var item = new MenuItem
            {
                Header = device.DisplayName,
                IsCheckable = true,
                IsChecked = device.IsDefault,
                FontWeight = device.IsDefault ? FontWeights.SemiBold : FontWeights.Normal
            };
            string deviceId = device.Id;
            item.Click += (_, _) => AudioSwitchService.SwitchToDevice(deviceId, kind);
            parentMenu.Items.Add(item);
        }
    }

    private void DisposeAudioSwitcher()
    {
        AudioSwitchService.DeviceSwitched -= AudioSwitchService_DeviceSwitched;
        _hotkeyManager.Dispose();

        if (_deviceSwitchWindow?.IsLoaded == true)
            _deviceSwitchWindow.Close();
        _deviceSwitchWindow = null;
    }
}
