<#
.SYNOPSIS
    Packs the Windows player build into WareFlow's installer, WareFlow-Setup-<version>.exe.

.DESCRIPTION
    Reads the player that Editor/BuildTools built (unity/Build/WareFlow by default), lists its files for WareFlow.nsi
    (what the installer copies and the uninstaller removes), and runs makensis with warnings as errors: the NSIS 3 that
    NSIS's own installer put on the PC when there is one (Program Files; the newest NSIS, 3.13 in November 2026, whose
    installers no longer use the low-integrity temp folder when elevated), else electron-builder's cached NSIS 3.0.4
    from the original's builds. The list is a fixed one: the exe,
    Unity's runtime beside it (UnityPlayer.dll, MonoBleedingEdge, and UnityCrashHandler64.exe, D3D12, the
    DirectStorage runtime and the DLSS and FSR 2 plugins when the build has them), WareFlow_Data, and the credits and licences BuildTools writes. Any
    other file or folder in the player's folder is named in a warning and left out (Unity's "don't ship" folders
    quietly); nothing there is changed or deleted. The installer is written to unity/Build by default. The version
    comes from Assets/WareFlow/Game/GameVersion.cs, the same constant BuildTools writes into the player.

    Nothing is signed, uploaded or published, and nothing is installed or run: the script only writes the installer
    (and, with -LatestYml, a latest.yml beside it). Read README.md (The Windows installer) before publishing one.

.PARAMETER PlayerDir
    The player build to pack (the folder holding WareFlow.exe). Default: unity/Build/WareFlow.

.PARAMETER OutDir
    Where the installer goes. Default: unity/Build.

.PARAMETER Version
    The version to stamp on the installer. Default: GameVersion.Version.

.PARAMETER MakeNsis
    makensis.exe. Default: an installed NSIS (Program Files (x86)\NSIS, then Program Files\NSIS), else electron-builder's
    cached NSIS 3.0.4 under %LOCALAPPDATA%\electron-builder\Cache.

.PARAMETER LatestYml
    Also write latest.yml beside the installer, in electron-builder's format (version, file name, size and SHA-512),
    which is what the Unity game's update check and the original 1.x updater read from a release.

.EXAMPLE
    pwsh unity/Installer/build-installer.ps1
#>
[CmdletBinding()]
param(
    [string] $PlayerDir,
    [string] $OutDir,
    [string] $Version,
    [string] $MakeNsis,
    [switch] $LatestYml
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$here = $PSScriptRoot
$unity = Split-Path -Parent $here
if (-not $PlayerDir) { $PlayerDir = Join-Path $unity 'Build\WareFlow' }
if (-not $OutDir) { $OutDir = Join-Path $unity 'Build' }
$PlayerDir = [IO.Path]::GetFullPath($PlayerDir)
$OutDir = [IO.Path]::GetFullPath($OutDir)

if (-not (Test-Path -LiteralPath (Join-Path $PlayerDir 'WareFlow.exe'))) {
    throw "There is no player build in $PlayerDir (WareFlow.exe is missing). Build it first: WareFlow > Build Windows player, or Unity.exe -batchmode -quit -projectPath unity/WareFlow -executeMethod WareFlow.Game.EditorTools.BuildTools.Windows."
}
# makensis: the one given, else an installed NSIS (Program Files), else electron-builder's cached 3.0.4
if (-not $MakeNsis) {
    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'NSIS\makensis.exe'),
        (Join-Path $env:ProgramFiles 'NSIS\makensis.exe'),
        (Join-Path $env:LOCALAPPDATA 'electron-builder\Cache\nsis\nsis-3.0.4.1\makensis.exe')
    )
    $MakeNsis = @($candidates | Where-Object { Test-Path -LiteralPath $_ })[0]
    if (-not $MakeNsis) { $MakeNsis = $candidates[-1] }
}
if (-not (Test-Path -LiteralPath $MakeNsis)) {
    throw "makensis.exe is not at $MakeNsis. Install NSIS 3 (winget install NSIS.NSIS), or electron-builder downloads NSIS 3.0.4 to its cache the first time it builds the original's installer (npm.cmd run desktop:win); or pass -MakeNsis with another NSIS 3."
}

# the version: GameVersion.cs's, unless given
if (-not $Version) {
    $source = Join-Path $unity 'WareFlow\Assets\WareFlow\Game\GameVersion.cs'
    $found = Select-String -LiteralPath $source -Pattern 'const string Version = "([^"]+)"'
    if (-not $found) { throw "No Version constant in $source." }
    $Version = $found.Matches[0].Groups[1].Value
}
if (-not ($Version -match '^(\d+)\.(\d+)\.(\d+)(-[0-9A-Za-z.-]+)?$')) { throw "'$Version' is not a version (major.minor.patch, an optional -pre-release)." }
$versionWin = '{0}.{1}.{2}.0' -f $Matches[1], $Matches[2], $Matches[3]

# the player's files: a fixed list, so nothing else that happens to be in the folder (a log, a picture, a copy of a
# save, a file an older build left) reaches players. Anything else is named in a warning and left out; Unity's own
# "don't ship" folders (debug symbols and the like) are left out quietly. Nothing in the folder is changed or deleted.
$required = @('WareFlow.exe', 'UnityPlayer.dll', 'WareFlow_Data', 'MonoBleedingEdge')
# what Unity's Windows player brings when its build has them: the crash handler, the DirectX 12 Agility SDK and
# DirectStorage runtimes, and the Upscaling setting's NVIDIA DLSS and AMD FSR 2 with Unity's plugins for them (from the
# engine's NVIDIA and AMD modules)
$optional = @('UnityCrashHandler64.exe', 'D3D12', 'dstorage.dll', 'dstoragecore.dll', 'nvngx_dlss.dll', 'NVUnityPlugin.dll', 'AMDUnityPlugin.dll')
# the credits and licences Editor/BuildTools writes beside the exe (its Notices; keep the two lists in step)
$notices = @('SOUND-CREDITS.md', 'TEXTURE-CREDITS.md', 'OFL.txt', 'THIRD-PARTY-NOTICES.txt')
$dontShip = '(DoNotShip|ButDontShipItWithYourGame)$'

# a file, or a folder with at least one file somewhere in it
function Present([string] $name) {
    $path = Join-Path $PlayerDir $name
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    $item = Get-Item -LiteralPath $path -Force
    if ($item.PSIsContainer -and -not (Get-ChildItem -LiteralPath $path -Recurse -File -Force | Select-Object -First 1)) { return $null }
    $item
}
$entries = [System.Collections.Generic.List[object]]::new()
$missing = [System.Collections.Generic.List[string]]::new()
$missingNotices = [System.Collections.Generic.List[string]]::new()
foreach ($name in $required + $optional + $notices) {
    $item = Present $name
    if ($item) { $entries.Add($item) }
    elseif ($name -in $required) { $missing.Add($name) }
    elseif ($name -in $notices) { $missingNotices.Add($name) }
}
if ($missing.Count -gt 0) {
    throw "$PlayerDir is not a whole player build: $($missing -join ', ') $(if ($missing.Count -eq 1) { 'is' } else { 'are' }) missing. Build it again: WareFlow > Build Windows player, or Unity.exe -batchmode -quit -projectPath unity/WareFlow -executeMethod WareFlow.Game.EditorTools.BuildTools.Windows."
}
if ($missingNotices.Count -gt 0) {
    throw "The player in $PlayerDir lacks $($missingNotices -join ', '), the credits and licences BuildTools writes beside the exe (a build made before it wrote them all?). Build it again (WareFlow > Build Windows player); a player without them is not one to ship."
}
$listed = $required + $optional + $notices
foreach ($e in Get-ChildItem -LiteralPath $PlayerDir -Force | Sort-Object Name) {
    if ($e.Name -in $listed) { continue }
    if ($e.Name -match $dontShip) {
        Write-Host "Left out, as Unity asks: $($e.Name)"
        continue
    }
    Write-Warning "Left out of the installer: $($e.Name) is not one of the player's files (it stays in $PlayerDir as it is)."
}

$work = Join-Path $OutDir 'installer-obj'
New-Item -ItemType Directory -Force -Path $work | Out-Null
function Nsis([string] $text) { $text.Replace('$', '$$') }
$install = [System.Collections.Generic.List[string]]::new()
$remove = [System.Collections.Generic.List[string]]::new()
foreach ($e in $entries | Sort-Object Name) {
    if ($e.PSIsContainer) {
        $install.Add(('  File /r "{0}"' -f (Nsis $e.FullName)))
        $remove.Add(('  RMDir /r "$INSTDIR\{0}"' -f (Nsis $e.Name)))
    }
    else {
        $install.Add(('  File "{0}"' -f (Nsis $e.FullName)))
        $remove.Add(('  Delete "$INSTDIR\{0}"' -f (Nsis $e.Name)))
    }
}
$fileList = Join-Path $work 'files.nsh'
$lines = @(
    "; Written by build-installer.ps1 from $PlayerDir`: what the installer copies and the uninstaller removes."
    '!macro WareFlowInstallFiles'
    $install
    '!macroend'
    '!macro WareFlowRemoveFiles'
    $remove
    '!macroend'
)
Set-Content -LiteralPath $fileList -Value $lines -Encoding utf8NoBOM

$installer = Join-Path $OutDir "WareFlow-Setup-$Version.exe"
$makeArgs = @(
    '-WX'
    '-V2'
    '-INPUTCHARSET', 'UTF8'
    "-DVERSION=$Version"
    "-DVERSION_WIN=$versionWin"
    "-DFILE_LIST=$fileList"
    "-DOUT_FILE=$installer"
    "-DICON=$(Join-Path $here 'icon.ico')"
    (Join-Path $here 'WareFlow.nsi')
)
Write-Host "WareFlow $Version installer: packing $PlayerDir ($($install.Count) entries) with $MakeNsis"
& $MakeNsis @makeArgs
if ($LASTEXITCODE -ne 0) { throw "makensis failed (exit code $LASTEXITCODE)." }

# its size and SHA-512 (base64, as electron-builder writes them)
$item = Get-Item -LiteralPath $installer
$stream = [IO.File]::OpenRead($installer)
try { $sha512 = [Convert]::ToBase64String([Security.Cryptography.SHA512]::Create().ComputeHash($stream)) }
finally { $stream.Dispose() }
Write-Host ('Wrote {0} ({1:N1} MB)' -f $installer, ($item.Length / 1MB))
Write-Host "SHA-512 $sha512"

if ($LatestYml) {
    $yml = Join-Path $OutDir 'latest.yml'
    $released = [DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", [Globalization.CultureInfo]::InvariantCulture)
    $name = $item.Name
    Set-Content -LiteralPath $yml -Encoding utf8NoBOM -Value @(
        "version: $Version"
        'files:'
        "  - url: $name"
        "    sha512: $sha512"
        "    size: $($item.Length)"
        "path: $name"
        "sha512: $sha512"
        "releaseDate: '$released'"
    )
    Write-Host "Wrote $yml"
}
