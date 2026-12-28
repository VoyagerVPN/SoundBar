// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Wpf.Ui.Tray.Controls;
using static FluentFlyout.Classes.NativeMethods;

namespace FluentFlyout.Classes.Tray;

/// <summary>
/// Intercepts mouse wheel scrolling ONLY when the cursor is directly over the SoundBar tray icon.
/// Runs WH_MOUSE_LL on a dedicated lightweight Win32 message thread with cached icon identity and
/// taskbar bounds pre-filtering so ordinary scrolling across Windows never touches Reflection or
/// Explorer RPC (Shell_NotifyIconGetRect).
/// </summary>
internal sealed class TrayWheelHook : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const uint WM_QUIT = 0x0012;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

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
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    internal readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
    {
        public bool Contains(int x, int y) =>
            TrayAudioLogic.IsPointInRect(x, y, Left, Top, Right, Bottom);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

    private readonly NotifyIcon _notifyIcon;
    private readonly LowLevelMouseProc _proc;
    private readonly object _lifecycleLock = new();
    private Thread? _hookThread;
    private uint _hookThreadId;
    private IntPtr _hookId;
    private volatile bool _disposed;

    // Cached tray icon identity — resolved lazily on UI thread, never via Reflection on hot wheel path
    private IntPtr _cachedIconHwnd;
    private uint _cachedIconUid;
    private int _identityRefreshQueued;

    // Volatile snapshot of all taskbar rects (primary + secondary) for O(1) hit-test pre-filtering
    private volatile ScreenRect[] _taskbarRects = [];

    public event Action<int, Rect>? WheelScrolled;

    public TrayWheelHook(NotifyIcon notifyIcon)
    {
        _notifyIcon = notifyIcon;
        _proc = HookCallback;
    }

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_disposed || _hookThread != null)
                return;

            RefreshIdentityCache();
            RefreshTaskbarRects();

            using var ready = new ManualResetEventSlim(false);
            _hookThread = new Thread(() => RunHookMessageLoop(ready))
            {
                IsBackground = true,
                Name = "SoundBar.TrayWheelHook"
            };
            _hookThread.Start();
            ready.Wait(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// Refreshes cached NotifyIcon (HWND, uID) via Reflection once (e.g. startup or after Explorer restart).
    /// Must be called on the WPF UI thread or safely marshaled there.
    /// </summary>
    public void RefreshIdentityCache()
    {
        if (_disposed)
            return;

        if (TryGetNotifyIconIdentity(_notifyIcon, out IntPtr hwnd, out uint uid))
        {
            Volatile.Write(ref _cachedIconHwnd, hwnd);
            Volatile.Write(ref _cachedIconUid, uid);
        }
    }

    public void InvalidateIdentityCache()
    {
        Volatile.Write(ref _cachedIconHwnd, IntPtr.Zero);
        Volatile.Write(ref _cachedIconUid, 0u);
        RefreshTaskbarRects();
        QueueIdentityRefreshOnUiThread();
    }

    /// <summary>
    /// Re-snapshots all taskbar window rectangles (primary + secondary monitors, including StartAllBack).
    /// </summary>
    public void RefreshTaskbarRects()
    {
        var rects = new List<ScreenRect>(4);
        var className = new StringBuilder(64);

        IntPtr primary = FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero && GetWindowRect(primary, out RECT primaryRect)
            && primaryRect.Right > primaryRect.Left && primaryRect.Bottom > primaryRect.Top)
        {
            rects.Add(new ScreenRect(primaryRect.Left, primaryRect.Top, primaryRect.Right, primaryRect.Bottom));
        }

        EnumWindows((hwnd, _) =>
        {
            className.Clear();
            int len = GetClassName(hwnd, className, className.Capacity);
            if (len > 0 && className.Equals("Shell_SecondaryTrayWnd")
                && GetWindowRect(hwnd, out RECT secRect)
                && secRect.Right > secRect.Left && secRect.Bottom > secRect.Top)
            {
                rects.Add(new ScreenRect(secRect.Left, secRect.Top, secRect.Right, secRect.Bottom));
            }
            return true;
        }, IntPtr.Zero);

        _taskbarRects = rects.ToArray();
    }

    internal static bool IsPointInAnyRect(int x, int y, ReadOnlySpan<ScreenRect> rects)
    {
        for (int i = 0; i < rects.Length; i++)
        {
            if (rects[i].Contains(x, y))
                return true;
        }
        return false;
    }

    private bool IsPointNearTrayOrOverflow(int x, int y)
    {
        if (IsPointInAnyRect(x, y, _taskbarRects))
            return true;

        // Check system tray overflow flyout (Win10/StartAllBack and Win11 XAML overflow)
        return IsPointInVisibleWindow("NotifyIconOverflowWindow", x, y)
            || IsPointInVisibleWindow("TopLevelWindowForOverflowXamlIsland", x, y);
    }

    private static bool IsPointInVisibleWindow(string className, int x, int y)
    {
        IntPtr hwnd = FindWindow(className, null);
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd))
            return false;

        return GetWindowRect(hwnd, out RECT rect)
            && rect.Right > rect.Left
            && rect.Bottom > rect.Top
            && TrayAudioLogic.IsPointInRect(x, y, rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    public bool TryGetIconScreenRect(out Rect screenRectPx)
    {
        screenRectPx = Rect.Empty;
        IntPtr hwnd = Volatile.Read(ref _cachedIconHwnd);
        uint uid = Volatile.Read(ref _cachedIconUid);
        if (hwnd == IntPtr.Zero || uid == 0)
        {
            QueueIdentityRefreshOnUiThread();
            return false;
        }

        var id = new NOTIFYICONIDENTIFIER
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            hWnd = hwnd,
            uID = uid,
            guidItem = Guid.Empty,
        };

        int hr = Shell_NotifyIconGetRect(ref id, out RECT rect);
        if (hr != 0 || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
        {
            // Icon may have been recreated (e.g. Explorer restart); refresh lazily on UI thread
            QueueIdentityRefreshOnUiThread();
            return false;
        }

        screenRectPx = new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        return true;
    }

    private void QueueIdentityRefreshOnUiThread()
    {
        if (_disposed || Interlocked.CompareExchange(ref _identityRefreshQueued, 1, 0) != 0)
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            Volatile.Write(ref _identityRefreshQueued, 0);
            return;
        }

        dispatcher.BeginInvoke(() =>
        {
            try
            {
                RefreshIdentityCache();
            }
            finally
            {
                Volatile.Write(ref _identityRefreshQueued, 0);
            }
        });
    }

    private void RunHookMessageLoop(ManualResetEventSlim ready)
    {
        _hookThreadId = GetCurrentThreadId();
        try
        {
            using Process curProcess = Process.GetCurrentProcess();
            using ProcessModule? curModule = curProcess.MainModule;
            IntPtr hMod = curModule != null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;
            _hookId = SetWindowsHookEx(WH_MOUSE_LL, _proc, hMod, 0);
            if (_hookId == IntPtr.Zero)
            {
                Logger.Warn("Failed to install tray mouse wheel hook");
                ready.Set();
                return;
            }

            ready.Set();

            while (!_disposed && GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Tray mouse wheel hook thread terminated unexpectedly");
            if (!ready.IsSet)
                ready.Set();
        }
        finally
        {
            IntPtr hook = Interlocked.Exchange(ref _hookId, IntPtr.Zero);
            if (hook != IntPtr.Zero)
                UnhookWindowsHookEx(hook);
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (int)wParam == WM_MOUSEWHEEL && !_disposed)
        {
            try
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);

                // Fast path: 99.9% of wheel scrolls happen outside taskbars/overflow — zero RPC, zero reflection
                if (IsPointNearTrayOrOverflow(info.pt.X, info.pt.Y)
                    && TryGetIconScreenRect(out Rect iconRect)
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
        Thread? thread;
        uint threadId;
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;
            _disposed = true;
            thread = _hookThread;
            threadId = _hookThreadId;
            _hookThread = null;
            _hookThreadId = 0;
        }

        if (threadId != 0)
            PostThreadMessage(threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);

        if (thread != null && thread.IsAlive)
            thread.Join(TimeSpan.FromMilliseconds(500));
    }
}
