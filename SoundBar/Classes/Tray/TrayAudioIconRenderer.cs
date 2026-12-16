// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyoutWPF.Classes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FluentFlyout.Classes.Tray;

internal readonly record struct TrayIconRenderKey(
    AudioEndpointType EndpointType,
    int VolumePercent,
    bool IsMuted,
    bool IsDarkTaskbar);

/// <summary>
/// Renders a crisp 64x64 Fluent-style dynamic tray icon: large edge-to-edge outline device silhouette
/// matching Windows 11 taskbar proportions, with a sleek volume bar along the bottom edge.
/// </summary>
internal sealed class TrayAudioIconRenderer
{
    private const int IconSize = 64;
    private TrayIconRenderKey? _lastKey;
    private BitmapSource? _lastBitmap;

    public BitmapSource Render(AudioEndpointType endpointType, int volumePercent, bool isMuted, bool isDarkTaskbar)
    {
        int clampedPercent = Math.Clamp(volumePercent, 0, 100);
        var key = new TrayIconRenderKey(endpointType, clampedPercent, isMuted, isDarkTaskbar);
        if (_lastKey == key && _lastBitmap != null)
            return _lastBitmap;

        var fgColor = isDarkTaskbar
            ? Color.FromRgb(0xF8, 0xFA, 0xFC)
            : Color.FromRgb(0x1E, 0x29, 0x3B);
        var dimmedFgColor = isDarkTaskbar
            ? Color.FromArgb(0x94, 0xF8, 0xFA, 0xFC)
            : Color.FromArgb(0x94, 0x1E, 0x29, 0x3B);
        var trackColor = isDarkTaskbar
            ? Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x36, 0x0F, 0x17, 0x2A);
        var fillColor = isMuted
            ? Color.FromRgb(0xEF, 0x44, 0x44)
            : (isDarkTaskbar ? Color.FromRgb(0x4C, 0xC2, 0xFF) : Color.FromRgb(0x00, 0x67, 0xC0));

        var fgBrush = new SolidColorBrush(isMuted ? dimmedFgColor : fgColor);
        fgBrush.Freeze();

        var strokePen = new Pen(fgBrush, 4.2)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        strokePen.Freeze();

        var trackBrush = new SolidColorBrush(trackColor);
        trackBrush.Freeze();

        var fillBrush = new SolidColorBrush(fillColor);
        fillBrush.Freeze();

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            // Upper area (y: 2..50): large edge-to-edge Fluent outline device icon
            switch (endpointType)
            {
                case AudioEndpointType.Headphones:
                    DrawHeadphones(dc, fgBrush, strokePen);
                    break;
                case AudioEndpointType.DigitalDisplay:
                    DrawMonitor(dc, strokePen);
                    break;
                default:
                    DrawSpeaker(dc, fgBrush, strokePen, clampedPercent, isMuted);
                    break;
            }

            if (isMuted)
            {
                DrawMuteCross(dc);
            }

            // Bottom edge (y: 55..62): sleek full-width volume bar
            const double barX = 3.0;
            const double barY = 55.5;
            const double barW = 58.0;
            const double barH = 6.5;
            const double barRadius = 3.25;

            dc.DrawRoundedRectangle(trackBrush, null, new Rect(barX, barY, barW, barH), barRadius, barRadius);

            double fillRatio = isMuted ? 0.0 : clampedPercent / 100.0;
            if (fillRatio > 0.0)
            {
                double fillW = Math.Max(7.0, barW * fillRatio);
                dc.DrawRoundedRectangle(fillBrush, null, new Rect(barX, barY, fillW, barH), barRadius, barRadius);
            }
            else if (isMuted)
            {
                dc.DrawRoundedRectangle(fillBrush, null, new Rect(barX, barY, barW, barH), barRadius, barRadius);
            }
        }

        var rtb = new RenderTargetBitmap(IconSize, IconSize, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();

        _lastKey = key;
        _lastBitmap = rtb;
        return rtb;
    }

    private static void DrawHeadphones(DrawingContext dc, Brush fill, Pen stroke)
    {
        // Large smooth headband arch spanning full width
        var arch = Geometry.Parse("M 9,33 C 9,14 18,5 32,5 C 46,5 55,14 55,33");
        dc.DrawGeometry(null, stroke, arch);

        // Large rounded Fluent earcups (outline with subtle inner weight)
        dc.DrawRoundedRectangle(null, stroke, new Rect(7.0, 27.0, 12.5, 20.5), 5.0, 5.0);
        dc.DrawRoundedRectangle(null, stroke, new Rect(44.5, 27.0, 12.5, 20.5), 5.0, 5.0);
    }

    private static void DrawMonitor(DrawingContext dc, Pen stroke)
    {
        // Full-width Fluent display bezel matching Windows 11 network/display icons
        dc.DrawRoundedRectangle(null, stroke, new Rect(5.0, 5.0, 54.0, 34.0), 4.5, 4.5);
        // Stand stem & wide base
        dc.DrawLine(stroke, new Point(32.0, 39.5), new Point(32.0, 47.5));
        dc.DrawLine(stroke, new Point(19.0, 48.0), new Point(45.0, 48.0));
    }

    private static void DrawSpeaker(DrawingContext dc, Brush fgBrush, Pen stroke, int volumePercent, bool isMuted)
    {
        // Windows 11 Fluent outline speaker body (large, crisp, rounded joins)
        var body = Geometry.Parse(
            "M 7,19.5 L 18.5,19.5 L 32.5,7.5 C 33.8,6.5 35.5,7.4 35.5,9.0 L 35.5,43.0 C 35.5,44.6 33.8,45.5 32.5,44.5 L 18.5,32.5 L 7,32.5 C 5.5,32.5 4.5,31.5 4.5,30.0 L 4.5,22.0 C 4.5,20.5 5.5,19.5 7,19.5 Z");
        dc.DrawGeometry(null, stroke, body);

        if (isMuted || volumePercent == 0)
            return;

        var wavePen = new Pen(fgBrush, 4.0)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        wavePen.Freeze();

        // Wave 1 (always shown when volume > 0)
        var w1 = Geometry.Parse("M 43.0,18.5 C 47.2,22.5 47.2,29.5 43.0,33.5");
        dc.DrawGeometry(null, wavePen, w1);

        // Wave 2 (volume >= 34%)
        if (volumePercent >= 34)
        {
            var w2 = Geometry.Parse("M 49.5,12.5 C 56.2,19.5 56.2,32.5 49.5,39.5");
            dc.DrawGeometry(null, wavePen, w2);
        }

        // Wave 3 (volume >= 67%)
        if (volumePercent >= 67)
        {
            var w3 = Geometry.Parse("M 56.0,7.5 C 63.0,16.5 63.0,35.5 56.0,44.5");
            dc.DrawGeometry(null, wavePen, w3);
        }
    }

    private static void DrawMuteCross(DrawingContext dc)
    {
        var redPen = new Pen(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)), 5.0)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        redPen.Freeze();

        dc.DrawLine(redPen, new Point(44.0, 20.0), new Point(58.0, 34.0));
        dc.DrawLine(redPen, new Point(58.0, 20.0), new Point(44.0, 34.0));
    }
}
