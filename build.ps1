# Build + tự kiểm tra + publish VTQTActivity.exe (một file, tự chứa .NET) vào dist\agent\.
#
#   .\build.ps1                                   máy có .NET 8 SDK trên PATH
#   .\build.ps1 -Dotnet E:\dotnet8win\dotnet\dotnet.exe -CacheRoot E:\    máy ổ C: đầy: mọi cache để trên E:
param(
    [string]$Dotnet = 'dotnet',
    [string]$CacheRoot = ''
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
[Console]::OutputEncoding = [Text.Encoding]::UTF8   # để đọc đúng tiếng Việt từ VTQTActivity.exe

if ($CacheRoot) {
    $h = Join-Path $CacheRoot 'dotnet-home'
    $env:DOTNET_CLI_HOME = $h
    $env:NUGET_PACKAGES = Join-Path $CacheRoot 'nuget-packages'
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $CacheRoot 'nuget-http-cache'
    $env:APPDATA = Join-Path $h 'AppData'
    $env:LOCALAPPDATA = Join-Path $h 'LocalAppData'
    $env:TEMP = $env:TMP = Join-Path $CacheRoot 'tmp'
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $CacheRoot 'tmp'
    foreach ($d in $env:NUGET_PACKAGES, $env:NUGET_HTTP_CACHE_PATH, $env:APPDATA, $env:LOCALAPPDATA, $env:TEMP) {
        New-Item -ItemType Directory -Force $d | Out-Null
    }
}
if ($Dotnet -ne 'dotnet') { $env:DOTNET_ROOT = Split-Path $Dotnet; $env:DOTNET_MULTILEVEL_LOOKUP = '0' }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

function Invoke-Step([string]$name, [scriptblock]$cmd) {
    Write-Host "== $name" -ForegroundColor Cyan
    & $cmd
    if ($LASTEXITCODE -ne 0) { throw "$name thất bại (mã $LASTEXITCODE)" }
}

Invoke-Step 'build agent' { & $Dotnet build "$root\agent\VTQTActivity.csproj" -c Release --nologo -v q }
Invoke-Step 'build tools\ocr-test' { & $Dotnet build "$root\tools\ocr-test\OcrTest.csproj" -c Release --nologo -v q }
Invoke-Step 'tự kiểm tra' { & "$root\agent\bin\Release\net8.0-windows\win-x64\VTQTActivity.exe" --selfcheck | Out-Host }
Invoke-Step 'publish agent' { & $Dotnet publish "$root\agent\VTQTActivity.csproj" -c Release --nologo -v q -o "$root\dist\agent" }

$exe = Join-Path $root 'dist\agent\VTQTActivity.exe'
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash
"$hash  VTQTActivity.exe" | Set-Content -Encoding ascii (Join-Path $root 'dist\agent\VTQTActivity.exe.sha256')
Write-Host ("Xong: {0} ({1:N1} MB)  SHA256 {2}" -f $exe, ((Get-Item $exe).Length / 1MB), $hash) -ForegroundColor Green
