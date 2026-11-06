<#
.SYNOPSIS
    Packs the Windows player build into WareFlow's installer, WareFlow-Setup-<version>.exe.

.DESCRIPTION
    Reads the player that Editor/BuildTools built (unity/Build/WareFlow by default), lists its files for WareFlow.nsi
    (what the installer copies and the uninstaller removes; Unity's "don't ship" folders are left out), and runs
    makensis from electron-builder's cache (NSIS 3.0.4, already on the PC from the original's builds) with warnings as
    errors. The installer is written to unity/Build by default. The version comes from
    Assets/WareFlow/Game/GameVersion.cs, the same constant BuildTools writes into the player.

    Nothing is signed, uploaded or published, and nothing is installed or run: the script only writes the installer
    (and, with -LatestYml, a latest.yml beside it). Read README.md (The Windows installer) before publishing one.

.PARAMETER PlayerDir
    The player build to pack (the folder holding WareFlow.exe). Default: unity/Build/WareFlow.

.PARAMETER OutDir
    Where the installer goes. Default: unity/Build.

.PARAMETER Version
    The version to stamp on the installer. Default: GameVersion.Version.

.PARAMETER MakeNsis
    makensis.exe. Default: electron-builder's cached NSIS 3.0.4 under %LOCALAPPDATA%\electron-builder\Cache.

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
    [string] $MakeNsis = (Join-Path $env:LOCALAPPDATA 'electron-builder\Cache\nsis\nsis-3.0.4.1\makensis.exe'),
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
if (-not (Test-Path -LiteralPath $MakeNsis)) {
    throw "makensis.exe is not at $MakeNsis. electron-builder downloads NSIS there the first time it builds the original's installer (npm.cmd run desktop:win); or pass -MakeNsis with another NSIS 3."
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

# the player's files: everything at the top of its folder but Unity's own "don't ship" folders (debug symbols and the
# like) and empty folders
$work = Join-Path $OutDir 'installer-obj'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$dontShip = '(DoNotShip|ButDontShipItWithYourGame)$'
$entries = @(Get-ChildItem -LiteralPath $PlayerDir -Force | Where-Object { $_.Name -notmatch $dontShip } | Sort-Object Name)
function Nsis([string] $text) { $text.Replace('$', '$$') }
$install = [System.Collections.Generic.List[string]]::new()
$remove = [System.Collections.Generic.List[string]]::new()
foreach ($e in $entries) {
    if ($e.PSIsContainer) {
        if (-not (Get-ChildItem -LiteralPath $e.FullName -Recurse -File -Force | Select-Object -First 1)) { continue }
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
