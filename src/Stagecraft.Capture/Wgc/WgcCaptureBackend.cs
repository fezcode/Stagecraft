using System.Diagnostics;
using System.Runtime.InteropServices;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Stagecraft.Capture.Wgc;

/// <summary>What to capture. Exactly one of window or monitor; a region is a crop of its monitor (spec 01 §3.1).</summary>
public sealed record WgcCaptureTarget(nint Window, DisplayMonitor? Monitor, PixelRect? RegionOnMonitor)
{
    public static WgcCaptureTarget ForWindow(nint hwnd) => new(hwnd, null, null);

    public static WgcCaptureTarget ForMonitor(DisplayMonitor monitor) => new(0, monitor, null);

    /// <summary><paramref name="region"/> is relative to the monitor's top-left corner.</summary>
    public static WgcCaptureTarget ForRegion(DisplayMonitor monitor, PixelRect region) => new(0, monitor, region);
}

/// <summary>
/// Windows.Graphics.Capture backend (spec 02 §5.6): captures only the declared window or monitor, with the OS
/// cursor disabled and the yellow border off where Windows allows it. Frames arrive on the frame pool's thread,
/// are copied to CPU memory through a staging texture, and are stamped with their QPC presentation time
/// (<c>SystemRelativeTime</c>), so video and events share one clock.
/// </summary>
public sealed class WgcCaptureBackend : IFrameCaptureBackend, IDescribedCaptureBackend, IPooledFrameBackend
{
    static readonly Guid GraphicsCaptureItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    static readonly Guid Texture2DIid = typeof(ID3D11Texture2D).GUID;

    readonly WgcCaptureTarget target;
    readonly ID3D11Device device;
    readonly ID3D11DeviceContext context;
    readonly IDirect3DDevice winrtDevice;
    readonly GraphicsCaptureItem item;
    readonly Direct3D11CaptureFramePool pool;
    readonly GraphicsCaptureSession session;
    readonly Lock frameLock = new();
    ID3D11Texture2D? staging;
    SizeInt32 poolSize;
    RawBgraFrame? latest;
    Exception? frameError;
    bool disposed;

    public WgcCaptureBackend(WgcCaptureTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!GraphicsCaptureSession.IsSupported())
        {
            throw new RunnerException("STG2405", "Windows.Graphics.Capture is not supported on this system (Windows 10 1903+ required).");
        }
        this.target = target;
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, null, out var created).CheckError();
        device = created!;
        context = device.ImmediateContext;
        winrtDevice = CreateWinRtDevice(device);
        item = target.Window != 0 ? CreateItemForWindow(target.Window) : CreateItemForMonitor(target.Monitor!.Handle);

        poolSize = item.Size;
        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, poolSize);
        session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false; // the renderer draws the cursor from the event log
        TryDisableBorder(session);
        pool.FrameArrived += OnFrameArrived;
        session.StartCapture();
    }

    /// <summary>Frame buffers are rented here and returned by <see cref="CaptureSession"/> once encoded.</summary>
    public FrameBufferPool Buffers { get; } = new();

    public PixelRect CaptureBounds
    {
        get
        {
            if (target.Window != 0) return DisplayInfo.WindowBounds(target.Window);
            var m = target.Monitor!.Bounds;
            return target.RegionOnMonitor is { } r ? new PixelRect(m.X + r.X, m.Y + r.Y, r.Width, r.Height) : m;
        }
    }

    public RawBgraFrame? TryCaptureFrame()
    {
        lock (frameLock)
        {
            if (frameError is { } error)
            {
                frameError = null;
                throw new RunnerException("STG2402", $"Screen capture failed: {error.Message}");
            }
            var frame = latest;
            latest = null;
            return frame;
        }
    }

    public CaptureInfo Describe()
    {
        var bounds = CaptureBounds;
        if (target.Window != 0)
        {
            var monitor = DisplayInfo.ForWindow(target.Window);
            return new CaptureInfo("window", $"0x{target.Window:X}", DisplayInfo.WindowTitle(target.Window), null, bounds.ToArray(), ToInfo(monitor));
        }
        return new CaptureInfo(target.RegionOnMonitor is null ? "monitor" : "region", null, null, null, bounds.ToArray(), ToInfo(target.Monitor!));
    }

    static MonitorInfo ToInfo(DisplayMonitor m) => new(m.Index, m.Device, m.Bounds.ToArray(), m.Dpi);

    void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        try
        {
            using var frame = sender.TryGetNextFrame();
            if (frame is null) return;
            var content = frame.ContentSize;
            if (content.Width != poolSize.Width || content.Height != poolSize.Height)
            {
                // The window was resized: recreate the pool at the new size (CaptureSession letterboxes and warns).
                poolSize = content;
                sender.Recreate(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, poolSize);
            }

            var qpc = frame.SystemRelativeTime.Ticks * Stopwatch.Frequency / TimeSpan.TicksPerSecond;
            var pixels = CopyToCpu(frame.Surface, content.Width, content.Height, out var width, out var height);
            if (pixels is null) return;
            var captured = new RawBgraFrame(qpc, width, height, pixels);
            if (target.RegionOnMonitor is { } region)
            {
                var cropped = captured.Crop(region, Buffers.Rent);
                if (!ReferenceEquals(cropped.Pixels, pixels)) Buffers.Release(pixels);
                captured = cropped;
            }
            RawBgraFrame? superseded;
            lock (frameLock)
            {
                superseded = latest;
                latest = captured;
            }
            Buffers.Release(superseded?.Pixels); // never handed out: back to the pool
        }
        catch (Exception ex) when (!disposed)
        {
            lock (frameLock) frameError = ex;
        }
    }

    byte[]? CopyToCpu(IDirect3DSurface surface, int contentWidth, int contentHeight, out int width, out int height)
    {
        var access = surface.As<IDirect3DDxgiInterfaceAccess>();
        var iid = Texture2DIid;
        var texturePointer = access.GetInterface(ref iid);
        using var texture = new ID3D11Texture2D(texturePointer);
        var desc = texture.Description;
        width = Math.Min(contentWidth, (int)desc.Width);
        height = Math.Min(contentHeight, (int)desc.Height);
        if (width <= 0 || height <= 0) return null;

        if (staging is null || staging.Description.Width != desc.Width || staging.Description.Height != desc.Height)
        {
            staging?.Dispose();
            staging = device.CreateTexture2D(new Texture2DDescription
            {
                Width = desc.Width,
                Height = desc.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = desc.Format,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Staging,
                BindFlags = BindFlags.None,
                CPUAccessFlags = CpuAccessFlags.Read,
                MiscFlags = ResourceOptionFlags.None,
            });
        }

        context.CopyResource(staging, texture);
        var mapped = context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var rowBytes = width * 4;
            var pixels = Buffers.Rent(rowBytes * height);
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(mapped.DataPointer + y * (nint)mapped.RowPitch, pixels, y * rowBytes, rowBytes);
            }
            return pixels;
        }
        finally
        {
            context.Unmap(staging, 0);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pool.FrameArrived -= OnFrameArrived;
        session.Dispose();
        pool.Dispose();
        staging?.Dispose();
        winrtDevice.Dispose();
        context.Dispose();
        device.Dispose();
    }

    static IDirect3DDevice CreateWinRtDevice(ID3D11Device d3dDevice)
    {
        using var dxgiDevice = d3dDevice.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out var inspectable));
        try
        {
            return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            Marshal.Release(inspectable);
        }
    }

    static GraphicsCaptureItem CreateItemForWindow(nint hwnd)
    {
        if (!DisplayInfo.IsWindow(hwnd)) throw new RunnerException("STG2403", $"The capture window 0x{hwnd:X} no longer exists.");
        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var iid = GraphicsCaptureItemIid;
        var pointer = interop.CreateForWindow(hwnd, ref iid);
        try { return GraphicsCaptureItem.FromAbi(pointer); }
        finally { Marshal.Release(pointer); }
    }

    static GraphicsCaptureItem CreateItemForMonitor(nint hmonitor)
    {
        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var iid = GraphicsCaptureItemIid;
        var pointer = interop.CreateForMonitor(hmonitor, ref iid);
        try { return GraphicsCaptureItem.FromAbi(pointer); }
        finally { Marshal.Release(pointer); }
    }

    /// <summary>
    /// Turns off the yellow capture border (Windows 11). The property is not in the 19041 projection, so it is set
    /// through its WinRT interface; on older Windows, or when not allowed, the border simply stays. It is drawn
    /// outside the captured content either way, so it never appears in the take.
    /// </summary>
    static void TryDisableBorder(GraphicsCaptureSession captureSession)
    {
        try
        {
            captureSession.As<IGraphicsCaptureSession3>().put_IsBorderRequired(false);
        }
        catch (Exception ex) when (ex is InvalidCastException or UnauthorizedAccessException or COMException)
        {
        }
    }

    // .NET cannot marshal InterfaceIsIInspectable, so the three IInspectable slots are declared as placeholders to
    // keep the property methods at their real vtable offsets.
    [ComImport]
    [Guid("F2CDD966-22AE-5EA1-9596-3A289344C3BE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureSession3
    {
        void GetIids();

        void GetRuntimeClassName();

        void GetTrustLevel();

        [return: MarshalAs(UnmanagedType.U1)]
        bool get_IsBorderRequired();

        void put_IsBorderRequired([MarshalAs(UnmanagedType.U1)] bool value);
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow(nint window, ref Guid iid);

        nint CreateForMonitor(nint monitor, ref Guid iid);
    }

    [ComImport]
    [Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDirect3DDxgiInterfaceAccess
    {
        nint GetInterface(ref Guid iid);
    }
}
