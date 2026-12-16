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
/// Renders a pixel-exact Windows 11 tray icon at the taskbar's native DPI-scaled SM_CXSMICON size
/// using Segoe Fluent Icons:
/// - Speakers: native Volume0..Volume3 with two-layer inactive/active arcs + native Mute glyph.
/// - Headphones: native Headphone glyph with 3-level two-layer volume bars inside the arch + Mute cross.
/// - Monitor: native TVMonitor glyph + Mute cross.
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

    private static int GetTaskbarNativeIconSize()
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
        int clamped = Math.Clamp(volumePercent, 0, 100);
        int bucket = clamped switch
        {
            0 => 0,
            <= 33 => 1,
            <= 66 => 2,
            _ => 3
        };

        int iconSize = GetTaskbarNativeIconSize();
        var key = new TrayIconRenderKey(endpointType, bucket, isMuted, isDarkTaskbar, iconSize);
        if (_lastKey == key && _lastBitmap != null)
            return _lastBitmap;

        var fgColor = isDarkTaskbar
            ? Color.FromRgb(0xFF, 0xFF, 0xFF)
            : Color.FromRgb(0x11, 0x18, 0x27);
        var inactiveColor = isDarkTaskbar
            ? Color.FromArgb(0x58, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x52, 0x11, 0x18, 0x27);

        string glyph = ResolveGlyph(endpointType, bucket, isMuted);
        bool isSpeaker = endpointType is not (AudioEndpointType.Headphones or AudioEndpointType.DigitalDisplay);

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
            double emSize = iconSize;

            // Speakers: Windows 11 two-layer faint Volume3 background arcs behind active level
            if (isSpeaker && !isMuted && bucket < 3)
            {
                var bgText = new FormattedText(
                    "\uE995",
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    FluentTypeface,
                    emSize,
                    inactiveBrush,
                    1.0);
                dc.DrawText(bgText, new Point((iconSize - bgText.Width) / 2.0, (iconSize - bgText.Height) / 2.0));
            }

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

            if (endpointType == AudioEndpointType.Headphones)
            {
                DrawHeadphonesVolumeIndicator(dc, iconSize, bucket, isMuted, fgBrush, inactiveBrush);
            }
            else if (endpointType == AudioEndpointType.DigitalDisplay && isMuted)
            {
                DrawCenteredMuteCross(dc, iconSize, fgBrush);
            }
        }

        var rtb = new RenderTargetBitmap(iconSize, iconSize, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();

        _lastKey = key;
        _lastBitmap = rtb;
        return rtb;
    }

    private static void DrawHeadphonesVolumeIndicator(
        DrawingContext dc,
        int iconSize,
        int bucket,
        bool isMuted,
        Brush activeBrush,
        Brush inactiveBrush)
    {
        if (isMuted)
        {
            DrawCenteredMuteCross(dc, iconSize, activeBrush);
            return;
        }

        // Draw 3 crisp ascending volume bars neatly centered inside the headphone arch
        double s = iconSize / 16.0;
        double barW = Math.Max(1.0, Math.Round(1.2 * s));
        double bottomY = Math.Round(13.5 * s);
        double[] xs = [Math.Round(5.8 * s), Math.Round(7.6 * s), Math.Round(9.4 * s)];
        double[] heights = [Math.Max(2.0, Math.Round(2.6 * s)), Math.Max(3.0, Math.Round(4.4 * s)), Math.Max(4.0, Math.Round(6.2 * s))];

        for (int i = 0; i < 3; i++)
        {
            Brush brush = bucket >= (i + 1) ? activeBrush : inactiveBrush;
            double topY = bottomY - heights[i];
            dc.DrawRectangle(brush, null, new Rect(xs[i], topY, barW, heights[i]));
        }
    }

    private static void DrawCenteredMuteCross(DrawingContext dc, int iconSize, Brush fgBrush)
    {
        double s = iconSize / 16.0;
        var pen = new Pen(fgBrush, Math.Max(1.2, 1.25 * s))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();

        // Crisp monochrome X centered inside the arch/display, matching Windows 11 native Mute style
        double cx = iconSize / 2.0;
        double cy = 10.5 * s;
        double r = 2.2 * s;
        dc.DrawLine(pen, new Point(cx - r, cy - r), new Point(cx + r, cy + r));
        dc.DrawLine(pen, new Point(cx + r, cy - r), new Point(cx - r, cy + r));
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
