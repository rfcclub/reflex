$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../build.ps1')
$root = New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot ('../../.runtime/hc-pin-fixture-' + [guid]::NewGuid().ToString('N')))
$seed = (New-Item -ItemType Directory -Path (Join-Path $root 'seed')).FullName
$stage = Join-Path $root 'extracted'
$archive = Join-Path $root 'fixture.zip'
$exe = Join-Path $seed 'herdr-core.exe'
# Plain fixture bytes, never a program and never executed.
[IO.File]::WriteAllText($exe, 'the pinned executable fixture')
$entryHash = (Get-FileHash -LiteralPath $exe).Hash
Compress-Archive -LiteralPath $exe -DestinationPath $archive
$archiveHash = (Get-FileHash -LiteralPath $archive).Hash

function Reject([scriptblock]$Action, [string]$Reason) {
    try { & $Action | Out-Null } catch {
        if ($_.Exception.Message -eq $Reason) { return }
        throw
    }
    throw "Expected rejection: $Reason"
}

Reject { Resolve-VerifiedHc $archive $stage ('0' * 64) $entryHash } 'Invalid herdr-core archive checksum'
if (Test-Path -LiteralPath $stage) { throw 'Invalid archive extracted before verification' }
$selected = Resolve-VerifiedHc $archive $stage $archiveHash $entryHash
if ((Get-FileHash -LiteralPath $selected).Hash -ne $entryHash) { throw 'Extracted entry differs' }
if ((Resolve-VerifiedHc $archive $stage $archiveHash $entryHash) -ne $selected) { throw 'Valid reuse changed path' }
[IO.File]::WriteAllText($selected, 'wrong fixture bytes')
Reject { Resolve-VerifiedHc $archive $stage $archiveHash $entryHash } 'Invalid herdr-core executable checksum'
if ([IO.File]::ReadAllText($selected) -ne 'wrong fixture bytes') { throw 'Invalid reuse was overwritten' }
$wrongStage = Join-Path $root 'wrong-expected-entry'
Reject { Resolve-VerifiedHc $archive $wrongStage $archiveHash ('0' * 64) } 'Invalid herdr-core executable checksum'
'PASS pinned archive and executable, fresh/reused files, invalid archive rejected before extract, mismatched files refused'
