$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$backendDir = Join-Path $root "backend"
$backendSln = Join-Path $backendDir "EsCode.sln"
$backendProj = Join-Path $backendDir "EsCode.Api\EsCode.Api.csproj"
$backendExe = Join-Path $backendDir "EsCode.Api\bin\Debug\net10.0\EsCode.Api.exe"
$desktopDir = Join-Path $root "desktop"
$desktopNodeModules = Join-Path $desktopDir "node_modules"
$desktopDistIndex = Join-Path $desktopDir "dist\index.html"
$apiUrl = "http://127.0.0.1:5188"

# 0. Prerequisite checks (for fresh clones on any PC)
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host "[ERROR] .NET 10 SDK not found. Please install .NET 10 SDK from https://dotnet.microsoft.com/download" -ForegroundColor Red
    Read-Host "Press Enter to exit"
    exit 1
}
if (-not (Get-Command node -ErrorAction SilentlyContinue) -or -not (Get-Command npm -ErrorAction SilentlyContinue)) {
    Write-Host "[ERROR] Node.js / npm not found. Please install Node.js 20+ from https://nodejs.org/" -ForegroundColor Red
    Read-Host "Press Enter to exit"
    exit 1
}

# Per-launch API session token shared by the backend and the desktop app (the API rejects requests
# without it). It travels only through the environment: never on a command line, never printed.
if (-not $env:ESCODE_API_TOKEN) {
    $tokenBytes = New-Object byte[] 32
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($tokenBytes)
    $env:ESCODE_API_TOKEN = -join ($tokenBytes | ForEach-Object { $_.ToString("x2") })
}

# True when the backend on $apiUrl holds our token. The token itself is never sent: the backend answers a random
# challenge with HMAC-SHA256(SHA-256(token), "challenge:port"), so a foreign program on the port learns nothing.
function Test-BackendAcceptsToken {
    try {
        $challengeBytes = New-Object byte[] 32
        [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($challengeBytes)
        $challenge = -join ($challengeBytes | ForEach-Object { $_.ToString("x2") })
        $port = ([Uri]$apiUrl).Port
        $resp = Invoke-RestMethod -Uri "$apiUrl/api/health?challenge=$challenge" -TimeoutSec 2
        $key = [System.Security.Cryptography.SHA256]::Create().ComputeHash([System.Text.Encoding]::UTF8.GetBytes($env:ESCODE_API_TOKEN))
        $hmac = New-Object System.Security.Cryptography.HMACSHA256 (, $key)
        $expected = -join ($hmac.ComputeHash([System.Text.Encoding]::UTF8.GetBytes("${challenge}:$port")) | ForEach-Object { $_.ToString("x2") })
        return ($resp.proof -is [string]) -and ($resp.proof -ceq $expected)
    } catch {
        return $false
    }
}

function Test-Backend {
    try {
        $resp = Invoke-RestMethod -Uri "$apiUrl/api/health" -TimeoutSec 2
        return ($resp.status -eq "ok")
    } catch {
        return $false
    }
}

# 1. Auto-build .NET backend if not built yet (fresh clone)
if (-not (Test-Path $backendExe)) {
    Write-Host "[Setup 1/3] Building .NET 10 Backend (first run)..." -ForegroundColor Yellow
    Push-Location $backendDir
    dotnet build $backendSln --nologo
    if ($LASTEXITCODE -ne 0) {
        Pop-Location
        Write-Host "[ERROR] Backend build failed." -ForegroundColor Red
        Read-Host "Press Enter to exit"
        exit 1
    }
    Pop-Location
}

# 2. Auto-install Desktop npm dependencies if missing (fresh clone)
if (-not (Test-Path $desktopNodeModules)) {
    Write-Host "[Setup 2/3] Installing Desktop dependencies (npm install - first run)..." -ForegroundColor Yellow
    Push-Location $desktopDir
    npm install
    if ($LASTEXITCODE -ne 0) {
        Pop-Location
        Write-Host "[ERROR] npm install failed." -ForegroundColor Red
        Read-Host "Press Enter to exit"
        exit 1
    }
    Pop-Location
}

# 3. Auto-build Desktop production bundle if missing (fresh clone)
if (-not (Test-Path $desktopDistIndex)) {
    Write-Host "[Setup 3/3] Building Desktop UI bundle (npm run build - first run)..." -ForegroundColor Yellow
    Push-Location $desktopDir
    npm run build
    if ($LASTEXITCODE -ne 0) {
        Pop-Location
        Write-Host "[ERROR] Desktop build failed." -ForegroundColor Red
        Read-Host "Press Enter to exit"
        exit 1
    }
    Pop-Location
}

if (-not (Test-Backend)) {
    Write-Host "[1/2] Starting EsCode.Api (.NET 10 SOLID Backend) on $apiUrl..." -ForegroundColor Cyan
    if (Test-Path $backendExe) {
        Start-Process -FilePath $backendExe -ArgumentList "--urls", $apiUrl -WorkingDirectory (Split-Path $backendProj) -WindowStyle Hidden
    } else {
        Start-Process -FilePath "dotnet" -ArgumentList "run", "--project", $backendProj, "--urls", $apiUrl -WorkingDirectory (Split-Path $backendProj) -WindowStyle Hidden
    }

    for ($i = 0; $i -lt 40; $i++) {
        if (Test-Backend) { break }
        Start-Sleep -Milliseconds 400
    }
}

if (-not (Test-BackendAcceptsToken)) {
    Write-Host "[ERROR] The backend on $apiUrl is not running or was started with a different session token. Stop any other EsCode.Api process and try again." -ForegroundColor Red
    Read-Host "Press Enter to exit"
    exit 1
}

Write-Host "[2/2] Launching EsCode Electron Desktop IDE..." -ForegroundColor Green
Set-Location $desktopDir
$env:ESCODE_USE_DIST = "1"
$env:ESCODE_API_URL = $apiUrl
& ".\node_modules\.bin\electron.cmd" .
