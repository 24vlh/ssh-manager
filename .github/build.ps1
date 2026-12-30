# Builds the app for one kind of processor and puts the ZIP in artifacts/release. The app for Windows is built on Linux.
param([Parameter(Mandatory)][ValidateSet('win-x64', 'win-arm64')][string]$Runtime)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location "$PSScriptRoot/.."

bash app/build.sh $Runtime
bash app/pack.sh artifacts/release $Runtime
