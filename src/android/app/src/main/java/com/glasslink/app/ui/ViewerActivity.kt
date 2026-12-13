package com.glasslink.app.ui

import android.app.Activity
import android.content.Intent
import android.content.pm.ActivityInfo
import android.os.Bundle
import android.view.MotionEvent
import android.view.Surface
import android.view.WindowManager
import android.view.SurfaceHolder
import android.view.SurfaceView
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.ArrowBack
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Info
import androidx.compose.material.icons.rounded.Visibility
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.glasslink.app.net.StreamClient
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min

class ViewerActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
        try {
            val best = windowManager.defaultDisplay.supportedModes.maxByOrNull { it.refreshRate }
            if (best != null) {
                val attributes = window.attributes
                attributes.preferredDisplayModeId = best.modeId
                window.attributes = attributes
            }
        } catch (_: Throwable) {
        }
        WindowCompat.setDecorFitsSystemWindows(window, false)
        WindowInsetsControllerCompat(window, window.decorView).apply {
            hide(WindowInsetsCompat.Type.systemBars())
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        }

        val host = intent.getStringExtra(EXTRA_HOST).orEmpty()
        val port = intent.getIntExtra(EXTRA_PORT, 45833)
        val pin = intent.getStringExtra(EXTRA_PIN).orEmpty()
        val name = intent.getStringExtra(EXTRA_NAME).orEmpty()

        setContent {
            ViewerScreen(host, port, pin, name) { finish() }
        }
    }

    companion object {
        const val EXTRA_HOST = "host"
        const val EXTRA_PORT = "port"
        const val EXTRA_PIN = "pin"
        const val EXTRA_NAME = "name"

        fun intent(activity: Activity, host: String, port: Int, pin: String, name: String): Intent =
            Intent(activity, ViewerActivity::class.java).apply {
                putExtra(EXTRA_HOST, host)
                putExtra(EXTRA_PORT, port)
                putExtra(EXTRA_PIN, pin)
                putExtra(EXTRA_NAME, name)
            }
    }
}

private val HudSurface = Color(0xE60B1522)
private val Accent = Color(0xFF64D2FF)
private val TextMain = Color(0xFFF4F8FF)
private val TextDim = Color(0xFF9FB0C7)

@Composable
private fun ViewerScreen(host: String, port: Int, pin: String, name: String, onExit: () -> Unit) {
    var status by remember { mutableStateOf("正在连接 $host…") }
    var connected by remember { mutableStateOf(false) }
    var fps by remember { mutableStateOf(0.0) }
    var videoSize by remember { mutableStateOf(IntSize.Zero) }
    var fillScreen by remember { mutableStateOf(true) }
    var hudVisible by remember { mutableStateOf(true) }
    var error by remember { mutableStateOf<String?>(null) }
    var client by remember { mutableStateOf<StreamClient?>(null) }
    var surface by remember { mutableStateOf<Surface?>(null) }

    LaunchedEffect(hudVisible) {
        if (hudVisible) {
            kotlinx.coroutines.delay(4000)
            hudVisible = false
        }
    }

    fun startStream(surface: Surface) {
        val stream = StreamClient(
            host = host,
            port = port,
            pin = pin,
            deviceName = android.os.Build.MODEL ?: "Android",
            listener = object : StreamClient.Listener {
                override fun onDisplay(width: Int, height: Int, fpsValue: Int, rotation: Int) {
                    videoSize = IntSize(width, height)
                    status = "$width × $height · ${fpsValue}fps"
                    try {
                        surface?.setFrameRate(fpsValue.toFloat(), Surface.FRAME_RATE_COMPATIBILITY_FIXED_SOURCE)
                    } catch (_: Throwable) {
                    }
                }

                override fun onStats(fpsValue: Double, decodeMs: Double) {
                    fps = fpsValue
                }

                override fun onError(message: String) {
                    error = message
                    status = "连接失败"
                }

                override fun onClosed(message: String) {
                    connected = false
                    if (error == null) {
                        status = message
                    }
                }

                override fun onFirstFrame() {
                    connected = true
                    status = "已连接"
                }
            }
        )
        client = stream
        stream.start(surface)
    }

    Box(Modifier.fillMaxSize().background(Color.Black)) {
        BoxWithConstraints(Modifier.fillMaxSize().clipToBounds()) {
            val ratio = if (videoSize.width > 0 && videoSize.height > 0) {
                videoSize.width.toFloat() / videoSize.height
            } else {
                0f
            }
            val widthLimited = maxWidth / ratio <= maxHeight
            val videoModifier = if (ratio > 0f) {
                when {
                    fillScreen && widthLimited -> Modifier.height(maxHeight).width(maxHeight * ratio)
                    fillScreen -> Modifier.width(maxWidth).height(maxWidth / ratio)
                    widthLimited -> Modifier.width(maxWidth).height(maxWidth / ratio)
                    else -> Modifier.height(maxHeight).width(maxHeight * ratio)
                }
            } else {
                Modifier.fillMaxSize()
            }

            AndroidView(
                factory = { context ->
                SurfaceView(context).apply {
                    holder.addCallback(object : SurfaceHolder.Callback {
                        override fun surfaceCreated(holder: SurfaceHolder) {
                            surface = holder.surface
                            startStream(holder.surface)
                        }

                        override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) {
                        }

                        override fun surfaceDestroyed(holder: SurfaceHolder) {
                            client?.stop()
                            client = null
                            surface = null
                        }
                    })

                    var lastMove = 0L
                    var lastMultiY = 0f
                    var wheel = 0f
                    setOnTouchListener { view, event ->
                        val stream = client ?: return@setOnTouchListener true
                        val size = videoSize
                        if (size.width <= 0 || size.height <= 0) return@setOnTouchListener true
                        val mapped = mapPoint(event, view.width, view.height, size.width, size.height, fillScreen)
                        when (event.actionMasked) {
                            MotionEvent.ACTION_DOWN -> {
                                mapped?.let { stream.sendInput("down", it.first, it.second, 0) }
                                lastMove = System.currentTimeMillis()
                                hudVisible = false
                            }
                            MotionEvent.ACTION_MOVE -> {
                                if (event.pointerCount == 1) {
                                    val now = System.currentTimeMillis()
                                    if (now - lastMove >= 16) {
                                        mapped?.let { stream.sendInput("move", it.first, it.second, 0) }
                                        lastMove = now
                                    }
                                } else {
                                    val y = event.getY(0)
                                    if (lastMultiY != 0f) {
                                        wheel += y - lastMultiY
                                        if (abs(wheel) >= 36f) {
                                            val delta = if (wheel > 0) -120 else 120
                                            mapped?.let { stream.sendInput("wheel", it.first, it.second, 0, delta) }
                                            wheel = 0f
                                        }
                                    }
                                    lastMultiY = y
                                }
                            }
                            MotionEvent.ACTION_POINTER_DOWN -> {
                                lastMultiY = event.getY(0)
                                wheel = 0f
                            }
                            MotionEvent.ACTION_UP -> {
                                mapped?.let { stream.sendInput("up", it.first, it.second, 0) }
                                lastMultiY = 0f
                                wheel = 0f
                            }
                            MotionEvent.ACTION_CANCEL -> {
                                mapped?.let { stream.sendInput("up", it.first, it.second, 0) }
                                lastMultiY = 0f
                                wheel = 0f
                            }
                        }
                        true
                    }
                }
                },
                modifier = videoModifier.align(Alignment.Center)
            )
        }

        if (!connected && error == null) {
            Column(
                Modifier.align(Alignment.Center),
                horizontalAlignment = Alignment.CenterHorizontally
            ) {
                CircularProgressIndicator(color = Accent, strokeWidth = 2.dp, modifier = Modifier.size(28.dp))
                Spacer(Modifier.height(14.dp))
                Text(status, color = TextMain.copy(alpha = 0.9f), fontSize = 13.sp)
            }
        }

        error?.let { message ->
            Column(
                Modifier
                    .align(Alignment.Center)
                    .clip(RoundedCornerShape(24.dp))
                    .background(HudSurface)
                    .border(1.dp, Color.White.copy(alpha = 0.16f), RoundedCornerShape(24.dp))
                    .padding(24.dp),
                horizontalAlignment = Alignment.CenterHorizontally
            ) {
                Text("无法连接", color = TextMain, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.height(8.dp))
                Text(message, color = TextDim, fontSize = 12.sp)
                Spacer(Modifier.height(18.dp))
                Row(
                    Modifier
                        .clip(RoundedCornerShape(14.dp))
                        .background(Color.White.copy(alpha = 0.10f))
                        .clickable { onExit() }
                        .padding(horizontal = 20.dp, vertical = 10.dp)
                ) {
                    Text("返回", color = TextMain, fontSize = 13.sp)
                }
            }
        }

        // Floating show HUD button
        if (!hudVisible) {
            Box(
                Modifier
                    .align(Alignment.TopEnd)
                    .statusBarsPadding()
                    .padding(14.dp)
                    .size(38.dp)
                    .clip(CircleShape)
                    .background(Color(0x66071119))
                    .border(1.dp, Color.White.copy(alpha = 0.14f), CircleShape)
                    .clickable { hudVisible = true },
                contentAlignment = Alignment.Center
            ) {
                Icon(Icons.Rounded.Visibility, contentDescription = null, tint = TextDim, modifier = Modifier.size(18.dp))
            }
        }

        AnimatedVisibility(
            visible = hudVisible,
            enter = fadeIn(),
            exit = fadeOut(),
            modifier = Modifier.align(Alignment.TopCenter)
        ) {
            Row(
                Modifier
                    .statusBarsPadding()
                    .padding(horizontal = 16.dp, vertical = 12.dp)
                    .fillMaxWidth()
                    .clip(RoundedCornerShape(22.dp))
                    .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null) { }
                    .background(HudSurface)
                    .border(
                        1.dp,
                        Brush.linearGradient(listOf(Color.White.copy(alpha = 0.40f), Color.White.copy(alpha = 0.06f))),
                        RoundedCornerShape(22.dp)
                    )
                    .padding(horizontal = 12.dp, vertical = 10.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                HudIcon(Icons.Rounded.ArrowBack) { onExit() }
                Spacer(Modifier.width(10.dp))
                Column(Modifier.weight(1f)) {
                    Text(name.ifBlank { host }, color = TextMain, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                    Text("$host · ${if (connected) "扩展桌面" else status}", color = TextDim, fontSize = 10.sp)
                }
                HudPill(if (connected) "${fps.toInt()} fps" else "连接中")
                Spacer(Modifier.width(6.dp))
                Box(
                    Modifier
                        .clip(RoundedCornerShape(50))
                        .background(Color.White.copy(alpha = 0.08f))
                        .clickable { fillScreen = !fillScreen }
                        .padding(horizontal = 10.dp, vertical = 6.dp)
                ) {
                    Text(if (fillScreen) "填满" else "适应", color = TextDim, fontSize = 10.sp)
                }
                Spacer(Modifier.width(6.dp))
                HudIcon(Icons.Rounded.Close) {
                    client?.stop()
                    onExit()
                }
            }
        }

        AnimatedVisibility(
            visible = hudVisible,
            enter = fadeIn(),
            exit = fadeOut(),
            modifier = Modifier.align(Alignment.BottomCenter)
        ) {
            Row(
                Modifier
                    .navigationBarsPadding()
                    .padding(horizontal = 16.dp, vertical = 12.dp)
                    .fillMaxWidth()
                    .clip(RoundedCornerShape(20.dp))
                    .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null) { }
                    .background(HudSurface)
                    .border(1.dp, Color.White.copy(alpha = 0.12f), RoundedCornerShape(20.dp))
                    .padding(horizontal = 16.dp, vertical = 10.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    if (videoSize.width > 0) {
                        "${videoSize.width}×${videoSize.height} · ${fps.toInt()} fps"
                    } else {
                        "等待画面"
                    },
                    color = TextDim,
                    fontSize = 11.sp
                )
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Rounded.Info, contentDescription = null, tint = TextDim, modifier = Modifier.size(14.dp))
                    Spacer(Modifier.width(6.dp))
                    Text("单指操作 · 双指滚动", color = TextDim, fontSize = 11.sp)
                }
            }
        }
    }
}

@Composable
private fun HudIcon(icon: androidx.compose.ui.graphics.vector.ImageVector, onClick: () -> Unit) {
    Box(
        Modifier
            .size(34.dp)
            .clip(CircleShape)
            .background(Color.White.copy(alpha = 0.08f))
            .clickable(onClick = onClick),
        contentAlignment = Alignment.Center
    ) {
        Icon(icon, contentDescription = null, tint = TextMain, modifier = Modifier.size(18.dp))
    }
}

@Composable
private fun HudPill(text: String) {
    Box(
        Modifier
            .clip(RoundedCornerShape(50))
            .background(Accent.copy(alpha = 0.16f))
            .padding(horizontal = 11.dp, vertical = 6.dp)
    ) {
        Text(text, color = Accent, fontSize = 11.sp, fontWeight = FontWeight.Medium)
    }
}

private fun mapPoint(
    event: MotionEvent,
    viewWidth: Int,
    viewHeight: Int,
    videoWidth: Int,
    videoHeight: Int,
    fill: Boolean
): Pair<Double, Double>? {
    if (viewWidth <= 0 || viewHeight <= 0) return null
    val scale = if (fill) {
        max(viewWidth.toFloat() / videoWidth, viewHeight.toFloat() / videoHeight)
    } else {
        min(viewWidth.toFloat() / videoWidth, viewHeight.toFloat() / videoHeight)
    }
    val drawWidth = videoWidth * scale
    val drawHeight = videoHeight * scale
    val left = (viewWidth - drawWidth) / 2f
    val top = (viewHeight - drawHeight) / 2f
    val x = event.getX(0)
    val y = event.getY(0)
    if (!fill && (x < left || x > left + drawWidth || y < top || y > top + drawHeight)) {
        return null
    }
    return ((x - left) / drawWidth).coerceIn(0f, 1f).toDouble() to
        ((y - top) / drawHeight).coerceIn(0f, 1f).toDouble()
}
