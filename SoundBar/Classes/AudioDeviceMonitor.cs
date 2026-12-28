// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using System.Runtime.InteropServices;

namespace FluentFlyoutWPF.Classes;

public class AudioDeviceMonitor : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static AudioDeviceMonitor? _instance;
    private static readonly object _instanceLock = new();

    private MMDeviceEnumerator? _deviceEnumerator;
    private AudioDeviceNotificationClient? _notificationClient;

    public event EventHandler<DefaultDeviceChangedEventArgs>? DefaultDeviceChanged;
    public event EventHandler? DeviceListChanged;

    public static AudioDeviceMonitor Instance
    {
        get
        {
            if (_instance == null)
            {
                lock (_instanceLock)
                {
                    _instance ??= new AudioDeviceMonitor();
                }
            }
            return _instance;
        }
    }

    private AudioDeviceMonitor()
    {
        Initialize();
    }

    private void Initialize()
    {
        try
        {
            AudioComThreading.RunOnMta(() =>
            {
                _deviceEnumerator = new MMDeviceEnumerator();
                _notificationClient = new AudioDeviceNotificationClient();
                _notificationClient.DefaultDeviceChanged += OnDefaultDeviceChanged;
                _notificationClient.DeviceListChanged += OnDeviceListChanged;
                _deviceEnumerator.RegisterEndpointNotificationCallback(_notificationClient);
            });

            Logger.Info("Audio device monitoring initialized");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to initialize audio device monitoring");
        }
    }

    internal static bool ShouldHandleDefaultDeviceChange(DataFlow dataFlow, Role role) =>
        dataFlow == DataFlow.Render && role is Role.Multimedia or Role.Console;

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs e)
    {
        // Windows 10/11 can deliver playback default changes on either Console or Multimedia
        // (and coalesce rapid PolicyConfig switches), so handle both render playback roles.
        if (!ShouldHandleDefaultDeviceChange(e.DataFlow, e.Role))
            return;

        Logger.Info("Default audio output device changed ({0})", e.Role);
        // Never invoke subscribers synchronously inside MMDevApi's IMMNotificationClient callback:
        // calling back into IMMDeviceEnumerator / IAudioEndpointVolume from that thread can deadlock WASAPI.
        AudioComThreading.RunAsyncOnMta(() => DefaultDeviceChanged?.Invoke(this, e), "DefaultDeviceChanged");
    }

    private void OnDeviceListChanged(object? sender, EventArgs e)
    {
        AudioComThreading.RunAsyncOnMta(() => DeviceListChanged?.Invoke(this, EventArgs.Empty), "DeviceListChanged");
    }

    public IReadOnlyList<MMDevice> GetActiveRenderDevices()
    {
        try
        {
            return AudioComThreading.RunOnMta<IReadOnlyList<MMDevice>>(() =>
            {
                if (_deviceEnumerator == null)
                    return [];

                return _deviceEnumerator
                    .EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                    .ToList();
            });
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Failed to enumerate active render devices");
            return [];
        }
    }

    public void NotifyDefaultRenderDeviceChanged(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return;

        DefaultDeviceChanged?.Invoke(this, new DefaultDeviceChangedEventArgs(DataFlow.Render, Role.Multimedia, deviceId));
    }

    public string? GetDefaultRenderDeviceId()
    {
        try
        {
            return AudioComThreading.RunOnMta(() =>
            {
                using var device = _deviceEnumerator?.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                return device?.ID;
            });
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to get default render device id");
            return null;
        }
    }

    public MMDevice? GetDefaultRenderDevice()
    {
        try
        {
            return AudioComThreading.RunOnMta(() =>
            {
                var device = _deviceEnumerator?.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                Logger.Debug("New device: {0}", device);
                return device;
            });
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to get default render device");
            return null;
        }
    }

    private static readonly PropertyKey PKEY_AudioEndpoint_FormFactor = new(
        new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);

    public static AudioEndpointType GetEndpointType(MMDevice? device)
    {
        if (device == null)
            return AudioEndpointType.Speakers;

        try
        {
            return AudioComThreading.RunOnMta(() =>
            {
                var prop = device.Properties[PKEY_AudioEndpoint_FormFactor];
                if (prop.Value is uint formFactor)
                {
                    return formFactor switch
                    {
                        3 or 5 => AudioEndpointType.Headphones,  // Headphones or Headset
                        9 => AudioEndpointType.DigitalDisplay,     // HDMI / DisplayPort
                        1 => AudioEndpointType.Speakers,
                        _ => AudioEndpointType.Other
                    };
                }

                return AudioEndpointType.Speakers;
            });
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Failed to read audio endpoint form factor");
        }

        return AudioEndpointType.Speakers;
    }

    public MMDevice? GetDeviceById(string deviceId)
    {
        try
        {
            return AudioComThreading.RunOnMta(() =>
            {
                var device = _deviceEnumerator?.GetDevice(deviceId);
                Logger.Debug("Got device by id {0}: {1}", deviceId, device);
                return device;
            });
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to get device by id {0}", deviceId);
            // TODO: we could investigate if returning GetDefaultRenderDevice() works as a fallback for returning null
            return null;
        }
    }

    public void Dispose()
    {
        var notificationClient = _notificationClient;
        var deviceEnumerator = _deviceEnumerator;
        _notificationClient = null;
        _deviceEnumerator = null;

        if (notificationClient != null)
        {
            notificationClient.DefaultDeviceChanged -= OnDefaultDeviceChanged;
            notificationClient.DeviceListChanged -= OnDeviceListChanged;
        }

        if (deviceEnumerator != null)
        {
            AudioComThreading.RunAsyncOnMta(() =>
            {
                if (notificationClient != null)
                {
                    try
                    {
                        deviceEnumerator.UnregisterEndpointNotificationCallback(notificationClient);
                    }
                    catch (Exception ex)
                    {
                        Logger.Error(ex, "Failed to unregister device notification callback");
                    }
                }

                try
                {
                    deviceEnumerator.Dispose();
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "Failed to dispose device enumerator");
                }
            }, "AudioDeviceMonitor.Dispose");
        }

        GC.SuppressFinalize(this);
    }
}

// classes to handle audio device notifications
public class AudioDeviceNotificationClient : IMMNotificationClient
{
    public event EventHandler<DefaultDeviceChangedEventArgs>? DefaultDeviceChanged;
    public event EventHandler? DeviceListChanged;

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        DefaultDeviceChanged?.Invoke(this, new DefaultDeviceChangedEventArgs(flow, role, defaultDeviceId));
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) =>
        DeviceListChanged?.Invoke(this, EventArgs.Empty);

    public void OnDeviceAdded(string pwstrDeviceId) =>
        DeviceListChanged?.Invoke(this, EventArgs.Empty);

    public void OnDeviceRemoved(string deviceId) =>
        DeviceListChanged?.Invoke(this, EventArgs.Empty);

    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
}

public class DefaultDeviceChangedEventArgs(DataFlow dataFlow, Role role, string deviceId) : EventArgs
{
    public DataFlow DataFlow { get; } = dataFlow;
    public Role Role { get; } = role;
    public string DeviceId { get; } = deviceId;
}