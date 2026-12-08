# Merge prefs/Terminal/settings.json into Windows Terminal's main settings.json.

param(
    [string]$SettingsPath,
    [string]$OverlayPath = (Join-Path $PSScriptRoot "settings.json"),
    [switch]$SkipFragmentCleanup
)

$ErrorActionPreference = "Stop"

function Resolve-TerminalSettingsPath {
    $candidates = @(
        "$env:LOCALAPPDATA\Packages\Microsoft.WindowsTerminal_*\LocalState\settings.json",
        "$env:LOCALAPPDATA\Packages\Microsoft.WindowsTerminalPreview_*\LocalState\settings.json",
        "$env:LOCALAPPDATA\Microsoft\Windows Terminal\settings.json"
    )
    foreach ($pattern in $candidates) {
        $match = Get-ChildItem -Path $pattern -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
        if ($match) { return $match }
    }
    return $null
}

function Read-JsonFile([string]$Path) {
    $raw = [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
    # Strip full-line // comments so PowerShell 5.1 ConvertFrom-Json can parse JSONC settings files
    $clean = [regex]::Replace($raw, '(?m)^\s*//.*$', '')
    return ($clean | ConvertFrom-Json)
}

function Set-JsonProperty($Target, [string]$Name, $Value) {
    if ($Target.PSObject.Properties[$Name]) {
        $Target.$Name = $Value
    } else {
        $Target | Add-Member -NotePropertyName $Name -NotePropertyValue $Value
    }
}

function Merge-JsonObject($Target, $Overlay) {
    foreach ($prop in $Overlay.PSObject.Properties) {
        $name = $prop.Name
        $val = $prop.Value
        $existing = $Target.PSObject.Properties[$name]
        if ($existing -and ($existing.Value -is [PSCustomObject]) -and ($val -is [PSCustomObject])) {
            Merge-JsonObject $existing.Value $val
        } else {
            Set-JsonProperty $Target $name $val
        }
    }
}

function Normalize-Keys($Keys) {
    if ($Keys -is [System.Array]) {
        return (($Keys | ForEach-Object { "$_".ToLowerInvariant() }) -join ",")
    }
    return "$Keys".ToLowerInvariant()
}

if (-not $SettingsPath) {
    $SettingsPath = Resolve-TerminalSettingsPath
}

if (-not $SettingsPath -or -not (Test-Path $SettingsPath)) {
    Write-Error "Windows Terminal settings.json not found"
    exit 1
}

if (-not (Test-Path $OverlayPath)) {
    Write-Error "Overlay settings file not found: $OverlayPath"
    exit 1
}

$target = Read-JsonFile $SettingsPath
$overlay = Read-JsonFile $OverlayPath
$beforeJson = $target | ConvertTo-Json -Depth 20

# 1. Top-level scalar/simple properties (excluding metadata and structured sections)
$skipTopLevel = @('$help', '$schema', 'actions', 'keybindings', 'profiles')
foreach ($prop in $overlay.PSObject.Properties) {
    if ($skipTopLevel -contains $prop.Name) { continue }
    Set-JsonProperty $target $prop.Name $prop.Value
}

# 2. Merge actions (upsert by id)
if ($overlay.PSObject.Properties['actions'] -and $overlay.actions) {
    $actionsList = [System.Collections.ArrayList]::new()
    if ($target.PSObject.Properties['actions'] -and $target.actions) {
        foreach ($item in @($target.actions)) { [void]$actionsList.Add($item) }
    }
    foreach ($overlayAction in @($overlay.actions)) {
        $idx = -1
        for ($i = 0; $i -lt $actionsList.Count; $i++) {
            if ($actionsList[$i].PSObject.Properties['id'] -and $actionsList[$i].id -eq $overlayAction.id) {
                $idx = $i
                break
            }
        }
        if ($idx -ge 0) {
            $actionsList[$idx] = $overlayAction
        } else {
            [void]$actionsList.Add($overlayAction)
        }
    }
    Set-JsonProperty $target 'actions' @($actionsList)
}

# 3. Merge keybindings (upsert by keys)
if ($overlay.PSObject.Properties['keybindings'] -and $overlay.keybindings) {
    $kbList = [System.Collections.ArrayList]::new()
    if ($target.PSObject.Properties['keybindings'] -and $target.keybindings) {
        foreach ($item in @($target.keybindings)) { [void]$kbList.Add($item) }
    }
    foreach ($overlayKb in @($overlay.keybindings)) {
        $normKey = Normalize-Keys $overlayKb.keys
        $idx = -1
        for ($i = 0; $i -lt $kbList.Count; $i++) {
            if ($kbList[$i].PSObject.Properties['keys'] -and (Normalize-Keys $kbList[$i].keys) -eq $normKey) {
                $idx = $i
                break
            }
        }
        if ($idx -ge 0) {
            $kbList[$idx] = $overlayKb
        } else {
            [void]$kbList.Add($overlayKb)
        }
    }
    Set-JsonProperty $target 'keybindings' @($kbList)
}

# 4. Merge profiles (defaults deep-merge + list upsert by guid)
if ($overlay.PSObject.Properties['profiles'] -and $overlay.profiles) {
    if (-not $target.PSObject.Properties['profiles'] -or -not $target.profiles) {
        Set-JsonProperty $target 'profiles' ([PSCustomObject]@{ defaults = [PSCustomObject]@{}; list = @() })
    }

    if ($overlay.profiles.PSObject.Properties['defaults'] -and $overlay.profiles.defaults) {
        if (-not $target.profiles.PSObject.Properties['defaults'] -or -not $target.profiles.defaults) {
            Set-JsonProperty $target.profiles 'defaults' ([PSCustomObject]@{})
        }
        Merge-JsonObject $target.profiles.defaults $overlay.profiles.defaults
    }

    if ($overlay.profiles.PSObject.Properties['list'] -and $overlay.profiles.list) {
        $profileList = [System.Collections.ArrayList]::new()
        if ($target.profiles.PSObject.Properties['list'] -and $target.profiles.list) {
            foreach ($item in @($target.profiles.list)) { [void]$profileList.Add($item) }
        }
        foreach ($overlayProfile in @($overlay.profiles.list)) {
            $normGuid = "$($overlayProfile.guid)".ToLowerInvariant()
            $idx = -1
            for ($i = 0; $i -lt $profileList.Count; $i++) {
                if ($profileList[$i].PSObject.Properties['guid'] -and "$($profileList[$i].guid)".ToLowerInvariant() -eq $normGuid) {
                    $idx = $i
                    break
                }
            }
            if ($idx -ge 0) {
                Merge-JsonObject $profileList[$idx] $overlayProfile
                # Strip legacy fragment source tag so WT treats this as a normal user profile
                if ($profileList[$idx].PSObject.Properties['source'] -and $profileList[$idx].source -eq $env:USERNAME) {
                    $profileList[$idx].PSObject.Properties.Remove('source')
                }
            } else {
                [void]$profileList.Add($overlayProfile)
            }
        }
        Set-JsonProperty $target.profiles 'list' @($profileList)
    }
}

# 5. Clean up legacy fragment file from the old setup
if (-not $SkipFragmentCleanup) {
    $legacyFragmentDir = Join-Path $env:LOCALAPPDATA "Microsoft\Windows Terminal\Fragments\$env:USERNAME"
    $legacyFragmentFile = Join-Path $legacyFragmentDir "settings.json"
    if (Test-Path $legacyFragmentFile) {
        Remove-Item -Path $legacyFragmentFile -Force
        Write-Host "Removed legacy Terminal fragment: $legacyFragmentFile"
        if ((Get-ChildItem -Path $legacyFragmentDir -Force | Measure-Object).Count -eq 0) {
            Remove-Item -Path $legacyFragmentDir -Force
        }
    }
}

$afterJson = $target | ConvertTo-Json -Depth 20
if ($afterJson -eq $beforeJson) {
    Write-Host "Terminal prefs already up to date"
    exit 0
}

# Write UTF-8 without BOM
[System.IO.File]::WriteAllText($SettingsPath, ($afterJson + "`n"), [System.Text.UTF8Encoding]::new($false))
Write-Host "Updated Terminal settings: $SettingsPath"
