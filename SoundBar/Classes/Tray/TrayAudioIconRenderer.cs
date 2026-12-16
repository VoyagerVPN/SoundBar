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
/// Renders a crisp 32x32 dynamic tray icon showing the active audio output device silhouette
/// above a horizontal volume bar at the bottom.
/// </summary>
internal sealed class TrayAudioIconRenderer
{
    private const int IconSize = 32;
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
            ? Color.FromArgb(0x99, 0xF8, 0xFA, 0xFC)
            : Color.FromArgb(0x99, 0x1E, 0x29, 0x3B);
        var trackColor = isDarkTaskbar
            ? Color.FromArgb(0x4A, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x38, 0x0F, 0x17, 0x2A);
        var fillColor = isMuted
            ? Color.FromRgb(0xEF, 0x44, 0x44)
            : (isDarkTaskbar ? Color.FromRgb(0x4C, 0xC2, 0xFF) : Color.FromRgb(0x00, 0x67, 0xC0));

        var fgBrush = new SolidColorBrush(isMuted ? dimmedFgColor : fgColor);
        fgBrush.Freeze();

        var strokePen = new Pen(fgBrush, 2.2)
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
            // Upper area (y: 2..22): crisp device silhouette
            switch (endpointType)
            {
                case AudioEndpointType.Headphones:
                    DrawHeadphones(dc, fgBrush, strokePen);
                    break;
                case AudioEndpointType.DigitalDisplay:
                    DrawMonitor(dc, fgBrush, strokePen);
                    break;
                default:
                    DrawSpeaker(dc, fgBrush, strokePen, clampedPercent, isMuted);
                    break;
            }

            if (isMuted)
            {
                DrawMuteCross(dc);
            }

            // Bottom area (y: 26..30): horizontal volume bar (full width 2..30 = 28px)
            const double barX = 2.0;
            const double barY = 26.0;
            const double barW = 28.0;
            const double barH = 4.0;

            dc.DrawRoundedRectangle(trackBrush, null, new Rect(barX, barY, barW, barH), 2.0, 2.0);

            double fillRatio = isMuted ? 0.0 : clampedPercent / 100.0;
            if (fillRatio > 0.0)
            {
                double fillW = Math.Max(3.5, barW * fillRatio);
                dc.DrawRoundedRectangle(fillBrush, null, new Rect(barX, barY, fillW, barH), 2.0, 2.0);
            }
            else if (isMuted)
            {
                // Thin muted indicator bar in red
                dc.DrawRoundedRectangle(fillBrush, null, new Rect(barX, barY, barW, barH), 2.0, 2.0);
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
        // Headband arch
        var arch = Geometry.Parse("M 6,16 C 6,7.5 10.5,4 16,4 C 21.5,4 26,7.5 26,16");
        dc.DrawGeometry(null, stroke, arch);

        // Left & right earcups
        dc.DrawRoundedRectangle(fill, null, new Rect(4.5, 13.5, 4.8, 8.5), 2.0, 2.0);
        dc.DrawRoundedRectangle(fill, null, new Rect(22.7, 13.5, 4.8, 8.5), 2.0, 2.0);
    }

    private static void DrawMonitor(DrawingContext dc, Brush fill, Pen stroke)
    {
        // Display bezel
        dc.DrawRoundedRectangle(null, stroke, new Rect(4.5, 4.0, 23.0, 14.5), 2.2, 2.2);
        // Stand stem & base
        dc.DrawLine(stroke, new Point(16.0, 18.8), new Point(16.0, 21.8));
        dc.DrawLine(stroke, new Point(11.0, 22.0), new Point(21.0, 22.0));
    }

    private static void DrawSpeaker(DrawingContext dc, Brush fill, Pen stroke, int volumePercent, bool isMuted)
    {
        // Speaker cone
        var cone = Geometry.Parse("M 5.5,10 L 10.5,10 L 16.5,5.2 L 16.5,20.8 L 10.5,16 L 5.5,16 Z");
        dc.DrawGeometry(fill, null, cone);

        if (isMuted || volumePercent == 0)
            return;

        // Sound waves for quick visual feedback
        var wavePen = new Pen(fill, 2.0)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        wavePen.Freeze();

        if (volumePercent >= 1)
        {
            var w1 = Geometry.Parse("M 20.0,9.5 C 21.8,11.2 21.8,14.8 20.0,16.5");
            dc.DrawGeometry(null, wavePen, w1);
        }
        if (volumePercent >= 50)
        {
            var w2 = Geometry.Parse("M 23.8,6.8 C 26.8,10.0 26.8,16.0 23.8,19.2");
            dc.DrawGeometry(null, wavePen, w2);
        }
    }

    private static void DrawMuteCross(DrawingContext dc)
    {
        var redPen = new Pen(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)), 2.5)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        redPen.Freeze();

        // Crisp red cross in upper-right corner so mute is unmistakable on 16x16
        dc.DrawLine(redPen, new Point(21.0, 12.5), new Point(27.5, 19.0));
        dc.DrawLine(redPen, new Point(27.5, 12.5), new Point(21.0, 19.0));
    }
}
