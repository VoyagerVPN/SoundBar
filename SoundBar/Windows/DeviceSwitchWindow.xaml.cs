// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes;
using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Tray;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Classes.Utils;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;

namespace FluentFlyoutWPF.Windows;

public partial class DeviceSwitchWindow : Window
{
    private const double StackGap = 8;
    private CancellationTokenSource? _hideCts;
    private bool _isShowing;

    public DeviceSwitchWindow()
    {
        WindowHelper.SetNoActivate(this);
        WindowBlurHelper.ConfigureBorderlessFlyoutChrome(this);
        InitializeComponent();
        WindowHelper.SetTopmost(this);
        Loaded += (_, _) => WindowBlurHelper.ApplyUnifiedFlyoutStyle(this, SettingsManager.Current.MediaFlyoutAcrylicWindowEnabled);
    }

    public async void ShowDevice(AudioDeviceEntry device)
    {
        if (FullscreenDetector.IsFullscreenApplicationRunning())
            return;

        string headerKey = device.Kind == AudioDeviceKind.Recording
            ? "AudioSwitch_RecordingFlyoutTitle"
            : "AudioSwitch_PlaybackFlyoutTitle";
        string defaultHeader = device.Kind == AudioDeviceKind.Recording
            ? "Recording Device"
            : "Playback Device";

        HeaderText.Text = Application.Current.TryFindResource(headerKey)?.ToString() ?? defaultHeader;
        DeviceNameText.Text = device.DisplayName;
        if (device.Kind == AudioDeviceKind.Recording)
        {
            PlaybackDeviceIconImage.Visibility = Visibility.Collapsed;
            DeviceIcon.Symbol = SymbolRegular.Mic24;
            DeviceIcon.Visibility = Visibility.Visible;
        }
        else
        {
            var iconColor = (TryFindResource("TextFillColorPrimaryBrush") as SolidColorBrush)?.Color
                ?? (Foreground as SolidColorBrush)?.Color
                ?? Colors.White;
            PlaybackDeviceIconImage.Source = AudioVolumeIconRenderer.CreateDrawingImage(
                device.EndpointType,
                volumePercent: 100,
                isMuted: false,
                activeColor: iconColor);
            PlaybackDeviceIconImage.Visibility = Visibility.Visible;
            DeviceIcon.Visibility = Visibility.Collapsed;
        }

        _hideCts?.Cancel();
        _hideCts?.Dispose();
        _hideCts = new CancellationTokenSource();
        CancellationToken token = _hideCts.Token;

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

            WindowBlurHelper.ApplyUnifiedFlyoutStyle(this, SettingsManager.Current.MediaFlyoutAcrylicWindowEnabled);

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
                SettingsManager.Current.AudioSwitchFlyoutPosition,
                openMs);
        }
        else
        {
            Left = leftDip;
            Top = topDip;
            WindowSlideAnimator.SyncBackdrop(this);
            WindowHelper.SetTopmost(this);
        }

        int durationMs = Math.Clamp(SettingsManager.Current.VolumeControlDuration, 1000, 10000);
        try
        {
            await Task.Delay(durationMs, token);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested)
            return;

        int closeRaw = MainWindow.getDuration();
        int closeMs = closeRaw == 0 ? 0 : Math.Clamp(closeRaw, 160, 240);
        var closeMode = WindowSlideAnimator.NormalizeMode(SettingsManager.Current.FlyoutAnimationMode);

        WindowSlideAnimator.AnimateClose(
            this,
            closeMode,
            monitor,
            SettingsManager.Current.AudioSwitchFlyoutPosition,
            closeMs,
            onCompleted: () =>
            {
                if (!token.IsCancellationRequested)
                {
                    Visibility = Visibility.Collapsed;
                    _isShowing = false;
                }
            });
    }

    internal static (double Left, double Top) ComputePosition(Rect workArea, double width, double height, int position)
    {
        const double edgeMargin = 16;
        const double bottomMargin = 72;

        double left = position switch
        {
            0 or 3 => workArea.Left + edgeMargin,
            2 or 5 => workArea.Right - width - edgeMargin,
            _ => workArea.Left + (workArea.Width - width) / 2.0
        };

        double top = position switch
        {
            3 or 4 or 5 => workArea.Top + edgeMargin,
            _ => workArea.Bottom - height - bottomMargin
        };

        return (left, top);
    }

    /// <summary>
    /// Computes position for DeviceSwitchWindow so it NEVER overlaps any currently visible flyout
    /// (Media Flyout / Volume Flyout), forming a clean vertical stack with a constant gap.
    /// </summary>
    internal static (double Left, double Top, double Width) ComputeStackedPosition(
        Rect workArea,
        double defaultWidth,
        double height,
        int position,
        IReadOnlyList<Rect> visibleFlyouts,
        double gap = StackGap)
    {
        var (baseLeft, baseTop) = ComputePosition(workArea, defaultWidth, height, position);
        Rect candidate = new(baseLeft, baseTop, defaultWidth, height);

        if (visibleFlyouts.Count == 0)
            return (baseLeft, baseTop, defaultWidth);

        bool isTopAnchor = position is 3 or 4 or 5;

        // Find any visible flyouts sharing the same horizontal band as our anchor
        var overlappingColumn = visibleFlyouts
            .Where(r => r.Width > 0 && r.Height > 0
                && r.Left < candidate.Right + 24
                && r.Right > candidate.Left - 24)
            .ToList();

        if (overlappingColumn.Count == 0)
            return (baseLeft, baseTop, defaultWidth);

        // Check whether candidate actually intersects or sits in the same vertical half
        bool intersectsAny = overlappingColumn.Any(r => r.IntersectsWith(candidate));
        if (!intersectsAny)
            return (baseLeft, baseTop, defaultWidth);

        double alignedLeft = overlappingColumn[0].Left;
        double alignedWidth = overlappingColumn[0].Width;

        double stackedTop = isTopAnchor
            ? overlappingColumn.Max(r => r.Bottom) + gap
            : overlappingColumn.Min(r => r.Top) - height - gap;

        stackedTop = Math.Clamp(stackedTop, workArea.Top + 8, workArea.Bottom - height - 8);
        return (alignedLeft, stackedTop, alignedWidth);
    }

    public void SyncPositionWithStack()
    {
        if (!_isShowing || !IsVisible)
            return;

        Dispatcher.Invoke(() =>
        {
            if (!_isShowing || !IsVisible)
                return;

            PositionWindow();
        });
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
        }

        double defaultWidth = visibleFlyouts.Count > 0 ? visibleFlyouts[0].Width : 334;
        var (left, top, width) = ComputeStackedPosition(
            workAreaDips,
            defaultWidth,
            Height,
            SettingsManager.Current.AudioSwitchFlyoutPosition,
            visibleFlyouts);

        return (monitor, left, top, width);
    }

    private void PositionWindow()
    {
        var (_, left, top, width) = ComputePlacement();
        Width = width;
        Left = left;
        Top = top;
        WindowSlideAnimator.SyncBackdrop(this);
    }
}
