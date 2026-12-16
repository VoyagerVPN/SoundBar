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
/// Renders a pixel-exact Windows 11 tray icon at the taskbar's native DPI-scaled SM_CXSMICON size:
/// - Speakers: native Segoe Fluent Icons Volume0..Volume3 (two-layer active/inactive arcs) + Mute.
/// - Headphones: crisp Fluent outline headphones on the left + 3 two-layer volume waves (or Mute X) on the right.
/// - Monitor: native Segoe Fluent Icons TVMonitor + Mute.
/// </summary>
internal sealed class TrayAudioIconRenderer
{
    private const int SM_CXSMICON = 49;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    private static readonly Typeface FluentTypeface = new(
        new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontStyles.Normal,
        FontWeights.Normal,
        FontStretches.Normal);

    private TrayIconRenderKey? _lastKey;
    private BitmapSource? _lastBitmap;

    internal static int GetTaskbarNativeIconSize()
    {
        try
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            uint dpi = taskbar != IntPtr.Zero ? GetDpiForWindow(taskbar) : 96;
            if (dpi < 96) dpi = 96;
            int size = GetSystemMetricsForDpi(SM_CXSMICON, dpi);
            return Math.Clamp(size > 0 ? size : 16, 16, 64);
        }
        catch
        {
            return 16;
        }
    }

    public BitmapSource Render(AudioEndpointType endpointType, int volumePercent, bool isMuted, bool isDarkTaskbar)
    {
        return RenderAtSize(endpointType, volumePercent, isMuted, isDarkTaskbar, GetTaskbarNativeIconSize());
    }

    internal BitmapSource RenderAtSize(
        AudioEndpointType endpointType,
        int volumePercent,
        bool isMuted,
        bool isDarkTaskbar,
        int iconSize)
    {
        int clamped = Math.Clamp(volumePercent, 0, 100);
        int bucket = clamped switch
        {
            0 => 0,
            <= 33 => 1,
            <= 66 => 2,
            _ => 3
        };

        var key = new TrayIconRenderKey(endpointType, bucket, isMuted, isDarkTaskbar, iconSize);
        if (_lastKey == key && _lastBitmap != null)
            return _lastBitmap;

        var fgColor = isDarkTaskbar
            ? Color.FromRgb(0xFF, 0xFF, 0xFF)
            : Color.FromRgb(0x11, 0x18, 0x27);
        var inactiveColor = isDarkTaskbar
            ? Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x50, 0x11, 0x18, 0x27);

        var fgBrush = new SolidColorBrush(fgColor);
        fgBrush.Freeze();
        var inactiveBrush = new SolidColorBrush(inactiveColor);
        inactiveBrush.Freeze();

        var dv = new DrawingVisual();
        TextOptions.SetTextRenderingMode(dv, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(dv, TextFormattingMode.Display);
        TextOptions.SetTextHintingMode(dv, TextHintingMode.Fixed);

        using (var dc = dv.RenderOpen())
        {
            if (endpointType == AudioEndpointType.Headphones)
            {
                DrawHeadphonesWithWaves(dc, iconSize, bucket, isMuted, fgBrush, inactiveBrush);
            }
            else if (endpointType == AudioEndpointType.DigitalDisplay)
            {
                DrawFluentGlyph(dc, "\uE7F4", iconSize, fgBrush);
                if (isMuted)
                    DrawRightMuteCross(dc, iconSize, fgBrush);
            }
            else
            {
                // Native Windows 11 two-layer speaker icon
                if (!isMuted && bucket < 3)
                    DrawFluentGlyph(dc, "\uE995", iconSize, inactiveBrush);

                string speakerGlyph = ResolveGlyph(endpointType, bucket, isMuted);
                DrawFluentGlyph(dc, speakerGlyph, iconSize, fgBrush);
            }
        }

        var rtb = new RenderTargetBitmap(iconSize, iconSize, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();

        _lastKey = key;
        _lastBitmap = rtb;
        return rtb;
    }

    private static void DrawFluentGlyph(DrawingContext dc, string glyph, int iconSize, Brush brush)
    {
        var text = new FormattedText(
            glyph,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            FluentTypeface,
            iconSize,
            brush,
            1.0);

        dc.DrawText(text, new Point((iconSize - text.Width) / 2.0, (iconSize - text.Height) / 2.0));
    }

    /// <summary>
    /// Draws a clean Windows 11-proportioned Headphones icon on the left (x: 0.8..9.6)
    /// and 3 crisp volume arcs (or Mute X) on the right (x: 11.2..15.4) — zero overlap with earcups.
    /// </summary>
    private static void DrawHeadphonesWithWaves(
        DrawingContext dc,
        int iconSize,
        int bucket,
        bool isMuted,
        Brush activeBrush,
        Brush inactiveBrush)
    {
        double s = iconSize / 16.0;
        double strokeW = Math.Max(1.1, 1.15 * s);

        var activePen = new Pen(activeBrush, strokeW)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        activePen.Freeze();

        var inactivePen = new Pen(inactiveBrush, strokeW)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        inactivePen.Freeze();

        // 1. Left zone (x: 0.6..8.9, y: 2.6..13.4): clean outline headphones
        var arch = new StreamGeometry();
        using (var ctx = arch.Open())
        {
            ctx.BeginFigure(new Point(1.1 * s, 9.2 * s), false, false);
            ctx.ArcTo(
                new Point(8.5 * s, 9.2 * s),
                new Size(3.7 * s, 5.1 * s),
                0,
                false,
                SweepDirection.Clockwise,
                true,
                false);
        }
        arch.Freeze();
        dc.DrawGeometry(null, activePen, arch);

        // Left & right rounded earcups with clean central gap
        dc.DrawRoundedRectangle(null, activePen, new Rect(0.7 * s, 8.6 * s, 2.1 * s, 4.4 * s), 0.85 * s, 0.85 * s);
        dc.DrawRoundedRectangle(null, activePen, new Rect(6.8 * s, 8.6 * s, 2.1 * s, 4.4 * s), 0.85 * s, 0.85 * s);

        // 2. Right zone (x: 10.6..15.2): Mute X or 3 ascending volume waves (zero edge clipping)
        if (isMuted)
        {
            DrawRightMuteCross(dc, iconSize, activeBrush);
            return;
        }

        DrawArcWave(dc, 10.7 * s, 6.2 * s, 9.8 * s, 1.2 * s, bucket >= 1 ? activePen : inactivePen);
        DrawArcWave(dc, 12.3 * s, 4.6 * s, 11.4 * s, 1.7 * s, bucket >= 2 ? activePen : inactivePen);
        DrawArcWave(dc, 13.9 * s, 3.0 * s, 13.0 * s, 2.1 * s, bucket >= 3 ? activePen : inactivePen);
    }

    private static void DrawArcWave(DrawingContext dc, double x, double topY, double bottomY, double bulge, Pen pen)
    {
        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(new Point(x, topY), false, false);
            ctx.QuadraticBezierTo(new Point(x + bulge, (topY + bottomY) / 2.0), new Point(x, bottomY), true, false);
        }
        geom.Freeze();
        dc.DrawGeometry(null, pen, geom);
    }

    private static void DrawRightMuteCross(DrawingContext dc, int iconSize, Brush fgBrush)
    {
        double s = iconSize / 16.0;
        var pen = new Pen(fgBrush, Math.Max(1.15, 1.2 * s))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();

        dc.DrawLine(pen, new Point(10.8 * s, 5.8 * s), new Point(15.0 * s, 10.0 * s));
        dc.DrawLine(pen, new Point(15.0 * s, 5.8 * s), new Point(10.8 * s, 10.0 * s));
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
