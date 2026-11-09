#Requires -Version 7.2
<#
.SYNOPSIS
    Writes the SteamPipe build scripts for one upload of WareFlow's Steam depot: the Unity game's port of
    scripts/steampipe-scripts.mjs. It never uploads anything and never logs in to Steam.

.DESCRIPTION
    Once Steamworks has given the game its App ID and Windows depot ID. First the IDs: a placeholder or anything but a
    number, Valve's example App ID 480 (Spacewar), an App ID equal to the depot ID, the default branch (default, public)
    and a branch without -Upload are refused before anything is read or written. Then the depot is checked again (every
    check of steam-validate.ps1) and held to the manifest steam-depot.ps1 wrote beside it. Then steam/steamworks-templates
    are filled into unity/Build/Steam/steampipe/scripts/app_build_<App ID>.vdf and depot_build_<depot ID>.vdf (absolute
    ContentRoot and BuildOutput, backslashes doubled as VDF wants) and the steamcmd command is printed for you to run.

    By default a preview build ("Preview" "1"): SteamPipe checks the files and writes logs and a manifest to
    unity/Build/Steam/steampipe/output, and uploads nothing. -Upload makes it a real upload, which also needs a clean Git
    tree and a depot staged from this very commit, so the build on Steam can be traced to it; -Branch <beta> then sets it
    live on that beta branch. The default branch is never set from a script: that is done by hand in Steamworks
    (App Admin > SteamPipe > Builds), the moment players get it.

    Exits 0 when the scripts were written, 1 when the depot or the Git tree is not ready, 2 on wrong IDs, a wrong branch,
    an unknown argument or folders that overlap.

.PARAMETER App
    The App ID Steamworks gave the game. Default: the STEAM_APP_ID environment variable.

.PARAMETER Depot
    The game's Windows depot ID (usually the App ID + 1). Default: the STEAM_DEPOT_ID environment variable.

.PARAMETER Upload
    A real upload instead of a preview.

.PARAMETER Branch
    With -Upload: a beta branch made in Steamworks to set the build live on (never default or public).

.PARAMETER DepotDir
    The depot. Default: unity/Build/Steam/depot.

.PARAMETER OutDir
    Where the scripts (scripts\) and SteamPipe's logs (output\) go. Default: unity/Build/Steam/steampipe.

.EXAMPLE
    pwsh unity/Steam/steampipe-scripts.ps1 -App <App ID> -Depot <depot ID>

.EXAMPLE
    pwsh unity/Steam/steampipe-scripts.ps1 -App <App ID> -Depot <depot ID> -Upload -Branch internal
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string] $App = $env:STEAM_APP_ID,
    [string] $Depot = $env:STEAM_DEPOT_ID,
    [switch] $Upload,
    [string] $Branch,
    [string] $DepotDir,
    [string] $OutDir,
    [Parameter(ValueFromRemainingArguments)] [string[]] $Rest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'SteamDepot.psm1') -Force
# the repository (this script is in unity/Steam), for the build stamp's commit checks
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

function Stop-With([int] $Code, [string] $Message) {
    [Console]::Error.WriteLine($Message)
    exit $Code
}

if ($Rest) {
    Stop-With 2 "Unknown argument(s): $($Rest -join ' ').`nUsage: pwsh unity/Steam/steampipe-scripts.ps1 -App <App ID> -Depot <depot ID> [-Upload [-Branch <beta branch>]] [-DepotDir <folder>] [-OutDir <folder>]"
}

# the IDs and the branch first, before anything is read or written
$branchArg = if ($PSBoundParameters.ContainsKey('Branch')) { $Branch } else { $null }
$problem = Test-SteamIds -App $App -Depot $Depot -Branch $branchArg -Upload:$Upload
if ($problem) {
    $where = if ($problem -match 'branch') { '' } else { "`nThe IDs are on the game's page in Steamworks (App Admin > SteamPipe > Depots); see docs/steam/steamworks-setup.md." }
    Stop-With 2 "$problem.$where"
}

$paths = Get-SteamPaths
$DepotDir = Resolve-FullPath $(if ($DepotDir) { $DepotDir } else { $paths.DepotDir })
$OutDir = Resolve-FullPath $(if ($OutDir) { $OutDir } else { $paths.SteampipeDir })
if ((Test-PathInside -Inner $OutDir -Outer $DepotDir) -or (Test-PathInside -Inner $DepotDir -Outer $OutDir)) {
    Stop-With 2 "The SteamPipe folder ($OutDir) and the depot ($DepotDir) must be separate folders: the scripts and SteamPipe's logs must not go to Steam."
}

# the depot as it is now
$result = Test-SteamDepot -Folder $DepotDir
$failed = @($result.Checks | Where-Object Level -eq 'FAIL')
if ($failed.Count) {
    $lines = @("The Steam depot fails $($failed.Count) check(s), so nothing was written:")
    foreach ($c in $failed) { $lines += "- $($c.Id): $($c.Message)$(if ($c.Fix) { " -> $($c.Fix)" })" }
    $lines += 'Stage it again (pwsh unity/Steam/steam-depot.ps1 -Replace) and check it (pwsh unity/Steam/steam-validate.ps1).'
    Stop-With 1 ($lines -join "`n")
}

# and as it was staged
$manifestPath = Get-DepotManifestPath $DepotDir
if (-not [IO.File]::Exists($manifestPath)) {
    Stop-With 1 "There is no manifest beside the depot ($manifestPath): stage it with pwsh unity/Steam/steam-depot.ps1, which writes one when the depot passes."
}
$saved = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
$diff = Compare-DepotManifest -Expected $saved -Actual (New-DepotManifest -Folder $DepotDir -Files $result.Files)
if (-not $diff.Same) {
    $what = @(foreach ($p in $diff.Missing) { "missing $p" }) + @(foreach ($p in $diff.Extra) { "extra $p" }) + @(foreach ($p in $diff.Changed) { "changed $p" })
    Stop-With 1 "The depot is not as it was staged ($manifestPath): $(Join-List $what). Stage it again: pwsh unity/Steam/steam-depot.ps1 -Replace."
}

$id = Get-WareFlowIdentity
$staged = Get-Field $saved 'source'
$stagedCommit = [string](Get-Field $staged 'commit')
$stagedShort = [string](Get-Field $staged 'short')
$stagedDirty = [bool](Get-Field $staged 'dirty')
$stagedVersion = [string](Get-Field $saved 'version')
if ($stagedVersion -and $stagedVersion -cne $id.Version) {
    Stop-With 1 "The depot was staged as WareFlow $stagedVersion; GameVersion.cs now says $($id.Version). Build the Steam player and stage it again."
}
if ($Upload) {
    $git = Get-GitSource
    if (-not $git -or $git.dirty) {
        Stop-With 1 'An upload needs a clean Git tree, so the build on Steam can be traced to a commit: commit your changes (and the settings files Unity re-saves when it builds), build the Steam player, stage it again, then run this.'
    }
    if (-not $stagedCommit -or $stagedCommit -cne $git.commit -or $stagedDirty) {
        $when = if ($stagedCommit) { $stagedShort + $(if ($stagedDirty) { ' with uncommitted changes' } else { '' }) } else { 'an unknown commit' }
        Stop-With 1 "The depot was staged at $when, not from a clean tree at $($git.short): build the Steam player, stage it again (pwsh unity/Steam/steam-depot.ps1 -Replace), then run this."
    }
    # the player's own build stamp: built from committed code, and no code changed between its commit and this one
    # (the settings files Unity re-saves when it builds may have been committed since)
    $build = Get-Field $saved 'build'
    $buildCommit = [string](Get-Field $build 'commit')
    if (-not $buildCommit) {
        Stop-With 1 'The staged player has no build stamp (WareFlow_Data/build-info.json) saying which commit it was built from: build the Steam player again from the clean tree, stage it again, then run this.'
    }
    if ([bool](Get-Field $build 'dirty')) {
        Stop-With 1 "The staged player was built at $buildCommit with uncommitted C# changes: commit them, build the Steam player again, stage it again, then run this."
    }
    $full = (& git -C $repoRoot rev-parse --verify --quiet "$buildCommit^{commit}" 2>$null)
    if ($LASTEXITCODE -ne 0 -or -not $full) {
        Stop-With 1 "The staged player was built at $buildCommit, which this repository does not have: build the Steam player again here, stage it again, then run this."
    }
    & git -C $repoRoot merge-base --is-ancestor $full HEAD 2>$null
    if ($LASTEXITCODE -ne 0) {
        Stop-With 1 "The staged player was built at $buildCommit, which is not part of this branch's history: build the Steam player again, stage it again, then run this."
    }
    & git -C $repoRoot diff --quiet $full HEAD -- 'unity/WareFlow/Assets/*.cs' 'unity/WareFlow/Packages/manifest.json' 'unity/WareFlow/Packages/packages-lock.json' 2>$null
    if ($LASTEXITCODE -ne 0) {
        Stop-With 1 "The staged player was built at $buildCommit and the game's code has changed since: build the Steam player again, stage it again (pwsh unity/Steam/steam-depot.ps1 -Replace), then run this."
    }
    $stagedShort = $buildCommit.Substring(0, [Math]::Min(12, $buildCommit.Length))
}

$commitText = if ($stagedShort) { $stagedShort } else { 'unknown commit' }
$desc = "WareFlow $($id.Version) $commitText$(if ($stagedDirty) { ' (uncommitted changes)' })$(if (-not $Upload) { ' preview' })"
try {
    $written = Write-SteampipeScripts -App $App -Depot $Depot -ContentRoot $DepotDir -OutDir $OutDir -Description $desc -Branch $(if ($null -ne $branchArg) { $branchArg } else { '' }) -Upload:$Upload
}
catch { Stop-With 1 $_.Exception.Message }

$warnings = @($result.Checks | Where-Object Level -eq 'WARN').Count
Write-Host ("Steam depot checked ({0} checks, {1} warning(s)) and as staged: {2} files, {3:N1} MB, content SHA-256 {4}." -f $result.Checks.Count, $warnings, (Get-Field $saved 'fileCount'), ((Get-Field $saved 'totalBytes') / 1MB), (Get-Field $saved 'contentSha256'))
Write-Host "Wrote:`n  $($written.AppFile)`n  $($written.DepotFile)`n"
if ($Upload) {
    $live = if ($branchArg) { ', and is set live on the beta branch "' + $branchArg + '"' } else { ', and is set live on no branch' }
    Write-Host "This build UPLOADS when you run it$live."
}
else { Write-Host 'This is a preview build: nothing is uploaded.' }
Write-Host 'Run it yourself from the Steamworks SDK (tools\ContentBuilder\builder\steamcmd.exe), signed in as your build account.'
Write-Host "Type the password and Steam Guard code when steamcmd asks; don't put them in the command or in a file:`n"
Write-Host "  $(Get-SteamcmdCommand $written.AppFile)`n"
Write-Host "Then read the logs in $($written.Output)$(if ($Upload) { ' and find the build under App Admin > SteamPipe > Builds' })."
exit 0
