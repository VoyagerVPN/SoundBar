// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyout.Classes.Media;

internal enum SystemMediaKey : ushort
{
    Next = 0xB0,
    Previous = 0xB1,
    PlayPause = 0xB3
}

internal enum MediaCommandResult
{
    LiveSession,
    SystemFallback,
    Failed
}

internal interface ISystemMediaKeySender
{
    bool Send(SystemMediaKey key);
}

internal sealed record MediaCommandTarget(string Id, Func<Task<bool>> ExecuteAsync);
