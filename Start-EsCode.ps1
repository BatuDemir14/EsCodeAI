# EsCode AI IDE - Windows launcher (Start-EsCode.bat runs this with Windows PowerShell 5.1; PowerShell 7 works too).
# Builds what is missing on first run, starts the backend, opens the Electron window and stops the backend it
# started when the window is closed.
#
#   Start-EsCode.bat                                  normal start
#   powershell -File Start-EsCode.ps1 -SmokeTest      check without a window: build the backend if needed, start it
#                                                     with a new token and a throw-away data folder, verify its
#                                                     token proof, call the API (desktop/scripts/smoke-api.mjs),
#                                                     stop it and check that no backend process is left. Exit 0 = OK.
#
# Keep this file ASCII and compatible with Windows PowerShell 5.1: no ?? / ?: operators, no ::new(), and every
# Invoke-RestMethod with -UseBasicParsing.
param(
    [switch]$SmokeTest
)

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

function Exit-WithError([string]$message) {
    Write-Host "[ERROR] $message" -ForegroundColor Red
    if (-not $SmokeTest) { Read-Host "Press Enter to exit" | Out-Null }
    exit 1
}

function New-RandomHex {
    $bytes = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return -join ($bytes | ForEach-Object { $_.ToString("x2") })
}

function Get-FreeLoopbackPort {
    $listener = New-Object System.Net.Sockets.TcpListener ([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { return $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}

# 0. Prerequisite checks (for fresh clones on any PC)
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Exit-WithError ".NET 10 SDK not found. Please install .NET 10 SDK from https://dotnet.microsoft.com/download"
}
if (-not (Get-Command node -ErrorAction SilentlyContinue) -or -not (Get-Command npm -ErrorAction SilentlyContinue)) {
    Exit-WithError "Node.js / npm not found. Please install Node.js 20+ from https://nodejs.org/"
}

# Per-launch API session token shared by the backend and the desktop app (the API rejects requests
# without it). It travels only through the environment: never on a command line, never printed.
# The smoke test always uses a new one.
if ($SmokeTest -or -not $env:ESCODE_API_TOKEN) {
    $env:ESCODE_API_TOKEN = New-RandomHex
}

# True when the backend on $apiUrl holds our token. The token itself is never sent: the backend answers a random
# challenge with HMAC-SHA256(SHA-256(token), "challenge:port"), so a foreign program on the port learns nothing.
function Test-BackendAcceptsToken {
    try {
        $challenge = New-RandomHex
        $port = ([Uri]$apiUrl).Port
        $resp = Invoke-RestMethod -UseBasicParsing -Uri "$apiUrl/api/health?challenge=$challenge" -TimeoutSec 5
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try { $key = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($env:ESCODE_API_TOKEN)) } finally { $sha.Dispose() }
        $hmac = New-Object System.Security.Cryptography.HMACSHA256 (, $key)
        try {
            $mac = $hmac.ComputeHash([System.Text.Encoding]::UTF8.GetBytes("${challenge}:$port"))
        } finally { $hmac.Dispose() }
        $expected = -join ($mac | ForEach-Object { $_.ToString("x2") })
        return ($resp.proof -is [string]) -and ($resp.proof -ceq $expected)
    } catch {
        return $false
    }
}

function Test-Backend {
    try {
        $resp = Invoke-RestMethod -UseBasicParsing -Uri "$apiUrl/api/health" -TimeoutSec 2
        return ($resp.status -eq "ok")
    } catch {
        return $false
    }
}

# Every process below $processId (by parent process id), deepest last.
function Get-ProcessTree([int]$processId) {
    $all = @(Get-CimInstance Win32_Process | Select-Object ProcessId, ParentProcessId, Name)
    $found = @()
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($processId)
    while ($queue.Count -gt 0) {
        $current = $queue.Dequeue()
        foreach ($p in $all) {
            if ($p.ParentProcessId -eq $current -and $p.ProcessId -ne $current -and $found.ProcessId -notcontains $p.ProcessId) {
                $found += $p
                $queue.Enqueue($p.ProcessId)
            }
        }
    }
    return $found
}

# Ends the backend and everything it started (language servers, MCP servers, terminal commands).
function Stop-BackendTree($process) {
    if ($null -eq $process -or $process.HasExited) { return }
    & taskkill.exe /PID $process.Id /T /F 2>&1 | Out-Null
    if (-not $process.WaitForExit(10000)) {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }
}

# A backend that an older launcher left running holds 5188 with a token nobody has any more. One that this
# checkout built and whose parent (the launcher that started it) is gone is stopped; others are only reported.
function Stop-OrphanedBackend {
    $stopped = $false
    $candidates = @(Get-CimInstance Win32_Process -Filter "Name = 'EsCode.Api.exe'")
    foreach ($p in $candidates) {
        if (-not $p.ExecutablePath -or $p.ExecutablePath -ne $backendExe) { continue }
        $parentAlive = $null -ne (Get-Process -Id $p.ParentProcessId -ErrorAction SilentlyContinue)
        if ($parentAlive) {
            Write-Host "EsCode.Api (pid $($p.ProcessId)) of another running EsCode window is using the backend port." -ForegroundColor Yellow
            continue
        }
        Write-Host "Stopping EsCode.Api left over from an earlier start (pid $($p.ProcessId))..." -ForegroundColor Yellow
        & taskkill.exe /PID $p.ProcessId /T /F 2>&1 | Out-Null
        $stopped = $true
    }
    if ($stopped) { Start-Sleep -Milliseconds 800 }
    return $stopped
}

# Starts the built backend (or `dotnet run` without a build) hidden, on $apiUrl, and returns the process.
function Start-Backend([hashtable]$extraEnv) {
    $saved = @{}
    foreach ($name in $extraEnv.Keys) {
        $saved[$name] = [Environment]::GetEnvironmentVariable($name, "Process")
        [Environment]::SetEnvironmentVariable($name, $extraEnv[$name], "Process")
    }
    try {
        $workDir = Split-Path $backendProj
        if (Test-Path $backendExe) {
            return Start-Process -FilePath $backendExe -ArgumentList "--urls", $apiUrl -WorkingDirectory $workDir -WindowStyle Hidden -PassThru
        }
        # Windows PowerShell joins -ArgumentList with spaces and quotes nothing: a path with spaces needs quotes.
        return Start-Process -FilePath "dotnet" -ArgumentList "run", "--project", "`"$backendProj`"", "--urls", $apiUrl -WorkingDirectory $workDir -WindowStyle Hidden -PassThru
    } finally {
        foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name], "Process") }
    }
}

function Wait-Backend($process, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-Backend) { return $true }
        if ($null -ne $process -and $process.HasExited) { return $false }
        Start-Sleep -Milliseconds 400
    }
    return $false
}

# True when a file below $dir (recursively unless -Shallow) matching $patterns changed after $stamp. Build output,
# dependencies, hidden folders and the test projects are not sources of the app.
function Find-NewerFile([string]$dir, [string[]]$patterns, [datetime]$stamp, [switch]$Shallow) {
    foreach ($item in @(Get-ChildItem -LiteralPath $dir -Force -ErrorAction SilentlyContinue)) {
        if ($item.PSIsContainer) {
            if ($Shallow -or $item.Name -match '^(bin|obj|node_modules|dist|release|build|\..*|EsCode\.Tests.*|EsCode\.Benchmarks)$') { continue }
            if (Find-NewerFile $item.FullName $patterns $stamp) { return $true }
        } elseif ($item.LastWriteTimeUtc -gt $stamp) {
            foreach ($pattern in $patterns) { if ($item.Name -like $pattern) { return $true } }
        }
    }
    return $false
}

# True when $target is missing or older than a source (e.g. after `git pull`).
function Test-OutOfDate([string]$target, [string]$dir, [string[]]$patterns, [switch]$Shallow) {
    if (-not (Test-Path -LiteralPath $target)) { return $true }
    $stamp = (Get-Item -LiteralPath $target).LastWriteTimeUtc
    return (Find-NewerFile $dir $patterns $stamp -Shallow:$Shallow)
}

# A backend that an older launcher left running would hold 5188 and lock EsCode.Api.exe against the build below.
if (-not $SmokeTest -and (Test-Backend) -and -not (Test-BackendAcceptsToken)) {
    Stop-OrphanedBackend | Out-Null
}

# 1. Build the .NET backend on first run and whenever its sources changed (e.g. after `git pull`)
if (Test-OutOfDate $backendExe $backendDir @("*.cs", "*.csproj", "*.props", "*.targets", "appsettings*.json")) {
    Write-Host "[Setup 1/3] Building .NET 10 Backend..." -ForegroundColor Yellow
    Push-Location $backendDir
    dotnet build $backendSln --nologo
    $buildExit = $LASTEXITCODE
    Pop-Location
    if ($buildExit -ne 0) { Exit-WithError "Backend build failed." }
}

if ($SmokeTest) {
    # Own port, own token, own data folder (a name with spaces and Turkish characters): nothing of a real
    # installation is used or changed.
    $apiUrl = "http://127.0.0.1:$(Get-FreeLoopbackPort)"
    $turkish = -join ([char[]](0x011F, 0x00FC, 0x015F, 0x0131, 0x0130))
    $smokeRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("escode smoke $turkish " + (New-RandomHex).Substring(0, 8))
    $dataDir = Join-Path $smokeRoot "data"
    $workDir = Join-Path $smokeRoot "work"
    New-Item -ItemType Directory -Path $dataDir, $workDir -Force | Out-Null
    Write-Host "[Smoke] PowerShell $($PSVersionTable.PSVersion) ($($PSVersionTable.PSEdition)); backend on $apiUrl; data in $dataDir"

    $backend = $null
    $failure = $null
    try {
        $backend = Start-Backend @{ ESCODE_DATA_DIR = $dataDir; ESCODE_PARENT_PID = "$PID" }
        if (-not (Wait-Backend $backend 90)) { throw "The backend did not answer /api/health within 90 s." }
        if (-not (Test-BackendAcceptsToken)) { throw "The backend did not prove that it holds the session token." }
        Write-Host "  ok  token proof (HMAC-SHA256)"

        $env:ESCODE_API_URL = $apiUrl
        & node (Join-Path $desktopDir "scripts\smoke-api.mjs") --work-dir $workDir
        if ($LASTEXITCODE -ne 0) { throw "The API smoke test failed." }
        if (@(Get-ChildItem -LiteralPath $dataDir -Force).Count -eq 0) { throw "The backend wrote nothing to ESCODE_DATA_DIR." }
        Write-Host "  ok  data written to the isolated ESCODE_DATA_DIR"
    } catch {
        $failure = $_.Exception.Message
    } finally {
        $children = @()
        if ($null -ne $backend -and -not $backend.HasExited) { $children = @(Get-ProcessTree $backend.Id) }
        Stop-BackendTree $backend
    }

    if ($null -eq $failure -and $null -ne $backend) {
        Start-Sleep -Milliseconds 500
        $left = @()
        if (Get-Process -Id $backend.Id -ErrorAction SilentlyContinue) { $left += "EsCode.Api ($($backend.Id))" }
        foreach ($c in $children) {
            if (Get-Process -Id $c.ProcessId -ErrorAction SilentlyContinue) { $left += "$($c.Name) ($($c.ProcessId))" }
        }
        if ($left.Count -gt 0) { $failure = "Processes left after stopping the backend: $($left -join ', ')" }
        elseif (Test-Backend) { $failure = "Something still answers on $apiUrl after the backend was stopped." }
        else { Write-Host "  ok  backend stopped, no process left ($($children.Count) child process(es) checked)" }
    }

    # The data folder must be deletable once the backend is gone (no file left locked).
    $removed = $false
    for ($i = 0; $i -lt 10 -and -not $removed; $i++) {
        try { Remove-Item -LiteralPath $smokeRoot -Recurse -Force; $removed = $true } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $removed -and $null -eq $failure) { $failure = "The smoke data folder is still locked: $smokeRoot" }

    if ($null -ne $failure) { Exit-WithError "Smoke test failed: $failure" }
    Write-Host "[Smoke] OK" -ForegroundColor Green
    exit 0
}

# 2. Install the desktop dependencies on first run and whenever package-lock.json changed
$installedLock = Join-Path $desktopNodeModules ".package-lock.json"
$lockChanged = (Test-Path $installedLock) -and ((Get-Item (Join-Path $desktopDir "package-lock.json")).LastWriteTimeUtc -gt (Get-Item $installedLock).LastWriteTimeUtc)
if (-not (Test-Path $desktopNodeModules) -or $lockChanged) {
    Write-Host "[Setup 2/3] Installing Desktop dependencies (npm install)..." -ForegroundColor Yellow
    Push-Location $desktopDir
    npm install
    $installExit = $LASTEXITCODE
    Pop-Location
    if ($installExit -ne 0) { Exit-WithError "npm install failed." }
}

# 3. Build the desktop UI bundle on first run and whenever its sources changed
$uiOutOfDate = (Test-OutOfDate $desktopDistIndex (Join-Path $desktopDir "src") @("*")) -or
    (Test-OutOfDate $desktopDistIndex $desktopDir @("index.html", "package.json", "vite.config.ts", "tsconfig.json", "csp.mjs") -Shallow)
if ($uiOutOfDate) {
    Write-Host "[Setup 3/3] Building Desktop UI bundle (npm run build)..." -ForegroundColor Yellow
    Push-Location $desktopDir
    npm run build
    $uiExit = $LASTEXITCODE
    Pop-Location
    if ($uiExit -ne 0) { Exit-WithError "Desktop build failed." }
}

$backend = $null
if (-not (Test-Backend)) {
    Write-Host "[1/2] Starting EsCode.Api (.NET 10 SOLID Backend) on $apiUrl..." -ForegroundColor Cyan
    # ESCODE_PARENT_PID: the backend stops itself when this window is closed.
    $backend = Start-Backend @{ ESCODE_PARENT_PID = "$PID" }
    Wait-Backend $backend 60 | Out-Null
}

if (-not (Test-BackendAcceptsToken)) {
    Stop-BackendTree $backend
    Exit-WithError "The backend on $apiUrl is not running or was started with a different session token. Stop any other EsCode.Api process and try again."
}

Write-Host "[2/2] Launching EsCode Electron Desktop IDE..." -ForegroundColor Green
Set-Location $desktopDir
$env:ESCODE_USE_DIST = "1"
$env:ESCODE_API_URL = $apiUrl
try {
    & ".\node_modules\.bin\electron.cmd" .
} finally {
    if ($null -ne $backend -and -not $backend.HasExited) {
        Write-Host "Stopping EsCode.Api (pid $($backend.Id))..."
        Stop-BackendTree $backend
    }
}
