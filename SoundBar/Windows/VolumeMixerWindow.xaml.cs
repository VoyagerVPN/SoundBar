// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

// Portions of this code are derived from:
// - gpkgpk/HideVolumeOSD: https://github.com/gpkgpk/HideVolumeOSD
//
// Copyright (c) 2022 gpkgpk
// Modifications copyright (c) 2026 The FluentFlyout Authors

using FluentFlyout.Classes;
using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.ViewModels;
using NLog;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Animation;
using static FluentFlyout.Classes.NativeMethods;

namespace FluentFlyoutWPF.Windows;

/// <summary>
/// Interaction logic for VolumeMixerWindow.xaml
/// </summary>
public partial class VolumeMixerWindow : Window
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    public VolumeMixerViewModel ViewModel { get; } = new();
    public UserSettings UserSettings => SettingsManager.Current;

    private static IntPtr _nativeOsdElement = IntPtr.Zero;
    private static int _nativeOsdOriginalExStyle;
    private CancellationTokenSource _cts;
    private MainWindow _mainWindow;
    private readonly double _collapsedHeight = 50;
    private readonly double _normalWidth;
    private bool _isHiding = true;
    private long _hideDeadlineTick;
    private bool _stayAliveLoopRunning;

    public VolumeMixerWindow()
    {
        DataContext = this;
        WindowHelper.SetNoActivate(this);
        WindowBlurHelper.ConfigureBorderlessFlyoutChrome(this);
        InitializeComponent();
        WindowHelper.SetTopmost(this);

        _mainWindow = (MainWindow)Application.Current.MainWindow;
        _cts = new CancellationTokenSource();
        _normalWidth = Width;

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.SessionVolumeChanged += OnSessionVolumeChanged;
        ViewModel.MasterVolumeObserved += OnMasterVolumeObserved;
        Loaded += (_, _) => WindowBlurHelper.ApplyUnifiedFlyoutStyle(this, SettingsManager.Current.VolumeMixerAcrylicWindowEnabled);
    }

    internal static bool ShouldCloseFlyout(long nowTick, long hideDeadlineTick, bool mouseOverVolume, bool mouseOverMedia) =>
        !mouseOverVolume && !mouseOverMedia && nowTick >= hideDeadlineTick;

    internal void ExtendStayAlive()
    {
        long durationMs = Math.Max(SettingsManager.Current.VolumeControlDuration, 250);
        Volatile.Write(ref _hideDeadlineTick, Environment.TickCount64 + durationMs);
    }

    private void OnMasterVolumeObserved(object? sender, EventArgs e)
    {
        if (_isHiding)
            return;

        ExtendStayAlive();
        if (SettingsManager.Current.VolumeControlAboveMediaFlyout)
            _mainWindow.ExtendMediaFlyoutStayAlive();
    }

    // one day we might want to convert these to an interface
    public async void ShowFlyout(bool startExpanded = false)
    {
        if (FullscreenDetector.IsFullscreenApplicationRunning())
            return;

        ExtendStayAlive();

        if (_isHiding)
        {
            _ = Task.Run(async () =>
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    if (HideVolumeOsd())
                        break;

                    if (attempt < 2)
                        await Task.Delay(100);
                }
            });

            _isHiding = false;
            var openMode = WindowSlideAnimator.NormalizeMode(SettingsManager.Current.FlyoutAnimationMode);
            if (IsLoaded)
                WindowSlideAnimator.PrepareHiddenForOpen(this, openMode);

            WindowBlurHelper.ApplyUnifiedFlyoutStyle(this, SettingsManager.Current.VolumeMixerAcrylicWindowEnabled);

            // Sync master volume without blocking the UI thread on full session enumeration
            ViewModel.SyncMasterFromDevice();

            bool aboveMedia = SettingsManager.Current.VolumeControlAboveMediaFlyout;
            Width = aboveMedia ? _mainWindow.Width : _normalWidth;
            SyncChevronAngleImmediate(ViewModel.IsExpanded);

            if (!IsLoaded)
                Show();
            else
                Visibility = Visibility.Visible;

            WindowBlurHelper.ApplyUnifiedFlyoutStyle(this, SettingsManager.Current.VolumeMixerAcrylicWindowEnabled);

            if (aboveMedia)
                _mainWindow.OpenAnimation(this, aboveReference: _mainWindow, reserveNativeVolumeOsdSpace: true);
            else
                _mainWindow.OpenAnimation(this, alwaysBottom: true);

            _mainWindow.SyncDeviceSwitchFlyoutPosition();

            if (startExpanded)
            {
                int openDelayMs = MainWindow.getDuration();
                _ = Task.Run(async () =>
                {
                    if (openDelayMs > 0)
                        await Task.Delay(openDelayMs);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!_isHiding)
                            ViewModel.IsExpanded = true;
                    });
                });
            }
        }
        else
        {
            // Already visible: only expand if requested and keep the existing stay-alive loop running
            if (startExpanded && !ViewModel.IsExpanded)
                ViewModel.IsExpanded = true;

            if (_stayAliveLoopRunning)
                return;
        }

        _cts.Cancel();
        _cts.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _stayAliveLoopRunning = true;

        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(100, token);

                bool mouseOverThis = WindowHelper.IsMouseOverWindow(this);
                bool mouseOverMedia = SettingsManager.Current.VolumeControlAboveMediaFlyout
                    && _mainWindow.Visibility == Visibility.Visible
                    && WindowHelper.IsMouseOverWindow(_mainWindow); // sync with media flyout

                if (mouseOverThis || mouseOverMedia)
                {
                    ExtendStayAlive();
                    continue;
                }

                long deadline = Volatile.Read(ref _hideDeadlineTick);
                if (ShouldCloseFlyout(Environment.TickCount64, deadline, mouseOverThis, mouseOverMedia))
                {
                    StartHideAnimation();
                    break;
                }
            }
        }
        catch (TaskCanceledException)
        {
            // do nothing
        }
        finally
        {
            if (_cts.Token == token)
                _stayAliveLoopRunning = false;
        }
    }

    /// <summary>
    /// Hides the flyout immediately, without waiting for the stay duration.
    /// Used when the volume flyout is synced with the media flyout.
    /// </summary>
    public void HideFlyout()
    {
        if (_isHiding)
            return;

        _cts.Cancel();
        Volatile.Write(ref _hideDeadlineTick, 0);
        StartHideAnimation();
    }

    /// <summary>
    /// Plays the unified whole-window layered fade-out and hides the window once alpha reaches 0.
    /// Aborts hiding if the flyout was reopened mid-animation.
    /// </summary>
    private void StartHideAnimation()
    {
        _isHiding = true;
        _mainWindow.CloseAnimation(this, onCompleted: () =>
        {
            if (!_isHiding)
                return;

            WindowHelper.SetVisibility(this, false);
            ViewModel.IsExpanded = false;
        });
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VolumeMixerViewModel.IsExpanded))
        {
            AnimateExpandCollapse(ViewModel.IsExpanded);
        }
    }

    private void OnSessionVolumeChanged(object? sender, EventArgs e)
    {
        _mainWindow.taskbarWindow?.RefreshAppVolumeTooltip();
    }

    protected override void OnClosed(EventArgs e)
    {
        _cts.Cancel();
        _cts.Dispose();
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.SessionVolumeChanged -= OnSessionVolumeChanged;
        ViewModel.MasterVolumeObserved -= OnMasterVolumeObserved;
        ViewModel.Dispose();
        base.OnClosed(e);
    }

    // derived from gpkgpk/HideVolumeOSD: https://github.com/gpkgpk/HideVolumeOSD
    private static bool HideVolumeOsd()
    {
        if (_nativeOsdElement != IntPtr.Zero)
        {
            try
            {
                Marshal.SetLastPInvokeError(0);
                int prevStyle = SetWindowLong(_nativeOsdElement, GWL_EXSTYLE,
                    _nativeOsdOriginalExStyle | WS_EX_LAYERED | WS_EX_TRANSPARENT);
                if (prevStyle == 0 && Marshal.GetLastWin32Error() != 0)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowLong failed");

                if (!SetWindowPos(_nativeOsdElement, 0, -99999, -99999, 0, 0,
                    SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowPos failed");

                ShowWindow(_nativeOsdElement, SW_SHOWMINNOACTIVE);
                Logger.Debug("Successfully hid volume OSD.");
                return true;
            }
            catch (Exception ex)
            {
                // continue with search for OSD window if the previous handle is invalid
                Logger.Warn(ex, "Failed to hide volume OSD using previous handle. Attempting to find it again.");
            }
        }

        // find widget in XAML; FindWindowEx must be given the previous handle as hwndChildAfter,
        // otherwise it returns the same first island forever and this loop never terminates
        IntPtr hwndXamlIsland = IntPtr.Zero, hwndOsd = IntPtr.Zero;
        while ((hwndXamlIsland = FindWindowEx(IntPtr.Zero, hwndXamlIsland, "XamlExplorerHostIslandWindow", null)) != IntPtr.Zero)
        {
            hwndOsd = FindWindowEx(hwndXamlIsland, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", "DesktopWindowXamlSource");
            if (hwndOsd == IntPtr.Zero)
            {
                continue;
            }

            // check if the child window has the expected class name and title
            IntPtr hwndInputClass = FindWindowEx(hwndOsd, IntPtr.Zero, "Windows.UI.Input.InputSite.WindowClass", null);
            if (hwndInputClass == IntPtr.Zero)
            {
                hwndOsd = IntPtr.Zero;
                continue;
            }

            ShowWindow(hwndInputClass, SW_SHOWNOACTIVATE);
            if (GetWindowRect(hwndInputClass, out RECT rect))
            {
                if (rect.Top == 0 && rect.Left == 0 && rect.Bottom == 0 && rect.Right == 0)
                {
                    hwndOsd = IntPtr.Zero;
                }
                else break;
            }
        }

        if (hwndOsd == IntPtr.Zero)
        {
            Logger.Warn("OSD window not found.");
            return false;
        }

        // the parent owns the hit-test region on the desktop
        _nativeOsdElement = hwndXamlIsland;
        _nativeOsdOriginalExStyle = GetWindowLong(_nativeOsdElement, GWL_EXSTYLE);
        SetWindowLong(_nativeOsdElement, GWL_EXSTYLE,
            _nativeOsdOriginalExStyle | WS_EX_LAYERED | WS_EX_TRANSPARENT);
        SetWindowPos(_nativeOsdElement, 0, -99999, -99999, 0, 0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        ShowWindow(_nativeOsdElement, SW_SHOWMINNOACTIVE);
        Logger.Debug("Successfully hid volume OSD.");
        return true;
    }

    public static void ShowVolumeOsd()
    {
        if (_nativeOsdElement == IntPtr.Zero)
        {
            Logger.Warn("Did not try to restore OSD because it was either not found or was not hidden.");
            return;
        }

        SetWindowLong(_nativeOsdElement, GWL_EXSTYLE, _nativeOsdOriginalExStyle);
        SetWindowPos(_nativeOsdElement, 0, 0, 0, 0, 0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        ShowWindow(_nativeOsdElement, SW_SHOWNOACTIVATE);
        Logger.Debug("Successfully restored volume OSD.");
    }

    internal static bool IsAnchoredAtTop(bool aboveMediaFlyout, int flyoutPosition) =>
        aboveMediaFlyout && flyoutPosition is 3 or 4 or 5;

    internal static double ComputeChevronAngle(bool isTop, bool isExpanded) =>
        isTop ? (isExpanded ? 0 : 180) : (isExpanded ? 180 : 0);

    internal static double ComputeSyncedTop(double mediaTop, double mediaHeight, double volumeHeight, bool isTop, double gap = 8) =>
        isTop ? mediaTop + mediaHeight + gap : mediaTop - volumeHeight - gap;

    private void SyncChevronAngleImmediate(bool isExpanded)
    {
        bool isTop = IsAnchoredAtTop(SettingsManager.Current.VolumeControlAboveMediaFlyout, SettingsManager.Current.Position);
        double targetAngle = ComputeChevronAngle(isTop, isExpanded);
        ChevronRotation.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
        ChevronRotation.Angle = targetAngle;
    }

    public void SyncPositionWithMediaFlyout()
    {
        if (!SettingsManager.Current.VolumeControlAboveMediaFlyout || _isHiding || !IsVisible)
            return;

        Dispatcher.Invoke(() =>
        {
            if (_isHiding || !IsVisible)
                return;

            bool isTop = IsAnchoredAtTop(SettingsManager.Current.VolumeControlAboveMediaFlyout, SettingsManager.Current.Position);
            double currentHeight = ActualHeight > 0 ? ActualHeight : (ViewModel.IsExpanded ? Height : _collapsedHeight);
            double targetTop = ComputeSyncedTop(_mainWindow.Top, _mainWindow.Height, currentHeight, isTop);

            BeginAnimation(TopProperty, null);
            Top = targetTop;
            Width = _mainWindow.Width;
            SyncChevronAngleImmediate(ViewModel.IsExpanded);
            WindowSlideAnimator.SyncBackdrop(this);
            _mainWindow.SyncDeviceSwitchFlyoutPosition();
        });
    }

    private void AnimateExpandCollapse(bool expand)
    {
        int msDuration = MainWindow.getDuration();
        var easing = msDuration > 0 ? _mainWindow.getEasingStyle(true) : null;
        var duration = new Duration(TimeSpan.FromMilliseconds(msDuration > 0 ? msDuration / 1.4 : 1));

        bool isTop = IsAnchoredAtTop(SettingsManager.Current.VolumeControlAboveMediaFlyout, SettingsManager.Current.Position);

        double expandedHeight;
        if (expand)
        {
            SessionsExpanded.Visibility = Visibility.Visible;
            SessionsSeparator.Visibility = Visibility.Visible;
            SessionsPanel.UpdateLayout();
        }

        // measure desired size
        SessionsExpanded.Measure(new Size(ActualWidth, double.PositiveInfinity));
        expandedHeight = _collapsedHeight + Math.Min(SessionsExpanded.DesiredSize.Height, 220);

        double targetHeight = expand ? expandedHeight : _collapsedHeight;
        double currentHeight = ActualHeight;
        double heightDelta = targetHeight - currentHeight;

        // When at the top, chevron points down (180°) when collapsed and up (0°) when expanded.
        // When at the bottom, chevron points up (0°) when collapsed and down (180°) when expanded.
        var chevronAnimation = new DoubleAnimation
        {
            To = ComputeChevronAngle(isTop, expand),
            Duration = duration,
            EasingFunction = easing
        };
        double targetTop = isTop ? Top : Top - heightDelta;
        int resizeMs = msDuration > 0 ? (int)Math.Round(msDuration / 1.4) : 0;

        Action? collapseCleanup = expand ? null : () =>
        {
            SessionsExpanded.Visibility = Visibility.Collapsed;
            SessionsSeparator.Visibility = Visibility.Collapsed;
        };

        bool animatedWithDComp = false;
        Dispatcher.Invoke(() =>
        {
            ChevronRotation.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, chevronAnimation);

            // Keep DComp backdrop and WPF height locked in a single GPU batch when available
            if (WindowSlideAnimator.TryAnimateVerticalResize(this, Top, targetTop, currentHeight, targetHeight, resizeMs, () =>
            {
                BeginAnimation(TopProperty, null);
                BeginAnimation(HeightProperty, null);
                Top = targetTop;
                Height = targetHeight;
                collapseCleanup?.Invoke();
                _mainWindow.SyncDeviceSwitchFlyoutPosition();
            }))
            {
                animatedWithDComp = true;
            }
        });

        if (animatedWithDComp)
            return;

        var heightAnimation = new DoubleAnimation
        {
            From = currentHeight,
            To = targetHeight,
            Duration = duration,
            EasingFunction = easing
        };

        var topAnimation = new DoubleAnimation
        {
            From = Top,
            To = targetTop,
            Duration = duration,
            EasingFunction = easing
        };

        if (!expand)
        {
            heightAnimation.Completed += (s, e) =>
            {
                SessionsExpanded.Visibility = Visibility.Collapsed;
                SessionsSeparator.Visibility = Visibility.Collapsed;
            };
        }

        Dispatcher.Invoke(() =>
        {
            BeginAnimation(TopProperty, topAnimation);
            BeginAnimation(HeightProperty, heightAnimation);
        });
    }
}