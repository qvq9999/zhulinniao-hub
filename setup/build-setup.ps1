$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$app  = Join-Path $root 'app'
$setup = $PSScriptRoot

Write-Host '[1/4] 编译主程序…'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $app 'build.ps1')
if ($LASTEXITCODE -ne 0) { throw 'build.ps1 failed' }

Write-Host '[2/4] 准备打包目录…'
$stage = Join-Path $setup 'stage'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $stage 'app\bin') -Force | Out-Null
Copy-Item (Join-Path $app 'bin\ZhubHub.exe') (Join-Path $stage 'app\bin\ZhubHub.exe') -Force
Copy-Item (Join-Path $root 'driver') (Join-Path $stage 'driver') -Recurse -Force

# 修复音效所需的脚本必须一起进包，缺一个就报错，避免装完无法修复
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

Write-Host '[3/4] 压缩 payload…'
$payload = Join-Path $setup 'payload.zip'
if (Test-Path $payload) { Remove-Item $payload -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $payload -CompressionLevel Optimal

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($payload)
try {
    Write-Host ('  payload 共 {0} 项：' -f $zip.Entries.Count)
    $zip.Entries | ForEach-Object { Write-Host ('    ' + $_.FullName) }
} finally { $zip.Dispose() }

Write-Host '[4/4] 生成安装包…'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fw  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$out = Join-Path $root 'dist\ZhubHub-Setup.exe'
New-Item -ItemType Directory -Path (Split-Path -Parent $out) -Force | Out-Null

$args = @(
    '/nologo', '/target:exe', '/platform:anycpu', '/optimize+', '/codepage:65001',
    "/out:$out",
    "/win32manifest:$(Join-Path $setup 'app.manifest')",
    "/win32icon:$(Join-Path $app 'assets\zhub.ico')",
    "/resource:$($payload),payload.zip",
    "/r:$fw\System.dll",
    "/r:$fw\System.Core.dll",
    "/r:$fw\System.IO.Compression.dll",
    "/r:$fw\System.IO.Compression.FileSystem.dll",
    (Join-Path $setup 'Setup.cs')
)
& $csc @args
if ($LASTEXITCODE -ne 0) { throw 'installer compile failed' }

Remove-Item $payload -Force -ErrorAction SilentlyContinue
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue

$size = (Get-Item $out).Length / 1MB
Write-Host ('SETUP OK: {0}  {1:N1} MB' -f $out, $size)
