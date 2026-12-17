package com.glasslink.app.net

import android.content.Context
import android.net.wifi.WifiManager
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.util.concurrent.atomic.AtomicBoolean

data class HostInfo(
    val name: String,
    val address: String,
    val port: Int,
    val lastSeen: Long,
    val deviceId: String = "",
    val deviceType: String = "pc"
)

class DiscoveryClient(private val context: Context? = null) {
    private val running = AtomicBoolean(false)
    private var socket: DatagramSocket? = null
    private var multicastLock: WifiManager.MulticastLock? = null
    private var receiveThread: Thread? = null
    private var probeThread: Thread? = null

    private val _hosts = MutableStateFlow<List<HostInfo>>(emptyList())
    val hosts: StateFlow<List<HostInfo>> = _hosts

    fun start() {
        if (running.getAndSet(true)) return
        try {
            val udp = DatagramSocket(null)
            udp.reuseAddress = true
            udp.broadcast = true
            udp.bind(InetSocketAddress(45832))
            socket = udp
            multicastLock = acquireLanMulticastLock(context, "GlassLinkDiscovery")
        } catch (t: Throwable) {
            releaseLanMulticastLock(multicastLock)
            multicastLock = null
            running.set(false)
            return
        }

        receiveThread = Thread({ receiveLoop() }, "GlassLinkDiscovery").apply {
            isDaemon = true
            start()
        }
        probeThread = Thread({ probeLoop() }, "GlassLinkProbe").apply {
            isDaemon = true
            start()
        }
    }

    private fun receiveLoop() {
        val udp = socket ?: return
        val buffer = ByteArray(2048)
        while (running.get()) {
            try {
                val packet = DatagramPacket(buffer, buffer.size)
                udp.receive(packet)
                val text = String(packet.data, 0, packet.length, Charsets.UTF_8)
                val json = JSONObject(text)
                if (json.optString("magic") != "GLS1D") continue
                if (!json.has("name") || json.isNull("name")) continue
                val name = json.optString("name")
                val port = json.optInt("port", 45833)
                if (name.isBlank()) continue
                val address = packet.address?.hostAddress ?: continue
                val deviceId = json.optString("deviceId")
                val deviceType = json.optString("deviceType", "pc").ifBlank { "pc" }
                val host = HostInfo(name, address, port, System.currentTimeMillis(), deviceId, deviceType)
                val updated = _hosts.value
                    .filterNot {
                        if (deviceId.isNotBlank() && it.deviceId.isNotBlank()) it.deviceId == deviceId
                        else it.address == address && it.port == port
                    }
                    .plus(host)
                    .sortedBy { it.name }
                _hosts.value = updated
            } catch (_: Throwable) {
                try {
                    Thread.sleep(120)
                } catch (_: InterruptedException) {
                    break
                }
            }
        }
    }

    private fun probeLoop() {
        val udp = socket ?: return
        val payload = """{"magic":"GLS1P"}""".toByteArray(Charsets.UTF_8)
        while (running.get()) {
            for (target in lanBroadcastTargets()) {
                try {
                    udp.send(DatagramPacket(payload, payload.size, target, 45832))
                } catch (_: Throwable) {
                }
            }
            try {
                Thread.sleep(2500)
            } catch (_: InterruptedException) {
                break
            }
        }
    }

    fun stop() {
        running.set(false)
        releaseLanMulticastLock(multicastLock)
        multicastLock = null
        try {
            socket?.close()
        } catch (_: Throwable) {
        }
        socket = null
        receiveThread?.join(400)
        probeThread?.join(400)
        receiveThread = null
        probeThread = null
    }
}
