using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace GlassLink.Video;

public sealed class VideoSurface : IDisposable
{
    private readonly SwapChainPanel _panel;
    private ID3D11Device _device = null!;
    private ID3D11DeviceContext _context = null!;
    private IDXGISwapChain1? _swapChain;
    private IDXGISwapChain2? _swapChain2;
    private ID3D11Texture2D? _texture;
    private ID3D11Texture2D? _backBuffer;
    private int _width;
    private int _height;
    private bool _attached;

    public VideoSurface(SwapChainPanel panel)
    {
        _panel = panel;
        CreateDevice();
        _panel.CompositionScaleChanged += (_, _) => ApplyTransform();
        _panel.SizeChanged += (_, _) => ApplyTransform();
    }

    public int VideoWidth => _width;
    public int VideoHeight => _height;

    private void CreateDevice()
    {
        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 };
        var result = D3D11.D3D11CreateDevice(
            null,
            DriverType.Hardware,
            DeviceCreationFlags.BgraSupport,
            levels,
            out _device,
            out _,
            out _context);

        if (result.Failure)
        {
            result = D3D11.D3D11CreateDevice(
                null,
                DriverType.Warp,
                DeviceCreationFlags.BgraSupport,
                levels,
                out _device,
                out _,
                out _context);
        }

        result.CheckError();
    }

    public void Present(byte[] bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4)
        {
            return;
        }

        if (_swapChain == null || width != _width || height != _height)
        {
            Recreate(width, height);
        }

        _context.UpdateSubresource(bgra, _texture!, 0, (uint)(width * 4), 0);

        if (_backBuffer != null && _texture != null)
        {
            _context.CopyResource(_backBuffer, _texture);
        }

        _swapChain?.Present(1, PresentFlags.None);
    }

    private void Recreate(int width, int height)
    {
        _backBuffer?.Dispose();
        _texture?.Dispose();
        _swapChain?.Dispose();
        _swapChain = null;
        _backBuffer = null;
        _texture = null;

        _width = width;
        _height = height;

        var desc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource | BindFlags.RenderTarget,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None
        };
        _texture = _device.CreateTexture2D(desc);

        using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();

        var swapDesc = new SwapChainDescription1
        {
            Width = (uint)width,
            Height = (uint)height,
            Format = Format.B8G8R8A8_UNorm,
            Stereo = false,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = AlphaMode.Ignore,
            Flags = SwapChainFlags.None
        };

        _swapChain = factory.CreateSwapChainForComposition(_device, swapDesc);
        _backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);

        if (!_attached)
        {
            AttachToPanel(_swapChain);
            _attached = true;
        }
        else
        {
            AttachToPanel(_swapChain);
        }
    }

    private void AttachToPanel(IDXGISwapChain1 swapChain)
    {
        var native = WinRT.CastExtensions.As<ISwapChainPanelNative>(_panel);
        native.SetSwapChain(swapChain.NativePointer);
        _swapChain2?.Dispose();
        _swapChain2 = swapChain.QueryInterface<IDXGISwapChain2>();
        ApplyTransform();
    }

    /// <summary>
    /// A SwapChainPanel maps swap chain pixels to DIPs one to one, so at any scale
    /// factor above 100% the picture is blown up by the scale and cropped. Map the
    /// swap chain onto the panel's pixel size explicitly instead.
    /// </summary>
    private void ApplyTransform()
    {
        if (_swapChain2 is null || _width <= 0 || _height <= 0)
        {
            return;
        }

        var panelWidth = (float)_panel.ActualWidth;
        var panelHeight = (float)_panel.ActualHeight;
        if (panelWidth <= 0 || panelHeight <= 0)
        {
            return;
        }

        var matrix = new System.Numerics.Matrix3x2(
            panelWidth / _width, 0,
            0, panelHeight / _height,
            0, 0);
        _swapChain2.MatrixTransform = matrix;
    }

    public void Dispose()
    {
        _backBuffer?.Dispose();
        _texture?.Dispose();
        _swapChain2?.Dispose();
        _swapChain?.Dispose();
        _context?.Dispose();
        _device?.Dispose();
    }

    [ComImport]
    [Guid("63aad0b8-7c24-40ff-85a8-640d944cc325")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISwapChainPanelNative
    {
        void SetSwapChain(IntPtr swapChain);
    }
}
