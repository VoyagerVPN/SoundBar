// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Pano;
using System.Text;

namespace FluentFlyout.Tests;

public sealed class PanoLogTailReaderTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"FluentFlyout-Pano-{Guid.NewGuid():N}");

    public PanoLogTailReaderTests()
    {
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public void ReadNewEvents_ReadsOnlyCompleteAppendedLines()
    {
        string logPath = CreateLog("[2026-07-21T18:00:00] Info: (scrobbler) scrobble Artist - First");
        PanoLogTailReader reader = new(_directory);

        Assert.Empty(reader.ReadNewEvents().Events);

        File.AppendAllText(logPath, "\n[2026-07-21T18:01:00] Info: (scrobbler) scrobble Artist - Second\n", Encoding.UTF8);
        PanoLogReadResult result = reader.ReadNewEvents();

        Assert.Collection(
            result.Events,
            first => Assert.Equal("Artist - First", first.Track),
            second => Assert.Equal("Artist - Second", second.Track));
        Assert.Empty(reader.ReadNewEvents().Events);
    }

    [Fact]
    public void ReadNewEvents_ReadsScrobbleFromCurrentPanoLogFormat()
    {
        CreateLog("[2026-09-20T12:31:25] Info: scrobble Artist - Track\n");
        PanoLogTailReader reader = new(_directory);

        PanoLogEvent logEvent = Assert.Single(reader.ReadNewEvents().Events);

        Assert.Equal(PanoLogEventKind.Scrobble, logEvent.Kind);
        Assert.Equal("Artist - Track", logEvent.Track);
    }

    [Fact]
    public void ReadNewEvents_ReadsAppendWhileWriterKeepsDirectoryMetadataStale()
    {
        string logPath = Path.Combine(_directory, "pano-scrobbler-0-0.log");
        using FileStream writer = new(
            logPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 1,
            FileOptions.None);
        byte[] initial = Encoding.UTF8.GetBytes(
            "[2026-07-21T18:00:00] Info: (scrobbler) service line\n");
        writer.Write(initial);
        writer.Flush();
        PanoLogTailReader reader = new(_directory);
        Assert.Empty(reader.ReadNewEvents().Events);

        byte[] appended = Encoding.UTF8.GetBytes(
            "[2026-07-21T18:01:00] Info: (scrobbler) scrobble Artist - Track\n");
        writer.Write(appended);

        PanoLogEvent logEvent = Assert.Single(reader.ReadNewEvents().Events);

        Assert.Equal("Artist - Track", logEvent.Track);
    }

    [Fact]
    public void ReadNewEvents_HandlesMoreThanFortyServiceLinesAndRotation()
    {
        string firstLog = CreateLog(string.Join('\n', Enumerable.Range(0, 80).Select(index =>
            $"[2026-07-21T18:00:{index % 60:00}] Info: (scrobbler) service line {index}")) + "\n");
        PanoLogTailReader reader = new(_directory);
        Assert.Empty(reader.ReadNewEvents().Events);

        string secondLog = Path.Combine(_directory, "pano-scrobbler-0-1.log");
        File.WriteAllText(secondLog, "[2026-07-21T18:03:00] Info: (scrobbler) scrobble Rotated - Track\n");
        File.SetLastWriteTimeUtc(secondLog, File.GetLastWriteTimeUtc(firstLog).AddSeconds(5));

        PanoLogEvent logEvent = Assert.Single(reader.ReadNewEvents().Events);
        Assert.Equal("Rotated - Track", logEvent.Track);
    }

    [Fact]
    public void ReadNewEvents_RecoversAfterLogIsTruncated()
    {
        string logPath = CreateLog(new string('x', 256) + "\n");
        PanoLogTailReader reader = new(_directory);
        reader.ReadNewEvents();

        File.WriteAllText(logPath, "[2026-07-21T18:05:00] Info: (scrobbler) scrobble New - Start\n");

        PanoLogEvent logEvent = Assert.Single(reader.ReadNewEvents().Events);
        Assert.Equal("New - Start", logEvent.Track);
    }

    [Fact]
    public void ReadNewEvents_ReturnsUnavailableWhenLogIsExclusivelyLocked()
    {
        string logPath = CreateLog("[2026-07-21T18:00:00] Info: (scrobbler) service line\n");
        PanoLogTailReader reader = new(_directory);

        using FileStream lockStream = new(logPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(reader.ReadNewEvents().IsUnavailable);
    }

    [Theory]
    [InlineData("  ARTIST   –  TRACK ", "artist - track")]
    [InlineData("ＡＲＴＩＳＴ — ＴＲＡＣＫ", "artist - track")]
    public void NormalizeTrack_NormalizesUnicodeWhitespaceAndDashes(string input, string expected)
    {
        Assert.Equal(expected, PanoLogTailReader.NormalizeTrack(input));
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private string CreateLog(string content)
    {
        string path = Path.Combine(_directory, "pano-scrobbler-0-0.log");
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }
}
