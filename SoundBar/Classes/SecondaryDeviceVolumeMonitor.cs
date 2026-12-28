// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Settings;
using NAudio.CoreAudioApi;

namespace FluentFlyoutWPF.Classes;

internal sealed record SecondaryDeviceVolumeEventArgs(
    string DeviceId,
    string DisplayName,
    AudioEndpointType EndpointType,
    float Volume,
    bool IsMuted);

/// <summary>
/// Watches all active Windows render devices and emits notifications when a NON-default device's
/// volume or mute state changes (e.g., twisting the physical volume wheel on connected headphones
/// while speakers are the active default playback device).
/// </summary>
internal sealed class SecondaryDeviceVolumeMonitor : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private sealed class WatchedDevice
    {
        public string Id { get; }
        public string FriendlyName { get; }
        public AudioEndpointType RawEndpointType { get; }
        public MMDevice Device { get; }
        public AudioEndpointVolume EndpointVolume { get; }
        public AudioEndpointVolumeNotificationDelegate Handler { get; }
        public float LastVolume;
        public bool LastMuted;

        public WatchedDevice(
            string id,
            string friendlyName,
            AudioEndpointType rawEndpointType,
            MMDevice device,
            AudioEndpointVolume endpointVolume,
            float volume,
            bool muted,
            AudioEndpointVolumeNotificationDelegate handler)
        {
            Id = id;
            FriendlyName = friendlyName;
            RawEndpointType = rawEndpointType;
            Device = device;
            EndpointVolume = endpointVolume;
            LastVolume = volume;
            LastMuted = muted;
            Handler = handler;
        }

        public void DetachAndDisposeAsync(string context)
        {
            try
            {
                EndpointVolume.OnVolumeNotification -= Handler;
            }
            catch { }

            AudioComThreading.DisposeDeviceAsync(Device, context);
        }
    }

    private readonly object _lock = new();
    private readonly Dictionary<string, WatchedDevice> _watched = new(StringComparer.OrdinalIgnoreCase);
    private string? _defaultDeviceId;
    private bool _disposed;
    private int _refreshRequested;
    private int _refreshRunning;

    public event EventHandler<SecondaryDeviceVolumeEventArgs>? SecondaryVolumeChanged;

    public SecondaryDeviceVolumeMonitor()
    {
        AudioDeviceMonitor.Instance.DefaultDeviceChanged += OnDefaultDeviceChanged;
        AudioDeviceMonitor.Instance.DeviceListChanged += OnDeviceListChanged;
        ScheduleRefreshWatchedDevices();
    }

    private static readonly string[] ChatChannelSuffixes =
    [
        " - chat",
        " - communications",
        " - hands-free",
        " - hands-free ag audio",
        " chat",
        " hands-free"
    ];

    private static readonly string[] PrimaryChannelSuffixes =
    [
        " - game",
        " - stereo",
        " - media",
        " - gaming"
    ];

    /// <summary>
    /// Extracts the underlying hardware family name from a Windows Core Audio FriendlyName
    /// (e.g. "Наушники | Чат (BlackShark V3 Pro - Chat)" -> ("BlackShark V3 Pro", IsChatChannel: true)).
    /// </summary>
    internal static (string Family, bool IsChatChannel) ParseHardwareFamily(string? friendlyName)
    {
        if (string.IsNullOrWhiteSpace(friendlyName))
            return (string.Empty, false);

        string candidate = friendlyName.Trim();
        int openParen = candidate.LastIndexOf('(');
        int closeParen = candidate.LastIndexOf(')');
        if (openParen >= 0 && closeParen > openParen)
            candidate = candidate[(openParen + 1)..closeParen].Trim();

        // Strip Windows duplicate USB index prefix like "2- Razer Nommo Pro"
        int dashIdx = candidate.IndexOf("- ", StringComparison.Ordinal);
        if (dashIdx > 0 && dashIdx <= 3 && candidate[..dashIdx].All(char.IsDigit))
            candidate = candidate[(dashIdx + 2)..].Trim();

        foreach (string suffix in ChatChannelSuffixes)
        {
            if (candidate.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && candidate.Length > suffix.Length)
                return (candidate[..^suffix.Length].Trim(), true);
        }

        foreach (string suffix in PrimaryChannelSuffixes)
        {
            if (candidate.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && candidate.Length > suffix.Length)
                return (candidate[..^suffix.Length].Trim(), false);
        }

        return (candidate, false);
    }

    /// <summary>
    /// Suppresses companion chat/communications channels of dual-endpoint headsets (e.g. BlackShark V3 Pro - Chat)
    /// when their sibling primary/Game channel is either the default playback device or another active secondary device,
    /// preventing duplicate/teleporting SecondaryVolumeWindow popups when one physical wheel adjusts both channels.
    /// </summary>
    internal static bool IsSuppressedSiblingChannel(
        string deviceId,
        string? defaultDeviceId,
        IReadOnlyDictionary<string, string> watchedFriendlyNamesById)
    {
        if (string.IsNullOrWhiteSpace(deviceId)
            || !watchedFriendlyNamesById.TryGetValue(deviceId, out string? friendlyName))
        {
            return false;
        }

        var (family, isChat) = ParseHardwareFamily(friendlyName);
        if (string.IsNullOrWhiteSpace(family))
            return false;

        // If the current default device belongs to the same physical headset family, never pop up
        // a separate "secondary device" flyout for its companion channel.
        if (!string.IsNullOrWhiteSpace(defaultDeviceId)
            && watchedFriendlyNamesById.TryGetValue(defaultDeviceId, out string? defaultFriendly))
        {
            var (defaultFamily, _) = ParseHardwareFamily(defaultFriendly);
            if (!string.IsNullOrWhiteSpace(defaultFamily)
                && string.Equals(family, defaultFamily, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // When another device (e.g. speakers) is default and a dual-endpoint headset wheel turns both
        // Game and Chat simultaneously, suppress the Chat channel if its primary/Game sibling is active.
        if (isChat)
        {
            foreach (var kvp in watchedFriendlyNamesById)
            {
                if (string.Equals(kvp.Key, deviceId, StringComparison.OrdinalIgnoreCase))
                    continue;

                var (otherFamily, otherIsChat) = ParseHardwareFamily(kvp.Value);
                if (!otherIsChat
                    && !string.IsNullOrWhiteSpace(otherFamily)
                    && string.Equals(family, otherFamily, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static bool ShouldNotifySecondaryChange(
        string deviceId,
        string? defaultDeviceId,
        float previousVolume,
        bool previousMuted,
        float currentVolume,
        bool currentMuted)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return false;

        if (!string.IsNullOrWhiteSpace(defaultDeviceId)
            && string.Equals(deviceId, defaultDeviceId, StringComparison.OrdinalIgnoreCase))
            return false;

        return MathF.Abs(currentVolume - previousVolume) > 0.0005f || currentMuted != previousMuted;
    }

    public bool TrySetDeviceVolume(string deviceId, float volume)
    {
        AudioEndpointVolume? endpointVolume;
        float clamped = Math.Clamp(volume, 0f, 1f);
        bool shouldMute = clamped <= 0f;
        bool updateMute;

        lock (_lock)
        {
            if (_disposed || !_watched.TryGetValue(deviceId, out var entry))
                return false;

            endpointVolume = entry.EndpointVolume;
            entry.LastVolume = clamped;
            updateMute = entry.LastMuted != shouldMute;
            if (updateMute)
                entry.LastMuted = shouldMute;
        }

        try
        {
            AudioComThreading.RunOnMta(() =>
            {
                endpointVolume.MasterVolumeLevelScalar = clamped;
                if (updateMute)
                    endpointVolume.Mute = shouldMute;
            });
            return true;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to set volume for secondary device {0}", deviceId);
            return false;
        }
    }

    public bool TryToggleDeviceMute(string deviceId, out bool newMuted)
    {
        newMuted = false;
        AudioEndpointVolume? endpointVolume;
        WatchedDevice? entry;

        lock (_lock)
        {
            if (_disposed || !_watched.TryGetValue(deviceId, out entry))
                return false;

            endpointVolume = entry.EndpointVolume;
        }

        try
        {
            bool toggled = AudioComThreading.RunOnMta(() =>
            {
                bool next = !endpointVolume.Mute;
                endpointVolume.Mute = next;
                return next;
            });
            newMuted = toggled;
            lock (_lock)
            {
                if (!_disposed && _watched.TryGetValue(deviceId, out var current) && ReferenceEquals(current, entry))
                    current.LastMuted = toggled;
            }
            return true;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to toggle mute for secondary device {0}", deviceId);
            return false;
        }
    }

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs e)
    {
        if (!AudioDeviceMonitor.ShouldHandleDefaultDeviceChange(e.DataFlow, e.Role))
            return;

        lock (_lock)
            _defaultDeviceId = e.DeviceId;
    }

    private void OnDeviceListChanged(object? sender, EventArgs e)
    {
        ScheduleRefreshWatchedDevices();
    }

    public void ScheduleRefreshWatchedDevices()
    {
        Volatile.Write(ref _refreshRequested, 1);
        if (Interlocked.CompareExchange(ref _refreshRunning, 1, 0) != 0)
            return;

        AudioComThreading.RunAsyncOnMta(RunCoalescedRefreshLoop, "SecondaryDeviceVolumeMonitor.Refresh");
    }

    private void RunCoalescedRefreshLoop()
    {
        try
        {
            while (Interlocked.Exchange(ref _refreshRequested, 0) != 0)
            {
                lock (_lock)
                {
                    if (_disposed)
                        return;
                }

                RefreshWatchedDevicesCore();
            }
        }
        finally
        {
            Volatile.Write(ref _refreshRunning, 0);

            bool shouldRestart = Volatile.Read(ref _refreshRequested) != 0;
            if (shouldRestart)
            {
                lock (_lock)
                    shouldRestart = !_disposed;

                if (shouldRestart && Interlocked.CompareExchange(ref _refreshRunning, 1, 0) == 0)
                    AudioComThreading.RunAsyncOnMta(RunCoalescedRefreshLoop, "SecondaryDeviceVolumeMonitor.Refresh");
            }
        }
    }

    public void RefreshWatchedDevices()
    {
        AudioComThreading.RunOnMta(RefreshWatchedDevicesCore);
    }

    private void RefreshWatchedDevicesCore()
    {
        var activeDevices = AudioDeviceMonitor.Instance.GetActiveRenderDevices();
        string? latestDefault = AudioDeviceMonitor.Instance.GetDefaultRenderDeviceId();

        HashSet<string> existingIds;
        lock (_lock)
        {
            if (_disposed)
            {
                DisposeDevicesOutsideLock(activeDevices);
                return;
            }

            existingIds = new HashSet<string>(_watched.Keys, StringComparer.OrdinalIgnoreCase);
        }

        var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var newlyPrepared = new List<WatchedDevice>();
        var unusedDevices = new List<MMDevice>();

        // Activate AudioEndpointVolume and read properties OUTSIDE _lock on this MTA thread,
        // so WASAPI callbacks and COM unregistration can never invert lock order with _lock.
        foreach (var device in activeDevices)
        {
            string deviceId;
            try
            {
                deviceId = device.ID;
            }
            catch
            {
                unusedDevices.Add(device);
                continue;
            }

            activeIds.Add(deviceId);
            if (existingIds.Contains(deviceId))
            {
                unusedDevices.Add(device);
                continue;
            }

            try
            {
                string friendlyName = device.FriendlyName;
                AudioEndpointType rawType = AudioDeviceMonitor.GetEndpointType(device);
                AudioEndpointVolume endpointVolume = device.AudioEndpointVolume;
                endpointVolume.NotificationGuid = AudioEventContext.SoundBar;
                float initialVolume = endpointVolume.MasterVolumeLevelScalar;
                bool initialMuted = endpointVolume.Mute;

                AudioEndpointVolumeNotificationDelegate handler = data => OnDeviceVolumeNotification(deviceId, data);
                endpointVolume.OnVolumeNotification += handler;
                newlyPrepared.Add(new WatchedDevice(
                    deviceId,
                    friendlyName,
                    rawType,
                    device,
                    endpointVolume,
                    initialVolume,
                    initialMuted,
                    handler));
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Failed to watch secondary render device");
                unusedDevices.Add(device);
            }
        }

        var staleEntries = new List<WatchedDevice>();
        string summaryDefault;
        int watchedCount;
        string summaryDevices;

        lock (_lock)
        {
            if (_disposed)
            {
                staleEntries.AddRange(newlyPrepared);
                staleEntries.AddRange(_watched.Values);
                _watched.Clear();
                summaryDefault = _defaultDeviceId ?? "<none>";
                watchedCount = 0;
                summaryDevices = string.Empty;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(latestDefault))
                    _defaultDeviceId = latestDefault;

                foreach (string staleId in _watched.Keys.Where(id => !activeIds.Contains(id)).ToList())
                {
                    staleEntries.Add(_watched[staleId]);
                    _watched.Remove(staleId);
                }

                foreach (var prepared in newlyPrepared)
                {
                    if (_watched.ContainsKey(prepared.Id))
                        staleEntries.Add(prepared);
                    else
                        _watched[prepared.Id] = prepared;
                }

                summaryDefault = _defaultDeviceId ?? "<none>";
                watchedCount = _watched.Count;
                summaryDevices = string.Join(
                    ", ",
                    _watched.Values.Select(w => $"{w.FriendlyName} [{Math.Round(w.LastVolume * 100)}%]"));
            }
        }

        // Dispose all unused and removed COM devices completely outside _lock.
        DisposeDevicesOutsideLock(unusedDevices);
        foreach (var entry in staleEntries)
            entry.DetachAndDisposeAsync("SecondaryDeviceVolumeMonitor.StaleDevice");

        if (watchedCount > 0 || !string.IsNullOrEmpty(summaryDevices))
        {
            Logger.Info(
                "SecondaryDeviceVolumeMonitor watching {Count} active render devices (default={DefaultId}): {Devices}",
                watchedCount,
                summaryDefault,
                summaryDevices);
        }
    }

    private static void DisposeDevicesOutsideLock(IEnumerable<MMDevice> devices)
    {
        foreach (var d in devices)
            AudioComThreading.DisposeDeviceAsync(d, "SecondaryDeviceVolumeMonitor.UnusedDevice");
    }

    private void OnDeviceVolumeNotification(string deviceId, AudioVolumeNotificationData data)
    {
        float previousVolume;
        bool previousMuted;
        string? cachedDefaultId;
        string friendlyName;
        AudioEndpointType rawEndpointType;

        // Keep the WASAPI OnNotify callback completely free of COM calls so it returns immediately.
        lock (_lock)
        {
            if (_disposed || !_watched.TryGetValue(deviceId, out var entry))
                return;

            previousVolume = entry.LastVolume;
            previousMuted = entry.LastMuted;
            entry.LastVolume = data.MasterVolume;
            entry.LastMuted = data.Muted;

            cachedDefaultId = _defaultDeviceId;
            friendlyName = entry.FriendlyName;
            rawEndpointType = entry.RawEndpointType;
        }

        if (MathF.Abs(data.MasterVolume - previousVolume) <= 0.0005f && data.Muted == previousMuted)
            return;

        float currentVolume = data.MasterVolume;
        bool currentMuted = data.Muted;

        AudioComThreading.RunAsyncOnMta(() =>
        {
            // Refresh default id against live Windows state outside OnNotify and outside _lock
            // so switching default never flashes a false secondary popup.
            string? liveDefaultId = AudioDeviceMonitor.Instance.GetDefaultRenderDeviceId() ?? cachedDefaultId;

            Dictionary<string, string> watchedNames;
            lock (_lock)
            {
                if (_disposed)
                    return;
                _defaultDeviceId = liveDefaultId;
                watchedNames = _watched.ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value.FriendlyName,
                    StringComparer.OrdinalIgnoreCase);
            }

            if (!ShouldNotifySecondaryChange(deviceId, liveDefaultId, previousVolume, previousMuted, currentVolume, currentMuted))
                return;

            if (IsSuppressedSiblingChannel(deviceId, liveDefaultId, watchedNames))
                return;

            string displayName = ResolveDisplayName(deviceId, friendlyName);
            AudioEndpointType endpointType = AudioSwitchService.ResolveEndpointType(deviceId, rawEndpointType);

            var args = new SecondaryDeviceVolumeEventArgs(
                deviceId,
                displayName,
                endpointType,
                Math.Clamp(currentVolume, 0f, 1f),
                currentMuted);

            Logger.Info(
                "Secondary device volume changed: {Name} -> {Percent}% (muted={Muted})",
                args.DisplayName,
                (int)Math.Round(args.Volume * 100f),
                args.IsMuted);
            SecondaryVolumeChanged?.Invoke(this, args);
        }, "SecondaryDeviceVolumeMonitor.Notify");
    }

    private static string ResolveDisplayName(string deviceId, string fallbackFriendlyName)
    {
        var alias = SettingsManager.Current.AudioDeviceAliases
            .FirstOrDefault(a => string.Equals(a.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(alias?.Alias))
            return alias.Alias;

        return string.IsNullOrWhiteSpace(fallbackFriendlyName) ? "Audio Device" : fallbackFriendlyName;
    }

    public void Dispose()
    {
        AudioDeviceMonitor.Instance.DefaultDeviceChanged -= OnDefaultDeviceChanged;
        AudioDeviceMonitor.Instance.DeviceListChanged -= OnDeviceListChanged;

        List<WatchedDevice> toDispose;
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
            toDispose = _watched.Values.ToList();
            _watched.Clear();
        }

        foreach (var entry in toDispose)
            entry.DetachAndDisposeAsync("SecondaryDeviceVolumeMonitor.Dispose");
    }
}
