// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes.Services;
using FluentFlyoutWPF.Classes.Utils;
using FluentFlyoutWPF.Windows;
using NLog;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace FluentFlyoutWPF.Pages;

public partial class HomePage : Page
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    public HomePage()
    {
        InitializeComponent();
        DataContext = SettingsManager.Current;
        VersionTextBlock.Text = $"v{ChangelogService.CurrentVersion}";
    }

    private void Appearance_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.NavigateToPage(typeof(AppearancePage));

    private void MediaFlyout_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.NavigateToPage(typeof(MediaFlyoutPage));

    private void VolumeFlyout_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.NavigateToPage(typeof(VolumeMixerPage));

    private void AudioDevices_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.NavigateToPage(typeof(AudioDevicesPage));

    private void TaskbarWidget_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.NavigateToPage(typeof(TaskbarWidgetPage));

    private void Pano_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.NavigateToPage(typeof(PanoPage));

    private void AppFiltering_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.NavigateToPage(typeof(AppFilteringPage));

    private void System_Click(object sender, RoutedEventArgs e) =>
        SettingsWindow.NavigateToPage(typeof(SystemPage));

    private void Changelog_Click(object sender, RoutedEventArgs e)
    {
        var window = new ChangelogWindow
        {
            Owner = Window.GetWindow(this)
        };
        window.ShowDialog();
    }

    private void ViewLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start("explorer.exe", FileSystemHelper.GetLogsPath());
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to open logs folder");
        }
    }
}
