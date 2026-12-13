. "$PSScriptRoot\..\Windows\RegistryHelpers.ps1"

$explorer    = "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer"
$advanced    = "$explorer\Advanced"
$search      = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Search"
$searchCfg   = "HKCU:\Software\Microsoft\Windows\CurrentVersion\SearchSettings"
$explorerPol = "HKCU:\Software\Policies\Microsoft\Windows\Explorer"
$kbdToggle   = "HKCU:\Keyboard Layout\Toggle"

# Launch new windows to "This PC"
Set-RegValue $advanced LaunchTo 1 # default 2

# Disable Quick Access: Recent Files and Frequent Folders
Set-RegValue $explorer ShowRecent   0 # default 1
Set-RegValue $explorer ShowFrequent 0 # default 1

# Remove Home from side bar
Remove-Item "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}" -Recurse -Force -ErrorAction SilentlyContinue

# Disable Quick Access: OneDrive (only if CLSID exists)
$oneDriveClsid = "HKCU:\SOFTWARE\Classes\CLSID\{018D5C66-4533-4307-9B53-224DE2ED1FE6}"
if (Test-Path $oneDriveClsid) {
    Set-RegValue $oneDriveClsid "System.IsPinnedToNameSpaceTree" 0
}

# Show hidden files and file extensions
Set-RegValue $advanced Hidden      1 # default 2
Set-RegValue $advanced HideFileExt 0 # default 1

# Disable shake-to-minimize
Set-RegValue $advanced DisallowShaking 1

# Enable full right click menu in Windows 11
Set-RegValue "HKCU:\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32" "(Default)" "" -Type String

# Disable start menu online search (Bing, cloud search, Search Highlights) and hide taskbar search
Set-RegValue $explorerPol DisableSearchBoxSuggestions  1 # default 0 / non-existent
Set-RegValue $search      BingSearchEnabled            0 # default 1
Set-RegValue $search      SearchboxTaskbarMode         0 # 0 = Hidden
Set-RegValue $searchCfg   IsDynamicSearchBoxEnabled    0 # default 1
Set-RegValue $searchCfg   IsMSACloudSearchEnabled      0 # default 1
Set-RegValue $searchCfg   IsAADCloudSearchEnabled      0 # default 1
Set-RegValue $searchCfg   IsDeviceSearchHistoryEnabled 0 # default 1

# Disable both the layout-switch and language-switch hotkeys ("Not Assigned")
Set-RegValue $kbdToggle "Hotkey"          "3" -Type String # default Ctrl+Shift (layout)
Set-RegValue $kbdToggle "Language Hotkey" "3" -Type String # default Alt+Shift (language)

# Restart explorer
Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
Start-Process explorer
