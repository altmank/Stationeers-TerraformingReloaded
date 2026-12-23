<#
.SYNOPSIS
  Dot-sourced by every script in tools/ that starts the game: no test launch may register with Steam.

.DESCRIPTION
  A game that registers with the machine's running Steam client marks the account as playing
  (Software\Valve\Steam\RunningAppID in the user's registry hive, the game's app id while it runs), and the
  same account cannot then play on another machine. A test launch must never do that, and none starts
  while Steam reports a game running here (someone is playing on this machine).

  Get-SteamRunningApps reads RunningAppID in the current user's hive and in every loaded user hive this
  account can read, and returns one line per non-zero value. Assert-SteamQuiet throws if there is any;
  call it before every launch and in every wait loop, and stop what the script started when it throws.
  $SteamGuard counts the reads and keeps the first one that found a game, for a script's own verdict.

.EXAMPLE
  . (Join-Path (Split-Path $PSScriptRoot) 'SteamGuard.ps1')
  Assert-SteamQuiet 'before the launch'
#>

$SteamGuard = @{ Reads = 0; Tripped = $null }

function Get-SteamRunningApps {
    # The current user's own hive is read as HKCU, not again under its SID.
    $self = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $keys = @('Registry::HKEY_CURRENT_USER\Software\Valve\Steam')
    $keys += @(Get-ChildItem 'Registry::HKEY_USERS' -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -ne $self } |
        ForEach-Object { "Registry::$($_.Name)\Software\Valve\Steam" })
    $SteamGuard.Reads++
    $found = @(foreach ($key in $keys) {
        $item = Get-ItemProperty -LiteralPath $key -Name RunningAppID -ErrorAction SilentlyContinue
        if ($item -and [int64]$item.RunningAppID -ne 0) { "$($key -replace '^Registry::', '')\RunningAppID = $($item.RunningAppID)" }
    })
    return $found
}

function Assert-SteamQuiet([string]$when) {
    $found = @(Get-SteamRunningApps)
    if ($found.Count -eq 0) { return }
    if (-not $SteamGuard.Tripped) { $SteamGuard.Tripped = "${when}: $($found -join '; ')" }
    throw "Steam reports a game running ${when}: $($found -join '; '). No test launch may register with Steam, and none runs while Steam reports a game on this machine."
}
