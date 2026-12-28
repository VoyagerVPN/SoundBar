// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using NAudio.CoreAudioApi;

namespace FluentFlyoutWPF.Classes;

/// <summary>
/// Isolates Windows Core Audio (WASAPI / MMDevApi) COM activation, unregistration, and disposal
/// on MTA background threads. Calling IAudioEndpointVolume::RegisterControlChangeNotify or
/// UnregisterControlChangeNotify on WPF's STA UI thread (or synchronously inside an
/// IMMNotificationClient callback) can deadlock AUDIOSES.DLL / MMDevApi.dll.
/// </summary>
internal static class AudioComThreading
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>
    /// Executes <paramref name="action"/> on an MTA thread. If already running on an MTA thread,
    /// executes inline without thread-hop overhead; if on an STA thread (such as the WPF UI thread),
    /// offloads to the MTA thread pool and awaits completion.
    /// </summary>
    public static T RunOnMta<T>(Func<T> action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
            return action();

        return Task.Run(action).GetAwaiter().GetResult();
    }

    public static void RunOnMta(Action action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
        {
            action();
            return;
        }

        Task.Run(action).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Schedules fire-and-forget work on an MTA thread pool thread and logs any unhandled error.
    /// </summary>
    public static void RunAsyncOnMta(Action work, string operationName)
    {
        ThreadPool.UnsafeQueueUserWorkItem(static state =>
        {
            var (action, name) = ((Action, string))state!;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Background audio operation failed: {Operation}", name);
            }
        }, (work, operationName));
    }

    /// <summary>
    /// Activates <see cref="MMDevice.AudioEndpointVolume"/> on an MTA thread so NAudio's
    /// IAudioEndpointVolumeCallback COM wrapper is registered in the MTA rather than WPF's STA.
    /// </summary>
    public static AudioEndpointVolume? PrimeEndpointVolume(MMDevice? device)
    {
        if (device == null)
            return null;

        return RunOnMta(() => device.AudioEndpointVolume);
    }

    /// <summary>
    /// Disposes an <see cref="MMDevice"/> asynchronously on an MTA thread so WASAPI's
    /// UnregisterControlChangeNotify / COM release never blocks the WPF UI thread or runs under a lock.
    /// </summary>
    public static void DisposeDeviceAsync(MMDevice? device, string? context = null)
    {
        if (device == null)
            return;

        RunAsyncOnMta(() => device.Dispose(), context ?? "MMDevice.Dispose");
    }

    /// <summary>
    /// Disposes any <see cref="IDisposable"/> asynchronously on an MTA thread.
    /// </summary>
    public static void DisposeAsync(IDisposable? resource, string? context = null)
    {
        if (resource == null)
            return;

        RunAsyncOnMta(() => resource.Dispose(), context ?? resource.GetType().Name + ".Dispose");
    }
}
