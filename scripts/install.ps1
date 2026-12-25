$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$arch = if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq [System.Runtime.InteropServices.Architecture]::Arm64) { 'win-arm64' } else { 'win-x64' }
$assetName = "WinFontStudio-$arch.exe"
$apiUrl = 'https://api.github.com/repos/yuantongkang/WinFontStudio/releases/latest'

Write-Host "[WinFont Studio] Fetching latest release ($arch)..." -ForegroundColor Cyan
$release = Invoke-RestMethod -Uri $apiUrl -Headers @{ 'User-Agent' = 'WinFontStudio-Installer' }
$asset = $release.assets | Where-Object { $_.name -eq $assetName } | Select-Object -First 1
if (-not $asset) {
    throw "Asset $assetName not found in release $($release.tag_name)"
}

$destDir = Join-Path $env:USERPROFILE 'Downloads'
New-Item -ItemType Directory -Force -Path $destDir | Out-Null
$destPath = Join-Path $destDir 'WinFontStudio.exe'

Write-Host "[WinFont Studio] Downloading $($release.tag_name) ($assetName) -> $destPath ..." -ForegroundColor Cyan
Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $destPath -UseBasicParsing

Write-Host "[WinFont Studio] Launching $destPath ..." -ForegroundColor Green
Start-Process -FilePath $destPath
