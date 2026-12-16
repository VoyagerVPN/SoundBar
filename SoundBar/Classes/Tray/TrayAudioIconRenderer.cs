// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyoutWPF.Classes;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FluentFlyout.Classes.Tray;

internal readonly record struct TrayIconRenderKey(
    AudioEndpointType EndpointType,
    int VolumeBucket,
    bool IsMuted,
    bool IsDarkTaskbar,
    int PixelSize);

/// <summary>
/// Renders a pixel-exact Windows 11 tray icon at the native SM_CXSMICON size using Segoe Fluent Icons,
/// achieving 1:1 visual parity with the built-in Windows 11 volume icon without downscale aliasing.
/// </summary>
internal sealed class TrayAudioIconRenderer
{
    private const int SM_CXSMICON = 49;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private static readonly Typeface FluentTypeface = new(
        new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontStyles.Normal,
        FontWeights.Normal,
        FontStretches.Normal);

    private TrayIconRenderKey? _lastKey;
    private BitmapSource? _lastBitmap;

    private static int GetNativeTrayIconSize()
    {
        int size = GetSystemMetrics(SM_CXSMICON);
        return Math.Clamp(size > 0 ? size : 16, 16, 64);
    }

    public BitmapSource Render(AudioEndpointType endpointType, int volumePercent, bool isMuted, bool isDarkTaskbar)
    {
        int clamped = Math.Clamp(volumePercent, 0, 100);
        int bucket = clamped switch
        {
            0 => 0,
            <= 33 => 1,
            <= 66 => 2,
            _ => 3
        };

        int iconSize = GetNativeTrayIconSize();
        var key = new TrayIconRenderKey(endpointType, bucket, isMuted, isDarkTaskbar, iconSize);
        if (_lastKey == key && _lastBitmap != null)
            return _lastBitmap;

        var fgColor = isDarkTaskbar
            ? Color.FromRgb(0xFF, 0xFF, 0xFF)
            : Color.FromRgb(0x11, 0x18, 0x27);
        var dimmedFgColor = isDarkTaskbar
            ? Color.FromArgb(0x96, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x96, 0x11, 0x18, 0x27);

        string glyph = ResolveGlyph(endpointType, bucket, isMuted);
        bool showOverlayMuteCross = isMuted && endpointType is AudioEndpointType.Headphones or AudioEndpointType.DigitalDisplay;

        var fgBrush = new SolidColorBrush(showOverlayMuteCross ? dimmedFgColor : fgColor);
        fgBrush.Freeze();

        var dv = new DrawingVisual();
        TextOptions.SetTextRenderingMode(dv, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(dv, TextFormattingMode.Ideal);
        TextOptions.SetTextHintingMode(dv, TextHintingMode.Fixed);

        using (var dc = dv.RenderOpen())
        {
            // Native Windows 11 taskbar renders Segoe Fluent Icons at 100% of SM_CXSMICON height
            double emSize = iconSize;
            var text = new FormattedText(
                glyph,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                FluentTypeface,
                emSize,
                fgBrush,
                1.0);

            double x = (iconSize - text.Width) / 2.0;
            double y = (iconSize - text.Height) / 2.0;
            dc.DrawText(text, new Point(x, y));

            if (showOverlayMuteCross)
            {
                double s = iconSize / 16.0;
                var redPen = new Pen(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)), Math.Max(1.4, 1.5 * s))
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                };
                redPen.Freeze();

                dc.DrawLine(redPen, new Point(10.5 * s, 10.5 * s), new Point(14.8 * s, 14.8 * s));
                dc.DrawLine(redPen, new Point(14.8 * s, 10.5 * s), new Point(10.5 * s, 14.8 * s));
            }
        }

        var rtb = new RenderTargetBitmap(iconSize, iconSize, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();

        _lastKey = key;
        _lastBitmap = rtb;
        return rtb;
    }

    internal static string ResolveGlyph(AudioEndpointType endpointType, int volumeBucket, bool isMuted)
    {
        return endpointType switch
        {
            AudioEndpointType.Headphones => "\uE7F6",      // Segoe Fluent Icons: Headphone
            AudioEndpointType.DigitalDisplay => "\uE7F4",  // Segoe Fluent Icons: TVMonitor
            _ => isMuted
                ? "\uE74F"                                 // Segoe Fluent Icons: Mute
                : volumeBucket switch
                {
                    0 => "\uE992",                         // Volume0
                    1 => "\uE993",                         // Volume1
                    2 => "\uE994",                         // Volume2
                    _ => "\uE995",                         // Volume3
                }
        };
    }
}
