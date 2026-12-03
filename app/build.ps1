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
    (Join-Path $fw 'System.ServiceProcess.dll'),
    (Join-Path $fw 'System.Xaml.dll'),
    (Join-Path $fw 'System.Drawing.dll'),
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
    '/r:System.dll',
    '/r:System.Core.dll'
)
foreach ($r in $refs) { $cscArgs += ('/r:' + $r) }

Get-ChildItem -LiteralPath $src -Filter *.cs | ForEach-Object { $cscArgs += $_.FullName }

# ?? XAML ??????
$pages = Join-Path $src 'pages'
if (Test-Path $pages) {
    Get-ChildItem -LiteralPath $pages -Filter *.xaml | ForEach-Object {
        $cscArgs += ('/resource:' + $_.FullName + ',pages.' + $_.Name)
    }
}

& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw ("build failed, exit code " + $LASTEXITCODE) }

$f = Get-Item -LiteralPath $out
Write-Output ("BUILD OK: " + $f.FullName + "  " + [math]::Round($f.Length / 1KB, 1) + " KB")

