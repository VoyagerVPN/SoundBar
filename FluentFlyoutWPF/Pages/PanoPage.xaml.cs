// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace FluentFlyoutWPF.Pages;

public partial class PanoPage : Page
{
    public PanoPage()
    {
        InitializeComponent();
        DataContext = SettingsManager.Current;
    }

    private void BrowsePanoExecutable_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = Application.Current.FindResource("PanoExecutableDialogTitle")?.ToString(),
            Filter = "pano-scrobbler.exe|pano-scrobbler.exe",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() != true)
            return;

        if (!string.Equals(Path.GetFileName(dialog.FileName), "pano-scrobbler.exe", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(
                Application.Current.FindResource("PanoExecutableInvalid")?.ToString(),
                Application.Current.FindResource("PanoIntegrationTitle")?.ToString(),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        SettingsManager.Current.PanoExecutablePath = dialog.FileName;
    }
}
