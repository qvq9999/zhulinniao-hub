$ErrorActionPreference = 'Stop'
$root  = Split-Path -Parent $PSScriptRoot
$app   = Join-Path $root 'app'
$setup = $PSScriptRoot
$nsisDir = 'D:\AAAiii\_tools\nsis\nsis-3.13'
$makensis = Join-Path $nsisDir 'makensis.exe'
if (-not (Test-Path $makensis)) { $makensis = Join-Path $nsisDir 'Bin\makensis.exe' }
if (-not (Test-Path $makensis)) { throw "找不到 makensis.exe：$nsisDir" }

Write-Host '[1/4] 编译主程序…'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $app 'build.ps1')
if ($LASTEXITCODE -ne 0) { throw 'build.ps1 failed' }

Write-Host '[2/4] 准备安装文件…'
$stage = Join-Path $setup 'stage'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $stage 'app\bin') -Force | Out-Null
Copy-Item (Join-Path $app 'bin\ZhubHub.exe') (Join-Path $stage 'app\bin\ZhubHub.exe') -Force
Copy-Item (Join-Path $root 'driver') (Join-Path $stage 'driver') -Recurse -Force
foreach ($f in 'repair-apo.ps1', '修复音效.cmd') {
    $p = Join-Path $root $f
    if (-not (Test-Path -LiteralPath $p)) { throw "缺少打包文件：$f" }
    Copy-Item -LiteralPath $p (Join-Path $stage $f) -Force
}
foreach ($f in 'driver\base\CM002X1.Inf', 'driver\base\CM002X1.cat', 'driver\base\x64\CM002X1.SYS',
               'driver\apo\CM002X1_APO.inf', 'driver\apo\CMApo.cat', 'driver\apo\CmApoIce.dll',
               'driver\ext\CM002X1_Ext.inf', 'driver\ext\CMExt.cat') {
    if (-not (Test-Path -LiteralPath (Join-Path $root $f))) { throw "缺少驱动文件：$f" }
}

Write-Host '[3/4] 生成 NSIS 安装包…'
$out = Join-Path $root 'dist\ZhubHub-Setup.exe'
New-Item -ItemType Directory -Path (Split-Path -Parent $out) -Force | Out-Null
# makensis 不认中文路径：把脚本与文件复制到纯英文临时目录再编译
$tmp = Join-Path $env:TEMP 'zhub-nsis-build'
if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
New-Item -ItemType Directory -Path $tmp -Force | Out-Null
Copy-Item $stage (Join-Path $tmp 'stage') -Recurse -Force
Copy-Item (Join-Path $PSScriptRoot 'nsis\installer.nsi') (Join-Path $tmp 'installer.nsi') -Force
Copy-Item (Join-Path $app 'assets\zhub.ico') (Join-Path $tmp 'zhub.ico') -Force

Push-Location $tmp
& $makensis /V2 'installer.nsi'
$code = $LASTEXITCODE
Pop-Location
if ($code -ne 0) { throw 'makensis failed' }

$built = Join-Path $tmp 'ZhubHub-Setup.exe'
if (-not (Test-Path $built)) { throw '未生成安装包' }
Copy-Item $built $out -Force
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
if (-not (Test-Path $out)) { throw '未生成安装包' }

Write-Host '[4/4] 完成'
Get-Item $out | Select-Object FullName, Length, LastWriteTime | Format-List
