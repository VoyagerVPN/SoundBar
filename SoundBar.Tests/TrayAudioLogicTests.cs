// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Tray;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Classes.Converters;
using FluentFlyoutWPF.ViewModels;
using NAudio.CoreAudioApi;
using System.Globalization;
using Wpf.Ui.Controls;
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

    [Theory]
    [InlineData(DataFlow.Render, Role.Multimedia, true)]
    [InlineData(DataFlow.Render, Role.Console, true)]
    [InlineData(DataFlow.Render, Role.Communications, false)]
    [InlineData(DataFlow.Capture, Role.Multimedia, false)]
    [InlineData(DataFlow.Capture, Role.Console, false)]
    public void ShouldHandleDefaultDeviceChange_HandlesRenderPlaybackRoles(DataFlow flow, Role role, bool expected)
    {
        Assert.Equal(expected, AudioDeviceMonitor.ShouldHandleDefaultDeviceChange(flow, role));
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", "  ", false)]
    [InlineData("{dev-1}", "{DEV-1}", false)]
    [InlineData("{dev-1}", "{dev-2}", true)]
    [InlineData(null, "{dev-2}", true)]
    [InlineData("{dev-1}", null, true)]
    public void HasDefaultDeviceChanged_DetectsDriftCaseInsensitively(
        string? currentId,
        string? systemDefaultId,
        bool expected)
    {
        Assert.Equal(expected, VolumeMixerViewModel.HasDefaultDeviceChanged(currentId, systemDefaultId));
    }

    [Fact]
    public void VolumeToSpeakerSymbolConverter_UsesHeadphonesSymbolForHeadphonesOverride()
    {
        var converter = new VolumeToSpeakerSymbolConverter();
        object symbol = converter.Convert([0.40f, AudioEndpointType.Headphones], typeof(SymbolRegular), null!, CultureInfo.InvariantCulture);

        Assert.Equal(SymbolRegular.Headphones24, symbol);
    }

    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(1, false, 1)]
    [InlineData(33, false, 1)]
    [InlineData(34, false, 2)]
    [InlineData(66, false, 2)]
    [InlineData(67, false, 3)]
    [InlineData(100, false, 3)]
    [InlineData(80, true, 0)]
    public void AudioVolumeIconRenderer_ComputeVolumeBucket_MatchesThreeLevelScale(int percent, bool muted, int expectedBucket)
    {
        Assert.Equal(expectedBucket, AudioVolumeIconRenderer.ComputeVolumeBucket(percent, muted));
    }

    [Theory]
    [InlineData(AudioEndpointType.Speakers, 0.50f, false)]
    [InlineData(AudioEndpointType.Speakers, 0.50f, true)]
    [InlineData(AudioEndpointType.Headphones, 0.75f, false)]
    [InlineData(AudioEndpointType.Headphones, 0.75f, true)]
    [InlineData(AudioEndpointType.DigitalDisplay, 0.25f, false)]
    [InlineData(AudioEndpointType.DigitalDisplay, 0.0f, true)]
    public void AudioVolumeIconConverter_ProducesFrozenVectorDrawingImageForAllEndpoints(
        AudioEndpointType endpointType,
        float volume,
        bool isMuted)
    {
        var converter = new AudioVolumeIconConverter();
        object result = converter.Convert(
            [volume, endpointType, isMuted, System.Windows.Media.Brushes.White],
            typeof(System.Windows.Media.ImageSource),
            null!,
            CultureInfo.InvariantCulture);

        var drawingImage = Assert.IsType<System.Windows.Media.DrawingImage>(result);
        Assert.True(drawingImage.IsFrozen);
        Assert.Equal(AudioVolumeIconRenderer.CanvasSize, drawingImage.Width, 2);
        Assert.Equal(AudioVolumeIconRenderer.CanvasSize, drawingImage.Height, 2);
    }

    [Theory]
    [InlineData("dev-headset", "dev-speakers", 0.40f, false, 0.44f, false, true)]
    [InlineData("dev-headset", "dev-speakers", 0.40f, false, 0.40f, true, true)]
    [InlineData("dev-headset", "dev-speakers", 0.40f, false, 0.40f, false, false)]
    [InlineData("dev-speakers", "dev-speakers", 0.40f, false, 0.50f, false, false)]
    [InlineData("DEV-SPEAKERS", "dev-speakers", 0.40f, false, 0.50f, false, false)]
    [InlineData("", "dev-speakers", 0.40f, false, 0.50f, false, false)]
    public void ShouldNotifySecondaryChange_FiltersDefaultAndNoOpUpdates(
        string deviceId,
        string? defaultId,
        float prevVol,
        bool prevMuted,
        float curVol,
        bool curMuted,
        bool expected)
    {
        Assert.Equal(
            expected,
            SecondaryDeviceVolumeMonitor.ShouldNotifySecondaryChange(deviceId, defaultId, prevVol, prevMuted, curVol, curMuted));
    }
}
