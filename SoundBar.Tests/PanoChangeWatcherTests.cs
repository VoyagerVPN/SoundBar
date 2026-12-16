// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Pano;

namespace FluentFlyout.Tests;

public sealed class PanoChangeWatcherTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"FluentFlyout-PanoWatcher-{Guid.NewGuid():N}");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "logs"));
        Directory.CreateDirectory(Path.Combine(_directory, "data"));
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("logs", "pano-scrobbler-0-0.log")]
    [InlineData("data", "panodb.db-wal")]
    public async Task Watcher_RaisesChangeForPanoActivity(string subdirectory, string fileName)
    {
        PanoChangeWatcher watcher = new(_directory);
        TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Changed += (_, _) => changed.TrySetResult();
        watcher.Start();

        File.WriteAllText(Path.Combine(_directory, subdirectory, fileName), "change");

        await changed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await watcher.DisposeAsync();
    }

    [Fact]
    public async Task Watcher_DoesNotSubscribeToPanoCacheOrWebViewTraffic()
    {
        string cacheDirectory = Path.Combine(_directory, "cache");
        Directory.CreateDirectory(cacheDirectory);
        PanoChangeWatcher watcher = new(_directory);
        int changeCount = 0;
        watcher.Changed += (_, _) => Interlocked.Increment(ref changeCount);
        watcher.Start();

        File.WriteAllText(Path.Combine(cacheDirectory, "noise.tmp"), "change");
        await Task.Delay(200);

        Assert.Equal(0, Volatile.Read(ref changeCount));
        await watcher.DisposeAsync();
    }

    public Task DisposeAsync()
    {
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }
}
