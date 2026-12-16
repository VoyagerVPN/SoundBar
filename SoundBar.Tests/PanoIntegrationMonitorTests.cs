// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Pano;

namespace FluentFlyout.Tests;

public sealed class PanoIntegrationMonitorTests
{
    private readonly DateTimeOffset _now = new(new DateTime(2026, 7, 21, 18, 0, 0, DateTimeKind.Local));

    [Fact]
    public async Task RefreshOnceAsync_MarksOnlyCurrentNewScrobbleAsSubmitted()
    {
        FakeLogReader logReader = new();
        FakeProcessGateway process = new() { Running = true };
        PanoIntegrationMonitor monitor = CreateMonitor(process, logReader);
        monitor.SetCurrentTrack("Artist", "Track");
        logReader.Next = new PanoLogReadResult(
            [new PanoLogEvent(PanoLogEventKind.Scrobble, _now, "artist – track")], false);

        await monitor.RefreshOnceAsync();

        Assert.Equal(PanoScrobbleState.Submitted, monitor.CurrentStatus.ScrobbleState);
        Assert.Equal(PanoDetailsCode.Submitted, monitor.CurrentStatus.DetailsCode);
    }

    [Fact]
    public async Task RefreshOnceAsync_IgnoresStaleAndEditedMetadata()
    {
        FakeLogReader logReader = new();
        FakeProcessGateway process = new() { Running = true };
        PanoIntegrationMonitor monitor = CreateMonitor(process, logReader);
        monitor.SetCurrentTrack("Artist", "Track");
        logReader.Next = new PanoLogReadResult(
        [
            new PanoLogEvent(PanoLogEventKind.Scrobble, _now.AddMinutes(-2), "Artist - Track"),
            new PanoLogEvent(PanoLogEventKind.Scrobble, _now, "Edited Artist - Edited Track")
        ], false);

        await monitor.RefreshOnceAsync();

        Assert.Equal(PanoScrobbleState.Waiting, monitor.CurrentStatus.ScrobbleState);
    }

    [Fact]
    public async Task SetCurrentTrack_ClearsSuccessWhenTrackChangesAndRepeats()
    {
        FakeLogReader logReader = new();
        FakeProcessGateway process = new() { Running = true };
        PanoIntegrationMonitor monitor = CreateMonitor(process, logReader);
        monitor.SetCurrentTrack("Artist", "Track");
        logReader.Next = new PanoLogReadResult(
            [new PanoLogEvent(PanoLogEventKind.Scrobble, _now, "Artist - Track")], false);
        await monitor.RefreshOnceAsync();
        Assert.Equal(PanoScrobbleState.Submitted, monitor.CurrentStatus.ScrobbleState);

        monitor.SetCurrentTrack("Other", "Track");
        monitor.SetCurrentTrack("Artist", "Track");

        Assert.Equal(PanoScrobbleState.Waiting, monitor.CurrentStatus.ScrobbleState);
    }

    [Fact]
    public async Task RefreshOnceAsync_ReportsUnavailableLogAndRecentOutOfMemory()
    {
        FakeLogReader logReader = new() { Next = PanoLogReadResult.Unavailable };
        FakeProcessGateway process = new() { Running = true };
        PanoIntegrationMonitor monitor = CreateMonitor(process, logReader);
        await monitor.RefreshOnceAsync();
        Assert.Equal(PanoDetailsCode.LogUnavailable, monitor.CurrentStatus.DetailsCode);

        process.Running = false;
        logReader.Next = new PanoLogReadResult(
            [new PanoLogEvent(PanoLogEventKind.OutOfMemory, _now)], false);
        await monitor.RefreshOnceAsync();
        Assert.Equal(PanoDetailsCode.RecentOutOfMemory, monitor.CurrentStatus.DetailsCode);
    }

    [Fact]
    public async Task RefreshOnceAsync_DoesNotTreatOldOutOfMemoryAsCurrentCrash()
    {
        FakeLogReader logReader = new()
        {
            Next = new PanoLogReadResult(
                [new PanoLogEvent(PanoLogEventKind.OutOfMemory, _now.AddMinutes(-6))], false)
        };
        FakeProcessGateway process = new() { Running = false };
        PanoIntegrationMonitor monitor = CreateMonitor(process, logReader);

        await monitor.RefreshOnceAsync();

        Assert.Equal(PanoDetailsCode.NotRunning, monitor.CurrentStatus.DetailsCode);
    }

    [Fact]
    public async Task RefreshOnceAsync_WhenDisabled_DoesNotReadLogOrProcess()
    {
        FakeLogReader logReader = new();
        FakeProcessGateway process = new();
        PanoIntegrationMonitor monitor = new(
            new FakeLocator("C:\\Pano\\pano-scrobbler.exe"),
            process,
            logReader,
            new FakePendingReader(),
            new FakeChangeSource(),
            () => false,
            () => null,
            new FixedTimeProvider(_now));

        await monitor.RefreshOnceAsync();

        Assert.Equal(PanoDetailsCode.Disabled, monitor.CurrentStatus.DetailsCode);
        Assert.Equal(0, logReader.ReadCount);
        Assert.Equal(0, process.IsRunningCount);
    }

    [Fact]
    public async Task RefreshOnceAsync_ReportsQueuedFailureAndClearsItAfterRetry()
    {
        FakeLogReader logReader = new();
        FakePendingReader pendingReader = new();
        FakeProcessGateway process = new() { Running = true };
        PanoIntegrationMonitor monitor = CreateMonitor(process, logReader, pendingReader);
        monitor.SetCurrentTrack("Artist", "Track");
        logReader.Next = new PanoLogReadResult(
            [new PanoLogEvent(PanoLogEventKind.Scrobble, _now, "Artist - Track")], false);

        await monitor.RefreshOnceAsync();
        Assert.Equal(PanoScrobbleState.Submitted, monitor.CurrentStatus.ScrobbleState);

        pendingReader.Next = PanoPendingReadResult.Pending(
            new PanoPendingScrobble(_now.AddSeconds(2), "Artist - Track", "network error"));
        await monitor.RefreshOnceAsync();
        Assert.Equal(PanoScrobbleState.Queued, monitor.CurrentStatus.ScrobbleState);
        Assert.Equal(PanoDetailsCode.Queued, monitor.CurrentStatus.DetailsCode);
        Assert.True(monitor.CurrentStatus.IsError);
        Assert.False(monitor.CurrentStatus.IsSubmitted);

        pendingReader.Next = PanoPendingReadResult.Unavailable;
        await monitor.RefreshOnceAsync();
        Assert.Equal(PanoScrobbleState.Queued, monitor.CurrentStatus.ScrobbleState);

        pendingReader.Next = PanoPendingReadResult.NotPending;
        await monitor.RefreshOnceAsync();
        Assert.Equal(PanoScrobbleState.Submitted, monitor.CurrentStatus.ScrobbleState);
        Assert.False(monitor.CurrentStatus.IsError);
        Assert.True(monitor.CurrentStatus.IsSubmitted);
    }

    [Fact]
    public async Task StartAsync_RefreshesImmediatelyWhenChangeSourceSignals()
    {
        FakeLogReader logReader = new();
        FakeProcessGateway process = new() { Running = true };
        FakeChangeSource changeSource = new();
        PanoIntegrationMonitor monitor = CreateMonitor(process, logReader, changeSource: changeSource);
        monitor.SetCurrentTrack("Artist", "Track");

        TaskCompletionSource<PanoStatusSnapshot> submitted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.StatusChanged += (_, snapshot) =>
        {
            if (snapshot.ScrobbleState == PanoScrobbleState.Submitted)
                submitted.TrySetResult(snapshot);
        };

        await monitor.StartAsync();
        await WaitUntilAsync(() => logReader.ReadCount > 0);
        logReader.Next = new PanoLogReadResult(
            [new PanoLogEvent(PanoLogEventKind.Scrobble, _now, "Artist - Track")], false);

        changeSource.RaiseChanged();

        PanoStatusSnapshot snapshot = await submitted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(PanoDetailsCode.Submitted, snapshot.DetailsCode);
        await monitor.DisposeAsync();
        Assert.True(changeSource.Disposed);
    }

    [Fact]
    public async Task StartAsync_ReconcilesScrobbleWhenFileChangeSignalIsMissed()
    {
        FakeLogReader logReader = new();
        FakeProcessGateway process = new() { Running = true };
        PanoIntegrationMonitor monitor = new(
            new FakeLocator("C:\\Pano\\pano-scrobbler.exe"),
            process,
            logReader,
            new FakePendingReader(),
            new FakeChangeSource(),
            () => true,
            () => null);
        monitor.SetCurrentTrack("Artist", "Track");

        TaskCompletionSource<PanoStatusSnapshot> submitted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.StatusChanged += (_, snapshot) =>
        {
            if (snapshot.ScrobbleState == PanoScrobbleState.Submitted)
                submitted.TrySetResult(snapshot);
        };

        await monitor.StartAsync();
        try
        {
            await WaitUntilAsync(() => logReader.ReadCount > 0);
            logReader.Next = new PanoLogReadResult(
                [new PanoLogEvent(PanoLogEventKind.Scrobble, DateTimeOffset.Now, "Artist - Track")], false);

            PanoStatusSnapshot snapshot = await submitted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(PanoDetailsCode.Submitted, snapshot.DetailsCode);
        }
        finally
        {
            await monitor.DisposeAsync();
        }
    }

    [Fact]
    public async Task StartAsync_DoesNotReadAgainWithoutSignal()
    {
        FakeLogReader logReader = new();
        FakeProcessGateway process = new() { Running = true };
        PanoIntegrationMonitor monitor = CreateMonitor(process, logReader);

        await monitor.StartAsync();
        await WaitUntilAsync(() => logReader.ReadCount > 0);
        int readsAfterInitialRefresh = logReader.ReadCount;

        await Task.Delay(150);

        Assert.Equal(readsAfterInitialRefresh, logReader.ReadCount);
        await monitor.DisposeAsync();
    }

    [Fact]
    public async Task OpenOrFocusAsync_StartsWithoutArgumentsAndWaitsForProcess()
    {
        FakeLogReader logReader = new();
        FakeProcessGateway process = new() { StartMakesRunning = true };
        PanoIntegrationMonitor monitor = CreateMonitor(process, logReader);

        PanoLaunchResult result = await monitor.OpenOrFocusAsync();

        Assert.True(result.Success);
        Assert.Equal("C:\\Pano\\pano-scrobbler.exe", process.StartedPath);
    }

    private PanoIntegrationMonitor CreateMonitor(
        FakeProcessGateway process,
        FakeLogReader logReader,
        FakePendingReader? pendingReader = null,
        FakeChangeSource? changeSource = null)
    {
        return new PanoIntegrationMonitor(
            new FakeLocator("C:\\Pano\\pano-scrobbler.exe"),
            process,
            logReader,
            pendingReader ?? new FakePendingReader(),
            changeSource ?? new FakeChangeSource(),
            () => true,
            () => null,
            new FixedTimeProvider(_now),
            TimeSpan.FromHours(1));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(2));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    private sealed class FakeLocator(string? path) : IPanoInstallationLocator
    {
        public string? Locate(string? configuredPath) => path;
        public void Invalidate() { }
    }

    private sealed class FakeProcessGateway : IPanoProcessGateway
    {
        public bool Running { get; set; }
        public bool StartMakesRunning { get; set; }
        public string? StartedPath { get; private set; }
        public int IsRunningCount { get; private set; }
        public bool IsRunning()
        {
            IsRunningCount++;
            return Running;
        }
        public string? TryGetRunningExecutablePath() => null;
        public void Start(string executablePath)
        {
            StartedPath = executablePath;
            Running = StartMakesRunning;
        }
    }

    private sealed class FakeLogReader : IPanoLogReader
    {
        public PanoLogReadResult Next { get; set; } = PanoLogReadResult.Empty;
        public int ReadCount { get; private set; }
        public PanoLogReadResult ReadNewEvents()
        {
            ReadCount++;
            PanoLogReadResult result = Next;
            Next = PanoLogReadResult.Empty;
            return result;
        }
    }

    private sealed class FakePendingReader : IPanoPendingScrobbleReader
    {
        public PanoPendingReadResult Next { get; set; } = PanoPendingReadResult.NotPending;
        public int ReadCount { get; private set; }

        public PanoPendingReadResult Read(PanoLogEvent scrobbleAttempt)
        {
            ReadCount++;
            return Next;
        }
    }

    private sealed class FakeChangeSource : IPanoChangeSource
    {
        public event EventHandler? Changed;
        public bool Started { get; private set; }
        public bool Disposed { get; private set; }

        public void Start() => Started = true;
        public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    }
}
