// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyout.Classes.Pano;

internal enum PanoAvailability
{
    NotInstalled,
    NotRunning,
    Starting,
    Running,
    Unavailable
}

internal enum PanoScrobbleState
{
    None,
    Waiting,
    Submitted,
    Queued
}

internal enum PanoDetailsCode
{
    Disabled,
    NotInstalled,
    NotRunning,
    Starting,
    Running,
    Waiting,
    Submitted,
    Queued,
    LogUnavailable,
    RecentOutOfMemory,
    LaunchFailed
}

internal sealed record PanoTrackContext(string Artist, string Title, DateTimeOffset ObservedAt)
{
    public bool HasMetadata => !string.IsNullOrWhiteSpace(Artist) && !string.IsNullOrWhiteSpace(Title);
}

internal sealed record PanoStatusSnapshot(
    PanoAvailability Availability,
    PanoScrobbleState ScrobbleState,
    DateTimeOffset? EventAt,
    PanoDetailsCode DetailsCode,
    PanoTrackContext? CurrentTrack,
    string? PanoTrack = null)
{
    public bool IsError => Availability is
        PanoAvailability.NotInstalled or PanoAvailability.NotRunning or PanoAvailability.Unavailable
        || ScrobbleState == PanoScrobbleState.Queued;

    public bool IsSubmitted => ScrobbleState == PanoScrobbleState.Submitted;

    public static PanoStatusSnapshot Disabled { get; } = new(
        PanoAvailability.Unavailable,
        PanoScrobbleState.None,
        null,
        PanoDetailsCode.Disabled,
        null);
}

internal sealed record PanoLaunchResult(bool Success, PanoDetailsCode DetailsCode, string? ErrorMessage = null);

internal enum PanoLogEventKind
{
    Scrobble,
    PreprocessMetadata,
    OutOfMemory
}

internal sealed record PanoLogEvent(PanoLogEventKind Kind, DateTimeOffset Timestamp, string? Track = null);

internal sealed record PanoLogReadResult(IReadOnlyList<PanoLogEvent> Events, bool IsUnavailable)
{
    public static PanoLogReadResult Empty { get; } = new([], false);
    public static PanoLogReadResult Unavailable { get; } = new([], true);
}

internal sealed record PanoPendingScrobble(
    DateTimeOffset FailedAt,
    string Track,
    string? FailureReason = null);

internal enum PanoPendingReadState
{
    NotPending,
    Pending,
    Unavailable
}

internal sealed record PanoPendingReadResult(
    PanoPendingReadState State,
    PanoPendingScrobble? PendingScrobble = null)
{
    public static PanoPendingReadResult NotPending { get; } = new(PanoPendingReadState.NotPending);
    public static PanoPendingReadResult Unavailable { get; } = new(PanoPendingReadState.Unavailable);

    public static PanoPendingReadResult Pending(PanoPendingScrobble pendingScrobble) =>
        new(PanoPendingReadState.Pending, pendingScrobble);
}

internal interface IPanoInstallationLocator
{
    string? Locate(string? configuredPath);
    void Invalidate();
}

internal interface IPanoRegistryInstallReader
{
    IReadOnlyList<string> GetExecutableCandidates();
}

internal interface IPanoProcessGateway
{
    bool IsRunning();
    string? TryGetRunningExecutablePath();
    void Start(string executablePath);
}

internal interface IPanoProcessLifecycle : IDisposable
{
    event EventHandler? ProcessExited;
    void ResetNotRunningBackoff();
}

internal interface IPanoLogReader
{
    PanoLogReadResult ReadNewEvents();
}

internal interface IPanoPendingScrobbleReader
{
    PanoPendingReadResult Read(PanoLogEvent scrobbleAttempt);
}

internal interface IPanoChangeSource : IAsyncDisposable
{
    event EventHandler? Changed;
    void Start();
}

internal interface IPanoTrackContextTarget
{
    void SetCurrentTrack(string? artist, string? title);
}
