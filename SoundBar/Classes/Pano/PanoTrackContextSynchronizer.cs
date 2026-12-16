// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyout.Classes.Pano;

internal sealed class PanoTrackContextSynchronizer : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static readonly TimeSpan DefaultUnavailableGracePeriod = TimeSpan.FromSeconds(2);

    private readonly object _stateLock = new();
    private readonly TimeSpan _unavailableGracePeriod;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private IPanoTrackContextTarget? _target;
    private CancellationTokenSource? _pendingClear;
    private string? _artist;
    private string? _title;
    private bool _hasObservation;
    private bool _disposed;

    public PanoTrackContextSynchronizer(
        TimeSpan? unavailableGracePeriod = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _unavailableGracePeriod = unavailableGracePeriod ?? DefaultUnavailableGracePeriod;
        if (_unavailableGracePeriod < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(unavailableGracePeriod));

        _delay = delay ?? Task.Delay;
    }

    public void Attach(IPanoTrackContextTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (ReferenceEquals(_target, target))
                return;

            _target = target;
            if (_hasObservation)
                target.SetCurrentTrack(_artist, _title);
        }
    }

    public void Detach(IPanoTrackContextTarget target)
    {
        lock (_stateLock)
        {
            if (ReferenceEquals(_target, target))
                _target = null;
        }
    }

    public void Observe(string? artist, string? title)
    {
        string? cleanArtist = string.IsNullOrWhiteSpace(artist) ? null : artist.Trim();
        string? cleanTitle = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        if (cleanArtist == null || cleanTitle == null)
        {
            ScheduleClear();
            return;
        }

        CancellationTokenSource? pendingClear;
        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            pendingClear = _pendingClear;
            _pendingClear = null;

            if (!_hasObservation
                || !string.Equals(_artist, cleanArtist, StringComparison.Ordinal)
                || !string.Equals(_title, cleanTitle, StringComparison.Ordinal))
            {
                _artist = cleanArtist;
                _title = cleanTitle;
                _hasObservation = true;
                _target?.SetCurrentTrack(cleanArtist, cleanTitle);
            }
        }

        CancelAndDispose(pendingClear);
    }

    public void Dispose()
    {
        CancellationTokenSource? pendingClear;
        lock (_stateLock)
        {
            if (_disposed)
                return;

            _disposed = true;
            _target = null;
            pendingClear = _pendingClear;
            _pendingClear = null;
        }

        CancelAndDispose(pendingClear);
    }

    private void ScheduleClear()
    {
        CancellationTokenSource? pendingClear = null;
        CancellationToken cancellationToken = default;
        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_hasObservation
                || (_artist == null && _title == null)
                || _pendingClear != null)
            {
                return;
            }

            pendingClear = new CancellationTokenSource();
            _pendingClear = pendingClear;
            cancellationToken = pendingClear.Token;
        }

        _ = ClearAfterGracePeriodAsync(pendingClear, cancellationToken);
    }

    private async Task ClearAfterGracePeriodAsync(
        CancellationTokenSource pendingClear,
        CancellationToken cancellationToken)
    {
        bool ownsPendingClear = false;
        try
        {
            await _delay(_unavailableGracePeriod, cancellationToken).ConfigureAwait(false);
            lock (_stateLock)
            {
                if (_disposed || !ReferenceEquals(_pendingClear, pendingClear))
                    return;

                _pendingClear = null;
                ownsPendingClear = true;
                _artist = null;
                _title = null;
                _hasObservation = true;
                _target?.SetCurrentTrack(null, null);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to expire the retained Pano track context");
            lock (_stateLock)
            {
                if (ReferenceEquals(_pendingClear, pendingClear))
                {
                    _pendingClear = null;
                    ownsPendingClear = true;
                }
            }
        }
        finally
        {
            if (ownsPendingClear)
                pendingClear.Dispose();
        }
    }

    private static void CancelAndDispose(CancellationTokenSource? pendingClear)
    {
        if (pendingClear == null)
            return;

        try
        {
            pendingClear.Cancel();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to cancel the retained Pano track expiration");
        }
        finally
        {
            pendingClear.Dispose();
        }
    }
}
