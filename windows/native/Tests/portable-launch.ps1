#requires -Version 7.3
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSha256,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$ExpectedSource,
    [string]$ScratchDirectory = [IO.Path]::GetTempPath()
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Run this fixture on Windows x64.' }
if ((Get-FileHash -LiteralPath $Archive).Hash -ne $ExpectedSha256) { throw 'ZIP checksum mismatch.' }
$probe = Join-Path $PSScriptRoot 'PortableLaunch/bin/Release/net10.0/win-x64'
if (!(Test-Path -LiteralPath (Join-Path $probe 'Reflex.exe') -PathType Leaf)) { throw 'Build the PortableLaunch fixture first.' }
$work = (New-Item -ItemType Directory -Path (Join-Path (Resolve-Path -LiteralPath $ScratchDirectory).Path ('reflex-launch-' + [guid]::NewGuid().ToString('N')))).FullName
$away = (New-Item -ItemType Directory -Path (Join-Path $work 'unrelated start in')).FullName
$moved = (New-Item -ItemType Directory -Path (Join-Path $work 'moved preview with spaces')).FullName

$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Archive).Path)
try {
    function ReadEntry([string]$Name) {
        $entry = $zip.GetEntry($Name)
        if (!$entry) { throw "Missing ZIP entry: $Name" }
        $reader = [IO.StreamReader]::new($entry.Open())
        try { $reader.ReadToEnd() } finally { $reader.Dispose() }
    }
    $manifest = ReadEntry 'SHA256SUMS.json' | ConvertFrom-Json
    if ($manifest.source -cne $ExpectedSource -or $manifest.platform -cne 'win-x64') { throw 'Wrong release manifest.' }
    $launcher = Join-Path $moved 'Start-Reflex.cmd'
    foreach ($member in @('Start-Reflex.cmd','Reflex.exe','Reflex.runtimeconfig.json','App.xbf','RailWindow.xbf','Reflex.pri',
        'runtime/reflexd.exe','runtime/hc/herdr-core.exe')) {
        $rows = @($manifest.files | Where-Object path -CEQ $member)
        $entry = $zip.GetEntry($member)
        if ($rows.Count -ne 1 -or !$entry -or $entry.Length -ne $rows[0].size) { throw "Unlisted or wrong ZIP entry: $member" }
        $stream = $entry.Open()
        try { $sha = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) } finally { $stream.Dispose() }
        if ($sha -ne $rows[0].sha256) { throw "Wrong ZIP member checksum: $member" }
        if ($member -eq 'Start-Reflex.cmd') { [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $launcher) }
    }
} finally { $zip.Dispose() }

# The production app and binaries are not extracted or run. Copy only the
# known test project apphost and create inert fixture placeholders.
foreach ($name in @('Reflex.exe','Reflex.dll','Reflex.deps.json','Reflex.runtimeconfig.json')) {
    Copy-Item -LiteralPath (Join-Path $probe $name) -Destination (Join-Path $moved $name)
}
$runtime = Join-Path $moved 'runtime'
New-Item -ItemType Directory -Path (Join-Path $runtime 'hc') -Force | Out-Null
foreach ($name in @('reflexd.exe','hc/herdr-core.exe')) { [IO.File]::WriteAllText((Join-Path $runtime $name), 'inert fixture placeholder') }
$info = [Diagnostics.ProcessStartInfo]::new((Join-Path $env:SystemRoot 'System32/cmd.exe'))
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
$info.WorkingDirectory = $away
$info.Arguments = '/d /s /c ""' + $launcher + '""'
$info.Environment.Clear()
foreach ($name in @('SYSTEMROOT','WINDIR','SYSTEMDRIVE','COMSPEC','USERPROFILE','APPDATA','LOCALAPPDATA','TEMP','TMP')) {
    $val = [Environment]::GetEnvironmentVariable($name)
    if ($val) { $info.Environment[$name] = $val }
}
$info.Environment['PATH'] = "$env:SystemRoot\System32;$env:SystemRoot"
$cmd = [Diagnostics.Process]::Start($info)
try {
    if (!$cmd.WaitForExit(8000) -or $cmd.ExitCode -ne 0) { throw 'The packaged launcher did not complete.' }
} finally { $cmd.Dispose() }
$file = Join-Path $moved 'fixture-receipt.json'
$deadline = [Diagnostics.Stopwatch]::StartNew()
while (!(Test-Path -LiteralPath $file -PathType Leaf) -and $deadline.Elapsed.TotalSeconds -lt 8) { Start-Sleep -Milliseconds 100 }
if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw 'The fake sibling app did not start.' }
$r = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
if ($r.Executable -ne (Join-Path $moved 'Reflex.exe') -or $r.WorkingDirectory -ne $away -or
    $r.Runtime -ne $runtime -or $r.Daemon -ne (Join-Path $runtime 'reflexd.exe') -or
    $r.Hc -ne (Join-Path $runtime 'hc/herdr-core.exe') -or @($r.InheritedDevVariables).Count) {
    throw 'Spaced-path entry, helper layout or environment contract failed.'
}
if (!$r.Local -or !$r.Config -or $r.Local.StartsWith($work,[StringComparison]::OrdinalIgnoreCase) -or
    $r.Config.StartsWith($work,[StringComparison]::OrdinalIgnoreCase)) { throw 'Profile data roots were not separate from the portable payload.' }
'PASS exact ZIP launcher selects its sibling and both helper paths from a spaced location, outside the working directory, with OS-only PATH and no inherited developer overrides'
'PASS Windows per-user data roots are separate from the moved payload; no profile writes or production binaries executed'
"Fixture receipt: $file"
