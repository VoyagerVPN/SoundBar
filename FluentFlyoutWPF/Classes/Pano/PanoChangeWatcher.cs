// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace FluentFlyout.Classes.Pano;

internal sealed class PanoChangeWatcher : IPanoChangeSource
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static readonly TimeSpan WarningInterval = TimeSpan.FromMinutes(1);

    private readonly string _logsDirectory;
    private readonly string _databaseDirectory;
    private readonly TimeProvider _timeProvider;
    private readonly object _lifecycleLock = new();
    private FileSystemWatcher? _logWatcher;
    private FileSystemWatcher? _databaseWatcher;
    private DateTimeOffset _lastWarningAt = DateTimeOffset.MinValue;
    private bool _disposed;

    public PanoChangeWatcher(string? panoDataRoot = null, TimeProvider? timeProvider = null)
    {
        string dataRoot = panoDataRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "pano-scrobbler");
        _logsDirectory = Path.Combine(dataRoot, "logs");
        _databaseDirectory = Path.Combine(dataRoot, "data");
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public event EventHandler? Changed;

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;

            _logWatcher = EnsureWatcher(
                _logWatcher,
                _logsDirectory,
                "pano-scrobbler-*.log");
            _databaseWatcher = EnsureWatcher(
                _databaseWatcher,
                _databaseDirectory,
                "panodb.db*");
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_lifecycleLock)
        {
            _disposed = true;
            DisposeWatcher(ref _logWatcher);
            DisposeWatcher(ref _databaseWatcher);
        }

        return ValueTask.CompletedTask;
    }

    private void Watcher_Changed(object sender, FileSystemEventArgs e)
    {
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Watcher_Renamed(object sender, RenamedEventArgs e)
    {
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Watcher_Error(object sender, ErrorEventArgs e)
    {
        lock (_lifecycleLock)
        {
            LogWarningThrottled(e.GetException(), "Pano filesystem watcher failed; it will be recreated");
            if (ReferenceEquals(sender, _logWatcher))
                DisposeWatcher(ref _logWatcher);
            if (ReferenceEquals(sender, _databaseWatcher))
                DisposeWatcher(ref _databaseWatcher);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private FileSystemWatcher? EnsureWatcher(
        FileSystemWatcher? watcher,
        string directory,
        string filter)
    {
        if (watcher != null && Directory.Exists(directory))
            return watcher;

        if (watcher != null)
            DisposeWatcher(ref watcher);

        if (!Directory.Exists(directory))
            return null;

        try
        {
            FileSystemWatcher newWatcher = new(directory, filter)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 4096
            };

            newWatcher.Changed += Watcher_Changed;
            newWatcher.Created += Watcher_Changed;
            newWatcher.Deleted += Watcher_Changed;
            newWatcher.Renamed += Watcher_Renamed;
            newWatcher.Error += Watcher_Error;
            newWatcher.EnableRaisingEvents = true;
            return newWatcher;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogWarningThrottled(ex, $"Could not watch Pano directory: {directory}");
            return null;
        }
    }

    private void DisposeWatcher(ref FileSystemWatcher? watcherField)
    {
        if (watcherField == null)
            return;

        FileSystemWatcher watcher = watcherField;
        watcherField = null;
        try
        {
            watcher.EnableRaisingEvents = false;
            watcher.Changed -= Watcher_Changed;
            watcher.Created -= Watcher_Changed;
            watcher.Deleted -= Watcher_Changed;
            watcher.Renamed -= Watcher_Renamed;
            watcher.Error -= Watcher_Error;
        }
        catch (ObjectDisposedException)
        {
            // Watcher уже остановлен операционной системой.
        }
        finally
        {
            watcher.Dispose();
        }
    }

    private void LogWarningThrottled(Exception exception, string message)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (now - _lastWarningAt < WarningInterval)
            return;

        _lastWarningAt = now;
        Logger.Warn(exception, message);
    }
}
