[CmdletBinding()]
param([switch]$StaticOnly, [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\work\public-tests'))
$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework 4.8 compiler is required.' }
$refs = @('/nologo', '/target:exe', '/platform:anycpu', '/optimize+', '/utf8output', '/r:System.Core.dll', '/r:System.Web.Extensions.dll', '/r:System.Net.Http.dll', '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll')
$core = @((Join-Path $root 'src\Engine.cs'), (Join-Path $root 'src\Bundle.cs'), (Join-Path $root 'src\AppLanguage.cs'))
$resources = @(('/resource:' + (Join-Path $root 'dependencies\manifest.json') + ',StreamForge.dependencies.json'), ('/resource:' + (Join-Path $root 'licenses\THIRD-PARTY-NOTICES.txt') + ',StreamForge.notices.txt'))
function Compile-Test([string]$Name, [string[]]$Sources) {
    $target = Join-Path $OutputDirectory ($Name + '.exe')
    & $compiler ($refs + $resources + @('/out:' + $target) + $Sources) | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $Name" }
    return $target
}
$engine = Compile-Test 'EngineTests' ($core + @(Join-Path $root 'tests\EngineTests.cs'))
& $engine '--static'
if ($LASTEXITCODE -ne 0) { throw 'Static engine tests failed.' }
if ($StaticOnly) { return }
$bootstrapSource = Join-Path $root 'tests\BootstrapTests.cs'
if (-not (Test-Path -LiteralPath $bootstrapSource)) { throw 'BootstrapTests.cs is missing from this source checkout.' }
$bootstrap = Compile-Test 'BootstrapTests' @((Join-Path $root 'src\Bundle.cs'), (Join-Path $root 'src\AppLanguage.cs'), $bootstrapSource)
& $bootstrap (Join-Path $OutputDirectory 'bootstrap-results')
if ($LASTEXITCODE -ne 0) { throw 'Bootstrap tests failed.' }
$languageTarget = Join-Path $OutputDirectory 'LanguageTests.exe'
$languageSources = $core + @((Join-Path $root 'src\Program.cs'), (Join-Path $root 'src\EnglishFolderDialog.cs'), (Join-Path $root 'tests\LanguageTests.cs'))
& $compiler ($refs + $resources + @('/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/main:LanguageTests', ('/out:' + $languageTarget)) + $languageSources) | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Language test compilation failed.' }
& $languageTarget
if ($LASTEXITCODE -ne 0) { throw 'English language tests failed.' }
$fixtures = Join-Path $OutputDirectory 'fixtures'
New-Item -ItemType Directory -Force -Path $fixtures | Out-Null
foreach ($name in @('yt-dlp', 'ffmpeg', 'ffprobe')) {
    $fixture = Join-Path $fixtures ($name + '.exe')
    & $compiler ($refs + @(('/out:' + $fixture), (Join-Path $root 'tests\FakeEngineTool.cs')))
    if ($LASTEXITCODE -ne 0) { throw "Fixture compilation failed: $name" }
}
$regression = Compile-Test 'EngineRegressionTests' ($core + @(Join-Path $root 'tests\EngineRegressionTests.cs'))
& $regression $fixtures (Join-Path $OutputDirectory 'regression-results')
if ($LASTEXITCODE -ne 0) { throw 'Engine regression tests failed. Inspect output for an actual assertion or host application-control error.' }
Write-Output 'PASS: static engine, dependency bootstrap, English language, and engine regression tests.'
