// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Threading.Channels;

namespace FluentFlyout.Classes.Pano;

internal sealed class PanoIntegrationMonitor : IPanoTrackContextTarget, IAsyncDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static readonly TimeSpan DefaultReconciliationInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ActiveWaitingReconciliationInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan DisabledReconciliationInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ChangeDebounceInterval = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan RecentOutOfMemoryWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LogTimestampTolerance = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PreprocessLinkWindow = TimeSpan.FromMinutes(10);
    private const int RecentScrobbleBufferCapacity = 15;
    private static readonly TimeSpan[] LaunchBackoff =
    [
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2)
    ];

    private readonly IPanoInstallationLocator _installationLocator;
    private readonly IPanoProcessGateway _processGateway;
    private readonly IPanoLogReader _logReader;
    private readonly IPanoPendingScrobbleReader _pendingReader;
    private readonly IPanoChangeSource _changeSource;
    private readonly Func<bool> _isEnabled;
    private readonly Func<string?> _configuredPath;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _reconciliationInterval;
    private readonly Channel<bool> _refreshRequests = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.DropWrite
    });
    private readonly object _stateLock = new();
    private CancellationTokenSource? _cancellation;
    private Task? _monitorTask;
    private PanoTrackContext? _currentTrack;
    private PanoStatusSnapshot _currentStatus = PanoStatusSnapshot.Disabled;
    private PanoLogEvent? _lastOutOfMemory;
    private PanoLogEvent? _lastPreprocessed;
    private PanoLogEvent? _matchingScrobble;
    private PanoPendingScrobble? _matchingPending;
    private readonly LinkedList<(PanoLogEvent Scrobble, string? PreprocessedTrack)> _recentScrobbles = new();
    private DateTimeOffset _lastReadWarningAt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastDatabaseWarningAt = DateTimeOffset.MinValue;

    public PanoIntegrationMonitor(
        IPanoInstallationLocator installationLocator,
        IPanoProcessGateway processGateway,
        IPanoLogReader logReader,
        IPanoPendingScrobbleReader pendingReader,
        IPanoChangeSource changeSource,
        Func<bool> isEnabled,
        Func<string?> configuredPath,
        TimeProvider? timeProvider = null,
        TimeSpan? reconciliationInterval = null)
    {
        _installationLocator = installationLocator;
        _processGateway = processGateway;
        _logReader = logReader;
        _pendingReader = pendingReader;
        _changeSource = changeSource;
        _isEnabled = isEnabled;
        _configuredPath = configuredPath;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _reconciliationInterval = reconciliationInterval ?? DefaultReconciliationInterval;
    }

    public event EventHandler<PanoStatusSnapshot>? StatusChanged;

    public PanoStatusSnapshot CurrentStatus
    {
        get
        {
            lock (_stateLock)
                return _currentStatus;
        }
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_stateLock)
        {
            if (_monitorTask != null)
                return Task.CompletedTask;

            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _changeSource.Changed += ChangeSource_Changed;
            if (_processGateway is IPanoProcessLifecycle processLifecycle)
                processLifecycle.ProcessExited += ProcessLifecycle_Exited;
            _monitorTask = Task.Run(() => RunAsync(_cancellation.Token), CancellationToken.None);
        }

        return Task.CompletedTask;
    }

    public void SetCurrentTrack(string? artist, string? title)
    {
        string cleanArtist = artist?.Trim() ?? string.Empty;
        string cleanTitle = title?.Trim() ?? string.Empty;
        PanoTrackContext? newTrack = string.IsNullOrEmpty(cleanArtist) || string.IsNullOrEmpty(cleanTitle)
            ? null
            : new PanoTrackContext(cleanArtist, cleanTitle, _timeProvider.GetLocalNow());

        lock (_stateLock)
        {
            if (TracksEqual(_currentTrack, newTrack))
                return;

            _currentTrack = newTrack;
            _matchingScrobble = null;
            _matchingPending = null;

            if (newTrack != null)
            {
                string normalizedCurrent = PanoLogTailReader.NormalizeTrack($"{newTrack.Artist} - {newTrack.Title}");
                for (var node = _recentScrobbles.Last; node != null; node = node.Previous)
                {
                    var (scrobble, preprocessed) = node.Value;
                    if (scrobble.Timestamp < newTrack.ObservedAt.Subtract(LogTimestampTolerance))
                        break;

                    if (MatchesTrack(normalizedCurrent, scrobble.Track, preprocessed))
                    {
                        _matchingScrobble = scrobble;
                        _recentScrobbles.Remove(node);
                        break;
                    }
                }
            }
        }

        Publish(BuildTrackChangedSnapshot());
        RequestRefresh();
    }

    public void InvalidateInstallation()
    {
        _installationLocator.Invalidate();
        RequestRefresh();
    }

    internal void RequestRefresh() => _refreshRequests.Writer.TryWrite(true);

    public async Task<PanoLaunchResult> OpenOrFocusAsync(CancellationToken cancellationToken = default)
    {
        string? executablePath;
        try
        {
            executablePath = _installationLocator.Locate(_configuredPath());
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to locate Pano Scrobbler executable");
            Publish(BuildUnavailableSnapshot(PanoDetailsCode.LaunchFailed));
            return new PanoLaunchResult(false, PanoDetailsCode.LaunchFailed, ex.Message);
        }

        if (executablePath == null)
        {
            Publish(BuildUnavailableSnapshot(PanoDetailsCode.NotInstalled, PanoAvailability.NotInstalled));
            return new PanoLaunchResult(false, PanoDetailsCode.NotInstalled);
        }

        bool wasRunning = SafeIsRunning();
        Publish(BuildUnavailableSnapshot(PanoDetailsCode.Starting, PanoAvailability.Starting));

        try
        {
            // Pano сам передаёт focus-existing через IPC при запуске второго экземпляра.
            _processGateway.Start(executablePath);
            if (wasRunning)
            {
                RequestRefresh();
                return new PanoLaunchResult(true, PanoDetailsCode.Running);
            }

            foreach (TimeSpan delay in LaunchBackoff)
            {
                await Task.Delay(delay, _timeProvider, cancellationToken);
                if (SafeIsRunning())
                {
                    Publish(BuildRunningSnapshot(PanoAvailability.Running));
                    RequestRefresh();
                    return new PanoLaunchResult(true, PanoDetailsCode.Running);
                }
            }

            Publish(BuildUnavailableSnapshot(PanoDetailsCode.LaunchFailed));
            return new PanoLaunchResult(false, PanoDetailsCode.LaunchFailed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to start or focus Pano Scrobbler");
            Publish(BuildUnavailableSnapshot(PanoDetailsCode.LaunchFailed));
            return new PanoLaunchResult(false, PanoDetailsCode.LaunchFailed, ex.Message);
        }
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? cancellation;
        Task? monitorTask;
        lock (_stateLock)
        {
            cancellation = _cancellation;
            monitorTask = _monitorTask;
            _cancellation = null;
            _monitorTask = null;
            _changeSource.Changed -= ChangeSource_Changed;
            if (_processGateway is IPanoProcessLifecycle processLifecycle)
                processLifecycle.ProcessExited -= ProcessLifecycle_Exited;
        }

        try
        {
            if (cancellation != null)
            {
                cancellation.Cancel();
                if (monitorTask != null)
                    await monitorTask;
            }
        }
        catch (OperationCanceledException)
        {
            // Ожидаемое завершение фонового цикла.
        }
        finally
        {
            cancellation?.Dispose();
            await _changeSource.DisposeAsync();
            if (_processGateway is IPanoProcessLifecycle processLifecycle)
                processLifecycle.Dispose();
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(_reconciliationInterval, _timeProvider);
        Task reconciliationTask = QueueReconciliationAsync(timer, cancellationToken);
        RequestRefresh();

        try
        {
            while (await _refreshRequests.Reader.WaitToReadAsync(cancellationToken))
            {
                await Task.Delay(ChangeDebounceInterval, _timeProvider, cancellationToken);
                while (_refreshRequests.Reader.TryRead(out _))
                {
                }

                await RefreshSafelyAsync();
            }
        }
        finally
        {
            try
            {
                await reconciliationTask;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Ожидаемое завершение страхующей сверки.
            }
        }
    }

    private async Task QueueReconciliationAsync(PeriodicTimer timer, CancellationToken cancellationToken)
    {
        bool useAdaptive = _reconciliationInterval == DefaultReconciliationInterval;
        if (!useAdaptive)
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
                RequestRefresh();
            return;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            TimeSpan delay;
            if (!_isEnabled())
            {
                delay = DisabledReconciliationInterval;
            }
            else
            {
                lock (_stateLock)
                {
                    bool waitingForScrobble = _currentTrack != null && _matchingScrobble == null;
                    delay = waitingForScrobble ? ActiveWaitingReconciliationInterval : _reconciliationInterval;
                }
            }

            await Task.Delay(delay, _timeProvider, cancellationToken);
            RequestRefresh();
        }
    }

    private async Task RefreshSafelyAsync()
    {
        try
        {
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unexpected failure in the Pano integration monitor");
            Publish(BuildUnavailableSnapshot(PanoDetailsCode.LogUnavailable));
        }
    }

    internal Task RefreshOnceAsync() => RefreshAsync();

    private Task RefreshAsync()
    {
        if (!_isEnabled())
        {
            Publish(PanoStatusSnapshot.Disabled);
            return Task.CompletedTask;
        }

        _changeSource.Start();

        string? executablePath;
        try
        {
            executablePath = _installationLocator.Locate(_configuredPath());
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to locate Pano Scrobbler executable");
            Publish(BuildUnavailableSnapshot(PanoDetailsCode.NotInstalled, PanoAvailability.NotInstalled));
            return Task.CompletedTask;
        }

        bool isRunning = SafeIsRunning();
        PanoLogReadResult logResult = _logReader.ReadNewEvents();
        ConsumeLogEvents(logResult.Events);
        RefreshPendingStatus();

        if (logResult.IsUnavailable)
        {
            LogReadWarningThrottled();
            Publish(BuildUnavailableSnapshot(PanoDetailsCode.LogUnavailable));
            return Task.CompletedTask;
        }

        if (!isRunning)
        {
            PanoDetailsCode details = IsRecentOutOfMemory()
                ? PanoDetailsCode.RecentOutOfMemory
                : executablePath == null ? PanoDetailsCode.NotInstalled : PanoDetailsCode.NotRunning;
            PanoAvailability availability = executablePath == null
                ? PanoAvailability.NotInstalled
                : PanoAvailability.NotRunning;
            Publish(BuildUnavailableSnapshot(details, availability));
            return Task.CompletedTask;
        }

        Publish(BuildRunningSnapshot(PanoAvailability.Running));
        return Task.CompletedTask;
    }

    private void ConsumeLogEvents(IReadOnlyList<PanoLogEvent> events)
    {
        foreach (PanoLogEvent logEvent in events)
        {
            if (logEvent.Kind == PanoLogEventKind.OutOfMemory)
            {
                _lastOutOfMemory = logEvent;
                continue;
            }

            if (logEvent.Kind == PanoLogEventKind.PreprocessMetadata)
            {
                _lastPreprocessed = logEvent;
                continue;
            }

            if (logEvent.Track == null)
                continue;

            string? linkedPreprocessed = _lastPreprocessed != null
                && !string.IsNullOrWhiteSpace(_lastPreprocessed.Track)
                && logEvent.Timestamp >= _lastPreprocessed.Timestamp
                && logEvent.Timestamp - _lastPreprocessed.Timestamp <= PreprocessLinkWindow
                ? _lastPreprocessed.Track
                : null;

            bool matched = false;
            lock (_stateLock)
            {
                if (_currentTrack != null
                    && logEvent.Timestamp >= _currentTrack.ObservedAt.Subtract(LogTimestampTolerance))
                {
                    string currentTrack = PanoLogTailReader.NormalizeTrack($"{_currentTrack.Artist} - {_currentTrack.Title}");
                    if (MatchesTrack(currentTrack, logEvent.Track, linkedPreprocessed))
                    {
                        _matchingScrobble = logEvent;
                        _matchingPending = null;
                        matched = true;
                    }
                }

                if (!matched)
                {
                    _recentScrobbles.AddLast((logEvent, linkedPreprocessed));
                    while (_recentScrobbles.Count > RecentScrobbleBufferCapacity)
                        _recentScrobbles.RemoveFirst();
                }
            }
        }
    }

    private static bool MatchesTrack(string normalizedCurrent, string? scrobbledTrack, string? preprocessedTrack)
    {
        if (!string.IsNullOrWhiteSpace(scrobbledTrack)
            && string.Equals(normalizedCurrent, PanoLogTailReader.NormalizeTrack(scrobbledTrack), StringComparison.Ordinal))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(preprocessedTrack)
            && string.Equals(normalizedCurrent, PanoLogTailReader.NormalizeTrack(preprocessedTrack), StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private void RefreshPendingStatus()
    {
        PanoLogEvent? scrobbleAttempt;
        lock (_stateLock)
            scrobbleAttempt = _matchingScrobble;

        if (scrobbleAttempt == null)
            return;

        PanoPendingReadResult result = _pendingReader.Read(scrobbleAttempt);
        lock (_stateLock)
        {
            if (_matchingScrobble != scrobbleAttempt)
                return;

            if (result.State == PanoPendingReadState.Pending)
                _matchingPending = result.PendingScrobble;
            else if (result.State == PanoPendingReadState.NotPending)
                _matchingPending = null;
        }

        if (result.State == PanoPendingReadState.Unavailable)
            LogDatabaseWarningThrottled();
    }

    private PanoStatusSnapshot BuildTrackChangedSnapshot()
    {
        PanoStatusSnapshot current;
        PanoTrackContext? track;
        lock (_stateLock)
        {
            current = _currentStatus;
            track = _currentTrack;
        }

        if (current.Availability == PanoAvailability.Running)
            return BuildRunningSnapshot(PanoAvailability.Running);

        return current with
        {
            ScrobbleState = PanoScrobbleState.None,
            EventAt = null,
            CurrentTrack = track,
            PanoTrack = null
        };
    }

    private PanoStatusSnapshot BuildRunningSnapshot(PanoAvailability availability)
    {
        PanoTrackContext? track;
        PanoLogEvent? matchingScrobble;
        PanoPendingScrobble? matchingPending;
        lock (_stateLock)
        {
            track = _currentTrack;
            matchingScrobble = _matchingScrobble;
            matchingPending = _matchingPending;
        }

        if (track == null)
        {
            return new PanoStatusSnapshot(
                availability,
                PanoScrobbleState.None,
                null,
                PanoDetailsCode.Running,
                null);
        }

        if (matchingScrobble != null && matchingPending != null)
        {
            return new PanoStatusSnapshot(
                availability,
                PanoScrobbleState.Queued,
                matchingPending.FailedAt,
                PanoDetailsCode.Queued,
                track,
                matchingPending.Track);
        }

        if (matchingScrobble != null)
        {
            return new PanoStatusSnapshot(
                availability,
                PanoScrobbleState.Submitted,
                matchingScrobble.Timestamp,
                PanoDetailsCode.Submitted,
                track,
                matchingScrobble.Track);
        }

        return new PanoStatusSnapshot(
            availability,
            PanoScrobbleState.Waiting,
            null,
            PanoDetailsCode.Waiting,
            track);
    }

    private PanoStatusSnapshot BuildUnavailableSnapshot(
        PanoDetailsCode detailsCode,
        PanoAvailability availability = PanoAvailability.Unavailable)
    {
        PanoTrackContext? track;
        lock (_stateLock)
            track = _currentTrack;

        return new PanoStatusSnapshot(
            availability,
            PanoScrobbleState.None,
            detailsCode == PanoDetailsCode.RecentOutOfMemory ? _lastOutOfMemory?.Timestamp : null,
            detailsCode,
            track);
    }

    private void Publish(PanoStatusSnapshot snapshot)
    {
        EventHandler<PanoStatusSnapshot>? handler;
        lock (_stateLock)
        {
            if (_currentStatus == snapshot)
                return;
            _currentStatus = snapshot;
            handler = StatusChanged;
        }

        Logger.Info(
            "Pano status changed: availability={0}, state={1}, details={2}, hasTrack={3}",
            snapshot.Availability,
            snapshot.ScrobbleState,
            snapshot.DetailsCode,
            snapshot.CurrentTrack != null);

        try
        {
            handler?.Invoke(this, snapshot);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "A Pano status subscriber failed");
        }
    }

    private bool SafeIsRunning()
    {
        try
        {
            return _processGateway.IsRunning();
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Failed to query Pano Scrobbler process state");
            return false;
        }
    }

    private bool IsRecentOutOfMemory()
    {
        return _lastOutOfMemory != null
            && _timeProvider.GetLocalNow() - _lastOutOfMemory.Timestamp <= RecentOutOfMemoryWindow;
    }

    private void LogReadWarningThrottled()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (now - _lastReadWarningAt < TimeSpan.FromMinutes(1))
            return;

        _lastReadWarningAt = now;
        Logger.Warn("Pano log is temporarily unavailable; status changed to Unavailable");
    }

    private void LogDatabaseWarningThrottled()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (now - _lastDatabaseWarningAt < TimeSpan.FromMinutes(1))
            return;

        _lastDatabaseWarningAt = now;
        Logger.Warn("Pano pending-scrobble database is temporarily unavailable");
    }

    private void ChangeSource_Changed(object? sender, EventArgs e)
    {
        if (_processGateway is IPanoProcessLifecycle processLifecycle)
            processLifecycle.ResetNotRunningBackoff();

        RequestRefresh();
    }

    private void ProcessLifecycle_Exited(object? sender, EventArgs e) => RequestRefresh();

    private static bool TracksEqual(PanoTrackContext? left, PanoTrackContext? right)
    {
        if (left == null || right == null)
            return left == right;

        return string.Equals(
            PanoLogTailReader.NormalizeTrack($"{left.Artist} - {left.Title}"),
            PanoLogTailReader.NormalizeTrack($"{right.Artist} - {right.Title}"),
            StringComparison.Ordinal);
    }
}
