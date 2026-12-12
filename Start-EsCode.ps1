$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$backendProj = Join-Path $root "backend\EsCode.Api\EsCode.Api.csproj"
$backendExe = Join-Path $root "backend\EsCode.Api\bin\Debug\net10.0\EsCode.Api.exe"
$desktopDir = Join-Path $root "desktop"
$apiUrl = "http://127.0.0.1:5188"

function Test-Backend {
    try {
        $resp = Invoke-RestMethod -Uri "$apiUrl/api/health" -TimeoutSec 2
        return ($resp.status -eq "ok")
    } catch {
        return $false
    }
}

if (-not (Test-Backend)) {
    Write-Host "[1/2] Starting EsCode.Api (.NET 10 SOLID Backend) on $apiUrl..." -ForegroundColor Cyan
    if (Test-Path $backendExe) {
        Start-Process -FilePath $backendExe -ArgumentList "--urls", $apiUrl -WorkingDirectory (Split-Path $backendProj) -WindowStyle Hidden
    } else {
        Start-Process -FilePath "dotnet" -ArgumentList "run", "--project", $backendProj, "--urls", $apiUrl -WorkingDirectory (Split-Path $backendProj) -WindowStyle Hidden
    }

    for ($i = 0; $i -lt 30; $i++) {
        if (Test-Backend) { break }
        Start-Sleep -Milliseconds 400
    }
}

Write-Host "[2/2] Launching EsCode Electron Desktop IDE..." -ForegroundColor Green
Set-Location $desktopDir
$env:ESCODE_USE_DIST = "1"
$env:ESCODE_API_URL = $apiUrl
& ".\node_modules\.bin\electron.cmd" .
