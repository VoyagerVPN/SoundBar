// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Media;

namespace FluentFlyout.Tests;

public sealed class MediaCommandRouterTests
{
    [Fact]
    public async Task ExecuteTargetedAsync_ResumesLastControlledPlayerAfterSystemFocusChanges()
    {
        MediaCommandRouter router = new(new FakeSystemMediaKeySender());
        List<string> commands = [];
        MediaCommandTarget music = new("music", () => { commands.Add("music"); return Task.FromResult(true); });
        MediaCommandTarget browser = new("browser", () => { commands.Add("browser"); return Task.FromResult(true); });

        await router.ExecuteTargetedAsync([music, browser], null, "music");
        await router.ExecuteTargetedAsync([music, browser], null, "browser");

        Assert.Equal(["music", "music"], commands);
    }

    [Fact]
    public async Task ExecuteTargetedAsync_DoesNotStartAnotherPlayerWhenRememberedSessionIsGone()
    {
        FakeSystemMediaKeySender sender = new();
        MediaCommandRouter router = new(sender);
        MediaCommandTarget music = new("music", () => Task.FromResult(true));
        int browserCommands = 0;
        MediaCommandTarget browser = new("browser", () => { browserCommands++; return Task.FromResult(true); });

        await router.ExecuteTargetedAsync([music, browser], null, "music");
        MediaCommandResult result = await router.ExecuteTargetedAsync([browser], null, "browser");

        Assert.Equal(MediaCommandResult.Failed, result);
        Assert.Equal(0, browserCommands);
        Assert.Empty(sender.SentKeys);
    }

    [Fact]
    public async Task ExecuteTargetedAsync_DoesNotSendSystemKeyWhenPlayerRejectsCommand()
    {
        FakeSystemMediaKeySender sender = new();
        MediaCommandRouter router = new(sender);

        MediaCommandResult result = await router.ExecuteTargetedAsync(
            [new MediaCommandTarget("music", () => Task.FromResult(false))], null, "music");

        Assert.Equal(MediaCommandResult.Failed, result);
        Assert.Empty(sender.SentKeys);
    }

    [Fact]
    public async Task ExecuteTargetedAsync_RetriesSamePlayerAfterRejectedPause()
    {
        MediaCommandRouter router = new(new FakeSystemMediaKeySender());
        int musicCommands = 0;
        int browserCommands = 0;
        MediaCommandTarget music = new("music", () => { musicCommands++; return Task.FromResult(false); });
        MediaCommandTarget browser = new("browser", () => { browserCommands++; return Task.FromResult(true); });

        await router.ExecuteTargetedAsync([music, browser], null, "music");
        await router.ExecuteTargetedAsync([music, browser], null, "browser");

        Assert.Equal(2, musicCommands);
        Assert.Equal(0, browserCommands);
    }

    [Fact]
    public async Task ExecuteTargetedAsync_ManualSelectionOverridesRememberedPlayer()
    {
        MediaCommandRouter router = new(new FakeSystemMediaKeySender());
        List<string> commands = [];
        MediaCommandTarget music = new("music", () => { commands.Add("music"); return Task.FromResult(true); });
        MediaCommandTarget browser = new("browser", () => { commands.Add("browser"); return Task.FromResult(true); });

        await router.ExecuteTargetedAsync([music, browser], null, "music");
        await router.ExecuteTargetedAsync([music, browser], "browser", "music");
        await router.ExecuteTargetedAsync([music, browser], null, "music");

        Assert.Equal(["music", "browser", "browser"], commands);
    }

    [Fact]
    public async Task ExecuteTargetedAsync_RemembersTargetBeforePauseCompletes()
    {
        MediaCommandRouter router = new(new FakeSystemMediaKeySender());
        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<MediaCommandResult> command = router.ExecuteTargetedAsync(
            [new MediaCommandTarget("music", () => completion.Task)], null, "music");

        Assert.Equal("music", router.LastTargetSessionId);
        completion.SetResult(true);
        Assert.Equal(MediaCommandResult.LiveSession, await command);
    }

    [Fact]
    public async Task ExecuteTargetedAsync_FollowsAnotherPlayerThatStartedPlaying()
    {
        MediaCommandRouter router = new(new FakeSystemMediaKeySender());
        List<string> commands = [];
        MediaCommandTarget music = new("music", () => { commands.Add("music"); return Task.FromResult(true); });
        MediaCommandTarget browser = new("browser", () => { commands.Add("browser"); return Task.FromResult(true); });

        await router.ExecuteTargetedAsync([music, browser], null, "music");
        router.ObservePlayingSession("browser");
        await router.ExecuteTargetedAsync([music, browser], null, "music");

        Assert.Equal(["music", "browser"], commands);
    }

    [Fact]
    public async Task ExecuteTargetedAsync_InitiallyChoosesPlayingPlayerOverPausedSystemFocus()
    {
        MediaCommandRouter router = new(new FakeSystemMediaKeySender());
        List<string> commands = [];
        MediaCommandTarget music = new("music", () => { commands.Add("music"); return Task.FromResult(true); });
        MediaCommandTarget browser = new("browser", () => { commands.Add("browser"); return Task.FromResult(true); });

        await router.ExecuteTargetedAsync([music, browser], null, "browser", "music");

        Assert.Equal(["music"], commands);
    }

    [Fact]
    public async Task ExecuteAsync_UsesLiveSessionWithoutSendingSystemKey()
    {
        FakeSystemMediaKeySender sender = new();
        MediaCommandRouter router = new(sender);

        MediaCommandResult result = await router.ExecuteAsync(
            () => Task.FromResult(true),
            SystemMediaKey.PlayPause);

        Assert.Equal(MediaCommandResult.LiveSession, result);
        Assert.Empty(sender.SentKeys);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_FallsBackToSystemKeyWhenLiveSessionCannotHandleCommand(bool throws)
    {
        FakeSystemMediaKeySender sender = new();
        MediaCommandRouter router = new(sender);

        Func<Task<bool>> directCommand = throws
            ? () => Task.FromException<bool>(new InvalidOperationException("Session closed"))
            : () => Task.FromResult(false);

        MediaCommandResult result = await router.ExecuteAsync(directCommand, SystemMediaKey.PlayPause);

        Assert.Equal(MediaCommandResult.SystemFallback, result);
        Assert.Equal([SystemMediaKey.PlayPause], sender.SentKeys);
    }

    [Fact]
    public async Task ExecuteAsync_UsesSystemKeyWhenNoLiveSessionExists()
    {
        FakeSystemMediaKeySender sender = new();
        MediaCommandRouter router = new(sender);

        MediaCommandResult result = await router.ExecuteAsync(null, SystemMediaKey.Next);

        Assert.Equal(MediaCommandResult.SystemFallback, result);
        Assert.Equal([SystemMediaKey.Next], sender.SentKeys);
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsFailedWhenFallbackCannotBeSent()
    {
        FakeSystemMediaKeySender sender = new() { Result = false };
        MediaCommandRouter router = new(sender);

        MediaCommandResult result = await router.ExecuteAsync(null, SystemMediaKey.Previous);

        Assert.Equal(MediaCommandResult.Failed, result);
    }

    private sealed class FakeSystemMediaKeySender : ISystemMediaKeySender
    {
        public bool Result { get; init; } = true;
        public List<SystemMediaKey> SentKeys { get; } = [];

        public bool Send(SystemMediaKey key)
        {
            SentKeys.Add(key);
            return Result;
        }
    }
}
