// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes;
using FluentFlyout.Classes.Settings;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Wpf.Ui.Appearance;

namespace FluentFlyoutWPF;

public partial class App : Application
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    protected override void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            NLog.LogManager.GetCurrentClassLogger().Fatal(args.ExceptionObject as Exception, "Unhandled exception occurred");
            NLog.LogManager.Flush();
        };

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        ApplicationThemeManager.Changed += (_, _) =>
            Dispatcher.InvokeAsync(RefreshAcrylic, DispatcherPriority.Background);

        base.OnStartup(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (!IsWpfTabletUpdateException(e.Exception))
            return;

        Logger.Warn(e.Exception, "Ignored a WPF error while it updated pen and touch devices");
        e.Handled = true;
    }

    private static bool IsWpfTabletUpdateException(Exception exception) =>
        exception is InvalidOperationException
        && new StackTrace(exception).GetFrames().Any(frame => frame.GetMethod() is
        {
            DeclaringType.FullName: "System.Windows.Input.StylusWisp.WispLogic",
            Name: "RefreshTablets" or "OnTabletAdded" or "OnTabletRemovedImpl" or "EnableCore",
        });

    private static void RefreshAcrylic()
    {
        try
        {
            WindowBlurHelper.AdjustBlurOpacityForAllWindows(SettingsManager.Current.AcrylicBlurOpacity);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to refresh acrylic after applying the theme");
        }
    }
}
