param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$AppProj = Join-Path $Root 'src\WinFontStudio.App\WinFontStudio.App.csproj'
$TestProj = Join-Path $Root 'tests\WinFontStudio.Core.Tests\WinFontStudio.Core.Tests.csproj'
$PackerProj = Join-Path $Root 'tools\PayloadPacker\PayloadPacker.csproj'
$LauncherProj = Join-Path $Root 'src\WinFontStudio.Launcher\WinFontStudio.Launcher.csproj'
$ArtifactsRoot = Join-Path $Root 'artifacts'
$PayloadDir = Join-Path $ArtifactsRoot "payload\$Runtime-$Configuration"
$PayloadFile = Join-Path $ArtifactsRoot "payload-$Runtime-$Configuration.bin"
$LauncherDir = Join-Path $ArtifactsRoot "launcher-$Runtime-$Configuration"
$OutDir = Join-Path $ArtifactsRoot "$Runtime-$Configuration"
$platform = if ($Runtime -eq 'win-arm64') { 'ARM64' } else { 'x64' }

if (-not $SkipTests) {
    Write-Host "[1/4] Running WinFontStudio.Core unit tests..."
    dotnet test $TestProj -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw '核心测试失败，已停止打包。' }
}

Write-Host "[2/4] Publishing WinUI 3 App ($Runtime / $Configuration)..."
if (Test-Path $PayloadDir) { Remove-Item -Recurse -Force $PayloadDir }
dotnet publish $AppProj `
    -c $Configuration `
    -r $Runtime `
    -p:Platform=$platform `
    -p:WindowsPackageType=None `
    -p:WindowsAppSDKSelfContained=true `
    -p:SelfContained=true `
    -p:PublishTrimmed=true `
    -p:TrimMode=partial `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:GenerateAppxPackageOnBuild=false `
    -p:PublishReadyToRun=false `
    -o $PayloadDir
if ($LASTEXITCODE -ne 0) { throw 'WinUI 发布失败。' }

Write-Host "[3/4] Packing compressed payload..."
dotnet run --project $PackerProj -c Release -- $PayloadDir $PayloadFile
if ($LASTEXITCODE -ne 0) { throw '应用资源打包失败。' }

Write-Host "[4/4] Building NativeAOT single-file EXE..."
dotnet publish $LauncherProj `
    -c Release `
    -r $Runtime `
    -p:PublishAot=true `
    -p:PayloadPath=$PayloadFile `
    -o $LauncherDir
if ($LASTEXITCODE -ne 0) { throw '启动器发布失败。' }

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$finalExe = Join-Path $OutDir 'WinFontStudio.exe'
Copy-Item -LiteralPath (Join-Path $LauncherDir 'WinFontStudio.exe') -Destination $finalExe -Force
$sizeMB = [math]::Round((Get-Item $finalExe).Length / 1MB, 2)
Write-Host "Done! Single-file EXE: $finalExe (${sizeMB} MB)"
