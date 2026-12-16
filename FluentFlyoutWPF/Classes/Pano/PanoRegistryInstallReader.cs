// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using Microsoft.Win32;
using System.IO;

namespace FluentFlyout.Classes.Pano;

internal sealed class PanoRegistryInstallReader : IPanoRegistryInstallReader
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private const string ExecutableName = "pano-scrobbler.exe";

    public IReadOnlyList<string> GetExecutableCandidates()
    {
        List<string> paths = [];
        (RegistryHive Hive, RegistryView View)[] roots =
        [
            (RegistryHive.CurrentUser, RegistryView.Registry64),
            (RegistryHive.CurrentUser, RegistryView.Registry32),
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32)
        ];

        foreach ((RegistryHive hive, RegistryView view) in roots)
            CollectPaths(hive, view, paths);

        return paths;
    }

    private static void CollectPaths(RegistryHive hive, RegistryView view, List<string> paths)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
            using RegistryKey? uninstallKey = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (uninstallKey == null)
                return;

            foreach (string subKeyName in uninstallKey.GetSubKeyNames())
            {
                using RegistryKey? appKey = uninstallKey.OpenSubKey(subKeyName);
                string? displayName = appKey?.GetValue("DisplayName") as string;
                if (displayName?.Contains("Pano Scrobbler", StringComparison.OrdinalIgnoreCase) != true)
                    continue;

                string? installLocation = appKey?.GetValue("InstallLocation") as string;
                if (!string.IsNullOrWhiteSpace(installLocation))
                    paths.Add(Path.Combine(installLocation.Trim('"'), ExecutableName));

                string? displayIcon = appKey?.GetValue("DisplayIcon") as string;
                if (!string.IsNullOrWhiteSpace(displayIcon))
                    paths.Add(displayIcon.Split(',')[0].Trim().Trim('"'));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Logger.Debug(ex, "Could not inspect a Pano uninstall registry root");
        }
    }
}
