// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyout.Classes.AudioSwitcher;

internal static class AudioDeviceCycleSelector
{
    /// <summary>
    /// Picks the next connected device in the user's selected cycle.
    /// Disconnected devices remain in the selected list so they automatically participate again when reconnected.
    /// </summary>
    public static AudioDeviceEntry? SelectNext(
        IReadOnlyList<string> selectedDeviceIds,
        IReadOnlyList<AudioDeviceEntry> connectedDevices,
        string? currentDefaultDeviceId)
    {
        if (selectedDeviceIds.Count == 0 || connectedDevices.Count == 0)
            return null;

        Dictionary<string, AudioDeviceEntry> connectedById = new(StringComparer.OrdinalIgnoreCase);
        foreach (AudioDeviceEntry device in connectedDevices)
        {
            if (device.IsConnected && !string.IsNullOrWhiteSpace(device.Id))
                connectedById[device.Id] = device;
        }

        List<AudioDeviceEntry> cycle = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (string id in selectedDeviceIds)
        {
            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
                continue;

            if (connectedById.TryGetValue(id, out AudioDeviceEntry? device))
                cycle.Add(device);
        }

        if (cycle.Count == 0)
            return null;

        if (cycle.Count == 1)
            return cycle[0];

        if (!string.IsNullOrWhiteSpace(currentDefaultDeviceId))
        {
            for (int i = 0; i < cycle.Count; i++)
            {
                if (string.Equals(cycle[i].Id, currentDefaultDeviceId, StringComparison.OrdinalIgnoreCase))
                    return cycle[(i + 1) % cycle.Count];
            }
        }

        return cycle[0];
    }
}
