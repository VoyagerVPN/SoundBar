// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes;
using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Classes.Utils;
using MicaWPF.Controls;
using System.Windows;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;

namespace FluentFlyoutWPF.Windows;

public partial class DeviceSwitchWindow : MicaWindow
{
    private CancellationTokenSource? _hideCts;
    private bool _isShowing;

    public DeviceSwitchWindow()
    {
        WindowHelper.SetNoActivate(this);
        InitializeComponent();
        WindowHelper.SetTopmost(this);
        CustomWindowChrome.CaptionHeight = 0;
        CustomWindowChrome.UseAeroCaptionButtons = false;
        CustomWindowChrome.GlassFrameThickness = new Thickness(0);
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
        DeviceIcon.Symbol = device.Kind == AudioDeviceKind.Recording
            ? SymbolRegular.Mic24
            : device.EndpointType switch
            {
                AudioEndpointType.Headphones => SymbolRegular.Headphones24,
                AudioEndpointType.DigitalDisplay => SymbolRegular.Desktop24,
                _ => SymbolRegular.Speaker224
            };

        if (SettingsManager.Current.VolumeMixerAcrylicWindowEnabled)
            WindowBlurHelper.EnableBlur(this);
        else
            WindowBlurHelper.DisableBlur(this);

        PositionWindow();

        _hideCts?.Cancel();
        _hideCts?.Dispose();
        _hideCts = new CancellationTokenSource();
        CancellationToken token = _hideCts.Token;

        if (!_isShowing)
        {
            _isShowing = true;
            Opacity = 0;
            Visibility = Visibility.Visible;
            WindowHelper.SetTopmost(this);

            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, fadeIn);
        }
        else
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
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

        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (!token.IsCancellationRequested)
            {
                Visibility = Visibility.Collapsed;
                _isShowing = false;
            }
        };
        BeginAnimation(OpacityProperty, fadeOut);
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

    private void PositionWindow()
    {
        var monitor = MonitorUtil.GetSelectedMonitor();
        var (left, top) = ComputePosition(monitor.workArea, Width, Height, SettingsManager.Current.AudioSwitchFlyoutPosition);
        Left = left;
        Top = top;
    }
}
