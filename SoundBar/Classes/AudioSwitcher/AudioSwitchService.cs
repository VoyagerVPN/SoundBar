// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes;
using NAudio.CoreAudioApi;
using NLog;

namespace FluentFlyout.Classes.AudioSwitcher;

internal sealed class AudioSwitchService
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private static readonly PropertyKey FormFactorKey = new(
        new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);

    private readonly PolicyConfigClient _policyClient = new();

    public event EventHandler<DeviceSwitchedEventArgs>? DeviceSwitched;

    public IReadOnlyList<AudioDeviceEntry> GetDevices(AudioDeviceKind kind)
    {
        var settings = SettingsManager.Current;
        List<string> selectedIds = kind == AudioDeviceKind.Playback
            ? settings.AudioSwitchPlaybackIds
            : settings.AudioSwitchRecordingIds;
        HashSet<string> selectedSet = new(selectedIds, StringComparer.OrdinalIgnoreCase);

        Dictionary<string, AudioDeviceAlias> aliasesById = settings.AudioDeviceAliases
            .Where(a => !string.IsNullOrWhiteSpace(a.DeviceId))
            .GroupBy(a => a.DeviceId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        DataFlow flow = kind == AudioDeviceKind.Playback ? DataFlow.Render : DataFlow.Capture;
        List<AudioDeviceEntry> entries = [];
        HashSet<string> seenIds = new(StringComparer.OrdinalIgnoreCase);

        try
        {
            AudioComThreading.RunOnMta(() =>
            {
                using var enumerator = new MMDeviceEnumerator();
                string? defaultId = null;
                try
                {
                    using var defaultDevice = enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
                    defaultId = defaultDevice?.ID;
                }
                catch
                {
                    // No default device currently available for this flow.
                }

                foreach (var device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active | DeviceState.Unplugged))
                {
                    using (device)
                    {
                        string id = device.ID;
                        if (!seenIds.Add(id))
                            continue;

                        string systemName = SafeFriendlyName(device);
                        bool isConnected = device.State == DeviceState.Active;
                        bool isDefault = isConnected && string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                        string customName = aliasesById.TryGetValue(id, out var alias) ? alias.Alias : string.Empty;
                        AudioEndpointType endpointType = kind == AudioDeviceKind.Recording
                            ? AudioEndpointType.Other
                            : (alias?.IconOverride ?? DetectEndpointType(device));

                        if (alias != null && !string.Equals(alias.LastKnownSystemName, systemName, StringComparison.Ordinal))
                            alias.LastKnownSystemName = systemName;

                        entries.Add(new AudioDeviceEntry(
                            Id: id,
                            SystemName: systemName,
                            CustomName: customName,
                            Kind: kind,
                            IsConnected: isConnected,
                            IsSelected: selectedSet.Contains(id),
                            IsDefault: isDefault,
                            EndpointType: endpointType));
                    }
                }
            });
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to enumerate audio devices for {Kind}", kind);
        }

        // Preserve any previously selected devices that are currently NotPresent in Windows
        foreach (string selectedId in selectedIds)
        {
            if (string.IsNullOrWhiteSpace(selectedId) || !seenIds.Add(selectedId))
                continue;

            aliasesById.TryGetValue(selectedId, out var alias);
            string systemName = !string.IsNullOrWhiteSpace(alias?.LastKnownSystemName)
                ? alias.LastKnownSystemName
                : selectedId;

            entries.Add(new AudioDeviceEntry(
                Id: selectedId,
                SystemName: systemName,
                CustomName: alias?.Alias ?? string.Empty,
                Kind: kind,
                IsConnected: false,
                IsSelected: true,
                IsDefault: false,
                EndpointType: alias?.IconOverride ?? AudioEndpointType.Other));
        }

        return entries;
    }

    public AudioDeviceEntry? SwitchNext(AudioDeviceKind kind)
    {
        var settings = SettingsManager.Current;
        List<string> selectedIds = kind == AudioDeviceKind.Playback
            ? settings.AudioSwitchPlaybackIds
            : settings.AudioSwitchRecordingIds;

        var devices = GetDevices(kind);
        string? currentDefaultId = devices.FirstOrDefault(d => d.IsDefault)?.Id;

        AudioDeviceEntry? next = AudioDeviceCycleSelector.SelectNext(selectedIds, devices, currentDefaultId);
        if (next == null)
        {
            Logger.Info("Audio switch skipped for {Kind}: no connected selected devices available", kind);
            return null;
        }

        return SwitchToDevice(next.Id, kind) ? next : null;
    }

    public bool SwitchToDevice(string deviceId, AudioDeviceKind kind)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return false;

        try
        {
            bool syncComms = SettingsManager.Current.AudioSwitchSyncCommunications;
            _policyClient.SetDefaultEndpoint(deviceId, syncComms);

            var updated = GetDevices(kind).FirstOrDefault(d =>
                string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));

            if (updated != null)
            {
                Logger.Info("Switched {Kind} device to {Name} ({Id})", kind, updated.DisplayName, updated.Id);
                DeviceSwitched?.Invoke(this, new DeviceSwitchedEventArgs(kind, updated));
            }

            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to switch {Kind} device to {Id}", kind, deviceId);
            return false;
        }
    }

    public static void SetDeviceSelected(AudioDeviceEntry device, bool isSelected)
    {
        var settings = SettingsManager.Current;
        List<string> list = device.Kind == AudioDeviceKind.Playback
            ? settings.AudioSwitchPlaybackIds
            : settings.AudioSwitchRecordingIds;

        int existingIndex = list.FindIndex(id => string.Equals(id, device.Id, StringComparison.OrdinalIgnoreCase));
        if (isSelected && existingIndex < 0)
        {
            list.Add(device.Id);
            EnsureAliasRecord(device.Id, device.SystemName);
        }
        else if (!isSelected && existingIndex >= 0)
        {
            list.RemoveAt(existingIndex);
        }

        SettingsManager.SaveSettings();
    }

    public static void SetDeviceAlias(string deviceId, string systemName, string aliasText)
    {
        var record = EnsureAliasRecord(deviceId, systemName);
        record.Alias = aliasText?.Trim() ?? string.Empty;
        record.LastKnownSystemName = systemName;
        SettingsManager.SaveSettings();
    }

    public static AudioEndpointType? GetDeviceIconOverride(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return null;

        return SettingsManager.Current.AudioDeviceAliases
            .FirstOrDefault(a => string.Equals(a.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            ?.IconOverride;
    }

    public static void SetDeviceIconOverride(string deviceId, string systemName, AudioEndpointType? iconOverride)
    {
        var record = EnsureAliasRecord(deviceId, systemName);
        record.IconOverride = iconOverride;
        record.LastKnownSystemName = systemName;
        SettingsManager.SaveSettings();
    }

    public static AudioEndpointType ResolveEndpointType(string? deviceId, AudioEndpointType detectedType) =>
        GetDeviceIconOverride(deviceId) ?? detectedType;

    private static AudioDeviceAlias EnsureAliasRecord(string deviceId, string systemName)
    {
        var list = SettingsManager.Current.AudioDeviceAliases;
        var existing = list.FirstOrDefault(a => string.Equals(a.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
            return existing;

        var created = new AudioDeviceAlias
        {
            DeviceId = deviceId,
            LastKnownSystemName = systemName
        };
        list.Add(created);
        return created;
    }

    private static string SafeFriendlyName(MMDevice device)
    {
        try
        {
            return string.IsNullOrWhiteSpace(device.FriendlyName) ? device.ID : device.FriendlyName;
        }
        catch
        {
            return device.ID;
        }
    }

    private static AudioEndpointType DetectEndpointType(MMDevice device)
    {
        try
        {
            if (device.Properties.Contains(FormFactorKey))
            {
                var value = device.Properties[FormFactorKey].Value;
                if (value is uint formFactor)
                {
                    return formFactor switch
                    {
                        3 or 5 => AudioEndpointType.Headphones, // Headphones / Headset
                        1 or 2 or 6 => AudioEndpointType.Speakers,
                        8 or 9 => AudioEndpointType.DigitalDisplay, // SPDIF / DigitalDisplay
                        _ => AudioEndpointType.Speakers
                    };
                }
            }
        }
        catch
        {
            // Ignore form factor read errors.
        }

        return AudioEndpointType.Speakers;
    }
}
