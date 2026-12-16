// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Tray;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Classes.Utils;
using MicaWPF.Controls;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;

namespace FluentFlyoutWPF.Windows;

public partial class TrayVolumePopupWindow : MicaWindow
{
    private const int AutoHideMs = 1200;
    private CancellationTokenSource? _hideCts;
    private bool _isShowing;

    public bool IsPopupOpen => _isShowing;
    public event Action<bool>? PopupVisibilityChanged;

    public TrayVolumePopupWindow()
    {
        WindowHelper.SetNoActivate(this);
        InitializeComponent();
        WindowHelper.SetTopmost(this);
        CustomWindowChrome.CaptionHeight = 0;
        CustomWindowChrome.UseAeroCaptionButtons = false;
        CustomWindowChrome.GlassFrameThickness = new Thickness(0);
    }

    public async void ShowVolume(
        AudioEndpointType endpointType,
        string deviceLabel,
        int volumePercent,
        bool isMuted,
        Rect? trayIconScreenRectPx)
    {
        int clamped = Math.Clamp(volumePercent, 0, 100);
        DeviceLabel.Text = string.IsNullOrWhiteSpace(deviceLabel) ? "SoundBar" : deviceLabel;
        VolumeText.Text = isMuted || clamped == 0 ? "0%" : $"{clamped}%";

        DeviceIcon.Symbol = isMuted || clamped == 0
            ? SymbolRegular.SpeakerMute20
            : endpointType switch
            {
                AudioEndpointType.Headphones => SymbolRegular.Headphones20,
                AudioEndpointType.DigitalDisplay => SymbolRegular.Desktop20,
                _ => SymbolRegular.Speaker220
            };

        double trackWidth = Math.Max(0, Width - 24);
        VolumeBarFill.Width = isMuted ? 0 : trackWidth * (clamped / 100.0);

        WindowBlurHelper.ApplyUnifiedFlyoutStyle(this, SettingsManager.Current.MediaFlyoutAcrylicWindowEnabled);
        PositionNearTrayIcon(trayIconScreenRectPx);

        _hideCts?.Cancel();
        _hideCts?.Dispose();
        _hideCts = new CancellationTokenSource();
        CancellationToken token = _hideCts.Token;

        if (!_isShowing)
        {
            _isShowing = true;
            PopupVisibilityChanged?.Invoke(true);
            Opacity = 0;
            Visibility = Visibility.Visible;
            WindowHelper.SetTopmost(this);

            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, fadeIn);
        }
        else
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
        }

        try
        {
            await Task.Delay(AutoHideMs, token);
            if (token.IsCancellationRequested)
                return;

            var fadeOut = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            fadeOut.Completed += (_, _) =>
            {
                if (!token.IsCancellationRequested)
                {
                    Visibility = Visibility.Collapsed;
                    _isShowing = false;
                    PopupVisibilityChanged?.Invoke(false);
                }
            };
            BeginAnimation(OpacityProperty, fadeOut);
        }
        catch (TaskCanceledException)
        {
            // Superseded by newer scroll event
        }
    }

    private void PositionNearTrayIcon(Rect? trayIconScreenRectPx)
    {
        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        double anchorPxX = trayIconScreenRectPx.HasValue
            ? trayIconScreenRectPx.Value.Left + trayIconScreenRectPx.Value.Width / 2.0
            : SystemParameters.PrimaryScreenWidth * dpiX - 100;
        double anchorPxY = trayIconScreenRectPx.HasValue
            ? trayIconScreenRectPx.Value.Top + trayIconScreenRectPx.Value.Height / 2.0
            : SystemParameters.PrimaryScreenHeight * dpiY - 24;

        var workArea = MonitorUtil.GetWorkAreaDips(anchorPxX / dpiX, anchorPxY / dpiY);

        double iconLeftDip = trayIconScreenRectPx.HasValue
            ? trayIconScreenRectPx.Value.Left / dpiX
            : workArea.Right - Width - 16;
        double iconTopDip = trayIconScreenRectPx.HasValue
            ? trayIconScreenRectPx.Value.Top / dpiY
            : workArea.Bottom;
        double iconWDip = trayIconScreenRectPx.HasValue ? trayIconScreenRectPx.Value.Width / dpiX : 32;
        double iconHDip = trayIconScreenRectPx.HasValue ? trayIconScreenRectPx.Value.Height / dpiY : 32;

        var placement = TrayAudioLogic.ComputePopupAnchor(
            iconLeftDip,
            iconTopDip,
            iconWDip,
            iconHDip,
            Width,
            Height,
            workArea.Left,
            workArea.Top,
            workArea.Right,
            workArea.Bottom);

        Left = placement.Left;
        Top = placement.Top;
    }
}
