param([Parameter(Mandatory)][string]$Executable)
$ErrorActionPreference = 'Stop'
dotnet build tests/StreamProbe -c Release
if ($LASTEXITCODE -ne 0) { throw 'Client build failed' }
$log = Join-Path ([IO.Path]::GetTempPath()) "TelemetryParity-$([Guid]::NewGuid())/Game.log"
$sim = Start-Process -FilePath $Executable -ArgumentList '--headless','--parity-log',"`"$log`"" -WindowStyle Hidden -PassThru
try {
    dotnet run --no-build --project tests/StreamProbe -c Release -- --parity
    if ($LASTEXITCODE -ne 0) { throw 'Simulator stream check failed' }
    $deadline = [DateTime]::UtcNow.AddSeconds(12)
    do {
        $events = @(Get-Content -LiteralPath $log)
        if ($events.Count -ge 7) { break }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    foreach ($tag in @('Join PU','RequestLocationInventory','Quantum Drive Arrived','Channel Disconnected')) {
        if (!($events -match "<$tag>")) { throw "Missing synthetic Game.log event $tag" }
    }
    if (!($events -match 'Incapacitated') -or !($events -match 'The bed has restored')) {
        throw 'Missing downed/recovery events'
    }
} finally {
    if (!$sim.HasExited) { Stop-Process -Id $sim.Id; $sim.WaitForExit() }
    if (Test-Path -LiteralPath $log) { Remove-Item -LiteralPath $log }
    $folder = Split-Path -Parent $log
    if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder }
}$coverageLog = Join-Path ([IO.Path]::GetTempPath()) "TelemetryCoverage-$([Guid]::NewGuid())/Game.log"
$coverage = Start-Process -FilePath $Executable -ArgumentList '--headless','--schema-coverage','--parity-log',"`"$coverageLog`"" -WindowStyle Hidden -PassThru
try {
    dotnet run --no-build --project tests/StreamProbe -c Release -- --schema-coverage
    if ($LASTEXITCODE -ne 0) { throw 'Simulator schema coverage check failed' }
} finally {
    if (!$coverage.HasExited) { Stop-Process -Id $coverage.Id; $coverage.WaitForExit() }
    if (Test-Path -LiteralPath $coverageLog) { Remove-Item -LiteralPath $coverageLog }
    $folder = Split-Path -Parent $coverageLog
    if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder }
}
