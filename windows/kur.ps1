# ClaudeKota (Windows) — derler, %LOCALAPPDATA%\ClaudeKota\app altına kurar ve açar.
# Gerekli: .NET 8 SDK (https://dotnet.microsoft.com/download) ve Microsoft Edge WebView2 Runtime
# (Windows 10/11'de genellikle zaten kuruludur).
# Çalıştırmak için:  powershell -ExecutionPolicy Bypass -File kur.ps1

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$hedef = Join-Path $env:LOCALAPPDATA 'ClaudeKota\app'
Get-Process ClaudeKota -ErrorAction SilentlyContinue | Stop-Process -Force

Write-Host 'Derleniyor…'
dotnet publish ClaudeKota.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $hedef
if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız' }

Start-Process (Join-Path $hedef 'ClaudeKota.exe')
Write-Host "Kuruldu: $hedef\ClaudeKota.exe"
