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
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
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
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import com.glasslink.app.cast.CastState
import com.glasslink.app.cast.CastStatus
import com.glasslink.app.cast.ScreenCastService
import com.glasslink.app.net.DeviceIdentity

private data class SenderColors(
    val bg: Color,
    val card: Color,
    val border: Color,
    val text: Color,
    val dim: Color,
    val accent: Color,
    val onAccent: Color,
    val subtle: Color,
    val mint: Color,
    val warn: Color
)

private val SenderDark = SenderColors(
    bg = Color(0xFF202020),
    card = Color(0xFF292929),
    border = Color(0xFF3D3D3D),
    text = Color(0xFFFFFFFF),
    dim = Color(0xFFC5C5C5),
    accent = Color(0xFF60CDFF),
    onAccent = Color(0xFF000000),
    subtle = Color(0xFF333333),
    mint = Color(0xFF6BE3B8),
    warn = Color(0xFFFF99A4)
)

private val SenderLight = SenderColors(
    bg = Color(0xFFF3F3F3),
    card = Color(0xFFFFFFFF),
    border = Color(0xFFE5E5E5),
    text = Color(0xFF1A1A1A),
    dim = Color(0xFF616161),
    accent = Color(0xFF005FB8),
    onAccent = Color(0xFFFFFFFF),
    subtle = Color(0xFFFAFAFA),
    mint = Color(0xFF0F7B5A),
    warn = Color(0xFFC42B1C)
)

class SenderActivity : ComponentActivity() {
    private val projectionLauncher = registerForActivityResult(
        ActivityResultContracts.StartActivityForResult()
    ) { result ->
        val data = result.data
        if (result.resultCode == Activity.RESULT_OK && data != null) {
            val intent = Intent(this, ScreenCastService::class.java).apply {
                action = ScreenCastService.ACTION_START
                putExtra(ScreenCastService.EXTRA_RESULT_CODE, result.resultCode)
                putExtra(ScreenCastService.EXTRA_DATA, data)
            }
            ContextCompat.startForegroundService(this, intent)
        }
    }

    private val notificationPermission = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        DeviceIdentity.load(applicationContext)
        enableEdgeToEdge()

        if (Build.VERSION.SDK_INT >= 33 &&
            checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            notificationPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
        }

        setContent {
            val c = if (isSystemInDarkTheme()) SenderDark else SenderLight
            val status by CastState.state.collectAsState()
            SenderScreen(
                colors = c,
                status = status,
                deviceId = DeviceIdentity.id,
                onBack = { finish() },
                onStart = { startCast() },
                onStop = { stopCast() }
            )
        }
    }

    private fun startCast() {
        val manager = getSystemService(MediaProjectionManager::class.java)
        projectionLauncher.launch(manager.createScreenCaptureIntent())
    }

    private fun stopCast() {
        startService(
            Intent(this, ScreenCastService::class.java).setAction(ScreenCastService.ACTION_STOP)
        )
    }
}

@Composable
private fun SenderScreen(
    colors: SenderColors,
    status: CastStatus,
    deviceId: String,
    onBack: () -> Unit,
    onStart: () -> Unit,
    onStop: () -> Unit
) {
    val c = colors
    Box(Modifier.fillMaxSize().background(c.bg)) {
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
                        .size(38.dp)
                        .clip(RoundedCornerShape(8.dp))
                        .background(c.subtle)
                        .border(1.dp, c.border, RoundedCornerShape(8.dp))
                        .clickable(onClick = onBack),
                    contentAlignment = Alignment.Center
                ) {
                    Icon(Icons.Rounded.ArrowBack, contentDescription = null, tint = c.text)
                }
                Spacer(Modifier.width(12.dp))
                Column {
                    Text("手机投屏", color = c.text, fontSize = 20.sp, fontWeight = FontWeight.SemiBold)
                    Text("把手机画面投到电脑的 GlassLink 窗口", color = c.dim, fontSize = 11.sp)
                }
            }

            Spacer(Modifier.height(20.dp))

            FluentCard(c) {
                Column(Modifier.padding(18.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(
                            Modifier
                                .size(40.dp)
                                .clip(RoundedCornerShape(8.dp))
                                .background(c.subtle),
                            contentAlignment = Alignment.Center
                        ) {
                            Icon(Icons.Rounded.Cast, contentDescription = null, tint = c.accent, modifier = Modifier.size(20.dp))
                        }
                        Spacer(Modifier.width(12.dp))
                        Column(Modifier.weight(1f)) {
                            Text(
                                when {
                                    status.clientConnected -> "电脑已连接"
                                    status.waiting -> "等待电脑连接"
                                    else -> "准备开始投屏"
                                },
                                color = c.text,
                                fontSize = 16.sp,
                                fontWeight = FontWeight.SemiBold
                            )
                            Text(
                                when {
                                    status.clientConnected -> "手机屏幕正在实时传输"
                                    status.waiting -> "在电脑端「我的设备」里点这台手机，或输入下面的地址"
                                    else -> "点击开始后，手机会请求录屏权限"
                                },
                                color = c.dim,
                                fontSize = 11.sp
                            )
                        }
                        if (status.waiting) {
                            CircularProgressIndicator(color = c.accent, strokeWidth = 2.dp, modifier = Modifier.size(18.dp))
                        }
                        if (status.clientConnected) {
                            Icon(Icons.Rounded.CheckCircle, contentDescription = null, tint = c.mint, modifier = Modifier.size(20.dp))
                        }
                    }

                    Spacer(Modifier.height(16.dp))

                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                        Column {
                            Text("本机地址", color = c.dim, fontSize = 10.sp)
                            Spacer(Modifier.height(4.dp))
                            Text(
                                if (status.ip.isBlank()) "连接 Wi-Fi 后显示" else "${status.ip}:${status.port}",
                                color = c.text,
                                fontSize = 14.sp,
                                fontWeight = FontWeight.Medium
                            )
                        }
                        Column(horizontalAlignment = Alignment.End) {
                            Text("设备 ID", color = c.dim, fontSize = 10.sp)
                            Spacer(Modifier.height(4.dp))
                            Text(
                                deviceId,
                                color = c.accent,
                                fontSize = 13.sp,
                                fontWeight = FontWeight.SemiBold,
                                letterSpacing = 1.sp
                            )
                        }
                    }

                    status.error?.let { message ->
                        Spacer(Modifier.height(10.dp))
                        Text(message, color = c.warn, fontSize = 11.sp)
                    }

                    Spacer(Modifier.height(18.dp))

                    Row(
                        Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(4.dp))
                            .background(if (status.running) c.subtle else c.accent)
                            .border(1.dp, if (status.running) c.border else Color.Transparent, RoundedCornerShape(4.dp))
                            .clickable { if (status.running) onStop() else onStart() }
                            .padding(vertical = 13.dp),
                        horizontalArrangement = Arrangement.Center,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Icon(
                            if (status.running) Icons.Rounded.Stop else Icons.Rounded.PlayArrow,
                            contentDescription = null,
                            tint = if (status.running) c.text else c.onAccent,
                            modifier = Modifier.size(18.dp)
                        )
                        Spacer(Modifier.width(8.dp))
                        Text(
                            if (status.running) "停止投屏" else "开始投屏",
                            color = if (status.running) c.text else c.onAccent,
                            fontSize = 14.sp,
                            fontWeight = FontWeight.SemiBold
                        )
                    }
                }
            }

            Spacer(Modifier.height(12.dp))

            FluentCard(c) {
                Column(Modifier.padding(18.dp)) {
                    Text("电脑端怎么连", color = c.text, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
                    Spacer(Modifier.height(10.dp))
                    Text("1. 打开 Windows 版 GlassLink。", color = c.dim, fontSize = 12.sp)
                    Text("2. 在「我的设备」里点这台手机，或点「连接其他设备」输入上面的地址。", color = c.dim, fontSize = 12.sp)
                    Text("3. 画面会出现在 GlassLink 接收窗口里，不需要配对码。", color = c.dim, fontSize = 12.sp)
                }
            }

            Spacer(Modifier.height(20.dp))
            Text(
                "投屏期间手机会保持亮屏；声音与剪贴板暂不支持。",
                color = c.dim,
                fontSize = 10.sp,
                textAlign = TextAlign.Center,
                modifier = Modifier.fillMaxWidth()
            )
            Spacer(Modifier.height(30.dp))
        }
    }
}

@Composable
private fun FluentCard(colors: SenderColors, content: @Composable () -> Unit) {
    val shape = RoundedCornerShape(8.dp)
    Box(
        Modifier
            .fillMaxWidth()
            .clip(shape)
            .background(colors.card)
            .border(1.dp, colors.border, shape)
    ) {
        content()
    }
}
