// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyoutWPF.Classes;

/// <summary>
/// Shared process-unique Core Audio EventContext GUID stamped on volume/mute writes
/// initiated by SoundBar itself so ExternalVolumeMonitor ignores our own adjustments
/// without blocking hardware headset volume wheels during active mouse/keyboard input.
/// </summary>
internal static class AudioEventContext
{
    internal static readonly Guid SoundBar = Guid.NewGuid();
}
