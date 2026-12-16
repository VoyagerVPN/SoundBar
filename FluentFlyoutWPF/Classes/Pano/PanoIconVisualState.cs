// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyout.Classes.Pano;

internal enum PanoIconVisualKind
{
    Dimmed = 0,
    Waiting = 1,
    Submitted = 2,
    Error = 3
}

internal sealed record PanoIconVisualState(
    PanoIconVisualKind Kind,
    double IconOpacity,
    bool ShowSuccessCheck,
    bool ShowErrorCross)
{
    public static PanoIconVisualState From(PanoStatusSnapshot snapshot)
    {
        if (snapshot.DetailsCode is PanoDetailsCode.Queued
            or PanoDetailsCode.RecentOutOfMemory
            or PanoDetailsCode.LaunchFailed
            or PanoDetailsCode.LogUnavailable)
        {
            return new PanoIconVisualState(
                Kind: PanoIconVisualKind.Error,
                IconOpacity: 0.72,
                ShowSuccessCheck: false,
                ShowErrorCross: true);
        }

        if (snapshot.ScrobbleState == PanoScrobbleState.Submitted)
        {
            return new PanoIconVisualState(
                Kind: PanoIconVisualKind.Submitted,
                IconOpacity: 1.0,
                ShowSuccessCheck: true,
                ShowErrorCross: false);
        }

        if (snapshot.Availability == PanoAvailability.Running
            && snapshot.ScrobbleState == PanoScrobbleState.Waiting)
        {
            return new PanoIconVisualState(
                Kind: PanoIconVisualKind.Waiting,
                IconOpacity: 0.92,
                ShowSuccessCheck: false,
                ShowErrorCross: false);
        }

        // NotInstalled, NotRunning, Starting, Disabled, or Running with no active track
        return new PanoIconVisualState(
            Kind: PanoIconVisualKind.Dimmed,
            IconOpacity: 0.35,
            ShowSuccessCheck: false,
            ShowErrorCross: false);
    }
}
