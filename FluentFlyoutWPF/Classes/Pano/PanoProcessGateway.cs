// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;

namespace FluentFlyout.Classes.Pano;

internal sealed class PanoProcessGateway : IPanoProcessGateway
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private const string ProcessName = "pano-scrobbler";

    public bool IsRunning()
    {
        using ProcessCollection processes = new(Process.GetProcessesByName(ProcessName));
        return processes.Any();
    }

    public string? TryGetRunningExecutablePath()
    {
        foreach (Process process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                try
                {
                    string? path = process.MainModule?.FileName;
                    if (PanoInstallationLocator.IsValidExecutable(path))
                        return path;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    Logger.Debug(ex, "Could not read executable path from a running Pano process");
                }
            }
        }

        return null;
    }

    public void Start(string executablePath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = true
        });
    }

    private sealed class ProcessCollection : IDisposable
    {
        private readonly Process[] _processes;

        public ProcessCollection(Process[] processes)
        {
            _processes = processes;
        }

        public bool Any() => _processes.Length > 0;

        public void Dispose()
        {
            foreach (Process process in _processes)
                process.Dispose();
        }
    }
}
