# Tests for Installer/setup.ps1. Runs the real script (in a child PowerShell) against fake game folders
# in a temp directory, so it's safe to run anywhere: pwsh -NoProfile -File Tests/Installer.Tests.ps1
# On Windows, run it with powershell.exe too, to check the Windows PowerShell 5.1 that players have.
# Doesn't cover what needs Windows itself: registry lookups, running the SMAPI installer, the clipboard,
# closing and reopening Steam. Real Steam settings and AppData are never touched: both are faked.

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
# The PowerShell that runs the installer: the same edition as this one, or $env:PWSH if set.
if ($env:PWSH) { $pwsh = $env:PWSH }
elseif ($PSVersionTable.PSEdition -eq 'Desktop') { $pwsh = 'powershell.exe' }
else { $pwsh = 'pwsh' }
$failures = 0

function Assert([bool]$Condition, [string]$What, [string]$Output = '') {
    if ($Condition) {
        Write-Host "  ok    $What" -ForegroundColor Green
    }
    else {
        $script:failures++
        Write-Host "  FAIL  $What" -ForegroundColor Red
        if ($Output) { Write-Host ($Output -replace '(?m)^', '        | ') }
    }
}

# Lay out an installer like the release zip: setup.ps1 plus Junimotone/ (manifest and a stand-in dll).
function New-Installer([string]$Dir, [switch]$WithoutMod) {
    New-Item -ItemType Directory -Path $Dir -Force | Out-Null
    Copy-Item (Join-Path $repo 'Installer/setup.ps1') $Dir
    if (-not $WithoutMod) {
        $mod = New-Item -ItemType Directory -Path (Join-Path $Dir 'Junimotone') -Force
        Copy-Item (Join-Path $repo 'Junimotone/manifest.json') $mod
        Set-Content (Join-Path $mod 'Junimotone.dll') 'new dll'
    }
    return (Join-Path $Dir 'setup.ps1')
}

function New-Game([string]$Dir, [switch]$WithoutSmapi) {
    New-Item -ItemType Directory -Path (Join-Path $Dir 'Mods') -Force | Out-Null
    Set-Content (Join-Path $Dir 'Stardew Valley.dll') 'game'
    if (-not $WithoutSmapi) { Set-Content (Join-Path $Dir 'StardewModdingAPI.exe') 'smapi' }
    return $Dir
}

function New-Manifest([string]$Dir, [string]$Id) {
    New-Item -ItemType Directory -Path $Dir -Force | Out-Null
    Set-Content (Join-Path $Dir 'manifest.json') "{ `"Name`": `"x`", `"UniqueID`": `"$Id`", `"Version`": `"1.0.0`" }"
}

# Run the installer. $Answers are typed in order at its questions; it's always given input so it can't hang.
# It always gets a fake Steam folder (and a fake AppData, set below), so real settings are never touched.
function Invoke-Setup([string]$Script, [string[]]$Arguments, [string[]]$Answers = @('')) {
    if ($Arguments -notcontains '-SteamPath') { $Arguments += @('-SteamPath', $script:noSteam) }
    $output = $Answers | & $pwsh -NoProfile -File $Script @Arguments 2>&1 | Out-String
    return [pscustomobject]@{ Code = $LASTEXITCODE; Output = $output }
}

function Get-InstalledFolders([string]$Game, [string]$Pattern = 'EnchiladaBoy\.Junimotone') {
    return @(Get-ChildItem (Join-Path $Game 'Mods') -Filter manifest.json -Recurse -File |
            Where-Object { (Get-Content $_.FullName -Raw) -match "`"$Pattern`"" } | ForEach-Object { $_.Directory.FullName })
}

# Fake Steam: a settings file whose Stardew launch option starts SMAPI, next to another game's option.
function New-Steam([string]$Dir) {
    $config = Join-Path $Dir 'userdata/12345/config'
    New-Item -ItemType Directory -Path $config -Force | Out-Null
    $vdf = "`"UserLocalConfigStore`"`n{`n`t`"apps`"`n`t{`n`t`t`"413150`"`n`t`t{`n`t`t`t`"LastPlayed`"`t`t`"1700000000`"`n" +
        "`t`t`t`"LaunchOptions`"`t`t`"\`"D:\\SteamLibrary\\steamapps\\common\\Stardew Valley\\StardewModdingAPI.exe\`" %command%`"`n`t`t}`n" +
        "`t`t`"440`"`n`t`t{`n`t`t`t`"LaunchOptions`"`t`t`"-novid`"`n`t`t}`n`t}`n}`n"
    [System.IO.File]::WriteAllText((Join-Path $config 'localconfig.vdf'), $vdf)
    return $Dir
}

# Everything SMAPI's installer puts in a game folder, plus what SMAPI writes while running.
function Add-Smapi([string]$Game, [string]$AppData) {
    foreach ($file in @('StardewModdingAPI.exe', 'StardewModdingAPI.dll', 'StardewModdingAPI.deps.json', 'StardewModdingAPI.runtimeconfig.json', 'steam_appid.txt')) {
        Set-Content (Join-Path $Game $file) 'smapi'
    }
    New-Item -ItemType Directory -Path (Join-Path $Game 'smapi-internal') -Force | Out-Null
    Set-Content (Join-Path $Game 'smapi-internal/config.user.json') '{}'
    New-Manifest (Join-Path $Game 'Mods/ConsoleCommands') 'SMAPI.ConsoleCommands'
    New-Manifest (Join-Path $Game 'Mods/SaveBackup') 'SMAPI.SaveBackup'
    New-Item -ItemType Directory -Path (Join-Path $Game 'Mods/SaveBackup/backups') -Force | Out-Null
    Set-Content (Join-Path $Game 'Mods/SaveBackup/backups/2026-12-09 - SAVES.zip') 'backup'
    New-Item -ItemType Directory -Path (Join-Path $Game 'Mods/.cache') -Force | Out-Null
    $logs = New-Item -ItemType Directory -Path (Join-Path $AppData 'StardewValley/ErrorLogs') -Force
    Set-Content (Join-Path $logs 'SMAPI-latest.txt') 'log'
    Set-Content (Join-Path $logs 'SMAPI-crash.txt') 'log'
    Set-Content (Join-Path $logs 'game-crash.txt') 'not SMAPI'
    New-Item -ItemType Directory -Path (Join-Path $AppData 'StardewValley/.smapi/mod-data') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $AppData 'StardewValley/Saves/Farm_123') -Force | Out-Null
    Set-Content (Join-Path $AppData 'StardewValley/Saves/Farm_123/Farm_123') 'save'
}

function Get-LaunchOptions([string]$Steam) {
    $text = [System.IO.File]::ReadAllText((Join-Path $Steam 'userdata/12345/config/localconfig.vdf'))
    return @([regex]::Matches($text, '"LaunchOptions"\s+"((?:[^"\\]|\\.)*)"') | ForEach-Object { $_.Groups[1].Value })
}

$onWindows = [System.Environment]::OSVersion.Platform -eq 'Win32NT'
$root = Join-Path ([System.IO.Path]::GetTempPath()) ('sa-installer-tests-' + [guid]::NewGuid().ToString('N'))
$realAppData = $env:APPDATA
try {
    $env:APPDATA = Join-Path $root 'AppData'
    $script:noSteam = (New-Item -ItemType Directory -Path (Join-Path $root 'No Steam') -Force).FullName
    $setup = New-Installer (Join-Path $root 'Junimotone installer')
    $game = New-Game (Join-Path $root 'Games/Stardew Valley')
    $mod = Join-Path $game 'Mods/Junimotone'

    Write-Host 'Fresh install'
    $r = Invoke-Setup $setup @('-GamePath', $game, '-Yes')
    Assert ($r.Code -eq 0) 'exits 0' $r.Output
    Assert ((Test-Path (Join-Path $mod 'manifest.json')) -and (Test-Path (Join-Path $mod 'Junimotone.dll'))) 'copies the mod into Mods/Junimotone'
    Assert ($r.Output -match 'is installed in') 'says it was installed' $r.Output
    Assert ($r.Output -match 'start the game with') 'says how to start the game with mods' $r.Output

    Write-Host 'Update keeps settings and clears old files'
    Set-Content (Join-Path $mod 'config.json') '{ "AutoFishing": false }'
    Set-Content (Join-Path $mod 'Junimotone.dll') 'old dll'
    Set-Content (Join-Path $mod 'leftover.txt') 'old'
    $r = Invoke-Setup $setup @('-GamePath', $game, '-Yes')
    Assert ($r.Code -eq 0) 'exits 0' $r.Output
    Assert ((Get-Content (Join-Path $mod 'config.json') -Raw) -match 'false') 'keeps config.json'
    Assert ((Get-Content (Join-Path $mod 'Junimotone.dll') -Raw) -match 'new dll') 'replaces the dll'
    Assert (-not (Test-Path (Join-Path $mod 'leftover.txt'))) 'removes files the new version does not have'
    Assert ($r.Output -match 'is updated' -and $r.Output -match 'settings were kept') 'says it updated and kept settings' $r.Output

    Write-Host 'Moved, duplicated and old copies'
    $moved = Join-Path $game 'Mods/Gameplay/Junimotone'
    New-Item -ItemType Directory -Path (Split-Path $moved) -Force | Out-Null
    Move-Item $mod $moved
    New-Manifest (Join-Path $game 'Mods/Duplicate') 'ENCHILADABOY.junimotone'
    New-Manifest (Join-Path $game 'Mods/PerfectFishing') 'local.PerfectFishing'
    New-Manifest (Join-Path $game 'Mods/Other Mod') 'someone.OtherMod'
    $r = Invoke-Setup $setup @('-GamePath', $game, '-Yes')
    Assert ($r.Code -eq 0) 'exits 0' $r.Output
    Assert ((Get-InstalledFolders $game).Count -eq 1) 'leaves exactly one copy (IDs are not case-sensitive)' $r.Output
    Assert ((Get-InstalledFolders $game 'local\.PerfectFishing').Count -eq 0) 'removes the old Perfect Fishing mod' $r.Output
    Assert (Test-Path (Join-Path $game 'Mods/Other Mod/manifest.json')) 'leaves other mods alone'

    Write-Host 'Renamed from Stardew Assist'
    $renamedGame = New-Game (Join-Path $root 'Games/Renamed')
    $oldMod = Join-Path $renamedGame 'Mods/StardewAssist'
    New-Manifest $oldMod 'local.StardewAssist'
    Set-Content (Join-Path $oldMod 'StardewAssist.dll') 'old dll'
    Set-Content (Join-Path $oldMod 'config.json') '{ "AutoFishing": false }'
    $r = Invoke-Setup $setup @('-GamePath', $renamedGame, '-Yes')
    $newMod = Join-Path $renamedGame 'Mods/Junimotone'
    Assert ($r.Code -eq 0) 'exits 0' $r.Output
    Assert (-not (Test-Path $oldMod)) 'removes the Stardew Assist folder' $r.Output
    Assert ((Get-InstalledFolders $renamedGame).Count -eq 1 -and (Test-Path (Join-Path $newMod 'Junimotone.dll'))) 'installs Junimotone in its place' $r.Output
    Assert ((Test-Path (Join-Path $newMod 'config.json')) -and ((Get-Content (Join-Path $newMod 'config.json') -Raw) -match 'false')) 'carries the settings over'
    Assert ($r.Output -match 'is now called Junimotone' -and $r.Output -match 'is updated' -and $r.Output -match 'settings were kept') 'says it was renamed, updated, and kept settings' $r.Output

    Write-Host 'Renamed, with both copies present'
    New-Manifest $oldMod 'local.StardewAssist'
    Set-Content (Join-Path $oldMod 'config.json') '{ "AutoFishing": true }'
    $r = Invoke-Setup $setup @('-GamePath', $renamedGame, '-Yes')
    Assert ($r.Code -eq 0 -and -not (Test-Path $oldMod)) 'removes the old copy' $r.Output
    Assert ((Get-Content (Join-Path $newMod 'config.json') -Raw) -match 'false') 'keeps the settings Junimotone already has'

    Write-Host 'Uninstall removes a copy under the old name'
    New-Manifest $oldMod 'local.StardewAssist'
    $r = Invoke-Setup $setup @('-Uninstall', '-GamePath', $renamedGame, '-Yes', '-KeepSmapi')
    Assert ($r.Code -eq 0 -and -not (Test-Path $oldMod) -and -not (Test-Path $newMod)) 'removes both' $r.Output

    Write-Host 'Test Save add-on'
    $addonGame = New-Game (Join-Path $root 'Games/Addon')
    $addon = Join-Path $addonGame 'Mods/JunimotoneTestSave'
    New-Manifest $addon 'EnchiladaBoy.JunimotoneTestSave'
    $r = Invoke-Setup $setup @('-GamePath', $addonGame, '-Yes')
    Assert ($r.Code -eq 0 -and (Test-Path (Join-Path $addon 'manifest.json'))) 'install leaves the add-on in place' $r.Output
    Assert ($r.Output -match 'Junimotone Test Save add-on' -and $r.Output -match 'is version 1\.0\.0') 'says the add-on is from another version' $r.Output
    $modVersion = if ((Get-Content (Join-Path $repo 'Junimotone/manifest.json') -Raw) -match '"Version"\s*:\s*"([^"]+)"') { $Matches[1] } else { '' }
    Set-Content (Join-Path $addon 'manifest.json') "{ `"Name`": `"x`", `"UniqueID`": `"EnchiladaBoy.JunimotoneTestSave`", `"Version`": `"$modVersion`" }"
    $r = Invoke-Setup $setup @('-GamePath', $addonGame, '-Yes')
    Assert ($r.Code -eq 0 -and $r.Output -notmatch 'add-on') 'says nothing when the add-on is the same version' $r.Output
    Assert (-not (Test-Path (Join-Path $addonGame 'Mods/Junimotone/JunimotoneTestSave.dll'))) 'the installer does not install the add-on'
    $r = Invoke-Setup $setup @('-Uninstall', '-GamePath', $addonGame, '-Yes', '-KeepSmapi')
    Assert ($r.Code -eq 0 -and -not (Test-Path $addon) -and -not (Test-Path (Join-Path $addonGame 'Mods/Junimotone'))) 'uninstall removes the mod and the add-on' $r.Output

    Write-Host 'Game path forms'
    $r = Invoke-Setup $setup @('-GamePath', ('"' + (Join-Path $game 'Stardew Valley.dll') + '"'), '-Yes')
    Assert ($r.Code -eq 0) 'accepts a quoted path to a file in the game folder' $r.Output
    $r = Invoke-Setup $setup @('-GamePath', (Join-Path $root 'nowhere'), '-Yes')
    Assert ($r.Code -eq 1 -and $r.Output -match "There's no Stardew Valley") 'rejects a folder without the game' $r.Output

    Write-Host 'No SMAPI, user declines the download'
    $bare = New-Game (Join-Path $root 'Games/No SMAPI') -WithoutSmapi
    $r = Invoke-Setup $setup @('-GamePath', $bare) @('n')
    Assert ($r.Code -eq 0) 'exits 0' $r.Output
    Assert ($r.Output -match "isn't installed yet" -and $r.Output -match "won't load until SMAPI") 'explains SMAPI is needed' $r.Output
    Assert ((Get-InstalledFolders $bare).Count -eq 1) 'still installs the mod'

    Write-Host 'Installer unzipped inside Mods'
    $inside = New-Installer (Join-Path $game 'Mods/Junimotone installer')
    $r = Invoke-Setup $inside @('-GamePath', $game, '-Yes')
    Assert ($r.Code -eq 1 -and $r.Output -match "inside the game's Mods folder") 'refuses and says to move it' $r.Output
    Remove-Item (Split-Path $inside) -Recurse -Force

    Write-Host 'Installer without the mod files'
    $empty = New-Installer (Join-Path $root 'Broken installer') -WithoutMod
    $r = Invoke-Setup $empty @('-GamePath', $game, '-Yes')
    Assert ($r.Code -eq 1 -and $r.Output -match 'unzip it first') 'says to unzip first' $r.Output

    Write-Host 'Uninstall with another mod that needs SMAPI'
    $r = Invoke-Setup $setup @('-Uninstall', '-GamePath', $game) @('n', 'n')
    Assert ($r.Code -eq 0 -and $r.Output -match 'Other Mod' -and $r.Output -match 'Nothing was removed') 'lists the other mod; answering no removes nothing' $r.Output
    Assert ((Get-InstalledFolders $game).Count -eq 1) 'mod still there after answering no'
    $r = Invoke-Setup $setup @('-Uninstall', '-GamePath', $game) @('n', 'y')
    Assert ($r.Code -eq 0 -and $r.Output -match 'is removed') 'keeping SMAPI, then yes, removes the mod' $r.Output
    Assert ((Get-InstalledFolders $game).Count -eq 0) 'no copy left'
    Assert (Test-Path (Join-Path $game 'StardewModdingAPI.exe')) 'SMAPI kept'
    Assert (Test-Path (Join-Path $game 'Mods/Other Mod/manifest.json')) 'leaves other mods alone'
    Assert ($r.Output -match 'left installed for your other mods') 'says SMAPI was kept for the other mods' $r.Output
    $r = Invoke-Setup $setup @('-Uninstall', '-GamePath', $game, '-Yes')
    Assert ($r.Code -eq 0 -and $r.Output -match "nothing to remove") 'uninstalling again (keeping SMAPI) says there is nothing to remove' $r.Output

    Write-Host 'Full uninstall: mod, SMAPI and everything it added'
    $full = New-Game (Join-Path $root 'Games/Full/steamapps/common/Stardew Valley')
    Add-Smapi $full $env:APPDATA
    $steam = New-Steam (Join-Path $root 'Steam')
    $r = Invoke-Setup $setup @('-GamePath', $full, '-SteamPath', $steam, '-Yes')
    Assert ($r.Code -eq 0 -and $r.Output -match 'Steam already starts the game through SMAPI') 'install notices Steam already launches SMAPI' $r.Output
    $before = Get-LaunchOptions $steam
    $r = Invoke-Setup $setup @('-Uninstall', '-GamePath', $full, '-SteamPath', $steam, '-Yes')
    Assert ($r.Code -eq 0 -and $r.Output -match 'and SMAPI are removed') 'exits 0 and says both are removed' $r.Output
    Assert ($r.Output -match 'spare copies of your saves') 'warns that Save Backup copies go too' $r.Output
    $left = @(Get-ChildItem $full -Force | ForEach-Object { $_.Name })
    Assert ($left.Count -eq 1 -and $left[0] -eq 'Stardew Valley.dll') 'game folder is back to just the game (no SMAPI files, no Mods)' ($left -join "`n")
    $logs = @(Get-ChildItem (Join-Path $env:APPDATA 'StardewValley/ErrorLogs') | ForEach-Object { $_.Name })
    Assert ($logs.Count -eq 1 -and $logs[0] -eq 'game-crash.txt') 'removes SMAPI logs, keeps the game''s own' ($logs -join "`n")
    Assert (-not (Test-Path (Join-Path $env:APPDATA 'StardewValley/.smapi'))) 'removes SMAPI''s data folder'
    Assert (Test-Path (Join-Path $env:APPDATA 'StardewValley/Saves/Farm_123/Farm_123')) 'keeps saves'
    $after = Get-LaunchOptions $steam
    Assert ($before[0] -match 'StardewModdingAPI' -and $after[0] -eq '' -and $after[1] -eq '-novid') 'clears the SMAPI launch option, keeps other games''' ($after -join "`n")
    $r = Invoke-Setup $setup @('-Uninstall', '-GamePath', $full, '-SteamPath', $steam, '-Yes')
    Assert ($r.Code -eq 0 -and $r.Output -match 'nothing to remove') 'uninstalling again says there is nothing to remove' $r.Output

    Write-Host 'Uninstall choosing to remove SMAPI despite another mod'
    $shared = New-Game (Join-Path $root 'Games/Shared')
    Add-Smapi $shared $env:APPDATA
    New-Manifest (Join-Path $shared 'Mods/Other Mod') 'someone.OtherMod'
    $steam2 = New-Steam (Join-Path $root 'Steam2')
    $r = Invoke-Setup $setup @('-GamePath', $shared, '-Yes')
    $r = Invoke-Setup $setup @('-Uninstall', '-GamePath', $shared, '-SteamPath', $steam2) @('y', 'y')
    Assert ($r.Code -eq 0 -and $r.Output -match 'and SMAPI are removed') 'removes the mod and SMAPI' $r.Output
    Assert (-not (Test-Path (Join-Path $shared 'smapi-internal')) -and -not (Test-Path (Join-Path $shared 'Mods/SaveBackup'))) 'SMAPI files and built-in mods gone'
    Assert (Test-Path (Join-Path $shared 'Mods/Other Mod/manifest.json')) 'other mod (and so Mods) stays'
    Assert (Test-Path (Join-Path $env:APPDATA 'StardewValley/.smapi')) 'keeps SMAPI''s data folder, which the other mod may use'
    Assert ((Get-LaunchOptions $steam2)[0] -eq '') 'clears the SMAPI launch option'

    Write-Host 'Uninstall with -KeepSmapi'
    $keep = New-Game (Join-Path $root 'Games/Keep')
    Add-Smapi $keep $env:APPDATA
    $steam3 = New-Steam (Join-Path $root 'Steam3')
    $r = Invoke-Setup $setup @('-GamePath', $keep, '-Yes')
    $r = Invoke-Setup $setup @('-Uninstall', '-GamePath', $keep, '-SteamPath', $steam3, '-KeepSmapi', '-Yes')
    Assert ($r.Code -eq 0 -and $r.Output -match 'left installed, as asked') 'removes only the mod' $r.Output
    Assert ((Get-InstalledFolders $keep).Count -eq 0 -and (Test-Path (Join-Path $keep 'Mods/SaveBackup'))) 'mod gone, SMAPI''s built-in mods stay'
    Assert ((Get-LaunchOptions $steam3)[0] -match 'StardewModdingAPI') 'leaves the launch option, since SMAPI is still there'

    # On Windows these would find the real game, so they only run elsewhere.
    if (-not $onWindows) {
    Write-Host 'Game not found'
    $r = Invoke-Setup $setup @('-Yes')
    Assert ($r.Code -eq 1 -and $r.Output -match '-GamePath') 'with -Yes, says to pass -GamePath' $r.Output
    $r = Invoke-Setup $setup @() @($game)
    Assert ($r.Code -eq 0 -and (Get-InstalledFolders $game).Count -eq 1) 'otherwise asks for the folder and uses it' $r.Output
    }

    Write-Host 'Steam library list parsing'
    $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $repo 'Installer/setup.ps1'), [ref]$null, [ref]$null)
    $fn = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-SteamLibraryPaths' }, $true) | Select-Object -First 1
    . ([scriptblock]::Create($fn.Extent.Text))
    $current = "`"libraryfolders`"`n{`n`t`"0`"`n`t{`n`t`t`"path`"`t`t`"C:\\Program Files (x86)\\Steam`"`n`t`t`"apps`"`n`t`t{`n`t`t`t`"413150`"`t`t`"123`"`n`t`t}`n`t}`n`t`"1`"`n`t{`n`t`t`"path`"`t`t`"D:\\SteamLibrary`"`n`t}`n}"
    $paths = @(Get-SteamLibraryPaths $current)
    Assert ($paths.Count -eq 2 -and $paths[0] -eq 'C:\Program Files (x86)\Steam' -and $paths[1] -eq 'D:\SteamLibrary') 'current format' ($paths -join "`n")
    $legacy = "`"LibraryFolders`"`n{`n`t`"TimeNextStatsReport`"`t`t`"1600000000`"`n`t`"ContentStatsID`"`t`t`"-123`"`n`t`"1`"`t`t`"E:\\Games\\Steam`"`n}"
    $paths = @(Get-SteamLibraryPaths $legacy)
    Assert ($paths.Count -eq 1 -and $paths[0] -eq 'E:\Games\Steam') 'pre-2021 format' ($paths -join "`n")
}
finally {
    $env:APPDATA = $realAppData
    Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host
if ($failures -eq 0) { Write-Host 'All installer tests passed.' -ForegroundColor Green; exit 0 }
Write-Host "$failures installer test(s) failed." -ForegroundColor Red
exit 1
