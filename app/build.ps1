$ErrorActionPreference = 'Stop'

$csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fw   = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$root = $PSScriptRoot
$src  = Join-Path $root 'src'
$bin  = Join-Path $root 'bin'
if (-not (Test-Path $bin)) { New-Item -ItemType Directory -Path $bin -Force | Out-Null }

$out = Join-Path $bin 'ZhubHub.exe'
if (Test-Path $out) { Remove-Item $out -Force }

$refs = @(
    (Join-Path $fw 'System.Management.dll'),
    (Join-Path $fw 'System.Security.dll'),
    (Join-Path $fw 'System.ServiceProcess.dll'),
    (Join-Path $fw 'System.Xaml.dll'),
    (Join-Path $fw 'System.Drawing.dll'),
    (Join-Path $fw 'System.Web.Extensions.dll'),
    (Join-Path $fw 'System.Windows.Forms.dll'),
    (Join-Path $fw 'WPF\WindowsBase.dll'),
    (Join-Path $fw 'WPF\PresentationCore.dll'),
    (Join-Path $fw 'WPF\PresentationFramework.dll')
)

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:x64',
    '/optimize+',
    '/codepage:65001',
    '/main:ZhubHub.Program',
    ('/out:' + $out),
    ('/win32manifest:' + (Join-Path $root 'app.manifest')),
    ('/win32icon:' + (Join-Path $root 'assets\zhub.ico')),
    ('/resource:' + (Join-Path $src 'MainWindow.xaml') + ',MainWindow.xaml'),
    ('/resource:' + (Join-Path $root 'assets\zhub.png') + ',zhub.png'),
    ('/resource:' + (Join-Path $root 'assets\headset.png') + ',headset.png'),
    '/r:System.dll',
    '/r:System.Core.dll'
)
foreach ($r in $refs) { $cscArgs += ('/r:' + $r) }

Get-ChildItem -LiteralPath $src -Filter *.cs | ForEach-Object { $cscArgs += $_.FullName }

# 页面 XAML 作为资源嵌入
$pages = Join-Path $src 'pages'
if (Test-Path $pages) {
    Get-ChildItem -LiteralPath $pages -Filter *.xaml | ForEach-Object {
        $cscArgs += ('/resource:' + $_.FullName + ',pages.' + $_.Name)
    }
}

# 线稿图标蒙版：资源名 icons.<文件名>，代码里按 key 取
$iconsDir = Join-Path $root 'assets\icons'
if (Test-Path $iconsDir) {
    Get-ChildItem -LiteralPath $iconsDir -Filter *.png | ForEach-Object {
        $cscArgs += ('/resource:' + $_.FullName + ',icons.' + $_.Name)
    }
}

& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw ("build failed, exit code " + $LASTEXITCODE) }

# 原版 SDK：随程序分发，必须与 exe 同目录（许可证证书 CEB122D4.crt 也要在一起）。
# 仓库里不存二进制，SDK 从下面任一处取（按顺序）：
#   1) app\vendor\sdk\            本地放好的
#   2) %ZHUB_XEAR_SRC%            环境变量指向原版 XearONE 的 UI 目录
#   3) D:\ZHUAUDIO HUB (CM002X1)\UI
$sdkFiles = @('CmXearSDK.dll', 'CEB122D4.crt')
$vendor = Join-Path $root 'vendor\sdk'
$sources = @($vendor)
if ($env:ZHUB_XEAR_SRC) { $sources += $env:ZHUB_XEAR_SRC }
$sources += 'D:\ZHUAUDIO HUB (CM002X1)\UI'

foreach ($name in $sdkFiles) {
    $picked = $null
    foreach ($dir in $sources) {
        if (-not $dir) { continue }
        $cand = Join-Path $dir $name
        if (Test-Path -LiteralPath $cand) { $picked = $cand; break }
    }
    if ($picked) {
        Copy-Item -LiteralPath $picked (Join-Path $bin $name) -Force
    } else {
        Write-Warning ("缺少 " + $name + "（找过 vendor\sdk、`$env:ZHUB_XEAR_SRC、原版默认目录）")
    }
}

$f = Get-Item -LiteralPath $out
Write-Output ("BUILD OK: " + $f.FullName + "  " + [math]::Round($f.Length / 1KB, 1) + " KB")

