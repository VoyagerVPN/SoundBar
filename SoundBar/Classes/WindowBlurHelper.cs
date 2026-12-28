// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Wpf.Ui.Appearance;
using static FluentFlyout.Classes.NativeMethods;

namespace FluentFlyout.Classes;

public static class WindowBlurHelper
{
    private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_NONE = 1;

    private static readonly SolidColorBrush DarkFallbackBackground = CreateFrozenBrush(Color.FromRgb(0x20, 0x20, 0x20));
    private static readonly SolidColorBrush LightFallbackBackground = CreateFrozenBrush(Color.FromRgb(0xF3, 0xF3, 0xF3));

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Attaches a borderless WindowChrome matching what MicaWindow previously configured so standard
    /// WPF flyout windows have zero non-client title bar strip while preserving Win11 rounded corners.
    /// </summary>
    public static void ConfigureBorderlessFlyoutChrome(Window window)
    {
        if (WindowChrome.GetWindowChrome(window) != null)
            return;

        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0)
        });
    }

    /// <summary>
    /// Removes the DWM drop shadow while preserving Windows 11 rounded corners and applies unified acrylic blur
    /// (or an opaque theme-matching surface when acrylic is disabled).
    /// </summary>
    public static void ApplyUnifiedFlyoutStyle(Window window, bool enableAcrylic)
    {
        ConfigureBorderlessFlyoutChrome(window);

        if (IsFlyoutWindow(window) && WindowSlideAnimator.TryApplyCompositionStyle(window, enableAcrylic))
            return;

        var windowHelper = new WindowInteropHelper(window);
        IntPtr hwnd = windowHelper.EnsureHandle();

        bool isLight = ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Light;
        int darkMode = isLight ? 0 : 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        // Disable Windows DWM show/hide ghost transitions so our slide animation is the sole transition.
        int disableTransitions = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref disableTransitions, sizeof(int));

        var margins = new MARGINS { cxLeftWidth = 0, cxRightWidth = 0, cyTopHeight = 0, cyBottomHeight = 0 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);

        int cornerPref = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        int noBackdrop = DWMSBT_NONE;
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref noBackdrop, sizeof(int));

        if (enableAcrylic)
        {
            window.Background = Brushes.Transparent;
            if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
                target.BackgroundColor = Colors.Transparent;

            EnableBlur(window);
        }
        else
        {
            DisableBlur(window);

            Brush opaqueBrush = window.TryFindResource("ApplicationBackgroundBrush") as Brush
                ?? (isLight ? LightFallbackBackground : DarkFallbackBackground);
            window.Background = opaqueBrush;

            if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            {
                target.BackgroundColor = opaqueBrush is SolidColorBrush scb
                    ? scb.Color
                    : (isLight ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x20, 0x20, 0x20));
            }
        }
    }

    /// <summary>
    /// Re-applies unified flyout styling (dark mode, acrylic tint or opaque fallback) to all flyout windows.
    /// </summary>
    public static void RefreshStyleForAllWindows()
    {
        if (Application.Current == null)
            return;

        foreach (Window window in Application.Current.Windows)
        {
            if (window == null || !IsFlyoutWindow(window))
                continue;

            var windowHelper = new WindowInteropHelper(window);
            if (windowHelper.Handle == IntPtr.Zero)
                continue;

            ApplyUnifiedFlyoutStyle(window, ShouldHaveAcrylicBlur(window));
        }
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
        WindowSlideAnimator.RefreshAllCompositionBackdrops(newBlurOpacity);

        if (Application.Current == null)
            return;

        foreach (Window window in Application.Current.Windows)
        {
            if (window == null) continue;
            if (IsFlyoutWindow(window) && FluentFlyoutWPF.Classes.Composition.CompositionEngine.IsSupportedOs)
                continue;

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

    internal static bool IsFlyoutWindow(Window window) =>
        window.GetType().Name is "MainWindow" or "VolumeMixerWindow" or "SecondaryVolumeWindow" or "DeviceSwitchWindow";

    /// <summary>
    /// Checks if a window should have acrylic blur enabled based on settings
    /// </summary>
    internal static bool ShouldHaveAcrylicBlur(Window window)
    {
        var windowType = window.GetType().Name;

        return windowType switch
        {
            "MainWindow" => SettingsManager.Current.MediaFlyoutAcrylicWindowEnabled,
            "VolumeMixerWindow" => SettingsManager.Current.VolumeMixerAcrylicWindowEnabled,
            "SecondaryVolumeWindow" => SettingsManager.Current.VolumeMixerAcrylicWindowEnabled,
            "DeviceSwitchWindow" => SettingsManager.Current.MediaFlyoutAcrylicWindowEnabled,
            _ => false
        };
    }
}
