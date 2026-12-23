#Requires -Version 7.5
<#
.SYNOPSIS
  Live tests: run the mod in a headless throwaway Mars world and check that gas is conserved.

.DESCRIPTION
  Scenarios
    (default)  Put 100000 mol of CO2 into one outdoor cell. Tank plus outdoor cells must stay
               level while the gas spreads over thousands of cells and drains into the tank, and
               the tank must end up holding what was injected.
    -Sidecar   Per-world settings. Makes a world, then loads it and rewrites its settings file one
               shape at a time, calling the mod's own read prefix on each: a recorded ceiling of 0,
               of -5, of 99999999, of -INF, every field negative, response scales of NaN and INF, a
               half-life of 0, fields a later version would add, no file at all, a file that is not
               XML, a world with no name, a folder that moved, and a file from a version this build
               does not understand. With the config asking for a 500 kPa ceiling throughout, the
               ceiling in force has to stay off for every one of them, and the planet has to be
               where it was. Ends with a control: a ceiling set the one way it may be, by
               terraform set MaxPressureKPa, which must delete most of the planet.
    -Sessions  Several worlds in one game session, switched with the console's own file start.
               World A: change settings with terraform set (one of them must ask first, a bad value
               and an unknown key must be refused), then change the config. World B is created
               next and must start from the config. Back to A: it must still have what terraform
               set gave it, not the config. Back to B: still the config it started with.
    -RainSave  Rain on a world that ships no weather (Mimas), across a save and a load. Fills a cloud,
               lets the planet tick empty it into the air and schedule rain for real, saves, then
               loads that save in a fresh instance. The game saves no weather state on such a
               world, so the rain is expected to be gone; what must not change is the planet's gas.
    -Upgrade -OldRoot <checkout>  A world made by an earlier release, loaded by this one. Builds the
               mod in <checkout> (a git worktree of the earlier tag), makes a Mars world with it under
               a tuned config and no ceiling, saves, then sets the config's ceiling to 0.5 kPa, the
               damage case, and loads the world with this build. The world must take everything but
               the ceiling from the config, refuse the ceiling, write its own settings file, and keep
               every mole. The mod's config file is restored byte for byte afterwards.
    -SaveLoad  Same injection, then save while the gas is spread over thousands of outdoor cells,
               stop, load that save in a fresh instance. The total after the load must equal the
               total at the save. The game's loader rebuilds every saved outdoor cell by cloning
               the planet's air, which would debit the tank once per cell if the mod let it.
    -Reset     The way out of the mod. Terraform (the injection drains into the planet), then put
               every other part of the saved planet state off stock too: ice caps, clouds, both
               heat stores. Run 'terraform reset confirm', save, stop. Then load that save in a
               fresh instance WITHOUT the mod: the unmodded game must find a stock planet.
    -Dump <file>  No test. The unmodded game writes its own evaluated greenhouse and temperature
               curves, every world's starting air and volume, and per-gas constants to a JSON
               file, which tools/Balance models from.
    -Vanilla   The default scenario without the mod, as a control. Not judged: in the unmodded
               game the tank never moves and the injected gas disappears.
    -WallVent  The wall vent fix, called directly: a headless run cannot build a vent, so the driver
               hands the hook body two grids, one with a cell and one without, and checks that a cell
               is built and that tank plus cells does not move.
    -BuildOver Building into an occupied outdoor cell (D2). The driver makes two neighbouring cells,
               waits for the simulation to link them, tops the first one up so the gas at stake is
               unmistakable, and calls what a structure calls when it fills a grid. Tank plus cells
               must not move. Add -Unguarded to run it again with the mod's guard taken off, which
               must show the duplicate: that is what says the check can fail. -Vanilla is no control
               here, because unmodded the planet throws away whatever it is handed, so the defect
               costs nothing until the mod switches the planet simulation on.
    -CustomWorld  A world written here rather than shipped by the game, staged into the test mod's
               GameData folder, which is where the game loads worlds from. It has air and its own
               Temperature curve and leaves out the greenhouse and density curves, so the mod has to
               supply those two and add nothing at all while the air is as the file sets it.
               -ZeroVolume starts the same world declaring a planet of no volume, which the mod must
               refuse. Nothing of the game's is copied anywhere: the world names the terrain, sun and
               sky the game installed.
    -Weather   A cloud bucket filling while other weather is already running (D6). The driver starts
               snow, fills the liquid clouds, and checks that the bucket went back into the air and
               snow is still the running event. With -Vanilla snow must be replaced by rain instead.
               -WeatherEvent picks what is running when the bucket fills; snow is the case that
               reaches the defect, because the game's own guard only steps aside for storm and rain.
               -IceClouds fills the ice clouds instead; with -WeatherEvent Rain that is the tick
               stopping rain and starting snow, which must end with snow running (made on the main
               thread under the mod; a headless game draws no weather, so this checks the outcome).
    -Strip     The other direction: planet air taken OUT through outdoor cells, which is what a
               player with vents does and what the injection scenario does not cover. A headless run
               cannot build a vent, so the driver does what an inward ActiveVent does (clone the
               outdoor cell at its own grid, remove gas from it) at -StripCells grids every tick for
               -StripTicks ticks, and discards what it takes. Not judged as a conservation test: it
               reports what share of the planet outdoor cells hold while air is leaving, which is the
               number the storm rule's measure turns on. -StripPerCell caps what one draw point may
               take in a tick; the default takes everything above -StripFloor, which is the fastest a
               cell can be emptied and still be there next tick. The floor stands in for the vent
               itself: a cell with a structure on it is kept instantiated, and a cell taken to zero
               without one is cleaned up and its draw point goes dead.
    -WalkCost  Times a walk over every atmosphere from the planet tick, where a per-tick measure of
               the planet's air would sit, and prints microseconds against the cell count. Add it to
               the default scenario (which sweeps from 1 cell to about 4,300 and back) or to -Strip.
    -Space     Gas released in space (SpaceDeletesGas). With the world's setting on, then off, the
               driver fills a cell at 1,001 m and removes it outright, then fills another and leaves
               it to spread and drain. The planet side is the tank, its reservoirs and every cell
               below the line. On: the planet side must not move, and every mole that leaves space
               must be in the mod's lost-to-space total. Off: the total must not move, and every mole
               that leaves space must reach the planet. Both drains must fall under half. Last,
               with the setting on again, terraform reset confirm must leave the total at exactly 0
               and the setting on.
    -Rockets   Rocket engines burn completely (RocketsBurnCompletely). A new world must start with the
               setting on and the rule installed. With it on, then off, the game's own combustion burns
               a free engine chamber at the rate the mod hands an engine: a 2:1 and a 68 % methane and
               oxygen premix must leave no oxygen on and exactly the shipped 4 % off, and hydrazine none
               on and 4 % off. Every engine prefab's rated thrust, worked out through the rewritten burn,
               must be 2 to 6 % higher on, and exactly the figure from load off; both are put back.
    -PlanetBurn  The planet's air burns (PlanetAirBurns, docs/PLANET-COMBUSTION.md Appendix H). A
               block of 20 outdoor cells beside open ground stands in for a base's outdoor air; every
               reading is taken inside the mod's own fire upkeep, one line a tick. Five cases, on
               Vulcan2 unless said, the planet-side amounts scaled to the planet's size:
                 1  5,000 mol of oxygen into a leak cell 280 m away, by day. The planet must light by
                    heat, burn at the game's share, hold the oxidisers back, and never hand the block
                    a held gas; off is the control, where the block must be handed oxygen and burn.
                 2  1,000 mol each of oxygen and nitrous oxide into the planet: both held back, and
                    tank plus outdoor cells move by Appendix C's row to 0.5 %.
                 3  With the switch off, 50,000 mol of oxygen into the planet until the block holds
                    its share, then on by day: the first flash, then nothing more handed out.
                 4  Mars2 with 1,000 mol of methane, and a separate cell set on fire beside open
                    ground: the planet lights by spark only, goes out within 2 ticks of that fire,
                    and its heat stays under 6 K.
                 5  The leak of case 1 at night: the leak's cells must not burn unsparked, the planet
                    burns what drains, and the block is never handed oxidiser.
               -BurnCase n runs one case and -BurnOff runs it with the switch off; without
               -BurnCase every case runs, with controls for 1, 2, 4 and 5. -BurnTicks caps a run
               (default 4,800 after the release); a run ends early once the fire has been out for
               240 ticks, or after 1,200 ticks with the switch off.
    -CometFlight  A comet as a map object, flying by the rocket rule (docs/COMET-ROCKETS.md, stage 3).
               Two instances of one world. The first discovers a real site with the game's own discovery,
               makes three comets there with terraform comet make, checks that the game's own removal
               leaves the site a comet holds on the map and removes a site with none, and sends all three
               to Entry: A, with a quarter more fuel than its route needs, must arrive when the rule says
               and when a flight stepped as the game steps a rocket says; B, with half of what A needs,
               must stop at the rule's share of the route and still be there 30 s later. With the third,
               C, partway, the world is saved. The second instance loads it: A must be parked at Entry
               with the fuel it had, B stranded where it was, and C must fly on from exactly where it was
               saved and arrive when the rule says. The mod's own line for each comet at the save and at
               the load are compared here, field by field.
    -CometActions  The rocket actions that make and send a comet (docs/COMET-ROCKETS.md, stage 4), run by
               a real rocket spawned from the game's own prefabs (engine mount, miner with a Basic drill
               head, Medium gas fuel tank, Large payload bay with a Payload Delivery Container holding two
               Pumped Gas engine kits). Three instances of one world. The first discovers real sites and
               runs Cut at an ice site (the comet's moles against the rule from the site's own figures,
               the site's depletion against the game's own), Rig by Deploy (two kits, two engines), Burn on
               a comet of methane and oxygen at a second site, Cut at a mineral site, then Fuel, every tick
               judged against the rule from the tank's own gas, and saves while Fuel runs. The second loads
               it: the rocket must be back in Fuel where its comet waits, Fuel must go on by the rule, and
               Launch must send the comet to arrive when the rule says. The mod's own line for each comet at
               the save and the load are compared here. The third loads the same save with the mod removed:
               it must load, with the rocket there and idle.
    -CometSky  The comet parked at Entry in the game's sky (docs/COMET-ROCKETS.md, stage 5). Three
               instances of one world. The first parks a small comet at Entry from a real site, spawns from
               the game's prefabs a launch pad, a Large Satellite Dish at 7,500 W and a Ground Telescope
               facing north, and judges: the comet in the game's lists of bodies with the rule's orbit and
               seen where the rule puts it; the rule's frame putting the Sun where the game's sky does; the
               dish pointed at the comet by its own angles holding the link, and the Map motherboard's icon
               the sky rule's point under the comet around the pad nearest the dish; and the telescope, aimed
               by its own logic values at the rule's bearing, locked onto the comet within 2 degrees and
               reading back the rule's orbit. Before that, turned 30 degrees off the comet, the telescope
               must read its bearing and its angle from straight up to 5 degrees (Orientation, SolarAngle),
               and, turned to those each frame as a chip would, lock onto it and keep the lock for 20 s
               while the comet moves, the sighting reading on while locked. Then it saves and prints the comet's direction at a clock time
               30 s later. The second loads it: the comet back in the sky with the same elements, the same
               direction at the same clock time (compared here), the telescope locked again, and a storm
               blanking its orbit readings while it keeps the lock, and the sighting NaN with the telescope
               turned off the comet in the storm. The third loads the same save with the
               mod removed: it must load, the telescope there and no comet in the sky.
    -CometLand  Comets brought down from Entry (docs/COMET-ROCKETS.md, stage 6, and "Landing on and off the
               map"), each by terraform comet down once it is up in the sky, which stands for a dish at the
               world's origin committing it and throwing it; -CometFireControl proves the burn itself. A launch
               pad, a rocket at Entry with a Rocket Celestial Tracker, and a Ground Telescope. Three instances
               of one world. The first parks five comets from a real site; a throw the last one's fuel cannot
               give is refused; then four come down, one at a time: A committed and not thrown, landing at the
               point under it laid on the map from the origin; B a mineral comet thrown 60 m/s south-east; C
               thrown 140 m/s west, past the map's edge into the band, where its zone pass must hit nothing;
               each landing where the rule puts its burn, 50 m from where it committed for every m/s thrown,
               on the fuel the rocket rule says, leaving the map at once and the sky at the game tick's
               main-thread moment with the tracker on it set back, giving the planet each gas's arriving moles
               exactly (B taking the rule's moles in the planet's own proportions), stored heat in kelvin
               unchanged; D, thrown 20 m/s north, is saved 8 s into its fall with E still parked. Every burn
               must warn with the fall's seconds and where it lands. The second loads it: D must fall on and
               land at the clock time it was saved to, its event made again, warned again, its gas in once. The
               third loads the same save with the mod removed: it must load, the rocket there and idle, no
               comet in the sky.
    -CometFireControl  Comets brought down from the ground by a Satellite dish (docs/COMET-ROCKETS.md, "Ground
               fire control" and "Landing on and off the map"). A launch pad and a Small Satellite Dish at its
               full 200 W against the default CometLinkWatts of 180 W, held on and powered and pointed by its
               own angles; every burn pushes on the compass bearing straight back along the comet's track
               until it is committed, and all through it the dish's TargetX and TargetZ must be the Map
               motherboard's icon for its link. Three instances of one world. The first parks seven comets
               from a real site and, each time one suits the case: pointed 15 degrees off, no link, the dish's
               own Ratio and TargetX NaN; 4.5 degrees off the link, 5.5 off none; pointed at it, the link, its
               readouts and the Map motherboard's point under it laid on the map from the dish, read out as
               TargetX and TargetZ; unpowered, no link; Throttle 100
               while off it, no burn and no fuel spent; A, committed and thrown on for 3 s, landing where the
               rule puts the commitment point and 50 m for every m/s thrown along the bearing, the icon in its
               last frame the rule's for a burn ending then; B, the dish turned away 1.5 s into a throw planned
               for 4, landing on the same line, short; C, Throttle 0 at Progress 0.3, parked with the rule's
               fuel left; H, committed as it sets a few degrees up, starting down near the map's edge; O,
               committed at the highest point of the highest pass to come, starting down nearest the dish; E,
               committed and thrown outward past the map's edge, landing in the band with nothing hit; D saved
               2 s into its throw. The second loads it: the burn back on the clock as the mod saved it (the two
               lines compared here), committed where it was, the dish's order kept, carried on 1 s to land where
               the rule puts it. The third loads the same save with the mod removed: it must load, the dish
               there and no comet in the sky.
    -CometZones  What an impact does near where it lands (docs/COMET-ROCKETS.md, "Near the impact", stage 7).
               Two instances of one world. The first calls and calls off four console comets from the world's
               origin: 100,000 mol with range=300 must land at its safe distance, the falling rocks' reach;
               one with range= past where its fireball is seen at the distance it is seen to; a preview of
               1e7 with range=500 at 500 m; a preview of 1e9, too big to be both safe and seen, at its safe
               distance, each reply saying so. It sets the cap on rocks that hit to 4, sends a console
               comet of a million moles halfway between its safe distance and its sight and, while it falls, builds real structures from
               the game's prefabs on a line out from where it lands: a Reinforced Wall, an Airlock and a solar
               panel in ground zero; a Reinforced Composite Window, a Composite Window, a solar panel and a
               frame in the fireball, and an Airlock the wave leaves standing there; eight frames at the inner
               edge of the falling rocks; Composite Walls, an Iron Wall, a Manual Hatch, a Composite Window and
               a frame where the wave is 400 and 220 kPa; windows where it is 180 and 120 kPa; a solar panel
               beyond. Each end state is judged against the table: destroyed in ground zero whatever its limit,
               burned by the stated amount in the fireball, broken or creaking or holding by its own limit, a
               rock's damage only where a rock came down, the rocks the rule's for the places the pass found and
               the cap taken by the nearest, and one pass over every structure in the world. Then a comet
               made at a site and brought down from Entry by terraform comet down once it is well up in the
               sky, committed from the origin and thrown from the point under it to a target south-east, where
               it must land, the same line built out from there and judged the same way, and the world
               saved. The second loads it: every
               structure's state must be what it was at the save.
    -CometDebug  The console verbs for staging a comet situation by hand (docs/COMET-ROCKETS.md, "Staging a
               situation in a game"), each run through the mod's console command. Two instances of one
               world. The first runs terraform comet discover for an ice site, a mineral site and either,
               each one new site of that kind under a charted node; spawns a rocket from the game's prefabs
               in space at Entry and one on the ground, which terraform comet rocket lists; moves the one in
               space to the ice site and back to Entry, each time left with every field the game's own
               arrival sets as the game sets it, and then lets the game itself fly it back to the ice site
               by its own rocket instantmove, which must leave the same; the rocket on the ground is refused;
               fill puts the game's refuel figure of 2:1 premix in its tank and a second fill adds nothing;
               terraform comet arrive parks a comet at Entry with the rule's fuel left and in the sky with
               the rule's orbit, the same as one that arrives by itself; a comet short of fuel is refused,
               and stopped with strand where the rule says; the rocket log has one arrival a trip; then the
               rocket goes to the mineral site and the world is saved. The second loads it: the rocket at
               the same node, idle, both comets parked with the same fuel and back in the sky, the stranded
               one at the same share, every comet the mod saved read back the same, and one Cut cycle by the
               moved rocket at the mineral site, by the rule.
    -MenuPressure  The mix the new-game menu builds to describe a world must be the shipped planet,
               not the resized one it is playing.
    -Schedule  The two storm rules (docs/STORMS.md). Nothing else can reach them: -Storm and -Weather
               force an event on through a call that never asks the scheduler, and waiting cannot work
               because scheduling needs a world-start cooldown measured in days. So the driver clears
               the game's own cooldowns and runs the two lines WeatherManager.ManagerUpdate runs, from
               the main thread, then reads back whether an event was set. Eighteen cases: the world as
               shipped, a stripped planet, a stripped planet whose storm happens in orbit, a world with
               one of each, a world that ships no air at all, an air inside all five mild bounds, that
               air with the mild rule off, each of the five bounds moved past the measured value on its
               own, the toxin bound broken by adding hydrazine (which has no greenhouse curve, so it
               moves the toxins and nothing else), the same air judged in its warmest and its coldest
               season, and a solar storm with the setting that stops one off and then on.
    -Orbit <degrees> -OrbitTick <n>  Moves the season, at that tick, by that many degrees of the
               world's own orbit; 360 is a year. Writing the simulation time alone does nothing, so
               this goes through OrbitalSimulation.SetSimulationTime, the public way into SetAllBodies,
               which is what recomputes the distances the solar percent derives from. For -Observe and
               the default scenario; -Schedule walks the year itself.
    -Rescale   'terraform size <share> confirm' on the planet being played, with the ice caps, the
               clouds and both heat stores loaded first. Run from the main thread while the planet
               ticks on its own, which is how a console command reaches it. The air per outdoor cell,
               the pressure and both heat offsets in kelvin must not move, while the volume, the
               moles, the cells and the reservoir contents all move by the same factor; then forty
               more rescales from the main thread with nothing held, to give a rescale that did not
               take the tank lock a chance to tear a tick in half. -RescaleBy is how many times its
               present size to ask for (default 2.5), measured off the planet itself so the share
               asked for is never the share it already is. -RescaleTo asks for an absolute share.

  -Storm <id> -StormTick <n> force a weather event on at tick n during -Observe or -Model, because
  the game only schedules one after a cooldown of days. Ids are in the game's weather data:
  MarsDustStorm, EuropaSnowStorm, VulcanAshStorm, VulcanFireStorm, VenusStorm, Rain, Snow,
  SolarStorm, VulcanSolarStorm.

  A headless instance uses the game's install folder as its save root, not Documents\My Games,
  so no real save, mod list or setting is read or written. Everything this script creates there
  is removed at the end, and it refuses to start if any of it already exists.

  Things learned the hard way, all checked here rather than assumed:
    - LaunchPad lists <game>\mods before the game creates that folder, so it must exist first.
    - With -logFile, plugin output goes to BepInEx\LogOutput.log, not the Unity log, and a line
      written with UnityEngine's Debug.Log only to the Unity log.
    - A headless world pauses itself until a player acts; the driver unpauses it.
    - Launch arguments that change settings are overwritten when the settings file loads.
    - The instance opens a LAN host on port 27016 for as long as it runs.
    - Samples must be taken on the simulation thread. Off it, a mole reports a quantity cached
      at the start of the tick, so totals read from Update swing by thousands of moles that are
      not there. The game's own save reads that same cache; see Guards.SavePrefix.

  Close Stationeers first: the script refuses to run beside another instance.

  -Clean removes what a previous run left in the game folder and does nothing else. A run that is
  interrupted never reaches its own cleanup, and every run after it refuses to start; this is the way
  back. It removes only the names this script creates, and only from the game folder.

.EXAMPLE
  .\tools\LiveCheck\run.ps1
  .\tools\LiveCheck\run.ps1 -SaveLoad
#>
[CmdletBinding()]
param(
    [string]$GameDir = $env:STATIONEERS_DIR,
    [switch]$Vanilla,
    [switch]$SaveLoad,
    [switch]$Sidecar,
    [switch]$Sessions,
    [switch]$RainSave,
    [switch]$Upgrade,
    [switch]$Control,
    [double]$UpgradeCeiling = 0.5,
    [string]$OldRoot = '',
    [switch]$Reset,
    [string]$Dump,
    [switch]$Observe,
    [switch]$Model,
    [switch]$WallVent,
    [switch]$MenuPressure,
    [switch]$Space,
    [switch]$Rockets,
    [switch]$PlanetBurn,
    [switch]$CometFlight,
    [switch]$CometActions,
    [switch]$CometSky,
    [switch]$CometLand,
    [switch]$CometZones,
    [switch]$CometDebug,
    [switch]$CometFireControl,
    [int]$BurnCase = 0,
    [switch]$BurnOff,
    [int]$BurnTicks = 4800,
    [switch]$Rescale,
    [switch]$BuildOver,
    [switch]$Unguarded,
    [switch]$CustomWorld,
    [switch]$ZeroVolume,
    [switch]$Weather,
    [switch]$Schedule,
    [double]$Orbit = 0,
    [int]$OrbitTick = 0,
    [switch]$Strip,
    [int]$StripTicks = 150,
    [int]$StripCells = 100,
    [double]$StripPerCell = 0,
    [double]$StripFloor = 0,
    [double]$StripShare = 0,
    [switch]$WalkCost,
    [string]$WeatherEvent = 'Snow',
    [switch]$IceClouds,
    [double]$RescaleTo = 0,
    [double]$RescaleBy = 2.5,
    [string]$Storm = '',
    [int]$StormTick = 0,
    [double]$HeatK = 0,
    [double]$Tolerance = 0.5,
    [string]$World = 'Mars2',
    [double]$DaySpeed = 10,
    [int]$Ticks = 260,
    [string]$SetAir = '',
    [string]$SetAir2 = '',
    [int]$SetAir2Tick = 0,
    [switch]$Keep,
    [switch]$Clean,
    # Run on the dedicated test server's own install (its BepInEx, its data folder) instead of the game's.
    [switch]$TestServer,
    [string]$TestServerRoot = $env:TR_TEST_SERVER,   # the dedicated test server's folder
    [int]$TimeoutSeconds = 360     # raised automatically for long -Observe runs
)

$ErrorActionPreference = 'Stop'
# The game and the dedicated server run only inside a VM rig, never on the host machine's desktop.
if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') {
    Write-Host 'BLOCKED: LiveCheck\run.ps1 starts the game, and this is the host, not a VM rig. Run it in a VM rig. Game not started.'
    exit 1
}
if (-not $GameDir) { $GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Stationeers' }
$root = Split-Path (Split-Path $PSScriptRoot)
$exe = Join-Path $GameDir 'rocketstation.exe'
if (-not (Test-Path $exe)) { throw "Stationeers not found at '$GameDir'." }
if (Get-Process rocketstation -ErrorAction SilentlyContinue) { throw 'Stationeers is running. Close it first.' }
# No test launch may register with Steam (tools/SteamGuard.ps1). Every instance here runs in batch mode, where the
# game never starts its Steam client; this refuses to start while Steam reports a game here and stops the
# instance the moment it does.
. (Join-Path (Split-Path $PSScriptRoot) 'SteamGuard.ps1')
if (-not $Clean) { Assert-SteamQuiet 'before the run' }
# The game's install is only read (to compile against); with -TestServer every launch, file and save is
# the test server's. $runDir is where the instance runs and logs; $saveDir where its saves land.
$runDir = $GameDir
$saveDir = Join-Path $GameDir 'saves'
if ($TestServer) {
    if (-not $TestServerRoot -or -not (Test-Path $TestServerRoot)) { throw "-TestServer needs the test server's folder: pass -TestServerRoot or set TR_TEST_SERVER (now '$TestServerRoot')." }
    $runDir = Join-Path $TestServerRoot 'server'
    $saveDir = Join-Path $TestServerRoot 'data\saves'
    $exe = Join-Path $runDir 'rocketstation_DedicatedServer.exe'
    if (-not (Test-Path $exe)) { throw "No test server at '$runDir'." }
    if (Get-Process rocketstation_DedicatedServer -ErrorAction SilentlyContinue) { throw 'The test server is already running: one user at a time.' }
    if (Test-Path (Join-Path $TestServerRoot 'test.lock.busy')) { throw 'The test server is marked busy (test.lock.busy).' }
}
if (@(($Vanilla -and -not ($Observe -or $Model -or $BuildOver -or $Weather)), $SaveLoad, $Sidecar, $Sessions, $RainSave, $Upgrade, $Reset, [bool]$Dump, $WallVent, $MenuPressure, $Rescale, $BuildOver, $Weather, $Schedule, $CustomWorld, $Strip, $Space, $Rockets, $PlanetBurn, $CometFlight, $CometActions, $CometSky, $CometLand, $CometZones, $CometDebug, $CometFireControl | Where-Object { $_ }).Count -gt 1) { throw 'Pick one of -Vanilla, -SaveLoad, -Sidecar, -Sessions, -RainSave, -Upgrade, -Reset, -Dump, -WallVent, -MenuPressure, -Rescale, -BuildOver, -Weather, -Schedule, -CustomWorld, -Strip, -Space, -Rockets, -PlanetBurn, -CometFlight, -CometActions, -CometSky, -CometLand, -CometZones, -CometDebug and -CometFireControl.' }
if ($CometFlight -and $Vanilla) { throw 'Without the mod there are no comets on the space map.' }
if ($CometActions -and $Vanilla) { throw '-CometActions loads its own save without the mod as its third instance.' }
if ($CometSky -and $Vanilla) { throw '-CometSky loads its own save without the mod as its third instance.' }
if ($CometLand -and $Vanilla) { throw '-CometLand loads its own save without the mod as its third instance.' }
if ($CometZones -and $Vanilla) { throw 'Without the mod an impact does nothing near where it lands.' }
if ($CometDebug -and $Vanilla) { throw 'Without the mod there are no staging verbs.' }
if ($CometFireControl -and $Vanilla) { throw '-CometFireControl loads its own save without the mod as its third instance.' }
if ($PlanetBurn -and $Vanilla) { throw 'Without the mod the planet never burns, which is what -BurnOff checks with the mod loaded.' }
if (($BurnCase -lt 0) -or ($BurnCase -gt 5)) { throw '-BurnCase is 1 to 5, or 0 for every case.' }
if (($BurnCase -ne 0 -or $BurnOff) -and -not $PlanetBurn) { throw '-BurnCase and -BurnOff only apply to -PlanetBurn.' }
if ($Rockets -and $Vanilla) { throw 'Without the mod engines burn as shipped, so there is nothing to judge.' }
if ($Space -and $Vanilla) { throw 'Without the mod gas released in space is never handed to the planet, so there is nothing to judge.' }
if ($Upgrade -and -not (Test-Path (Join-Path $OldRoot 'src\TerraformingReloaded.csproj'))) { throw '-Upgrade needs -OldRoot, a checkout of the earlier release (git worktree add <dir> v0.9.1).' }
if (($Orbit -ne 0) -and ($OrbitTick -le 0)) { throw '-Orbit needs -OrbitTick, the tick to move the season at.' }
if (($OrbitTick -gt 0) -and ($Orbit -eq 0)) { throw '-OrbitTick needs -Orbit, how many degrees of the world orbit to move; 360 is a year.' }
if ($Schedule -and ($Orbit -ne 0)) { throw '-Schedule walks the whole year itself and picks the two seasons it judges; -Orbit is for the other scenarios.' }
if ($Schedule -and $Vanilla) { throw 'Without the mod there are no storm rules to judge.' }
if (($StripTicks -le 0) -or ($StripCells -le 0)) { throw '-StripTicks and -StripCells are how many ticks to draw for and how many draw points to draw from; both must be positive.' }
if ($StripPerCell -lt 0) { throw '-StripPerCell is how many moles one draw point may take in a tick; 0 means take everything.' }
if (($StripShare -lt 0) -or ($StripShare -gt 1)) { throw '-StripShare is the share of what a cell holds that one draw takes, between 0 and 1; 0 leaves the driver default.' }
if ($Rescale -and -not (($RescaleTo -gt 0) -or ($RescaleBy -gt 0))) { throw 'Give -RescaleBy, how many times its present size the planet should end up, or -RescaleTo, an absolute share of the shipped planet.' }
if ($Rescale -and ($RescaleTo -le 0) -and ([math]::Abs($RescaleBy - 1) -lt 1e-9)) { throw '-RescaleBy 1 is not a rescale.' }
if ($Storm -and -not ($Observe -or $Model)) { throw '-Storm only applies to -Observe and -Model.' }
if ($Unguarded -and -not $BuildOver) { throw '-Unguarded only applies to -BuildOver.' }
if ($Unguarded -and $Vanilla) { throw 'There is no guard to take off without the mod.' }
if ($ZeroVolume -and -not $CustomWorld) { throw '-ZeroVolume only applies to -CustomWorld.' }
if ($CustomWorld -and $Vanilla) { throw 'Without the mod there is nothing to say about a custom world.' }
if ($Storm -and $StormTick -le 0) { throw '-Storm needs -StormTick, the tick to force the event on at.' }

# Only what a run creates is removed afterwards.
$names = 'mods', 'saves', 'scripts', 'thumbnails', 'modconfig.xml', 'modrepos.xml'
# A settings file already there is the machine's own, and it can point SavePath at the machine's real saves
# (bt's does) and turn autosave on. So for the run it is moved aside, next to itself, and the game makes its
# own defaults, which save under the game folder. Afterwards the run's file is removed and the machine's is
# moved back. An interrupted run leaves the aside file; -Clean moves it back.
$settingFile = Join-Path $GameDir 'setting.xml'
$settingAside = Join-Path $GameDir 'setting.xml.tr-aside'

if ($Clean) {
    # A run that is interrupted never reaches its own cleanup, and every run after it then refuses to
    # start. This is that cleanup on its own: the same names, the same folder, nothing else.
    $left = @($names | Where-Object { Test-Path (Join-Path $GameDir $_) })
    if (Test-Path $settingAside) {
        if (Test-Path $settingFile) { Remove-Item $settingFile -Force }
        Move-Item $settingAside $settingFile
        Write-Host "Moved the machine's own setting.xml back into ${GameDir}."
    }
    if ($left.Count -eq 0) {
        Write-Host "Nothing from a previous run is left in ${GameDir}."
        return
    }
    foreach ($name in $left) { Remove-Item (Join-Path $GameDir $name) -Recurse -Force }
    Write-Host "Removed from ${GameDir}: $($left -join ', ')"
    return
}

dotnet build (Join-Path $root 'src\TerraformingReloaded.csproj') -c Release -p:GameDir="$GameDir" --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Mod build failed.' }
dotnet build (Join-Path $PSScriptRoot 'LiveCheck.csproj') -c Release -p:GameDir="$GameDir" --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'LiveCheck build failed.' }

$preexisting = if ($TestServer) { @() } else { @($names | Where-Object { Test-Path (Join-Path $GameDir $_) }) }
if ($preexisting.Count -gt 0) {
    throw "Already present in the game folder: $($preexisting -join ', '). A headless run would mix with them; move them aside first."
}
if (-not $TestServer -and (Test-Path $settingAside)) {
    throw "A previous run left the machine's setting.xml aside as $settingAside. Run with -Clean to move it back first."
}
$settingMoved = $false
if (-not $TestServer -and (Test-Path $settingFile)) {
    Move-Item $settingFile $settingAside
    $settingMoved = $true
}

$bepLog = Join-Path $runDir 'BepInEx\LogOutput.log'
$curvesFile = Join-Path $runDir 'BepInEx\config\TerraformingReloaded.curves.xml'
$curvesExisted = Test-Path $curvesFile
# The mod's config is the player's real one, shared with normal play, and a run that moves a setting
# the way the config editor does (-Sessions) makes BepInEx save it. Byte for byte back at the end.
$configFile = Join-Path $runDir 'BepInEx\config\xceled.stationeers.terraformingreloaded.cfg'
$configSaved = $null
if (Test-Path $configFile) { $configSaved = [System.IO.File]::ReadAllBytes($configFile) }
$unityLog = Join-Path $env:TEMP 'tr-livecheck-unity.log'
$script:game = $null
$savesBefore = $null
# Every variable the driver reads, cleared before each launch and again at the end, so one scenario
# cannot inherit another's settings.
$envKeys = @(
    'TR_LIVECHECK_INJECT', 'TR_LIVECHECK_SAVE_AFTER_TICKS', 'TR_LIVECHECK_RESET', 'TR_LIVECHECK_DUMP',
    'TR_LIVECHECK_OBSERVE', 'TR_LIVECHECK_DAYSPEED', 'TR_LIVECHECK_SETAIR', 'TR_LIVECHECK_HEATK',
    'TR_LIVECHECK_SETAIR2', 'TR_LIVECHECK_SETAIR2_TICK', 'TR_LIVECHECK_STORM', 'TR_LIVECHECK_STORM_TICK',
    'TR_LIVECHECK_WALLVENT_TICK', 'TR_LIVECHECK_MENUMIX', 'TR_LIVECHECK_RESCALE', 'TR_LIVECHECK_RESCALE_BY',
    'TR_LIVECHECK_RESCALE_TICK', 'TR_LIVECHECK_BUILDOVER_TICK', 'TR_LIVECHECK_BUILDOVER_UNGUARD',
    'TR_LIVECHECK_WEATHER_TICK', 'TR_LIVECHECK_WEATHER_EVENT', 'TR_LIVECHECK_STATUS_TICK',
    'TR_LIVECHECK_STRIP_TICK', 'TR_LIVECHECK_STRIP_TICKS', 'TR_LIVECHECK_STRIP_CELLS',
    'TR_LIVECHECK_STRIP_PER_CELL', 'TR_LIVECHECK_STRIP_FLOOR', 'TR_LIVECHECK_STRIP_SHARE',
    'TR_LIVECHECK_WALKCOST', 'TR_LIVECHECK_SIDECAR_TICK',
    'TR_LIVECHECK_STORMS_TICK', 'TR_LIVECHECK_SPACE_TICK', 'TR_LIVECHECK_ROCKETS_TICK', 'TR_LIVECHECK_BURN_CASE', 'TR_LIVECHECK_BURN_SWITCH', 'TR_LIVECHECK_BURN_TICK', 'TR_LIVECHECK_BURN_TICKS', 'TR_LIVECHECK_ORBIT', 'TR_LIVECHECK_ORBIT_TICK', 'TR_LIVECHECK_SESSIONS', 'TR_LIVECHECK_RAINSAVE', 'TR_LIVECHECK_UPGRADE',
    'TR_LIVECHECK_COMETFLIGHT', 'TR_LIVECHECK_COMETFLIGHT_MADE', 'TR_LIVECHECK_COMETACTIONS', 'TR_LIVECHECK_COMETACTIONS_ROCKET',
    'TR_LIVECHECK_COMETSKY', 'TR_LIVECHECK_COMETSKY_COMET', 'TR_LIVECHECK_COMETSKY_AT', 'TR_LIVECHECK_COMETSKY_TELESCOPE',
    'TR_LIVECHECK_COMETLAND', 'TR_LIVECHECK_COMETLAND_FALLING', 'TR_LIVECHECK_COMETLAND_PARKED', 'TR_LIVECHECK_COMETLAND_IMPACT', 'TR_LIVECHECK_COMETLAND_TELESCOPE',
    'TR_LIVECHECK_COMETLAND_ROCKET', 'TR_LIVECHECK_COMETZONES', 'TR_LIVECHECK_COMETZONES_IDS',
    'TR_LIVECHECK_COMETFIRE', 'TR_LIVECHECK_COMETFIRE_COMET', 'TR_LIVECHECK_COMETFIRE_DISH', 'TR_LIVECHECK_COMETFIRE_FUEL', 'TR_LIVECHECK_COMETFIRE_ORIENTATION',
    'TR_LIVECHECK_COMETDEBUG', 'TR_LIVECHECK_COMETDEBUG_ROCKET', 'TR_LIVECHECK_COMETDEBUG_AT', 'TR_LIVECHECK_COMETDEBUG_PARKED',
    'TR_LIVECHECK_COMETDEBUG_STRANDED', 'TR_LIVECHECK_COMETDEBUG_SHARE', 'TR_LIVECHECK_COMETDEBUG_STOPPED', 'TR_LIVECHECK_COMETDEBUG_FLOWN')

function Stop-Game {
    if ($script:game -and -not $script:game.HasExited) {
        Stop-Process -Id $script:game.Id -Force
        $script:game.WaitForExit(15000) | Out-Null
    }
    $script:game = $null
}

# Starts an instance and returns the log once $until is true of it, or throws at the timeout.
function Invoke-Game([string[]]$arguments, [hashtable]$environment, [scriptblock]$until, [string]$what) {
    Remove-Item $bepLog, $unityLog -ErrorAction SilentlyContinue
    foreach ($key in $envKeys) { Remove-Item "Env:$key" -ErrorAction SilentlyContinue }
    foreach ($key in $environment.Keys) { Set-Item "Env:$key" $environment[$key] }
    # A dedicated server starts a world in the difficulty it is told; the game's own -new takes the default.
    if ($TestServer -and $arguments[0] -eq '-new' -and $arguments.Count -eq 2) { $arguments = $arguments + @('Creative') }
    Assert-SteamQuiet "before the instance for $what"
    $script:game = Start-Process $exe -WorkingDirectory $runDir -PassThru -ArgumentList (@('-batchmode', '-nographics', '-logFile', "`"$unityLog`"") + $arguments)
    Write-Host "Started headless instance, PID $($script:game.Id): waiting for $what"
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 3
        try { Assert-SteamQuiet "while the instance runs ($what)" } catch { Stop-Game; throw }
        if ($script:game.HasExited) { throw "The instance exited early (code $($script:game.ExitCode)). See $unityLog" }
        # The test server's policy: it never runs beside the owner's game.
        if ($TestServer -and (Get-Process rocketstation -ErrorAction SilentlyContinue)) { Stop-Game; throw "The owner's game started: the test server was stopped." }
        if (Test-Path $bepLog) {
            $log = @(Get-Content $bepLog)
            if (& $until $log) { return $log }
        }
    }
    throw "Timed out after $TimeoutSeconds s waiting for $what. See $bepLog"
}

function Get-Rows($log) {
    foreach ($line in $log) {
        if ($line -match 'LiveCheck: tick\s+(\d+) \| tank ([\d.]+) \| tank CO2 ([\d.]+) \| outdoor cells\s+(\d+) holding ([\d.]+) \| cell CO2 ([\d.]+) \| SUM ([\d.]+)') {
            [pscustomobject]@{ Tick = [int]$Matches[1]; Tank = [double]$Matches[2]; Co2 = [double]$Matches[3]; Cells = [int]$Matches[4]
                Held = [double]$Matches[5]; CellCo2 = [double]$Matches[6]; Sum = [double]$Matches[7] }
        }
    }
}

# One side of a rescale: everything the command may move and everything it may not.
function Get-Rescale($log, $which) {
    $lines = @($log -match "LiveCheck: rescale $which ")
    if ($lines.Count -eq 0) { throw "LiveCheck FAILED: the driver logged no '$which' figures for the rescale." }
    $pattern = "volume ([\d.E+-]+) \| mol ([\d.E+-]+) \| cells ([\d.E+-]+) \| P ([\d.E+-]+) \| caps ([\d.E+-]+) \| clouds ([\d.E+-]+) \| capsVolume ([\d.E+-]+) \| latentK ([\d.E+-]+) \| extK ([\d.E+-]+) \| gases (.*)$"
    if ($lines[0] -notmatch $pattern) { throw "LiveCheck FAILED: could not read the '$which' figures: $($lines[0])" }
    [pscustomobject]@{
        Volume = [double]$Matches[1]; Mol = [double]$Matches[2]; Cells = [double]$Matches[3]; P = [double]$Matches[4]
        Caps = [double]$Matches[5]; Clouds = [double]$Matches[6]; CapsVolume = [double]$Matches[7]
        LatentK = [double]$Matches[8]; ExtK = [double]$Matches[9]; Gases = $Matches[10].Trim()
    }
}

# The draw scenario's own line: the same four figures as Get-Rows, every tick rather than every five,
# plus what was taken out of the cells on that tick.
function Get-StripRows($log) {
    foreach ($line in $log) {
        if ($line -match 'LiveCheck: strip tick (\d+) \| tank ([\d.]+) \| outdoor cells (\d+) holding ([\d.]+) \| SUM ([\d.]+) \| took ([\d.]+) \| took total ([\d.]+) \| made (\d+) \| drew from (\d+)(?: \| planet per cell ([\d.]+) \| planet grid cells (\d+))?') {
            [pscustomobject]@{ Tick = [int]$Matches[1]; Tank = [double]$Matches[2]; Cells = [int]$Matches[3]
                Held = [double]$Matches[4]; Sum = [double]$Matches[5]; Took = [double]$Matches[6]
                TookTotal = [double]$Matches[7]; Made = [int]$Matches[8]; DrewFrom = [int]$Matches[9]
                PerCell = $(if ($Matches[10]) { [double]$Matches[10] } else { 0 })
                GridCells = $(if ($Matches[11]) { [double]$Matches[11] } else { 0 }) }
        }
    }
}

function Get-Walks($log) {
    foreach ($line in $log) {
        if ($line -match 'LiveCheck: walk tick (\d+) \| pool (\d+) \| cells (\d+) \| sum us ([\d.]+) mean ([\d.]+) \| count us ([\d.]+) mean ([\d.]+) \| tickMs ([\d.]+)') {
            [pscustomobject]@{ Tick = [int]$Matches[1]; Pool = [int]$Matches[2]; Cells = [int]$Matches[3]
                SumUs = [double]$Matches[4]; SumMeanUs = [double]$Matches[5]; CountUs = [double]$Matches[6]
                CountMeanUs = [double]$Matches[7]; TickMs = [double]$Matches[8] }
        }
    }
}

# What a walk costs against how many cells there are, and what that is worth against one tick.
function Show-Walks($log) {
    $walks = @(Get-Walks $log)
    if ($walks.Count -eq 0) {
        Write-Host 'No walk timings were logged.'
        return
    }
    $walks | Sort-Object Cells | Format-Table Tick, Pool, Cells,
        @{ n = 'sum us'; e = { '{0:N2}' -f $_.SumUs } }, @{ n = 'sum mean us'; e = { '{0:N2}' -f $_.SumMeanUs } },
        @{ n = 'count us'; e = { '{0:N2}' -f $_.CountUs } },
        @{ n = 'ns per cell'; e = { if ($_.Cells -gt 0) { '{0:N1}' -f ($_.SumUs * 1000 / $_.Cells) } else { '' } } },
        @{ n = '% of tick'; e = { '{0:N4}' -f ($_.SumUs / 1000 / $_.TickMs * 100) } } -AutoSize | Out-String | Write-Host
    $busiest = ($walks | Sort-Object Cells)[-1]
    $idle = @($walks | Where-Object { $_.Cells -le 2 })
    if ($idle.Count -gt 0) {
        $q = ($idle | Measure-Object SumUs -Minimum).Minimum
        Write-Host ("walk with {0} cells: {1:N2} us" -f $idle[0].Cells, $q)
    }
    Write-Host ("walk with {0} outdoor cells (pool {1}): {2:N2} us best, {3:N2} us mean, {4:N1} ns per cell, {5:N4}% of a {6:N0} ms tick" -f `
        $busiest.Cells, $busiest.Pool, $busiest.SumUs, $busiest.SumMeanUs,
        ($(if ($busiest.Cells -gt 0) { $busiest.SumUs * 1000 / $busiest.Cells } else { 0 })),
        ($busiest.SumUs / 1000 / $busiest.TickMs * 100), $busiest.TickMs)
    # Cost per cell, fitted over every sample with cells to speak of, so a count can be extrapolated.
    $fit = @($walks | Where-Object { $_.Cells -ge 100 })
    if ($fit.Count -ge 2) {
        $perCellNs = (($fit | Measure-Object -Property SumUs -Sum).Sum * 1000) / (($fit | Measure-Object -Property Cells -Sum).Sum)
        $budgetUs = $busiest.TickMs * 1000
        Write-Host ("over {0} samples of 100 cells or more: {1:N1} ns per cell, so 1% of a tick is about {2:N0} cells and a whole tick about {3:N0}" -f `
            $fit.Count, $perCellNs, ($budgetUs * 0.01 * 1000 / $perCellNs), ($budgetUs * 1000 / $perCellNs))
    }
}

function Get-States($log) {
    foreach ($line in $log) {
        if ($line -match 'LiveCheck: state tick (\d+) \| caps ([-\d.E+]+) \| clouds ([-\d.E+]+) \| latentJ ([-\d.E+]+) \| externalJ ([-\d.E+]+)') {
            [pscustomobject]@{ Tick = [int]$Matches[1]; Caps = [double]$Matches[2]; Clouds = [double]$Matches[3]; LatentJ = [double]$Matches[4]; ExternalJ = [double]$Matches[5] }
        }
    }
}

# One storm case: what the mod decided, every figure it decided it on, and what the game's own
# scheduler then did when it was asked.
function Get-Storms($log) {
    foreach ($line in $log) {
        if ($line -match ('LiveCheck: storms (\S+) \| tick (\d+) \| can (\w+) \| scheduled (\w+) \| event (\S+) \| tries (\d+)' +
                          ' \| stripped (\w+) \| share (\S+) \| airless (\w+) \| mild (\w+) \| mildknown (\w+) \| coldest (\S+) \| hottest (\S+)' +
                          ' \| pcold (\S+) \| phot (\S+) \| toxins (\S+) \| orbit (\S+) \| tank (\S+) \| fail (.*)$')) {
            [pscustomobject]@{ Case = $Matches[1]; Tick = [int]$Matches[2]; Can = ($Matches[3] -eq 'True')
                Scheduled = ($Matches[4] -eq 'True'); Event = $Matches[5]; Tries = [int]$Matches[6]
                Stripped = ($Matches[7] -eq 'True'); Share = [double]$Matches[8]; Airless = ($Matches[9] -eq 'True')
                Mild = ($Matches[10] -eq 'True'); MildKnown = ($Matches[11] -eq 'True')
                Coldest = [double]$Matches[12]; Hottest = [double]$Matches[13]; PCold = [double]$Matches[14]
                PHot = [double]$Matches[15]; Toxins = [double]$Matches[16]; Orbit = [double]$Matches[17]
                Tank = [double]$Matches[18]; Fail = $Matches[19].Trim() }
        }
    }
}

function Assert-ModLive($log, [switch]$Airless) {
    if (-not ($log -match 'Terraforming Reloaded\] Active:')) { throw 'The mod never reported Active. It did not load or did not arm.' }
    if (-not ($log -match 'Planet tick is running\. live')) { throw 'The planet tick never ran with the mod live.' }
    # A world with no air has nothing to take, so the self-test says so and waits for the first air.
    $selfTest = if ($Airless) { 'Self-test (passed: take and give|skipped: no air on the planet yet)' } else { 'Self-test passed: take and give' }
    if (-not ($log -match $selfTest)) { throw 'The in-game self-test did not pass.' }
    if ($log -match '\[(Error|Warning)\s*:\s*Terraforming Reloaded\]') { throw 'The mod logged a warning or error.' }
}

function Get-Spread($values) {
    $m = $values | Measure-Object -Maximum -Minimum
    return $m.Maximum - $m.Minimum
}

try {
    $mods = Join-Path $GameDir 'mods'
    if ($TestServer) {
        # Staged in a temporary folder and installed by the test server's own setup, which lists exactly
        # these mods (plus StationGod and BlueprintMod) in its modconfig.xml and removes any other.
        $mods = Join-Path $env:TEMP 'tr-livecheck-mods'
        if (Test-Path $mods) { Remove-Item $mods -Recurse -Force }
        $savesBefore = @(Get-ChildItem $saveDir -Directory -ErrorAction SilentlyContinue | ForEach-Object Name)
    }
    New-Item -ItemType Directory -Path (Join-Path $mods 'TRLiveCheck\About') -Force | Out-Null
    Copy-Item (Join-Path $PSScriptRoot 'About\*') (Join-Path $mods 'TRLiveCheck\About')
    Copy-Item (Join-Path $PSScriptRoot 'bin\Release\TRLiveCheck.dll') (Join-Path $mods 'TRLiveCheck')
    if ($CustomWorld) {
        # The game loads a world from every enabled mod's GameData folder (WorldManager.LoadDataFiles).
        Copy-Item (Join-Path $PSScriptRoot 'GameData') (Join-Path $mods 'TRLiveCheck') -Recurse
    }
    if (-not $Vanilla -and -not $Dump) {
        New-Item -ItemType Directory -Path (Join-Path $mods 'TerraformingReloaded\About') -Force | Out-Null
        Copy-Item (Join-Path $root 'About\*') (Join-Path $mods 'TerraformingReloaded\About')
        Copy-Item (Join-Path $root 'src\bin\Release\TerraformingReloaded.dll') (Join-Path $mods 'TerraformingReloaded')
    }
    if ($TestServer) {
        $install = @(Join-Path $mods 'TRLiveCheck')
        if (Test-Path (Join-Path $mods 'TerraformingReloaded')) { $install += Join-Path $mods 'TerraformingReloaded' }
        # -Command, not -File: -File hands an array over as one string.
        $list = ($install | ForEach-Object { "'" + $_ + "'" }) -join ','
        & pwsh -NoProfile -ExecutionPolicy Bypass -Command "& '$(Join-Path $TestServerRoot 'setup.ps1')' -Mods @($list); exit `$LASTEXITCODE" | Write-Host
        if ($LASTEXITCODE -ne 0) { throw 'The test server setup failed.' }
    }

    if ($Model) { $Observe = $true }
    if ($Observe -and $TimeoutSeconds -lt ($Ticks * 0.6 + 240)) { $TimeoutSeconds = [int]($Ticks * 0.6 + 240) }
    if ($Observe) {
        # Not judged: prints the planet through a fast day, for checking tools/Balance against the game.
        $environment = @{ TR_LIVECHECK_OBSERVE = '1'; TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_DAYSPEED = $DaySpeed.ToString([cultureinfo]::InvariantCulture) }
        if ($SetAir) { $environment.TR_LIVECHECK_SETAIR = $SetAir }
        if ($SetAir2) { $environment.TR_LIVECHECK_SETAIR2 = $SetAir2; $environment.TR_LIVECHECK_SETAIR2_TICK = "$SetAir2Tick" }
        if ($HeatK -ne 0) { $environment.TR_LIVECHECK_HEATK = $HeatK.ToString([cultureinfo]::InvariantCulture) }
        if ($Storm) { $environment.TR_LIVECHECK_STORM = $Storm; $environment.TR_LIVECHECK_STORM_TICK = "$StormTick" }
        if ($Orbit -ne 0) { $environment.TR_LIVECHECK_ORBIT = $Orbit.ToString([cultureinfo]::InvariantCulture); $environment.TR_LIVECHECK_ORBIT_TICK = "$OrbitTick" }
        $log = Invoke-Game @('-new', $World) $environment `
            { param($l) $o = @($l -match 'LiveCheck: obs tick (\d+)'); $o.Count -gt 0 -and [int](($o[-1] -replace '.*obs tick (\d+).*', '$1')) -ge $Ticks } "a fast day on $World"
        if (-not $Vanilla) { Assert-ModLive $log }
        if ($Storm) {
            # A started event is not a running one: check the driver's line and the samples.
            @($log -match 'LiveCheck: storm ') | ForEach-Object { $_ -replace '^\[[^\]]*\]\s*', '' } | Write-Host
            if (-not ($log -match "LiveCheck: storm $Storm asked for.*event $Storm, running True")) { throw "The storm $Storm never started." }
            $stormy = @(@($log -match 'LiveCheck: obs tick') | Where-Object { $_ -notmatch 'stormK 0\s*$' })
            Write-Host ("{0} samples were taken with the storm's offset applied" -f $stormy.Count)
            if ($stormy.Count -lt 5) { throw 'The storm was over before enough samples were taken.' }
        }
        if ($Model) {
            # Judged: the simulator rebuilt from what the game reported has to give the game's temperature.
            # Samples before tick 15 are skipped: the air is set at tick 6 and the readings settle after it.
            $obs = @($log -match 'LiveCheck: obs tick') | ForEach-Object { $_ -replace '.*LiveCheck: obs ', '' }
            $obs | python (Join-Path $root 'tools\Balance\compare.py') $World $Tolerance 15 $SetAir2Tick | Write-Host
            if ($LASTEXITCODE -ne 0) { throw 'LiveCheck FAILED: the simulator and the game disagree.' }
            Write-Host 'LiveCheck OK: the simulator matches the game.'
            return
        }
        @($log -match 'LiveCheck: (obs tick|planet air|sky running|storm )|Self-test|temperature response') | ForEach-Object { ($_ -replace '^\[[^\]]*\]\s*', '') -replace 'LiveCheck: obs ', '' } | Write-Host
        return
    }

    if ($WallVent) {
        # D15. LiveCheck cannot build a wall vent, so the driver calls the hook body with two grids.
        $log = Invoke-Game @('-new', 'Mars2') @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_WALLVENT_TICK = '30' } `
            { param($l) @($l -match 'LiveCheck: wallvent ').Count -gt 0 } 'the wall vent check'
        Assert-ModLive $log
        $line = @($log -match 'LiveCheck: wallvent ')[0] -replace '.*LiveCheck: ', ''
        Write-Host $line
        if ($line -notmatch '^wallvent PASS') { throw "LiveCheck FAILED: $line" }
        Write-Host 'LiveCheck OK: the wall vent fix builds a cell and the planet total is unchanged.'
        return
    }

    if ($BuildOver) {
        # D2. A structure filling an occupied outdoor cell: the game copies the cell's gas to its open
        # neighbours and then removes the cell, and removing a world cell gives the still-full mixture
        # to the planet as well. Unmodded, the planet gains a whole extra copy of that cell.
        $environment = @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_BUILDOVER_TICK = '30' }
        if ($Unguarded) { $environment.TR_LIVECHECK_BUILDOVER_UNGUARD = '1' }
        $log = Invoke-Game @('-new', $World) $environment `
            { param($l) @($l -match 'LiveCheck: buildover (PASS|FAIL)').Count -gt 0 } 'the build-over check'
        if (-not $Vanilla) { Assert-ModLive $log }
        $line = @($log -match 'LiveCheck: buildover (PASS|FAIL)')[0] -replace '.*LiveCheck: ', ''
        Write-Host $line
        if ($line -notmatch 'held ([\d.]+) mol with (\d+) open neighbour') {
            throw "LiveCheck FAILED: the check never reached a cell it could build over: $line"
        }
        $held = [double]$Matches[1]
        if ($line -notmatch 'tank plus cells [\d.]+ -> [\d.]+ mol \(([+-][\d.]+)\)') {
            throw "LiveCheck FAILED: could not read the totals: $line"
        }
        $moved = [double]$Matches[1]
        if ($Unguarded) {
            # Far short of what the cell held, and that is expected: the event is queued, and the cell
            # goes on draining into the planet the ordinary way until the atmospherics pass applies it.
            # What lands in the planet twice is whatever is left in the cell at that moment. The bar is
            # only that it is unmistakably more than the tolerance the guarded run is held to.
            if ($moved -lt 100) {
                throw "LiveCheck FAILED: with the guard off, building over a cell holding $held mol should have duplicated what was left of it, but the total moved only $moved mol. The check is not reaching the defect."
            }
            Write-Host ("LiveCheck OK: with the guard off, building over the cell put {0:N3} mol into the planet twice, from a cell that held {1:N3} mol when it was built over. That is what the guard is worth." -f $moved, $held)
            return
        }
        if ($line -notmatch '^buildover PASS') { throw "LiveCheck FAILED: $line" }
        Write-Host ("LiveCheck OK: building over a cell holding {0:N3} mol left the planet total unchanged." -f $held)
        return
    }

    if ($Weather) {
        # D6. When a cloud bucket fills, the planet tick gives it back to the air and then schedules
        # rain without asking what the weather is doing. Snow is the case that reaches it: the tick's
        # own guard only steps aside for a storm or for rain.
        $log = Invoke-Game @('-new', $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_WEATHER_TICK = '30'; TR_LIVECHECK_WEATHER_EVENT = $WeatherEvent; TR_LIVECHECK_WEATHER_CLOUDS = $(if ($IceClouds) { 'ice' } else { '' }) } `
            { param($l) @($l -match 'LiveCheck: weather (PASS|FAIL)').Count -gt 0 } 'the cloud against weather check'
        if (-not $Vanilla) { Assert-ModLive $log }
        $line = @($log -match 'LiveCheck: weather (PASS|FAIL)')[0] -replace '.*LiveCheck: ', ''
        Write-Host $line
        if ($line -notmatch 'bucket emptied (True|False) .* event (\S+) -> (\S+), running (True|False)') {
            throw "LiveCheck FAILED: the check never reached a full bucket: $line"
        }
        $emptied = $Matches[1] -eq 'True'; $was = $Matches[2]; $now = $Matches[3]
        if ($IceClouds) {
            if ($line -notmatch '^weather PASS') { throw "LiveCheck FAILED: full ice clouds over $was should have left snow running: $line" }
            Write-Host ("LiveCheck OK: full ice clouds stopped the running {0} and started {1}." -f $was, $now)
            return
        }
        if (-not $emptied) {
            throw "LiveCheck FAILED: the bucket was not emptied, so the tick never reached the code this is about: $line"
        }
        if ($Vanilla) {
            if ($now -eq $was) {
                throw "LiveCheck FAILED: unmodded, a full cloud bucket should have scheduled rain over the running $was, but the event is still $was. The check is not reaching the defect."
            }
            Write-Host ("LiveCheck OK: unmodded, a full cloud bucket replaced the running {0} with {1}. That is the defect." -f $was, $now)
            return
        }
        if ($line -notmatch '^weather PASS') { throw "LiveCheck FAILED: $line" }
        Write-Host ("LiveCheck OK: a full cloud bucket gave its gas back to the air and left {0} running." -f $was)
        return
    }

    if ($Schedule) {
        # The two storm rules. Every verdict judged here is the mod's own: the driver sets an air or
        # moves a bound, waits for the planet tick to measure it, clears the game's own cooldowns, and
        # then runs the two lines the game's weather manager runs. Nothing is scheduled means
        # suppressed.
        $log = Invoke-Game @('-new', $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_STORMS_TICK = '20' } `
            { param($l) @($l -match 'LiveCheck: storms (done|FAIL)').Count -gt 0 } 'the storm rules'
        Assert-ModLive $log
        if ($log -match 'LiveCheck: storms FAIL') { throw ('LiveCheck FAILED: ' + (@($log -match 'LiveCheck: storms FAIL')[0])) }
        @($log -match 'LiveCheck: (storms note|orbit )') | ForEach-Object { $_ -replace '^\[[^\]]*\]\s*', '' } | Write-Host

        $rows = @(Get-Storms $log)
        if ($rows.Count -eq 0) { throw 'LiveCheck FAILED: the driver judged no storm cases.' }
        $cases = @{}
        foreach ($row in $rows) { $cases[$row.Case] = $row }
        $rows | Format-Table Case, Tick, Can, Scheduled, Event, Tries, Stripped,
            @{ n = 'share'; e = { '{0:N4}' -f $_.Share } }, Airless, Mild,
            @{ n = 'coldest'; e = { '{0:N2}' -f $_.Coldest } }, @{ n = 'hottest'; e = { '{0:N2}' -f $_.Hottest } },
            @{ n = 'pcold'; e = { '{0:N2}' -f $_.PCold } }, @{ n = 'phot'; e = { '{0:N2}' -f $_.PHot } },
            @{ n = 'toxins'; e = { '{0:N3}' -f $_.Toxins } }, @{ n = 'orbit%'; e = { '{0:N2}' -f $_.Orbit } } -AutoSize |
            Out-String -Width 240 | Write-Host
        $rows | Where-Object { $_.Fail -ne 'none' } | ForEach-Object { Write-Host ("  {0,-16} {1}" -f $_.Case, $_.Fail) }

        # Case, whether the game's own predicate may still say yes, and whether an event was set.
        $expect = @(
            @('untouched',      $true,  $true),
            @('stripped',       $false, $false),
            @('stripped-solar', $true,  $true),
            @('stripped-mixed', $true,  $true),
            @('airless',        $true,  $true),
            @('mild',           $false, $false),
            @('mild-rule-off',  $true,  $true),
            @('cold-floor',     $true,  $true),
            @('hot-ceiling',    $true,  $true),
            @('pressure-min',   $true,  $true),
            @('pressure-max',   $true,  $true),
            @('toxins',         $true,  $true),
            @('season-warm',    $false, $false),
            @('season-cold',    $true,  $true),
            @('solar-mild-off', $true,  $true),
            @('solar-mild-on',  $false, $false),
            @('weatherless',    $false, $false),
            @('rain-held',      $false, $false),
            @('settled',        $false, $false)
        )
        $problems = @()
        foreach ($want in $expect) {
            $row = $cases[$want[0]]
            if ($null -eq $row) { $problems += "the case '$($want[0])' never ran"; continue }
            if ($row.Can -ne $want[1]) { $problems += "$($want[0]): the scheduler was $(if ($row.Can) { 'still asked' } else { 'stopped' }) for the pick, expected the opposite" }
            if ($row.Scheduled -ne $want[2]) { $problems += "$($want[0]): an event was $(if ($row.Scheduled) { 'scheduled' } else { 'not scheduled' }), expected the opposite" }
        }

        # Each of the five bounds, broken on its own, must fail the rule on its own and be named.
        $bounds = @(
            @('cold-floor',   'coldest .* is below the .* K floor'),
            @('hot-ceiling',  'hottest .* is above the .* K ceiling'),
            @('pressure-min', 'pressure .* at the coldest hour is below the .* kPa minimum'),
            @('pressure-max', 'pressure .* at the hottest hour is above the .* kPa maximum'),
            @('toxins',       'toxins .* at the hottest hour are above the .* kPa ceiling'),
            @('season-cold',  'coldest .* is below the .* K floor')
        )
        foreach ($bound in $bounds) {
            $row = $cases[$bound[0]]
            if ($null -eq $row) { continue }
            if ($row.Fail -notmatch $bound[1]) { $problems += "$($bound[0]): the rule did not name the bound it failed, it said '$($row.Fail)'" }
            if ($row.Fail -match ' / ') { $problems += "$($bound[0]): more than one bound failed, so this case is not about one bound: '$($row.Fail)'" }
        }
        if ($cases['mild'] -and $cases['mild'].Fail -ne 'none') { $problems += "mild: a mix chosen to be inside every bound failed one: $($cases['mild'].Fail)" }
        if ($cases['mild'] -and -not $cases['mild'].Mild) { $problems += 'mild: the air chosen to be mild was not judged mild' }
        if ($cases['mild'] -and -not $cases['mild'].MildKnown) { $problems += 'mild: the forecast was never taken' }

        # The world as shipped: nothing stripped, and the share is exactly what the world file says.
        $untouched = $cases['untouched']
        if ($untouched) {
            if ([math]::Abs($untouched.Share - 1) -gt 0.01) { $problems += "untouched: an untouched world reads $($untouched.Share) of its own starting air, not 1" }
            if ($untouched.Stripped) { $problems += 'untouched: an untouched world was judged stripped' }
            if ($untouched.Mild) { $problems += 'untouched: an untouched Mars was judged mild' }
        }
        $stripped = $cases['stripped']
        if ($stripped) {
            if (-not $stripped.Stripped) { $problems += "stripped: a planet at $($stripped.Share) of its starting air was not judged stripped" }
            if ($stripped.Share -gt 0.05) { $problems += "stripped: the planet was only taken to $($stripped.Share) of its starting air, which is not below the threshold" }
        }
        if ($cases['stripped-solar'] -and -not $cases['stripped-solar'].Stripped) { $problems += 'stripped-solar: the planet was no longer stripped, so this case proves nothing' }
        if ($cases['stripped-mixed'] -and $cases['stripped-mixed'].Event -ne 'TRLiveCheckSolarStorm') {
            $problems += "stripped-mixed: the event that got through was $($cases['stripped-mixed'].Event), not the solar storm"
        }
        # Forty picks on the world that ships one of each. The ordinary storm must be turned away
        # every time it comes up, and both outcomes have to have happened, or the run saw one branch.
        $mixed = @($log -match 'LiveCheck: storms note mixed ')
        if ($mixed.Count -eq 0) { $problems += 'stripped-mixed: the forty picks were never made' }
        elseif ($mixed[0] -notmatch 'rounds (\d+) \| solar (\d+) \| not solar (\d+) \| nothing (\d+)') {
            $problems += "stripped-mixed: could not read the pick counts: $($mixed[0])"
        }
        else {
            $rounds = [int]$Matches[1]; $gotSolar = [int]$Matches[2]; $gotOther = [int]$Matches[3]; $gotNothing = [int]$Matches[4]
            Write-Host ("mixed world: of {0} picks, {1} were the solar storm and got through, {2} were the ordinary storm and were turned away, {3} were the ordinary storm and got through" -f `
                $rounds, $gotSolar, $gotNothing, $gotOther)
            if ($gotOther -ne 0) { $problems += "stripped-mixed: the ordinary storm was scheduled $gotOther times on a stripped world" }
            if ($gotSolar -lt 5) { $problems += "stripped-mixed: the solar storm only got through $gotSolar times in $rounds picks" }
            if ($gotNothing -lt 5) { $problems += "stripped-mixed: the ordinary storm only came up $gotNothing times in $rounds picks, so the turning away was barely exercised" }
        }
        if ($cases['airless']) {
            if (-not $cases['airless'].Airless) { $problems += 'airless: a world with no shipped air was not treated as one' }
            if ($cases['airless'].Stripped) { $problems += 'airless: a world that ships no air was judged stripped' }
        }
        if ($cases['solar-mild-off'] -and -not $cases['solar-mild-off'].Mild) { $problems += 'solar-mild-off: the air was not mild, so the solar case proves nothing' }
        if ($cases['solar-mild-on'] -and -not $cases['solar-mild-on'].Mild) { $problems += 'solar-mild-on: the air was not mild, so the solar case proves nothing' }

        # The season, and nothing else, decides the last pair: same air, same bounds, different orbit.
        $warm = $cases['season-warm']; $cold = $cases['season-cold']
        if ($warm -and $cold) {
            Write-Host ("season: coldest point of the day {0:N3} K at orbit {1:N2}%, {2:N3} K at orbit {3:N2}%, a difference of {4:N3} K" -f `
                $warm.Coldest, $warm.Orbit, $cold.Coldest, $cold.Orbit, ($warm.Coldest - $cold.Coldest))
            if ([math]::Abs($warm.Orbit - $cold.Orbit) -lt 1) { $problems += 'season: the two seasons are the same point in the orbit, so nothing moved' }
            if (($warm.Coldest - $cold.Coldest) -le 0.1) { $problems += 'season: the two seasons read the same temperature, so the season cannot decide anything' }
            if ([math]::Abs($warm.PHot - $cold.PHot) -lt 1e-9 -and [math]::Abs($warm.Coldest - $cold.Coldest) -lt 1e-9) { $problems += 'season: nothing about the forecast moved' }
            if (-not $warm.Mild) { $problems += 'season-warm: the warm season was not mild' }
            if ($cold.Mild) { $problems += 'season-cold: the cold season was still mild' }
        }

        # Hydrazine has no greenhouse curve in the game's own data, so it must move the toxins and
        # leave the temperature where it was. That is the whole reason it is the gas used.
        $mild = $cases['mild']; $toxic = $cases['toxins']
        if ($mild -and $toxic) {
            Write-Host ("toxins: {0:N4} kPa before, {1:N4} kPa after adding hydrazine; the day moved from {2:N3}-{3:N3} K to {4:N3}-{5:N3} K" -f `
                $mild.Toxins, $toxic.Toxins, $mild.Coldest, $mild.Hottest, $toxic.Coldest, $toxic.Hottest)
            if ($toxic.Toxins -le 1) { $problems += "toxins: the toxin load only reached $($toxic.Toxins) kPa, which is not over the ceiling" }
            if ($mild.Toxins -gt 0.001) { $problems += "toxins: the mild air already held $($mild.Toxins) kPa of toxins, so the case is not about what was added" }
            if ([math]::Abs($toxic.Coldest - $mild.Coldest) -gt 1) { $problems += 'toxins: adding hydrazine moved the temperature, so this case is not about the toxin bound alone' }
        }

        # The readout. It is the only thing that stops a seasonal storm season being reported as a
        # bug, so it is checked rather than assumed, and checked for never answering a bare no.
        $answers = @($log -match 'LiveCheck: cmd status') | ForEach-Object { $_ -replace '.*LiveCheck: cmd status -> ', '' }
        if ($answers.Count -eq 0) { $problems += 'the status readout was never run' }
        else {
            $status = $answers[-1]
            Write-Host '--- the storms block of terraform status ---'
            ($status -split ' / ') | Where-Object { $_ -match 'storms:|stripped:|mild:|season:|solar:|rain:|^\s+coldest|^\s+pressure' } | ForEach-Object { Write-Host ("  " + $_.Trim()) }
            foreach ($want in @('storms: suppressed', 'stripped:', 'mild:', 'season:', 'solar:')) {
                if ($status -notmatch [regex]::Escape($want)) { $problems += "the readout does not report '$want'" }
            }
            if ($status -match 'mild:\s+no(?!,)') { $problems += 'the readout answered a bare no for the mild rule' }
            # The sixth thing the readout owes a player, taken while a cloud was full on a world that
            # ships no weather of its own and the setting that would let it rain was off.
            $rain = @($answers -match 'rain:\s+a full cloud has been refused its \S+ \d+ time')
            if ($rain.Count -eq 0) { $problems += 'the readout never said that a full cloud was held back by the setting' }
            else { Write-Host ('  ' + (($rain[0] -split ' / ') -match 'rain:')[0].Trim()) }
        }

        if ($problems.Count -gt 0) { throw ('LiveCheck FAILED: ' + ($problems -join '; ')) }
        Write-Host 'LiveCheck OK: both storm rules decide whether the game schedules a storm, each of the five mild bounds fails on its own, the season changes the answer, a world with no air of its own is exempt, and a solar storm is never stopped by stripping.'
        return
    }

    if ($Strip) {
        # Air taken OUT through outdoor cells, the direction a player with vents moves it. What is
        # measured is the share of the planet its outdoor cells hold while that is happening, which
        # is what decides whether a measure of how much air a planet has left must count them.
        $environment = @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_STRIP_TICK = '30'
            TR_LIVECHECK_STRIP_TICKS = "$StripTicks"; TR_LIVECHECK_STRIP_CELLS = "$StripCells" }
        if ($StripPerCell -gt 0) { $environment.TR_LIVECHECK_STRIP_PER_CELL = $StripPerCell.ToString([cultureinfo]::InvariantCulture) }
        if ($StripFloor -gt 0) { $environment.TR_LIVECHECK_STRIP_FLOOR = $StripFloor.ToString([cultureinfo]::InvariantCulture) }
        if ($StripShare -gt 0) { $environment.TR_LIVECHECK_STRIP_SHARE = $StripShare.ToString([cultureinfo]::InvariantCulture) }
        if ($WalkCost) { $environment.TR_LIVECHECK_WALKCOST = '1' }
        if ($TimeoutSeconds -lt ($StripTicks * 0.7 + 240)) { $TimeoutSeconds = [int]($StripTicks * 0.7 + 240) }
        # Waits for samples taken after the draw stops as well, so the cells can be seen settling back.
        $log = Invoke-Game @('-new', $World) $environment `
            { param($l)
              $done = @($l -match 'LiveCheck: strip done ')
              if ($done.Count -eq 0) { return $false }
              $tick = if ($done[0] -match '\| tick (\d+)') { [int]$Matches[1] } else { 0 }
              @(Get-Rows $l | Where-Object { $_.Tick -ge $tick + 40 }).Count -ge 1 } 'the planet to be drawn down through outdoor cells'
        Assert-ModLive $log
        @($log -match 'LiveCheck: strip (starting|done|FAIL)') | ForEach-Object { $_ -replace '^\[[^\]]*\]\s*', '' } | Write-Host
        if ($log -match 'LiveCheck: strip FAIL') { throw 'LiveCheck FAILED: the driver could not draw the planet down.' }
        $stripRows = @(Get-StripRows $log)
        if ($stripRows.Count -eq 0) { throw 'LiveCheck FAILED: the driver never drew any gas out.' }

        $share = { param($r) if (($r.Tank + $r.Held) -gt 0) { $r.Held / ($r.Tank + $r.Held) * 100 } else { 0 } }
        # Every fifth tick of the draw, so a long run still prints as a page.
        $stripRows | Where-Object { $_.Tick % 5 -eq 0 } | Format-Table Tick, Cells,
            @{ n = 'held'; e = { '{0:N3}' -f $_.Held } }, @{ n = 'tank'; e = { '{0:N3}' -f $_.Tank } },
            @{ n = 'sum'; e = { '{0:N3}' -f $_.Sum } }, @{ n = 'took'; e = { '{0:N3}' -f $_.Took } },
            @{ n = 'took total'; e = { '{0:N3}' -f $_.TookTotal } }, @{ n = 'made'; e = { $_.Made } },
            @{ n = 'cell share %'; e = { '{0:N4}' -f (& $share $_) } } -AutoSize | Out-String | Write-Host

        $shares = @($stripRows | ForEach-Object { & $share $_ })
        $peak = ($shares | Measure-Object -Maximum).Maximum
        $mean = ($shares | Measure-Object -Average).Average
        $peakRow = $stripRows[[array]::IndexOf($shares, $peak)]
        $rows = @(Get-Rows $log)
        $startTick = $stripRows[0].Tick
        $endTick = $stripRows[-1].Tick
        $beforeRows = @($rows | Where-Object { $_.Tick -lt $startTick })
        $afterRows = @($rows | Where-Object { $_.Tick -gt $endTick + 10 })
        $beforeShare = if ($beforeRows.Count) { & $share $beforeRows[-1] } else { -1 }
        $afterShare = if ($afterRows.Count) { & $share $afterRows[-1] } else { -1 }
        $took = $stripRows[-1].TookTotal
        # The first row is logged after that tick's draw, so the planet before the draw began is its
        # sum plus what that tick took. Taking the row as it stands hides the first tick's moles.
        $fell = ($stripRows[0].Sum + $stripRows[0].Took) - $stripRows[-1].Sum
        $states = @(Get-States $log)
        $endState = if ($states.Count) { $states[-1] } else { $null }

        Write-Host ("drew {0:N3} mol out of the planet over {1} ticks from {2} draw points; planet plus cells fell {3:N3} mol, so {4:N3} mol is unaccounted for" -f `
            $took, $stripRows.Count, $StripCells, $fell, ($fell - $took))
        if ($endState) { Write-Host ("ice caps {0:N3} mol, clouds {1:N3} mol at the end" -f $endState.Caps, $endState.Clouds) }
        Write-Host ("cell share before the draw {0:N4}%, peak during it {1:N4}% (tick {2}, {3} cells holding {4:N3} of {5:N3}), mean {6:N4}%, after it settles {7:N4}%" -f `
            $beforeShare, $peak, $peakRow.Tick, $peakRow.Cells, $peakRow.Held, ($peakRow.Tank + $peakRow.Held), $mean, $afterShare)
        Write-Host ("most outdoor cells at once: {0}; most held at once: {1:N3} mol" -f `
            ($stripRows.Cells | Measure-Object -Maximum).Maximum, ($stripRows.Held | Measure-Object -Maximum).Maximum)
        # The scale the share is set by: the planet is a number of grid cells, and an outdoor cell
        # resting at the planet's own density is exactly one of them.
        $dense = @($stripRows | Where-Object { $_.PerCell -gt 0 -and $_.Cells -gt 0 })
        if ($dense.Count) {
            $last = $dense[-1]
            Write-Host ("the planet is {0:N0} grid cells of {1:N3} mol, so one outdoor cell at planet density is {2:N6}% of it; at the end of the draw its cells held {3:N3} mol each, {4:N1}% of planet density" -f `
                $last.GridCells, $last.PerCell, (100 / $last.GridCells), ($last.Held / $last.Cells), (($last.Held / $last.Cells) / $last.PerCell * 100))
        }
        if ($WalkCost) { Show-Walks $log }

        $problems = @()
        if ($took -lt 100) { $problems += "the draw only took $took mol, which is too little to say anything about" }
        if ($peakRow.Cells -lt 1) { $problems += 'no outdoor cell was ever there to draw from' }
        if ($problems.Count -gt 0) { throw ('LiveCheck FAILED: ' + ($problems -join '; ')) }
        Write-Host 'LiveCheck OK: the planet was drawn down through its outdoor cells and the share they hold is above.'
        return
    }

    if ($CustomWorld) {
        # The mod keeps no list of worlds; it reads whatever is loaded (WORLDS.md). This starts one
        # written here, so what it proves is about a world the mod has never seen.
        $id = if ($ZeroVolume) { 'TRTestWorldNoVolume' } else { 'TRTestWorld' }
        # The later status is the one to read: the temperature response is worked out the first time
        # it is needed, so the one at tick 6 says it has not been evaluated yet.
        $log = Invoke-Game @('-new', $id) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_STATUS_TICK = '40' } `
            { param($l) @($l -match 'LiveCheck: cmd status').Count -ge 2 } "the custom world $id to run"
        $status = @($log -match 'LiveCheck: cmd status')[-1]
        Write-Host (($status -replace '.*LiveCheck: cmd status -> ', '') -replace ' / ', "`n")

        if ($ZeroVolume) {
            if (-not ($log -match 'GlobalAtmosphere has no usable Volume')) {
                throw 'LiveCheck FAILED: a world declaring a planet of no volume was not refused.'
            }
            if ($status -notmatch 'planet: off:') {
                throw "LiveCheck FAILED: the mod did not stand down on a world with no planet volume: $status"
            }
            Write-Host 'LiveCheck OK: a custom world declaring no planet volume is refused, and its planet is left as shipped.'
            return
        }

        Assert-ModLive $log
        $problems = @()
        if ($status -notmatch 'fills greenhouse=True, density=True') { $problems += 'the mod did not supply the two curves this world leaves out' }
        if ($status -notmatch 'adding 0 K now') { $problems += 'the mod moved the temperature of a world whose air is exactly as its author set it' }
        if ($status -notmatch 'CarbonDioxide\s+([\d.]+)') { $problems += 'the status did not report the air per outdoor cell' }
        else {
            $co2 = [double]$Matches[1]
            if ([math]::Abs($co2 - 6) -gt 0.05) { $problems += "the planet is not this world's air: $co2 mol CO2 per outdoor cell, not 6" }
        }
        if ($problems.Count -gt 0) { throw "LiveCheck FAILED: $($problems -join '; ')." }
        Write-Host 'LiveCheck OK: a world written by hand runs, the mod supplies the curves it leaves out, and adds nothing while its air is untouched.'
        return
    }

    if ($Space) {
        # Gas released in space: deleted with the world's setting on, back to the planet with it off.
        $log = Invoke-Game @('-new', $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_SPACE_TICK = '30' } `
            { param($l) @($l -match 'LiveCheck: space (done|FAIL)').Count -gt 0 } 'the gas released in space check'
        Assert-ModLive $log
        $lines = @($log -match 'LiveCheck: space ') | ForEach-Object { $_ -replace '.*LiveCheck: ', '' }
        $lines | Write-Host
        $failed = @($lines -match '(^space FAIL| FAIL )')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }
        $passed = @($lines -match '^space ((removal|drain) (on|off)|reset) PASS')
        if ($passed.Count -ne 5) { throw "LiveCheck FAILED: expected five judged cases, got $($passed.Count)." }
        Write-Host 'LiveCheck OK: with the setting on, gas released in space is deleted and counted and the planet does not move; with it off, it returns to the planet and nothing is counted; terraform reset confirm zeroes the total and keeps the setting.'
        return
    }

    if ($Rockets) {
        # Rocket engines burn completely with the world's setting on, and as shipped with it off.
        $log = Invoke-Game @('-new', $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_ROCKETS_TICK = '30' } `
            { param($l) @($l -match 'LiveCheck: rockets (done|FAIL)').Count -gt 0 } 'the rocket combustion check'
        Assert-ModLive $log
        $lines = @($log -match 'LiveCheck: rockets ') | ForEach-Object { $_ -replace '.*LiveCheck: ', '' }
        $lines | Write-Host
        $failed = @($lines -match '(^rockets FAIL| FAIL )')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }
        $burns = @($lines -match '^rockets burn (on|off) PASS')
        $thrust = @($lines -match '^rockets thrust PASS')
        if (@($lines -match '^rockets default PASS').Count -ne 1 -or $burns.Count -ne 6 -or $thrust.Count -lt 1) {
            throw "LiveCheck FAILED: expected the default, six burns and at least one engine, got $($burns.Count) burns and $($thrust.Count) engines."
        }
        Write-Host 'LiveCheck OK: a new world burns rocket propellant completely, a correctly mixed or fuel-rich premix and hydrazine leave nothing unburnt with the setting on and the shipped 4 % with it off, and the rated thrust at load stays the game''s own.'
        return
    }

    if ($CometFlight) {
        # Two instances of one world: the flights and a save mid-flight, then the load and the rest of the flight.
        if ($TimeoutSeconds -lt 900) { $TimeoutSeconds = 900 }
        $station = 'trcometflight'
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETFLIGHT = 'make' } `
            { param($l) @($l -match 'LiveCheck: comet (phase make done|FAIL)').Count -gt 0 } 'the comets to fly and the world to be saved mid-flight'
        Assert-ModLive $log
        # Give the save time to finish writing, as -SaveLoad does.
        Start-Sleep -Seconds 20
        $made = @(Get-Content $bepLog)
        $keptMake = Join-Path $env:TEMP 'tr-livecheck-cometflight-make.log'
        $made | Set-Content $keptMake
        Stop-Game
        $first = @(@($made -match 'LiveCheck: comet ') | ForEach-Object { $_ -replace '.*LiveCheck: ', '' })
        $first | Write-Host
        Write-Host "  the whole log is in $keptMake"
        $failed = @($first -match '^comet FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }
        $files = @(Get-ChildItem (Join-Path $saveDir $station) -Recurse -File -Filter '*.save' -ErrorAction SilentlyContinue)
        if ($files.Count -eq 0) { throw "LiveCheck FAILED: no save was written under saves\$station." }
        # The fuel each comet was made with, A, B and C in that order, for the second instance to judge by.
        $fuels = @($first | ForEach-Object { if ($_ -match '^comet made \| comet (\d+) \| fuel (\S+) ') { "$($Matches[1]):$($Matches[2])" } })
        if ($fuels.Count -ne 3) { throw "LiveCheck FAILED: the first instance reported $($fuels.Count) comets made, expected 3." }
        $ids = @($fuels | ForEach-Object { [int]($_ -split ':')[0] })
        $saved = @{}
        foreach ($line in @($made -match '\[TR comet map\] saved comet ')) {
            $text = $line -replace '.*\[TR comet map\] saved ', ''
            if ($text -match '^comet (\d+) ') { $saved[[int]$Matches[1]] = $text.Trim() }
        }
        if ($saved.Count -ne 3) { throw "LiveCheck FAILED: the mod logged $($saved.Count) comets at the save, expected 3." }

        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETFLIGHT = 'load'; TR_LIVECHECK_COMETFLIGHT_MADE = ($fuels -join ',') } `
            { param($l) @($l -match 'LiveCheck: comet (done|FAIL)').Count -gt 0 } 'the save to load and the third comet to arrive'
        Assert-ModLive $log
        $keptLoad = Join-Path $env:TEMP 'tr-livecheck-cometflight-load.log'
        $log | Set-Content $keptLoad
        Stop-Game
        $second = @(@($log -match 'LiveCheck: comet ') | ForEach-Object { $_ -replace '.*LiveCheck: ', '' })
        $second | Write-Host
        Write-Host "  the whole log is in $keptLoad"
        $failed = @($second -match '^comet FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }

        # Across the two instances. Each comet's line at the load must be its line at the save, every
        # number round-trip exact: its state, the seconds it had flown, its hop, its progress through it
        # and its fuel.
        $loaded = @{}
        foreach ($line in @($log -match '\[TR comet map\] loaded comet ')) {
            $text = $line -replace '.*\[TR comet map\] loaded ', ''
            if ($text -match '^comet (\d+) ') { $loaded[[int]$Matches[1]] = $text.Trim() }
        }
        $judged = @()
        foreach ($id in $ids) {
            $same = $saved.ContainsKey($id) -and $loaded.ContainsKey($id) -and $saved[$id] -eq $loaded[$id]
            $judged += "comet saveload $(if ($same) { 'PASS' } else { 'FAIL' }) | saved: $($saved[$id]) | loaded: $($loaded[$id])"
        }
        # The third comet flies on from exactly the seconds it had flown at the save.
        $c = $ids[2]
        $flownSaved = if ($saved[$c] -match '\| flown (\S+) \|') { $Matches[1] } else { '?' }
        $onClock = @($log -match "\[TR comet map\] comet $c flies on from clock ")
        $flownLoaded = if ($onClock.Count -gt 0 -and $onClock[0] -match ', (\S+) s into its flight') { $Matches[1] } else { 'not logged' }
        $judged += "comet resumed $(if ($flownSaved -eq $flownLoaded) { 'PASS' } else { 'FAIL' }) | comet $c saved $flownSaved s into its flight, back on the clock at $flownLoaded s"
        # A keeps the fuel it arrived with; B stays at the hop and progress it stopped at.
        $arrivedFuel = @(@($first -match "^comet arrive PASS \| comet $($ids[0]) ") | ForEach-Object { if ($_ -match 'fuel left (\S+) \(rule') { $Matches[1] } })
        $parkedFuel = @(@($second -match "^comet parked PASS \| comet $($ids[0]) ") | ForEach-Object { if ($_ -match 'fuel left (\S+)$') { $Matches[1] } })
        $judged += "comet parked fuel $(if ($arrivedFuel.Count -eq 1 -and $parkedFuel.Count -eq 1 -and $arrivedFuel[0] -eq $parkedFuel[0]) { 'PASS' } else { 'FAIL' }) | comet $($ids[0]) arrived with $arrivedFuel mol, parked after the load with $parkedFuel"
        $stoppedAt = @(@($first -match "^comet strand PASS \| comet $($ids[1]) ") | ForEach-Object { if ($_ -match ' hop (\d+) at (\S+) \(rule hop.*\| between (.+)$') { "hop $($Matches[1]) at $($Matches[2]) between $($Matches[3])" } })
        $strandedAt = @(@($second -match "^comet stranded PASS \| comet $($ids[1]) ") | ForEach-Object { if ($_ -match '\| hop (\d+) at (\S+) \|.*\| between (.+)$') { "hop $($Matches[1]) at $($Matches[2]) between $($Matches[3])" } })
        $judged += "comet stranded place $(if ($stoppedAt.Count -eq 1 -and $strandedAt.Count -eq 1 -and $stoppedAt[0] -eq $strandedAt[0]) { 'PASS' } else { 'FAIL' }) | comet $($ids[1]) stopped at $stoppedAt, after the load at $strandedAt"
        # Every node a comet refers to, by an identity a load cannot change (the game's ids are not kept by a
        # load): each comet's site and route at the save and after the load.
        foreach ($id in $ids) {
            $before = @(@($first -match "^comet route \| comet $id \| ") | ForEach-Object { $_ -replace '^comet route \| comet \d+ \| ', '' })
            $after = @(@($second -match "^comet route \| comet $id \| ") | ForEach-Object { $_ -replace '^comet route \| comet \d+ \| ', '' })
            $same = $before.Count -eq 1 -and $after.Count -eq 1 -and $before[0] -eq $after[0]
            $judged += "comet route $(if ($same) { 'PASS' } else { 'FAIL' }) | comet $id | saved: $($before -join ' / ') | loaded: $($after -join ' / ')"
        }
        $judged | Write-Host

        $problems = @($judged -match ' FAIL ')
        foreach ($want in '^comet guard PASS', '^comet arrive PASS', '^comet strand PASS') {
            if (@($first -match $want).Count -ne 1) { $problems += "the first instance did not print one '$($want.TrimStart('^'))' line" }
        }
        foreach ($want in '^comet parked PASS', '^comet stranded PASS', '^comet nodes PASS', '^comet resume arrive PASS') {
            if (@($second -match $want).Count -ne 1) { $problems += "the second instance did not print one '$($want.TrimStart('^'))' line" }
        }
        if ($problems.Count -gt 0) { throw "LiveCheck FAILED: $($problems -join ' / ')" }
        Write-Host 'LiveCheck OK: a comet flew the game''s route from a real site to Entry in the rule''s time, one short of fuel stopped where the rule says and stayed, the site a comet held stayed on the map, and a save in the middle of a flight loaded with every comet where it was: one parked at Entry with its fuel, one stranded at the same place, and one flying on from the same second to arrive on time, every node each refers to the same after the load.'
        return
    }

    if ($CometActions) {
        # Three instances of one world: the actions and a save while Fuel runs; the load, Fuel on and Launch;
        # the same save loaded without the mod.
        if ($TimeoutSeconds -lt 900) { $TimeoutSeconds = 900 }
        $station = 'trcometactions'
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETACTIONS = 'make' } `
            { param($l) @($l -match 'LiveCheck: actions (phase make done|FAIL)').Count -gt 0 } 'Cut, Rig, Burn, a mineral Cut and Fuel, and the save'
        Assert-ModLive $log
        Start-Sleep -Seconds 20
        $made = @(Get-Content $bepLog)
        $keptMake = Join-Path $env:TEMP 'tr-livecheck-cometactions-make.log'
        $made | Set-Content $keptMake
        Stop-Game
        $first = @(@($made -match 'LiveCheck: actions ') | ForEach-Object { $_ -replace '.*LiveCheck: actions ', '' })
        $first | Write-Host
        Write-Host "  the whole log is in $keptMake"
        $failed = @($first -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }
        $rocketLine = @($first -match '^rocket \| .*\(id (\d+)\)')
        if ($rocketLine.Count -ne 1 -or $rocketLine[0] -notmatch '\(id (\d+)\)') { throw 'LiveCheck FAILED: the first instance reported no rocket.' }
        $rocketId = $Matches[1]
        $files = @(Get-ChildItem (Join-Path $saveDir $station) -Recurse -File -Filter '*.save' -ErrorAction SilentlyContinue)
        if ($files.Count -eq 0) { throw "LiveCheck FAILED: no save was written under saves\$station." }
        $saved = @{}
        foreach ($line in @($made -match '\[TR comet map\] saved comet ')) {
            $text = $line -replace '.*\[TR comet map\] saved ', ''
            if ($text -match '^comet (\d+) ') { $saved[[int]$Matches[1]] = $text.Trim() }
        }
        $savedRocket = @($made -match "\[TR comet actions\] saved rocket $rocketId running Fuel")

        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETACTIONS = 'load'; TR_LIVECHECK_COMETACTIONS_ROCKET = $rocketId } `
            { param($l) @($l -match 'LiveCheck: actions (done|FAIL)').Count -gt 0 } 'the save to load, Fuel to go on, and the comet to be launched and arrive'
        Assert-ModLive $log
        $keptLoad = Join-Path $env:TEMP 'tr-livecheck-cometactions-load.log'
        $log | Set-Content $keptLoad
        Stop-Game
        $second = @(@($log -match 'LiveCheck: actions ') | ForEach-Object { $_ -replace '.*LiveCheck: actions ', '' })
        $second | Write-Host
        Write-Host "  the whole log is in $keptLoad"
        $failed = @($second -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }

        $judged = @()
        $loaded = @{}
        foreach ($line in @($log -match '\[TR comet map\] loaded comet ')) {
            $text = $line -replace '.*\[TR comet map\] loaded ', ''
            if ($text -match '^comet (\d+) ') { $loaded[[int]$Matches[1]] = $text.Trim() }
        }
        foreach ($id in @($saved.Keys | Sort-Object)) {
            $same = $loaded.ContainsKey($id) -and $saved[$id] -eq $loaded[$id]
            $judged += "actions saveload $(if ($same) { 'PASS' } else { 'FAIL' }) | saved: $($saved[$id]) | loaded: $($loaded[$id])"
        }
        $back = @($log -match "\[TR comet actions\] rocket $rocketId is back to Fuel after the load$")
        $loadedRocket = @($log -match "\[TR comet actions\] loaded rocket $rocketId running Fuel")
        $judged += "actions mode $(if ($savedRocket.Count -eq 1 -and $loadedRocket.Count -eq 1 -and $back.Count -eq 1) { 'PASS' } else { 'FAIL' }) | rocket $rocketId saved running Fuel $($savedRocket.Count), read back $($loadedRocket.Count), back in Fuel $($back.Count)"

        # The same save, without the mod: the unmodded game loads it, the rocket there and idle.
        Remove-Item (Join-Path $mods 'TerraformingReloaded') -Recurse -Force
        if ($TestServer) {
            $only = "'" + (Join-Path $mods 'TRLiveCheck') + "'"
            & pwsh -NoProfile -ExecutionPolicy Bypass -Command "& '$(Join-Path $TestServerRoot 'setup.ps1')' -Mods @($only); exit `$LASTEXITCODE" | Write-Host
            if ($LASTEXITCODE -ne 0) { throw 'The test server setup failed.' }
        }
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETACTIONS = 'vanilla'; TR_LIVECHECK_COMETACTIONS_ROCKET = $rocketId } `
            { param($l) @($l -match 'LiveCheck: actions vanilla ').Count -gt 0 -and @(Get-Rows $l).Count -ge 2 } 'the unmodded game to load the save'
        $keptVanilla = Join-Path $env:TEMP 'tr-livecheck-cometactions-vanilla.log'
        $log | Set-Content $keptVanilla
        Stop-Game
        if ($log -match 'Terraforming Reloaded\] Active:') { throw 'The mod loaded in the unmodded phase.' }
        $third = @(@($log -match 'LiveCheck: actions vanilla ') | ForEach-Object { $_ -replace '.*LiveCheck: ', '' })
        $third | Write-Host
        Write-Host "  the whole log is in $keptVanilla"
        $judged += "actions unmodded $(if (@($third -match '^actions vanilla PASS').Count -eq 1) { 'PASS' } else { 'FAIL' }) | the unmodded game loaded the save with $(@(Get-Rows $log).Count) planet samples"
        $judged | Write-Host

        $problems = @($judged -match ' FAIL ')
        if ($saved.Count -lt 3) { $problems += "the mod logged $($saved.Count) comets at the save, expected 3" }
        foreach ($want in '^cut PASS', '^rig PASS', '^mineral PASS') {
            if (@($first -match $want).Count -ne 1) { $problems += "the first instance did not print one '$($want.TrimStart('^'))' line" }
        }
        if (@($first -match '^burn PASS').Count -lt 2) { $problems += 'the first instance judged fewer than two Burn cycles' }
        if (@($first -match '^fuel tick PASS .* before the save').Count -lt 6) { $problems += 'the first instance judged fewer than six Fuel ticks' }
        if (@($second -match '^fuel tick PASS .* after the load').Count -lt 4) { $problems += 'the second instance judged fewer than four Fuel ticks after the load' }
        foreach ($want in '^loaded PASS', '^launch PASS', '^done') {
            if (@($second -match $want).Count -ne 1) { $problems += "the second instance did not print one '$($want.TrimStart('^'))' line" }
        }
        if ($problems.Count -gt 0) { throw "LiveCheck FAILED: $($problems -join ' / ')" }
        Write-Host 'LiveCheck OK: a real rocket cut a comet at a real ice site by the rule while the site depleted as the game depletes it and no ice was made, rigged it with two engines from two kits, burnt a comet''s methane and oxygen into fuel two to one, cut a mineral comet, and fuelled the comet by the rule tick by tick; a save while it fuelled loaded with every comet as it was and the rocket back in Fuel, which went on by the rule; Launch sent the comet to Entry in the rule''s time; and the unmodded game loaded the same save with the rocket there and idle.'
        return
    }

    if ($CometDebug) {
        # Two instances of one world: the staging verbs and a save; the load and a Cut by the moved rocket.
        if ($TimeoutSeconds -lt 900) { $TimeoutSeconds = 900 }
        $station = 'trcometdebug'
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETDEBUG = 'make' } `
            { param($l) @($l -match 'LiveCheck: debug (phase make done|FAIL)').Count -gt 0 } 'discover, the rocket trips, fill, arrive, strand and the save'
        Assert-ModLive $log
        Start-Sleep -Seconds 20
        $made = @(Get-Content $bepLog)
        $keptMake = Join-Path $env:TEMP 'tr-livecheck-cometdebug-make.log'
        $made | Set-Content $keptMake
        Stop-Game
        $first = @(@($made -match 'LiveCheck: debug ') | ForEach-Object { $_ -replace '.*LiveCheck: debug ', '' })
        $first | Write-Host
        Write-Host "  the whole log is in $keptMake"
        $failed = @($first -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }
        $savingLine = @($first -match '^saving \| ')
        if ($savingLine.Count -ne 1 -or $savingLine[0] -notmatch '^saving \| rocket (\d+) at (.+?) \| parked (\d+) fuel (\S+) \| parked (\d+) fuel (\S+) \| stranded (\d+) share (\S+) \| stopped (\d+) flown (\S+) \| comets off \|') {
            throw 'LiveCheck FAILED: the first instance reported no saving line.'
        }
        $debugEnv = @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETDEBUG = 'load'; TR_LIVECHECK_COMETDEBUG_ROCKET = $Matches[1]; TR_LIVECHECK_COMETDEBUG_AT = $Matches[2]
            TR_LIVECHECK_COMETDEBUG_PARKED = "$($Matches[3])=$($Matches[4]);$($Matches[5])=$($Matches[6])"; TR_LIVECHECK_COMETDEBUG_STRANDED = $Matches[7]; TR_LIVECHECK_COMETDEBUG_SHARE = $Matches[8]
            TR_LIVECHECK_COMETDEBUG_STOPPED = $Matches[9]; TR_LIVECHECK_COMETDEBUG_FLOWN = $Matches[10] }
        $files = @(Get-ChildItem (Join-Path $saveDir $station) -Recurse -File -Filter '*.save' -ErrorAction SilentlyContinue)
        if ($files.Count -eq 0) { throw "LiveCheck FAILED: no save was written under saves\$station." }
        $saved = @{}
        foreach ($line in @($made -match '\[TR comet map\] saved comet ')) {
            $text = $line -replace '.*\[TR comet map\] saved ', ''
            if ($text -match '^comet (\d+) ') { $saved[[int]$Matches[1]] = $text.Trim() }
        }

        $log = Invoke-Game @('-file', 'start', $station, $World) $debugEnv `
            { param($l) @($l -match 'LiveCheck: debug (done|FAIL)').Count -gt 0 } 'the save to load with the rocket and the comets where they were, and a Cut by the moved rocket'
        Assert-ModLive $log
        $keptLoad = Join-Path $env:TEMP 'tr-livecheck-cometdebug-load.log'
        $log | Set-Content $keptLoad
        Stop-Game
        $second = @(@($log -match 'LiveCheck: debug ') | ForEach-Object { $_ -replace '.*LiveCheck: debug ', '' })
        $second | Write-Host
        Write-Host "  the whole log is in $keptLoad"
        $failed = @($second -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }

        $judged = @()
        $loaded = @{}
        foreach ($line in @($log -match '\[TR comet map\] loaded comet ')) {
            $text = $line -replace '.*\[TR comet map\] loaded ', ''
            if ($text -match '^comet (\d+) ') { $loaded[[int]$Matches[1]] = $text.Trim() }
        }
        foreach ($id in @($saved.Keys | Sort-Object)) {
            $same = $loaded.ContainsKey($id) -and $saved[$id] -eq $loaded[$id]
            $judged += "debug saveload $(if ($same) { 'PASS' } else { 'FAIL' }) | saved: $($saved[$id]) | loaded: $($loaded[$id])"
        }
        $judged | Write-Host

        $problems = @($judged -match ' FAIL ')
        if ($saved.Count -lt 4) { $problems += "the mod logged $($saved.Count) comets at the save, expected 4" }
        $rocketId = $debugEnv['TR_LIVECHECK_COMETDEBUG_ROCKET']
        if (@($made -match "\[TR comet actions\] rocket $rocketId stopped Cut: comets are off for this world").Count -ne 1) { $problems += 'the mod did not stop the rocket''s Cut once when comets went off' }
        if (@($made -match "\[TR comet actions\] saved rocket $rocketId running Cut \(idle until it goes back to it\)").Count -ne 1) { $problems += 'the save did not keep the stopped rocket''s Cut' }
        if (@($log -match "\[TR comet actions\] rocket $rocketId is back to Cut after the load$").Count -ne 1) { $problems += 'the rocket did not go back to Cut once comets were on after the load' }
        if (@($first -match '^discover PASS').Count -ne 3) { $problems += 'the first instance did not judge three discoveries' }
        if (@($first -match '^move PASS').Count -ne 3) { $problems += 'the first instance did not judge three trips ended by the verb' }
        foreach ($want in '^default off PASS', '^list PASS', '^game trip PASS', '^ground PASS', '^fill PASS', '^fill again PASS', '^arrive PASS', '^natural PASS', '^dry refused PASS', '^strand PASS', '^off PASS', '^off held PASS', '^rocket log PASS', '^phase make done') {
            if (@($first -match $want).Count -ne 1) { $problems += "the first instance did not print one '$($want.TrimStart('^'))' line" }
        }
        foreach ($want in '^loaded rocket PASS', '^loaded off PASS', '^loaded comets PASS', '^on again PASS', '^cut PASS', '^done') {
            if (@($second -match $want).Count -ne 1) { $problems += "the second instance did not print one '$($want.TrimStart('^'))' line" }
        }
        if ($problems.Count -gt 0) { throw "LiveCheck FAILED: $($problems -join ' / ')" }
        Write-Host 'LiveCheck OK: the staging verbs did what the game and the rule do: discover made one site of each kind asked for; a rocket in space had its trip ended at a site and at Entry with every field the game''s own arrival sets as the game''s own trip left them, and one on the ground was refused; fill put the game''s refuel figure of 2:1 premix in its tank, once; arrive parked a comet at Entry with the rule''s fuel left and in the sky, as one that arrived by itself, refused one short of fuel and stranded it where the rule says; and a save loaded with the rocket at its node, the comets as they were, and the moved rocket cutting by the rule.'
        return
    }

    if ($CometSky) {
        # Three instances of one world: the comet in the sky, the dish's link, the telescope and the save; the
        # load, the same sky at the same clock time, the telescope again and a storm; the same save without the mod.
        if ($TimeoutSeconds -lt 1500) { $TimeoutSeconds = 1500 }
        $station = 'trcometsky'
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETSKY = 'make' } `
            { param($l) @($l -match 'LiveCheck: sky (phase make done|FAIL)').Count -gt 0 } 'the comet to park in the sky, the dish''s link, the telescope, and the save'
        Assert-ModLive $log
        Start-Sleep -Seconds 20
        $made = @(Get-Content $bepLog)
        $keptMake = Join-Path $env:TEMP 'tr-livecheck-cometsky-make.log'
        $made | Set-Content $keptMake
        Stop-Game
        $first = @(@($made -match 'LiveCheck: sky ') | ForEach-Object { $_ -replace '.*LiveCheck: sky ', '' })
        $first | Write-Host
        Write-Host "  the whole log is in $keptMake"
        $failed = @($first -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }
        $ids = @($first -match '^ids \| comet (\d+) \| dish (\d+) \| telescope (\d+)$')
        if ($ids.Count -ne 1 -or $ids[0] -notmatch '^ids \| comet (\d+) \| dish (\d+) \| telescope (\d+)$') { throw 'LiveCheck FAILED: the first instance reported no comet, dish and telescope.' }
        $cometId = $Matches[1]; $telescopeId = $Matches[3]
        $atFirst = @($first -match '^at PASS \| clock (\S+) \| direction \(([^)]+)\)')
        if ($atFirst.Count -ne 1 -or $atFirst[0] -notmatch '^at PASS \| clock (\S+) \| direction \(([^)]+)\)') { throw 'LiveCheck FAILED: the first instance printed no direction at the chosen clock.' }
        $at = $Matches[1]; $directionFirst = $Matches[2]
        $files = @(Get-ChildItem (Join-Path $saveDir $station) -Recurse -File -Filter '*.save' -ErrorAction SilentlyContinue)
        if ($files.Count -eq 0) { throw "LiveCheck FAILED: no save was written under saves\$station." }

        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETSKY = 'load'; TR_LIVECHECK_COMETSKY_COMET = $cometId
                TR_LIVECHECK_COMETSKY_AT = $at; TR_LIVECHECK_COMETSKY_TELESCOPE = $telescopeId } `
            { param($l) @($l -match 'LiveCheck: sky (done|FAIL)').Count -gt 0 } 'the save to load, the comet back in the sky, the telescope again and a storm'
        Assert-ModLive $log
        $keptLoad = Join-Path $env:TEMP 'tr-livecheck-cometsky-load.log'
        $log | Set-Content $keptLoad
        Stop-Game
        $second = @(@($log -match 'LiveCheck: sky ') | ForEach-Object { $_ -replace '.*LiveCheck: sky ', '' })
        $second | Write-Host
        Write-Host "  the whole log is in $keptLoad"
        $failed = @($second -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }

        # Across the two instances: the same elements, and the same direction at the same clock time.
        $judged = @()
        $elementsFirst = @(@($first -match '^body PASS ') | ForEach-Object { if ($_ -match '\| elements: (.+?) \| once round') { $Matches[1] } })
        $elementsSecond = @(@($second -match '^readded PASS ') | ForEach-Object { if ($_ -match '\| elements: (.+?) \| once round') { $Matches[1] } })
        $sameElements = $elementsFirst.Count -eq 1 -and $elementsSecond.Count -eq 1 -and $elementsFirst[0] -eq $elementsSecond[0]
        $judged += "sky elements $(if ($sameElements) { 'PASS' } else { 'FAIL' }) | before the save: $($elementsFirst -join ' / ') | after the load: $($elementsSecond -join ' / ')"
        $atSecond = @(@($second -match "^at PASS \| clock $([regex]::Escape($at)) \| direction \(") | ForEach-Object { if ($_ -match 'direction \(([^)]+)\)') { $Matches[1] } })
        $sameDirection = $false
        if ($atSecond.Count -eq 1) {
            $a = @($directionFirst -split ', ' | ForEach-Object { [double]::Parse($_, [Globalization.CultureInfo]::InvariantCulture) })
            $b = @($atSecond[0] -split ', ' | ForEach-Object { [double]::Parse($_, [Globalization.CultureInfo]::InvariantCulture) })
            $sameDirection = $a.Count -eq 3 -and $b.Count -eq 3 -and @(0..2 | Where-Object { [math]::Abs($a[$_] - $b[$_]) -gt 1e-7 }).Count -eq 0
        }
        $judged += "sky direction $(if ($sameDirection) { 'PASS' } else { 'FAIL' }) | at clock ${at}: before the save ($directionFirst), after the load ($($atSecond -join ' / '))"

        # The same save, without the mod: the unmodded game loads it, the telescope there and no comet in the sky.
        Remove-Item (Join-Path $mods 'TerraformingReloaded') -Recurse -Force
        if ($TestServer) {
            $only = "'" + (Join-Path $mods 'TRLiveCheck') + "'"
            & pwsh -NoProfile -ExecutionPolicy Bypass -Command "& '$(Join-Path $TestServerRoot 'setup.ps1')' -Mods @($only); exit `$LASTEXITCODE" | Write-Host
            if ($LASTEXITCODE -ne 0) { throw 'The test server setup failed.' }
        }
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETSKY = 'vanilla'; TR_LIVECHECK_COMETSKY_TELESCOPE = $telescopeId } `
            { param($l) @($l -match 'LiveCheck: sky vanilla ').Count -gt 0 -and @(Get-Rows $l).Count -ge 2 } 'the unmodded game to load the save'
        $keptVanilla = Join-Path $env:TEMP 'tr-livecheck-cometsky-vanilla.log'
        $log | Set-Content $keptVanilla
        Stop-Game
        if ($log -match 'Terraforming Reloaded\] Active:') { throw 'The mod loaded in the unmodded phase.' }
        $third = @(@($log -match 'LiveCheck: sky vanilla ') | ForEach-Object { $_ -replace '.*LiveCheck: ', '' })
        $third | Write-Host
        Write-Host "  the whole log is in $keptVanilla"
        $judged += "sky unmodded $(if (@($third -match '^sky vanilla PASS').Count -eq 1) { 'PASS' } else { 'FAIL' }) | the unmodded game loaded the save with $(@(Get-Rows $log).Count) planet samples"
        $judged | Write-Host

        $problems = @($judged -match ' FAIL ')
        foreach ($want in '^body PASS', '^frame PASS', '^link PASS', '^sighting PASS', '^sighted lock PASS', '^sighted follow PASS', '^telescope PASS', '^at PASS') {
            if (@($first -match $want).Count -ne 1) { $problems += "the first instance did not print one '$($want.TrimStart('^'))' line" }
        }
        foreach ($want in '^readded PASS', '^at PASS', '^relock PASS', '^storm PASS', '^storm sighting PASS', '^done') {
            if (@($second -match $want).Count -ne 1) { $problems += "the second instance did not print one '$($want.TrimStart('^'))' line" }
        }
        if ($problems.Count -gt 0) { throw "LiveCheck FAILED: $($problems -join ' / ')" }
        Write-Host 'LiveCheck OK: a comet parked at Entry went into the game''s sky as a body circling the planet with the rule''s orbit, where the rule puts it; the rule''s frame put the Sun where the game''s sky does; a Satellite dish pointed at the comet held the link, and the Map motherboard''s icon was the sky rule''s point under it; a Ground Telescope turned off the comet read its bearing and its angle from straight up to 5 degrees, and turned to those every frame locked onto it and followed it; aimed by its own logic values at the rule''s bearing it locked onto the comet and read back the rule''s orbit; after a save and a load it was back with the same elements and in the same place at the same clock time, the telescope locked again, and a storm blanked the orbit readings and the sighting while the lock stayed; and the unmodded game loaded the same save.'
        return
    }

    if ($CometLand) {
        # Three instances of one world: a burn too short refused, four comets brought down, three landing and the fourth saved in its fall;
        # the load, the fall landing at the same clock time; the same save without the mod.
        if ($TimeoutSeconds -lt 2400) { $TimeoutSeconds = 2400 }
        $station = 'trcometland'
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETLAND = 'make' } `
            { param($l) @($l -match 'LiveCheck: land (phase make done|FAIL)').Count -gt 0 } 'five comets to park, three brought down to land, and a save in the fourth''s fall'
        Assert-ModLive $log
        # Stopped well inside the fall, so the save is all the second instance has of it.
        Start-Sleep -Seconds 5
        $made = @(Get-Content $bepLog)
        $keptMake = Join-Path $env:TEMP 'tr-livecheck-cometland-make.log'
        $made | Set-Content $keptMake
        Stop-Game
        $first = @(@($made -match 'LiveCheck: land ') | ForEach-Object { $_ -replace '.*LiveCheck: land ', '' })
        $first | Write-Host
        Write-Host "  the whole log is in $keptMake"
        $failed = @($first -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }
        $ids = @($first -match '^ids \| falling (\d+) \| parked (\d+) \| rocket (\d+) \| telescope (\d+) \| impact (\S+)$')
        if ($ids.Count -ne 1 -or $ids[0] -notmatch '^ids \| falling (\d+) \| parked (\d+) \| rocket (\d+) \| telescope (\d+) \| impact (\S+)$') { throw 'LiveCheck FAILED: the first instance reported no falling comet, parked comet, rocket and telescope.' }
        $falling = $Matches[1]; $parked = $Matches[2]; $rocketId = $Matches[3]; $telescopeId = $Matches[4]; $impact = $Matches[5]
        $files = @(Get-ChildItem (Join-Path $saveDir $station) -Recurse -File -Filter '*.save' -ErrorAction SilentlyContinue)
        if ($files.Count -eq 0) { throw "LiveCheck FAILED: no save was written under saves\$station." }

        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETLAND = 'load'; TR_LIVECHECK_COMETLAND_FALLING = $falling
                TR_LIVECHECK_COMETLAND_PARKED = $parked; TR_LIVECHECK_COMETLAND_IMPACT = $impact; TR_LIVECHECK_COMETLAND_TELESCOPE = $telescopeId } `
            { param($l) @($l -match 'LiveCheck: land (done|FAIL)').Count -gt 0 } 'the save to load and the fall to land at the clock time it was saved to'
        Assert-ModLive $log
        $loaded = @($log)
        $keptLoad = Join-Path $env:TEMP 'tr-livecheck-cometland-load.log'
        $loaded | Set-Content $keptLoad
        Stop-Game
        $second = @(@($loaded -match 'LiveCheck: land ') | ForEach-Object { $_ -replace '.*LiveCheck: land ', '' })
        $second | Write-Host
        Write-Host "  the whole log is in $keptLoad"
        $failed = @($second -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }

        # Across the instances and from the mod's own lines.
        $judged = @()
        $warnFirst = @(@($made -match '\[TR comet land\] warning \| ') | ForEach-Object { $_ -replace '.*\[TR comet land\] warning \| ', '' })
        $warnSecond = @(@($loaded -match '\[TR comet land\] warning \| ') | ForEach-Object { $_ -replace '.*\[TR comet land\] warning \| ', '' })
        foreach ($burn in @($first -match '^burn [A-D] PASS ')) {
            if ($burn -notmatch '^burn ([A-D]) PASS \| comet (\d+) \| .* \| lands \((\S+), (\S+), (\S+)\) at clock (\S+) after (\S+) s[,|]') { $judged += "warning ? FAIL | a burn line this run cannot read: $burn"; continue }
            $which = $Matches[1]; $comet = $Matches[2]; $x = $Matches[3]; $y = $Matches[4]; $z = $Matches[5]; $clock = $Matches[6]; $fall = [double]::Parse($Matches[7], [Globalization.CultureInfo]::InvariantCulture)
            $mine = @($warnFirst -match "^comet $comet \| lands in (\S+) s, at clock $([regex]::Escape($clock)) \| at \($([regex]::Escape($x)), $([regex]::Escape($y)), $([regex]::Escape($z))\) \|")
            $ok = $false
            if ($mine.Count -eq 1 -and $mine[0] -match '^comet \d+ \| lands in (\S+) s,') {
                $seconds = [double]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture)
                $ok = $seconds -le $fall -and $seconds -ge ($fall - 1.0)
            }
            $judged += "warning $which $(if ($ok) { 'PASS' } else { 'FAIL' }) | comet $comet lands at clock $clock at ($x, $y, $z) after $fall s | warned: $($mine -join ' / ')"
        }
        $warnD = @($warnSecond -match "^comet $falling \| lands in (\S+) s, at clock $([regex]::Escape($impact)) \|")
        $judged += "warning after the load $(if ($warnD.Count -eq 1) { 'PASS' } else { 'FAIL' }) | comet $falling, landing at clock ${impact}: $($warnD -join ' / ')"
        foreach ($which in 'A', 'B', 'C') {
            $burn = @($first -match "^burn $which PASS \| comet (\d+) ")
            $comet = if ($burn.Count -eq 1 -and $burn[0] -match "^burn $which PASS \| comet (\d+) ") { $Matches[1] } else { '?' }
            $left = @($made -match "\[TR comet sky\] comet $comet left the sky, at the game tick's main-thread moment")
            $judged += "left the sky $which $(if ($left.Count -eq 1) { 'PASS' } else { 'FAIL' }) | the mod's own line for comet ${comet}: $($left.Count)"
        }
        $thrown = @(@($made) + @($loaded) | Where-Object { $_ -match "IndexOutOfRangeException|index '\d+' out of range|Collection was modified" })
        $judged += "no throw $(if ($thrown.Count -eq 0) { 'PASS' } else { 'FAIL' }) | lines naming an index out of range or a list changed under a reader: $($thrown.Count) $($thrown | Select-Object -First 3)"
        $gasFirst = @(@($first -match '^falling PASS ') | ForEach-Object { if ($_ -match '\| gases (\S+) \|') { $Matches[1] } })
        $gasSecond = @(@($second -match '^loaded PASS ') | ForEach-Object { if ($_ -match '\| gases (\S+) \|') { $Matches[1] } })
        $sameGas = $gasFirst.Count -eq 1 -and $gasSecond.Count -eq 1 -and $gasFirst[0] -eq $gasSecond[0]
        $judged += "fall across the save $(if ($sameGas) { 'PASS' } else { 'FAIL' }) | gases at the save: $($gasFirst -join ' / ') | after the load: $($gasSecond -join ' / ')"

        # The same save, without the mod: the unmodded game loads it, a comet falling and one parked.
        Remove-Item (Join-Path $mods 'TerraformingReloaded') -Recurse -Force
        if ($TestServer) {
            $only = "'" + (Join-Path $mods 'TRLiveCheck') + "'"
            & pwsh -NoProfile -ExecutionPolicy Bypass -Command "& '$(Join-Path $TestServerRoot 'setup.ps1')' -Mods @($only); exit `$LASTEXITCODE" | Write-Host
            if ($LASTEXITCODE -ne 0) { throw 'The test server setup failed.' }
        }
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETLAND = 'vanilla'; TR_LIVECHECK_COMETLAND_TELESCOPE = $telescopeId; TR_LIVECHECK_COMETLAND_ROCKET = $rocketId } `
            { param($l) @($l -match 'LiveCheck: land vanilla ').Count -gt 0 -and @(Get-Rows $l).Count -ge 2 } 'the unmodded game to load the save'
        $keptVanilla = Join-Path $env:TEMP 'tr-livecheck-cometland-vanilla.log'
        $log | Set-Content $keptVanilla
        Stop-Game
        if ($log -match 'Terraforming Reloaded\] Active:') { throw 'The mod loaded in the unmodded phase.' }
        $third = @(@($log -match 'LiveCheck: land vanilla ') | ForEach-Object { $_ -replace '.*LiveCheck: ', '' })
        $third | Write-Host
        Write-Host "  the whole log is in $keptVanilla"
        $judged += "land unmodded $(if (@($third -match '^land vanilla PASS').Count -eq 1) { 'PASS' } else { 'FAIL' }) | the unmodded game loaded the save, a comet falling and one parked, with $(@(Get-Rows $log).Count) planet samples"
        $judged | Write-Host

        $problems = @($judged -match ' FAIL ')
        foreach ($want in '^too far PASS', '^burn A PASS', '^sky A PASS', '^impact A PASS', '^burn B PASS', '^sky B PASS', '^impact B PASS', '^burn C PASS', '^sky C PASS', '^impact C PASS', '^band PASS', '^burn D PASS', '^falling PASS') {
            if (@($first -match $want).Count -ne 1) { $problems += "the first instance did not print one '$($want.TrimStart('^'))' line" }
        }
        foreach ($want in '^loaded PASS', '^impact D PASS', '^done') {
            if (@($second -match $want).Count -ne 1) { $problems += "the second instance did not print one '$($want.TrimStart('^'))' line" }
        }
        if (@($judged -match '^warning [A-D] PASS').Count -ne 4) { $problems += 'not every burn warned with its fall and where it lands' }
        if ($problems.Count -gt 0) { throw "LiveCheck FAILED: $($problems -join ' / ')" }
        Write-Host 'LiveCheck OK: a throw a comet''s fuel cannot give was refused and cost nothing; four comets came down by terraform comet down, each committed at the point under it laid on the map from the world''s origin and landing 50 m further along its bearing for every m/s thrown, on the fuel the rocket rule says, one thrown past the map''s edge into the band where it hit nothing; a mineral comet took the rule''s moles of the planet''s air in its own proportions; each left the map at once and the sky at the game tick''s main-thread moment, a Rocket Celestial Tracker on it set back and nothing thrown; every burn warned with the fall''s seconds and where it lands; each ice comet gave the planet its arriving moles exactly, every landing with the stored heat in kelvin unchanged; a save during a fall loaded to land at the same clock time, its event made again and its gas delivered once; and the unmodded game loaded that save with a comet falling and one parked.'
        return
    }

    if ($CometFireControl) {
        # Three instances of one world: the link, the engines only while linked, six burns landed or left parked,
        # and a save in the seventh; the load, the burn going on to land; the same save without the mod.
        if ($TimeoutSeconds -lt 7200) { $TimeoutSeconds = 7200 }
        $station = 'trcometfire'
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETFIRE = 'make' } `
            { param($l) @($l -match 'LiveCheck: fire (phase make done|FAIL)').Count -gt 0 } 'the link, six burns, and a save in the seventh'
        Assert-ModLive $log
        Start-Sleep -Seconds 3
        $made = @(Get-Content $bepLog)
        $keptMake = Join-Path $env:TEMP 'tr-livecheck-cometfire-make.log'
        $made | Set-Content $keptMake
        Stop-Game
        $first = @(@($made -match 'LiveCheck: fire ') | ForEach-Object { $_ -replace '.*LiveCheck: fire ', '' })
        $first | Write-Host
        Write-Host "  the whole log is in $keptMake"
        $failed = @($first -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }
        $pattern = '^ids \| comet (\d+) \| dish (\d+) \| fuel at start (\S+) \| kg (\S+) \| engines (\d+) \| orientation (\S+) \| track (\S+)$'
        $ids = @($first -match $pattern)
        if ($ids.Count -ne 1 -or $ids[0] -notmatch $pattern) { throw 'LiveCheck FAILED: the first instance reported no comet burning at the save and no dish.' }
        $comet = $Matches[1]; $dish = $Matches[2]; $fuel = $Matches[3]; $kg = $Matches[4]; $engines = $Matches[5]; $orientation = $Matches[6]; $track = $Matches[7]
        $files = @(Get-ChildItem (Join-Path $saveDir $station) -Recurse -File -Filter '*.save' -ErrorAction SilentlyContinue)
        if ($files.Count -eq 0) { throw "LiveCheck FAILED: no save was written under saves\$station." }

        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETFIRE = 'load'; TR_LIVECHECK_COMETFIRE_COMET = $comet
                TR_LIVECHECK_COMETFIRE_DISH = $dish; TR_LIVECHECK_COMETFIRE_FUEL = $fuel; TR_LIVECHECK_COMETFIRE_ORIENTATION = $orientation
                TR_LIVECHECK_COMETFIRE_TRACK = $track; TR_LIVECHECK_COMETFIRE_KG = $kg; TR_LIVECHECK_COMETFIRE_ENGINES = $engines } `
            { param($l) @($l -match 'LiveCheck: fire (done|FAIL)').Count -gt 0 } 'the save to load and the burn to go on and land'
        Assert-ModLive $log
        $loaded = @($log)
        $keptLoad = Join-Path $env:TEMP 'tr-livecheck-cometfire-load.log'
        $loaded | Set-Content $keptLoad
        Stop-Game
        $second = @(@($loaded -match 'LiveCheck: fire ') | ForEach-Object { $_ -replace '.*LiveCheck: fire ', '' })
        $second | Write-Host
        Write-Host "  the whole log is in $keptLoad"
        $failed = @($second -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }

        # Across the instances, from the mod's own lines: the burn and the dish's order as saved and as loaded.
        $judged = @()
        $savedBurn = @(@($made -match "\[TR comet fire\] saved burn of comet $comet \|") | ForEach-Object { $_ -replace '.*\[TR comet fire\] saved burn of comet ', '' })
        $loadedBurn = @(@($loaded -match "\[TR comet fire\] loaded burn of comet $comet \|") | ForEach-Object { $_ -replace '.*\[TR comet fire\] loaded burn of comet ', '' })
        $sameBurn = $savedBurn.Count -ge 1 -and $loadedBurn.Count -eq 1 -and $savedBurn[-1] -eq $loadedBurn[0]
        $judged += "burn across the save $(if ($sameBurn) { 'PASS' } else { 'FAIL' }) | saved: $($savedBurn | Select-Object -Last 1) | loaded: $($loadedBurn -join ' / ')"
        $savedOrder = @(@($made -match "\[TR comet fire\] saved dish $dish's order: ") | ForEach-Object { $_ -replace ".*\[TR comet fire\] saved dish $dish's order: ", '' })
        $loadedOrder = @(@($loaded -match "\[TR comet fire\] loaded dish $dish's order: ") | ForEach-Object { $_ -replace ".*\[TR comet fire\] loaded dish $dish's order: ", '' })
        $sameOrder = $savedOrder.Count -ge 1 -and $loadedOrder.Count -eq 1 -and $savedOrder[-1] -eq $loadedOrder[0] -and $loadedOrder[0] -match '^throttle 100, '
        $judged += "order across the save $(if ($sameOrder) { 'PASS' } else { 'FAIL' }) | saved: $($savedOrder | Select-Object -Last 1) | loaded: $($loadedOrder -join ' / ')"
        $back = @($loaded -match "\[TR comet fire\] comet $comet's burn goes on from clock ")
        $judged += "burn back on the clock $(if ($back.Count -eq 1) { 'PASS' } else { 'FAIL' }) | the mod's own line: $($back.Count)"
        $thrown = @(@($made) + @($loaded) | Where-Object { $_ -match "IndexOutOfRangeException|index '\d+' out of range|Collection was modified|NullReferenceException" -and $_ -match 'TR comet|TerraformingReloaded' })
        $judged += "no throw $(if ($thrown.Count -eq 0) { 'PASS' } else { 'FAIL' }) | lines naming a throw in the mod's comet code: $($thrown.Count) $($thrown | Select-Object -First 3)"

        # The same save, without the mod: the unmodded game loads it, a comet burning and three parked.
        Remove-Item (Join-Path $mods 'TerraformingReloaded') -Recurse -Force
        if ($TestServer) {
            $only = "'" + (Join-Path $mods 'TRLiveCheck') + "'"
            & powershell -NoProfile -ExecutionPolicy Bypass -Command "& '$(Join-Path $TestServerRoot 'setup.ps1')' -Mods @($only); exit `$LASTEXITCODE" | Write-Host
            if ($LASTEXITCODE -ne 0) { throw 'The test server setup failed.' }
        }
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETFIRE = 'vanilla'; TR_LIVECHECK_COMETFIRE_DISH = $dish } `
            { param($l) @($l -match 'LiveCheck: fire vanilla ').Count -gt 0 -and @(Get-Rows $l).Count -ge 2 } 'the unmodded game to load the save'
        $keptVanilla = Join-Path $env:TEMP 'tr-livecheck-cometfire-vanilla.log'
        $log | Set-Content $keptVanilla
        Stop-Game
        if ($log -match 'Terraforming Reloaded\] Active:') { throw 'The mod loaded in the unmodded phase.' }
        $third = @(@($log -match 'LiveCheck: fire vanilla ') | ForEach-Object { $_ -replace '.*LiveCheck: ', '' })
        $third | Write-Host
        Write-Host "  the whole log is in $keptVanilla"
        $judged += "fire unmodded $(if (@($third -match '^fire vanilla PASS').Count -eq 1) { 'PASS' } else { 'FAIL' }) | the unmodded game loaded the save, a comet burning and the rest parked, with $(@(Get-Rows $log).Count) planet samples"
        $judged | Write-Host

        $problems = @($judged -match ' FAIL ')
        foreach ($want in '^link off PASS', '^link edge PASS', '^link on PASS', '^link unpowered PASS', '^link repowered PASS', '^no link no burn PASS', '^burn A PASS', '^impact A PASS', '^burn B PASS', '^impact B PASS', '^short C PASS', '^burn H PASS', '^impact H PASS', '^burn O PASS', '^impact O PASS', '^burn E PASS', '^impact E PASS', '^band E PASS', '^saving ') {
            if (@($first -match $want).Count -ne 1) { $problems += "the first instance did not print one '$($want.TrimStart('^'))' line" }
        }
        foreach ($want in '^burn D PASS', '^impact D PASS', '^done') {
            if (@($second -match $want).Count -ne 1) { $problems += "the second instance did not print one '$($want.TrimStart('^'))' line" }
        }
        if (@($second -match '^loaded burn PASS').Count -ne 1 -and @($second -match '^loaded burn ended at once').Count -ne 1) { $problems += "the second instance did not print one 'loaded burn PASS' line" }
        if ($problems.Count -gt 0) { throw "LiveCheck FAILED: $($problems -join ' / ')" }
        Write-Host 'LiveCheck OK: a Small Satellite dish at 200 W held the link with a parked comet only when pointed within 5 degrees of it and powered, reading out the dish''s own rule and drawing the point under it from the dish, read out as TargetX and TargetZ, which followed the Map motherboard''s icon through every burn; Throttle on a dish off the comet ran no engines and spent no fuel; a burn pushing back along the comet''s track committed it at the point under it, laid on the map from the dish, and threw it along its bearing 50 m for every m/s after that, the Map motherboard''s icon in its last frame the rule''s for a burn ending then; a throw cut short by the dish turning away landed on the same line, short; a burn too short to commit a comet left it parked with the rule''s fuel; a comet committed as it set started down near the map''s edge, one committed at the highest pass near the dish; a throw past the map''s edge landed in the band and broke nothing; a save during a committed throw loaded with the burn as saved and the dish''s order kept, and the burn went on to land where the rule puts it; and the unmodded game loaded that save.'
        return
    }

    if ($CometZones) {
        # Two instances of one world: a console comet and a rocket comet, each landing by a line of real structures
        # judged against the table; the load, every structure as it was at the save.
        if ($TimeoutSeconds -lt 2400) { $TimeoutSeconds = 2400 }
        $station = 'trcometzones'
        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETZONES = 'make' } `
            { param($l) @($l -match 'LiveCheck: zones (phase make done|FAIL)').Count -gt 0 } 'a console comet and a rocket comet to land by their lines of structures, and the save'
        Assert-ModLive $log
        Start-Sleep -Seconds 10
        $made = @(Get-Content $bepLog)
        $keptMake = Join-Path $env:TEMP 'tr-livecheck-cometzones-make.log'
        $made | Set-Content $keptMake
        Stop-Game
        $first = @(@($made -match 'LiveCheck: zones ') | ForEach-Object { $_ -replace '.*LiveCheck: zones ', '' })
        $first | Write-Host
        Write-Host "  the whole log is in $keptMake"
        $failed = @($first -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }
        $ids = @($first -match '^ids \| (\S+)$')
        if ($ids.Count -ne 1 -or $ids[0] -notmatch '^ids \| (\S+)$') { throw 'LiveCheck FAILED: the first instance reported no structures.' }
        $idList = $Matches[1]
        $files = @(Get-ChildItem (Join-Path $saveDir $station) -Recurse -File -Filter '*.save' -ErrorAction SilentlyContinue)
        if ($files.Count -eq 0) { throw "LiveCheck FAILED: no save was written under saves\$station." }

        $log = Invoke-Game @('-file', 'start', $station, $World) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_COMETZONES = 'load'; TR_LIVECHECK_COMETZONES_IDS = $idList } `
            { param($l) @($l -match 'LiveCheck: zones (done|FAIL)').Count -gt 0 } 'the save to load and every structure to be read back'
        Assert-ModLive $log
        $loaded = @($log)
        $keptLoad = Join-Path $env:TEMP 'tr-livecheck-cometzones-load.log'
        $loaded | Set-Content $keptLoad
        Stop-Game
        $second = @(@($loaded -match 'LiveCheck: zones ') | ForEach-Object { $_ -replace '.*LiveCheck: zones ', '' })
        $second | Write-Host
        Write-Host "  the whole log is in $keptLoad"
        $failed = @($second -match '^FAIL')
        if ($failed.Count -gt 0) { throw "LiveCheck FAILED: $($failed -join ' / ')" }

        # Across the instances: every structure as it was at the save.
        $judged = @()
        $atSave = @{}
        foreach ($line in @($first -match '^state \| ')) {
            if ($line -match '^(state \| (\d+) \| \w+ \| burn \S+ \| brute \S+)') { $atSave[$Matches[2]] = $Matches[1] }
        }
        $afterLoad = @{}
        foreach ($line in @($second -match '^state \| ')) {
            if ($line -match '^(state \| (\d+) \| \w+ \| burn \S+ \| brute \S+)') { $afterLoad[$Matches[2]] = $Matches[1] }
        }
        $expectedIds = @($idList -split ',')
        foreach ($id in $expectedIds) {
            $same = $atSave.ContainsKey($id) -and $afterLoad.ContainsKey($id) -and $atSave[$id] -eq $afterLoad[$id]
            $judged += "kept $(if ($same) { 'PASS' } else { 'FAIL' }) | structure $id | at the save: $($atSave[$id]) | after the load: $($afterLoad[$id])"
        }
        $judged += "kept all $(if ($expectedIds.Count -gt 0 -and $atSave.Count -eq $expectedIds.Count -and $afterLoad.Count -eq $expectedIds.Count) { 'PASS' } else { 'FAIL' }) | $($expectedIds.Count) structures, $($atSave.Count) read at the save, $($afterLoad.Count) after the load"
        $passLines = @($made -match '\[TR comet\] event \d+ impact at .*zones in one pass over ')
        $judged += "pass logged $(if ($passLines.Count -eq 2) { 'PASS' } else { 'FAIL' }) | the mod's own line for each impact's pass: $($passLines.Count) $(@($passLines | ForEach-Object { if ($_ -match 'zones in one pass over (\d+) structures and (\d+) players in (\S+) ms') { "$($Matches[1]) structures in $($Matches[3]) ms" } }) -join ' / ')"
        $thrown = @(@($made) + @($loaded) | Where-Object { $_ -match '\[TR comet\] (stopped|a moment of the impact failed)' })
        $judged += "no throw $(if ($thrown.Count -eq 0) { 'PASS' } else { 'FAIL' }) | lines of an impact that stopped or a moment that failed: $($thrown.Count) $($thrown | Select-Object -First 3)"
        # A structure the game cannot take out of its cell throws in StructuralArray.Clear when it goes (bt, stage 8).
        $gridLoaded = @($loaded | Where-Object { $_ -match 'StructuralArray\.Clear' })
        $judged += "no grid throw after the load $(if ($gridLoaded.Count -eq 0) { 'PASS' } else { 'FAIL' }) | lines naming StructuralArray.Clear in the second instance: $($gridLoaded.Count)"
        $judged | Write-Host

        $problems = @($judged -match ' FAIL ')
        foreach ($case in 'C', 'R') {
            foreach ($want in "^built $case ", "^rocks $case PASS", "^pass $case PASS") {
                if (@($first -match $want).Count -ne 1) { $problems += "the first instance did not print one '$($want.TrimStart('^'))' line" }
            }
            $structures = @($first -match "^structure $case ")
            if ($structures.Count -lt 20 -or @($structures -match "^structure $case PASS").Count -ne $structures.Count) { $problems += "case ${case}: $($structures.Count) structures judged, not all PASS" }
        }
        foreach ($want in '^grid edge PASS', '^grid throws PASS', '^place S PASS', '^place P PASS', '^rocket PASS') {
            if (@($first -match $want).Count -ne 1) { $problems += "the first instance did not print one '$($want.TrimStart('^'))' line" }
        }
        foreach ($case in 'V', 'T') {
            if (@($first -match "^place $case (PASS|skipped)").Count -ne 1) { $problems += "the first instance did not print one 'place $case PASS' or 'skipped' line" }
        }
        if (@($second -match '^done').Count -ne 1) { $problems += "the second instance did not print one 'done' line" }
        if ($problems.Count -gt 0) { throw "LiveCheck FAILED: $($problems -join ' / ')" }
        Write-Host 'LiveCheck OK: a console comet asked to land nearer than is safe came down at the falling rocks'' reach, one asked past where its fireball is seen came in to there, a preview landed where it was asked, and one too big to be both safe and seen landed at its safe distance out of sight, each reply saying so; a console comet and a comet brought down by rocket, thrown from the point under it to a target, each landed by a line of real structures, the rocket comet on its target; ground zero destroyed what stood in it whatever its limit, the fireball burned what stood in it by the stated amount, the wave broke, creaked or left each by its own limit, rocks came down only on places in the falling rocks, as the rule gives for the places the pass found, the nearest taking the cap, and did a rock''s damage there and nowhere else; each impact was one pass over every structure in the world; and every structure was as it was at the save after the load.'
        return
    }

    if ($PlanetBurn) {
        # The planet's air burns: one launch per case and switch position, judged by the driver.
        $runs = @(if ($BurnCase -gt 0) { [pscustomobject]@{ Case = $BurnCase; On = -not $BurnOff } } else {
            @(@{ Case = 1; On = $true }, @{ Case = 1; On = $false }, @{ Case = 2; On = $true }, @{ Case = 2; On = $false },
              @{ Case = 3; On = $true }, @{ Case = 4; On = $true }, @{ Case = 4; On = $false }, @{ Case = 5; On = $true }, @{ Case = 5; On = $false }) | ForEach-Object { [pscustomobject]$_ }
        })
        # Waiting for day or night, then the run itself, at the game's half-second tick.
        $perRun = [int](($BurnTicks + 4000 + 600) * 0.6 + 300)
        if ($TimeoutSeconds -lt $perRun) { $TimeoutSeconds = $perRun }
        $verdicts = @()
        foreach ($run in $runs) {
            $world = if ($run.Case -eq 4) { 'Mars2' } else { 'Vulcan2' }
            $switch = if ($run.On) { 'on' } else { 'off' }
            $environment = @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_BURN_CASE = "$($run.Case)"; TR_LIVECHECK_BURN_SWITCH = $switch
                TR_LIVECHECK_BURN_TICK = '30'; TR_LIVECHECK_BURN_TICKS = "$BurnTicks"; TR_LIVECHECK_DAYSPEED = $DaySpeed.ToString([cultureinfo]::InvariantCulture) }
            $log = Invoke-Game @('-new', $world) $environment { param($l) @($l -match 'LiveCheck: burn done').Count -gt 0 } "planet burn case $($run.Case) $switch on $world"
            Assert-ModLive $log
            $kept = Join-Path $env:TEMP ("tr-livecheck-burn-{0}-{1}.log" -f $run.Case, $switch)
            $log | Set-Content $kept
            Stop-Game
            $lines = @($log -match 'LiveCheck: burn (setup|release|switch|case|FAIL)') | ForEach-Object { $_ -replace '.*LiveCheck: ', '' }
            $lines | Write-Host
            Write-Host "  every tick's reading is in $kept"
            $verdict = @($lines -match '^burn (case \d (on|off) (PASS|FAIL)|FAIL)')
            if ($verdict.Count -eq 0) { $verdicts += "case $($run.Case) $switch gave no verdict" }
            elseif ($verdict[0] -notmatch 'PASS') { $verdicts += $verdict[0] }
        }
        if ($verdicts.Count -gt 0) { throw "LiveCheck FAILED: $($verdicts -join ' / ')" }
        Write-Host "LiveCheck OK: $($runs.Count) planet burn run(s) passed."
        return
    }

    if ($MenuPressure) {
        # D16. The new-game menu divides a world's moles by its unscaled volume, so the mix it builds
        # must be the shipped planet even while a resized one is being played.
        $log = Invoke-Game @('-new', 'Mars2') @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_MENUMIX = '1' } `
            { param($l) @($l -match 'LiveCheck: menumix ').Count -gt 0 -and @($l -match 'LiveCheck: cmd status').Count -gt 0 } 'the new-game menu mix'
        Assert-ModLive $log
        $line = @($log -match 'LiveCheck: menumix ')[0] -replace '.*LiveCheck: ', ''
        Write-Host $line
        if ($line -notmatch 'menu ([\d.]+) mol in ([\d.]+) L \| live ([\d.]+) mol in ([\d.]+) L \| \d+ outdoor cells \| shipped volume ([\d.]+) L') {
            throw "LiveCheck FAILED: the driver could not build the menu's mix: $line"
        }
        $menuMoles = [double]$Matches[1]; $menuLitres = [double]$Matches[2]
        $liveMoles = [double]$Matches[3]; $liveLitres = [double]$Matches[4]; $shippedLitres = [double]$Matches[5]
        $answers = @($log -match 'LiveCheck: cmd ') | ForEach-Object { $_ -replace '.*LiveCheck: cmd ', '' }
        $sizeLine = @($answers -match 'planet size: ([\d.]+) of shipped')
        if ($sizeLine.Count -eq 0) { throw 'LiveCheck FAILED: status did not report the planet size.' }
        $size = [double]($sizeLine[0] -replace '.*planet size: ([\d.]+) of shipped.*', '$1')
        Write-Host ("planet size {0}: menu {1:N3} mol in {2:N0} L, live {3:N3} mol in {4:N0} L" -f $size, $menuMoles, $menuLitres, $liveMoles, $liveLitres)
        $problems = @()
        if ([math]::Abs($menuMoles - 45594999.269) -gt 1.0) { $problems += 'the menu mix is not the shipped planet' }
        if ([math]::Abs($menuLitres - $shippedLitres) -gt 1.0) { $problems += 'the menu mix is not the shipped volume' }
        # The live figure is the planet plus its outdoor cells, so it is the whole share, not the tank.
        if ([math]::Abs($liveMoles - 45594999.269 * $size) -gt 1.0) { $problems += 'the planet being played is not the size the setting says' }
        if ([math]::Abs($liveLitres - $shippedLitres * $size) -gt [math]::Max(1.0, $shippedLitres * $size * 1e-6)) { $problems += 'the played planet is not the volume the setting says' }
        if ($problems.Count -gt 0) { throw ('LiveCheck FAILED: ' + ($problems -join '; ')) }
        Write-Host 'LiveCheck OK: the menu sees the shipped planet while a resized one is played.'
        return
    }

    if ($Rescale) {
        # 'terraform size <share> confirm'. Planet size is what a player picks before they know what
        # it means, so it can be changed on the planet being played. What that must not touch is the
        # air: the mix per outdoor cell, the pressure and both heat offsets have to come out where
        # they were, while the planet behind them scales whole.
        #
        # The share is measured off the planet by the driver (-RescaleBy times its present size), so
        # it can never be the share the planet already is: an absolute default silently became a
        # no-op whenever the config happened to match it, and the run then judged a rescale that had
        # correctly refused to happen.
        $environment = @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_RESCALE_TICK = '30' }
        if ($RescaleTo -gt 0) { $environment.TR_LIVECHECK_RESCALE = $RescaleTo.ToString([cultureinfo]::InvariantCulture) }
        else { $environment.TR_LIVECHECK_RESCALE_BY = $RescaleBy.ToString([cultureinfo]::InvariantCulture) }
        # Waits for a sample taken after the last rescale as well, so a planet that stopped ticking
        # under them shows up as a timeout here rather than as an empty check below.
        $log = Invoke-Game @('-new', 'Mars2') $environment `
            { param($l)
              $done = @($l -match 'LiveCheck: rescale done ')
              if ($done.Count -eq 0) { return $false }
              $tick = if ($done[0] -match '\| tick (\d+)') { [int]$Matches[1] } else { 0 }
              @(Get-Rows $l | Where-Object { $_.Tick -gt $tick }).Count -ge 1 } 'the planet rescale'
        Assert-ModLive $log
        $askedLine = @($log -match 'LiveCheck: rescale asking for ')
        if ($askedLine.Count -eq 0) { throw 'LiveCheck FAILED: the driver never chose a share to ask for.' }
        if ($askedLine[0] -notmatch 'asking for ([\d.E+-]+) of shipped at tick \d+ \| planet is ([\d.E+-]+) \| factor ([\d.E+-]+)') {
            throw "LiveCheck FAILED: could not read the share asked for: $($askedLine[0])"
        }
        $asked = [double]$Matches[1]; $factor = [double]$Matches[3]
        if ([math]::Abs($factor - 1) -lt 1e-6) { throw "LiveCheck FAILED: the share asked for is the size the planet already is, so this run would prove nothing." }
        $before = Get-Rescale $log 'before'
        $after = Get-Rescale $log 'after'
        $answers = @($log -match 'LiveCheck: cmd ') | ForEach-Object { $_ -replace '.*LiveCheck: cmd ', '' }
        $answers | ForEach-Object { Write-Host ("cmd " + $_.Substring(0, [math]::Min(200, $_.Length))) }
        $sizes = @(@($answers -match 'planet size: ([\d.]+) of shipped') | ForEach-Object { [double]($_ -replace '.*planet size: ([\d.]+) of shipped.*', '$1') })
        if ($sizes.Count -lt 2) { throw 'LiveCheck FAILED: status did not report the planet size both before and after.' }
        Write-Host ("planet size {0} -> {1}, so everything the rescale moves must move by {2}" -f $sizes[0], $sizes[-1], $factor)
        Write-Host ("before: volume {0:N0} L, {1:N3} mol, caps {2:N3}, clouds {3:N3}, P {4:0.00000} kPa, latent {5:0.00000} K, external {6:0.00000} K" -f $before.Volume, $before.Mol, $before.Caps, $before.Clouds, $before.P, $before.LatentK, $before.ExtK)
        Write-Host ("after:  volume {0:N0} L, {1:N3} mol, caps {2:N3}, clouds {3:N3}, P {4:0.00000} kPa, latent {5:0.00000} K, external {6:0.00000} K" -f $after.Volume, $after.Mol, $after.Caps, $after.Clouds, $after.P, $after.LatentK, $after.ExtK)

        $problems = @()
        if ($before.Caps -le 0 -or $before.Clouds -le 0 -or $before.ExtK -eq 0 -or $before.LatentK -eq 0) {
            $problems += 'the ice caps, clouds or heat stores were empty before the rescale, so their scaling proves nothing'
        }
        if ($after.Gases -ne $before.Gases) { $problems += "the air per outdoor cell changed: '$($before.Gases)' became '$($after.Gases)'" }
        foreach ($same in @(@('pressure', $before.P, $after.P), @('the latent heat offset', $before.LatentK, $after.LatentK), @('the external heat offset', $before.ExtK, $after.ExtK))) {
            if ([math]::Abs($same[2] - $same[1]) -gt [math]::Max(1e-9, [math]::Abs($same[1]) * 1e-6)) {
                $problems += ("{0} moved, {1} to {2}" -f $same[0], $same[1], $same[2])
            }
        }
        foreach ($scaled in @(@('volume', $before.Volume, $after.Volume), @('moles', $before.Mol, $after.Mol), @('outdoor cells', $before.Cells, $after.Cells),
                              @('ice caps', $before.Caps, $after.Caps), @('clouds', $before.Clouds, $after.Clouds), @('ice cap volume', $before.CapsVolume, $after.CapsVolume))) {
            $wanted = $scaled[1] * $factor
            # The driver prints these to six decimals, so each side carries up to 5e-7 of rounding and
            # the before figure carries it times the factor. Below that there is nothing to compare.
            if ([math]::Abs($scaled[2] - $wanted) -gt ([math]::Abs($wanted) * 1e-9 + 1e-6 * (1 + $factor))) {
                $problems += ("{0} did not scale by {1}: {2} became {3}, expected {4}" -f $scaled[0], $factor, $scaled[1], $scaled[2], $wanted)
            }
        }
        # Status prints the size to four decimals, so compare it at that. The last status is taken
        # after the hammering, so it also says the planet came back to the share it was asked for.
        if ([math]::Abs($sizes[-1] - $asked) -gt 5e-5) { $problems += "status reports the planet at $($sizes[-1]) of shipped, not $asked" }
        if ($answers -match 'THREW') { $problems += 'a console command threw' }
        if ($log -match 'LiveCheck: rescale FAIL') { $problems += 'the driver could not run the rescale' }
        if (-not ($answers -match "^size 0 confirm -> '0' is not a planet size")) { $problems += 'size 0 confirm was not refused' }
        if (-not ($answers -match "^size banana confirm -> 'banana' is not a planet size")) { $problems += 'a size that is not a number was not refused' }
        if (-not ($answers -match "^size 1000 confirm -> '1000' is not a planet size")) { $problems += 'a size outside the range was not refused' }
        if (-not ($answers -match '^size [\d.]+ -> This rescales the planet you are playing')) { $problems += 'size without confirm did not explain and ask' }
        if (-not ($answers -match '^size [\d.]+ confirm -> Planet rescaled\.')) { $problems += 'the rescale did not report what it did' }
        if (-not ($answers -match 'the setting is [\d.]+ and applies to a new world')) { $problems += 'status no longer says the setting and the planet disagree' }

        # The unlocked path: rescale after rescale from the main thread while the planet ticks on its
        # own. Every one has to answer that it rescaled, and the world has to go on ticking afterwards.
        $doneLine = @($log -match 'LiveCheck: rescale done ')[0]
        $hammered = if ($doneLine -match 'from the main thread (\d+) more times \| tick (\d+)') { [int]$Matches[1] } else { 0 }
        $doneTick = if ($doneLine -match 'from the main thread \d+ more times \| tick (\d+)') { [int]$Matches[1] } else { 0 }
        $rescaled = @($answers -match '^size [\d.]+ confirm -> Planet rescaled\.').Count
        Write-Host ("{0} rescales ran from the main thread while the planet ticked, all answered" -f $rescaled)
        if ($hammered -lt 20) { $problems += "only $hammered rescales crossed threads; the run did not exercise the console path" }
        if ($rescaled -lt $hammered + 1) { $problems += "$rescaled of $($hammered + 1) rescales answered that they rescaled" }
        $ticking = @(@(Get-Rows $log) | Where-Object { $_.Tick -gt $doneTick })
        if ($ticking.Count -lt 1) { $problems += 'the planet stopped ticking after the rescales' }
        if ($problems.Count -gt 0) { throw ('LiveCheck FAILED: ' + ($problems -join '; ')) }
        Write-Host 'LiveCheck OK: the planet scaled whole, its air did not move, and it took the command from another thread.'
        return
    }

    if ($Dump) {
        # The unmodded game evaluates its own curves and world data into a JSON file for tools/Balance.
        $target = [System.IO.Path]::GetFullPath($Dump)
        Remove-Item $target -ErrorAction SilentlyContinue
        $log = Invoke-Game @('-new', 'Mars2') @{ TR_LIVECHECK_DUMP = $target; TR_LIVECHECK_INJECT = '0' } `
            { param($l) @($l -match 'LiveCheck: (dumped game data|stopped)').Count -gt 0 } 'the game data dump'
        if ($log -match 'LiveCheck stopped') { throw ('The dump failed: ' + (@($log -match 'LiveCheck stopped')[0])) }
        if (-not (Test-Path $target)) { throw "No dump at $target" }
        Write-Host ("Dumped {0:N0} bytes to {1}" -f (Get-Item $target).Length, $target)
        return
    }

    if ($Reset) {
        $station = 'trlivecheck'
        $log = Invoke-Game @('-file', 'start', $station, 'Mars2') @{ TR_LIVECHECK_RESET = '1' } `
            { param($l) @($l -match 'LiveCheck: saving at tick').Count -gt 0 } 'terraform, reset and save'
        Assert-ModLive $log
        Start-Sleep -Seconds 20
        $log = @(Get-Content $bepLog)
        Stop-Game
        $resetLine = @($log -match 'running terraform reset confirm at tick')
        if ($resetLine.Count -eq 0) { throw 'The driver never ran the reset.' }
        $resetTick = [int]($resetLine[0] -replace '.*at tick (\d+).*', '$1')
        $rows = @(Get-Rows $log); $states = @(Get-States $log)
        $stock = $rows[0]
        $dirtyRow = @($rows | Where-Object { $_.Tick -lt $resetTick })[-1]
        $dirtyState = @($states | Where-Object { $_.Tick -lt $resetTick })[-1]
        $cleanRow = $rows[-1]; $cleanState = $states[-1]
        $fmt = '{0,-16} planet air {1:0.000} ({2:+0.000;-0.000} vs stock), ice caps {3:0.000}, clouds {4:0.000}, latent {5:0.###e0} J, external {6:0.###e0} J'
        Write-Host ('stock            planet air {0:0.000}' -f $stock.Tank)
        Write-Host ($fmt -f 'before reset:', $dirtyRow.Tank, ($dirtyRow.Tank - $stock.Tank), $dirtyState.Caps, $dirtyState.Clouds, $dirtyState.LatentJ, $dirtyState.ExternalJ)
        Write-Host ($fmt -f 'after reset:', $cleanRow.Tank, ($cleanRow.Tank - $stock.Tank), $cleanState.Caps, $cleanState.Clouds, $cleanState.LatentJ, $cleanState.ExternalJ)
        if (($dirtyRow.Tank - $stock.Tank) -lt 50000) { throw 'The planet was not terraformed before the reset, so the reset proves nothing.' }
        if (($dirtyState.Caps + $dirtyState.Clouds) -le 0 -and $dirtyState.LatentJ -eq 0) { throw 'Ice caps, clouds and heat were not off stock before the reset, so the reset proves nothing.' }

        # Now the actual question: the unmodded game loads this save. What planet does it find?
        Remove-Item (Join-Path $mods 'TerraformingReloaded') -Recurse -Force
        if ($TestServer) {
            # The test server's mods are what its setup installed: install again without the mod.
            $only = "'" + (Join-Path $mods 'TRLiveCheck') + "'"
            & pwsh -NoProfile -ExecutionPolicy Bypass -Command "& '$(Join-Path $TestServerRoot 'setup.ps1')' -Mods @($only); exit `$LASTEXITCODE" | Write-Host
            if ($LASTEXITCODE -ne 0) { throw 'The test server setup failed.' }
        }
        $log = Invoke-Game @('-file', 'start', $station, 'Mars2') @{ TR_LIVECHECK_INJECT = '0' } `
            { param($l) @(Get-Rows $l).Count -ge 4 } 'the unmodded game to load the save'
        if ($log -match 'Terraforming Reloaded') { throw 'The mod loaded in the unmodded phase.' }
        $rows = @(Get-Rows $log); $states = @(Get-States $log)
        $v = $rows[-1]; $vs = $states[-1]
        Write-Host ($fmt -f 'mod removed:', $v.Tank, ($v.Tank - $stock.Tank), $vs.Caps, $vs.Clouds, $vs.LatentJ, $vs.ExternalJ)
        $problems = @()
        # The reset restores the tank; the outdoor cells still standing are not touched by it and go
        # on handing back what they hold over the ticks before the save. They were resting at the
        # terraformed planet's density, so what they hand back above stock is what they held times
        # how much denser than stock the planet was, and that share is larger on a smaller planet: a
        # flat 1 mol bound only passes at the size it was measured at (+1.825 mol at 0.01). Take the
        # bound from the run's own figures instead, with 1 mol for the rest.
        $denser = [math]::Max(0.0, ($dirtyRow.Tank / $stock.Tank) - 1.0)
        $allowed = 1.0 + $dirtyRow.Held * $denser
        Write-Host ("outdoor cells held {0:0.000} mol at the reset on a planet {1:P2} denser than stock, so the planet may come back up to {2:0.000} mol above it" -f $dirtyRow.Held, $denser, $allowed)
        if ([math]::Abs($v.Tank - $stock.Tank) -gt $allowed) { $problems += "planet air is off stock by $([math]::Round($v.Tank - $stock.Tank, 3)) mol, more than the $([math]::Round($allowed, 3)) the cells could hand back" }
        if (($vs.Caps + $vs.Clouds) -gt 0.001) { $problems += 'ice caps or clouds are not empty' }
        # 1.27e9 J shifts Mars by 1 K. Allow a hundredth of a kelvin: outdoor cells go on trading a
        # few hundred joules with the planet in the ticks between the reset and the save, and the
        # game's own phase change moves latent heat. Measured after a 3 GJ load: 350 J, 3e-7 K.
        if ([math]::Abs($vs.ExternalJ) -gt 1.27e7) { $problems += 'external heat is not near zero' }
        if ([math]::Abs($vs.LatentJ) -gt 1.27e7) { $problems += 'latent heat is not near zero' }
        if ($problems.Count -gt 0) { throw ('LiveCheck FAILED: after reset and mod removal, ' + ($problems -join '; ')) }
        Write-Host 'LiveCheck OK: the unmodded game finds a stock planet.'
        return
    }

    if ($Upgrade) {
        $station = 'trupgrade'
        $modDir = Join-Path $mods 'TerraformingReloaded'
        dotnet build (Join-Path $OldRoot 'src\TerraformingReloaded.csproj') -c Release -p:GameDir="$GameDir" --nologo -v quiet
        if ($LASTEXITCODE -ne 0) { throw 'The earlier release did not build.' }
        $oldVersion = ([regex]::Match((Get-Content (Join-Path $OldRoot 'About\About.xml') -Raw), '<Version>([^<]+)</Version>')).Groups[1].Value
        Remove-Item (Join-Path $modDir '*') -Recurse -Force
        New-Item -ItemType Directory -Path (Join-Path $modDir 'About') -Force | Out-Null
        Copy-Item (Join-Path $OldRoot 'About\*') (Join-Path $modDir 'About')
        Copy-Item (Join-Path $OldRoot 'src\bin\Release\TerraformingReloaded.dll') $modDir

        # A config a player might have had: tuned, a custom size, no ceiling.
        $tuned = "[Pace]`r`n`r`nPlanetSize = Custom`r`n`r`nCustomPlanetSize = 0.02`r`n`r`n[Climate]`r`n`r`nGhgResponseScale = 1.7`r`n`r`nMaxPressureKPa = 0`r`n`r`n[Heat]`r`n`r`nMaxExternalOffsetKelvin = 33`r`n"
        [System.IO.File]::WriteAllText($configFile, $tuned)
        $log = Invoke-Game @('-file', 'start', $station, 'Mars2') @{ TR_LIVECHECK_SAVE_AFTER_TICKS = '20' } `
            { param($l) @($l -match 'LiveCheck: saving at tick').Count -gt 0 } "a world made with $oldVersion to be saved"
        if (-not ($log -match "Terraforming Reloaded $([regex]::Escape($oldVersion))|Terraforming Reloaded\] Active:")) { throw "The $oldVersion mod did not load." }
        Start-Sleep -Seconds 20
        $log = @(Get-Content $bepLog)
        Stop-Game
        # The planet's total at the save: the last sample taken before the save was asked for, tank
        # plus outdoor cells, which is what the save holds (Mars has no clouds or ice caps yet here).
        $saveTick = [int](@($log -match 'LiveCheck: saving at tick')[0] -replace '.*saving at tick (\d+).*', '$1')
        $atSave = @(Get-Rows $log | Where-Object { $_.Tick -le $saveTick }) | Select-Object -Last 1
        Write-Host "--- phase 1: $oldVersion ---"
        if ($atSave) { Write-Host ("  at the save, tick {0}: tank {1:N3} + outdoor cells {2:N3} = {3:N3} mol" -f $atSave.Tick, $atSave.Tank, $atSave.Held, $atSave.Sum) }
        else { throw "$oldVersion logged no planet total before its save." }
        $sidecarFile = Join-Path $saveDir "$station\terraforming-reloaded.xml"
        if (Test-Path $sidecarFile) { throw "$oldVersion wrote a settings file, so this is not an upgrade from a release without one." }

        # The player then turns the ceiling on in the config, meaning it for a new world. Under the
        # earlier release that reached every world; loaded by this one, the old world must refuse it.
        $cfg = [System.IO.File]::ReadAllText($configFile)
        if ($cfg -notmatch '(?m)^MaxPressureKPa = 0\r?$') { throw "$oldVersion did not keep the config's MaxPressureKPa = 0." }
        $ceilingText = $UpgradeCeiling.ToString([cultureinfo]::InvariantCulture)
        [System.IO.File]::WriteAllText($configFile, ($cfg -replace '(?m)^MaxPressureKPa = 0(\r?)$', ('MaxPressureKPa = ' + $ceilingText + '$1')))

        # -Control loads the world with the earlier release again, to tell what the upgrade changes
        # from what that release already did with its own save.
        $phase2Root = if ($Control) { $OldRoot } else { $root }
        Remove-Item (Join-Path $modDir '*') -Recurse -Force
        New-Item -ItemType Directory -Path (Join-Path $modDir 'About') -Force | Out-Null
        Copy-Item (Join-Path $phase2Root 'About\*') (Join-Path $modDir 'About')
        Copy-Item (Join-Path $phase2Root 'src\bin\Release\TerraformingReloaded.dll') $modDir
        $log2 = Invoke-Game @('-file', 'start', $station) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_UPGRADE = '1' } `
            { param($l) @($l -match 'LiveCheck: upgrade done|LiveCheck stopped').Count -gt 0 } 'the same world to load with this build'
        if (-not $Control) { Assert-ModLive $log2 }
        if ($log2 -match 'LiveCheck stopped') { throw ('LiveCheck FAILED: ' + (@($log2 -match 'LiveCheck stopped')[0])) }

        Write-Host ('--- phase 2: ' + $(if ($Control) { "$oldVersion again, the control" } else { 'this build' }) + ' ---')
        @($log2 -match 'LiveCheck: upgrade parts') | ForEach-Object { '  ' + ($_ -replace '^.*LiveCheck: upgrade parts ', '') } | Write-Host
        @($log2 -match 'Per-world settings') | ForEach-Object { '  ' + ($_ -replace '^\[[^\]]*\]\s*', '') } | Write-Host
        $rows = @{}
        foreach ($line in @($log2 -match 'LiveCheck: upgrade tick')) {
            if ($line -match 'upgrade (tick\d+) \| ceiling (\S+) \| configceiling (\S+) \| ghg (\S+) \| limitK (\S+) \| stripped (\S+) \| size (\S+) \| typed (\S+) \| store (\S+) \| pressure (\S+) \| fileceiling (\S+) \| fileghg (\S+) \| filelimitK (\S+) \| filestripped (\S+) \| file (.*)$') {
                $rows[$Matches[1]] = [pscustomobject]@{ Tick = $Matches[1]; Ceiling = $Matches[2]; ConfigCeiling = $Matches[3]; Ghg = $Matches[4]
                    LimitK = $Matches[5]; Stripped = $Matches[6]; Size = $Matches[7]; Typed = $Matches[8]; Store = [double]$Matches[9]; Pressure = $Matches[10]
                    FileCeiling = $Matches[11]; FileGhg = $Matches[12]; FileLimitK = $Matches[13]; FileStripped = $Matches[14]; File = $Matches[15].Trim() }
            }
        }
        @('tick5', 'tick20', 'tick60') | ForEach-Object { $rows[$_] } | Where-Object { $_ } |
            Format-Table Tick, Ceiling, ConfigCeiling, Ghg, LimitK, Stripped, Size, Typed, @{ n = 'store'; e = { '{0:N3}' -f $_.Store } }, Pressure, FileCeiling, FileGhg, FileLimitK, FileStripped -AutoSize |
            Out-String -Width 220 | Write-Host
        $status = @($log2 -match 'LiveCheck: cmd status -> ') | Select-Object -First 1
        if ($status) { ($status -split ' / ') | Where-Object { $_ -match 'world settings|storms:|pressure ceiling' } | ForEach-Object { Write-Host ('  ' + $_.Trim()) } }

        if ($Control) {
            $first = $rows['tick5']; $last = $rows['tick60']
            Write-Host ("control: planet store {0:N3} mol at the save, {1:N3} at tick 5 after the load, {2:N3} at tick 60; pressure {3} kPa" -f $atSave.Sum, $first.Store, $last.Store, $last.Pressure)
            return
        }
        $problems = @()
        foreach ($t in 'tick5', 'tick20', 'tick60') { if (-not $rows[$t]) { $problems += "no reading at $t" } }
        if ($problems.Count -eq 0) {
            $first = $rows['tick5']; $last = $rows['tick60']
            if (-not (Test-Path $sidecarFile)) { $problems += 'this build did not write the world a settings file' }
            if ([double]$first.ConfigCeiling -ne $UpgradeCeiling) { $problems += "the config was not asking for a $UpgradeCeiling kPa ceiling (it said $($first.ConfigCeiling))" }
            foreach ($r in $first, $last) {
                if ($r.Ceiling -ne 'none' -or $r.FileCeiling -ne 'nil') { $problems += "$($r.Tick): the old world took a ceiling ($($r.Ceiling), file $($r.FileCeiling))" }
                if ($r.Ghg -ne '1.7' -or $r.FileGhg -ne '1.7') { $problems += "$($r.Tick): greenhouse strength is $($r.Ghg) (file $($r.FileGhg)), not the config's 1.7" }
                if ($r.LimitK -ne '33' -or $r.FileLimitK -ne '33') { $problems += "$($r.Tick): heat limit is $($r.LimitK) (file $($r.FileLimitK)), not the config's 33" }
                if ($r.Stripped -ne 'True' -or $r.FileStripped -ne 'true') { $problems += "$($r.Tick): a new storm setting did not take the config's default" }
            }
            if ([math]::Abs([double]$first.Size - 0.02) -gt 1e-6) { $problems += "the world is $($first.Size) of shipped, not the 0.02 it was made at" }
            if ($first.Typed -ne '0.02') { $problems += "the custom size typed under $oldVersion came through as $($first.Typed), not 0.02" }
            # Judged against the save, as -SaveLoad judges it. Tick 5 is printed but not judged: loaded
            # outdoor cells read high for a few ticks while they settle, by the same amount under the
            # earlier release (run with -Control -UpgradeCeiling 0), so it is not the upgrade's doing.
            $drift = $last.Store - $atSave.Sum
            Write-Host ("planet store {0:N3} mol at the save, {1:N3} at tick 5 after the load, {2:N3} at tick 60: {3:N3} mol against the save; pressure {4} kPa against a config ceiling of {5}" -f $atSave.Sum, $first.Store, $last.Store, $drift, $last.Pressure, $UpgradeCeiling)
            if ([math]::Abs($drift) -gt $Tolerance) { $problems += "the planet's gas is $drift mol away from what was saved" }
        }
        if ($problems.Count -gt 0) { throw ('LiveCheck FAILED: ' + ($problems -join '; ')) }
        Write-Host "LiveCheck OK: a world made with $oldVersion loaded under this build took the config for everything but the ceiling, refused the $UpgradeCeiling kPa ceiling the config asked for (0 is none), recorded its own settings file, kept the custom size typed under $oldVersion, and kept every mole."
        return
    }

    if ($RainSave) {
        $station = 'trrainsave'
        $log = Invoke-Game @('-file', 'start', $station, 'MimasHerschel') @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_RAINSAVE = '1' } `
            { param($l) @($l -match 'LiveCheck: rainsave done|LiveCheck stopped').Count -gt 0 } 'a cloud to fill on Mimas, rain to be scheduled, and a save'
        Assert-ModLive $log -Airless
        if ($log -match 'LiveCheck stopped') { throw ('LiveCheck FAILED: ' + (@($log -match 'LiveCheck stopped')[0])) }
        # The save is written asynchronously; give it time to land before the instance is stopped.
        Start-Sleep -Seconds 20
        $log = @(Get-Content $bepLog)
        Stop-Game
        $log2 = Invoke-Game @('-file', 'start', $station) @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_RAINSAVE = '2' } `
            { param($l) @($l -match 'LiveCheck: rainsave done|LiveCheck stopped').Count -gt 0 } 'the save to load'
        Assert-ModLive $log2 -Airless
        if ($log2 -match 'LiveCheck stopped') { throw ('LiveCheck FAILED: ' + (@($log2 -match 'LiveCheck stopped')[0])) }

        $rows = @{}
        foreach ($line in @($log + $log2) -match 'LiveCheck: rainsave \S+ \| tick ') {
            if ($line -match 'rainsave (\S+) \| tick (\d+) \| world (\S*) \| hasweather (\S+) \| event (\S+) \| scheduled (\S+) \| running (\S+) \| tank (\S+) \| reservoirs (\S+) \| store (\S+)') {
                $rows[$Matches[1]] = [pscustomobject]@{ Step = $Matches[1]; Tick = [int]$Matches[2]; World = $Matches[3]; HasWeather = $Matches[4]
                    Event = $Matches[5]; Scheduled = $Matches[6]; Running = $Matches[7]
                    Tank = [double]$Matches[8]; Reservoirs = [double]$Matches[9]; Store = [double]$Matches[10] }
            }
        }
        @('before', 'rain', 'saved', 'loaded') | ForEach-Object { $rows[$_] } | Where-Object { $_ } |
            Format-Table Step, Tick, World, HasWeather, Event, Scheduled, Running,
                @{ n = 'tank'; e = { '{0:N3}' -f $_.Tank } }, @{ n = 'reservoirs'; e = { '{0:N3}' -f $_.Reservoirs } }, @{ n = 'store'; e = { '{0:N3}' -f $_.Store } } -AutoSize |
            Out-String -Width 200 | Write-Host

        $problems = @()
        foreach ($step in 'before', 'rain', 'saved', 'loaded') { if (-not $rows[$step]) { $problems += "no reading for $step" } }
        if ($problems.Count -eq 0) {
            $rain = $rows['rain']; $saved = $rows['saved']; $loaded = $rows['loaded']
            if ($rain.HasWeather -ne 'False') { $problems += "the world is not one that ships no weather ($($rain.World))" }
            if ($rain.Event -ne 'Rain' -or ($rain.Scheduled -ne 'True' -and $rain.Running -ne 'True')) { $problems += "the planet tick did not schedule rain (event $($rain.Event), scheduled $($rain.Scheduled), running $($rain.Running))" }
            if ($loaded.Scheduled -eq 'True' -or $loaded.Running -eq 'True') { $problems += 'rain came back after the load, which the game should not be able to do on this world; re-read CreateSaveData' }
            $allowed = [math]::Max(0.01, 1e-9 * $saved.Store)
            $drift = $loaded.Store - $saved.Store
            Write-Host ("planet store {0:N3} mol after the save, {1:N3} mol after the load: changed by {2:N3} mol" -f $saved.Store, $loaded.Store, $drift)
            if ([math]::Abs($drift) -gt $allowed) { $problems += "the planet's gas changed by $drift mol across the save and load" }
        }
        if ($problems.Count -gt 0) { throw ('LiveCheck FAILED: ' + ($problems -join '; ')) }
        Write-Host 'LiveCheck OK: on a world that ships no weather, rain the planet scheduled was dropped by the save as the game does, and the planet kept every mole.'
        return
    }

    if ($Sessions) {
        # Several worlds in one process. The launch creates world A; everything after that is the
        # driver at the in-game console, the way a player would do it.
        $log = Invoke-Game @('-file', 'start', 'trsessiona', 'Mars2') @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_SESSIONS = '1' } `
            { param($l) @($l -match 'LiveCheck: sessions done|LiveCheck stopped').Count -gt 0 } 'world A, world B, and back to each'
        Assert-ModLive $log
        if ($log -match 'LiveCheck stopped') { throw ('LiveCheck FAILED: ' + (@($log -match 'LiveCheck stopped')[0])) }
        $rows = @{}
        $order = @()
        foreach ($line in @($log -match 'LiveCheck: sessions \S+ \| station ')) {
            if ($line -match 'sessions (\S+) \| station (\S*) \| ghg (\S+) \| coldest (\S+) \| stripped (\S+) \| sky (\S+) \| skygate (\S+) \| limitK (\S+) \| fileghg (\S+) \| filecoldest (\S+) \| filesky (\S+) \| filelimitK (\S+) \| file (.*)$') {
                $row = [pscustomobject]@{ Step = $Matches[1]; Station = $Matches[2]; Ghg = $Matches[3]; Coldest = $Matches[4]
                    Stripped = $Matches[5]; Sky = $Matches[6]; SkyGate = $Matches[7]; LimitK = $Matches[8]
                    FileGhg = $Matches[9]; FileColdest = $Matches[10]; FileSky = $Matches[11]; FileLimitK = $Matches[12]; File = $Matches[13].Trim() }
                $rows[$row.Step] = $row
                $order += $row
            }
        }
        $order | Format-Table Step, Station, Ghg, Coldest, Stripped, Sky, SkyGate, LimitK, FileGhg, FileColdest, FileSky, FileLimitK -AutoSize | Out-String -Width 220 | Write-Host
        Write-Host '--- the console, as the driver saw it ---'
        @($log -match 'LiveCheck: (cmd set|sessions switching)') | ForEach-Object { ($_ -replace '^\[[^\]]*\]\s*', '') -replace '(.{400}).+', '$1 ...' } | Write-Host

        $problems = @()
        # Step, station, then the values in force and in the file. '*' is not checked.
        $want = @(
            @('A-new',          'trsessiona', '1',   '263.15', 'True',  'True',  'True',  '50', '1',   '263.15', 'true',  '50'),
            @('A-asked',        'trsessiona', '2.5', '250',    'False', 'False', 'False', '50', '2.5', '250',    'false', '50'),
            @('A-set',          'trsessiona', '2.5', '250',    'False', 'False', 'False', '20', '2.5', '250',    'false', '20'),
            @('A-after-config', 'trsessiona', '2.5', '250',    'False', 'False', 'False', '20', '2.5', '250',    'false', '20'),
            @('B-new',          'trsessionb', '0.7', '270',    'True',  'True',  'True',  '35', '0.7', '270',    'true',  '35'),
            @('A-again',        'trsessiona', '2.5', '250',    'False', 'False', 'False', '20', '2.5', '250',    'false', '20'),
            @('B-again',        'trsessionb', '0.7', '270',    'True',  'True',  'True',  '35', '0.7', '270',    'true',  '35'))
        $names = 'Station', 'Ghg', 'Coldest', 'Stripped', 'Sky', 'SkyGate', 'LimitK', 'FileGhg', 'FileColdest', 'FileSky', 'FileLimitK'
        foreach ($w in $want) {
            $row = $rows[$w[0]]
            if (-not $row) { $problems += "no row for $($w[0])"; continue }
            for ($i = 0; $i -lt $names.Count; $i++) {
                $got = $row.($names[$i])
                if ($w[$i + 1] -ne '*' -and $got -ne $w[$i + 1]) { $problems += "$($w[0]): $($names[$i]) is $got, expected $($w[$i + 1])" }
            }
        }
        $cmds = @($log -match 'LiveCheck: cmd set ')
        $asked = @($cmds -match 'cmd set MaxExternalOffsetKelvin 20 -> ')
        if ($asked.Count -eq 0 -or $asked[0] -notmatch 'To go ahead: terraform set MaxExternalOffsetKelvin 20 confirm') { $problems += 'lowering the heat limit did not ask first' }
        if (@($cmds -match 'cmd set WeatherOnWeatherlessWorlds banana -> .*is not a value').Count -eq 0) { $problems += 'a value that is not on or off was not refused' }
        if (@($cmds -match 'cmd set NoSuchSetting 1 -> .*is not a world setting').Count -eq 0) { $problems += 'an unknown key was not refused' }
        if (@($cmds -match 'cmd set -> World settings for the world you are playing').Count -lt 2) { $problems += 'terraform set alone did not list the world settings' }
        # Once a new world has been saved, what is in force is what its file records, so the list must not still say it is waiting for a first save.
        if (@($cmds -match 'cmd set -> .*is being created').Count -gt 0) { $problems += 'terraform set still said the world was being created after it had been saved' }
        # The planet size dropdown and its slider: the slider shows each preset's size greyed out, and a
        # share typed under Custom survives a trip through the presets.
        Write-Host '--- planet size dropdown and slider ---'
        $size = @{}
        foreach ($line in @($log -match 'LiveCheck: sizeui ')) {
            if ($line -match 'sizeui (\S+) \| preset (\S+) \| slider (\S+) \| dimmed (\S+) \| typed (\S+) \| inforce (\S+)') {
                $size[$Matches[1]] = @($Matches[2], $Matches[3], $Matches[4], $Matches[5], $Matches[6])
                Write-Host ("  {0,-13} preset {1,-16} slider {2,-6} dimmed {3,-5} typed {4,-6} in force {5}" -f $Matches[1], $Matches[2], $Matches[3], $Matches[4], $Matches[5], $Matches[6])
            }
        }
        $wantSize = @(
            @('custom-typed', 'Custom',           '0.123', 'False', '0.123', '0.123'),
            @('long',         'Long',             '0.25',  'True',  '0.123', '0.25'),
            @('short',        'Short',            '0.01',  'True',  '0.123', '0.01'),
            @('unmodded',     'UnmoddedBaseline', '1',     'True',  '0.123', '1'),
            @('custom-again', 'Custom',           '0.123', 'False', '0.123', '0.123'))
        foreach ($w in $wantSize) {
            $got = $size[$w[0]]
            if (-not $got) { $problems += "size slider: no reading for $($w[0])"; continue }
            for ($i = 0; $i -lt 5; $i++) {
                if ($got[$i] -ne $w[$i + 1]) { $problems += "size slider $($w[0]): got '$($got -join ' ')', expected '$($w[1..5] -join ' ')'"; break }
            }
        }
        if ($problems.Count -gt 0) { throw ('LiveCheck FAILED: ' + ($problems -join '; ')) }
        Write-Host 'LiveCheck OK: each world kept its own settings across four world switches in one session; terraform set changed only the world in play and wrote its file; the config changed only what the next new world started with.'
        return
    }

    if ($Sidecar) {
        # Per-world settings. Two phases, because a world can only be created once: the first makes
        # the world, which is the only moment the CreateSaveDirectory postfix can record what it was
        # created with; the second LOADS that world and works through what its settings file can say.
        #
        # Everything judged in the second phase goes through the mod's own read prefix, called on a
        # real file in the real world folder, with the config made to ask for a 500 kPa pressure
        # ceiling throughout. The question is not whether a bad file parses. It is whether anything
        # other than a world's own file, or the console verb, can switch on the one setting that
        # deletes a player's air for good.
        $station = 'trlivecheck'
        # The gas injection is left on, because the driver only saves once it has injected.
        $log = Invoke-Game @('-file', 'start', $station, 'Mars2') @{ TR_LIVECHECK_SAVE_AFTER_TICKS = '20' } `
            { param($l) @($l -match 'LiveCheck: saving at tick').Count -gt 0 } 'a new world to be created and saved'
        Assert-ModLive $log
        Start-Sleep -Seconds 20
        $log = @(Get-Content $bepLog)
        Stop-Game
        $file = Join-Path $saveDir "$station\terraforming-reloaded.xml"
        Write-Host '--- a world being created ---'
        @($log -match 'Per-world settings') | ForEach-Object { $_ -replace '^\[[^\]]*\]\s*', '' } | Write-Host
        $problems = @()
        if (-not (Test-Path $file)) { throw "The new world recorded no settings file at $file." }
        $written = Get-Content $file -Raw
        Write-Host $written
        if ($written -notmatch 'Version="1"') { $problems += 'the file the new world wrote carries no version 1' }
        if ($written -notmatch 'xmlns:xsi=') { $problems += 'the file the new world wrote does not declare xmlns:xsi' }
        if (-not ($log -match 'this world is being created, so the config is in force for it')) {
            $problems += 'the mod did not take the new-world branch, so World.Initialize was not patched'
        }
        if ($problems.Count -gt 0) { throw ('LiveCheck FAILED: ' + ($problems -join '; ')) }

        # Phase two: the same world, loaded. World.Initialize is not called on a load, so every read
        # below is a load, which is the case the whole rule is about.
        $log = Invoke-Game @('-file', 'start', $station, 'Mars2') @{ TR_LIVECHECK_INJECT = '0'; TR_LIVECHECK_SIDECAR_TICK = '15' } `
            { param($l) @($l -match 'LiveCheck: sidecar done').Count -gt 0 } 'the per-world settings cases'
        if (-not ($log -match 'Terraforming Reloaded\] Active:')) { throw 'The mod never reported Active.' }
        if (-not ($log -match 'Planet tick is running\. live')) { throw 'The planet tick never ran with the mod live.' }
        if (-not ($log -match 'Self-test passed: take and give')) { throw 'The in-game self-test did not pass.' }
        if ($log -match 'LiveCheck: sidecar FAIL') { throw ('LiveCheck FAILED: ' + (@($log -match 'LiveCheck: sidecar FAIL')[0])) }

        $cases = @{}
        $order = @()
        foreach ($line in @($log -match 'LiveCheck: sidecar \S+ \| tick ')) {
            if ($line -match 'sidecar (\S+) \| tick (\d+) \| config ceiling (\S+) \| ceiling (\S+) \| halflife (\S+) \| limitK (\S+) \| ghg (\S+) \| density (\S+) \| albedo (\S+) \| version (\S+) \| tank (\S+) \| file (.*?) \| refusal (.*?) \| source (.*)$') {
                $row = [pscustomobject]@{ Case = $Matches[1]; Tick = [int]$Matches[2]; Config = $Matches[3]; Ceiling = $Matches[4]
                    HalfLife = $Matches[5]; LimitK = $Matches[6]; Ghg = $Matches[7]; Density = $Matches[8]; Albedo = $Matches[9]
                    Version = $Matches[10]; Tank = [double]$Matches[11]; File = $Matches[12].Trim(); Refusal = $Matches[13].Trim(); Source = $Matches[14].Trim() }
                $cases[$row.Case] = $row
                $order += $row
            }
        }
        if ($order.Count -eq 0) { throw 'LiveCheck FAILED: the driver logged no per-world settings cases.' }
        $order | Format-Table Case, Tick, Config, Ceiling, HalfLife, LimitK, Ghg, Density, Albedo, Version,
            @{ n = 'tank'; e = { '{0:N0}' -f $_.Tank } } -AutoSize | Out-String -Width 220 | Write-Host
        @($log -match 'LiveCheck: sidecar (setup|note) ') | ForEach-Object { $_ -replace '^\[[^\]]*\]\s*', '' } | Write-Host
        Write-Host '--- what the mod logged while reading them ---'
        @($log -match 'Per-world settings') | ForEach-Object { $_ -replace '^\[[^\]]*\]\s*', '' } | Write-Host

        # config 500 / 77 / 88 / 1.5 / 0.25 / 0.4; a good file 1234 / 123 / 45 / 2.5 / 0.75 / 0.6.
        $expect = @(
            @('good', '1234', '45', '123', '2.5', '0.75', '0.6'),
            @('ceiling-zero', 'none', '45', '123', '2.5', '0.75', '0.6'),
            @('ceiling-negative', 'none', '45', '123', '2.5', '0.75', '0.6'),
            @('ceiling-huge', 'none', '45', '123', '2.5', '0.75', '0.6'),
            @('ceiling-minus-infinity', 'none', '45', '123', '2.5', '0.75', '0.6'),
            @('every-field-negative', 'none', '88', '77', '1.5', '0.25', '0.4'),
            @('scales-not-a-number', 'none', '45', '123', '1.5', '0.25', '0.4'),
            @('halflife-zero', '1234', '88', '123', '2.5', '0.75', '0.6'),
            @('halflife-not-recorded', '1234', 'none', '123', '2.5', '0.75', '0.6'),
            # A version 1 file always carries all six elements, so one that does not is a hand
            # edit, and for the two fields the config flags with 0 an absent element is the
            # recorded state and not a version gap: no ceiling, and heat that never fades. The
            # other four have no such state, so they fall back to the config.
            @('only-one-field', 'none', 'none', '77', '2.5', '0.25', '0.4'),
            @('missing', 'none', '88', '77', '1.5', '0.25', '0.4'),
            @('broken', 'none', '88', '77', '1.5', '0.25', '0.4'),
            @('no-station-name', 'none', '88', '77', '1.5', '0.25', '0.4'),
            @('folder-not-there', 'none', '88', '77', '1.5', '0.25', '0.4'),
            @('control-armed', '1234', '45', '123', '2.5', '0.75', '0.6'),
            @('future-version', 'none', '88', '77', '1.5', '0.25', '0.4'),
            @('stood-down', 'none', '88', '77', '1.5', '0.25', '0.4')
        )
        $problems = @()
        foreach ($want in $expect) {
            $row = $cases[$want[0]]
            if ($null -eq $row) { $problems += "the case '$($want[0])' never ran"; continue }
            if ($row.Config -ne '500') { $problems += "$($want[0]): the config was not asking for a ceiling, it said $($row.Config), so this case proves nothing" }
            foreach ($field in @(@('ceiling', $row.Ceiling, $want[1]), @('half-life', $row.HalfLife, $want[2]), @('heat limit', $row.LimitK, $want[3]),
                                 @('greenhouse', $row.Ghg, $want[4]), @('density', $row.Density, $want[5]), @('albedo', $row.Albedo, $want[6]))) {
                if ($field[1] -ne $field[2]) { $problems += "$($want[0]): $($field[0]) is $($field[1]), expected $($field[2])" }
            }
        }
        # The four that must also have nowhere to record and must say why in their own words.
        foreach ($name in @('no-station-name', 'folder-not-there')) {
            $row = $cases[$name]
            if ($row -and $row.File -ne 'none') { $problems += "$($name): a file path was resolved ($($row.File))" }
            if ($row -and $row.Refusal -eq 'none') { $problems += "$($name): recording was not refused" }
        }
        if ($cases['no-station-name'] -and $cases['no-station-name'].Refusal -match 'has not been saved yet') {
            $problems += 'no-station-name: a saved world was told it has never been saved'
        }
        if ($cases['folder-not-there'] -and $cases['folder-not-there'].Refusal -notmatch 'not where the game says it is') {
            $problems += 'folder-not-there: the refusal does not say the folder moved'
        }
        # A file the mod could not believe is named, kept, and replaced.
        $broken = @($log -match 'LiveCheck: sidecar note broken')
        if ($broken.Count -eq 0) { $problems += 'the broken-file case logged nothing' }
        elseif ($broken[0] -notmatch 'salvaged copy True .* copy holds the hand edit True .* rewritten as xml True') {
            $problems += "the broken file was not kept beside the one that replaced it: $($broken[0])"
        }
        $named = @($log -match '\[Warning\s*:\s*Terraforming Reloaded\].*terraforming-reloaded\.xml')
        if ($named.Count -eq 0) { $problems += 'no warning named the settings file by its path' }
        foreach ($name in @('future-version', 'stood-down')) {
            $note = @($log -match "LiveCheck: sidecar note $name")
            if ($note.Count -eq 0) { $problems += "$($name): nothing was logged about the file on disk" }
            elseif ($note[0] -notmatch 'still holds 1234 True') { $problems += "$($name): the mod wrote over a file it does not understand" }
        }
        if ($cases['future-version'] -and $cases['future-version'].Version -ne '99') {
            $problems += 'future-version: the mod did not report the file version it refused'
        }

        # The control. Everything above says a ceiling was not switched on; this says that one
        # switched on the only way it may be does delete the planet's air, so "off" is a result.
        $armed = $cases['control-bites']
        $cleared = $cases['control-cleared']
        if ($null -eq $armed -or $null -eq $cleared) { $problems += 'the control never ran' }
        else {
            $lost = 1 - $cleared.Tank / $armed.Tank
            Write-Host ("control: a 0.5 kPa ceiling set by the console took the planet from {0:N0} to {1:N0} mol, {2:P1} of it, in {3} ticks" -f `
                $armed.Tank, $cleared.Tank, $lost, ($cleared.Tick - $armed.Tick))
            if ($lost -lt 0.5) { $problems += "the control ceiling deleted only $([math]::Round($lost * 100, 1))% of the planet, so the cases above prove nothing" }
            if ($cleared.Ceiling -ne 'none') { $problems += 'the control ceiling was not cleared again' }
        }
        # And the planet was not touched while every refused file was being read.
        $rows = @(Get-Rows $log | Where-Object { $_.Tick -le $armed.Tick })
        if ($rows.Count -lt 4) { $problems += 'too few samples before the control to say the planet was left alone' }
        elseif ((Get-Spread $rows.Sum) -gt 1) {
            $problems += ("the planet moved by {0:N3} mol while the refused files were being read" -f (Get-Spread $rows.Sum))
        }
        else {
            Write-Host ("the planet held {0:N3} mol throughout the {1} refused files, varying by {2:N3} mol" -f $rows[-1].Sum, $order.Count, (Get-Spread $rows.Sum))
        }

        if ($problems.Count -gt 0) { throw ('LiveCheck FAILED: ' + ($problems -join '; ')) }
        Write-Host 'LiveCheck OK: a loaded world takes a pressure ceiling from its own settings file and from nowhere else, and everything a file can say that is not a setting is refused by name.'
        return
    }

    if ($SaveLoad) {
        $station = 'trlivecheck'
        $log = Invoke-Game @('-file', 'start', $station, 'Mars2') @{ TR_LIVECHECK_SAVE_AFTER_TICKS = '20' } `
            { param($l) @($l -match 'LiveCheck: saving at tick').Count -gt 0 } `
            'the world to be saved mid-spread'
        Assert-ModLive $log
        # Give the save time to finish writing, then take the last sample as the state that was saved.
        Start-Sleep -Seconds 20
        $log = @(Get-Content $bepLog)
        $saved = @(Get-Rows $log)[-1]
        Stop-Game
        $files = @(Get-ChildItem (Join-Path $saveDir $station) -Recurse -File -ErrorAction SilentlyContinue)
        if ($files.Count -eq 0) { throw "No save was written under saves\$station." }
        Write-Host ("saved:  tick {0}, {1} outdoor cells holding {2:0.000}, tank {3:0.000}, SUM {4:0.000}" -f $saved.Tick, $saved.Cells, $saved.Held, $saved.Tank, $saved.Sum)
        if ($saved.Cells -lt 500) { throw "Only $($saved.Cells) outdoor cells at the save; the scenario needs the gas still spread out." }

        $log = Invoke-Game @('-file', 'start', $station, 'Mars2') @{ TR_LIVECHECK_INJECT = '0' } `
            { param($l) @(Get-Rows $l).Count -ge 4 } 'the save to load and tick'
        Assert-ModLive $log
        $rows = @(Get-Rows $log)
        $rows | Format-Table -AutoSize | Out-String | Write-Host
        $loaded = $rows[0]
        Write-Host ("loaded: tick {0}, {1} outdoor cells holding {2:0.000}, tank {3:0.000}, SUM {4:0.000}" -f $loaded.Tick, $loaded.Cells, $loaded.Held, $loaded.Tank, $loaded.Sum)
        if ($loaded.Cells -lt 500) { throw "Only $($loaded.Cells) outdoor cells after the load; the save did not carry the spread-out state, so this proves nothing." }
        $lost = $saved.Sum - $loaded.Sum
        Write-Host ("total changed by {0:0.000} mol across the save and load of {1} outdoor cells" -f (-$lost), $loaded.Cells)
        if ([math]::Abs($lost) -gt 1) { throw "LiveCheck FAILED: the load changed the planet's total by $([math]::Round(-$lost, 3)) mol." }
        if ((Get-Spread $rows.Sum) -gt 1) { throw 'LiveCheck FAILED: the total drifts after the load.' }
        Write-Host 'LiveCheck OK'
        return
    }

    $environment = @{}
    if ($WalkCost) { $environment.TR_LIVECHECK_WALKCOST = '1' }
    if ($Orbit -ne 0) { $environment.TR_LIVECHECK_ORBIT = $Orbit.ToString([cultureinfo]::InvariantCulture); $environment.TR_LIVECHECK_ORBIT_TICK = "$OrbitTick" }
    $log = Invoke-Game @('-new', 'Mars2') $environment { param($l) $r = @(Get-Rows $l); $r.Count -ge 20 -and $r[-1].Cells -le 5 -and $r[-1].Sum -gt ($r[0].Sum + 50000) } 'the injected gas to drain into the tank'
    $rows = @(Get-Rows $log)
    if ($Vanilla) {
        $rows | Format-Table -AutoSize | Out-String | Write-Host
        Write-Host 'Vanilla control run: not judged.'
        return
    }
    Assert-ModLive $log
    $rows | Format-Table -AutoSize | Out-String | Write-Host
    if ($WalkCost) {
        # The same sweep the injection makes, 1 cell to thousands and back, timed at each sample.
        $rows | Format-Table Tick, Cells, @{ n = 'held'; e = { '{0:N3}' -f $_.Held } },
            @{ n = 'cell share %'; e = { '{0:N4}' -f ($_.Held / $_.Sum * 100) } } -AutoSize | Out-String | Write-Host
        Show-Walks $log
    }
    $before = @($rows | Where-Object { $_.Sum -lt ($rows[0].Sum + 50000) })
    $after = @($rows | Where-Object { $_.Sum -ge ($rows[0].Sum + 50000) })
    if ($before.Count -lt 2 -or $after.Count -lt 5) { throw 'Not enough samples either side of the injection.' }
    # Moles, then species. The planet and its outdoor cells together must gain exactly what was put
    # outdoors, at any planet size; almost all of it must be the gas that was injected.
    #
    # Not "the planet's carbon dioxide gained 100,000 within 5": that assertion only passes at the
    # size it was measured at. The game's mixing moves totals, and takes the composition from
    # whichever side it is drawing from, so while thousands of cells hold gas that is nearly pure
    # carbon dioxide and the planet's own mix has shifted under them, the planet trades a little
    # carbon dioxide for a little of everything else. Nothing is lost: measured here at size 0.01,
    # carbon dioxide ended 4.9 mol under the 100,000 while oxygen, nitrogen and pollutant each ended
    # 0.021 % over, which is the same 4.9 mol. The trade is as large as the injection shifts the
    # planet's own composition, so it is five times larger at size 0.01 than at 0.05, which is why a
    # flat 5 mol bound on one gas fails on a small planet and passes on a large one.
    $gain = $after[-1].Sum - $before[-1].Sum
    $co2Gain = ($after[-1].Co2 + $after[-1].CellCo2) - ($before[-1].Co2 + $before[-1].CellCo2)
    Write-Host ("sum before injection varies by {0:0.000} mol" -f (Get-Spread $before.Sum))
    Write-Host ("sum after injection varies by  {0:0.000} mol across up to {1} outdoor cells" -f (Get-Spread $after.Sum), ($after.Cells | Measure-Object -Maximum).Maximum)
    Write-Host ("the planet and its cells gained {0:0.000} mol of 100000 injected, of which {1:0.000} is CO2; the other gases took {2:0.000} mol of it in trade" -f `
        $gain, $co2Gain, ($gain - $co2Gain))
    $problems = @()
    if ((Get-Spread $before.Sum) -gt 1) { $problems += 'sum drifts before injection' }
    if ((Get-Spread $after.Sum) -gt 1) { $problems += 'sum drifts after injection: gas is being created or lost' }
    if ([math]::Abs($gain - 100000) -gt 1) { $problems += 'the planet did not receive what was injected' }
    if ($co2Gain -lt $gain * 0.999) { $problems += 'what reached the planet is not the gas that was injected' }

    # The console command, run by the driver the way the console would run it.
    $answers = @($log -match 'LiveCheck: cmd ') | ForEach-Object { $_ -replace '.*LiveCheck: cmd ', '' }
    $answers | ForEach-Object { Write-Host ("cmd " + $_.Substring(0, [math]::Min(150, $_.Length))) }
    if ($answers -match 'THREW') { $problems += 'a console command threw' }
    if (-not ($answers -match '^curves export -> (Wrote the built-in curves|Already there)')) { $problems += 'curves export did not answer as expected' }
    if (-not ($answers -match '^curves reload -> Loaded ')) { $problems += 'curves reload did not load the exported file' }
    if (-not ($answers -match '^status -> .*planet: live')) { $problems += 'status did not report the planet as live' }
    if (-not $curvesExisted -and -not (Test-Path $curvesFile)) { $problems += 'curves export wrote no file' }

    # Planet size: whatever the setting is, the planet must be exactly that share of the shipped
    # Mars, 45,594,999.269 mol (the -Vanilla run's tank, which never moves), with the same air per cell.
    $sizeLine = @($answers -match 'planet size: ([\d.]+) of shipped')
    if ($sizeLine.Count -eq 0) { $problems += 'status did not report the planet size' }
    else {
        $size = [double]($sizeLine[0] -replace '.*planet size: ([\d.]+) of shipped.*', '$1')
        $expected = 45594999.269 * $size
        Write-Host ("planet size {0}: tank started at {1:0.000} mol, expected {2:0.000}" -f $size, $rows[0].Tank, $expected)
        if ([math]::Abs($rows[0].Tank - $expected) -gt [math]::Max(1.0, $expected * 1e-6)) { $problems += 'the planet is not the size the setting says' }
        # Numeric, not textual: by the time status runs an outdoor cell has drawn its share, which
        # shows in the fifth decimal on a small planet.
        $co2Line = @($answers -match 'CarbonDioxide\s+([\d.]+)')
        $co2 = if ($co2Line.Count) { [double]($co2Line[0] -replace '.*CarbonDioxide\s+([\d.]+).*', '$1') } else { -1 }
        Write-Host ("CO2 per outdoor cell {0} mol (Mars ships 8.66)" -f $co2)
        if ([math]::Abs($co2 - 8.66) -gt 0.001) { $problems += 'the air per outdoor cell changed with the planet size' }
    }

    if ($problems.Count -gt 0) { throw ("LiveCheck FAILED: " + ($problems -join '; ')) }
    Write-Host 'LiveCheck OK'
}
finally {
    Stop-Game
    foreach ($key in $envKeys) { Remove-Item "Env:$key" -ErrorAction SilentlyContinue }
    # BepInEx\config is the real one, shared with normal play. Only remove a curves file this run made.
    if (-not $curvesExisted -and (Test-Path $curvesFile)) { Remove-Item $curvesFile -Force }
    if ($null -ne $configSaved) { [System.IO.File]::WriteAllBytes($configFile, $configSaved) }
    elseif (Test-Path $configFile) { Remove-Item $configFile -Force }
    if ($TestServer) {
        # Only the saves this run made; the test server's own baseline saves stay.
        if (-not $Keep -and $null -ne $savesBefore) {
            Get-ChildItem $saveDir -Directory -ErrorAction SilentlyContinue | Where-Object { $savesBefore -notcontains $_.Name } |
                ForEach-Object { Remove-Item $_.FullName -Recurse -Force }
        }
    }
    elseif ($Keep) {
        Write-Host "Kept for inspection in ${GameDir}: $($names -join ', '). Delete them before the next run."
    }
    else {
        foreach ($name in $names) {
            $path = Join-Path $GameDir $name
            if (Test-Path $path) { Remove-Item $path -Recurse -Force }
        }
        if (Test-Path $settingFile) { Remove-Item $settingFile -Force }
        if ($settingMoved) { Move-Item $settingAside $settingFile }
    }
}
