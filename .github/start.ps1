# Starts a program from its unpacked ZIP three times, waits for its window, measures it and closes it.
# The keys go on working without the window. So closing has to hide it and leave the program there, and here the program is ended from outside.
param([Parameter(Mandatory)][string]$Program, [Parameter(Mandatory)][string]$Title, [Parameter(Mandatory)][double]$MaxSeconds, [Parameter(Mandatory)][double]$MaxMemory)

$ErrorActionPreference = 'Stop'
$name = [IO.Path]::GetFileNameWithoutExtension($Program)
# The first start is slower. The later ones show what a person sees every day.
foreach ($round in 'First start', 'Second start', 'Third start') {
  $watch = [Diagnostics.Stopwatch]::StartNew()
  # The program begins itself once more with its memory closed, so the process that is started here ends at once.
  Start-Process -FilePath $Program -WorkingDirectory (Split-Path $Program)
  try {
    do {
      if ($watch.Elapsed.TotalSeconds -gt 60) { throw "No window with the name '$Title' after 60 seconds." }
      Start-Sleep -Milliseconds 25
      $app = Get-Process $name -ErrorAction Ignore | Where-Object MainWindowTitle -EQ $Title | Select-Object -First 1
    } until ($app)
    $seconds = [Math]::Round($watch.Elapsed.TotalSeconds, 2)
    Start-Sleep -Seconds 2
    $app.Refresh()
    if (-not $app.Responding) { throw 'The window does not respond.' }
    $memory = [Math]::Round($app.WorkingSet64 / 1MB)
    $null = $app.CloseMainWindow()
    $watch.Restart()
    do {
      if ($watch.Elapsed.TotalSeconds -gt 10) { throw 'The window does not close.' }
      Start-Sleep -Milliseconds 100
      $app.Refresh()
      if ($app.HasExited) { throw 'The program ended with its window.' }
    } until ($app.MainWindowHandle -eq 0)
  }
  finally { Get-Process $name -ErrorAction Ignore | Stop-Process -Force; Start-Sleep -Seconds 1 }
  $line = "| $round | $seconds s, $memory MB memory | $MaxSeconds s, $MaxMemory MB |"
  $line
  if ($env:GITHUB_STEP_SUMMARY) { $line >> $env:GITHUB_STEP_SUMMARY }
  if ($seconds -gt $MaxSeconds) { throw "It started slower than $MaxSeconds seconds." }
  if ($memory -gt $MaxMemory) { throw "It used more than $MaxMemory MB." }
}
