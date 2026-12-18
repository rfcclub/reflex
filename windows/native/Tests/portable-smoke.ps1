#requires -Version 7.3
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSha256,
    [string]$ScratchDirectory = [IO.Path]::GetTempPath()
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsWindows -or $MyInvocation.InvocationName -eq '.') { throw 'Run this Windows smoke via pwsh -File.' }
$archivePath = (Resolve-Path -LiteralPath $Archive).Path
if ((Get-FileHash -LiteralPath $archivePath).Hash -ne $ExpectedSha256) { throw 'ZIP checksum mismatch.' }

function Resolve-BundleMember([string]$Relative) {
    $relative = $Relative.Replace('\', '/').TrimEnd('/')
    if (!$relative -or $relative -match '(^/|:|(^|/)\.{1,2}(/|$)|//)') { throw "Unsafe bundle path: $Relative" }
    return Join-Path $bundle $relative
}

$parent = (Resolve-Path -LiteralPath $ScratchDirectory).Path
if (!(Test-Path -LiteralPath $parent -PathType Container)) { throw 'Smoke scratch parent must be a directory.' }
$scratch = New-Item -ItemType Directory -Path (Join-Path $parent ('portable-smoke-' + [guid]::NewGuid().ToString('N')))
$bundle = Join-Path $scratch.FullName 'moved package with spaces'
$zip = [IO.Compression.ZipFile]::OpenRead($archivePath)
try { foreach ($entry in $zip.Entries) { $null = Resolve-BundleMember $entry.FullName } } finally { $zip.Dispose() }
Expand-Archive -LiteralPath $archivePath -DestinationPath $bundle
$manifest = Get-Content -Raw -LiteralPath (Join-Path $bundle 'SHA256SUMS.json') | ConvertFrom-Json
if ($manifest.schema -ne 1 -or $manifest.platform -ne 'win-x64' -or $manifest.source -notmatch '^[a-f0-9]{40}$') {
    throw 'Unexpected portable manifest.'
}
$members = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($entry in $manifest.files) {
    $path = Resolve-BundleMember $entry.path
    if (!$members.Add($path) -or !(Test-Path -LiteralPath $path -PathType Leaf) -or
        (Get-Item -LiteralPath $path).Length -ne $entry.size -or (Get-FileHash -LiteralPath $path).Hash -ne $entry.sha256) {
        throw "Payload check failed: $($entry.path)"
    }
}
if ($members.Count + 1 -ne @(Get-ChildItem -LiteralPath $bundle -File -Recurse).Count -or
    $members.Contains((Join-Path $bundle 'SHA256SUMS.json'))) {
    throw 'Unlisted payload or self-referencing manifest.'
}
foreach ($entry in @('Reflex.exe', 'Reflex.dll', 'Reflex.runtimeconfig.json', 'App.xbf', 'RailWindow.xbf', 'Reflex.pri',
    'Microsoft.ui.xaml.dll', 'Microsoft.WindowsAppRuntime.dll',
    'runtime/reflexd.exe', 'runtime/hc/herdr-core.exe')) {
    if (!$members.Contains((Resolve-BundleMember $entry))) { throw "Required file is not checksummed: $entry" }
}

# The CLI tools are build-time dependencies. Only the installed runtimes may be
# used by the moved bundle. Process-only environment changes, no user settings.
$keep = @('SYSTEMROOT','WINDIR','SYSTEMDRIVE','COMSPEC','PATH','PATHEXT','USERNAME','USERDOMAIN','PROCESSOR_ARCHITECTURE','PROGRAMFILES','PROGRAMFILES(X86)','PROGRAMDATA')
foreach ($name in [Environment]::GetEnvironmentVariables().Keys) {
    if ($name -notin $keep) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') }
}
$env:PATH = "$env:SystemRoot\System32;$env:SystemRoot"
if (Get-Command git,dotnet,bun -ErrorAction SilentlyContinue) { throw 'A developer tool still resolves on PATH.' }
$session = 'rxprobe' + [guid]::NewGuid().ToString('N').Substring(0, 10)
$env:HC_SESSION = $session
$env:XDG_CONFIG_HOME = Join-Path $scratch.FullName 'config'
$env:XDG_STATE_HOME = Join-Path $scratch.FullName 'state'
$env:XDG_RUNTIME_DIR = Join-Path $scratch.FullName 'tmp'
$env:HOME = $env:USERPROFILE = $env:APPDATA = $env:LOCALAPPDATA = $scratch.FullName
$env:TEMP = $env:TMP = $env:XDG_RUNTIME_DIR
$env:REFLEX_RUNTIME_DIR = Join-Path $bundle 'runtime'
$env:DOTNET_DISABLE_GUI_ERRORS = '1'
$env:DOTNET_HOST_TRACE = '1'
$env:DOTNET_HOST_TRACEFILE = Join-Path $scratch.FullName 'dotnet-host.log'
$dir = Join-Path $env:XDG_CONFIG_HOME 'herdr-core'
New-Item -ItemType Directory -Path $dir,$env:XDG_STATE_HOME,$env:XDG_RUNTIME_DIR | Out-Null
'notes = false' | Set-Content -LiteralPath (Join-Path $dir 'config.toml')
if ($env:HC_SESSION -notmatch '^rxprobe[0-9a-f]{10}$' -or $env:HC_SOCKET -or $env:HC_TERMINAL_ID) {
    throw 'Unsafe disposable session configuration.'
}
$hc = Join-Path $env:REFLEX_RUNTIME_DIR 'hc/herdr-core.exe'
$pane = $null
$owned = $false
# Even the hc broker starts outside the checkout, not only the preview process.
Push-Location -LiteralPath $scratch.FullName
try {
    $initial = & $hc ls --all --json | ConvertFrom-Json
    if (@($initial.terminals).Count -ne 0 -or $env:HC_SOCKET -or $env:HC_TERMINAL_ID -or
        !(Test-Path -LiteralPath (Join-Path $env:XDG_STATE_HOME "herdr-core/$session"))) { throw 'Fixture scope not established.' }
    $peers = & $hc machine ls --json | ConvertFrom-Json
    if (@($peers.machines).Count -ne 0) { throw 'Unexpected fixture peer.' }
    $owned = $true
    # Shell-only panes are excluded from inventory. This uses an OS program and loopback only.
    $started = & $hc run --bg --label reflex.kind=claude -- (Join-Path $env:SystemRoot 'System32/ping.exe') -n 60 127.0.0.1 | ConvertFrom-Json
    $pane = $started.address
    if ($pane -notmatch '^t[0-9]+[a-z]?$') { throw 'Fixture did not return a local pane.' }
    $env:REFLEX_EXPECT_PANE = $pane
    $gui = Start-Process -FilePath (Join-Path $bundle 'Reflex.exe') -ArgumentList '--smoke' -WindowStyle Hidden -WorkingDirectory $bundle -PassThru
    if (!$gui.WaitForExit(20000)) {
        $gui.Kill($true)
        $null = $gui.WaitForExit(5000)
        throw 'Hidden moved-bundle smoke timed out.'
    }
    $markerPath = Join-Path $env:REFLEX_RUNTIME_DIR 'smoke.txt'
    $marker = if (Test-Path -LiteralPath $markerPath) { (Get-Content -LiteralPath $markerPath -Raw).Trim() } else { 'no marker' }
    if ($gui.ExitCode -ne 0 -or $marker -notmatch '^PASS WinUI') { throw "Moved-bundle smoke exit $($gui.ExitCode): $marker" }
    Write-Output "$marker; $pane in $session; $($manifest.source); $ExpectedSha256"
    Write-Output "PASS moved ZIP, $($members.Count) files verified, OS-only PATH; host trace: $env:DOTNET_HOST_TRACEFILE"
} finally {
    try {
        if ($owned) {
            $terminal = & $hc ls --all --json | ConvertFrom-Json
            if (@($terminal.terminals | Where-Object { $_.address -ne $pane -or $_.cwd -ne $scratch.FullName }).Count) {
                throw 'Unexpected pane; refusing cleanup.'
            }
            if ($pane -and @($terminal.terminals).Count) { & $hc kill $pane | Out-Null }
            & $hc server stop | Out-Null
            Write-Output "Stopped only disposable session $session"
        }
    } finally { Pop-Location }
}
