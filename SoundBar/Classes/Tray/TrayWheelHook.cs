// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using Wpf.Ui.Tray.Controls;

namespace FluentFlyout.Classes.Tray;

/// <summary>
/// Intercepts mouse wheel scrolling ONLY when the cursor is directly over the SoundBar tray icon,
/// using Shell_NotifyIconGetRect for exact screen coordinates.
/// </summary>
internal sealed class TrayWheelHook : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEWHEEL = 0x020A;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

    private readonly NotifyIcon _notifyIcon;
    private readonly LowLevelMouseProc _proc;
    private IntPtr _hookId;
    private bool _disposed;

    public event Action<int, Rect>? WheelScrolled;

    public TrayWheelHook(NotifyIcon notifyIcon)
    {
        _notifyIcon = notifyIcon;
        _proc = HookCallback;
    }

    public void Start()
    {
        if (_disposed || _hookId != IntPtr.Zero)
            return;

        using Process curProcess = Process.GetCurrentProcess();
        using ProcessModule? curModule = curProcess.MainModule;
        IntPtr hMod = curModule != null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;
        _hookId = SetWindowsHookEx(WH_MOUSE_LL, _proc, hMod, 0);
        if (_hookId == IntPtr.Zero)
        {
            Logger.Warn("Failed to install tray mouse wheel hook");
        }
    }

    public bool TryGetIconScreenRect(out Rect screenRectPx)
    {
        screenRectPx = Rect.Empty;
        if (!TryGetNotifyIconIdentity(_notifyIcon, out IntPtr hwnd, out uint uid))
            return false;

        var id = new NOTIFYICONIDENTIFIER
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            hWnd = hwnd,
            uID = uid,
            guidItem = Guid.Empty,
        };

        int hr = Shell_NotifyIconGetRect(ref id, out RECT rect);
        if (hr != 0 || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            return false;

        screenRectPx = new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        return true;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (int)wParam == WM_MOUSEWHEEL && !_disposed)
        {
            try
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (TryGetIconScreenRect(out Rect iconRect)
                    && TrayAudioLogic.IsPointInRect(
                        info.pt.X,
                        info.pt.Y,
                        (int)iconRect.Left,
                        (int)iconRect.Top,
                        (int)iconRect.Right,
                        (int)iconRect.Bottom))
                {
                    short delta = (short)((info.mouseData >> 16) & 0xFFFF);
                    if (delta != 0)
                    {
                        var capturedRect = iconRect;
                        Application.Current?.Dispatcher.BeginInvoke(() => WheelScrolled?.Invoke(delta, capturedRect));
                        return (IntPtr)1; // Consume scroll so background window doesn't scroll
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Tray mouse wheel hook check failed");
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private static bool TryGetNotifyIconIdentity(NotifyIcon notifyIcon, out IntPtr hwnd, out uint uid)
    {
        hwnd = IntPtr.Zero;
        uid = 0;

        try
        {
            object? manager = notifyIcon.GetType()
                .GetField("internalNotifyIconManager", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(notifyIcon)
                ?? notifyIcon.GetType()
                    .GetProperty("NotifyIconManager", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                    ?.GetValue(notifyIcon);

            if (manager == null)
                return false;

            object? idVal = manager.GetType()
                .GetProperty("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(manager);
            if (idVal is int idInt && idInt > 0)
                uid = (uint)idInt;

            object? hookWin = manager.GetType()
                .GetProperty("HookWindow", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(manager);
            if (hookWin != null)
            {
                object? handleVal = hookWin.GetType()
                    .GetProperty("Handle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.GetValue(hookWin);
                if (handleVal is IntPtr h && h != IntPtr.Zero)
                    hwnd = h;
            }

            return hwnd != IntPtr.Zero && uid > 0;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
