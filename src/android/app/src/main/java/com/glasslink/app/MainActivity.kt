package com.glasslink.app

import android.app.Activity
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Cast
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.ChevronRight
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.Devices
import androidx.compose.material.icons.rounded.PhoneAndroid
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.ScreenShare
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.rounded.Wifi
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.blur
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.glasslink.app.net.DiscoveryClient
import com.glasslink.app.net.HostInfo
import com.glasslink.app.ui.SenderActivity
import com.glasslink.app.ui.ViewerActivity
import kotlinx.coroutines.launch

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            MaterialTheme(colorScheme = darkColorScheme(primary = Aurora)) {
                GlassLinkApp()
            }
        }
    }
}

private val Ink = Color(0xFF05080F)
private val Ink2 = Color(0xFF0B1622)
private val Aurora = Color(0xFF64D2FF)
private val Violet = Color(0xFFB49BFF)
private val Mint = Color(0xFF6BE3B8)
private val TextMain = Color(0xFFF4F8FF)
private val TextDim = Color(0xFF9FB0C7)
private val GlassStroke = Color(0x66FFFFFF)

@Composable
private fun GlassLinkApp() {
    var role by remember { mutableIntStateOf(0) }
    val context = LocalContext.current
    val discovery = remember { DiscoveryClient() }
    val hosts by discovery.hosts.collectAsState()
    var pendingHost by remember { mutableStateOf<HostInfo?>(null) }
    var pinInput by remember { mutableStateOf("") }
    var manualOpen by remember { mutableStateOf(false) }
    var manualAddress by remember { mutableStateOf("") }
    var manualPin by remember { mutableStateOf("") }
    var tab by remember { mutableIntStateOf(0) }
    val scrollState = rememberScrollState()
    val scope = rememberCoroutineScope()

    LaunchedEffect(Unit) { discovery.start() }
    DisposableEffect(Unit) {
        onDispose { discovery.stop() }
    }

    val freshHosts = hosts.filter { System.currentTimeMillis() - it.lastSeen < 15000 }

    fun launchViewer(hostAddress: String, port: Int, name: String, pin: String) {
        (context as? Activity)?.startActivity(
            ViewerActivity.intent(context, hostAddress, port, pin, name)
        )
    }

    Box(Modifier.fillMaxSize()) {
        AuroraBackground()

        Column(
            Modifier
                .fillMaxSize()
                .statusBarsPadding()
                .verticalScroll(scrollState)
                .padding(horizontal = 20.dp)
        ) {
            Spacer(Modifier.height(14.dp))
            Header()
            Spacer(Modifier.height(22.dp))
            RoleSwitch(role) { role = it }
            Spacer(Modifier.height(18.dp))
            HeroCard(
                role = role,
                onPrimary = {
                    if (role == 2) {
                        (context as? Activity)?.startActivity(
                            android.content.Intent(context, SenderActivity::class.java)
                        )
                    } else if (freshHosts.isNotEmpty()) {
                        pendingHost = freshHosts.first()
                        pinInput = ""
                    } else {
                        manualAddress = ""
                        manualPin = ""
                        manualOpen = true
                    }
                },
                onManual = {
                    manualAddress = freshHosts.firstOrNull()?.address.orEmpty()
                    manualPin = ""
                    manualOpen = true
                }
            )
            Spacer(Modifier.height(14.dp))
            ShortcutRow()
            Spacer(Modifier.height(24.dp))
            SectionTitle("附近的设备", "自动发现 · 同一局域网")
            Spacer(Modifier.height(10.dp))
            if (freshHosts.isEmpty()) {
                SearchCard()
                Spacer(Modifier.height(10.dp))
            }
            freshHosts.forEach { host ->
                DeviceRow(host.name, "${host.address} · Windows 主机", Icons.Rounded.Computer, true) {
                    pendingHost = host
                    pinInput = ""
                }
                Spacer(Modifier.height(10.dp))
            }
            DeviceRow("手动连接", "输入 IP 与配对码", Icons.Rounded.Add, true) {
                manualAddress = freshHosts.firstOrNull()?.address.orEmpty()
                manualPin = ""
                manualOpen = true
            }
            Spacer(Modifier.height(10.dp))
            DeviceRow("vivo X200 Pro mini", "本机 · Android 15", Icons.Rounded.PhoneAndroid, false)
            Spacer(Modifier.height(18.dp))
            SectionTitle("显示与画质", "H.264 · 硬件编码")
            Spacer(Modifier.height(10.dp))
            QualityCard()
            Spacer(Modifier.height(120.dp))
        }

        BottomBar(
            selected = tab,
            onSelect = { index ->
                tab = index
                when (index) {
                    0 -> scope.launch { scrollState.animateScrollTo(0) }
                    1 -> {
                        manualAddress = freshHosts.firstOrNull()?.address.orEmpty()
                        manualPin = ""
                        manualOpen = true
                    }
                    2 -> scope.launch { scrollState.animateScrollTo(scrollState.maxValue) }
                }
            },
            modifier = Modifier
                .align(Alignment.BottomCenter)
                .navigationBarsPadding()
                .padding(horizontal = 20.dp, vertical = 14.dp)
        )
    }

    pendingHost?.let { host ->
        PinDialog(
            hostName = host.name,
            pin = pinInput,
            onPinChange = { pinInput = it.filter(Char::isDigit).take(6) },
            onDismiss = { pendingHost = null },
            onConfirm = {
                launchViewer(host.address, host.port, host.name, pinInput)
                pendingHost = null
            }
        )
    }

    if (manualOpen) {
        ManualDialog(
            address = manualAddress,
            pin = manualPin,
            onAddressChange = { manualAddress = it },
            onPinChange = { manualPin = it.filter(Char::isDigit).take(6) },
            onDismiss = { manualOpen = false },
            onConfirm = {
                launchViewer(manualAddress.trim(), 45833, manualAddress.trim(), manualPin)
                manualOpen = false
            }
        )
    }
}

@Composable
private fun AuroraBackground() {
    Box(
        Modifier
            .fillMaxSize()
            .background(
                Brush.verticalGradient(
                    0f to Color(0xFF060A12),
                    0.45f to Ink2,
                    1f to Color(0xFF120E22)
                )
            )
    ) {
        Canvas(Modifier.fillMaxSize()) {
            drawCircle(
                brush = Brush.radialGradient(
                    colors = listOf(Aurora.copy(alpha = 0.34f), Color.Transparent),
                    center = Offset(size.width * 0.12f, size.height * 0.05f),
                    radius = size.width * 0.7f
                ),
                radius = size.width * 0.7f,
                center = Offset(size.width * 0.12f, size.height * 0.05f)
            )
            drawCircle(
                brush = Brush.radialGradient(
                    colors = listOf(Violet.copy(alpha = 0.28f), Color.Transparent),
                    center = Offset(size.width * 0.9f, size.height * 0.32f),
                    radius = size.width * 0.75f
                ),
                radius = size.width * 0.75f,
                center = Offset(size.width * 0.9f, size.height * 0.32f)
            )
            drawCircle(
                brush = Brush.radialGradient(
                    colors = listOf(Mint.copy(alpha = 0.14f), Color.Transparent),
                    center = Offset(size.width * 0.2f, size.height * 0.85f),
                    radius = size.width * 0.8f
                ),
                radius = size.width * 0.8f,
                center = Offset(size.width * 0.2f, size.height * 0.85f)
            )
        }
        Box(
            Modifier
                .size(220.dp)
                .offset(x = 240.dp, y = 40.dp)
                .blur(70.dp)
                .background(Aurora.copy(alpha = 0.18f), CircleShape)
        )
    }
}

@Composable
private fun Header() {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Box(
            Modifier
                .size(44.dp)
                .shadow(18.dp, CircleShape)
                .clip(CircleShape)
                .background(
                    Brush.linearGradient(
                        listOf(Aurora.copy(alpha = 0.95f), Violet.copy(alpha = 0.9f))
                    )
                ),
            contentAlignment = Alignment.Center
        ) {
            Box(
                Modifier
                    .size(18.dp)
                    .clip(CircleShape)
                    .background(Color.White.copy(alpha = 0.92f))
            )
            Box(
                Modifier
                    .size(34.dp)
                    .border(1.dp, Color.White.copy(alpha = 0.35f), CircleShape)
            )
        }
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(
                "GlassLink",
                color = TextMain,
                fontSize = 22.sp,
                fontWeight = FontWeight.SemiBold,
                letterSpacing = 0.2.sp
            )
            Text(
                "局域网 · 无云 · 低延迟",
                color = TextDim,
                fontSize = 12.sp
            )
        }
        StatusPill()
    }
}

@Composable
private fun StatusPill() {
    Row(
        Modifier
            .clip(RoundedCornerShape(50))
            .background(Color.White.copy(alpha = 0.08f))
            .border(1.dp, Color.White.copy(alpha = 0.14f), RoundedCornerShape(50))
            .padding(horizontal = 11.dp, vertical = 7.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Box(
            Modifier
                .size(7.dp)
                .clip(CircleShape)
                .background(Mint)
        )
        Spacer(Modifier.width(7.dp))
        Text("就绪", color = TextMain.copy(alpha = 0.9f), fontSize = 12.sp)
    }
}

@Composable
private fun RoleSwitch(selected: Int, onSelect: (Int) -> Unit) {
    val options = listOf("扩展屏", "镜像", "投屏")
    Row(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(20.dp))
            .background(Color.White.copy(alpha = 0.055f))
            .border(1.dp, Color.White.copy(alpha = 0.10f), RoundedCornerShape(20.dp))
            .padding(4.dp)
    ) {
        options.forEachIndexed { index, label ->
            val active = index == selected
            Box(
                Modifier
                    .weight(1f)
                    .clip(RoundedCornerShape(16.dp))
                    .background(
                        if (active) {
                            Brush.verticalGradient(
                                listOf(Color.White.copy(alpha = 0.24f), Color.White.copy(alpha = 0.10f))
                            )
                        } else {
                            Brush.verticalGradient(listOf(Color.Transparent, Color.Transparent))
                        }
                    )
                    .clickable { onSelect(index) }
                    .padding(vertical = 11.dp),
                contentAlignment = Alignment.Center
            ) {
                Text(
                    label,
                    color = if (active) TextMain else TextDim,
                    fontSize = 14.sp,
                    fontWeight = if (active) FontWeight.SemiBold else FontWeight.Normal
                )
            }
        }
    }
}

@Composable
private fun HeroCard(role: Int, onPrimary: () -> Unit, onManual: () -> Unit) {
    GlassCard(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(22.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(
                    Modifier
                        .size(42.dp)
                        .clip(RoundedCornerShape(14.dp))
                        .background(Aurora.copy(alpha = 0.16f)),
                    contentAlignment = Alignment.Center
                ) {
                    Icon(
                        when (role) {
                            0 -> Icons.Rounded.ScreenShare
                            1 -> Icons.Rounded.Cast
                            else -> Icons.Rounded.PlayArrow
                        },
                        contentDescription = null,
                        tint = Aurora,
                        modifier = Modifier.size(22.dp)
                    )
                }
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(
                        when (role) {
                            0 -> "把手机变成电脑副屏"
                            1 -> "把这台手机变成观景窗"
                            else -> "把手机画面投到电脑"
                        },
                        color = TextMain,
                        fontSize = 18.sp,
                        fontWeight = FontWeight.SemiBold
                    )
                    Text(
                        when (role) {
                            0 -> "电脑新增一块虚拟显示器，在系统显示设置里自由排列"
                            1 -> "实时观看电脑桌面，支持触摸操作"
                            else -> "手机屏幕实时镜像到 Windows 玻璃窗口"
                        },
                        color = TextDim,
                        fontSize = 12.sp,
                        lineHeight = 17.sp
                    )
                }
            }
            Spacer(Modifier.height(20.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                PrimaryButton(
                    label = when (role) {
                        0 -> "连接电脑副屏"
                        1 -> "观看电脑画面"
                        else -> "开始投屏"
                    },
                    icon = Icons.Rounded.PlayArrow,
                    modifier = Modifier.weight(1f)
                ) { onPrimary() }
                Spacer(Modifier.width(10.dp))
                GhostButton("手动连接") { onManual() }
            }
            Spacer(Modifier.height(16.dp))
            MiniStats()
        }
    }
}

@Composable
private fun MiniStats() {
    Row(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(14.dp))
            .background(Color.Black.copy(alpha = 0.18f))
            .padding(horizontal = 14.dp, vertical = 11.dp),
        horizontalArrangement = Arrangement.SpaceBetween
    ) {
        Stat("虚拟屏", "1 个")
        Stat("编码", "NVENC")
        Stat("目标延迟", "< 60 ms")
        Stat("安全", "TLS 1.3")
    }
}

@Composable
private fun Stat(label: String, value: String) {
    Column {
        Text(label, color = TextDim.copy(alpha = 0.8f), fontSize = 10.sp)
        Spacer(Modifier.height(3.dp))
        Text(value, color = TextMain, fontSize = 12.sp, fontWeight = FontWeight.Medium)
    }
}

@Composable
private fun ShortcutRow() {
    Row(Modifier.fillMaxWidth()) {
        ShortcutCard(
            icon = Icons.Rounded.Cast,
            title = "镜像电脑",
            subtitle = "电脑 → 手机",
            modifier = Modifier.weight(1f)
        )
        Spacer(Modifier.width(12.dp))
        ShortcutCard(
            icon = Icons.Rounded.ScreenShare,
            title = "手机投屏",
            subtitle = "手机 → 电脑",
            modifier = Modifier.weight(1f)
        )
    }
}

@Composable
private fun ShortcutCard(icon: ImageVector, title: String, subtitle: String, modifier: Modifier) {
    GlassCard(modifier, radius = 22.dp) {
        Column(Modifier.padding(16.dp)) {
            Icon(icon, contentDescription = null, tint = Aurora, modifier = Modifier.size(20.dp))
            Spacer(Modifier.height(14.dp))
            Text(title, color = TextMain, fontSize = 14.sp, fontWeight = FontWeight.SemiBold)
            Text(subtitle, color = TextDim, fontSize = 11.sp)
        }
    }
}

@Composable
private fun SectionTitle(title: String, caption: String) {
    Row(verticalAlignment = Alignment.Bottom, modifier = Modifier.fillMaxWidth()) {
        Text(title, color = TextMain, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
        Spacer(Modifier.width(8.dp))
        Text(caption, color = TextDim.copy(alpha = 0.8f), fontSize = 11.sp)
        Spacer(Modifier.weight(1f))
        Icon(Icons.Rounded.Wifi, contentDescription = null, tint = TextDim, modifier = Modifier.size(15.dp))
    }
}

@Composable
private fun SearchCard() {
    GlassCard(Modifier.fillMaxWidth(), radius = 22.dp) {
        Row(
            Modifier.padding(horizontal = 16.dp, vertical = 14.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            CircularProgressIndicator(color = Aurora, strokeWidth = 2.dp, modifier = Modifier.size(18.dp))
            Spacer(Modifier.width(12.dp))
            Column {
                Text("正在搜索局域网主机…", color = TextMain, fontSize = 13.sp)
                Text("请在电脑上打开 GlassLink 并开启副屏", color = TextDim, fontSize = 11.sp)
            }
        }
    }
}

@Composable
private fun DeviceRow(name: String, subtitle: String, icon: ImageVector, online: Boolean, onClick: () -> Unit = {}) {
    GlassCard(Modifier.fillMaxWidth(), radius = 22.dp) {
        Row(
            Modifier
                .fillMaxWidth()
                .clickable(onClick = onClick)
                .padding(horizontal = 16.dp, vertical = 14.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Box(
                Modifier
                    .size(40.dp)
                    .clip(RoundedCornerShape(13.dp))
                    .background(Color.White.copy(alpha = 0.07f)),
                contentAlignment = Alignment.Center
            ) {
                Icon(icon, contentDescription = null, tint = if (online) Aurora else TextDim, modifier = Modifier.size(20.dp))
            }
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(name, color = TextMain, fontSize = 15.sp, fontWeight = FontWeight.Medium)
                Text(if (online) subtitle else "本机设备", color = TextDim, fontSize = 11.sp)
            }
            Row(
                Modifier
                    .clip(RoundedCornerShape(50))
                    .background(if (online) Aurora.copy(alpha = 0.16f) else Color.White.copy(alpha = 0.06f))
                    .padding(horizontal = 12.dp, vertical = 7.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    if (online) "连接" else "本机",
                    color = if (online) Aurora else TextDim,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Medium
                )
                if (online) {
                    Spacer(Modifier.width(2.dp))
                    Icon(Icons.Rounded.ChevronRight, contentDescription = null, tint = Aurora, modifier = Modifier.size(16.dp))
                }
            }
        }
    }
}

@Composable
private fun QualityCard() {
    GlassCard(Modifier.fillMaxWidth(), radius = 22.dp) {
        Column(Modifier.padding(16.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Rounded.CheckCircle, contentDescription = null, tint = Mint, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(8.dp))
                Text("硬件编码可用 · NVIDIA NVENC", color = TextMain, fontSize = 13.sp)
            }
            Spacer(Modifier.height(12.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Chip("2560 × 1080 · 60Hz")
                Chip("18 Mbps")
                Chip("H.264")
            }
        }
    }
}

@Composable
private fun Chip(text: String) {
    Box(
        Modifier
            .clip(RoundedCornerShape(50))
            .background(Color.White.copy(alpha = 0.07f))
            .border(1.dp, Color.White.copy(alpha = 0.09f), RoundedCornerShape(50))
            .padding(horizontal = 11.dp, vertical = 6.dp)
    ) {
        Text(text, color = TextDim, fontSize = 11.sp)
    }
}

@Composable
private fun BottomBar(
    selected: Int,
    onSelect: (Int) -> Unit,
    modifier: Modifier = Modifier
) {
    val interaction = remember { MutableInteractionSource() }
    Row(
        modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(26.dp))
            .background(Color(0xCC0C1420))
            .border(1.dp, GlassStroke.copy(alpha = 0.20f), RoundedCornerShape(26.dp))
            .clickable(interactionSource = interaction, indication = null) { }
            .padding(horizontal = 8.dp, vertical = 8.dp),
        horizontalArrangement = Arrangement.SpaceEvenly,
        verticalAlignment = Alignment.CenterVertically
    ) {
        NavItem(Icons.Rounded.Devices, "设备", selected == 0) { onSelect(0) }
        NavItem(Icons.Rounded.Cast, "连接", selected == 1) { onSelect(1) }
        NavItem(Icons.Rounded.Settings, "设置", selected == 2) { onSelect(2) }
    }
}

@Composable
private fun NavItem(icon: ImageVector, label: String, active: Boolean, onClick: () -> Unit) {
    Column(
        Modifier
            .clip(RoundedCornerShape(18.dp))
            .background(if (active) Color.White.copy(alpha = 0.10f) else Color.Transparent)
            .clickable(onClick = onClick)
            .padding(horizontal = 22.dp, vertical = 8.dp),
        horizontalAlignment = Alignment.CenterHorizontally
    ) {
        Icon(icon, contentDescription = label, tint = if (active) Aurora else TextDim, modifier = Modifier.size(20.dp))
        Spacer(Modifier.height(3.dp))
        Text(label, color = if (active) TextMain else TextDim, fontSize = 10.sp, textAlign = TextAlign.Center)
    }
}

@Composable
private fun PrimaryButton(
    label: String,
    icon: ImageVector,
    modifier: Modifier = Modifier,
    onClick: () -> Unit
) {
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val scale by animateFloatAsState(
        targetValue = if (pressed) 0.97f else 1f,
        animationSpec = spring(dampingRatio = Spring.DampingRatioMediumBouncy, stiffness = Spring.StiffnessMediumLow),
        label = "press"
    )
    Row(
        modifier
            .scale(scale)
            .clip(RoundedCornerShape(16.dp))
            .background(
                Brush.linearGradient(
                    listOf(Aurora.copy(alpha = 0.95f), Color(0xFF4FA8FF).copy(alpha = 0.92f))
                )
            )
            .clickable(interactionSource = interaction, indication = null, onClick = onClick)
            .padding(vertical = 13.dp),
        horizontalArrangement = Arrangement.Center,
        verticalAlignment = Alignment.CenterVertically
    ) {
        Icon(icon, contentDescription = null, tint = Color(0xFF04121C), modifier = Modifier.size(18.dp))
        Spacer(Modifier.width(7.dp))
        Text(label, color = Color(0xFF04121C), fontSize = 14.sp, fontWeight = FontWeight.SemiBold)
    }
}

@Composable
private fun GhostButton(label: String, onClick: () -> Unit) {
    Box(
        Modifier
            .clip(RoundedCornerShape(16.dp))
            .background(Color.White.copy(alpha = 0.07f))
            .border(1.dp, Color.White.copy(alpha = 0.12f), RoundedCornerShape(16.dp))
            .clickable(onClick = onClick)
            .padding(horizontal = 15.dp, vertical = 13.dp)
    ) {
        Text(label, color = TextMain.copy(alpha = 0.92f), fontSize = 13.sp)
    }
}

@Composable
private fun GlassCard(
    modifier: Modifier = Modifier,
    radius: androidx.compose.ui.unit.Dp = 26.dp,
    content: @Composable () -> Unit
) {
    val shape = RoundedCornerShape(radius)
    Box(
        modifier
            .shadow(26.dp, shape, ambientColor = Color.Black.copy(alpha = 0.55f), spotColor = Color.Black.copy(alpha = 0.55f))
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

@Composable
private fun PinDialog(
    hostName: String,
    pin: String,
    onPinChange: (String) -> Unit,
    onDismiss: () -> Unit,
    onConfirm: () -> Unit
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = Color(0xFF0E1826),
        title = { Text("连接 $hostName", color = TextMain, fontSize = 17.sp) },
        text = {
            Column {
                Text("在电脑上查看 6 位配对码并输入：", color = TextDim, fontSize = 12.sp)
                Spacer(Modifier.height(12.dp))
                OutlinedTextField(
                    value = pin,
                    onValueChange = onPinChange,
                    singleLine = true,
                    label = { Text("配对码") },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword)
                )
            }
        },
        confirmButton = {
            TextButton(onClick = onConfirm, enabled = pin.length >= 4) {
                Text("连接", color = Aurora)
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text("取消", color = TextDim)
            }
        }
    )
}

@Composable
private fun ManualDialog(
    address: String,
    pin: String,
    onAddressChange: (String) -> Unit,
    onPinChange: (String) -> Unit,
    onDismiss: () -> Unit,
    onConfirm: () -> Unit
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = Color(0xFF0E1826),
        title = { Text("手动连接", color = TextMain, fontSize = 17.sp) },
        text = {
            Column {
                OutlinedTextField(
                    value = address,
                    onValueChange = onAddressChange,
                    singleLine = true,
                    label = { Text("电脑 IP 地址") }
                )
                Spacer(Modifier.height(10.dp))
                OutlinedTextField(
                    value = pin,
                    onValueChange = onPinChange,
                    singleLine = true,
                    label = { Text("配对码") },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword)
                )
                Spacer(Modifier.height(8.dp))
                Text("端口固定为 45833", color = TextDim, fontSize = 10.sp)
            }
        },
        confirmButton = {
            TextButton(onClick = onConfirm, enabled = address.isNotBlank() && pin.length >= 4) {
                Text("连接", color = Aurora)
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text("取消", color = TextDim)
            }
        }
    )
}
