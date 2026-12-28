// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;

namespace FluentFlyout.Classes.Pano;

/// <summary>
/// Tracks the pano-scrobbler process using a cached OS Process handle and Exited notifications
/// instead of taking a full Windows process snapshot on every reconciliation tick.
/// </summary>
internal sealed class PanoProcessGateway : IPanoProcessGateway, IPanoProcessLifecycle
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private const string ProcessName = "pano-scrobbler";
    private static readonly TimeSpan NotRunningProbeInterval = TimeSpan.FromSeconds(10);

    private readonly object _sync = new();
    private Process? _cachedProcess;
    private DateTimeOffset _nextNotRunningProbeUtc = DateTimeOffset.MinValue;
    private bool _disposed;

    public event EventHandler? ProcessExited;

    public bool IsRunning()
    {
        lock (_sync)
        {
            if (_disposed)
                return false;

            if (_cachedProcess != null)
            {
                try
                {
                    if (!_cachedProcess.HasExited)
                        return true;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Process handle is no longer valid; fall through to re-check once.
                }

                DisposeCachedProcessLocked();
                _nextNotRunningProbeUtc = DateTimeOffset.MinValue;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (now < _nextNotRunningProbeUtc)
                return false;

            Process[] processes = Process.GetProcessesByName(ProcessName);
            if (processes.Length == 0)
            {
                _nextNotRunningProbeUtc = now + NotRunningProbeInterval;
                return false;
            }

            // Cache the first live handle and dispose any additional duplicates.
            Process? chosen = null;
            for (int i = 0; i < processes.Length; i++)
            {
                Process candidate = processes[i];
                if (chosen == null)
                {
                    try
                    {
                        if (!candidate.HasExited)
                        {
                            candidate.EnableRaisingEvents = true;
                            candidate.Exited += OnCachedProcessExited;
                            chosen = candidate;
                            continue;
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                        // Process exited mid-race or cannot raise events; fall back to keeping handle if still alive.
                    }
                }

                candidate.Dispose();
            }

            if (chosen != null)
            {
                _cachedProcess = chosen;
                _nextNotRunningProbeUtc = DateTimeOffset.MinValue;
                return true;
            }

            _nextNotRunningProbeUtc = now + NotRunningProbeInterval;
            return false;
        }
    }

    public string? TryGetRunningExecutablePath()
    {
        lock (_sync)
        {
            if (!_disposed && _cachedProcess != null)
            {
                try
                {
                    if (!_cachedProcess.HasExited)
                    {
                        string? cachedPath = _cachedProcess.MainModule?.FileName;
                        if (PanoInstallationLocator.IsValidExecutable(cachedPath))
                            return cachedPath;
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    Logger.Debug(ex, "Could not read executable path from cached Pano process");
                }
            }
        }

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
        ResetNotRunningBackoff();
        Process.Start(new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = true
        });
    }

    public void ResetNotRunningBackoff()
    {
        lock (_sync)
        {
            _nextNotRunningProbeUtc = DateTimeOffset.MinValue;
        }
    }

    private void OnCachedProcessExited(object? sender, EventArgs e)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_cachedProcess, sender))
                DisposeCachedProcessLocked();

            _nextNotRunningProbeUtc = DateTimeOffset.MinValue;
        }

        ProcessExited?.Invoke(this, EventArgs.Empty);
    }

    private void DisposeCachedProcessLocked()
    {
        if (_cachedProcess == null)
            return;

        Process old = _cachedProcess;
        _cachedProcess = null;
        try
        {
            old.Exited -= OnCachedProcessExited;
        }
        catch { }

        old.Dispose();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            DisposeCachedProcessLocked();
        }
    }
}
