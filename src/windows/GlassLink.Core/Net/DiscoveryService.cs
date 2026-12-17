using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GlassLink.Core.Net;

public sealed record DiscoveredHost(
    string Name,
    string Address,
    int Port,
    bool Secure,
    string DeviceId = "",
    string DeviceType = DeviceTypes.Pc);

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
    private string _deviceId = string.Empty;
    private string _deviceType = DeviceTypes.Pc;
    private bool _isHost;

    public event Action<DiscoveredHost>? HostFound;

    public void StartHost(string name, int port, string deviceId = "", string? deviceType = null)
    {
        Stop();
        _name = name;
        _port = port;
        _deviceId = deviceId;
        _deviceType = DeviceTypes.Normalize(deviceType);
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
            Broadcast(BuildAnnounce());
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

    private object BuildAnnounce()
    {
        return new
        {
            magic = "GLS1D",
            name = _name,
            port = _port,
            role = "host",
            secure = true,
            deviceId = _deviceId,
            deviceType = _deviceType,
            ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
    }

    private static IEnumerable<IPAddress> BroadcastTargets()
    {
        yield return IPAddress.Broadcast;
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch
        {
            yield break;
        }

        foreach (var nic in interfaces)
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask == null)
                {
                    continue;
                }

                var address = unicast.Address.GetAddressBytes();
                var mask = unicast.IPv4Mask.GetAddressBytes();
                var broadcast = new byte[4];
                for (var i = 0; i < 4; i++)
                {
                    broadcast[i] = (byte)(address[i] | ~mask[i]);
                }

                var target = new IPAddress(broadcast);
                if (!target.Equals(IPAddress.Broadcast))
                {
                    yield return target;
                }
            }
        }
    }

    private void Broadcast(object message)
    {
        var udp = _udp;
        if (udp == null)
        {
            return;
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, ControlJson.Options);
        foreach (var target in BroadcastTargets().Distinct())
        {
            try
            {
                udp.Send(bytes, bytes.Length, new IPEndPoint(target, DiscoveryPort));
            }
            catch
            {
            }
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
                    var deviceId = root.TryGetProperty("deviceId", out var idElement) ? idElement.GetString() ?? string.Empty : string.Empty;
                    var deviceType = root.TryGetProperty("deviceType", out var typeElement)
                        ? DeviceTypes.Normalize(typeElement.GetString())
                        : DeviceTypes.Pc;
                    if (!string.IsNullOrEmpty(name))
                    {
                        HostFound?.Invoke(new DiscoveredHost(name, any.Address.ToString(), port, secure, deviceId, deviceType));
                    }
                }
                else if (magic == "GLS1P" && _isHost)
                {
                    var reply = JsonSerializer.SerializeToUtf8Bytes(BuildAnnounce(), ControlJson.Options);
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
