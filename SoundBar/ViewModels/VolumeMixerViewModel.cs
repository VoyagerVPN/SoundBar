// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Utils;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Models;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;

namespace FluentFlyoutWPF.ViewModels;

/// <summary>
/// Event-driven ViewModel for the volume mixer, exposing master volume and per-application audio sessions.
/// Master state stays synced 24/7 via Core Audio callbacks (zero polling timers); per-application sessions
/// and IAudioSessionManager2/IAudioSessionEvents subscriptions are held only while the mixer is expanded.
/// </summary>
public partial class VolumeMixerViewModel : ObservableObject, IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private MMDevice? _device;
    private string? _deviceId;
    private AudioEndpointVolume? _endpointVolume;
    private MMDevice? _sessionManagerDevice;
    private AudioSessionManager? _sessionManager;
    private bool _isSyncingFromDevice;
    private bool _sessionRefreshQueued;
    private bool _disposed;

    [ObservableProperty]
    public partial float MasterVolume { get; set; }

    [ObservableProperty]
    public partial bool IsMasterMuted { get; set; }

    [ObservableProperty]
    public partial string DeviceName { get; set; }

    [ObservableProperty]
    public partial AudioEndpointType EndpointType { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public string? CurrentDeviceId => _deviceId;

    public ObservableCollection<AudioSessionModel> Sessions { get; } = [];
    public event EventHandler? SessionVolumeChanged;
    public event EventHandler? ActiveDeviceChanged;
    public event EventHandler? MasterVolumeObserved;

    public VolumeMixerViewModel()
    {
        DeviceName = string.Empty;
        AudioDeviceMonitor.Instance.DefaultDeviceChanged += OnDefaultDeviceChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        AttachDevice(AudioDeviceMonitor.Instance.GetDefaultRenderDevice());
    }

    partial void OnIsExpandedChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;

        if (newValue)
            RefreshSessions();
        else
            ReleaseSessionsAndWatcher();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (_disposed || e.Mode != PowerModes.Resume)
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;

        dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
                SyncDefaultDevice();
        });
    }

    private void AttachDevice(MMDevice? device)
    {
        string? newDeviceId = device == null
            ? null
            : AudioComThreading.RunOnMta(() =>
            {
                try { return device.ID; }
                catch { return null; }
            });

        if (device != null
            && newDeviceId != null
            && _device != null
            && string.Equals(_deviceId, newDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            if (!ReferenceEquals(_device, device))
                AudioComThreading.DisposeDeviceAsync(device, "VolumeMixerViewModel.DuplicateDevice");

            RefreshEndpointMetadata();
            SyncMasterFromDevice();
            return;
        }

        var previous = _device;
        var previousEndpoint = _endpointVolume;
        _device = device;
        _deviceId = newDeviceId;
        _endpointVolume = null;

        ReleaseSessionsAndWatcher();

        if (previous != null && !ReferenceEquals(previous, device))
        {
            DetachDeviceVolumeNotification(previousEndpoint);
            AudioComThreading.DisposeDeviceAsync(previous, "VolumeMixerViewModel.PreviousDevice");
        }

        if (_device == null || _deviceId == null)
        {
            if (_device != null)
            {
                AudioComThreading.DisposeDeviceAsync(_device, "VolumeMixerViewModel.InvalidDevice");
                _device = null;
            }
            DeviceName = string.Empty;
            EndpointType = AudioEndpointType.Speakers;
            ApplyMasterStateFromDevice(0f, false);
            ActiveDeviceChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var (friendlyName, endpointType, endpointVolume) = AudioComThreading.RunOnMta(() =>
        {
            string name = _device.FriendlyName;
            AudioEndpointType type = ResolveDeviceEndpointType(_device, _deviceId);
            AudioEndpointVolume? ev = null;
            try
            {
                ev = _device.AudioEndpointVolume;
                ev.NotificationGuid = AudioEventContext.SoundBar;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to subscribe to real-time volume notifications for {0}", name);
            }
            return (name, type, ev);
        });

        _endpointVolume = endpointVolume;
        if (_endpointVolume != null)
            _endpointVolume.OnVolumeNotification += OnEndpointVolumeNotification;

        DeviceName = friendlyName;
        EndpointType = endpointType;
        SyncMasterFromDevice();

        if (IsExpanded)
            RefreshSessions();

        ActiveDeviceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void DetachDeviceVolumeNotification(AudioEndpointVolume? endpointVolume)
    {
        if (endpointVolume == null)
            return;

        try
        {
            endpointVolume.OnVolumeNotification -= OnEndpointVolumeNotification;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to unsubscribe from volume notifications");
        }
    }

    private void OnEndpointVolumeNotification(AudioVolumeNotificationData data)
    {
        if (_disposed)
            return;

        float volume = data.MasterVolume;
        bool muted = data.Muted;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;

        dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
                return;

            if (ApplyMasterStateFromDevice(volume, muted))
                MasterVolumeObserved?.Invoke(this, EventArgs.Empty);
        });
    }

    private static AudioEndpointType ResolveDeviceEndpointType(MMDevice device, string deviceId) =>
        AudioSwitchService.ResolveEndpointType(deviceId, AudioDeviceMonitor.GetEndpointType(device));

    internal static bool HasDefaultDeviceChanged(string? currentDeviceId, string? systemDefaultDeviceId)
    {
        if (string.IsNullOrWhiteSpace(currentDeviceId) && string.IsNullOrWhiteSpace(systemDefaultDeviceId))
            return false;

        return !string.Equals(currentDeviceId, systemDefaultDeviceId, StringComparison.OrdinalIgnoreCase);
    }

    public void RefreshEndpointMetadata()
    {
        var device = _device;
        var deviceId = _deviceId;
        if (device == null || deviceId == null)
            return;

        try
        {
            var (name, type) = AudioComThreading.RunOnMta(() =>
                (device.FriendlyName, ResolveDeviceEndpointType(device, deviceId)));
            DeviceName = name;
            EndpointType = type;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to refresh audio endpoint metadata");
        }
    }

    public void SyncDefaultDevice(string? preferredDeviceId = null)
    {
        MMDevice? target = !string.IsNullOrWhiteSpace(preferredDeviceId)
            ? AudioDeviceMonitor.Instance.GetDeviceById(preferredDeviceId) ?? AudioDeviceMonitor.Instance.GetDefaultRenderDevice()
            : AudioDeviceMonitor.Instance.GetDefaultRenderDevice();

        AttachDevice(target);
    }

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs e)
    {
        Logger.Info("Default render device changed, reattaching volume mixer");

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;

        dispatcher.InvokeAsync(() =>
        {
            if (!_disposed)
                SyncDefaultDevice(e.DeviceId);
        });
    }

    private void OnSessionVolumeChanged(object? sender, EventArgs e)
    {
        SessionVolumeChanged?.Invoke(sender, e);
    }

    private void OnSessionDisconnected(object? sender, EventArgs e)
    {
        if (_disposed || sender is not AudioSessionModel model)
            return;

        if (Sessions.Remove(model))
        {
            model.VolumeChanged -= OnSessionVolumeChanged;
            model.Disconnected -= OnSessionDisconnected;
            model.Dispose();
        }
    }

    private void OnAudioSessionCreated(object? sender, IAudioSessionControl newSession)
    {
        if (_disposed || !IsExpanded)
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;

        dispatcher.BeginInvoke(() =>
        {
            if (_disposed || !IsExpanded || _sessionRefreshQueued)
                return;

            _sessionRefreshQueued = true;
            dispatcher.BeginInvoke(() =>
            {
                _sessionRefreshQueued = false;
                if (!_disposed && IsExpanded)
                    RefreshSessions();
            }, System.Windows.Threading.DispatcherPriority.Background);
        });
    }

    private void ClearSessions()
    {
        foreach (var session in Sessions)
        {
            session.VolumeChanged -= OnSessionVolumeChanged;
            session.Disconnected -= OnSessionDisconnected;
            session.Dispose();
        }

        Sessions.Clear();
    }

    private void ReleaseSessionsAndWatcher()
    {
        ClearSessions();

        var oldManager = _sessionManager;
        var oldDevice = _sessionManagerDevice;
        _sessionManager = null;
        _sessionManagerDevice = null;

        if (oldManager != null || oldDevice != null)
        {
            AudioComThreading.RunAsyncOnMta(() =>
            {
                if (oldManager != null)
                {
                    try { oldManager.OnSessionCreated -= OnAudioSessionCreated; } catch { }
                }
                if (oldDevice != null)
                {
                    try { oldDevice.Dispose(); } catch { }
                }
            }, "VolumeMixerViewModel.ReleaseSessionManager");
        }
    }

    [RelayCommand]
    private void ToggleMasterMute() => IsMasterMuted = !IsMasterMuted;

    [RelayCommand]
    private void OpenVolumeMixer() => IsExpanded = !IsExpanded;

    partial void OnMasterVolumeChanged(float value)
    {
        if (_isSyncingFromDevice || _endpointVolume == null) return;
        float clamped = Math.Clamp(value, 0f, 1f);
        var endpoint = _endpointVolume;
        AudioComThreading.RunOnMta(() => endpoint.MasterVolumeLevelScalar = clamped);
        if (clamped <= 0f)
        {
            IsMasterMuted = true;
        }
        else
        {
            IsMasterMuted = false;
        }
    }

    partial void OnIsMasterMutedChanged(bool value)
    {
        if (_isSyncingFromDevice || _endpointVolume == null) return;
        var endpoint = _endpointVolume;
        AudioComThreading.RunOnMta(() => endpoint.Mute = value);
    }

    public bool TryAdjustMasterVolume(float delta)
    {
        if (_device == null) return false;

        MasterVolume = Math.Clamp(MasterVolume + delta, 0f, 1f);
        return true;
    }

    public bool TryAdjustSessionVolume(int processId, float delta)
    {
        var session = Sessions.FirstOrDefault(s => s.ProcessId == processId);
        if (session != null)
        {
            session.AdjustVolume(delta);
            return true;
        }

        // Mixer is collapsed: adjust the target process session directly on MTA without populating UI models
        float? updated = TryAccessProcessSessionOnMta(processId, delta);
        if (updated.HasValue)
        {
            SessionVolumeChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        return false;
    }

    public float? GetSessionVolume(int processId)
    {
        var session = Sessions.FirstOrDefault(s => s.ProcessId == processId);
        if (session != null)
            return session.Volume;

        return TryAccessProcessSessionOnMta(processId, volumeDelta: null);
    }

    private float? TryAccessProcessSessionOnMta(int processId, float? volumeDelta)
    {
        string? deviceId = _deviceId;
        if (string.IsNullOrWhiteSpace(deviceId) || processId <= 0)
            return null;

        try
        {
            return AudioComThreading.RunOnMta<float?>(() =>
            {
                using var device = AudioDeviceMonitor.Instance.GetDeviceById(deviceId);
                if (device == null)
                    return null;

                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var control = sessions[i];
                    try
                    {
                        if (control.State == AudioSessionState.AudioSessionStateExpired)
                            continue;

                        if ((int)control.GetProcessID != processId)
                            continue;

                        var simple = control.SimpleAudioVolume;
                        if (volumeDelta.HasValue)
                        {
                            float next = Math.Clamp(simple.Volume + volumeDelta.Value, 0f, 1f);
                            simple.Volume = next;
                            simple.Mute = next <= 0f;
                            return next;
                        }

                        return simple.Volume;
                    }
                    finally
                    {
                        control.Dispose();
                    }
                }

                return null;
            });
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to access audio session for PID {Pid}", processId);
            return null;
        }
    }

    internal bool ApplyMasterStateFromDevice(float volume, bool muted)
    {
        float clamped = Math.Clamp(volume, 0f, 1f);
        bool volumeChanged = MathF.Abs(MasterVolume - clamped) > 0.0005f;
        bool muteChanged = IsMasterMuted != muted;

        if (!volumeChanged && !muteChanged)
            return false;

        _isSyncingFromDevice = true;
        try
        {
            if (volumeChanged)
                MasterVolume = clamped;

            if (muteChanged)
                IsMasterMuted = muted;
        }
        finally
        {
            _isSyncingFromDevice = false;
        }

        return true;
    }

    public void SyncMasterFromDevice()
    {
        var endpoint = _endpointVolume;
        if (endpoint == null) return;

        try
        {
            string? defaultDeviceId = AudioDeviceMonitor.Instance.GetDefaultRenderDeviceId();
            if (HasDefaultDeviceChanged(_deviceId, defaultDeviceId))
            {
                Logger.Info("Detected default render device change during sync; reattaching volume mixer");
                AttachDevice(AudioDeviceMonitor.Instance.GetDefaultRenderDevice());
                if (!string.IsNullOrWhiteSpace(defaultDeviceId))
                    AudioDeviceMonitor.Instance.NotifyDefaultRenderDeviceChanged(defaultDeviceId);
                return;
            }

            var (vol, mute) = AudioComThreading.RunOnMta(() => (endpoint.MasterVolumeLevelScalar, endpoint.Mute));
            ApplyMasterStateFromDevice(vol, mute);
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to sync master volume from device");
        }
    }

    [RelayCommand]
    public void RefreshSessions()
    {
        ReleaseSessionsAndWatcher();

        var deviceId = _deviceId;
        if (string.IsNullOrWhiteSpace(deviceId))
            return;

        try
        {
            var (sessionDevice, sessionManager, enumerated) = AudioComThreading.RunOnMta(() =>
            {
                var fetched = AudioDeviceMonitor.Instance.GetDeviceById(deviceId);
                if (fetched == null)
                    return ((MMDevice?)null, (AudioSessionManager?)null, new List<(AudioSessionControl Session, AudioSessionState State, int Pid, string Name)>());

                var manager = fetched.AudioSessionManager;
                // Accessing Sessions invokes GetSessionEnumerator() first, which WASAPI requires
                // before IAudioSessionManager2::RegisterSessionNotification will fire OnSessionCreated.
                var sessions = manager.Sessions;
                var list = new List<(AudioSessionControl Session, AudioSessionState State, int Pid, string Name)>();

                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    AudioSessionState sessionState = session.State;
                    if (sessionState == AudioSessionState.AudioSessionStateExpired)
                    {
                        session.Dispose();
                        continue;
                    }

                    int pid = (int)session.GetProcessID;
                    string name = pid != 0 ? GetSessionDisplayName(session) : "System sounds";
                    if (name == "FluentFlyout" || name == "SoundBar")
                    {
                        session.Dispose();
                        continue;
                    }

                    list.Add((session, sessionState, pid, name));
                }

                try
                {
                    manager.OnSessionCreated += OnAudioSessionCreated;
                }
                catch (Exception ex)
                {
                    Logger.Debug(ex, "Failed to subscribe to OnSessionCreated");
                }

                return ((MMDevice?)fetched, (AudioSessionManager?)manager, list);
            });

            _sessionManagerDevice = sessionDevice;
            _sessionManager = sessionManager;

            foreach (var item in enumerated)
            {
                var icon = MediaPlayerData.GetAndCacheProcessIcon(item.Pid, item.Name);
                var audioSession = new AudioSessionModel(item.Session, item.Name, item.Pid, item.State, icon);
                audioSession.VolumeChanged += OnSessionVolumeChanged;
                audioSession.Disconnected += OnSessionDisconnected;
                Sessions.Add(audioSession);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to enumerate audio sessions");
        }
    }

    private static string GetSessionDisplayName(AudioSessionControl session)
    {
        if (!string.IsNullOrWhiteSpace(session.DisplayName))
            return session.DisplayName;

        try
        {
            uint pid = session.GetProcessID;
            if (pid != 0)
            {
                using var process = Process.GetProcessById((int)pid);
                var mainModule = process.MainModule;

                if (mainModule != null)
                {
                    return !string.IsNullOrWhiteSpace(mainModule.FileVersionInfo.FileDescription)
                    ? mainModule.FileVersionInfo.FileDescription
                    : process.MainWindowTitle;
                }
                else
                {
                    return process.MainWindowTitle is { Length: > 0 } title
                    ? title
                    : process.ProcessName;
                }
            }
        }
        catch
        {
            // Process may have exited
        }

        return "Unknown";
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        AudioDeviceMonitor.Instance.DefaultDeviceChanged -= OnDefaultDeviceChanged;

        ReleaseSessionsAndWatcher();

        var deviceToDispose = _device;
        var endpointToDetach = _endpointVolume;
        _device = null;
        _deviceId = null;
        _endpointVolume = null;

        DetachDeviceVolumeNotification(endpointToDetach);
        if (deviceToDispose != null)
            AudioComThreading.DisposeDeviceAsync(deviceToDispose, "VolumeMixerViewModel.Dispose");

        GC.SuppressFinalize(this);
    }
}
