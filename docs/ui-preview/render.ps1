param(
  [string[]]$Only = @()
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$edge = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
if (-not (Test-Path $edge)) { $edge = "C:\Program Files\Microsoft\Edge\Application\msedge.exe" }
$pages = @(
  @{ html = "a-console/overview.html";  out = "a-overview.png"  },
  @{ html = "a-console/eq.html";        out = "a-eq.png"        },
  @{ html = "b-editorial/overview.html"; out = "b-overview.png" },
  @{ html = "b-editorial/eq.html";      out = "b-eq.png"        },
  @{ html = "c-bento/overview.html";    out = "c-overview.png"  },
  @{ html = "c-bento/eq.html";          out = "c-eq.png"        }
)
$shots = Join-Path $root "shots"
New-Item -ItemType Directory -Force -Path $shots | Out-Null
foreach ($p in $pages) {
  if ($Only.Count -gt 0 -and ($Only -notcontains $p.out)) { continue }
  $src = Join-Path $root $p.html
  if (-not (Test-Path $src)) { Write-Output "skip missing $($p.html)"; continue }
  $url = "file:///" + ($src -replace '\\', '/' -replace ' ', '%20')
  $dest = Join-Path $shots $p.out
  & $edge --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=2 --window-size=1200,780 --screenshot="$dest" $url 2>&1 | Out-Null
  if (Test-Path $dest) {
    $f = Get-Item $dest
    Write-Output "ok $($p.out) $($f.Length) bytes"
  } else {
    Write-Output "FAILED $($p.out)"
  }
}
