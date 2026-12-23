<#
.SYNOPSIS
  Screenshots of a comet impact, taken by the game itself in an off-screen instance.

.DESCRIPTION
  Starts Stationeers in batch mode with graphics on (no window, but cameras still render), on a
  new throwaway world named trcometshot, with this build of the mod and the TR CometShot driver.
  Comets are off in every world until 'terraform set CometsEnabled true', which the mod records in
  the world's save folder, so the world is a named one the game makes a folder for at once; the
  driver turns comets on (saving the world first if the mod still says it has not been saved) and
  the run FAILS, with 'CometShot: comets on FAIL' in the log, if they are not on when it would fire.
  A run passes only with the 'CometShot: comets on PASS' line and the driver's 'done'. The driver stands a
  camera on the ground at -Spot (a start location of the world by default), facing the world's
  centre unless -Yaw gives a bearing, waits for the terrain around it, moves the day on until the
  sun is at least -Sun high (WorldSunVector.y; 'any' leaves the time alone), runs
  'terraform comet <Comet>', and saves a PNG at each of -Times seconds after it. -Times is a
  comma-separated list, where an item may also be 'every=<s> until=<s>' with an optional
  'from=<s>', for a shot every so many seconds over a stretch (the timeout grows to cover the
  last shot). -Fov sets the camera's vertical field of view and -Back stands it that many metres
  further back along its view, for the biggest comets; both leave the camera as it is at 0. -Near
  lands the comet that many metres in front of the camera, nearer than the console lets a comet
  land beside anyone, to see a fireball from close by; with it the comet takes no range=. Like
  tools/LiveCheck, the instance uses the game's install folder as its save root, so no real save
  or mod list is read or written; what it creates there is removed after, and a settings file
  already there is put back byte for byte.

  Meant to run on a machine other than the owner's own game install.

.EXAMPLE
  .\run.ps1 -Comet '1e6 CarbonDioxide:60 Water:25 NitrousOxide:15 preview'

.EXAMPLE
  .\run.ps1 -Comet '1e9 Water preview' -Times '2,8,14,every=0.5 from=15 until=20,every=5 until=345' -Fov 90 -Back 6000

.EXAMPLE
  .\run.ps1 -Comet '1e5 CarbonDioxide preview' -Near 600 -Pitch 15 -Fov 90 -Times '16.5,18,21,26,36,56'
#>
[CmdletBinding()]
param(
    [string]$Comet = '1e6 CarbonDioxide:60 Water:25 NitrousOxide:15',
    [string]$World = 'Mars2',
    [string]$Times = '2,8,12,14,15,15.5,15.8,16.05,16.2,16.5,17,18,19.5,21,23,26,30,36,45,60,80',
    [string]$Out = (Join-Path $env:TEMP 'tr-cometshot'),
    [int]$Width = 1600,
    [int]$Height = 900,
    [double]$Pitch = -6,
    # A bearing in degrees, or 'centre' to face the middle of the world from -Spot.
    [string]$Yaw = 'centre',
    [double]$Settle = 20,
    # 'start' (the world's first start location), a start location id, or 'x,z'.
    [string]$Spot = 'start',
    [string]$Sun = '0.35',
    [double]$TerrainWait = 90,
    # Vertical field of view in degrees; 0 keeps the camera's own.
    [double]$Fov = 0,
    # Metres to stand the camera back along its view from -Spot; 0 stands it at -Spot.
    [double]$Back = 0,
    # Metres in front of the camera the comet lands, nearer than the console allows; 0 lands it where the console does.
    [double]$Near = 0,
    [string]$GameDir = $env:STATIONEERS_DIR,
    [int]$TimeoutSeconds = 420,
    # Already-built mod package (About + DLL) and driver DLL, for a machine with the game but not the SDK.
    [string]$ModPackage,
    [string]$ShotDll
)

$ErrorActionPreference = 'Stop'
# The game and the dedicated server run only inside a VM rig, never on the host machine's desktop.
if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') {
    Write-Host 'BLOCKED: CometShot\run.ps1 starts the game, and this is the host, not a VM rig. Run it in a VM rig. Game not started.'
    exit 1
}
if (-not $GameDir) { $GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Stationeers' }
$root = Split-Path (Split-Path $PSScriptRoot)
$exe = Join-Path $GameDir 'rocketstation.exe'
if (-not (Test-Path $exe)) { throw "Stationeers not found at '$GameDir'." }
if (Get-Process rocketstation -ErrorAction SilentlyContinue) { throw 'Stationeers is running. Close it first.' }
# No test launch may register with Steam: tools/SteamGuard.ps1.
# The instance runs in batch mode, where the game never starts its Steam client; this refuses to start while
# Steam reports a game here and stops the instance the moment it does.
$guard = @((Join-Path $PSScriptRoot 'SteamGuard.ps1'), (Join-Path (Split-Path $PSScriptRoot) 'SteamGuard.ps1')) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $guard) { throw 'SteamGuard.ps1 not found beside this script or in tools\.' }
. $guard
Assert-SteamQuiet 'before the launch'

# What a run creates in the game folder and removes afterwards.
$names = 'mods', 'saves', 'scripts', 'thumbnails', 'modconfig.xml', 'modrepos.xml'
$preexisting = @($names | Where-Object { Test-Path (Join-Path $GameDir $_) })
if ($preexisting.Count -gt 0) {
    throw "Already present in the game folder: $($preexisting -join ', '). A previous run was interrupted; remove them first."
}
# A settings file already there is the machine's own, and it can point SavePath at the machine's real saves
# and turn autosave on, so a long run could autosave there. For the run it is moved aside, next to itself, and
# the game makes its own defaults; afterwards the run's file is removed and the machine's is moved back.
$settingFile = Join-Path $GameDir 'setting.xml'
$settingAside = Join-Path $GameDir 'setting.xml.tr-aside'
if (Test-Path $settingAside) {
    throw "A previous run left the machine's setting.xml aside as $settingAside. Move it back to setting.xml first."
}
$settingMoved = $false

if ($ModPackage) {
    $modDll = Join-Path $ModPackage 'TerraformingReloaded.dll'
    $modAbout = Join-Path $ModPackage 'About'
    if (-not (Test-Path $modDll) -or -not (Test-Path $ShotDll)) { throw "No prebuilt DLLs at '$ModPackage' / '$ShotDll'." }
} else {
    dotnet build (Join-Path $root 'src\TerraformingReloaded.csproj') -c Release -p:GameDir="$GameDir" --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Mod build failed.' }
    dotnet build (Join-Path $PSScriptRoot 'CometShot.csproj') -c Release -p:GameDir="$GameDir" --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'CometShot build failed.' }
    $modDll = Join-Path $root 'src\bin\Release\TerraformingReloaded.dll'
    $modAbout = Join-Path $root 'About'
    $ShotDll = Join-Path $PSScriptRoot 'bin\Release\TRCometShot.dll'
}

if (Test-Path $Out) { Remove-Item (Join-Path $Out '*') -Recurse -Force }
New-Item -ItemType Directory -Path $Out -Force | Out-Null

$bepLog = Join-Path $GameDir 'BepInEx\LogOutput.log'
$unityLog = Join-Path $Out 'unity.log'
$envKeys = 'TR_COMETSHOT_ARGS', 'TR_COMETSHOT_DIR', 'TR_COMETSHOT_TIMES', 'TR_COMETSHOT_W', 'TR_COMETSHOT_H', 'TR_COMETSHOT_PITCH', 'TR_COMETSHOT_YAW', 'TR_COMETSHOT_SETTLE', 'TR_COMETSHOT_SPOT', 'TR_COMETSHOT_SUN', 'TR_COMETSHOT_TERRAIN_WAIT', 'TR_COMETSHOT_FOV', 'TR_COMETSHOT_BACK', 'TR_COMETSHOT_NEAR'

# The last shot, from the plain times and every until=, so a long recording is not cut off: the default
# timeout leaves 340 s for the world, the settling and the terrain around its last shot at 80 s.
$lastShot = 0.0
foreach ($item in ($Times -split ',')) {
    $item = $item.Trim()
    if ($item -match 'until=([0-9.]+)') { $lastShot = [math]::Max($lastShot, [double]::Parse($Matches[1], [cultureinfo]::InvariantCulture)) }
    elseif ($item -match '^[0-9.]+$') { $lastShot = [math]::Max($lastShot, [double]::Parse($item, [cultureinfo]::InvariantCulture)) }
}
$TimeoutSeconds = [int][math]::Max($TimeoutSeconds, $lastShot + 340)
$game = $null
try {
    $mods = Join-Path $GameDir 'mods'
    New-Item -ItemType Directory -Path (Join-Path $mods 'TRCometShot\About') -Force | Out-Null
    Copy-Item (Join-Path $PSScriptRoot 'About\*') (Join-Path $mods 'TRCometShot\About')
    Copy-Item $ShotDll (Join-Path $mods 'TRCometShot')
    New-Item -ItemType Directory -Path (Join-Path $mods 'TerraformingReloaded\About') -Force | Out-Null
    Copy-Item (Join-Path $modAbout '*') (Join-Path $mods 'TerraformingReloaded\About')
    Copy-Item $modDll (Join-Path $mods 'TerraformingReloaded')

    $env:TR_COMETSHOT_ARGS = $Comet
    $env:TR_COMETSHOT_DIR = $Out
    $env:TR_COMETSHOT_TIMES = $Times
    $env:TR_COMETSHOT_W = "$Width"
    $env:TR_COMETSHOT_H = "$Height"
    $env:TR_COMETSHOT_PITCH = $Pitch.ToString([cultureinfo]::InvariantCulture)
    $env:TR_COMETSHOT_YAW = $Yaw
    $env:TR_COMETSHOT_SETTLE = $Settle.ToString([cultureinfo]::InvariantCulture)
    $env:TR_COMETSHOT_SPOT = $Spot
    $env:TR_COMETSHOT_SUN = $Sun
    $env:TR_COMETSHOT_TERRAIN_WAIT = $TerrainWait.ToString([cultureinfo]::InvariantCulture)
    $env:TR_COMETSHOT_FOV = $Fov.ToString([cultureinfo]::InvariantCulture)
    $env:TR_COMETSHOT_BACK = $Back.ToString([cultureinfo]::InvariantCulture)
    $env:TR_COMETSHOT_NEAR = $Near.ToString([cultureinfo]::InvariantCulture)
    Remove-Item $bepLog -ErrorAction SilentlyContinue
    if (Test-Path $settingFile) { Move-Item $settingFile $settingAside; $settingMoved = $true }
    # A named new world, as tools/LiveCheck's comet scenarios start theirs: the game makes its save folder
    # under the run's own saves at once, which the mod needs before 'terraform set CometsEnabled true' will
    # record anything. With '-new' the world is unnamed and unsaved, the mod refuses ("This world has not
    # been saved yet"), and the console fires no comet.
    $game = Start-Process $exe -WorkingDirectory $GameDir -PassThru -ArgumentList @('-batchmode', '-screen-fullscreen', '0', '-screen-width', "$Width", '-screen-height', "$Height", '-logFile', "`"$unityLog`"", '-file', 'start', 'trcometshot', $World)
    Write-Host "Started off-screen instance, PID $($game.Id), on a new $World named trcometshot"
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 3
        Assert-SteamQuiet 'while the instance runs'
        if ($game.HasExited) { throw "The instance exited early (code $($game.ExitCode)). See $unityLog" }
        if (Test-Path (Join-Path $Out 'done.txt')) { break }
    }
    if (-not (Test-Path (Join-Path $Out 'done.txt'))) { throw "Timed out after $TimeoutSeconds s. See $bepLog" }
    Get-Content $bepLog | Where-Object { $_ -match 'CometShot|TR comet|Terraforming' } | Write-Host
    Get-ChildItem $Out -Filter *.png | ForEach-Object { Write-Host $_.FullName }
    # Pictures without a comet in them are not a render: the driver's verdict and its comets-on line are both required.
    $verdict = (Get-Content (Join-Path $Out 'done.txt') -Raw).Trim()
    if ($verdict -ne 'done') { throw "CometShot $verdict. See $bepLog" }
    if (-not (Select-String -Path $bepLog -SimpleMatch -Quiet -Pattern 'CometShot: comets on PASS')) {
        throw "CometShot FAILED: no 'CometShot: comets on PASS' line in the log, so no comet was fired. See $bepLog"
    }
    Write-Host "CometShot OK: comets on, the comet fired, every shot taken, Steam's RunningAppID 0 at all $($SteamGuard.Reads) reads"
}
finally {
    if ($game -and -not $game.HasExited) {
        Stop-Process -Id $game.Id -Force
        $game.WaitForExit(15000) | Out-Null
    }
    foreach ($key in $envKeys) { Remove-Item "Env:$key" -ErrorAction SilentlyContinue }
    if (Test-Path $bepLog) { Copy-Item $bepLog (Join-Path $Out 'LogOutput.log') -ErrorAction SilentlyContinue }
    foreach ($name in $names) {
        $path = Join-Path $GameDir $name
        if (Test-Path $path) { Remove-Item $path -Recurse -Force }
    }
    if ($settingMoved) {
        if (Test-Path $settingFile) { Remove-Item $settingFile -Force }
        Move-Item $settingAside $settingFile
    }
    elseif (Test-Path $settingFile) { Remove-Item $settingFile -Force }
}
