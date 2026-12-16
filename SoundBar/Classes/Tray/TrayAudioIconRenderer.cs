// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyoutWPF.Classes;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FluentFlyout.Classes.Tray;

internal readonly record struct TrayIconRenderKey(
    AudioEndpointType EndpointType,
    int VolumeBucket,
    bool IsMuted,
    bool IsDarkTaskbar);

/// <summary>
/// Renders a native Windows 11 tray icon using Segoe Fluent Icons glyphs
/// (Volume0..Volume3 / Mute for speakers, Headphone for headphones, TVMonitor for display audio).
/// </summary>
internal sealed class TrayAudioIconRenderer
{
    private const int IconSize = 64;
    private static readonly Typeface FluentTypeface = new(
        new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontStyles.Normal,
        FontWeights.Normal,
        FontStretches.Normal);

    private TrayIconRenderKey? _lastKey;
    private BitmapSource? _lastBitmap;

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

        var key = new TrayIconRenderKey(endpointType, bucket, isMuted, isDarkTaskbar);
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
        using (var dc = dv.RenderOpen())
        {
            var text = new FormattedText(
                glyph,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                FluentTypeface,
                56.0,
                fgBrush,
                1.0);

            double x = (IconSize - text.Width) / 2.0;
            double y = (IconSize - text.Height) / 2.0;
            dc.DrawText(text, new Point(x, y));

            if (showOverlayMuteCross)
            {
                var redPen = new Pen(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)), 5.5)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                };
                redPen.Freeze();

                dc.DrawLine(redPen, new Point(42.0, 42.0), new Point(58.0, 58.0));
                dc.DrawLine(redPen, new Point(58.0, 42.0), new Point(42.0, 58.0));
            }
        }

        var rtb = new RenderTargetBitmap(IconSize, IconSize, 96, 96, PixelFormats.Pbgra32);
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
