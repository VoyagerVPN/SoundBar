// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyoutWPF.Classes.Utils;

namespace SoundBar.Tests;

public class StartupRegistrationTests
{
    [Fact]
    public void IsAutostartLaunch_DetectsFlagCaseInsensitively()
    {
        Assert.False(StartupRegistration.IsAutostartLaunch(null));
        Assert.False(StartupRegistration.IsAutostartLaunch(["D:\\Programs\\SoundBar\\SoundBar.exe"]));
        Assert.True(StartupRegistration.IsAutostartLaunch(["D:\\Programs\\SoundBar\\SoundBar.exe", "--autostart"]));
        Assert.True(StartupRegistration.IsAutostartLaunch(["D:\\Programs\\SoundBar\\SoundBar.exe", "--AUTOSTART"]));
    }

    [Fact]
    public void BuildRunCommand_QuotesExecutableAndAppendsAutostartFlag()
    {
        string cmd = StartupRegistration.BuildRunCommand(@"D:\Programs\SoundBar\SoundBar.exe");
        Assert.Equal("\"D:\\Programs\\SoundBar\\SoundBar.exe\" --autostart", cmd);
    }

    [Fact]
    public void PointsToExecutable_MatchesQuotedUnquotedAndArgsButNotOtherApps()
    {
        const string target = @"D:\Programs\SoundBar\SoundBar.exe";

        Assert.True(StartupRegistration.PointsToExecutable(@"D:\Programs\SoundBar\SoundBar.exe", target));
        Assert.True(StartupRegistration.PointsToExecutable("\"D:\\Programs\\SoundBar\\SoundBar.exe\" --autostart", target));
        Assert.True(StartupRegistration.PointsToExecutable(@"d:\programs\soundbar\soundbar.exe --autostart", target));
        Assert.False(StartupRegistration.PointsToExecutable(@"D:\Programs\FluentFlyout\FluentFlyout.exe", target));
        Assert.False(StartupRegistration.PointsToExecutable(string.Empty, target));
        Assert.False(StartupRegistration.PointsToExecutable(null, target));
    }
}
