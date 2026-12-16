// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Pano;
using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text;

namespace FluentFlyout.Tests;

public sealed class PanoIntegrationPipelineTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        $"FluentFlyout-PanoPipeline-{Guid.NewGuid():N}");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(_root, "logs"));
        Directory.CreateDirectory(Path.Combine(_root, "data"));
        return Task.CompletedTask;
    }

    [Fact]
    public async Task FilesystemEvents_PublishSubmittedThenQueuedSnapshots()
    {
        string logPath = Path.Combine(_root, "logs", "pano-scrobbler-0-0.log");
        File.WriteAllText(logPath, ServiceLine(DateTimeOffset.Now), Encoding.UTF8);
        string databasePath = CreateDatabase();
        PanoIntegrationMonitor monitor = new(
            new FakeLocator(),
            new RunningProcessGateway(),
            new PanoLogTailReader(Path.Combine(_root, "logs")),
            new PanoPendingScrobbleReader(databasePath),
            new PanoChangeWatcher(_root),
            () => true,
            () => null,
            reconciliationInterval: TimeSpan.FromHours(1));
        PanoTrackContextSynchronizer trackSynchronizer = new();
        trackSynchronizer.Attach(monitor);
        trackSynchronizer.Observe("Artist", "Track");

        TaskCompletionSource submitted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource queued = new(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.StatusChanged += (_, snapshot) =>
        {
            if (snapshot.IsSubmitted)
                submitted.TrySetResult();
            if (snapshot.ScrobbleState == PanoScrobbleState.Queued)
                queued.TrySetResult();
        };

        await monitor.StartAsync();
        try
        {
            await WaitUntilAsync(() => monitor.CurrentStatus.ScrobbleState == PanoScrobbleState.Waiting);
            DateTimeOffset attemptAt = DateTimeOffset.Now;
            File.AppendAllText(logPath, ScrobbleLine(attemptAt, "Artist - Track"), Encoding.UTF8);
            await submitted.Task.WaitAsync(TimeSpan.FromSeconds(3));

            InsertPending(databasePath, attemptAt.AddSeconds(1));
            await queued.Task.WaitAsync(TimeSpan.FromSeconds(3));

            Assert.True(monitor.CurrentStatus.IsError);
            Assert.Equal(PanoDetailsCode.Queued, monitor.CurrentStatus.DetailsCode);
        }
        finally
        {
            await monitor.DisposeAsync();
        }
    }

    public Task DisposeAsync()
    {
        Directory.Delete(_root, recursive: true);
        return Task.CompletedTask;
    }

    private string CreateDatabase()
    {
        string path = Path.Combine(_root, "data", "panodb.db");
        using SqliteConnection connection = CreateConnection(path);
        connection.Open();
        ExecuteNonQuery(connection, "PRAGMA journal_mode=WAL");
        ExecuteNonQuery(connection, """
            CREATE TABLE PendingScrobbles (
                _id INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                event TEXT NOT NULL,
                services INTEGER NOT NULL,
                lastFailedTimestamp INTEGER NOT NULL,
                lastFailedReason TEXT,
                canForceRetry INTEGER NOT NULL DEFAULT 0,
                artist TEXT NOT NULL,
                track TEXT NOT NULL,
                timestamp INTEGER NOT NULL
            )
            """);
        return path;
    }

    private static void InsertPending(string databasePath, DateTimeOffset failedAt)
    {
        using SqliteConnection connection = CreateConnection(databasePath);
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO PendingScrobbles (
                event, services, lastFailedTimestamp, lastFailedReason,
                canForceRetry, artist, track, timestamp)
            VALUES (
                'scrobble', 1, $failedAt, 'network error',
                1, 'Artist', 'Track', $timestamp)
            """;
        command.Parameters.AddWithValue("$failedAt", failedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$timestamp", failedAt.AddMinutes(-2).ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    private static SqliteConnection CreateConnection(string databasePath)
    {
        SqliteConnectionStringBuilder connectionString = new()
        {
            DataSource = databasePath,
            Pooling = false
        };
        return new SqliteConnection(connectionString.ToString());
    }

    private static void ExecuteNonQuery(SqliteConnection connection, string commandText)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = commandText;
        command.ExecuteNonQuery();
    }

    private static string ServiceLine(DateTimeOffset timestamp) =>
        $"[{timestamp.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)}] Info: (scrobbler) service line\n";

    private static string ScrobbleLine(DateTimeOffset timestamp, string track) =>
        $"[{timestamp.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)}] Info: scrobble {track}\n";

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(3));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    private sealed class FakeLocator : IPanoInstallationLocator
    {
        public string? Locate(string? configuredPath) => "C:\\Pano\\pano-scrobbler.exe";
        public void Invalidate() { }
    }

    private sealed class RunningProcessGateway : IPanoProcessGateway
    {
        public bool IsRunning() => true;
        public string? TryGetRunningExecutablePath() => null;
        public void Start(string executablePath) { }
    }
}
