// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using Microsoft.Win32;
using System.IO;

namespace FluentFlyoutWPF.Classes.Utils;

internal static class StartupRegistration
{
    public const string RunRegistryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    public const string AppRegistryValueName = "SoundBar";
    public const string LegacyRegistryValueName = "FluentFlyout";
    public const string AutostartArgument = "--autostart";

    public static bool IsAutostartLaunch(IEnumerable<string>? args)
    {
        if (args == null)
            return false;

        foreach (string arg in args)
        {
            if (string.Equals(arg, AutostartArgument, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static string BuildRunCommand(string executablePath)
    {
        string trimmed = executablePath.Trim().Trim('"');
        return $"\"{trimmed}\" {AutostartArgument}";
    }

    public static bool PointsToExecutable(string? commandLine, string executablePath)
    {
        if (string.IsNullOrWhiteSpace(commandLine) || string.IsNullOrWhiteSpace(executablePath))
            return false;

        string candidate = ExtractExecutablePath(commandLine);
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        try
        {
            string normalizedCandidate = Path.GetFullPath(candidate);
            string normalizedTarget = Path.GetFullPath(executablePath.Trim().Trim('"'));
            return string.Equals(normalizedCandidate, normalizedTarget, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(candidate, executablePath.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string ExtractExecutablePath(string commandLine)
    {
        string trimmed = commandLine.Trim();
        if (trimmed.Length == 0)
            return string.Empty;

        if (trimmed[0] == '"')
        {
            int closingQuote = trimmed.IndexOf('"', 1);
            return closingQuote > 1 ? trimmed[1..closingQuote] : trimmed.Trim('"');
        }

        int exeIndex = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIndex >= 0)
            return trimmed[..(exeIndex + 4)];

        int spaceIndex = trimmed.IndexOf(' ');
        return spaceIndex > 0 ? trimmed[..spaceIndex] : trimmed;
    }

    public static void Apply(bool enable, string? executablePath = null)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
        if (key == null)
            return;

        string? resolvedPath = executablePath ?? Environment.ProcessPath;

        // Clean up any legacy FluentFlyout Run entry that points to this same SoundBar executable
        // so Windows never launches two instances at login (which would pop open Settings).
        if (!string.IsNullOrWhiteSpace(resolvedPath)
            && key.GetValue(LegacyRegistryValueName) is string legacyValue
            && PointsToExecutable(legacyValue, resolvedPath))
        {
            key.DeleteValue(LegacyRegistryValueName, throwOnMissingValue: false);
        }

        if (enable)
        {
            if (string.IsNullOrWhiteSpace(resolvedPath) || !File.Exists(resolvedPath))
                throw new FileNotFoundException("Application executable not found");

            key.SetValue(AppRegistryValueName, BuildRunCommand(resolvedPath));
        }
        else
        {
            if (key.GetValue(AppRegistryValueName) != null)
                key.DeleteValue(AppRegistryValueName, throwOnMissingValue: false);
        }
    }
}
