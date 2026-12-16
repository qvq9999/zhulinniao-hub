# 竹林鸟朱雀 Hub（ZhubHub）

**竹林鸟朱雀 ZG3 耳机的非官方第三方驱动面板**：功能与原版 `ZHUAUDIO HUB (CM002X1)` 对齐，界面重做成极简玻璃质感。音效 / 均衡器 / 麦克风参数经原版 `CmXearSDK` 下发给驱动自带 APO，**点一下即生效**，与官方面板共用同一份配置。

![版本](https://img.shields.io/badge/版本-2.0.10-D83A2E) ![平台](https://img.shields.io/badge/平台-Windows%2010%2F11-5B636B) ![运行时](https://img.shields.io/badge/运行时-.NET%20Framework%204.8-512BD4) ![安装器](https://img.shields.io/badge/安装器-NSIS-2E9E6E)

下载：[GitHub Release](https://github.com/qvq9999/zhulinniao-hub/releases/latest) ｜ [Gitee Release（国内快）](https://gitee.com/qvq9999/zhulinniao-hub/releases/latest)

> 原生 WPF 单进程，系统自带 `csc.exe` 零第三方依赖编译。本项目为非官方重构，与竹林鸟官方无隶属关系。

## 界面预览

侧栏六页，同一套玻璃主题、同一套线稿图标。

**概览**：设备状态、均衡器预设卡片（可管理 / 可拖动换序）、音效快捷开关、麦克风实时波纹。

![概览页](docs/screenshots/overview.png)

**音效**：6 项 Xear 耳机音效，模式与等级参数展开在卡内，滑杆拖动即写入驱动。

![音效页](docs/screenshots/fx.png)

**均衡器**：10 段竖推子 + 官方预设 / 我的曲线，底部「游戏自动均衡」按前台游戏自动切换曲线。

![均衡器页](docs/screenshots/eq.png)

**麦克风**：输入音量、降噪强度、Xear 魔幻音效。

![麦克风页](docs/screenshots/mic.png)

**设置**：设备与驱动信息、开机自启、关闭按钮行为、下载节点、检查更新。

![设置页](docs/screenshots/settings.png)

**反馈**：免登录提交问题与建议，作者回复会显示在这里；右侧是作者登录入口。

![反馈页](docs/screenshots/feedback.png)

## 功能一览

### 概览

- 设备卡：名称、**2.4G / 蓝牙自动识别**、驱动版本、端点格式、设备 ID；蓝牙下显示**耳机电量**（与系统设置同源）。
- 均衡器预设卡：官方 12 预设 + 自定义曲线快捷切换，带总开关；**管理模式**可移除、添加未显示预设 / 我的曲线、导入 `.json`，上限 12 张、至少留 1 张，布局持久化。
- **拖动换序**：拖动时被拖卡片放大浮起、跟着鼠标走，其余卡片被平滑挤开让位，松手吸附回格子；每张卡左上角有拖拽把手。全程不重建卡片，不会再出现重复图标。
- 6 个音效快捷开关（点一下开、再点关）、播放音量滑杆。
- 麦克风卡：音量 / 静音 / **实时语音波纹**与 dB 峰值；持续无输入会提示检查开关。

### 音效与均衡器

- 6 项耳机音效：7.1 环绕、音频明亮化、动态低频、智能音量、人声清晰化、环绕扩增，含模式 / 等级 / 频段子参数；经原版 SDK 实时下发，不重启音频服务、不打断其它程序声音。
- 10 段图形均衡（31 Hz — 16 kHz，±20 dB）竖推子；官方预设 + 多条自定义曲线，可保存 / 改名 / 删除 / 导入导出。
- **游戏自动均衡**（均衡器页底部卡片）：绑定游戏进程 → 曲线后，前台命中自动切换（连续 3 秒防抖），退出或切走超 10 秒自动恢复；切换期间手动改 EQ 视为接管。前台识别三级回退，**管理员 / 反作弊保护进程也能识别**；卡内实时显示当前前台进程，切换时概览与均衡器双页高亮同步 + 玻璃 Toast 提示；托盘驻留时同样工作。

### 麦克风

- 输入音量、麦克风降噪（强度可调）、Xear 魔幻音效（怪兽 / 卡通 / 男生 / 女生）。

### 配置广场

- 社区均衡器曲线浏览 / 搜索 / 标签筛选 / 迷你曲线预览，一键「添加到我的曲线」或「直接应用」；本地 `.json` 导入导出。
- **零服务器**：公共仓库 [`zhulinniao-hub-presets`](https://github.com/qvq9999/zhulinniao-hub-presets) 即数据库；每次打开后台拉最新索引，断网才回退本地缓存；上传经浏览器预填 GitHub Issue（你自己的账号），仓库 Action 自动校验收录，约 1 分钟上架。软件不内置任何凭据。

### 反馈中心

- 侧栏左下角（版本号上方）的**独立页面**，和概览 / 音效同级切换。
- **免登录**：首次运行在本机生成 64 位设备密钥并用 DPAPI 加密保存，不用注册、不用填密码；工单只按这台机器的密钥返还，**你看不到别人的反馈，别人也看不到你的**。
- 分类（问题反馈 / 玩法建议 / 功能建议 / 其它）、最长 2000 字、邮箱选填（仅作者回信时用）；同一设备每小时最多 5 条。
- 「我的反馈」列表 + 对话式详情：作者回复后状态变为已回复，可继续追问。
- **作者处理台**：作者账号登录后可看全部工单，按状态筛选、直接回复、关闭；回复以 `qvq9999` + 朱红「作者」标签显示，与用户气泡左右区分。
- 零自建服务器：后端用 Supabase（Postgres + 行级权限 + 边缘函数），客户端只带可公开的 publishable key，读写都经过函数与 RLS 校验，数据边界在服务端。

### 修复与设置

- **修复音效**：点击自动检查驱动 / 音效通道 / 活动端点等 11 项运行条件，可视化面板一键修复；全部就绪时健康早退，不重装驱动、不重启设备。
- 设置：开机自启动、**关闭按钮行为**（每次询问 / 收进托盘 / 退出应用，与退出弹窗「记住选择」双向联动）、下载节点、检查更新、关于（版本 / 设置路径 / 项目地址）。
- 界面清理：按过 Tab / Alt 后不再出现 WPF 焦点虚线框。

### 更新与下载节点

- 检查更新优先 **Gitee 国内直连**（无配额限流），失败回退 GitHub 接口 / atom 链。**启动自动检查：发现新版本才弹窗通知（每次运行一次），已是最新或失败完全静默**；手动检查才显示「已是最新版本」/「检查失败」玻璃小窗。
- 更新弹窗统一玻璃主题：版本胶囊（当前 → 最新）、来源 / 大小 / 检查时间、圆角进度轨实时百分比与速度；不再使用系统原生 MessageBox。
- 下载节点仅两项：**Gitee 官方（默认）**＋ **GitHub 直连（回退）**；默认 / 手动两模式，手动可锁定单节点；启动测速一次、健康度记忆、失败自动回退、断点续传。
- 后台静默下载（关弹窗也继续），弹窗内实时进度与速度，下好一键安装；**用户设置完整保留**，新版启动自动清理下载残留。

### 窗口与托盘

- 任意空白处按住拖动、四边四角缩放；最小化收进托盘、单击恢复；重复启动只唤起已运行实例。

## 安装

1. 从 [GitHub](https://github.com/qvq9999/zhulinniao-hub/releases/latest) 或 [Gitee](https://gitee.com/qvq9999/zhulinniao-hub/releases/latest) 下载 `ZhubHub-Setup.exe`（国内推荐 Gitee）。
2. 运行 NSIS 安装器：支持自定义安装目录（记住上次选择）；安装前原生检测音效通道，**已就绪则跳过驱动安装、不重启设备**，仅首次或缺失时注册驱动；未变更驱动文件跳过重拷。
3. 创建桌面 / 开始菜单快捷方式与标准卸载项；卸载保留 `%APPDATA%\ZhubHub` 用户设置。

## 生效机制

- 参数经原版 `CmXearSDK.dll` 下发：`CmXearInit` → 激活许可证 → 按 `VID_0D8C / PID_0334` + `DataFlow` 定位播放 / 录音端点 → `CmSetProperty`。只写端点注册表**不会**即时生效（APO 不重读），这是旧版「点了没反应」的根因。
- 随包需带 `CmXearSDK.dll` 与 `CEB122D4.crt`（与 exe 同目录）；二者为 C-Media 原厂文件，**仓库不分发二进制**，安装包内附带、版权归 C-Media / 竹林鸟所有，仅用于本机设备驱动功能。
- 构建时 `app\build.ps1` 按序查找 SDK：① `app\vendor\sdk\`；② 环境变量 `ZHUB_XEAR_SRC`；③ 原版默认目录 `D:\ZHUAUDIO HUB (CM002X1)\UI`。
- SDK 不可用时退回写注册表（可保存、不即时生效），并保留端点重启兜底。

## 构建与自检

只需 Windows 自带 .NET Framework 4.8，无需安装 SDK：

```powershell
# 编译主程序 -> app\bin\ZhubHub.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\app\build.ps1
# 打包 NSIS 安装器 -> dist\ZhubHub-Setup.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\setup\build-nsis.ps1
```

- `--selftest <txt>`：14 项硬件 / SDK / 读写链路自检（设备在位、端点、音量、静音、9 开关全链路、EQ 往返、设置往返、自启动）。
- `--clicktest <链路> <txt>`：UI 链路验证（`min|close|eqon|nodecard|closemem|gamelink|plaza|plazareal|dialogx|ovcards|gamereal|updnow|uptodate|autonew|autoupto`）；`gamereal` 用真实前台进程端到端验证自动切换、双页高亮与退出恢复；`autonew/autoupto` 验证自动检查「有新版本弹窗 / 已最新静默」。
- `--page 0..5`（概览 / 音效 / 均衡器 / 麦克风 / 设置 / 反馈）、`--shot/--exitdlg/--diagshot/--nodeshot/--bindshot/--plazashot/--uploadshot/--ovmgshot/--ovaddshot/--updshot/--upddlshot <png>`、`--fbshot <png> --fbmode list|new|detail`（反馈页）、`--eqdragshot <png> --eqdragto <n> [--eqdragend]`（概览卡片拖拽中间态 / 落位）、`--updatetest/--updatedl <txt>`、`--repaircheck/--repair/--repairchild`、`--stayopen`（调试常驻）等，详见源码 `Program.cs`。

## 目录结构

```
.
├── app/                  # WPF 源码（src/ + pages/ + assets/ + build.ps1）
├── app/vendor/sdk/       # 原版 SDK 放置处（CmXearSDK.dll + CEB122D4.crt，不入库）
├── setup/                # NSIS 安装器（nsis/installer.nsi + build-nsis.ps1，唯一打包方式）
├── setup/supabase/       # 反馈中心后端函数与建表脚本
├── presets-repo/         # 配置广场公共仓库本地 staging（publish.yml + index.json）
├── driver/               # 耳机驱动 base / apo / ext（首次安装时注册）
├── docs/screenshots/     # README 实机截图（侧栏六页）
├── repair-apo.ps1        # 修复音效脚本（安装器 / 命令行备用）
└── 修复音效.cmd
```

## 说明与常见问题

- **蓝牙模式**：音效 / EQ 依赖电脑端 APO，蓝牙链路用不上，对应页换说明卡，接回 USB / 2.4G 自动恢复；蓝牙下麦克风不常开（避免耳机被切到免提单声道），需要时在概览麦克风卡手动检测。音量 / 静音 / 电量蓝牙下仍可用。
- **设备识别**按硬件 ID（2.4G `VID_0D8C&PID_0334`、蓝牙侧 VID/PID），不绑定序列号 / 蓝牙地址：同款其它机器一样识别；改过设备名也认，认不出才退回名字关键字与 C-Media 芯片兜底。
- 只对本设备实际开放的通道做界面，原版未开放的空间音频、LED 等**不造假界面**。
- 音效 / EQ / 麦克风参数与官方面板共用同一份 APO 配置，两边改互相同步。
- 反馈内容不含账号信息，只带程序版本、系统版本与本机设备密钥；想删掉自己的反馈，在详情里留一句说明，作者处理时会一并删除。

## 更新日志

**v2.0.10**（当前）：修复卸载驱动 / 重装软件后音效与均衡器全部无效的问题——①修复引擎改为实时枚举当前在位的耳机 USB 实例，不再写死实例 ID；②修复引擎补上 `CM002X1_APO.inf /install` 步骤，重建驱动重装后丢失的 APO 组件节点（`CmApoIce.dll` 重新被 audiodg 加载）；③就绪检测 / 音效状态改为校验 APO 组件节点与 `System32\drivers\CmApoIce.dll` 真实在位，不再被注册表残留键误判；④安装器校验修复结果，失败时明确提示；⑤端点选择优先活动的耳机端点（避免读写落到失效旧端点）；⑥音效状态检查改为逐项真实核对：当前在位耳机设备节点的 FX 绑定、在位且绑定 APO 类的 CMAPO 组件节点、`System32\drivers\CmApoIce.dll`、活动播放/录音端点 `FxProperties` 指向的组件实例必须是在位节点（不再被残留绑定/残留端点误判），管理员权限下还会播放 0.3 秒静音强制建立音频管线，核验 `audiodg` 真正加载了 `CmApoIce.dll`，未加载时修复流程自动重启音频服务兜底；诊断页新增「音频引擎加载」「录音端点音效通道」，麦克风页绑定状态同步改为强校验；⑦安装器启动时自动识别旧版本所在目录（注册表 32/64 位视图的 InstallDir / 卸载项 InstallLocation、常见安装位置、固定盘符下的 ZhubHub 便携目录），默认选中旧安装目录进行原位覆盖替换，命令行用 `/D=` 显式指定目录时仍以指定目录为准。

**v2.0.9**：新增**反馈中心**——侧栏独立页面、免登录提交（本机设备密钥 + DPAPI 加密）、只看得到自己的反馈与作者回复，作者端可筛选 / 回复 / 关闭，回复带 `qvq9999` 与「作者」标签；**概览均衡器卡片拖拽重做**——其余卡片平滑挤开让位、被拖卡片浮起跟手、松手吸附，修复拖动 / 点击后重复出现卡片的问题，每张卡新增拖拽把手；修复按 Tab / Alt 后的 WPF 焦点虚线框。

**v2.0.8**：更新弹窗重做为玻璃主题（版本胶囊 / 圆角进度轨 / 胶囊按钮），「已是最新 / 检查失败」改玻璃信息小窗、移除原生 MessageBox；启动自动检查改为**有新版本才弹窗、已最新静默**，手动检查保留提示小窗。

**v2.0.7**：极简玻璃主题全页统一；概览均衡器卡片管理（增删 / 拖拽 / 导入 / 12 上限）；游戏自动均衡融入均衡器页；配置广场（零服务器）；修复音效自动检查 + 可视化修复；Gitee 更新通道 + 两节点精简；退出弹窗重做 + 关闭行为设置；弹窗 X 修复、广场缓存以仓库为准。

历史版本（v2.0.6 SDK 即时生效 / v2.0.5 蓝牙识别等）见 [Releases](https://github.com/qvq9999/zhulinniao-hub/releases)。
