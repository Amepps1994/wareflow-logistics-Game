#Requires -Version 7.2
<#
    WareFlow's Steam depot: what the scripts in unity/Steam share (steam-depot.ps1, steam-validate.ps1,
    steampipe-scripts.ps1 and steam-selftest.ps1). The Unity game's port of the 1.x Electron scripts
    scripts/steam-validate.mjs and scripts/steampipe-scripts.mjs: their checks where they still apply to a Unity
    player, the same manifest (every file's path, size and SHA-256 in byte order, and one SHA-256 over that list), the
    same templates (steam/steamworks-templates) and the same refusals (a placeholder, Valve's example App ID 480, an
    App ID equal to the depot ID, the default branch).

    It reads only the folders it checks and this repository (GameVersion.cs, ProjectVersion.txt, the credits and
    licences under Assets, the templates). It never follows a link out of a folder, never opens a save, never loads or
    runs the player's code, never logs in to Steam and never runs steamcmd, Unity or the game. It writes only what its
    callers ask for: a depot copied from a player folder (New-SteamDepot), a manifest beside a depot
    (Write-DepotManifest) and the two SteamPipe scripts (Write-SteampipeScripts). Nothing is ever deleted.
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# unity/Steam -> unity -> the repository
$script:UnityDir = Split-Path -Parent $PSScriptRoot
$script:RepoRoot = Split-Path -Parent $script:UnityDir

# where things are, all under unity/Build (which Git ignores)
$script:DefaultPlayerDir = Join-Path $script:UnityDir 'Build\WareFlow-Steam'
$script:DefaultDepotDir = Join-Path $script:UnityDir 'Build\Steam\depot'
$script:DefaultSteampipeDir = Join-Path $script:UnityDir 'Build\Steam\steampipe'
$script:Templates = Join-Path $script:RepoRoot 'steam\steamworks-templates'

# The player's files: the fixed lists unity/Installer/build-installer.ps1 packs (SteamDepotScriptTests keeps them in step).
$script:Required = @('WareFlow.exe', 'UnityPlayer.dll', 'WareFlow_Data', 'MonoBleedingEdge')
$script:Optional = @('UnityCrashHandler64.exe', 'D3D12', 'dstorage.dll', 'dstoragecore.dll', 'nvngx_dlss.dll', 'NVUnityPlugin.dll', 'AMDUnityPlugin.dll')
$script:Notices = @('SOUND-CREDITS.md', 'TEXTURE-CREDITS.md', 'OFL.txt', 'THIRD-PARTY-NOTICES.txt')
# Where Editor/BuildTools copies each of them from, under Assets (its Notices; SteamDepotScriptTests keeps them in step).
$script:NoticeSources = [ordered]@{
    'SOUND-CREDITS.md'        = 'WareFlow/Resources/Audio/CREDITS.md'
    'TEXTURE-CREDITS.md'      = 'WareFlow/Resources/Surfaces/CREDITS.md'
    'OFL.txt'                 = 'WareFlow/Resources/Fonts/OFL.txt'
    'THIRD-PARTY-NOTICES.txt' = 'WareFlow/Game/Editor/THIRD-PARTY-NOTICES.txt'
}
# The only programs a depot carries: the game and Unity's crash handler beside it.
$script:Programs = @('WareFlow.exe', 'UnityCrashHandler64.exe')
# What the Windows player (Mono) cannot start without, besides the lists above.
$script:DataFiles = @(
    'WareFlow_Data/app.info'
    'WareFlow_Data/boot.config'
    'WareFlow_Data/ScriptingAssemblies.json'
    'WareFlow_Data/Managed/WareFlow.Game.dll'
    'WareFlow_Data/Managed/WareFlow.Sim.dll'
    'WareFlow_Data/Managed/Newtonsoft.Json.dll'
    'WareFlow_Data/Resources/unity default resources'
    'MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll'
)
# Which copy a player is (phase 3 item 1): Game/BuildChannel's Steam property, which Editor/BuildTools.Steam compiles as a
# constant true (the scripting define WAREFLOW_STEAM, for that build alone) and every other player build as a constant
# false. The check reads that property's IL from the player's WareFlow.Game.dll, so a file a player can edit proves
# nothing and the player's code is never loaded or run (SteamDepotScriptTests checks BuildChannel.cs still says so).
$script:ChannelAssembly = 'WareFlow_Data/Managed/WareFlow.Game.dll'
$script:ChannelType = 'WareFlow.Game.BuildChannel'
$script:ChannelProperty = 'Steam'
# A whole 2.2.0 player with DLSS and FSR 2 is 194 files (WareFlow_Data/build-info.json among them), about 167 MB.
$script:MinBytes = 50MB
$script:MaxBytes = 400MB
# The placeholders in steam/steamworks-templates the SteamPipe scripts fill (SteamDepotScriptTests checks the templates).
$script:VdfPlaceholders = @('STEAM_APP_ID', 'WINDOWS_DEPOT_ID', 'BUILD_DESCRIPTION', 'PREVIEW', 'SET_LIVE_BRANCH', 'CONTENT_ROOT', 'BUILD_OUTPUT')
# Valve's public example game, Spacewar: never WareFlow's App ID.
$script:ExampleApp = '480'

# What a depot must never carry, by path relative to the depot with forward slashes (a folder with a '/' after it),
# matched without regard to case; the first match gives the reason, which is also how a failure explains itself.
$script:Forbidden = @(
    [pscustomobject]@{ Re = '(^|/)\.env(\.|$)'; Why = 'an environment file (.env), which may hold keys' }
    [pscustomobject]@{ Re = '\.(pem|key|pfx|p12|snk|keystore|jks)$'; Why = 'a private key or certificate store' }
    [pscustomobject]@{ Re = '(^|/)(id_rsa|id_ed25519|id_ecdsa)'; Why = 'an SSH key' }
    [pscustomobject]@{ Re = '(^|/)\.(npmrc|netrc|git-credentials)$'; Why = 'a file that holds login tokens' }
    [pscustomobject]@{ Re = '(^|/)ssfn[^/]*$'; Why = 'a Steam Guard sentry file, which logs into a Steam account' }
    [pscustomobject]@{ Re = '(^|/)(config|loginusers)\.vdf$'; Why = 'a Steam client file with the account''s login' }
    [pscustomobject]@{ Re = '\.vdf$'; Why = 'a SteamPipe build script, which belongs beside the depot, not in it' }
    [pscustomobject]@{ Re = '(^|/)steam_appid\.txt$'; Why = 'steam_appid.txt, a Steamworks file for development only' }
    [pscustomobject]@{ Re = '(^|/)steam_api(64)?\.dll$'; Why = 'the Steamworks API library: this build has no Steamworks code' }
    [pscustomobject]@{ Re = '(^|/)\.git(/|$)'; Why = 'a Git repository' }
    [pscustomobject]@{ Re = '(^|/)(\.vs|\.vscode|\.idea|\.claude)(/|$)'; Why = 'an editor or tool folder' }
    [pscustomobject]@{ Re = '(^|/)(library|temp|obj|logs|usersettings|assets|packages|projectsettings|node_modules)(/|$)'; Why = 'a Unity project or build folder' }
    [pscustomobject]@{ Re = '\.(cs|csproj|sln|asmdef|asmref|meta|unity|prefab|asset|mat|shader|hlsl|cginc|uxml|uss|inputactions)$'; Why = 'a Unity project or source file' }
    [pscustomobject]@{ Re = '\.(nsi|nsh|mjs|ts|py)$'; Why = 'a script or installer source' }
    [pscustomobject]@{ Re = '(_donotship|butdontshipitwithyourgame)(/|$)'; Why = 'a folder Unity marks as not to ship (debug information, a backup)' }
    [pscustomobject]@{ Re = '\.(pdb|mdb)$'; Why = 'debug symbols' }
    [pscustomobject]@{ Re = '(^|/)d3d12sdklayers\.dll$'; Why = 'the Direct3D 12 debug layer, which only a Development Build carries' }
    [pscustomobject]@{ Re = '\.(log|dmp|mdmp)$'; Why = 'a log or crash dump' }
    [pscustomobject]@{ Re = '(^|/)crashes(/|$)'; Why = 'a crash report folder' }
    [pscustomobject]@{ Re = '\.(zip|7z|rar|tar|tgz|gz)$'; Why = 'an archive (a problem report or a backup)' }
    [pscustomobject]@{ Re = '\.ya?ml$'; Why = 'an updater file such as latest.yml: the Steam build leaves updates to Steam' }
    [pscustomobject]@{ Re = '\.blockmap$'; Why = 'the installer''s update block map' }
    [pscustomobject]@{ Re = '(^|/)saves(/|$)'; Why = 'a saves folder, so someone''s careers' }
    # a .json and the copies the game keeps of one (Game/SafeFile and SlotStore: .tmp, .old, .bak, .deleted,
    # .unreadable and .unreadable.2 on), but not a name that only has ".json" in it, such as Newtonsoft.Json.dll
    [pscustomobject]@{ Re = '(^|/)slot[0-9]+\.json(\.(bak|tmp|old|deleted|unreadable)(\.[0-9]+)?)?$'; Why = 'a save slot (or its .bak, .tmp, .deleted or .unreadable copy)' }
    [pscustomobject]@{ Re = '(^|/)(settings|window-state|profile|result)\.json(\.(bak|tmp|old|deleted|unreadable)(\.[0-9]+)?)?$'; Why = 'a file the game writes beside its saves' }
    [pscustomobject]@{ Re = '(^|/)wareflow[- ][^/]*\.json$'; Why = 'an exported save' }
    [pscustomobject]@{ Re = '^(?!wareflow_data/(runtimeinitializeonloads|scriptingassemblies|build-info)\.json$)(?!wareflow_data/unitysubsystems/).*\.json(\.(bak|tmp|old|deleted|unreadable)(\.[0-9]+)?)?$'; Why = 'a JSON file the player does not ship (game data, a save or settings?)' }
    [pscustomobject]@{ Re = '(\.csv|-counters\.txt)$'; Why = 'a benchmark or leak-check result' }
    [pscustomobject]@{ Re = '\.(png|jpe?g|bmp|gif|webp|tga|exr|tiff?)$'; Why = 'a picture, such as a screenshot (the player keeps its images inside its data files)' }
)

# A path made absolute against PowerShell's current folder, not the process's (they differ once a session has used cd).
function Resolve-FullPath([string] $Path) {
    [IO.Path]::GetFullPath($Path, (Get-Location -PSProvider FileSystem).ProviderPath)
}

# Whether Inner is Outer or a folder somewhere inside it.
function Test-PathInside([string] $Inner, [string] $Outer) {
    $o = (Resolve-FullPath $Outer).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $i = (Resolve-FullPath $Inner).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $i.StartsWith($o, [StringComparison]::OrdinalIgnoreCase)
}

# A list for a message: the first Max items and how many more.
function Join-List([object[]] $Items, [int] $Max = 12) {
    $a = @($Items | Where-Object { $null -ne $_ })
    if ($a.Count -le $Max) { return ($a -join ', ') }
    (($a[0..($Max - 1)]) -join ', ') + " and $($a.Count - $Max) more"
}

# A member of an object or a key of a dictionary, or null when it has none (strict mode throws on a missing one).
function Get-Field($Object, [string] $Name) {
    if ($null -eq $Object) { return $null }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $null
    }
    $p = $Object.PSObject.Properties[$Name]
    if ($null -ne $p) { return $p.Value }
    return $null
}

function Get-SteamPaths {
    [pscustomobject]@{
        UnityDir        = $script:UnityDir
        RepoRoot        = $script:RepoRoot
        PlayerDir       = $script:DefaultPlayerDir
        DepotDir        = $script:DefaultDepotDir
        SteampipeDir    = $script:DefaultSteampipeDir
        Templates       = $script:Templates
        ChannelAssembly = $script:ChannelAssembly
        ChannelType     = $script:ChannelType
        ChannelProperty = $script:ChannelProperty
        NoticeSources   = $script:NoticeSources
        VdfPlaceholders = $script:VdfPlaceholders
    }
}

# A depot's manifest goes beside it, never in it: unity/Build/Steam/depot -> unity/Build/Steam/depot-manifest.json.
function Get-DepotManifestPath([string] $DepotDir) {
    $full = (Resolve-FullPath $DepotDir).TrimEnd('\', '/')
    Join-Path ([IO.Path]::GetDirectoryName($full)) ([IO.Path]::GetFileName($full) + '-manifest.json')
}

# The game's version and names (GameVersion.cs's constants, read as build-installer.ps1 reads them) and its Unity version.
function Get-WareFlowIdentity([string] $RepoRoot = $script:RepoRoot) {
    $source = Join-Path $RepoRoot 'unity\WareFlow\Assets\WareFlow\Game\GameVersion.cs'
    $text = [IO.File]::ReadAllText($source)
    $const = {
        param([string] $Name)
        $m = [regex]::Match($text, 'const string ' + $Name + ' = "([^"]+)"')
        if (-not $m.Success) { throw "No $Name constant in $source." }
        $m.Groups[1].Value
    }
    $project = [IO.File]::ReadAllText((Join-Path $RepoRoot 'unity\WareFlow\ProjectSettings\ProjectVersion.txt'))
    $unity = [regex]::Match($project, 'm_EditorVersion: (\S+)')
    [pscustomobject]@{
        Version      = & $const 'Version'
        ProductName  = & $const 'ProductName'
        Company      = & $const 'Company'
        UnityVersion = $(if ($unity.Success) { $unity.Groups[1].Value } else { $null })
    }
}

# The commit and whether the tree has changes (new files count; ignored ones such as unity/Build do not); null without git.
function Get-GitSource([string] $RepoRoot = $script:RepoRoot) {
    try {
        $commit = & git -C $RepoRoot rev-parse HEAD 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $commit) { return $null }
        $short = & git -C $RepoRoot rev-parse --short HEAD 2>$null
        # dirty by content, staged or not, and new files: a settings file Unity re-saved with other line endings only
        # (the same text once Git normalises it) does not count, as it would in git status until the index is refreshed
        & git -C $RepoRoot diff --quiet HEAD 2>$null
        $code = $LASTEXITCODE
        if ($code -gt 1) { return $null }
        $new = @(& git -C $RepoRoot ls-files --others --exclude-standard 2>$null)
        if ($LASTEXITCODE -ne 0) { return $null }
        [pscustomobject]@{ commit = ([string]$commit).Trim(); short = ([string]$short).Trim(); dirty = ($code -eq 1) -or $new.Count -gt 0 }
    }
    catch { $null }
}

# Every file under Root (relative, forward slashes, in byte order), every folder, and every link or junction, which is
# listed and never followed, so nothing outside the folder is read.
function Get-DepotFiles([string] $Root) {
    $files = [System.Collections.Generic.List[object]]::new()
    $links = [System.Collections.Generic.List[string]]::new()
    $dirs = [System.Collections.Generic.List[string]]::new()
    $pending = [System.Collections.Generic.Stack[object]]::new()
    $pending.Push([pscustomobject]@{ Dir = [IO.DirectoryInfo]::new((Resolve-FullPath $Root)); Rel = '' })
    while ($pending.Count -gt 0) {
        $top = $pending.Pop()
        # without arguments it lists hidden and system files too, and never goes into a link
        foreach ($e in $top.Dir.EnumerateFileSystemInfos()) {
            $rel = if ($top.Rel) { $top.Rel + '/' + $e.Name } else { $e.Name }
            if ($e.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { $links.Add($rel) }
            elseif ($e -is [IO.DirectoryInfo]) {
                $dirs.Add($rel)
                $pending.Push([pscustomobject]@{ Dir = $e; Rel = $rel })
            }
            else { $files.Add([pscustomobject]@{ Path = $rel; Size = [long]$e.Length }) }
        }
    }
    # byte (ordinal) order, as the 1.x manifest's, so a manifest is the same on every machine
    $files.Sort([Comparison[object]] { param($a, $b) [string]::CompareOrdinal($a.Path, $b.Path) })
    $links.Sort([StringComparer]::Ordinal)
    $dirs.Sort([StringComparer]::Ordinal)
    [pscustomobject]@{ Files = $files.ToArray(); Links = $links.ToArray(); Dirs = $dirs.ToArray() }
}

function Get-Sha256([string] $Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

function Get-TextSha256([string] $Text) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Text))).ToLowerInvariant()
}

# The machine and the optional header's magic of a Windows program (0x8664 and 0x20B for a 64-bit one), or null.
function Read-PeHeader([string] $Path) {
    $fs = [IO.File]::OpenRead($Path)
    try {
        if ($fs.Length -lt 512) { return $null }
        $br = [IO.BinaryReader]::new($fs)
        if ($br.ReadUInt16() -ne 0x5A4D) { return $null }
        $fs.Position = 0x3C
        $pe = [long]$br.ReadUInt32()
        if ($pe + 26 -gt $fs.Length) { return $null }
        $fs.Position = $pe
        if ($br.ReadUInt32() -ne 0x00004550) { return $null }
        $machine = [int]$br.ReadUInt16()
        $fs.Position = $pe + 24
        [pscustomobject]@{ Machine = $machine; Magic = [int]$br.ReadUInt16() }
    }
    finally { $fs.Dispose() }
}

# Whether a Unity serialized file holds Value as Unity keeps a string: its length (4 bytes, little-endian), then its bytes.
function Test-SerializedString([string] $Path, [string] $Value) {
    $data = [IO.File]::ReadAllBytes($Path)
    $v = [Text.Encoding]::UTF8.GetBytes($Value)
    $needle = [byte[]]::new(4 + $v.Length)
    [BitConverter]::GetBytes([int]$v.Length).CopyTo($needle, 0)
    $v.CopyTo($needle, 4)
    $latin1 = [Text.Encoding]::Latin1
    $latin1.GetString($data).IndexOf($latin1.GetString($needle), [StringComparison]::Ordinal) -ge 0
}

<#
    What a method's IL returns when all it does is load a constant true or false and return it, as a compiler writes
    `return true;` (ldc.i4.1, ret; a compile for debugging adds a nop and a local, which are followed), or null for
    anything else, such as a call or a field read.
#>
function Get-ConstantBool([byte[]] $IL) {
    $stack = [System.Collections.Generic.Stack[int]]::new()
    $local = $null
    $at = 0
    # a few steps are enough for any constant; a jump backwards cannot keep it going
    for ($step = 0; $step -lt 64 -and $at -ge 0 -and $at -lt $IL.Length; $step++) {
        $op = [int]$IL[$at]
        if ($op -eq 0x00) { $at++ }
        elseif ($op -eq 0x16 -or $op -eq 0x17) {
            # ldc.i4.0 (false), ldc.i4.1 (true)
            $stack.Push($op - 0x16)
            $at++
        }
        elseif ($op -eq 0x0A) {
            # stloc.0
            if ($stack.Count -eq 0) { return $null }
            $local = $stack.Pop()
            $at++
        }
        elseif ($op -eq 0x06) {
            # ldloc.0
            if ($null -eq $local) { return $null }
            $stack.Push($local)
            $at++
        }
        elseif ($op -eq 0x2B) {
            # br.s, with a signed one-byte offset from the next instruction
            if ($at + 1 -ge $IL.Length) { return $null }
            $offset = [int]$IL[$at + 1]
            if ($offset -gt 127) { $offset -= 256 }
            $at += 2 + $offset
        }
        elseif ($op -eq 0x2A) {
            # ret
            if ($stack.Count -ne 1) { return $null }
            return ($stack.Pop() -eq 1)
        }
        else { return $null }
    }
    return $null
}

<#
    Which copy a player's WareFlow.Game.dll was compiled as, read from its metadata and the IL of BuildChannel's Steam
    property without loading the assembly: Channel 'steam' when the property is a constant true, 'github' when it is a
    constant false, otherwise null with Why saying what was found instead.
#>
function Get-PlayerChannel([string] $Dll) {
    $dot = $script:ChannelType.LastIndexOf('.')
    $ns = $script:ChannelType.Substring(0, $dot)
    $typeName = $script:ChannelType.Substring($dot + 1)
    $what = "$typeName.$($script:ChannelProperty)"
    $fs = $null
    $pe = $null
    try {
        $fs = [IO.File]::OpenRead($Dll)
        $pe = [System.Reflection.PortableExecutable.PEReader]::new($fs)
        if (-not $pe.HasMetadata) { return [pscustomobject]@{ Channel = $null; Why = 'it is not a .NET assembly' } }
        $md = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $type = $false
        $getter = $null
        foreach ($th in $md.TypeDefinitions) {
            $t = $md.GetTypeDefinition($th)
            if ($md.GetString($t.Name) -cne $typeName -or $md.GetString($t.Namespace) -cne $ns) { continue }
            $type = $true
            foreach ($ph in $t.GetProperties()) {
                $p = $md.GetPropertyDefinition($ph)
                if ($md.GetString($p.Name) -ceq $script:ChannelProperty) { $getter = $p.GetAccessors().Getter }
            }
        }
        if (-not $type) { return [pscustomobject]@{ Channel = $null; Why = "it has no $($script:ChannelType), so it was built before the Steam and GitHub copies were told apart" } }
        if ($null -eq $getter -or $getter.IsNil) { return [pscustomobject]@{ Channel = $null; Why = "its $typeName has no $($script:ChannelProperty) property" } }
        $method = $md.GetMethodDefinition($getter)
        if ($method.RelativeVirtualAddress -eq 0) { return [pscustomobject]@{ Channel = $null; Why = "its $what has no body" } }
        $il = [System.Reflection.Metadata.PEReaderExtensions]::GetMethodBody($pe, $method.RelativeVirtualAddress).GetILBytes()
        $value = Get-ConstantBool $il
        if ($null -eq $value) { return [pscustomobject]@{ Channel = $null; Why = "its $what is not compiled as a constant (IL $([BitConverter]::ToString($il)))" } }
        [pscustomobject]@{ Channel = $(if ($value) { 'steam' } else { 'github' }); Why = '' }
    }
    catch { [pscustomobject]@{ Channel = $null; Why = "it cannot be read as a .NET assembly ($($_.Exception.Message))" } }
    finally {
        if ($null -ne $pe) { $pe.Dispose() }
        if ($null -ne $fs) { $fs.Dispose() }
    }
}

function Get-ForbiddenReason([string] $Path) {
    foreach ($rule in $script:Forbidden) {
        if ([regex]::IsMatch($Path, $rule.Re, [Text.RegularExpressions.RegexOptions]::IgnoreCase)) { return $rule.Why }
    }
    return $null
}

<#
    Runs every check on a depot folder (or a copy Steam installed). Returns the checks ({ Level PASS, WARN or FAIL; Id;
    Message; Fix }) with the folder's files, links and folders, and the copy its WareFlow.Game.dll was compiled as
    (Channel: steam, github or null). SkipExeInfo leaves out the exe's header, Unity version and signature (the
    self-test's stand-ins have no real WareFlow.exe); MinBytes and MaxBytes bound the size.
#>
function Test-SteamDepot {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $Folder,
        [string] $RepoRoot = $script:RepoRoot,
        [switch] $SkipExeInfo,
        [long] $MinBytes = $script:MinBytes,
        [long] $MaxBytes = $script:MaxBytes
    )
    $checks = [System.Collections.Generic.List[object]]::new()
    function Add-Check([string] $Level, [string] $Id, [string] $Message, [string] $Fix = '') {
        $checks.Add([pscustomobject]@{ Level = $Level; Id = $Id; Message = $Message; Fix = $Fix })
    }
    $rebuild = 'Build the Steam player again (WareFlow > Build Steam player) and stage it again: pwsh unity/Steam/steam-depot.ps1 -Replace.'

    $Folder = Resolve-FullPath $Folder
    if (-not [IO.Directory]::Exists($Folder)) {
        Add-Check FAIL folder "$Folder is not a folder" 'Stage the depot first: pwsh unity/Steam/steam-depot.ps1 copies the Steam player into unity/Build/Steam/depot.'
        return [pscustomobject]@{ Checks = $checks.ToArray(); Files = @(); Links = @(); Dirs = @(); TotalBytes = 0L; Channel = $null }
    }
    $walk = Get-DepotFiles -Root $Folder
    $files = $walk.Files
    $sizeOf = [System.Collections.Generic.Dictionary[string, long]]::new([StringComparer]::OrdinalIgnoreCase)
    $total = 0L
    foreach ($f in $files) { $sizeOf[$f.Path] = $f.Size; $total += $f.Size }
    function Has([string] $Rel) { $sizeOf.ContainsKey($Rel) -and $sizeOf[$Rel] -gt 0 }
    function HasFolder([string] $Rel) {
        $prefix = $Rel + '/'
        foreach ($f in $files) { if ($f.Path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) -and $f.Size -gt 0) { return $true } }
        $false
    }
    function Test-UnderAny([string] $Rel, $Prefixes) {
        foreach ($p in $Prefixes) { if ($Rel.StartsWith($p, [StringComparison]::OrdinalIgnoreCase)) { return $true } }
        $false
    }
    Add-Check PASS folder ('{0} files, {1:N1} MB' -f $files.Count, ($total / 1MB))

    if ($walk.Links.Count) { Add-Check FAIL links "links or junctions in the folder (never followed): $(Join-List $walk.Links)" 'A depot holds plain files only: stage it again from a player folder without them.' }
    else { Add-Check PASS links 'no links or junctions' }

    # Steam's launch option runs WareFlow.exe from the depot's root, and the depot carries the player's own files only
    $allowed = $script:Required + $script:Optional + $script:Notices
    $top = [System.Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    foreach ($f in $files) { [void]$top.Add($f.Path.Split('/')[0]) }
    foreach ($d in $walk.Dirs) { [void]$top.Add($d.Split('/')[0]) }
    foreach ($l in $walk.Links) { [void]$top.Add($l.Split('/')[0]) }
    $extra = @(foreach ($name in $top) { if ($allowed -notcontains $name) { $name } })
    if ($extra.Count) { Add-Check FAIL top-level "not one of the player's files: $(Join-List $extra)" "A depot holds only $($allowed -join ', '): stage it with steam-depot.ps1, which copies only those." }
    else { Add-Check PASS top-level 'only the player''s own files at the root' }

    $missing = @(foreach ($name in $script:Required) { if (-not ((Has $name) -or (HasFolder $name))) { $name } })
    if ($missing.Count) { Add-Check FAIL player "missing or empty: $(Join-List $missing)" $rebuild }
    else { Add-Check PASS player ('WareFlow.exe ({0:N1} MB) with UnityPlayer.dll, WareFlow_Data and MonoBleedingEdge' -f ($sizeOf['WareFlow.exe'] / 1MB)) }

    $hasSerialised = (Has 'WareFlow_Data/globalgamemanagers') -and (Has 'WareFlow_Data/level0')
    $hasBundle = Has 'WareFlow_Data/data.unity3d'
    $absent = @(foreach ($rel in $script:DataFiles) { if (-not (Has $rel)) { $rel } })
    if (-not ($hasSerialised -or $hasBundle)) { $absent += 'WareFlow_Data/globalgamemanagers and level0 (or data.unity3d)' }
    if ($absent.Count) { Add-Check FAIL data "the player cannot start without: $(Join-List $absent)" $rebuild }
    else { Add-Check PASS data 'the data folder: settings, the scene, resources, the game''s assemblies and the Mono runtime' }

    if (Has 'WareFlow_Data/ScriptingAssemblies.json') {
        try {
            $json = [IO.File]::ReadAllText((Join-Path $Folder 'WareFlow_Data/ScriptingAssemblies.json')) | ConvertFrom-Json
            $raw = Get-Field $json 'names'
            $names = if ($null -eq $raw) { @() } else { @($raw) }
            $gone = @(foreach ($n in $names) { if (-not (Has "WareFlow_Data/Managed/$n")) { $n } })
            if (-not $names.Count) { Add-Check FAIL managed 'ScriptingAssemblies.json names no assemblies' $rebuild }
            elseif ($gone.Count) { Add-Check FAIL managed "assemblies ScriptingAssemblies.json names that are not in WareFlow_Data/Managed: $(Join-List $gone)" $rebuild }
            else { Add-Check PASS managed "all $($names.Count) assemblies ScriptingAssemblies.json names are in WareFlow_Data/Managed" }
        }
        catch { Add-Check FAIL managed "ScriptingAssemblies.json cannot be read: $($_.Exception.Message)" $rebuild }
    }

    $id = Get-WareFlowIdentity -RepoRoot $RepoRoot
    if (Has 'WareFlow_Data/app.info') {
        $lines = [IO.File]::ReadAllText((Join-Path $Folder 'WareFlow_Data/app.info')) -split '\r?\n'
        $company = $lines[0]
        $product = if ($lines.Count -gt 1) { $lines[1] } else { '' }
        if ($company -ceq $id.Company -and $product -ceq $id.ProductName) { Add-Check PASS identity "company $company, product $product, as GameVersion.cs" }
        else { Add-Check FAIL identity "app.info says company '$company', product '$product'; GameVersion.cs says '$($id.Company)', '$($id.ProductName)'" 'Editor/BuildTools writes GameVersion''s names into Player Settings before every build: build the Steam player again.' }
    }

    if ($hasSerialised) {
        if (Test-SerializedString -Path (Join-Path $Folder 'WareFlow_Data/globalgamemanagers') -Value $id.Version) { Add-Check PASS version "version $($id.Version), as GameVersion.cs" }
        else { Add-Check FAIL version "the player's settings (WareFlow_Data/globalgamemanagers) do not hold version $($id.Version), GameVersion.cs's" "It was built before GameVersion.Version became $($id.Version): build the Steam player again." }
    }
    elseif ($hasBundle) { Add-Check WARN version 'the player is packed into data.unity3d, so its version cannot be read here' 'BuildTools builds it unpacked (BuildOptions.None); check the version on the title screen.' }

    # the Steam copy, not the GitHub one, which would check GitHub for updates and offer them
    $channel = $null
    if (Has $script:ChannelAssembly) {
        $found = Get-PlayerChannel (Join-Path $Folder $script:ChannelAssembly)
        $channel = $found.Channel
        $what = "$($script:ChannelType).$($script:ChannelProperty)"
        $steamFix = 'Build it with WareFlow > Build Steam player (not Build Windows player, the GitHub copy), then stage it again: pwsh unity/Steam/steam-depot.ps1 -Replace.'
        if ($channel -ceq 'steam') { Add-Check PASS channel "the Steam build: $what is compiled true in WareFlow.Game.dll, so there is no GitHub update check" }
        elseif ($channel -ceq 'github') { Add-Check FAIL channel "the GitHub build: $what is compiled false in WareFlow.Game.dll, so it would check GitHub for updates and offer them" $steamFix }
        else { Add-Check FAIL channel "which copy this is cannot be told from WareFlow.Game.dll: $($found.Why)" $steamFix }
    }

    if (Has 'WareFlow_Data/boot.config') {
        $dev = @([IO.File]::ReadAllLines((Join-Path $Folder 'WareFlow_Data/boot.config')) | Where-Object { $_ -match '^\s*(player-connection-[a-z-]+=|wait-for-native-debugger=1|wait-for-managed-debugger=1)' })
        if ($dev.Count) { Add-Check FAIL development "boot.config has a Development Build's debugger or profiler settings: $(Join-List $dev)" 'Build the Steam player with Development Build off: BuildTools builds with BuildOptions.None.' }
        else { Add-Check PASS development 'not a Development Build: no debugger or profiler connection in boot.config' }
    }

    $noticeProblems = @(foreach ($name in $script:Notices) {
            $from = 'Assets/' + $script:NoticeSources[$name]
            $source = Join-Path $RepoRoot ('unity/WareFlow/' + $from)
            if (-not (Has $name)) { "$name is missing or empty" }
            elseif (-not [IO.File]::Exists($source)) { "$name has no source at $from" }
            elseif ((Get-Sha256 (Join-Path $Folder $name)) -cne (Get-Sha256 $source)) { "$name differs from $from" }
        })
    if ($noticeProblems.Count) { Add-Check FAIL notices (Join-List $noticeProblems) 'BuildTools copies the credits and licences beside the exe after every build: build the Steam player again from this checkout.' }
    else { Add-Check PASS notices "$($script:Notices -join ', ') present and as under Assets" }

    $programs = @(foreach ($f in $files) { if ($f.Path -match '\.(exe|msi|bat|cmd|ps1|psm1|vbs|com|scr|lnk)$' -and $script:Programs -notcontains $f.Path) { $f.Path } })
    if ($programs.Count) { Add-Check FAIL one-program "other programs in the folder: $(Join-List $programs)" 'An installer, uninstaller or script does not belong in a Steam depot: stage the Steam player build with steam-depot.ps1.' }
    else { Add-Check PASS one-program 'WareFlow.exe is the only program (with Unity''s crash handler)' }

    $bad = [System.Collections.Generic.List[string]]::new()
    $flagged = [System.Collections.Generic.List[string]]::new()
    foreach ($d in $walk.Dirs) {
        if (Test-UnderAny $d $flagged) { continue }
        $why = Get-ForbiddenReason "$d/"
        if ($why) { $bad.Add("$d/ ($why)"); $flagged.Add("$d/") }
    }
    foreach ($f in $files) {
        if (Test-UnderAny $f.Path $flagged) { continue }
        $why = Get-ForbiddenReason $f.Path
        if ($why) { $bad.Add("$($f.Path) ($why)") }
    }
    if ($bad.Count) { Add-Check FAIL forbidden "files that must not ship: $(Join-List $bad 20)" 'Take them out of the Steam player''s folder (or find what put them there) and stage it again: pwsh unity/Steam/steam-depot.ps1 -Replace.' }
    else { Add-Check PASS forbidden 'no keys, Steam login or Steamworks files, saves, settings, logs, dumps, archives, updater files, debug symbols, pictures or project files' }

    $mb = $total / 1MB
    if ($total -lt $MinBytes) { Add-Check FAIL size ('{0:N1} MB, less than the {1:N0} MB a whole player has at least' -f $mb, ($MinBytes / 1MB)) $rebuild }
    elseif ($total -gt $MaxBytes) { Add-Check WARN size ('{0:N1} MB, more than {1:N0} MB (the 2.2.0 player is about 167 MB)' -f $mb, ($MaxBytes / 1MB)) 'Look in the manifest for a large file that does not belong (a capture, a copy of a build).' }
    else { Add-Check PASS size ('{0:N1} MB' -f $mb) }

    if (-not $SkipExeInfo -and (Has 'WareFlow.exe')) {
        $exe = Join-Path $Folder 'WareFlow.exe'
        $pe = Read-PeHeader $exe
        if ($null -eq $pe -or $pe.Machine -ne 0x8664 -or $pe.Magic -ne 0x20B) { Add-Check FAIL exe-info 'WareFlow.exe is not a 64-bit Windows program' $rebuild }
        else {
            $pv = ([string][Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion).Trim()
            if ($id.UnityVersion -and ($pv -split ' ')[0] -ceq $id.UnityVersion) { Add-Check PASS exe-info "64-bit, made with Unity $pv, as ProjectVersion.txt" }
            else { Add-Check FAIL exe-info "WareFlow.exe was made with Unity '$pv'; the project is on $($id.UnityVersion)" "Build the Steam player in Unity $($id.UnityVersion) (ProjectVersion.txt); THIRD-PARTY-NOTICES.txt names that version." }
        }
        try {
            $sig = Get-AuthenticodeSignature -LiteralPath $exe
            if ($sig.Status -eq 'Valid') { Add-Check PASS signature "WareFlow.exe carries a valid Authenticode signature ($($sig.SignerCertificate.Subject))" }
            else { Add-Check WARN signature "WareFlow.exe is not code-signed ($($sig.Status))" 'Optional: Steam does not need a signature; it only keeps SmartScreen and some antivirus quieter outside Steam.' }
        }
        catch { Add-Check WARN signature "the signature could not be read: $($_.Exception.Message)" }
    }

    [pscustomobject]@{ Checks = $checks.ToArray(); Files = $files; Links = $walk.Links; Dirs = $walk.Dirs; TotalBytes = $total; Channel = $channel }
}

function Write-CheckReport([object[]] $Checks) {
    foreach ($c in $Checks) {
        Write-Host ('{0}  {1} {2}' -f $c.Level, $c.Id.PadRight(14), $c.Message)
        if ($c.Level -ne 'PASS' -and $c.Fix) { Write-Host ('      {0} -> {1}' -f ''.PadRight(14), $c.Fix) }
    }
}

# The manifest of a folder: every file with its size and SHA-256, and one SHA-256 over that list (the 1.x format), with
# Extra's members after the generator.
function New-DepotManifest {
    param(
        [Parameter(Mandatory)] [string] $Folder,
        [Parameter(Mandatory)] [AllowEmptyCollection()] [object[]] $Files,
        [System.Collections.IDictionary] $Extra = @{}
    )
    $listed = @(foreach ($f in $Files) { [ordered]@{ path = $f.Path; size = [long]$f.Size; sha256 = (Get-Sha256 (Join-Path $Folder $f.Path)) } })
    $lines = [Text.StringBuilder]::new()
    $total = 0L
    foreach ($f in $listed) {
        [void]$lines.Append("$($f.sha256)  $($f.size)  $($f.path)`n")
        $total += $f.size
    }
    $m = [ordered]@{ generator = 'unity/Steam/SteamDepot.psm1' }
    foreach ($k in $Extra.Keys) { $m[$k] = $Extra[$k] }
    $m['fileCount'] = $listed.Count
    $m['totalBytes'] = $total
    $m['contentSha256'] = Get-TextSha256 $lines.ToString()
    $m['files'] = $listed
    [pscustomobject]$m
}

# What differs between two manifests' file lists (either may be read back from its JSON file).
function Compare-DepotManifest {
    param([Parameter(Mandatory)] $Expected, [Parameter(Mandatory)] $Actual)
    $want = [System.Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
    $have = [System.Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
    foreach ($f in @(Get-Field $Expected 'files')) { if ($null -ne $f) { $want[[string](Get-Field $f 'path')] = $f } }
    foreach ($f in @(Get-Field $Actual 'files')) { if ($null -ne $f) { $have[[string](Get-Field $f 'path')] = $f } }
    $missing = @(foreach ($p in $want.Keys) { if (-not $have.ContainsKey($p)) { $p } })
    $extra = @(foreach ($p in $have.Keys) { if (-not $want.ContainsKey($p)) { $p } })
    $changed = @(foreach ($p in $want.Keys) {
            if ($have.ContainsKey($p) -and (([string](Get-Field $have[$p] 'sha256') -cne [string](Get-Field $want[$p] 'sha256')) -or ([long](Get-Field $have[$p] 'size') -ne [long](Get-Field $want[$p] 'size')))) { $p }
        })
    [pscustomobject]@{ Missing = $missing; Extra = $extra; Changed = $changed; Same = ($missing.Count + $extra.Count + $changed.Count) -eq 0 }
}

function Write-DepotManifest {
    param(
        [Parameter(Mandatory)] $Manifest,
        [Parameter(Mandatory)] [string] $Path,
        [Parameter(Mandatory)] [string] $Folder
    )
    $Path = Resolve-FullPath $Path
    if (Test-PathInside -Inner ([IO.Path]::GetDirectoryName($Path)) -Outer $Folder) {
        throw "The manifest can't go inside $($Folder): the depot would carry it. Write it next to the folder."
    }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    [IO.File]::WriteAllText($Path, ($Manifest | ConvertTo-Json -Depth 6) + "`n", [Text.UTF8Encoding]::new($false))
}

<#
    Copies a player build into a depot folder of its own: the player's own files only (the installer's fixed list), file
    by file, never following a link and never changing the player's folder. A depot already there is refused, or with
    Replace moved aside to <depot>.replaced-<UTC time> (nothing is deleted). Returns what was copied and left out.
#>
function New-SteamDepot {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $PlayerDir,
        [Parameter(Mandatory)] [string] $DepotDir,
        [switch] $Replace
    )
    $PlayerDir = Resolve-FullPath $PlayerDir
    $DepotDir = Resolve-FullPath $DepotDir
    if (-not [IO.File]::Exists((Join-Path $PlayerDir 'WareFlow.exe'))) {
        throw "There is no player build in $PlayerDir (WareFlow.exe is missing). Build the Steam player first: WareFlow > Build Steam player."
    }
    if ((Test-PathInside -Inner $DepotDir -Outer $PlayerDir) -or (Test-PathInside -Inner $PlayerDir -Outer $DepotDir)) {
        throw "The depot ($DepotDir) and the player ($PlayerDir) must be separate folders, neither inside the other."
    }
    $walk = Get-DepotFiles $PlayerDir
    if ($walk.Links.Count) { throw "The player's folder has links or junctions ($(Join-List $walk.Links)); a depot holds plain files only, so nothing was copied." }
    $aside = $null
    if ([IO.Directory]::Exists($DepotDir) -and [IO.Directory]::GetFileSystemEntries($DepotDir).Length -gt 0) {
        if (-not $Replace) { throw "$DepotDir already holds a depot. Check it as it is (pwsh unity/Steam/steam-validate.ps1), or pass -Replace to move it aside first (nothing is deleted)." }
        $aside = $DepotDir.TrimEnd('\', '/') + '.replaced-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture)
        [IO.Directory]::Move($DepotDir, $aside)
    }
    [void][IO.Directory]::CreateDirectory($DepotDir)
    $allowed = $script:Required + $script:Optional + $script:Notices
    $leftOut = [System.Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    $copied = 0
    $bytes = 0L
    foreach ($f in $walk.Files) {
        $top = $f.Path.Split('/')[0]
        if ($allowed -notcontains $top) { [void]$leftOut.Add($top); continue }
        $to = Join-Path $DepotDir $f.Path
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        [IO.File]::Copy((Join-Path $PlayerDir $f.Path), $to, $false)
        $copied++
        $bytes += $f.Size
    }
    foreach ($d in $walk.Dirs) {
        $top = $d.Split('/')[0]
        if ($allowed -notcontains $top) { [void]$leftOut.Add($top) }
    }
    [pscustomobject]@{ Depot = $DepotDir; Copied = $copied; Bytes = $bytes; LeftOut = [string[]]@($leftOut); Aside = $aside }
}

# What is wrong with the IDs and the branch, or null. Branch null means none was given.
function Test-SteamIds {
    param(
        [AllowEmptyString()] [AllowNull()] [string] $App,
        [AllowEmptyString()] [AllowNull()] [string] $Depot,
        $Branch = $null,
        [switch] $Upload
    )
    # \z, not $: in .NET, $ also matches before a final newline; [0-9], not \d, which matches other scripts' digits
    $isId = { param([string] $v) $v -match '^[1-9][0-9]{0,9}\z' -and [uint64]$v -le [uint32]::MaxValue }
    if (-not (& $isId $App)) { return "-App must be the App ID Steamworks gave the game (a number), not '$App'" }
    if (-not (& $isId $Depot)) { return "-Depot must be the game's Windows depot ID from Steamworks (a number), not '$Depot'" }
    if ($App -ceq $script:ExampleApp) { return '480 is Valve''s example game, Spacewar, not WareFlow' }
    if ($App -ceq $Depot) { return 'the depot ID is a different number from the App ID (usually the App ID + 1)' }
    if ($null -ne $Branch) {
        $b = [string]$Branch
        if ($b -notmatch '^[A-Za-z0-9_-]{1,64}\z') { return "-Branch must be the name of a beta branch made in Steamworks, not '$b'" }
        if ($b -in @('default', 'public')) { return 'the default branch can only be set live by hand in Steamworks (App Admin > SteamPipe > Builds), not from a script' }
        if (-not $Upload) { return '-Branch sets an uploaded build live on that branch, so it needs -Upload; a preview build uploads nothing' }
    }
    return $null
}

# A value inside a VDF string: backslashes doubled and quotes escaped.
function Format-VdfString([string] $Text) { $Text.Replace('\', '\\').Replace('"', '\"') }

# A folder as SteamPipe wants it in a script: absolute, with one separator after it, escaped.
function Format-VdfFolder([string] $Path) {
    Format-VdfString ((Resolve-FullPath $Path).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar)
}

# The template with each <PLACEHOLDER> filled from Values and its header comment (which says it is a template) swapped
# for Header; a placeholder left without a string value is refused, so no script goes out half filled.
function Expand-VdfTemplate {
    param(
        [Parameter(Mandatory)] [string] $Text,
        [Parameter(Mandatory)] [System.Collections.IDictionary] $Values,
        [Parameter(Mandatory)] [string[]] $Header
    )
    $nl = if ($Text.Contains("`r`n")) { "`r`n" } else { "`n" }
    # the same header as the 1.x fillTemplate leaves out: every comment or blank line before the body
    $body = [regex]::Replace($Text, '^(\s*//.*\r?\n|\s*\r?\n)*', '')
    $fill = [System.Text.RegularExpressions.MatchEvaluator] {
        param($m)
        $key = $m.Groups[1].Value
        if ($Values.Contains($key) -and $Values[$key] -is [string]) { $Values[$key] } else { $m.Value }
    }
    $out = [regex]::Replace($body, '<([A-Z_]+)>', $fill)
    $left = @([regex]::Matches($out, '<([A-Z_]+)>') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
    if ($left.Count) { throw "placeholders left unfilled: $($left -join ', ')" }
    (@($Header | ForEach-Object { "// $_" }) -join $nl) + $nl + $out
}

# The placeholders a template's body holds (its header comment left out).
function Get-VdfPlaceholders([string] $Text) {
    $body = [regex]::Replace($Text, '^(\s*//.*\r?\n|\s*\r?\n)*', '')
    @([regex]::Matches($body, '<([A-Z_]+)>') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique -CaseSensitive)
}

<#
    Writes app_build_<App>.vdf and depot_build_<Depot>.vdf from the templates into <OutDir>\scripts, with <OutDir>\output as
    SteamPipe's BuildOutput. The IDs and the branch are checked again here, so nothing can write a script for Spacewar or
    the default branch; both scripts are filled before either is written.
#>
function Write-SteampipeScripts {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $App,
        [Parameter(Mandatory)] [string] $Depot,
        [Parameter(Mandatory)] [string] $ContentRoot,
        [Parameter(Mandatory)] [string] $OutDir,
        [Parameter(Mandatory)] [string] $Description,
        [string] $Branch = '',
        [switch] $Upload,
        [string] $Templates = $script:Templates
    )
    $problem = Test-SteamIds -App $App -Depot $Depot -Branch $(if ($Branch) { $Branch } else { $null }) -Upload:$Upload
    if ($problem) { throw $problem }
    $ContentRoot = Resolve-FullPath $ContentRoot
    $OutDir = Resolve-FullPath $OutDir
    if ((Test-PathInside -Inner $OutDir -Outer $ContentRoot) -or (Test-PathInside -Inner $ContentRoot -Outer $OutDir)) {
        throw "The SteamPipe folder ($OutDir) and the depot ($ContentRoot) must be separate folders, neither inside the other."
    }
    $scripts = Join-Path $OutDir 'scripts'
    $output = Join-Path $OutDir 'output'
    $desc = $Description -replace '["\r\n]', ''
    $values = @{
        STEAM_APP_ID      = $App
        WINDOWS_DEPOT_ID  = $Depot
        BUILD_DESCRIPTION = (Format-VdfString $desc)
        PREVIEW           = $(if ($Upload) { '0' } else { '1' })
        SET_LIVE_BRANCH   = (Format-VdfString $Branch)
        CONTENT_ROOT      = (Format-VdfFolder $ContentRoot)
        BUILD_OUTPUT      = (Format-VdfFolder $output)
    }
    $what = if (-not $Upload) { 'A PREVIEW build: SteamPipe checks the files and writes a manifest to BuildOutput, and uploads nothing.' } elseif ($Branch) { "An UPLOAD, set live on the beta branch `"$Branch`"." } else { 'An UPLOAD, set live on no branch.' }
    $header = @("Written by unity/Steam/steampipe-scripts.ps1 from steam/steamworks-templates/ for $desc.", $what)
    $appText = Expand-VdfTemplate -Text ([IO.File]::ReadAllText((Join-Path $Templates 'app_build.template.vdf'))) -Values $values -Header $header
    $depotText = Expand-VdfTemplate -Text ([IO.File]::ReadAllText((Join-Path $Templates 'depot_build.template.vdf'))) -Values $values -Header $header
    [void][IO.Directory]::CreateDirectory($scripts)
    [void][IO.Directory]::CreateDirectory($output)
    $appFile = Join-Path $scripts "app_build_$App.vdf"
    $depotFile = Join-Path $scripts "depot_build_$Depot.vdf"
    $utf8 = [Text.UTF8Encoding]::new($false)
    [IO.File]::WriteAllText($appFile, $appText, $utf8)
    [IO.File]::WriteAllText($depotFile, $depotText, $utf8)
    [pscustomobject]@{ AppFile = $appFile; DepotFile = $depotFile; Output = $output }
}

# The command for Andrew to run himself: the build account by name only; steamcmd asks for the password and Steam Guard code.
function Get-SteamcmdCommand([string] $AppFile) {
    '& "<Steamworks SDK>\tools\ContentBuilder\builder\steamcmd.exe" +login <build account name> +run_app_build "' + $AppFile + '" +quit'
}

Export-ModuleMember -Function @(
    'Resolve-FullPath', 'Test-PathInside', 'Join-List', 'Get-Field', 'Get-SteamPaths', 'Get-DepotManifestPath',
    'Get-WareFlowIdentity', 'Get-GitSource', 'Get-DepotFiles', 'Get-ConstantBool', 'Get-PlayerChannel', 'Test-SteamDepot',
    'Write-CheckReport', 'New-DepotManifest', 'Compare-DepotManifest', 'Write-DepotManifest', 'New-SteamDepot',
    'Test-SteamIds', 'Format-VdfString', 'Format-VdfFolder', 'Expand-VdfTemplate', 'Get-VdfPlaceholders',
    'Write-SteampipeScripts', 'Get-SteamcmdCommand'
)
