// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Wpf.Ui.Appearance;
using static FluentFlyout.Classes.NativeMethods;

namespace FluentFlyout.Classes;

public static class WindowBlurHelper
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    /// <summary>
    /// Removes the DWM drop shadow while preserving Windows 11 rounded corners and applies unified acrylic blur.
    /// </summary>
    public static void ApplyUnifiedFlyoutStyle(Window window, bool enableAcrylic)
    {
        var windowHelper = new WindowInteropHelper(window);
        IntPtr hwnd = windowHelper.EnsureHandle();

        var margins = new MARGINS { cxLeftWidth = 0, cxRightWidth = 0, cyTopHeight = 0, cyBottomHeight = 0 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);

        int cornerPref = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        if (enableAcrylic)
            EnableBlur(window);
        else
            DisableBlur(window);
    }

    /// <summary>
    /// Enables acrylic blur effect on the specified window
    /// </summary>
    /// <param name="window">The window to apply blur to</param>
    /// <param name="blurOpacity">Opacity of the blur (0-255)</param>
    /// <param name="blurBackgroundColor">Background color in BGR format (default: 0x202020)</param>
    public static void EnableBlur(Window window, uint blurOpacity = 175, uint blurBackgroundColor = 0x202020)
    {
        blurOpacity = Math.Clamp(SettingsManager.Current.AcrylicBlurOpacity, 0, 255);

        var windowHelper = new WindowInteropHelper(window);
        IntPtr hwnd = windowHelper.EnsureHandle();

        var currentTheme = ApplicationThemeManager.GetAppTheme();
        if (currentTheme == ApplicationTheme.Light)
        {
            blurBackgroundColor = 0xF3F3F3; // use light background for light theme
        }
        else
        {
            blurBackgroundColor = 0x202020; // use dark background for dark theme
        }

        var accent = new AccentPolicy
        {
            AccentState = AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND,
            GradientColor = (blurOpacity << 24) | (blurBackgroundColor & 0xFFFFFF)
        };

        var accentStructSize = Marshal.SizeOf(accent);
        var accentPtr = Marshal.AllocHGlobal(accentStructSize);
        Marshal.StructureToPtr(accent, accentPtr, false);

        var data = new WindowCompositionAttributeData
        {
            Attribute = WindowCompositionAttribute.WCA_ACCENT_POLICY,
            SizeOfData = accentStructSize,
            Data = accentPtr
        };

        SetWindowCompositionAttribute(hwnd, ref data);

        Marshal.FreeHGlobal(accentPtr);
    }

    /// <summary>
    /// Disables blur effect on the specified window
    /// </summary>
    /// <param name="window">The window to disable blur on</param>
    public static void DisableBlur(Window window)
    {
        var windowHelper = new WindowInteropHelper(window);
        IntPtr hwnd = windowHelper.EnsureHandle();

        var accent = new AccentPolicy
        {
            AccentState = AccentState.ACCENT_DISABLED
        };

        var accentStructSize = Marshal.SizeOf(accent);
        var accentPtr = Marshal.AllocHGlobal(accentStructSize);
        Marshal.StructureToPtr(accent, accentPtr, false);

        var data = new WindowCompositionAttributeData
        {
            Attribute = WindowCompositionAttribute.WCA_ACCENT_POLICY,
            SizeOfData = accentStructSize,
            Data = accentPtr
        };

        SetWindowCompositionAttribute(hwnd, ref data);

        Marshal.FreeHGlobal(accentPtr);
    }

    /// <summary>
    /// Adjusts the blur opacity for all windows that have acrylic blur enabled
    /// </summary>
    /// <param name="newBlurOpacity">New opacity value (0-255)</param>
    public static void AdjustBlurOpacityForAllWindows(uint newBlurOpacity)
    {
        newBlurOpacity = Math.Clamp(newBlurOpacity, 0, 255);

        foreach (Window window in Application.Current.Windows)
        {
            if (window == null) continue;

            var windowHelper = new WindowInteropHelper(window);
            if (windowHelper.Handle == IntPtr.Zero) continue;

            // check if window should have acrylic blur based on settings
            if (ShouldHaveAcrylicBlur(window))
            {
                var currentTheme = ApplicationThemeManager.GetAppTheme();
                uint blurBackgroundColor = currentTheme == ApplicationTheme.Light ? 0xF3F3F3u : 0x202020u;

                var accent = new AccentPolicy
                {
                    AccentState = AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND,
                    GradientColor = (newBlurOpacity << 24) | (blurBackgroundColor & 0xFFFFFF)
                };

                var accentStructSize = Marshal.SizeOf(accent);
                var accentPtr = Marshal.AllocHGlobal(accentStructSize);
                Marshal.StructureToPtr(accent, accentPtr, false);

                var data = new WindowCompositionAttributeData
                {
                    Attribute = WindowCompositionAttribute.WCA_ACCENT_POLICY,
                    SizeOfData = accentStructSize,
                    Data = accentPtr
                };

                SetWindowCompositionAttribute(windowHelper.Handle, ref data);

                Marshal.FreeHGlobal(accentPtr);
            }
        }
    }

    /// <summary>
    /// Checks if a window should have acrylic blur enabled based on settings
    /// </summary>
    private static bool ShouldHaveAcrylicBlur(Window window)
    {
        var windowType = window.GetType().Name;

        return windowType switch
        {
            "MainWindow" => SettingsManager.Current.MediaFlyoutAcrylicWindowEnabled,
            "VolumeMixerWindow" => SettingsManager.Current.VolumeMixerAcrylicWindowEnabled,
            "DeviceSwitchWindow" => SettingsManager.Current.VolumeMixerAcrylicWindowEnabled,
            _ => false
        };
    }
}