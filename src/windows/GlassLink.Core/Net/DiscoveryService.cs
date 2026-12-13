using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GlassLink.Core.Net;

public sealed record DiscoveredHost(string Name, string Address, int Port, bool Secure);

public sealed class DiscoveryService : IDisposable
{
    public const int DiscoveryPort = 45832;
    private readonly object _gate = new();
    private UdpClient? _udp;
    private Thread? _receiveThread;
    private Thread? _announceThread;
    private volatile bool _running;
    private string _name = Environment.MachineName;
    private int _port = 45833;
    private bool _isHost;

    public event Action<DiscoveredHost>? HostFound;

    public void StartHost(string name, int port)
    {
        Stop();
        _name = name;
        _port = port;
        _isHost = true;
        StartSocket();
        _announceThread = new Thread(AnnounceLoop) { IsBackground = true, Name = "GlassLink.Announce" };
        _announceThread.Start();
    }

    public void StartClient()
    {
        Stop();
        _isHost = false;
        StartSocket();
        _announceThread = new Thread(ProbeLoop) { IsBackground = true, Name = "GlassLink.Probe" };
        _announceThread.Start();
    }

    private void StartSocket()
    {
        _running = true;
        var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.EnableBroadcast = true;
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
        _udp = udp;
        _receiveThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "GlassLink.Discovery" };
        _receiveThread.Start();
    }

    private void AnnounceLoop()
    {
        while (_running)
        {
            Broadcast(new
            {
                magic = "GLS1D",
                name = _name,
                port = _port,
                role = "host",
                secure = true,
                ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            });
            Thread.Sleep(2000);
        }
    }

    private void ProbeLoop()
    {
        while (_running)
        {
            Broadcast(new { magic = "GLS1P", ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
            Thread.Sleep(3000);
        }
    }

    private void Broadcast(object message)
    {
        try
        {
            var udp = _udp;
            if (udp == null)
            {
                return;
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(message, ControlJson.Options);
            udp.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
        }
        catch
        {
        }
    }

    private void ReceiveLoop()
    {
        var udp = _udp;
        if (udp == null)
        {
            return;
        }

        var any = new IPEndPoint(IPAddress.Any, 0);
        while (_running)
        {
            try
            {
                var bytes = udp.Receive(ref any);
                using var document = JsonDocument.Parse(bytes);
                var root = document.RootElement;
                var magic = root.TryGetProperty("magic", out var magicElement) ? magicElement.GetString() : null;
                if (magic == "GLS1D")
                {
                    var name = root.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
                    var port = root.TryGetProperty("port", out var portElement) ? portElement.GetInt32() : 45833;
                    var secure = root.TryGetProperty("secure", out var secureElement) && secureElement.GetBoolean();
                    if (!string.IsNullOrEmpty(name))
                    {
                        HostFound?.Invoke(new DiscoveredHost(name, any.Address.ToString(), port, secure));
                    }
                }
                else if (magic == "GLS1P" && _isHost)
                {
                    var reply = JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        magic = "GLS1D",
                        name = _name,
                        port = _port,
                        role = "host",
                        secure = true,
                        ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    }, ControlJson.Options);
                    udp.Send(reply, reply.Length, any);
                }
            }
            catch (SocketException)
            {
                Thread.Sleep(100);
            }
            catch
            {
                Thread.Sleep(100);
            }
        }
    }

    public void Stop()
    {
        _running = false;
        try
        {
            _udp?.Close();
        }
        catch
        {
        }

        _udp = null;
        try
        {
            _receiveThread?.Join(500);
        }
        catch
        {
        }

        try
        {
            _announceThread?.Join(500);
        }
        catch
        {
        }

        _receiveThread = null;
        _announceThread = null;
    }

    public void Dispose() => Stop();
}
