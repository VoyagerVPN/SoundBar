// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentFlyoutWPF.Classes;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using System.Windows;
using System.Windows.Media;

namespace FluentFlyoutWPF.Models;

public partial class AudioSessionModel : ObservableObject, IAudioSessionEventsHandler, IDisposable
{
    private readonly AudioSessionControl _sessionControl;
    private bool _isSyncingFromDevice;
    private volatile bool _disposed;

    [ObservableProperty]
    public partial string DisplayName { get; set; }

    [ObservableProperty]
    public partial int ProcessId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    public partial AudioSessionState State { get; set; }

    [ObservableProperty]
    public partial float Volume { get; set; }

    [ObservableProperty]
    public partial bool IsMuted { get; set; }

    public ImageSource? Icon { get; }

    public bool HasIcon => Icon != null;

    public bool IsActive => State == AudioSessionState.AudioSessionStateActive;

    public event EventHandler? VolumeChanged;
    public event EventHandler? Disconnected;

    public AudioSessionModel(AudioSessionControl sessionControl, string displayName, int processId, AudioSessionState sessionState, ImageSource? icon)
    {
        _sessionControl = sessionControl;
        DisplayName = displayName;
        ProcessId = processId;
        State = sessionState;
        Icon = icon;
        _isSyncingFromDevice = true;
        try
        {
            var (vol, mute) = AudioComThreading.RunOnMta(() =>
            {
                var simple = _sessionControl.SimpleAudioVolume;
                float currentVol = simple.Volume;
                bool currentMute = simple.Mute;
                try
                {
                    _sessionControl.RegisterEventClient(this);
                }
                catch
                {
                    // Session may have expired between enumeration and registration.
                }
                return (currentVol, currentMute);
            });
            Volume = vol;
            IsMuted = mute;
        }
        finally
        {
            _isSyncingFromDevice = false;
        }
    }

    partial void OnVolumeChanged(float value)
    {
        if (_isSyncingFromDevice || _disposed) return;
        float clamped = Math.Clamp(value, 0f, 1f);
        AudioComThreading.RunOnMta(() =>
        {
            if (!_disposed)
                _sessionControl.SimpleAudioVolume.Volume = clamped;
        });
        if (clamped <= 0f)
        {
            IsMuted = true;
        }
        else
        {
            IsMuted = false;
        }

        VolumeChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnIsMutedChanged(bool value)
    {
        if (_isSyncingFromDevice || _disposed) return;
        AudioComThreading.RunOnMta(() =>
        {
            if (!_disposed)
                _sessionControl.SimpleAudioVolume.Mute = value;
        });
    }

    public void AdjustVolume(float delta)
    {
        Volume = Math.Clamp(Volume + delta, 0f, 1f);
    }

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    private void ApplyExternalState(float vol, bool mute)
    {
        if (_disposed)
            return;

        bool volumeChanged = MathF.Abs(Volume - vol) > 0.0005f;
        bool muteChanged = IsMuted != mute;
        if (!volumeChanged && !muteChanged)
            return;

        _isSyncingFromDevice = true;
        try
        {
            if (volumeChanged)
                Volume = vol;

            if (muteChanged)
                IsMuted = mute;
        }
        finally
        {
            _isSyncingFromDevice = false;
        }

        if (volumeChanged)
            VolumeChanged?.Invoke(this, EventArgs.Empty);
    }

    void IAudioSessionEventsHandler.OnVolumeChanged(float volume, bool isMuted)
    {
        if (_disposed)
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;

        dispatcher.BeginInvoke(() => ApplyExternalState(volume, isMuted));
    }

    void IAudioSessionEventsHandler.OnDisplayNameChanged(string displayName)
    {
        if (_disposed || string.IsNullOrWhiteSpace(displayName))
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;

        dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
                DisplayName = displayName;
        });
    }

    void IAudioSessionEventsHandler.OnIconPathChanged(string iconPath) { }

    void IAudioSessionEventsHandler.OnChannelVolumeChanged(uint channelCount, nint newVolumes, uint channelIndex) { }

    void IAudioSessionEventsHandler.OnGroupingParamChanged(ref Guid groupingId) { }

    void IAudioSessionEventsHandler.OnStateChanged(AudioSessionState state)
    {
        if (_disposed)
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;

        dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
                return;

            if (state == AudioSessionState.AudioSessionStateExpired)
            {
                Disconnected?.Invoke(this, EventArgs.Empty);
                return;
            }

            State = state;
        });
    }

    void IAudioSessionEventsHandler.OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason)
    {
        if (_disposed)
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;

        dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
                Disconnected?.Invoke(this, EventArgs.Empty);
        });
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        var control = _sessionControl;
        AudioComThreading.RunAsyncOnMta(() =>
        {
            try { control.UnRegisterEventClient(this); } catch { }
            try { control.Dispose(); } catch { }
        }, "AudioSessionModel.Dispose");

        GC.SuppressFinalize(this);
    }
}
