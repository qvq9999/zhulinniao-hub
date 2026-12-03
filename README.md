# 竹林鸟朱雀 Hub（zhulinniao-hub）

竹林鸟朱雀 ZG3 / CM002X1 原版驱动面板（C-Media Xear 方案）的**现代化重构版**，只重做界面，功能的读写口径与原版 1:1 对齐。

> 当前实现：原生 WPF（.NET Framework 4.8，`csc.exe` 零第三方依赖编译），单进程，约 130 KB。
> 早期 Tauri v2（Rust + React）版本已归档到 [`legacy/tauri-app/`](./legacy/tauri-app)，仅作历史参考。

## 功能

- **概览**：设备卡（名称 / 驱动版本 / 端点格式 / 设备 ID）、12 组 EQ 快捷选择、播放音量、麦克风音量与静音、设备信息。
- **音效**：6 项耳机音效开关，直接写 C-Media APO 属性存储。
- **均衡器**：10 段竖推子（30 Hz — 16 kHz，±20 dB，1 dB 步进），12 组官方预设（数据取自官方 `UI/Configs/EQPreset.json`），顶部一键**开启 / 关闭均衡器**；自定义曲线可保存多条，并支持**改名、删除**。概览页的预设胶囊与本页共用同一份数据，任一处切换都会同步。
- **麦克风**：输入音量、降噪 / 回声消除开关。
- **设置**：设备信息、开机自启动、关于（版本、设置文件路径、项目地址、检查更新）。
- **窗口**：任意空白处按住即可拖动（不再局限于顶栏）；四边与四角可拖动缩放，最小 980×660。
- **托盘**：最小化收进托盘，单击托盘图标恢复窗口；重复启动 exe 只会唤起已运行的实例。
- **在线更新**：每次启动自动检查新版本；更新时先在多个 GitHub 镜像间测速，用最快通道**后台静默下载**（关掉弹窗也继续，顶栏胶囊显示进度与速度），下好后再提示安装。

## 目录结构

```
.
├── app/                  # 当前实现：WPF 源码（src/ + assets/ + build.ps1）
├── setup/                # 安装器：nsis/ 为 NSIS 脚本（默认），Setup.cs 为早期 csc 单文件安装器
├── driver/               # 耳机驱动：base / apo / ext（安装器会注册并重启设备）
├── legacy/tauri-app/     # 早期 Tauri v2 实现（归档）
├── prototype/            # 早期纯 HTML 原型
├── design/               # Design Token 与页面规格
├── docs/                 # ADR、命令契约、通道全景图、原版对齐规格
├── 功能对照表.md
├── 完整制作步骤.md
├── repair-apo.ps1        # 修复音效（重新注册 APO）
└── 修复音效.cmd
```

## 构建

需要 Windows 自带的 .NET Framework 4.8（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`），无需安装 SDK。

```powershell
# 编译主程序 -> app\bin\ZhubHub.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\app\build.ps1

# 打包 NSIS 安装器 -> dist\ZhubHub-Setup.exe（会先编译主程序）
powershell -NoProfile -ExecutionPolicy Bypass -File .\setup\build-nsis.ps1

# 早期 csc 单文件安装器（备用）
# powershell -NoProfile -ExecutionPolicy Bypass -File .\setup\build-setup.ps1
```

NSIS 安装器默认装到 `C:\Program Files\ZhubHub`，**安装向导里可以自定义安装目录**（会记住上次选择）；安装时用 `pnputil` 安装 / 更新驱动、注册 APO、重启耳机设备，并创建桌面与开始菜单快捷方式，注册标准卸载项（设置 → 应用 里可卸载）。

## 调试参数

`ZhubHub.exe --page 0..4`（概览 / 音效 / 均衡器 / 麦克风 / 设置）、`--shot <png>`、`--exitdlg <png>`、`--traytest <txt>`、`--clicktest min|close <txt>`、`--selftest <txt>`、`--updatetest <txt>`、`--updatedl <txt>`、`--updshot <png>`、`--upddlshot <png>`。

## 说明

- 只对本设备（`VID_0D8C&PID_0334`）实际开放的通道做界面，原版未开放的空间音频、LED 等页面不造假界面。
- 所有音效、EQ 参数写在驱动自带的 APO 属性存储里，与官方面板共用同一份配置。
- 本项目为非官方重构，与竹林鸟官方无隶属关系。
