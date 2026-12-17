package com.glasslink.app.cast

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.Service
import android.content.Intent
import android.content.pm.ServiceInfo
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaFormat
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.util.Log
import android.view.Surface
import com.glasslink.app.R
import com.glasslink.app.net.DeviceIdentity
import com.glasslink.app.net.Proto
import com.glasslink.app.net.acquireLanMulticastLock
import com.glasslink.app.net.lanBroadcastTargets
import com.glasslink.app.net.releaseLanMulticastLock
import org.json.JSONObject
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.OutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.nio.ByteBuffer
import java.security.KeyStore
import java.security.SecureRandom
import java.util.Collections
import java.util.concurrent.atomic.AtomicBoolean
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLServerSocket
import javax.net.ssl.SSLSocket

class ScreenCastService : Service() {
    private val running = AtomicBoolean(false)
    private val writeLock = Any()
    private val clientLock = Any()

    @Volatile
    private var server: SSLServerSocket? = null

    @Volatile
    private var clientSocket: SSLSocket? = null

    @Volatile
    private var clientOutput: OutputStream? = null

    @Volatile
    private var projection: MediaProjection? = null

    @Volatile
    private var codec: MediaCodec? = null

    @Volatile
    private var inputSurface: Surface? = null

    @Volatile
    private var virtualDisplay: VirtualDisplay? = null

    @Volatile
    private var encoderThread: Thread? = null

    @Volatile
    private var requestKeyFrame = true

    private var width = 0
    private var height = 0

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        DeviceIdentity.load(applicationContext)
        when (intent?.action) {
            ACTION_START -> {
                val resultCode = intent.getIntExtra(EXTRA_RESULT_CODE, 0)
                val data = if (Build.VERSION.SDK_INT >= 33) {
                    intent.getParcelableExtra(EXTRA_DATA, Intent::class.java)
                } else {
                    @Suppress("DEPRECATION")
                    intent.getParcelableExtra(EXTRA_DATA)
                }
                startCast(resultCode, data)
            }

            ACTION_STOP -> stopCast()
        }

        return START_NOT_STICKY
    }

    override fun onDestroy() {
        stopCast()
        super.onDestroy()
    }

    private fun startCast(resultCode: Int, data: Intent?) {
        if (!running.compareAndSet(false, true)) {
            return
        }

        val ip = wifiIp()
        val notification = buildNotification(ip)
        if (Build.VERSION.SDK_INT >= 29) {
            startForeground(1, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION)
        } else {
            startForeground(1, notification)
        }

        try {
            if (data == null) {
                throw IllegalStateException("没有获得录屏授权")
            }

            val manager = getSystemService(MediaProjectionManager::class.java)
            val active = manager.getMediaProjection(resultCode, data)
            projection = active
            active.registerCallback(object : MediaProjection.Callback() {
                override fun onStop() {
                    Log.i("GlassLinkCast", "projection stopped")
                    stopCast()
                }
            }, Handler(Looper.getMainLooper()))

            val metrics = resources.displayMetrics
            width = metrics.widthPixels and 1.inv()
            height = metrics.heightPixels and 1.inv()

            startEncoder(active, metrics.densityDpi)

            CastState.update {
                it.copy(
                    running = true,
                    waiting = true,
                    clientConnected = false,
                    ip = ip,
                    port = PORT,
                    error = null
                )
            }
            Log.i("GlassLinkCast", "deviceId=${DeviceIdentity.id} IP=$ip PORT=$PORT size=${width}x$height")

            Thread({ serverLoop() }, "GlassLinkCastServer").apply {
                isDaemon = true
                start()
            }
            startAnnounce()
        } catch (t: Throwable) {
            Log.e("GlassLinkCast", "start failed", t)
            CastState.update { it.copy(error = t.message, running = false) }
            stopCast()
        }
    }

    private fun startEncoder(active: MediaProjection, density: Int) {
        val fps = 60
        val bitrate = 12_000_000
        val format = MediaFormat.createVideoFormat(MediaFormat.MIMETYPE_VIDEO_AVC, width, height).apply {
            setInteger(
                MediaFormat.KEY_COLOR_FORMAT,
                MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface
            )
            setInteger(MediaFormat.KEY_BIT_RATE, bitrate)
            setInteger(MediaFormat.KEY_FRAME_RATE, fps)
            setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 2)
            setInteger(MediaFormat.KEY_LATENCY, 0)
        }

        val created = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_VIDEO_AVC)
        created.configure(format, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
        val surface = created.createInputSurface()
        created.start()
        codec = created
        inputSurface = surface

        virtualDisplay = active.createVirtualDisplay(
            "GlassLinkCast",
            width,
            height,
            density,
            DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
            surface,
            null,
            null
        )
        Log.i("GlassLinkCast", "capture started ${width}x$height")

        encoderThread = Thread({ encodeLoop(created, fps) }, "GlassLinkCastEncoder").apply {
            isDaemon = true
            start()
        }
    }

    private fun encodeLoop(activeCodec: MediaCodec, fps: Int) {
        val info = MediaCodec.BufferInfo()
        var codecConfig: ByteArray? = null

        while (running.get()) {
            try {
                if (requestKeyFrame) {
                    try {
                        activeCodec.setParameters(
                            Bundle().apply {
                                putInt(MediaCodec.PARAMETER_KEY_REQUEST_SYNC_FRAME, 0)
                            }
                        )
                    } catch (_: Throwable) {
                    }
                    requestKeyFrame = false
                }

                val index = activeCodec.dequeueOutputBuffer(info, 10_000)
                if (index == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                    val outputFormat = activeCodec.outputFormat
                    val config = ByteArrayOutputStream()
                    outputFormat.getByteBuffer("csd-0")?.let { config.write(it.toBytes()) }
                    outputFormat.getByteBuffer("csd-1")?.let { config.write(it.toBytes()) }
                    if (config.size() > 0) {
                        codecConfig = config.toByteArray()
                    }
                    continue
                }

                if (index < 0) {
                    continue
                }

                try {
                    if (info.size > 0) {
                        val buffer = activeCodec.getOutputBuffer(index)
                        if (buffer != null) {
                            buffer.position(info.offset)
                            buffer.limit(info.offset + info.size)
                            val data = ByteArray(info.size)
                            buffer.get(data)

                            val isConfig =
                                info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG != 0
                            val isKey =
                                info.flags and MediaCodec.BUFFER_FLAG_KEY_FRAME != 0

                            if (isConfig) {
                                codecConfig = data
                            } else {
                                val frame = if (isKey && codecConfig != null) {
                                    codecConfig!! + data
                                } else {
                                    data
                                }

                                val output = synchronized(clientLock) { clientOutput }
                                if (output != null) {
                                    try {
                                        Proto.writePacket(
                                            output,
                                            1,
                                            if (isKey) 1 else 0,
                                            info.presentationTimeUs,
                                            width,
                                            height,
                                            fps,
                                            0,
                                            frame,
                                            writeLock
                                        )
                                    } catch (t: Throwable) {
                                        Log.i("GlassLinkCast", "client write failed: ${t.message}")
                                        dropClient(output)
                                    }
                                }
                            }
                        }
                    }
                } finally {
                    try {
                        activeCodec.releaseOutputBuffer(index, false)
                    } catch (_: Throwable) {
                    }
                }
            } catch (t: Throwable) {
                if (running.get()) {
                    Log.e("GlassLinkCast", "encode loop failed", t)
                }
                break
            }
        }
    }

    private fun serverLoop() {
        val socketServer = try {
            createServer()
        } catch (t: Throwable) {
            Log.e("GlassLinkCast", "TLS server failed", t)
            CastState.update { it.copy(error = "TLS 服务启动失败: ${t.message}") }
            stopCast()
            return
        }

        server = socketServer
        while (running.get()) {
            val socket = try {
                socketServer.accept() as SSLSocket
            } catch (_: Throwable) {
                break
            }

            try {
                handleClient(socket)
            } catch (t: Throwable) {
                Log.e("GlassLinkCast", "client failed", t)
                CastState.update {
                    it.copy(
                        waiting = running.get(),
                        clientConnected = false,
                        error = t.message ?: t.javaClass.simpleName
                    )
                }
            } finally {
                try {
                    socket.close()
                } catch (_: Throwable) {
                }
            }
        }
    }

    private fun handleClient(socket: SSLSocket) {
        socket.soTimeout = 10_000
        socket.startHandshake()
        socket.soTimeout = 0

        val input = DataInputStream(BufferedInputStream(socket.inputStream, 64 * 1024))
        val output = BufferedOutputStream(socket.outputStream, 128 * 1024)

        val (header, payload) = Proto.readPacket(input)
        if (header.type != 2) {
            return
        }

        val hello = JSONObject(String(payload, Charsets.UTF_8))
        Log.i(
            "GlassLinkCast",
            "client hello name=${hello.optString("name")} deviceId=${hello.optString("deviceId")} deviceType=${hello.optString("deviceType")}"
        )
        val welcome = JSONObject()
            .put("type", "welcome")
            .put("name", "Android 手机")
            .put("deviceId", com.glasslink.app.net.DeviceIdentity.id)
            .put("deviceType", com.glasslink.app.net.DeviceIdentity.TYPE_PHONE)
            .put("version", 1)
            .toString()
        Proto.writeControl(output, welcome, writeLock)
        Proto.writeControl(
            output,
            """{"type":"display","width":$width,"height":$height,"fps":60,"rotation":0,"interactive":false}""",
            writeLock
        )

        synchronized(clientLock) {
            clientSocket = socket
            clientOutput = output
        }
        requestKeyFrame = true
        CastState.update {
            it.copy(waiting = false, clientConnected = true, error = null)
        }
        Log.i("GlassLinkCast", "client attached")

        try {
            while (running.get() && !socket.isClosed) {
                Proto.readPacket(input)
            }
        } catch (_: Throwable) {
        } finally {
            dropClient(output)
            Log.i("GlassLinkCast", "client detached")
        }
    }

    private fun dropClient(output: OutputStream) {
        synchronized(clientLock) {
            if (clientOutput === output) {
                clientOutput = null
            }
            clientSocket?.let {
                try {
                    it.close()
                } catch (_: Throwable) {
                }
            }
            clientSocket = null
        }
        if (running.get()) {
            CastState.update { it.copy(waiting = true, clientConnected = false) }
        }
    }

    private fun createServer(): SSLServerSocket {
        val password = KEYSTORE_PASSWORD.toCharArray()
        val keyStore = KeyStore.getInstance("PKCS12")
        resources.openRawResource(R.raw.sender).use { stream ->
            keyStore.load(stream, password)
        }

        val keyManagerFactory = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm())
        keyManagerFactory.init(keyStore, password)

        val context = SSLContext.getInstance("TLS")
        context.init(keyManagerFactory.keyManagers, null, SecureRandom())

        val socket = context.serverSocketFactory.createServerSocket(PORT) as SSLServerSocket
        socket.reuseAddress = true
        return socket
    }

    private fun stopCast() {
        if (!running.getAndSet(false)) {
            return
        }

        Log.i("GlassLinkCast", "stopping cast")
        stopAnnounce()
        try {
            server?.close()
        } catch (_: Throwable) {
        }
        server = null

        synchronized(clientLock) {
            clientOutput = null
            try {
                clientSocket?.close()
            } catch (_: Throwable) {
            }
            clientSocket = null
        }

        encoderThread?.join(800)
        encoderThread = null

        try {
            virtualDisplay?.release()
        } catch (_: Throwable) {
        }
        virtualDisplay = null

        try {
            codec?.stop()
        } catch (_: Throwable) {
        }
        try {
            codec?.release()
        } catch (_: Throwable) {
        }
        codec = null

        try {
            inputSurface?.release()
        } catch (_: Throwable) {
        }
        inputSurface = null

        try {
            projection?.stop()
        } catch (_: Throwable) {
        }
        projection = null

        CastState.reset()
        if (Build.VERSION.SDK_INT >= 24) {
            stopForeground(STOP_FOREGROUND_REMOVE)
        } else {
            @Suppress("DEPRECATION")
            stopForeground(true)
        }
        stopSelf()
    }

    @Volatile
    private var announceRunning = false
    private var announceSocket: DatagramSocket? = null
    private var announceThread: Thread? = null
    private var announceMulticastLock: android.net.wifi.WifiManager.MulticastLock? = null

    private fun startAnnounce() {
        if (announceRunning) return
        announceRunning = true
        try {
            val udp = DatagramSocket(null)
            udp.reuseAddress = true
            udp.broadcast = true
            udp.bind(InetSocketAddress(45832))
            announceSocket = udp
            announceMulticastLock = acquireLanMulticastLock(applicationContext, "GlassLinkCastAnnounce")
        } catch (t: Throwable) {
            Log.w("GlassLinkCast", "announce socket failed: ${t.message}")
            announceRunning = false
            return
        }

        announceThread = Thread({
            val udp = announceSocket ?: return@Thread
            val model = (android.os.Build.MODEL ?: "Android 手机").ifBlank { "Android 手机" }
            val announce = JSONObject()
                .put("magic", "GLS1D")
                .put("name", model)
                .put("port", PORT)
                .put("role", "phone")
                .put("secure", true)
                .put("deviceId", DeviceIdentity.id)
                .put("deviceType", DeviceIdentity.TYPE_PHONE)
                .toString()
                .toByteArray(Charsets.UTF_8)
            val buffer = ByteArray(2048)
            var lastBroadcast = 0L
            while (announceRunning) {
                try {
                    udp.soTimeout = 500
                    val packet = DatagramPacket(buffer, buffer.size)
                    udp.receive(packet)
                    val text = String(packet.data, 0, packet.length, Charsets.UTF_8)
                    if (text.contains("GLS1P")) {
                        udp.send(
                            DatagramPacket(
                                announce, announce.size,
                                packet.address, packet.port
                            )
                        )
                    }
                } catch (_: java.net.SocketTimeoutException) {
                } catch (_: Throwable) {
                }
                val now = System.currentTimeMillis()
                if (now - lastBroadcast > 2000) {
                    lastBroadcast = now
                    for (target in lanBroadcastTargets()) {
                        try {
                            udp.send(
                                DatagramPacket(
                                    announce, announce.size,
                                    target, 45832
                                )
                            )
                        } catch (_: Throwable) {
                        }
                    }
                }
            }
        }, "GlassLinkCastAnnounce").apply {
            isDaemon = true
            start()
        }
    }

    private fun stopAnnounce() {
        announceRunning = false
        releaseLanMulticastLock(announceMulticastLock)
        announceMulticastLock = null
        try {
            announceSocket?.close()
        } catch (_: Throwable) {
        }
        announceSocket = null
        announceThread?.join(500)
        announceThread = null
    }

    private fun buildNotification(ip: String): Notification {
        val manager = getSystemService(NotificationManager::class.java)
        if (Build.VERSION.SDK_INT >= 26) {
            manager.createNotificationChannel(
                NotificationChannel(CHANNEL, "GlassLink 投屏", NotificationManager.IMPORTANCE_LOW)
            )
        }

        return Notification.Builder(this, CHANNEL)
            .setContentTitle("GlassLink 正在投屏")
            .setContentText("${ip.ifBlank { "未连接 Wi-Fi" }}:$PORT · ${DeviceIdentity.id}")
            .setSmallIcon(R.drawable.ic_launcher_foreground)
            .setOngoing(true)
            .build()
    }

    private fun wifiIp(): String {
        return try {
            val interfaces = Collections.list(NetworkInterface.getNetworkInterfaces())
            for (network in interfaces) {
                if (!network.isUp || network.isLoopback) {
                    continue
                }
                for (address in Collections.list(network.inetAddresses)) {
                    if (address is Inet4Address && !address.isLoopbackAddress) {
                        return address.hostAddress.orEmpty()
                    }
                }
            }
            ""
        } catch (_: Throwable) {
            ""
        }
    }

    private fun ByteBuffer.toBytes(): ByteArray {
        val duplicate = duplicate()
        val bytes = ByteArray(duplicate.remaining())
        duplicate.get(bytes)
        return bytes
    }

    companion object {
        const val ACTION_START = "com.glasslink.app.cast.START"
        const val ACTION_STOP = "com.glasslink.app.cast.STOP"
        const val EXTRA_RESULT_CODE = "resultCode"
        const val EXTRA_DATA = "resultData"
        const val PORT = 45833
        private const val CHANNEL = "glasslink_cast"
        private const val KEYSTORE_PASSWORD = "glasslink"
    }
}
