using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using MapFlags = Vortice.Direct3D11.MapFlags;

namespace GlassLink.Core.Media;

/// <summary>
/// Desktop Duplication capture on its own thread. Unlike FFmpeg's synchronous ddagrab filter,
/// acquisition keeps running while the encoder converts/encodes the previous frame, which lets
/// the host follow high-refresh displays (120/144/240 Hz).
/// </summary>
internal sealed class DdaFrameCapture : IDisposable
{
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly IDXGIOutputDuplication _duplication;
    private readonly ID3D11Texture2D _staging;
    private readonly int _bufferWidth;
    private readonly int _bufferHeight;
    private readonly int _offsetX;
    private readonly int _offsetY;
    private readonly IntPtr[] _buffers;
    private readonly IntPtr[] _bitmaps;
    private readonly IntPtr _screenDc;
    private readonly IntPtr _memDc;
    private readonly object _gate = new();
    private readonly ManualResetEventSlim _firstFrame = new(false);
    private readonly Thread _thread;
    private volatile bool _running = true;
    private int _latestIndex = -1;
    private int _encoderIndex = -1;
    private long _latestVersion;

    public DdaFrameCapture(int globalOutputIndex)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? adapterFound = null;
        IDXGIOutput? outputFound = null;
        var global = 0;
        for (uint adapterIndex = 0; adapterFound == null; adapterIndex++)
        {
            if (factory.EnumAdapters1(adapterIndex, out var adapter).Failure || adapter == null)
            {
                break;
            }

            var keepAdapter = false;
            for (uint outputIndex = 0; ; outputIndex++)
            {
                if (adapter.EnumOutputs(outputIndex, out var output).Failure || output == null)
                {
                    break;
                }

                if (global == globalOutputIndex)
                {
                    adapterFound = adapter;
                    outputFound = output;
                    keepAdapter = true;
                    break;
                }

                output.Dispose();
                global++;
            }

            if (!keepAdapter)
            {
                adapter.Dispose();
            }
        }

        if (adapterFound == null || outputFound == null)
        {
            throw new InvalidOperationException($"DXGI output #{globalOutputIndex} not found");
        }

        var desc = outputFound.Description;
        _offsetX = desc.DesktopCoordinates.Left;
        _offsetY = desc.DesktopCoordinates.Top;
        _bufferWidth = desc.DesktopCoordinates.Right - desc.DesktopCoordinates.Left;
        _bufferHeight = desc.DesktopCoordinates.Bottom - desc.DesktopCoordinates.Top;

        try
        {
            var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 };
            var result = D3D11.D3D11CreateDevice(
                adapterFound,
                DriverType.Unknown,
                DeviceCreationFlags.BgraSupport,
                levels,
                out _device,
                out _,
                out _context);
            result.CheckError();
        }
        catch (Exception ex)
        {
            outputFound.Dispose();
            adapterFound.Dispose();
            throw new InvalidOperationException("D3D11 device for output failed: " + ex.Message, ex);
        }

        using (var output1 = outputFound.QueryInterface<IDXGIOutput1>())
        {
            _duplication = output1.DuplicateOutput(_device);
        }

        outputFound.Dispose();
        adapterFound.Dispose();

        _staging = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)_bufferWidth,
            Height = (uint)_bufferHeight,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
            MiscFlags = ResourceOptionFlags.None
        });

        _screenDc = GetDC(IntPtr.Zero);
        _memDc = CreateCompatibleDC(_screenDc);
        _buffers = new IntPtr[3];
        _bitmaps = new IntPtr[3];
        var bmi = new BitmapInfo
        {
            Header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = _bufferWidth,
                Height = -_bufferHeight,
                Planes = 1,
                BitCount = 32,
                Compression = 0
            }
        };
        for (var i = 0; i < 3; i++)
        {
            _bitmaps[i] = CreateDIBSection(_memDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
            if (_bitmaps[i] == IntPtr.Zero || bits == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateDIBSection failed");
            }

            _buffers[i] = bits;
        }

        _thread = new Thread(CaptureLoop)
        {
            IsBackground = true,
            Name = "GlassLink.Capture",
            Priority = ThreadPriority.Highest
        };
        _thread.Start();
    }

    public int Width => _bufferWidth;
    public int Height => _bufferHeight;
    public int Stride => _bufferWidth * 4;

    /// <summary>Returns the newest captured frame pointer; the pointer stays valid until the next newer frame is taken.</summary>
    public IntPtr AcquireLatest()
    {
        if (!_firstFrame.Wait(2000))
        {
            return IntPtr.Zero;
        }

        lock (_gate)
        {
            if (_latestVersion == 0 || _latestIndex < 0)
            {
                return IntPtr.Zero;
            }

            _encoderIndex = _latestIndex;
            return _buffers[_encoderIndex];
        }
    }

    public long Version
    {
        get
        {
            lock (_gate)
            {
                return _latestVersion;
            }
        }
    }

    private unsafe void CaptureLoop()
    {
        var writeIndex = 0;
        var lost = 0;
        try
        {
            while (_running)
            {
                var hr = _duplication.AcquireNextFrame(50, out _, out var resource);
                if (hr.Failure)
                {
                    if (hr.Code == unchecked((int)0x887A0027))
                    {
                        continue; // timeout: no desktop update, encoder duplicates the last frame
                    }

                    if (hr.Code == unchecked((int)0x887A002A) || hr.Code == unchecked((int)0x887A0005))
                    {
                        // Access lost / device removed (display mode change, UAC, GPU reset). Keep the last frame.
                        if (++lost <= 3)
                        {
                            Thread.Sleep(100);
                            continue;
                        }

                        break;
                    }

                    Thread.Sleep(10);
                    continue;
                }

                lost = 0;
                try
                {
                    using var texture = resource.QueryInterface<ID3D11Texture2D>();
                    _context.CopyResource(_staging, texture);
                    resource?.Dispose();
                    _duplication.ReleaseFrame();

                    var mapped = _context.Map(_staging, 0, MapMode.Read, MapFlags.None);
                    try
                    {
                        var dst = (byte*)_buffers[writeIndex];
                        var src = (byte*)mapped.DataPointer;
                        var rowBytes = _bufferWidth * 4;
                        if (mapped.RowPitch == rowBytes)
                        {
                            Buffer.MemoryCopy(src, dst, rowBytes * _bufferHeight, rowBytes * _bufferHeight);
                        }
                        else
                        {
                            for (var y = 0; y < _bufferHeight; y++)
                            {
                                Buffer.MemoryCopy(src + (long)y * mapped.RowPitch, dst + (long)y * rowBytes, rowBytes, rowBytes);
                            }
                        }
                    }
                    finally
                    {
                        _context.Unmap(_staging, 0);
                    }

                    DrawCursor(writeIndex, _bufferWidth, _bufferHeight);

                    lock (_gate)
                    {
                        _latestIndex = writeIndex;
                        _latestVersion++;
                    }

                    _firstFrame.Set();

                    // Pick the next buffer that is neither the newest published frame nor the one the encoder holds.
                    int next;
                    lock (_gate)
                    {
                        next = (writeIndex + 1) % 3;
                        var guard = 0;
                        while ((next == _latestIndex || next == _encoderIndex) && guard++ < 3)
                        {
                            next = (next + 1) % 3;
                        }
                    }

                    writeIndex = next;
                }
                catch
                {
                    try
                    {
                        resource?.Dispose();
                    }
                    catch
                    {
                    }

                    try
                    {
                        _duplication.ReleaseFrame();
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
            // Capture stops on fatal DXGI errors; the encoder keeps sending the last frame.
        }
        finally
        {
            _firstFrame.Set();
        }
    }

    private unsafe void DrawCursor(int index, int width, int height)
    {
        try
        {
            var info = new CursorInfo { cbSize = Marshal.SizeOf<CursorInfo>() };
            if (!GetCursorInfo(ref info) || (info.flags & CursorShowing) == 0)
            {
                return;
            }

            var x = info.ptScreenPos.X - _offsetX;
            var y = info.ptScreenPos.Y - _offsetY;
            if (x < -64 || y < -64 || x > width + 64 || y > height + 64)
            {
                return;
            }

            var old = SelectObject(_memDc, _bitmaps[index]);
            if (old != IntPtr.Zero)
            {
                DrawIconEx(_memDc, x, y, info.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
                SelectObject(_memDc, old);
            }
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        _running = false;
        try
        {
            _thread.Join(700);
        }
        catch
        {
        }

        try
        {
            _duplication.ReleaseFrame();
        }
        catch
        {
        }

        try
        {
            _duplication.Dispose();
        }
        catch
        {
        }

        try
        {
            _staging.Dispose();
        }
        catch
        {
        }

        try
        {
            _context.Dispose();
        }
        catch
        {
        }

        try
        {
            _device.Dispose();
        }
        catch
        {
        }

        for (var i = 0; i < _bitmaps.Length; i++)
        {
            if (_bitmaps[i] != IntPtr.Zero)
            {
                DeleteObject(_bitmaps[i]);
                _bitmaps[i] = IntPtr.Zero;
            }
        }

        if (_memDc != IntPtr.Zero)
        {
            DeleteDC(_memDc);
        }

        if (_screenDc != IntPtr.Zero)
        {
            ReleaseDC(IntPtr.Zero, _screenDc);
        }

        _firstFrame.Dispose();
    }

    private const int CursorShowing = 0x00000001;
    private const int DI_NORMAL = 0x0003;

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public PointStruct ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Colors;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CursorInfo pci);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, int istepIfAniCur, IntPtr hbrFlickerFreeDraw, int diFlags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo pbmi, uint usage, out IntPtr bits, IntPtr hSection, uint offset);
}
