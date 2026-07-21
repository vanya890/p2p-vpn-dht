Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

cd S:\Work\p2p-vpn-dht

$exePath = "P2pVpnDht\bin\Release\net8.0-windows\win-x64\P2pVpnDht.exe"

if (-not (Test-Path $exePath)) {
    Write-Host "EXE not found at $exePath" -ForegroundColor Red
    exit 1
}

Write-Host "Starting P2P VPN DHT..." -ForegroundColor Yellow

try {
    $proc = Start-Process -FilePath $exePath -PassThru -WindowStyle Normal -RedirectStandardOutput "stdout.log" -RedirectStandardError "stderr.log" -Wait
    Write-Host "Exit code: $($proc.ExitCode)" -ForegroundColor Cyan
} catch {
    Write-Host "Exception: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host $_.Exception.StackTrace -ForegroundColor Yellow
}

Write-Host "`n=== STDOUT ===" -ForegroundColor Cyan
if (Test-Path "stdout.log") {
    Get-Content "stdout.log" -Tail 50
} else {
    Write-Host "No stdout.log"
}

Write-Host "`n=== STDERR ===" -ForegroundColor Red
if (Test-Path "stderr.log") {
    Get-Content "stderr.log" -Tail 50
} else {
    Write-Host "No stderr.log"
}

Write-Host "`n=== LOGS ===" -ForegroundColor Green
$logDir = "$env:APPDATA\P2pVpnDht\logs"
if (Test-Path $logDir) {
    Get-ChildItem -Path $logDir -Filter "*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 3 | ForEach-Object {
        Write-Host "`n--- $($_.Name) ---" -ForegroundColor Yellow
        Get-Content $_.FullName -Tail 20
    }
} else {
    Write-Host "Log directory not found: $logDir" -ForegroundColor Red
}
