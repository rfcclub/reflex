# Windows x64 preview. Keep runtime dependencies local to this checkout.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$runtime = Join-Path $PSScriptRoot '.runtime'
New-Item -ItemType Directory -Force $runtime | Out-Null
$archive = Join-Path $runtime 'hc.zip'
$hash = '453E31FDB4827B087AE0E8E596E73882FE66BE0D6C9E9D27AFE4A90F8B31D723'
if (!(Test-Path $archive)) {
    Invoke-WebRequest 'https://releases.herdr.dev/core/0.1.23/herdr-core-windows-x86_64.zip' -OutFile $archive
}
if ((Get-FileHash $archive).Hash -ne $hash) { throw 'Invalid herdr-core archive checksum' }
if (!(Test-Path "$runtime/hc/herdr-core.exe")) { Expand-Archive $archive "$runtime/hc" -Force }
& "$runtime/hc/herdr-core.exe" --version
Push-Location "$PSScriptRoot/../daemon"
try {
    bun install --frozen-lockfile
    bun run typecheck
    bun run build:windows
} finally { Pop-Location }
dotnet build "$PSScriptRoot/native/App/Reflex.csproj" -c Release
