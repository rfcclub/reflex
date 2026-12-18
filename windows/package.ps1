#requires -Version 7.3
[CmdletBinding()]
param(
    [string]$HcArchive = (Join-Path $PSScriptRoot '.runtime/hc.zip'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '.runtime/portable')
)

# Publish can omit loose XAML files and the app resource index. Only take them
# from the build which produced these exact published entry binaries.
function Copy-ReflexPortableResources([string]$Build, [string]$Publish) {
    foreach ($name in @('Reflex.exe', 'Reflex.dll')) {
        $built = Join-Path $Build $name
        $published = Join-Path $Publish $name
        if (!(Test-Path -LiteralPath $built -PathType Leaf) -or
            !(Test-Path -LiteralPath $published -PathType Leaf) -or
            (Get-FileHash -LiteralPath $built).Hash -ne (Get-FileHash -LiteralPath $published).Hash) {
            throw "Release build does not match published $name"
        }
    }
    $required = @('App.xbf', 'RailWindow.xbf', 'Reflex.pri')
    foreach ($name in $required) {
        $built = Join-Path $Build $name
        if (!(Test-Path -LiteralPath $built -PathType Leaf) -or (Get-Item -LiteralPath $built).Length -eq 0) {
            throw "Missing or empty Release resource: $name"
        }
    }
    foreach ($name in $required) {
        $destination = Join-Path $Publish $name
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
        Copy-Item -LiteralPath (Join-Path $Build $name) -Destination $destination
    }
}

function Get-ReflexPortableManifest([string]$Directory) {
    $paths = [string[]]@(Get-ChildItem -LiteralPath $Directory -Recurse -File | ForEach-Object {
        [IO.Path]::GetRelativePath($Directory, $_.FullName).Replace('\', '/')
    } | Where-Object { $_ -ne 'SHA256SUMS.json' })
    [Array]::Sort($paths, [StringComparer]::Ordinal)
    foreach ($relative in $paths) {
        $file = Get-Item -LiteralPath (Join-Path $Directory $relative)
        [ordered]@{ path = $relative; size = $file.Length; sha256 = (Get-FileHash -LiteralPath $file.FullName).Hash }
    }
}

if ($MyInvocation.InvocationName -eq '.') { return }

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne
    [Runtime.InteropServices.Architecture]::X64) { throw 'Build the native portable preview on Windows x64.' }

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$commit = (git -C $root rev-parse HEAD).Trim()
if (git -C $root status --porcelain=v1) { throw 'Package from a clean commit.' }
$pin = '453E31FDB4827B087AE0E8E596E73882FE66BE0D6C9E9D27AFE4A90F8B31D723'
$archive = (Resolve-Path -LiteralPath $HcArchive).Path
if ((Get-FileHash -LiteralPath $archive).Hash -ne $pin) { throw 'Not the pinned herdr-core 0.1.23 Windows x64 archive.' }
$project = Join-Path $PSScriptRoot 'native/App/Reflex.csproj'
if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'native/App/obj/project.assets.json'))) {
    throw 'Restore the WinUI project first; the packager runs publish with --no-restore.'
}
$daemon = Join-Path $root 'daemon'
foreach ($dependency in @('@xterm/headless', '@xterm/addon-unicode11', 'gdp-wired')) {
    if (!(Test-Path -LiteralPath (Join-Path $daemon "node_modules/$dependency"))) {
        throw "Restore the locked daemon dependencies first; missing $dependency."
    }
}
$out = New-Item -ItemType Directory -Force -Path $OutputDirectory
$zip = Join-Path $out.FullName ('Reflex-win-x64-' + $commit.Substring(0, 12) + '.zip')
if (Test-Path -LiteralPath $zip) { throw "Will not overwrite $zip" }
$stage = New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot ('.runtime/package-' + [guid]::NewGuid().ToString('N')))
$built = Join-Path $stage.FullName 'build'
$payload = Join-Path $stage.FullName 'payload'
$runtime = Join-Path $payload 'runtime'
New-Item -ItemType Directory -Path $runtime | Out-Null

dotnet publish $project -c Release --self-contained false --no-restore -o $payload "-p:OutputPath=$built" -p:AppendTargetFrameworkToOutputPath=false -p:AppendRuntimeIdentifierToOutputPath=false
Copy-ReflexPortableResources $built $payload
$framework = (Get-Content -Raw -LiteralPath (Join-Path $payload 'Reflex.runtimeconfig.json') | ConvertFrom-Json).runtimeOptions.framework
if ($framework.name -ne 'Microsoft.NETCore.App' -or $framework.version -notmatch '^10\.') {
    throw 'Unexpected .NET framework for this portable preview.'
}
foreach ($name in @('Microsoft.ui.xaml.dll', 'Microsoft.WindowsAppRuntime.dll')) {
    if (!(Test-Path -LiteralPath (Join-Path $payload $name) -PathType Leaf)) { throw "App-local WinUI file is missing: $name" }
}
. (Join-Path $PSScriptRoot 'build.ps1')
$exePin = '8694237AE5E205E4C625AA1DBB8D3EB232F4D14E8B718EF7015F276C53D0A50A'
$null = Resolve-VerifiedHc $archive (Join-Path $runtime 'hc') $pin $exePin
Push-Location -LiteralPath $daemon
try {
    bun --no-install build --compile --target=bun-windows-x64 src/main.ts --outfile (Join-Path $runtime 'reflexd.exe')
} finally { Pop-Location }
if ((git -C $root rev-parse HEAD).Trim() -ne $commit -or (git -C $root status --porcelain=v1)) {
    throw 'Repository changed while staging; refusing to package.'
}

$launcher = @('@echo off', 'setlocal', 'set "REFLEX_RUNTIME_DIR=%~dp0runtime"', 'start "" "%~dp0Reflex.exe"')
[IO.File]::WriteAllLines((Join-Path $payload 'Start-Reflex.cmd'), $launcher, [Text.Encoding]::ASCII)
$manifest = [ordered]@{
    schema = 1
    source = $commit
    platform = 'win-x64'
    dotnetFramework = $framework
    windowsAppSdk = 'app-local'
    vcRuntime = 'Microsoft Visual C++ Redistributable x64'
    hcArchiveSha256 = $pin
    hcExecutableSha256 = $exePin
    buildTools = [ordered]@{ dotnet = (dotnet --version).Trim(); bun = (bun --version).Trim() }
    files = @(Get-ReflexPortableManifest $payload)
}
[IO.File]::WriteAllText((Join-Path $payload 'SHA256SUMS.json'), ($manifest | ConvertTo-Json -Depth 6) + [char]10)
$tempZip = Join-Path $stage.FullName 'bundle.zip'
Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $tempZip
# Single verified archive only; File.Move refuses to replace a concurrently created destination.
[IO.File]::Move($tempZip, $zip)
Write-Output "ZIP $zip"
Write-Output "SHA256 $((Get-FileHash -LiteralPath $zip).Hash)"
