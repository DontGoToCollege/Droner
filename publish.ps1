# Publishes Droner as a self-contained, single-file x64 executable.
# Usage:  .\publish.ps1          -> Droner.exe at the root, dist\Droner.exe, and Versions\Archive\Droner-<version>.exe
#         .\publish.ps1 -Test    -> scratch build in publish\test (not archived)
#         .\publish.ps1 -Run     -> publish, then launch
# Refuses a version that's already archived: raise <Version> in src\Droner\Droner.csproj (and App.Version) first.
param([switch]$Test, [switch]$Run)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root "src\Droner\Droner.csproj"
$dotnet = Join-Path $env:ProgramFiles "dotnet\dotnet.exe"
$version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$appVersion = (Select-String -Path (Join-Path $root "src\Droner\App.xaml.cs") -Pattern 'Version = "([^"]+)"').Matches[0].Groups[1].Value
if ($appVersion -ne $version) { throw "Version mismatch: csproj says $version, App.xaml.cs says $appVersion." }

$out = if ($Test) { Join-Path $root "publish\test" } else { Join-Path $root "dist" }
$archive = Join-Path $root "Versions\Archive\Droner-$version.exe"
if (-not $Test -and (Test-Path $archive)) { throw "Version $version is already archived. Raise the version, then publish again." }

Write-Host "Publishing Droner $version (Release, win-x64, self-contained, single file)..." -ForegroundColor Cyan
# Not compressed: Droner stays running in the tray, and a compressed single file costs far more memory
& $dotnet publish $proj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $out
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

$exe = Join-Path $out "Droner.exe"
& $exe --selftest | Out-Host
if ($LASTEXITCODE -ne 0) { throw "self-test failed ($LASTEXITCODE failures)" }

if (-not $Test) {
    New-Item -ItemType Directory -Force (Split-Path $archive) | Out-Null
    Copy-Item $exe $archive
    Copy-Item $exe (Join-Path $root "Droner.exe") -Force
}
$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "Done: $exe ($size MB)" -ForegroundColor Green
if ($Run) { Start-Process $exe }
