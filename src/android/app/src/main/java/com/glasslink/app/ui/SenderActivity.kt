package com.glasslink.app.ui

import android.Manifest
import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.ArrowBack
import androidx.compose.material.icons.rounded.Cast
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import com.glasslink.app.cast.CastState
import com.glasslink.app.cast.CastStatus
import com.glasslink.app.cast.ScreenCastService

class SenderActivity : ComponentActivity() {
    private var pendingPin = ""

    private val projectionLauncher = registerForActivityResult(
        ActivityResultContracts.StartActivityForResult()
    ) { result ->
        val data = result.data
        if (result.resultCode == Activity.RESULT_OK && data != null) {
            val intent = Intent(this, ScreenCastService::class.java).apply {
                action = ScreenCastService.ACTION_START
                putExtra(ScreenCastService.EXTRA_RESULT_CODE, result.resultCode)
                putExtra(ScreenCastService.EXTRA_DATA, data)
                putExtra(ScreenCastService.EXTRA_PIN, pendingPin)
            }
            ContextCompat.startForegroundService(this, intent)
        }
    }

    private val notificationPermission = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()

        if (Build.VERSION.SDK_INT >= 33 &&
            checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            notificationPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
        }

        setContent {
            val status by CastState.state.collectAsState()
            SenderScreen(
                status = status,
                onBack = { finish() },
                onStart = { startCast() },
                onStop = { stopCast() }
            )
        }
    }

    private fun startCast() {
        pendingPin = (100000..999999).random().toString()
        val manager = getSystemService(MediaProjectionManager::class.java)
        projectionLauncher.launch(manager.createScreenCaptureIntent())
    }

    private fun stopCast() {
        startService(
            Intent(this, ScreenCastService::class.java).setAction(ScreenCastService.ACTION_STOP)
        )
    }
}

private val TextMain = Color(0xFFF4F8FF)
private val TextDim = Color(0xFF9FB0C7)
private val Aurora = Color(0xFF64D2FF)
private val Violet = Color(0xFFB49BFF)
private val Mint = Color(0xFF6BE3B8)

@Composable
private fun SenderScreen(
    status: CastStatus,
    onBack: () -> Unit,
    onStart: () -> Unit,
    onStop: () -> Unit
) {
    Box(
        Modifier
            .fillMaxSize()
            .background(
                Brush.verticalGradient(
                    listOf(Color(0xFF060A12), Color(0xFF0B1622), Color(0xFF120E22))
                )
            )
    ) {
        Canvas(Modifier.fillMaxSize()) {
            drawCircle(
                brush = Brush.radialGradient(
                    colors = listOf(Aurora.copy(alpha = 0.28f), Color.Transparent),
                    center = Offset(size.width * 0.15f, size.height * 0.05f),
                    radius = size.width * 0.75f
                ),
                radius = size.width * 0.75f,
                center = Offset(size.width * 0.15f, size.height * 0.05f)
            )
            drawCircle(
                brush = Brush.radialGradient(
                    colors = listOf(Violet.copy(alpha = 0.24f), Color.Transparent),
                    center = Offset(size.width * 0.9f, size.height * 0.4f),
                    radius = size.width * 0.8f
                ),
                radius = size.width * 0.8f,
                center = Offset(size.width * 0.9f, size.height * 0.4f)
            )
        }

        Column(
            Modifier
                .fillMaxSize()
                .statusBarsPadding()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
        ) {
            Spacer(Modifier.height(10.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(
                    Modifier
                        .size(40.dp)
                        .clip(CircleShape)
                        .background(Color.White.copy(alpha = 0.08f))
                        .clickable(onClick = onBack),
                    contentAlignment = Alignment.Center
                ) {
                    Icon(Icons.Rounded.ArrowBack, contentDescription = null, tint = TextMain)
                }
                Spacer(Modifier.width(12.dp))
                Column {
                    Text("手机投屏", color = TextMain, fontSize = 22.sp, fontWeight = FontWeight.SemiBold)
                    Text("把手机画面投到电脑的玻璃窗口", color = TextDim, fontSize = 11.sp)
                }
            }

            Spacer(Modifier.height(22.dp))

            GlassCard {
                Column(Modifier.padding(20.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(
                            Modifier
                                .size(42.dp)
                                .clip(RoundedCornerShape(14.dp))
                                .background(Aurora.copy(alpha = 0.16f)),
                            contentAlignment = Alignment.Center
                        ) {
                            Icon(Icons.Rounded.Cast, contentDescription = null, tint = Aurora, modifier = Modifier.size(22.dp))
                        }
                        Spacer(Modifier.width(12.dp))
                        Column(Modifier.weight(1f)) {
                            Text(
                                when {
                                    status.clientConnected -> "电脑已连接"
                                    status.waiting -> "等待电脑连接"
                                    else -> "准备开始投屏"
                                },
                                color = TextMain,
                                fontSize = 17.sp,
                                fontWeight = FontWeight.SemiBold
                            )
                            Text(
                                when {
                                    status.clientConnected -> "手机屏幕正在实时传输"
                                    status.waiting -> "在电脑端输入下面的地址与配对码"
                                    else -> "点击开始后，手机会请求录屏权限"
                                },
                                color = TextDim,
                                fontSize = 11.sp
                            )
                        }
                        if (status.waiting) {
                            CircularProgressIndicator(color = Aurora, strokeWidth = 2.dp, modifier = Modifier.size(18.dp))
                        }
                        if (status.clientConnected) {
                            Icon(Icons.Rounded.CheckCircle, contentDescription = null, tint = Mint, modifier = Modifier.size(20.dp))
                        }
                    }

                    Spacer(Modifier.height(18.dp))

                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                        Column {
                            Text("电脑端地址", color = TextDim, fontSize = 10.sp)
                            Spacer(Modifier.height(4.dp))
                            Text(
                                if (status.ip.isBlank()) "连接 Wi-Fi 后显示" else "${status.ip}:${status.port}",
                                color = TextMain,
                                fontSize = 14.sp,
                                fontWeight = FontWeight.Medium
                            )
                        }
                        Column(horizontalAlignment = Alignment.End) {
                            Text("配对码", color = TextDim, fontSize = 10.sp)
                            Spacer(Modifier.height(4.dp))
                            Text(
                                status.pin.ifBlank { "——————" },
                                color = Aurora,
                                fontSize = 24.sp,
                                fontWeight = FontWeight.SemiBold,
                                letterSpacing = 1.sp
                            )
                        }
                    }

                    status.error?.let { message ->
                        Spacer(Modifier.height(12.dp))
                        Text(message, color = Color(0xFFFF9A9A), fontSize = 11.sp)
                    }

                    Spacer(Modifier.height(20.dp))

                    Row(
                        Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(16.dp))
                            .background(
                                Brush.linearGradient(
                                    listOf(
                                        (if (status.running) Color(0xFF3A4A5E) else Aurora).copy(alpha = 0.95f),
                                        if (status.running) Color(0xFF2C394A) else Color(0xFF4FA8FF).copy(alpha = 0.92f)
                                    )
                                )
                            )
                            .clickable { if (status.running) onStop() else onStart() }
                            .padding(vertical = 14.dp),
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Icon(
                            if (status.running) Icons.Rounded.Stop else Icons.Rounded.PlayArrow,
                            contentDescription = null,
                            tint = if (status.running) TextMain else Color(0xFF04121C),
                            modifier = Modifier.size(18.dp)
                        )
                        Spacer(Modifier.width(8.dp))
                        Text(
                            if (status.running) "停止投屏" else "开始投屏",
                            color = if (status.running) TextMain else Color(0xFF04121C),
                            fontSize = 14.sp,
                            fontWeight = FontWeight.SemiBold
                        )
                    }
                }
            }

            Spacer(Modifier.height(14.dp))

            GlassCard {
                Column(Modifier.padding(18.dp)) {
                    Text("电脑端怎么连", color = TextMain, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                    Spacer(Modifier.height(10.dp))
                    Text("1. 打开 Windows 版 GlassLink。", color = TextDim, fontSize = 12.sp)
                    Text("2. 在「附近的设备」下方输入手机显示的地址与配对码。", color = TextDim, fontSize = 12.sp)
                    Text("3. 点「连接」，画面会出现在 GlassLink 接收窗口里。", color = TextDim, fontSize = 12.sp)
                }
            }

            Spacer(Modifier.height(24.dp))
            Text(
                "投屏期间手机会保持亮屏；声音与剪贴板暂不支持。",
                color = TextDim.copy(alpha = 0.8f),
                fontSize = 10.sp,
                textAlign = TextAlign.Center,
                modifier = Modifier.fillMaxWidth()
            )
            Spacer(Modifier.height(30.dp))
        }
    }
}

@Composable
private fun GlassCard(content: @Composable () -> Unit) {
    val shape = RoundedCornerShape(26.dp)
    Box(
        Modifier
            .fillMaxWidth()
            .clip(shape)
            .background(
                Brush.verticalGradient(
                    listOf(Color.White.copy(alpha = 0.13f), Color.White.copy(alpha = 0.045f))
                )
            )
            .border(
                1.dp,
                Brush.linearGradient(
                    listOf(Color.White.copy(alpha = 0.38f), Color.White.copy(alpha = 0.06f))
                ),
                shape
            )
    ) {
        content()
    }
}
