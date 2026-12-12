<#
.SYNOPSIS
  Installs or removes the Junimotone mod, and SMAPI (the mod loader) with it. Double-click
  Install.bat or Uninstall.bat rather than running this file directly.

.PARAMETER Uninstall
  Remove the mod, SMAPI and everything they added, instead of installing.

.PARAMETER GamePath
  The Stardew Valley folder (the one with "Stardew Valley.exe"), if it isn't found automatically.

.PARAMETER SteamPath
  Steam's own folder, if it isn't found automatically.

.PARAMETER KeepSmapi
  When uninstalling, remove only the mod and leave SMAPI installed.

.PARAMETER Yes
  Don't ask anything; take the default answer to every question.
#>
[CmdletBinding()]
param(
    [switch]$Uninstall,
    [string]$GamePath,
    [string]$SteamPath,
    [switch]$KeepSmapi,
    [switch]$Yes
)

# Written for Windows PowerShell 5.1 (built into Windows 10 and 11), so: ASCII only, no PowerShell 7 syntax.
Set-StrictMode -Version 1
$ErrorActionPreference = 'Stop'
# Windows PowerShell's download progress bar slows downloads to a crawl.
$ProgressPreference = 'SilentlyContinue'

$ModName = 'Junimotone'
$ModId = 'EnchiladaBoy.Junimotone'
$ModFolderName = 'Junimotone'
# The mod's earlier names. Having two would press every button twice.
# Stardew Assist (up to 1.6.1) had the same settings file, so those are carried over.
$RenamedFromId = 'local.StardewAssist'
$RenamedFromName = 'Stardew Assist'
$OldModIds = @($RenamedFromId, 'local.PerfectFishing')
# The optional Test Save add-on. It isn't in this installer (it's a separate download, unzipped into Mods),
# but it can't run without the mod, so the uninstaller takes it out too.
$AddonId = 'EnchiladaBoy.JunimotoneTestSave'
$AddonName = 'Junimotone Test Save'
# Mods that SMAPI installs itself (ErrorHandler is from older versions).
$SmapiBundledModIds = @('SMAPI.ConsoleCommands', 'SMAPI.SaveBackup', 'SMAPI.ErrorHandler')
$BuiltForGame = '1.6.15'
$MinSmapiVersion = [version]'4.0.0'
$SteamAppId = '413150'
$GogGameId = '1453375253'
$GameDll = 'Stardew Valley.dll'
$SmapiExe = 'StardewModdingAPI.exe'
# A Steam launch option that starts SMAPI. Groups 1 and 2 are what's kept when clearing it.
$SmapiLaunchOption = '("LaunchOptions"\s+")(?:[^"\\]|\\.)*StardewModdingAPI\.exe(?:[^"\\]|\\.)*(")'


#########
## Output and questions
#########
function Show-Line([string]$Text = '') { Write-Host $Text }
function Show-Good([string]$Text) { Write-Host $Text -ForegroundColor Green }
function Show-Warning([string]$Text) { Write-Host $Text -ForegroundColor Yellow }
function Show-Problem([string]$Text) { Write-Host $Text -ForegroundColor Red }

function Stop-Setup([string]$Message, [int]$Code = 1) {
    if ($Code -eq 0) { Show-Line $Message } else { Show-Problem $Message }
    exit $Code
}

function Read-Answer([string]$Prompt) {
    $answer = Read-Host $Prompt
    if ($null -eq $answer) { Stop-Setup 'No answer given, so stopping here.' }
    return $answer.Trim()
}

function Confirm-Choice([string]$Question, [bool]$Default) {
    if ($Yes) { return $Default }
    $hint = '[y/N]'
    if ($Default) { $hint = '[Y/n]' }
    while ($true) {
        $answer = Read-Answer "$Question $hint"
        if ($answer -eq '') { return $Default }
        if ($answer -match '^(y|yes)$') { return $true }
        if ($answer -match '^(n|no)$') { return $false }
        Show-Line 'Please type y or n.'
    }
}


#########
## Finding the game and Steam
#########
function Get-RegistryValue([string]$Key, [string]$Name) {
    try {
        $item = Get-ItemProperty -LiteralPath $Key -Name $Name -ErrorAction Stop
        return [string]$item.$Name
    }
    catch {
        return $null
    }
}

# Turn what the user typed or the registry gave into a clean folder path. Accepts a path to a file in
# the folder (like Stardew Valley.exe) too.
function ConvertTo-FolderPath([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return $null }
    $path = $Path.Trim().Trim('"').Trim("'").Trim()
    if ($path -eq '') { return $null }
    $path = [Environment]::ExpandEnvironmentVariables($path)
    try {
        if (Test-Path -LiteralPath $path -PathType Leaf) { $path = [System.IO.Path]::GetDirectoryName($path) }
        $path = [System.IO.Path]::GetFullPath($path)
    }
    catch {
        return $null
    }
    if ($path.Length -gt 3) { $path = $path.TrimEnd('\', '/') }
    return $path
}

function Test-GameFolder([string]$Path) {
    if (-not $Path) { return $false }
    return (Test-Path -LiteralPath (Join-Path $Path $GameDll) -PathType Leaf)
}

# Steam's install folders: -SteamPath if given, otherwise from the registry.
function Get-SteamRoots {
    $values = @()
    if ($SteamPath) {
        $values += $SteamPath
    }
    else {
        foreach ($entry in @(
                @('HKCU:\Software\Valve\Steam', 'SteamPath'),
                @('HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'InstallPath'),
                @('HKLM:\SOFTWARE\Valve\Steam', 'InstallPath'))) {
            $value = Get-RegistryValue $entry[0] $entry[1]
            if ($value) { $values += $value }
        }
    }

    $roots = @()
    $seen = @{}
    foreach ($value in $values) {
        $root = ConvertTo-FolderPath $value
        if (-not $root -or -not (Test-Path -LiteralPath $root -PathType Container)) { continue }
        if ($seen.ContainsKey($root.ToLowerInvariant())) { continue }
        $seen[$root.ToLowerInvariant()] = $true
        $roots += $root
    }
    return $roots
}

# Library folders listed in Steam's libraryfolders.vdf. Handles both the current format ("path" keys)
# and the pre-2021 one (numbered keys).
function Get-SteamLibraryPaths([string]$VdfText) {
    $paths = @()
    if (-not $VdfText) { return $paths }
    foreach ($match in [regex]::Matches($VdfText, '"(?:path|\d+)"\s+"((?:[^"\\]|\\.)*)"', 'IgnoreCase')) {
        $value = $match.Groups[1].Value -replace '\\\\', '\'
        if ($value -match '^[A-Za-z]:\\') { $paths += $value }
    }
    return $paths
}

function Find-GameFolders {
    $candidates = New-Object System.Collections.Generic.List[string]

    # Steam: the game's own uninstall entry, then every Steam library.
    foreach ($key in @(
            "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App $SteamAppId",
            "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam App $SteamAppId")) {
        $value = Get-RegistryValue $key 'InstallLocation'
        if ($value) { $candidates.Add($value) }
    }
    foreach ($root in Get-SteamRoots) {
        $candidates.Add((Join-Path $root 'steamapps\common\Stardew Valley'))
        $vdf = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $vdf -PathType Leaf) {
            foreach ($library in Get-SteamLibraryPaths (Get-Content -LiteralPath $vdf -Raw)) {
                $candidates.Add((Join-Path $library 'steamapps\common\Stardew Valley'))
            }
        }
    }

    # GOG.
    foreach ($key in @("HKLM:\SOFTWARE\WOW6432Node\GOG.com\Games\$GogGameId", "HKLM:\SOFTWARE\GOG.com\Games\$GogGameId")) {
        $value = Get-RegistryValue $key 'path'
        if ($value) { $candidates.Add($value) }
    }

    # The usual folders on every drive (Steam libraries, GOG, Xbox app).
    $usual = @(
        'SteamLibrary\steamapps\common\Stardew Valley',
        'Steam\steamapps\common\Stardew Valley',
        'Program Files (x86)\Steam\steamapps\common\Stardew Valley',
        'Program Files\Steam\steamapps\common\Stardew Valley',
        'Program Files (x86)\GalaxyClient\Games\Stardew Valley',
        'Program Files (x86)\GOG Galaxy\Games\Stardew Valley',
        'GOG Games\Stardew Valley',
        'XboxGames\Stardew Valley\Content',
        'Program Files\ModifiableWindowsApps\Stardew Valley')
    foreach ($drive in @(Get-PSDrive -PSProvider FileSystem -ErrorAction SilentlyContinue)) {
        if ($drive.Root -notmatch '^[A-Za-z]:\\$') { continue }
        foreach ($folder in $usual) { $candidates.Add((Join-Path $drive.Root $folder)) }
    }

    $found = @()
    $seen = @{}
    foreach ($candidate in $candidates) {
        $folder = ConvertTo-FolderPath $candidate
        if (-not (Test-GameFolder $folder)) { continue }
        $key = $folder.ToLowerInvariant()
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        $found += $folder
    }
    return $found
}

function Resolve-GameFolder {
    if ($GamePath) {
        $folder = ConvertTo-FolderPath $GamePath
        if (-not (Test-GameFolder $folder)) {
            Stop-Setup "There's no Stardew Valley in '$GamePath'. Give the folder that has '$GameDll' in it."
        }
        return $folder
    }

    Show-Line 'Looking for Stardew Valley...'
    $found = @(Find-GameFolders)
    if ($found.Count -eq 1) {
        Show-Line "Found it: $($found[0])"
        return $found[0]
    }
    if ($found.Count -gt 1) {
        Show-Line 'Found more than one copy of the game:'
        for ($i = 0; $i -lt $found.Count; $i++) { Show-Line ('  [{0}] {1}' -f ($i + 1), $found[$i]) }
        if ($Yes) { return $found[0] }
        while ($true) {
            $answer = Read-Answer "Which one? Type a number from 1 to $($found.Count)"
            $number = 0
            if ([int]::TryParse($answer, [ref]$number) -and $number -ge 1 -and $number -le $found.Count) {
                return $found[$number - 1]
            }
        }
    }

    if ($Yes) { Stop-Setup "Couldn't find Stardew Valley. Run this again with -GamePath ""<game folder>""." }
    Show-Warning "Couldn't find Stardew Valley automatically."
    while ($true) {
        $answer = Read-Answer 'Paste the game folder (the one with Stardew Valley.exe in it), or press Enter to cancel'
        if ($answer -eq '') { Stop-Setup 'Cancelled. Nothing was changed.' 0 }
        $folder = ConvertTo-FolderPath $answer
        if (Test-GameFolder $folder) { return $folder }
        Show-Warning "That folder doesn't have '$GameDll' in it."
    }
}

function Wait-GameClosed {
    while ($true) {
        $running = @(Get-Process -Name 'Stardew Valley', 'StardewModdingAPI' -ErrorAction SilentlyContinue)
        if ($running.Count -eq 0) { return }
        if ($Yes) { Stop-Setup 'Stardew Valley is running. Close it and try again.' }
        $answer = Read-Answer 'Stardew Valley is running. Close the game, then press Enter (or type q to cancel)'
        if ($answer -eq 'q') { Stop-Setup 'Cancelled. Nothing was changed.' 0 }
    }
}

# Where the game keeps saves and logs: %AppData%\StardewValley.
function Get-GameDataFolder {
    $appData = $env:APPDATA
    if (-not $appData) { $appData = [Environment]::GetFolderPath('ApplicationData') }
    return (Join-Path $appData 'StardewValley')
}


#########
## Mods and SMAPI
#########
function Get-FileVersion([string]$Path) {
    try {
        $info = (Get-Item -LiteralPath $Path).VersionInfo
        # 0.0.0 means the file has no version info.
        if ($info.FileMajorPart -eq 0 -and $info.FileMinorPart -eq 0) { return $null }
        return [version]('{0}.{1}.{2}' -f $info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart)
    }
    catch {
        return $null
    }
}

function Get-ManifestField([string]$Text, [string]$Field) {
    $match = [regex]::Match($Text, '"' + $Field + '"\s*:\s*"([^"]*)"', 'IgnoreCase')
    if ($match.Success) { return $match.Groups[1].Value.Trim() }
    return $null
}

# Every mod under Mods (SMAPI looks in subfolders too): its folder, ID and name. Skips this installer's
# own copy, in case it was unzipped into Mods.
function Get-InstalledMods([string]$ModsDir) {
    $mods = @()
    if (-not (Test-Path -LiteralPath $ModsDir -PathType Container)) { return $mods }
    $own = $PSScriptRoot.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    foreach ($manifest in @(Get-ChildItem -LiteralPath $ModsDir -Filter 'manifest.json' -File -Recurse -ErrorAction SilentlyContinue)) {
        $folder = $manifest.Directory.FullName
        if (($folder + [System.IO.Path]::DirectorySeparatorChar).StartsWith($own, [StringComparison]::OrdinalIgnoreCase)) { continue }
        try { $text = [System.IO.File]::ReadAllText($manifest.FullName) } catch { continue }
        $id = Get-ManifestField $text 'UniqueID'
        if (-not $id) { continue }
        $name = Get-ManifestField $text 'Name'
        if (-not $name) { $name = $manifest.Directory.Name }
        $mods += New-Object PSObject -Property @{ Folder = $folder; Id = $id; Name = $name }
    }
    return $mods
}

# Folders of the installed mods with these IDs (IDs aren't case-sensitive).
function Find-ModFolders([string]$ModsDir, [string[]]$Ids) {
    return @(Get-InstalledMods $ModsDir | Where-Object { $Ids -contains $_.Id } | ForEach-Object { $_.Folder })
}

# SMAPI's files in the game folder. The same list SMAPI's own uninstaller uses, matched by name so files
# from newer SMAPI versions are included too.
function Get-SmapiGamePaths([string]$Game) {
    $paths = @()
    foreach ($item in @(Get-ChildItem -LiteralPath $Game -Force -ErrorAction SilentlyContinue)) {
        if ($item.Name -like 'StardewModdingAPI*' -or $item.Name -like 'smapi-*' -or $item.Name -eq 'steam_appid.txt') {
            $paths += $item.FullName
        }
    }
    foreach ($name in @('.cache', 'ErrorHandler', 'TrainerMod')) {
        $path = Join-Path (Join-Path $Game 'Mods') $name
        if (Test-Path -LiteralPath $path) { $paths += $path }
    }
    return $paths
}

function Get-SmapiTempFolders {
    return @(Get-ChildItem -LiteralPath ([System.IO.Path]::GetTempPath()) -Directory -Filter 'SMAPI-installer-*' -ErrorAction SilentlyContinue |
            ForEach-Object { $_.FullName })
}

# Download the official SMAPI installer from GitHub and run it for this game folder.
function Install-Smapi([string]$Game, [string]$Reason) {
    Show-Line
    Show-Warning $Reason
    if (-not (Confirm-Choice 'Download the official SMAPI installer from GitHub and run it now?' $true)) {
        Show-Line 'Get SMAPI from https://smapi.io and run "install on Windows.bat".'
        return $false
    }

    $temp = Join-Path ([System.IO.Path]::GetTempPath()) ('Junimotone-SMAPI-' + [guid]::NewGuid().ToString('N'))
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        $headers = @{ 'User-Agent' = 'Junimotone-Installer' }

        Show-Line 'Asking GitHub for the latest SMAPI release...'
        $release = Invoke-RestMethod -Uri 'https://api.github.com/repos/Pathoschild/SMAPI/releases/latest' -Headers $headers -UseBasicParsing
        $asset = @($release.assets | Where-Object { $_.name -match '^SMAPI-[\d.]+-installer\.zip$' }) | Select-Object -First 1
        if (-not $asset) { throw "the latest release ($($release.tag_name)) has no installer zip" }

        New-Item -ItemType Directory -Path $temp | Out-Null
        $zip = Join-Path $temp $asset.name
        Show-Line "Downloading $($asset.name)..."
        Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $zip -Headers $headers -UseBasicParsing
        Expand-Archive -LiteralPath $zip -DestinationPath $temp
        $installer = @(Get-ChildItem -LiteralPath $temp -Filter 'SMAPI.Installer.exe' -File -Recurse |
                Where-Object { $_.Directory.Name -eq 'windows' }) | Select-Object -First 1
        if (-not $installer) { throw 'the download has no Windows installer in it (an antivirus may have removed it)' }

        Show-Line 'Running the SMAPI installer...'
        # Run it in this window, not with its output captured: it clears the screen first, and if its output
        # is captured that fails and it waits for a key press nobody can see.
        $arguments = '--install --game-path "' + $Game + '" --no-prompt'
        $process = Start-Process -FilePath $installer.FullName -ArgumentList $arguments -NoNewWindow -PassThru
        $null = $process.Handle  # without this, Windows PowerShell can lose the exit code
        $process.WaitForExit()
        Show-Line
        if (-not (Test-Path -LiteralPath (Join-Path $Game $SmapiExe) -PathType Leaf)) {
            throw "its installer didn't finish (exit code $($process.ExitCode); its messages are above)"
        }
        Show-Good "SMAPI is installed. Back to the $ModName installer."
        return $true
    }
    catch {
        Show-Problem "Couldn't install SMAPI: $($_.Exception.Message)."
        Show-Line 'Install it yourself from https://smapi.io (run "install on Windows.bat").'
        return $false
    }
    finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
        # The SMAPI installer unpacks itself into the temp folder and leaves that behind.
        foreach ($folder in Get-SmapiTempFolders) { Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue }
    }
}


#########
## Steam launch options
#########
# Steam's per-account settings files that have a launch option starting SMAPI.
function Find-SmapiLaunchConfigs {
    $configs = @()
    foreach ($root in Get-SteamRoots) {
        $userdata = Join-Path $root 'userdata'
        if (-not (Test-Path -LiteralPath $userdata -PathType Container)) { continue }
        foreach ($account in @(Get-ChildItem -LiteralPath $userdata -Directory -ErrorAction SilentlyContinue)) {
            $config = Join-Path (Join-Path $account.FullName 'config') 'localconfig.vdf'
            if (-not (Test-Path -LiteralPath $config -PathType Leaf)) { continue }
            try { $text = [System.IO.File]::ReadAllText($config) } catch { continue }
            if ([regex]::IsMatch($text, $SmapiLaunchOption, 'IgnoreCase')) { $configs += $config }
        }
    }
    return $configs
}

function Remove-SmapiLaunchOption([string]$Config) {
    $text = [System.IO.File]::ReadAllText($Config)
    $cleared = [regex]::Replace($text, $SmapiLaunchOption, '$1$2', 'IgnoreCase')
    if ($cleared -ceq $text) { return }
    $temp = $Config + '.junimotone-tmp'
    [System.IO.File]::WriteAllText($temp, $cleared, (New-Object System.Text.UTF8Encoding $false))
    Move-Item -LiteralPath $temp -Destination $Config -Force
}

# Clear launch options that start SMAPI. Steam rewrites its settings when it exits, so it's closed first
# (and opened again afterwards) if it's running. Returns whether they were cleared.
function Clear-SmapiLaunchOptions([string[]]$Configs) {
    $steamExe = $null
    $running = @(Get-Process -Name 'steam' -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        Show-Line
        Show-Line 'Steam is open. To clear the launch option it has to close for a moment, or it puts it back when it exits.'
        if (-not (Confirm-Choice 'Close Steam now? It opens again afterwards.' $true)) { return $false }
        $steamExe = $running[0].Path
        if (-not $steamExe) {
            foreach ($root in Get-SteamRoots) {
                $candidate = Join-Path $root 'steam.exe'
                if (Test-Path -LiteralPath $candidate -PathType Leaf) { $steamExe = $candidate; break }
            }
        }
        if (-not $steamExe) {
            Show-Warning "Couldn't find steam.exe to close it."
            return $false
        }
        Show-Line 'Closing Steam...'
        Start-Process -FilePath $steamExe -ArgumentList '-shutdown'
        $deadline = (Get-Date).AddSeconds(60)
        while (@(Get-Process -Name 'steam' -ErrorAction SilentlyContinue).Count -gt 0) {
            if ((Get-Date) -gt $deadline) {
                Show-Warning "Steam didn't close within a minute."
                return $false
            }
            Start-Sleep -Milliseconds 500
        }
    }

    try {
        foreach ($config in $Configs) { Remove-SmapiLaunchOption $config }
        return $true
    }
    finally {
        if ($steamExe) {
            Show-Line 'Opening Steam again...'
            Start-Process -FilePath $steamExe
        }
    }
}

function Show-LaunchSteps([string]$Game) {
    $smapiPath = Join-Path $Game $SmapiExe
    if ($Game -notmatch '[\\/]steamapps[\\/]common[\\/]') {
        Show-Line "To play with mods, start the game with $smapiPath"
        return
    }
    if (@(Find-SmapiLaunchConfigs).Count -gt 0) {
        Show-Line 'Steam already starts the game through SMAPI, so just press Play.'
        return
    }

    # SMAPI's own installer leaves this step to you too: Steam's Play button has to be pointed at SMAPI.
    $launchOptions = '"' + $smapiPath + '" %command%'
    Show-Line 'One last step, so that Steam starts the game with mods:'
    Show-Line '  1. In Steam, right-click Stardew Valley > Properties > General.'
    Show-Line '  2. Paste this into Launch Options:'
    Show-Line "       $launchOptions"
    try {
        Set-Clipboard -Value $launchOptions
        Show-Line '     It''s already copied, so just press Ctrl+V.'
    }
    catch { }
    Show-Line "  (Or skip that and start the game with $smapiPath instead.)"
    Show-Line 'Uninstall.bat clears this launch option again.'
}


#########
## Install
#########
function Install-Mod {
    $source = Join-Path $PSScriptRoot $ModFolderName
    $sourceManifest = Join-Path $source 'manifest.json'
    if (-not (Test-Path -LiteralPath $sourceManifest -PathType Leaf)) {
        Stop-Setup "The mod's files aren't next to the installer ($source). If you opened the zip, unzip it first and run Install.bat from the unzipped folder."
    }
    $version = Get-ManifestField ([System.IO.File]::ReadAllText($sourceManifest)) 'Version'
    Show-Line "$ModName $version installer"
    Show-Line

    $game = Resolve-GameFolder
    $modsDir = Join-Path $game 'Mods'
    $sep = [System.IO.Path]::DirectorySeparatorChar
    if (($PSScriptRoot + $sep).StartsWith($modsDir + $sep, [StringComparison]::OrdinalIgnoreCase)) {
        Stop-Setup "This installer is inside the game's Mods folder, where SMAPI would load it as a second copy of the mod. Move the installer's folder somewhere else (like Downloads) and run it again."
    }
    Wait-GameClosed

    $gameVersion = Get-FileVersion (Join-Path $game $GameDll)
    if ($gameVersion -and ($gameVersion.Major -ne 1 -or $gameVersion.Minor -ne 6)) {
        Show-Warning "This is game version $gameVersion, but the mod was made for $BuiltForGame. It may not work."
    }

    # SMAPI, the mod loader.
    $smapiReady = $true
    if (-not (Test-Path -LiteralPath (Join-Path $game $SmapiExe) -PathType Leaf)) {
        $smapiReady = Install-Smapi $game 'SMAPI, the mod loader, isn''t installed yet. The mod needs it.'
    }
    else {
        $smapiVersion = Get-FileVersion (Join-Path $game 'StardewModdingAPI.dll')
        if ($smapiVersion -and $smapiVersion -lt $MinSmapiVersion) {
            $smapiReady = Install-Smapi $game "SMAPI $smapiVersion is too old for the mod, which needs $MinSmapiVersion or later."
        }
        elseif ($smapiVersion) {
            Show-Line "SMAPI $smapiVersion is installed."
        }
        else {
            Show-Line 'SMAPI is installed.'
        }
    }
    Show-Line

    # Reuse the folder of an existing install, wherever it is in Mods, so its settings carry over.
    $existing = @(Find-ModFolders $modsDir @($ModId))
    $target = Join-Path $modsDir $ModFolderName
    if ($existing.Count -gt 0) { $target = $existing[0] }
    foreach ($extra in @($existing | Select-Object -Skip 1)) {
        Remove-Item -LiteralPath $extra -Recurse -Force
        Show-Line "Removed a second copy at $extra (SMAPI won't load two)."
    }
    # The mod under its old name, Stardew Assist: its settings are saved for the new folder, then it goes.
    $carried = $null
    $renamed = @(Find-ModFolders $modsDir @($RenamedFromId))
    foreach ($old in $renamed) {
        $oldConfig = Join-Path $old 'config.json'
        if ($null -eq $carried -and (Test-Path -LiteralPath $oldConfig)) { $carried = [System.IO.File]::ReadAllBytes($oldConfig) }
        Remove-Item -LiteralPath $old -Recurse -Force
        Show-Line "$RenamedFromName is now called $ModName. Removed the old copy at $old."
    }
    foreach ($old in @(Find-ModFolders $modsDir @($OldModIds | Where-Object { $_ -ne $RenamedFromId }))) {
        Remove-Item -LiteralPath $old -Recurse -Force
        Show-Line "Removed the older Perfect Fishing mod at $old. Its auto-fishing is part of $ModName."
    }

    # Replace the mod's files, keeping config.json (your settings).
    if (Test-Path -LiteralPath $target) {
        Get-ChildItem -LiteralPath $target -Force | Where-Object { $_.Name -ne 'config.json' } | Remove-Item -Recurse -Force
    }
    else {
        New-Item -ItemType Directory -Path $target -Force | Out-Null
    }
    Get-ChildItem -LiteralPath $source -Force | Copy-Item -Destination $target -Recurse -Force
    $targetConfig = Join-Path $target 'config.json'
    if ($null -ne $carried -and -not (Test-Path -LiteralPath $targetConfig)) {
        [System.IO.File]::WriteAllBytes($targetConfig, $carried)
    }

    $verb = 'installed'
    if (($existing.Count + $renamed.Count) -gt 0) { $verb = 'updated' }
    Show-Good "$ModName $version is $verb in $target"
    if (Test-Path -LiteralPath (Join-Path $target 'config.json')) { Show-Line 'Your settings were kept.' }
    # The add-on is updated by hand. Say so if the one that's installed is from another version.
    foreach ($addon in @(Find-ModFolders $modsDir @($AddonId))) {
        $addonVersion = ''
        try { $addonVersion = Get-ManifestField ([System.IO.File]::ReadAllText((Join-Path $addon 'manifest.json'))) 'Version' } catch { }
        if ($addonVersion -ne $version) {
            Show-Warning "The $AddonName add-on in $addon is version $addonVersion. Update it to $version as well (unzip the new one over it), or delete that folder if you don't use the test save."
        }
    }
    Show-Line 'In the game, F8 turns auto-fishing on and off, and F9 does the same for combat assist.'
    Show-Line
    if ($smapiReady) {
        Show-LaunchSteps $game
    }
    else {
        Show-Warning 'The mod is in place, but it won''t load until SMAPI is installed. Run this installer again afterwards to finish setting up.'
    }
}


#########
## Uninstall
#########
function Remove-IfPresent([string]$Path) {
    if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Recurse -Force }
}

function Test-EmptyFolder([string]$Path) {
    return ((Test-Path -LiteralPath $Path -PathType Container) -and @(Get-ChildItem -LiteralPath $Path -Force).Count -eq 0)
}

function Uninstall-Mod {
    Show-Line "$ModName uninstaller"
    Show-Line

    $game = Resolve-GameFolder
    Wait-GameClosed

    $modsDir = Join-Path $game 'Mods'
    $dataDir = Get-GameDataFolder
    $logDir = Join-Path $dataDir 'ErrorLogs'
    $ourIds = @($ModId) + $OldModIds + @($AddonId)
    $mods = @(Get-InstalledMods $modsDir)
    $ours = @($mods | Where-Object { $ourIds -contains $_.Id })
    $bundled = @($mods | Where-Object { $SmapiBundledModIds -contains $_.Id })
    $others = @($mods | Where-Object { ($ourIds -notcontains $_.Id) -and ($SmapiBundledModIds -notcontains $_.Id) })
    $smapiPaths = @(Get-SmapiGamePaths $game)
    $smapiInstalled = ($smapiPaths.Count + $bundled.Count) -gt 0

    # SMAPI goes too, unless other mods still need it (then it's your call).
    $removeSmapi = $false
    if ($smapiInstalled -and -not $KeepSmapi) {
        if ($others.Count -eq 0) {
            $removeSmapi = $true
        }
        else {
            Show-Line 'These other mods also need SMAPI:'
            foreach ($mod in $others) { Show-Line "  $($mod.Name)" }
            $removeSmapi = Confirm-Choice 'Remove SMAPI anyway? Those mods stay in the Mods folder, but won''t load.' $false
            Show-Line
        }
    }

    # Once SMAPI is gone, also clear what it left outside the game folder. Its data folder is only removed
    # when no other mods are left, since they may keep their settings there.
    $logs = @()
    $smapiData = @()
    $launchConfigs = @()
    if ($removeSmapi -or -not $smapiInstalled) {
        if (Test-Path -LiteralPath $logDir -PathType Container) {
            $logs = @(Get-ChildItem -LiteralPath $logDir -Filter 'SMAPI-*' -File | ForEach-Object { $_.FullName })
        }
        if ($others.Count -eq 0) {
            foreach ($folder in @((Join-Path $dataDir '.smapi'), (Join-Path (Join-Path $dataDir 'Saves') '.smapi'))) {
                if (Test-Path -LiteralPath $folder) { $smapiData += $folder }
            }
        }
        # A launch option still pointing at SMAPI would stop the game from starting.
        $launchConfigs = @(Find-SmapiLaunchConfigs)
    }

    if ($ours.Count -eq 0 -and -not $removeSmapi -and ($logs.Count + $smapiData.Count + $launchConfigs.Count) -eq 0) {
        Show-Line "Nothing from $ModName is installed in $game, so there's nothing to remove."
        if ($smapiInstalled) { Show-Line 'SMAPI is installed and was left alone.' }
        return
    }

    Show-Line 'This removes:'
    foreach ($mod in $ours) { Show-Line "  The $($mod.Name) mod: $($mod.Folder)" }
    if ($removeSmapi) {
        $names = ($smapiPaths | ForEach-Object { [System.IO.Path]::GetFileName($_) }) -join ', '
        if ($names) { Show-Line "  SMAPI, the mod loader, from the game folder: $names" }
        foreach ($mod in $bundled) { Show-Line "  SMAPI's built-in mod $($mod.Name): $($mod.Folder)" }
        if (@($bundled | Where-Object { $_.Id -eq 'SMAPI.SaveBackup' }).Count -gt 0) {
            Show-Line '    (with the spare copies of your saves it kept; your saves themselves stay)'
        }
    }
    if ($logs.Count -gt 0) { Show-Line "  SMAPI's log files in $logDir" }
    foreach ($folder in $smapiData) { Show-Line "  SMAPI's data folder: $folder" }
    if ($launchConfigs.Count -gt 0) { Show-Line '  The Steam launch option that starts SMAPI' }
    if ($removeSmapi) { Show-Line '  The Mods folder, if nothing else is left in it' }
    Show-Line 'Your saves and the game itself aren''t touched.'
    Show-Line
    if (-not (Confirm-Choice 'Remove all of this?' $true)) { Stop-Setup 'Cancelled. Nothing was removed.' 0 }

    foreach ($mod in $ours) { Remove-IfPresent $mod.Folder }
    if ($removeSmapi) {
        foreach ($mod in $bundled) { Remove-IfPresent $mod.Folder }
        foreach ($path in $smapiPaths) { Remove-IfPresent $path }
        if (Test-EmptyFolder $modsDir) { Remove-Item -LiteralPath $modsDir -Force }
    }
    foreach ($path in $logs + $smapiData) { Remove-IfPresent $path }
    if ($logs.Count -gt 0 -and (Test-EmptyFolder $logDir)) { Remove-Item -LiteralPath $logDir -Force }
    $launchCleared = $true
    if ($launchConfigs.Count -gt 0) { $launchCleared = Clear-SmapiLaunchOptions $launchConfigs }

    Show-Line
    if ($removeSmapi -or -not $smapiInstalled) {
        Show-Good "$ModName and SMAPI are removed."
    }
    else {
        Show-Good "$ModName is removed."
        if ($KeepSmapi) {
            Show-Line 'SMAPI was left installed, as asked.'
        }
        else {
            Show-Line 'SMAPI was left installed for your other mods. Run Uninstall.bat again and answer y to remove it too.'
        }
    }
    if (-not $launchCleared) {
        Show-Warning 'One thing is left for you: in Steam, right-click Stardew Valley > Properties > General and clear'
        Show-Warning 'Launch Options. Until then Steam tries to start SMAPI, which is gone, so the game won''t open.'
    }
}


#########
## Main
#########
try {
    if ($Uninstall) { Uninstall-Mod } else { Install-Mod }
    exit 0
}
catch {
    Show-Problem "Something went wrong: $($_.Exception.Message)"
    Show-Line 'If a file was in use, close the game and any open mod folders, then run this again.'
    exit 1
}
