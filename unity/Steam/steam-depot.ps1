#Requires -Version 7.2
<#
.SYNOPSIS
    Makes WareFlow's Steam depot folder from the Steam player build, checks it and writes its manifest beside it.

.DESCRIPTION
    Copies the Steam player (unity/Build/WareFlow-Steam, what WareFlow > Build Steam player writes) into a folder of its
    own, unity/Build/Steam/depot, the folder SteamPipe uploads. Only the player's own files go in, the same fixed list
    unity/Installer/build-installer.ps1 packs: WareFlow.exe, UnityPlayer.dll, WareFlow_Data and MonoBleedingEdge;
    UnityCrashHandler64.exe, D3D12, the DirectStorage runtime and the DLSS and FSR 2 plugins when the build has them;
    and the credits and licences
    BuildTools writes beside the exe. Anything else in the player's folder (Unity's "don't ship" folders, a log, a
    picture) is named and left out, and nothing in the player's folder is changed.

    Then every check of steam-validate.ps1 runs on the depot, among them that its WareFlow.Game.dll is the Steam build's
    (BuildChannel.Steam compiled true), not the GitHub one's. When none fails, the manifest (every file's path, size and
    SHA-256, the version, the Unity version and the commit) goes beside the depot as
    unity/Build/Steam/depot-manifest.json, never inside it; steampipe-scripts.ps1 holds the depot to it. A depot already
    there is kept: -Replace moves it aside to depot.replaced-<UTC time> (with its manifest) and prints the command to
    remove it. Nothing is deleted, uploaded, signed or published.

    Exits 0 when the depot passes and its manifest is written, 1 otherwise.

.PARAMETER PlayerDir
    The Steam player build (the folder holding WareFlow.exe). Default: unity/Build/WareFlow-Steam.

.PARAMETER DepotDir
    The depot folder to make. Default: unity/Build/Steam/depot. Its manifest goes beside it as <name>-manifest.json.

.PARAMETER Replace
    Move a depot already in DepotDir aside first (nothing is deleted).

.EXAMPLE
    pwsh unity/Steam/steam-depot.ps1

.EXAMPLE
    pwsh unity/Steam/steam-depot.ps1 -Replace
#>
[CmdletBinding()]
param(
    [string] $PlayerDir,
    [string] $DepotDir,
    [switch] $Replace
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'SteamDepot.psm1') -Force

$paths = Get-SteamPaths
$PlayerDir = Resolve-FullPath $(if ($PlayerDir) { $PlayerDir } else { $paths.PlayerDir })
$DepotDir = Resolve-FullPath $(if ($DepotDir) { $DepotDir } else { $paths.DepotDir })
$manifestPath = Get-DepotManifestPath $DepotDir

try { $staged = New-SteamDepot -PlayerDir $PlayerDir -DepotDir $DepotDir -Replace:$Replace }
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
# the depot moved aside takes its manifest with it, so the new depot is never held to the old one
if ($staged.Aside -and [IO.File]::Exists($manifestPath)) { [IO.File]::Move($manifestPath, (Get-DepotManifestPath $staged.Aside)) }

Write-Host ('Copied {0} files ({1:N1} MB) from {2} into {3}' -f $staged.Copied, ($staged.Bytes / 1MB), $PlayerDir, $DepotDir)
foreach ($name in $staged.LeftOut) {
    if ($name -match '(DoNotShip|ButDontShipItWithYourGame)$') { Write-Host "Left out, as Unity asks: $name" }
    else { Write-Warning "Left out of the depot: $name is not one of the player's files (it stays in $PlayerDir as it is)." }
}
if ($staged.Aside) { Write-Host "The depot that was there is now $($staged.Aside). To remove it: Remove-Item -LiteralPath '$($staged.Aside)' -Recurse" }

Write-Host "`nChecking $DepotDir"
$result = Test-SteamDepot -Folder $DepotDir
Write-CheckReport $result.Checks
$failed = @($result.Checks | Where-Object Level -eq 'FAIL')
if ($failed.Count) {
    [Console]::Error.WriteLine("`nThe depot fails $($failed.Count) check(s), so no manifest was written. It stays in $DepotDir to look at; once the player is fixed, stage it again with -Replace.")
    exit 1
}

$id = Get-WareFlowIdentity
$git = Get-GitSource
# the player's own stamp (BuildTools writes it at build time): the commit its code came from, and whether C# under
# Assets had uncommitted changes then. An upload goes by this, not by the commit the depot was staged at.
$stamp = $null
try { $stamp = [IO.File]::ReadAllText((Join-Path $DepotDir 'WareFlow_Data/build-info.json')) | ConvertFrom-Json } catch { $stamp = $null }
# ConvertFrom-Json reads the stamp's ISO time as a date, which [string] would write as 11/09/2026 13:05:49: keep it ISO
$builtAt = if ($stamp -and $stamp.PSObject.Properties['builtAt']) { $stamp.builtAt } else { $null }
if ($builtAt -is [DateTime]) { $builtAt = $builtAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture) }
$extra = [ordered]@{
    product    = $id.ProductName
    version    = $id.Version
    unity      = $id.UnityVersion
    channel    = $result.Channel
    source     = $(if ($git) { [ordered]@{ commit = $git.commit; short = $git.short; dirty = $git.dirty } } else { $null })
    build      = $(if ($stamp -and $stamp.PSObject.Properties['commit'] -and $stamp.commit) { [ordered]@{ commit = [string]$stamp.commit; dirty = [bool]$stamp.dirty; builtAt = [string]$builtAt } } else { $null })
    stagedFrom = $PlayerDir
    stagedAt   = [DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture)
}
$manifest = New-DepotManifest -Folder $DepotDir -Files $result.Files -Extra $extra
Write-DepotManifest -Manifest $manifest -Path $manifestPath -Folder $DepotDir

$warnings = @($result.Checks | Where-Object Level -eq 'WARN').Count
Write-Host ("`n{0} files, {1:N1} MB, content SHA-256 {2}" -f $manifest.fileCount, ($manifest.totalBytes / 1MB), $manifest.contentSha256)
Write-Host "Manifest written to $manifestPath"
if (-not $git) { Write-Warning 'The commit could not be read (is git on the PATH?): this depot can be previewed, but an upload needs one staged from a clean tree.' }
elseif ($git.dirty) { Write-Warning "The Git tree has uncommitted changes at $($git.short): this depot can be previewed, but an upload needs one staged from a clean tree." }
Write-Host "`nSteam depot ready ($($result.Checks.Count) checks, $warnings warning(s)). Next: pwsh unity/Steam/steampipe-scripts.ps1 -App <App ID> -Depot <depot ID>"
exit 0
