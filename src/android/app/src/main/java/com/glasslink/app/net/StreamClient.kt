package com.glasslink.app.net

import android.view.Surface
import org.json.JSONObject
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.DataInputStream
import java.io.OutputStream
import java.net.InetSocketAddress
import java.security.SecureRandom
import java.security.cert.X509Certificate
import java.util.concurrent.atomic.AtomicBoolean
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.TrustManager
import javax.net.ssl.X509TrustManager

class StreamClient(
    private val host: String,
    private val port: Int,
    private val deviceName: String,
    private val listener: Listener,
    private val deviceType: String = DeviceIdentity.TYPE_PHONE
) {
    interface Listener {
        fun onDisplay(width: Int, height: Int, fps: Int, rotation: Int)
        fun onStats(fps: Double, decodeMs: Double)
        fun onError(message: String)
        fun onClosed(message: String)
        fun onFirstFrame()
    }

    private val running = AtomicBoolean(false)
    private val writeLock = Any()
    private var socket: SSLSocket? = null
    private var output: OutputStream? = null

    fun start(surface: Surface) {
        if (!running.compareAndSet(false, true)) return
        Thread({ run(surface) }, "GlassLinkStream").apply {
            isDaemon = true
            start()
        }
    }

    private fun run(surface: Surface) {
        var player: H264Player? = null
        var displayWidth = 0
        var displayHeight = 0
        try {
            val context = SSLContext.getInstance("TLS")
            context.init(null, arrayOf<TrustManager>(TrustAll), SecureRandom())
            val ssl = context.socketFactory.createSocket() as SSLSocket
            ssl.connect(InetSocketAddress(host, port), 8000)
            ssl.soTimeout = 0
            ssl.startHandshake()
            socket = ssl
            ssl.tcpNoDelay = true

            val input = DataInputStream(BufferedInputStream(ssl.inputStream, 256 * 1024))
            val out = BufferedOutputStream(ssl.outputStream, 64 * 1024)
            output = out

            val hello = JSONObject()
                .put("type", "hello")
                .put("name", deviceName)
                .put("deviceId", DeviceIdentity.id)
                .put("deviceType", deviceType)
                .put("version", 1)
                .toString()
            Proto.writeControl(out, hello, writeLock)

            var welcomed = false
            var gotDisplay = false
            var frames = 0L
            var framesWindow = 0L
            var windowStart = System.currentTimeMillis()

            while (running.get()) {
                val (header, payload) = Proto.readPacket(input)
                if (header.type == 2) {
                    val json = JSONObject(String(payload, Charsets.UTF_8))
                    when (json.optString("type")) {
                        "welcome" -> {
                            if (json.has("error") && !json.isNull("error")) {
                                val error = json.optString("error")
                                if (error.isNotBlank()) {
                                    listener.onError(error)
                                    return
                                }
                            }
                            welcomed = true
                        }
                        "denied" -> {
                            listener.onError(json.optString("reason", "连接被拒绝"))
                            return
                        }
                        "display" -> {
                            displayWidth = json.optInt("width", 0)
                            displayHeight = json.optInt("height", 0)
                            val fps = json.optInt("fps", 60)
                            val rotation = json.optInt("rotation", 0)
                            if (displayWidth > 0 && displayHeight > 0) {
                                player?.release()
                                player = H264Player(surface, displayWidth, displayHeight) {
                                    listener.onFirstFrame()
                                }
                                gotDisplay = true
                                listener.onDisplay(displayWidth, displayHeight, fps, rotation)
                            }
                        }
                        "stats" -> {
                            listener.onStats(json.optDouble("fps", 0.0), json.optDouble("decodeMs", 0.0))
                        }
                    }
                } else if (header.type == 1) {
                    if (!welcomed) continue
                    if (!gotDisplay || player == null) continue
                    player.feed(payload, header.ptsUs, header.isKeyFrame)
                    frames++
                    framesWindow++
                    val now = System.currentTimeMillis()
                    if (now - windowStart >= 1000) {
                        val fps = framesWindow * 1000.0 / (now - windowStart)
                        framesWindow = 0
                        windowStart = now
                        listener.onStats(fps, 0.0)
                        sendStats(fps)
                    }
                }
            }
        } catch (t: Throwable) {
            if (running.get()) {
                listener.onError(t.message ?: t.javaClass.simpleName)
            }
        } finally {
            running.set(false)
            player?.release()
            try {
                socket?.close()
            } catch (_: Throwable) {
            }
            socket = null
            output = null
            listener.onClosed("连接已断开")
        }
    }

    private fun sendStats(fps: Double) {
        try {
            val json = JSONObject()
                .put("type", "stats")
                .put("fps", fps)
                .put("decodeMs", 0)
                .put("queue", 0)
                .put("rttMs", 0)
                .toString()
            val out = output ?: return
            Proto.writeControl(out, json, writeLock)
        } catch (_: Throwable) {
        }
    }

    fun sendInput(kind: String, x: Double = 0.0, y: Double = 0.0, button: Int = 0, delta: Int = 0, vk: Int = 0, text: String? = null) {
        val out = output ?: return
        try {
            val json = JSONObject()
                .put("type", "input")
                .put("kind", kind)
                .put("x", x)
                .put("y", y)
                .put("button", button)
                .put("delta", delta)
                .put("vk", vk)
            if (text != null) json.put("text", text)
            Proto.writeControl(out, json.toString(), writeLock)
        } catch (_: Throwable) {
        }
    }

    fun requestKeyFrame() {
        val out = output ?: return
        try {
            Proto.writeControl(out, """{"type":"keyframe"}""", writeLock)
        } catch (_: Throwable) {
        }
    }

    fun stop() {
        running.set(false)
        try {
            socket?.close()
        } catch (_: Throwable) {
        }
    }

    private object TrustAll : X509TrustManager {
        override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        }

        override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        }

        override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
    }
}
