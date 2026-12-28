// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Tray;
using FluentFlyoutWPF.Classes;
using System.IO;
using System.Text.RegularExpressions;
using Wpf.Ui.Controls;

namespace SoundBar.Tests;

public sealed class BackgroundBugFixTests
{
    [Fact]
    public void ExternalVolume_IgnoresSoundBarOwnEventContext()
    {
        bool shouldNotify = ExternalVolumeMonitor.ShouldNotifyVolumeChange(
            AudioEventContext.SoundBar,
            volumeOrMuteChanged: true,
            nowTick: 10_000,
            lastAppCommandVolumeTick: 0);

        Assert.False(shouldNotify);
    }

    [Fact]
    public void ExternalVolume_AllowsHardwareWheelWithEmptyOrExternalGuid()
    {
        Assert.True(ExternalVolumeMonitor.ShouldNotifyVolumeChange(
            Guid.Empty,
            volumeOrMuteChanged: true,
            nowTick: 10_000,
            lastAppCommandVolumeTick: 0));

        Assert.True(ExternalVolumeMonitor.ShouldNotifyVolumeChange(
            Guid.NewGuid(),
            volumeOrMuteChanged: true,
            nowTick: 10_000,
            lastAppCommandVolumeTick: 9_500));
    }

    [Fact]
    public void ExternalVolume_SuppressesImmediateDuplicateAfterAppCommand()
    {
        Assert.False(ExternalVolumeMonitor.ShouldNotifyVolumeChange(
            Guid.Empty,
            volumeOrMuteChanged: true,
            nowTick: 10_080,
            lastAppCommandVolumeTick: 10_000));

        Assert.True(ExternalVolumeMonitor.ShouldNotifyVolumeChange(
            Guid.Empty,
            volumeOrMuteChanged: true,
            nowTick: 10_200,
            lastAppCommandVolumeTick: 10_000));
    }

    [Fact]
    public void ExternalVolume_IgnoresNoOpNotifications()
    {
        Assert.False(ExternalVolumeMonitor.ShouldNotifyVolumeChange(
            Guid.Empty,
            volumeOrMuteChanged: false,
            nowTick: 10_000,
            lastAppCommandVolumeTick: 0));
    }

    [Fact]
    public void TrayWheelHook_TaskbarRectFilter_MatchesMultipleMonitorsAndRejectsDesktop()
    {
        TrayWheelHook.ScreenRect[] rects =
        [
            new(0, 1400, 2560, 1440),       // primary bottom taskbar
            new(2560, 1347, 4480, 1387),    // right monitor taskbar
            new(-1920, 1975, 0, 2015)       // left monitor taskbar
        ];

        Assert.True(TrayWheelHook.IsPointInAnyRect(2450, 1420, rects));
        Assert.True(TrayWheelHook.IsPointInAnyRect(4400, 1360, rects));
        Assert.True(TrayWheelHook.IsPointInAnyRect(-100, 1990, rects));
        Assert.True(TrayWheelHook.IsPointInAnyRect(2450, 1398, rects));  // within 2px edge tolerance

        Assert.False(TrayWheelHook.IsPointInAnyRect(1280, 720, rects));
        Assert.False(TrayWheelHook.IsPointInAnyRect(2450, 1397, rects)); // outside 2px edge tolerance
        Assert.False(TrayWheelHook.IsPointInAnyRect(0, 0, []));
    }

    [Theory]
    [InlineData("Наушники | Чат (BlackShark V3 Pro - Chat)", "BlackShark V3 Pro", true)]
    [InlineData("Наушники | Игра (BlackShark V3 Pro - Game)", "BlackShark V3 Pro", false)]
    [InlineData("Динамики (2- Razer Nommo Pro)", "Razer Nommo Pro", false)]
    [InlineData("Headset (Arctis Nova Pro - Hands-Free)", "Arctis Nova Pro", true)]
    public void SecondaryMonitor_ParseHardwareFamily_ExtractsBaseDeviceAndChatRole(
        string friendlyName,
        string expectedFamily,
        bool expectedIsChat)
    {
        var (family, isChat) = SecondaryDeviceVolumeMonitor.ParseHardwareFamily(friendlyName);
        Assert.Equal(expectedFamily, family);
        Assert.Equal(expectedIsChat, isChat);
    }

    [Fact]
    public void SecondaryMonitor_SuppressesChatSiblingWhenGameIsDefaultOrActive()
    {
        var watched = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["dev-speakers"] = "Динамики (2- Razer Nommo Pro)",
            ["dev-game"] = "Наушники | Игра (BlackShark V3 Pro - Game)",
            ["dev-chat"] = "Наушники | Чат (BlackShark V3 Pro - Chat)"
        };

        // When Game is default, Chat sibling must be suppressed (prevents duplicate/teleporting pill)
        Assert.True(SecondaryDeviceVolumeMonitor.IsSuppressedSiblingChannel("dev-chat", "dev-game", watched));
        Assert.False(SecondaryDeviceVolumeMonitor.IsSuppressedSiblingChannel("dev-speakers", "dev-game", watched));

        // When Speakers are default, Chat sibling is suppressed in favor of Game so secondary pill doesn't flicker
        Assert.True(SecondaryDeviceVolumeMonitor.IsSuppressedSiblingChannel("dev-chat", "dev-speakers", watched));
        Assert.False(SecondaryDeviceVolumeMonitor.IsSuppressedSiblingChannel("dev-game", "dev-speakers", watched));
    }

    [Fact]
    public void AllXamlSymbolIcons_AreValidSymbolRegularEnumValues()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "SoundBar"));
        Assert.True(Directory.Exists(repoRoot), $"SoundBar directory not found at {repoRoot}");

        var pattern = new Regex(@"(?:\{ui:SymbolIcon\s+|Symbol="")([A-Za-z][A-Za-z0-9]+)", RegexOptions.Compiled);
        var invalid = new List<string>();

        foreach (string xamlFile in Directory.EnumerateFiles(repoRoot, "*.xaml", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(xamlFile);
            foreach (Match m in pattern.Matches(text))
            {
                string sym = m.Groups[1].Value;
                if (sym is "Empty" or "Symbol")
                    continue;
                if (!Enum.TryParse<SymbolRegular>(sym, ignoreCase: false, out _))
                    invalid.Add($"{Path.GetFileName(xamlFile)}: {sym}");
            }
        }

        Assert.True(invalid.Count == 0, "Invalid SymbolRegular icons in XAML: " + string.Join(", ", invalid));
    }

    [Fact]
    public void AllSettingsPages_LocalizationKeysExistInBothDictionaries()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "SoundBar"));
        string enPath = Path.Combine(repoRoot, "Resources", "Localization", "Dictionary-en-US.xaml");
        string ruPath = Path.Combine(repoRoot, "Resources", "Localization", "Dictionary-ru.xaml");

        var keyRx = new Regex(@"x:Key=""([^""]+)""", RegexOptions.Compiled);
        var enKeys = new HashSet<string>(keyRx.Matches(File.ReadAllText(enPath)).Select(m => m.Groups[1].Value));
        var ruKeys = new HashSet<string>(keyRx.Matches(File.ReadAllText(ruPath)).Select(m => m.Groups[1].Value));

        var resRx = new Regex(@"\{DynamicResource\s+([A-Za-z0-9_]+)\}", RegexOptions.Compiled);
        var filesToCheck = Directory.EnumerateFiles(Path.Combine(repoRoot, "Pages"), "*.xaml")
            .Append(Path.Combine(repoRoot, "SettingsWindow.xaml"));

        var missing = new List<string>();
        foreach (string file in filesToCheck)
        {
            foreach (Match m in resRx.Matches(File.ReadAllText(file)))
            {
                string key = m.Groups[1].Value;
                if (key.EndsWith("Brush", StringComparison.Ordinal) || key.EndsWith("Style", StringComparison.Ordinal))
                    continue;
                if (!enKeys.Contains(key))
                    missing.Add($"{Path.GetFileName(file)} missing in en-US: {key}");
                if (!ruKeys.Contains(key))
                    missing.Add($"{Path.GetFileName(file)} missing in ru: {key}");
            }
        }

        Assert.True(missing.Count == 0, "Missing localization keys:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void UserSettings_DependentFlagsAndUnifiedAcrylic_StayConsistent()
    {
        var settings = new FluentFlyoutWPF.ViewModels.UserSettings();
        settings.CompleteInitialization();

        // Unified acrylic toggle keeps both flags synced
        settings.MediaFlyoutAcrylicWindowEnabled = false;
        Assert.False(settings.VolumeMixerAcrylicWindowEnabled);
        settings.MediaFlyoutAcrylicWindowEnabled = true;
        Assert.True(settings.VolumeMixerAcrylicWindowEnabled);

        // Animation speed enabled iff mode != None
        settings.FlyoutAnimationMode = 0;
        Assert.False(settings.IsFlyoutAnimationActive);
        settings.FlyoutAnimationMode = 2;
        Assert.True(settings.IsFlyoutAnimationActive);

        // Tray icon visibility & static icon style dependency
        settings.NIconHide = false;
        settings.DynamicAudioTrayIcon = true;
        Assert.True(settings.IsTrayIconVisible);
        Assert.False(settings.CanConfigureStaticTrayIconStyle);

        settings.DynamicAudioTrayIcon = false;
        Assert.True(settings.CanConfigureStaticTrayIconStyle);

        settings.NIconHide = true;
        Assert.False(settings.IsTrayIconVisible);
        Assert.False(settings.CanConfigureStaticTrayIconStyle);

        // Pano widget position requires both integration and widget display enabled
        settings.PanoIntegrationEnabled = false;
        settings.PanoShowInTaskbarWidget = true;
        Assert.False(settings.CanConfigurePanoWidgetPosition);

        settings.PanoIntegrationEnabled = true;
        Assert.True(settings.CanConfigurePanoWidgetPosition);

        settings.PanoShowInTaskbarWidget = false;
        Assert.False(settings.CanConfigurePanoWidgetPosition);

        // Volume mixer highlight requires both volume flyout and mixer enabled
        settings.VolumeControlEnabled = false;
        settings.VolumeMixerEnabled = true;
        Assert.False(settings.CanConfigureVolumeMixerHighlight);

        settings.VolumeControlEnabled = true;
        Assert.True(settings.CanConfigureVolumeMixerHighlight);
    }
}
