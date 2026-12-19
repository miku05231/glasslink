# GlassLink · Windows + Android 局域网投屏 / 副屏

GlassLink 把手机或另一台 Windows 笔记本变成电脑的**真正的扩展显示器**，也可以把电脑画面镜像到手机。全部走局域网，不经过云端。

- Windows 主机：新增一块虚拟显示器（优先使用随包附带的开源 Virtual Display Driver，未安装时回退 Parsec Virtual Display Adapter），系统「显示设置」里可自由排列位置、分辨率、方向。
- 手机接收：全屏显示扩展桌面，单指点击/拖动、双指滚动直接操作电脑鼠标。
- Windows 笔记本接收：窗口或全屏显示扩展桌面，鼠标/键盘回传。
- 手机画面投到电脑：手机整屏镜像到 Windows 窗口，高帧率档位可到 120/144fps（观看模式）。
- 同一局域网按设备 ID 识别并直连，无需输入配对码；设备列表按电脑 / 手机显示图标。
- 支持系统声音传输、多显示器切换、60 / 120 / 144 / 240 Hz 串流档位，以及浅色 / 深色主题。
- 按需虚拟屏：点「添加虚拟显示器」只开启等待连接，有设备连上才创建虚拟屏并开始串流，最后一个连接断开后自动释放（空闲时不占显卡、不多出一块屏）。
- 应用内更新：设置 → 关于中检查新版本，下载安装包并校验后静默安装、自动重启。
- 接收端默认「填满」屏幕，不留黑边；Windows 接收窗口会按视频比例自动调整大小。

## 当前状态（已实测）

| 功能 | 状态 | 验证方式 |
|---|---|---|
| Windows 主机 + 虚拟显示器 | 已完成 | 虚拟屏出现在显示设置；支持 60/120/144/240Hz 档位 |
| 安卓接收（Wi-Fi 自动发现 + 设备 ID 直连） | 已完成 | Android 15 真机，实时 1080p，触摸回传成功 |
| Windows 客户端（笔记本副屏） | 已完成 | 一台 Windows 11 笔记本通过局域网连接，43–48 fps，1080p 桌面 |
| 输入回传 | 已完成 | 接收端指针注入到虚拟屏中心，手机触摸切换窗口成功 |
| 高刷新（60/120/144/240） | 已完成 | 1080p 主机编码 118–120fps；2560×1440@120 目标主机 91–102fps |
| 无黑边显示 | 已完成 | 安卓默认填满；Windows 窗口按视频比例自适应 |
| 手机 → 电脑投屏 | 已完成 | 整屏镜像，约 120fps，电脑窗口接收 |

实测环境：Windows 11、NVIDIA 显卡（NVENC）、虚拟显示驱动，以及一台 Android 15 手机和一台通过局域网连接的 Windows 11 笔记本。

## 下载

- **Windows 安装包（推荐）**：[GlassLinkSetup-0.1.6.exe](../../releases/latest/download/GlassLinkSetup-0.1.6.exe) — 双击即装，免管理员
- Windows 免安装包：[GlassLink-win-x64.zip](../../releases/latest/download/GlassLink-win-x64.zip)
- Android APK（debug 签名）：[GlassLink-android-debug.apk](../../releases/latest/download/GlassLink-android-debug.apk)

### Windows 安装包说明

- 每用户安装，默认装到 `%LOCALAPPDATA%\Programs\GlassLink`，**不需要管理员权限**；安装向导的「选择安装位置」页可改到任意有写权限的文件夹（例如 `D:\Apps\GlassLink`）。
- 自动创建开始菜单项和桌面快捷方式，在「设置 → 应用」里可直接卸载。
- 卸载只删除程序目录与注册表项，已保存的配对记录保留。
- 安装包未做代码签名，首次运行 Windows SmartScreen 会提示「未知发布者」，点「更多信息 → 仍要运行」即可。
- 安装包附带开源的 Virtual Display Driver（MIT，官方签名驱动包）；首次添加虚拟显示器时会提示一键安装驱动（需要管理员授权）。未安装时回退检测本机已装的 Parsec Virtual Display Adapter，不捆绑 Parsec 驱动。

## 运行要求

- Windows 10/11 x64。
- 虚拟显示器需要 **Virtual Display Driver**（随应用附带，首次使用时提示安装）或自备 **Parsec Virtual Display Adapter**。
- 同一局域网，允许入站 TCP `45833` 与 UDP `45832`。
- 安卓 12+（用于接收端；真实背景模糊需要 API 31+）。
- Windows 客户端必须运行在**已登录的交互桌面**里；通过 SSH 服务直接启动 WinUI 会失败。

## 使用

### 1. 电脑作为主机

1. 打开 `GlassLink.App.exe`。
2. 点击「添加虚拟显示器」。如未安装驱动会提示安装随包附带的 Virtual Display Driver，确认后 Windows 会多出一块虚拟显示器。
3. 打开「显示设置」，把新显示器拖到合适位置，选择分辨率/方向。
4. 点「镜像本机屏幕」或「添加虚拟显示器」后电脑开始广播，首页会显示本机设备名与设备 ID（`GL-XXXX-XXXX`）；手机端「附近的设备」和其他电脑的「我的设备」才能发现本机并点击连接。

### 2. 手机当副屏

1. 手机与电脑连同一 Wi-Fi。
2. 打开 GlassLink，选择「扩展屏」。
3. 在「附近的设备」点电脑设备行即可直接连接（不再需要配对码）。
4. 手机全屏显示扩展桌面；点击「眼睛」按钮可呼出 HUD，单指操作、双指滚动。

### 3. 笔记本当副屏

方式 A（界面）：在笔记本上打开 GlassLink → 在「我的设备」点主机，或在「连接其他设备」填主机 IP（端口可选）→ 连接。

方式 B（命令行，适合做全屏副屏）：

```powershell
GlassLink.App.exe --connect <电脑IP> [端口]
```

进入接收窗口后点「全屏」，把窗口放到笔记本屏幕上即可。

主机端「串流帧率」可选 **60 / 120 / 144 / 240 Hz**，镜像屏幕与自动监听都按所选帧率运行；码率随档位提高（120Hz 约 35 Mbps、144Hz 约 42 Mbps、240Hz 约 60 Mbps）。

### 4. 手机画面投到电脑

1. 手机上打开 GlassLink →「投屏」→「开始投屏」，授予录屏权限。
2. 手机界面显示 `IP:45833` 和设备 ID，并会在局域网广播自己；Windows 端「我的设备」里会以手机图标列出，点击即可连接。
3. 也可以手动在「连接其他设备」填手机 IP（端口 45833），或命令行：

```powershell
GlassLink.App.exe --connect <手机IP> [端口]
```

4. 电脑窗口显示手机整屏画面（竖屏，约 120fps）。目前是观看模式，暂不支持从电脑反向操作手机。

## 构建

### Windows

依赖：

- .NET 8 SDK（`dotnet` 在 PATH 中，或通过 `DOTNET_ROOT` 指定）
- FFmpeg 8.1 shared 运行库（`runtime/ffmpeg`，来自 BtbN 的 win64-gpl-shared 构建）
- 首次构建会从 NuGet 还原 Windows App SDK 1.6、Vortice、FFmpeg.AutoGen；FFmpeg 运行库需先下载到 `runtime/ffmpeg`

```powershell
dotnet build src\windows\GlassLink.App\GlassLink.App.csproj -c Debug -p:Platform=x64
.\tools\publish-win.ps1
```

发布产物在 `dist\win-x64`，并生成 `dist\GlassLink-win-x64.zip`（自包含，目标机无需安装 .NET）。发布目标会一并带上 `ffmpeg\*.dll`、`resources.pri` 与 `*.xbf`。

### Android

依赖 JDK 21、Android SDK（platform 35 / build-tools 35）、Gradle 8.9。

```powershell
cd src\android
$env:JAVA_HOME = "C:\Program Files\Java\jdk-21"
$env:ANDROID_HOME = "<Android SDK 路径>"
.\gradlew assembleDebug
```

APK：`src\android\app\build\outputs\apk\debug\app-debug.apk`。

## 架构

```
Windows 主机
  WGC/ddagrab 采集虚拟显示器
    → NVENC H.264（CBR、无 B 帧、低延迟）
    → TLS 1.3 + 自定义帧协议（TCP 45833）
    → 客户端解码（FFmpeg 软件 H.264）
    → D3D11 交换链 1:1 呈现

虚拟显示器
  Virtual Display Driver 命名管道：SETDISPLAYCOUNT / 配置文件
  Parsec VDD IOCTL（回退）：添加 / 移除 / 80ms 心跳
  ChangeDisplaySettingsEx 设置分辨率

输入
  客户端发送归一化指针/滚轮/按键
  主机 SendInput（绝对坐标 + VIRTUALDESK）注入到虚拟屏矩形

发现
  UDP 45832 广播（设备 ID + 设备类型）；TLS 握手交换 hello/welcome，凭设备 ID 识别，无配对码
```

Android 接收端使用 MediaCodec 硬解到 SurfaceView/TextureView，触摸事件按视频显示区域归一化后回传。

## 已知限制

- 手机 → 电脑投屏目前是观看模式，无反向触摸/键盘控制。
- 144Hz 档在 120Hz 手机上会按 120Hz 呈现；静态桌面帧率会降到约 90fps，动态画面才能跑满。
- 「填满」会轻微裁掉画面边缘；需要看到完整桌面时可在 HUD 切到「适应」。
- 无剪贴板、文件传输；声音通过 Opus 传输（延迟约 150–190ms，链路繁忙时会丢个别音频包）。
- 虚拟显示器优先使用随包附带的 Virtual Display Driver（MIT）；未安装时回退 Parsec Virtual Display Adapter。卸载应用不会自动移除已安装的 VDD 驱动。
- TCP 传输在 Wi-Fi 丢包严重时可能卡顿；后续可换 SRT/QUIC。
- TLS 使用自签名证书，未做证书固定；握手无口令，同一局域网内能连到 45833 端口的设备都可见并可操作主机屏幕（仅在可信局域网使用）。
- 目前只支持一块虚拟显示器；Parsec VDD 本身支持多块。
- Windows 客户端窗口需要交互桌面；SSH 服务会话中 WinUI 无法创建窗口。

## 目录

```
src/windows/GlassLink.App      WinUI 3 界面、接收窗口、D3D11 呈现
src/windows/GlassLink.Core     采集/编码/解码、协议、TLS、发现、VDD、输入
src/windows/GlassLink.HostTest 无界面主机（调试用）
src/windows/GlassLink.MediaTest / NetTest / VddTest  分项验证工具
src/android                    Kotlin + Compose 接收端
shared/design/tokens.json      两端共用的液态玻璃设计令牌
runtime/ffmpeg                 FFmpeg 8.1 运行库
tools/publish-win.ps1          Windows 发布脚本
dist/                          构建产物
```
