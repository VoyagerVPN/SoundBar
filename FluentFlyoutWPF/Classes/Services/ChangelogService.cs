// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyoutWPF.Classes.Services;

public sealed record ChangelogRelease(string Version, string Date, string Title, IReadOnlyList<string> Highlights);

public static class ChangelogService
{
    public const string CurrentVersion = "1.0.0";

    private static readonly IReadOnlyList<ChangelogRelease> LocalReleases =
    [
        new(
            Version: "1.0.0",
            Date: "2026-12-16",
            Title: "SoundBar — Initial Release",
            Highlights:
            [
                "Clean lightweight core built on FluentFlyout v2.17+ without telemetry, Store/Premium bloat, or unused modules.",
                "Instant click-to-seek and click-to-volume sliders, instant playback time sync on open, and sticky last-player pause/play routing.",
                "Built-in Audio Device Switcher (Playback & Recording cycles with separate hotkeys, custom aliases, and native Fluent flyouts).",
                "Fast zero-config Pano Scrobbler integration with resilient log chain parsing and isolated SQLite checks."
            ])
    ];

    public static IReadOnlyList<ChangelogRelease> GetReleases() => LocalReleases;

    public static bool HasUnseenUpdate(string? lastKnownVersion, string? lastViewedVersion)
    {
        if (string.IsNullOrWhiteSpace(lastKnownVersion))
            return false;

        return !string.Equals(lastKnownVersion, lastViewedVersion, StringComparison.OrdinalIgnoreCase);
    }
}
