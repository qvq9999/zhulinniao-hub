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

function Test-Apo {
    $ok = $false
    Get-ChildItem $APO_CLASS -ErrorAction SilentlyContinue | ForEach-Object {
        $k = Join-Path $_.PSPath ('AudioEngine\AudioProcessingObjects\' + $SFX_CLSID)
        if (Test-Path $k) {
            $n = (Get-ItemProperty $k -ErrorAction SilentlyContinue).FriendlyName
            if ($n) { $ok = $true }
        }
    }
    return $ok
}

function Test-FxBinding {
    $root = 'HKLM:\SYSTEM\CurrentControlSet\Control\DeviceClasses\{6994ad04-93ef-11d0-a3cc-00a0c9223196}'
    $ok = $false
    Get-ChildItem $root -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -like '*0D8C*' } | ForEach-Object {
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

function Check([string]$tag) {
    $apo = Test-Apo
    $fx = Test-FxBinding
    W "[$tag] apo_registered=$apo fx_bound=$fx"
    return @($apo, $fx)
}

# 仅检测模式：安装器用来判断音效通道是否已绑定。已绑定写标记文件并 exit 0（跳过驱动安装），否则 exit 1。
if ($CheckOnly) {
    if (Test-FxBinding) {
        if ($Flag) { 'ok' | Out-File -FilePath $Flag -Encoding ascii -Force }
        exit 0
    }
    exit 1
}

W "=== start $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ==="
W "driver=$Drv"

if (-not (Test-Path (Join-Path $Drv 'ext\CM002X1_Ext.inf'))) {
    W "错误：找不到驱动目录 $Drv"
    exit 2
}

Check 'before' | Out-Null

# 1) 暂存三个包
Run @('/add-driver', (Join-Path $Drv 'base\CM002X1.Inf'))     | Out-Null
Run @('/add-driver', (Join-Path $Drv 'apo\CM002X1_APO.inf'))  | Out-Null
Run @('/add-driver', (Join-Path $Drv 'ext\CM002X1_Ext.inf'))  | Out-Null

# 2) 安装基础驱动
Run @('/add-driver', (Join-Path $Drv 'base\CM002X1.Inf'), '/install') | Out-Null

# 3) 清掉扩展包的“已安装”陈旧记录，再重新应用（否则 Windows 会跳过 AddReg / AddComponent）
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

# 4) 重启设备
Run @('/restart-device', '/deviceid', $DEV) | Out-Null
Start-Sleep -Seconds 3

$r = Check 'after-apply'

# 5) 关键：APO 已注册但端点没挂上 FX 绑定，同样等于音效不生效
#    必须移除设备节点并重扫，让扩展包的 AddReg / AddComponent 真正落到新节点上
if (-not $r[1]) {
    W '--- 端点未绑定 FX，强制整设备重装（remove-device + scan-devices）---'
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
        if ($r[1]) { break }
        if ($i -eq 6) {
            W '--- 重扫后仍未绑定，重新应用扩展包 ---'
            Run @('/add-driver', (Join-Path $Drv 'ext\CM002X1_Ext.inf'), '/install') | Out-Null
            Run @('/restart-device', '/deviceid', $DEV) | Out-Null
        }
    }
}

if ($r[0] -and $r[1]) {
    W '结果：驱动与音效通道都已就绪，音效 / 均衡器可以生效。'
    W "=== done $(Get-Date -Format 'HH:mm:ss') ==="
    exit 0
}

if ($r[0] -and -not $r[1]) {
    W '结果：APO 组件已注册，但耳机端点没有挂上音效通道（FX 绑定缺失）。'
    W '请拔插一次耳机，或重启电脑后再运行本脚本；仍不行请在设备管理器里卸载「ZhuAudio ZG3」后重新插拔。'
} else {
    W '结果：APO 组件未注册。请确认耳机已插好；必要时重启电脑后再运行一次本脚本。'
}
W "=== done $(Get-Date -Format 'HH:mm:ss') ==="
exit 1