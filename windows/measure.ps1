# Measure one normal launch. No thresholds are enforced by this sampling script.
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot 'native/App/bin/Release/net10.0-windows10.0.19041.0/win-x64/Reflex.exe'
$start = [Diagnostics.Stopwatch]::StartNew()
$process = Start-Process -FilePath $exe -PassThru -WindowStyle Hidden
try {
    do {
        Start-Sleep -Milliseconds 25
        $process.Refresh()
        if ($process.HasExited) { throw "Reflex exited with $($process.ExitCode)" }
        if ($start.Elapsed.TotalSeconds -gt 15) { throw 'No main window' }
    } until ($process.MainWindowHandle -ne 0)
    $ready = $start.ElapsedMilliseconds
    Start-Sleep -Seconds 4
    $process.Refresh()
    $cpu = $process.TotalProcessorTime
    $interval = [Diagnostics.Stopwatch]::StartNew()
    Start-Sleep -Seconds 10
    $process.Refresh()
    [pscustomobject]@{
        WindowHandleMs = $ready
        GuiWorkingSetMiB = [math]::Round($process.WorkingSet64 / 1MB, 2)
        GuiPrivateMiB = [math]::Round($process.PrivateMemorySize64 / 1MB, 2)
        GuiCpuPercent = [math]::Round(100 * ($process.TotalProcessorTime - $cpu).TotalSeconds / $interval.Elapsed.TotalSeconds / [Environment]::ProcessorCount, 3)
        LogicalProcessors = [Environment]::ProcessorCount
    } | Format-List
} finally {
    if (!$process.HasExited) {
        [void]$process.CloseMainWindow()
        if (!$process.WaitForExit(5000)) { Write-Warning 'Window did not exit cleanly' }
    }
}
