# 竹林鸟朱雀 Hub — 音效修复（APO 强制重装）
# 用法：Repair-Audio-Effects.cmd 会以管理员身份调用本脚本。
#   参数 -Drv  驱动目录（默认：脚本同级 driver\）
#        -Log  日志文件（默认：脚本同级 driver-repair.log）
param(
    [string]$Drv = '',
    [string]$LogPath = '',
    [switch]$CheckOnly,
    [string]$Flag = ''
)

$ErrorActionPreference = 'Continue'
if (-not $Drv)     { $Drv     = Join-Path $PSScriptRoot 'driver' }
if (-not $LogPath) { $LogPath = Join-Path $PSScriptRoot 'driver-repair.log' }
if (-not $CheckOnly -and (Test-Path $LogPath)) { Remove-Item $LogPath -Force }

$PNP = 'C:\Windows\System32\pnputil.exe'
$DEV = 'USB\VID_0D8C&PID_0334&MI_00'
$APO_CLASS = 'HKLM:\SYSTEM\CurrentControlSet\Control\Class\{5989fce8-9cd0-467d-8a6a-5419e31529d4}'
$SFX_CLSID = '{22677C05-5EC6-443C-8082-8D4A1662F4A3}'

# 设备实例 ID（形如 USB\VID_0D8C&PID_0334&MI_00\6&xxxx&0&0000）由 USB 端口路径生成，
# 每台电脑/每个 USB 口都不一样，必须实时枚举，不能写死。
function Get-DevInstance {
    $d = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue |
         Where-Object { $_.InstanceId -like "$DEV*" } |
         Select-Object -First 1 -ExpandProperty InstanceId
    return $d
}

function W([string]$m) { $m | Out-File -FilePath $LogPath -Append -Encoding utf8 }

# 注意：不要把参数命名成 $args —— 那是 PowerShell 自动变量，实参会被静默吞掉。
function Run([string[]]$cmdArgs) {
    W ('>>> pnputil ' + ($cmdArgs -join ' '))
    $out = & $PNP @cmdArgs 2>&1 | Out-String
    $code = $LASTEXITCODE
    if ($out.Trim()) { W $out.Trim() }
    W "<<< exit=$code"
    return $code
}

function Get-LiveApoNodes {
    # 当前在位、且绑定到 AudioProcessingObject 类的 CMAPO 组件节点（驱动卸载后残留的旧节点不在其中）
    $list = @()
    Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue |
        Where-Object { $_.InstanceId -like '*DRIVERENUM*CMAPO*' } | ForEach-Object {
            $id = $_.InstanceId
            $dk = (Get-ItemProperty ("HKLM:\SYSTEM\CurrentControlSet\Enum\" + $id) -ErrorAction SilentlyContinue).Driver
            if ($dk -like '{5989fce8-9cd0-467d-8a6a-5419e31529d4}*') { $list += $id }
        }
    return $list
}

function Test-Apo {
    # 真正的“APO 能不能被 audiodg 加载”要看两件事：
    # 1) SWD\DRIVERENUM 下存在在位、且 Driver 指向 AudioProcessingObject 类的 CMAPO 组件节点；
    # 2) System32\drivers\CmApoIce.dll 存在（组件安装时硬链接过去，audiodg 从这里加载）。
    # 只查注册表里的 APO 对象不够：驱动卸载重装后这些键会残留，但组件节点掉回通用 SoftwareComponent，音效实际不生效。
    if (@(Get-LiveApoNodes).Count -eq 0) { return $false }
    if (-not (Test-Path (Join-Path $env:SystemRoot 'System32\drivers\CmApoIce.dll'))) { return $false }
    return $true
}

function Test-FxBinding {
    # 必须绑在“当前在位”的耳机设备实例上；只认旧端口残留节点的绑定不算数
    $devInst = Get-DevInstance
    if (-not $devInst) { return $false }
    $want = $devInst.Replace('\', '#').ToLowerInvariant()
    $root = 'HKLM:\SYSTEM\CurrentControlSet\Control\DeviceClasses\{6994ad04-93ef-11d0-a3cc-00a0c9223196}'
    $ok = $false
    Get-ChildItem $root -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName.ToLowerInvariant().Contains($want) } | ForEach-Object {
        # 真实的 APO 绑定在 #GlobalTopo\Device Parameters\FX\0，不是设备实例下的 Device Parameters
        foreach ($rel in '#GlobalTopo\Device Parameters\FX\0', 'Device Parameters\FX\0') {
            $fx = Join-Path $_.PSPath $rel
            if (-not (Test-Path $fx)) { continue }
            $v = (Get-ItemProperty $fx -ErrorAction SilentlyContinue).'{D04E05A6-594B-4fb6-A80D-01AF5EED7D1D},13'
            if ($v -and ($v -join ';') -match '22677C05') { $ok = $true }
        }
    }
    return $ok
}

function Test-ActiveEndpoint {
    # 活动播放端点必须：属于当前在位的耳机实例、同时有 SFX/MFX 上下文、
    # 且 {22677c05-...},100 指向当前在位的 CMAPO 组件节点（不能指向已失效的旧组件）
    $devInst = Get-DevInstance
    if (-not $devInst) { return $false }
    $live = @(Get-LiveApoNodes)
    if ($live.Count -eq 0) { return $false }
    $root = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render'
    $ok = $false
    Get-ChildItem $root -ErrorAction SilentlyContinue | ForEach-Object {
        if ($ok) { return }
        $st = (Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue).DeviceState
        if ($st -ne 1) { return }
        $propsPath = Join-Path $_.PSPath 'Properties'
        $raw = (Get-ItemProperty $propsPath -ErrorAction SilentlyContinue).'{b3f8fa53-0004-438e-9003-51a46e139bfc},2'
        if (-not $raw) { return }
        $inst = $raw -replace '^\{[^}]+\}\.', ''
        if ($inst -ine $devInst) { return }
        $fxp = Join-Path $_.PSPath 'FxProperties'
        if (-not (Test-Path (Join-Path $fxp '{c31a35a5-22ec-425e-9b74-b64700f067da}'))) { return }
        if (-not (Test-Path (Join-Path $fxp '{4c6c316b-c24f-421c-a266-690540cabd11}'))) { return }
        $props = Get-ItemProperty $fxp -ErrorAction SilentlyContinue
        $cl = $props.'{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},13'
        if (-not (($cl -join ';') -match '22677C05')) { return }
        $link = $props.'{22677c05-5ec6-443c-8082-8d4a1662f4a3},100'
        if (-not $link) { return }
        foreach ($n in $live) { if ($n -ieq $link) { $ok = $true; break } }
    }
    return $ok
}

function Check([string]$tag) {
    $apo = Test-Apo
    $fx = Test-FxBinding
    $act = Test-ActiveEndpoint
    W "[$tag] apo_registered=$apo fx_bound=$fx active_endpoint=$act"
    return @($apo, $fx, $act)
}

# 仅检测模式：安装器用来判断音效通道是否已绑定且端点活动。就绪写标记文件并 exit 0（跳过驱动安装），否则 exit 1。
if ($CheckOnly) {
    if ((Test-Apo) -and (Test-FxBinding) -and (Test-ActiveEndpoint)) {
        if ($Flag) { 'ok' | Out-File -FilePath $Flag -Encoding ascii -Force }
        exit 0
    }
    exit 1
}

W "=== start $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ==="
W "driver=$Drv"

# 健康早退：驱动注册 + FX 绑定 + 活动端点三者都就绪时，不做任何驱动操作、不重启设备，
# 避免打断/静音其它正在播放的程序，也避免产生 pending-reboot 与端点 GUID 变化。
$before = Check 'before'
if ($before[0] -and $before[1] -and $before[2]) {
    W '结果：驱动、音效通道与活动端点均已就绪，跳过重装（不重启设备，不影响其它程序声音）。'
    W "=== done $(Get-Date -Format 'HH:mm:ss') ==="
    exit 0
}

if (-not (Test-Path (Join-Path $Drv 'ext\CM002X1_Ext.inf'))) {
    W "错误：找不到驱动目录 $Drv"
    exit 2
}

# 1) 暂存三个包
Run @('/add-driver', (Join-Path $Drv 'base\CM002X1.Inf'))     | Out-Null
Run @('/add-driver', (Join-Path $Drv 'apo\CM002X1_APO.inf'))  | Out-Null
Run @('/add-driver', (Join-Path $Drv 'ext\CM002X1_Ext.inf'))  | Out-Null

# 2) 安装基础驱动
Run @('/add-driver', (Join-Path $Drv 'base\CM002X1.Inf'), '/install') | Out-Null

# 3) 清掉扩展包的“已安装”陈旧记录，再重新应用（否则 Windows 会跳过 AddReg / AddComponent）
$devInst = Get-DevInstance
if (-not $devInst) {
    W '结果：驱动包已暂存，但当前未检测到耳机；插上耳机后系统会自动安装并挂载音效。'
    W "=== done $(Get-Date -Format 'HH:mm:ss') ==="
    exit 0
}
W "耳机设备实例：$devInst"

$enum = & $PNP /enum-drivers 2>&1 | Out-String
$extOem = $null
foreach ($block in ($enum -split "(\r?\n){2,}")) {
    if ($block -match 'cm002x1_ext') {
        $m = [regex]::Match($block, 'oem\d+\.inf')
        if ($m.Success) { $extOem = $m.Value }
    }
}
if ($extOem) {
    W "扩展包：$extOem —— 卸载以清除陈旧记录"
    Run @('/delete-driver', $extOem, '/uninstall', '/force') | Out-Null
    Start-Sleep -Seconds 2
}
Run @('/add-driver', (Join-Path $Drv 'ext\CM002X1_Ext.inf'), '/install') | Out-Null

# 3.5) APO 组件必须单独 /install（重建 SWD\DRIVERENUM\...CMAPO 组件节点并落地 CmApoIce.dll）；
#      只暂存 apo 包、靠扩展包的 AddComponent 不会重建它，驱动重装后音效会全部失效。
if (-not (Test-Apo)) {
    W '--- APO 音效组件未正确安装，安装 APO 组件 ---'
    Run @('/add-driver', (Join-Path $Drv 'apo\CM002X1_APO.inf'), '/install') | Out-Null
    Start-Sleep -Seconds 2
    W ("apo_installed=" + (Test-Apo))
}

# 4) 重启设备（用实时枚举到的实例 ID）
Run @('/restart-device', '/deviceid', $devInst) | Out-Null
Start-Sleep -Seconds 3

$r = Check 'after-apply'

# 5) 关键：APO 已注册但端点没挂上 FX 绑定、或绑定落在已失效的旧端点上，都等于音效不生效
#    必须移除设备节点并重扫，让扩展包的 AddReg / AddComponent 真正落到新的活动节点上
if (-not $r[1] -or -not $r[2]) {
    W '--- 端点未绑定 FX 或端点非活动，强制整设备重装（remove-device + scan-devices）---'
    Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue |
        Where-Object { $_.InstanceId -like 'USB\VID_0D8C&PID_0334&MI_00*' } |
        ForEach-Object {
            W "removing $($_.InstanceId)"
            Run @('/remove-device', $_.InstanceId) | Out-Null
        }
    Start-Sleep -Seconds 3
    Run @('/scan-devices') | Out-Null

    for ($i = 0; $i -lt 15; $i++) {
        Start-Sleep -Seconds 3
        $r = Check ("after-rescan#" + ($i + 1))
        if ($r[1] -and $r[2]) { break }
        if ($i -eq 6) {
            W '--- 重扫后仍未绑定，重新应用扩展包 ---'
            Run @('/add-driver', (Join-Path $Drv 'ext\CM002X1_Ext.inf'), '/install') | Out-Null
            $devNow = Get-DevInstance
            if ($devNow) { Run @('/restart-device', '/deviceid', $devNow) | Out-Null }
        }
    }
}

if ($r[0] -and $r[1] -and $r[2]) {
    W '结果：驱动、音效通道与活动端点都已就绪，音效 / 均衡器可以生效。'
    W "=== done $(Get-Date -Format 'HH:mm:ss') ==="
    exit 0
}

if ($r[0] -and $r[1] -and -not $r[2]) {
    W '结果：APO 与 FX 绑定都在，但没挂在活动端点上（端点 GUID 已变化/失效）。'
    W '请拔插一次耳机让系统重建活动端点，再运行本脚本；仍不行请重启电脑。'
} elseif ($r[0] -and -not $r[1]) {
    W '结果：APO 组件已注册，但耳机端点没有挂上音效通道（FX 绑定缺失）。'
    W '请拔插一次耳机，或重启电脑后再运行本脚本；仍不行请在设备管理器里卸载「ZhuAudio ZG3」后重新插拔。'
} else {
    W '结果：APO 组件未注册。请确认耳机已插好；必要时重启电脑后再运行一次本脚本。'
}
W "=== done $(Get-Date -Format 'HH:mm:ss') ==="
exit 1