// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyoutWPF.Classes;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit;

namespace SoundBar.Tests;

public sealed class AudioComThreadingTests
{
    private sealed class BlockingDisposable(ManualResetEventSlim started, ManualResetEventSlim release) : IDisposable
    {
        public ApartmentState DisposedOnApartment { get; private set; } = ApartmentState.Unknown;
        public int DisposedOnThreadId { get; private set; }

        public void Dispose()
        {
            DisposedOnApartment = Thread.CurrentThread.GetApartmentState();
            DisposedOnThreadId = Environment.CurrentManagedThreadId;
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        }
    }

    private sealed class ThrowingDisposable(ManualResetEventSlim disposed) : IDisposable
    {
        public void Dispose()
        {
            disposed.Set();
            throw new COMException("Simulated audio endpoint disconnect", unchecked((int)0x88890004));
        }
    }

    [Fact]
    public void RunOnMta_FromStaThread_ExecutesOnMtaThread()
    {
        ApartmentState observedApartment = ApartmentState.Unknown;
        int staThreadId = -1;
        int mtaThreadId = -1;
        Exception? failure = null;

        var staThread = new Thread(() =>
        {
            try
            {
                staThreadId = Environment.CurrentManagedThreadId;
                Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());

                (observedApartment, mtaThreadId) = AudioComThreading.RunOnMta(() =>
                    (Thread.CurrentThread.GetApartmentState(), Environment.CurrentManagedThreadId));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(5)));

        Assert.Null(failure);
        Assert.Equal(ApartmentState.MTA, observedApartment);
        Assert.NotEqual(staThreadId, mtaThreadId);
    }

    [Fact]
    public async Task RunOnMta_FromMtaThread_ExecutesInline()
    {
        int callerThreadId = -1;
        int executedThreadId = -1;

        await Task.Run(() =>
        {
            callerThreadId = Environment.CurrentManagedThreadId;
            executedThreadId = AudioComThreading.RunOnMta(() => Environment.CurrentManagedThreadId);
        }).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(callerThreadId, executedThreadId);
    }

    [Fact]
    public void DisposeAsync_FromStaThread_DoesNotBlockCallerAndRunsOnMta()
    {
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var resource = new BlockingDisposable(started, release);

        long elapsedMs = -1;
        int staThreadId = -1;
        Exception? failure = null;

        var staThread = new Thread(() =>
        {
            try
            {
                staThreadId = Environment.CurrentManagedThreadId;
                var sw = Stopwatch.StartNew();
                AudioComThreading.DisposeAsync(resource, "Test.BlockingDispose");
                sw.Stop();
                elapsedMs = sw.ElapsedMilliseconds;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(2)), "STA caller must return immediately without waiting for Dispose");
        Assert.Null(failure);
        Assert.InRange(elapsedMs, 0, 500);

        Assert.True(started.Wait(TimeSpan.FromSeconds(3)), "Background disposal should start on MTA thread");
        release.Set();

        Assert.Equal(ApartmentState.MTA, resource.DisposedOnApartment);
        Assert.NotEqual(staThreadId, resource.DisposedOnThreadId);
    }

    [Fact]
    public void DisposeAsync_SwallowsComExceptionsAndHandlesNull()
    {
        AudioComThreading.DisposeAsync(null, "Test.Null");
        AudioComThreading.DisposeDeviceAsync(null, "Test.NullDevice");

        using var disposed = new ManualResetEventSlim(false);
        var throwing = new ThrowingDisposable(disposed);
        AudioComThreading.DisposeAsync(throwing, "Test.Throwing");

        Assert.True(disposed.Wait(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public void RunAsyncOnMta_NeverRunsSynchronouslyOnCallerThread()
    {
        using var done = new ManualResetEventSlim(false);
        int callerThreadId = -1;
        int workerThreadId = -1;
        ApartmentState workerApartment = ApartmentState.Unknown;

        var staThread = new Thread(() =>
        {
            callerThreadId = Environment.CurrentManagedThreadId;
            AudioComThreading.RunAsyncOnMta(() =>
            {
                workerThreadId = Environment.CurrentManagedThreadId;
                workerApartment = Thread.CurrentThread.GetApartmentState();
                done.Set();
            }, "Test.AsyncMta");
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(2)));
        Assert.True(done.Wait(TimeSpan.FromSeconds(3)));

        Assert.Equal(ApartmentState.MTA, workerApartment);
        Assert.NotEqual(callerThreadId, workerThreadId);
    }
}
