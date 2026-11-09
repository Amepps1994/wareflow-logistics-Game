#Requires -Version 7.5
<#
.SYNOPSIS
    Checks the Steam depot scripts in unity/Steam without Pester: the depot checks on stand-in players, staging, the
    manifest, the IDs, the VDF templates and the scripts' refusals.

.DESCRIPTION
    Builds small stand-in player folders (a few bytes per file, named as a Unity player names them, with the real credits
    and licences copied from under Assets and a tiny WareFlow.Game.dll written here with a BuildChannel.Steam compiled
    true, false or otherwise) in a folder of its own under the system's temporary folder, runs SteamDepot.psm1's
    functions and the scripts' refusals on them, and prints ok or FAIL for each case. It reads the repository
    (GameVersion.cs, ProjectVersion.txt, the credits and licences, steam/steamworks-templates) and writes nothing outside
    its own temporary folder, which it removes at the end (-Keep leaves it and says where). It never runs steamcmd, Unity
    or the game, and never loads the assemblies it writes; it runs pwsh on the scripts to check their exit codes.

    It needs PowerShell 7.5 or later (.NET 9's PersistedAssemblyBuilder writes the stand-in assemblies); the scripts it
    checks need 7.2.

    Exits 0 when every case passes, 1 otherwise.

.PARAMETER Keep
    Leave the stand-ins in the temporary folder to look at.

.EXAMPLE
    pwsh unity/Steam/steam-selftest.ps1
#>
[CmdletBinding()]
param([switch] $Keep)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'SteamDepot.psm1') -Force

$paths = Get-SteamPaths
$id = Get-WareFlowIdentity
$assets = Join-Path $paths.RepoRoot 'unity\WareFlow\Assets'
$pwshExe = [Environment]::ProcessPath
$root = Join-Path ([IO.Path]::GetTempPath()) ('wareflow-steam-selftest-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)
$script:failed = [System.Collections.Generic.List[string]]::new()
$script:ran = 0

# One case: its block gives $true when it holds; anything else, or an error, fails it.
function Case([string] $Name, [scriptblock] $Test) {
    $script:ran++
    try {
        $r = @(& $Test)
        if ($r.Count -eq 1 -and $r[0] -is [bool] -and $r[0]) { Write-Host "ok    $Name" }
        else {
            $script:failed.Add($Name)
            Write-Host "FAIL  $Name (it gave: $($r -join ', '))" -ForegroundColor Red
        }
    }
    catch {
        $script:failed.Add($Name)
        Write-Host "FAIL  $Name ($($_.Exception.Message))" -ForegroundColor Red
    }
}

function Write-File([string] $Path, $Content) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    if ($Content -is [array]) { [IO.File]::WriteAllBytes($Path, [byte[]]$Content) }
    else { [IO.File]::WriteAllText($Path, [string]$Content) }
}

# A version as Unity keeps a string in globalgamemanagers: its length (4 bytes, little-endian), then its bytes.
function Get-SerializedVersion([string] $Version) {
    $v = [Text.Encoding]::UTF8.GetBytes($Version)
    , [byte[]](@(1, 0, 0, 0) + [BitConverter]::GetBytes([int]$v.Length) + $v + @(0, 0, 0))
}

<#
    A stand-in WareFlow.Game.dll's bytes: an assembly holding WareFlow.Game.BuildChannel whose Steam property is compiled
    as Kind says: 'steam' (return true), 'github' (return false), 'debug-steam' (return true as a compile for debugging
    writes it, with a nop and a local), 'runtime' (a field read when it runs), 'no-property' (the class without it) or
    'older' (no BuildChannel at all, as every player before phase 3).
#>
function New-ChannelAssembly([string] $Kind) {
    $ab = [System.Reflection.Emit.PersistedAssemblyBuilder]::new([Reflection.AssemblyName]::new('WareFlow.Game'), [object].Assembly)
    $mb = $ab.DefineDynamicModule('WareFlow.Game.dll')
    $op = [System.Reflection.Emit.OpCodes]
    if ($Kind -ceq 'older') { [void]$mb.DefineType('WareFlow.Game.GameVersion', [Reflection.TypeAttributes]'Public, Abstract, Sealed, Class', [object]).CreateType() }
    else {
        $tb = $mb.DefineType('WareFlow.Game.BuildChannel', [Reflection.TypeAttributes]'Public, Abstract, Sealed, Class, BeforeFieldInit', [object])
        if ($Kind -cne 'no-property') {
            $get = $tb.DefineMethod('get_Steam', [Reflection.MethodAttributes]'Public, Static, SpecialName, HideBySig', [bool], [Type[]]@())
            $il = $get.GetILGenerator()
            switch -CaseSensitive ($Kind) {
                'steam' { $il.Emit($op::Ldc_I4_1); $il.Emit($op::Ret) }
                'github' { $il.Emit($op::Ldc_I4_0); $il.Emit($op::Ret) }
                'debug-steam' {
                    [void]$il.DeclareLocal([bool])
                    $next = $il.DefineLabel()
                    $il.Emit($op::Nop)
                    $il.Emit($op::Ldc_I4_1)
                    $il.Emit($op::Stloc_0)
                    $il.Emit($op::Br_S, $next)
                    $il.MarkLabel($next)
                    $il.Emit($op::Ldloc_0)
                    $il.Emit($op::Ret)
                }
                'runtime' {
                    $field = $tb.DefineField('steam', [bool], [Reflection.FieldAttributes]'Private, Static')
                    $il.Emit($op::Ldsfld, $field)
                    $il.Emit($op::Ret)
                }
                default { throw "No stand-in assembly of kind $Kind." }
            }
            $pb = $tb.DefineProperty('Steam', [Reflection.PropertyAttributes]::None, [bool], [Type[]]@())
            $pb.SetGetMethod($get)
        }
        [void]$tb.CreateType()
    }
    $file = Join-Path $root "assemblies\$Kind.dll"
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
    $ab.Save($file)
    , [IO.File]::ReadAllBytes($file)
}

if ($null -eq ('System.Reflection.Emit.PersistedAssemblyBuilder' -as [type])) {
    [Console]::Error.WriteLine("This PowerShell ($($PSVersionTable.PSVersion), .NET $([Environment]::Version)) has no PersistedAssemblyBuilder for the stand-in assemblies: run the self-test in PowerShell 7.5 or later.")
    exit 1
}
$dll = @{}
foreach ($kind in 'steam', 'github', 'debug-steam', 'runtime', 'no-property', 'older') { $dll[$kind] = New-ChannelAssembly $kind }
$channelDll = $paths.ChannelAssembly

# A stand-in player: a few bytes per file, named as the Unity player names them, the real credits and licences and a
# WareFlow.Game.dll compiled as the Steam build; -Without leaves files out, -With adds or replaces them (an array is
# written as bytes).
function New-StandIn([string] $Name, [string[]] $Without = @(), [hashtable] $With = @{}) {
    $d = Join-Path $root $Name
    $files = [ordered]@{
        'WareFlow.exe'                                     = [byte[]](@(0x4D, 0x5A) + @(0) * 1022)
        'UnityPlayer.dll'                                  = 'stand-in'
        'UnityCrashHandler64.exe'                          = 'stand-in'
        'D3D12/D3D12Core.dll'                              = 'stand-in'
        'MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll' = 'stand-in'
        'MonoBleedingEdge/etc/mono/config'                 = '<configuration/>'
        'MonoBleedingEdge/etc/mono/2.0/settings.map'       = 'stand-in'
        'WareFlow_Data/app.info'                           = "$($id.Company)`n$($id.ProductName)"
        'WareFlow_Data/boot.config'                        = "gfx-enable-gfx-jobs=1`nwait-for-native-debugger=0`n"
        'WareFlow_Data/globalgamemanagers'                 = (Get-SerializedVersion $id.Version)
        'WareFlow_Data/level0'                             = 'stand-in'
        'WareFlow_Data/RuntimeInitializeOnLoads.json'      = '{"root":[]}'
        'WareFlow_Data/ScriptingAssemblies.json'           = '{"names":["WareFlow.Game.dll","WareFlow.Sim.dll","Newtonsoft.Json.dll"],"types":[16,16,16]}'
        # the build stamp BuildTools writes beside the data (BuildTools.WriteStamp): shipped, and allowed
        'WareFlow_Data/build-info.json'                    = '{"version":"2.2.0","commit":"0123456789ab","channel":"steam"}'
        ($channelDll)                                      = $dll['steam']
        'WareFlow_Data/Managed/WareFlow.Sim.dll'           = 'stand-in'
        'WareFlow_Data/Managed/Newtonsoft.Json.dll'        = 'stand-in'
        'WareFlow_Data/Resources/unity default resources'  = 'stand-in'
    }
    foreach ($n in $paths.NoticeSources.GetEnumerator()) { $files[$n.Key] = [IO.File]::ReadAllBytes((Join-Path $assets $n.Value)) }
    foreach ($k in $With.Keys) { $files[$k] = $With[$k] }
    foreach ($k in $files.Keys) { if ($Without -notcontains $k) { Write-File (Join-Path $d $k) $files[$k] } }
    $d
}

# Whether the depot checks fail exactly these checks (none: the folder passes); says what failed when it is not so.
function FailsExactly([string] $Folder, [string[]] $Ids = @(), [long] $MinBytes = 0) {
    $r = Test-SteamDepot -Folder $Folder -SkipExeInfo -MinBytes $MinBytes
    $got = @($r.Checks | Where-Object Level -eq 'FAIL' | ForEach-Object Id | Sort-Object -Unique)
    $want = @($Ids | Sort-Object -Unique)
    $same = ($got -join ',') -ceq ($want -join ',')
    if (-not $same) {
        Write-Host "      failed: $($got -join ', '); expected: $($want -join ', ')"
        foreach ($c in @($r.Checks | Where-Object Level -eq 'FAIL')) { Write-Host "      $($c.Id): $($c.Message)" }
    }
    $same
}

try {
    Case 'GameVersion.cs and ProjectVersion.txt are read' {
        $id.Version -match '^[0-9]+\.[0-9]+\.[0-9]+' -and $id.ProductName -ceq 'WareFlow' -and [bool]$id.Company -and $id.UnityVersion -match '^[0-9]+\.[0-9]+\.[0-9]+[abfp][0-9]+$'
    }

    # the checks, one part of a stand-in player wrong at a time
    $good = New-StandIn 'good'
    Case 'a whole stand-in depot passes every check' { FailsExactly $good @() }
    Case 'the checks cover the folder, links, root, player, data, assemblies, identity, version, channel, build type, credits, programs, forbidden files and size' {
        $seen = @((Test-SteamDepot -Folder $good -SkipExeInfo -MinBytes 0).Checks | ForEach-Object Id)
        @('folder', 'links', 'top-level', 'player', 'data', 'managed', 'identity', 'version', 'channel', 'development', 'notices', 'one-program', 'forbidden', 'size' | Where-Object { $seen -notcontains $_ }).Count -eq 0
    }
    Case 'a whole stand-in depot is the Steam copy' { (Test-SteamDepot -Folder $good -SkipExeInfo -MinBytes 0).Channel -ceq 'steam' }
    Case 'it is not a folder' { FailsExactly (Join-Path $root 'nothing-here') @('folder') }
    Case 'no WareFlow.exe' { FailsExactly (New-StandIn 'no-exe' -Without 'WareFlow.exe') @('player') }
    Case 'no MonoBleedingEdge' { FailsExactly (New-StandIn 'no-mono' -Without 'MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll', 'MonoBleedingEdge/etc/mono/config', 'MonoBleedingEdge/etc/mono/2.0/settings.map') @('data', 'player') }
    Case 'no app.info' { FailsExactly (New-StandIn 'no-app-info' -Without 'WareFlow_Data/app.info') @('data') }
    Case 'no level0 (the scene)' { FailsExactly (New-StandIn 'no-level0' -Without 'WareFlow_Data/level0') @('data') }
    Case 'an assembly ScriptingAssemblies.json names is missing' {
        FailsExactly (New-StandIn 'no-assembly' -With @{ 'WareFlow_Data/ScriptingAssemblies.json' = '{"names":["WareFlow.Game.dll","Missing.dll"],"types":[16,16]}' }) @('managed')
    }
    Case 'app.info names another company' { FailsExactly (New-StandIn 'company' -With @{ 'WareFlow_Data/app.info' = "Someone Else`n$($id.ProductName)" }) @('identity') }
    Case 'the player holds another version than GameVersion.cs' { FailsExactly (New-StandIn 'old-version' -With @{ 'WareFlow_Data/globalgamemanagers' = (Get-SerializedVersion '0.0.1') }) @('version') }
    Case 'the GitHub build (BuildChannel.Steam compiled false)' { FailsExactly (New-StandIn 'github' -With @{ $channelDll = $dll['github'] }) @('channel') }
    Case 'a player from before the two copies were told apart (no BuildChannel)' { FailsExactly (New-StandIn 'older' -With @{ $channelDll = $dll['older'] }) @('channel') }
    Case 'a BuildChannel without its Steam property' { FailsExactly (New-StandIn 'no-property' -With @{ $channelDll = $dll['no-property'] }) @('channel') }
    Case 'a BuildChannel.Steam read when it runs, not compiled as a constant' { FailsExactly (New-StandIn 'runtime' -With @{ $channelDll = $dll['runtime'] }) @('channel') }
    Case 'a WareFlow.Game.dll that is not an assembly' { FailsExactly (New-StandIn 'not-assembly' -With @{ $channelDll = 'stand-in' }) @('channel') }
    Case 'the Steam build compiled for debugging is still the Steam build' { FailsExactly (New-StandIn 'debug-steam' -With @{ $channelDll = $dll['debug-steam'] }) @() }
    Case 'the GitHub build is reported as the GitHub copy' { (Test-SteamDepot -Folder (Join-Path $root 'github') -SkipExeInfo -MinBytes 0).Channel -ceq 'github' }
    Case 'a Development Build''s debugger settings' { FailsExactly (New-StandIn 'development' -With @{ 'WareFlow_Data/boot.config' = "gfx-enable-gfx-jobs=1`nplayer-connection-debug=1`n" }) @('development') }
    Case 'a credits file missing' { FailsExactly (New-StandIn 'no-ofl' -Without 'OFL.txt') @('notices') }
    Case 'a credits file not as under Assets' { FailsExactly (New-StandIn 'old-credits' -With @{ 'SOUND-CREDITS.md' = 'an older list' }) @('notices') }
    Case 'a file at the root that is not the player''s' { FailsExactly (New-StandIn 'extra-root' -With @{ 'readme.txt' = 'x' }) @('top-level') }
    Case 'an uninstaller at the root' { FailsExactly (New-StandIn 'uninstaller' -With @{ 'Uninstall WareFlow.exe' = 'x' }) @('one-program', 'top-level') }
    Case 'a program inside the data folder' { FailsExactly (New-StandIn 'tool' -With @{ 'WareFlow_Data/tool.exe' = 'x' }) @('one-program') }
    Case 'a script beside the runtime' { FailsExactly (New-StandIn 'script' -With @{ 'MonoBleedingEdge/run.cmd' = 'x' }) @('one-program') }
    Case 'Unity''s Burst debug information at the root' { FailsExactly (New-StandIn 'burst' -With @{ 'WareFlow_BurstDebugInformation_DoNotShip/lib_burst_generated.txt' = 'x' }) @('forbidden', 'top-level') }

    # the IL reader on its own: only a constant true or false, as a compiler writes it, gives an answer
    Case 'IL: ldc.i4.1, ret is true; ldc.i4.0, ret is false' {
        $t = Get-ConstantBool ([byte[]]@(0x17, 0x2A))
        $f = Get-ConstantBool ([byte[]]@(0x16, 0x2A))
        $t -is [bool] -and $t -and $f -is [bool] -and -not $f
    }
    Case 'IL: the debug form (nop, ldc.i4.1, stloc.0, br.s +0, ldloc.0, ret) is true' { (Get-ConstantBool ([byte[]]@(0x00, 0x17, 0x0A, 0x2B, 0x00, 0x06, 0x2A))) -eq $true }
    Case 'IL: a call, a field read, two values, nothing, a loop or a missing ret gives no answer' {
        $none = @(
            , [byte[]]@(0x28, 0x01, 0x00, 0x00, 0x0A, 0x2A)
            , [byte[]]@(0x7E, 0x01, 0x00, 0x00, 0x04, 0x2A)
            , [byte[]]@(0x17, 0x17, 0x2A)
            , [byte[]]@()
            , [byte[]]@(0x2B, 0xFE)
            , [byte[]]@(0x17)
            , [byte[]]@(0x06, 0x2A)
        )
        @(foreach ($il in $none) { if ($null -ne (Get-ConstantBool $il)) { 'answered' } }).Count -eq 0
    }

    $forbidden = @(
        'WareFlow_Data/Managed/WareFlow.Game.pdb'
        'WareFlow_Data/Managed/WareFlow.Game.dll.mdb'
        'D3D12/d3d12SDKLayers.dll'
        'WareFlow_Data/slot1.json'
        'WareFlow_Data/slot2.json.bak'
        'WareFlow_Data/slot3.json.deleted'
        'WareFlow_Data/slot1.json.unreadable.2'
        'WareFlow_Data/saves/slot1.json'
        'WareFlow_Data/settings.json'
        'WareFlow_Data/settings.json.old'
        'WareFlow_Data/window-state.json'
        'WareFlow_Data/profile.json'
        'WareFlow_Data/wareflow-southfield-day12.json'
        'WareFlow_Data/notes.json'
        'WareFlow_Data/Player.log'
        'WareFlow_Data/crash.dmp'
        'WareFlow_Data/Crashes/report.txt'
        'WareFlow_Data/hub.csv'
        'WareFlow_Data/hub-counters.txt'
        'WareFlow_Data/shot.png'
        'WareFlow_Data/problem-report.zip'
        'WareFlow_Data/latest.yml'
        'WareFlow_Data/WareFlow-Setup-2.2.0.exe.blockmap'
        'WareFlow_Data/steam_appid.txt'
        'WareFlow_Data/Plugins/x86_64/steam_api64.dll'
        'WareFlow_Data/app_build_1234560.vdf'
        'WareFlow_Data/config/loginusers.vdf'
        'WareFlow_Data/ssfn1234567890'
        'WareFlow_Data/.env'
        'WareFlow_Data/signing.pfx'
        'WareFlow_Data/.git/HEAD'
        'WareFlow_Data/Assets/Scripts/Hud.cs'
        'WareFlow_Data/Hud.cs.meta'
    )
    $n = 0
    foreach ($rel in $forbidden) {
        $n++
        $d = New-StandIn "forbidden-$n" -With @{ $rel = 'stand-in' }
        Case "refused: $rel" { FailsExactly $d @('forbidden') }
    }

    Case 'a junction in the folder is refused and never followed' {
        $d = New-StandIn 'junction'
        $target = Join-Path $root 'junction-target'
        Write-File (Join-Path $target 'slot1.json') '{}'
        $link = Join-Path $d 'WareFlow_Data\elsewhere'
        try { New-Item -ItemType Junction -Path $link -Target $target | Out-Null }
        catch { Write-Host "      (no junction could be made here, so this case is skipped: $($_.Exception.Message))"; return $true }
        try { FailsExactly $d @('links') }
        finally { [IO.Directory]::Delete($link) }
    }
    Case 'a folder below the size of a whole player is refused' { FailsExactly $good @('size') -MinBytes 1GB }
    Case 'a folder past the size it should be is a warning, not a failure' {
        $r = Test-SteamDepot -Folder $good -SkipExeInfo -MinBytes 0 -MaxBytes 1
        @($r.Checks | Where-Object { $_.Level -eq 'WARN' -and $_.Id -eq 'size' }).Count -eq 1 -and @($r.Checks | Where-Object Level -eq 'FAIL').Count -eq 0
    }

    # staging
    $player = New-StandIn 'player' -With @{
        'WareFlow_BackUpThisFolder_ButDontShipItWithYourGame/x86_64/lib_burst_generated.txt' = 'x'
        'Player.log'                                                                         = 'x'
        'shot.png'                                                                           = 'x'
    }
    $playerCount = (Get-DepotFiles $player).Files.Count
    $depot = Join-Path $root 'staged\depot'
    Case 'staging copies only the player''s own files, and that depot passes' {
        $s = New-SteamDepot -PlayerDir $player -DepotDir $depot
        (($s.LeftOut) -join '|') -ceq 'Player.log|WareFlow_BackUpThisFolder_ButDontShipItWithYourGame|shot.png' -and $s.Copied -eq ($playerCount - 3) -and (FailsExactly $depot @())
    }
    Case 'staging copies every file byte for byte, the assembly too' {
        $a = New-DepotManifest -Folder $depot -Files (Get-DepotFiles $depot).Files
        $fromPlayer = @((Get-DepotFiles $player).Files | Where-Object { $_.Path -notmatch '^(Player\.log|shot\.png|WareFlow_BackUpThisFolder_ButDontShipItWithYourGame/)' })
        $b = New-DepotManifest -Folder $player -Files $fromPlayer
        $a.contentSha256 -ceq $b.contentSha256 -and $a.fileCount -eq $b.fileCount
    }
    Case 'staging leaves the player''s folder as it was' { (Get-DepotFiles $player).Files.Count -eq $playerCount -and [IO.File]::Exists((Join-Path $player 'Player.log')) }
    Case 'staging refuses a depot that is already there' {
        try { New-SteamDepot -PlayerDir $player -DepotDir $depot | Out-Null; $false } catch { $_.Exception.Message -like '*already holds a depot*' }
    }
    Case 'with -Replace the depot that was there is moved aside, not deleted' {
        $s = New-SteamDepot -PlayerDir $player -DepotDir $depot -Replace
        [bool]$s.Aside -and [IO.File]::Exists((Join-Path $s.Aside 'WareFlow.exe')) -and (FailsExactly $depot @())
    }
    Case 'staging refuses a depot inside the player''s folder' {
        try { New-SteamDepot -PlayerDir $player -DepotDir (Join-Path $player 'depot') | Out-Null; $false } catch { $_.Exception.Message -like '*neither inside the other*' }
    }
    Case 'staging refuses a player folder inside the depot' {
        try { New-SteamDepot -PlayerDir $player -DepotDir $root | Out-Null; $false } catch { $_.Exception.Message -like '*neither inside the other*' }
    }
    Case 'staging refuses a folder with no WareFlow.exe' {
        try { New-SteamDepot -PlayerDir (New-StandIn 'not-a-player' -Without 'WareFlow.exe') -DepotDir (Join-Path $root 'staged\other') | Out-Null; $false } catch { $_.Exception.Message -like '*WareFlow.exe is missing*' }
    }

    # the manifest
    $mdir = Join-Path $root 'manifest'
    Write-File (Join-Path $mdir 'a.txt') 'hi'
    Write-File (Join-Path $mdir 'B.txt') 'B'
    Write-File (Join-Path $mdir 'sub\_x') 'x'
    Case 'files are listed in byte order with forward slashes' { (((Get-DepotFiles $mdir).Files | ForEach-Object Path) -join '|') -ceq 'B.txt|a.txt|sub/_x' }
    Case 'the manifest is the 1.x format: a SHA-256 over "sha256  size  path" lines' {
        $w = Get-DepotFiles $mdir
        $m = New-DepotManifest -Folder $mdir -Files $w.Files
        $text = -join @(foreach ($f in $w.Files) { "$((Get-FileHash -LiteralPath (Join-Path $mdir $f.Path) -Algorithm SHA256).Hash.ToLowerInvariant())  $($f.Size)  $($f.Path)`n" })
        $want = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($text))).ToLowerInvariant()
        $a = @($m.files | Where-Object { $_['path'] -ceq 'a.txt' })
        $m.contentSha256 -ceq $want -and $m.fileCount -eq 3 -and $m.totalBytes -eq 4 -and $a.Count -eq 1 -and $a[0]['sha256'] -ceq '8f434346648f6b96df89dda901c5176b10a6d83961dd3c1ac88b59b2dc327aa4'
    }
    Case 'a manifest is never written inside its folder' {
        try { Write-DepotManifest -Manifest ([pscustomobject]@{ files = @() }) -Path (Join-Path $mdir 'm.json') -Folder $mdir; $false } catch { $_.Exception.Message -like '*inside*' }
    }
    Case 'a manifest written beside its folder reads back the same, extra fields and all' {
        $w = Get-DepotFiles $mdir
        $file = Join-Path $root 'manifest-manifest.json'
        Write-DepotManifest -Manifest (New-DepotManifest -Folder $mdir -Files $w.Files -Extra ([ordered]@{ version = $id.Version; source = [ordered]@{ commit = 'abc'; short = 'a'; dirty = $true } })) -Path $file -Folder $mdir
        $back = [IO.File]::ReadAllText($file) | ConvertFrom-Json
        $back.version -ceq $id.Version -and $back.source.dirty -eq $true -and $back.fileCount -eq 3 -and [IO.File]::ReadAllBytes($file)[0] -ne 0xEF -and (Compare-DepotManifest -Expected $back -Actual (New-DepotManifest -Folder $mdir -Files $w.Files)).Same
    }
    Case 'a manifest read back from its file matches its folder; a changed, removed or added file is named' {
        $w = Get-DepotFiles $mdir
        $saved = (New-DepotManifest -Folder $mdir -Files $w.Files) | ConvertTo-Json -Depth 6 | ConvertFrom-Json
        $same = (Compare-DepotManifest -Expected $saved -Actual (New-DepotManifest -Folder $mdir -Files $w.Files)).Same
        Write-File (Join-Path $mdir 'a.txt') 'hello'
        Write-File (Join-Path $mdir 'new.txt') 'n'
        Remove-Item -LiteralPath (Join-Path $mdir 'B.txt')
        $d = Compare-DepotManifest -Expected $saved -Actual (New-DepotManifest -Folder $mdir -Files (Get-DepotFiles $mdir).Files)
        $same -and -not $d.Same -and ($d.Changed -join '|') -ceq 'a.txt' -and ($d.Missing -join '|') -ceq 'B.txt' -and ($d.Extra -join '|') -ceq 'new.txt'
    }

    # the IDs
    $idCases = @(
        @{ App = '1234560'; Depot = '1234561'; Ok = $true }
        @{ App = '1234560'; Depot = '1234561'; Branch = 'internal'; Upload = $true; Ok = $true }
        @{ App = '480'; Depot = '481'; Ok = $false; Like = '*Spacewar*' }
        @{ App = '<STEAM_APP_ID>'; Depot = '1234561'; Ok = $false }
        @{ App = ''; Depot = '1234561'; Ok = $false }
        @{ App = '1234560'; Depot = '<WINDOWS_DEPOT_ID>'; Ok = $false }
        @{ App = '0480'; Depot = '1234561'; Ok = $false }
        @{ App = "1234560`n"; Depot = '1234561'; Ok = $false }
        @{ App = '4294967296'; Depot = '1234561'; Ok = $false }
        @{ App = '1234560'; Depot = '1234560'; Ok = $false; Like = '*different number*' }
        @{ App = '1234560'; Depot = '1234561'; Branch = 'default'; Upload = $true; Ok = $false; Like = '*by hand*' }
        @{ App = '1234560'; Depot = '1234561'; Branch = 'Public'; Upload = $true; Ok = $false; Like = '*by hand*' }
        @{ App = '1234560'; Depot = '1234561'; Branch = 'internal'; Ok = $false; Like = '*needs -Upload*' }
        @{ App = '1234560'; Depot = '1234561'; Branch = ''; Upload = $true; Ok = $false }
        @{ App = '1234560'; Depot = '1234561'; Branch = 'my branch'; Upload = $true; Ok = $false }
        @{ App = '1234560'; Depot = '1234561'; Branch = 'beta" "SetLive'; Upload = $true; Ok = $false }
    )
    foreach ($c in $idCases) {
        $label = "App '$($c['App'] -replace "`n", '\n')', depot '$($c['Depot'])'" + $(if ($c.ContainsKey('Branch')) { ", branch '$($c['Branch'])'" }) + $(if ($c['Upload']) { ', upload' }) + $(if ($c['Ok']) { ': accepted' } else { ': refused' })
        Case "IDs: $label" {
            $branch = if ($c.ContainsKey('Branch')) { $c['Branch'] } else { $null }
            $p = Test-SteamIds -App $c['App'] -Depot $c['Depot'] -Branch $branch -Upload:([bool]$c['Upload'])
            if ($c['Ok']) { $null -eq $p }
            else { $null -ne $p -and (-not $c.ContainsKey('Like') -or $p -like $c['Like']) }
        }
    }

    # the templates and the scripts they become
    $values = @{
        STEAM_APP_ID      = '1234560'
        WINDOWS_DEPOT_ID  = '1234561'
        BUILD_DESCRIPTION = (Format-VdfString 'WareFlow 2.2.0 abc1234 preview')
        PREVIEW           = '1'
        SET_LIVE_BRANCH   = ''
        CONTENT_ROOT      = (Format-VdfFolder 'C:\Build\Steam\depot')
        BUILD_OUTPUT      = (Format-VdfFolder 'C:\Build\Steam\steampipe\output')
    }
    Case 'the templates hold exactly the placeholders the scripts fill' {
        $found = @(foreach ($f in 'app_build.template.vdf', 'depot_build.template.vdf') { Get-VdfPlaceholders ([IO.File]::ReadAllText((Join-Path $paths.Templates $f))) }) | Sort-Object -Unique -CaseSensitive
        (@($found) -join ',') -ceq (@($paths.VdfPlaceholders | Sort-Object -CaseSensitive) -join ',')
    }
    Case 'the app build script: the IDs, a preview, no branch, absolute paths with doubled backslashes, no placeholder or template header left' {
        $t = Expand-VdfTemplate -Text ([IO.File]::ReadAllText((Join-Path $paths.Templates 'app_build.template.vdf'))) -Values $values -Header @('Written by the self-test.')
        $t.StartsWith('// Written by the self-test.') -and
        $t.Contains('"AppID" "1234560"') -and
        $t.Contains('"Desc" "WareFlow 2.2.0 abc1234 preview"') -and
        $t.Contains('"Preview" "1"') -and
        $t.Contains('"SetLive" ""') -and
        $t.Contains('"ContentRoot" "C:\\Build\\Steam\\depot\\"') -and
        $t.Contains('"BuildOutput" "C:\\Build\\Steam\\steampipe\\output\\"') -and
        $t.Contains('"1234561" "depot_build_1234561.vdf"') -and
        -not $t.Contains('TEMPLATE') -and
        -not ($t -cmatch '<[A-Z_]+>')
    }
    Case 'the depot build script: the depot ID, every file to the depot root, the exclusions' {
        $t = Expand-VdfTemplate -Text ([IO.File]::ReadAllText((Join-Path $paths.Templates 'depot_build.template.vdf'))) -Values $values -Header @('x')
        $t.Contains('"DepotID" "1234561"') -and $t.Contains('"LocalPath" "*"') -and $t.Contains('"DepotPath" "."') -and $t.Contains('"Recursive" "1"') -and $t.Contains('"FileExclusion" "*.pdb"') -and -not $t.Contains('TEMPLATE') -and -not ($t -cmatch '<[A-Z_]+>')
    }
    Case 'the templates name no real-looking ID (as the 1.x test asks)' {
        $both = [IO.File]::ReadAllText((Join-Path $paths.Templates 'app_build.template.vdf')) + [IO.File]::ReadAllText((Join-Path $paths.Templates 'depot_build.template.vdf'))
        -not ($both -match '"[0-9]{3,}"')
    }
    Case 'a placeholder left without a value is refused' {
        try { Expand-VdfTemplate -Text '"AppID" "<STEAM_APP_ID>" "<NOT_A_VALUE>"' -Values @{ STEAM_APP_ID = '1' } -Header @('x') | Out-Null; $false }
        catch { $_.Exception.Message -like '*NOT_A_VALUE*' }
    }
    Case 'VDF strings double backslashes and escape quotes; a folder ends in one separator' {
        (Format-VdfString 'a"b\c') -ceq 'a\"b\\c' -and (Format-VdfFolder 'C:\x\y') -ceq 'C:\\x\\y\\' -and (Format-VdfFolder 'C:\x\y\') -ceq 'C:\\x\\y\\'
    }
    $out = Join-Path $root 'steampipe'
    Case 'the SteamPipe scripts are written side by side, quotes left out of the description, without a byte order mark' {
        $w = Write-SteampipeScripts -App '1234560' -Depot '1234561' -ContentRoot $good -OutDir $out -Description 'WareFlow "2.2.0"'
        $text = [IO.File]::ReadAllText($w.AppFile)
        [IO.Path]::GetFileName($w.AppFile) -ceq 'app_build_1234560.vdf' -and [IO.Path]::GetFileName($w.DepotFile) -ceq 'depot_build_1234561.vdf' -and [IO.Path]::GetDirectoryName($w.AppFile) -ceq [IO.Path]::GetDirectoryName($w.DepotFile) -and $text.Contains('"Desc" "WareFlow 2.2.0"') -and $text.Contains('"Preview" "1"') -and [IO.Directory]::Exists($w.Output) -and [IO.File]::ReadAllBytes($w.AppFile)[0] -ne 0xEF
    }
    Case 'an upload set live on a beta branch: Preview 0 and the branch' {
        $w = Write-SteampipeScripts -App '1234560' -Depot '1234561' -ContentRoot $good -OutDir (Join-Path $root 'steampipe-upload') -Description 'WareFlow 2.2.0' -Branch 'internal' -Upload
        $text = [IO.File]::ReadAllText($w.AppFile)
        $text.Contains('"Preview" "0"') -and $text.Contains('"SetLive" "internal"') -and $text.Contains('An UPLOAD, set live on the beta branch "internal".')
    }
    Case 'the SteamPipe folder may not be inside the depot' {
        try { Write-SteampipeScripts -App '1234560' -Depot '1234561' -ContentRoot $good -OutDir (Join-Path $good 'steampipe') -Description 'x' | Out-Null; $false }
        catch { $_.Exception.Message -like '*separate folders*' -and -not [IO.Directory]::Exists((Join-Path $good 'steampipe')) }
    }
    Case 'Valve''s example App ID and the default branch never reach a file' {
        $a = $(try { Write-SteampipeScripts -App '480' -Depot '481' -ContentRoot $good -OutDir $out -Description 'x' | Out-Null; $false } catch { $true })
        $b = $(try { Write-SteampipeScripts -App '1234560' -Depot '1234561' -ContentRoot $good -OutDir $out -Description 'x' -Branch 'default' -Upload | Out-Null; $false } catch { $true })
        $a -and $b -and -not [IO.File]::Exists((Join-Path $out 'scripts\app_build_480.vdf'))
    }
    Case 'the printed command names the build account and the script only, never a password' {
        $c = Get-SteamcmdCommand 'C:\x\app_build_1234560.vdf'
        $c.Contains('+login <build account name> +run_app_build "C:\x\app_build_1234560.vdf" +quit') -and $c -notmatch 'password'
    }

    # the scripts themselves, as Andrew runs them
    Case 'steampipe-scripts.ps1 refuses 480, the default branch, a branch without -Upload and an unknown argument, before it reads or writes anything' {
        $ErrorActionPreference = 'Continue'
        $pipe = Join-Path $PSScriptRoot 'steampipe-scripts.ps1'
        $none = Join-Path $root 'refused'
        $a = & $pwshExe -NoProfile -File $pipe -App 480 -Depot 481 -DepotDir $good -OutDir $none 2>&1 | Out-String
        $codeA = $LASTEXITCODE
        $b = & $pwshExe -NoProfile -File $pipe -App 1234560 -Depot 1234561 -Upload -Branch default -DepotDir $good -OutDir $none 2>&1 | Out-String
        $codeB = $LASTEXITCODE
        $c = & $pwshExe -NoProfile -File $pipe -App 1234560 -Depot 1234561 -Branch internal -DepotDir $good -OutDir $none 2>&1 | Out-String
        $codeC = $LASTEXITCODE
        $d = & $pwshExe -NoProfile -File $pipe -App 1234560 -Depot 1234561 -Bogus -DepotDir $good -OutDir $none 2>&1 | Out-String
        $codeD = $LASTEXITCODE
        $codeA -eq 2 -and $a -like '*Spacewar*' -and $codeB -eq 2 -and $b -like '*by hand*' -and $codeC -eq 2 -and $c -like '*needs -Upload*' -and $codeD -eq 2 -and $d -like '*Unknown argument*' -and -not [IO.Directory]::Exists($none)
    }
    Case 'steampipe-scripts.ps1 writes nothing for a depot that fails its checks (exit 1)' {
        $ErrorActionPreference = 'Continue'
        $none = Join-Path $root 'refused-depot'
        $e = & $pwshExe -NoProfile -File (Join-Path $PSScriptRoot 'steampipe-scripts.ps1') -App 1234560 -Depot 1234561 -DepotDir (Join-Path $root 'github') -OutDir $none 2>&1 | Out-String
        $LASTEXITCODE -eq 1 -and $e -like '*channel*' -and -not [IO.Directory]::Exists($none)
    }
    Case 'steam-validate.ps1 exits 1 on a folder that fails, 2 for a manifest inside the folder or an unknown argument' {
        $ErrorActionPreference = 'Continue'
        $check = Join-Path $PSScriptRoot 'steam-validate.ps1'
        & $pwshExe -NoProfile -File $check (Join-Path $root 'nothing-here') *> $null
        $one = $LASTEXITCODE
        & $pwshExe -NoProfile -File $check $good -Manifest (Join-Path $good 'inside.json') *> $null
        $two = $LASTEXITCODE
        & $pwshExe -NoProfile -File $check $good -Bogus *> $null
        $three = $LASTEXITCODE
        $one -eq 1 -and $two -eq 2 -and $three -eq 2 -and -not [IO.File]::Exists((Join-Path $good 'inside.json'))
    }
    Case 'steam-depot.ps1 stages a player whose depot fails (here: too small, no real exe), exits 1 and writes no manifest' {
        $ErrorActionPreference = 'Continue'
        $to = Join-Path $root 'script-depot'
        $e = & $pwshExe -NoProfile -File (Join-Path $PSScriptRoot 'steam-depot.ps1') -PlayerDir $player -DepotDir $to 2>&1 | Out-String
        $LASTEXITCODE -eq 1 -and $e -like '*no manifest was written*' -and $e -like '*Left out, as Unity asks: WareFlow_BackUpThisFolder_ButDontShipItWithYourGame*' -and [IO.File]::Exists((Join-Path $to 'WareFlow.exe')) -and -not [IO.File]::Exists((Join-Path $root 'script-depot-manifest.json'))
    }
    Case 'no script runs steamcmd, Unity or the game, or another process' {
        $hits = @(foreach ($f in @(Get-ChildItem -LiteralPath $PSScriptRoot -File | Where-Object { $_.Extension -in '.ps1', '.psm1' -and $_.Name -ne 'steam-selftest.ps1' })) {
                foreach ($line in [IO.File]::ReadAllLines($f.FullName)) {
                    if ($line -match '^\s*&\s*\S*(steamcmd|Unity|WareFlow)(\.exe)?\b|Start-Process|Invoke-Expression|\biex\b|Invoke-Item|Assembly\]::Load|LoadFrom') { "$($f.Name): $($line.Trim())" }
                }
            })
        foreach ($hit in $hits) { Write-Host "      $hit" }
        $hits.Count -eq 0
    }
}
finally {
    if ($Keep) { Write-Host "`nThe stand-ins are in $root" }
    elseif ($root.StartsWith([IO.Path]::GetTempPath(), [StringComparison]::OrdinalIgnoreCase) -and $root -like '*wareflow-steam-selftest-*') { Remove-Item -LiteralPath $root -Recurse -Force }
}

if ($script:failed.Count) {
    Write-Host "`n$($script:failed.Count) of $script:ran cases FAILED: $($script:failed -join '; ')" -ForegroundColor Red
    exit 1
}
Write-Host "`nAll $script:ran cases passed."
exit 0
