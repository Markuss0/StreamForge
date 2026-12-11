[CmdletBinding()]
param(
    [string]$Destination = (Join-Path $PSScriptRoot '..\work\runtime'),
    [string]$ArchiveCache = (Join-Path $PSScriptRoot '..\work\dependency-downloads')
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor [System.Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$manifest = Get-Content -Raw -LiteralPath (Join-Path $root 'dependencies\manifest.json') | ConvertFrom-Json
$Destination = [System.IO.Path]::GetFullPath($Destination)
$ArchiveCache = [System.IO.Path]::GetFullPath($ArchiveCache)
New-Item -ItemType Directory -Force -Path $ArchiveCache, $Destination | Out-Null
$stagingParent = [System.IO.Path]::GetFullPath((Join-Path $root 'work\dependency-staging'))
New-Item -ItemType Directory -Force -Path $stagingParent | Out-Null
$staging = Join-Path $stagingParent ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
$allowlist = @('yt-dlp.exe', 'ffmpeg.exe', 'ffprobe.exe', 'deno.exe')
try {
    foreach ($asset in $manifest.assets) {
        $uri = [Uri]$asset.url
        if ($uri.Scheme -ne 'https' -or $asset.sha256 -notmatch '^[a-f0-9]{64}$') { throw 'Invalid pinned asset URL/hash.' }
        $archiveName = [System.IO.Path]::GetFileName($uri.AbsolutePath)
        $download = Join-Path $ArchiveCache $archiveName
        if (-not (Test-Path -LiteralPath $download) -or (Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $asset.sha256) {
            Write-Output "Downloading official $($asset.name) dependency..."
            $partial = $download + '.part-' + [Guid]::NewGuid().ToString('N')
            Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $partial
            if ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash -ne $asset.sha256) { throw "Published asset checksum mismatch: $($asset.name)" }
            Move-Item -LiteralPath $partial -Destination $download -Force
        }
        if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $asset.sha256) { throw "Pinned archive checksum mismatch: $($asset.name)" }
        $archive = $null
        if ($asset.kind -eq 'zip') { $archive = [System.IO.Compression.ZipFile]::OpenRead($download) }
        try {
            foreach ($file in $asset.files) {
                if ($file.path -notin $allowlist -or $file.sha256 -notmatch '^[a-f0-9]{64}$') { throw 'Unexpected runtime file in dependency manifest.' }
                $target = Join-Path $staging $file.path
                if ($asset.kind -eq 'exe') {
                    Copy-Item -LiteralPath $download -Destination $target
                } elseif ($asset.kind -eq 'zip') {
                    $entry = $archive.GetEntry($file.archivePath)
                    if ($null -eq $entry) { throw "Expected official ZIP entry is missing: $($file.archivePath)" }
                    $inputStream = $entry.Open()
                    $outputStream = [System.IO.File]::Open($target, [System.IO.FileMode]::CreateNew)
                    try { $inputStream.CopyTo($outputStream) } finally { $inputStream.Dispose(); $outputStream.Dispose() }
                } else { throw "Unsupported asset type: $($asset.kind)" }
                if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $file.sha256) { throw "Runtime checksum mismatch: $($file.path)" }
            }
        } finally { if ($null -ne $archive) { $archive.Dispose() } }
    }
    $actual = @(Get-ChildItem -LiteralPath $staging -File | Select-Object -ExpandProperty Name | Sort-Object)
    if (($actual -join ',') -ne (($allowlist | Sort-Object) -join ',')) { throw 'Incomplete restored runtime.' }
    foreach ($name in $allowlist) { Copy-Item -LiteralPath (Join-Path $staging $name) -Destination (Join-Path $Destination $name) -Force }
    Write-Output "Verified runtime ready: $Destination"
} finally {
    $resolved = [System.IO.Path]::GetFullPath($staging)
    $allowed = $stagingParent.TrimEnd('\') + '\'
    if (-not $resolved.StartsWith($allowed, [System.StringComparison]::OrdinalIgnoreCase)) { throw 'Refusing cleanup outside dependency staging folder.' }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
