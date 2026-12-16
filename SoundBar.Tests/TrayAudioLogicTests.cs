// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Tray;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.ViewModels;
using Xunit;

namespace SoundBar.Tests;

public sealed class TrayAudioLogicTests
{
    [Theory]
    [InlineData(0.50f, false, 120, 2, 52, false)]
    [InlineData(0.50f, false, -120, 2, 48, false)]
    [InlineData(0.50f, false, 120, 5, 55, false)]
    [InlineData(0.98f, false, 120, 5, 100, false)]
    [InlineData(0.02f, false, -120, 5, 0, false)]
    [InlineData(0.40f, true, 120, 5, 45, true)]
    [InlineData(0.40f, true, -120, 5, 35, false)]
    [InlineData(0.50f, false, 0, 5, 50, false)]
    public void ComputeNextVolume_AppliesStepAndUnmuteRules(
        float current,
        bool isMuted,
        int delta,
        int step,
        int expectedPercent,
        bool expectedUnmute)
    {
        var result = TrayAudioLogic.ComputeNextVolume(current, isMuted, delta, step);

        Assert.Equal(expectedPercent, result.NewPercent);
        Assert.Equal(expectedPercent / 100f, result.NewVolume, 3);
        Assert.Equal(expectedUnmute, result.ShouldUnmute);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(-5, 2)]
    [InlineData(1, 1)]
    [InlineData(10, 10)]
    [InlineData(50, 20)]
    public void NormalizeStepPercent_ClampsInvalidValues(int input, int expected)
    {
        Assert.Equal(expected, TrayAudioLogic.NormalizeStepPercent(input));
    }

    [Fact]
    public void FormatTooltip_FormatsDeviceAndVolumeOrMuted()
    {
        Assert.Equal("Headphones · 68%", TrayAudioLogic.FormatTooltip("Headphones", 68, false));
        Assert.Equal("Headphones · Muted", TrayAudioLogic.FormatTooltip("Headphones", 68, true));
        Assert.Equal("Speakers · Без звука", TrayAudioLogic.FormatTooltip("Speakers", 0, false, "Без звука"));
        Assert.Equal("SoundBar · 40%", TrayAudioLogic.FormatTooltip("   ", 40, false));
    }

    [Fact]
    public void FormatTooltip_TruncatesVeryLongDeviceNamesWithinShellLimit()
    {
        string longName = new('A', 200);
        string tooltip = TrayAudioLogic.FormatTooltip(longName, 75, false);

        Assert.True(tooltip.Length <= 120);
        Assert.EndsWith("· 75%", tooltip);
    }

    [Fact]
    public void IsPointInRect_RespectsBoundsAndPadding()
    {
        Assert.True(TrayAudioLogic.IsPointInRect(110, 110, 100, 100, 132, 132));
        Assert.True(TrayAudioLogic.IsPointInRect(98, 110, 100, 100, 132, 132, padding: 2));
        Assert.False(TrayAudioLogic.IsPointInRect(95, 110, 100, 100, 132, 132, padding: 2));
        Assert.False(TrayAudioLogic.IsPointInRect(110, 110, 100, 100, 100, 100));
    }

    [Fact]
    public void ComputePopupAnchor_CentersAboveBottomTaskbarAndClampsToRightEdge()
    {
        var placement = TrayAudioLogic.ComputePopupAnchor(
            iconLeft: 1880,
            iconTop: 1040,
            iconWidth: 32,
            iconHeight: 40,
            popupWidth: 156,
            popupHeight: 48,
            workAreaLeft: 0,
            workAreaTop: 0,
            workAreaRight: 1920,
            workAreaBottom: 1040,
            gap: 10);

        // Right edge clamped: 1920 - 156 - 8 = 1756
        Assert.Equal(1756, placement.Left);
        // Above taskbar: 1040 - 48 - 10 = 982
        Assert.Equal(982, placement.Top);
    }

    [Fact]
    public void ResolveEndpointType_UsesExplicitIconOverrideWithoutHeuristics()
    {
        var previous = SettingsManager.Current;
        try
        {
            var settings = new UserSettings();
            settings.AudioDeviceAliases.Add(new AudioDeviceAlias
            {
                DeviceId = "dev-headset",
                Alias = "My Device",
                IconOverride = AudioEndpointType.Headphones
            });
            settings.AudioDeviceAliases.Add(new AudioDeviceAlias
            {
                DeviceId = "dev-auto",
                Alias = "Headphones Name Only",
                IconOverride = null
            });
            SettingsManager.Current = settings;

            Assert.Equal(AudioEndpointType.Headphones, AudioSwitchService.ResolveEndpointType("dev-headset", AudioEndpointType.Speakers));
            Assert.Equal(AudioEndpointType.Speakers, AudioSwitchService.ResolveEndpointType("dev-auto", AudioEndpointType.Speakers));
            Assert.Equal(AudioEndpointType.DigitalDisplay, AudioSwitchService.ResolveEndpointType("unknown-id", AudioEndpointType.DigitalDisplay));
        }
        finally
        {
            SettingsManager.Current = previous;
        }
    }
}
