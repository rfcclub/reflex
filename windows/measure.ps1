# Start only a preview owned by this probe. Keep the persistent hc server alive.
[CmdletBinding()]
param(
    [ValidateRange(1, 30)][int]$Samples = 3,
    [ValidateRange(1, 120)][int]$Seconds = 10
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$exe = Join-Path $PSScriptRoot 'native/App/bin/Release/net10.0-windows10.0.19041.0/win-x64/Reflex.exe'
$runtime = Join-Path $PSScriptRoot '.runtime'
$hc = Join-Path $runtime 'hc/herdr-core.exe'
$cpuCount = [Environment]::ProcessorCount

if (!('ReflexProbe.Display' -as [type])) {
    Add-Type -Namespace ReflexProbe -Name Display -MemberDefinition @"
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetDpiForWindow(System.IntPtr window);
"@
}

function Get-CoreStatus {
    $old = @{}
    try {
        foreach ($name in 'HC_SESSION','HC_SOCKET','HC_TERMINAL_ID') {
            $old[$name] = [Environment]::GetEnvironmentVariable($name)
        }
        $env:HC_SESSION = 'reflex-win'
        $env:HC_SOCKET = $null
        $env:HC_TERMINAL_ID = $null
        & $hc server status --json | ConvertFrom-Json
    } finally {
        foreach ($name in $old.Keys) { [Environment]::SetEnvironmentVariable($name, $old[$name]) }
    }
}

function Measure-Preview([int]$Index) {
    if (Get-Process -Name Reflex -ErrorAction Ignore) {
        throw 'A preview is already running. Close it before measuring.'
    }
    $key = [guid]::NewGuid().ToString('N')
    $ready = [Threading.EventWaitHandle]::new($false, 'ManualReset', "Local\Reflex.Paint.$key")
    $gui = $daemon = $core = $null
    try {
        $info = [Diagnostics.ProcessStartInfo]::new($exe)
        $info.WorkingDirectory = $PSScriptRoot
        $info.Environment['REFLEX_RUNTIME_DIR'] = $runtime
        $info.WindowStyle = 'Hidden'
        $info.ArgumentList.Add("--measure=$key")
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $gui = [Diagnostics.Process]::Start($info)
        $handleMs = $null
        do {
            $gui.Refresh()
            if ($gui.HasExited) { throw "Reflex exited with $($gui.ExitCode)" }
            if ($null -eq $handleMs -and $gui.MainWindowHandle -ne 0) { $handleMs = $clock.ElapsedMilliseconds }
            if ($clock.Elapsed.TotalSeconds -gt 20) { throw 'No connected inventory frame. Check hc and rebuild Release.' }
        } until ($ready.WaitOne(15))
        $paintMs = $clock.ElapsedMilliseconds
        $gui.Refresh()
        if (!$gui.MainWindowHandle) { throw 'Missing preview window' }
        $dpi = [ReflexProbe.Display]::GetDpiForWindow($gui.MainWindowHandle)
        Start-Sleep -Seconds 4
        $child = @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($gui.Id) AND Name='reflexd.exe'")
        if ($child.Count -ne 1) { throw 'Expected exactly one owned reflexd.' }
        $daemon = Get-Process -Id $child[0].ProcessId
        $server = Get-CoreStatus
        $core = Get-Process -Id $server.pid
        # An already-running profile may point to an identical, pinned hc in another checkout.
        if ($daemon.Path -ne (Join-Path $runtime 'reflexd.exe') -or
            ($core.Path -ne $hc -and (Get-FileHash -LiteralPath $core.Path).Hash -ne (Get-FileHash -LiteralPath $hc).Hash)) {
            throw 'Unexpected binary for daemon or hc. Refusing to attribute idle metrics.'
        }
        $processes = [ordered]@{ Gui = $gui; Daemon = $daemon; Core = $core }
        $cpu = @{}
        foreach ($name in $processes.Keys) {
            $proc = $processes[$name]
            $proc.Refresh()
            $cpu[$name] = $proc.TotalProcessorTime
        }
        $interval = [Diagnostics.Stopwatch]::StartNew()
        Start-Sleep -Seconds $Seconds
        $elapsed = $interval.Elapsed.TotalSeconds
        $result = [ordered]@{
            Run = $Index; WindowHandleMs = $handleMs; InventoryFrameMs = $paintMs
            DisplayScalePercent = [math]::Round(100 * $dpi / 96)
            CoreVersion = $server.version; LiveTerminals = $server.live
        }
        foreach ($name in $processes.Keys) {
            $proc = $processes[$name]
            $proc.Refresh()
            if ($proc.HasExited) { throw "$name exited during measurement." }
            $result["$($name)Pid"] = $proc.Id
            $result["$($name)WorkingSetMiB"] = [math]::Round($proc.WorkingSet64 / 1MB, 2)
            $result["$($name)PrivateMiB"] = [math]::Round($proc.PrivateMemorySize64 / 1MB, 2)
            $result["$($name)CpuPercent"] = [math]::Round(100 * ($proc.TotalProcessorTime - $cpu[$name]).TotalSeconds / $elapsed / $cpuCount, 3)
        }
        # Private committed memory isn't private resident memory. Sample a
        # separate counter after CPU timing; never force a working-set trim.
        $resident = Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "IDProcess=$($gui.Id)" -ErrorAction SilentlyContinue
        if ($null -ne $resident.WorkingSetPrivate -and $resident.WorkingSet -ge $resident.WorkingSetPrivate) {
            $result['GuiResidentPrivateMiB'] = [math]::Round($resident.WorkingSetPrivate / 1MB, 2)
            $result['GuiResidentShareableMiB'] = [math]::Round(($resident.WorkingSet - $resident.WorkingSetPrivate) / 1MB, 2)
        }
        [pscustomobject]$result
    } finally {
        $ready.Dispose()
        if ($gui -and !$gui.HasExited) {
            [void]$gui.CloseMainWindow()
            if (!$gui.WaitForExit(5000)) { throw 'The preview did not exit cleanly. Stopping measurement.' }
        }
        if ($daemon -and !$daemon.HasExited -and !$daemon.WaitForExit(5000)) { throw 'Owned daemon did not exit.' }
        foreach ($proc in $gui, $daemon, $core) { if ($proc) { $proc.Dispose() } }
    }
}

$rows = @(foreach ($i in 1..$Samples) { Measure-Preview $i })
$rank = [int][Math]::Ceiling($Samples * 0.95) - 1
$summary = [ordered]@{}
foreach ($field in $rows[0].PSObject.Properties.Name) {
    if ($field -match '(Ms|MiB|CpuPercent)$' -and !($rows | Where-Object { $null -eq $_.$field })) {
        $summary[$field] = @($rows | ForEach-Object { $_.$field } | Sort-Object)[$rank]
    }
}
[pscustomobject]@{
    Build = 'Release x64'; Windows = [Environment]::OSVersion.Version.ToString()
    Cpu = $env:PROCESSOR_IDENTIFIER; LogicalProcessors = $cpuCount
    IntervalSeconds = $Seconds; Samples = $rows; P95NearestRank = $summary
} | ConvertTo-Json -Depth 4
