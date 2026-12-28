// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Tray;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Classes.Utils;
using System.Windows;
using System.Windows.Media;

namespace FluentFlyoutWPF.Windows;

/// <summary>
/// Minimal 50px auxiliary volume pill shown when the user changes the volume or mute state
/// of a non-default audio playback device.
/// </summary>
public partial class SecondaryVolumeWindow : Window
{
    private readonly SecondaryDeviceVolumeMonitor _monitor;
    private CancellationTokenSource? _stayAliveCts;
    private long _hideDeadlineTick;
    private bool _isShowing;
    private bool _stayAliveLoopRunning;
    private bool _isSyncingFromDevice;

    private string? _currentDeviceId;
    private AudioEndpointType _currentEndpointType = AudioEndpointType.Speakers;
    private float _currentVolume;
    private bool _currentMuted;

    internal SecondaryVolumeWindow(SecondaryDeviceVolumeMonitor monitor)
    {
        _monitor = monitor;
        WindowHelper.SetNoActivate(this);
        WindowBlurHelper.ConfigureBorderlessFlyoutChrome(this);
        InitializeComponent();
        WindowHelper.SetTopmost(this);
        Loaded += (_, _) => WindowBlurHelper.ApplyUnifiedFlyoutStyle(this, SettingsManager.Current.VolumeMixerAcrylicWindowEnabled);
    }

    internal void ShowSecondaryVolume(SecondaryDeviceVolumeEventArgs info)
    {
        if (FullscreenDetector.IsFullscreenApplicationRunning())
            return;

        _currentDeviceId = info.DeviceId;
        _currentEndpointType = info.EndpointType;
        _currentVolume = Math.Clamp(info.Volume, 0f, 1f);
        _currentMuted = info.IsMuted;

        MuteButton.ToolTip = info.DisplayName;
        ApplyStateToUi(_currentVolume, _currentMuted);
        ExtendStayAlive();

        var (monitor, leftDip, topDip, widthDip) = ComputePlacement();
        Width = widthDip;

        if (!_isShowing)
        {
            _isShowing = true;
            var mode = WindowSlideAnimator.NormalizeMode(SettingsManager.Current.FlyoutAnimationMode);
            if (IsLoaded)
                WindowSlideAnimator.PrepareHiddenForOpen(this, mode);

            if (!IsLoaded)
                Show();
            else
                Visibility = Visibility.Visible;

            WindowBlurHelper.ApplyUnifiedFlyoutStyle(this, SettingsManager.Current.VolumeMixerAcrylicWindowEnabled);

            double dpiX = monitor.dpiX > 0 ? monitor.dpiX : 96.0;
            double dpiY = monitor.dpiY > 0 ? monitor.dpiY : 96.0;
            int rawDuration = MainWindow.getDuration();
            int openMs = rawDuration == 0 ? 0 : Math.Clamp(rawDuration, 160, 260);

            WindowSlideAnimator.AnimateOpen(
                this,
                mode,
                monitor,
                leftDip * dpiX / 96.0,
                topDip * dpiY / 96.0,
                widthDip * dpiX / 96.0,
                Height * dpiY / 96.0,
                SettingsManager.Current.Position,
                openMs);
        }
        else
        {
            Left = leftDip;
            Top = topDip;
            WindowSlideAnimator.SyncBackdrop(this);
            WindowHelper.SetTopmost(this);
        }

        EnsureStayAliveLoop();
    }

    internal void HideIfDevice(string? deviceId)
    {
        if (!_isShowing || string.IsNullOrWhiteSpace(deviceId))
            return;

        if (!string.Equals(_currentDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            return;

        HideImmediate();
    }

    internal void HideImmediate()
    {
        _stayAliveCts?.Cancel();
        _stayAliveCts?.Dispose();
        _stayAliveCts = null;
        _stayAliveLoopRunning = false;
        _isShowing = false;
        WindowSlideAnimator.Cancel(this, clearClip: true, hideHost: true);
        Visibility = Visibility.Collapsed;
    }

    public void SyncPositionWithStack()
    {
        if (!_isShowing || !IsVisible)
            return;

        Dispatcher.Invoke(() =>
        {
            if (!_isShowing || !IsVisible || WindowSlideAnimator.IsClosing(this))
                return;

            var (_, leftDip, topDip, widthDip) = ComputePlacement();
            Width = widthDip;
            Left = leftDip;
            Top = topDip;
            WindowSlideAnimator.SyncBackdrop(this);
        });
    }

    private void ApplyStateToUi(float volume, bool muted)
    {
        int percent = (int)Math.Round(Math.Clamp(volume, 0f, 1f) * 100f);
        bool effectiveMuted = muted || percent == 0;

        _isSyncingFromDevice = true;
        try
        {
            if (Math.Abs(VolumeSlider.Value - volume) > 0.0005)
                VolumeSlider.Value = volume;
        }
        finally
        {
            _isSyncingFromDevice = false;
        }

        VolumePercentText.Text = percent.ToString();
        var iconColor = (MuteButton.Foreground as SolidColorBrush)?.Color
            ?? (TryFindResource("TextFillColorPrimaryBrush") as SolidColorBrush)?.Color
            ?? Colors.White;
        DeviceIconImage.Source = AudioVolumeIconRenderer.CreateDrawingImage(
            _currentEndpointType,
            percent,
            effectiveMuted,
            iconColor);
    }

    private void ExtendStayAlive()
    {
        long durationMs = Math.Clamp(SettingsManager.Current.VolumeControlDuration, 1000, 10000);
        Volatile.Write(ref _hideDeadlineTick, Environment.TickCount64 + durationMs);
    }

    private async void EnsureStayAliveLoop()
    {
        if (_stayAliveLoopRunning)
            return;

        _stayAliveCts?.Cancel();
        _stayAliveCts?.Dispose();
        _stayAliveCts = new CancellationTokenSource();
        var token = _stayAliveCts.Token;
        _stayAliveLoopRunning = true;

        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(100, token);

                bool mouseOverThis = WindowHelper.IsMouseOverWindow(this);
                if (mouseOverThis)
                {
                    ExtendStayAlive();
                    continue;
                }

                long deadline = Volatile.Read(ref _hideDeadlineTick);
                if (Environment.TickCount64 >= deadline)
                {
                    var monitor = MonitorUtil.GetSelectedMonitor(SettingsManager.Current.FlyoutSelectedMonitor);
                    int rawDuration = MainWindow.getDuration();
                    int closeMs = rawDuration == 0 ? 0 : Math.Clamp(rawDuration, 160, 240);
                    var mode = WindowSlideAnimator.NormalizeMode(SettingsManager.Current.FlyoutAnimationMode);

                    WindowSlideAnimator.AnimateClose(
                        this,
                        mode,
                        monitor,
                        SettingsManager.Current.Position,
                        closeMs,
                        onCompleted: () =>
                        {
                            if (!token.IsCancellationRequested && Environment.TickCount64 >= Volatile.Read(ref _hideDeadlineTick))
                            {
                                Visibility = Visibility.Collapsed;
                                _isShowing = false;
                            }
                        });
                    break;
                }
            }
        }
        catch (TaskCanceledException)
        {
            // ignore
        }
        finally
        {
            if (_stayAliveCts?.Token == token)
                _stayAliveLoopRunning = false;
        }
    }

    private (MonitorUtil.MonitorInfo Monitor, double LeftDip, double TopDip, double WidthDip) ComputePlacement()
    {
        int monitorIndex = SettingsManager.Current.FlyoutSelectedMonitor;
        var monitor = MonitorUtil.GetSelectedMonitor(monitorIndex);
        Rect workAreaDips = MonitorUtil.GetMonitorWorkAreaDips(monitorIndex);
        List<Rect> visibleFlyouts = [];

        if (Application.Current.MainWindow is MainWindow mainWindow)
        {
            if (mainWindow.GetVisibleMediaFlyoutRect() is { } mediaRect)
                visibleFlyouts.Add(mediaRect);

            if (mainWindow.GetVisibleVolumeFlyoutRect() is { } volRect)
                visibleFlyouts.Add(volRect);

            if (mainWindow.GetVisibleDeviceSwitchFlyoutRect() is { } devRect)
                visibleFlyouts.Add(devRect);
        }

        double defaultWidth = visibleFlyouts.Count > 0 ? visibleFlyouts[0].Width : 334;
        var (left, top, width) = DeviceSwitchWindow.ComputeStackedPosition(
            workAreaDips,
            defaultWidth,
            Height,
            SettingsManager.Current.Position,
            visibleFlyouts);

        return (monitor, left, top, width);
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isSyncingFromDevice || string.IsNullOrWhiteSpace(_currentDeviceId))
            return;

        float nextVolume = (float)Math.Clamp(e.NewValue, 0.0, 1.0);
        if (_monitor.TrySetDeviceVolume(_currentDeviceId, nextVolume))
        {
            _currentVolume = nextVolume;
            _currentMuted = nextVolume <= 0f;
            ApplyStateToUi(_currentVolume, _currentMuted);
            ExtendStayAlive();
        }
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_currentDeviceId))
            return;

        if (_monitor.TryToggleDeviceMute(_currentDeviceId, out bool newMuted))
        {
            _currentMuted = newMuted;
            ApplyStateToUi(_currentVolume, _currentMuted);
            ExtendStayAlive();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        WindowSlideAnimator.Cancel(this, clearClip: true);
        _stayAliveCts?.Cancel();
        _stayAliveCts?.Dispose();
        _stayAliveCts = null;
        base.OnClosed(e);
    }
}
