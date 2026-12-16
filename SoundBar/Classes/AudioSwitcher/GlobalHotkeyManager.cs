// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using NLog;
using System.Runtime.InteropServices;

namespace FluentFlyout.Classes.AudioSwitcher;

internal sealed class GlobalHotkeyManager : IDisposable
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    public const int WmHotKey = 0x0312;
    public const int PlaybackHotkeyId = 0x534201;
    public const int RecordingHotkeyId = 0x534202;

    private IntPtr _hwnd;
    private bool _playbackRegistered;
    private bool _recordingRegistered;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public void Attach(IntPtr hwnd)
    {
        _hwnd = hwnd;
    }

    public (bool PlaybackOk, bool RecordingOk) Apply(GlobalHotkeyConfig playback, GlobalHotkeyConfig recording)
    {
        UnregisterAll();
        if (_hwnd == IntPtr.Zero)
            return (false, false);

        bool playbackOk = true;
        if (playback.Enabled && playback.VirtualKey > 0)
        {
            _playbackRegistered = RegisterHotKey(_hwnd, PlaybackHotkeyId, playback.GetNativeModifiers(), (uint)playback.VirtualKey);
            playbackOk = _playbackRegistered;
            if (!playbackOk)
                Logger.Warn("Failed to register Playback switch hotkey: {Hotkey} (Win32 error {Error})", playback.ToDisplayString(), Marshal.GetLastWin32Error());
            else
                Logger.Info("Registered Playback switch hotkey: {Hotkey}", playback.ToDisplayString());
        }

        bool recordingOk = true;
        if (recording.Enabled && recording.VirtualKey > 0)
        {
            _recordingRegistered = RegisterHotKey(_hwnd, RecordingHotkeyId, recording.GetNativeModifiers(), (uint)recording.VirtualKey);
            recordingOk = _recordingRegistered;
            if (!recordingOk)
                Logger.Warn("Failed to register Recording switch hotkey: {Hotkey} (Win32 error {Error})", recording.ToDisplayString(), Marshal.GetLastWin32Error());
            else
                Logger.Info("Registered Recording switch hotkey: {Hotkey}", recording.ToDisplayString());
        }

        return (playbackOk, recordingOk);
    }

    public void UnregisterAll()
    {
        if (_hwnd == IntPtr.Zero)
            return;

        if (_playbackRegistered)
        {
            UnregisterHotKey(_hwnd, PlaybackHotkeyId);
            _playbackRegistered = false;
        }

        if (_recordingRegistered)
        {
            UnregisterHotKey(_hwnd, RecordingHotkeyId);
            _recordingRegistered = false;
        }
    }

    public void Dispose()
    {
        UnregisterAll();
        _hwnd = IntPtr.Zero;
    }
}
