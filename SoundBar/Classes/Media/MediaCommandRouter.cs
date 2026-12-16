// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyout.Classes.Media;

internal sealed class MediaCommandRouter(ISystemMediaKeySender systemMediaKeySender)
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly SemaphoreSlim _commandGate = new(1, 1);
    private readonly object _targetLock = new();
    private string? _lastTargetSessionId;

    public string? LastTargetSessionId
    {
        get
        {
            lock (_targetLock)
                return _lastTargetSessionId;
        }
    }

    public void ObservePlayingSession(string sessionId)
    {
        lock (_targetLock)
            _lastTargetSessionId = sessionId;
    }

    public async Task<MediaCommandResult> ExecuteTargetedAsync(
        IReadOnlyList<MediaCommandTarget> targets,
        string? manuallySelectedId,
        string? focusedId,
        string? playingId = null)
    {
        await _commandGate.WaitAsync().ConfigureAwait(false);
        try
        {
            string? rememberedId = LastTargetSessionId;
            MediaCommandTarget? target = targets.FirstOrDefault(item => item.Id == manuallySelectedId)
                ?? (rememberedId == null ? null : targets.FirstOrDefault(item => item.Id == rememberedId));

            if (target == null && (rememberedId != null || manuallySelectedId != null))
                return MediaCommandResult.Failed;

            target ??= targets.FirstOrDefault(item => item.Id == playingId)
                ?? targets.FirstOrDefault(item => item.Id == focusedId)
                ?? targets.FirstOrDefault();
            if (target == null)
                return MediaCommandResult.Failed;

            lock (_targetLock)
                _lastTargetSessionId = target.Id;

            try
            {
                if (!await target.ExecuteAsync().ConfigureAwait(false))
                    return MediaCommandResult.Failed;

                return MediaCommandResult.LiveSession;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Media session rejected a targeted command");
                return MediaCommandResult.Failed;
            }
        }
        finally
        {
            _commandGate.Release();
        }
    }

    public async Task<MediaCommandResult> ExecuteAsync(
        Func<Task<bool>>? liveSessionCommand,
        SystemMediaKey fallbackKey)
    {
        if (liveSessionCommand != null)
        {
            try
            {
                if (await liveSessionCommand().ConfigureAwait(false))
                    return MediaCommandResult.LiveSession;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Live media session rejected a command; using the system media key fallback");
            }
        }

        return systemMediaKeySender.Send(fallbackKey)
            ? MediaCommandResult.SystemFallback
            : MediaCommandResult.Failed;
    }
}
