// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Pano;
using System.IO;

namespace SoundBar.Tests;

public class PanoUpgradesTests
{
    [Fact]
    public void LogTailReader_ParsesPreprocessMetadataAndScrobble()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "soundbar-pano-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string logFile = Path.Combine(tempDir, "pano-scrobbler-0-0.log");
            File.WriteAllText(logFile,
                "[2026-12-16T15:28:25] Info: preprocessMetadata Король и Шут - Мария\n" +
                "[2026-12-16T15:30:25] Info: scrobble Король и шут - Мария (Edited)\n");

            var reader = new PanoLogTailReader(tempDir);
            var result = reader.ReadNewEvents();

            Assert.False(result.IsUnavailable);
            Assert.Equal(2, result.Events.Count);
            Assert.Equal(PanoLogEventKind.PreprocessMetadata, result.Events[0].Kind);
            Assert.Equal("Король и Шут - Мария", result.Events[0].Track);
            Assert.Equal(PanoLogEventKind.Scrobble, result.Events[1].Kind);
            Assert.Equal("Король и шут - Мария (Edited)", result.Events[1].Track);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Monitor_LinksEditedScrobbleViaPreprocessMetadata()
    {
        var now = new DateTimeOffset(2026, 12, 16, 15, 30, 0, TimeSpan.FromHours(3));
        var events = new[]
        {
            new PanoLogEvent(PanoLogEventKind.PreprocessMetadata, now.AddSeconds(1), "Artist Raw - Track (Remastered)"),
            new PanoLogEvent(PanoLogEventKind.Scrobble, now.AddSeconds(30), "Artist Clean - Track")
        };

        var monitor = new PanoIntegrationMonitor(
            new FakeLocator("C:\\Pano\\pano-scrobbler.exe"),
            new FakeProcessGateway(isRunning: true),
            new FakeLogReader(events),
            new FakePendingReader(PanoPendingReadResult.NotPending),
            new FakeChangeSource(),
            () => true,
            () => null,
            new FixedTimeProvider(now));

        monitor.SetCurrentTrack("Artist Raw", "Track (Remastered)");
        await monitor.RefreshOnceAsync();

        Assert.Equal(PanoScrobbleState.Submitted, monitor.CurrentStatus.ScrobbleState);
    }

    [Fact]
    public void PendingReader_CorruptDatabaseReturnsUnavailableInsteadOfThrowing()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "soundbar-bad-db-" + Guid.NewGuid().ToString("N") + ".db");
        File.WriteAllText(tempFile, "not a sqlite database");
        try
        {
            var reader = new PanoPendingScrobbleReader(tempFile);
            var attempt = new PanoLogEvent(PanoLogEventKind.Scrobble, DateTimeOffset.Now, "Artist - Title");

            var result = reader.Read(attempt);

            Assert.Equal(PanoPendingReadState.Unavailable, result.State);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void VisualState_MapsAllFourStatesCorrectly()
    {
        var notInstalled = PanoIconVisualState.From(new PanoStatusSnapshot(
            PanoAvailability.NotInstalled, PanoScrobbleState.None, null, PanoDetailsCode.NotInstalled, null));
        Assert.Equal(PanoIconVisualKind.Dimmed, notInstalled.Kind);
        Assert.True(notInstalled.IconOpacity < 0.5);
        Assert.False(notInstalled.ShowSuccessCheck);
        Assert.False(notInstalled.ShowErrorCross);

        var waiting = PanoIconVisualState.From(new PanoStatusSnapshot(
            PanoAvailability.Running, PanoScrobbleState.Waiting, null, PanoDetailsCode.Waiting, null));
        Assert.Equal(PanoIconVisualKind.Waiting, waiting.Kind);
        Assert.True(waiting.IconOpacity >= 0.85);
        Assert.False(waiting.ShowSuccessCheck);
        Assert.False(waiting.ShowErrorCross);

        var submitted = PanoIconVisualState.From(new PanoStatusSnapshot(
            PanoAvailability.Running, PanoScrobbleState.Submitted, DateTimeOffset.Now, PanoDetailsCode.Submitted, null));
        Assert.Equal(PanoIconVisualKind.Submitted, submitted.Kind);
        Assert.Equal(1.0, submitted.IconOpacity);
        Assert.True(submitted.ShowSuccessCheck);
        Assert.False(submitted.ShowErrorCross);

        var queuedError = PanoIconVisualState.From(new PanoStatusSnapshot(
            PanoAvailability.Running, PanoScrobbleState.Queued, DateTimeOffset.Now, PanoDetailsCode.Queued, null));
        Assert.Equal(PanoIconVisualKind.Error, queuedError.Kind);
        Assert.False(queuedError.ShowSuccessCheck);
        Assert.True(queuedError.ShowErrorCross);
    }

    private sealed class FakeLocator(string? path) : IPanoInstallationLocator
    {
        public string? Locate(string? configuredPath) => path;
        public void Invalidate() { }
    }

    private sealed class FakeProcessGateway(bool isRunning) : IPanoProcessGateway
    {
        public bool IsRunning() => isRunning;
        public string? TryGetRunningExecutablePath() => null;
        public void Start(string executablePath) { }
    }

    private sealed class FakeLogReader(IReadOnlyList<PanoLogEvent> events) : IPanoLogReader
    {
        private bool _consumed;
        public PanoLogReadResult ReadNewEvents()
        {
            if (_consumed) return PanoLogReadResult.Empty;
            _consumed = true;
            return new PanoLogReadResult(events, false);
        }
    }

    private sealed class FakePendingReader(PanoPendingReadResult result) : IPanoPendingScrobbleReader
    {
        public PanoPendingReadResult Read(PanoLogEvent scrobbleAttempt) => result;
    }

    private sealed class FakeChangeSource : IPanoChangeSource
    {
        public event EventHandler? Changed { add { } remove { } }
        public void Start() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("Test", now.Offset, "Test", "Test");
    }
}
