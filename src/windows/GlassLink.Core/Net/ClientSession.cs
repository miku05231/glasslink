using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GlassLink.Core.Media;

namespace GlassLink.Core.Net;

public sealed class ClientSession : IDisposable
{
    private readonly TcpClient _tcp;
    private readonly SslStream _ssl;
    private readonly H264Decoder _decoder;
    private readonly Thread _readThread;
    private readonly object _writeGate = new();
    private volatile bool _running = true;
    private long _frameCount;
    private double _decodeMs;
    private long _lastStatsTicks = Stopwatch.GetTimestamp();

    private ClientSession(TcpClient tcp, SslStream ssl, WelcomeMessage welcome)
    {
        _tcp = tcp;
        _ssl = ssl;
        _decoder = new H264Decoder();
        Name = welcome.Name ?? "Windows";
        DeviceId = welcome.DeviceId ?? string.Empty;
        DeviceType = DeviceTypes.Normalize(welcome.DeviceType);
        _readThread = new Thread(ReadLoop)
        {
            IsBackground = true,
            Name = "GlassLink.ClientRead"
        };
        _readThread.Start();
    }

    public string Name { get; }
    public string DeviceId { get; }
    public string DeviceType { get; }
    public bool IsConnected => _running && _tcp.Connected;

    public event Action<DecodedFrame>? FrameReady;
    public event Action<byte[], long>? AudioReceived;
    public event Action<DisplayMessage>? DisplayReceived;
    public event Action<DisplaysMessage>? DisplaysReceived;
    public event Action<StatsMessage>? StatsReceived;
    public event Action<StatsMessage>? LocalStats;
    public event Action<string>? Closed;

    public static Task<ClientSession> ConnectAsync(string host, int port, string name, CancellationToken token)
        => ConnectAsync(host, port, name, Identity.DeviceId, Identity.DeviceType, token);

    public static async Task<ClientSession> ConnectAsync(
        string host, int port, string name, string deviceId, string deviceType, CancellationToken token)
    {
        var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync(host, port, token);
        var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "GlassLink",
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
        }, token);

        await NetUtil.WriteControlAsync(ssl, new HelloMessage(
            Name: name,
            DeviceId: deviceId,
            DeviceType: DeviceTypes.Normalize(deviceType)), token);

        var (header, payload) = await NetUtil.ReadPacketAsync(ssl, token);
        if (header.Type != PacketType.Control)
        {
            throw new InvalidDataException("unexpected handshake");
        }

        var welcome = JsonSerializer.Deserialize<WelcomeMessage>(payload, ControlJson.Options);
        if (welcome == null || !string.IsNullOrEmpty(welcome.Error))
        {
            ssl.Dispose();
            tcp.Dispose();
            throw new InvalidOperationException(welcome?.Error ?? "连接被拒绝");
        }

        return new ClientSession(tcp, ssl, welcome);
    }

    private void ReadLoop()
    {
        try
        {
            while (_running)
            {
                var (header, payload) = NetUtil.ReadPacketAsync(_ssl, CancellationToken.None).GetAwaiter().GetResult();
                if (header.Type == PacketType.Video)
                {
                    var start = Stopwatch.GetTimestamp();
                    var frame = _decoder.Decode(payload, header.PtsUs, (header.Flags & PacketFlags.KeyFrame) != 0);
                    _decodeMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    _frameCount++;
                    if (frame != null)
                    {
                        FrameReady?.Invoke(frame);
                    }
                }
                else if (header.Type == PacketType.Audio)
                {
                    AudioReceived?.Invoke(payload, header.PtsUs);
                }
                else if (header.Type == PacketType.Control)
                {
                    using var document = JsonDocument.Parse(payload);
                    var type = document.RootElement.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
                    switch (type)
                    {
                        case ControlTypes.Display:
                            var display = JsonSerializer.Deserialize<DisplayMessage>(payload, ControlJson.Options);
                            if (display != null)
                            {
                                DisplayReceived?.Invoke(display);
                            }
                            break;
                        case ControlTypes.Displays:
                            var displays = JsonSerializer.Deserialize<DisplaysMessage>(payload, ControlJson.Options);
                            if (displays != null)
                            {
                                DisplaysReceived?.Invoke(displays);
                            }
                            break;
                        case ControlTypes.Stats:
                            var stats = JsonSerializer.Deserialize<StatsMessage>(payload, ControlJson.Options);
                            if (stats != null)
                            {
                                StatsReceived?.Invoke(stats);
                            }
                            break;
                    }
                }

                var elapsed = Stopwatch.GetElapsedTime(_lastStatsTicks);
                if (elapsed.TotalSeconds >= 1)
                {
                    var fps = _frameCount / elapsed.TotalSeconds;
                    var decode = _decodeMs / Math.Max(1, _frameCount);
                    var stats = new StatsMessage(Fps: fps, DecodeMs: decode, Queue: 0, RttMs: 0);
                    LocalStats?.Invoke(stats);
                    SendControl(stats);
                    _frameCount = 0;
                    _decodeMs = 0;
                    _lastStatsTicks = Stopwatch.GetTimestamp();
                }
            }
        }
        catch (Exception ex)
        {
            if (_running)
            {
                Closed?.Invoke(ex.Message);
            }
        }
        finally
        {
            _running = false;
        }
    }

    public void SetOutputSize(int width, int height) => _decoder.SetOutputSize(width, height);

    public void SendInput(InputMessage message) => SendControl(message);

    public void SelectDisplay(int index) => SendControl(new SelectDisplayMessage(Index: index));

    public void RequestKeyFrame() => SendControl(new KeyFrameMessage());

    public void SendControl(object message)
    {
        if (!_running)
        {
            return;
        }

        var payload = ControlJson.Serialize(message);
        var header = new byte[PacketHeader.Size];
        new PacketHeader(PacketType.Control, PacketFlags.None, payload.Length, 0, 0, 0, 0, 0).Write(header);
        lock (_writeGate)
        {
            try
            {
                _ssl.Write(header);
                _ssl.Write(payload);
                _ssl.Flush();
            }
            catch
            {
                _running = false;
            }
        }
    }

    public void Dispose()
    {
        _running = false;
        try
        {
            _ssl.Dispose();
        }
        catch
        {
        }

        try
        {
            _tcp.Dispose();
        }
        catch
        {
        }

        try
        {
            _readThread.Join(500);
        }
        catch
        {
        }

        _decoder.Dispose();
    }
}
