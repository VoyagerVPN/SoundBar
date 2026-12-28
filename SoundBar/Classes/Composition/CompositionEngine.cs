// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.Graphics.Effects;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace FluentFlyoutWPF.Classes.Composition;

[GeneratedComInterface]
[Guid("29E691FA-4567-4DCA-B319-D0F207EB6807")]
internal partial interface ICompositorDesktopInterop
{
    [PreserveSig] int CreateDesktopWindowTarget(IntPtr hwndTarget, [MarshalAs(UnmanagedType.Bool)] bool isTopmost, out IntPtr result);
    [PreserveSig] int EnsureOnThread(uint threadId);
}

[GeneratedComInterface]
[Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512330")]
internal partial interface ICompositorInterop
{
    [PreserveSig] int CreateCompositionSurfaceForHandle(IntPtr swapChain, out IntPtr result);
    [PreserveSig] int CreateCompositionSurfaceForSwapChain(IntPtr swapChain, out IntPtr result);
    [PreserveSig] int CreateGraphicsDevice(IntPtr renderingDevice, out IntPtr result);
}

[GeneratedComInterface]
[Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512331")]
internal partial interface ICompositionGraphicsDeviceInterop
{
    [PreserveSig] int GetRenderingDevice(out IntPtr value);
    [PreserveSig] int SetRenderingDevice(IntPtr value);
}

[GeneratedComInterface]
[Guid("FD04E6E3-FE0C-4C3C-AB19-A07601A576EE")]
internal partial interface ICompositionDrawingSurfaceInterop
{
    [PreserveSig] int BeginDraw(IntPtr updateRect, in Guid iid, out IntPtr updateObject, out CompPoint updateOffset);
    [PreserveSig] int EndDraw();
    [PreserveSig] int Resize(CompSize sizePixels);
    [PreserveSig] int Scroll(IntPtr scrollRect, IntPtr clipRect, int offsetX, int offsetY);
    [PreserveSig] int ResumeDraw();
    [PreserveSig] int SuspendDraw();
}

[GeneratedComInterface]
[Guid("2D8F9DDC-4339-4EB9-9216-F9DEB75658A2")]
internal partial interface IGraphicsEffectSourceAbi
{
    [PreserveSig] int GetIids(out uint iidCount, out IntPtr iids);
    [PreserveSig] int GetRuntimeClassName(out IntPtr className);
    [PreserveSig] int GetTrustLevel(out int trustLevel);
}

[GeneratedComInterface]
[Guid("CB51C0CE-8FE6-4636-B202-861FAA07D8F3")]
internal partial interface IGraphicsEffectAbi
{
    [PreserveSig] int GetIids(out uint iidCount, out IntPtr iids);
    [PreserveSig] int GetRuntimeClassName(out IntPtr className);
    [PreserveSig] int GetTrustLevel(out int trustLevel);
    [PreserveSig] int get_Name(out IntPtr name);
    [PreserveSig] int put_Name(IntPtr name);
}

[GeneratedComInterface]
[Guid("2FC57384-A068-44D7-A331-30982FCF7177")]
internal partial interface IGraphicsEffectD2D1Interop
{
    [PreserveSig] int GetEffectId(out Guid id);
    [PreserveSig] int GetNamedPropertyMapping([MarshalAs(UnmanagedType.LPWStr)] string name, out uint index, out uint mapping);
    [PreserveSig] int GetPropertyCount(out uint count);
    [PreserveSig] int GetProperty(uint index, out IntPtr value);
    [PreserveSig] int GetSource(uint index, out IntPtr source);
    [PreserveSig] int GetSourceCount(out uint count);
}

[StructLayout(LayoutKind.Sequential)]
internal struct CompPoint
{
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CompSize
{
    public int cx;
    public int cy;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11Box
{
    public uint left;
    public uint top;
    public uint front;
    public uint right;
    public uint bottom;
    public uint back;
}

[GeneratedComClass]
internal sealed partial class D2DGaussianBlurEffect : IGraphicsEffectSourceAbi, IGraphicsEffectAbi, IGraphicsEffectD2D1Interop
{
    private static readonly Guid ClsidD2D1GaussianBlur = new("1feb6d69-2fe6-4ac9-8c58-1d7f93e7a6a5");
    private static readonly Guid IidPropertyValue = new("4BD682DD-7554-40E9-9A9B-82654EDE7E62");

    public string Name { get; set; } = "Blur";
    public float BlurAmount { get; set; } = 24.0f;
    public IntPtr SourceAbi { get; set; }

    public int GetIids(out uint count, out IntPtr iids) { count = 0; iids = IntPtr.Zero; return 0; }
    public int GetRuntimeClassName(out IntPtr className) { className = MarshalString.FromManaged("D2DGaussianBlurEffect"); return 0; }
    public int GetTrustLevel(out int trustLevel) { trustLevel = 0; return 0; }
    public int get_Name(out IntPtr name) { name = MarshalString.FromManaged(Name); return 0; }
    public int put_Name(IntPtr name) { Name = MarshalString.FromAbi(name); return 0; }
    public int GetEffectId(out Guid id) { id = ClsidD2D1GaussianBlur; return 0; }

    public int GetNamedPropertyMapping(string name, out uint index, out uint mapping)
    {
        if (name == "BlurAmount")
        {
            index = 0;
            mapping = 1; // GRAPHICS_EFFECT_PROPERTY_MAPPING_DIRECT
            return 0;
        }
        index = 0;
        mapping = 0;
        return unchecked((int)0x80070057);
    }

    public int GetPropertyCount(out uint count) { count = 3; return 0; }

    public int GetProperty(uint index, out IntPtr value)
    {
        object boxed = index switch
        {
            0 => PropertyValue.CreateSingle(BlurAmount),
            1 => PropertyValue.CreateUInt32(1), // D2D1_GAUSSIANBLUR_OPTIMIZATION_BALANCED
            2 => PropertyValue.CreateUInt32(1), // D2D1_BORDER_MODE_HARD
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };

        IntPtr insp = MarshalInspectable<object>.FromManaged(boxed);
        try
        {
            int hr = Marshal.QueryInterface(insp, in IidPropertyValue, out value);
            return hr;
        }
        finally
        {
            Marshal.Release(insp);
        }
    }

    public int GetSource(uint index, out IntPtr source)
    {
        if (index != 0 || SourceAbi == IntPtr.Zero)
        {
            source = IntPtr.Zero;
            return unchecked((int)0x80070057);
        }
        Marshal.AddRef(SourceAbi);
        source = SourceAbi;
        return 0;
    }

    public int GetSourceCount(out uint count) { count = 1; return 0; }
}

/// <summary>
/// Process-wide singleton owning the Windows.UI.Composition Compositor, shared D3D11/D2D1 device,
/// CompositionGraphicsDevice, and compiled D2D1GaussianBlur effect factory for all 4 flyouts.
/// Gracefully reports unavailable on Windows 10 (&lt; build 22000) or if DirectX initialization fails.
/// </summary>
internal sealed class CompositionEngine
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static readonly StrategyBasedComWrappers ComWrappers = new();

    private static readonly Guid IidICompositor = new("B403CA50-7F8C-4E83-985F-CC45060036D8");
    private static readonly Guid IidIGraphicsEffect = new("CB51C0CE-8FE6-4636-B202-861FAA07D8F3");
    private static readonly Guid IidIDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    internal static readonly Guid IidID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private const uint D3d11CreateDeviceBgraSupport = 0x20;
    private const int D3dDriverTypeHardware = 1;
    private const int D3dDriverTypeWarp = 5;
    private const uint D3d11SdkVersion = 7;

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions
    {
        public int dwSize;
        public int threadType;
        public int apartmentType;
    }

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        IntPtr pAdapter,
        int driverType,
        IntPtr software,
        uint flags,
        IntPtr pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out IntPtr ppDevice,
        out int pFeatureLevel,
        out IntPtr ppImmediateContext);

    [DllImport("d2d1.dll")]
    private static extern int D2D1CreateDevice(IntPtr dxgiDevice, IntPtr creationProperties, out IntPtr d2dDevice);

    private static CompositionEngine? _instance;
    private static bool _initAttempted;

    private IntPtr _dispatcherQueueController;
    private IntPtr _d3dDevice;
    private IntPtr _d3dContext;
    private IntPtr _dxgiDevice;
    private IntPtr _d2dDevice;
    private Compositor? _compositor;
    private ICompositorDesktopInterop? _desktopInterop;
    private ICompositorInterop? _compositorInterop;
    private CompositionGraphicsDevice? _graphicsDevice;
    private CompositionEffectFactory? _blurEffectFactory;
    private bool _disposed;

    public event EventHandler? DeviceRestored;

    public static bool IsSupportedOs =>
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    public Compositor Compositor => _compositor ?? throw new ObjectDisposedException(nameof(CompositionEngine));
    public CompositionGraphicsDevice GraphicsDevice => _graphicsDevice ?? throw new ObjectDisposedException(nameof(CompositionEngine));

    public static CompositionEngine? TryGetOrCreate()
    {
        if (_instance != null && !_instance._disposed)
            return _instance;

        if (_initAttempted || !IsSupportedOs)
            return null;

        _initAttempted = true;
        try
        {
            var engine = new CompositionEngine();
            if (engine.Initialize())
            {
                _instance = engine;
                Logger.Info("Windows.UI.Composition backdrop engine initialized");
                return engine;
            }
            engine.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Windows.UI.Composition engine unavailable; falling back to legacy Win32 path");
        }

        return null;
    }

    public static void Shutdown()
    {
        var inst = _instance;
        _instance = null;
        inst?.Dispose();
    }

    private bool Initialize()
    {
        var dqOpts = new DispatcherQueueOptions
        {
            dwSize = Marshal.SizeOf<DispatcherQueueOptions>(),
            threadType = 2,    // DQTYPE_THREAD_CURRENT
            apartmentType = 0  // DQTAT_COM_NONE (WPF already owns STA on UI thread)
        };
        int hrDq = CreateDispatcherQueueController(dqOpts, out _dispatcherQueueController);
        if (hrDq < 0 && hrDq != unchecked((int)0x800700B7)) // ignore already-created on thread
        {
            Logger.Warn("CreateDispatcherQueueController failed: 0x{Hr:X8}", hrDq);
            return false;
        }

        _compositor = new Compositor();
        IntPtr compUnk = MarshalInspectable<Compositor>.FromManaged(_compositor);
        try
        {
            _desktopInterop = (ICompositorDesktopInterop)ComWrappers.GetOrCreateObjectForComInstance(compUnk, CreateObjectFlags.None);
            _compositorInterop = (ICompositorInterop)ComWrappers.GetOrCreateObjectForComInstance(compUnk, CreateObjectFlags.None);
        }
        finally
        {
            Marshal.Release(compUnk);
        }

        if (!CreateD3DAndD2DDevices())
            return false;

        int hrGfx = _compositorInterop.CreateGraphicsDevice(_d2dDevice, out IntPtr gfxAbi);
        if (hrGfx < 0 || gfxAbi == IntPtr.Zero)
        {
            Logger.Warn("ICompositorInterop.CreateGraphicsDevice failed: 0x{Hr:X8}", hrGfx);
            return false;
        }

        try
        {
            _graphicsDevice = CompositionGraphicsDevice.FromAbi(gfxAbi);
        }
        finally
        {
            Marshal.Release(gfxAbi);
        }

        _graphicsDevice.RenderingDeviceReplaced += OnRenderingDeviceReplaced;
        _blurEffectFactory = CompileGaussianBlurFactory(_compositor);
        return _blurEffectFactory != null;
    }

    private bool CreateD3DAndD2DDevices()
    {
        ReleaseGraphicsDevices();

        int hr = D3D11CreateDevice(
            IntPtr.Zero,
            D3dDriverTypeHardware,
            IntPtr.Zero,
            D3d11CreateDeviceBgraSupport,
            IntPtr.Zero,
            0,
            D3d11SdkVersion,
            out _d3dDevice,
            out _,
            out _d3dContext);

        if (hr < 0 || _d3dDevice == IntPtr.Zero)
        {
            // Software WARP fallback (e.g. headless/RDP session without hardware adapter)
            hr = D3D11CreateDevice(
                IntPtr.Zero,
                D3dDriverTypeWarp,
                IntPtr.Zero,
                D3d11CreateDeviceBgraSupport,
                IntPtr.Zero,
                0,
                D3d11SdkVersion,
                out _d3dDevice,
                out _,
                out _d3dContext);
        }

        if (hr < 0 || _d3dDevice == IntPtr.Zero)
        {
            Logger.Warn("D3D11CreateDevice failed: 0x{Hr:X8}", hr);
            return false;
        }

        hr = Marshal.QueryInterface(_d3dDevice, in IidIDXGIDevice, out _dxgiDevice);
        if (hr < 0 || _dxgiDevice == IntPtr.Zero)
        {
            Logger.Warn("QueryInterface(IDXGIDevice) failed: 0x{Hr:X8}", hr);
            return false;
        }

        hr = D2D1CreateDevice(_dxgiDevice, IntPtr.Zero, out _d2dDevice);
        if (hr < 0 || _d2dDevice == IntPtr.Zero)
        {
            Logger.Warn("D2D1CreateDevice failed: 0x{Hr:X8}", hr);
            return false;
        }

        return true;
    }

    private void OnRenderingDeviceReplaced(CompositionGraphicsDevice sender, RenderingDeviceReplacedEventArgs args)
    {
        if (_disposed)
            return;

        Logger.Warn("Composition rendering device lost/replaced (TDR or RDP); rebuilding D3D11/D2D1 devices");
        try
        {
            if (!CreateD3DAndD2DDevices())
                return;

            IntPtr gfxAbi = MarshalInspectable<CompositionGraphicsDevice>.FromManaged(sender);
            try
            {
                var interop = (ICompositionGraphicsDeviceInterop)ComWrappers.GetOrCreateObjectForComInstance(gfxAbi, CreateObjectFlags.None);
                interop.SetRenderingDevice(_d2dDevice);
            }
            finally
            {
                Marshal.Release(gfxAbi);
            }

            DeviceRestored?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to recover Composition rendering device after device loss");
        }
    }

    public DesktopWindowTarget CreateDesktopWindowTarget(IntPtr hwnd, bool isTopmost = false)
    {
        if (_desktopInterop == null || _disposed)
            throw new ObjectDisposedException(nameof(CompositionEngine));

        int hr = _desktopInterop.CreateDesktopWindowTarget(hwnd, isTopmost, out IntPtr targetAbi);
        if (hr < 0 || targetAbi == IntPtr.Zero)
            Marshal.ThrowExceptionForHR(hr);

        try
        {
            return DesktopWindowTarget.FromAbi(targetAbi);
        }
        finally
        {
            Marshal.Release(targetAbi);
        }
    }

    public CompositionEffectBrush CreateAnimatableBlurBrush(float initialBlurAmount)
    {
        if (_blurEffectFactory == null || _compositor == null || _disposed)
            throw new ObjectDisposedException(nameof(CompositionEngine));

        var brush = _blurEffectFactory.CreateBrush();
        brush.SetSourceParameter("backdrop", _compositor.CreateHostBackdropBrush());
        brush.Properties.InsertScalar("Blur.BlurAmount", initialBlurAmount);
        return brush;
    }

    public CompositionDrawingSurface CreateDrawingSurface(int widthPx, int heightPx)
    {
        if (_graphicsDevice == null || _disposed)
            throw new ObjectDisposedException(nameof(CompositionEngine));

        return _graphicsDevice.CreateDrawingSurface(
            new Size(Math.Max(1, widthPx), Math.Max(1, heightPx)),
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            DirectXAlphaMode.Premultiplied);
    }

    public unsafe bool UploadPixelsToSurface(CompositionDrawingSurface surface, byte[] bgraPixels, int widthPx, int heightPx)
    {
        if (_disposed || _d3dContext == IntPtr.Zero || widthPx <= 0 || heightPx <= 0)
            return false;

        int stride = widthPx * 4;
        if (bgraPixels.Length < stride * heightPx)
            return false;

        IntPtr surfAbi = MarshalInspectable<CompositionDrawingSurface>.FromManaged(surface);
        ICompositionDrawingSurfaceInterop interop;
        try
        {
            interop = (ICompositionDrawingSurfaceInterop)ComWrappers.GetOrCreateObjectForComInstance(surfAbi, CreateObjectFlags.None);
        }
        finally
        {
            Marshal.Release(surfAbi);
        }

        int hr = interop.BeginDraw(IntPtr.Zero, in IidID3D11Texture2D, out IntPtr texPtr, out CompPoint offset);
        if (hr < 0 || texPtr == IntPtr.Zero)
            return false;

        try
        {
            var box = new D3D11Box
            {
                left = (uint)offset.X,
                top = (uint)offset.Y,
                front = 0,
                right = (uint)(offset.X + widthPx),
                bottom = (uint)(offset.Y + heightPx),
                back = 1
            };

            fixed (byte* pData = bgraPixels)
            {
                // ID3D11DeviceContext::UpdateSubresource (frozen COM vtable slot 48)
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, D3D11Box*, void*, uint, uint, void>)(*(IntPtr**)_d3dContext)[48])(
                    _d3dContext,
                    texPtr,
                    0,
                    &box,
                    pData,
                    (uint)stride,
                    (uint)(stride * heightPx));
            }
            return true;
        }
        finally
        {
            Marshal.Release(texPtr);
            interop.EndDraw();
        }
    }

    public static void ResizeDrawingSurface(CompositionDrawingSurface surface, int widthPx, int heightPx)
    {
        IntPtr surfAbi = MarshalInspectable<CompositionDrawingSurface>.FromManaged(surface);
        try
        {
            var interop = (ICompositionDrawingSurfaceInterop)ComWrappers.GetOrCreateObjectForComInstance(surfAbi, CreateObjectFlags.None);
            interop.Resize(new CompSize { cx = Math.Max(1, widthPx), cy = Math.Max(1, heightPx) });
        }
        finally
        {
            Marshal.Release(surfAbi);
        }
    }

    private static unsafe CompositionEffectFactory? CompileGaussianBlurFactory(Compositor compositor)
    {
        var backdropParam = new CompositionEffectSourceParameter("backdrop");
        IntPtr backdropAbi = IntPtr.Zero;
        IntPtr blurCcwUnk = IntPtr.Zero;
        IntPtr blurGePtr = IntPtr.Zero;
        IntPtr compInspect = IntPtr.Zero;
        IntPtr iComp = IntPtr.Zero;
        IntPtr propsAbi = IntPtr.Zero;
        IntPtr factoryAbi = IntPtr.Zero;

        try
        {
            backdropAbi = MarshalInterface<IGraphicsEffectSource>.FromManaged(backdropParam);
            var blur = new D2DGaussianBlurEffect { Name = "Blur", BlurAmount = 24.0f, SourceAbi = backdropAbi };
            blurCcwUnk = ComWrappers.GetOrCreateComInterfaceForObject(blur, CreateComInterfaceFlags.None);
            int hrQi = Marshal.QueryInterface(blurCcwUnk, in IidIGraphicsEffect, out blurGePtr);
            if (hrQi < 0 || blurGePtr == IntPtr.Zero)
                return null;

            compInspect = MarshalInspectable<Compositor>.FromManaged(compositor);
            hrQi = Marshal.QueryInterface(compInspect, in IidICompositor, out iComp);
            if (hrQi < 0 || iComp == IntPtr.Zero)
                return null;

            IEnumerable<string> animatableProps = ["Blur.BlurAmount"];
            propsAbi = MarshalInterface<IEnumerable<string>>.FromManaged(animatableProps);

            // ICompositor::CreateEffectFactoryWithProperties (frozen WinRT COM vtable slot 12)
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, out IntPtr, int>)(*(IntPtr**)iComp)[12])(
                iComp,
                blurGePtr,
                propsAbi,
                out factoryAbi);

            if (hr < 0 || factoryAbi == IntPtr.Zero)
            {
                Logger.Warn("ICompositor.CreateEffectFactoryWithProperties failed: 0x{Hr:X8}", hr);
                return null;
            }

            return CompositionEffectFactory.FromAbi(factoryAbi);
        }
        finally
        {
            if (factoryAbi != IntPtr.Zero) Marshal.Release(factoryAbi);
            if (propsAbi != IntPtr.Zero) Marshal.Release(propsAbi);
            if (iComp != IntPtr.Zero) Marshal.Release(iComp);
            if (compInspect != IntPtr.Zero) Marshal.Release(compInspect);
            if (blurGePtr != IntPtr.Zero) Marshal.Release(blurGePtr);
            if (blurCcwUnk != IntPtr.Zero) Marshal.Release(blurCcwUnk);
            if (backdropAbi != IntPtr.Zero) Marshal.Release(backdropAbi);
        }
    }

    private void ReleaseGraphicsDevices()
    {
        if (_d2dDevice != IntPtr.Zero) { Marshal.Release(_d2dDevice); _d2dDevice = IntPtr.Zero; }
        if (_dxgiDevice != IntPtr.Zero) { Marshal.Release(_dxgiDevice); _dxgiDevice = IntPtr.Zero; }
        if (_d3dContext != IntPtr.Zero) { Marshal.Release(_d3dContext); _d3dContext = IntPtr.Zero; }
        if (_d3dDevice != IntPtr.Zero) { Marshal.Release(_d3dDevice); _d3dDevice = IntPtr.Zero; }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        try
        {
            if (_graphicsDevice != null)
            {
                _graphicsDevice.RenderingDeviceReplaced -= OnRenderingDeviceReplaced;
                _graphicsDevice.Dispose();
                _graphicsDevice = null;
            }
        }
        catch { }

        try { _blurEffectFactory?.Dispose(); } catch { }
        _blurEffectFactory = null;

        try { _compositor?.Dispose(); } catch { }
        _compositor = null;
        _desktopInterop = null;
        _compositorInterop = null;

        ReleaseGraphicsDevices();

        if (_dispatcherQueueController != IntPtr.Zero)
        {
            Marshal.Release(_dispatcherQueueController);
            _dispatcherQueueController = IntPtr.Zero;
        }
    }
}
