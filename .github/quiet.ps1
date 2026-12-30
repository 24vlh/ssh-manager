# Keeps away what the Windows 11 of GitHub opens by itself while the checks of this repository run.
# Only for those computers. It changes settings of Windows, so neither the library nor an application made with the template gets it.
#
# The page "Microsoft account" of the setup of Windows lies over the whole screen. It comes back whenever the taskbar starts, and one check restarts the taskbar.
# The first setting keeps the page away. Without the second a message of Windows then comes in front instead.
# OneDrive installs itself about 100 seconds after the start, and its window has the keyboard for half a minute. A check that asks where the keyboard is fails then.
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'Only for a computer of GitHub.' }
foreach ($setting in @(
    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\OOBE', 'DisablePrivacyExperience', 1),
    @('HKCU:\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement', 'ScoobeSystemSettingEnabled', 0),
    @('HKLM:\SOFTWARE\Policies\Microsoft\Windows\OneDrive', 'DisableFileSyncNGSC', 1))) {
  if (-not (Test-Path $setting[0])) { $null = New-Item $setting[0] -Force }
  Set-ItemProperty $setting[0] $setting[1] $setting[2] -Type DWord
}
