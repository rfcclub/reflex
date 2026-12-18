# Launch this in a new pwsh process. Optional -Mac uses an already configured SSH alias with hc installed.
param([ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9._-]*$')][string]$Mac)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:REFLEX_RUNTIME_DIR = "$PSScriptRoot/.runtime"
$env:REFLEX_HC_BINARY = "$env:REFLEX_RUNTIME_DIR/hc/herdr-core.exe"
$env:HC_SESSION = 'rxprobe' + [guid]::NewGuid().ToString('N').Substring(0,10)
$env:HC_SOCKET = $null
$env:HC_TERMINAL_ID = $null
$env:REFLEX_TEST_HC = $null
$hc = $env:REFLEX_HC_BINARY
$panes = @()
$registered = $false
try {
    $local = & $hc run --bg --label reflex.kind=claude -- (Get-Command bun.exe).Source -e 'process.stdin.pipe(process.stdout)' | ConvertFrom-Json
    $panes += $local.address
    if ($Mac) {
        & $hc machine add $Mac --name mini --session $env:HC_SESSION --temp | Out-Null
        $registered = $true
        $remote = & $hc run --on mini --bg --label reflex.kind=claude -- /bin/cat | ConvertFrom-Json
        $panes += $remote.address
    }
    $env:REFLEX_EXPECT_PANE = $panes -join ','
    bun "$PSScriptRoot/native/Tests/stream.ts" @panes
    $app = "$PSScriptRoot/native/App/bin/Release/net10.0-windows10.0.19041.0/win-x64/Reflex.exe"
    $log = "$env:REFLEX_RUNTIME_DIR/smoke.txt"
    Set-Content $log 'Pending'
    try { & $app --smoke | Out-Null } finally { Get-Content $log }
    if ((Get-Content $log -Raw) -notmatch '^PASS') { throw 'WinUI smoke did not complete' }
    $live = (& $hc ls | ConvertFrom-Json).terminals | ForEach-Object { $_.address }
    foreach ($pane in $panes) {
        if ($pane -notin $live) { throw "Terminal lost after GUI exit: $pane" }
    }
    Write-Output "PASS terminals survived GUI exit: $live"
} finally {
    $PSNativeCommandUseErrorActionPreference = $false
    foreach ($pane in $panes) { & $hc kill $pane | Out-Null }
    if ($registered) {
        & $hc machine rm mini | Out-Null
        ssh -o BatchMode=yes -o StrictHostKeyChecking=yes $Mac "HC_SESSION=$env:HC_SESSION ~/.local/bin/hc server stop" | Out-Null
    }
    & $hc server stop | Out-Null
}
