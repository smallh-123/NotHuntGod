$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'src'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$marks = Join-Path $PSScriptRoot 'assets\marks'
$template = [IO.File]::ReadAllText((Join-Path $src 'template.html'), [Text.Encoding]::UTF8)
$style = [IO.File]::ReadAllText((Join-Path $src 'style.css'), [Text.Encoding]::UTF8)

# Embed the real monster crops so the prototype stays a single, portable HTML file.
$photoEntries = Get-ChildItem -LiteralPath $marks -Filter '*.webp' | Sort-Object Name | ForEach-Object {
  $key = $_.BaseName
  $b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($_.FullName))
  "  '$key': 'data:image/webp;base64,$b64'"
}
$assetsJs = "const PHOTO = {`n" + ($photoEntries -join ",`n") + "`n};`n"
[IO.File]::WriteAllText((Join-Path $src 'assets.generated.js'), $assetsJs, $utf8)

$scripts = @('data.js', 'assets.generated.js', 'core.js', 'render.js', 'app.js') | ForEach-Object {
  [IO.File]::ReadAllText((Join-Path $src $_), [Text.Encoding]::UTF8)
}
$out = $template.Replace('/*__STYLE__*/', $style).Replace('/*__SCRIPT__*/', ($scripts -join "`n`n"))
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'index.html'), $out, $utf8)
Write-Output ("Built index.html ({0:N0} bytes) with {1} embedded monster icons" -f (Get-Item (Join-Path $PSScriptRoot 'index.html')).Length, $photoEntries.Count)
