// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows.Input;
using FluentFlyoutWPF.Classes;

namespace FluentFlyout.Classes.AudioSwitcher;

public enum AudioDeviceKind
{
    Playback = 0,
    Recording = 1
}

public sealed class AudioDeviceAlias
{
    public string DeviceId { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public string LastKnownSystemName { get; set; } = string.Empty;
    public AudioEndpointType? IconOverride { get; set; }
}

public sealed class GlobalHotkeyConfig
{
    public bool Enabled { get; set; } = true;
    public bool Ctrl { get; set; } = true;
    public bool Alt { get; set; } = true;
    public bool Shift { get; set; }
    public bool Win { get; set; }
    public int VirtualKey { get; set; } = 0x7A; // VK_F11

    public uint GetNativeModifiers()
    {
        uint mods = 0x4000; // MOD_NOREPEAT
        if (Alt) mods |= 0x0001;
        if (Ctrl) mods |= 0x0002;
        if (Shift) mods |= 0x0004;
        if (Win) mods |= 0x0008;
        return mods;
    }

    public string ToDisplayString()
    {
        if (VirtualKey <= 0)
            return "None";

        List<string> parts = [];
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");

        Key wpfKey = KeyInterop.KeyFromVirtualKey(VirtualKey);
        parts.Add(wpfKey == Key.None ? $"0x{VirtualKey:X}" : wpfKey.ToString());
        return string.Join(" + ", parts);
    }

    public static GlobalHotkeyConfig DefaultPlayback() => new()
    {
        Enabled = true,
        Ctrl = true,
        Alt = true,
        Shift = false,
        Win = false,
        VirtualKey = 0x7A // F11
    };

    public static GlobalHotkeyConfig DefaultRecording() => new()
    {
        Enabled = false,
        Ctrl = true,
        Alt = true,
        Shift = false,
        Win = false,
        VirtualKey = 0x7B // F12
    };
}

public sealed record AudioDeviceEntry(
    string Id,
    string SystemName,
    string CustomName,
    AudioDeviceKind Kind,
    bool IsConnected,
    bool IsSelected,
    bool IsDefault,
    AudioEndpointType EndpointType)
{
    public string DisplayName => string.IsNullOrWhiteSpace(CustomName) ? SystemName : CustomName.Trim();
}

public sealed record DeviceSwitchedEventArgs(
    AudioDeviceKind Kind,
    AudioDeviceEntry Device);
