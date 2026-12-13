$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

Write-Host "1/3 - A limpar pasta temporaria de publicacao..." -ForegroundColor Cyan
if (Test-Path "publish-dist") { Remove-Item -Recurse -Force "publish-dist" }

Write-Host "2/3 - A compilar ChainZViewHub (win-x64, self-contained .NET 10)..." -ForegroundColor Cyan
dotnet publish -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false `
    -p:DebugType=none `
    -o "publish-dist"

Write-Host "3/3 - A procurar compilador Inno Setup (ISCC.exe)..." -ForegroundColor Cyan
$candidates = @(
    "C:\Program Files\Inno Setup 7\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    throw "ISCC.exe nao encontrado. Instala o Inno Setup 7 com: winget install --id JRSoftware.InnoSetup.7 -e"
}

Write-Host "A gerar instalador com: $iscc" -ForegroundColor Green
& $iscc "ChainZViewHub.iss"

Write-Host "`nInstalador pronto em: E:\Twitch\ChainZViewHub\Installer\" -ForegroundColor Cyan
