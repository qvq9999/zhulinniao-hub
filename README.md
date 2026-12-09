# 竹林鸟朱雀 Hub（ZhubHub）

竹林鸟朱雀 ZG3 / C-Media CM002X1 原版驱动面板（Xear 方案）的**开源第三方重构版**：只重做界面与交互，音效 / 均衡器 / 麦克风的读写口径与原版对齐，参数经原版 `CmXearSDK` 下发给驱动自带的 APO，与官方面板共用同一份配置。

> 当前实现：**原生 WPF**（.NET Framework 4.8，系统 `csc.exe` 零第三方依赖编译），单进程，约 220 KB。
> 最新版本 **v2.0.6**；Release 版本线为 `… → v2.0.4 → v2.0.5 → v2.0.6（最新）`。
> 本项目为非官方重构，与竹林鸟官方无隶属关系。

## 更新日志

**v2.0.6**

- 音效 / 均衡器 / 麦克风参数改为经原版 `CmXearSDK.dll` 下发，**点一下开关即生效**（此前只写端点注册表，APO 不重读参数，表现为“点了没反应”）。
- 新增 `XearSdk` 封装层：初始化 → 激活许可证 → 按 `VID_0D8C / PID_0334` + `DataFlow` 定位播放 / 录音端点 → 下发属性；端点重枚举时自动重找。
- 自检新增 `sdk_init` / `sdk_write` / `fx_all_switches`，9 个音效开关全链路（写入 → 回读确认 → 复原）纳入验证，共 14 项。
- 打包统一为 NSIS，仓库不再携带 SDK 二进制（构建时按顺序从本地目录取，见下文）。
- 修复 `build.ps1` / `build-nsis.ps1` 的 UTF-8 BOM 与中文路径问题，`installer.nsi` 编译前自动补 BOM。

**v2.0.5**

- 蓝牙 / 2.4G 连接识别与新概览页。

## 功能

- **概览**：设备卡（名称 / 连接方式 / 驱动版本 / 端点格式 / 设备 ID / 电量）、EQ 预设快捷选择、**音效快捷开关**（6 个音效各一个按钮，点一下开、再点关）、播放音量，以及右上角麦克风卡里的**音量 / 静音 / 实时语音波纹**（电平与 dB 峰值，持续无输入会提示检查开关）。
- **三种连接方式**：自动识别耳机当前走 **2.4G 接收器 / 蓝牙**（2.4G 在系统里就是一个 USB 音频设备，软件按 USB 通路接入）。蓝牙下仍然可以调**播放音量、静音、麦克风音量**，并在概览与设置页显示**耳机电量**（读 Windows 的蓝牙电量属性，和系统设置里显示的是同一个值）。
- **蓝牙模式说明**：音效 / 均衡器依赖 C-Media 的电脑端 APO，蓝牙链路用不上，这两页在蓝牙下会换成说明卡，接回 USB 或 2.4G 自动恢复。蓝牙下麦克风默认不常开——持续占用麦克风会把耳机从 A2DP 立体声切到免提单声道，需要时点概览页麦克风卡里的小标签手动检测。
- **音效**：6 项耳机音效（7.1 环绕、音频明亮化、动态低频、智能音量、人声清晰化、环绕扩增），含模式 / 等级 / 频段等子参数；参数经原版 SDK 实时下发，**点一下即生效**，不重启音频服务、不打断其它程序的声音。
- **均衡器**：10 段竖推子（30 Hz — 16 kHz，±20 dB），官方预设 + 多条自定义曲线（可**保存 / 改名 / 删除**），顶部醒目的**开启 / 关闭**开关；与概览页预设共用同一份数据。
- **麦克风**：输入音量、麦克风降噪（强度可调）、Xear 魔幻音效（怪兽 / 卡通 / 男生 / 女生）。
- **修复音效**：软件内**可视化进度页**（当前步骤 + 进度条 + 实时日志），不再弹出外置终端；驱动 / 音效通道 / 活动端点均就绪时**健康早退**，不重装驱动、不重启设备、不影响其它程序声音。
- **设置**：开机自启动、**下载镜像管理**、关于（版本 / 设置文件路径 / 项目地址）、检查更新。
- **下载镜像**：自动测速 / 手动指定 / 自定义三种模式；手动可切换内置镜像或直连，自定义可填任意前缀镜像；**一键测速**横向对比并标出最快；手动 / 自定义模式下载**不再先测速**，直接用所选源。
- **在线更新**：每次启动自动检查新版本；多镜像测速选最快（自动模式）或直接用所选源（手动 / 自定义），**后台静默下载**（关弹窗也继续），更新弹窗内实时显示进度与速度，下好一键安装；新版启动时自动清理下载残留；**用户设置完整保留**。
- **窗口 / 托盘**：任意空白处按住拖动，四边四角缩放；最小化收进托盘，单击恢复；重复启动只唤起已运行实例。

## 目录结构

```
.
├── app/                  # WPF 源码（src/ + pages/ + assets/ + build.ps1）
├── app/vendor/sdk/       # 原版 SDK 放置处（CmXearSDK.dll + CEB122D4.crt，不入库）
├── setup/                # 安装器：nsis/installer.nsi + build-nsis.ps1（唯一打包方式）
├── driver/               # 耳机驱动：base / apo / ext（首次安装时注册）
├── repair-apo.ps1        # 修复音效脚本（安装器 / 命令行备用）
├── 修复音效.cmd / 一键修复音效.cmd
└── README.md
```

## 构建

只需 Windows 自带的 .NET Framework 4.8（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`），无需安装 SDK。

```powershell
# 编译主程序 -> app\bin\ZhubHub.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\app\build.ps1

# 打包 NSIS 安装器 -> dist\ZhubHub-Setup.exe（会先编译主程序）
powershell -NoProfile -ExecutionPolicy Bypass -File .\setup\build-nsis.ps1
```

NSIS 安装器**支持自定义安装目录**（记住上次选择）；安装前先原生检测音效通道，已就绪则**跳过驱动安装、不重启设备**，仅首次安装或缺失时才用 `pnputil` 注册驱动；未变更的驱动文件跳过重拷以加快更新。创建桌面 / 开始菜单快捷方式与标准卸载项；卸载保留 `%APPDATA%\ZhubHub` 里的用户设置。

## 生效机制说明

音效开关 / EQ 的参数通过**原版 SDK（`CmXearSDK.dll`）**下发，与官方 XearONE 走的是同一条路：点一下即生效，不重启音频服务、不打断其它程序的声音。

- 只往端点 `FxProperties` 写注册表是**不会**生效的：APO 不会重新读参数，之前「点了没反应」就是这个原因。
- SDK 初始化顺序：`CmXearInit` → `CmActivateLicense(B46429AE-6FA2-47AB-9749-64887CCAB0AA)` → 按 `USBVendorID=0D8C / USBProductID=0x0334` + `DataFlow`（1=播放、2=录音）找到耳机端点 → `CmSetProperty(端点UID, 属性名, 值)`。
- 随包必须带两个文件，且与 `ZhubHub.exe` 同目录：`CmXearSDK.dll` 与许可证证书 `CEB122D4.crt`（缺证书时 `CmActivateLicense` 返回 2 LicenseError，所有属性读写都会被拒）。
- 这两个文件是 C-Media 原厂文件，仓库不存二进制。`app\build.ps1` 会按顺序查找并拷到 `app\bin\`：① `app\vendor\sdk\`；② 环境变量 `ZHUB_XEAR_SRC` 指向的原版 UI 目录；③ 原版默认目录 `D:\ZHUAUDIO HUB (CM002X1)\UI`。手动放置：把原版 `UI\CmXearSDK.dll` 与 `UI\CEB122D4.crt` 复制到 `app\vendor\sdk\`。
- 补充说明：`cmjokkoo.dll` / `cmhidra.dll` 那条 HID 通道不适用本机型（`CmGetDevice` 取不到设备），走的是 `CmXearSDK` 的 APO 属性通道。
- SDK 不可用时自动退回「直接写注册表」（能保存，但不会即时生效）；`FxStore.RestartEndpointDevice()` 保留为极端情况下的兜底手段。

## 调试参数

`ZhubHub.exe --page 0..4`（概览 / 音效 / 均衡器 / 麦克风 / 设置）、`--shot <png>`、`--exitdlg <png>`、`--traytest <txt>`、`--clicktest min|close <txt>`、`--selftest <txt>`、`--updatetest <txt>`、`--updatedl <txt>`、`--updshot <png>`、`--upddlshot <png>`、`--repaircheck <flag>`、`--repair <drv> <log>`、`--repairchild <drv> <log>`。

## 说明

- 只对本设备实际开放的通道做界面，原版未开放的空间音频、LED 等不造假界面。
- 设备识别按**硬件 ID**（2.4G 接收器 `VID_0D8C&PID_0334`、蓝牙侧耳机端 VID/PID）判定，不绑定某一只耳机的序列号或蓝牙地址：同款的其它机器装上去一样能识别；用户改过设备名时也认，实在认不出才退回名字关键字和 C-Media 芯片兜底。
- 音效 / EQ / 麦克风参数与官方面板共用同一份 APO 配置。
- 更新下载默认走 GitHub 加速镜像，可在设置中手动切换或自定义。
- 安装包内置的 `CmXearSDK.dll` / `CEB122D4.crt` 版权归 C-Media / 竹林鸟所有，仅用于本机设备的驱动功能，仓库不再分发这两个二进制文件。
