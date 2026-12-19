using System;
using System.Runtime.InteropServices;
using GlassLink.Core.Media;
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
    private ID3D11Texture2D? _yTexture;
    private ID3D11Texture2D? _uTexture;
    private ID3D11Texture2D? _vTexture;
    private ID3D11ShaderResourceView? _yView;
    private ID3D11ShaderResourceView? _uView;
    private ID3D11ShaderResourceView? _vView;
    private ID3D11RenderTargetView? _renderTarget;
    private ID3D11VertexShader? _vertexShader;
    private ID3D11PixelShader? _pixelShader;
    private ID3D11SamplerState? _sampler;
    private ID3D11RasterizerState? _rasterizer;
    private ID3D11Texture2D? _backBuffer;
    private int _width;
    private int _height;
    private bool _attached;

    public VideoSurface(SwapChainPanel panel)
    {
        _panel = panel;
        CreateDevice();
        _vertexShader = _device.CreateVertexShader(VideoShaders.Vertex);
        _pixelShader = _device.CreatePixelShader(VideoShaders.Pixel);
        _sampler = _device.CreateSamplerState(new SamplerDescription(
            Filter.MinMagMipLinear,
            TextureAddressMode.Clamp,
            TextureAddressMode.Clamp,
            TextureAddressMode.Clamp,
            0,
            1,
            ComparisonFunction.Never,
            new Color4(0, 0, 0, 0),
            0,
            float.MaxValue));
        _rasterizer = _device.CreateRasterizerState(RasterizerDescription.CullNone);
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


    /// <summary>Uploads Y/U/V planes and converts to RGB on the GPU, then presents to the panel.</summary>
    public void Present(DecodedFrame frame)
    {
        var y = frame.Y;
        var u = frame.U;
        var v = frame.V;
        if (frame.Width <= 0 || frame.Height <= 0 ||
            y.Length < frame.YStride * frame.Height ||
            u.Length < frame.UStride * (frame.Height / 2) ||
            v.Length < frame.VStride * (frame.Height / 2))
        {
            return;
        }

        if (_swapChain == null || frame.Width != _width || frame.Height != _height)
        {
            Recreate(frame.Width, frame.Height);
        }

        _context.UpdateSubresource(y, _yTexture!, 0, (uint)frame.YStride, 0);
        _context.UpdateSubresource(u, _uTexture!, 0, (uint)frame.UStride, 0);
        _context.UpdateSubresource(v, _vTexture!, 0, (uint)frame.VStride, 0);

        _context.OMSetRenderTargets(_renderTarget);
        _context.RSSetViewport(new Viewport(0, 0, _width, _height));
        _context.RSSetState(_rasterizer);
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.IASetInputLayout(null);
        _context.VSSetShader(_vertexShader);
        _context.PSSetShader(_pixelShader);
        _context.PSSetShaderResource(0, _yView);
        _context.PSSetShaderResource(1, _uView);
        _context.PSSetShaderResource(2, _vView);
        _context.PSSetSampler(0, _sampler);
        _context.Draw(3, 0);
        _swapChain?.Present(0, PresentFlags.None);
    }

    private void Recreate(int width, int height)
    {
        _renderTarget?.Dispose();
        _yView?.Dispose();
        _uView?.Dispose();
        _vView?.Dispose();
        _yTexture?.Dispose();
        _uTexture?.Dispose();
        _vTexture?.Dispose();
        _backBuffer?.Dispose();
        _swapChain2?.Dispose();
        _swapChain?.Dispose();
        _renderTarget = null;
        _yView = _uView = _vView = null;
        _yTexture = _uTexture = _vTexture = null;
        _backBuffer = null;
        _swapChain = null;
        _swapChain2 = null;

        _width = width;
        _height = height;

        _yTexture = CreatePlane(width, height);
        _uTexture = CreatePlane(width / 2, height / 2);
        _vTexture = CreatePlane(width / 2, height / 2);
        _yView = _device.CreateShaderResourceView(_yTexture);
        _uView = _device.CreateShaderResourceView(_uTexture);
        _vView = _device.CreateShaderResourceView(_vTexture);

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
        _renderTarget = _device.CreateRenderTargetView(_backBuffer);
        AttachToPanel(_swapChain);
        _attached = true;
    }

    private ID3D11Texture2D CreatePlane(int width, int height)
    {
        var desc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.R8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None
        };
        return _device.CreateTexture2D(desc);
    }

    private void AttachToPanel(IDXGISwapChain1 swapChain)
    {
        var native = WinRT.CastExtensions.As<ISwapChainPanelNative>(_panel);
        native.SetSwapChain(swapChain.NativePointer);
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
        _renderTarget?.Dispose();
        _yView?.Dispose();
        _uView?.Dispose();
        _vView?.Dispose();
        _yTexture?.Dispose();
        _uTexture?.Dispose();
        _vTexture?.Dispose();
        _backBuffer?.Dispose();
        _swapChain2?.Dispose();
        _swapChain?.Dispose();
        _vertexShader?.Dispose();
        _pixelShader?.Dispose();
        _sampler?.Dispose();
        _rasterizer?.Dispose();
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
