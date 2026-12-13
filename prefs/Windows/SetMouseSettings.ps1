. "$PSScriptRoot\RegistryHelpers.ps1"

$mouse = "HKCU:\Control Panel\Mouse"

# Set mouse sensitivity to 1.0
Set-RegValue $mouse MouseSensitivity "10" -Type String # default 10

# Disable mouse acceleration
Set-RegValue $mouse MouseSpeed      "0" -Type String # default 1
Set-RegValue $mouse MouseThreshold1 "0" -Type String # default 6
Set-RegValue $mouse MouseThreshold2 "0" -Type String # default 10
