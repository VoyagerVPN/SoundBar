// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes;
using FluentFlyout.Classes.Settings;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using CompContainerVisual = global::Windows.UI.Composition.ContainerVisual;
using CompColor = global::Windows.UI.Color;
using Wpf.Ui.Appearance;
using static FluentFlyout.Classes.NativeMethods;

namespace FluentFlyoutWPF.Classes.Composition;

/// <summary>
/// Owns a stationary, click-through Windows.UI.Composition backdrop HWND for a single flyout window.
/// Renders live Win11 HostBackdropBrush acrylic with GPU-animated Blur.BlurAmount, hardware monitor-bezel
/// InsetClip, rounded corner geometry, a 1px Fluent stroke, and a CompositionDrawingSurface snapshot during
/// 160-260ms transitions. At rest, hands off seamlessly to the owned Hardware D3D9Ex Glass WPF window.
/// </summary>
internal sealed class FlyoutCompositionHost : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private const int WsClipChildren = 0x02000000;
    private const int WsExTopmost = 0x00000008;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoRedirectionBitmap = 0x00200000;
    private const int GwlHwndParent = -8;
    private const int DwmwaTransitionsForceDisabled = 3;
    private const int DwmwaUseHostBackdropBrush = 17;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwcpDoNotRound = 1;
    private const int DwmsbtNone = 1;
    private const float BaseBlurAmount = 24.0f;
    private const float BaseCornerRadiusDip = 8.0f;

    private const uint SwpNoOwnerZOrder = 0x0200;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        int dwExStyle,
        string lpClassName,
        string lpWindowName,
        int dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    private readonly CompositionEngine _engine;
    private readonly Window _wpfWindow;
    private IntPtr _hostHwnd;
    private DesktopWindowTarget? _target;
    private CompContainerVisual? _root;
    private CompContainerVisual? _card;
    private CompositionRoundedRectangleGeometry? _clipGeometry;
    private SpriteVisual? _blurVisual;
    private CompositionEffectBrush? _blurBrush;
    private SpriteVisual? _tintVisual;
    private CompositionColorBrush? _tintBrush;
    private SpriteVisual? _wpfSprite;
    private CompositionDrawingSurface? _wpfSurface;
    private CompositionSurfaceBrush? _wpfSurfaceBrush;
    private ShapeVisual? _borderVisual;
    private CompositionRoundedRectangleGeometry? _borderGeometry;
    private CompositionSpriteShape? _borderShape;
    private CompositionColorBrush? _borderStrokeBrush;

    private int _surfaceWidthPx;
    private int _surfaceHeightPx;
    private int _hostLeftPx;
    private int _hostTopPx;
    private int _hostWidthPx;
    private int _hostHeightPx;
    private int _cardWidthPx;
    private int _cardHeightPx;
    private Vector3 _restCardOffset;
    private float _dpiScale = 1.0f;
    private bool _acrylicEnabled = true;
    private bool _ownerAttached;
    private bool _isHostVisible;
    private bool _isWpfCloaked;
    private bool _addedWpfClickThrough;
    private int _animationGeneration;
    private bool _isAnimating;
    private bool _isClosing;
    private Rect _targetRestRectPx;
    private uint _dpiX = 96;
    private uint _dpiY = 96;
    private bool _disposed;

    public bool IsClosing => _isAnimating && _isClosing;
    public bool IsAnimating => _isAnimating;
    public IntPtr HostHwnd => _hostHwnd;

    public Rect? TargetRectDips
    {
        get
        {
            if (_isClosing || _targetRestRectPx.Width <= 0 || _targetRestRectPx.Height <= 0)
                return null;

            double dx = _dpiX > 0 ? _dpiX : 96.0;
            double dy = _dpiY > 0 ? _dpiY : 96.0;
            return new Rect(
                _targetRestRectPx.Left * 96.0 / dx,
                _targetRestRectPx.Top * 96.0 / dy,
                _targetRestRectPx.Width * 96.0 / dx,
                _targetRestRectPx.Height * 96.0 / dy);
        }
    }

    public FlyoutCompositionHost(CompositionEngine engine, Window wpfWindow)
    {
        _engine = engine;
        _wpfWindow = wpfWindow;

        InitializeVisualTree();
        _engine.DeviceRestored += OnEngineDeviceRestored;
        _wpfWindow.Closed += OnWpfWindowClosed;
    }

    private void InitializeVisualTree()
    {
        _hostHwnd = CreateWindowExW(
            WsExNoRedirectionBitmap | WsExTopmost | WsExToolWindow | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT,
            "STATIC",
            string.Empty,
            WS_POPUP | WsClipChildren,
            0, 0, 16, 16,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero);

        if (_hostHwnd == IntPtr.Zero)
            throw new InvalidOperationException($"Failed to create DComp host HWND (Win32 error {Marshal.GetLastWin32Error()})");

        int enableHostBackdrop = 1;
        DwmSetWindowAttribute(_hostHwnd, DwmwaUseHostBackdropBrush, ref enableHostBackdrop, sizeof(int));

        int disableTransitions = 1;
        DwmSetWindowAttribute(_hostHwnd, DwmwaTransitionsForceDisabled, ref disableTransitions, sizeof(int));

        var compositor = _engine.Compositor;
        _target = _engine.CreateDesktopWindowTarget(_hostHwnd, isTopmost: false);

        _root = compositor.CreateContainerVisual();
        _root.Clip = compositor.CreateInsetClip(0, 0, 0, 0);
        _target.Root = _root;

        // IMPORTANT: _card.Opacity MUST remain 1.0 at all times; Opacity < 1.0 on a parent
        // ContainerVisual forces offscreen isolation and breaks CompositionHostBackdropBrush blur.
        _card = compositor.CreateContainerVisual();
        _card.Opacity = 1.0f;

        _clipGeometry = compositor.CreateRoundedRectangleGeometry();
        _card.Clip = compositor.CreateGeometricClip(_clipGeometry);
        _root.Children.InsertAtBottom(_card);

        _blurBrush = _engine.CreateAnimatableBlurBrush(BaseBlurAmount);
        _blurVisual = compositor.CreateSpriteVisual();
        _blurVisual.Brush = _blurBrush;
        _card.Children.InsertAtBottom(_blurVisual);

        _tintBrush = compositor.CreateColorBrush(CompColor.FromArgb(165, 0x20, 0x20, 0x20));
        _tintVisual = compositor.CreateSpriteVisual();
        _tintVisual.Brush = _tintBrush;
        _card.Children.InsertAtTop(_tintVisual);

        _wpfSurface = _engine.CreateDrawingSurface(16, 16);
        _surfaceWidthPx = 16;
        _surfaceHeightPx = 16;
        _wpfSurfaceBrush = compositor.CreateSurfaceBrush(_wpfSurface);
        _wpfSurfaceBrush.Stretch = CompositionStretch.Fill;
        _wpfSprite = compositor.CreateSpriteVisual();
        _wpfSprite.Brush = _wpfSurfaceBrush;
        _wpfSprite.IsVisible = false;
        _card.Children.InsertAtTop(_wpfSprite);

        // Crisp 1px Fluent stroke in DComp so both animated and resting glass share the exact same edge
        _borderGeometry = compositor.CreateRoundedRectangleGeometry();
        _borderStrokeBrush = compositor.CreateColorBrush(CompColor.FromArgb(46, 255, 255, 255));
        _borderShape = compositor.CreateSpriteShape(_borderGeometry);
        _borderShape.StrokeBrush = _borderStrokeBrush;
        _borderShape.StrokeThickness = 1.0f;
        _borderVisual = compositor.CreateShapeVisual();
        _borderVisual.Shapes.Add(_borderShape);
        _card.Children.InsertAtTop(_borderVisual);
    }

    private void OnEngineDeviceRestored(object? sender, EventArgs e)
    {
        if (_disposed)
            return;

        _wpfWindow.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
                return;

            try
            {
                _wpfSurface?.Dispose();
                _wpfSurface = _engine.CreateDrawingSurface(Math.Max(1, _surfaceWidthPx), Math.Max(1, _surfaceHeightPx));
                if (_wpfSurfaceBrush != null)
                    _wpfSurfaceBrush.Surface = _wpfSurface;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to recreate DrawingSurface after device loss");
            }
        });
    }

    private void OnWpfWindowClosed(object? sender, EventArgs e)
    {
        Dispose();
    }

    public void UpdateBackdropAppearance(bool enableAcrylic, uint blurOpacity)
    {
        if (_disposed || _tintBrush == null || _blurVisual == null || _borderStrokeBrush == null)
            return;

        _acrylicEnabled = enableAcrylic;
        bool isLight = ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Light;
        byte baseR = isLight ? (byte)0xF3 : (byte)0x20;
        byte baseG = isLight ? (byte)0xF3 : (byte)0x20;
        byte baseB = isLight ? (byte)0xF3 : (byte)0x20;

        if (enableAcrylic)
        {
            byte tintAlpha = (byte)Math.Clamp(blurOpacity, 0, 255);
            _blurVisual.IsVisible = true;
            _tintBrush.Color = CompColor.FromArgb(tintAlpha, baseR, baseG, baseB);
        }
        else
        {
            _blurVisual.IsVisible = false;
            _tintBrush.Color = CompColor.FromArgb(255, baseR, baseG, baseB);
        }

        _borderStrokeBrush.Color = isLight
            ? CompColor.FromArgb(38, 0, 0, 0)
            : CompColor.FromArgb(42, 255, 255, 255);
    }

    public void PrepareWpfForHardwareGlass()
    {
        if (_disposed)
            return;

        var helper = new WindowInteropHelper(_wpfWindow);
        IntPtr wpfHwnd = helper.EnsureHandle();
        if (wpfHwnd == IntPtr.Zero)
            return;

        WindowBlurHelper.ConfigureBorderlessFlyoutChrome(_wpfWindow);
        TextOptions.SetTextRenderingMode(_wpfWindow, TextRenderingMode.Grayscale);

        _wpfWindow.Background = Brushes.Transparent;
        if (HwndSource.FromHwnd(wpfHwnd)?.CompositionTarget is { } ct)
            ct.BackgroundColor = Colors.Transparent;

        int disableTransitions = 1;
        DwmSetWindowAttribute(wpfHwnd, DwmwaTransitionsForceDisabled, ref disableTransitions, sizeof(int));

        int doNotRound = DwmwcpDoNotRound;
        DwmSetWindowAttribute(wpfHwnd, DwmwaWindowCornerPreference, ref doNotRound, sizeof(int));

        int noBackdrop = DwmsbtNone;
        DwmSetWindowAttribute(wpfHwnd, DwmwaSystemBackdropType, ref noBackdrop, sizeof(int));

        // Disable legacy Win10 ACCENT_ENABLE_ACRYLICBLURBEHIND on the WPF HWND (DComp host renders acrylic)
        WindowBlurHelper.DisableBlur(_wpfWindow);

        // Sheet-of-glass with zero DWM drop shadow while preserving full D3D9Ex hardware acceleration
        var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        DwmExtendFrameIntoClientArea(wpfHwnd, ref margins);

        AttachOwner(wpfHwnd);
    }

    private void AttachOwner(IntPtr wpfHwnd)
    {
        if (_disposed || _hostHwnd == IntPtr.Zero || wpfHwnd == IntPtr.Zero || _ownerAttached)
            return;

        SetWindowLongPtr(wpfHwnd, GwlHwndParent, _hostHwnd);
        _ownerAttached = true;
    }

    public void DetachOwner()
    {
        if (!_ownerAttached)
            return;

        IntPtr wpfHwnd = new WindowInteropHelper(_wpfWindow).Handle;
        if (wpfHwnd != IntPtr.Zero && IsWindow(wpfHwnd))
            SetWindowLongPtr(wpfHwnd, GwlHwndParent, IntPtr.Zero);

        _ownerAttached = false;
    }

    public void PreCloakWpf()
    {
        if (_disposed)
            return;

        var helper = new WindowInteropHelper(_wpfWindow);
        IntPtr hwnd = helper.Handle;
        if (hwnd == IntPtr.Zero)
            hwnd = helper.EnsureHandle();
        if (hwnd == IntPtr.Zero)
            return;

        if (!_isWpfCloaked)
        {
            int cloak = 1;
            if (DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref cloak, sizeof(int)) == 0)
                _isWpfCloaked = true;
        }

        if (!_addedWpfClickThrough)
        {
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            if ((exStyle & WS_EX_TRANSPARENT) == 0)
            {
                SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT);
                _addedWpfClickThrough = true;
            }
        }
    }

    private void UncloakWpf()
    {
        IntPtr hwnd = new WindowInteropHelper(_wpfWindow).Handle;
        if (hwnd != IntPtr.Zero)
        {
            if (_addedWpfClickThrough)
            {
                int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE, exStyle & ~WS_EX_TRANSPARENT);
            }

            if (_isWpfCloaked)
            {
                int cloak = 0;
                DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref cloak, sizeof(int));
            }
        }

        _addedWpfClickThrough = false;
        _isWpfCloaked = false;
    }

    public void AnimateOpen(
        FlyoutAnimationMode mode,
        Rect workAreaPx,
        uint dpiX,
        uint dpiY,
        double restLeftPx,
        double restTopPx,
        double widthPx,
        double heightPx,
        int anchorPosition,
        int durationMs,
        bool enableAcrylic)
    {
        if (_disposed || _root == null || _card == null || _blurVisual == null || _blurBrush == null || _tintVisual == null || _wpfSprite == null || _borderVisual == null)
            return;

        bool wasMidClose = _isAnimating && _isClosing;
        Vector3 prevCardOffset = _card.Offset;
        int prevHostLeft = _hostLeftPx;
        int prevHostTop = _hostTopPx;
        float prevOpacity = _tintVisual.Opacity;

        int gen = ++_animationGeneration;
        _isClosing = false;
        _isAnimating = true;

        _dpiX = dpiX > 0 ? dpiX : 96;
        _dpiY = dpiY > 0 ? dpiY : 96;
        _dpiScale = _dpiX / 96.0f;

        int wPx = Math.Max(1, (int)Math.Round(widthPx));
        int hPx = Math.Max(1, (int)Math.Round(heightPx));
        int restX = (int)Math.Round(restLeftPx);
        int restY = (int)Math.Round(restTopPx);
        _targetRestRectPx = new Rect(restX, restY, wPx, hPx);

        UpdateBackdropAppearance(enableAcrylic, SettingsManager.Current.AcrylicBlurOpacity);

        // Compute stationary hostHwnd strictly clamped inside workArea so EdgeSlide never bleeds across monitors
        ComputeHostGeometry(mode, workAreaPx, restX, restY, wPx, hPx, anchorPosition,
            out int hostX, out int hostY, out int hostW, out int hostH,
            out Vector3 startOffset, out Vector3 endOffset);

        PositionHostAndCard(hostX, hostY, hostW, hostH, wPx, hPx, endOffset);

        // Prepare interactive WPF window at exact resting pixels while cloaked, then capture snapshot
        PreCloakWpf();
        PrepareWpfForHardwareGlass();
        PositionWpfWindow(restX, restY, wPx, hPx, show: true);
        _wpfWindow.UpdateLayout();
        ApplyWpfRoundedClip(wPx, hPx);

        float targetBlur = enableAcrylic ? BaseBlurAmount * _dpiScale : 0f;

        if (mode == FlyoutAnimationMode.None || durationMs <= 0)
        {
            _isAnimating = false;
            StopAllAnimations();
            _card.Offset = endOffset;
            _blurBrush.Properties.InsertScalar("Blur.BlurAmount", targetBlur);
            _blurVisual.Opacity = 1.0f;
            _tintVisual.Opacity = 1.0f;
            _borderVisual.Opacity = 1.0f;
            _wpfSprite.IsVisible = false;
            ShowHostWindow();
            UncloakWpf();
            EnsureTopmostPair();
            return;
        }

        bool uploaded = CaptureAndUploadWpfSnapshot(wPx, hPx);
        _wpfSprite.IsVisible = uploaded;
        ShowHostWindow();

        // If reversing from mid-close, start from current visual position/opacity instead of snapping back
        Vector3 actualStartOffset = startOffset;
        float actualStartOpacity = 0.0f;
        float actualStartBlur = 0.0f;
        if (wasMidClose && _isHostVisible)
        {
            float currentScreenX = prevHostLeft + prevCardOffset.X;
            float currentScreenY = prevHostTop + prevCardOffset.Y;
            actualStartOffset = new Vector3(currentScreenX - hostX, currentScreenY - hostY, 0f);
            actualStartOpacity = Math.Clamp(prevOpacity, 0f, 1f);
            actualStartBlur = targetBlur * actualStartOpacity;
        }

        var compositor = _engine.Compositor;
        var duration = TimeSpan.FromMilliseconds(durationMs);
        var easeOut = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1.0f), new Vector2(0.30f, 1.0f));

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) =>
        {
            batch.Dispose();
            if (_disposed || _animationGeneration != gen)
                return;

            _isAnimating = false;
            _isClosing = false;
            _card.Offset = endOffset;
            _blurBrush.Properties.InsertScalar("Blur.BlurAmount", targetBlur);
            _blurVisual.Opacity = 1.0f;
            _tintVisual.Opacity = 1.0f;
            _borderVisual.Opacity = 1.0f;
            UncloakWpf();
            _wpfSprite.IsVisible = false;
            EnsureTopmostPair();
        };

        StartVector3Animation(_card, "Offset", actualStartOffset, endOffset, duration, easeOut);

        if (enableAcrylic)
        {
            StartScalarAnimation(_blurBrush.Properties, "Blur.BlurAmount", actualStartBlur, targetBlur, duration, easeOut);
            StartScalarAnimation(_blurVisual, "Opacity", mode == FlyoutAnimationMode.ClassicFade ? actualStartOpacity : Math.Max(actualStartOpacity, 0.25f), 1.0f, duration, easeOut);
        }

        StartScalarAnimation(_tintVisual, "Opacity", actualStartOpacity, 1.0f, duration, easeOut);
        StartScalarAnimation(_borderVisual, "Opacity", actualStartOpacity, 1.0f, duration, easeOut);
        if (uploaded)
            StartScalarAnimation(_wpfSprite, "Opacity", actualStartOpacity, 1.0f, duration, easeOut);

        batch.End();
    }

    public void AnimateClose(
        FlyoutAnimationMode mode,
        Rect workAreaPx,
        uint dpiX,
        uint dpiY,
        int anchorPosition,
        int durationMs,
        Action? onCompleted)
    {
        if (_disposed || _card == null || _blurVisual == null || _blurBrush == null || _tintVisual == null || _wpfSprite == null || _borderVisual == null)
        {
            onCompleted?.Invoke();
            return;
        }

        int gen = ++_animationGeneration;
        _isClosing = true;
        _isAnimating = true;

        if (dpiX > 0) _dpiX = dpiX;
        if (dpiY > 0) _dpiY = dpiY;
        _dpiScale = _dpiX / 96.0f;

        if (mode == FlyoutAnimationMode.None || durationMs <= 0 || !_isHostVisible)
        {
            _isAnimating = false;
            _isClosing = false;
            HideHostOnly();
            onCompleted?.Invoke();
            UncloakWpf();
            return;
        }

        Rect placement = WindowHelper.GetPlacement(_wpfWindow);
        int restX = (int)Math.Round(placement.Left);
        int restY = (int)Math.Round(placement.Top);
        int wPx = Math.Max(1, (int)Math.Round(placement.Width > 0 ? placement.Width : _cardWidthPx));
        int hPx = Math.Max(1, (int)Math.Round(placement.Height > 0 ? placement.Height : _cardHeightPx));

        ComputeHostGeometry(mode, workAreaPx, restX, restY, wPx, hPx, anchorPosition,
            out int hostX, out int hostY, out int hostW, out int hostH,
            out Vector3 endOffscreenOffset, out Vector3 startRestOffset);

        PositionHostAndCard(hostX, hostY, hostW, hostH, wPx, hPx, startRestOffset);

        // Capture latest interactive WPF state before cloaking so sliders/text stay frozen cleanly during fade-out
        bool uploaded = CaptureAndUploadWpfSnapshot(wPx, hPx);
        _wpfSprite.IsVisible = uploaded;
        _wpfSprite.Opacity = 1.0f;
        PreCloakWpf();
        ShowHostWindow();

        float currentBlur = _acrylicEnabled ? BaseBlurAmount * _dpiScale : 0f;
        var compositor = _engine.Compositor;
        var duration = TimeSpan.FromMilliseconds(durationMs);
        var easeIn = mode == FlyoutAnimationMode.EdgeSlide
            ? compositor.CreateCubicBezierEasingFunction(new Vector2(0.55f, 0.0f), new Vector2(0.85f, 0.36f))
            : compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0.0f), new Vector2(1.0f, 1.0f));

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) =>
        {
            batch.Dispose();
            if (_disposed || _animationGeneration != gen)
                return;

            _isAnimating = false;
            _isClosing = false;
            // Hide host and let caller hide the WPF window BEFORE uncloaking so WPF never flashes a frame at 0%
            HideHostOnly();
            onCompleted?.Invoke();
            UncloakWpf();
        };

        StartVector3Animation(_card, "Offset", startRestOffset, endOffscreenOffset, duration, easeIn);

        if (_acrylicEnabled)
        {
            StartScalarAnimation(_blurBrush.Properties, "Blur.BlurAmount", currentBlur, 0.0f, duration, easeIn);
            StartScalarAnimation(_blurVisual, "Opacity", 1.0f, 0.0f, duration, easeIn);
        }

        StartScalarAnimation(_tintVisual, "Opacity", 1.0f, 0.0f, duration, easeIn);
        StartScalarAnimation(_borderVisual, "Opacity", 1.0f, 0.0f, duration, easeIn);
        if (uploaded)
            StartScalarAnimation(_wpfSprite, "Opacity", 1.0f, 0.0f, duration, easeIn);

        batch.End();
    }

    /// <summary>
    /// Synchronizes the resting DComp backdrop geometry when a visible flyout repositions or resizes
    /// (e.g. stack alignment, seekbar/session bar toggle, or VolumeMixer expand/collapse).
    /// </summary>
    public void SyncToRestingWindow(double leftPx, double topPx, double widthPx, double heightPx, uint dpiX = 0, uint dpiY = 0)
    {
        if (_disposed || !_isHostVisible || _isAnimating)
            return;

        if (dpiX > 0) _dpiX = dpiX;
        if (dpiY > 0) _dpiY = dpiY;
        _dpiScale = _dpiX / 96.0f;

        int x = (int)Math.Round(leftPx);
        int y = (int)Math.Round(topPx);
        int w = Math.Max(1, (int)Math.Round(widthPx));
        int h = Math.Max(1, (int)Math.Round(heightPx));

        _targetRestRectPx = new Rect(x, y, w, h);
        PositionHostAndCard(x, y, w, h, w, h, Vector3.Zero);
        ApplyWpfRoundedClip(w, h);
        EnsureTopmostPair();
    }

    /// <summary>
    /// Smoothly animates a resting flyout's height and vertical position (used by VolumeMixerWindow expand/collapse)
    /// inside a single GPU DComp batch so the acrylic backdrop and WPF content never desync.
    /// </summary>
    public void AnimateVerticalResize(
        double fromTopPx,
        double toTopPx,
        double fromHeightPx,
        double toHeightPx,
        double leftPx,
        double widthPx,
        int durationMs,
        Action? onCompleted = null)
    {
        if (_disposed || _card == null || _clipGeometry == null || _borderGeometry == null || _blurVisual == null || _tintVisual == null || _wpfSprite == null || _borderVisual == null)
        {
            onCompleted?.Invoke();
            return;
        }

        int gen = ++_animationGeneration;
        int x = (int)Math.Round(leftPx);
        int w = Math.Max(1, (int)Math.Round(widthPx));
        int yFrom = (int)Math.Round(fromTopPx);
        int yTo = (int)Math.Round(toTopPx);
        int hFrom = Math.Max(1, (int)Math.Round(fromHeightPx));
        int hTo = Math.Max(1, (int)Math.Round(toHeightPx));

        _targetRestRectPx = new Rect(x, yTo, w, hTo);

        if (durationMs <= 16 || !_isHostVisible)
        {
            PositionWpfWindow(x, yTo, w, hTo, show: true);
            PositionHostAndCard(x, yTo, w, hTo, w, hTo, Vector3.Zero);
            ApplyWpfRoundedClip(w, hTo);
            onCompleted?.Invoke();
            return;
        }

        // Union host box covers both start and end heights cleanly
        int hostTop = Math.Min(yFrom, yTo);
        int hostBottom = Math.Max(yFrom + hFrom, yTo + hTo);
        int hostH = Math.Max(1, hostBottom - hostTop);

        Vector3 startOffset = new(0, yFrom - hostTop, 0);
        Vector3 endOffset = new(0, yTo - hostTop, 0);
        Vector2 startSize = new(w, hFrom);
        Vector2 endSize = new(w, hTo);

        // Resize cloaked WPF to target size first, capture crisp target content into DComp snapshot
        PreCloakWpf();
        _wpfWindow.BeginAnimation(Window.TopProperty, null);
        _wpfWindow.BeginAnimation(Window.HeightProperty, null);
        _wpfWindow.Top = yTo / _dpiScale;
        _wpfWindow.Height = hTo / _dpiScale;
        PositionWpfWindow(x, yTo, w, hTo, show: true);
        _wpfWindow.UpdateLayout();
        ApplyWpfRoundedClip(w, hTo);

        PositionHostWindow(x, hostTop, w, hostH);
        bool uploaded = CaptureAndUploadWpfSnapshot(w, hTo);
        if (uploaded)
        {
            _wpfSurfaceBrush!.Stretch = CompositionStretch.None;
            _wpfSurfaceBrush.VerticalAlignmentRatio = 0.0f;
            _wpfSurfaceBrush.HorizontalAlignmentRatio = 0.0f;
            _wpfSprite.Size = new Vector2(w, hTo);
            _wpfSprite.Opacity = 1.0f;
            _wpfSprite.IsVisible = true;
        }

        _isAnimating = true;
        _isClosing = false;

        var compositor = _engine.Compositor;
        var duration = TimeSpan.FromMilliseconds(durationMs);
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1.0f), new Vector2(0.30f, 1.0f));

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) =>
        {
            batch.Dispose();
            if (_disposed || _animationGeneration != gen)
                return;

            _isAnimating = false;
            if (_wpfSurfaceBrush != null)
                _wpfSurfaceBrush.Stretch = CompositionStretch.Fill;

            PositionHostAndCard(x, yTo, w, hTo, w, hTo, Vector3.Zero);
            UncloakWpf();
            _wpfSprite.IsVisible = false;
            EnsureTopmostPair();
            onCompleted?.Invoke();
        };

        StartVector3Animation(_card, "Offset", startOffset, endOffset, duration, ease);
        StartVector2Animation(_card, "Size", startSize, endSize, duration, ease);
        StartVector2Animation(_clipGeometry, "Size", startSize, endSize, duration, ease);
        StartVector2Animation(_blurVisual, "Size", startSize, endSize, duration, ease);
        StartVector2Animation(_tintVisual, "Size", startSize, endSize, duration, ease);
        StartVector2Animation(_borderVisual, "Size", startSize, endSize, duration, ease);
        StartVector2Animation(_borderGeometry, "Size", new Vector2(Math.Max(1, w - 1), Math.Max(1, hFrom - 1)), new Vector2(Math.Max(1, w - 1), Math.Max(1, hTo - 1)), duration, ease);

        batch.End();
    }

    public void Cancel(bool hideHost = false)
    {
        _animationGeneration++;
        _isAnimating = false;
        _isClosing = false;
        StopAllAnimations();
        if (_wpfSprite != null)
            _wpfSprite.IsVisible = false;

        if (hideHost)
            HideHostAndCloakWpf();
        else
            UncloakWpf();
    }

    private void HideHostOnly()
    {
        if (_hostHwnd != IntPtr.Zero && _isHostVisible)
        {
            ShowWindow(_hostHwnd, 0 /*SW_HIDE*/);
            _isHostVisible = false;
        }
        if (_wpfSprite != null)
            _wpfSprite.IsVisible = false;
    }

    private void HideHostAndCloakWpf()
    {
        HideHostOnly();
        UncloakWpf();
    }

    private void ShowHostWindow()
    {
        if (_hostHwnd == IntPtr.Zero)
            return;

        SetWindowPos(
            _hostHwnd,
            HWND_TOPMOST,
            _hostLeftPx,
            _hostTopPx,
            _hostWidthPx,
            _hostHeightPx,
            SWP_NOACTIVATE | SWP_SHOWWINDOW);
        _isHostVisible = true;
    }

    private void EnsureTopmostPair()
    {
        if (!_wpfWindow.Topmost)
            _wpfWindow.Topmost = true;

        if (_hostHwnd != IntPtr.Zero && _isHostVisible)
        {
            SetWindowPos(
                _hostHwnd,
                HWND_TOPMOST,
                0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SwpNoOwnerZOrder);
        }

        IntPtr wpfHwnd = new WindowInteropHelper(_wpfWindow).Handle;
        if (wpfHwnd != IntPtr.Zero)
        {
            SetWindowPos(
                wpfHwnd,
                HWND_TOPMOST,
                0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    private void PositionHostWindow(int x, int y, int w, int h)
    {
        _hostLeftPx = x;
        _hostTopPx = y;
        _hostWidthPx = Math.Max(1, w);
        _hostHeightPx = Math.Max(1, h);

        if (_hostHwnd != IntPtr.Zero)
        {
            SetWindowPos(
                _hostHwnd,
                HWND_TOPMOST,
                _hostLeftPx,
                _hostTopPx,
                _hostWidthPx,
                _hostHeightPx,
                SWP_NOACTIVATE | SwpNoOwnerZOrder | (_isHostVisible ? SWP_SHOWWINDOW : 0u));
        }

        if (_root != null)
            _root.Size = new Vector2(_hostWidthPx, _hostHeightPx);
    }

    private void PositionHostAndCard(int hostX, int hostY, int hostW, int hostH, int cardW, int cardH, Vector3 cardOffset)
    {
        PositionHostWindow(hostX, hostY, hostW, hostH);

        _cardWidthPx = Math.Max(1, cardW);
        _cardHeightPx = Math.Max(1, cardH);
        _restCardOffset = cardOffset;

        var size = new Vector2(_cardWidthPx, _cardHeightPx);
        float radius = BaseCornerRadiusDip * _dpiScale;

        if (_card != null)
        {
            _card.Size = size;
            _card.Offset = cardOffset;
        }

        if (_clipGeometry != null)
        {
            _clipGeometry.Size = size;
            _clipGeometry.CornerRadius = new Vector2(radius, radius);
        }

        if (_blurVisual != null)
            _blurVisual.Size = size;

        if (_tintVisual != null)
            _tintVisual.Size = size;

        if (_wpfSprite != null)
            _wpfSprite.Size = size;

        if (_borderVisual != null && _borderGeometry != null && _borderShape != null)
        {
            _borderVisual.Size = size;
            _borderGeometry.Offset = new Vector2(0.5f, 0.5f);
            _borderGeometry.Size = new Vector2(Math.Max(1f, _cardWidthPx - 1f), Math.Max(1f, _cardHeightPx - 1f));
            _borderGeometry.CornerRadius = new Vector2(radius, radius);
            _borderShape.StrokeThickness = Math.Max(1.0f, _dpiScale);
        }
    }

    private void PositionWpfWindow(int x, int y, int w, int h, bool show)
    {
        if (!_wpfWindow.Topmost)
            _wpfWindow.Topmost = true;

        IntPtr hwnd = new WindowInteropHelper(_wpfWindow).EnsureHandle();
        if (hwnd == IntPtr.Zero)
            return;

        uint flags = SWP_NOACTIVATE | (show ? SWP_SHOWWINDOW : 0u);
        SetWindowPos(hwnd, HWND_TOPMOST, x, y, w, h, flags);
    }

    private void ApplyWpfRoundedClip(int wPx, int hPx)
    {
        if (_wpfWindow.Content is not FrameworkElement rootEl)
            return;

        double dipW = wPx / _dpiScale;
        double dipH = hPx / _dpiScale;
        rootEl.Clip = new RectangleGeometry(new Rect(0, 0, dipW, dipH), BaseCornerRadiusDip, BaseCornerRadiusDip);
    }

    private bool CaptureAndUploadWpfSnapshot(int wPx, int hPx)
    {
        if (_wpfSurface == null || _wpfWindow.Content is not System.Windows.Media.Visual visual || wPx <= 0 || hPx <= 0)
            return false;

        try
        {
            if (_surfaceWidthPx != wPx || _surfaceHeightPx != hPx)
            {
                CompositionEngine.ResizeDrawingSurface(_wpfSurface, wPx, hPx);
                _surfaceWidthPx = wPx;
                _surfaceHeightPx = hPx;
            }

            var rtb = new RenderTargetBitmap(wPx, hPx, _dpiX, _dpiY, PixelFormats.Pbgra32);
            rtb.Render(visual);

            int stride = wPx * 4;
            byte[] pixels = new byte[stride * hPx];
            rtb.CopyPixels(pixels, stride, 0);

            return _engine.UploadPixelsToSurface(_wpfSurface, pixels, wPx, hPx);
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to capture/upload WPF snapshot for DComp transition");
            return false;
        }
    }

    private void ComputeHostGeometry(
        FlyoutAnimationMode mode,
        Rect workAreaPx,
        int restX,
        int restY,
        int wPx,
        int hPx,
        int anchorPosition,
        out int hostX,
        out int hostY,
        out int hostW,
        out int hostH,
        out Vector3 offscreenOrStartOffset,
        out Vector3 restOffset)
    {
        int waLeft = (int)Math.Round(workAreaPx.Left);
        int waTop = (int)Math.Round(workAreaPx.Top);
        int waRight = (int)Math.Round(workAreaPx.Right);
        int waBottom = (int)Math.Round(workAreaPx.Bottom);

        if (mode == FlyoutAnimationMode.ClassicFade)
        {
            int slidePx = (int)Math.Round(12.0 * _dpiScale);
            bool isTopHalf = restY + hPx / 2.0 < workAreaPx.Top + workAreaPx.Height / 2.0;

            hostX = Math.Clamp(restX, waLeft, Math.Max(waLeft, waRight - wPx));
            hostW = wPx;

            int minY = Math.Max(waTop, Math.Min(restY, restY + (isTopHalf ? -slidePx : slidePx)));
            int maxBottom = Math.Min(waBottom, Math.Max(restY + hPx, restY + hPx + (isTopHalf ? -slidePx : slidePx)));
            hostY = minY;
            hostH = Math.Max(hPx, maxBottom - minY);

            int restLocalY = restY - hostY;
            int startLocalY = restLocalY + (isTopHalf ? -slidePx : slidePx);
            restOffset = new Vector3(0, restLocalY, 0);
            offscreenOrStartOffset = new Vector3(0, startLocalY, 0);
            return;
        }

        if (mode == FlyoutAnimationMode.EdgeSlide)
        {
            int marginPx = (int)Math.Round(8.0 * _dpiScale);
            switch (anchorPosition)
            {
                case 0 or 3: // Left edge
                    hostX = waLeft;
                    hostY = restY;
                    hostW = Math.Max(wPx, (restX + wPx) - waLeft);
                    hostH = hPx;
                    restOffset = new Vector3(restX - hostX, 0, 0);
                    offscreenOrStartOffset = new Vector3(-wPx - marginPx, 0, 0);
                    return;

                case 2 or 5: // Right edge
                    hostX = restX;
                    hostY = restY;
                    hostW = Math.Max(wPx, waRight - restX);
                    hostH = hPx;
                    restOffset = Vector3.Zero;
                    offscreenOrStartOffset = new Vector3(hostW + marginPx, 0, 0);
                    return;

                case 4: // Top center edge
                    hostX = restX;
                    hostY = waTop;
                    hostW = wPx;
                    hostH = Math.Max(hPx, (restY + hPx) - waTop);
                    restOffset = new Vector3(0, restY - hostY, 0);
                    offscreenOrStartOffset = new Vector3(0, -hPx - marginPx, 0);
                    return;

                default: // Bottom center edge
                    hostX = restX;
                    hostY = restY;
                    hostW = wPx;
                    hostH = Math.Max(hPx, waBottom - restY);
                    restOffset = Vector3.Zero;
                    offscreenOrStartOffset = new Vector3(0, hostH + marginPx, 0);
                    return;
            }
        }

        // None
        hostX = restX;
        hostY = restY;
        hostW = wPx;
        hostH = hPx;
        restOffset = Vector3.Zero;
        offscreenOrStartOffset = Vector3.Zero;
    }

    private void StartScalarAnimation(CompositionObject target, string property, float from, float to, TimeSpan duration, CompositionEasingFunction ease)
    {
        var anim = _engine.Compositor.CreateScalarKeyFrameAnimation();
        anim.InsertKeyFrame(0.0f, from);
        anim.InsertKeyFrame(1.0f, to, ease);
        anim.Duration = duration;
        target.StartAnimation(property, anim);
    }

    private void StartVector2Animation(CompositionObject target, string property, Vector2 from, Vector2 to, TimeSpan duration, CompositionEasingFunction ease)
    {
        var anim = _engine.Compositor.CreateVector2KeyFrameAnimation();
        anim.InsertKeyFrame(0.0f, from);
        anim.InsertKeyFrame(1.0f, to, ease);
        anim.Duration = duration;
        target.StartAnimation(property, anim);
    }

    private void StartVector3Animation(CompositionObject target, string property, Vector3 from, Vector3 to, TimeSpan duration, CompositionEasingFunction ease)
    {
        var anim = _engine.Compositor.CreateVector3KeyFrameAnimation();
        anim.InsertKeyFrame(0.0f, from);
        anim.InsertKeyFrame(1.0f, to, ease);
        anim.Duration = duration;
        target.StartAnimation(property, anim);
    }

    private void StopAllAnimations()
    {
        _card?.StopAnimation("Offset");
        _card?.StopAnimation("Size");
        _clipGeometry?.StopAnimation("Size");
        _blurBrush?.Properties.StopAnimation("Blur.BlurAmount");
        _blurVisual?.StopAnimation("Opacity");
        _blurVisual?.StopAnimation("Size");
        _tintVisual?.StopAnimation("Opacity");
        _tintVisual?.StopAnimation("Size");
        _borderVisual?.StopAnimation("Opacity");
        _borderVisual?.StopAnimation("Size");
        _borderGeometry?.StopAnimation("Size");
        _wpfSprite?.StopAnimation("Opacity");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _engine.DeviceRestored -= OnEngineDeviceRestored;
        _wpfWindow.Closed -= OnWpfWindowClosed;

        // CRITICAL: Detach WPF Owner BEFORE destroying hostHwnd so Windows never destroys the owned WPF window!
        DetachOwner();
        UncloakWpf();

        try { _target?.Dispose(); } catch { }
        try { _wpfSurface?.Dispose(); } catch { }
        try { _wpfSurfaceBrush?.Dispose(); } catch { }
        try { _blurBrush?.Dispose(); } catch { }
        try { _tintBrush?.Dispose(); } catch { }
        try { _borderStrokeBrush?.Dispose(); } catch { }

        if (_hostHwnd != IntPtr.Zero)
        {
            DestroyWindow(_hostHwnd);
            _hostHwnd = IntPtr.Zero;
        }
    }
}
