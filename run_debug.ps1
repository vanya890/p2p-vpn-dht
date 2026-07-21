cd S:\Work\p2p-vpn-dht
Write-Host "Starting application..." -ForegroundColor Yellow
try {
    $proc = Start-Process -FilePath "dotnet" -ArgumentList "run", "--project", "P2pVpnDht\P2pVpnDht.csproj", "-c", "Debug", "--no-build" -PassThru -WindowStyle Normal -RedirectStandardOutput "stdout.txt" -RedirectStandardError "stderr.txt" -Wait
    Write-Host "Process exited with code: $($proc.ExitCode)" -ForegroundColor Cyan
    if (Test-Path "stdout.txt") {
        Write-Host "`n=== STDOUT ===" -ForegroundColor Cyan
        Get-Content "stdout.txt" -Tail 50
    }
    if (Test-Path "stderr.txt") {
        Write-Host "`n=== STDERR ===" -ForegroundColor Red
        Get-Content "stderr.txt" -Tail 50
    }
} catch {
    Write-Host "EXCEPTION: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host $_.Exception.StackTrace -ForegroundColor Yellow
}
