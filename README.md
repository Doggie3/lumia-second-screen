# Lumia 副屏 · Lumia Second Screen

把 Windows 桌面或单个窗口实时显示到 **Lumia 640（Windows Phone 8.1）** 上，让一台老 Lumia 变成 Windows 的局域网副屏。

项目包含一个 **.NET 9 WinForms 主机** 和一个真正的 **Windows Phone 8.1 Silverlight 原生 App**（Pivot 主菜单、设置、安全区、帮助，进入副屏后自动隐藏状态栏和底部三个虚拟导航键）。手机端也保留了无需安装的 IE11 网页接收端。

![Lumia Second Screen](src/windowsphone-native/Assets/ApplicationIcon.png)

## 功能

- Windows 整屏或单个窗口镜像，自动跟随手机方向（横屏 `1280 × 720`，竖屏 `720 × 1280`）
- 主机端可调帧率上限、JPEG 画质、是否绘制鼠标指针，可停止/启动服务
- 实验性触控回传：把手机上的点按/拖动映射成电脑左键点击/拖动（默认关闭）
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
src/phone/web/             手机网页接收端（内嵌进主机）
src/windowsphone-native/   原生 WP8.1 Silverlight App（C# + XAML + MSBuild 工程）
scripts/bridge_relay.py    可选的局域网端口转发器
scripts/build-native.ps1   原生 XAP 重建脚本
```

## 下载

GitHub Releases 提供两个构建产物：

- `LumiaSecondScreen-1.2.0-generic.xap`：原生手机 App 通用包（默认地址是占位符，安装后在「设置」里粘贴自己的主机地址即可）
- `LumiaSecondScreen-host-win-x64.zip`：Windows 主机发布包（不含个人配置，首次启动自动生成配对码）

## 快速开始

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

- **不是驱动级扩展桌面**：本方案是整屏或单窗口镜像，没有安装虚拟显示驱动，所以 Windows「显示设置」里不会多出一块扩展显示器。
- **画面传输走 Wi-Fi**：USB 线只用于部署和充电，不传输实时画面。
- **性能取决于 Lumia 640 的旧 IE 引擎**：720p 画质下实际帧率有限；降低主机端 JPEG 质量或改抓单个小窗口会明显更流畅。
- **未包含**：音频传输、右键/滚轮/键盘回传、公网访问。请不要把 47890 端口映射到公网。
- 触控回传是实验性功能，仅建议在可信家庭网络临时开启。

## 安全提示

- 配对码和完整地址相当于本机画面与操作入口，请不要提交真实 `config.json`、不要发到公开聊天，也不要把服务暴露到公网。
- 仓库不包含任何个人配置文件；主机首次启动会重新生成配对码。公开源码里手机默认地址为占位符。
- 本项目与 Microsoft / Nokia 无可关联关系；Windows Phone 为微软的商标。
