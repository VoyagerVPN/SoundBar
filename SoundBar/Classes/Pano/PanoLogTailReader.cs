// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FluentFlyout.Classes.Pano;

internal sealed partial class PanoLogTailReader : IPanoLogReader
{
    private const int ColdStartByteLimit = 256 * 1024;
    private readonly string _logsDirectory;
    private string? _currentPath;
    private long _offset;
    private string _pendingLine = string.Empty;
    private Decoder _decoder = Encoding.UTF8.GetDecoder();
    private byte[]? _headSignature;

    public PanoLogTailReader(string? logsDirectory = null)
    {
        _logsDirectory = logsDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "pano-scrobbler",
            "logs");
    }

    public PanoLogReadResult ReadNewEvents()
    {
        try
        {
            FileInfo? latest = GetLatestLogFile();
            if (latest == null)
                return PanoLogReadResult.Empty;

            using FileStream stream = OpenRead(latest.FullName);
            long length = stream.Length;
            bool switchedFile = !string.Equals(_currentPath, latest.FullName, StringComparison.OrdinalIgnoreCase);
            bool contentReplaced = !switchedFile && HasHeadChanged(stream, length);
            bool truncated = !switchedFile && (length < _offset || contentReplaced);
            if (switchedFile || truncated)
                Reset(latest.FullName, length, switchedFile && length > ColdStartByteLimit);

            if (!switchedFile
                && !truncated
                && length == _offset)
            {
                return PanoLogReadResult.Empty;
            }

            byte[] bytes = ReadAppendedBytes(stream, length);
            _headSignature = ReadHeadSignature(stream, length);
            if (bytes.Length == 0)
                return PanoLogReadResult.Empty;

            string text = Decode(bytes);
            if (switchedFile && _offset - bytes.Length > 0)
            {
                int firstNewline = text.IndexOf('\n');
                text = firstNewline >= 0 ? text[(firstNewline + 1)..] : string.Empty;
            }

            return new PanoLogReadResult(ParseCompleteLines(text), false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return PanoLogReadResult.Unavailable;
        }
    }

    internal static string NormalizeTrack(string value)
    {
        string normalized = value.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        normalized = DashRegex().Replace(normalized, "-");
        normalized = WhitespaceRegex().Replace(normalized, " ");
        return normalized.Trim();
    }

    private FileInfo? GetLatestLogFile()
    {
        if (!Directory.Exists(_logsDirectory))
            return null;

        return new DirectoryInfo(_logsDirectory)
            .GetFiles("pano-scrobbler-*.log")
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .FirstOrDefault();
    }

    private void Reset(string path, long length, bool startNearEnd)
    {
        _currentPath = path;
        _offset = startNearEnd ? Math.Max(0, length - ColdStartByteLimit) : 0;
        _pendingLine = string.Empty;
        _decoder = Encoding.UTF8.GetDecoder();
        _headSignature = null;
    }

    private bool HasHeadChanged(FileStream stream, long length)
    {
        if (_headSignature == null)
            return false;

        byte[] current = ReadHeadSignature(stream, length);
        if (current.Length < _headSignature.Length)
            return true;

        return !_headSignature.AsSpan().SequenceEqual(current.AsSpan(0, _headSignature.Length));
    }

    private static byte[] ReadHeadSignature(FileStream stream, long length)
    {
        int count = (int)Math.Min(64, length);
        if (count == 0)
            return [];

        byte[] signature = new byte[count];
        stream.Seek(0, SeekOrigin.Begin);
        int totalRead = 0;
        while (totalRead < signature.Length)
        {
            int read = stream.Read(signature, totalRead, signature.Length - totalRead);
            if (read == 0)
                break;
            totalRead += read;
        }

        return totalRead == signature.Length ? signature : signature[..totalRead];
    }

    private byte[] ReadAppendedBytes(FileStream stream, long length)
    {
        long bytesToRead = length - _offset;
        if (bytesToRead <= 0)
            return [];
        if (bytesToRead > int.MaxValue)
            throw new IOException("Pano log append exceeds supported size.");

        byte[] buffer = new byte[(int)bytesToRead];
        stream.Seek(_offset, SeekOrigin.Begin);

        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
            if (read == 0)
                break;
            totalRead += read;
        }

        _offset += totalRead;
        return totalRead == buffer.Length ? buffer : buffer[..totalRead];
    }

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private string Decode(byte[] bytes)
    {
        int charCount = _decoder.GetCharCount(bytes, 0, bytes.Length, flush: false);
        char[] chars = new char[charCount];
        _decoder.GetChars(bytes, 0, bytes.Length, chars, 0, flush: false);
        return new string(chars);
    }

    private IReadOnlyList<PanoLogEvent> ParseCompleteLines(string appendedText)
    {
        string combined = _pendingLine + appendedText;
        string[] lines = combined.Split('\n');
        _pendingLine = lines[^1];

        List<PanoLogEvent> events = [];
        for (int index = 0; index < lines.Length - 1; index++)
        {
            string line = lines[index].TrimEnd('\r');
            if (!TryParseTimestamp(line, out DateTimeOffset timestamp))
                continue;

            Match match = ScrobbleRegex().Match(line);
            if (match.Success)
            {
                events.Add(new PanoLogEvent(PanoLogEventKind.Scrobble, timestamp, match.Groups["track"].Value.Trim()));
            }
            else if (PreprocessRegex().Match(line) is { Success: true } preMatch)
            {
                events.Add(new PanoLogEvent(PanoLogEventKind.PreprocessMetadata, timestamp, preMatch.Groups["track"].Value.Trim()));
            }
            else if (line.Contains("OutOfMemoryError", StringComparison.Ordinal))
            {
                events.Add(new PanoLogEvent(PanoLogEventKind.OutOfMemory, timestamp));
            }
        }

        return events;
    }

    private static bool TryParseTimestamp(string line, out DateTimeOffset timestamp)
    {
        timestamp = default;
        if (line.Length < 21 || line[0] != '[' || line[20] != ']')
            return false;

        if (!DateTime.TryParseExact(
                line.AsSpan(1, 19),
                "yyyy-MM-dd'T'HH:mm:ss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,
                out DateTime localTime))
        {
            return false;
        }

        timestamp = new DateTimeOffset(localTime);
        return true;
    }

    [GeneratedRegex(@"^\[[^\]]+\]\s+(?:Info|Debug):\s+(?:\([^)]+\)\s+)?scrobble\s+(?<track>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ScrobbleRegex();

    [GeneratedRegex(@"^\[[^\]]+\]\s+(?:Info|Debug):\s+(?:\([^)]+\)\s+)?preprocessMetadata\s+(?<track>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex PreprocessRegex();

    [GeneratedRegex(@"[\u2010-\u2015\u2212]")]
    private static partial Regex DashRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
