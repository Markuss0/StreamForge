[CmdletBinding()]
param(
    [string]$OutputPath,
    [switch]$IncludeOfflineEngine,
    [string]$OfflineEnginePath,
    [string]$OfflineManifestPath
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Build on 64-bit Windows with .NET Framework 4.8 installed. No SDK or NuGet restore is needed.' }
$manifest = Join-Path $root 'dependencies\manifest.json'
$notices = Join-Path $root 'licenses\THIRD-PARTY-NOTICES.txt'
foreach ($path in @($manifest, $notices, (Join-Path $root 'LICENSE'))) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Required source file is missing: $path" }
}
$publicManifest = Get-Content -Raw -LiteralPath $manifest | ConvertFrom-Json
if ($publicManifest.assets.Count -ne 3) { throw 'The dependency manifest must contain the three pinned official assets.' }
$withOffline = $IncludeOfflineEngine -or -not [string]::IsNullOrWhiteSpace($OfflineEnginePath)
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $root $(if ($withOffline) { 'dist-local\StreamForge-offline.exe' } else { 'dist\StreamForge.exe' })
}
$OutputPath = [System.IO.Path]::GetFullPath($OutputPath)
$outputDirectory = Split-Path -Parent $OutputPath
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
$resources = @(('/resource:' + $manifest + ',StreamForge.dependencies.json'), ('/resource:' + $notices + ',StreamForge.notices.txt'))
if ($withOffline) {
    if ([string]::IsNullOrWhiteSpace($OfflineEnginePath)) { $OfflineEnginePath = Join-Path $root 'work\engine\engine.zip' }
    if ([string]::IsNullOrWhiteSpace($OfflineManifestPath)) { $OfflineManifestPath = Join-Path (Split-Path -Parent $OfflineEnginePath) 'bundle-manifest.json' }
    foreach ($path in @($OfflineEnginePath, $OfflineManifestPath)) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Local offline input is missing: $path" }
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $offlineManifest = Get-Content -Raw -LiteralPath $OfflineManifestPath | ConvertFrom-Json
    $archive = [System.IO.Compression.ZipFile]::OpenRead([System.IO.Path]::GetFullPath($OfflineEnginePath))
    try {
        foreach ($file in $offlineManifest.files) {
            $entry = $archive.GetEntry($file.path.Replace('\', '/'))
            if ($null -eq $entry) { throw "Offline archive is missing $($file.path)" }
            $stream = $entry.Open()
            $hash = [System.Security.Cryptography.SHA256]::Create()
            try { $actual = ([System.BitConverter]::ToString($hash.ComputeHash($stream))).Replace('-', '').ToLowerInvariant() }
            finally { $stream.Dispose(); $hash.Dispose() }
            if ($actual -ne $file.sha256) { throw "Offline archive hash mismatch: $($file.path)" }
        }
        foreach ($asset in $publicManifest.assets) {
            foreach ($file in $asset.files) {
                $pinned = @($offlineManifest.files | Where-Object { $_.path -eq $file.path })
                if ($pinned.Count -ne 1 -or $pinned[0].sha256 -ne $file.sha256) { throw "Offline runtime differs from the public pinned dependency: $($file.path)" }
            }
        }
    } finally { $archive.Dispose() }
    $resources += @(('/resource:' + [System.IO.Path]::GetFullPath($OfflineEnginePath) + ',StreamForge.engine.zip'), ('/resource:' + [System.IO.Path]::GetFullPath($OfflineManifestPath) + ',StreamForge.engine-manifest.json'))
}
$icon = Join-Path $root 'src\StreamForge.ico'
if (-not (Test-Path -LiteralPath $icon)) { & (Join-Path $root 'src\make-icon.ps1') -Destination $icon }
$sources = @('Program.cs', 'Engine.cs', 'Bundle.cs', 'AppLanguage.cs', 'EnglishFolderDialog.cs', 'AssemblyInfo.cs') | ForEach-Object { Join-Path $root ('src\' + $_) }
$arguments = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/utf8output', ('/out:' + $OutputPath), ('/win32manifest:' + (Join-Path $root 'src\app.manifest')), ('/win32icon:' + $icon), '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Core.dll', '/r:System.Web.Extensions.dll', '/r:System.Net.Http.dll', '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll') + $resources + $sources
& $compiler $arguments
if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed.' }
$checksum = (Get-FileHash -LiteralPath $OutputPath -Algorithm SHA256).Hash.ToLowerInvariant()
($checksum + '  ' + [System.IO.Path]::GetFileName($OutputPath)) | Set-Content -LiteralPath ($OutputPath + '.sha256') -Encoding ascii
Copy-Item -LiteralPath $notices -Destination (Join-Path $outputDirectory 'THIRD-PARTY-NOTICES.txt') -Force
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $outputDirectory 'LICENSE') -Force
if (-not $withOffline) { & (Join-Path $root 'scripts\verify-public-build.ps1') -Executable $OutputPath }
Get-Item -LiteralPath $OutputPath | Select-Object FullName, Length
