// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyoutWPF.Classes;
using System.Windows;
using System.Windows.Media;

namespace FluentFlyout.Classes.Tray;

/// <summary>
/// Single unified vector renderer for all SoundBar audio output icons (tray icon, main volume flyout,
/// secondary device volume flyout, and device switch flyout). Drawn in a canonical 20x20 vector space
/// so icons stay razor-sharp at every DPI and match 1:1 across tray and flyouts.
/// </summary>
internal static class AudioVolumeIconRenderer
{
    public const double CanvasSize = 20.0;

    // Official Microsoft Fluent UI System Icons 20px HeadphonesSoundWave frame (MIT license)
    private static readonly Geometry MsHeadphonesFrame = CreateFrozenGeometry(
        "M10 2C14.4183 2 18 5.58172 18 10V16C18 17.1046 17.1046 18 16 18H15.5C15.2239 18 15 17.7761 15 17.5V11.5C15 11.2239 15.2239 11 15.5 11H17V10C17 6.13401 13.866 3 10 3C6.13401 3 3 6.13401 3 10V11H4.5C4.77614 11 5 11.2239 5 11.5V17.5C5 17.7761 4.77614 18 4.5 18H4C2.89543 18 2 17.1046 2 16V10C2 5.58172 5.58172 2 10 2ZM3 16C3 16.5523 3.44772 17 4 17V12H3V16ZM16 17C16.5523 17 17 16.5523 17 16V12H16V17Z");

    // Crisp geometric Fluent speaker cone body (left half of 20x20 viewbox)
    private static readonly Geometry SpeakerConeBody = CreateFrozenGeometry(
        "M 2.3,7.3 H 5.2 L 9.1,3.7 C 9.45,3.38 10.0,3.62 10.0,4.1 V 15.9 C 10.0,16.38 9.45,16.62 9.1,16.3 L 5.2,12.7 H 2.3 C 1.75,12.7 1.3,12.25 1.3,11.7 V 8.3 C 1.3,7.75 1.75,7.3 2.3,7.3 Z");

    // Three concentric Fluent speaker wave arcs centered around (9.8, 10.0)
    private static readonly Geometry SpeakerWave1 = CreateArcGeometry(9.8, 10.0, 2.9, -36, 36);
    private static readonly Geometry SpeakerWave2 = CreateArcGeometry(9.8, 10.0, 5.4, -43, 43);
    private static readonly Geometry SpeakerWave3 = CreateArcGeometry(9.8, 10.0, 7.9, -48, 48);

    private static Geometry CreateFrozenGeometry(string pathData)
    {
        var geometry = Geometry.Parse(pathData);
        geometry.Freeze();
        return geometry;
    }

    private static Geometry CreateArcGeometry(double cx, double cy, double radius, double startDeg, double endDeg)
    {
        double startRad = startDeg * Math.PI / 180.0;
        double endRad = endDeg * Math.PI / 180.0;
        var start = new Point(cx + radius * Math.Cos(startRad), cy + radius * Math.Sin(startRad));
        var end = new Point(cx + radius * Math.Cos(endRad), cy + radius * Math.Sin(endRad));

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, isFilled: false, isClosed: false);
            ctx.ArcTo(
                end,
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: false,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
        }
        geometry.Freeze();
        return geometry;
    }

    public static int ComputeVolumeBucket(int volumePercent, bool isMuted)
    {
        if (isMuted)
            return 0;

        int clamped = Math.Clamp(volumePercent, 0, 100);
        return clamped switch
        {
            0 => 0,
            <= 33 => 1,
            <= 66 => 2,
            _ => 3
        };
    }

    public static Color ComputeInactiveColor(Color activeColor) =>
        Color.FromArgb((byte)Math.Round(activeColor.A * 0.32), activeColor.R, activeColor.G, activeColor.B);

    public static DrawingImage CreateDrawingImage(
        AudioEndpointType endpointType,
        int volumePercent,
        bool isMuted,
        Color activeColor,
        Color? inactiveColor = null)
    {
        var activeBrush = new SolidColorBrush(activeColor);
        activeBrush.Freeze();
        var mutedTrackBrush = new SolidColorBrush(inactiveColor ?? ComputeInactiveColor(activeColor));
        mutedTrackBrush.Freeze();

        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            // Explicit transparent 20x20 bounding box prevents layout shifting as waves/bars toggle.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, CanvasSize, CanvasSize));
            Draw(dc, CanvasSize, endpointType, volumePercent, isMuted, activeBrush, mutedTrackBrush);
        }
        group.Freeze();

        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    public static void Draw(
        DrawingContext dc,
        double targetSize,
        AudioEndpointType endpointType,
        int volumePercent,
        bool isMuted,
        Brush activeBrush,
        Brush inactiveBrush)
    {
        int bucket = ComputeVolumeBucket(volumePercent, isMuted);
        double scale = targetSize / CanvasSize;
        if (Math.Abs(scale - 1.0) > 0.0001)
            dc.PushTransform(new ScaleTransform(scale, scale));

        try
        {
            switch (endpointType)
            {
                case AudioEndpointType.Headphones:
                    DrawHeadphones(dc, bucket, isMuted, activeBrush, inactiveBrush);
                    break;
                case AudioEndpointType.DigitalDisplay:
                    DrawMonitor(dc, bucket, isMuted, activeBrush, inactiveBrush);
                    break;
                default:
                    DrawSpeaker(dc, bucket, isMuted, activeBrush, inactiveBrush);
                    break;
            }
        }
        finally
        {
            if (Math.Abs(scale - 1.0) > 0.0001)
                dc.Pop();
        }
    }

    private static void DrawSpeaker(
        DrawingContext dc,
        int bucket,
        bool isMuted,
        Brush activeBrush,
        Brush inactiveBrush)
    {
        var bodyPen = new Pen(activeBrush, 1.55)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        bodyPen.Freeze();
        dc.DrawGeometry(null, bodyPen, SpeakerConeBody);

        if (isMuted)
        {
            var xPen = CreateRoundPen(activeBrush, 1.65);
            dc.DrawLine(xPen, new Point(12.9, 7.5), new Point(18.1, 12.7));
            dc.DrawLine(xPen, new Point(18.1, 7.5), new Point(12.9, 12.7));
            return;
        }

        dc.DrawGeometry(null, CreateRoundPen(bucket >= 1 ? activeBrush : inactiveBrush, 1.5), SpeakerWave1);
        dc.DrawGeometry(null, CreateRoundPen(bucket >= 2 ? activeBrush : inactiveBrush, 1.5), SpeakerWave2);
        dc.DrawGeometry(null, CreateRoundPen(bucket >= 3 ? activeBrush : inactiveBrush, 1.5), SpeakerWave3);
    }

    private static void DrawHeadphones(
        DrawingContext dc,
        int bucket,
        bool isMuted,
        Brush activeBrush,
        Brush inactiveBrush)
    {
        // Crop MsHeadphonesFrame's 2px outer margins and map [1.7..18.3] -> [0..20] so proportions match Speakers 1:1.
        double s = CanvasSize / 16.6;
        var transform = new TransformGroup();
        transform.Children.Add(new TranslateTransform(-1.7, -1.7));
        transform.Children.Add(new ScaleTransform(s, s));

        dc.PushTransform(transform);
        try
        {
            var framePen = new Pen(activeBrush, 0.35) { LineJoin = PenLineJoin.Round };
            framePen.Freeze();
            dc.DrawGeometry(activeBrush, framePen, MsHeadphonesFrame);

            if (isMuted)
            {
                var xPen = CreateRoundPen(activeBrush, 1.5);
                dc.DrawLine(xPen, new Point(7.5, 11.8), new Point(12.5, 16.8));
                dc.DrawLine(xPen, new Point(12.5, 11.8), new Point(7.5, 16.8));
            }
            else
            {
                DrawRoundBar(dc, 7.3, 14.3, 17.5, 1.45, bucket >= 1 ? activeBrush : inactiveBrush);
                DrawRoundBar(dc, 10.0, 12.1, 17.5, 1.45, bucket >= 2 ? activeBrush : inactiveBrush);
                DrawRoundBar(dc, 12.7, 9.9, 17.5, 1.45, bucket >= 3 ? activeBrush : inactiveBrush);
            }
        }
        finally
        {
            dc.Pop();
        }
    }

    private static void DrawMonitor(
        DrawingContext dc,
        int bucket,
        bool isMuted,
        Brush activeBrush,
        Brush inactiveBrush)
    {
        var framePen = new Pen(activeBrush, 1.55)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        framePen.Freeze();

        dc.DrawRoundedRectangle(null, framePen, new Rect(1.6, 2.5, 16.8, 11.3), 1.6, 1.6);
        dc.DrawLine(framePen, new Point(10.0, 13.8), new Point(10.0, 17.1));
        dc.DrawLine(framePen, new Point(6.1, 17.2), new Point(13.9, 17.2));

        if (isMuted)
        {
            var xPen = CreateRoundPen(activeBrush, 1.5);
            dc.DrawLine(xPen, new Point(7.8, 5.9), new Point(12.2, 10.3));
            dc.DrawLine(xPen, new Point(12.2, 5.9), new Point(7.8, 10.3));
        }
        else
        {
            DrawRoundBar(dc, 7.3, 9.1, 11.1, 1.4, bucket >= 1 ? activeBrush : inactiveBrush);
            DrawRoundBar(dc, 10.0, 7.4, 11.1, 1.4, bucket >= 2 ? activeBrush : inactiveBrush);
            DrawRoundBar(dc, 12.7, 5.7, 11.1, 1.4, bucket >= 3 ? activeBrush : inactiveBrush);
        }
    }

    private static Pen CreateRoundPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        return pen;
    }

    private static void DrawRoundBar(DrawingContext dc, double cx, double y1, double y2, double thickness, Brush brush)
    {
        dc.DrawLine(CreateRoundPen(brush, thickness), new Point(cx, y1), new Point(cx, y2));
    }
}
