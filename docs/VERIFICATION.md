# Verification

**A static audit is not enough for this mod.** Three code audits missed D12; the first live
save-load run showed 5,800 mol appearing from nowhere. Run the live tests after any change to
`src/Patching/` and after a game update. Close the game first; each run takes about four minutes, and only one can run at a time.

```powershell
.\build.ps1 -Deploy                         # build, PatchCheck, stage package, copy to local mods
.\tools\LiveCheck\run.ps1                   # conservation, console command, planet size
.\tools\LiveCheck\run.ps1 -SaveLoad         # save mid-spread, load, total unchanged
.\tools\LiveCheck\run.ps1 -Reset            # terraform, reset, save, load WITHOUT the mod: stock
.\tools\LiveCheck\run.ps1 -Vanilla          # control: without the mod the gas vanishes
.\tools\LiveCheck\run.ps1 -WallVent         # the wall vent fix: a cell appears, the planet total does not move
.\tools\LiveCheck\run.ps1 -Space            # gas released in space: deleted and counted with the setting on, back to the planet with it off
.\tools\LiveCheck\run.ps1 -BuildOver       # building over an occupied outdoor cell: the planet total does not move
.\tools\LiveCheck\run.ps1 -BuildOver -Unguarded   # the same with the guard off: it must duplicate, or the check proves nothing
.\tools\LiveCheck\run.ps1 -Weather         # a cloud bucket filling must not overwrite weather that is already running
.\tools\LiveCheck\run.ps1 -Weather -Vanilla      # control: unmodded it does overwrite it
.\tools\LiveCheck\run.ps1 -CustomWorld     # a world written here, not shipped by the game: the mod fills in what it leaves out
.\tools\LiveCheck\run.ps1 -CustomWorld -ZeroVolume   # the same world declaring no planet volume: the mod must refuse it
.\tools\LiveCheck\run.ps1 -Strip           # air taken OUT through outdoor cells: what share do cells hold while it leaves
.\tools\LiveCheck\run.ps1 -WalkCost        # what a per-tick walk over every atmosphere costs; add to -Strip or the default
.\tools\LiveCheck\run.ps1 -Sidecar         # per-world settings: nineteen hostile files, and the one path that may delete air
.\tools\LiveCheck\run.ps1 -Schedule        # the two storm rules: nineteen cases through the game's own scheduler
.\tools\LiveCheck\run.ps1 -Observe -Orbit 180 -OrbitTick 40   # move the season half a year at tick 40
.\tools\LiveCheck\run.ps1 -Clean          # remove what an interrupted run left behind, and nothing else
.\tools\LiveCheck\run.ps1 -MenuPressure     # the new-game menu sees the shipped planet, not the resized one
.\tools\LiveCheck\run.ps1 -Rescale          # terraform size: the planet scales whole and its air does not move
.\tools\LiveCheck\run.ps1 -CometFlight      # comets on the space map: arrive on time, run dry where the rule says, survive a save mid-flight
.\tools\LiveCheck\run.ps1 -CometActions     # Cut, Rig, Burn and Fuel by a real rocket at real sites, a save while Fuel runs, Launch, and the save without the mod
.\tools\LiveCheck\run.ps1 -CometSky         # a parked comet in the game's sky: a Ground Telescope locks on, a dish holds the link, the Map icon is the point under it, a save, a storm, the save without the mod
.\tools\LiveCheck\run.ps1 -CometLand        # comets brought down by terraform comet down: committed and thrown from the origin, mineral, into the band; the sky, the warning, the gas, a save in a fall, the save without the mod
.\tools\LiveCheck\run.ps1 -CometFireControl # a dish brings comets down: the link only pointed and powered, no burn without it, committed at the point under the comet and thrown along a bearing, cut short, too short, at the horizon, overhead, into the band, a save mid-throw, the save without the mod
.\tools\LiveCheck\run.ps1 -CometZones       # the console comet's safe distance, sight and preview; near the impact: real structures at measured distances from a console and a rocket comet thrown onto a target, ground zero, the fireball's burn, the wave, the rocks, one pass, kept across a save
.\tools\LiveCheck\run.ps1 -CometDebug       # the staging verbs (discover, rocket, fill, arrive, strand, down) against the game's own discovery, trip and arrival, and comets off: nothing offered, shown or answered, kept across a save, back when on
.\tools\Stage8\task.ps1 -Root G:\TRStage8 -User lu   # bt only: a dedicated server and a rendered client see the same comets, icons and impacts (tools/Stage8/README.md)
.\tools\LiveCheck\run.ps1 -Rescale -RescaleBy 0.37             # the same, shrinking rather than growing
.\tools\LiveCheck\run.ps1 -Dump tools\Balance\gamedata.json   # game data for tools/Balance
.\tools\LiveCheck\run.ps1 -Model -World Venus -SetAir "CarbonDioxide=23;Oxygen=48"     # judged: the game's temperature against the simulator's
.\tools\LiveCheck\run.ps1 -Observe -World Venus -SetAir "CarbonDioxide=23;Oxygen=48"   # the same, printed and not judged
.\tools\LiveCheck\run.ps1 -Model -World Vulcan2 -Storm VulcanAshStorm -StormTick 40    # judged, with a storm forced on at tick 40
```

**No test launch registers with Steam.** A game that registers with the machine's Steam client marks the
account as playing (`Software\Valve\Steam\RunningAppID` in the user's registry hive) and the same account
cannot then play elsewhere. LiveCheck, CometShot, Timelapse and the Stage 8 server run in batch mode, where the
game never starts its Steam client. The Stage 8 client is rendered, so its copy has no Steam API library and
carries a BepInEx plugin (`tools/Stage8/NoSteam`) that refuses every Steam client and server init before the
game's first one and judges it on every launch. Every launching script refuses to start while RunningAppID is
non-zero in any user hive it can read, reads it every few seconds while an instance runs, and stops its own
instances and fails the moment it is non-zero (`tools/SteamGuard.ps1`; details in `tools/Stage8/README.md`,
"No Steam").

| Tool | Proves | Cannot prove |
| --- | --- | --- |
| `tools/PatchCheck` (run by `build.ps1`) | Required targets exist, each tank method asks the question exactly once, the rewritten IL runs (it calls the rewritten `AddEnergy` and `RemoveEnergy`). The trace gas transpiler is applied on its own and must rewrite the lerp's one take and compile; `TraceGases.CheckArithmetic` must show the planet paying for every mole it moves, the per-cell, per-tick and planet bounds holding, and a gas above the line left alone. Mutation-checked (0.11.0): dropping the clamp to what the planet holds, or not charging the tick's budget, fails it. Rocket combustion (0.12.0): the shape check reads `CombustEngine` with Mono.Cecil and finds the shipped 0.96; an engine that burns twice, or works its rate out, must be refused; the transpiler must apply and compile; with no world running the rate is the shipped one; and the game's own `GasMixture.Combust` burns 10 mol of a 2:1 and a 68 % methane premix, half and half, and hydrazine, at both rates (ASSUMPTIONS R2) | Anything reaching Unity native code: outside Unity the CLR refuses to compile it ("ECall methods must be packaged into a system module"). The save guard is one; it reports `bound` and the extras are then not attempted |
| LiveCheck default | In a real headless Mars world: mod loads, the in-game self-test passes, every part compiles under Unity, the tick runs live, 100,000 mol injected outdoors spreads over about 4,300 cells and drains into the tank with tank plus cells level to 1 mol and gaining exactly what was injected, almost all of it as the gas injected; `terraform` status, `curves export`, `curves reload` answer correctly; the planet is exactly the set share of shipped Mars (45,594,999.269 mol) with 8.66 mol CO2 per cell | Play, building, other worlds, sky, weather, multiplayer |
| `-SaveLoad` | A save taken with about 4,300 cells in flight loads back with the total unchanged (D1, D12) | |
| `-Reset` | After terraform, dirtying ice caps, clouds and both heat stores, `terraform reset confirm`, save: the **unmodded** game loads a planet at stock, plus at most what the outdoor cells still standing could hand back afterwards (what they held times how much denser than stock the planet was), and within 0.01 K | |
| `-Vanilla` | The control: the default scenario fails without the mod, so its pass means something | |
| `-BuildOver` | Building into an occupied outdoor cell (D2). A headless run cannot build a structure, so the driver calls what a structure calls, `AtmosphericEventInstance.StructureBlockingGrid`. It makes two neighbouring cells in open sky, gives both gas (a cell holding what the planet holds is culled on the next tick, `Atmosphere.IsLive`), waits for the simulation to link them as open neighbours, tops the first one up, and hands over the grid. Tank plus cells must not move | That a real structure reaches this by the same route, and whether a cell being there afterwards means anything: the neighbours the divide filled push gas straight back and the game rebuilds one |
| `-BuildOver -Unguarded` | The counterfactual, and the reason the run above is worth anything: the same run with the mod's `Deregister` guard unpatched must show the duplicate. **`-Vanilla` is no control here** (D2 is the only defect where that is true): unmodded the planet discards whatever it is handed, so the defect costs nothing until the mod switches the planet simulation on | |
| `-Weather` | A cloud bucket filling while other weather is already running (D6). The driver starts snow, fills the liquid clouds past their volume, and reads what the next tick did. Snow is the case that reaches the defect: the game's own guard only steps aside for a storm or for rain, which leaves its snow branch unreachable. The bucket must come back empty, which is what says the tick reached this code at all, and snow must still be the running event with its length untouched | That clouds fill this way in play rather than by hand, and how often it happens |
| `-Weather -Vanilla` | The control: unmodded, the same run must replace the running snow with rain | |
| `-Strip` | The direction a player stripping a planet actually goes, which the injection scenario does not cover. A headless run cannot build a vent, so the driver does what an inward `ActiveVent` does, cloning the outdoor cell at its own grid and removing gas from it, at `-StripCells` grids for `-StripTicks` ticks, discarding what it takes. Not judged as a conservation test: it reports what share of the planet outdoor cells hold while air is leaving, which is the number the storm rule's measure turns on | That a real vent keeps the same number of cells open. The floor stands in for the vent structure, which cannot be built headless |
| `-WalkCost` | What a per-tick walk over every atmosphere costs, timed from inside the planet tick where such a measure would sit, printed in microseconds against the cell count. Add it to the default scenario, which sweeps 1 cell to about 4,300 and back, or to `-Strip` | Main-thread frame cost. It is timed against the 500 ms tick, which is the right budget for `Guards.Upkeep` and the wrong one for D10 |
| `-Sidecar` | Per-world settings. Two phases: make a world, then load it and rewrite its settings file one shape at a time, calling the mod's own read path on each, so a real file over the real code is what is judged. The config asks for a 500 kPa ceiling throughout and every line prints it, so a run where the config was not asking cannot read as a pass. Nineteen cases: a ceiling of 0, -5, 99999999 and -INF; every field -5; NaN and INF scales; a zero half-life; a nil half-life; one field only; no file; not XML; no station name; a folder that moved; version 99; and a read after the sidecar has stood down | The client branch, which cannot be faked headlessly |
| Ceiling across loads (0.11.7, by hand on a dedicated server, no LiveCheck mode) | The ceiling reads the planet's own tank, not the game's per-tick copy that a load leaves at the shipped world. Venus at 0.05, ceiling 100 kPa, planet at 63 kPa: three save and restart cycles, 32,638,530.42 mol every time (before the fix each load cut it by 100/238.6). Venus pushed over the ceiling with `terraform gas add` to 435.995 and to 141.791 kPa: the next tick cut it by exactly 100 over that (to 23,541,245 and 34,234,359 mol, within 30 mol of the arithmetic), and a restart kept it. A new Venus starts at a true 238.636 kPa and is cut by 0.41905 once, which is right. No ceiling, and Mars2 with a 100 kPa ceiling: restarts lose nothing | The planet's temperature then answers the thinner air, so it settles below the ceiling (45.6 and 82.3 kPa here); that is how the ceiling has always worked. A `terraform` reading before the first tick after a load was not caught: the server ticks before its console answers |
| `-Upgrade -OldRoot <checkout>` | A world made by the previous release, loaded by this one. Builds the mod in a git worktree of the earlier tag, makes Mars with it under a tuned config (greenhouse 1.7, heat limit 33, Custom planet size 0.02, no ceiling) and saves; then sets the config's ceiling to 0.5 kPa, the damage case, and loads the world with this build. It must take everything but the ceiling from the config, refuse the ceiling, write its own settings file, keep the typed custom size, and hold the planet's total at what was saved. `-Control` loads with the earlier release again instead; `-UpgradeCeiling 0` leaves the ceiling alone | A real player's save, with a base in it |
| `-RainSave` | Rain on a world that ships no weather (Mimas), across a save and a load. A cloud is filled, the planet tick empties it into the air and schedules rain for real, the world is saved, then loaded in a fresh instance. The game saves no weather state on such a world (`WeatherManager.CreateSaveData` returns null), so the rain is expected to be gone after the load; what is judged is the planet's whole store, tank plus the three reservoirs | Rain that is already falling at the save, rather than scheduled |
| `-Sessions` | Several worlds in one game session, switched with the console's own `file start`. World A is changed with `terraform set` (lowering the heat limit must ask first; a value that is not on or off and an unknown key must be refused), then the config is changed through the BepInEx entry, the way the config editor does it. World B is created and must start from the new config; A, loaded again, must still have what `terraform set` gave it; B, loaded again, must still have what it started with. Values in force and values in the file are both read at every step. The mod's config file is restored byte for byte afterwards | That the in-game config editor fires the same `SettingChanged` event the driver does |
| `-Schedule` | The two storm rules (STORMS.md). Nothing else reaches them: `-Storm` and `-Weather` force an event on through `ImmediatelyActivateWeatherEvent`, which never asks the scheduler, and waiting cannot work because scheduling needs a world-start cooldown measured in days. So the driver clears the game's own cooldowns and runs the two lines `WeatherManager.ManagerUpdate` runs, from the main thread; nothing scheduled means suppressed. Nineteen cases: the world as shipped, a stripped planet, a stripped planet whose storm happens in orbit, a world with one of each (40 picks, the ordinary storm must be turned away every time it comes up), a world that ships no air at all, an air the run finds inside all five bounds with the game's own formula, that air with the mild rule off, each of the five bounds moved past the measured value on its own, the toxin bound broken with hydrazine (which has no greenhouse curve, so it moves the toxins and nothing else), the same air in its warmest and its coldest season with the floor put between the two, a solar storm with the setting that stops one off and then on, a weatherless world, and the readout's line about rain being held back, read in the same frame the cloud is filled | Multiplayer. It cannot prove a player ever reaches these states; and a run that never sees both sides of the mixed world's pick would prove only one branch, so the counts are checked |
| `-Orbit <degrees> -OrbitTick <n>` | Moves the season, at that tick, by that many degrees of the world's own orbit; 360 is a year. Through `OrbitalSimulation.SetSimulationTime`, the public way into `SetAllBodies`: writing `SimulationTimeSeconds` alone leaves every distance, and so the solar percent, exactly where it was. For `-Observe` and the default scenario; `-Schedule` walks the year itself | |
| `-CustomWorld` | A world the mod has never seen. `tools/LiveCheck/GameData/TRTestWorld/TRTestWorld.xml` is written here, not shipped by the game, and staged into the test mod's `GameData`, which is where `WorldManager.LoadDataFiles` reads worlds from. It has air and its own `Temperature` curve and leaves out the greenhouse and density curves, so the mod has to supply those two, and add nothing at all while the air is as the file sets it. Nothing of the game's is copied: the world names the terrain, sun and sky the game installed, and `StreamingAssetLoader.GetPathRoots` resolves those against StreamingAssets | That a Workshop world is built this way; only that a world the mod has no knowledge of works |
| `-CustomWorld -ZeroVolume` | The same world declaring a planet of no volume, which every per-cell share would divide by. The mod must warn and leave the planet as shipped | |
| `-MenuPressure` | The new-game menu's mix (D16). While a resized planet is being played, `GlobalGasMix.Create` on the same world data has to give the shipped planet at the shipped volume, because the menu divides one by the other to show a pressure | That the menu screen itself reads it; only that what it reads is built right |
| `-Rescale` | `terraform size <share> confirm` on a live planet, with the ice caps, the clouds and both heat stores loaded first so they are not zero. The command runs from the main thread while the planet ticks on its own, which is how a console command reaches it, and the figures either side are read under the tank lock: the air per outdoor cell, the pressure and both heat offsets in kelvin must not move at all, while volume, moles, cells, cap and cloud contents and the cap volume all move by the same factor. Then forty more rescales from the main thread holding nothing, which is where a rescale that did not take the lock would tear a tick in half: every one must answer, the planet must still be ticking, and it must end back at the share asked for. That share is `-RescaleBy` times the planet's present size, measured in the game, so it can never be the share the planet already is. The refusals are asked for too (zero, not a number, out of range, and no `confirm`), and status must still report that the setting and the planet disagree | That the new size survives a save and a load (the tank's volume is in the save data the `-SaveLoad` path already exercises), and multiplayer. A run that does not hit the unlocked window proves nothing about it |
| `-Space` | Gas released in space (`SpaceDeletesGas`). From the planet tick, with the world's setting on and then off (set the way the console sets it, without the file write): a cell at 1,001 m is filled with 500 mol and removed through the game's own pool removal, then another is filled with 1,000 mol and left to spread and drain. The planet side is the tank, its three reservoirs and every cell below the line. On: the planet side must not move, and every mole that leaves space must be in the mod's lost-to-space total. Off: the total must not move, and every mole that leaves space must reach the planet. Both drains must fall under half within 160 ticks | Whether a rocket's own venting, or a rocket parked in space, reaches these paths; that needs a built rocket |
| `-Rockets` | Rocket engines burn completely (`RocketsBurnCompletely`). From the planet tick, once: a new world must have the setting on and the rule installed. With it on and then off, the game's own `TryCombust` burns a free engine chamber at the rate the mod hands an engine: a 2:1 and a 68 % methane premix must leave no oxygen on and exactly the shipped 4 % off, hydrazine none on and 4 % off. Every engine prefab's rated thrust, worked out through the rewritten `CombustEngine`, must be 2 to 6 % higher on and exactly the load figure off; both are put back | A rocket flying, its exhaust cells on a fuel air, and the automatic landing after switching (R5); those need a built rocket |
| `-PlanetBurn` | The planet's air burns (`PlanetAirBurns`), PLANET-COMBUSTION.md Appendix H's five headless cases on Vulcan2 (case 4 on Mars2), each with the switch on and controls off. A block of 20 outdoor cells beside open ground stands in for a base; every reading is taken in a postfix on the mod's fire upkeep, one line a tick. Judged in the driver: the block never gains a held gas during a mixing the hold was in force for, the planet burns at the game's share (formula written out), and each case's own condition; the gas reaching the block before the fire lights (the one-tick lead, ASSUMPTIONS.md F5) is reported. `-BurnCase n`, `-BurnOff`, `-BurnTicks`. On 0.13.0 all five cases passed, switch on and off; case 1 put the lead at one tick, six cells, 2.9e-4 mol of oxygen and 166 J, against about 1,200 ticks, 9 mol and 5.2 MJ with the switch off | Vents and devices a player built, which keep their own cells live (the leak test covers those); a player connected |
| `-CometFlight` | Comets on the space map (COMET-ROCKETS.md, stage 3), across two instances of one Mars2 world. The first discovers a real site with the game's own discovery and makes three comets there with `terraform comet make`; the game's own `RocketMotherboard.RemoveSpaceMapNode` must leave the site a comet holds and remove a second site with none; then all three go to Entry at once. A, with a quarter more fuel than it needs, must arrive within 0.5 s + 0.1 % of the rule's time by the shared clock, and within 0.5 % of a flight the driver steps itself as `Rocket.PhysicsUpdate` steps a rocket, with the fuel the rule leaves; B, with half of what A needs, must stop at the rule's share, hop and progress and not move in the next 30 s; with C partway, the world is saved. The second instance loads it: the mod's line for each comet at the load must equal its line at the save, every number round-trip exact; C must go back on the clock at the seconds it had flown; A parked at Entry (found by role) with the fuel it arrived with, B at the same hop and progress between the same two nodes, every comet's site and route the same by node identity (Entry and the hub by role, a static node by template, a site by template and parent), and C must arrive on time over the two instances together. Each expectation comes from the game's own pathfinder, `NodeTransit` and molar masses. Written for 0.18.0, **not yet run** | The map icon (the map is never drawn headless), a client, Cut, Rig and Fuel |
| `-CometActions` | The rocket actions that make and send a comet (COMET-ROCKETS.md, stage 4), across three instances of one Mars2 world, by a real rocket: an engine mount (the game makes its rocket network and Rocket as it registers), a Rocket Miner with a Basic drill head, a Medium gas fuel tank holding 18,000 mol of methane, 8,500 of oxygen and 500 of nitrogen, and a Large payload bay holding a Payload Delivery Container with two Pumped Gas engine kits, all from the game's prefabs, joined with the calls the game's load makes and stood at real sites the game's own discovery made. The first instance: four Cut cycles at an ice site, the comet's moles judged against the rule from the site's own `TotalOreAtLocation` and ice, gas by gas, its weight by the rule, the site's density and richness against the game's own depletion applied as many times in the game's float arithmetic, and no ice made (mined total, the miner's stack and its export slot unchanged); Rig by the game's Deploy, two kits to two engines, the kits out of the container in the frame the engines are counted and their objects destroyed 2 s later, the container still in the bay; two Burn cycles on a comet of methane, oxygen and nitrogen at a second site, each against the rule from the comet as it stood, the nitrogen and the site untouched, the fuel gained exactly the gas lost; two Cut cycles at a mineral site, a mineral comet of the rule's ore; then Fuel, every tick judged from what the tank held after the last, only the 2:1 premix moving and the comet gaining exactly what the tank lost, and the world saved while Fuel runs. The second instance loads it: every comet's line at the load must equal its line at the save, the rocket must be back in Fuel at the site its comet waits at, Fuel must go on by the rule, and Launch must send the comet to arrive at Entry in the rule's time with the rule's fuel left and the rocket idle. The third loads the same save with the mod removed: the rocket must be there, idle, at its node, with its parts. Written for 0.19.0, **not yet run** | The parts sit outside the hull's cells and have no cable: the driver holds their power on. The buttons and the panel lines (nothing is drawn headless), a client, the Fuel action on a real rocket's pipes, and the landing of a comet |
| `-CometSky` | The comet parked at Entry in the game's sky (COMET-ROCKETS.md, stage 5), across three instances of one Mars2 world. The first parks a 100,000 mol water comet from a site the game's own discovery made, with eight engines and 2 % more fuel than its route takes, and spawns from the game's prefabs a launch pad (the game hangs it under Entry as a pad), a Large Satellite Dish at a Setting of 7,500 W, its angles calibrated against its own boresight (`LiveDish`), and a Ground Telescope built facing north, their power held on and the telescope's cover open by the driver. Judged: **body**, the comet in the game's lists of bodies (by its CelestialHash, circling the planet, in the planet's own list) with every orbital element the rule's, and its direction within 0.01° of the rule's; **frame**, the rule's scene rotation applied to the game's own positions of the planet and the star within 0.01° of the game's sun, the planet's day angle and anomaly the game's; **link**, once the comet is 15° up, the dish pointed at it by its own angles (within 2° by its own boresight) for five frames: the link held (Ratio 7,500 over `CometLinkWatts`, the comet's CelestialHash), and the Map motherboard's icon the map's sky rule's point under the comet from the dish (0.24.0), on the map, from the rule's direction at the icon's own clock to 1e-6 m and within 5 m of the point under the direction the game's sky shows; **sighting** (0.25.0), once on a pass at least 10° up and still 5° up 60 s on: the telescope turned 30° off the comet, not locked on it, reads Orientation and SolarAngle as the mod sighted it, the rule's `CometSkyRules.Sighting` of the direction it was read from, that direction within 0.1° of where the game's sky shows the comet; then turned every frame to what it reads, as a chip would every tick, it locks onto the comet within 60 s, its target the last sighting, its AlignmentError within 5°, both still the rule's sighting while it is locked; and turned to them every frame for 20 s more, locked in every frame the comet is below 80° up, the sighting having moved; **telescope**, aimed every frame by its own Horizontal and Vertical at the rule's bearing of the body's direction; once its own Horizontal and Vertical put the dish within 1° of the comet for 2 s (the dish turns at 180 x the telescope's MovementSpeed degrees a second on each axis, read from the game, 3.6°/s on bt, and is given twice the longest turn plus 30 s), its CelestialHash the comet's, its AlignmentError at most 2°, and its OrbitPeriod, Inclination, Eccentricity, SemiMajorAxis, DistanceKm (to 0.01 km), TrueAnomaly and CelestialParentHash the rule's. Then a save, and the comet's direction at a clock time 30 s after it, by the rule from the elements the game's body holds. The second instance loads it: the body back with the same elements (compared here), the same direction at that clock time to 1e-7 (compared here), the telescope locked again, and `MarsDustStorm` started: every orbit reading NaN and the parent hash 0 while the CelestialHash stays the comet's; then, in the storm, the telescope turned 30° off the comet while it is up: Orientation and SolarAngle NaN (0.25.0). The third loads the same save with the mod removed: the telescope there, the sky the world's own with no comet in it. Written for 0.20.0, the bay's aim replaced by the dish's link for 0.23.0, the point laid on the map from the dish for 0.24.0, the telescope's sighting for 0.25.0, **not yet run** | The glow in the sky and the Map motherboard's drawing (nothing is drawn headless; the icon is judged as the data the panel draws), a client and a dedicated server, the Rocket Celestial Tracker, a burn (`-CometFireControl`) |
| `-CometLand` | Comets brought down from Entry (COMET-ROCKETS.md, stage 6, and "Landing on and off the map", 0.24.0), each by `terraform comet down` once it is more than 2° up, which commits it from the world's origin and throws it, through the same landing a dish's burn ends in (`-CometFireControl` proves the burn), across three instances of one Mars2 world: a launch pad, a rocket at Entry with a Rocket Celestial Tracker, and a Ground Telescope, their power held on by the driver. The first makes five comets at a site the game's own discovery made, each weighed by the mod's own make verb and given 2 % more fuel than its route takes plus 20,000 mol to burn at Entry, and sends them to Entry: A, 100,000 mol of water and carbon dioxide; B, a mineral comet of 2,000 units of ore; C, D and E, ice. A throw of 100,000 m/s, which E's fuel cannot give, is refused and costs it nothing. Then one at a time, each waiting for the last one's show to end: **A**, committed and not thrown: committed straight back (all of `DeorbitDeltaV`, nothing to the right), from no dish, at the point under it by the map's sky rule from the origin at the sky time it records (to 1e-6 m), on the map, the comet above the horizon; landing there (0.05 m); the Δv the rocket rule's for the fuel it spent and the fuel left what it had less that; the map's and the landing area's half-widths the game's and the setting's; the fall `EntryWindowSeconds` from the burn's end, the event's impact clock and point the landing's, the comet off the map; then out of the game's lists of bodies, the list shortened once at the game tick's main-thread moment and never in a frame, the tracker that pointed at the comet set back to the first body, the telescope still there; then at the impact, from the mod's own figures read under the tank lock either side, every gas of the tank changed by the rule's moles to 1e-9 (the arriving share of each of the comet's gases), the latent and outside stored heats in kelvin unchanged to 1e-9, one delivery, and the planet with its three reservoirs, read by the driver itself, changed by the same within 10 % and 100 mol; **B**, the mineral comet, thrown 60 m/s south-east: its throw that speed on that bearing, landing 3,000 m from where it was committed (0.05 m), and at the impact taking from every gas the tank holds as a gas the rule's moles from the air as it stood, in one proportion for every gas, with the stored heat in kelvin unchanged; **C**, thrown 140 m/s west: landing past the map's edge, inside the landing area, and once its zones have played out the pass having destroyed, burned, broken and rocked nothing, with no structure in any zone; **D**, thrown 20 m/s north, the world saved 8 s into its fall with E still parked and in the sky, the instance stopped before D lands. From the mod's own log, every burn must have warned once with between its fall less a second and its fall to impact and where it lands, each of A, B and C must have left the sky at the game tick's main-thread moment, and no line in either instance may name an index out of range or a list changed under a reader. The second instance loads the save: D must be back on the clock to land at the clock time it was saved to within 1e-6 s, its event made again with the same impact clock and point, warned again, its gases the same as at the save (compared here), and land once with the rule's moles; E still parked. The third loads the same save with the mod removed: the rocket there and idle, the telescope there, no comet in the sky. Written for 0.21.0, brought down by the verb for 0.23.0, committed and thrown for 0.24.0, **not yet run** | A player's own warning line (no player stands in a headless world: the host's line says where it lands and names no player), a client, the show drawn, and the breaks of a rocket comet's wave (stage 7: `-CometZones`) |
| `-CometFireControl` | Comets brought down from the ground by a Satellite dish (COMET-ROCKETS.md, "Ground fire control", 0.23.0, and "Landing on and off the map", 0.24.0), across three instances of one Mars2 world: a launch pad and a Small Satellite Dish at its full 200 W (0.25.0; a Large one at 7,500 W before), against the new world's default `CometLinkWatts` of 180 W, so it holds the link within 5°, its angles calibrated against its own boresight, held on and powered by the driver and pointed every frame by its own angles, as a load sets them, set once more so its boresight, which the game takes before it turns, is on them. Every burn pushes on the compass bearing straight back along the comet's track, as a chip would, read from the rule when the case starts; the burn's own track must be within 2° of it. The first makes seven comets at a site the game's own discovery made (one with twelve engines, the rest with four), each with 30,000 mol to spare at Entry, sends them and brings them to Entry at once with `terraform comet arrive`. **link**, on the first comet at least 25° up and still 15° up 45 s later: pointed 15° off (every off-pointing here, 15°, the edge's 4.5° and 5.5°, idle's 15° and B's 30°, is turned round the comet the way that keeps every other parked comet furthest from the boresight, and the comet under test must be the one nearest it: REPORT-035's 15° straight down along the bearing put the boresight 7.4° from another comet of the seven), no link, the dish's Ratio the game's own multiplier of the angle its boresight makes times 200 W over `CometLinkWatts`, CelestialHash, TargetX and TargetZ NaN, the comet logic values readable and the orders writable; 4.5° off, the link, and 5.5° off, none, each Ratio the rule's (0.25.0); pointed at it, the link, Ratio 200 over 180, the comet's CelestialHash, its Fuel, its Mass by its parts, Thrust 0 at Throttle 0, Progress 0, and the Map motherboard's point under it the map's sky rule from the dish (1e-6 m), on the map; the dish's TargetX and TargetZ that point exactly (0.25.0); unpowered, no link and TargetX and TargetZ NaN; powered again, the link again. Through every burn, every frame, TargetX and TargetZ must be the Map motherboard's icon for the dish's link (where it commits until it is committed, where it lands after), seen at least once where it commits, and where it lands for A, B, E and D (0.25.0). **idle**: Throttle 100 on the dish 15° off for 2 s: no burn and the fuel unchanged to the last bit. For every comet that lands, from the landing record: the burn ended for the reason the case gives; the record the burn's own as ended; committed where the map's sky rule from the dish puts the comet at the sky time it records (1e-6 m), on the map, above the horizon, with the backward and sideways Δv the rule's still-needed Δv along the push against the burn's track (1e-6 of `DeorbitDeltaV`); Progress 1; the Δv to commit it and the throw together the rocket rule's for the fuel spent (1e-6), and with one bearing all through the throw the rocket rule's Δv after the commitment along it (1e-6°); the landing the commitment point moved by the throw over the fall and held to the landing area (0.05 m); the fall from the burn's end and the event the landing's. **A**: committed and thrown on 3 s, then Throttle 0: 50 m from where it committed for every m/s thrown (or on the landing area's edge), and the Map motherboard's icon in the burn's last frame the rule's for a burn ending then (1e-6 m) and within a frame's throw of the landing. **B**: committed, the dish turned 30° away 1.5 s into a throw planned for 4 with Throttle still 100: ended for no dish holding the link, thrown less than the planned 4 s would have, on the same line, short of it. **C**: Throttle 0 at Progress 0.3: parked and in the sky, not committed, nothing thrown, its fuel what it had less what the burn spent, to 1e-9, and the Δv the rule's for that. **H**: on the twelve-engine comet, the burn started when the rule says it commits 1 to 3° above the horizon as it sets, ended once committed: committed at most 4° up, at the distance the map's sky rule gives along its bearing, within that share of the map's edge. **O**: the highest point of the highest pass in the next 1,500 s, at least 60° up, the burn started so the rule commits it there, ended once committed: committed at the distance the rule gives, nearest the dish. **E**: committed, then thrown outward from the middle of the map on the bearing from it through the commitment point until the throw carries it 600 m past the edge: landing past the map's edge inside the landing area, and once its zones have played out the pass having hit nothing. **D**: committed and 2 s into its throw, the world saved. The second instance loads it: once the comet is in the sky its burn goes back on the clock, committed where it was, commanded by the same dish at the same throttle and bearing as the dish's restored order, the fuel it had at the start the comet's now plus what the burn has spent, Progress 1; carried on 1 s and ended, it lands where the rule puts the burn's record. From the mod's own lines, the burn as saved and as loaded must be the same line, the dish's order as saved and as loaded the same, the burn back on the clock once, and nothing thrown in the mod's comet code. The third loads the same save with the mod removed: the dish there with its Setting, no comet in the sky. Written for 0.23.0, rewritten for 0.24.0, on a Small dish with TargetX and TargetZ for 0.25.0, **not yet run** | A dish on a cable network drawing its whole Setting while it commands (no cable headless), a Medium dish (its boresight follows its animator), a dish turned by its own logic values, a chip, a client (Stage 8), the show drawn, a commitment exactly overhead (the pure check's) |
| `-CometZones` | Where a console comet comes down (COMET.md section 2, 0.24.0) and what an impact does near where it lands (COMET-ROCKETS.md, "Near the impact", stage 7), across two instances of one Mars2 world. After the grid case it calls four console comets from the world's origin, each called off at once and judged on how far from the origin the event lands (0.5 m) and what the reply says: **S**, 100,000 mol with `range=300`, at its safe distance, the falling rocks' reach, the reply saying `range=` was closer than is safe; **V**, 100,000 mol with `range=` 1 km past where its fireball is seen, at the distance it is seen to, the reply saying so (skipped on a world drawn flat); **P**, a preview of 1e7 mol with `range=500`, at 500 m with no word of moving; **T**, a preview of 1e9 mol with no `range=`, too big to be both safe and seen, at its safe distance, the reply saying only its cloud will show (skipped where its safe distance is inside sight). It first builds a Composite Wall on the edge between four cells (x and z even, as the stage 8 driver first built its walls) and the same wall on a face, and removes both by the game's own removal of a structure its damage destroys: `StructuralArray.Clear` must throw once, for the wall on the edge alone. The game registers a structure whose grid is neither a face nor a centre of its cell in the cell's list only (`Cell.AddStructural`) but takes it out by clearing the cell's lookup at that grid (`GridController.RemoveGridStructure`), which cannot; that is the `IndexOutOfRangeException` in `Structure.OnDestroy` seen in stage 8. Every structure after it is built on its own face or centre (checked against its grids, as the removal works them out), and from there to the save, and in the second instance, `StructuralArray.Clear` must not throw at all. The first sets `MaxDamagingRocks` to 4 with `terraform set` and sends a console comet of a million moles of carbon dioxide north-west from the world's origin (the view a console comet is aimed from when nobody is online), halfway between its safe distance and where its fireball is seen, so `range=` is honoured, its whole line standing 200 m inside the 8,192 m on each axis past which the base game deletes a structure when a save loads (COMET.md, "Past the game's extent nothing survives a load"), and clear of the rocket comet's target and its line; every structure is checked inside that extent before it is built; while it falls it builds real structures from the game's prefabs, finished as a player finishes them (the last build state and its parts), on a line out from where the event says it lands, a metre above its ground, each group at a distance worked out from the zones and the wave in force and checked to stand 6 m or more inside its zone: a Reinforced Wall at half ground zero; an Airlock and a solar panel at 0.85 of it; a Reinforced Composite Window, a Composite Window, a solar panel and a frame 30 % of the way out through the fireball; an Airlock and a solar panel in the fireball past where the wave passes 1,000 kPa (left out if that is narrower than 16 m); eight frames at the inner edge of the falling rocks, twice the cap; a Composite Wall, a Manual Hatch and an Iron Wall where the wave is 400 kPa; a Composite Window, a Composite Wall and a frame where it is 220; a Composite Window and a frame at 180, past the falling rocks; a Composite Window at 120; a solar panel at twice the falling rocks' reach. Once everything the impact's pass scheduled has happened, plus 3 s, each is judged from its own limit and health read before the impact: in ground zero gone, and the pass's report naming it destroyed; elsewhere broken or gone where the wave passes its limit or its damage its health, else standing with a Burn of the rule's amount (to 1e-3) in the fireball and none outside it, a Brute of exactly 200 where a rock came down on it, the rock's own record saying it took 200, and none elsewhere; every structure line names where its rock landed, how far that was from the structure's middle and from the nearest of its colliders, and how many of them the game's 1 m sphere found, and the report's zone, break, creak and burn the rule's. The rocks must be the rule's for the places the report says the pass found and the event's seed, all in the falling rocks, every one come down, at most the cap, and the cap taken by the eight frames, the nearest; the pass must have gone over as many structures as the world held after the build. Then `terraform comet stop`, and a comet of a million moles of water made at a site the game's own discovery made with 60,000 mol to spare at Entry, sent to Entry, and once it is 30° up brought down with `terraform comet down`, committed from the origin and thrown at the speed and on the bearing that carry the point under it to (3,500, -3,500): it must land there (0.05 m), committed where the driver worked the point out; the same line is built out from where it lands, away from the origin, and judged the same way, the rocks by the rule alone. Every structure's state (gone, broken or standing, its Burn and Brute) is printed and the world saved. The second instance loads it and prints every state again; each must equal the one at the save, compared here, and the mod's own line for each impact's pass must have been logged with its count and time. Written for 0.22.0, the console cases and the thrown rocket comet added for 0.24.0, **not yet run** | Players at ground zero, in the fireball and under the rocks (none stands in a headless world: stage 8), a client's sounds, and the show drawn |
| `-CometDebug` | The staging verbs (COMET-ROCKETS.md, "Staging a situation in a game") and the comets switch ("Comets off"), across two instances of one Mars2 world, every verb run through the mod's console command as a player types it. The first: a new world has comets off and every comet verb refuses with the line that turns them on; `terraform set CometsEnabled true`; `terraform comet discover ice`, `mineral` and with no kind each make exactly one new site of that kind (ice with frozen gas, or ore or a reagent mix, holding ore), charted, under a charted node whose discovery points are back to 0, the answer naming its number in `terraform comet make`'s list; a rocket from the game's prefabs (as `-CometActions` builds one, its tank empty) stood in space at Entry and one left on the ground, which `terraform comet rocket` lists with its miner, bay and empty tank; the rocket in space moved to the ice site and back to Entry, each time at the node, in its rockets once and in no other node's, with no destination, no transit, Progress, velocity and both accelerations 0, idle, in space, not travelling, no action; then the game itself flies it back to the ice site (its own `ChangeTarget` and, hop by hop, its own `rocket instantmove`), which must leave the same, and the rocket log must hold one arrival a trip, the verb's as the game's; the rocket on the ground is refused and left as it was; `fill` puts 2:1 premix to the game's refuel figure, 30 MPa counted at 215 K, in the tank, at 215 K, and a second fill adds nothing; `terraform comet arrive` parks a comet at once at Entry with the rule's fuel left, the rule's seconds flown, sent that long before, and in the sky with the rule's orbit, and a comet sent the same way and left to arrive by itself must stand the same; a comet short of fuel is refused with where it runs out and, with `strand`, stops at the rule's share with no fuel and is not in the sky; a comet W, sent and arrived: while it is more than 2° below the horizon (if it is when the case starts) `terraform comet down` is refused with the line that says so and costs it nothing; once it is more than 2° up, brought down with `terraform comet down <W> 400 90`: falling at once, committed straight back (all of `DeorbitDeltaV`, nothing to the right), from no dish, at the point under it by the map's sky rule from the origin (1e-6 m), on the map, thrown 400 m/s east, landing on the landing area's east edge at the commitment point's z (0.05 m), the Δv the rocket rule's for the fuel it spent and the fuel left what it had less that, off the map, and landing, its show then stopped; then the rocket goes to the mineral site into Cut, a heavy comet is sent, and comets are turned off: no comet action offered at the site, no Map motherboard icon and no burn, the four verbs refusing with the line, no comet in the sky, the flight off the clock and still at the same second 3 s later, the rocket idle; the world is saved while off. The second loads it: comets still off for the world, the rocket at the same node, idle, everything still off; every comet as saved (both parked with the same fuel and out of the sky, the stranded one at its share, the stopped one off the clock at its second), every comet the mod saved read back the same (compared here); then comets on: both parked comets back in the sky with the rule's orbit, the stopped one flying on from its second, the rocket back in Cut by the mod (its stop, the save keeping its Cut, and its return all in the mod's log), and a Cut cycle by the rule. Every other comet scenario turns comets on for its world first. Written for 0.22.5, `down` as 0.24.0 has it, **not yet run** | A rocket ended mid-hop, a crewed rocket, a client seeing the moved rocket and the new site (the game's own sync), the map drawn, and turning comets off during a fall |
| `tools/Stage8` | Multiplayer (COMET-ROCKETS.md, stage 8), on bt only: a dedicated server of our own and a rendered client of our own under `G:\TRStage8`, on one machine, the client joining over 127.0.0.1. Through the rocket path: the planet sync (a state the client applied bit for bit one the host wrote, layout 7, the host's settings), the comet list at the server's clocks, the rocket map's comet icon, the sky body's direction at the server's clock to 1e-6, a burn of comet A from the server's Large Satellite Dish (on a pass rising well into the sky, Throttle 25 on the bearing straight back along its track; 2 s after it commits A, then thrown toward the world's middle) worked out on the client from its own copy at the server's clock (what it gave and threw to 1e-9, where it committed A to 1e-6 m, where it lands if it ends then to 1e-6 m) and its Map motherboard icon where the game draws it, A landing where the rule puts its burn, the fall's warning with the client's own distance, the impact event and its show on the client, the push the client's own game gives its player, the host's suit damage reaching the client, structures by the impact the same on both, the darker sky. Then a console comet the client calls with `serverrun`, aimed from that player; a late join during a comet called with nobody online, aimed from the world origin; and a save in the fall of D (brought down by `terraform comet down` once it is up), the load held paused until the client is back, the comet landing at the saved clock on both. Screen captures on the client. No launch registers with Steam: the client copy has no Steam API library and its NoSteam plugin refuses the game's own Steam init, judged on every client launch, and RunningAppID is read every few seconds by both `run.ps1` and `task.ps1`, the run failing at once if it is ever non-zero. Every judged line is listed in `tools/Stage8/README.md`. Written for 0.22.1, comet A brought down by the server's dish for 0.23.0, committed and thrown for 0.24.0, **not yet run** | Two clients at once, a client on another machine, sound, frame time on a client |
| `-WallVent` | The wall vent fix (D15). A headless run cannot build a vent, so the driver hands the hook body the two grids a wall vent would, one with a cell and one without, from the planet tick where every mole reads live. A cell must appear at the empty side and tank plus cells must not move | That a real vent's two grids are these two, or what the vent then does with the cell |
| `-Model` | **Judged.** `-Observe`, then `tools/Balance/compare.py` rebuilds the simulator from what the game reported at every sample (air, sun angle, place in the orbit, latent and external heat) and fails the run if the game's temperature and the model's differ by more than `-Tolerance` (0.5 K). `-HeatK n` holds the planet's banked outside heat at n kelvin; `-SetAir2 ... -SetAir2Tick n` sets a second air later without touching clouds or ice caps; `-Storm <id> -StormTick n` forces a weather event on at tick n, because the game schedules one only after a cooldown of days. Passing: Venus, Vulcan, Europa mid-route, the Moon, Mimas with heat, ice caps melting back on Europa, and an ash storm on Vulcan both cooled and untouched, all within 0.35 K (TEMPERATURE.md) | Anything about how a player gets there |
| `-Observe` | Not judged. Prints the planet every five ticks through a fast day (`-DaySpeed`, default 10x) on any `-World`, with or without the mod (`-Vanilla`), optionally after setting the planet's air per outdoor cell (`-SetAir "Gas=mol;Gas=mol"`, unnamed gases emptied): sun angle, place in the orbit, the temperature outdoor cells get, the readout, pressure, gas, liquid, both clouds, ice caps, latent heat, weather, composition. This is how `tools/Balance` is held to the game: set the air a recipe or a path waypoint calls for and compare | Anything about how a player gets there |

Latest results, 2026-09-21, mod 0.9.0, every run at planet size 0.01. **The suite no longer depends
on the size it is run at.** It had been calibrated at 0.05, and at 0.01 two scenarios failed; neither
failure was the mod (see below).

- Default: tank plus cells varies 0.000 mol before the injection and 0.005 mol after it, across up to
  4,280 outdoor cells. The planet and its cells gained 99,999.970 mol of the 100,000 injected, of
  which 99,995.066 is carbon dioxide. Planet exactly 0.01 of shipped Mars, 8.6599 mol CO2 per cell.
- `-SaveLoad`: 0.000 mol across the save and load of 4,309 outdoor cells.
- `-Reset`: the unmodded game loads the planet 1.304 mol above stock, against the 2.575 mol the
  7.178 mol still standing in outdoor cells could hand back to a planet 21.95 % denser than stock.
  Ice caps, clouds and latent heat zero; external heat 2.0e4 J, about 2e-5 K.
- `-Rescale`, three runs, each from 0.01: to 0.025, to 0.137 and to 0.0037. Volume, moles, outdoor
  cells, ice caps, clouds and the ice cap volume all moved by exactly the factor; pressure
  (2.5614 kPa) and both heat offsets in kelvin did not move at all, and the air per outdoor cell was
  unchanged gas by gas. In each run 41 rescales crossed from the main thread into a ticking planet,
  every one answered, and the planet was still ticking and back at the share asked for afterwards.
- `-BuildOver`, first run live, 2026-09-21: a cell holding 5,014.057 mol with 6 open neighbours was
  built over, and tank plus cells held at 2,294,749.963 mol, unmoved to three decimals. With the
  guard off, the same run at the same numbers put 1,734.470 mol into the planet twice. It is less
  than the cell held because the event is queued: the cell goes on draining the ordinary way until
  the atmospherics pass applies it, and what lands twice is whatever is left at that moment. Both
  figures repeated exactly across runs.
- `-Weather`, first run live, 2026-09-21: with snow running and the liquid clouds filled past their
  volume, the tick emptied the bucket into the air and left snow running with its length unchanged at
  218.08. Unmodded, the same run replaced snow with rain and reset the length to 186.98. The bucket
  emptying in both is what says the tick reached the code rather than the check passing by default.
- `-CustomWorld`, first run live, 2026-09-21: a world written by hand loaded and ran. The mod's
  self-test balanced on 8.5 mol, which is the world's own air (6 CO2, 2 nitrogen, 0.5 oxygen per
  outdoor cell), and the planet read 5.999987, 1.999996 and 0.499999 at tick 40. It reported
  `fills greenhouse=True, density=True, base=False` and `adding 0 K now`, with the greenhouse and
  density parts both 0 K: a world nobody has touched reads exactly what its author set.
- `-CustomWorld -ZeroVolume`: the mod warned and stood down, the planet held 0.000 mol and the
  per-cell list was empty, which is the behaviour the guard is for. Three things it says on the way
  are wrong, all readout and none of them behaviour; see DEFECTS.md D19.
- `-Strip` and `-WalkCost`, first runs, 2026-09-21, size 0.05. **Outdoor cells hold almost nothing
  while air is being taken out**: 0.0007 % steady and 0.0402 % at the single tick where all 100 draw
  cells existed at once, against 5.2 % at the peak of a 100,000 mol injection. Of 100 cells built at
  once, 99 were gone by the next planet tick with their air back in the tank, culled for sitting at
  planet density with no open neighbours. Gas pushed out into the world spreads and makes cells; gas
  taken out of the world cannot make any. Conservation exact: unaccounted 0.000 mol.
  **The walk is cheap**: 270 ns per cell, so 1.2 ms at 4,289 cells, 0.25 % of a 500 ms tick, and
  iteration itself is 1.8 ns per entry with the whole cost in `GasMixture.GetTotalMoles`. Break-even
  at 1 % of a tick is about 18,500 cells. Together these are why the storm rule's measure counts the
  planet's five stores and not outdoor cells (docs/STORMS.md).
- `-Sidecar`, first runs, 2026-09-22. **Through all nineteen hostile files the planet held
  2,379,749.934 mol, varying by 0.000.** Every out-of-range or non-finite field was refused and fell
  back, the ceiling to off and the rest to the config, with one warning naming the full path and each
  refused field. A version 99 file was left untouched rather than overwritten. A file that was not XML
  was copied aside before being replaced, and the copy still held the hand edit.
  **The control is what makes that mean something**: `terraform set MaxPressureKPa 0.5 confirm`, the one path by
  which a loaded world may acquire a ceiling, deleted **83.3% of the planet in two ticks**. So the
  nineteen refusals are refusals, not a dead code path.
- `-Upgrade` from `v0.9.1`, 2026-09-22. The world 0.9.1 made and saved held **1,011,899.956 mol at the
  save and 1,011,899.956 mol 60 ticks after 0.10.0 loaded it**. With the config asking for a 0.5 kPa
  ceiling, the loaded world ran with none, at 2.908 kPa, and wrote `nil` into its new settings file;
  greenhouse 1.7, heat limit 33 and the 0.02 custom size came through from the 0.9.1 config, and the new
  storm settings took their defaults. **The control is what makes that mean something**: the same world
  loaded by 0.9.1 took the 0.5 kPa ceiling and held 162,104 mol at tick 60, about 84 % of its air
  deleted. Loaded outdoor cells read about 3,670 mol high at tick 5 and settle by tick 60, identically
  under 0.9.1 and 0.10.0, so it is not the upgrade's doing; the figure that matters is against the save.
- `-RainSave`, 2026-09-22, Mimas. The planet tick scheduled rain on a world that ships no weather, the
  save dropped it as the game does on such a world, and the planet's store was **8,000.000 mol after
  the save and 8,000.000 mol after the load**. Nothing is lost but the rest of that one rain.
- `-Schedule`, first runs, 2026-09-22, mod 0.10.0, Mars at planet size 0.05. **All nineteen
  cases decided the game's own scheduler correctly.** An untouched Mars reads exactly 1.0000 of its
  own starting air, is not stripped and is not mild (226.24 K coldest against a 263.15 K floor, and
  2.14 kPa against a 20 kPa minimum, both named), and it schedules its dust storm. Stripped to
  0.0027 of its starting air it schedules nothing at all, and the game's own predicate is never even
  asked for a pick. The same stripped planet still schedules a storm the moment that storm is marked
  as happening in orbit, which is the rule that removing air cannot stop radiation. On a world
  carrying one of each, 40 picks gave 24 solar storms, every one scheduled, and 16 ordinary storms,
  every one turned away, with the ordinary storm never once scheduled: that is the branch the
  scheduler's own predicate deliberately does not take. A world whose shipped gas list is empty is
  exempt from the strip rule with an empty planet.
  **The mild rule is judged against an air the run finds for itself**, by searching carbon dioxide
  against nitrogen with the game's own temperature formula for a mix inside all five bounds: 450 CO2
  and 550 N2 per outdoor cell, 281.74 to 296.24 K across the day, 292.81 to 307.88 kPa, no toxins.
  That air is mild and schedules nothing. Each of the five bounds was then moved past its measured
  value **on its own**, and each time exactly one bound failed, it was named with both numbers, and
  the storm came back. The toxin bound was broken with real gas instead: 2.43 kPa of hydrazine, which
  has no greenhouse index curve in the game's own `terraforming.xml`, moved the day by 0.30 K, the
  density term alone.
  **The season decides the last pair.** The same air, the same bounds, at two points in Mars's orbit
  picked by walking a whole year in ten-degree steps: the coldest point of the day is 282.175 K at
  99.80 % of the way to its sun and 272.273 K at 0.08 %, **9.90 K apart**. With the floor put between
  the two it is mild in one season and stormy in the other. Moving the season needs
  `OrbitalSimulation.SetSimulationTime`; writing `SimulationTimeSeconds` alone leaves every distance
  where it was.
  **The readout was read, not assumed**, including the line about rain being held back by a setting,
  which had to be taken in the same frame the cloud was filled because the planet tick empties a full
  cloud in the same pass it would schedule rain in.
- `-Observe -Orbit 180 -OrbitTick 40`, the same day, run to check the switch on its own: simulation
  time 0.5664 to 180.5664, **solar percent 99.8046 to 0.0766**, irradiance 494.99 W/m2, and every
  sample after it reports the new place in the orbit. Half a year in one call.
- `-Model` on Venus at `CarbonDioxide=23;Nitrogen=22;Oxygen=48`: largest gap 0.178 K over 50 samples,
  against a 0.5 K tolerance, with the planet at 322.18 K and its air steady (93.0 mol per cell, no
  liquid, clouds or ice caps).

**The planet trades species, and that is not a leak.** While thousands of outdoor cells hold nearly
pure carbon dioxide and the planet's own mix has shifted under them, the game's mixing moves totals
and takes the composition from whichever side it draws from, so the planet ends a little short of
carbon dioxide and a little over on everything else. Measured at size 0.01: carbon dioxide 4.9 mol
under the 100,000 injected, while oxygen, nitrogen and pollutant each ended 0.021 % over, which is
the same 4.9 mol, with the total exact to 0.005 mol. The trade is as large as the injection shifts
the planet's own composition, so it is about five times bigger at size 0.01 than at 0.05 (5.7 mol
against 1.3 mol on the tank alone). That is why an assertion on one gas within 5 mol only passed at
the size it was measured at. The suite now judges the total, which is what the scenario is about, and
then that what arrived is overwhelmingly the gas injected. The driver logs the planet gas by gas,
which is what told a trade from a leak.

`-Reset` had the same shape of problem: the cells still standing hand back what they hold over the
ticks between the reset and the save, and they were resting at the terraformed planet's density,
which is a larger share of a smaller planet. Its bound now comes from the run's own figures rather
than from a number measured once.

## The first played session

2026-09-20, mod 0.1.0 at tag `v0.1.0`. Mars, creative, planet size 0.01, so 50,000 outdoor cells.
Everything above this line was the headless driver. This is the first time a person played on the
mod, built on it, and read its numbers off the game's own instruments.

**The planet at rest.** Tick 1331: 455,940.230 mol, 2.144 kPa, 226.2 K, 9.118805 mol per outdoor
cell (CO2 8.659737, N2 0.269992, O2 0.131078, pollutant 0.057998). Temperature parts: base 240,
sun distance 10, greenhouse 1.5, density -25.3, weather 0, latent 0, external 0, and the mod
adding 0 K. The untouched-air invariant therefore holds in play, not only at world start. The
planet read 9.76 mol under the exact hundredth share of shipped Mars (455,949.993 mol), which is
the air the one real outdoor cell was holding, so planet size is exact in play too.

**Drawing planet air in.** A powered active vent set Inward (`VentDirection.Inward` is 1, Outward
is 0) fed a pipe network serving a sealed 7,436 L space. By tick 4360 the planet read
448,732.870 mol, so 7,207.360 mol had left it, and the space held 2,395.24 mol at 636.33 kPa and
237.6 K. Its volume, computed from the gas law at every sample, was a constant 7,436 L, which is
the check that the instrument itself is sound.

**What arrives is the planet's own mix.** The drawn gas matched the planet to seven figures at the
in-game gas sensor and again at the vent's pipe side: CO2 share 0.9496571 and 0.9496570, against a
planet that moved only from 0.949656 to 0.949657 across the whole run. Nitrogen, oxygen and
pollutant matched to the same decimal. So a take is a share of the planet, not a fixed recipe, and
draining the planet does not drift its composition.

**Real outdoor cells drain back to the tank.** The door was opened and the space vented (room down
to 10.323 mol, 2.711 kPa). The planet recovered over about two minutes: 452,612.715 mol at tick
4480, 455,905.624 at tick 4582. Of the 7,207.360 mol that left, 7,172.754 came back. The residual
is 34.606 mol, 0.0076 % of the planet and about 3.8 cells' worth, still held in the real outdoor
cells by the door. Nothing overshot, so nothing was created. This settles a question the code left
open: a real outdoor cell does not sit at planet density in equilibrium, it drains.

**External heat, first seen in play.** Venting 636 kPa gas into a 2 kPa planet booked
`ExternalInputEnergyOffset` 0.13 K. It rose to 0.18 K while gas was still returning, because every
returning parcel books its own heat, then fell to 0.17 K once the flow stopped. At the default 60
minute half-life the fade is slow. One room of compressed gas is worth a fifth of a kelvin, so the
50 K cap is a long way off at base scale (ASSUMPTIONS.md M8).

**Save and load in play.** Saved, quit to the menu, reloaded: 455,905.624 to 455,905.530 mol, a
drift of 0.094 mol. That is two parts in ten million, a hundredth of one outdoor cell, against the
5,793 mol defect D12 used to put in the file, but it is not the headless test's 0.000 mol either:
the base was still moving gas when the save was taken. The external heat offset of 0.18 K survived
the save. The self-test re-armed on world load and passed, reporting 9.118 mol per cell against
9.119 earlier, tracking air that really was that much thinner.

**A storm on untouched air.** `storm start` gave a weather offset of -7 K and the parts added up as
reported: 245 + 10 + 1.5 + 11.9 - 7 + 0.17 = 261.6 K. The mod still added 0 K, which is right: on
untouched air a storm offset is deliberately unscaled, and the scaling engages only on a planet the
mod has filled in (DEFECTS.md D17).

**Sensors read the planet.** The in-game Gas Sensor's gas ratios matched the planet to seven
figures throughout, which confirms in play what had only been read in the code: an outdoor sensor
and the atmos analyser see the planet's own air.

Not covered by this session: the sky, frame time in a large base, rain and snow on a small planet,
multiplayer, and any world but Mars.

## The first Vulcan session

2026-09-20, mod 0.1.0, creative, planet size 0.01, so 50,000 outdoor cells. Mars was played; this
world was flown: the planet's air was set by a memory edit, the same thing the driver's `-SetAir`
does, so none of it is gameplay. Every number below was read out of the game's memory rather than off
the console readout. It is the first time the mod's own temperature response drove a planet outside
the test driver.

**At spawn, untouched.** 2,849,897 mol, 56.998 mol per outdoor cell against the shipped 57.000 (CO2
12, volatiles 27, pollutant 15, hydrogen 3). The 103 mol under the exact hundredth share is about two
outdoor cells' worth, the same reading as Mars's 9.76 mol. `AggregateTemperature` 503.41 K; parts sun
angle 506.53, sun distance -3.11, greenhouse 0.00, density 0.00, weather 0, latent 0, external 0.01,
and the mod adding 0 K.

Two things follow that no earlier evidence gave:

- **Vulcan ships neither a greenhouse nor a density curve.** Both parts read exactly 0.00 in the live
  game. That is what the dump said (GAME-MODEL.md), and it is why the mod fills both in here.
- **The untouched-air invariant holds on a world the mod fills in.** On Mars the mod defers to the
  game entirely, so adding 0 K there is true for free. On Vulcan both halves of the rule are live and
  it still adds exactly 0 K on the starting air.

**The response, on a real planet.** The air was then overwritten to the fire-safe recipe (19 CO2, 46
N2, 193 O2, 1 pollutant per cell, the volatiles and hydrogen zeroed): 12,950,000 mol, 259.000 per
cell, the hundredth share exactly. `Climate.LastAdjustment` read **-131.044 K**. The parts were sun
angle 404.72, sun distance -0.65, greenhouse 0.00, density 0.00, external 0.01, so the game alone
would have read 404.08 K; the planet read **273.04 K**.

`tools/Balance` on that air gives 272.85 K at the cold end of the day, 0.19 K under what the game
read. The sample was near dusk: its base term pins the sun angle at 94.2 degrees, and there the model
gives an adjustment of -131.10 K and a planet of 273.00 K, so model and game are 0.04 K apart on the
same inputs. The judged Vulcan runs already covered this air headless (TEMPERATURE.md); what is new
is that the rule behaves the same in a world someone is standing in.

Not covered by this session: playing Vulcan rather than editing its air, and everything the Mars
session did not cover either.

## The leak test

`tools/LeakTest/leaktest.py` answers two questions about the planet's fire with built things rather than a
driver's block of cells: does a leak still hurt where it is made, and does gas that drains away ever come
back to a base. It runs on a dedicated test server only, the folder `TR_TEST_SERVER` names, through that
server's own StationGod pipe, and stops the server if a game client starts.

- **The site.** A creative Vulcan2 world at size 0.05. Stations stand at 2, 4, 8, 16 and 32 m from a release
  point and one at 100 m the other way, standing in for a base. Each holds a powered active vent drawing
  inward (so its cell trades air with the planet, as a base's intake does), a tank, plain and heavy cable,
  plain and insulated pipe, a solar panel, an iron wall and a steel frame; the tanks at 8 m and 100 m hold
  467 mol of oxygen, to see whether a fire sets off a second one.
- **A release** is either a tank emptied through a valve into a passive vent at the release point, or a lone
  pipe filled past its burst pressure.
- **A run** starts the server from the site's save, sets the switches with `terraform set`, releases, and
  reads every station's health through StationGod before and after. The LiveCheck driver, loaded beside the
  mod, logs from inside the fire upkeep every tick: the outdoor cells summed in rings round the release point
  and each station (cells, burning cells, oxygen, nitrous oxide, methane, hottest), the planet's fire and its
  heat, and every burn of a cell near a station, caught at the burn.
- **The matrix** is 50 to 20,000 mol of oxygen, both release kinds, at midday, dusk and night, oxygen with
  nitrous oxide, each with the fire on and off, a control with nothing released, and a 3 million mol dump
  into the planet at night. `python tools/LeakTest/leaktest.py` runs all of it in priority order, or only
  the runs whose names contain the words given (`midday_Oxygen_1000_gas_on`). `followup.py` adds the armed
  hold-back and trace hold runs; `report.py` turns the logs in `results/` into an HTML report.
- **Derived per run:** what burnt in the outdoor cells (released, less what the planet burnt, less what is
  left), how long the leak took to drain, the fire's reach and the damage by distance, what reached the far
  station, and the planet's fire: when it lit and went out, what it burnt and the heat it added.

What the runs found is in PLANET-COMBUSTION.md, *Measured*.

## The census

```powershell
python tools\census\census.py <decompile folder> --check
```

Lists every method in the game that touches the planet or outdoor air and fails unless each has a verdict in
`tools/census/ledger.csv` and every bypass is fixed or accepted in writing (INTERACTIONS.md). Run it after a
game update, against a fresh decompile (`ilspycmd -p -o <folder> Assembly-CSharp.dll`): anything new or moved
comes up as unclassified. It needs a decompile, so it runs locally, not on GitHub; GitHub does check that every
census pattern still matches its sample.

## What runs on GitHub, and what cannot

`.github/workflows/ci.yml` runs on every push. The mod cannot be compiled there: it references the
game's assemblies, which are not ours to publish, and no public reference package for Stationeers
exists (checked nuget.org and nuget.bepinex.dev). So CI runs what needs no game:

- `tools/ci/check_repo.py` (with `--tree` the files alone, which works without git too: `test_repo_files.py`): one version everywhere and in the changelog; About.xml and the embedded
  default curves are well-formed; **the temperature rule's constants are identical in `Climate.cs` and
  `planet.py`**; doc links resolve; files `build.ps1` ships exist; no game data, binaries, decompiled
  code, locally excluded file or email address is tracked, and every commit has a noreply identity.
- `tools/ci/test_model.py` on a synthetic fixture (`make_fixture.py`; invented worlds and straight-line
  curves, nothing from the game): untouched air reads as shipped under any settings, a world with its
  own curves is left alone, a stripped hot world reaches equilibrium, thinning never widens the swing,
  coolants are not amplified, no cliff at the anchoring threshold, the freeze rule, and the solver and
  path planner run end to end. Mutation-checked: removing the damping clamp or amplifying coolants
  fails it.

The build, PatchCheck and LiveCheck need the game and run locally. A self-hosted runner on a machine
with the game would close that gap, but a self-hosted runner on a public repository runs strangers'
pull requests on that machine, so it is not set up.

## How LiveCheck works

`tools/LiveCheck/LiveCheck.cs` is a second BepInEx plugin, never shipped, that only acts in batch
mode. It unpauses the world, injects CO2 into an outdoor cell at y = 300 m, runs the console
command, optionally dirties the other reservoirs, resets, saves, or dumps game data, all selected
by environment variables that `run.ps1` sets. It samples tank and outdoor-cell totals from a Harmony
prefix on the planet tick, because that runs on the simulation thread with the previous tick's
workers joined: every value is current and at rest.

`run.ps1` stages the mod and the driver into `<game>\mods`, starts
`rocketstation.exe -batchmode -nographics -logFile <file> -new Mars2` (or `-file start <station> Mars2`
for scenarios that save), reads `BepInEx\LogOutput.log`, judges, kills the instance it started, and
removes what it created. It refuses to start if any of that already exists or the game is running.

## Facts about running the game headless (each cost a failed run)

- Batch mode uses the **game install folder** as its save root, not `Documents\My Games`. It creates
  `mods`, `saves`, `scripts`, `thumbnails`, `modconfig.xml`, `modrepos.xml`, `setting.xml` there. Real
  saves and the real mod list are never touched. `BepInEx\config` **is** shared with normal play.
- LaunchPad lists `<game>\mods` before the game creates that folder, so it must exist beforehand.
- With `-logFile`, plugin output goes to `BepInEx\LogOutput.log`, not the Unity log: in batch mode BepInEx
  writes nothing of its own to Unity's log (its Chainloader adds the Unity log listener only off batch mode),
  and a line written with UnityEngine's `Debug.Log` reaches only the Unity log (`[Logging.Disk] WriteUnityLog`
  is false by default). The mod writes every line through BepInEx's logger, and `check_repo.py` fails a
  `Debug.Log` under `src/`: the comet's lines were once written with it and no judge could see them.
- A headless new world pauses itself (`World.NewAsync` calls `SetGamePause(true)`) and nothing
  unpauses it until a player acts. `GameTickCount` stays 0. The driver calls `SetGamePause(false)`.
- `-settings X Y` launch arguments are overwritten when the settings file loads later.
- The instance opens a LAN host on port 27016 while it runs.
- `-file start <station> <world>` loads the station's latest save or creates the world and saves.
- The one exception in the Unity log, `GameManager.MajorUpdatePopup` NullReference, is the game's
  own in batch mode.
- Totals read from `Update` are a tick stale (the mole cache). The first harness read them there
  and reported a 6,000 mol swing that did not exist.
- A judged sample has to report the exact inputs its own temperature was computed from. The sun
  moves about 0.7 degrees a tick at `-DaySpeed 10` and a base curve can fall 15 K per degree, so
  the driver takes the angle and the orbit position first and hands them to the game, and prints
  them to four decimals. Printing them to one cost 0.7 K of apparent disagreement.
- `-Dump` samples the base temperature curve every degree, not every five. Five-degree samples,
  interpolated, were 5 K out where Vulcan's curve bends at dusk, and a storm's scaling turned that
  into 1.2 K. Only `compare.py` reads the curve off the knots; everything else in `tools/Balance`
  evaluates on them, so the finer grid changes no recipe.
- **A forced weather event need not be the one you named.** `-Storm <id>` and the game's own
  `storm start <id>` both end in `WeatherManager.ImmediatelyActivateWeatherEvent(string)`, which
  looks the id up with `DataCollection.Get<WeatherEvent>` and, when that returns null, silently
  falls back to `GetNextWeatherEvent()`: a random pick from the world's own list. The console
  prints "Started weather event." before the lookup, so the only sign of a miss is a separate
  `error getting WeatherEvent Id:` line. **Seen in play**: `storm start MarsDustStorm` printed
  that error and started an event anyway. Why the lookup misses is **unresolved**. Everything the
  code says should make it work: `WorldManager.LoadDataFiles` loads every xml under `S/Data`,
  `MarsDustStorm` is a `<WeatherEvent>` at game-data level in `S/Data/weather.xml` and has every
  field `WeatherEvent.IsValid` asks for, `Initialize` then registers it under
  `Animator.StringToHash(Id)`, the console passes the id with its case intact, and the lookup
  hashes it the same way. Nothing clears the registry.
  This does not touch the runs already recorded, because `LiveCheck.StartStorm` prints
  `WeatherManager.CurrentWeatherEvent.Id` and the event's day and night offsets **after**
  activating, so the driver reports what really ran. Read that line, not the id asked for. The
  Vulcan runs report -275 K and +150 K, which in `S/Data/weather.xml` is `VulcanAshStorm` and
  nothing else (the world's other event, `VulcanSolarStorm`, is +500 and +100). Mars2 ships one
  event, so a fallback there can only pick `MarsDustStorm`.

## On Linux

`modsystem.json` says how LU's ModSystem builds, checks and packs the mod on Linux. What is not run there:

- **`tools/PatchCheck`**, which applies all patches to the game's own code: it needs the .NET Framework of Windows. It is
  compiled, and ModSystem's Harmony check reads the `[HarmonyPatch]` labels instead: does the method exist, with the
  parameters the patch asks for. That the changed code still compiles is only seen on Windows (`build.ps1`).
- **The route and cost part of `tools/ci/test_model.py`** (`--without-solver`): it needs numpy and scipy.
- **`tools/Balance/test_fire.py`**, which needs game data dumped by a run, and everything under `tools/LiveCheck`,
  `tools/Stage8` and `tools/LeakTest`, which needs the running game. LiveCheck is compiled.
