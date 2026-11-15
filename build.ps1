<#
.SYNOPSIS
  Build Terraforming Reloaded, check its patches against the installed game, and stage the
  Steam Workshop package.

.DESCRIPTION
  Produces .\package\ containing the About folder and the built DLL. With -Deploy, also
  copies it into the local mods folder so the in-game mod list picks it up. With -DeployOnly,
  copies the package an earlier run built and does nothing else: no build, no patch check.

  The patch check applies the real patch set to the installed Assembly-CSharp outside the
  game. A failure there means the game changed under the mod; the build stops rather than
  stage something that would load and then switch itself off.

.PARAMETER DeployOnly
  Copy the already-built .\package\ into the mods folder and do nothing else. Refuses unless the
  package was built from the commit at HEAD with the working tree as it is now (the stamp
  package.stamp, written by the staging step; run build.ps1 first). -Force does not skip that
  check. Same running-game refusal and target as -Deploy.

.PARAMETER Target
  The folder the package is copied into (default Documents\My Games\Stationeers\mods\TerraformingReloaded).
  Its contents are replaced. Both deploys take the game lock only around the remove and copy.

.PARAMETER LockHeld
  The caller already holds the game lock for its whole run (a test run that deploys inside it).
  The deploy then neither acquires nor releases it: the lock is not re-entrant.

.PARAMETER LockScript
  The game lock script (default $env:STATIONEERS_GAME_LOCK). With none found, a deploy refuses
  unless -NoLock.

.PARAMETER LockOwner
  The lock owner for a deploy: an open lane or a lead (default beta-terraformingreloaded).
  Passed to acquire and release as -Owner.

.PARAMETER LockItem
  The typed item the hold is for, item:TerraformingReloaded/<id> (no default). Empty leaves -Item
  off and the lock script warns.

.PARAMETER NoLock
  Deploy without any game lock (a machine with no lock script).

.EXAMPLE
  .\build.ps1
  .\build.ps1 -DeployOnly
#>
[CmdletBinding()]
param(
    [string]$GameDir = $env:STATIONEERS_DIR,
    [switch]$Deploy,
    [switch]$DeployOnly,
    [string]$Target = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'My Games\Stationeers\mods\TerraformingReloaded'),
    [switch]$LockHeld,
    [string]$LockScript = $env:STATIONEERS_GAME_LOCK,
    [string]$LockOwner = 'beta-terraformingreloaded',
    [string]$LockItem = '',
    [switch]$NoLock,
    [switch]$Force,
    [switch]$SkipPatchCheck,
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$package = Join-Path $root 'package'
# Beside the package, not in it (the package holds only the files the game loads): the commit and the working
# tree the package was built from, for -DeployOnly to compare against.
$stamp = Join-Path $root 'package.stamp'
$gameLock = $LockScript

function Stop-Build([string]$message) {
    Write-Host "== $message" -ForegroundColor Red
    exit 1
}

# The working tree as a hash: tracked changes against HEAD plus untracked files (build output is ignored, so a
# build leaves it unchanged).
function Get-TreeState {
    $status = (git -C $root status --porcelain=v1 --untracked-files=all) -join "`n"
    $diff = (git -C $root diff HEAD --binary) -join "`n"
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $bytes = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes("$status`n--`n$diff"))
    -join ($bytes | ForEach-Object { $_.ToString('x2') })
}

function Assert-PackageCurrent {
    $head = (git -C $root rev-parse HEAD).Trim()
    if (-not (Test-Path (Join-Path $package 'About\About.xml')) -or -not (Test-Path $stamp)) {
        Stop-Build "deploy refused: no package at $package (or no stamp $stamp): run build.ps1 first"
    }
    $built = Get-Content $stamp -Raw | ConvertFrom-Json
    if ($built.head -ne $head) {
        Stop-Build "deploy refused: package is from $($built.head), HEAD is $head`: run build.ps1 first"
    }
    if ($built.tree -ne (Get-TreeState)) {
        Stop-Build "deploy refused: the working tree has changed since the package was built at $head`: run build.ps1 first"
    }
}

function Invoke-Deploy {
    # A running game holds the old DLL and keeps running it; the owner may be playing.
    # A brand-new mod the game has never loaded is the one safe exception: pass -Force.
    if (-not $Force -and (Get-Process -Name 'rocketstation' -ErrorAction SilentlyContinue)) {
        Stop-Build 'deploy refused: Stationeers is running (close it, or -Force for a mod it has never loaded)'
    }
    if (-not (Test-Path (Join-Path $package 'About\About.xml'))) { Stop-Build "deploy failed: no package at $package" }
    $itemArgs = @{}; if ($LockItem) { $itemArgs.Item = $LockItem }  # a hashtable: an array splat would pass '-Item' as a positional string
    $takeLock = -not ($LockHeld -or $NoLock)
    if ($LockHeld) {
        Write-Host '   -LockHeld: the caller holds the game lock; not taking it again'
    }
    elseif ($NoLock) {
        Write-Host '   -NoLock: deploying without the game lock'
    }
    elseif (-not $gameLock -or -not (Test-Path $gameLock)) {
        Stop-Build "deploy refused: no game lock script ('$gameLock'): set STATIONEERS_GAME_LOCK, pass -LockScript, or -NoLock"
    }
    else {
        & $gameLock acquire -Owner $LockOwner @itemArgs -ExpectedMinutes 2 | ForEach-Object { Write-Host "   $_" }
        if ($LASTEXITCODE -ne 0) { Stop-Build 'deploy failed: could not take the game lock' }
    }
    try {
        # No backup of the old install: -DeployOnly takes only a package built from HEAD with the tree unchanged
        # (Assert-PackageCurrent), so every deployed version is a commit to rebuild.
        if (Test-Path $Target) { Remove-Item $Target -Recurse -Force }
        New-Item -ItemType Directory -Path $Target -Force | Out-Null
        Copy-Item "$package\*" $Target -Recurse
    }
    finally {
        if ($takeLock) { & $gameLock release -Owner $LockOwner | ForEach-Object { Write-Host "   $_" } }
    }
    Write-Host "== deployed to $Target" -ForegroundColor Green
    Write-Host 'Launch Stationeers; the mod appears in the in-game mods list as a local mod.'
}

if ($DeployOnly) {
    Assert-PackageCurrent
    Invoke-Deploy
    exit 0
}

# HEAD's sha as the build property that stamps InformationalVersion (P67): without it the SDK drops +<sha> once a gc
# packs the branch ref. Nothing outside a git checkout.
function Get-SourceRevisionArgs([string]$Dir) {
    $ErrorActionPreference = 'Continue'  # git's stderr (not a repository) is an answer here, not an error
    $out = @(& git -C $Dir rev-parse HEAD 2>$null)
    $sha = if ($out.Count) { "$($out[0])".Trim() } else { '' }
    if ($LASTEXITCODE -eq 0 -and "$sha" -match '^[0-9a-f]{40}$') { return "-p:SourceRevisionId=$sha" }
    return @()
}
$revisionArgs = @(Get-SourceRevisionArgs $root)

if (-not $GameDir) {
    $GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Stationeers'
}
if (-not (Test-Path (Join-Path $GameDir 'rocketstation_Data\Managed\Assembly-CSharp.dll'))) {
    throw "Stationeers not found at '$GameDir'. Pass -GameDir or set STATIONEERS_DIR."
}

# The version is written in three places and nothing else keeps them in step. A published build and a local build
# sharing a version number cannot be told apart afterwards.
$csproj = Join-Path $root 'src\TerraformingReloaded.csproj'
$plugin = Join-Path $root 'src\Plugin.cs'
$about = Join-Path $root 'About\About.xml'

$versions = [ordered]@{
    'csproj'    = ([regex]::Match((Get-Content $csproj -Raw), '<Version>([^<]+)</Version>')).Groups[1].Value
    'plugin'    = ([regex]::Match((Get-Content $plugin -Raw), 'PluginVersion\s*=\s*"([^"]+)"')).Groups[1].Value
    'About.xml' = ([regex]::Match((Get-Content $about -Raw), '<Version>([^<]+)</Version>')).Groups[1].Value
}
# @() so a single shared version stays an array; indexing a bare string yields one char.
$distinct = @($versions.Values | Sort-Object -Unique)
if ($distinct.Count -ne 1 -or [string]::IsNullOrWhiteSpace($distinct[0])) {
    $detail = ($versions.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ', '
    throw "Version mismatch: $detail. Bump all three to the same value."
}
$version = $distinct[0]

Write-Host "Building $version against $GameDir"
dotnet build $csproj -c $Configuration -p:GameDir="$GameDir" @revisionArgs --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$dll = Join-Path $root "src\bin\$Configuration\TerraformingReloaded.dll"
if (-not (Test-Path $dll)) { throw "Build produced no DLL at $dll" }

if (-not $SkipPatchCheck) {
    $check = Join-Path $root 'tools\PatchCheck\PatchCheck.csproj'
    dotnet build $check -c Release -p:GameDir="$GameDir" @revisionArgs --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Patch check failed to build.' }
    # The check loads the game's BepInEx dlls by path, and the framework refuses a dll that carries a download mark
    # (Zone.Identifier). It runs against a copy of those folders with the marks removed, with the large Managed
    # folder linked, so the install itself is never changed.
    $checkGame = Join-Path ([IO.Path]::GetTempPath()) ('trpatchcheck-' + [guid]::NewGuid().ToString('N'))
    try {
        foreach ($rel in 'BepInEx\core', 'BepInEx\plugins\StationeersLaunchPad') {
            $copy = Join-Path $checkGame $rel
            New-Item -ItemType Directory -Path $copy -Force | Out-Null
            Copy-Item (Join-Path $GameDir "$rel\*.dll") $copy
        }
        Get-ChildItem $checkGame -Recurse -File | Unblock-File
        New-Item -ItemType Directory -Path (Join-Path $checkGame 'rocketstation_Data') | Out-Null
        New-Item -ItemType Junction -Path (Join-Path $checkGame 'rocketstation_Data\Managed') -Target (Join-Path $GameDir 'rocketstation_Data\Managed') | Out-Null
        & (Join-Path $root 'tools\PatchCheck\bin\Release\PatchCheck.exe') $checkGame (Split-Path $dll)
        $checkExit = $LASTEXITCODE
    }
    finally {
        if (Test-Path $checkGame) {
            cmd /c rmdir (Join-Path $checkGame 'rocketstation_Data\Managed') 2>$null
            Remove-Item $checkGame -Recurse -Force
        }
    }
    if ($checkExit -ne 0) { throw 'Patch check failed: the game no longer matches what the mod patches. See the FAILED lines above.' }
}

if (Test-Path $stamp) { Remove-Item $stamp -Force }
if (Test-Path $package) { Remove-Item $package -Recurse -Force }
New-Item -ItemType Directory -Path $package | Out-Null
Copy-Item (Join-Path $root 'About') $package -Recurse
Copy-Item $dll $package
# Player documentation the Workshop description points at.
Copy-Item (Join-Path $root 'CURVES.md') $package
Copy-Item (Join-Path $root 'WORLDS.md') $package

# Steam rejects workshop previews over 1 MB.
$thumb = Get-Item (Join-Path $package 'About\thumb.png')
if ($thumb.Length -gt 1MB) {
    Write-Warning "About\thumb.png is $([math]::Round($thumb.Length/1MB,2)) MB. Steam caps previews at 1 MB and the game will silently fall back to a blank image."
}

@{ head = (git -C $root rev-parse HEAD).Trim(); tree = (Get-TreeState); version = $version } |
    ConvertTo-Json | Set-Content $stamp -Encoding UTF8
Write-Host "Staged $package"

if ($Deploy) { Invoke-Deploy }
