using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GlassLink.Core.Display;
using GlassLink.Core.Input;
using GlassLink.Core.Media;

namespace GlassLink.Core.Net;

public sealed class HostServer : IDisposable
{
    private readonly object _clientsGate = new();
    private readonly object _audioGate = new();
    private readonly List<ClientLink> _clients = new();
    private readonly X509Certificate2 _certificate;
    private readonly object _streamGate = new();
    private CancellationTokenSource? _cts;
    private TcpListener? _listener;
    private ScreenEncoder? _encoder;
    private AudioStreamer? _audio;
    private MonitorInfo? _monitor;
    private Thread? _displayWatch;
    private string _displaySignature = string.Empty;
    private readonly object _traceGate = new();
    private bool _logNextPointer = true;
    private MonitorRect _lastLoggedTarget;
    private DateTime _lastPointerTrace = DateTime.MinValue;
    private int _fps = 60;
    private int _width;
    private int _height;
    private int _bitrateKbps = 18000;
    private bool _audioEnabled;
    private int _pendingClients;

    public HostServer()
    {
        _certificate = Identity.LoadOrCreate();
        DeviceId = Identity.DeviceId;
        DeviceType = Identity.DeviceType;
    }

    public string DeviceId { get; }
    public string DeviceType { get; }
    public int Port { get; private set; } = 45833;
    public string Name { get; set; } = Environment.MachineName;
    public bool IsRunning => _listener != null;
    public bool IsStreaming => _encoder?.IsRunning == true;
    public bool AudioEnabled => _audioEnabled;
    public MonitorInfo? Monitor => _monitor;
    public int Width => _width;
    public int Height => _height;
    public int Fps => _fps;
    public long EncodedFrames => _encoder?.EncodedFrames ?? 0;

    public IReadOnlyList<MonitorInfo> Displays => DisplayManager.GetMonitors();

    public int SelectedDisplayIndex
    {
        get
        {
            var monitor = _monitor;
            if (monitor == null)
            {
                return -1;
            }

            var monitors = DisplayManager.GetMonitors();
            for (var i = 0; i < monitors.Count; i++)
            {
                if (string.Equals(monitors[i].GdiDeviceName, monitor.GdiDeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }
    }

    public int ClientCount
    {
        get
        {
            lock (_clientsGate)
            {
                return _clients.Count;
            }
        }
    }

    /// <summary>Invoked after a client says hello and before the host answers with display info.</summary>
    public Func<Task>? ClientConnecting { get; set; }
    public event Action? ClientsDrained;
    public event Action<string>? ClientConnected;
    public event Action<string>? StatusChanged;
    public event Action<StatsMessage>? StatsReceived;
    public event Action<string>? Faulted;

    public bool HasActiveConnections
    {
        get
        {
            lock (_clientsGate)
            {
                return _clients.Count + Volatile.Read(ref _pendingClients) > 0;
            }
        }
    }
    public event Action<string>? Trace;
    public event Action<string>? AudioLog;

    public void Start(int port = 45833)
    {
        Stop();
        Port = port;
        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        _ = Task.Run(() => AcceptLoop(_cts.Token));
        _displaySignature = DisplaySignature();
        _displayWatch = new Thread(() => DisplayWatchLoop(_cts.Token))
        {
            IsBackground = true,
            Name = "GlassLink.DisplayWatch"
        };
        _displayWatch.Start();
        StatusChanged?.Invoke($"监听 {port}");
    }

    public void StartStream(MonitorInfo monitor, int width, int height, int fps, int bitrateKbps)
    {
        lock (_streamGate)
        {
            _fps = Math.Clamp(fps, 10, 240);
            _bitrateKbps = Math.Clamp(bitrateKbps, 1000, 80000);
            _monitor = monitor;
            StartEncoder(monitor, width, height);
        }

        BroadcastDisplayState();
        BroadcastDisplays();
        StatusChanged?.Invoke($"正在串流 {_width}×{_height}@{_fps} · {_encoder?.EncoderName}");
    }

    public bool SwitchDisplay(int index)
    {
        var monitors = DisplayManager.GetMonitors();
        if (index < 0 || index >= monitors.Count)
        {
            Trace?.Invoke($"switch display #{index} rejected: only {monitors.Count} display(s)");
            return false;
        }

        var target = monitors[index];
        lock (_streamGate)
        {
            var same = _monitor != null &&
                string.Equals(_monitor.GdiDeviceName, target.GdiDeviceName, StringComparison.OrdinalIgnoreCase);
            Trace?.Invoke(
                $"switch display #{index} {target.Description} {target.Rect.Width}x{target.Rect.Height} " +
                $"same={same} clients={ClientCount} target={target.Rect.Left},{target.Rect.Top},{target.Rect.Width},{target.Rect.Height}");
            if (same)
            {
                BroadcastDisplays();
                return true;
            }

            _monitor = target;
            StartEncoder(target, target.Rect.Width, target.Rect.Height);
        }

        BroadcastDisplayState();
        BroadcastDisplays();
        StatusChanged?.Invoke($"正在串流 {_width}×{_height}@{_fps} · {_monitor?.Description}");
        return true;
    }

    private void StartEncoder(MonitorInfo monitor, int width, int height)
    {
        _encoder?.Dispose();
        _encoder = null;

        var dxgi = DisplayManager.GetDxgiOutputIndex(monitor.GdiDeviceName);
        if (dxgi < 0)
        {
            throw new InvalidOperationException("无法获取显示器的 DXGI 输出索引");
        }

        InputInjector.SetTarget(monitor.Rect);

        var fps = _fps;
        var encoder = new ScreenEncoder();
        encoder.Faulted += message => Faulted?.Invoke(message);
        encoder.Log += message => Trace?.Invoke("encoder: " + message);
        encoder.FrameReady += frame =>
        {
            byte[] header = new byte[PacketHeader.Size];
            new PacketHeader(
                PacketType.Video,
                frame.KeyFrame ? PacketFlags.KeyFrame : PacketFlags.None,
                frame.Data.Length,
                frame.PtsUs,
                frame.Width,
                frame.Height,
                fps,
                0).Write(header);

            lock (_clientsGate)
            {
                foreach (var client in _clients)
                {
                    client.EnqueueVideo(header, frame.Data, frame.KeyFrame);
                }
            }
        };

        encoder.Start(dxgi, width, height, fps, _bitrateKbps);
        _encoder = encoder;
        _lastEncodedLog = encoder.EncodedFrames;
        _lastEncodedTime = Environment.TickCount64;
        _encodedLogTimer ??= new Timer(_ => LogEncodedRate(), null, 1000, 1000);
        _width = encoder.Width;
        _height = encoder.Height;
        lock (_traceGate)
        {
            _logNextPointer = true;
        }

        Trace?.Invoke(
            $"encoder start display={monitor.GdiDeviceName} dxgi={dxgi} {_width}x{_height}@{fps} " +
            $"target={monitor.Rect.Left},{monitor.Rect.Top},{monitor.Rect.Width},{monitor.Rect.Height}");
    }

    private long _lastEncodedLog;
    private long _lastEncodedTime;
    private Timer? _encodedLogTimer;

    private void LogEncodedRate()
    {
        var encoder = _encoder;
        if (encoder == null)
        {
            return;
        }

        var now = encoder.EncodedFrames;
        var ms = Environment.TickCount64 - _lastEncodedTime;
        if (ms <= 0)
        {
            return;
        }

        var fps = (now - _lastEncodedLog) * 1000.0 / ms;
        _lastEncodedLog = now;
        _lastEncodedTime = Environment.TickCount64;
        Trace?.Invoke($"host encode fps={fps:F1} target={_fps} clients={ClientCount}");
    }

    private void BroadcastDisplayState()
    {
        BroadcastControl(new DisplayMessage(
            Type: ControlTypes.Display,
            Width: _width,
            Height: _height,
            Fps: _fps,
            Rotation: 0,
            Interactive: _monitor != null,
            DisplayIndex: SelectedDisplayIndex,
            DisplayName: _monitor?.Description));
    }

    public DisplayEntryDto[] BuildDisplayList()
    {
        var monitors = DisplayManager.GetMonitors();
        var active = _monitor?.GdiDeviceName;
        var entries = new DisplayEntryDto[monitors.Count];
        for (var i = 0; i < monitors.Count; i++)
        {
            var monitor = monitors[i];
            var name = string.IsNullOrWhiteSpace(monitor.Description) ? monitor.GdiDeviceName : monitor.Description;
            entries[i] = new DisplayEntryDto(
                Index: i,
                Name: name,
                DeviceName: monitor.GdiDeviceName,
                Width: monitor.Rect.Width,
                Height: monitor.Rect.Height,
                Primary: monitor.IsPrimary,
                Virtual: monitor.IsVirtual,
                Active: active != null && string.Equals(monitor.GdiDeviceName, active, StringComparison.OrdinalIgnoreCase));
        }

        return entries;
    }

    public void BroadcastDisplays()
    {
        BroadcastControl(new DisplaysMessage(Type: ControlTypes.Displays, Displays: BuildDisplayList()));
    }

    private string DisplaySignature()
        => string.Join(';', DisplayManager.GetMonitors().Select(m =>
            $"{m.GdiDeviceName}:{m.Rect.Left},{m.Rect.Top},{m.Rect.Width}x{m.Rect.Height}:{m.IsPrimary}"));

    private void DisplayWatchLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                Thread.Sleep(1500);
                var signature = DisplaySignature();
                if (!string.Equals(signature, _displaySignature, StringComparison.Ordinal))
                {
                    _displaySignature = signature;
                    Trace?.Invoke("display list changed: " + signature);
                    BroadcastDisplays();
                }
            }
            catch (Exception ex)
            {
                Trace?.Invoke("display watch failed: " + ex.Message);
            }
        }
    }

    public void StopStream()
    {
        SetAudioEnabled(false);
        lock (_streamGate)
        {
            _encoder?.Dispose();
            _encoder = null;
            _monitor = null;
        }
        StatusChanged?.Invoke("已停止串流");
    }

    public bool SetAudioEnabled(bool enabled)
    {
        lock (_audioGate)
        {
            return SetAudioEnabledLocked(enabled);
        }
    }

    private bool SetAudioEnabledLocked(bool enabled)
    {
        if (!enabled)
        {
            if (_audio == null)
            {
                _audioEnabled = false;
                return true;
            }

            var audio = _audio;
            _audio = null;
            _audioEnabled = false;
            audio.PacketReady -= OnAudioPacket;
            audio.Stats -= OnAudioStats;
            audio.Faulted -= OnAudioFaulted;
            audio.Dispose();
            AudioLog?.Invoke("audio capture stopped");
            return true;
        }

        if (_audio != null)
        {
            _audioEnabled = true;
            return true;
        }

        var streamer = new AudioStreamer();
        streamer.PacketReady += OnAudioPacket;
        streamer.Stats += OnAudioStats;
        streamer.Faulted += OnAudioFaulted;
        if (!streamer.Start())
        {
            streamer.Dispose();
            AudioLog?.Invoke("audio capture failed: " + (streamer.LastError ?? "unknown"));
            _audioEnabled = false;
            return false;
        }

        _audio = streamer;
        _audioEnabled = true;
        AudioLog?.Invoke($"audio capture start device=\"{streamer.DeviceName}\" {streamer.SourceSampleRate}Hz/{streamer.SourceChannels}ch -> 48000Hz/2ch opus 20ms");
        return true;
    }

    private void OnAudioPacket(AudioPacket packet)
    {
        var header = new byte[PacketHeader.Size];
        new PacketHeader(
            PacketType.Audio,
            PacketFlags.None,
            packet.Data.Length,
            packet.PtsUs,
            AudioFormat.SampleRate,
            AudioFormat.Channels,
            0,
            0).Write(header);

        lock (_clientsGate)
        {
            foreach (var client in _clients)
            {
                client.EnqueueAudio(header, packet.Data);
            }
        }
    }

    private void OnAudioStats(AudioStreamStats stats)
    {
        long dropped;
        int clients;
        lock (_clientsGate)
        {
            dropped = 0;
            foreach (var client in _clients)
            {
                dropped += client.DroppedAudio;
            }

            clients = _clients.Count;
        }

        AudioLog?.Invoke($"audio tx frames={stats.Frames} bytes={stats.Bytes} rms={stats.RmsDb:F1}dB drop={dropped} clients={clients}");
    }

    private void OnAudioFaulted(string message)
    {
        AudioLog?.Invoke("audio capture fault: " + message);
        Task.Run(() => SetAudioEnabled(false));
    }

    public void RequestKeyFrame() => _encoder?.RequestKeyFrame();

    public void BroadcastControl(object message)
    {
        var payload = ControlJson.Serialize(message);
        var header = new byte[PacketHeader.Size];
        new PacketHeader(PacketType.Control, PacketFlags.None, payload.Length, 0, _width, _height, _fps, 0).Write(header);
        lock (_clientsGate)
        {
            foreach (var client in _clients)
            {
                client.EnqueueControl(header, payload);
            }
        }
    }

    private async Task AcceptLoop(CancellationToken token)
    {
        var listener = _listener;
        if (listener == null)
        {
            return;
        }

        while (!token.IsCancellationRequested)
        {
            TcpClient tcp;
            try
            {
                tcp = await listener.AcceptTcpClientAsync(token);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleClient(tcp, token), token);
        }
    }

    private async Task HandleClient(TcpClient tcp, CancellationToken token)
    {
        tcp.NoDelay = true;
        tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        SslStream? ssl = null;
        ClientLink? link = null;
        Interlocked.Increment(ref _pendingClients);
        try
        {
            ssl = new SslStream(tcp.GetStream(), false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _certificate,
                ClientCertificateRequired = false,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, token);

            var (header, payload) = await NetUtil.ReadPacketAsync(ssl, token);
            if (header.Type != PacketType.Control)
            {
                return;
            }

            var hello = JsonSerializer.Deserialize<HelloMessage>(payload, ControlJson.Options);
            var name = string.IsNullOrWhiteSpace(hello?.Name) ? "Android" : hello!.Name;
            var clientDeviceId = hello?.DeviceId ?? string.Empty;
            var clientDeviceType = DeviceTypes.Normalize(hello?.DeviceType);
            Trace?.Invoke($"client hello name={name} deviceId={clientDeviceId} deviceType={clientDeviceType} remote={tcp.Client.RemoteEndPoint}");

            var prepare = ClientConnecting;
            if (prepare != null)
            {
                try
                {
                    await prepare();
                }
                catch (Exception ex)
                {
                    Trace?.Invoke("client prepare failed: " + ex.Message);
                    try
                    {
                        await NetUtil.WriteControlAsync(ssl, new WelcomeMessage(
                            Name: Name,
                            DeviceId: DeviceId,
                            DeviceType: DeviceType,
                            Error: ex.Message), token);
                    }
                    catch
                    {
                    }

                    Faulted?.Invoke(ex.Message);
                    return;
                }
            }

            await NetUtil.WriteControlAsync(ssl, new WelcomeMessage(
                Name: Name,
                DeviceId: DeviceId,
                DeviceType: DeviceType), token);
            await NetUtil.WriteControlAsync(ssl, new DisplayMessage(
                Width: _width,
                Height: _height,
                Fps: _fps,
                Rotation: 0,
                Interactive: _monitor != null,
                DisplayIndex: SelectedDisplayIndex,
                DisplayName: _monitor?.Description), token);
            await NetUtil.WriteControlAsync(ssl, new DisplaysMessage(
                Type: ControlTypes.Displays,
                Displays: BuildDisplayList()), token);

            link = new ClientLink(ssl, name, clientDeviceId, clientDeviceType);
            lock (_clientsGate)
            {
                _clients.Add(link);
            }

            StatusChanged?.Invoke($"{name} 已连接");
            ClientConnected?.Invoke($"{name} ({clientDeviceType}, {clientDeviceId})");
            RequestKeyFrame();

            link.StartSendLoop(token);
            await ReadControlLoop(link, token);
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                Faulted?.Invoke("客户端会话结束: " + ex.Message);
            }
        }
        finally
        {
            var pending = Interlocked.Decrement(ref _pendingClients);
            if (link != null)
            {
                lock (_clientsGate)
                {
                    _clients.Remove(link);
                }

                try
                {
                    link.Dispose();
                }
                catch
                {
                }

                StatusChanged?.Invoke($"{link.Name} 已断开");
                Trace?.Invoke($"client disconnected name={link.Name} deviceId={link.DeviceId} deviceType={link.DeviceType}");
            }

            ssl?.Dispose();
            tcp.Dispose();

            if (pending <= 0 && ClientCount == 0)
            {
                ClientsDrained?.Invoke();
            }
        }
    }

    private async Task ReadControlLoop(ClientLink link, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var (header, payload) = await NetUtil.ReadPacketAsync(link.Stream, token);
            if (header.Type != PacketType.Control)
            {
                continue;
            }

            using var document = JsonDocument.Parse(payload);
            var type = document.RootElement.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
            switch (type)
            {
                case ControlTypes.Input:
                    var input = JsonSerializer.Deserialize<InputMessage>(payload, ControlJson.Options);
                    if (input != null)
                    {
                        ApplyInput(input);
                    }
                    break;
                case ControlTypes.Stats:
                    var stats = JsonSerializer.Deserialize<StatsMessage>(payload, ControlJson.Options);
                    if (stats != null)
                    {
                        StatsReceived?.Invoke(stats);
                    }
                    break;
                case ControlTypes.KeyFrame:
                    RequestKeyFrame();
                    break;
                case ControlTypes.SelectDisplay:
                    var selection = JsonSerializer.Deserialize<SelectDisplayMessage>(payload, ControlJson.Options);
                    if (selection != null)
                    {
                        SwitchDisplay(selection.Index);
                    }
                    break;
            }
        }
    }

    private void ApplyInput(InputMessage input)
    {
        switch (input.Kind)
        {
            case "move":
                InputInjector.Pointer(PointerAction.Move, input.X, input.Y, input.Button, 0);
                TraceInput(input);
                break;
            case "down":
                InputInjector.Pointer(PointerAction.Down, input.X, input.Y, input.Button, 0);
                TraceInput(input);
                break;
            case "up":
                InputInjector.Pointer(PointerAction.Up, input.X, input.Y, input.Button, 0);
                TraceInput(input);
                break;
            case "wheel":
                InputInjector.Pointer(PointerAction.Wheel, input.X, input.Y, 0, input.Delta);
                break;
            case "key":
                InputInjector.Key(input.Vk, input.Button == 1);
                break;
            case "text":
                if (!string.IsNullOrEmpty(input.Text))
                {
                    InputInjector.Text(input.Text);
                }
                break;
        }
    }

    private void TraceInput(InputMessage input)
    {
        var target = InputInjector.Target;
        var absolute = InputInjector.LastAbsolute;
        lock (_traceGate)
        {
            var afterSwitch = _logNextPointer;
            var targetChanged = target != _lastLoggedTarget;
            var stale = (DateTime.UtcNow - _lastPointerTrace).TotalSeconds >= 5;
            if (!afterSwitch && !targetChanged && !stale)
            {
                return;
            }

            _logNextPointer = false;
            _lastLoggedTarget = target;
            _lastPointerTrace = DateTime.UtcNow;
        }

        Trace?.Invoke(
            $"input {input.Kind} ({input.X:F2},{input.Y:F2}) -> target={target.Left},{target.Top},{target.Width}x{target.Height} " +
            $"abs={absolute.X},{absolute.Y}");
    }

    public void Stop()
    {
        SetAudioEnabled(false);
        _cts?.Cancel();
        _listener?.Stop();
        _listener = null;
        try
        {
            _cts?.Dispose();
        }
        catch
        {
        }

        _cts = null;

        try
        {
            _displayWatch?.Join(2000);
        }
        catch
        {
        }

        _displayWatch = null;

        lock (_clientsGate)
        {
            foreach (var client in _clients.ToArray())
            {
                client.Dispose();
            }

            _clients.Clear();
        }
    }

    public void Dispose()
    {
        StopStream();
        Stop();
        _certificate.Dispose();
    }
}

internal sealed class ClientLink : IDisposable
{
    private const int MaxAudioQueue = 6;

    private readonly object _gate = new();
    private readonly Queue<(byte[] Header, byte[]? Payload)> _queue = new();
    private readonly Queue<(byte[] Header, byte[] Payload)> _audio = new();
    private readonly Thread _sender;
    private volatile bool _running = true;
    private long _droppedAudio;

    public ClientLink(SslStream stream, string name, string deviceId = "", string deviceType = DeviceTypes.Pc)
    {
        Stream = stream;
        Name = name;
        DeviceId = deviceId;
        DeviceType = deviceType;
        _sender = new Thread(SendLoop)
        {
            IsBackground = true,
            Name = "GlassLink.ClientSend",
            Priority = ThreadPriority.AboveNormal
        };
        _sender.Start();
    }

    public SslStream Stream { get; }
    public string Name { get; }
    public string DeviceId { get; }
    public string DeviceType { get; }
    public long DroppedAudio => Interlocked.Read(ref _droppedAudio);

    public void StartSendLoop(CancellationToken token)
    {
        // sender thread already running; token cancellation is handled by Dispose
    }

    public void EnqueueVideo(byte[] header, byte[] payload, bool keyFrame)
    {
        lock (_gate)
        {
            if (_queue.Count >= 4)
            {
                var kept = new List<(byte[] Header, byte[]? Payload)>();
                var dropped = false;
                while (_queue.Count > 0)
                {
                    var item = _queue.Dequeue();
                    var isKey = item.Header.Length > 5 && (item.Header[5] & (byte)PacketFlags.KeyFrame) != 0;
                    if (!dropped && !isKey)
                    {
                        dropped = true;
                        continue;
                    }

                    kept.Add(item);
                }

                foreach (var item in kept)
                {
                    _queue.Enqueue(item);
                }
            }

            _queue.Enqueue((header, payload));
            Monitor.Pulse(_gate);
        }
    }

    public void EnqueueControl(byte[] header, byte[] payload)
    {
        lock (_gate)
        {
            _queue.Enqueue((header, payload));
            Monitor.Pulse(_gate);
        }
    }

    public void EnqueueAudio(byte[] header, byte[] payload)
    {
        lock (_gate)
        {
            if (_audio.Count >= MaxAudioQueue)
            {
                _audio.Dequeue();
                Interlocked.Increment(ref _droppedAudio);
            }

            _audio.Enqueue((header, payload));
            Monitor.Pulse(_gate);
        }
    }

    private void SendLoop()
    {
        try
        {
            while (_running)
            {
                (byte[] Header, byte[]? Payload) item;
                lock (_gate)
                {
                    while (_queue.Count == 0 && _audio.Count == 0 && _running)
                    {
                        Monitor.Wait(_gate, 500);
                    }

                    if (!_running)
                    {
                        return;
                    }

                    item = _audio.Count > 0 ? _audio.Dequeue() : _queue.Dequeue();
                }

                Stream.Write(item.Header);
                if (item.Payload != null)
                {
                    Stream.Write(item.Payload);
                }

                Stream.Flush();
            }
        }
        catch
        {
            _running = false;
        }
    }

    public void Dispose()
    {
        _running = false;
        lock (_gate)
        {
            Monitor.PulseAll(_gate);
        }

        try
        {
            _sender.Join(500);
        }
        catch
        {
        }

        Stream.Dispose();
    }
}

internal static class NetUtil
{
    public static async Task<(PacketHeader Header, byte[] Payload)> ReadPacketAsync(Stream stream, CancellationToken token)
    {
        var headerBytes = new byte[PacketHeader.Size];
        await stream.ReadExactlyAsync(headerBytes, token);
        if (!PacketHeader.TryRead(headerBytes, out var header))
        {
            throw new InvalidDataException("invalid packet header");
        }

        var payload = new byte[header.Length];
        if (header.Length > 0)
        {
            await stream.ReadExactlyAsync(payload, token);
        }

        return (header, payload);
    }

    public static async Task WriteControlAsync(Stream stream, object message, CancellationToken token)
    {
        var payload = ControlJson.Serialize(message);
        var header = new byte[PacketHeader.Size];
        new PacketHeader(PacketType.Control, PacketFlags.None, payload.Length, 0, 0, 0, 0, 0).Write(header);
        await stream.WriteAsync(header, token);
        await stream.WriteAsync(payload, token);
        await stream.FlushAsync(token);
    }
}
