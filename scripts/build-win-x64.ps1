param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$AppProj = Join-Path $Root 'src\WinFontStudio.App\WinFontStudio.App.csproj'
$TestProj = Join-Path $Root 'tests\WinFontStudio.Core.Tests\WinFontStudio.Core.Tests.csproj'
$OutDir = Join-Path $Root "artifacts\$Runtime-$Configuration"

Write-Host "[1/3] Running WinFontStudio.Core unit tests..."
dotnet test $TestProj -c $Configuration

Write-Host "[2/3] Publishing WinUI 3 App ($Runtime / $Configuration)..."
$platform = if ($Runtime -eq 'win-arm64') { 'ARM64' } else { 'x64' }
dotnet publish $AppProj `
    -c $Configuration `
    -r $Runtime `
    -p:Platform=$platform `
    -p:WindowsPackageType=None `
    -p:WindowsAppSDKSelfContained=true `
    -p:SelfContained=true `
    -p:GenerateAppxPackageOnBuild=false `
    -p:PublishReadyToRun=false `
    -o $OutDir

Write-Host "[3/3] Done! Executable output:"
Write-Host "  $OutDir\WinFontStudio.exe"
