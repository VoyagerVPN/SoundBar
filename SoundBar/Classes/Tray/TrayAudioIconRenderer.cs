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
/// - Headphones: Microsoft Fluent UI System Icons 20px HeadphonesSoundWave frame with 3-level ascending bars + Mute X.
/// - Monitor: native Segoe Fluent Icons TVMonitor + Mute.
/// </summary>
internal sealed class TrayAudioIconRenderer
{
    private const int SM_CXSMICON = 49;

    // Official Microsoft Fluent UI System Icons 20px HeadphonesSoundWave frame (MIT license)
    private static readonly Geometry MsHeadphonesFrame = CreateFrozenGeometry(
        "M10 2C14.4183 2 18 5.58172 18 10V16C18 17.1046 17.1046 18 16 18H15.5C15.2239 18 15 17.7761 15 17.5V11.5C15 11.2239 15.2239 11 15.5 11H17V10C17 6.13401 13.866 3 10 3C6.13401 3 3 6.13401 3 10V11H4.5C4.77614 11 5 11.2239 5 11.5V17.5C5 17.7761 4.77614 18 4.5 18H4C2.89543 18 2 17.1046 2 16V10C2 5.58172 5.58172 2 10 2ZM3 16C3 16.5523 3.44772 17 4 17V12H3V16ZM16 17C16.5523 17 17 16.5523 17 16V12H16V17Z");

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

    private static Geometry CreateFrozenGeometry(string pathData)
    {
        var g = Geometry.Parse(pathData);
        g.Freeze();
        return g;
    }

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
                DrawFluentHeadphonesWithBars(dc, iconSize, bucket, isMuted, fgBrush, inactiveBrush);
            }
            else if (endpointType == AudioEndpointType.DigitalDisplay)
            {
                DrawFluentGlyph(dc, "\uE7F4", iconSize, fgBrush);
                if (isMuted)
                    DrawMonitorMuteCross(dc, iconSize, fgBrush);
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

    private static void DrawFluentHeadphonesWithBars(
        DrawingContext dc,
        int iconSize,
        int bucket,
        bool isMuted,
        Brush activeBrush,
        Brush inactiveBrush)
    {
        // MsHeadphonesFrame spans [2..18] inside a 20x20 viewBox (2px margin on all sides).
        // Crop the 2px margins and map [1.7..18.3] -> [0..iconSize] so it matches Windows 11 tray icon size 1:1.
        double s = iconSize / 16.6;
        var transform = new TransformGroup();
        transform.Children.Add(new TranslateTransform(-1.7, -1.7));
        transform.Children.Add(new ScaleTransform(s, s));

        dc.PushTransform(transform);

        // Add a subtle stroke to match Windows 11 Segoe Fluent Icons stroke thickness (~1.25px at 16px)
        var framePen = new Pen(activeBrush, 0.35) { LineJoin = PenLineJoin.Round };
        framePen.Freeze();
        dc.DrawGeometry(activeBrush, framePen, MsHeadphonesFrame);

        if (isMuted)
        {
            var xPen = new Pen(activeBrush, 1.45)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            xPen.Freeze();

            dc.DrawLine(xPen, new Point(7.5, 11.8), new Point(12.5, 16.8));
            dc.DrawLine(xPen, new Point(12.5, 11.8), new Point(7.5, 16.8));
        }
        else
        {
            // 3 ascending volume bars centered in the open window between the earcups
            DrawRoundBar(dc, 7.3, 14.3, 17.5, bucket >= 1 ? activeBrush : inactiveBrush);
            DrawRoundBar(dc, 10.0, 12.1, 17.5, bucket >= 2 ? activeBrush : inactiveBrush);
            DrawRoundBar(dc, 12.7, 9.9, 17.5, bucket >= 3 ? activeBrush : inactiveBrush);
        }

        dc.Pop();
    }

    private static void DrawRoundBar(DrawingContext dc, double cx, double y1, double y2, Brush brush)
    {
        var pen = new Pen(brush, 1.4)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();
        dc.DrawLine(pen, new Point(cx, y1), new Point(cx, y2));
    }

    private static void DrawMonitorMuteCross(DrawingContext dc, int iconSize, Brush fgBrush)
    {
        double s = iconSize / 20.0;
        var pen = new Pen(fgBrush, Math.Max(1.2, 1.35 * s))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();

        dc.DrawLine(pen, new Point(7.8 * s, 6.2 * s), new Point(12.2 * s, 10.6 * s));
        dc.DrawLine(pen, new Point(12.2 * s, 6.2 * s), new Point(7.8 * s, 10.6 * s));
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
