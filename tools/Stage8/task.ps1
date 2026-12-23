#Requires -Version 7.5
<#
.SYNOPSIS
  Starts tools/Stage8/run.ps1 in a logged-on user's desktop session through a one-off scheduled task, waits for
  it, prints its verdict and removes the task. For an operator on ssh (session 0), where a client draws nothing.

.DESCRIPTION
  Creates the task TR-Stage8 (schtasks /Create /IT /RU <User>), which runs only while that user is logged on and
  runs in their session; starts it; follows the run's transcript; and when the run writes finished.txt, prints
  the end of verdict.txt and deletes the task. The task runs <Root>\task-go.ps1, written here, which calls
  run.ps1 with the run's folder and any -RunArgs. If the ssh session ends, the task and the run go on, and the
  run cleans up after itself; tools/Stage8/stop.ps1 stops one that has to be stopped.

  No launch may register with Steam (tools/SteamGuard.ps1). This refuses to start while Steam's RunningAppID is
  non-zero in any user hive it can read (someone is playing on this machine), reads it every 5 s for the whole run,
  and the moment it is non-zero stops the run's server and client by their PIDs, leaves steam.tripped in the run's
  folder (run.ps1 then stops and fails) and exits 1.

  <User> must be logged on at the machine's desktop (an RDP session left connected or disconnected), and the
  scheduled task is created as the user running this script, which needs no password for an interactive task.

.EXAMPLE
  .\task.ps1 -Root G:\TRStage8 -User lu
#>
[CmdletBinding()]
param(
    [string]$Root = 'G:\TRStage8',
    [string]$User = $env:USERNAME,
    # Further arguments for run.ps1, as one string, e.g. "-World Mars2 -MinFreeGB 16".
    [string]$RunArgs = '',
    [int]$TimeoutMinutes = 480,
    [string]$TaskName = 'TR-Stage8'
)

$ErrorActionPreference = 'Stop'
. (Join-Path (Split-Path $PSScriptRoot) 'SteamGuard.ps1')
# Someone playing on this machine's Steam account: nothing starts (tools/SteamGuard.ps1).
Assert-SteamQuiet 'before the run'
# schtasks /IT /RU on bt refuses a bare user name ("The task XML contains a value which is incorrectly
# formatted"); the machine-qualified name works, so a bare name is qualified with this machine's.
if ($User -notlike '*\*') { $User = "$env:COMPUTERNAME\$User" }
$run = Join-Path $PSScriptRoot 'run.ps1'
$out = Join-Path $Root ('runs\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force -Path $out | Out-Null
$go = Join-Path $Root 'task-go.ps1'

# schtasks writes to stderr when the task is absent; under Windows PowerShell 5.1 with Stop that is a
# terminating NativeCommandError, so the query runs with Continue and only its exit code is read.
$saved = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
& schtasks /Query /TN $TaskName 2>&1 | Out-Null
$queried = $LASTEXITCODE
$ErrorActionPreference = $saved
if ($queried -eq 0) { throw "A scheduled task $TaskName already exists. If no run is going, remove it: schtasks /Delete /TN $TaskName /F" }

Set-Content -Path $go -Encoding UTF8 -Value @(
    '$ErrorActionPreference = ''Stop''',
    "& '$($run -replace "'", "''")' -Root '$($Root -replace "'", "''")' -Out '$($out -replace "'", "''")' $RunArgs",
    'exit $LASTEXITCODE'
)
$action = "pwsh.exe -NoProfile -ExecutionPolicy Bypass -File `"$go`""
# /ST 00:00 is in the past, so /Create warns on stderr that the task may not run at that time (it is started
# below with /Run). With Stop, Windows PowerShell 5.1 makes that warning a terminating NativeCommandError, so
# /Create runs with Continue, its output shown, and only its exit code is read.
$ErrorActionPreference = 'Continue'
& schtasks /Create /TN $TaskName /TR $action /SC ONCE /ST 00:00 /IT /RU $User /F 2>&1 | ForEach-Object { Write-Host $_ }
$created = $LASTEXITCODE
$ErrorActionPreference = $saved
if ($created -ne 0) { throw "schtasks /Create failed ($created)." }
& schtasks /Run /TN $TaskName | Write-Host
if ($LASTEXITCODE -ne 0) { throw "schtasks /Run failed ($LASTEXITCODE)." }
Write-Host "Started $TaskName in $User's session; the run's folder is $out"

$transcript = Join-Path $out 'run-transcript.txt'
$finished = Join-Path $out 'finished.txt'
$deadline = (Get-Date).AddMinutes($TimeoutMinutes)
$shown = 0
$started = Get-Date
$tripped = $null

# The run's games, by the PIDs run.ps1 records, only while that PID's executable is under -Root.
function Stop-RunGames {
    $rootPrefix = ([IO.Path]::GetFullPath($Root)).TrimEnd('\') + '\'
    foreach ($name in 'client.pid', 'server.pid') {
        $file = Join-Path $Root $name
        $id = 0
        if (-not (Test-Path $file) -or -not [int]::TryParse(((Get-Content $file) | Select-Object -First 1), [ref]$id) -or -not $id) { continue }
        $p = Get-Process -Id $id -ErrorAction SilentlyContinue
        $path = $null
        if ($p) { try { $path = $p.Path } catch { $path = $null } }
        if ($p -and $path -and ([IO.Path]::GetFullPath($path)).StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            Stop-Process -Id $id -Force
            Write-Host "stopped $name PID $id ($path)"
        } elseif ($p) {
            Write-Host "PID $id from $name is not ours ($path); left alone"
        }
    }
}

try {
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 5
        # Every 5 s for the whole run: the moment Steam reports a game, the run's games are stopped and run.ps1,
        # which reads the file left here, stops and fails.
        if (-not $tripped) {
            $found = @(Get-SteamRunningApps)
            if ($found.Count -gt 0) {
                $tripped = "at $(Get-Date -Format 'HH:mm:ss'): $($found -join '; ')"
                Set-Content -Path (Join-Path $out 'steam.tripped') -Value $tripped
                Write-Host "Stage8: Steam reports a game running $tripped. Stopping the run's games."
                Stop-RunGames
                $deadline = [datetime]::Now.AddMinutes(5)
            }
        }
        if (-not (Test-Path $transcript)) {
            if (((Get-Date) - $started).TotalSeconds -gt 120) {
                throw "The task did not start the run within 120 s. Is $User logged on at the desktop? schtasks /Query /TN $TaskName /V /FO LIST says: $((& schtasks /Query /TN $TaskName /V /FO LIST) -join ' ')"
            }
            continue
        }
        $lines = @(Get-Content $transcript -ErrorAction SilentlyContinue)
        if ($lines.Count -gt $shown) {
            $lines[$shown..($lines.Count - 1)] | Where-Object { $_ -match '^\[\d\d:\d\d:\d\d\]|judged|Stage8' } | Write-Host
            $shown = $lines.Count
        }
        if (Test-Path $finished) { break }
    }
    if (-not (Test-Path $finished)) { throw "No finished.txt in $out after $TimeoutMinutes minutes; the run may still be going. tools\Stage8\stop.ps1 -Out $out stops it." }
    Write-Host ''
    Get-Content (Join-Path $out 'verdict.txt') -ErrorAction SilentlyContinue | Where-Object { $_ -match 'FAIL|missing|stopped|Stage8 OK|Stage8 FAILED' } | Write-Host
    Write-Host "Verdict, logs and pictures: $out"
    Write-Host "Steam's RunningAppID read $($SteamGuard.Reads) times from here: $(if ($tripped) { "a game reported $tripped" } else { '0 every time' })"
    if ($tripped -or (Get-Content $finished) -ne 'OK') { exit 1 }
}
finally {
    if (Test-Path $finished) { & schtasks /Delete /TN $TaskName /F | Out-Null }
}
exit 0
