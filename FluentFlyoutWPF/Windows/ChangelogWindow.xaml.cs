// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes.Services;
using System.Windows;
using Wpf.Ui.Controls;

namespace FluentFlyoutWPF.Windows;

public partial class ChangelogWindow : FluentWindow
{
    public ChangelogWindow(string? fromVersion = null, string? toVersion = null)
    {
        InitializeComponent();
        ReleasesList.ItemsSource = ChangelogService.GetReleases();
        Closed += (_, _) =>
        {
            SettingsManager.Current.LastViewedChangelogVersion = ChangelogService.CurrentVersion;
            SettingsManager.SaveSettings();
        };
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
