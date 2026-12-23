param(
    [string]$OutFile = "icon-512.png"
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$html = Join-Path $here "render.html"
$out = Join-Path $here $OutFile
$edge = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
if (-not (Test-Path -LiteralPath $edge)) { $edge = "C:\Program Files\Microsoft\Edge\Application\msedge.exe" }
if (-not (Test-Path -LiteralPath $edge)) { throw "Microsoft Edge not found; open render.html and screenshot it at 512x512." }
$profile = Join-Path (Split-Path -Parent $here) "_tools\edge-icon-profile"
New-Item -ItemType Directory -Force -Path $profile | Out-Null
$uri = ([System.Uri]::new($html)).AbsoluteUri
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Force }
& $edge --headless=new --disable-gpu --hide-scrollbars --window-size=512,512 --force-device-scale-factor=1 --user-data-dir="$profile" --screenshot="$out" $uri 2>$null
# Edge may write the screenshot and still report a non-zero exit code when
# another Edge instance owns a named pipe; the file is the source of truth.
for ($i = 0; $i -lt 60; $i++) {
    if ((Test-Path -LiteralPath $out) -and ((Get-Item -LiteralPath $out).Length -gt 1000)) { break }
    Start-Sleep -Milliseconds 250
}
if (-not (Test-Path -LiteralPath $out)) { throw "Screenshot was not written: $out" }
Get-Item -LiteralPath $out | Select-Object FullName, Length, LastWriteTime | Format-List
