. "$PSScriptRoot\RegistryHelpers.ps1"

$personalize = "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize"

# Performance settings: Custom visual effects, disable maximize / minimize animations
Set-RegValue "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects" VisualFXSetting 3 # default 0 (3 = Custom)
Set-RegValue "HKCU:\Control Panel\Desktop\WindowMetrics" MinAnimate "0" -Type String # default 1

# Set theme to dark, disable transparency and coloring
Set-RegValue $personalize AppsUseLightTheme    0 # default 1
Set-RegValue $personalize SystemUsesLightTheme 0 # default 0
Set-RegValue $personalize EnableTransparency   0 # default 1
Set-RegValue $personalize ColorPrevalence      0 # default 0
