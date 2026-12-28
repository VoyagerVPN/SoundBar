// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyoutWPF.Classes;
using System.Runtime.InteropServices;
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
/// Renders the unified crisp vector audio icon at the taskbar's native DPI-scaled SM_CXSMICON size,
/// sharing the exact same vector artwork used inside the volume flyout and secondary device flyout.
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

    public void InvalidateCache()
    {
        _lastKey = null;
        _lastBitmap = null;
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
        bool effectiveMuted = isMuted || clamped == 0;
        int bucket = AudioVolumeIconRenderer.ComputeVolumeBucket(clamped, effectiveMuted);

        var key = new TrayIconRenderKey(endpointType, bucket, effectiveMuted, isDarkTaskbar, iconSize);
        if (_lastKey == key && _lastBitmap != null)
            return _lastBitmap;

        var fgColor = isDarkTaskbar
            ? Color.FromRgb(0xFF, 0xFF, 0xFF)
            : Color.FromRgb(0x11, 0x18, 0x27);
        var inactiveColor = AudioVolumeIconRenderer.ComputeInactiveColor(fgColor);

        var fgBrush = new SolidColorBrush(fgColor);
        fgBrush.Freeze();
        var inactiveBrush = new SolidColorBrush(inactiveColor);
        inactiveBrush.Freeze();

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            AudioVolumeIconRenderer.Draw(dc, iconSize, endpointType, clamped, effectiveMuted, fgBrush, inactiveBrush);
        }

        var rtb = new RenderTargetBitmap(iconSize, iconSize, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();

        _lastKey = key;
        _lastBitmap = rtb;
        return rtb;
    }
}
