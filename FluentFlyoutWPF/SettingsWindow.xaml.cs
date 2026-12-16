// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes.Services;
using FluentFlyoutWPF.Classes.Utils;
using FluentFlyoutWPF.Pages;
using FluentFlyoutWPF.Windows;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace FluentFlyoutWPF;

public partial class SettingsWindow : FluentWindow
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static SettingsWindow? instance;
    private ScrollViewer? _contentScrollViewer;
    private readonly NavigationHistoryStack<Type> _navHistory = new();
    private bool _isHistoryNavigation;

    public SettingsWindow()
    {
        if (instance != null)
        {
            if (instance.WindowState == WindowState.Minimized)
                instance.WindowState = WindowState.Normal;

            instance.Activate();
            instance.Focus();
            Close();
            return;
        }

        InitializeComponent();
        instance = this;

        var settings = SettingsManager.Current;

        Width = settings.SettingsWindowWidth >= MinWidth ? settings.SettingsWindowWidth : 900;
        Height = settings.SettingsWindowHeight >= MinHeight ? settings.SettingsWindowHeight : 700;

        if (!double.IsNaN(settings.SettingsWindowLeft) && !double.IsNaN(settings.SettingsWindowTop))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            var workArea = MonitorUtil.GetWorkAreaDips(settings.SettingsWindowLeft, settings.SettingsWindowTop);

            Width = Math.Max(MinWidth, Math.Min(Width, workArea.Width));
            Height = Math.Max(MinHeight, Math.Min(Height, workArea.Height));

            Left = Math.Max(workArea.Left, Math.Min(settings.SettingsWindowLeft, workArea.Right - Width));
            Top = Math.Max(workArea.Top, Math.Min(settings.SettingsWindowTop, workArea.Bottom - Height));
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (settings.SettingsWindowState == WindowState.Maximized)
            WindowState = WindowState.Maximized;

        Closed += (_, _) => instance = null;
        PreviewMouseDown += SettingsWindow_PreviewMouseDown;
        DataContext = SettingsManager.Current;

        RootNavigation.SetCurrentValue(NavigationView.IsPaneOpenProperty, false);
    }

    public static void ShowInstance(string? navigationPage = null)
    {
        if (instance == null)
        {
            new SettingsWindow().Show();
            instance?.Activate();
        }
        else
        {
            if (instance.WindowState == WindowState.Minimized)
                instance.WindowState = WindowState.Normal;

            instance.Activate();
            instance.Focus();
        }

        if (navigationPage != null)
        {
            var pageType = System.Reflection.Assembly
                .GetExecutingAssembly()
                .GetType($"FluentFlyoutWPF.Pages.{navigationPage}");
            if (pageType != null)
                NavigateToPage(pageType);
        }
    }

    public static void NavigateToPage(Type pageType)
    {
        instance?.RootNavigation.Navigate(pageType);
    }

    private async void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        RootNavigation.IsPaneOpen = false;
        RootNavigation.Navigate(typeof(HomePage));
        _navHistory.Visit(typeof(HomePage));

        await Task.Delay(100);
        RootNavigation.IsPaneOpen = true;
        await Task.Delay(10);
        RootNavigation.IsPaneOpen = false;

        RootNavigation.Navigated += (_, args) =>
        {
            if (!_isHistoryNavigation && args.Page?.GetType() is { } pageType)
                _navHistory.Visit(pageType);
            ResetScrollPosition();
        };

        SettingsManager.Current.PropertyChanged += async (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsManager.Current.AppTheme))
            {
                var wasPaneOpen = RootNavigation.IsPaneOpen;
                await Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(100);
                    RootNavigation.IsPaneOpen = !wasPaneOpen;
                    await Task.Delay(10);
                    RootNavigation.IsPaneOpen = wasPaneOpen;
                    await Task.Delay(300);
                    RootNavigation.Navigate(typeof(HomePage));
                }, System.Windows.Threading.DispatcherPriority.Loaded);
            }
        };

        var settings = SettingsManager.Current;
        if (ChangelogService.HasUnseenUpdate(settings.LastKnownVersion, settings.LastViewedChangelogVersion))
        {
            var changelogWindow = new ChangelogWindow(settings.LastViewedChangelogVersion, settings.LastKnownVersion)
            {
                Owner = this
            };
            changelogWindow.Show();
        }
    }

    private void SettingsWindow_PreviewMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton == System.Windows.Input.MouseButton.XButton1)
        {
            if (_navHistory.GoBack() is { } backPage)
            {
                NavigateFromHistory(backPage);
                e.Handled = true;
            }
        }
        else if (e.ChangedButton == System.Windows.Input.MouseButton.XButton2)
        {
            if (_navHistory.GoForward() is { } forwardPage)
            {
                NavigateFromHistory(forwardPage);
                e.Handled = true;
            }
        }
    }

    private void NavigateFromHistory(Type targetPage)
    {
        _isHistoryNavigation = true;
        try
        {
            RootNavigation.Navigate(targetPage);
        }
        finally
        {
            _isHistoryNavigation = false;
        }
    }

    private void SettingsWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        var settings = SettingsManager.Current;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;

        if (bounds.Width >= MinWidth && bounds.Height >= MinHeight)
        {
            settings.SettingsWindowWidth = bounds.Width;
            settings.SettingsWindowHeight = bounds.Height;
            settings.SettingsWindowLeft = bounds.Left;
            settings.SettingsWindowTop = bounds.Top;
            settings.SettingsWindowState = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        }

        SettingsManager.SaveSettings();
    }

    private void ResetScrollPosition()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                _contentScrollViewer ??= FindScrollableScrollViewer(RootNavigation);
                _contentScrollViewer?.ScrollToVerticalOffset(0);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error resetting scroll position in SettingsWindow");
            }
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static ScrollViewer? FindScrollableScrollViewer(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer sv && sv.ScrollableHeight > 0)
                return sv;

            var result = FindScrollableScrollViewer(child);
            if (result != null)
                return result;
        }
        return null;
    }
}
