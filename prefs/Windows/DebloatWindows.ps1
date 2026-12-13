# Safe Windows debloat: disables Windows Search indexing, Edge background mode,
# Widgets, and removes unused Microsoft inbox/Store apps.
# Keeps Windows Store, winget, Terminal, Windows Security, codecs, and Edge WebView2.

. "$PSScriptRoot\RegistryHelpers.ps1"

$isAdmin = ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator
)

if (-not $isAdmin) {
    Write-Warning "Not running as Administrator - system-wide steps (WSearch service, Edge policies, provisioned packages) will be skipped."
}

# 1. Disable Windows Search indexing service (WSearch)
if ($isAdmin) {
    $wsearch = Get-Service -Name WSearch -ErrorAction SilentlyContinue
    if ($wsearch) {
        if ($wsearch.Status -ne 'Stopped') {
            Write-Host "Stopping Windows Search service..."
            Stop-Service -Name WSearch -Force -ErrorAction SilentlyContinue
        }
        if ($wsearch.StartType -ne 'Disabled') {
            Write-Host "Disabling Windows Search service..."
            Set-Service -Name WSearch -StartupType Disabled -ErrorAction SilentlyContinue
        }
    }
}

# 2. Keep Edge at 0 MB in background (without removing Edge WebView2 Runtime)
if ($isAdmin) {
    Write-Host "Disabling Edge startup boost and background mode..."
    $edgePolicy = "HKLM:\SOFTWARE\Policies\Microsoft\Edge"
    Set-RegValue $edgePolicy StartupBoostEnabled   0
    Set-RegValue $edgePolicy BackgroundModeEnabled 0

    Get-ScheduledTask -TaskName "MicrosoftEdgeUpdateTaskMachine*" -ErrorAction SilentlyContinue |
        Where-Object { $_.State -ne 'Disabled' } |
        ForEach-Object {
            Write-Host "Disabling scheduled task: $($_.TaskName)"
            Disable-ScheduledTask -TaskName $_.TaskName -ErrorAction SilentlyContinue | Out-Null
        }
}

# 3. Disable Widgets on taskbar (WebExperience package is also removed below)
Set-RegValue "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced" TaskbarDa 0

# 4. Uninstall OneDrive if installed
$oneDriveInstalled = (Test-Path "$env:LOCALAPPDATA\Microsoft\OneDrive\OneDrive.exe") -or
                     (Test-Path "$env:ProgramFiles\Microsoft OneDrive\OneDrive.exe")
if ($oneDriveInstalled) {
    Write-Host "Uninstalling OneDrive..."
    Stop-Process -Name OneDrive -Force -ErrorAction SilentlyContinue
    $setup = @(
        "$env:SystemRoot\System32\OneDriveSetup.exe",
        "$env:SystemRoot\SysWOW64\OneDriveSetup.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($setup) {
        Start-Process -FilePath $setup -ArgumentList "/uninstall" -Wait -NoNewWindow
    }
}

# 5. Remove unused Microsoft Store / inbox apps
$appsToRemove = @(
    "Clipchamp.Clipchamp"
    "Microsoft.549981C3F5F10"               # Cortana
    "Microsoft.BingNews"
    "Microsoft.BingSearch"
    "Microsoft.BingWeather"
    "Microsoft.Copilot"
    "Microsoft.GetHelp"
    "Microsoft.Getstarted"                  # Tips
    "Microsoft.MicrosoftOfficeHub"          # Microsoft 365 / Office Hub
    "Microsoft.MicrosoftSolitaireCollection"
    "Microsoft.MicrosoftStickyNotes"
    "Microsoft.Office.OneNote"
    "Microsoft.OutlookForWindows"
    "Microsoft.People"
    "Microsoft.PowerAutomateDesktop"
    "Microsoft.Todos"
    "Microsoft.WindowsFeedbackHub"
    "Microsoft.WindowsMaps"
    "Microsoft.WindowsSoundRecorder"
    "Microsoft.YourPhone"                   # Phone Link
    "Microsoft.ZuneMusic"                   # Media Player / Groove
    "Microsoft.ZuneVideo"                   # Movies & TV
    "MicrosoftCorporationII.MicrosoftFamily"
    "MicrosoftCorporationII.QuickAssist"
    "MicrosoftWindows.Client.WebExperience" # Widgets
    "MSTeams"
    # "Microsoft.GamingApp"
    # "Microsoft.GamingServices"
    # "Microsoft.XboxApp"
    # "Microsoft.XboxGameOverlay"
    # "Microsoft.XboxGamingOverlay"
    # "Microsoft.XboxIdentityProvider"
    # "Microsoft.XboxSpeechToTextOverlay"
)

foreach ($app in $appsToRemove) {
    $pkg = Get-AppxPackage -Name $app -ErrorAction SilentlyContinue
    if ($pkg) {
        Write-Host "Removing Appx package: $app"
        $pkg | Remove-AppxPackage -ErrorAction SilentlyContinue
    }

    if ($isAdmin) {
        $prov = Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue |
            Where-Object { $_.DisplayName -eq $app }
        if ($prov) {
            Write-Host "Removing provisioned package: $app"
            $prov | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null
        }
    }
}

Write-Host "Windows debloat complete. (Note: Desktop Microsoft 365 / Office suites can be uninstalled via Settings -> Apps if present.)"
