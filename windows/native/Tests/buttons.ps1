# Test the actual WinUI button callbacks, but never start a shell or daemon.
$ErrorActionPreference = 'Stop'
$env:REFLEX_RUNTIME_DIR = (Resolve-Path "$PSScriptRoot/../../.runtime").Path
$app = "$PSScriptRoot/../App/bin/Release/net10.0-windows10.0.19041.0/win-x64/Reflex.exe"
$log = "$env:REFLEX_RUNTIME_DIR/buttons.txt"
Set-Content $log 'Pending'
$test = Start-Process -FilePath $app -ArgumentList '--probe-buttons' -WindowStyle Hidden -PassThru
if (!$test.WaitForExit(15000)) { throw 'WinUI button probe timed out' }
$result = Get-Content $log -Raw
if ($test.ExitCode -ne 0 -or $result -notmatch '^PASS') { throw "WinUI button probe failed ($($test.ExitCode)): $result" }
$result
