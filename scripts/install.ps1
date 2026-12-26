$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$arch = if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq [System.Runtime.InteropServices.Architecture]::Arm64) { 'win-arm64' } else { 'win-x64' }
$assetName = "WinFontStudio-$arch.exe"
$latest = 'https://github.com/yuantongkang/WinFontStudio/releases/latest/download'

$destDir = Join-Path $env:USERPROFILE 'Downloads'
New-Item -ItemType Directory -Force -Path $destDir | Out-Null
$destPath = Join-Path $destDir 'WinFontStudio.exe'

Write-Host "[WinFont Studio] 正在获取 $assetName 的官方校验值..." -ForegroundColor Cyan
$sumText = Invoke-RestMethod -Uri "$latest/SHA256SUMS.txt" -TimeoutSec 30
if ($sumText -is [byte[]]) { $sumText = [Text.Encoding]::UTF8.GetString($sumText) }
$pattern = '(?im)^([a-f0-9]{64})[ \t]+\*?' + [regex]::Escape($assetName) + '\r?$'
if ($sumText -notmatch $pattern) { throw "没有找到 $assetName 的校验值。" }
$expected = $Matches[1]
$temp = Join-Path $destDir ('.WinFontStudio-' + [guid]::NewGuid().ToString('N') + '.tmp')
try {
    foreach ($prefix in @('https://gh-proxy.com/', 'https://ghproxy.net/', '')) {
        $url = "$prefix$latest/$assetName"
        Write-Host "[WinFont Studio] 正在从 $(([uri]$url).Host) 下载 $assetName..." -ForegroundColor Cyan
        try {
            Invoke-WebRequest -Uri $url -OutFile $temp -UseBasicParsing -TimeoutSec 120
            if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $expected) { throw '下载文件校验失败。' }
            break
        } catch {
            if (-not $prefix) { throw }
            Write-Warning '当前镜像不可用或校验失败，正在切换线路。'
        }
    }
    if (Test-Path -LiteralPath $destPath) { [IO.File]::Replace($temp, $destPath, [NullString]::Value) }
    else { [IO.File]::Move($temp, $destPath) }
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force }
}

Write-Host "[WinFont Studio] 校验通过，正在启动 $destPath ..." -ForegroundColor Green
Start-Process -FilePath $destPath
