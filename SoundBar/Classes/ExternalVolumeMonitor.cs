// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using NAudio.CoreAudioApi;

namespace FluentFlyoutWPF.Classes;

public class ExternalVolumeMonitor : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private const long AppCommandSuppressionWindowMs = 150;

    private readonly object _stateLock = new();
    private MMDevice? _device;
    private string? _deviceId;
    private AudioEndpointVolume? _endpointVolume;
    private float _lastVolume;
    private bool _lastMuted;
    private long _lastAppCommandVolumeTick;
    private bool _disposed;

    public event EventHandler? ExternalVolumeChanged;

    public ExternalVolumeMonitor()
    {
        AudioDeviceMonitor.Instance.DefaultDeviceChanged += OnDefaultDeviceChanged;
        AudioComThreading.RunAsyncOnMta(
            () => AttachDevice(AudioDeviceMonitor.Instance.GetDefaultRenderDevice()),
            "ExternalVolumeMonitor.InitialAttach");
    }

    /// <summary>
    /// Marks that a keyboard/shell APPCOMMAND_VOLUME_* event just opened the flyout so
    /// the resulting Core Audio notification isn't double-processed immediately after.
    /// </summary>
    public void NotifyAppCommandVolumeActivity()
    {
        Volatile.Write(ref _lastAppCommandVolumeTick, Environment.TickCount64);
    }

    internal static bool ShouldNotifyVolumeChange(
        Guid eventContext,
        bool volumeOrMuteChanged,
        long nowTick,
        long lastAppCommandVolumeTick)
    {
        if (!volumeOrMuteChanged)
            return false;

        if (eventContext == AudioEventContext.SoundBar)
            return false;

        if (lastAppCommandVolumeTick != 0 && unchecked(nowTick - lastAppCommandVolumeTick) < AppCommandSuppressionWindowMs)
            return false;

        return true;
    }

    private void AttachDevice(MMDevice? device)
    {
        AudioComThreading.RunOnMta(() =>
        {
            string? newDeviceId = null;
            if (device != null)
            {
                try
                {
                    newDeviceId = device.ID;
                }
                catch
                {
                    AudioComThreading.DisposeDeviceAsync(device, "ExternalVolumeMonitor.InvalidDevice");
                    return;
                }
            }

            lock (_stateLock)
            {
                if (_disposed)
                {
                    AudioComThreading.DisposeDeviceAsync(device, "ExternalVolumeMonitor.Disposed");
                    return;
                }

                if (newDeviceId != null
                    && _deviceId != null
                    && string.Equals(_deviceId, newDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    if (!ReferenceEquals(_device, device))
                        AudioComThreading.DisposeDeviceAsync(device, "ExternalVolumeMonitor.DuplicateDevice");
                    return;
                }
            }

            DetachDevice();

            if (device == null)
                return;

            try
            {
                var endpointVolume = device.AudioEndpointVolume;
                float initialVolume = endpointVolume.MasterVolumeLevelScalar;
                bool initialMuted = endpointVolume.Mute;
                endpointVolume.OnVolumeNotification += OnVolumeNotification;

                bool keep;
                lock (_stateLock)
                {
                    keep = !_disposed;
                    if (keep)
                    {
                        _device = device;
                        _deviceId = newDeviceId;
                        _endpointVolume = endpointVolume;
                        _lastVolume = initialVolume;
                        _lastMuted = initialMuted;
                    }
                }

                if (!keep)
                {
                    try { endpointVolume.OnVolumeNotification -= OnVolumeNotification; } catch { }
                    AudioComThreading.DisposeDeviceAsync(device, "ExternalVolumeMonitor.DisposedAfterAttach");
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to watch volume of device {0}", newDeviceId ?? "<unknown>");
                AudioComThreading.DisposeDeviceAsync(device, "ExternalVolumeMonitor.AttachFailed");
            }
        });
    }

    private void DetachDevice()
    {
        MMDevice? device;
        AudioEndpointVolume? endpointVolume;

        lock (_stateLock)
        {
            device = _device;
            endpointVolume = _endpointVolume;
            _device = null;
            _deviceId = null;
            _endpointVolume = null;
        }

        if (endpointVolume != null)
        {
            try
            {
                endpointVolume.OnVolumeNotification -= OnVolumeNotification;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to unsubscribe from device volume notifications");
            }
        }

        if (device != null)
            AudioComThreading.DisposeDeviceAsync(device, "ExternalVolumeMonitor.DetachDevice");
    }

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs e)
    {
        AudioComThreading.RunAsyncOnMta(
            () => AttachDevice(AudioDeviceMonitor.Instance.GetDeviceById(e.DeviceId)),
            "ExternalVolumeMonitor.DefaultDeviceChanged");
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data)
    {
        bool changed;
        lock (_stateLock)
        {
            if (_disposed)
                return;

            // the volume mixer writes the same volume back when syncing
            changed = MathF.Abs(data.MasterVolume - _lastVolume) > 0.001f || data.Muted != _lastMuted;
            _lastVolume = data.MasterVolume;
            _lastMuted = data.Muted;
        }

        if (!ShouldNotifyVolumeChange(
                data.EventContext,
                changed,
                Environment.TickCount64,
                Volatile.Read(ref _lastAppCommandVolumeTick)))
            return;

#if DEBUG
        Logger.Debug(
            "External volume change detected: {0:P0}, muted: {1}, context: {2}",
            data.MasterVolume,
            data.Muted,
            data.EventContext);
#endif
        ExternalVolumeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        lock (_stateLock)
            _disposed = true;

        AudioDeviceMonitor.Instance.DefaultDeviceChanged -= OnDefaultDeviceChanged;
        DetachDevice();

        GC.SuppressFinalize(this);
    }
}