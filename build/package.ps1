<#
.SYNOPSIS
  Builds the release of AuraBar: runs the tests, publishes the app (Release, ReadyToRun) for each
  architecture, zips each one, and, if Inno Setup is installed, builds a per-user installer.

.DESCRIPTION
  Output goes to artifacts\ (ignored by git):
    artifacts\publish\<rid>\              the app, ready to run (AuraBar.exe)
    artifacts\AuraBar-<version>-<rid>.zip  portable copy
    artifacts\AuraBar-<version>-<rid>-setup.exe   installer (only with Inno Setup 6)

  By default the .NET runtime is included (self-contained), so the PC it is installed on needs
  nothing else. Use -FrameworkDependent for a smaller build that requires the .NET 10 Desktop
  Runtime to be installed.

.EXAMPLE
  .\build\package.ps1                      # win-x64
  .\build\package.ps1 -Runtime win-x64, win-arm64
  .\build\package.ps1 -FrameworkDependent -SkipTests
#>
param(
  [string[]]$Runtime = @('win-x64'),
  [switch]$FrameworkDependent,
  [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$artifacts = Join-Path $root 'artifacts'

# The SDK may be installed per user without being on PATH (see README, Requirements).
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if ((Test-Path $userDotnet) -and -not (& { try { (& $dotnet --list-sdks 2>$null) } catch { $null } })) { $dotnet = $userDotnet }
if (-not $dotnet) { throw 'The .NET SDK was not found. Install the .NET 10 SDK first.' }

function Invoke-Dotnet {
  & $dotnet @args
  if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed (exit code $LASTEXITCODE)." }
}

$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Write-Host "AuraBar $version" -ForegroundColor Cyan

if (-not $SkipTests) {
  Write-Host 'Running tests...' -ForegroundColor Cyan
  Invoke-Dotnet test (Join-Path $root 'AuraBar.sln') -c Release --nologo -v q
}

$inno = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1

foreach ($rid in $Runtime) {
  $out = Join-Path $artifacts "publish\$rid"
  Write-Host "Publishing $rid..." -ForegroundColor Cyan
  if (Test-Path $out) { Remove-Item $out -Recurse -Force }

  Invoke-Dotnet publish (Join-Path $root 'src\AuraBar.App\AuraBar.App.csproj') -c Release -r $rid `
    --self-contained:$(-not $FrameworkDependent) `
    -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false `
    -o $out --nologo -v q

  if (-not (Test-Path (Join-Path $out 'AuraBar.exe'))) { throw "Publishing $rid produced no AuraBar.exe." }

  $zip = Join-Path $artifacts "AuraBar-$version-$rid.zip"
  if (Test-Path $zip) { Remove-Item $zip -Force }
  Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal
  $size = '{0:N0} MB' -f ((Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
  Write-Host "  $out ($size)`n  $zip ($('{0:N0} MB' -f ((Get-Item $zip).Length / 1MB)))"

  if ($inno) {
    $arch = if ($rid -eq 'win-arm64') { 'arm64' } else { 'x64compatible' }
    & $inno /Qp "/DAppVersion=$version" "/DSourceDir=$out" "/DRid=$rid" "/DArch=$arch" "/O$artifacts" (Join-Path $PSScriptRoot 'installer.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed for $rid (exit code $LASTEXITCODE)." }
    Write-Host "  $(Join-Path $artifacts "AuraBar-$version-$rid-setup.exe")"
  }
}

if (-not $inno) {
  Write-Host 'Inno Setup 6 is not installed, so no installer was built (the zip is a complete portable copy).' -ForegroundColor Yellow
  Write-Host 'Get it from https://jrsoftware.org/isdl.php and run this script again to also get a setup.exe.' -ForegroundColor Yellow
}
Write-Host 'Done.' -ForegroundColor Green
