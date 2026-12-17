package com.glasslink.app

import android.app.Activity
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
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
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.ChevronRight
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.Devices
import androidx.compose.material.icons.rounded.PhoneAndroid
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.ScreenShare
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.rounded.Cast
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
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.foundation.isSystemInDarkTheme
import com.glasslink.app.net.DeviceIdentity
import com.glasslink.app.net.DiscoveryClient
import com.glasslink.app.net.HostInfo
import com.glasslink.app.ui.SenderActivity
import com.glasslink.app.ui.ViewerActivity
import kotlinx.coroutines.launch

private data class FluentColors(
    val bgTop: Color,
    val bgMid: Color,
    val bgBottom: Color,
    val orb1: Color,
    val orb2: Color,
    val orb3: Color,
    val cardTop: Color,
    val cardBottom: Color,
    val card: Color,
    val border: Color,
    val text: Color,
    val dim: Color,
    val faint: Color,
    val accent: Color,
    val onAccent: Color,
    val subtle: Color,
    val subtleBorder: Color,
    val mint: Color,
    val navActive: Color,
    val fieldBg: Color,
    val dialogBg: Color,
    val amber: Color
)

private val DarkFluent = FluentColors(
    bgTop = Color(0xFF060A16),
    bgMid = Color(0xFF070B18),
    bgBottom = Color(0xFF0B0921),
    orb1 = Color(0x883366FF),
    orb2 = Color(0x6600C2FF),
    orb3 = Color(0x559060FF),
    cardTop = Color(0x26FFFFFF),
    cardBottom = Color(0x0AFFFFFF),
    card = Color(0x14FFFFFF),
    border = Color(0x24FFFFFF),
    text = Color(0xFFF4F7FF),
    dim = Color(0xFFA7B4CE),
    faint = Color(0xFF7E8BA6),
    accent = Color(0xFF85B8FF),
    onAccent = Color(0xFFFFFFFF),
    subtle = Color(0x12FFFFFF),
    subtleBorder = Color(0x1CFFFFFF),
    mint = Color(0xFF6BE3B8),
    navActive = Color(0x4E5482FF),
    fieldBg = Color(0x8C040A14),
    dialogBg = Color(0xFF151B2A),
    amber = Color(0xFFF0A63A)
)

private val LightFluent = FluentColors(
    bgTop = Color(0xFFEEF3FB),
    bgMid = Color(0xFFF5F5FC),
    bgBottom = Color(0xFFEEF1FB),
    orb1 = Color(0x555C9BFF),
    orb2 = Color(0x4D968CFF),
    orb3 = Color(0x4D5CD7FF),
    cardTop = Color(0xE8FFFFFF),
    cardBottom = Color(0x99FFFFFF),
    card = Color(0xCCFFFFFF),
    border = Color(0xF2FFFFFF),
    text = Color(0xFF101828),
    dim = Color(0xFF53627B),
    faint = Color(0xFF7C8AA0),
    accent = Color(0xFF1A60DA),
    onAccent = Color(0xFFFFFFFF),
    subtle = Color(0xA6FFFFFF),
    subtleBorder = Color(0xE6FFFFFF),
    mint = Color(0xFF0F7B5A),
    navActive = Color(0x2A2A68FF),
    fieldBg = Color(0xB8FFFFFF),
    dialogBg = Color(0xFFFFFFFF),
    amber = Color(0xFFD98A1C)
)

private val LocalFluent = compositionLocalOf { DarkFluent }

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        DeviceIdentity.load(applicationContext)
        enableEdgeToEdge()
        setContent {
            MaterialTheme(colorScheme = darkColorScheme(primary = Color(0xFF4B9BFF))) {
                val colors = if (isSystemInDarkTheme()) DarkFluent else LightFluent
                CompositionLocalProvider(LocalFluent provides colors) {
                    GlassLinkApp()
                }
            }
        }
    }
}

@Composable
private fun GlassLinkApp() {
    val c = LocalFluent.current
    var role by remember { mutableIntStateOf(0) }
    val context = LocalContext.current
    val discovery = remember { DiscoveryClient(context.applicationContext) }
    val hosts by discovery.hosts.collectAsState()
    var manualOpen by remember { mutableStateOf(false) }
    var manualAddress by remember { mutableStateOf("") }
    var manualPort by remember { mutableStateOf("45833") }
    var tab by remember { mutableIntStateOf(0) }
    val scrollState = rememberScrollState()
    val scope = rememberCoroutineScope()

    LaunchedEffect(Unit) { discovery.start() }
    DisposableEffect(Unit) {
        onDispose { discovery.stop() }
    }

    val freshHosts = hosts.filter { System.currentTimeMillis() - it.lastSeen < 15000 }

    fun launchViewer(host: HostInfo) {
        (context as? Activity)?.startActivity(
            ViewerActivity.intent(context, host.address, host.port, host.name)
        )
    }

    fun openManual() {
        manualAddress = freshHosts.firstOrNull()?.address.orEmpty()
        manualPort = "45833"
        manualOpen = true
    }

    Box(
        Modifier
            .fillMaxSize()
            .background(Brush.linearGradient(listOf(c.bgTop, c.bgMid, c.bgBottom)))
    ) {
        Box(
            Modifier
                .size(460.dp)
                .align(Alignment.TopEnd)
                .offset(x = 150.dp, y = (-180).dp)
                .background(Brush.radialGradient(listOf(c.orb1, Color.Transparent)))
        )
        Box(
            Modifier
                .size(380.dp)
                .align(Alignment.BottomStart)
                .offset(x = (-150).dp, y = 180.dp)
                .background(Brush.radialGradient(listOf(c.orb2, Color.Transparent)))
        )
        Box(
            Modifier
                .size(380.dp)
                .align(Alignment.BottomEnd)
                .offset(x = 140.dp, y = 200.dp)
                .background(Brush.radialGradient(listOf(c.orb3, Color.Transparent)))
        )
        Column(
            Modifier
                .fillMaxSize()
                .statusBarsPadding()
                .verticalScroll(scrollState)
                .padding(horizontal = 20.dp)
        ) {
            Spacer(Modifier.height(14.dp))
            Header()
            Spacer(Modifier.height(20.dp))
            RoleSwitch(role) { role = it }
            Spacer(Modifier.height(16.dp))
            HeroCard(
                role = role,
                onPrimary = {
                    if (role == 2) {
                        (context as? Activity)?.startActivity(
                            android.content.Intent(context, SenderActivity::class.java)
                        )
                    } else if (freshHosts.isNotEmpty()) {
                        launchViewer(freshHosts.first())
                    } else {
                        openManual()
                    }
                },
                onManual = { openManual() }
            )
            Spacer(Modifier.height(14.dp))
            ShortcutRow(onMirror = { role = 1; scope.launch { scrollState.animateScrollTo(0) } }, onCast = {
                (context as? Activity)?.startActivity(
                    android.content.Intent(context, SenderActivity::class.java)
                )
            })
            Spacer(Modifier.height(22.dp))
            SectionTitle("附近的设备", "自动发现 · 同一局域网")
            Spacer(Modifier.height(10.dp))
            if (freshHosts.isEmpty()) {
                SearchCard()
                Spacer(Modifier.height(10.dp))
            }
            freshHosts.forEach { host ->
                val isPhone = host.deviceType.equals(DeviceIdentity.TYPE_PHONE, ignoreCase = true)
                DeviceRow(
                    name = host.name,
                    subtitle = listOf(host.address, host.deviceId, if (isPhone) "手机" else "电脑")
                        .filter { it.isNotBlank() }
                        .joinToString(" · "),
                    icon = if (isPhone) Icons.Rounded.PhoneAndroid else Icons.Rounded.Computer,
                    online = true
                ) { launchViewer(host) }
                Spacer(Modifier.height(8.dp))
            }
            DeviceRow("手动连接", "输入电脑 IP 与端口", Icons.Rounded.Add, true) { openManual() }
            Spacer(Modifier.height(8.dp))
            DeviceRow(
                "本机设备",
                "${android.os.Build.MODEL} · ${DeviceIdentity.id}",
                Icons.Rounded.PhoneAndroid,
                false
            )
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
                    1 -> openManual()
                    2 -> scope.launch { scrollState.animateScrollTo(scrollState.maxValue) }
                }
            },
            modifier = Modifier
                .align(Alignment.BottomCenter)
                .navigationBarsPadding()
                .padding(horizontal = 20.dp, vertical = 14.dp)
        )
    }

    if (manualOpen) {
        ManualDialog(
            address = manualAddress,
            port = manualPort,
            onAddressChange = { manualAddress = it },
            onPortChange = { manualPort = it.filter(Char::isDigit).take(5) },
            onDismiss = { manualOpen = false },
            onConfirm = {
                val port = manualPort.toIntOrNull()?.takeIf { it in 1025..65535 } ?: 45833
                val address = manualAddress.trim()
                launchViewer(HostInfo(address, address, port, System.currentTimeMillis()))
                manualOpen = false
            }
        )
    }
}

@Composable
private fun Header() {
    val c = LocalFluent.current
    Row(verticalAlignment = Alignment.CenterVertically) {
        Box(
            Modifier
                .size(40.dp)
                .clip(RoundedCornerShape(12.dp))
                .background(Brush.linearGradient(listOf(Color(0xFF4B9BFF), Color(0xFF2B66FF), Color(0xFF5847F5)))),
            contentAlignment = Alignment.Center
        ) {
            androidx.compose.foundation.Image(
                painter = painterResource(R.drawable.ic_launcher_foreground),
                contentDescription = null,
                modifier = Modifier.size(40.dp)
            )
        }
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text("GlassLink", color = c.text, fontSize = 20.sp, fontWeight = FontWeight.SemiBold)
            Text("局域网 · 无云 · 低延迟", color = c.dim, fontSize = 12.sp)
        }
        StatusPill()
    }
}

@Composable
private fun StatusPill() {
    val c = LocalFluent.current
    Row(
        Modifier
            .clip(RoundedCornerShape(99.dp))
            .background(c.subtle)
            .border(1.dp, c.subtleBorder, RoundedCornerShape(99.dp))
            .padding(horizontal = 11.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Box(Modifier.size(7.dp).clip(RoundedCornerShape(50)).background(c.mint))
        Spacer(Modifier.width(6.dp))
        Text("就绪", color = c.dim, fontSize = 12.sp)
    }
}

@Composable
private fun RoleSwitch(selected: Int, onSelect: (Int) -> Unit) {
    val c = LocalFluent.current
    val options = listOf("扩展屏", "镜像", "投屏")
    Row(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(20.dp))
            .background(c.subtle)
            .border(1.dp, c.subtleBorder, RoundedCornerShape(20.dp))
            .padding(5.dp)
    ) {
        options.forEachIndexed { index, label ->
            val active = index == selected
            Box(
                Modifier
                    .weight(1f)
                    .clip(RoundedCornerShape(16.dp))
                    .background(
                        if (active) Brush.linearGradient(listOf(Color(0xFF4B9BFF), Color(0xFF2B66FF), Color(0xFF5847F5)))
                        else Brush.linearGradient(listOf(Color.Transparent, Color.Transparent))
                    )
                    .clickable { onSelect(index) }
                    .padding(vertical = 10.dp),
                contentAlignment = Alignment.Center
            ) {
                Text(
                    label,
                    color = if (active) c.onAccent else c.dim,
                    fontSize = 14.sp,
                    fontWeight = if (active) FontWeight.SemiBold else FontWeight.Normal
                )
            }
        }
    }
}

@Composable
private fun HeroCard(role: Int, onPrimary: () -> Unit, onManual: () -> Unit) {
    val c = LocalFluent.current
    FluentCard(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(20.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(
                    Modifier
                        .size(46.dp)
                        .clip(RoundedCornerShape(14.dp))
                        .background(Brush.linearGradient(listOf(Color(0xFF4B9BFF), Color(0xFF2B66FF), Color(0xFF5847F5)))),
                    contentAlignment = Alignment.Center
                ) {
                    Icon(
                        when (role) {
                            0 -> Icons.Rounded.ScreenShare
                            1 -> Icons.Rounded.Cast
                            else -> Icons.Rounded.PlayArrow
                        },
                        contentDescription = null,
                        tint = Color.White,
                        modifier = Modifier.size(22.dp)
                    )
                }
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(
                        when (role) {
                            0 -> "把手机变成电脑副屏"
                            1 -> "观看电脑桌面"
                            else -> "把手机画面投到电脑"
                        },
                        color = c.text,
                        fontSize = 17.sp,
                        fontWeight = FontWeight.SemiBold
                    )
                    Text(
                        when (role) {
                            0 -> "电脑新增一块虚拟显示器，在系统显示设置里自由排列"
                            1 -> "实时观看电脑桌面，支持触摸操作"
                            else -> "手机屏幕实时镜像到 Windows 窗口"
                        },
                        color = c.dim,
                        fontSize = 12.sp,
                        lineHeight = 17.sp
                    )
                }
            }
            Spacer(Modifier.height(18.dp))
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
    val c = LocalFluent.current
    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.fillMaxWidth()) {
        Stat("虚拟屏", "1 个", Modifier.weight(1f))
        Stat("编码", "NVENC", Modifier.weight(1f))
        Stat("延迟", "< 60 ms", Modifier.weight(1f))
        Stat("安全", "TLS 1.3", Modifier.weight(1f))
    }
}

@Composable
private fun Stat(label: String, value: String, modifier: Modifier = Modifier) {
    val c = LocalFluent.current
    Column(
        modifier
            .clip(RoundedCornerShape(14.dp))
            .background(c.subtle)
            .border(1.dp, c.subtleBorder, RoundedCornerShape(14.dp))
            .padding(horizontal = 9.dp, vertical = 9.dp)
    ) {
        Text(label, color = c.faint, fontSize = 9.sp)
        Spacer(Modifier.height(3.dp))
        Text(value, color = c.text, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
    }
}

@Composable
private fun ShortcutRow(onMirror: () -> Unit, onCast: () -> Unit) {
    Row(Modifier.fillMaxWidth()) {
        ShortcutCard(Icons.Rounded.Cast, "镜像电脑", "电脑 → 手机", Modifier.weight(1f), onMirror)
        Spacer(Modifier.width(10.dp))
        ShortcutCard(Icons.Rounded.ScreenShare, "手机投屏", "手机 → 电脑", Modifier.weight(1f), onCast)
    }
}

@Composable
private fun ShortcutCard(icon: ImageVector, title: String, subtitle: String, modifier: Modifier, onClick: () -> Unit) {
    val c = LocalFluent.current
    FluentCard(modifier.clickable(onClick = onClick)) {
        Column(Modifier.padding(16.dp)) {
            Box(
                Modifier
                    .size(32.dp)
                    .clip(RoundedCornerShape(10.dp))
                    .background(c.subtle),
                contentAlignment = Alignment.Center
            ) {
                Icon(icon, contentDescription = null, tint = c.accent, modifier = Modifier.size(18.dp))
            }
            Spacer(Modifier.height(12.dp))
            Text(title, color = c.text, fontSize = 14.sp, fontWeight = FontWeight.SemiBold)
            Spacer(Modifier.height(2.dp))
            Text(subtitle, color = c.dim, fontSize = 11.sp)
        }
    }
}

@Composable
private fun SectionTitle(title: String, caption: String) {
    val c = LocalFluent.current
    Row(verticalAlignment = Alignment.Bottom, modifier = Modifier.fillMaxWidth()) {
        Text(title, color = c.text, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
        Spacer(Modifier.width(8.dp))
        Text(caption, color = c.dim, fontSize = 11.sp)
        Spacer(Modifier.weight(1f))
        Icon(Icons.Rounded.Wifi, contentDescription = null, tint = c.accent, modifier = Modifier.size(15.dp))
    }
}

@Composable
private fun SearchCard() {
    val c = LocalFluent.current
    FluentCard(Modifier.fillMaxWidth()) {
        Row(
            Modifier.padding(horizontal = 16.dp, vertical = 14.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            CircularProgressIndicator(color = c.accent, strokeWidth = 2.dp, modifier = Modifier.size(18.dp))
            Spacer(Modifier.width(12.dp))
            Column {
                Text("正在搜索局域网主机…", color = c.text, fontSize = 13.sp)
                Text("请在电脑上打开 GlassLink 并开启共享或远程控制", color = c.dim, fontSize = 11.sp)
            }
        }
    }
}

@Composable
private fun DeviceRow(name: String, subtitle: String, icon: ImageVector, online: Boolean, onClick: () -> Unit = {}) {
    val c = LocalFluent.current
    FluentCard(Modifier.fillMaxWidth()) {
        Row(
            Modifier
                .fillMaxWidth()
                .clickable(onClick = onClick)
                .padding(horizontal = 14.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Box(
                Modifier
                    .size(36.dp)
                    .clip(RoundedCornerShape(12.dp))
                    .background(c.subtle)
                    .border(1.dp, c.subtleBorder, RoundedCornerShape(12.dp)),
                contentAlignment = Alignment.Center
            ) {
                Icon(icon, contentDescription = null, tint = if (online) c.accent else c.dim, modifier = Modifier.size(19.dp))
            }
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(name, color = c.text, fontSize = 15.sp, fontWeight = FontWeight.Medium)
                Text(subtitle, color = c.dim, fontSize = 11.sp)
            }
            Row(
                Modifier
                    .clip(RoundedCornerShape(99.dp))
                    .background(if (online) c.subtle else Color.Transparent)
                    .border(1.dp, if (online) c.subtleBorder else Color.Transparent, RoundedCornerShape(99.dp))
                    .padding(horizontal = 10.dp, vertical = 6.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    if (online) "连接" else "本机",
                    color = if (online) c.text else c.dim,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Medium
                )
                if (online) {
                    Icon(Icons.Rounded.ChevronRight, contentDescription = null, tint = c.dim, modifier = Modifier.size(16.dp))
                }
            }
        }
    }
}

@Composable
private fun QualityCard() {
    val c = LocalFluent.current
    FluentCard(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Rounded.CheckCircle, contentDescription = null, tint = c.mint, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(8.dp))
                Text("硬件编码可用 · NVIDIA NVENC", color = c.text, fontSize = 13.sp)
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
    val c = LocalFluent.current
    Box(
        Modifier
            .clip(RoundedCornerShape(99.dp))
            .background(c.subtle)
            .border(1.dp, c.subtleBorder, RoundedCornerShape(99.dp))
            .padding(horizontal = 10.dp, vertical = 5.dp)
    ) {
        Text(text, color = c.dim, fontSize = 11.sp)
    }
}

@Composable
private fun BottomBar(
    selected: Int,
    onSelect: (Int) -> Unit,
    modifier: Modifier = Modifier
) {
    val c = LocalFluent.current
    val interaction = remember { MutableInteractionSource() }
    Row(
        modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(24.dp))
            .background(Brush.linearGradient(listOf(c.cardTop, c.cardBottom)))
            .border(1.dp, c.border, RoundedCornerShape(24.dp))
            .clickable(interactionSource = interaction, indication = null) { }
            .padding(horizontal = 8.dp, vertical = 7.dp),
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
    val c = LocalFluent.current
    Column(
        Modifier
            .clip(RoundedCornerShape(16.dp))
            .background(if (active) c.navActive else Color.Transparent)
            .clickable(onClick = onClick)
            .padding(horizontal = 22.dp, vertical = 7.dp),
        horizontalAlignment = Alignment.CenterHorizontally
    ) {
        Icon(icon, contentDescription = label, tint = if (active) c.accent else c.dim, modifier = Modifier.size(20.dp))
        Spacer(Modifier.height(2.dp))
        Text(label, color = if (active) c.text else c.dim, fontSize = 10.sp, textAlign = TextAlign.Center)
    }
}

@Composable
private fun PrimaryButton(
    label: String,
    icon: ImageVector,
    modifier: Modifier = Modifier,
    onClick: () -> Unit
) {
    val c = LocalFluent.current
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
            .clip(RoundedCornerShape(19.dp))
            .background(Brush.linearGradient(listOf(Color(0xFF4B9BFF), Color(0xFF2B66FF), Color(0xFF5847F5))))
            .clickable(interactionSource = interaction, indication = null, onClick = onClick)
            .padding(vertical = 13.dp),
        horizontalArrangement = Arrangement.Center,
        verticalAlignment = Alignment.CenterVertically
    ) {
        Icon(icon, contentDescription = null, tint = c.onAccent, modifier = Modifier.size(18.dp))
        Spacer(Modifier.width(7.dp))
        Text(label, color = c.onAccent, fontSize = 14.sp, fontWeight = FontWeight.SemiBold)
    }
}

@Composable
private fun GhostButton(label: String, onClick: () -> Unit) {
    val c = LocalFluent.current
    Box(
        Modifier
            .clip(RoundedCornerShape(19.dp))
            .background(c.subtle)
            .border(1.dp, c.border, RoundedCornerShape(19.dp))
            .clickable(onClick = onClick)
            .padding(horizontal = 16.dp, vertical = 12.dp)
    ) {
        Text(label, color = c.text, fontSize = 13.sp)
    }
}

@Composable
private fun FluentCard(
    modifier: Modifier = Modifier,
    content: @Composable () -> Unit
) {
    val c = LocalFluent.current
    val shape = RoundedCornerShape(22.dp)
    Box(
        modifier
            .clip(shape)
            .background(Brush.linearGradient(listOf(c.cardTop, c.cardBottom)))
            .border(1.dp, c.border, shape)
    ) {
        content()
    }
}

@Composable
private fun ManualDialog(
    address: String,
    port: String,
    onAddressChange: (String) -> Unit,
    onPortChange: (String) -> Unit,
    onDismiss: () -> Unit,
    onConfirm: () -> Unit
) {
    val c = LocalFluent.current
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = c.dialogBg,
        title = { Text("手动连接", color = c.text, fontSize = 17.sp) },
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
                    value = port,
                    onValueChange = onPortChange,
                    singleLine = true,
                    label = { Text("端口（默认 45833）") },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number)
                )
                Spacer(Modifier.height(8.dp))
                Text("不需要配对码，直接按 IP 连接", color = c.dim, fontSize = 10.sp)
            }
        },
        confirmButton = {
            TextButton(onClick = onConfirm, enabled = address.isNotBlank()) {
                Text("连接", color = c.accent)
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text("取消", color = c.dim)
            }
        }
    )
}
