[CmdletBinding()]
param([string]$Executable = (Join-Path $PSScriptRoot '..\dist\StreamForge.exe'))
$ErrorActionPreference = 'Stop'
$path = [System.IO.Path]::GetFullPath($Executable)
if ((Get-Item -LiteralPath $path).Length -gt 2MB) { throw 'The public executable unexpectedly contains a large payload.' }
# Load bytes for resource inspection only; do not invoke the application entry point.
$assembly = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($path))
$names = @($assembly.GetManifestResourceNames())
$expected = @('StreamForge.dependencies.json', 'StreamForge.notices.txt')
if ($names.Count -ne $expected.Count -or @($names | Where-Object { $_ -notin $expected }).Count -ne 0) { throw ('Unexpected managed resources in public build: ' + ($names -join ', ')) }
$stream = $assembly.GetManifestResourceStream('StreamForge.dependencies.json')
$reader = New-Object System.IO.StreamReader($stream)
try { $embedded = $reader.ReadToEnd() } finally { $reader.Dispose() }
$sourcePath = Join-Path $PSScriptRoot '..\dependencies\manifest.json'
if ($embedded -ne [System.IO.File]::ReadAllText([System.IO.Path]::GetFullPath($sourcePath))) { throw 'The embedded dependency manifest differs from the repository manifest.' }
$manifest = $embedded | ConvertFrom-Json
$runtime = @($manifest.assets | ForEach-Object { $_.files } | ForEach-Object { $_.path } | Sort-Object)
if (($runtime -join ',') -ne 'deno.exe,ffmpeg.exe,ffprobe.exe,yt-dlp.exe') { throw 'The manifest must name exactly four runtime files.' }
foreach ($asset in $manifest.assets) {
    if ($asset.url -notmatch '^https://' -or $asset.sha256 -notmatch '^[a-f0-9]{64}$') { throw 'Invalid pinned dependency URL/hash.' }
    foreach ($file in $asset.files) { if ($file.sha256 -notmatch '^[a-f0-9]{64}$') { throw 'Invalid pinned runtime hash.' } }
}
$actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
$recorded = (Get-Content -Raw -LiteralPath ($path + '.sha256')).Split(' ')[0]
if ($actual -ne $recorded) { throw 'Executable checksum mismatch.' }
Write-Output 'PASS: public build has only the dependency manifest and notices; no bundled download engines.'
