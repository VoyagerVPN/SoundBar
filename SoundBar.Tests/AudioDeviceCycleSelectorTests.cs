// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyoutWPF.Classes;

namespace SoundBar.Tests;

public class AudioDeviceCycleSelectorTests
{
    private static AudioDeviceEntry MakeDevice(string id, bool connected = true, bool isDefault = false, string alias = "") =>
        new(id, $"System {id}", alias, AudioDeviceKind.Playback, connected, true, isDefault, AudioEndpointType.Headphones);

    [Fact]
    public void SelectNext_CyclesAcrossConnectedSelectedDevices_SkippingDisconnected()
    {
        var selected = new[] { "speakers", "wireless-off", "headphones" };
        var devices = new[]
        {
            MakeDevice("speakers", connected: true, isDefault: true),
            MakeDevice("wireless-off", connected: false),
            MakeDevice("headphones", connected: true)
        };

        var next = AudioDeviceCycleSelector.SelectNext(selected, devices, "speakers");

        Assert.NotNull(next);
        Assert.Equal("headphones", next.Id);
    }

    [Fact]
    public void SelectNext_WrapsAroundToFirstDevice()
    {
        var selected = new[] { "speakers", "headphones" };
        var devices = new[]
        {
            MakeDevice("speakers", connected: true),
            MakeDevice("headphones", connected: true, isDefault: true)
        };

        var next = AudioDeviceCycleSelector.SelectNext(selected, devices, "headphones");

        Assert.NotNull(next);
        Assert.Equal("speakers", next.Id);
    }

    [Fact]
    public void SelectNext_WhenCurrentNotInSelected_PicksFirstSelectedConnected()
    {
        var selected = new[] { "speakers", "headphones" };
        var devices = new[]
        {
            MakeDevice("monitor", connected: true, isDefault: true),
            MakeDevice("speakers", connected: true),
            MakeDevice("headphones", connected: true)
        };

        var next = AudioDeviceCycleSelector.SelectNext(selected, devices, "monitor");

        Assert.NotNull(next);
        Assert.Equal("speakers", next.Id);
    }

    [Fact]
    public void SelectNext_WhenNoSelectedConnected_ReturnsNull()
    {
        var selected = new[] { "wireless-off" };
        var devices = new[] { MakeDevice("wireless-off", connected: false) };

        Assert.Null(AudioDeviceCycleSelector.SelectNext(selected, devices, null));
    }

    [Fact]
    public void DisplayName_UsesCustomAliasWhenSet()
    {
        var withAlias = MakeDevice("bs", alias: "Наушники");
        var withoutAlias = MakeDevice("sp", alias: "");

        Assert.Equal("Наушники", withAlias.DisplayName);
        Assert.Equal("System sp", withoutAlias.DisplayName);
    }

    [Fact]
    public void GlobalHotkeyConfig_FormatsDisplayString()
    {
        var cfg = GlobalHotkeyConfig.DefaultPlayback();
        Assert.Equal("Ctrl + Alt + F11", cfg.ToDisplayString());
    }
}
