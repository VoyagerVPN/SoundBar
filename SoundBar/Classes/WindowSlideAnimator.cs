// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes;
using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes.Composition;
using FluentFlyoutWPF.Classes.Utils;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static FluentFlyout.Classes.NativeMethods;

namespace FluentFlyoutWPF.Classes;

internal enum FlyoutAnimationMode
{
    None = 0,
    EdgeSlide = 1,
    ClassicFade = 2
}

internal readonly record struct MonitorClipRegion(
    bool NeedsClip,
    int Left,
    int Top,
    int Right,
    int Bottom);

/// <summary>
/// Unified flyout transition engine supporting three clean modes:
/// - None (instant appear/dismiss without animation),
/// - EdgeSlide (60/144Hz Win32 SetWindowPos slide from/to the nearest monitor edge with SetWindowRgn
///   monitor-bezel clipping so live Windows 11 Acrylic stays intact and never bleeds onto adjacent monitors),
/// - ClassicFade (standard WPF opacity + subtle vertical slide without WS_EX_LAYERED workarounds).
/// </summary>
internal static class WindowSlideAnimator
{
    private sealed class SlideState
    {
        public Window Window { get; }
        public double FromLeftPx { get; set; }
        public double FromTopPx { get; set; }
        public double ToLeftPx { get; set; }
        public double ToTopPx { get; set; }
        public double CurrentLeftPx { get; set; }
        public double CurrentTopPx { get; set; }
        public double WidthPx { get; set; }
        public double HeightPx { get; set; }
        public uint DpiX { get; set; } = 96;
        public uint DpiY { get; set; } = 96;
        public Rect WorkAreaPx { get; set; }
        public int DurationMs { get; set; }
        public bool EaseOut { get; set; }
        public bool IsClosing { get; set; }
        public bool IsAnimating { get; set; }
        public bool EnableMonitorClip { get; set; }
        public bool HasActiveClip { get; set; }
        public bool IsCloaked { get; set; }
        public bool AddedClickThrough { get; set; }
        public Stopwatch Clock { get; } = new();
        public Action? OnCompleted { get; set; }
        public EventHandler? RenderHandler { get; set; }
        public int Generation { get; set; }
        public int FrameTick { get; set; }

        public SlideState(Window window) => Window = window;
    }

    private static readonly ConditionalWeakTable<Window, SlideState> States = new();
    private static readonly ConditionalWeakTable<Window, FlyoutCompositionHost> CompHosts = new();
    private static readonly List<WeakReference<FlyoutCompositionHost>> LiveCompHosts = [];

    private static FlyoutCompositionHost? TryGetOrCreateCompHost(Window window)
    {
        if (CompHosts.TryGetValue(window, out var existing))
            return existing;

        var engine = CompositionEngine.TryGetOrCreate();
        if (engine == null)
            return null;

        try
        {
            var host = new FlyoutCompositionHost(engine, window);
            CompHosts.Add(window, host);
            LiveCompHosts.Add(new WeakReference<FlyoutCompositionHost>(host));
            return host;
        }
        catch
        {
            return null;
        }
    }

    internal static bool TryApplyCompositionStyle(Window window, bool enableAcrylic)
    {
        if (!CompositionEngine.IsSupportedOs)
            return false;

        var host = TryGetOrCreateCompHost(window);
        if (host == null)
            return false;

        host.PrepareWpfForHardwareGlass();
        host.UpdateBackdropAppearance(enableAcrylic, SettingsManager.Current.AcrylicBlurOpacity);
        return true;
    }

    internal static void RefreshAllCompositionBackdrops(uint? opacityOverride = null)
    {
        uint opacity = opacityOverride ?? SettingsManager.Current.AcrylicBlurOpacity;
        if (Application.Current == null)
            return;

        foreach (Window window in Application.Current.Windows)
        {
            if (window == null || !WindowBlurHelper.IsFlyoutWindow(window))
                continue;

            if (CompHosts.TryGetValue(window, out var host))
                host.UpdateBackdropAppearance(WindowBlurHelper.ShouldHaveAcrylicBlur(window), opacity);
        }
    }

    internal static void SyncBackdrop(Window window)
    {
        if (!CompHosts.TryGetValue(window, out var host))
            return;

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        Rect rect = WindowHelper.GetPlacement(window);
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        uint dpi = GetDpiForWindow(hwnd);
        if (dpi == 0) dpi = 96;
        host.SyncToRestingWindow(rect.Left, rect.Top, rect.Width, rect.Height, dpi, dpi);
    }

    internal static bool TryAnimateVerticalResize(
        Window window,
        double fromTopDip,
        double toTopDip,
        double fromHeightDip,
        double toHeightDip,
        int durationMs,
        Action? onCompleted = null)
    {
        if (!CompHosts.TryGetValue(window, out var host))
            return false;

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return false;

        uint dpi = GetDpiForWindow(hwnd);
        if (dpi == 0) dpi = 96;
        double scale = dpi / 96.0;
        Rect rect = WindowHelper.GetPlacement(window);

        host.AnimateVerticalResize(
            fromTopDip * scale,
            toTopDip * scale,
            fromHeightDip * scale,
            toHeightDip * scale,
            rect.Left,
            rect.Width > 0 ? rect.Width : window.ActualWidth * scale,
            durationMs,
            onCompleted);
        return true;
    }

    internal static void ShutdownComposition()
    {
        for (int i = LiveCompHosts.Count - 1; i >= 0; i--)
        {
            if (LiveCompHosts[i].TryGetTarget(out var host))
                host.Dispose();
        }
        LiveCompHosts.Clear();
        CompositionEngine.Shutdown();
    }

    internal static FlyoutAnimationMode NormalizeMode(int rawMode) =>
        rawMode switch
        {
            0 => FlyoutAnimationMode.None,
            2 => FlyoutAnimationMode.ClassicFade,
            _ => FlyoutAnimationMode.EdgeSlide
        };

    internal static double EvaluateCubicEaseOut(double t)
    {
        double clamped = Math.Clamp(t, 0.0, 1.0);
        double inv = 1.0 - clamped;
        return 1.0 - inv * inv * inv;
    }

    internal static double EvaluateCubicEaseIn(double t)
    {
        double clamped = Math.Clamp(t, 0.0, 1.0);
        return clamped * clamped * clamped;
    }

    internal const double OffscreenMarginPx = 8.0;

    internal static (double OffscreenLeftPx, double OffscreenTopPx) ComputeOffscreenPosition(
        Rect workAreaPx,
        double restLeftPx,
        double restTopPx,
        double widthPx,
        double heightPx,
        int position)
    {
        return position switch
        {
            0 or 3 => (workAreaPx.Left - widthPx - OffscreenMarginPx, restTopPx),  // Left edge
            2 or 5 => (workAreaPx.Right + OffscreenMarginPx, restTopPx),           // Right edge
            4 => (restLeftPx, workAreaPx.Top - heightPx - OffscreenMarginPx),      // Top center edge
            _ => (restLeftPx, workAreaPx.Bottom + OffscreenMarginPx),              // Bottom center edge
        };
    }

    internal static bool IntersectsAnotherMonitor(
        IReadOnlyList<MonitorUtil.MonitorInfo> monitors,
        string? targetDeviceId,
        Rect slideRectPx)
    {
        foreach (var monitor in monitors)
        {
            if (!string.IsNullOrEmpty(targetDeviceId)
                && string.Equals(monitor.deviceId, targetDeviceId, StringComparison.OrdinalIgnoreCase))
                continue;

            if (monitor.monitorArea.IntersectsWith(slideRectPx))
                return true;
        }

        return false;
    }

    private static bool ShouldClipForSlide(
        MonitorUtil.MonitorInfo targetMonitor,
        double fromLeftPx,
        double fromTopPx,
        double toLeftPx,
        double toTopPx,
        double widthPx,
        double heightPx)
    {
        var monitors = MonitorUtil.GetMonitors();
        if (monitors.Count <= 1)
            return false;

        double minX = Math.Min(fromLeftPx, toLeftPx);
        double minY = Math.Min(fromTopPx, toTopPx);
        double maxX = Math.Max(fromLeftPx, toLeftPx) + widthPx;
        double maxY = Math.Max(fromTopPx, toTopPx) + heightPx;
        var sweepRect = new Rect(minX, minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));

        return IntersectsAnotherMonitor(monitors, targetMonitor.deviceId, sweepRect);
    }
    internal static MonitorClipRegion ComputeMonitorClip(
        Rect workAreaPx,
        double windowLeftPx,
        double windowTopPx,
        double widthPx,
        double heightPx)
    {
        int w = Math.Max(1, (int)Math.Round(widthPx));
        int h = Math.Max(1, (int)Math.Round(heightPx));

        int clipLeft = Math.Clamp((int)Math.Round(workAreaPx.Left - windowLeftPx), 0, w);
        int clipTop = Math.Clamp((int)Math.Round(workAreaPx.Top - windowTopPx), 0, h);
        int clipRight = Math.Clamp((int)Math.Round(workAreaPx.Right - windowLeftPx), 0, w);
        int clipBottom = Math.Clamp((int)Math.Round(workAreaPx.Bottom - windowTopPx), 0, h);

        bool needsClip = clipLeft > 0 || clipTop > 0 || clipRight < w || clipBottom < h;
        return new MonitorClipRegion(needsClip, clipLeft, clipTop, clipRight, clipBottom);
    }

    public static bool IsClosing(Window window)
    {
        if (CompHosts.TryGetValue(window, out var compHost) && compHost.IsClosing)
            return true;

        return States.TryGetValue(window, out var state) && state.IsAnimating && state.IsClosing;
    }

    public static Rect? GetTargetRectDips(Window window)
    {
        if (CompHosts.TryGetValue(window, out var compHost))
            return compHost.TargetRectDips;

        if (!States.TryGetValue(window, out var state) || state.WidthPx <= 0 || state.HeightPx <= 0 || state.IsClosing)
            return null;

        double dpiX = state.DpiX > 0 ? state.DpiX : 96.0;
        double dpiY = state.DpiY > 0 ? state.DpiY : 96.0;
        return new Rect(
            state.ToLeftPx * 96.0 / dpiX,
            state.ToTopPx * 96.0 / dpiY,
            state.WidthPx * 96.0 / dpiX,
            state.HeightPx * 96.0 / dpiY);
    }

    public static void Cancel(Window window, bool clearClip = false, bool hideHost = false)
    {
        if (CompHosts.TryGetValue(window, out var compHost))
            compHost.Cancel(hideHost);

        if (!States.TryGetValue(window, out var state))
            return;

        state.Generation++;
        state.IsAnimating = false;
        state.IsClosing = false;
        if (state.RenderHandler != null)
        {
            CompositionTarget.Rendering -= state.RenderHandler;
            state.RenderHandler = null;
        }
        state.OnCompleted = null;
        state.Clock.Stop();
        if (window.Content is UIElement content)
            content.Opacity = 1.0;

        if (clearClip && state.HasActiveClip)
            ClearClip(window, state);

        RestoreCloakAndInput(window, state);
    }

    /// <summary>
    /// Pre-cloaks a hidden window before WPF's Show()/Visibility=Visible call so it never flashes
    /// an un-animated frame before the DComp or EdgeSlide transition begins.
    /// </summary>
    public static void PrepareHiddenForOpen(Window window, FlyoutAnimationMode mode)
    {
        if (mode == FlyoutAnimationMode.None)
            return;

        if (CompositionEngine.IsSupportedOs)
        {
            var compHost = TryGetOrCreateCompHost(window);
            if (compHost != null)
            {
                if (!compHost.IsClosing)
                    compHost.PreCloakWpf();
                return;
            }
        }

        if (mode != FlyoutAnimationMode.EdgeSlide)
            return;

        var state = States.GetValue(window, static w => new SlideState(w));
        if (state.IsAnimating && state.IsClosing)
            return;

        TryCloakAndClickThrough(window, state);
    }

    public static void AnimateOpen(
        Window window,
        FlyoutAnimationMode mode,
        MonitorUtil.MonitorInfo monitor,
        double restLeftPx,
        double restTopPx,
        double widthPx,
        double heightPx,
        int anchorPosition,
        int durationMs)
    {
        if (TryGetOrCreateCompHost(window) is { } compHost)
        {
            window.BeginAnimation(UIElement.OpacityProperty, null);
            window.BeginAnimation(Window.TopProperty, null);
            window.BeginAnimation(Window.LeftProperty, null);
            window.Opacity = 1.0;

            compHost.AnimateOpen(
                mode,
                monitor.workArea,
                monitor.dpiX,
                monitor.dpiY,
                restLeftPx,
                restTopPx,
                widthPx,
                heightPx,
                anchorPosition,
                durationMs,
                WindowBlurHelper.ShouldHaveAcrylicBlur(window));
            return;
        }

        Rect workAreaPx = monitor.workArea;
        uint dpiX = monitor.dpiX;
        uint dpiY = monitor.dpiY;
        var state = States.GetValue(window, static w => new SlideState(w));
        bool wasMidClose = state.IsAnimating && state.IsClosing;
        Rect midCloseRect = wasMidClose ? WindowHelper.GetPlacement(window) : Rect.Empty;
        bool wasPreCloaked = state.IsCloaked;
        bool wasPreClickThrough = state.AddedClickThrough;

        // Cancel any previous loop without uncloaking if caller just pre-cloaked for this open.
        state.Generation++;
        state.IsAnimating = false;
        state.IsClosing = false;
        if (state.RenderHandler != null)
        {
            CompositionTarget.Rendering -= state.RenderHandler;
            state.RenderHandler = null;
        }
        state.OnCompleted = null;
        state.Clock.Stop();
        if (window.Content is UIElement existingContent)
            existingContent.Opacity = 1.0;
        if (state.HasActiveClip)
            ClearClip(window, state);

        uint safeDpiX = dpiX > 0 ? dpiX : 96;
        uint safeDpiY = dpiY > 0 ? dpiY : 96;
        state.WorkAreaPx = workAreaPx;
        state.DpiX = safeDpiX;
        state.DpiY = safeDpiY;
        state.WidthPx = widthPx;
        state.HeightPx = heightPx;
        state.ToLeftPx = restLeftPx;
        state.ToTopPx = restTopPx;
        state.IsClosing = false;
        state.EnableMonitorClip = false;

        window.BeginAnimation(UIElement.OpacityProperty, null);
        window.BeginAnimation(Window.TopProperty, null);
        window.BeginAnimation(Window.LeftProperty, null);

        if (mode == FlyoutAnimationMode.None || durationMs <= 0)
        {
            RestoreCloakAndInput(window, state);
            window.Opacity = 1.0;
            state.CurrentLeftPx = restLeftPx;
            state.CurrentTopPx = restTopPx;
            ApplyPositionAndClip(window, state, restLeftPx, restTopPx);
            WindowHelper.SetVisibility(window, true);
            WindowHelper.SetTopmost(window);
            return;
        }

        if (mode == FlyoutAnimationMode.EdgeSlide)
        {
            var (offLeftPx, offTopPx) = ComputeOffscreenPosition(
                workAreaPx, restLeftPx, restTopPx, widthPx, heightPx, anchorPosition);

            // Only clip via SetWindowRgn when another display physically touches the slide path;
            // avoiding SetWindowRgn over open edge space prevents WPF from skipping occluded repaints.
            state.EnableMonitorClip = ShouldClipForSlide(monitor, offLeftPx, offTopPx, restLeftPx, restTopPx, widthPx, heightPx);
            window.Opacity = 1.0;

            if (wasMidClose && midCloseRect.Width > 0 && midCloseRect.Height > 0)
            {
                // Window is already painted; ensure native visibility is on and reverse smoothly.
                RestoreCloakAndInput(window, state);
                WindowHelper.SetVisibility(window, true);
                WindowHelper.SetTopmost(window);
                RunSlideLoop(window, state, midCloseRect.Left, midCloseRect.Top, restLeftPx, restTopPx, durationMs, easeOut: true, isClosing: false, onCompleted: null, needsWpfNudge: false);
                return;
            }

            // Prime the full DWM redirection bitmap while cloaked (DWMWA_CLOAK = 1) at the on-screen
            // resting position. Because Windows/WPF clips D3D9 presentation to the on-screen portion
            // of the HWND, priming on-screen while invisible guarantees every single pixel of the
            // window is already rasterized BEFORE it slides across the monitor edge (zero 1-frame
            // unrendered Acrylic gap at the screen bezel).
            bool cloaked = wasPreCloaked || TryCloakAndClickThrough(window, state);
            if (cloaked)
            {
                state.IsCloaked = true;
                state.AddedClickThrough = wasPreClickThrough || state.AddedClickThrough;

                window.UpdateLayout();
                ClearClip(window, state);
                SetWindowPosRaw(window, restLeftPx, restTopPx);
                WindowHelper.SetVisibility(window, true);
                NudgeWpfPresent(window, state);

                int primeGen = ++state.Generation;
                int primeTicks = 0;
                state.IsAnimating = true;

                EventHandler primeHandler = null!;
                primeHandler = (_, _) =>
                {
                    if (state.Generation != primeGen)
                    {
                        CompositionTarget.Rendering -= primeHandler;
                        return;
                    }

                    primeTicks++;
                    if (primeTicks == 1)
                    {
                        // Tick 1 commits the initial full on-screen frame to wpfgfx; restore exact 1.0 opacity.
                        if (window.Content is UIElement content)
                            content.Opacity = 1.0;
                        return;
                    }

                    // Tick 2: wpfgfx has presented the full on-screen redirection bitmap to DWM.
                    // Move off-screen while still cloaked, uncloak, and start the smooth edge slide.
                    CompositionTarget.Rendering -= primeHandler;
                    state.RenderHandler = null;

                    ApplyPositionAndClip(window, state, offLeftPx, offTopPx);
                    WindowHelper.SetTopmost(window);
                    RestoreCloakAndInput(window, state);

                    RunSlideLoop(window, state, offLeftPx, offTopPx, restLeftPx, restTopPx, durationMs, easeOut: true, isClosing: false, onCompleted: null, needsWpfNudge: false);
                };

                state.RenderHandler = primeHandler;
                CompositionTarget.Rendering += primeHandler;
                return;
            }

            // Fallback if DWMWA_CLOAK is unavailable on this OS/compositor
            RestoreCloakAndInput(window, state);
            window.UpdateLayout();
            ApplyPositionAndClip(window, state, offLeftPx, offTopPx);
            WindowHelper.SetVisibility(window, true);
            WindowHelper.SetTopmost(window);

            RunSlideLoop(window, state, offLeftPx, offTopPx, restLeftPx, restTopPx, durationMs, easeOut: true, isClosing: false, onCompleted: null, needsWpfNudge: true);
            return;
        }

        RestoreCloakAndInput(window, state);

        // ClassicFade: clean WPF opacity + subtle vertical slide without WS_EX_LAYERED hacks
        bool isTopHalf = restTopPx + heightPx / 2.0 < workAreaPx.Top + workAreaPx.Height / 2.0;
        double startTopPx = restTopPx + (isTopHalf ? -14.0 : 14.0);
        double startTopDip = startTopPx * 96.0 / safeDpiY;
        double endTopDip = restTopPx * 96.0 / safeDpiY;

        WindowHelper.SetPosition(window, restLeftPx, startTopPx);
        window.Opacity = 0.0;
        WindowHelper.SetVisibility(window, true);
        WindowHelper.SetTopmost(window);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(durationMs));
        window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease });
        window.BeginAnimation(Window.TopProperty, new DoubleAnimation(startTopDip, endTopDip, duration) { EasingFunction = ease });
    }

    public static void AnimateClose(
        Window window,
        FlyoutAnimationMode mode,
        MonitorUtil.MonitorInfo monitor,
        int anchorPosition,
        int durationMs,
        Action? onCompleted = null)
    {
        if (CompHosts.TryGetValue(window, out var compHost))
        {
            compHost.AnimateClose(
                mode,
                monitor.workArea,
                monitor.dpiX,
                monitor.dpiY,
                anchorPosition,
                durationMs,
                onCompleted);
            return;
        }

        Rect workAreaPx = monitor.workArea;
        uint dpiX = monitor.dpiX;
        uint dpiY = monitor.dpiY;
        var state = States.GetValue(window, static w => new SlideState(w));
        Cancel(window, clearClip: false);

        Rect rect = WindowHelper.GetPlacement(window);
        uint safeDpiX = dpiX > 0 ? dpiX : 96;
        uint safeDpiY = dpiY > 0 ? dpiY : 96;
        state.WorkAreaPx = workAreaPx;
        state.DpiX = safeDpiX;
        state.DpiY = safeDpiY;
        state.WidthPx = Math.Max(rect.Width, 1);
        state.HeightPx = Math.Max(rect.Height, 1);
        state.IsClosing = true;

        if (mode == FlyoutAnimationMode.None || durationMs <= 0)
        {
            ClearClip(window, state);
            state.IsClosing = false;
            onCompleted?.Invoke();
            return;
        }

        if (mode == FlyoutAnimationMode.EdgeSlide)
        {
            var (offLeftPx, offTopPx) = ComputeOffscreenPosition(
                workAreaPx, rect.Left, rect.Top, state.WidthPx, state.HeightPx, anchorPosition);

            state.EnableMonitorClip = ShouldClipForSlide(monitor, rect.Left, rect.Top, offLeftPx, offTopPx, state.WidthPx, state.HeightPx);

            window.BeginAnimation(UIElement.OpacityProperty, null);
            window.BeginAnimation(Window.TopProperty, null);
            window.BeginAnimation(Window.LeftProperty, null);
            window.Opacity = 1.0;

            RunSlideLoop(window, state, rect.Left, rect.Top, offLeftPx, offTopPx, durationMs, easeOut: false, isClosing: true, onCompleted: () =>
            {
                ClearClip(window, state);
                onCompleted?.Invoke();
            }, needsWpfNudge: false);
            return;
        }

        // ClassicFade
        int generation = ++state.Generation;
        state.IsAnimating = true;
        bool isTopHalf = rect.Top + rect.Height / 2.0 < workAreaPx.Top + workAreaPx.Height / 2.0;
        double startTopDip = rect.Top * 96.0 / safeDpiY;
        double endTopDip = (rect.Top + (isTopHalf ? -10.0 : 10.0)) * 96.0 / safeDpiY;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(durationMs));
        var opacityAnim = new DoubleAnimation(window.Opacity, 0.0, duration) { EasingFunction = ease };
        var topAnim = new DoubleAnimation(startTopDip, endTopDip, duration) { EasingFunction = ease };

        opacityAnim.Completed += (_, _) =>
        {
            if (state.Generation != generation)
                return;

            state.IsAnimating = false;
            state.IsClosing = false;
            onCompleted?.Invoke();
        };

        window.BeginAnimation(Window.TopProperty, topAnim);
        window.BeginAnimation(UIElement.OpacityProperty, opacityAnim);
    }

    private static void RunSlideLoop(
        Window window,
        SlideState state,
        double fromLeftPx,
        double fromTopPx,
        double toLeftPx,
        double toTopPx,
        int durationMs,
        bool easeOut,
        bool isClosing,
        Action? onCompleted,
        bool needsWpfNudge)
    {
        int generation = ++state.Generation;
        state.FromLeftPx = fromLeftPx;
        state.FromTopPx = fromTopPx;
        state.ToLeftPx = toLeftPx;
        state.ToTopPx = toTopPx;
        state.DurationMs = durationMs;
        state.EaseOut = easeOut;
        state.IsClosing = isClosing;
        state.IsAnimating = true;
        state.OnCompleted = onCompleted;
        state.CurrentLeftPx = fromLeftPx;
        state.CurrentTopPx = fromTopPx;
        state.FrameTick = 0;

        ApplyPositionAndClip(window, state, fromLeftPx, fromTopPx);
        if (needsWpfNudge && !isClosing)
            NudgeWpfPresent(window, state);
        state.Clock.Restart();

        EventHandler handler = null!;
        handler = (_, _) =>
        {
            if (state.Generation != generation)
            {
                CompositionTarget.Rendering -= handler;
                return;
            }

            double progress = state.Clock.Elapsed.TotalMilliseconds / state.DurationMs;
            double eased = state.EaseOut
                ? EvaluateCubicEaseOut(progress)
                : EvaluateCubicEaseIn(progress);

            double x = state.FromLeftPx + (state.ToLeftPx - state.FromLeftPx) * eased;
            double y = state.FromTopPx + (state.ToTopPx - state.FromTopPx) * eased;
            state.CurrentLeftPx = x;
            state.CurrentTopPx = y;
            ApplyPositionAndClip(window, state, x, y);

            if (needsWpfNudge && !state.IsClosing)
                NudgeWpfPresent(window, state);

            if (progress >= 1.0)
            {
                CompositionTarget.Rendering -= handler;
                state.RenderHandler = null;
                state.Clock.Stop();
                state.IsAnimating = false;
                state.IsClosing = false;
                state.CurrentLeftPx = state.ToLeftPx;
                state.CurrentTopPx = state.ToTopPx;
                ApplyPositionAndClip(window, state, state.ToLeftPx, state.ToTopPx);
                if (window.Content is UIElement content)
                    content.Opacity = 1.0;

                var completed = state.OnCompleted;
                state.OnCompleted = null;
                completed?.Invoke();
            }
        };

        state.RenderHandler = handler;
        CompositionTarget.Rendering += handler;
    }

    private static void NudgeWpfPresent(Window window, SlideState state)
    {
        if (window.Content is UIElement content)
        {
            content.Opacity = (++state.FrameTick & 1) == 0 ? 1.0 : 0.999;
        }
    }

    private static void ApplyPositionAndClip(Window window, SlideState state, double leftPx, double topPx)
    {
        var helper = new WindowInteropHelper(window);
        IntPtr hwnd = helper.Handle;
        if (hwnd == IntPtr.Zero)
            return;

        SetWindowPos(
            hwnd,
            0,
            (int)Math.Round(leftPx),
            (int)Math.Round(topPx),
            0,
            0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

        if (!state.EnableMonitorClip)
        {
            if (state.HasActiveClip)
                ClearClip(window, state);
            return;
        }

        var clip = ComputeMonitorClip(state.WorkAreaPx, leftPx, topPx, state.WidthPx, state.HeightPx);

        if (clip.NeedsClip)
        {
            int w = Math.Max(1, (int)Math.Round(state.WidthPx));
            int h = Math.Max(1, (int)Math.Round(state.HeightPx));
            int cornerDiameter = Math.Max(8, (int)Math.Round(16.0 * state.DpiX / 96.0));

            IntPtr clipRgn = CreateRectRgn(clip.Left, clip.Top, clip.Right, clip.Bottom);
            IntPtr roundRgn = CreateRoundRectRgn(0, 0, w + 1, h + 1, cornerDiameter, cornerDiameter);

            if (clipRgn != IntPtr.Zero && roundRgn != IntPtr.Zero)
            {
                CombineRgn(clipRgn, clipRgn, roundRgn, RGN_AND);
                DeleteObject(roundRgn);

                if (SetWindowRgn(hwnd, clipRgn, true) == 0)
                    DeleteObject(clipRgn);
                else
                    state.HasActiveClip = true;

                // Force WPF to repaint newly uncovered pixels when expanding out of the monitor bezel.
                if (!state.IsClosing)
                    window.InvalidateVisual();
            }
            else
            {
                if (clipRgn != IntPtr.Zero) DeleteObject(clipRgn);
                if (roundRgn != IntPtr.Zero) DeleteObject(roundRgn);
            }
        }
        else if (state.HasActiveClip)
        {
            ClearClip(window, state);
            window.InvalidateVisual();
        }
    }

    private static bool TryCloakAndClickThrough(Window window, SlideState state)
    {
        var helper = new WindowInteropHelper(window);
        IntPtr hwnd = helper.Handle;
        if (hwnd == IntPtr.Zero)
            hwnd = helper.EnsureHandle();
        if (hwnd == IntPtr.Zero)
            return false;

        int cloak = 1;
        if (DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref cloak, sizeof(int)) != 0)
            return false;

        state.IsCloaked = true;

        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        if ((exStyle & WS_EX_TRANSPARENT) == 0)
        {
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT);
            state.AddedClickThrough = true;
        }

        return true;
    }

    private static void RestoreCloakAndInput(Window window, SlideState state)
    {
        if (!state.IsCloaked && !state.AddedClickThrough)
            return;

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
        {
            if (state.AddedClickThrough)
            {
                int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE, exStyle & ~WS_EX_TRANSPARENT);
            }

            if (state.IsCloaked)
            {
                int cloak = 0;
                DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref cloak, sizeof(int));
            }
        }

        state.AddedClickThrough = false;
        state.IsCloaked = false;
    }

    private static void SetWindowPosRaw(Window window, double leftPx, double topPx)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        SetWindowPos(
            hwnd,
            0,
            (int)Math.Round(leftPx),
            (int)Math.Round(topPx),
            0,
            0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private static void ClearClip(Window window, SlideState state)
    {
        if (!state.HasActiveClip)
            return;

        var helper = new WindowInteropHelper(window);
        IntPtr hwnd = helper.Handle;
        if (hwnd != IntPtr.Zero)
            SetWindowRgn(hwnd, IntPtr.Zero, true);
        state.HasActiveClip = false;
    }
}
