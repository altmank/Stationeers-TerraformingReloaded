# How the mod is built

## Shape

| File | Holds |
| --- | --- |
| `src/Plugin.cs` | BepInEx entry. Binds config (with LaunchPad editor tags), loads curves, applies patches, registers sync and the console command, optional status logging from `Update` |
| `src/Settings.cs` | Plain static values the patches read, plus the `Log` sinks and the `PlanetSizePreset` enum |
| `src/Patching/Gate.cs` | `Enabled()` and the transpiler that swaps the game's eight `get_IsGlobalInteraction` calls for it |
| `src/Patching/Guards.cs` | Patch bodies for the defects (DEFECTS.md) and the sky throttle |
| `src/Patching/Climate.cs` | Temperature rule for worlds that ship without curves (anchored greenhouse, proportional swing damping, airless base); the curves file |
| `src/Patching/Storms.cs` | The two rules that stop a world scheduling its own storm, the day forecast behind the second, and the readout that says which one fired (STORMS.md) |
| `src/Patching/StormBounds.cs` | The storm floor and ceiling: the rule that limits a running storm's share of the temperature, and its own check (STORMS.md, Part four) |
| `src/Patching/Sidecar.cs` | Per-world settings: the file beside each save, what a world may carry, and the fail-closed rule for the pressure ceiling (SIDECAR.md) |
| `src/Patching/Planet.cs` | Whole-planet operations: planet size at creation, rescaling the planet being played, reset to shipped |
| `src/Patching/TraceGases.cs` | Trace gases gather where they are consumed: the outdoor lerp draws more of a gas the planet holds only a trace of, paid for by the planet, with its bounds and its own arithmetic check |
| `src/Patching/SelfTest.cs` | Game-change alarms: is the game's own switch still off, does the temperature formula still use the parts the mod adjusts, and a once-per-world take-and-give round trip on the live planet |
| `src/Patching/Patcher.cs` | Applies everything, in an order that cannot leave the game half converted |
| `src/Sync.cs` | Host to client planet state through LaunchPadBooster |
| `src/TerraformCommand.cs` | `terraform` console command |
| `tools/PatchCheck` | Out-of-game patch pre-flight |
| `tools/LiveCheck` | Headless in-game test driver and runner |
| `tools/Balance` | Pacing and temperature design model |
| `tools/census` | Every game method that touches the planet or outdoor air, with a verdict each (INTERACTIONS.md) |
| `tools/ci` | Checks that need no game |

Nothing under `src/Patching/` references BepInEx, so `tools/PatchCheck` can load and run it.

## Patches

Required set, all or nothing. If any target is missing or a call site count is off, nothing is
patched and the game runs as shipped:

| Target | Kind | Purpose |
| --- | --- | --- |
| PAS `CloneGlobalGasMix`, `GetGlobalMoles`, `TakeGlobalGasMix`, `TakeGlobalMoles`, `GiveToGlobal`, `AddEnergy`, `RemoveEnergy` | transpiler | The switch. Each must contain exactly one getter call, counted before and after |
| PAS `TickPlanetarySimulation` | prefix + finalizer | Hold the tank lock (D8); the once-per-world self-test; upkeep: fade and bound outside heat and latent heat (D3, D4, D14), keep clouds, ice caps and phase rates in proportion to the planet (D16), pressure ceiling |
| PAS `GiveToGlobal` | prefix | Refuse bad mixtures (D7); delete and count a give from a space cell's mixing, on a world with `SpaceDeletesGas` on |
| `AtmosphericEventInstance.DivideWorldAtmosphere` | prefix + finalizer | Flag for D2 |
| `AtmosphericsManager.Deregister(Atmosphere)` | prefix | Empty an already-distributed cell (D2); otherwise, on a world with `SpaceDeletesGas` on, empty and count a cell at or above the space line |
| PAS `CreateGlobalAtmosphere` | prefix | World start, before the planet exists: read this world's own settings, or fall back with the ceiling off. First in the patch set, and required, because a failure here would leave every world running on raw config |
| PAS `CreateGlobalAtmosphere` | postfix | World start: allow or disallow (tutorials, a planet with no volume), invalidate the climate cache, arm the self-test |
| `XmlSaveLoad.GetWorldData` | prefix | Refresh caches before the save reads them (D12). Applied last and on its own, because it reaches Unity native code and PatchCheck must tell that apart from a real failure |

Extras, each independent; a failure costs only that part. The temperature pair is applied even when the
required set stands down, so a planet already terraformed keeps its temperature:

| Target | Purpose |
| --- | --- |
| `WeatherManager.ScheduleWeatherEvent` prefix | D6 in the tick; out of the tick, turns away an event a suppressed world may not have (STORMS.md) |
| `WeatherManager.CanScheduleWeatherEvent` prefix | Answers the scheduler's own predicate false when every event this world ships is suppressed, so the pick is never evaluated (STORMS.md) |
| `World.Initialize` prefix + finalizer | Is this a new world or a loaded one? Taken from the game rather than inferred, and live only for that call, so it cannot leak into a later world start |
| `SaveHelper.CreateSaveDirectory` postfix | Write a new world's settings file. Refuses when no world is in play, because the workshop importer calls it from the main menu |
| `SaveHelper.DoSave` prefix + postfix | The console's `save <name>` over another station: once the save has worked, replace that station's settings file, so its pressure ceiling does not reach this world (SIDECAR.md) |
| PAS `Clear` postfix | Leaving a world: back to the config, ceiling off, so the new-world screen does not read the last world played |
| `GlobalGasMix.GetGlobalGasMixTemperature(data, angle, percent)` postfix, `PAS.CacheTemperatureCurveOffsets` postfix | Temperature response and its readout (TEMPERATURE.md). Refused if the formula no longer calls the four part getters, or the one-argument overload no longer calls this one |
| `GlobalGasMix.Create` postfix, with a prefix and finalizer on PAS `CreateGlobalAtmosphere` and `RegenerateGlobalFromData` | Planet size, applied only while the game builds the planet being played (D16) |
| `WallVent.OnAtmosphericTick` prefix | A wall vent to outdoors mixes with a real cell, not the read-only copy (D15) |
| `Atmosphere.LerpToGlobalAtmosphere` transpiler | Trace gases gather (below). Its one call to `TakeGlobalGasMix` becomes `TraceGases.TakeForLerp`. Refused unless the lerp takes from the planet exactly once and `TraceGases.CheckArithmetic` passes on the game's own types |
| `Atmosphere.MixInWorld` prefix + finalizer | Gas released in space (below). Marks the thread while a cell at or above the space line mixes. Refused unless the shape check passes; without it the give filter and the removal guard delete nothing |
| `RocketEngineBase.CombustEngine` transpiler | Rocket engines burn completely (below). Its one constant rate becomes `Rockets.CombustionRate()`. Refused unless the method calls `TryCombust` once, with a constant rate between 0 and 1 |
| `GasMixtureHelper.Create(GlobalGasMix, MatterState)` postfix | The planet's air burns (below). While the planet burns, every copy of its air the game hands a cell has the side the fire uses up taken out. Refused unless the exchange take, a new cell, the mixing take and the read-only copy each copy the air through it once, and `PlanetCombustionCheck.CheckArithmetic` passes on the game's own types |
| `Atmosphere.MixInWorld` prefix | The planet's air burns: a cell that burnt last tick and trades air with the planet is the spark. Installed with the postfix above; either missing refuses the rule |
| `AtmosphericScattering.UpdateAtmosphericScatteringToGlobalAtmosphere` prefix + postfix, then `ManagerUpdate` transpiler | Sky follows the air, throttled (D9). Throttle first, so the sky is never on without it |

## Detecting a game update that matters

Shape is not behaviour, so there are three layers:

1. **Shape, before patching** (`Patcher`): every required target exists and each tank method asks the
   switch question exactly once. Any miss: nothing is patched.
2. **Meaning, before patching** (`SelfTest`): the game's own `IsGlobalInteraction` still answers false
   (if the developers switch the planet on themselves the mod stands down rather than stack on it),
   and `GetGlobalGasMixTemperature` still calls the four part getters the temperature rule is worked
   out against, and its one-argument overload still calls it (otherwise that part is off); and
   `Atmosphere.PartialPressureHumanToxins` still reads all five gases the mild storm rule counts as
   toxic, which the game publishes nowhere else (otherwise that one bound stands down and the other
   four still apply).
3. **Behaviour, in the world** (`SelfTest.RunIfPending`, first live planet tick of every world, under
   the tank lock): take one outdoor cell of air from the planet, check it fell by exactly that, give it
   back, check it returned, restore the heat counter. Pass leaves the planet as found to within the
   rounding of one cell's air. Fail sets `Gate.Fault`: takes and gives go back to shipped behaviour
   until restart (a new world does not clear it), an error in the log, `terraform` status says so.
   The temperature rule keeps running, so a planet already terraformed does not jump. Airless
   planets report skipped once, quietly, and run when the first air arrives. **Verified live**: "passed:
   take and give of 9.119 mol balanced" on Mars, and LiveCheck now needs that line.

A world whose `GlobalAtmosphere` has no usable `Volume` (possible in a custom world) is left as shipped.

## Trace gases

Experimental and off by default (`TraceGasGatheringEnabled`, per world). A gas the planet holds less than `TraceGasLine` of per 8000 L outdoor cell (default 0.001 mol, a
hundred times the 0.00001 mol a cell deletes, a tenth of the thinnest gas a shipped world starts with)
is a trace. For a trace, an exchanging outdoor cell is handed `TraceGasGathering` times its normal draw
(the speed at the trace line: default 200, settable 1 to 2000) just under the line, times 2 for every factor of ten the
gas sits further below it, smoothly (`base x (line / share)^log10 2`), capped at 10 times the line speed (`CapTimesLineSpeed`).
A cell so handed moves toward that many times the planet's density of the gas, and a cell that
consumes it (a fire, an intake) takes that many times as much. Every other gas is untouched. The factor
per gas is worked out once a tick in `Refresh`, not per cell.

- **Where.** `TraceGases.Refresh` runs in the tick upkeep, under the tank lock, after the pressure
  ceiling: it picks this tick's traces and gives each a budget. `TakeForLerp` runs per exchanging cell
  on the atmosphere workers: the game's take, then, only if some gas is a trace and the gate is open,
  the extra under the tank lock (`Gather`).
- **Conserved.** The extra is subtracted from the tank in the same locked step that adds it to the drawn
  mix, at the temperature the take gave it; what the cell does not keep goes back through
  `GiveToGlobal`. `CheckArithmetic` builds a planet and a cell from the game's own types at load and
  checks the totals, the bounds, the temperature and that a gas above the line is left alone; the rule
  is not installed if it fails. PatchCheck runs it too.
- **Bounded.** One cell's extra is never more than the tank holds of that gas at that moment. What all cells
  together keep of the extra, the lerp's share `t` of it (`AtmosphereHelper.LerpRate()`, the same call
  the lerp has just made), is at most 1 % of what the tank held at the start of the tick
  (`MaxShareOfPoolPerTick`); the rest of the extra goes straight back in the same exchange. So gathering
  alone needs at least 69 ticks to halve a trace, however many cells border open ground. The base factor
  is settable up to 2000 and the effective factor is capped at 10 times it, relative so that a high base
  keeps its doubling. No absolute ceiling is needed: the most a cell is handed of a trace in a tick is
  base x line x `t`, at the line, whatever the cap (0.2 mol at the defaults and `t` 1, 2 mol at base
  2000), because the scaled factor grows slower than the share
  falls.
- **Cost.** On a planet with no trace gas, one volatile read per exchanging cell per tick. With one,
  a lock and a loop over the 13 gases: no allocation, no LINQ. The game's own exchange already takes
  that lock twice per cell.
- **Host only.** The gate is closed on a joining player's game, which never runs the exchange.

## Gas released in space

Off by default (`SpaceDeletesGas`, per world, in the tier that deletes; SIDECAR.md). On, gas a space
cell hands to the planet is deleted instead, and added to a running total (`Space.LostMoles`), which
the world's settings file records at each save that changed it and `terraform` prints as lost to space.

- **Where.** Three game sites hand a space cell's gas to the planet (GAME-MODEL.md). The lerp and the
  mixing share both run only inside `Atmosphere.MixInWorld`, so its prefix sets a `[ThreadStatic]` flag
  when the cell is at or above the line and the world has the setting on, and a finalizer clears it;
  `Guards.GivePrefix`, after its own checks, drops the mixture while the flag is set. The finalizer is
  what stops the flag outliving the call, including one that throws; the prefix always assigning it
  only means a stale flag could never reach the next mix on that thread. Removal is
  `Guards.DeregisterPrefix`: after the D2 branch, which empties a cell whose gas the divide has already
  passed on, a space cell is counted and emptied before the game hands it over.
- **Shape check.** `Space.CheckShape` reads the game's own IL and refuses to install unless the lerp
  gives to the planet once and asks `IsInSpaceAtmosphere` once, the mixing share gives once, `MixInWorld`
  calls each of those two once, `Deregister` gives once, and nothing else in `Atmosphere` or its nested
  types gives at all (two gives in total). A game update that adds a path is refused and logged, and
  `terraform` says the setting is on but nothing is deleted. The counter reads call operands straight off
  the IL, resolving one at a time. PatchCheck runs the same check against the installed game with a
  Mono.Cecil counter (outside Unity the runtime cannot open `MixInWorld`, whose locals are a
  `System.Span`), checks the two counters agree on six pairs, and checks that one extra give is refused.
- **Inlining.** A patch on a method the JIT has inlined into its caller does not run. `MixInWorld` is far
  too large to be an inlining candidate and `GiveToGlobal` takes a lock, so neither is one; the trace gas
  transpiler on `LerpToGlobalAtmosphere` carries the same caveat.
- **Beside trace gases.** Separate methods: the transpiler rewrites only the lerp's take, which the space
  side never makes (its target is an empty mix), and this rule patches `MixInWorld`, not the lerp.
- **Cost.** Per outdoor cell per tick: one field read with the setting off; with it on, a float compare.
- **Host only.** The mixing runs where `GameManager.RunSimulation` holds, and `GivePrefix` and
  `DeregisterPrefix` return at once when `Gate.Enabled()` is false, which it is on a joining player's
  game. The host sends the setting and the total with the planet (MULTIPLAYER.md).

## Rocket engines

On by default (`RocketsBurnCompletely`, per world, reversible; SIDECAR.md). Every rocket engine burns its
chamber in `RocketEngineBase.CombustEngine`, which hands `Atmosphere.TryCombust` a constant rate, 0.96,
so 4 % of the propellant that runs out first leaves unburnt (ASSUMPTIONS.md R1-R7).

- **Rewrite.** A transpiler replaces that one `ldc.r8` with a call to `Rockets.CombustionRate()`, which
  answers 1 when the world has the setting on and `Gate.Enabled()` holds, and otherwise the constant it
  replaced, read out of the instructions before the rewrite, so "as shipped" follows the game.
- **Shape check.** `Rockets.RateSite` takes the instruction list and finds the constant: an `ldc.r8`,
  then `ldc.i4.1` (`force: true`), then the call to `Atmosphere.TryCombust(double, bool)`, and that call
  made once in the method. Anything else is refused and logged, engines burn as shipped, and `terraform`
  says so. A rate outside (0, 1] is refused too: 0 tells `TryCombust` to work the rate out from the
  temperature, so 1 in its place would be a different rule. PatchCheck runs the check on a Mono.Cecil
  reading of the installed game, and two mutations of it (a second burn, a computed rate) must be refused.
- **Rated thrust.** The game rates each engine type once, at prefab load, through the same method. No
  world is running then, so the gate is closed and the rating is the game's own.
- **Cost.** Once per running engine per atmosphere tick: a field read and the gate's field reads.
- **Host only.** Engines burn inside the `RunSimulation` block; the gate is closed on a joining
  player's game, and the setting is not sent.

## The planet's air burns

Off by default (`PlanetAirBurns`, per world, reversible; SIDECAR.md), with two companion switches, also off:
the armed hold-back (`PlanetHoldsBackWhileIgnitable`) and the trace hold (`PlanetKeepsTraceGas`), both
carried by the same postfix (`PlanetHold`, `TraceHoldRule`). The design and every number are in
PLANET-COMBUSTION.md; the choices and their status are ASSUMPTIONS.md F0-F12.

- **The rule** (`FireRule`). Every planet tick, in the upkeep under the tank lock, after the phase change
  is put in proportion and before the pressure ceiling: one cell's worth of the tank's gas at the day's
  hottest hour goes through the game's own `GasMixture.IsAutoIgnition` (with a 5 K margin once lit by
  heat) and `TryCombust`'s quantity test; a spark is a burning cell that traded air with the planet
  last tick. If it burns, the rate is the game's `Atmosphere.GetCombustionMultiplierCurved` on that sample
  (a scratch `Atmosphere` per thread), and a gas-only copy of the whole tank goes through
  `GasMixture.Combust` at that rate and is written back. Liquids are never read or written.
- **The scarce side.** A copy of the sample burnt to completion by `GasMixture.Combust`: every oxidiser
  if the oxidisers come out empty, every fuel if the fuels do, hydrazine on its own. The fuel and
  oxidiser lists are the game's (`Combustion.Fuels`, `Oxidisers`, `Hypergolics`), cut to their gases.
- **The hold-back.** While the planet burns, a postfix on `GasMixtureHelper.Create(GlobalGasMix,
  MatterState)` zeroes the scarce side, quantity and heat together, in every copy of the tank it builds.
  Every way the game hands the planet's air to a cell copies it there and then removes exactly that copy
  (INTERACTIONS.md), so the planet stays whole. The mod's own copies (the self-test's round trip) run
  in a `[ThreadStatic]` scope that is not held. Trace gas gathering gives a held gas no budget. Decided
  at the upkeep, so a gas that reaches the planet during one tick's mixing can be handed out in that
  same mixing before the next tick lights the fire: a one-tick lead, measured by LiveCheck `-PlanetBurn`.
- **The heat.** Booked as a burnt cell books it: both stored heats grow with the heat capacity, as
  `Planet.AddGas` does, and the heat of combustion less the products' extra heat capacity times the
  current temperature joins the external counter and the mod's combustion heat counter. The tick's
  settling fades all of it and holds only the rest of external heat to the 50 K limit. The counter is
  saved in the world's settings file, scaled by rescale and gas add or remove, and zeroed by reset.
- **The peak** is the storm rules' cached sweep of the game's formula over the sun angles, shared
  (`Storms.DayPeak`): during a fire the air changes every tick, so it is taken again every tick.
- **Checked at load** by `PlanetCombustionCheck.CheckArithmetic` (Appendix H cases 1 to 16 of the
  specification, and cases 17 to 20 for the armed hold-back, both hold settings, the trace hold and the
  self-test's count) on the game's own types; the rule is not installed if it fails. PatchCheck runs the
  same check with the game's rate written out (the game's method needs Unity's `Math.Clamp`; its
  constants are read off its IL instead) and needs twelve broken rules to fail it, ten of the fire and
  two of the trace hold. Three errors in a
  session stand the rule down, with nothing held back.
- **Cost.** Per copy of the planet's air: one volatile read while nothing is held. Per outdoor cell per
  tick in the mixing prefix: one volatile read while the planet holds nothing it could burn. Per planet
  tick: a copy, a sample, and while a pair is present three game calls and a burn of a tank copy.
- **Host only.** The upkeep runs where the simulation runs and the postfix asks `Gate.Enabled()`.

## `Gate.Enabled()`

True only when: patches armed, no self-test fault, config enabled, the world is not a tutorial, not a network client,
and `GameState` is Running or Paused. Called per outdoor cell per tick on worker threads: field
reads only. `Gate.Describe()` says which condition is false, for the status readout.

`Gate.SkyEnabled()` is `Effective.DynamicSky` and `Enabled()` on a host. On a client it drops the
client check and asks instead that the host's planet has arrived since the world started
(`Gate.HostPlanet`), because the client's sky is rebuilt from the synced planet.

## Decisions, with the reason

| Decision | Reason |
| --- | --- |
| Rewrite call sites instead of patching the getter | A two-byte static getter is an inlining candidate |
| Hook `GlobalGasMix.Create`, not `GlobalAtmosphereData.GetVolume` | Same: one-line getter |
| Off while loading | D1 |
| Off on clients | A client can give (through `Deregister`) but never take, so its tank would only grow |
| Keep the game's `GiveToGlobal` body | Survives game updates |
| `LatentEnergyOffset` fades and is bounded like outside heat | The game books phase-change heat unevenly, so it is not bounded by the inventory: measured, 17 % stays after one freeze-and-return (DEFECTS.md D14). Earlier versions of these notes said to leave it alone; that was wrong |
| Every temperature term is measured from the world's starting air, and that is evaluated at world start | Requirement 4: an untouched world reads as stock. If it does not, the response switches itself off for that world |
| One postfix on the long temperature method, not three on one-line getters | The swing term multiplies base plus sun distance, which no single part can express; and one-line getters are inlining candidates |
| Sunlight for the anchor comes from the game's orbit range, no table | Custom worlds |
| A storm's temperature offset shrinks with the planet | Offsets are sized for the shipped world; unscaled, one ash storm freezes a finished Vulcan solid (D17) |
| The storm floor and ceiling limit only the storm's own share | A plain clamp of the temperature would warm a planet already below the floor, which is the mod moving the planet, not the storm; limited this way the result is always between the planet with and without the storm |
| Only one of the 17 read-only-copy bypasses is fixed | The owner's rule: no effort on minor sources. The wall vent moves rooms of gas and is how bases open to outdoors; the rest are a breath, a mask, or one portable's contents (INTERACTIONS.md) |
| Settings tagged as needing a restart do not apply live | The pressure ceiling deletes air for good; dragging its slider must not wipe a planet |
| The clouds and ice caps read the planet's air | The game asks the caps for their own temperature, and they hold no gas (DEFECTS.md D13) |
| Neither strength setting can change where a world ends up | Greenhouse strength is divided out of a hot world's gain, density strength is an exponent: a setting that silently makes Venus or Vulcan impossible is a trap (TEMPERATURE.md) |
| The temperature postfix catches its own exceptions and builds its per-world entry once, under a lock | It runs on every worker thread for every outdoor cell; a custom world that throws must not throw there every tick |
| Worlds with their own curves are never adjusted | Mars is the developers' tuning |
| Guards check `Gate.Enabled()`, not config | A guard acting while the gate is off would change the unmodded game. Exception: `Climate` runs on clients too, since they evaluate the same formula |
| Sync is optional for clients | LaunchPadBooster sections are skipped by a client without the mod; cells themselves are synced by the game. What such a client then shows is in MULTIPLAYER.md, and the player docs recommend the mod for everyone who joins |
| Sync payload walks the game's save object by reflection | A gas added in a later game build is carried without a change |
| Sync carries the host's response settings and `DynamicSky` after the planet | A client evaluates the temperature rule and rebuilds the sky itself; on its own config it would disagree with the host. Checked against `Limits` on arrival, like the settings file |
| The Sync section's first byte names its layout, and a shipped layout never changes | An unknown byte is skipped whole, so a peer with another layout loses the sync rather than misreading it |
| The planet size **setting** applies at creation only | The save stores the tank's volume, so a setting that applied live would rescale every save a player loads, including one 40 hours in |
| A live planet is rescaled only by `terraform size <share> confirm`, and it leaves the setting alone | A player picks the size before they have any feel for what it means, and the only other way to change it was `reset confirm`, which throws the progress away. Deliberate, on this planet, once |
| A rescale moves the clouds, the ice caps and both heat stores with the tank | What is frozen out is part of what is left to terraform, so a shrunk planet that kept its ice would melt the old share back into a smaller atmosphere; and the heat stores are energies divided by a heat capacity that has just moved, so leaving them would move the temperature |
| A rescale is refused unless the gate is on and this world's reservoirs were measured at its start | The tick upkeep is what holds the cloud and ice cap volumes and the phase rates in proportion to the planet, against sizes recorded at world start. With the mod stood down the contents would scale while the volumes did not, which is the disproportion the refusal exists to prevent, and the game's melt and freeze rates would be written by a mod that is meant to be leaving the game alone |
| A rescale says when it would raise or drain the global sea, and then goes ahead | `GlobalAtmosphereLiquid.RenderThreshold` is an absolute litre figure, the one planet-scale constant the game does not let follow planet size, so scaling the tank's liquid can cross it and flood or clear the outdoors. A player may want either side of that line, and rescaling back undoes it, so it is said in the prompt rather than refused |
| Pressure ceiling off by default | It was the old mod's behaviour, not the game's |
| `terraform reset` needs `confirm` | It cannot be undone except by loading an earlier save |
| A loaded world's pressure ceiling comes only from its own file, never from the config | It is the one setting that deletes rather than changes. Every other path sets it off, so a bug in the read path costs a player nothing. Enforced by a private field behind three named mutators, and pinned by `tools/ci/check_repo.py` |
| `CanScheduleWeatherEvent` is hooked as well as `ScheduleWeatherEvent` | The game evaluates `GetNextWeatherEvent()` as the argument to the second, so turning the pick away there still rolls a shared static `Random` about sixty times a second, for ever, on a world that will never get a storm |
| The scheduler's predicate is only answered when EVERY event a world ships is suppressed | Stripping never stops a solar storm. On a world with one of each, answering it would stop the solar storm too; the pick is turned away instead, at the cost of a roll per frame |
| The day forecast is cached on the air, and the two heat offsets are added back every tick | The sweep is 37 evaluations of the game's temperature formula. Latent and external heat are the same at every angle, so they come out of the cached figures and go back in fresh; the orbit and a running storm move it too, so the cache is keyed on those as well |
| Settings a world owns are read from `Effective`, not `Settings` | `Settings` is the config and BepInEx writes it whenever a slider moves. Overwriting it would show numbers in the editor that are not in force, and would need restoring when a world is left |
| Every setting that affects a world is world-scoped, and the config never reaches a world in play | LaunchPad has no save-scoped config, so the config can only mean one thing for every world. It decides what a new world starts with; `terraform set` changes the world being played. `Enabled` is the exception, because off means nothing is patched at all |
| The sky patch is always installed and asks `Gate.SkyEnabled` every frame | Whether the sky follows the air is per world, so it cannot be decided when patches are applied at startup |
| Trace gases are gathered by drawing more from the planet, not by making a consuming cell pull harder | The draw is the one place every mole a planet loses already passes through, and it is conservative by construction: the planet pays first, the cell gives back what it does not keep. Nothing is created, and the rule does not need to know what consumes the gas |
| The gathering budget is a share of the planet per tick, not a cap on the factor alone | A base with thousands of exchanging cells would otherwise draw a whole trace in a few ticks at any factor that is useful to a base with ten |
| Status logging runs from `Update`, not the tick | It must still report when the simulation is paused or the planet is off, which is when it is needed |

## Console

`terraform` (status), `terraform set [<key> [<value> [confirm]]]`, `terraform size <share> confirm`,
`terraform reset confirm`,
`terraform curves export`, `terraform curves reload`. Status totals are read off the simulation
thread and so lag a tick while gas is moving. The rescale takes the tank lock, so it cannot
interleave with a planet tick, and it reads its own before and after figures under that same hold;
it prints size, cells, moles and pressure either side of itself;
the pressure there is computed from the tank, not read from the game's per-tick planet readout,
which inside one command would be the same reading twice.

Status ends with the three reservoirs the game keeps beside the tank, through the field refs
`Planet` already holds: moles, the gases in each, and for the two clouds the litres of liquid they
hold against their own volume, which is the pair the tick compares (`_liquidClouds.VolumeOfLiquid()
>= _liquidClouds.Volume`) before it empties the cloud into the planet and schedules rain or snow.
The ice caps get no such pair: they carry a volume, and the mod keeps it in proportion with the
planet, but no game code ever compares their contents with it, so a capacity there would show a
limit that does not exist. The list steps over `Air` and `Fuel` by matter state, as the per-cell
list above it does; the game's own World Setting Tools window does not, and throws part way through
drawing because `GlobalGasMix.Get` has no case for them. That is the game's bug and is left alone.

After the reservoirs comes the `storms:` block, which is where the line about rain being held back
by a setting belongs because it is about the clouds printed just above it. It never answers a bare
no: every negative names the bound it failed with the measured value and the bound beside it, and it
always says which point in the orbit the mild rule was judged at, because that rule is seasonal and
without that line a world that gets a storm season every year reads as a bug. It reads the one
snapshot the planet tick publishes, so like the rest of the readout it can lag a tick, and on a
client it says whose answer it is rather than inventing one.

## Settings

`PlanetSize` preset and `CustomPlanetSize`; `Enabled`, `DynamicSky` (restart); `GhgResponseScale`,
`DensityResponseScale`, `AirlessAlbedo`, `MaxPressureKPa`, `WeatherOnWeatherlessWorlds`;
`ExternalHeatHalfLifeMinutes`, `MaxExternalOffsetKelvin`; `StormsStopWhenStripped`,
`StrippedAtmosphereShare`, `StormsStopWhenAtmosphereIsMild`, `MildAtmosphereColdestKelvin`,
`MildAtmosphereHottestKelvin`, `MildAtmosphereMinPressureKpa`, `MildAtmosphereMaxPressureKpa`,
`MildAtmosphereMaxToxinsKpa`, `MildAtmosphereStopsSolarStorms`, `StormFloorKelvin`, `StormCeilingKelvin`; `TraceGasGathering`, `TraceGasLine`;
`SpaceDeletesGas`; `RocketsBurnCompletely`; `PlanetAirBurns`;
`SyncIntervalSeconds`;
`StatusLogSeconds`. Player-facing descriptions are in the root README.
