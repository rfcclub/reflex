# Windows x64 preview. Keep runtime dependencies local to this checkout.
function Resolve-VerifiedHc([string]$Archive, [string]$Directory, [string]$ArchiveSha256, [string]$ExecutableSha256) {
    if ((Get-FileHash -LiteralPath $Archive).Hash -ne $ArchiveSha256) {
        throw 'Invalid herdr-core archive checksum'
    }
    $exe = Join-Path $Directory 'herdr-core.exe'
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) {
        Expand-Archive -LiteralPath $Archive -DestinationPath $Directory -Force
    }
    # Check both a new extraction and each reused file before execution.
    if (!(Test-Path -LiteralPath $exe -PathType Leaf) -or
        (Get-FileHash -LiteralPath $exe).Hash -ne $ExecutableSha256) {
        throw 'Invalid herdr-core executable checksum'
    }
    return $exe
}

if ($MyInvocation.InvocationName -eq '.') { return }

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$runtime = Join-Path $PSScriptRoot '.runtime'
New-Item -ItemType Directory -Force $runtime | Out-Null
$archive = Join-Path $runtime 'hc.zip'
$archiveSha = '453E31FDB4827B087AE0E8E596E73882FE66BE0D6C9E9D27AFE4A90F8B31D723'
$exeSha = '8694237AE5E205E4C625AA1DBB8D3EB232F4D14E8B718EF7015F276C53D0A50A'
if (!(Test-Path -LiteralPath $archive -PathType Leaf)) {
    Invoke-WebRequest 'https://releases.herdr.dev/core/0.1.23/herdr-core-windows-x86_64.zip' -OutFile $archive
}
$executable = Resolve-VerifiedHc $archive (Join-Path $runtime 'hc') $archiveSha $exeSha
& $executable --version
Push-Location "$PSScriptRoot/../daemon"
try {
    bun install --frozen-lockfile
    bun run typecheck
    bun run build:windows
} finally { Pop-Location }
dotnet build "$PSScriptRoot/native/App/Reflex.csproj" -c Release
