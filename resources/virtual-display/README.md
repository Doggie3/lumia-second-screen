# 虚拟扩展显示器资源

这个目录随 Lumia 副屏主机一起分发，用来给 Windows 追加一块 720×1280 的虚拟显示器，作为主机「显示来源」里的第二个功能：

- 原有：整个屏幕（主显示器） / 单个窗口
- 新增：扩展显示器（VDD by MTT 虚拟屏）

## 内容

| 文件 | 用途 |
| --- | --- |
| `MttVDD.inf` / `MttVDD.dll` / `MttVDD.cat` | Virtual Display Driver（VDD）26.12.3 x64 已签名驱动 |
| `vdd_settings.xml` | 本项目定制的 VDD 设置：1 块虚拟屏，720×1280 @ 60 Hz |
| `nefconw.exe` | Nefarius Nefcon 1.14.0 x64，用于安装驱动并创建 `Root\MttVDD` 设备节点 |
| `install-virtual-display.ps1` | 带 UAC 自提权的安装脚本：复制到 `C:\VirtualDisplayDriver`、信任签名发布者、安装并绑定驱动 |
| `set-display-scale.ps1` + `DisplayConfig\` | 通过切换虚拟屏分辨率来模拟缩放的脚本与 DisplayConfig 5.2.1 模块（MartinGC94，MIT）；供主机的「缩放」按钮调用 |
| `LICENSE-Virtual-Display-Driver.txt` | VDD 的 MIT 许可证 |
| `LICENSE-Nefcon.txt` | Nefcon 的 MIT 许可证 |

## 来源与版本

- [VirtualDrivers/Virtual-Display-Driver](https://github.com/VirtualDrivers/Virtual-Display-Driver) release `26.12.3`，下载资产 `VirtualDisplayDriver-x64.Driver.Only.zip`
  - `MttVDD.cat` signer: `CN=SignPath Foundation, O=SignPath Foundation, L=Lewes, S=Delaware, C=US`
- [nefarius/nefcon](https://github.com/nefarius/nefcon) release `v1.14.0`（MIT）
  - `nefconw.exe` signer: `CN=Nefarius Software Solutions e.U., O=Nefarius Software Solutions e.U., L=Wels, C=AT`
- [MartinGC94/DisplayConfig](https://github.com/MartinGC94/DisplayConfig) PowerShell Gallery package `5.2.1`（MIT）
  - 用于读取显示器信息并切换虚拟屏分辨率。VDD 的 Windows DPI 缩放在本机被限制为 100%（`GetDpiForMonitor` 仍是 96 DPI），所以不用 `Set-DisplayScale` 来做放大。

两者的许可证全文见同目录的 `LICENSE-*.txt`。

## 安装流程（主机自动完成，无需手动运行）

在主机窗口「显示来源」里选择「② 扩展显示器（点此安装虚拟显示驱动）」并确认后，`VirtualDisplayInstaller.cs` 会运行本目录的 `install-virtual-display.ps1`：

1. 由脚本请求管理员权限（UAC）。
2. 复制 `MttVDD.*` 与 `vdd_settings.xml` 到 `C:\VirtualDisplayDriver\`。
3. 从驱动目录的 `MttVDD.cat` 读取 SignPath Foundation 签名证书，若本机 `LocalMachine\TrustedPublisher` 还没有它，则导入一次。
4. 用 `nefconw.exe --install-driver` 注册驱动包；如设备节点不存在，用 `--create-device-node` 创建 `Root\MttVDD`；再绑定驱动并等待设备状态变为 `OK`。
5. 主机侧等待新的 720×1280 屏幕出现。主机不会调用 `DisplaySwitch` 或自动切换投影模式、改主屏或重排显示器；如果虚拟屏没有自动出现在桌面上，主机提示用户到 Windows 显示设置把 `VDD by MTT` 设为「扩展这些显示器」后刷新。

## 调整扩展屏缩放

选中虚拟屏时，主机「显示来源」右侧会出现「缩放 xxx%」按钮。点击会循环 100 → 125 → 150 → 175 → 200，并调用 `set-display-scale.ps1`。脚本用 DisplayConfig 的 `Set-DisplayResolution` 把虚拟屏切到更小的真实分辨率（100%=720×1280、125%=576×1024、150%=480×853、175%=411×731、200%=360×640），主机的 `CaptureEngine` 再把它放大回 `720×1280` 输出给手机。这样不依赖 Windows 设置里对 `VDD by MTT` 不可用的缩放下拉框，也不会改动主显示器或其他物理屏。

需要的五种模式写在 `vdd_settings.xml`；更新该文件后需重启 VDD 设备（`pnputil /restart-device ROOT\DISPLAY\0001`）才会重新加载。选择由主机 `DisplayScale` 持久化；安装/重装时会重新应用。当前本机选择 175%（虚拟屏 411×731）。

脚本不会卸载或改动其他显示器、分辨率或驱动。驱动安装后即使在主机里切换回窗口来源也会保留，方便重复切换。

## 卸载（手动）

如果不想要虚拟显示器，可用管理员 PowerShell 执行：

```powershell
# 移除虚拟设备并删除驱动包（设备实例可能因 Windows 版本而异，用 pnputil 查询实际值）
pnputil /enum-devices /class Display
nefconw.exe --remove-device-node --hardware-id 'Root\MttVDD' --class-guid '{4d36e968-e325-11ce-bfc1-08002be10318}'
pnputil /delete-driver oemXX.inf /uninstall /force
```

其中 `oemXX.inf` 从 `pnputil /enum-drivers` 里查找 Original Name 为 `mttvdd.inf` 的那一项。然后可以删除 `C:\VirtualDisplayDriver\`。如果不确定，先在 Windows「设备管理器 → 显示适配器 → Virtual Display Driver」右键禁用即可。

## 文件哈希（SHA-256）

- `MttVDD.dll`：`B0E39E6EA01171F1DCA7B047D09100400F40883CE6A4FE1B37EB80AC095D7828`
- `nefconw.exe`：`4AB5D41AF3422833316BCB323BDF53F16C3C37891929D2AC8B78E99136A95AF5`

`MttVDD.cat` 与 `MttVDD.dll` 的 Authenticode 状态在本次构建时为 Valid；签名主体为 SignPath Foundation。驱动与工具文件不做修改。
