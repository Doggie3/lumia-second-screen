# Lumia 副屏 · Lumia Second Screen

把 Windows 桌面或单个窗口实时显示到 **Lumia 640（Windows Phone 8.1）** 上，让一台老 Lumia 变成 Windows 的局域网副屏。

项目包含一个 **.NET 9 WinForms 主机** 和一个真正的 **Windows Phone 8.1 Silverlight 原生 App**（Pivot 主菜单、设置、安全区、帮助，进入副屏后自动隐藏状态栏和底部三个虚拟导航键）。手机端也保留了无需安装的 IE11 网页接收端。

> 新增实验性的 **H.264 流畅模式**：主机侧由 FFmpeg/NVENC 实时编码，手机侧由新的 WinRT 8.1 C# App「Lumia 副屏 H.264」用 `MediaStreamSource` 做硬件解码，实测约 30fps。原 Silverlight App 和网页接收端继续保留，用作 MJPEG/窗口来源回退。

![Lumia Second Screen](src/windowsphone-native/Assets/ApplicationIcon.png)

## 功能

- **窗口投射（原有）**：Windows 主屏或单个窗口镜像，自动跟随手机方向（横屏 `1280 × 720`，竖屏 `720 × 1280`）
- **扩展显示器（新增）**：主机端显示来源里可选择一块 `720 × 1280` 的虚拟扩展显示器，把手机当作真正的第二/第三块屏；可把任意 Windows 窗口拖到虚拟屏上显示，原有两个物理屏幕不被重新排列
- 主机端可调帧率上限、JPEG 画质、是否绘制鼠标指针，可停止/启动服务
- 实验性触控回传：把手机上的点按/拖动映射成电脑左键点击/拖动（默认关闭）；每次手势结束自动把鼠标恢复到触摸前的位置
- 手机原生 App：
  - **主页**：连接状态、电脑地址、一键开始副屏
  - **设置**：保存电脑配对地址、启动后自动进入副屏、保持屏幕常亮
  - **安全区**：关闭 / 标准 16 / 宽 32 的屏幕边缘留白
  - **沉浸模式**：进入副屏后隐藏顶部状态栏和底部返回/开始/搜索虚拟导航键；回主菜单自动恢复
  - **帮助**：连接、操作和故障排查
- 配对码 `k=` 保护，无配对码无法取画面或触控；仅面向可信局域网
- 关闭主机窗口只是缩到系统托盘，副屏服务继续运行；可在托盘菜单彻底退出

## 仓库结构

```text
src/host/                  C# .NET 9 WinForms 主机（采集、窗口预览、托盘、HTTP 服务）
resources/virtual-display/ 扩展显示器模式附带的已签名 VDD 驱动、安装脚本及许可证
src/phone/web/             手机网页接收端（内嵌进主机）
src/windowsphone-native/   原生 WP8.1 Silverlight App（C# + XAML + MSBuild 工程）
src/windowsphone-winrt/    新增的 WP8.1 WinRT C# App「Lumia 副屏 H.264」（纯代码 UI + MediaStreamSource）
resources/h264/            主机内置 H.264 流使用的 FFmpeg（NVENC）二进制
scripts/bridge_relay.py    可选的局域网端口转发器
scripts/build-native.ps1   原生 XAP 重建脚本
scripts/build-winrt.ps1    新 WinRT Appx 重建脚本
```

## 下载

GitHub Releases 提供以下构建产物：

- `LumiaSecondScreen-1.4.2-generic.xap`：Silverlight 原生手机 App 通用包（1.4.2.0；默认地址是占位符，安装后在「设置」里粘贴自己的主机地址即可）
- `LumiaSecondScreen-h264-1.4.2.appx`：WinRT 原生手机 App「Lumia 副屏 H.264」（1.4.2.0，四页界面，H.264 硬件解码）
- `LumiaSecondScreen-host-win-x64.zip`：Windows 主机发布包（含 FFmpeg、虚拟显示驱动/DisplayConfig 资源；不含个人配置，首次启动自动生成配对码）
- `SHA256SUMS.txt`：以上文件的 SHA-256 校验值

## 快速开始

### H.264 流畅模式（WinRT App，实验）

- 主机新增令牌保护的 `GET /live.h264?k=…` 路由；手机连接时按当前主屏/扩展屏的屏幕矩形启动 FFmpeg（gdigrab → h264_nvenc → Annex-B H.264）。仅支持屏幕来源，单个窗口来源仍走原来的 MJPEG。
- 安装 `dist\LumiaSecondScreen-h264.appx`（显示名「Lumia 副屏 H.264」）。App 提供和 Silverlight 版对应的四页原生界面（主页 / 设置 / 安全区 / 帮助）。启动后按保存的地址自动进入 H.264 播放；按手机返回键或右上角悬浮「菜单」回到主界面，在「设置」粘贴主机窗口复制的完整地址即可更换配对。
- 手机端用 `StreamSocket` 读取流，增量按 AUD 拆 H.264 访问单元，经内嵌 `MediaStreamSource` + `MediaElement` 解码显示；安全区长宽留白和悬浮菜单按钮与 Silverlight 版一致。手指点按/拖动通过 Pointer 事件转发到主机 `/touch`；主机端隐藏任务栏、光标复位等行为与原来一致。
- 低延迟与长时间稳定：H.264 采集为 28fps（给手机解码留出余量），NVENC GOP=10。手机端样本队列超过 18 帧时**自动重建整个播放器并重连**（等价于自动重进 App），避免 MediaElement 长时间播放后消费变慢、以及旧“清空并等关键帧”软重置造成的时间戳缺口；正常播放时队列保持 0–3 帧。
- 源码在 `src/windowsphone-winrt/`。重新构建：`powershell -ExecutionPolicy Bypass -File .\scripts\build-winrt.ps1`。它用 VS18 MSBuild 编译纯 C# 工程，再调用 Windows 8.1 的 MakePri/MakeAppx；VS18 对旧 WP8.1 清单报的 APPX0501 会被脚本跳过（会检查 exe 是否产出），最终产出 `dist\LumiaSecondScreen-h264.appx`。
- FFmpeg 使用 [Gyan.dev essentials build](https://www.gyan.dev/ffmpeg/builds/)（约 110MB）；分发时请遵守其许可证。由于超过 GitHub 100MB 单文件限制，`resources/h264/ffmpeg.exe` 放在 Release 的主机 zip 中而不提交到 git；从源码构建时请把它从 Release zip 解压回该路径（许可证和 README 已在仓库中）。

### 1. 电脑端（Windows 10/11 x64）

需要 .NET 9 SDK。在仓库根目录执行：

```powershell
dotnet publish .\src\host\LumiaSecondScreen.csproj -c Release -o .\dist\LumiaSecondScreen
.\dist\LumiaSecondScreen\LumiaSecondScreen.exe
```

主机窗口会显示当前手机的配对地址，例如：

```text
http://<电脑局域网IP>:47890/?k=<配对码>
```

首次运行会自动生成随机配对码。如果本机 Python 可用，主机会用 `bridge_relay.py` 监听 `0.0.0.0:47890` 并转发到仅监听回环地址的内核服务；如果找不到 Python，会回退为直接监听 LAN 端口（可能触发一次 Windows 防火墙提示）。手机和电脑需要连接同一个 Wi-Fi。

### 把手机当作扩展显示器（新增）

主机窗口左侧的「显示来源」下拉框包含两类来源，全部在电脑端选择：

1. **原有窗口投射**：「整个屏幕（主显示器）」或任意单个窗口。
2. **扩展显示器**：`扩展显示器 · 720 × 1280（DISPLAYxx）`。

如果没有看到第二项，下拉框会显示「扩展显示器（点此安装虚拟显示驱动）」。选中它并确认后，主机会通过一次 UAC 提示安装随软件附带的、已签名的开源 Virtual Display Driver（VDD，MIT 许可）：

- 新增一块 `720 × 1280 @ 60 Hz` 的虚拟显示器（设备名 `VDD by MTT`）。
- 安装需要管理员权限；安装程序会把 SignPath Foundation 发布者证书加入本机 `TrustedPublisher`，以便 Windows 信任该驱动。
- 本软件**不会自动切换投影模式、改主屏或重排已有屏幕**。驱动安装完成后，如果虚拟屏没有自动出现在桌面上，请在 Windows「设置 → 系统 → 显示」中确认虚拟屏（`VDD by MTT`）被设置为「扩展这些显示器」，再点主机的「刷新」。
- 选中虚拟显示器后，把任意窗口拖到它上面（或在窗口上按 `Win + Shift + 左/右`），手机显示就是这块虚拟屏的完整桌面，而不是把电脑主屏缩小。
- 想只在副屏隐藏任务栏：在 Windows「设置 → 个性化 → 任务栏 → 任务栏行为」关闭「在所有显示器上显示我的任务栏」。主屏任务栏保留，所有非主屏（当前只有虚拟屏）不再显示任务栏。本机已关闭；Windows 不支持只在某一个非主屏上单独隐藏。
- 若觉得虚拟屏里的文字/图标太小：在主机「显示来源」选中虚拟屏后，提示文字右侧会出现 **「缩放 175%」** 按钮。点一下按 100% → 125% → 150% → 175% → 200% 循环。由于 VDD 的 Windows DPI 缩放上限为 100%（改 DPI 不会生效），主机改用**降低虚拟屏分辨率再由采集端放大到 720×1280** 的方式模拟放大：100%=720×1280，125%=576×1024，150%=480×853，175%=411×731，200%=360×640。只改这块虚拟屏的模式，不改主屏或其他物理屏；本机当前为 175%（虚拟屏 411×731，手机输出仍为 720×1280）。
- 实时预览下方会同时显示主机采集 `fps` 和**手机拉取 fps**（统计手机实际收到的帧：`/stream` 每帧或 `/snapshot.jpg` 每次请求），便于区分电脑端采集速度和手机端显示速度。

驱动来自 [VirtualDrivers/Virtual-Display-Driver](https://github.com/VirtualDrivers/Virtual-Display-Driver) `26.12.3`（`MttVDD`）和 [Nefarius Nefcon](https://github.com/nefarius/nefcon) `1.14.0`，两者均为 MIT 许可，许可证与文件哈希见 `resources/virtual-display/`。

虚拟屏驱动一旦安装会一直存在，不会因为切换来源或关闭软件而卸载；主程序启动时会自动启用 VDD 显示器，托盘「彻底退出副屏」时会自动禁用它（驱动仍保留），下次启动自动恢复。关闭窗口只是缩到托盘，VDD 不会关闭；强杀进程或程序崩溃时不会执行退出清理。若 Windows 更新了显卡驱动，可能需要重新安装 VDD。

### 2. 手机端（推荐：原生 App）

在已开发者解锁的 Lumia 上安装 Windows Phone 8.1 的 XAP（可以在 GitHub Releases 下载上述通用包；部署需要 Windows Phone 8.1 SDK 的 `AppDeployCmd.exe /installlaunch ... /targetdevice:de`）。

第一次打开：

1. 点顶部 **设置**；
2. 把电脑主机窗口显示的完整配对地址粘贴到「电脑配对地址」，点 **保存地址**；
3. 回到 **主页**，点 **开始副屏**。

进入副屏后，顶部状态栏和底部的返回/开始/搜索三个虚拟导航键会隐藏。要回到主菜单，可以点右上角悬浮的 **菜单**；或者从屏幕底部向上轻扫唤出导航栏，再按返回键。

> 源码中的默认地址是 `192.168.1.100` / `192.168.1.101` 占位符，不指向真实主机。必须先在 App 的设置里粘贴你自己的主机地址和配对码。

### 3. 浏览器备用方式

不安装 App 时，也可以在 Lumia 的系统浏览器里直接打开主机地址。网页端针对 IE11 做了兼容：使用普通 JPEG 逐帧预加载（双缓冲），不依赖 WebSocket、Fetch、object-fit；MJPEG 连续流在旧 IE 上只取一帧，所以手机实际走 `/snapshot.jpg` 轮询。

## 构建原生 XAP（可选）

需要 Windows Phone 8.1 SDK（含 Visual Studio 2013 时代的工具链）、Windows 8.1 的 `MakePri.exe`，以及 .NET Framework 的 x86 MSBuild。仓库里已带 `LumiaSecondScreen.csproj` 和一个可重复执行的脚本：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build-native.ps1
```

脚本会：

1. 用 `%WINDIR%\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe` 编译 XAML 和程序集，生成原始 XAP；
2. 用 Windows 8.1 SDK 的 `MakePri.exe new` 生成 `resources.pri`；
3. 重新打包成 `dist\LumiaSecondScreen.xap`。

> 直接使用 Visual Studio 2017+/2022 的高版本 MSBuild 可能因现代 Appx 目标要求 Windows 10 平台属性而失败；本工程的 csproj 已针对独立 .NET Framework MSBuild 做了最小兼容处理，并且 native XAP 必须包含 `AppxManifest.xml` 和 `resources.pri` 才能被手机正确注册。

## 已实现方式和限制

- **扩展显示器是新增来源，不是替代原有功能**：不选择「扩展显示器」时，窗口/主屏采集与以前相同。安装虚拟屏驱动前不需要它，原来的窗口投射仍可单独使用。
- **扩展显示器需要 x64 Windows 10/11 与管理员安装权限**：驱动包只包含 x64 版本；安装时会弹 UAC。未安装驱动时「扩展显示器」项会显示为安装入口。虚拟屏固定为 `720 × 1280`（可在 `C:\VirtualDisplayDriver\vdd_settings.xml` 手动改分辨率，需重启驱动/重启后生效）。
- 本软件不会调用全局投影切换或重排已有屏幕；你需要的话可以在 Windows 显示设置里手动把虚拟屏放到已有屏幕的右侧。测试环境为 Windows 11 家庭版 build 26300（Secure Boot 开启），VDD `26.12.3`。
- **画面传输走 Wi-Fi**：USB 线只用于部署和充电，不传输实时画面。
- **手机端默认原生渲染**：原生 App 单连接读取 `/stream` MJPEG 并用 `BitmapImage` 显示；扩展屏来源会把发送帧缩到约 300×534（原窗口/主屏来源仍 720×1280）后由手机放大铺满屏幕。真实 Lumia 640 上实测约 12–16 fps（旧 WebBrowser 逐帧轮询约 3–5 fps）。设置页可关闭「使用原生画面渲染」回退网页接收端。
- **未包含**：音频传输、右键/滚轮/键盘回传、公网访问。请不要把 47890 端口映射到公网。
- 触控回传是实验性功能，仅建议在可信家庭网络临时开启。

## 安全提示

- 配对码和完整地址相当于本机画面与操作入口，请不要提交真实 `config.json`、不要发到公开聊天，也不要把服务暴露到公网。
- 仓库不包含任何个人配置文件；主机首次启动会重新生成配对码。公开源码里手机默认地址为占位符。
- 本项目与 Microsoft / Nokia 无可关联关系；Windows Phone 为微软的商标。
