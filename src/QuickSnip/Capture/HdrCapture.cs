using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using QuickSnip.Core;
using Windows.Foundation.Metadata;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace QuickSnip.Capture;

/// <summary>
/// Grabs one HDR monitor through Windows.Graphics.Capture in FP16 and tone-maps it into an 8-bit bitmap
/// (docs/plans/2026-12-10-hdr-capture.md). D3D11 has no WinRT projection, so its few calls are raw vtable
/// calls; slot numbers are counted from the SDK's d3d11.h. Throws on any failure; the caller falls back to GDI.
/// </summary>
internal static unsafe class HdrCapture
{
    private static readonly Guid IidGraphicsCaptureItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid IidGraphicsCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid IidDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    private static readonly Guid IidDxgiDevice = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
    private static readonly Guid IidTexture2D = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");

    // Vtable slots, IUnknown's three included.
    private const int ItemInteropCreateForMonitor = 4;
    private const int DxgiAccessGetInterface = 3;
    private const int DeviceCreateTexture2D = 5;
    private const int Texture2DGetDesc = 10;
    private const int ContextMap = 14;
    private const int ContextUnmap = 15;
    private const int ContextCopyResource = 47;

    private const int FrameTimeoutMs = 500;

    // One device for the run, created on the first HDR capture; dropped after a failure so a lost
    // device (driver reset) is rebuilt next time.
    private static IntPtr _device, _context;
    private static IDirect3DDevice? _winrtDevice;

    public static void Capture(Screen screen, Bitmap target, int sdrWhiteLevel)
    {
        try
        {
            EnsureDevice();
            CaptureInto(screen, target, HdrToneMap.BuildTable(sdrWhiteLevel));
        }
        catch (Exception ex) when (ex is not (TimeoutException or InvalidOperationException))
        {
            ReleaseDevice(); // no frame or a size mismatch leaves the device healthy
            throw;
        }
    }

    private static void CaptureInto(Screen screen, Bitmap target, byte[] table)
    {
        var item = CreateItem(screen);
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            _winrtDevice, DirectXPixelFormat.R16G16B16A16Float, 1, item.Size);
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
            session.IsBorderRequired = false;
        session.StartCapture();

        using var frame = WaitForFrame(pool)
            ?? throw new TimeoutException($"No frame within {FrameTimeoutMs} ms.");
        var size = frame.ContentSize;
        if (size.Width != target.Width || size.Height != target.Height)
            throw new InvalidOperationException(
                $"Frame {size.Width}x{size.Height} does not match the monitor {target.Width}x{target.Height}.");
        CopyFrame(frame.Surface, target, table);
    }

    private static Direct3D11CaptureFrame? WaitForFrame(Direct3D11CaptureFramePool pool)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var frame = pool.TryGetNextFrame();
            if (frame is not null)
                return frame;
            if (clock.ElapsedMilliseconds >= FrameTimeoutMs)
                return null;
            Thread.Sleep(5);
        }
    }

    private static GraphicsCaptureItem CreateItem(Screen screen)
    {
        var b = screen.Bounds;
        IntPtr monitor = MonitorFromPoint(new Point(b.Left + b.Width / 2, b.Top + b.Height / 2), MonitorDefaultToNearest);
        IntPtr item = IntPtr.Zero;
        using var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem", IidGraphicsCaptureItemInterop);
        try
        {
            IntPtr factoryPtr = factory.ThisPtr;
            Guid itemIid = IidGraphicsCaptureItem;
            Check(((delegate* unmanaged<IntPtr, IntPtr, Guid*, IntPtr*, int>)Vtbl(factoryPtr)[ItemInteropCreateForMonitor])(
                factoryPtr, monitor, &itemIid, &item));
            return GraphicsCaptureItem.FromAbi(item); // takes its own reference
        }
        finally
        {
            Release(item);
        }
    }

    private static void EnsureDevice()
    {
        if (_winrtDevice is not null)
            return;
        IntPtr dxgi = IntPtr.Zero, inspectable = IntPtr.Zero;
        try
        {
            Check(D3D11CreateDevice(IntPtr.Zero, DriverTypeHardware, IntPtr.Zero, CreateDeviceBgraSupport,
                IntPtr.Zero, 0, SdkVersion, out _device, IntPtr.Zero, out _context));
            Check(Marshal.QueryInterface(_device, in IidDxgiDevice, out dxgi));
            Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
            _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            Release(dxgi);
            Release(inspectable);
        }
    }

    private static void ReleaseDevice()
    {
        _winrtDevice?.Dispose();
        _winrtDevice = null;
        Release(_context);
        Release(_device);
        _context = _device = IntPtr.Zero;
    }

    private static void CopyFrame(IDirect3DSurface surface, Bitmap target, byte[] table)
    {
        IntPtr surfacePtr = MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        IntPtr access = IntPtr.Zero, texture = IntPtr.Zero, staging = IntPtr.Zero;
        try
        {
            Check(Marshal.QueryInterface(surfacePtr, in IidDxgiInterfaceAccess, out access));
            Guid texIid = IidTexture2D;
            Check(((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Vtbl(access)[DxgiAccessGetInterface])(
                access, &texIid, &texture));

            Texture2DDesc desc;
            ((delegate* unmanaged<IntPtr, Texture2DDesc*, void>)Vtbl(texture)[Texture2DGetDesc])(texture, &desc);
            if (desc.Width < target.Width || desc.Height < target.Height || desc.Format != DxgiFormatR16G16B16A16Float)
                throw new InvalidOperationException(
                    $"Unexpected texture {desc.Width}x{desc.Height} format {desc.Format}.");
            desc.MipLevels = 1;
            desc.ArraySize = 1;
            desc.SampleCount = 1;
            desc.SampleQuality = 0;
            desc.Usage = UsageStaging;
            desc.BindFlags = 0;
            desc.CpuAccessFlags = CpuAccessRead;
            desc.MiscFlags = 0;
            Check(((delegate* unmanaged<IntPtr, Texture2DDesc*, void*, IntPtr*, int>)Vtbl(_device)[DeviceCreateTexture2D])(
                _device, &desc, null, &staging));

            ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Vtbl(_context)[ContextCopyResource])(_context, staging, texture);
            MappedSubresource mapped;
            Check(((delegate* unmanaged<IntPtr, IntPtr, uint, int, uint, MappedSubresource*, int>)Vtbl(_context)[ContextMap])(
                _context, staging, 0, MapRead, 0, &mapped));
            try
            {
                if (mapped.RowPitch < (uint)target.Width * 8)
                    throw new InvalidOperationException($"Row pitch {mapped.RowPitch} too small for {target.Width} pixels.");
                Convert(mapped, target, table);
            }
            finally
            {
                ((delegate* unmanaged<IntPtr, IntPtr, uint, void>)Vtbl(_context)[ContextUnmap])(_context, staging, 0);
            }
        }
        finally
        {
            Release(staging);
            Release(texture);
            Release(access);
            Release(surfacePtr);
        }
    }

    // FP16 RGBA (8 bytes per pixel) to the bitmap's BGRX bytes through the lookup table.
    private static void Convert(MappedSubresource mapped, Bitmap target, byte[] table)
    {
        int width = target.Width, height = target.Height;
        var data = target.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            fixed (byte* t = table)
            {
                for (int y = 0; y < height; y++)
                {
                    ushort* src = (ushort*)((byte*)mapped.Data + (long)y * mapped.RowPitch);
                    byte* dst = (byte*)data.Scan0 + (long)y * data.Stride;
                    for (int x = 0; x < width; x++, src += 4, dst += 4)
                    {
                        dst[0] = t[src[2]];
                        dst[1] = t[src[1]];
                        dst[2] = t[src[0]];
                        dst[3] = 255;
                    }
                }
            }
        }
        finally
        {
            target.UnlockBits(data);
        }
    }

    private static IntPtr* Vtbl(IntPtr comObject) => *(IntPtr**)comObject;

    private static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    private static void Release(IntPtr comObject)
    {
        if (comObject != IntPtr.Zero)
            Marshal.Release(comObject);
    }

    private const int DriverTypeHardware = 1;
    private const uint CreateDeviceBgraSupport = 0x20;
    private const uint SdkVersion = 7;
    private const uint DxgiFormatR16G16B16A16Float = 10;
    private const uint UsageStaging = 3;
    private const uint CpuAccessRead = 0x20000;
    private const int MapRead = 1;
    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Texture2DDesc
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality,
            Usage, BindFlags, CpuAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MappedSubresource
    {
        public IntPtr Data;
        public uint RowPitch, DepthPitch;
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
        IntPtr featureLevels, uint featureLevelCount, uint sdkVersion,
        out IntPtr device, IntPtr featureLevel, out IntPtr immediateContext);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, uint flags);
}
