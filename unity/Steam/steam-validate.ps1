#Requires -Version 7.2
<#
.SYNOPSIS
    Checks a WareFlow Steam depot folder file by file: the Unity game's port of scripts/steam-validate.mjs.

.DESCRIPTION
    Checks the depot steam-depot.ps1 made (unity/Build/Steam/depot), or any folder given, such as a copy Steam
    installed: WareFlow.exe at the root with only the player's own files beside it, no link or junction, the data folder
    whole (every assembly ScriptingAssemblies.json names), app.info and the version as GameVersion.cs says, the Steam
    build rather than the GitHub one (Game/BuildChannel's Steam property compiled true in WareFlow.Game.dll, read from
    its IL without loading it), not a Development Build, the credits and licences as under Assets, no other program,
    nothing a depot must never carry (keys, Steam login files, Steamworks files, saves and settings, logs and dumps,
    archives, updater files, debug symbols, Unity's "don't ship" folders, pictures, project files), a believable size, a
    64-bit exe made with the project's Unity version, and whether it is code-signed (a warning only). Each failure says
    how to fix it.

    The default depot is also compared with the manifest steam-depot.ps1 wrote beside it, so a file changed since it was
    staged shows. It only reads (-Manifest writes a manifest of the folder elsewhere, never inside it); it never follows a
    link out of the folder and never opens a save.

    Exits 0 when every check passes (warnings allowed), 1 when one fails or the files differ from the manifest, 2 on a
    usage error.

.PARAMETER Folder
    The folder to check. Default: unity/Build/Steam/depot.

.PARAMETER Manifest
    Also write the folder's manifest to this file (not inside the folder).

.PARAMETER Compare
    Compare the folder with this manifest and list every file that differs. For the default depot: its own manifest,
    unity/Build/Steam/depot-manifest.json, when there is one.

.EXAMPLE
    pwsh unity/Steam/steam-validate.ps1

.EXAMPLE
    pwsh unity/Steam/steam-validate.ps1 "C:\Program Files (x86)\Steam\steamapps\common\WareFlow" -Compare unity/Build/Steam/depot-manifest.json
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Position = 0)] [string] $Folder,
    [string] $Manifest,
    [string] $Compare,
    [Parameter(ValueFromRemainingArguments)] [string[]] $Rest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'SteamDepot.psm1') -Force

if ($Rest) {
    [Console]::Error.WriteLine("Unknown argument(s): $($Rest -join ' ').`nUsage: pwsh unity/Steam/steam-validate.ps1 [<folder>] [-Manifest <file>] [-Compare <manifest>]")
    exit 2
}

$paths = Get-SteamPaths
$dir = Resolve-FullPath $(if ($Folder) { $Folder } else { $paths.DepotDir })
if ($Manifest) {
    $Manifest = Resolve-FullPath $Manifest
    if (Test-PathInside -Inner ([IO.Path]::GetDirectoryName($Manifest)) -Outer $dir) {
        [Console]::Error.WriteLine("The manifest can't go inside $($dir): the depot would carry it. Write it next to the folder.")
        exit 2
    }
}
if ($Compare) {
    $Compare = Resolve-FullPath $Compare
    if (-not [IO.File]::Exists($Compare)) {
        [Console]::Error.WriteLine("$Compare is not a file.")
        exit 2
    }
}
elseif (-not $Folder -and [IO.File]::Exists((Get-DepotManifestPath $dir))) { $Compare = Get-DepotManifestPath $dir }

Write-Host "Checking $dir"
$result = Test-SteamDepot -Folder $dir
Write-CheckReport $result.Checks
$failed = @($result.Checks | Where-Object Level -eq 'FAIL')
$differs = $false
if ($result.Files.Count -and -not $result.Links.Count -and ($Manifest -or $Compare)) {
    $id = Get-WareFlowIdentity
    $m = New-DepotManifest -Folder $dir -Files $result.Files -Extra ([ordered]@{ product = $id.ProductName; version = $id.Version; unity = $id.UnityVersion; channel = $result.Channel; checkedFolder = $dir })
    Write-Host ("`n{0} files, {1:N1} MB, content SHA-256 {2}" -f $m.fileCount, ($m.totalBytes / 1MB), $m.contentSha256)
    if ($Manifest) {
        Write-DepotManifest -Manifest $m -Path $Manifest -Folder $dir
        Write-Host "Manifest written to $Manifest"
    }
    if ($Compare) {
        $diff = Compare-DepotManifest -Expected ([IO.File]::ReadAllText($Compare) | ConvertFrom-Json) -Actual $m
        $differs = -not $diff.Same
        if ($diff.Same) { Write-Host "PASS  matches $Compare file for file" }
        else {
            Write-Host "FAIL  differs from $($Compare):"
            foreach ($p in $diff.Missing) { Write-Host "      missing  $p" }
            foreach ($p in $diff.Extra) { Write-Host "      extra    $p" }
            foreach ($p in $diff.Changed) { Write-Host "      changed  $p" }
        }
    }
}
$warnings = @($result.Checks | Where-Object Level -eq 'WARN').Count
if ($failed.Count -or $differs) {
    [Console]::Error.WriteLine("`nSteam depot check FAILED: $($failed.Count) check(s) failed$(if ($differs) { ', and the files differ from the manifest' }).")
    exit 1
}
Write-Host "`nSteam depot check passed ($($result.Checks.Count) checks$(if ($warnings) { ", $warnings warning(s)" }))."
exit 0
