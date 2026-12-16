// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using Microsoft.Data.Sqlite;
using System.IO;

namespace FluentFlyout.Classes.Pano;

internal sealed class PanoPendingScrobbleReader : IPanoPendingScrobbleReader
{
    private static readonly TimeSpan TimestampTolerance = TimeSpan.FromSeconds(5);
    private const int CandidateLimit = 50;

    private readonly string _databasePath;
    private readonly string _walPath;
    private (DateTime DbWriteUtc, long DbLength, DateTime WalWriteUtc, long WalLength, PanoLogEvent Attempt)? _lastCheckKey;
    private PanoPendingReadResult? _lastResult;

    public PanoPendingScrobbleReader(string? databasePath = null)
    {
        _databasePath = databasePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "pano-scrobbler",
            "data",
            "panodb.db");
        _walPath = _databasePath + "-wal";
    }

    public PanoPendingReadResult Read(PanoLogEvent scrobbleAttempt)
    {
        if (scrobbleAttempt.Kind != PanoLogEventKind.Scrobble
            || string.IsNullOrWhiteSpace(scrobbleAttempt.Track))
        {
            return PanoPendingReadResult.NotPending;
        }

        if (!File.Exists(_databasePath))
            return PanoPendingReadResult.Unavailable;

        var currentKey = CaptureCheckKey(scrobbleAttempt);
        if (_lastResult != null && _lastCheckKey == currentKey)
            return _lastResult;

        PanoPendingReadResult result = ReadFromSqlite(scrobbleAttempt);
        _lastCheckKey = currentKey;
        _lastResult = result;
        return result;
    }

    private (DateTime, long, DateTime, long, PanoLogEvent) CaptureCheckKey(PanoLogEvent attempt)
    {
        FileInfo dbInfo = new(_databasePath);
        FileInfo walInfo = new(_walPath);
        return (
            dbInfo.Exists ? dbInfo.LastWriteTimeUtc : DateTime.MinValue,
            dbInfo.Exists ? dbInfo.Length : -1,
            walInfo.Exists ? walInfo.LastWriteTimeUtc : DateTime.MinValue,
            walInfo.Exists ? walInfo.Length : -1,
            attempt);
    }

    private PanoPendingReadResult ReadFromSqlite(PanoLogEvent scrobbleAttempt)
    {
        try
        {
            SqliteConnectionStringBuilder connectionString = new()
            {
                DataSource = _databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Private,
                Pooling = false,
                DefaultTimeout = 1
            };

            using SqliteConnection connection = new(connectionString.ToString());
            connection.Open();

            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = $"""
                SELECT artist, track, lastFailedTimestamp, lastFailedReason
                FROM PendingScrobbles
                WHERE event = 'scrobble' AND lastFailedTimestamp >= $failedAfter
                ORDER BY lastFailedTimestamp DESC
                LIMIT {CandidateLimit}
                """;
            command.Parameters.AddWithValue(
                "$failedAfter",
                scrobbleAttempt.Timestamp.Subtract(TimestampTolerance).ToUnixTimeMilliseconds());

            if (string.IsNullOrWhiteSpace(scrobbleAttempt.Track))
                return PanoPendingReadResult.NotPending;

            string normalizedAttempt = PanoLogTailReader.NormalizeTrack(scrobbleAttempt.Track);
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                string artist = reader.GetString(0);
                string title = reader.GetString(1);
                string candidateTrack = $"{artist} - {title}";
                if (!string.Equals(
                        normalizedAttempt,
                        PanoLogTailReader.NormalizeTrack(candidateTrack),
                        StringComparison.Ordinal))
                {
                    continue;
                }

                DateTimeOffset failedAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2));
                string? reason = reader.IsDBNull(3) ? null : reader.GetString(3);
                return PanoPendingReadResult.Pending(new PanoPendingScrobble(failedAt, candidateTrack, reason));
            }

            return PanoPendingReadResult.NotPending;
        }
        catch (Exception)
        {
            return PanoPendingReadResult.Unavailable;
        }
    }
}
