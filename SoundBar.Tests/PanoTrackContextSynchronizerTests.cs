// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Pano;

namespace FluentFlyout.Tests;

public sealed class PanoTrackContextSynchronizerTests
{
    [Fact]
    public void Observe_UpdatesAttachedTargetWithoutUiRender()
    {
        FakeTrackTarget target = new();
        PanoTrackContextSynchronizer synchronizer = new();
        synchronizer.Attach(target);

        synchronizer.Observe("Lodoss", "Умвельт");

        Assert.Equal([("Lodoss", "Умвельт")], target.Updates);
    }

    [Fact]
    public void Attach_ReplaysTrackObservedBeforeMonitorInitialization()
    {
        PanoTrackContextSynchronizer synchronizer = new();
        synchronizer.Observe("Lodoss", "Умвельт");
        FakeTrackTarget target = new();

        synchronizer.Attach(target);

        Assert.Equal([("Lodoss", "Умвельт")], target.Updates);
    }

    [Fact]
    public void Observe_DuplicateTrackDoesNotResetTargetContext()
    {
        FakeTrackTarget target = new();
        PanoTrackContextSynchronizer synchronizer = new();
        synchronizer.Attach(target);

        synchronizer.Observe("Lodoss", "Умвельт");
        synchronizer.Observe("Lodoss", "Умвельт");

        Assert.Single(target.Updates);
    }

    [Fact]
    public async Task Observe_TransientMissingTrackKeepsCurrentContext()
    {
        ControllableDelay delay = new();
        FakeTrackTarget target = new();
        PanoTrackContextSynchronizer synchronizer = new(
            TimeSpan.FromSeconds(2),
            delay.WaitAsync);
        synchronizer.Attach(target);
        synchronizer.Observe("Lodoss", "Умвельт");

        synchronizer.Observe(null, null);
        synchronizer.Observe("Lodoss", "Умвельт");

        await delay.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(1));

        Assert.Equal([("Lodoss", "Умвельт")], target.Updates);
    }

    [Fact]
    public async Task Observe_MissingTrackClearsAfterGracePeriod()
    {
        ControllableDelay delay = new();
        FakeTrackTarget target = new();
        PanoTrackContextSynchronizer synchronizer = new(
            TimeSpan.FromSeconds(2),
            delay.WaitAsync);
        synchronizer.Attach(target);
        synchronizer.Observe("Lodoss", "Умвельт");

        synchronizer.Observe(null, null);

        Assert.Equal([("Lodoss", "Умвельт")], target.Updates);

        delay.Complete();
        await target.Cleared.Task.WaitAsync(TimeSpan.FromSeconds(1));

        Assert.Equal((null, null), target.Updates[^1]);
    }

    private sealed class FakeTrackTarget : IPanoTrackContextTarget
    {
        public List<(string? Artist, string? Title)> Updates { get; } = [];
        public TaskCompletionSource Cleared { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void SetCurrentTrack(string? artist, string? title)
        {
            Updates.Add((artist, title));
            if (artist == null && title == null)
                Cleared.TrySetResult();
        }
    }

    private sealed class ControllableDelay
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource CancellationObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            try
            {
                await _release.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CancellationObserved.TrySetResult();
                throw;
            }
        }

        public void Complete() => _release.TrySetResult();
    }
}
