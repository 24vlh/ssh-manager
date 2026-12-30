# The checks of SSH Manager on a computer with Windows that is there for tests: the engine with keys that it makes itself, then the jobs of the window with an invented PC.
# $Checks is what app/checks.sh has built. The engine is tried with the delivered command line, $Sshm. Never use real keys, settings or data here.
param([Parameter(Mandatory)][string]$Checks, [Parameter(Mandatory)][string]$Sshm)

$ErrorActionPreference = 'Stop'
# Puts lines beside the result of the run, where everybody can read them. The complete log is only for people who are signed in to GitHub.
function Show([ValidateSet('error', 'notice')][string]$Kind, [string]$Title, [string[]]$Lines) {
  $text = ($Lines -join "`n").Replace('%', '%25').Replace("`r", '').Replace("`n", '%0A')
  if ($env:GITHUB_ACTIONS -and $text) { Write-Host "::$Kind title=$($Title.Replace('%', '%25').Replace(',', '%2C').Replace(':', '%3A'))::$text" }
}

$failed = @()
$env:SSHM_PROGRAM = (Resolve-Path -LiteralPath $Sshm).Path
dotnet "$Checks/engine/SshManager.Core.Tests.dll" -noLogo -noColor 2>&1 | Tee-Object -Variable said | Out-Host
$code = $LASTEXITCODE; $lines = "$($said -join "`n")" -split "`n"
$total = $lines | Where-Object { $_ -match 'Total: \d+' } | Select-Object -Last 1
if ($code -or -not $total) { $failed += 'the engine'; Show error 'Engine' ($lines | Where-Object { $_ -match '\[FAIL\]' } | Select-Object -First 40) }
Show notice 'Engine' $total

if ($env:GITHUB_ACTIONS) { & "$PSScriptRoot/quiet.ps1" }
$desktop = & "$PSScriptRoot/desktop.ps1"
$desktop | Out-Host
Show notice 'The desktop' $desktop
& "$Checks/window/SshManager.Tests.exe" 2>&1 | Tee-Object -Variable said | Out-Host
$code = $LASTEXITCODE; $lines = "$($said -join "`n")" -split "`n"
if ($code -or -not ($lines -match '^All \d+ checks')) { $failed += 'the window'; Show error 'Window' ($lines | Where-Object { $_ -match '^FAILED|^HANGS' } | Select-Object -First 40) }
Show notice 'Window' ($lines | Where-Object { $_ } | Select-Object -Last 2)
if ($env:GITHUB_STEP_SUMMARY) { "`nEngine: $total`n`nWindow: $($lines | Where-Object { $_ } | Select-Object -Last 1)" >> $env:GITHUB_STEP_SUMMARY }
if ($failed) { throw "Not in order: $($failed -join ', ')" }
