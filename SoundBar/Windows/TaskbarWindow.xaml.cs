// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Classes.Utils;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using static FluentFlyout.Classes.NativeMethods;

namespace FluentFlyout.Windows;

/// <summary>
/// Interaction logic for TaskbarWindow.xaml
/// </summary>
public partial class TaskbarWindow : Window
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private const double SmallTaskbarDetectionThreshold = 40;
    private const long XamlRefreshIntervalMs = 2000;
    private const long XamlMissingBackoffMs = 15000;

    private sealed class XamlElementCache
    {
        public AutomationElement? Element;
        public Rect LastRect = Rect.Empty;
        public bool HasRect;
        public bool IsMissing;
        public long LastUpdatedTick;
        public long NextProbeTick;
        public int QueryInFlight;
    }

    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _locationDebounceTimer;
    private readonly int _nativeWidgetsPadding = 216;
    private readonly double _scale = 0.9;

    private IntPtr _trayHandle;
    private readonly XamlElementCache _widgetCache = new();
    private readonly XamlElementCache _trayCache = new();
    private readonly XamlElementCache _taskbarFrameCache = new();
    private bool? _hasXamlBridge;
    // reference to main window for flyout functions
    private MainWindow? _mainWindow;
    private int _lastSelectedMonitor = -1;
    private IntPtr _lastTaskbarHandle;
    private IntPtr _winEventHook;
    private WinEventDelegate? _winEventProc;
    private bool _positionUpdateInProgress;
    private bool _isClosing;
    private POINT _lastAppliedContainerPos;
    private int _lastAppliedContainerWidth;
    private int _lastAppliedContainerHeight;
    private Rect _lastAppliedWidgetRect = Rect.Empty;
    private bool _hasAppliedPlacement;
    private static readonly TimeSpan NormalUpdateInterval = TimeSpan.FromSeconds(15); // rare safety fallback; WinEventHook handles live moves
    private static readonly TimeSpan RetryUpdateInterval = TimeSpan.FromMilliseconds(400);

    private GlobalSystemMediaTransportControlsSessionPlaybackStatus? _lastPlaybackStatus;
    private DispatcherTimer? _autoHideTimer;

    public TaskbarWindow()
    {
        // Initialize WPF text services before the widget is parented to Explorer's taskbar.
        // Otherwise opening its first context menu can enter TSF while the taskbar is handling input.
        try
        {
            _ = InputMethod.Current.HandwritingState;
        }
        catch (COMException ex)
        {
            Logger.Warn(ex, "Failed to initialize text services before creating the taskbar widget");
        }

        WindowHelper.SetNoActivate(this);
        InitializeComponent();
        WindowHelper.SetTopmost(this);

        // Set DataContext for bindings
        DataContext = SettingsManager.Current;

        _locationDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(120)
        };
        _locationDebounceTimer.Tick += (_, _) =>
        {
            _locationDebounceTimer.Stop();
            UpdatePosition();
        };

        _timer = new DispatcherTimer();
        _timer.Interval = NormalUpdateInterval;
        _timer.Tick += (s, e) => UpdatePosition();
        _timer.Start();

        Show();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource source = (HwndSource)PresentationSource.FromDependencyObject(this);
        source.AddHook(WindowProc);

        // Don't wait for Loaded (it may be delayed after display changes): parent the widget to the taskbar right away.
        EnsureTaskbarChildStyle(source.Handle);
    }

    private static bool ParentToTaskbar(IntPtr windowHandle, IntPtr taskbarHandle)
    {
        IntPtr previous = SetParent(windowHandle, taskbarHandle);
        return previous != IntPtr.Zero || GetParent(windowHandle) == taskbarHandle;
    }

    private static void EnsureTaskbarChildStyle(IntPtr handle)
    {
        int style = GetWindowLong(handle, GWL_STYLE);
        if ((style & WS_CHILD) == 0)
            SetWindowLong(handle, GWL_STYLE, (style & ~WS_POPUP) | WS_CHILD);
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is WM_DPICHANGED or WM_DPICHANGED_AFTERPARENT)
        {
            // WPF processes WM_DPICHANGED itself. Refresh placement after that layout
            // pass; PMv2 child windows receive the AFTERPARENT variant instead.
            Dispatcher.BeginInvoke(() =>
            {
                InvalidateMeasure();
                InvalidateArrange();
                InvalidateVisual();
                UpdateLayout();
                UpdatePosition();
            }, DispatcherPriority.Loaded);
        }

        // Some interface mods may collect information from all windows associated with the taskbar,
        // causing the widget and the entire taskbar to freeze.
        // For example, Nilesoft Shell and "Click on empty taskbar space" from Windhawk.
        // Therefore, we are preventing the propagation of this message.
        // Also prevents the widget from blocking taskbar's message processing, which is another source of freezes.
        switch (msg)
        {
            case 0x003D: // WM_GETOBJECT (Sent by Microsoft UI Automation to obtain information about an accessible object contained in a server application)
            case 0x0018: // WM_SHOWWINDOW
            case 0x0046: // WM_WINDOWPOSCHANGING - Triggers during alt-tabs, window changes
            case 0x0083: // WM_NCCALCSIZE - Can trigger layout storms
            case 0x0281: // WM_IME_SETCONTEXT - IME conflicts
            case 0x0282: // WM_IME_NOTIFY
                handled = true;
                return IntPtr.Zero;

                // Handle other known harmless messages that are sent when FluentFlyout starts, Windows locks, etc.
                // Needs testing
                //case 0x0047:
                //case 0x02B1:
                //case 0x001E:
                //case 0x0164:
                //case 0xC25F:
                //    handled = true;
                //    return IntPtr.Zero;
        }

        return IntPtr.Zero;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        SetupWindow();
        _mainWindow = (MainWindow)Application.Current.MainWindow;
        Widget.SetMainWindow(_mainWindow);
    }

    private IntPtr GetSelectedTaskbarHandle(out bool isMainTaskbarSelected)
    {
        var monitors = MonitorUtil.GetMonitors();
        var selectedMonitor = monitors[Math.Clamp(SettingsManager.Current.TaskbarWidgetSelectedMonitor, 0, monitors.Count - 1)];
        isMainTaskbarSelected = true;

        // Get the main taskbar and check if it is on the selected monitor.
        var mainHwnd = FindWindow("Shell_TrayWnd", null);
        if (MonitorUtil.GetMonitor(mainHwnd).deviceId == selectedMonitor.deviceId)
            return mainHwnd;

        if (monitors.Count == 1)
            return mainHwnd;

        isMainTaskbarSelected = false;
        if (monitors.Count == 2)
        {
            var hwnd = FindWindow("Shell_SecondaryTrayWnd", null);
            if (MonitorUtil.GetMonitor(hwnd).deviceId == selectedMonitor.deviceId)
            {
                return hwnd;
            }
            else
            {
                isMainTaskbarSelected = true;
                return mainHwnd;
            }
        }

        // If there are more than two monitors, we will need to enumerate all existing windows
        // to find all Shell_SecondaryTrayWnd among them.

        IntPtr secondHwnd = IntPtr.Zero;
        StringBuilder className = new(256); // 256 is the maximum class name length
        IntPtr checkWindowClass(IntPtr wnd)
        {
            var len = GetClassName(wnd, className, className.Capacity);
            if (className.Equals("Shell_SecondaryTrayWnd"))
            {
                if (MonitorUtil.GetMonitor(wnd).deviceId == selectedMonitor.deviceId)
                {
                    return wnd;
                }
            }
            return IntPtr.Zero;
        }

        // Get the threadId of the main taskbar and check all windows created in the same thread.
        // This is very fast, but in some cases Shell_TrayWnd and other Shell_SecondaryTrayWnd's may be created in different threads.
        // Actually, I couldn't achieve that kind of behavior.
        if (mainHwnd != IntPtr.Zero)
        {
            uint threadId = GetWindowThreadProcessId(mainHwnd, IntPtr.Zero);
            EnumThreadWindows(threadId, (wnd, param) =>
            {
                secondHwnd = checkWindowClass(wnd);
                if (secondHwnd != IntPtr.Zero)
                    return false; // stop

                return true;
            }, IntPtr.Zero);

            if (secondHwnd != IntPtr.Zero)
                return secondHwnd;
        }

        // If for some reason the taskbars were created in different threads or simply could not be found,
        // we try to find them among all existing windows.
        EnumWindows((wnd, param) =>
        {
            secondHwnd = checkWindowClass(wnd);
            if (secondHwnd != IntPtr.Zero)
                return false; // stop

            return true;
        }, IntPtr.Zero);

        if (secondHwnd != IntPtr.Zero)
            return secondHwnd;

        // Logger.Debug($"No taskbar found on the selected monitor. Using the main taskbar.");
        isMainTaskbarSelected = true;
        return mainHwnd;
    }

    private void SetupWindow()
    {
        try
        {
            var interop = new WindowInteropHelper(this);
            IntPtr taskbarWindowHandle = interop.Handle;

            //Background = _hitTestTransparent; // ensures that non-content areas also trigger MouseEnter event

            IntPtr taskbarHandle = GetSelectedTaskbarHandle(out bool isMainTaskbarSelected);
            ResetTaskbarCachesIfHandleChanged(taskbarHandle);

            // This prevents the window from trying to float above the taskbar as a separate entity
            int style = GetWindowLong(taskbarWindowHandle, GWL_STYLE);
            style = (style & ~WS_POPUP) | WS_CHILD;
            SetWindowLong(taskbarWindowHandle, GWL_STYLE, style);

            if (!ParentToTaskbar(taskbarWindowHandle, taskbarHandle)) // if this window is created faster than the Taskbar is loaded, then taskbarHandle will be NULL.
            {
                ShowWindow(taskbarWindowHandle, 0 /*SW_HIDE*/);
                return;
            }

            CalculateAndSetPosition(taskbarHandle, taskbarWindowHandle, isMainTaskbarSelected);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Taskbar Widget error during setup");
        }
    }

    /// <summary>
    /// Hides the widget and detaches it from the Explorer taskbar so closing it never
    /// runs against a taskbar window that is being destroyed or rebuilt.
    /// </summary>
    internal void DetachFromTaskbar()
    {
        _isClosing = true;
        _timer.Stop();
        _locationDebounceTimer.Stop();
        UnhookTaskbarLocationEvents();

        try
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero || !IsWindow(handle))
                return;

            ShowWindow(handle, 0 /*SW_HIDE*/);
            Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Failed to hide Taskbar Widget before display change");
        }
    }

    private void UpdateWindowRegion(IntPtr windowHandle, params Rect[] rects)
    {
        if (!IsWindow(windowHandle))
            return;

        IntPtr rgn = CreateRectRgn(0, 0, 0, 0);
        foreach (var r in rects)
        {
            // make sure rect is not empty - happens when setting elements to collapsed
            if (r == Rect.Empty)
                continue;

            IntPtr newRgn = CreateRectRgn((int)r.Left, (int)r.Top, (int)r.Right, (int)r.Bottom);
            if (newRgn == IntPtr.Zero)
            {
                Logger.Error($"Taskbar Widget error during CreateRectRgn({(int)r.Left}, {(int)r.Top}, {(int)r.Right}, {(int)r.Bottom}).");
                goto on_error;
            }

            if (CombineRgn(rgn, rgn, newRgn, 2 /*RGN_OR*/) == 0)
            {
                Logger.Error($"Taskbar Widget error during CombineRgn. Combined regions: {string.Join(", ", rects.Select(i => $"RECT({(int)i.Left}, {(int)i.Top}, {(int)i.Right}, {(int)i.Bottom})"))}");
                DeleteObject(newRgn);
                goto on_error;
            }

            DeleteObject(newRgn);
        }

        if (SetWindowRgn(windowHandle, rgn, true) == 0)
        {
            Logger.Error($"Taskbar Widget error during SetWindowRgn.");
            goto on_error;
        }

        // Simple debugging to display the window region:
#if false
        var whiteRect = WidgetCanvas.Children.Cast<FrameworkElement>().FirstOrDefault(e => e.Name == "test_border");
        if (whiteRect == null)
        {
            whiteRect = new System.Windows.Shapes.Rectangle() { Name = "test_border", Width = 20000, Height = 20000, Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Black) };
            WidgetCanvas.Children.Add(whiteRect);
            Canvas.SetLeft(whiteRect, -10000);
            Canvas.SetTop(whiteRect, -10000);
        }
#endif

        return;

on_error:

// All regions that were not sent without errors to SetWindowRgn must be destroyed manually
        DeleteObject(rgn);
        if (SetWindowRgn(windowHandle, IntPtr.Zero, true) == 0)
            Logger.Error("Taskbar Widget error during window region reset.");
    }

    private void UpdatePosition()
    {
        if (_isClosing || MainWindow.ExplorerRestarting || MainWindow.DisplayChanging)
            return;

        // Check premium status before allowing widget to be displayed
        if (!SettingsManager.Current.TaskbarWidgetEnabled)
            return;

        try
        {
            var interop = new WindowInteropHelper(this);
            IntPtr taskbarHandle = GetSelectedTaskbarHandle(out bool isMainTaskbarSelected);

            // The taskbar is being rebuilt after a display change; touching it now can freeze Explorer.
            if (taskbarHandle == IntPtr.Zero || !IsWindow(taskbarHandle))
                return;

            ResetTaskbarCachesIfHandleChanged(taskbarHandle);

            if (interop.Handle == IntPtr.Zero)
            {
                if (MainWindow.ExplorerRestarting)
                {
                    Logger.Info("Skipping TaskbarWindow recovery during Explorer restart");
                    return;
                }

                _timer.Stop();

                Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        _mainWindow?.RecreateTaskbarWindow();
                    }
                    catch (Exception ex)
                    {
                        Logger.Error(ex, "Failed to signal MainWindow to recover Taskbar Widget window");
                    }
                }, DispatcherPriority.Background);

                return;
            }

            // If the Taskbar was not found during initialization or another taskbar was selected,
            // then we need to set the Taskbar as the Parent here.
            if (GetParent(interop.Handle) != taskbarHandle)
            {
                EnsureTaskbarChildStyle(interop.Handle);
                if (ParentToTaskbar(interop.Handle, taskbarHandle))
                {
                    _timer.Interval = NormalUpdateInterval;
                }
                else
                {
                    // Explorer rejects the re-parenting (error 87) for several seconds after a display change.
                    // Recreating the window doesn't help and only restarts the wait, so retry quickly with this one.
                    _timer.Interval = RetryUpdateInterval;
                    // don't leave an unparented widget visible at the screen's top-left
                    ShowWindow(interop.Handle, 0);
                    return;
                }
            }

            if (taskbarHandle != IntPtr.Zero && interop.Handle != IntPtr.Zero)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_isClosing || !IsWindow(taskbarHandle) || !IsWindow(interop.Handle))
                        return;

                    CalculateAndSetPosition(taskbarHandle, interop.Handle, isMainTaskbarSelected);
                }, DispatcherPriority.Background);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Taskbar Widget error during position update");
        }
    }

    private void ResetTaskbarCachesIfHandleChanged(IntPtr taskbarHandle)
    {
        if (_lastTaskbarHandle == taskbarHandle)
            return;

        _lastTaskbarHandle = taskbarHandle;
        _trayHandle = IntPtr.Zero;
        _hasXamlBridge = null;
        _hasAppliedPlacement = false;
        ResetXamlCache(_widgetCache);
        ResetXamlCache(_trayCache);
        ResetXamlCache(_taskbarFrameCache);
        HookTaskbarLocationEvents(taskbarHandle);
    }

    private static void ResetXamlCache(XamlElementCache cache)
    {
        cache.Element = null;
        cache.LastRect = Rect.Empty;
        cache.HasRect = false;
        cache.IsMissing = false;
        cache.LastUpdatedTick = 0;
        cache.NextProbeTick = 0;
    }

    private void HookTaskbarLocationEvents(IntPtr taskbarHandle)
    {
        UnhookTaskbarLocationEvents();

        if (_isClosing || taskbarHandle == IntPtr.Zero || !IsWindow(taskbarHandle))
            return;

        uint threadId = GetWindowThreadProcessId(taskbarHandle, out uint processId);
        if (threadId == 0 || processId == 0)
            return;

        _winEventProc ??= OnTaskbarWinEvent;
        _winEventHook = SetWinEventHook(
            EVENT_OBJECT_LOCATIONCHANGE,
            EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _winEventProc,
            processId,
            threadId,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    private void UnhookTaskbarLocationEvents()
    {
        if (_winEventHook != IntPtr.Zero)
        {
            UnhookWinEvent(_winEventHook);
            _winEventHook = IntPtr.Zero;
        }
    }

    private void OnTaskbarWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_isClosing || idObject != OBJID_WINDOW || idChild != CHILDID_SELF || hwnd == IntPtr.Zero)
            return;

        if (hwnd != _lastTaskbarHandle && (_trayHandle == IntPtr.Zero || hwnd != _trayHandle))
            return;

        if (!_locationDebounceTimer.IsEnabled)
            _locationDebounceTimer.Start();
    }

    private bool HasXamlTaskbarBridge(IntPtr taskbarHandle)
    {
        if (_hasXamlBridge.HasValue)
            return _hasXamlBridge.Value;

        if (taskbarHandle == IntPtr.Zero || !IsWindow(taskbarHandle))
            return false;

        bool hasBridge = FindWindowEx(
            taskbarHandle,
            IntPtr.Zero,
            "Windows.UI.Composition.DesktopWindowContentBridge",
            null) != IntPtr.Zero;
        _hasXamlBridge = hasBridge;
        return hasBridge;
    }

    private static bool TryGetDwmExtendedBounds(IntPtr hwnd, out RECT rect)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>()) == 0
            && rect.Right > rect.Left
            && rect.Bottom > rect.Top)
        {
            return true;
        }

        return GetWindowRect(hwnd, out rect);
    }

    private void CalculateAndSetPosition(IntPtr taskbarHandle, IntPtr taskbarWindowHandle, bool isMainTaskbarSelected)
    {
        // Prevent overlapping updates - if a previous update is still running, skip this tick.
        if (_positionUpdateInProgress)
            return;
        _positionUpdateInProgress = true;

        try
        {
            // get DPI scaling
            double dpiScale = GetDpiForWindow(taskbarHandle) / 96.0;

            // Guard against invalid DPI (e.g. during explorer restart when handle is stale)
            if (dpiScale <= 0 || !IsWindow(taskbarHandle) || !IsWindow(taskbarWindowHandle))
                return;

            // Get Taskbar dimensions without ever blocking the UI thread on UIA.
            // StartAllBack / classic Win32 taskbars do not host DesktopWindowContentBridge,
            // so query DWM extended bounds directly (~0.05 ms) instead of touching UI Automation.
            RECT taskbarRect;

            if (!SettingsManager.Current.LegacyTaskbarWidthEnabled && HasXamlTaskbarBridge(taskbarHandle))
            {
                (bool success, Rect result) = GetTaskbarFrameRect(taskbarHandle);
                if (success)
                {
                    taskbarRect = new RECT
                    {
                        Left = (int)result.Left,
                        Top = (int)result.Top,
                        Right = (int)result.Right,
                        Bottom = (int)result.Bottom
                    };
                }
                else
                {
                    TryGetDwmExtendedBounds(taskbarHandle, out taskbarRect);
                }
            }
            else if (!SettingsManager.Current.LegacyTaskbarWidthEnabled)
            {
                TryGetDwmExtendedBounds(taskbarHandle, out taskbarRect);
            }
            else
            {
                // legacy method - GetWindowRect on the entire taskbar, which includes invisible margins on some Windows configurations
                GetWindowRect(taskbarHandle, out taskbarRect);
            }

            int taskbarHeight = taskbarRect.Bottom - taskbarRect.Top;
            int taskbarWidth = taskbarRect.Right - taskbarRect.Left;

            // Vertical taskbar support: rotate and reposition widget when taskbar is taller than wide
            bool isVertical = taskbarHeight > taskbarWidth;
            double taskbarCrossSize = (isVertical ? taskbarWidth : taskbarHeight) / dpiScale;
            bool isSmallTaskbar = taskbarCrossSize < SmallTaskbarDetectionThreshold;
            int containerWidth = taskbarWidth;
            int containerHeight = taskbarHeight;

            Widget.SetSmallTaskbarMode(isSmallTaskbar);

            // Following SetWindowPos will set the position relative to the parent window,
            // so those coordinates need to be converted.
            POINT containerPos = new() { X = taskbarRect.Left, Y = taskbarRect.Top };
            ScreenToClient(taskbarHandle, ref containerPos);

            var wRect = PositionWidget(taskbarHandle, taskbarRect, dpiScale, isMainTaskbarSelected, isVertical);

            bool containerChanged = !_hasAppliedPlacement
                || _lastAppliedContainerPos.X != containerPos.X
                || _lastAppliedContainerPos.Y != containerPos.Y
                || _lastAppliedContainerWidth != containerWidth
                || _lastAppliedContainerHeight != containerHeight;
            bool widgetRectChanged = !_hasAppliedPlacement || _lastAppliedWidgetRect != wRect;

            if (containerChanged)
            {
                // Apply using SetWindowPos (Bypassing WPF layout engine).
                // HWND_TOP keeps this child window at the top of the taskbar's child z-order:
                // Explorer's taskbar XAML content bridge (Windows.UI.Composition.DesktopWindowContentBridge)
                // spans the whole taskbar and otherwise ends up above this window, hiding the widget.
                // Do NOT pass SWP_NOZORDER here, it would turn hWndInsertAfter into a no-op.
                SetWindowPos(taskbarWindowHandle, HWND_TOP,
                         containerPos.X, containerPos.Y,
                         containerWidth, containerHeight,
                         SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS | SWP_SHOWWINDOW);
                _lastAppliedContainerPos = containerPos;
                _lastAppliedContainerWidth = containerWidth;
                _lastAppliedContainerHeight = containerHeight;
            }

            if (widgetRectChanged)
            {
                UpdateWindowRegion(taskbarWindowHandle, wRect, Rect.Empty);
                _lastAppliedWidgetRect = wRect;
            }

            _hasAppliedPlacement = true;
            _lastSelectedMonitor = SettingsManager.Current.TaskbarWidgetSelectedMonitor;
        }
        finally
        {
            _positionUpdateInProgress = false;
        }
    }

    private Rect PositionWidget(IntPtr taskbarHandle, RECT taskbarRect, double dpiScale, bool isMainTaskbarSelected, bool isVertical)
    {
        if (!SettingsManager.Current.TaskbarWidgetEnabled)
            return Rect.Empty;

        bool isTaskbarOnLeft = true;
        if (isVertical)
        {
            var monitorArea = MonitorUtil.GetMonitor(taskbarHandle).monitorArea;
            double distanceToLeft = Math.Abs(taskbarRect.Left - monitorArea.Left);
            double distanceToRight = Math.Abs(monitorArea.Right - taskbarRect.Right);
            isTaskbarOnLeft = distanceToLeft <= distanceToRight;
        }

        Widget.SetVerticalMode(isVertical, isTaskbarOnLeft);

        // Calculate widget size
        var (logicalWidth, logicalHeight) = Widget.CalculateSize(dpiScale);

        int physicalWidth = (int)(logicalWidth * dpiScale * _scale);
        int physicalHeight = (int)(logicalHeight * dpiScale);

        int taskbarHeight = taskbarRect.Bottom - taskbarRect.Top;
        int taskbarWidth = taskbarRect.Right - taskbarRect.Left;

        // Apply orientation transform
        Widget.LayoutTransform = isVertical ? new System.Windows.Media.RotateTransform(90) : null;
        Widget.RenderTransform = System.Windows.Media.Transform.Identity;

        // On a vertical taskbar the widget is rotated 90°, so the axes flip:
        //   primarySize = taskbarHeight, positioning runs along Y
        //   crossSize   = taskbarWidth,  widget is centered along X
        //   physicalWidth  = visual extent along primary axis (logical width = visual height after rotation)
        //   physicalHeight = visual extent along cross axis   (logical height = visual width after rotation)
        int primarySize = isVertical ? taskbarHeight : taskbarWidth;
        int crossSize = isVertical ? taskbarWidth : taskbarHeight;

        // Center on the cross axis; both orientations use physicalHeight for the cross dimension
        int crossPos = (crossSize - physicalHeight) / 2;

        // Primary axis position (calculated per-case below)
        int primaryPos = 0;

        switch (SettingsManager.Current.TaskbarWidgetPosition)
        {
            case 0: // near start (left for horizontal, top for vertical)
                primaryPos = 20;

                if (!SettingsManager.Current.TaskbarWidgetPadding)
                    break;

                // automatic widget padding to the start
                try
                {
                    // find widget button in XAML
                    (bool found, Rect nativeWidgetRect) = GetTaskbarWidgetRect(taskbarHandle);

                    // Accept only if the native Widgets button is in the start half of the taskbar
                    bool inStartHalf = isVertical
                        ? nativeWidgetRect.Bottom < (taskbarRect.Top + taskbarRect.Bottom) / 2.0
                        : nativeWidgetRect.Right < (taskbarRect.Left + taskbarRect.Right) / 2.0;

                    if (found && inStartHalf)
                    {
                        // Convert absolute screen position to relative position within taskbar
                        primaryPos = isVertical
                            ? (int)(nativeWidgetRect.Bottom - taskbarRect.Top) + 2
                            : (int)(nativeWidgetRect.Right - taskbarRect.Left) + 2;
                    }
                }
                catch (Exception ex)
                {
                    // fallback to default padding
                    Logger.Warn(ex, "Failed to get Widgets button position.");
                    primaryPos += _nativeWidgetsPadding + 2;
                }
                break;

            case 1: // center of the taskbar
                primaryPos = (primarySize - physicalWidth) / 2;
                break;

            case 2: // near end (right for horizontal, bottom for vertical)
                try
                {
                    // Horizontal only: try to position next to native Widgets button on the end side
                    if (!isVertical && SettingsManager.Current.TaskbarWidgetPadding)
                    {
                        try
                        {
                            // find widget button in XAML
                            (bool found, Rect nativeWidgetRect) = GetTaskbarWidgetRect(taskbarHandle);

                            // make sure it's on the right side, otherwise ignore (widget might be to the left)
                            if (found && nativeWidgetRect.Left > (taskbarRect.Left + taskbarRect.Right) / 2.0)
                            {
                                // Convert absolute screen position to relative position within taskbar
                                primaryPos += (int)(nativeWidgetRect.Left - taskbarRect.Left) - 1 - physicalWidth;
                                break;
                            }
                        }
                        catch (Exception ex) // catch exception when getting widget position
                        {
                            Logger.Warn(ex, "Failed to get Widgets button position.");
                        }
                    }

                    // Try native Win32 TrayNotifyWnd first on both primary and secondary taskbars
                    // (StartAllBack provides TrayNotifyWnd on secondary monitors too, avoiding UIA).
                    if (_trayHandle == IntPtr.Zero || _lastSelectedMonitor != SettingsManager.Current.TaskbarWidgetSelectedMonitor || !IsWindow(_trayHandle))
                        _trayHandle = FindWindowEx(taskbarHandle, IntPtr.Zero, "TrayNotifyWnd", null);

                    if (_trayHandle != IntPtr.Zero && GetWindowRect(_trayHandle, out RECT nativeTrayRect) && nativeTrayRect.Right > nativeTrayRect.Left)
                    {
                        double trayOffset = isVertical
                            ? nativeTrayRect.Top - taskbarRect.Top
                            : nativeTrayRect.Left - taskbarRect.Left;

                        if (!isVertical || trayOffset > taskbarHeight / 2)
                        {
                            primaryPos += (int)trayOffset - physicalWidth - (isVertical ? 2 : 6);
                            break;
                        }
                    }

                    // Fallback to XAML SystemTrayIcon only on native Win11 XAML taskbars without TrayNotifyWnd
                    if (HasXamlTaskbarBridge(taskbarHandle))
                    {
                        (bool found, Rect trayRect) = GetSystemTrayRect(taskbarHandle);
                        if (found && (!isVertical || trayRect.Top >= taskbarRect.Top))
                        {
                            double trayOffset = isVertical
                                ? trayRect.Top - taskbarRect.Top
                                : trayRect.Left - taskbarRect.Left;
                            primaryPos += (int)trayOffset - physicalWidth - (isVertical ? 2 : 1);
                            break;
                        }
                    }

                    // Final fallback: place near the end of the taskbar
                    primaryPos += primarySize - physicalWidth - 20;
                }
                catch (Exception ex)
                {
                    // Fallback to left alignment
                    Logger.Warn(ex, "Failed to get System Tray position.");
                    primaryPos = isVertical ? primarySize - physicalWidth - 20 : 20;
                }
                break;
        }

        primaryPos += SettingsManager.Current.TaskbarWidgetManualPadding;

        // Set widget position within canvas
        // primaryPos → left (horizontal) or top (vertical); crossPos → top (horizontal) or left (vertical)
        Canvas.SetLeft(Widget, (isVertical ? crossPos : primaryPos) / dpiScale);
        Canvas.SetTop(Widget, (isVertical ? primaryPos : crossPos) / dpiScale);
        Widget.Width = physicalWidth / dpiScale;
        Widget.Height = physicalHeight / dpiScale;

        // After 90° LayoutTransform the visual bounding rect has swapped dimensions
        double rectW = isVertical ? physicalHeight : physicalWidth;
        double rectH = isVertical ? physicalWidth : physicalHeight;
        return new Rect(Canvas.GetLeft(Widget) * dpiScale, Canvas.GetTop(Widget) * dpiScale, rectW, rectH);
    }

    public void UpdateUi(string title, string artist, BitmapImage? icon, GlobalSystemMediaTransportControlsSessionPlaybackStatus? playbackStatus, GlobalSystemMediaTransportControlsSessionPlaybackControls? playbackControls = null, ImageSource? mediaPlayerIcon = null)
    {
        if (!SettingsManager.Current.TaskbarWidgetEnabled)
        {
            if (_timer.IsEnabled) // pause timer to save resources
                _timer.Stop();

            Dispatcher.Invoke(() =>
            {
                Visibility = Visibility.Collapsed;
            });
            return;
        }

        // Autohide - Widget hides when playback is paused
        _lastPlaybackStatus = playbackStatus;

        bool hideWhilePaused = SettingsManager.Current.TaskbarWidgetAutoHide
            && playbackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

        if ((SettingsManager.Current.TaskbarWidgetAutoHide))
        {
            // Media events arrive on arbitrary threads. A DispatcherTimer is bound to the dispatcher of the thread
            // that creates it, so one created on a thread without a message loop never ticks and, being kept in
            // _autoHideTimer, blocks every later hide timer. Keep all of this on the UI thread.
            Dispatcher.Invoke(() =>
            {
                if (playbackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    _autoHideTimer?.Stop();
                    _autoHideTimer = null;

                    Visibility = Visibility.Visible;
                }
                // Start delayed hide (not needed if the widget is already hidden)
                else if (_autoHideTimer == null && Visibility == Visibility.Visible)
                {
                    var localTimer = new DispatcherTimer
                    {
                        Interval = TimeSpan.FromMilliseconds(750)
                    };

                    localTimer.Tick += (s, e) =>
                    {
                        localTimer.Stop();
                        if (_autoHideTimer == localTimer)
                            _autoHideTimer = null;

                        if (_lastPlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        {
                            Visibility = Visibility.Collapsed;
                        }
                    };

                    _autoHideTimer = localTimer;
                    localTimer.Start();
                }
            });
        }

        if (!_timer.IsEnabled)
            _timer.Start();

        // Delegate UI update to widget control
        Widget.UpdateUi(title, artist, icon, playbackStatus, playbackControls, mediaPlayerIcon);

        // Update position after UI change
        Dispatcher.BeginInvoke(() => UpdatePosition(), DispatcherPriority.Background);

        // Don't re-show a widget that auto-hide has hidden: updates for paused/closed sessions
        // (e.g. another, filtered-out app being paused) must not make it flash up again
        if (!hideWhilePaused)
        {
            Dispatcher.Invoke(() =>
            {
                Visibility = Visibility.Visible;
            });
        }
    }

    public void RefreshAppVolumeTooltip()
    {
        Widget.RefreshAppVolumeTooltip();
    }

    public void UpdatePlaybackProgress(TimeSpan position, TimeSpan duration, DateTimeOffset lastUpdatedAt, bool isPlaying)
    {
        if (!SettingsManager.Current.TaskbarWidgetEnabled)
        {
            Widget.StopPlaybackProgress();
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => Widget.UpdatePlaybackProgress(position, duration, lastUpdatedAt, isPlaying));
            return;
        }

        Widget.UpdatePlaybackProgress(position, duration, lastUpdatedAt, isPlaying);
    }

    private (bool, Rect) GetTaskbarXamlElementRect(IntPtr taskbarHandle, XamlElementCache cache, string elementName)
    {
        if (taskbarHandle == IntPtr.Zero || !HasXamlTaskbarBridge(taskbarHandle))
            return (false, Rect.Empty);

        if (_lastSelectedMonitor != SettingsManager.Current.TaskbarWidgetSelectedMonitor)
            ResetXamlCache(cache);

        long now = Environment.TickCount64;
        bool needsRefresh = cache.HasRect
            ? now - cache.LastUpdatedTick >= XamlRefreshIntervalMs
            : !cache.IsMissing || now >= cache.NextProbeTick;

        if (needsRefresh && Interlocked.CompareExchange(ref cache.QueryInFlight, 1, 0) == 0)
        {
            IntPtr targetTaskbar = taskbarHandle;
            _ = Task.Run(() => RefreshXamlElementCacheAsync(targetTaskbar, cache, elementName));
        }

        return cache.HasRect ? (true, cache.LastRect) : (false, Rect.Empty);
    }

    private void RefreshXamlElementCacheAsync(IntPtr taskbarHandle, XamlElementCache cache, string elementName)
    {
        try
        {
            if (_isClosing || taskbarHandle != _lastTaskbarHandle || !IsWindow(taskbarHandle))
                return;

            AutomationElement? element = cache.Element;
            if (element == null)
            {
                var root = AutomationElement.FromHandle(taskbarHandle);
                element = root.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, elementName));
                cache.Element = element;
            }

            if (element == null)
            {
                cache.HasRect = false;
                cache.LastRect = Rect.Empty;
                cache.IsMissing = true;
                cache.NextProbeTick = Environment.TickCount64 + XamlMissingBackoffMs;
                return;
            }

            Rect rect = element.Current.BoundingRectangle;
            if (rect == Rect.Empty || rect.Width <= 0 || rect.Height <= 0)
            {
                cache.Element = null;
                cache.HasRect = false;
                cache.LastRect = Rect.Empty;
                cache.IsMissing = true;
                cache.NextProbeTick = Environment.TickCount64 + XamlMissingBackoffMs;
                return;
            }

            bool changed = !cache.HasRect || cache.LastRect != rect;
            cache.LastRect = rect;
            cache.HasRect = true;
            cache.IsMissing = false;
            cache.LastUpdatedTick = Environment.TickCount64;

            if (changed && !_isClosing && taskbarHandle == _lastTaskbarHandle)
            {
                Dispatcher.BeginInvoke(() => UpdatePosition(), DispatcherPriority.Background);
            }
        }
        catch (ElementNotAvailableException)
        {
            cache.Element = null;
            cache.HasRect = false;
            cache.IsMissing = true;
            cache.NextProbeTick = Environment.TickCount64 + XamlMissingBackoffMs;
        }
        catch (COMException ex)
        {
            Logger.Debug(ex, "COM error retrieving taskbar XAML element Rect: " + elementName);
            cache.Element = null;
            cache.HasRect = false;
            cache.IsMissing = true;
            cache.NextProbeTick = Environment.TickCount64 + XamlMissingBackoffMs;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Error retrieving taskbar XAML element Rect: " + elementName);
            cache.Element = null;
            cache.HasRect = false;
            cache.IsMissing = true;
            cache.NextProbeTick = Environment.TickCount64 + XamlMissingBackoffMs;
        }
        finally
        {
            Volatile.Write(ref cache.QueryInFlight, 0);
        }
    }

    /// <summary>
    /// Attempts to locate the Windows taskbar widgets button and retrieves its bounding rectangle.
    /// </summary>
    private (bool, Rect) GetTaskbarWidgetRect(IntPtr taskbarHandle)
    {
        return GetTaskbarXamlElementRect(taskbarHandle, _widgetCache, "WidgetsButton");
    }

    private (bool, Rect) GetSystemTrayRect(IntPtr taskbarHandle)
    {
        return GetTaskbarXamlElementRect(taskbarHandle, _trayCache, "SystemTrayIcon");
    }

    private (bool, Rect) GetTaskbarFrameRect(IntPtr taskbarHandle)
    {
        return GetTaskbarXamlElementRect(taskbarHandle, _taskbarFrameCache, "TaskbarFrame");
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosing = true;
        _timer.Stop();
        _locationDebounceTimer.Stop();
        UnhookTaskbarLocationEvents();
        _autoHideTimer?.Stop();
        _autoHideTimer = null;
        Widget.StopPlaybackProgress();
        ResetXamlCache(_widgetCache);
        ResetXamlCache(_trayCache);
        ResetXamlCache(_taskbarFrameCache);
        base.OnClosed(e);
    }
}