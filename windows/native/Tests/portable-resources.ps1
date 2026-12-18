#requires -Version 7.3
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../package.ps1')
$stage = New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot ('../../.runtime/portable-policy-' + [guid]::NewGuid().ToString('N')))
$build = (New-Item -ItemType Directory -Path (Join-Path $stage.FullName 'build')).FullName
$publish = (New-Item -ItemType Directory -Path (Join-Path $stage.FullName 'publish')).FullName
function Put([string]$Folder, [string]$Name, [string]$Value) {
    [IO.File]::WriteAllText((Join-Path $Folder $Name), $Value)
}
function Reject([scriptblock]$Work, [string]$Message) {
    try { & $Work } catch {
        if ($_.Exception.Message -like "*$Message*") { return }
        throw
    }
    throw "Did not reject: $Message"
}
foreach ($name in @('Reflex.exe', 'Reflex.dll')) { Put $build $name $name; Put $publish $name $name }
Put $build 'App.xbf' 'compiled App'
Put $build 'RailWindow.xbf' 'compiled Rail'
Reject { Copy-ReflexPortableResources $build $publish } 'Reflex.pri'
if (Test-Path -LiteralPath (Join-Path $publish 'App.xbf')) { throw 'Partially copied resources on failed validation' }
Put $build 'Reflex.pri' ''
Reject { Copy-ReflexPortableResources $build $publish } 'Reflex.pri'
Put $build 'Reflex.pri' 'resource index'
Put $publish 'Reflex.dll' 'another Release build'
Reject { Copy-ReflexPortableResources $build $publish } 'published Reflex.dll'
Put $publish 'Reflex.dll' 'Reflex.dll'
Copy-ReflexPortableResources $build $publish
foreach ($name in @('App.xbf', 'RailWindow.xbf', 'Reflex.pri')) {
    if ((Get-FileHash -LiteralPath (Join-Path $build $name)).Hash -ne
        (Get-FileHash -LiteralPath (Join-Path $publish $name)).Hash) { throw "Bad staged hash for $name" }
}
$manifest = @(Get-ReflexPortableManifest $publish)
if (($manifest.path -join ',') -cne 'App.xbf,RailWindow.xbf,Reflex.dll,Reflex.exe,Reflex.pri') { throw 'Unexpected manifest order' }
Put $publish 'SHA256SUMS.json' 'not a manifest member'
if ((@(Get-ReflexPortableManifest $publish) | ConvertTo-Json -Compress) -cne ($manifest | ConvertTo-Json -Compress)) {
    throw 'Manifest differs for identical payload'
}
'PASS portable policy: missing/empty resources rejected, mismatched build rejected, 3 resources verified, stable manifest'
