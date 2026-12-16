// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Pano;
using Microsoft.Data.Sqlite;

namespace FluentFlyout.Tests;

public sealed class PanoPendingScrobbleReaderTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"FluentFlyout-PanoDb-{Guid.NewGuid():N}");

    public PanoPendingScrobbleReaderTests()
    {
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public void Read_FindsOnlyRecentMatchingQueuedScrobble()
    {
        DateTimeOffset attemptAt = new(2026, 7, 31, 18, 0, 0, TimeSpan.FromHours(3));
        string databasePath = CreateDatabase();
        InsertPending(databasePath, "Other", "Track", attemptAt.AddSeconds(1));
        InsertPending(databasePath, "ＡＲＴＩＳＴ", "ＴＲＡＣＫ", attemptAt.AddSeconds(2));
        PanoPendingScrobbleReader reader = new(databasePath);

        PanoPendingReadResult result = reader.Read(
            new PanoLogEvent(PanoLogEventKind.Scrobble, attemptAt, "artist — track"));

        Assert.Equal(PanoPendingReadState.Pending, result.State);
        Assert.NotNull(result.PendingScrobble);
        Assert.Equal(attemptAt.AddSeconds(2), result.PendingScrobble.FailedAt);
        Assert.Equal("network error", result.PendingScrobble.FailureReason);
    }

    [Fact]
    public void Read_IgnoresFailureFromOlderAttemptOfSameTrack()
    {
        DateTimeOffset attemptAt = new(2026, 7, 31, 18, 0, 0, TimeSpan.FromHours(3));
        string databasePath = CreateDatabase();
        InsertPending(databasePath, "Artist", "Track", attemptAt.AddMinutes(-1));
        PanoPendingScrobbleReader reader = new(databasePath);

        PanoPendingReadResult result = reader.Read(
            new PanoLogEvent(PanoLogEventKind.Scrobble, attemptAt, "Artist - Track"));

        Assert.Equal(PanoPendingReadState.NotPending, result.State);
    }

    [Fact]
    public void Read_WorksWhileWalWriterHasAnOpenTransaction()
    {
        DateTimeOffset attemptAt = new(2026, 7, 31, 18, 0, 0, TimeSpan.FromHours(3));
        string databasePath = CreateDatabase();
        InsertPending(databasePath, "Artist", "Track", attemptAt.AddSeconds(1));
        using SqliteConnection writer = CreateConnection(databasePath);
        writer.Open();
        using SqliteTransaction transaction = writer.BeginTransaction();
        using SqliteCommand update = writer.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE PendingScrobbles SET lastFailedReason = 'retrying'";
        update.ExecuteNonQuery();

        PanoPendingReadResult result = new PanoPendingScrobbleReader(databasePath).Read(
            new PanoLogEvent(PanoLogEventKind.Scrobble, attemptAt, "Artist - Track"));

        Assert.Equal(PanoPendingReadState.Pending, result.State);
        Assert.Equal("network error", result.PendingScrobble?.FailureReason);
    }

    [Fact]
    public void Read_ReturnsUnavailableForMissingOrIncompatibleDatabase()
    {
        PanoLogEvent attempt = new(
            PanoLogEventKind.Scrobble,
            DateTimeOffset.Now,
            "Artist - Track");
        Assert.Equal(
            PanoPendingReadState.Unavailable,
            new PanoPendingScrobbleReader(Path.Combine(_directory, "missing.db")).Read(attempt).State);

        string incompatiblePath = Path.Combine(_directory, "incompatible.db");
        using (SqliteConnection connection = CreateConnection(incompatiblePath))
        {
            connection.Open();
            ExecuteNonQuery(connection, "CREATE TABLE DifferentTable (id INTEGER PRIMARY KEY)");
        }

        Assert.Equal(
            PanoPendingReadState.Unavailable,
            new PanoPendingScrobbleReader(incompatiblePath).Read(attempt).State);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private string CreateDatabase()
    {
        string path = Path.Combine(_directory, $"panodb-{Guid.NewGuid():N}.db");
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

    private static void InsertPending(
        string databasePath,
        string artist,
        string track,
        DateTimeOffset failedAt)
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
                1, $artist, $track, $timestamp)
            """;
        command.Parameters.AddWithValue("$failedAt", failedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$artist", artist);
        command.Parameters.AddWithValue("$track", track);
        command.Parameters.AddWithValue("$timestamp", failedAt.AddMinutes(-2).ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    private static void ExecuteNonQuery(SqliteConnection connection, string commandText)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = commandText;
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
}
