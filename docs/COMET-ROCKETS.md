# Comets by rocket

Design for how a player makes a comet and brings it down, on branch `comet-impact`. The impact itself (the
show, the pressure wave, structures, players, sound, sky) is `COMET.md`. Built so far: the settings and
the pure rules (stage 2 of *Proof as it is built*, 0.17.0), the comet as an object on the space map that
flies to Entry by the rocket rule, saved with the world and sent to every player (stage 3, 0.18.0), the
rocket actions that make it and send it: Cut, Rig, Fuel, Burn and Launch (stage 4, 0.19.0), the parked
comet in the game's own sky, seen by the Ground Telescope and shown on the Map motherboard (stage 5, 0.20.0),
the landing: every player is warned, and the impact brings its gas or takes air away (stage 6, 0.21.0), what
the impact does near where it lands: ground zero, the fireball's heat, the wave and the falling rocks, in one
pass (stage 7, 0.22.0), ground fire control: a Satellite dish on the planet commands the parked comet's
engines, and a burn that takes enough speed off its orbit brings it down (0.23.0, *Ground fire control*), and where
it lands: committed at the point under it, laid on the map from the dish, then thrown along a compass bearing, on
the map or in the band past its edge (0.24.0, *Landing on and off the map*). Until 0.23.0 a rocket at Entry aimed
the comet with its payload bay and brought it down with a Deorbit action.

Comets are experimental and off by default (0.22.5): each world turns them on with `terraform set CometsEnabled
true`, at its player's own risk (*Comets off*, below).

Game facts below are from the decompile; file and line references are kept out of this public repo.

## What LU decided (2026-10-20 and 21)

- Comets come from the space map's existing ice and mineral sites. Discovery and survey are unchanged.
- Ice comets add gas to the planet. Mineral comets remove it. Both are in scope now.
- The comet is made by new rocket actions. Its flight comes from drill heads and engines; a new rocket part is
  a later upgrade, not this design.
- More work at the site makes a bigger comet, but one site must never deliver a third of a planet.
- The comet is a real object on the map. Between nodes it moves exactly as a rocket does: no stops on the way,
  no coasting, no rescue if it runs dry. Only the last step, from orbit to the ground, is new.
- Landing it well is the challenge, and a player can also skip that and see what happens. Nothing prevents a
  comet hitting a base, the player's own included. A supermassive comet brought down badly is a catastrophe.
- It never lands out of sight on the far side of the planet. Risk and the show stay part of every landing.
- Only part of the gas reaches the planet.
- Interactions happen only between objects standing still on the map.
- Every mechanic has to be cheap to compute (below).

## The loop

| Stage | Where | What the player does | What it sets |
|---|---|---|---|
| Cut | the site | runs Cut with drill heads | the comet's size, so its gas and its mass |
| Rig | the site | delivers engines as payloads, one per Rig | the comet's thrust |
| Fuel | the site | transfers fuel from the rocket, or burns the comet's own ice into fuel | how far it can go, and the reserve |
| Fly | the map | sets the comet's destination to Entry, the planet's orbit node | nothing new: rocket travel |
| Bring down | the ground, under the comet parked at Entry | holds a Satellite dish's link with it, and has a chip order the burn: when, how long and which way | where it lands |

## Cut

- A rocket with a miner and drill heads sits at an ice or mineral site and runs Cut.
- Each cycle adds 0.1 % of K times the site's gas to the comet (`CutSharePerCycle`, below), so a whole comet is
  1,000 cycles, times the drill head's yield for the site's kind as the game's mining uses it (an Ice head's 1.2
  makes a whole comet in 834 cycles; a head that mines nothing of that kind cuts nothing).
- Cycle time and head wear follow the game's mining: `(10 - 0.4 x Density) / head speed` seconds, and heads
  wear as they do mining.
- The site panel shows the comet's moles and how much of the site it holds.
- The deposit is the limit. A Mars ice site holds 6,000 to 100,000 units of ice at 24 mol each, so 0.14M to
  2.4M mol (calculated from the game's site rules, not measured).
- The site's gas is what the game counts it to hold: `TotalOreAtLocation` (the figure the game shows, one
  significant figure) times the moles in a unit of the ice its miners cut there.
- The comet's weight in flight is what was cut from its site, by the game's molar masses (`Mole.MolarMass`,
  not the physical ones: water 108 g/mol, oxygen and methane 16, nitrogen 64, carbon dioxide 44), times
  `CometMassScale` (0.39); the extra gas K gives weighs nothing (stage 4 decisions, below). A median Mars comet,
  2.3M mol of water at Standard size, is cut from 460,000 mol of the site and weighs 18.4 t in flight; at the
  game's molar masses all of it would be 248 t.
- A mineral site makes a mineral comet: units of ore, `CutSharePerCycle` of K times the site's units a cycle,
  each weighing `MineralKgPerUnit` (2.592 kg) before the scale.

## Rig

- Each Rig action installs one engine on the comet, carried there as a payload.
- An engine adds 500 kg. The Pumped Gas engine gives 16.39 kN at 36 mol/s (thrust measured in game; fuel rate
  from the code). Other engine types are not checked.
- Engines buy time, not range: every engine burns fuel at the same rate per unit of thrust, so fuel per unit
  of speed gained does not change with engine count. More engines make the trip shorter, add mass, and give
  more correction at the end (below).
- **The payload is the game's own Pumped Gas engine kit** (`ItemKitGovernedGasRocketEngine`), carried inside a
  Payload Delivery Container in the rocket's payload bay. Rig is the game's Deploy action, offered at a site
  where a comet waits: when the bay's deploy finishes, every kit in the container becomes an engine on the
  comet, as many as the kits would build, and the kits are used up. The container stays in the bay.

## Fuel

Two ways, and the choice matters:

- **Haul it (Fuel).** While the rocket runs Fuel at the comet's site, the 2:1 methane and oxygen in its tanks
  and pipe networks (never an engine's chamber) move into the comet as a Turbo Volume Pump would move them:
  each second, what pairs two to one in `FuelLitresPerSecond` (200) litres of the rocket's stores. What is not
  premix (a methane excess, nitrogen, anything else) stays. It runs until the player stops it, so each trip has
  to keep back what it needs to fly home: the action does not guess that for the player. A big fuel rocket
  hands over about 100,000 mol a trip on Mars (stage 4 decisions, below).
- **Burn the comet.** An ice comet holding methane and oxygen can feed its own engines: the drill heads turn
  its ice into propellant, a drill cycle at a time, with the game's timing and head wear, each cycle asking a
  Cut cycle's share of the comet as it stands. It saves trips, and every mole burned is a mole the planet never
  gets. The site itself is not mined.

Mineral comets, and ice that cannot burn (pure carbon dioxide), have to be hauled for.

## Fly

The comet obeys the game's rocket travel rule and nothing else:

- speed gained each tick = thrust / total mass x tick time, and the hop's progress grows by that over the
  hop's Δv;
- a hop's Δv is twice the map distance (x 1.5 on Stationeer difficulty); any discovered site is 200 from its
  node, Entry to the low-orbit hub is 2;
- total mass is the comet, its engines and the fuel still in it;
- it moves only while its engines burn. It flies the whole route to its destination in one go, through the
  nodes on the way, and stops when it arrives;
- if the fuel runs out on the way, it stops where it is, for good, like a rocket. No other rocket can reach a
  point between nodes, so the comet is lost.

Its icon moves on the map as a rocket's does.

### As built (stage 3, 0.18.0)

- **The comet is the mod's own map object.** It waits at its site; sent, it takes the route the game's
  pathfinder gives from the site to Entry (`SpaceMapPathFinder.GetPath`, whose list comes back with the first
  hop last), each hop's delta-v as the game works it out (`NodeTransit.GetDistance`, the difficulty's
  multiplier included). The route's node ids and the hops are kept with the comet when it sets off.
- **Where it is, at any moment, is a pure function of the time it has flown** (`CelestialRules.PositionAt`):
  the delta-v the engines have given by then by the rocket equation (`CelestialRules.DeltaVAfter`), counted
  through the hops in order. Once the route is flown it parks at Entry with the fuel it did not burn; once the
  fuel is gone short of Entry it stands where that left it, for good. Entry is always found by its role,
  `SpaceMap.Current.EntryNode`, never by id.
- **The clock is the game's own** (`OrbitalSimulation.System.TotalRealTimeSeconds`): the one the sky runs on,
  saved with the world and sent to every player in every state update.
- **Saved inside the .save**, as an entry of its own, `tr-comets.xml`, written after the terrain
  (`SaveHelper.AddZipFile`) from what was gathered on the main thread with the rest of the save
  (`XmlSaveLoad.GetWorldData`), and read back once the map and its sites are rebuilt (`SpaceMap.LoadGameSave`).
  A load does not keep every node's id (decisions, below), so each node a comet refers to is found again by
  what the save knew it as and renumbered to the id the load gives it. A flight is saved as the seconds it had flown; it goes back on the clock when the
  game restores its own (`OrbitalSimulation.DeserializeSave`) and flies on from those seconds, so it carries
  on from exactly the place it was saved at. A comet whose site or route is no longer on the map is dropped at the load,
  by name in the log.
- **Every player** gets the whole list, each comet as the state it is in or set off with, the moment it
  changes (a mod message) and with the planet sync (layout 7, `MULTIPLAYER.md`). Each machine places each
  flight by the same rule on the shared clock.
- **The map icon** is the game's rocket icon, tinted icy blue, with an asteroid picture from the game's own
  map icons and a tooltip that names the comet, placed by the same plain interpolation the game places a
  rocket's with, a little below any rocket at the same node.
- **A site a comet holds stays on the map**: the one it waits at, and every node on its route until it
  arrives. The host's two ways of removing a site skip a held one, and the map's remove button is greyed out
  over it.
- **Debug verbs, until Cut, Rig and Fuel** (stage 4): `terraform comet make <site> <mol> <gas>[:<share>] ...
  engines=<n> fuel=<mol>` puts a comet at a discovered site (`terraform comet make` alone lists them by number
  and name); `terraform comet send <id>` sends it; `terraform comet list` shows each comet, where it is, its
  fuel, and when it reaches Entry or runs dry by the rule. `make` and `send` are host only and refuse unless
  the save part is installed. Fuel is moles of the 2:1 premix. The verbs for staging a situation by hand
  (`discover`, `rocket`, `arrive`, 0.22.5) are in *Staging a situation in a game*, below.

Worked example: an 18 t comet with 2 engines going from Mars Orbit to the Frozen Vapors node (383 Δv) burns
for 223.5 s and uses 16,092 mol of fuel. That is the exact integral: the mass falls as the fuel burns, at the
game's 16 g/mol for the 2:1 premix, and `CelestialRules.Check` holds it to a flight stepped as the game steps
one (fuel drawn every 0.5 s, thrust every 0.02 s) within 0.2 %. Thrust over a fixed mass gives 225 s. Doubling
the comet doubles the fuel. A discovered site adds 200 Δv to its node, and a comet is heavy: a 2.3M mol water
comet (248 t) with 2 engines needs 4,484 s and 322,800 mol from a Frozen Vapors site (583 Δv).

## Bring it down (the new part)

Approved by LU 2026-10-21. "Entry" below is the game's name for the planet's orbit node: the first stop on the
space map after launch, and the only place the game lets a payload be dropped to the ground.

**Superseded in 0.23.0** for how the burn is aimed and fired: a rocket's payload bay and the Deorbit action are gone,
and a comet is brought down from the ground by a Satellite dish (*Ground fire control*, below). **Superseded in
0.24.0** for where it lands: the disc and its sky rule are gone, and a burn lands where *Landing on and off the map*
says. The sky, the warning, the fall and the impact here still hold.

### What it is judged against

1. Landing well is a skill, and skill lowers the risk.
2. A player can skip the skill, and then their base has a real chance of being hit.
3. It never lands out of sight. Every landing is a show, and some risk always remains.
4. It is built from how the game already works.
5. It is cheap to compute and simple to build.
6. In multiplayer, other players' bases are not at risk just because they exist.
7. A supermassive comet brought down badly is a catastrophe.

### The mechanic: aim with coordinates, deliver with timing

1. **It parks at Entry**, where the game already brings things from orbit to the ground. It waits there for as
   long as it takes, as a rocket can.
2. **The player sets a target with PositionX and PositionZ**, the logic values the payload drop uses, on an
   avionics unit fitted during Rig. Rig needs it anyway: without avionics nothing can set the comet's
   destination or fire its burn.
3. **Each orbit the comet passes over the map along a line**, and the line shifts sideways every orbit as the
   planet turns. The line comes from the comet's real place in the game's sky (below).
4. **When the player burns sets where on that line it comes down**: the point under the comet at that moment,
   by the sky rule below.
5. **Fuel left at Entry steers it from that point toward the target**, up to a reach set by the reserve and
   capped by engine thrust during entry.
6. **It lands** on the target if the target is within reach, otherwise as close as the fuel gets it.
7. **It is shown** by the comet in the sky for everyone; on the game's Map motherboard (the map screen in a
   computer) as two icons, the target and "lands here if you burn now", which slides along the line during a
   pass; and by logic readouts, so a chip can time the burn.

### The comet in the sky

At Entry the comet becomes a body in the game's own sky, the system that moves the moons.

- Its position is worked out from the game's shared clock and its orbit, so every player sees it in the same
  place with nothing sent per frame.
- The game puts the observer at the planet's centre, so it looks the same from anywhere on the map. It rises,
  crosses the sky and sets, and its path shifts from one orbit to the next as the planet turns.
- The game compresses sky time by the world's day length (a "2 hour" orbit loops in 97 s of real time on Mars
  and 1.3 s on Venus, calculated from the code), so each world's orbit is set from a real time between passes:
  `OrbitSeconds`, 372 s by default, turned into the world's own period by `CelestialRules.OrbitPeriodDays`
  (0.3189 d on Mars, Phobos's own).
- Its orbit is tilted to the planet's equator (`OrbitInclinationDegrees`, 60 by default). Between passes the
  ground turns 360 x 372 / 1,200 = 112 degrees, and the tilt decides how far that moves the line.

### The sky rule: from the comet's place in the sky to a point on the ground

Stage 2 to 0.23.1. From 0.24.0 the sky rule is laid on the map from the commanding dish instead, overhead the dish
and the horizon the map's edge (*Landing on and off the map*), and the disc is retired.

The point under the comet is in the compass direction the comet is in, at a distance set by its height:

distance from the pad = R x (90° - its height in the sky) / 180°

| Comet | Point |
|---|---|
| straight overhead | the launch pad of the rocket that set the comet's target |
| on the horizon | half of R out |
| straight below, the planet's far side | R out, the edge of the disc |

R is the disc radius. Nothing lands out of play: the far side of the planet maps to the edge of the disc.
`DiscRadiusMetres` is R on a world drawn with Mars's and Venus's curvature, 0.3; a world drawn more curved takes
R x 0.3 / curvature (`CelestialRules.DiscRadius`), since how far a column stays in sight goes as one over the
curvature: 3,400 m on Vulcan, 3,060 m on the Moon and Mimas, 6,120 m on Europa.

Steering: the fuel left at Entry gives a Δv, the reach is that Δv times `CorrectionMetresPerDeltaV`, but no more
Δv than the engines give in the fall (`EntryWindowSeconds` of burning), and the landing is the sky point moved
straight toward the target by the reach or the whole gap, kept inside the disc (`CelestialRules.ReachMetres`,
`CelestialRules.Landing`). An 18 t comet with 2 engines steers up to 2.1 km; a 248 t one with 2 engines 165 m.

### Skipping the skill

Burn at any moment, with no target or with a target out of reach. The comet comes down near wherever the sky
rule puts it, a random point in the disc around the pad. A small comet usually does no harm; a big one has a
real chance of wrecking the base.

Chance that a random landing breaks the windows of a base at the pad, for the 5,100 m disc, from the wave rule
in `COMET.md`, taking the comet's direction at a random moment as equally likely anywhere in the sky (an
approximation: its real path favours some directions). By the sky rule a direction within an angle a of
straight overhead lands within R x a / 180 of the pad, so the chance of landing within d is
(1 - cos(180 x d / R)) / 2:

| Comet | Wave breaks windows out to | Chance | Ground zero | Chance it is on the pad |
|---|---|---|---|---|
| 1e6 mol | 1.3 km | about 16 % | 186 m | 0.3 % |
| 1e7 mol | 2.8 km | about 59 % | 401 m | 1.5 % |
| 1e8 mol | 6.1 km | every landing | 863 m | 7 % |

Calculated, not measured.

### How each goal is met

| Goal | How |
|---|---|
| 1. Skill | pick a target on a pass that comes near it, carry the fuel to cover the rest, burn at the right moment |
| 2. Skipping it | burn whenever: it lands where the sky puts it, near the pad, with a real chance of hitting the base |
| 3. Always seen, always some risk | every landing is within R of the pad; a big comet's wave and debris reach far even when well aimed |
| 4. The game's own pieces | the payload drop's coordinates, the drop from Entry, rocket fuel and thrust, the game's sky, the Map motherboard |
| 5. Cheap | one sky position per frame, one landing calculation per burn, the existing impact pass |
| 6. Multiplayer | the line stays near the burning player's own pad, so another base is only at risk if it is close to that pad |
| 7. Catastrophe | a big comet gets little reach per unit of fuel and has the biggest wave, so a careless burn wrecks things |

### Rejected, and why

| Option | Fails on |
|---|---|
| Coordinates alone, exact like the payload drop | 1, 2: no risk at all |
| A random natural landing point | 1: luck, not skill |
| A beacon on the ground | LU rejected it |
| The sky rule alone, with no target | 1: a time can be chosen, a place cannot |
| The far side lands out of sight | 3: LU rejected it |
| A push bar at the site, coasting, a catcher, tracking precision | LU rejected them earlier (no cause for the comet to move, distance for free, two rockets, no game precedent) |

### Tracking

- **By eye.** Nearly overhead means the point is near the pad.
- **Map motherboard.** The icon of each dish's link (*Ground fire control*).
- **Celestial Scanner.** Shows a dot, the name and the distance for every sky body, through terrain. No orbit
  lines.
- **Ground Telescope.** Locks onto the comet within 5° and reads it within 2°. Built facing north, its
  Horizontal is the comet's compass bearing and its Vertical the comet's angle down from straight up (90 less
  its height), so they give the point directly. During any storm the orbit readings go blank, which a chip
  that burns on its own has to allow for. From 0.25.0, while a comet is up, it reads the comet's bearing as Orientation and its angle down from straight up as SolarAngle, each to the
  nearest 5°, so one turn finds it and copying them every tick follows it (*Coarse sighting and the landing
  readouts*).

### As built (stage 5, 0.20.0)

- **The comet is a body in the game's own sky while it is parked at Entry** (`CometSkyBodies`): a
  `CelestialBody` made from a template of its own (id `TRComet` and the comet's id, so its CelestialHash is the
  game's hash of that; named "Comet" and its id), circling the planet being played, in the planet's own list
  of the bodies that circle it and in the sky's two lists of every body, after the world's own bodies, in
  comet id order. The game has no way to add a body once a world is loaded; this uses its public pieces (a
  template, the body, the planet's list) and its two private lists of every body, by reflection. Every
  machine, a dedicated server too, makes the body from its own copy of the comets, makes it again after every
  world load (which empties those lists), and takes it out when the comet is no longer parked.
- **Its orbit** (`CometSkyRules.OrbitFor`): once round in `OrbitSeconds` real seconds (Orbit.Period 0.3190 d
  on Mars, by `CelestialRules.OrbitPeriodDays`), round, at Phobos's radius of 9,376 km, its pole
  `OrbitInclinationDegrees` from the planet's axis. The game takes every orbit's tilt and node from its sky's
  own frame, whose y is the pole of the planet's orbit, with the node in radians, so the pole is turned into
  those: the telescope's Inclination reads the tilt from that frame (34.15° on Mars, whose axis leans 25.8°
  from it), as it does for the game's own moons. Each parked comet starts the golden angle, 137.5°, further
  round its orbit than the last by id, so two never share a place in the sky.
- **The frame**, from the game's code, and checked against the Sun in the game (`-CometSky`). A body's
  direction is the scene rotation of the planet's position less the body's: a quarter turn back about x, then
  the latitude about x, then the day's angle plus the longitude about the planet's axis
  (`OrbitalSimulation.GetSceneRotation`); the observer is at the planet's centre. The direction is in world
  space: y is up (the sun's light is placed along it, the temperature takes the sun's angle from it, and day
  is the sun above y = 0), z is north and x east (the grid's own North and East faces, `Grid3.Face`), and the
  game's own readout of the sun takes its horizontal angle as atan2(x, z). So the comet's bearing is
  atan2(x, z) clockwise from north and its height asin(y) (`CometSkyRules.BearingOf`), the same on every
  machine. One thing the stage 2 derivation of the tilt took as the latitude is a little less in the game: the
  pole the sky turns about stands asin(a_y sin latitude) high, a_y the planet's axis along the frame's y, so
  12.1° on Mars at latitude 13.5°. Every pole stands no higher than the latitude, so 60° still brings passes
  straight overhead on every shipped world; on Mars the farthest of a day's passes then comes within 72.1° of
  overhead rather than 73.5°.
- **The aim, the bay's readouts and the bay's two Map motherboard icons** (0.20.0 to 0.22.6) are gone in 0.23.0:
  a Satellite dish holds the link with the comet, and the Map motherboard shows one icon for each link (*Ground
  fire control*).
- **The comet in the sky, to the eye**: a small glow with a tail turned away from the sun, drawn by the mod
  180 m out along the body's direction, inside the game's sun and star spheres, and hidden below the horizon.
  The Celestial Scanner marks and names it as it does every body, from the same body.
- **The Rocket Celestial Tracker** reaches only the first twelve bodies of the sky's list; the comet comes
  after the world's own, so on Mars (twelve bodies) it cannot track it, and on a world with fewer it can. When
  the list changes anywhere but at its end, every tracker pointing at or past the change goes back to the first
  body, so none points past the end of a shorter list. A list made shorter waits for the game tick's own
  main-thread moment (stage 6, below), so no tracker can count the old list and index the new.

### Warning and gas

When a comet starts to fall, every player gets the time to impact and their distance from the landing point. A share
of the gas left after the trip arrives; the rest burns up on entry (configurable, below).

### What goes wrong

| Plan | Result |
|---|---|
| Not enough fuel for the route | stops partway and is lost |
| A burn ended short of bringing it down | it stays parked, with the fuel it burnt gone |
| Burnt at the wrong moment, or pushed the wrong way | lands where the rule puts that burn, maybe near a base |
| The link lost mid-burn (the dish turned away or unpowered, the comet setting, a chip caught by a storm) | lands where the rule puts the burn it had, if that burn brought it down |
| Supermassive comet, any landing | its wave and debris reach most of the disc |

The `COMET.md` rule that a comet never lands near a structure stays for the console command only. A rocket
comet lands wherever it is brought down.

### As built (stage 6, 0.21.0)

- **The burn and where it lands** were a rocket's Deorbit, aimed by its payload bay (0.21.0 to 0.22.6); in 0.23.0
  they are *Ground fire control*'s. What follows a burn that brings the comet down is unchanged, below. One comet
  comes down at a time, because the impact event is one at a time: no burn starts while a comet is coming down or
  its show is playing. What fuel is left goes down with the comet and is not delivered: it is not the comet's gas.
- **It leaves the map at once and the sky at the game tick's own main-thread moment.** The Rocket Celestial
  Tracker counts the sky's list of every body and then indexes it, in two reads, from the logic tick
  (`RocketCelestialTracker.OnLogicTick`, `OrbitalSimulation.GetCelestialCount` then `GetCelestial`), and a chip
  reading its CelestialHash does the same; a list made shorter between the two reads is indexed past its end.
  The logic tick runs only in the part of the game tick that leaves the main thread
  (`GameManager.GameTick`: `UniTask.SwitchToThreadPool`, then `LogicStack.LogicStackTick`, then
  `UniTask.SwitchToMainThread`), and the game tick is one loop, started once per world
  (`GameManager.StartGameTick`), that awaits each switch, so none of its off-thread work overlaps the main-thread
  moment just before it leaves, where it sets the sea's level (`GlobalAtmosphereLiquid.UpdateLiquid`). A list
  that would be shorter waits for a postfix there (`CometSkyBodies`), with the trackers past the change set back
  to the first body first. Everything else that reads the list either runs on the main thread (tooltips, the
  tracker's buttons and its setter) or only goes through the list it holds (the telescope's occlusion thread),
  which is never changed in place. The part is refused unless the game tick's own code still has those four
  calls in that order (`CometSkyBodies.SafePointOrder`, at load from the runtime's view of the method and in
  `tools/PatchCheck` from Mono.Cecil's). A list made no shorter, a comet joining the sky, is published at once.
- **It falls for `EntryWindowSeconds`** (50 s), and its impact is the console comet's event (`COMET.md`, the same
  show, wave, breaks, pushes and sound), timed so the comet first shows 15 s before the end of the fall and lands
  at the end. Nothing decides where it lands but the burn: no safe distance, no turn. It comes in along the
  comet's bearing from the pad, outward, at the console comet's 24 degrees. Its size is the moles that arrive for
  an ice comet, and for a mineral comet the moles of air it takes, worked out from the air at the burn (on a
  world with no air, the carbon dioxide its mass would be). A mineral comet shows no reaction; its plume takes the
  colours of the air it throws up.
- **The warning.** Each machine warns its own player once, on the console as the game prints a chat message
  (`ConsoleWindow.Print`), the moment it learns of the fall: "Comet 3 is coming down in 50 s, 1,234 m from you, to
  the north-east. It brings 70,000 mol." A machine with no player, a dedicated server, says where it lands
  instead. The host's log also names every player it knows of with their distance. The game has no warning of its
  own to every player: a storm's only warnings are a weather station's logic value and its sound alert. A player
  who joins during a fall is warned when the comet list reaches them, and everyone again after a load.
- **The gas**, on the host, at the end of the fall, in one call on the main thread under the tank lock. An ice
  comet adds `GasArrivingShare` of each of its gases, after anything Burn turned into fuel, at the planet's own
  temperature, so the stored heat in kelvin is kept (`Planet.AddGas`). A mineral comet takes `MineralRemovalPerKg`
  times its mass before `CometMassScale` (its ore units times `MineralKgPerUnit`) of the planet's air, from every
  gas the tank holds as a gas in its share, over the air's mean molar mass by the game's figures
  (`CelestialRules.MineralRemoval`), with the stored heat kept in kelvin (`Planet.RemoveGas`); the air is read as
  it is at the impact. A sea, liquid in the tank, is not air and stays. The show delivers nothing for a rocket
  comet. The falling comet is gone in the same call, so the gas is in exactly when the comet is gone.
- **A save during the fall** keeps it, in the comets entry (version 3), as the seconds it had fallen. At the load,
  once the game has put its clock back, it falls on from there and lands at the same clock time, and its impact
  event is made again: the game saves no event.
- **Every player** gets the falls with the comet list (layout 4 on, `MULTIPLAYER.md`): the comet, its kind, where and
  when it lands and its size. The event reaches them as the console comet's does; only the host changes the air.
- `terraform comet make <site> <units> Ore engines=<n> fuel=<mol>` makes a mineral comet (debug), and
  `terraform comet list` shows each fall. `terraform comet stop` ends a rocket comet's show but not its fall: it
  still lands, and its gas still arrives.

## Ground fire control (0.23.0)

LU, 2026-10-22: a comet parked at Entry is brought down from the planet, by a fire-control setup the player builds.
The way stages 5 and 6 had it (a rocket at Entry, its payload bay's PositionX and PositionZ, the Deorbit action) is
gone. "We'll iterate to this version and see how it plays." Game facts are in reference/comet-fire-control.md
(git-ignored); the warning, the fall, the impact, the zones and the gas are as above and do not change. **0.24.0**
changed what Orientation means (a compass bearing) and where a burn lands (*Landing on and off the map*, below); the
link, who commands and Progress here still hold.

| Part | Device | What it does |
|---|---|---|
| Watching | Ground Telescope | reads a locked comet's direction and orbit by logic (stage 5), and where an unlocked one is to 5° (0.25.0) |
| Commanding | Satellite dish | the comet's engines run only while a dish holds a radio link to it |
| The maths | the player's chip | reads the telescope, writes the dish: how hard to push, and which way |
| Feedback | Map motherboard | shows where the comet comes down, moving live during the burn; the dish reads the same point out as TargetX and TargetZ (0.25.0) |

### The link

A dish holds a link with a parked comet while all of these hold:

1. the dish is built, on and powered;
2. the comet is above the horizon (the game puts the observer at the planet's centre, so this is the same for
   every dish on the planet);
3. the comet is inside the dish's field of view, `dishFov / 2` from its boresight (360 on every dish, so always);
4. the watts reaching it are at least `CometLinkWatts`: the dish's Setting times the game's own multiplier of the
   angle between the dish's boresight and the comet (`DegreesToWattageMultiplierPlaceholder`: 1 within 2 degrees,
   0.9 at 5, 0.1 at 22.5, 0.05 at 45, 0.01 at 90).

This is the game's own test for holding a trader's interrogation, the same pieces in the same order, with the
comet's direction where a trader has its `Angle`. The game's rule has no distance in it: a "far" trader is one that
asks for more watts. A comet is not made a game contact: the game saves its contacts, offers them to the Comms
motherboard, lets a dish interrogate one and call it down to a landing pad, and the unmodded game would load a
contact with no trader behind it.

With `CometLinkWatts` at its default of 180 W (0.25.0; 6,000 W until then, *Coarse sighting and the landing
readouts*, below):

| Dish | Its watts | Turns | Holds the link within | Follows a comet? |
|---|---|---|---|---|
| Small | 50 to 200 W | 9 degrees a second on each axis | 5.0 degrees at 200 W, 2.0 at 180 W, never below 180 W | yes, with time to spare |
| Medium | 500 to 7,500 W | 1.8 across, 0.9 up and down | 16.8 degrees at 500 W, 74.25 at 7,500 W | at its lowest it is set ahead of the comet; at full power pointing barely matters |
| Large | 2,000 to 50,000 W | 0.36 up and down, 0.36 to 1.44 across | 27.0 degrees at 2,000 W, 154 at 50,000 W | it need not: at full power it holds a comet anywhere in the sky unless turned away from it |

A parked comet crosses the sky at 0.97 degrees a second (once round in 372 s). A dish turns only while it is on,
powered and built. Every dish built facing north beams at its Horizontal plus 180, and the Medium dish's Vertical
is eased (*Coarse sighting and the landing readouts*, "Pointing a dish").

**What it costs.** While a dish commands a burn it draws its whole Setting from its cable network, as it does while
interrogating a trader. A network that cannot give that unpowers the dish, and the link goes. A 150 s burn draws
30 kJ through a Small dish at 200 W, 75 kJ through a Medium one at its lowest 500 W, 1.1 MJ at its full 7,500 W
and 7.5 MJ through a Large one at 50,000 W: the bigger dish's looser link is paid for in power (CALC; in LU's
Venus world a dish at 7.5 kW on a battery drained a small base's batteries overnight).

### The order: what a chip writes and reads on a dish

Written, kept by the mod for each dish (the game ignores both values on a dish):

| Logic value | What |
|---|---|
| Throttle | 0 to 100: the comet's engines run at this share of full thrust, and draw fuel at it, while this dish holds the link. 0 is no burn. As the Pumped Gas engine's own Throttle: its thrust and its draw both go as the throttle |
| Orientation | 0 to 360 degrees, a compass bearing (0.24.0): which way the engines push across the ground, clockwise from north (+z) through east (+x). Until the comet is committed, a bearing straight back along the way its point is moving on the ground (its track plus 180) brings it down; after that the engines throw it along the bearing. 0.23.0 read it as -180 to 180 from straight back along the comet's path |

Read, on the host where logic runs; NaN where the dish holds no link (Ratio: where no comet is above the horizon):

| Logic value | What |
|---|---|
| Throttle, Orientation | the order as written |
| CelestialHash | the comet this dish holds a link with, its sky body's hash as the Ground Telescope reads it |
| Ratio | the watts reaching the parked comet nearest the dish's boresight over `CometLinkWatts`; 1 or more is enough |
| Progress | how far the burn is toward bringing the comet down; it commits the comet the moment it reaches 1 and reads 1 from then on (0.24.0). 0 with no burn |
| Fuel | the comet's fuel, moles of premix |
| Mass | the comet, its engines and its fuel, kg |
| Thrust | what its engines give at this dish's Throttle, N |
| TargetX, TargetZ | from 0.25.0, world x and z in metres of the point the Map motherboard draws for this dish's link: linked and not burning, the point under the comet now; burning before commitment, where it commits if the burn goes on as ordered; committed, where it lands if the burn ends now. NaN also during a burn that never commits as ordered, which has no icon |

None of these is used by any dish in the game (grep of the decompile). Activate is not used: on a dish it interrogates
or calls down a trader. Until 0.25.0 where the comet would land was not read out by logic, and the chip had to work it
out from the telescope's readings and the rules below (*Coarse sighting and the landing readouts*).

### Who commands

Any player's dish can command, and logic runs on the host. Each dish looks at the parked comet nearest its boresight.
The comet obeys the dish with the lowest ReferenceId that holds a link with it and has a Throttle above 0; if that
dish loses the link, the next one takes over without a break. One comet burns at a time, and none while another is
coming down or its show is playing (stage 6's rule). A comet with no fuel or no engines does not burn.

### The burn

A pure rule (`Comets.FireControl`), the same on every machine, checked at load and by `tools/PatchCheck` with wrong
rules it must catch.

**Thrust and fuel.** The burn is held as segments: a new one starts whenever the commanding dish, its Throttle or its
Orientation changes. In a segment of t seconds at throttle τ, from a mass m0 (the comet's flight mass, its engines at
500 kg each and the fuel aboard):

- fuel spent = τ x engines x 36 mol/s x t, never more than aboard;
- Δv = ve ln(m0 / (m0 - τ x ṁ x t)), with ṁ = engines x 36 mol/s x 0.016 kg/mol and
  ve = 16,390 / (36 x 0.016) = 28,455 m/s, the stage 3 rocket rule (`CelestialRules.DeltaVAfter` of τ t seconds);
- that Δv is added along the push: A (backward along the path) += Δv cos θ, C (to the right) += Δv sin θ, θ the
  segment's Orientation. Summing the push in the comet's own along-and-across frame is the impulse approximation:
  the burn is taken as given at the point where it ends.

**When it comes down.** The comet's round orbit has speed V (`OrbitSpeed`). A burn leaves it moving at
s = sqrt((V - A)^2 + C^2). It comes down when the burn ends if s <= V - D (`DeorbitDeltaV`, D): Progress =
(V - s) / D. A pure sideways push only makes it faster, and never brings it down.

**Where along its path, which way, where on the ground (0.23.0 to 0.23.1; replaced in 0.24.0 by *Landing on and
off the map*).** The point the burn ends at becomes the orbit's farthest point; the comet meets the ground
part of the way round. With ρ = 2 / (1 - D / V)^2 - 1, the orbit's radius over the planet's that D implies (2.766,
Phobos's orbit over Mars's radius, for the defaults), and u = s / V:

cos ν = (ρ u^2 - 1) / (1 - u^2), lead λ = 180 - ν degrees (0 when u = 0).

λ is how far round its orbit from the burn's end point it lands: 180 degrees (the far side, the disc's edge) for a
burn that just brings it down, 0 (straight down, the point under it) for one that takes all its speed off.

**Which way.** With q the comet's direction from the planet's centre at the burn's end, t its direction of travel,
and n = q x t the right of its travel, the comet leaves moving along w = ((V - A) t + C n) / s, and the impact
direction is d = q cos λ + w sin λ. A push to the right moves the whole path, so the landing moves to the right of
the ground track, more the further ahead it lands.

**Where on the ground.** The impact direction as the sky shows it when the comet lands, at the burn's end plus the
fall (`EntryWindowSeconds`), so the ground turns under it as it falls (15 degrees of the day on Mars). The sky rule
(stage 2) then puts it on the ground in the disc around the launch pad nearest the commanding dish at the burn's end,
or around the dish itself on a map with no pad.

**What follows.** The fall, the warning to every player, the impact, the zones and the gas are stage 6's and 7's,
unchanged: the comet leaves the map and the sky when the burn ends and lands `EntryWindowSeconds` (50 s) later. What
fuel is left goes down with it and is not delivered.

Worked examples, the defaults (V 400, D 108.5), a burn that ends with the comet straight overhead and the ground's
turn left out:

| Backward Δv (m/s) | Lands round its orbit | From the pad |
|---|---|---|
| under 108.5 | does not come down | |
| 108.5 | 180 degrees | 5,100 m, the disc's edge |
| 120 | 134 degrees | 3,800 m |
| 150 | 98 degrees | 2,770 m |
| 200 | 66 degrees | 1,860 m |
| 300 | 28 degrees | 800 m |
| 400 | 0 | the pad |

| Comet, engines | Fuel to come down (108.5 m/s) | Seconds at full throttle | For 200 m/s | For 400 m/s |
|---|---|---|---|---|
| 18.4 t (the median Mars comet), 2 | 4,690 mol | 65 | 120 s | 239 s |
| 18.4 t, 4 | 4,930 mol | 34 | 63 s | 126 s |
| 5 t, 1 | 1,380 mol | 39 | 71 s | 141 s |
| 145 t, 8 | 35,500 mol | 123 | 227 s | 452 s |

(20,000 mol of fuel aboard at the start; CALC.) A pass above the horizon lasts up to 186 s, so a heavy comet needs
engines in proportion to come down on one pass, and the steepest landings need a long, well followed burn. Pushing
30 degrees to the right at 200 m/s lands 96 degrees round (the push is part sideways) with its path turned 24 degrees
to the right; 45 degrees at 200 m/s does not come down at all.

### Outcomes

| What happens | Result |
|---|---|
| The burn ends (Throttle 0, the link lost, the comet sets, the fuel runs out) once the comet is committed | it comes down where the rule puts that burn (0.24.0: at the commitment point moved by the throw): wherever that is, a base included |
| The burn ends short of that | it stays parked at Entry, with the fuel the burn spent gone and no change to its orbit; it can try again on a later pass. The Δv is not kept (LU: no coasting, no new orbit state) |
| The burn is started at the wrong moment, or pushed the wrong way | it lands where the rule says |
| No dish holds the link | the engines do not run and no fuel is spent |

### The Map motherboard

With the map's trackables switch on, one icon for each comet a dish holds a link with, in the comet's icy blue, and
named in the map's own text when the map is clicked (0.24.0):

- during its burn, once committed: where it lands if the burn ends now, sliding as the burn goes on;
- during its burn, before that: where it is committed, and starts down, if the burn goes on as ordered;
- linked and not burning: the point under it now, laid on the map from the dish, the ground track a burn is timed by.

It is feedback, not a promise: the comet lands where the burn really ends. Each machine draws it from its own copy
of the comets, the burns and the links; nothing is saved.

### Multiplayer

The host decides every link and every burn. The comet list (layout 6 from 0.24.0, `MULTIPLAYER.md`) carries each
comet's fuel spent at Entry, every burn (its commanding dish and where it stands, throttle, bearing, the comet's
track, what it had given, whether it had committed the comet and where, the throw and the fuel spent when its
stretch began, and when that was on the shared clock) and every link (dish, comet, throttle, bearing, where the dish
stands), sent at once when a burn starts, commits, changes or ends, and otherwise at most every 2 s; a joining player
gets it with the planet sync. Each machine works out a burn's state and its icon from those by the same rule on the
shared clock.

### Save and load

The comets entry (`tr-comets.xml`, version 5 from 0.24.0) keeps each comet's fuel spent at Entry, each burn as it stood
(what it had given, whether it had committed the comet and where, the throw, the fuel spent and the seconds into its
stretch), and each dish's order by its ReferenceId (the game restores a
dish's id, its angles and Setting, and whether it was on and powered). A burn read from a save, or stopped by comets
being turned off, is off the clock until the first frame on the host with the game running, comets on and the comet
back in the sky; it goes on from the second it was saved at, and the link is judged from that frame as any other.

### Settings

`CometLinkWatts`, `OrbitSpeed` and `DeorbitDeltaV`, each derived in the config table (*Configuration: Celestial
terraforming*, below), and from 0.24.0 `LandingExtentMetres`.

`CorrectionMetresPerDeltaV` is gone: nothing steers in the fall. A world's file that recorded it keeps the entry
unread. `EntryWindowSeconds` stays the fall's length and nothing more.

### Staging

`terraform comet down <id> [<throw m/s> [<bearing>]]`, host only (0.24.0): a burn from a dish at the world's origin
has just committed the comet where it is in the sky now, straight back, and thrown it that fast on that compass
bearing. It stands for building and powering a dish, following the comet and burning: the fuel the rocket rule says
`DeorbitDeltaV` and the throw cost is spent, and the comet comes down where the rule puts that burn ending now, and
falls as any other. The throw defaults to 0 (it lands at the point under it), the bearing to north. Refused while the
comet is below the horizon, if the fuel cannot give that, while the comet is burning, or while another comet is
coming down. A comet not yet in the sky (the frame after it parks) is refused, to try again. Until 0.24.0 its
arguments were the burn's backward and sideways Δv.

### Proof

0.23.0's proof, as written for it; the 0.24.0 runs are in *Landing on and off the map*, "Proof (0.24.0)".
`tools/LiveCheck/run.ps1 -CometFireControl`, three instances of one world, with a Large Satellite Dish at a Setting
of 7,500 W (so it holds the link within 7.2 degrees, as a Medium dish at full power does), held on and powered by the
driver and pointed by setting its own angles as a load does, since it turns too slowly to follow a comet:

- **link**: pointed and powered holds it (CelestialHash the comet's, Ratio 1 or more); pointed 15 degrees off, or
  unpowered, does not;
- **engines only while linked**: Throttle 100 with the dish off the comet spends nothing; on it, the fuel falls by the
  rule;
- **A, a full burn**: past Progress 1, then Throttle 0: it lands at the rule's point from the burn's own record, the
  Map motherboard's icon in the frame before within a few metres of it, the fuel the rule's;
- **B, the link lost mid-burn**: past Progress 1, the dish turned away with Throttle still 100: it lands at the rule's
  point for the burn it had;
- **C, too short**: Throttle 0 at Progress under 1: parked, in the sky, the fuel the rule leaves;
- **D, a save mid-burn** and its load: the burn back on the clock as saved, to the last bit, then carried on to land
  at the rule's point;
- **vanilla**: the same save loaded without the mod: the dish there, no comet in the sky.

The earlier comet runs bring their comets down by `terraform comet down` (`-CometLand`, `-CometZones`,
`-CometDebug`), which comes down through the same landing as a dish's burn; `-CometSky` judges a dish's link and
the Map motherboard's point under the comet in place of the bay's aim; Stage 8's server burns comet A from a dish
while its client works the same burn and the same landing out at the same clock and finds the icon drawn, and
brings D down by the verb.

### Decisions made while building (0.23.0)

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| The link is the mod's own check, made of the dish's own pieces in the order the game's interrogation uses them | 4, the game's own rule; saves stay loadable | Making the comet a game contact: the game saves contacts, the Comms motherboard offers it, a dish can interrogate it and call it to a landing pad, and the unmodded game loads a contact with no trader |
| **Superseded in 0.25.0** (180 W, the Small dish at full power within the telescope's lock): `CometLinkWatts` 6,000 W, the low end of the game's hardest contacts | LU's "pointed and enough power"; pace by build effort and power, not a cap | 200 W, the top of the medium traders' band: every dish could command, and pointing would matter only to the Small dish (the Medium holds within 71 degrees, the Large anywhere above the horizon), so a dish's turning would never count. 8,000 W: only the Large dish, which cannot follow a comet |
| No link while the comet is below the horizon, whatever the watts | LU: "the comet sets below the horizon, link lost"; the planet is in the way | The dish's rule alone: a Large dish at 50 kW would hold a comet 60 degrees below the horizon |
| A dish draws its whole Setting while it commands a burn | pace by cost: the watts are real power, as for an interrogation | The game's flat idle draw: the power would cost nothing |
| Throttle and Orientation, written on the dish | the chip writes burn on/off and the push direction (the brief); Throttle is the engine's own logic value, with the engine's own meaning | Activate: on a dish it interrogates a trader. Setting: the dish's watts. An on/off value alone: no part burns, for the same code |
| Orientation from straight back along the path, positive to the right of travel seen from above | the push direction the brief names: retrograde, or angled to the side | A compass bearing: the push that matters is relative to where the comet is going, which changes every pass |
| **Superseded in 0.25.0** (TargetX and TargetZ, LU approved: in play a player could not work the mechanic out without the mod's source): The predicted landing is not a logic readout; only the Map motherboard shows it | "a player's chip is the maths" | TargetX and TargetZ, as stage 5's bay read out: a chip would be handed the answer and the telescope would be decoration |
| Coming down and where along the path by a real orbit (an ellipse from the burn's end point), with D and V settings | 4, a fact-based rule; short push lands far ahead, long push steep and close, as LU asked | A lead that falls in a straight line with the Δv: no fact behind its shape |
| V = 400 m/s, the game's own speed coming down from orbit | 4; a median comet comes down in about a minute of burn, inside a pass | Phobos's real orbital speed, 2.14 km/s: D would be 580 m/s, six minutes of burn for a median comet with two engines, longer than any pass |
| D from Phobos's orbit over Mars's real radius, on every world | one figure, as the parked orbit is Phobos's everywhere | Each world's own radius: the game has none, and the orbit's radius is the same everywhere |
| A burn too short to bring it down is lost, its fuel spent | LU: no coasting, no new orbit state | Keeping its Δv for the next pass: an orbit-and-forget exploit, which LU rejected |
| The commanding dish is the lowest ReferenceId with the link and a Throttle; another takes over without a break | any player's dish can command; the same answer on every machine | The first dish to start keeps it: a burn would end when its dish lost the link while another still held it |
| The disc is around the pad nearest the commanding dish at the burn's end; with no pad, the dish | goal 6: a burn lands near the commanding player's own pad | The pad nearest the world's origin: one player's burn would aim at another's base |
| The fall begins when the burn ends, not when it comes down | a committed comet can still be burnt steeper | The fall from the moment Progress reaches 1: "long push, steep fall" could not happen |
| The impact direction as the sky shows it when the comet lands | the ground turns under it as it falls | As at the burn's end: on Mars it would land 15 degrees of the day from where its sky direction says |
| The fall stays 50 s whatever the lead | LU: the existing 50 s fall | The ellipse's own time to the ground: up to half an orbit, and a different show timeline |
| One icon a linked comet: the landing if the burn ends now, or once it comes down, or the point under it | feedback during the burn, and the track to time it by | No icon before a burn: nothing to time it by but the telescope |
| A burn read from a save goes back on the clock at the first host frame with the game running, comets on and the comet in the sky | a link is judged from the moment it can be | At the clock's restore, as flights: the burn would run before any dish could be judged |
| `CorrectionMetresPerDeltaV` removed | no shipped code without a use | Keeping it unread: a setting that does nothing |
| `terraform comet down` | staging the comet runs that are not about the burn | A debug verb that lands at a chosen point: no burn can, so it would stage something the game cannot do |
| Each dish looks at the parked comet nearest its boresight above the horizon, and its Ratio is read out for that comet with or without a link | a chip can steer a dish onto a comet by its Ratio; the game's own dish picks its best trader the same way | The first parked comet by id: a dish pointed at one comet would command another. Ratio NaN without a link: a chip could not tell a dish nearly on from one far off |
| The link is judged once a frame on the main thread, from the dish's DishForward and the direction the game's sky body is in; the burn's segments start and end at those frames, and a burn whose fuel runs out ends at the exact second the rule says | the sky body's direction is a main-thread value; a fuel end does not depend on frame timing | Judging on the power tick's thread: the body's direction would be read across threads mid-update |
| The time to the comet's next highest, which only the bay read out, is gone with it (`CometSkyRules.NextHighestSeconds` and its check) | no shipped code without a use; a chip works passes out from the telescope's readings | A dish readout of it: it would hand the chip the timing the design leaves to the chip |
| A burn that ends having brought the comet down while another comet is coming down (a console comet called during the burn) leaves it parked with what it burnt gone | one comet comes down at a time, and no new state | Holding the burn's end until the other has landed: a burn that went on with no engines running |
| The dish orders are saved for every dish with one, comet or no comet, and a dish's order goes when the dish does | a chip's Throttle and Orientation survive a load, as the dish's own Setting does | Saving orders only during a burn: a chip that set them once would find them gone after a load |
| `tools/LiveCheck` and Stage 8 point a Large dish by setting its angles as a load does, at a Setting of 7,500 W (from 0.25.0 `-CometFireControl` points a Small dish at 200 W the same way) | the link is judged as the dish's own boresight gives it, the same at any frame rate | Turning a dish by its logic values: the Large dish cannot follow a comet, and the Medium dish's boresight comes from its animator, which a headless game may not run |

## Landing on and off the map (0.24.0)

Proposed 2026-10-22, approved by LU the same day ("i take your picks", *LU's decisions*, below), built in 0.24.0.
It replaces where a burn lands (*Ground fire control*: "Where along its path", "Which way", "Where on the ground"),
what a dish's Orientation means, the landing disc for rocket comets (`DiscRadiusMetres`, retired), and the console
comet's safe distance (`COMET.md` section 2). The link, who commands, Progress, the fall, the warning, the impact,
the zones and the gas stay as they are. What was built differs from the proposal where *As built*, below, says.

### Why

Under 0.23.0 a burn that barely brings the comet down lands half an orbit ahead, at the disc's edge, 5,100 m from
the pad, and a long burn lands near, under the comet. The disc is wider than the map (4,096 m across), so most
random landings miss the ground a player can stand on (LU: about 4 in 5), and a burn that fails mostly does no harm.
LU's decisions (2026-10-22):

1. **Two goals, both supported.** *Gas only*: the player does not care where it lands, and off the map, where
   nothing is built, may be best; the band past the edge is wide, so the aim can be rough, and the cost is throwing
   it that far (fuel, engines, a dish link held through the burn). *A chosen spot on the map*, for example near a
   base to mine later: the precision job, done by when the burn starts and when it is cut off.
2. **Every failure lands on the map, short of the aim.** A link lost or a burn cut short leaves the comet between
   where it started down and where it was aimed, never drifting off. A burn that only just brings it down lands
   under the comet, which a dish can only command while it is up, so near the base. Distance is earned by burn.
   This reverses 0.23.0.
3. **Scaled to the map**: the landing area is each world's own map plus a band past its edge; how far a burn throws
   each size of comet; how precise a good burn is against how far its damage reaches; and a console comet that
   lands where the player can see it, and stays a safe show.

### What the rule stands for

A real orbit says the opposite of decision 2: the less a burn takes off, the further ahead the comet comes down.
0.23.0 modelled that, and it is still the right physics. 0.24.0 does not model an orbit. It stands for the game's
own way down from Entry: a rocket brought down from Entry comes straight down onto its pad at its leg's 400 m/s,
with no drift (`Rocket.cs`, the fact `OrbitSpeed` is derived from). So once a burn has brought the comet down it
drops straight onto the ground under it, as the game drops anything from Entry, and only what the engines give
after that moves it across the ground, carried through the fall as a thrown stone's speed is carried on flat
ground with no air. The point under the comet is, as before, a rule that maps the sky onto the ground, not
geometry: at Phobos's 9,376 km the real point under a comet low in the sky is thousands of kilometres away. LU
accepted this story: gameplay over orbital realism.

### The map, read per world

The game sets the voxel world's size from the world's own `TerrainSettings WorldSize` when it loads the terrain
(`VoxelTerrain.LoadTerrain`, into `VoxelConstants.Size` and `Offset`, its half); a heightmap world sets it from the
heightmap's width. The mod reads `VoxelConstants.Offset` as the map's half-width on every machine
(`CometFireControl.MapHalf`), as the impact's ground already does (`CometTerrain`). Every shipped world is the same
size; they differ in how far a player may walk and how curved they are drawn:

| World | Map (WorldSize) | Edge from the centre | Players kept to | Drawn curvature |
|---|---|---|---|---|
| Mars | 4,096 m | 2,048 m on an axis, 2,896 m at a corner | warned past about 1,824 m on an axis, pushed back past about 1,856 m | 0.3 |
| Venus | 4,096 m | as Mars | the file names Europa's out-of-bounds region, so whether it binds on Venus is not checked | 0.3 |
| Europa | 4,096 m | as Mars | as Mars | 0.25 |
| Moon | 4,096 m | as Mars | as Mars | 0.5 |
| Mimas | 4,096 m | as Mars | no rule: the voxel edge | 0.5 |
| Vulcan (both) | 4,096 m | as Mars | no rule: the voxel edge | 0.45 |

The players' bounds are the game's `4KMissionArea.png`, 128 pixels for 4,096 m, 32 m a pixel: 114 by 115 pixels of
play, then one of warning and six of pushed back. The tutorials are 512 m, where the mod stands down. **The world's
extent**: past 8,192 m from the origin on any axis the game deletes everything at the next load
(`WorldGrid.WORLD_EXTENTS`, 81,920 tenths, `COMET.md` "Past the game's extent").

**The landing area** is the square |x|, |z| <= the larger of `LandingExtentMetres` (8,192) and the map's half-width:
the map, and a band 6,144 m wide past its edge on every shipped world. It does not grow with the planet's size: it
is the game's own hard limit (LU).

### The rule

The dish's **Orientation is a compass bearing**: degrees clockwise from north (+z) through east (+x), 0 to 360, the
convention of the fall's warning and of the telescope's Horizontal (LU). A chip that has the target's X and Z works
the bearing out directly.

1. **Coming down: unchanged.** Progress = (V - s) / D, as 0.23.0 (s the speed left, from the backward and sideways
   push so far). Before commitment the push is taken against the comet's **track**, the compass bearing the point
   under it is moving on across the ground (the way the Map motherboard's point slides): a bearing of the track
   plus 180 is straight back and counts in full, one to the side only adds speed. A burn that ends below 1 leaves
   the comet parked with its fuel spent.
2. **Committed.** The moment Progress first reaches 1 the comet is committed: it comes down when the burn ends,
   whatever the burn does next, a forward push included. A dish reads Progress 1 from then on.
3. **The commitment point P**, the point under the comet at that moment, by the sky rule laid on the map: from the
   commanding dish, in the comet's compass bearing φ, at `E(φ) x (90 - h) / 90`, h its height in the sky and E(φ)
   the distance from the dish to the map's edge along φ (`FireControl.CommitPoint`). Straight overhead is the dish;
   the horizon is the map's edge. A dish holds the link only while the comet is above the horizon, so P is always
   on the map. Examples: a dish at the centre, the comet 45 degrees up in the east, P 1,024 m east; a dish at
   (1,500, 0), the comet 10 degrees up in the east, 487 m east, in the west 3,154 m west.
4. **The throw.** Every m/s the rocket rule gives after commitment goes along the Orientation's bearing on the
   ground: J = Σ Δv (sin θ, cos θ), east and north.
5. **Where it lands**: L = P + T J, T = `EntryWindowSeconds` (50 s), so 50 m for every m/s thrown
   (`FireControl.Landing`). A landing past the landing area's edge comes down where the line from P to it crosses
   the edge.
6. **What follows**: the fall, the warning, the impact, the zones and the gas as before. The show comes in along the
   line from the commanding dish to the impact, outward, at the console comet's 24 degrees.

A burn cut short anywhere after commitment lands at P + T x (what the throw had given), on the straight line from P
toward where it was aimed, short of it. With the comet overhead the dish at commitment, that is between the dish
and the target.

| Burn straight back along its track, from parked, committed with the comet overhead the dish | Lands |
|---|---|
| under 108.5 m/s | stays parked, the fuel spent |
| 108.5 m/s | at P, under the comet |
| 120 m/s | 575 m along the bearing from P |
| 150 m/s | 2,075 m: past the map's edge from a dish at the centre |
| 200 m/s | 4,575 m |
| 272.3 m/s | 8,192 m: the world's extent from a dish at the centre, on an axis |
| more | at the extent; the rest of the fuel is spent for nothing |

| What happens | Where it lands |
|---|---|
| burn ends before commitment (Throttle 0, link lost, the comet sets, fuel out) | does not come down; parked, the fuel spent |
| committed, nothing more | at P, near the base when the comet was high |
| committed, link lost or burn cut short mid-throw | on the line from P toward the aim, short of it |
| a throw too long | further along the same line, at most to the landing area's edge |
| pushed the wrong way, or committed at the wrong moment | where the rule says, a base included |

### How far, and what it takes

Throw: 50 m per m/s after the 108.5 m/s that commits it. To clear the map's edge from a dish at the centre, 41 m/s
more; to the world's extent, 164 m/s more.

The comets, each named by the moles that reach the planet (the size its zones go by). A comet weighs what was cut
from its site, by the game's molar masses, times `CometMassScale` (0.39); K's extra gas weighs nothing. Water ice
(108 g/mol, the median comet's) throughout. Fuel is exactly what the burn needs, its own weight included, by the
rocket rule; engines are the fewest that keep the gas-only burn from the centre inside a 150 s burn, so a dish has
the rest of a 186 s pass to take the link. The biggest rocket comet weighs 128.4 t on every planet size, because
the site sets what is cut and K's gas weighs nothing.

| Comet (lands) | Made as | Weight | Engines | Commit only: fuel, burn | Gas only, dish at the centre: throw, Δv, fuel, burn | Gas only, dish at the play corner (1,824, 1,824): throw, Δv, fuel, burn | To the world's extent from the centre: fuel, burn |
|---|---|---|---|---|---|---|---|
| 1e5 mol | Standard, 142,857 mol of water, 28,571 cut | 1.20 t | 1 | 407 mol, 11 s | 2,048 m, 149.5 m/s, 561 mol, 16 s | 610 m, 120.7 m/s, 453 mol, 13 s | 1,024 mol, 28 s |
| 1e6 mol | Standard, 1.43M, 285,714 cut | 12.0 t | 1 | 2,993 mol, 83 s | 2,048 m, 149.5 m/s, 4,126 mol, 115 s | 1,315 m, 134.8 m/s, 3,720 mol, 103 s | 7,534 mol, 209 s: two engines |
| 1e7 mol | Standard, 14.3M, 2.86M cut | 120 t | 10 | 29,928 mol, 83 s | 2,833 m, 165.2 m/s, 45,603 mol, 127 s | the same | 75,338 mol, 209 s: 12 engines |
| 10.7M mol, the biggest rocket comet at Standard | K x 3,048,381 = 15.24M | 128 t | 10 | 31,852 mol, 88 s | 2,895 m, 166.4 m/s, 48,898 mol, 136 s | the same | 80,180 mol, 223 s: 13 engines |
| 53.3M mol, the biggest on Long (K 25) | 76.2M | 128 t | 12 | 32,090 mol, 74 s | 4,950 m, 207.5 m/s, 61,480 mol, 142 s | the same | 80,781 mol, 187 s: 13 engines |
| 1e8 mol, only on a full-size planet (K 100) | 142.9M, 1.43M cut | 60.2 t | 6 | 15,084 mol, 70 s | 6,104 m, 230.6 m/s, 32,123 mol, 149 s | the same | 37,970 mol, 176 s |

"Gas only" is the throw that breaks nothing at the base: the larger of the map's edge and the falling rocks' reach,
where the wave falls to the 200 kPa the weakest window takes. From the corner the edge is 224 m off, so the reach
sets it. The fewest engines that commit inside a 186 s pass: 1 up to 1e6, 5 for the 120 t and 128 t comets, 3 for
the 60 t one; for the gas-only throw from the centre 1, 1, 7, 8, 10 and 5. A median comet (2.3M mol, 18.4 t) with
2 engines commits in 65 s and clears the edge from the centre in 89 s. Calculated, not measured. LU accepted the
Rig burden this asks of big comets for now, to be tuned in play.

### How precise, against how far it reaches

A good burn's error is the chip's timing. Logic runs on the game tick, every 0.5 s (`GameManager.GameTickSpeedMs`),
and the burn ends at the next frame after the chip writes Throttle 0. So the landing can be off by what it slides
in half a second: 25 x the comet's acceleration at the cut-off, times the throttle, since thrust goes as the
throttle. A chip that brings the throttle down for the last of the throw is ten times as precise at 10 %. The
commitment point is the rule's, exact, once the burn has started; the start is also on a tick, which moves P by at
most what the point under the comet slides in half a second: 11 to 16 m for a dish at the centre, 29 m at most (a
dish at a corner of the play area, the comet low over the far corner; it crosses the sky at 0.97 degrees a second).
Light comets slide fast at full throttle and precision comes from throttling down: LU kept it so.

| Comet (lands) | Slides at full throttle | Error at full / at 10 % | Ground zero | Fireball | Windows break (200 kPa) | Of the map that breaks, landing at its centre | Closest it lands to a base and breaks nothing |
|---|---|---|---|---|---|---|---|
| 1e5 mol, 1 engine | 481 m/s | 241 m / 24 m | 86 m | 249 m | 610 m | 7 % | 610 m, on the map |
| 1e6 mol, 1 engine | 65 m/s | 33 m / 3 m | 186 m | 625 m | 1,315 m | 32 % | 1,315 m, on the map from a central base |
| 1e7 mol, 10 engines | 65 m/s | 33 m / 3 m | 401 m | 1,571 m | 2,833 m | all but the far corners | 2,833 m: off the map from anywhere but a corner |
| 10.7M mol, 10 engines | 61 m/s | 31 m / 3 m | 409 m | 1,612 m | 2,895 m | all of it | 2,895 m, off the map |
| 53.3M mol, 12 engines | 73 m/s | 37 m / 4 m | 700 m | 3,069 m | 4,950 m | all of it | 4,950 m |
| 1e8 mol, 6 engines | 78 m/s | 39 m / 4 m | 863 m | 3,946 m | 6,104 m | all of it | 6,104 m |

So precision is not what limits a big comet: its reach is. A small comet can come down a few hundred metres from a
base and break nothing; from 1e7 up nothing on the map is out of its window-breaking wave, and a base near the
landing pays for it. For gas only from a central base, a 1e7 comet has 5.4 km of the band (from 2,833 to 8,192 m)
to land in: a rough aim does.

**Skipping the skill** (commit whenever the comet is up, nothing more): it lands at P. Taking the comet's place in
the sky at a random moment as equally likely anywhere above the horizon (an approximation, as stage 5's table was),
the chance that a base at the dish is in the window-breaking wave / at ground zero:

| Comet | Dish at the centre | Dish at (1,500, 0) |
|---|---|---|
| 1e5 mol | 9 % / 0.2 % | 34 % / 0.8 % |
| 1e6 mol | 39 % / 0.8 % | 58 % / 3.8 % |
| 1e7 mol | every landing / 3.8 % | 92 % / 17 % |
| 10.7M mol | every landing / 4.0 % | 93 % / 17 % |

### The console comet

**Until 0.24.0** (`CometRules.SafeDistance`): at least 1,500 m + 500 m x the 0.16 log scale, and 1.25 times the
larger of the drawn fireball and ground zero. The 1,500 + 500 x scale floor had no fact behind it, and it landed small
comets out of sight: the top of a 1e4 or 1e5 comet's fireball was below the drawn ground at its safe distance on every
world but Europa (for 1e5). Large comets were not safe there: 1e7's wave at its 2,500 m is 256 kPa, which breaks
windows and damages suits.

**Seen** (the stage 2 sight rule, `DiscRadiusMetres`'s derivation, now `CometRules.SeenMetres`): the terrain is drawn
lower by 0.001 x ((d - 144) x curvature)^2, so from a standing eye (1.8 m) something H high is above the drawn ground
out to d = 144 + sqrt(1.8 / k) + sqrt(H / k), k = 0.001 x curvature^2. H is the fireball's largest radius, the height
of its top at the ground; the cloud is seen much further.

**From 0.24.0**:

- **Safe**: the larger of the falling rocks' reach (`DebrisRadiusFactor` x ground zero, where the wave falls to the
  weakest window's 200 kPa), 1.25 x the drawn fireball and 1.25 x ground zero. Nothing breaks, no rock comes down,
  no suit is damaged (that starts above 200 kPa) and nobody is in the drawn fire: the rocks' reach is 1.33 (1e9) to
  2.86 (1e4) times the fireball. The 0.16 floor is gone.
- **Where**: as before, the nearest point clear of every structure and player by the safe distance, along the
  bearing asked, then other bearings, out to 20 km. `range=` is honoured from the safe distance out to where the
  fireball is seen; a `range=` further than that comes in to it, and the reply says so (`CometRules.RangeFor`).
- **Safety wins** where both cannot hold: the comet lands at the safe distance and the reply says its fireball is
  below the horizon from here and only its cloud will show. It is not refused (LU).

| Comet | Safe until 0.24.0 | Safe from 0.24.0 | Fireball seen to: Mars, Venus | Vulcan | Moon, Mimas | Europa |
|---|---|---|---|---|---|---|
| 1e4 mol | 1,750 m | 283 m | 1,335 m | 938 m | 859 m | 1,573 m |
| 1e5 mol | 2,000 m | 610 m | 1,949 m | 1,347 m | 1,227 m | 2,310 m |
| 1e6 mol | 2,250 m | 1,315 m | 2,922 m | 1,996 m | 1,811 m | 3,477 m |
| 1e7 mol | 2,500 m | 2,833 m | 4,463 m | 3,024 m | 2,736 m: hidden | 5,327 m |
| 3.6e7 mol | 3,276 m | 4,342 m | 5,683 m | 3,837 m: hidden | 3,468 m: hidden | 6,791 m |
| 1e8 mol | 4,929 m | 6,104 m | 6,907 m | 4,653 m: hidden | 4,202 m: hidden | 8,260 m |
| 1e9 mol | 12,382 m | 13,150 m | 10,780 m: hidden | 7,235 m: hidden | 6,526 m: hidden | 12,907 m: hidden |

From 1e6 down the console comet now lands on the map from a viewer near its centre, on ground that is drawn.
Calculated from `COMET.md`'s wave and yield laws, not measured. At the safe distance the wave is 199.3 kPa for every
size: a player outdoors there is pushed 6 to 12 m/s but not hurt, and the dust surge reaches past them. LU accepted
that for a debug and show command.

**Preview.** A preview's show skips the zone pass (no ground zero, no fireball burn, no wave breaks or creaks, no
rocks; `CometShow`, the `Preview` test around `CometZonePass.Run`), the suit damage (inside the same test), the push
(`CometWave.Shove` is behind `!Preview`) and the gas (`Deliver` returns at once). It still draws, sounds, shakes the
camera and darkens the sky, and the darker sky is visual only (`COMET.md` section 8). It is sent to every player
like any comet. From 0.24.0 a preview with `range=` lands there as asked, 300 m to 20 km, with no safe-distance
search and no approach check, because nothing it does reaches anything; with no `range=` it lands where the real
comet would, so a bare preview shows the real one (LU).

### Settings

| Setting | Change | Default | Derived from |
|---|---|---|---|
| LandingExtentMetres | new: the landing area's half-width, never less than the map's own; configurable from 0 to 8,192, the game's own limit | 8,192 | The game's world extent: past it the base game deletes everything at a load (`WorldGrid.WORLD_EXTENTS`, 81,920 tenths of a metre), so it is where the game's world ends. On every shipped world it leaves a band 6,144 m wide past the terrain. From any base on the map, the biggest rocket comet at Standard (2,895 m) and at Long (4,950 m) can be thrown to where it breaks nothing at that base, and still land inside: the farthest a base can stand is the map's edge, 2,048 + 4,950 = 6,998 m. `FireControl.Check` holds the default to the extent, `CelestialRules.Check` holds the Long comet's throw inside it |
| EntryWindowSeconds | also sets the throw: metres per m/s after commitment | 50 | unchanged; a speed across the ground carried through the fall |
| OrbitSpeed | now only how much a sideways push before commitment wastes | 400 | unchanged |
| DeorbitDeltaV | unchanged: what commits it | 108.5 | unchanged |
| DiscRadiusMetres | retired: no rocket comet lands in a disc, and the console comet's sight comes from the curvature | | a world's file that recorded it keeps the entry unread, as `CorrectionMetresPerDeltaV`'s |

The map's size is not a setting: it is the game's, read per world. The console comet's safe distance takes the zone
settings it already depends on.

### As built

- **The rule's pieces** are `FireControl`'s, each with its own wrong rules in `tools/PatchCheck`: `PushFromTrack`
  (a bearing against the track), `ToEdge` and `CommitPoint` (the sky rule on the map), `TrackBearing`, `Landing`,
  `LandingExtent`, `SecondsToCommit` and `Advance`, which works one stretch of a burn: before commitment against
  the track, the commitment at the exact second Progress reaches 1, the throw along the bearing after it, the fuel
  out where the rocket rule says. The orbit's lead (`LeadDegrees`, `RadiusRatio`, `ImpactOffset`, `Impact`) and the
  disc's sky rule (`CelestialRules.SkyPoint`, `DiscRadius`, `DiscRadiusAt`) are gone.
- **The track** is judged when each stretch of a burn begins, from where the sky puts the comet half a real second
  either side, laid on the map from the commanding dish, and kept for that stretch; a chip that writes a new bearing
  every tick starts a stretch every tick. Where the point under the comet does not move (pinned at the dish or a
  corner), the comet's own motion across the sky stands for it.
- **The commitment** is found in the stretch's own arithmetic, so it falls at the same second on every machine. The
  host, the first frame after it, makes the stretch from that second a new one that records the commitment point,
  its clock and its sky time (`CometBurn.CommittedAt`), and sends the list; until a joining player's game has that
  record it works the point out itself from its own sky, by the same rule.
- **Progress** reads 1 from commitment on: the throw is the chip's to measure, by the comet's Mass readout and the
  rocket rule, or by where it aims.
- **A dish off the map** lays the point under the comet from the nearest point on the map; below the horizon the
  point stays at the edge.
- **Orientation** is kept and read out 0 to 360; a chip may write any angle, which is turned into that range, and
  NaN is north.
- **The Map motherboard**: linked and not burning, the point under the comet from the dish; burning before
  commitment, where it commits if the burn goes on as ordered (the point under the comet at the second the rule
  says it commits, for the stretch's own track); committed, where it lands if the burn ends now.
- **The save** is version 5 and the comet list layout 6 (`MULTIPLAYER.md`). A burn under way in a 0.23 save is read
  from the pad it was laid around, its angle taken as a bearing, and given the comet's track when it goes back on
  the clock; a 0.23 dish order's angle reads as a bearing. A 0.23 fall lands where it was saved to.
- **`terraform comet down <id> [<throw m/s> [<bearing>]]`** commits the comet where it is in the sky now, from the
  world's origin, straight back (all of `DeorbitDeltaV`), then throws it that fast on that bearing (nothing, and
  north, by default); the fuel the rocket rule says the whole burn costs is spent. Refused while the comet is below
  the horizon, as no dish could reach it, and when its fuel cannot give that; a burn too short to bring it down can
  no longer be asked for.
- **The console comet**: a `range=` past sight comes in to where the fireball is seen; a comet moved past that
  point by what stands in its way also says only its cloud will show. A preview with `range=` has no approach check
  either.
- **The way in** is from the commanding dish at the burn's end; landing on the dish itself, along the throw.

### LU's decisions (2026-10-22, "i take your picks")

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| The rule stands for the game's own straight drop from Entry; failures land short, on the map | gameplay over orbital realism; decision 2 | A real orbit, as 0.23.0: a barely committed burn lands at the disc's edge and a failure far from its aim |
| Orientation is a compass bearing, degrees from north, the convention of the fall's warning, not an angle from the comet's travel | a chip that has the target's X and Z works out a bearing directly | Orientation from straight back along the path all through: the chip must follow the comet's travel, which turns every pass |
| The point under the comet is laid on the map from the commanding dish, not the launch pad nearest it | the dish commands; straight over your dish is your dish; goal 6, near the player who burnt it | The pad nearest the dish (0.23.0): pads have no part in ground fire control |
| The 8,192 m landing extent does not grow with the planet's size | it is the game's own hard limit (`DeleteOutOfBoundsObjects`) | Growing it as the disc did: past it nothing survives a load |
| Light comets slide fast at full throttle; precision comes from throttling down | the precision is the player's | Slowing light comets: a cap with no cause |
| A real console comet at the 200 kPa safe distance may push players outdoors 6 to 12 m/s | a safe, visible show from a debug and show command | Where the wave stops throwing a player (50 kPa): 1e7 at 5.7 km, out of sight on every world |
| A console comet too big to be both safe and seen lands out of sight at its safe distance, with a line saying so; it is not refused | safety first, and the command still works | Refusing it: nothing to see at all |
| The Rig burden for big comets (5 engines to commit within a pass, 8 to 10 to throw clear of a central base) stands for now | tuned in play | Lighter big comets now: no play behind the change |
| A preview honours `range=` as given | nothing a preview does reaches the world | Holding previews to the safe distance: a preview could never show a near view |

### Decisions made while building (0.24.0)

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| Before commitment a bearing is taken against the comet's track: straight back is the track plus 180, and only the parts back and to the right count toward Progress, as 0.23.0's angles did | Progress is 0.23.0's, proven; a compass bearing means one thing all through the burn | Every m/s counting toward commitment whatever the bearing: no cost for pushing the wrong way, and `OrbitSpeed` would mean nothing |
| The track is the way the point under the comet moves on the map from the commanding dish, judged when each stretch begins and kept for it | the same direction the Map motherboard's point slides in; a stretch's arithmetic stays a pure function of its seconds, so every machine agrees | The track followed continuously through a stretch: no closed form, so the commitment's second would depend on frame timing. The comet's motion in the sky: undefined as it rises and sets, and not what the map shows |
| With no track known (a 0.23 burn, a point that does not move), the whole push counts as straight back | a burn read from an older save still commits | Refusing such a burn: a comet mid-burn at the update would be stuck |
| Progress reads 1 once the comet is committed | a chip reads "committed" from one value; Progress means toward coming down, which is done | Progress growing with the throw: a second meaning for one value |
| The host splits the burn at the commitment's second and records the point, its clock and its sky time in it | the point is what the fall lands from; saved and sent once, it cannot drift with a sky worked out later | Working the point out again at the burn's end: the same number, but a save or a late joiner would have to rebuild it from a clock that has moved |
| Orientation is kept 0 to 360, any angle written turned into that range, NaN north | one bearing for one direction; the same number on the wire, in the save and read back | -180 to 180, as 0.23.0 kept its angle: two numbers for north and south-west readings that differ from the compass |
| The bearing's north is +z, as the warning, the telescope's Horizontal and the comet's bearing in the sky have it | one convention across every comet readout | The helmet's own compass (the game shows the player's facing plus 180, `PlayerStateWindow`): it would disagree with the warning and the telescope. Flagged for LU in *Open* |
| A dish off the map lays the point from the nearest point on the map, and a comet below the horizon puts it at the edge | P is always on the map, as the design promises | Laying it from the dish wherever it stands: a dish past the edge on Vulcan or Mimas would commit comets off the map |
| `LandingExtentMetres` ranges from 0 to 8,192 | configurable, but never past the game's own limit; never less than the map, whatever it is set to | No top to the range: a comet landing where the next load deletes everything near it |
| `terraform comet down` commits straight back from the world's origin, its arguments the throw's speed and bearing, refused below the horizon | it stages the rule a dish's burn follows, with the inputs a chip would choose | Backward and sideways Δv as 0.23.0: under this rule the sideways part before commitment is waste, and the throw is what moves the landing |
| A 0.23 burn under way is read from its pad, its angle as a bearing, and given a track when it goes back on the clock | a save from 0.23 still loads and its comet still comes down | Dropping 0.23 burns: a comet mid-burn at the update would lose its burn's fuel |
| A console comet moved out past sight by what stands in its way says only its cloud will show, as one too big to be seen does | the reply always says when the fireball will not be seen | Saying so only for the size: a player told nothing would watch an empty horizon |
| The show comes in from the commanding dish at the burn's end; landing on the dish, along the throw | the way in follows the line the player chose | From the pad (0.23.0): pads no longer take part |
| The ground does not turn under the fall | the game's drop from Entry is straight down | 0.23.0's turn, which belonged to the orbit |

The decisions the proposal itself took (below) stand except where the two tables above say otherwise: Orientation's
meaning, and the track being fixed at commitment, which a compass bearing no longer needs.

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| Distance is earned by burn: a short burn lands near, under the comet, and every m/s after commitment throws it 50 m further | LU's decision 2; 2, skipping the skill puts the base at risk | 0.23.0's orbit: right physics, but a barely committed burn lands at the disc's edge, most landings miss the map, and a failure lands far from where it was aimed |
| What the rule stands for is the game's straight drop from Entry, stated as that | honest about the reversal | Claiming an orbit: an orbit says the opposite |
| Committed at Progress 1, for good | a failure always lands, and lands short | Progress worked through the whole burn, as 0.23.0: a forward push in the throw would undo it, so one lost link could land it or leave it parked |
| P by the sky rule laid on the map from the commanding dish: overhead the dish, the horizon the map's edge | every failure on the map; doing nothing lands near the base | The disc's sky rule at 5,100 m: the horizon at 2,550 m, past the edge from a central dish. A fixed radius: off the map from a dish near an edge |
| The throw is the Δv after commitment times the fall's seconds | ballistics on the game's flat ground with no air, from a figure already derived | A metres-per-m/s setting of its own: no fact to derive it from. Stage 2's steer (T / 2 per m/s): a bound on steering during the fall, which nothing does now |
| The landing area is the map and a band to the game's world extent, square as the extent is | a wide band for a rough gas-only aim; every rocket comet at Standard and Long can be thrown clear of any base on the map | A band of each comet's own reach: only its outer rim breaks nothing, no room to aim. No edge at all: a light comet thrown 80 km in one pass, out of sight. The disc |
| A throw past the edge lands on the edge, on its line | as stage 6 kept an out-of-reach landing at its reach along the line; overthrowing costs fuel, nothing more | Losing the comet past the edge: a punishment with no cause. Refusing the burn: the rule would know how the burn will end |
| The map's size is read from the game, per world | LU: read per world | A setting: a second copy of a game fact |
| The console comet's safe distance is the falling rocks' reach, not the 0.16 floor | a safe show (nothing breaks, no rock, no suit damage, outside the fire) that is seen | The 0.16 floor: small comets out of sight and big ones breaking windows. Where the wave stops throwing a player (50 kPa): 1e7 at 5.7 km, out of sight on every world |
| `range=` held to sight, and safety first where both cannot hold | LU: where the player can see it, and a safe show | Sight first: a big comet inside its own fireball |
| `OrbitSpeed` kept for the push before commitment | Progress is 0.23.0's, proven | Progress as the backward Δv alone: a second change to a proven rule for no goal |
| `DiscRadiusMetres` retired | no shipped code without a use | Keeping it for the console comet's sight: the curvature gives that directly |

### Proof (0.24.0)

`FireControl.Check` and `CometRules.Check` hold the rule at load and in `tools/PatchCheck`, which hands
`FireControl` twenty wrong rules (thirteen new: a push to the right counted to the left, a longer throw landing
nearer, a burn cut short thrown as far as its fuel would have taken it, a throw drifting off its line as the ground
turns, a commitment point by the 0.23 disc, by the sine of the height, with east and north swapped, a commitment
undone by a forward push, a throw counted before commitment, a throw that ignores the fall's seconds, a landing past
the extent, a sideways push before commitment thrown, a throw along the track as 0.23's orientation was) and
`CometRules` four more (a safe distance inside the falling rocks, a `range=` past sight honoured, a preview held to
the safe distance, sight from the ground rather than a standing eye; the 0.16-floor wrong rule now adds the floor to
the new distance). The save's check carries a committed and thrown burn, an uncommitted one and a 0.23 burn through
a save and a load.

In the game, for bt, written and not yet run:

- `-CometFireControl`: the link cases as before; **A** a burn that commits and throws on 3 s, landing at the rule's
  commitment point plus 50 m for every m/s along the bearing, the Map motherboard's icon in the last frame the
  rule's; **B** the link lost mid-throw, landing on the line, short; **C** too short, parked; **H** committed as it
  sets, starting down near the map's edge; **O** committed at the highest point of the highest pass to come,
  starting down nearest the dish; **E** thrown outward past the edge, landing in the band with the zone pass hitting
  nothing; **D** saved committed and mid-throw, the load carrying the burn on to land at the rule's point; the save
  without the mod.
- `-CometLand`: `down` committing and throwing from the origin, a comet thrown into the band where nothing breaks,
  a throw the fuel cannot give refused, a fall across a save.
- `-CometDebug`: `down` refused below the horizon (when the comet is down there), and a throw past the landing
  area landing on its edge, on its line.
- `-CometZones`: a console comet's safe distance at the rocks' reach, a `range=` past sight brought in to it, a
  preview at its `range=`, a comet too big to be safe and seen at its safe distance out of sight with its line;
  and the rocket comet thrown from the point under it onto a target.
- `-CometSky` and Stage 8: the point under the comet from the dish; Stage 8's burn of A commits on the bearing back
  along its track and is thrown toward the world's middle, both ends agreeing on the commitment point, the throw
  and the landing at the server's clock.

The commitment exactly overhead is the pure check's (a comet only passes exactly overhead by chance); `-CometFireControl`
O commits at the highest pass it finds and judges the point against the rule.

## Coarse sighting and the landing readouts (0.25.0)

LU approved, 2026-10-22 ("okay, build it"), from a field report: an agent built ground fire control in LU's Venus
world on 0.24.0 and found that it works but cannot be worked out without the mod's source. Measured there:

- At `CometLinkWatts` 6,000 W only the Medium and Large dishes can link. The Medium dish tilts 0.92 degrees a second
  and did not get onto the comet on Venus's low passes, 10 to 35 degrees up, before it set. With
  `terraform set CometLinkWatts 180` the Small dish followed it and linked on the first pass (Ratio 1.03).
- Finding the comet is blind: the telescope reports only within its 5 degree lock, and a search took 90 to 140 s of
  a pass that lasts at most 186 s.
- Where a burn commits and lands is on no readout; a chip had to carry `FireControl`'s rules.
- Every dish's beam is at its Horizontal plus 180, the Medium dish's Vertical is eased and the Small dish's is not
  ("Pointing a dish", below).
- A Medium dish at its 7.5 kW Setting, fed from a battery, drained a small base's batteries overnight.

### The link: 180 W

`CometLinkWatts` defaults to 180 W: what a Small Satellite Dish at its full 200 W puts on a comet as far off its
boresight as the Ground Telescope still holds one, 5 degrees (`GroundTelescope.PARTIAL_ALIGNMENT`), by the game's own
multiplier, 200 x 0.9 (`FireControl.LinkWattsDerived`, held by `FireControl.Check`). The cheapest dish then has to
point as well as the telescope sees, and a bigger dish holds the link further off for the power it draws while it
commands: a cost, not a cap (the table in *The link*, above). A Small dish set from the telescope's sighting, below,
is within 3.5 degrees of the comet, so it holds the link.

0.23.0 to 0.25.0 reach players together (nothing after 0.22.5 was on the Workshop before 0.25.0), so no player has
the 6,000 W recorded; only a test build's config or world file can hold it (decisions, below).

### The Ground Telescope's coarse sighting

While a parked comet is above the horizon and the telescope is built, on, powered and open, the telescope reads,
locked onto the comet or not:

| Logic value | What |
|---|---|
| Orientation | the comet's compass bearing, degrees clockwise from north (+z) through east (+x), to the nearest 5: 0 to 355 |
| SolarAngle | the comet's angle down from straight up, degrees, to the nearest 5: 0 to 90 |

For a telescope built facing north they are the Horizontal and Vertical that point it within 2.5 x sqrt 2 = 3.5
degrees of the comet, inside its 5 degree lock, wherever the comet is (`CometSkyRules.Sighting`, swept over the sky
by `CometSkyRules.Check`). Turned to them, it locks. A chip that copies them into Horizontal and Vertical every logic
tick keeps the lock and follows the comet: the comet moves 0.48 degrees in a tick (0.97 degrees a second), so the
telescope is never more than 3.5 + 0.5 = 4.0 degrees off it (`CometSkyRules.Check` holds that sum under 5). The fine
work, the 2 degree alignment the orbit readings need, stays the chip's.

- **With several comets up** it reads the one nearest its boresight, the first by id of two as near
  (`CometSkyRules.Nearest`), as a dish takes the parked comet nearest its boresight.
- **NaN** during any storm, when the game blanks the telescope's orbit readings
  (`GroundTelescope.IsAligned`) and its tooltip says weather is obscuring it; with the telescope off, unpowered,
  unbuilt or closed; and with no parked comet up.
- **Read on the host**, where logic runs, from the direction the game's sky shows each comet in, judged once a frame
  on the main thread, as a dish's link is (`CometTelescope`).
- Neither value is used by the Ground Telescope or the classes it is built on (grep of the decompile: Orientation is
  read on suits and the AIMeE, SolarAngle on the Daylight Sensor).

### The dish's landing readouts

TargetX and TargetZ on the dish (*The order*, above) read the very icon the Map motherboard draws for the dish's link
(`CometFireControl.ViewOf`), so the two cannot differ: the point under the comet while the dish holds the link and
nothing burns, where it commits if the burn goes on as ordered, then where it lands if the burn ends now. This
reverses 0.23.0's "the predicted landing is not a logic readout". The player still chooses the target, when to burn
and when to cut; a chip no longer has to carry the mod's rules to do it.

### Pointing a dish (the game's own, measured in play)

Read back from each dish's `DishForward` at seven angles in LU's Venus world (field report), and from the code:

- **Every Satellite Dish built facing north beams at its Horizontal plus 180**: Horizontal 0 points south. A Ground
  Telescope built facing north looks along its Horizontal. So a dish follows the telescope's sighting with Horizontal
  set to Orientation plus 180.
- **The Medium dish's Vertical is eased**: Vertical 0, 15, 30, 45, 60, 75 and 90 point 0, 9.0, 24.4, 45.0, 65.6, 81.0
  and 90 degrees down from straight up, because its boresight comes from its animator (`SatelliteDish.Vertical`
  sets an animator value). The Small dish's Vertical is the angle itself (`SmallSatelliteDish.SetDishRotation`, a
  straight turn), as the telescope's is, and so is the Large dish's.
- **The Small dish takes its boresight before it turns** (its angle setters read `DishForward` before
  `SetDishRotation`), so the boresight the game judges trails its last turn by one step: a frame's turn while it
  moves, nothing a player can see. `tools/LiveCheck` sets its angles once more so its boresight is on them.

### Pass heights on Venus (investigated, nothing changed)

The field report saw Venus's passes peak 10 to 35 degrees up, where the design says the tilt brings passes close
overhead everywhere. Both hold. Worked with `CometSkyRules`' own frame and orbit over 40 hours of Venus (`Venus.xml`:
latitude 44.1, axis (0.045, -0.999, 0), a day of -116.75 Earth days; `celestialbodies.xml`: a year of 225):

- **The tilt does reach overhead on Venus.** The zenith sits 46 degrees from the planet's axis (90 less the
  latitude) and the orbit's pole 60 degrees from it, so over a day the angle between them sweeps from 14 to 106
  degrees and a pass's highest point from 14 degrees up to straight overhead. 387 passes peaked between 14.0 and
  89.9 degrees, half of them above 62.
- **But about one pass in four peaks under 35 degrees** (27 %, against 6 % of 267 passes over 40 hours of Mars, whose
  lowest peaked at 27.7): at Venus's latitude the zenith spends a quarter of each day near the side of the sky the
  orbit's pole is on. The low ones come one or two in a row, once every sky day.
- **The sky day on Venus is 1,823 real seconds, not 1,200** (from the code, `RotatingCelestialBody` and
  `OrbitalSimulation.CalculateTimeScale`): Venus's year of 225 Earth days is 1.9 of its own days, and the sky turns once
  in 1,823 s: in 1,200 s it turns 237 degrees while the sun moves 123 degrees the other way along Venus's orbit, so
  the sun's day stays 1,200 s. The
  ground therefore turns 73.5 degrees under the comet between passes, not the 112 the design gives (that is Mars's),
  about five passes a sky day, and the pattern drifts 7 degrees a sky day. Two passes in a row can both peak under 35
  degrees.

Nothing is wrong in the code. `OrbitInclinationDegrees` is the lever, a world setting: by the same arithmetic, tilted
90 degrees no pass on Venus peaks under 44 degrees, but on Mars the lowest possible falls from 18 to 12. LU's call.

### Decisions made while building (0.25.0)

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| `CometLinkWatts` 180 W: the Small dish at full power within the telescope's 5 degree lock | a dish a small base can power, that can follow a comet, still has to be pointed; bigger dishes trade power for a looser link (LU: pace by cost, not caps). 0.23.0 turned down 200 W because pointing would then matter only to the Small dish; in play that is the one dish that can follow a comet, and the looser link of the others is paid for in power | 6,000 W (0.23.0): only the Medium and Large dishes, too slow for a low pass (measured on Venus). A link that weakens with distance: the game's own link has no distance in it, and a parked comet's distance never changes |
| No migration of a recorded 6,000 W, and nothing in the CHANGELOG about it | 0.23.0 to 0.25.0 reach players together (nothing after 0.22.5 was on the Workshop before 0.25.0), so no player has 6,000 W recorded. Maintainer note: a config or world file from a 0.23 or 0.24 test build keeps 6,000 W until it is set (`terraform set CometLinkWatts 180`) | Rewriting a recorded 6,000 to 180 at load: the file cannot tell a chosen 6,000 from the old default, and no player has the old one |
| The sighting on Orientation and SolarAngle | two game logic values the telescope does not use. Orientation is already a compass bearing on the dish; SolarAngle is the Daylight Sensor's angle of a sky body from the sensor's face, which for the telescope is straight up | Altitude: a height in metres on the avionics, and to an astronomer the angle up from the horizon, the opposite of what Vertical takes. TargetX and TargetY: positions everywhere else, and TargetX is the dish's landing readout |
| To the nearest 5 degrees | one turn lands inside the 5 degree lock anywhere in the sky; the fine work (the 2 degree alignment for the orbit readings, keeping the lock) stays the chip's | Exact: it would hand the chip the telescope's whole job |
| The sighting reads on while the telescope is locked onto the comet (changed before release from NaN once locked, for LU's goal that the mechanic can be worked out in play) | a chip that only copies Orientation and SolarAngle into Horizontal and Vertical finds the comet and keeps the lock as it crosses the sky, at most 4.0 degrees off it | NaN once locked, as first built: the chip would lose the comet a few seconds after finding it, find it again and lose it again, and have to steer by AlignmentError, which has no direction |
| The comet nearest the boresight, with several up | the same choice a dish makes; a telescope turning toward one comet keeps reading that one | The first comet by id: a telescope on its way to one comet would be sent to another |
| NaN in any storm | the sighting is what the telescope sees, and in a storm the game blanks what it sees | Reading through a storm: the telescope would find a comet the game says it cannot see |
| TargetX and TargetZ are the Map motherboard's own icon, the point under the comet included when linked and not burning | a player can work the mechanic out without the mod's source (field report); the readout and the icon cannot differ | Two pairs, the commitment point and the landing apart: the icon is one point, and a chip knows which it is by Progress. NaN when not burning: the point under the comet is what a burn is timed by |
| TargetX and TargetZ, not PositionX and PositionZ | a target is where something is going | PositionX and PositionZ: on a Fixed Beacon or a suit they read where the device itself stands, so a chip would read them as the dish's place |
| Nothing new is saved or sent | the sighting and the readouts are worked out on the host every frame from what is already there | A new save version or sync layout: nothing in them changes |

### Proof (0.25.0)

`FireControl.Check` holds the 180 W default to its derivation and the link at each dish's full power (the Small one
within 5 degrees, the Medium 74.25, the Large 154; a Small dish under 180 W never). `CometSkyRules.Check` holds the
sighting on six cases and a sweep of the sky, every sighting within 2.5 x sqrt 2 degrees and inside the lock, and the
nearest comet on four cases; `tools/PatchCheck` hands it seven wrong rules (cut down rather than rounded, to 10
degrees, the height in place of the angle down from straight up, north read as 360, a comet below the horizon
sighted, the first comet up rather than the nearest, one below the horizon taken as nearest). The telescope's two
patches bind.

In the game, for bt, written and not yet run:

- `-CometFireControl` on a Small Satellite Dish at 200 W against 180 W: 15 degrees off, no link and TargetX and
  TargetZ NaN; 4.5 degrees off the link, 5.5 off none; pointed, the link and TargetX and TargetZ the icon's point
  under the comet; unpowered, NaN; through every burn, every frame, TargetX and TargetZ the icon's (where it
  commits, then where it lands); cases A to E and D as for 0.24.0.
- `-CometSky`: the telescope turned 30 degrees off the comet reads the rule's sighting of where the game's sky shows
  it; turned to it every frame it locks, and kept turned to it every frame it stays locked for 20 s as the comet
  moves (the comet out of the last 10 degrees round straight up), the sighting the rule's while locked; after the load, in the storm, NaN with the
  telescope off the comet.

Not judged in the game: several comets up for one telescope (the pure check's), a telescope off or closed, the
Medium dish's eased Vertical (measured in play, not in a run).

## Near the impact

The pressure wave only breaks what is over its limit. Closer in, an impact does more. Ground zero and the
falling rocks end where the wave falls to a game threshold, so they grow with the cube root of the comet's moles
as the wave does and stop growing at 1e9 mol where the wave stops (`CelestialRules.GroundZeroMetres`). The
fireball's heat reaches as far as the fireball is drawn, the radius its yield gives it (`COMET.md`, "Size from
yield"), so what is seen burning and what burns agree (`CometZones.ReachFor`, `CometZones.ZoneAt`). r0 is 186 m
at 1e6 mol (settings below).

| Zone | Radius | What sets it | What happens |
|---|---|---|---|
| Ground zero | r0 | the wave past the strongest wall, 10,000 kPa | every structure destroyed whatever its limit, indoors or out; anyone there dies |
| Fireball | the drawn fireball, 54.9 m x (2W)^0.4 | the fireball's largest radius, Glasstone and Dolan | a structure facing the outside, and a player outdoors, burned by the game's lava rate for the fireball's growth; then the wave as below |
| Falling rocks | 7.07 x r0 | the wave past ordinary windows, 200 kPa | the wave as below; a place with a structure or a player on it may get a rock, the game's own small explosion |
| Pressure wave | as `COMET.md` | | breaks what is over its limit, makes windows near it creak |

A zone a nearer one covers is empty: below about 2,300 mol ground zero is wider than the fireball, so a tiny
comet has no fireball zone.

| Comet | Ground zero | Fireball | Burn in it | Falling rocks | Chance of a rock at the outer edge |
|---|---|---|---|---|---|
| 1e5 mol | 86 m | 249 m | 41 | 610 m | 6.8 % |
| 1e6 mol | 186 m | 625 m | 112 | 1.3 km | 10.7 % |
| 1e7 mol | 401 m | 1.6 km | 308 | 2.8 km | 17 % |
| 1e8 mol | 863 m | 3.9 km | 847 | 6.1 km | 27 % |
| 1e9 mol | 1.9 km | 9.9 km | 2,333 | 13.2 km | 43 % |

From `tools/PatchCheck`, which prints it. For scale, by the game's own health (`Thing.ThingHealth`): a Composite
Window 220, an Iron Wall 216, a Reinforced Composite Window 450, a solar panel 445, an Airlock 1,571.

A rocket comet is capped at its site's contents times K. The biggest ice site on any shipped map holds 3.05M
mol (Europa's; 2.79M on Mars's and the Moon's), so at Standard size, K = 5, the largest rocket comet is 15.2M mol:
ground zero 461 m, the fireball 1,858 m, a burn of 370 in it, the falling rocks out to 3.3 km. The 1e8 row and
above happen only through the console command.

### As built (stage 7, 0.22.0)

- **One pass, at the impact** (`CometZonePass`), on every machine: every structure in the world once
  (`GridController.AllStructuresPool`), its distance from the impact to its centre picking its row, then on the host
  every player online once. Each effect is a moment of the show, when the wave gets there (`d / 340` s), and a rock
  when it comes down. The pass logs `[TR comet] event N impact at ...; zones in one pass over S structures and P
  players in X ms: ...` with what it found, and keeps a report for `tools/LiveCheck` (`CometZoneReport`). Clients
  make the same list for the sounds and change nothing; the game sends the damage, the removals, the deaths and
  its own explosions.
- **Ground zero** removes a structure by the game's own removal of one its damage destroys
  (`Structure.OnDamageDestroyed`), whatever its pressure limit, indoors or out, leaving its wreckage where it has
  any. Only what the game makes indestructible stays. A player there is given their whole health as Burn, the
  game's own death by damage; one just respawned is spared, as the wave's suit damage spares them.
- **The fireball** burns a structure that faces the outside (the wave's own test, `COMET.md` section 4) with the
  game's lava rate, 25 a second (`OcclusionManager.LavaDamage`, the one heat the game deals to anything by where
  it is), for the fireball's growth and thermal pulse, `CometSizes.FireballSeconds`, ten times the pulse's peak:
  `25 x 0.417 x W^0.44` Burn, the same all through the fireball. A player outdoors in it is burned as standing in
  lava burns one (`Human.ApplyLavaDamage`): the suit and the helmet each by that much times how much it lets lava
  burn it (a HARM suit a quarter), or the body with no suit. The wave then acts there as everywhere past ground
  zero, so a window in the fireball is burned and then broken; what the burn alone takes past its health the
  game breaks or removes.
- **The wave** is `COMET.md` section 4's, unchanged, applied in the fireball, the falling rocks and beyond.
- **The falling rocks.** The ground is judged in 2 m squares, one large grid cell; a square with a structure
  facing the outside or a player outdoors in it is a place a rock can land on something, the first thing found
  standing for it. Each place is given a rock by its chance, drawn from the event's seed nearest first, until
  `MaxDamagingRocks` have come down (`CometZones.Rocks`). The chance is 1 at the falling rocks' inner edge, past
  the fireball, and thins as an ejecta blanket does, as the inverse cube of the distance (McGetchin, Settle and
  Head 1973). A rock is the game's own smallest explosion that damages anything, a suit bursting
  (`Explosion.Explode(200, position, 2.3)`), made of the game's own pieces as `Explosion.Explode` makes it (its
  flash, its event to every player, `Explosion.DamageThing`) with two differences (0.22.2): the structure or
  player it lands on takes the whole 200 Brute wherever its colliders are, and each other thing within 1 m takes
  the force falling to nothing at 2.3 m, once, not once for each of its colliders. The game's own sphere of 1 m
  from a structure's middle finds no collider on a hollow one: a frame's beams stand 0.92 m out along its edges, 1.22
  m from its middle at their nearest, so on the first `-CometZones` run on bt four rocks
  that landed on frames did nothing, most likely frames left with their first build state's beams. It lands on the place's structure or player, when a 45 degree throw that
  lands there comes down, `sqrt(2 d / g)` under the world's gravity, never before the wave: 18 to 27 s after the
  impact across a 1e6 comet's falling rocks on Mars, as the show draws its rain from 4 to 35 s. Rocks over open
  ground are only drawn.
- **Mineral comets** are the same: their size is the moles of air they take.
- `CometZones.Check` runs at load, chained into the comet rules' verdict, and in `tools/PatchCheck`, with ten
  wrong rules it must catch. `tools/LiveCheck/run.ps1 -CometZones` is the in-game proof, for bt.

## Ore comets: what they leave

To come: a mineral comet leaves a large mound of concentrated ore at the impact. Nothing about how is decided.
The impact records its point, its kind and its makeup, so this stage can be added without changing the rest.
Adding terrain falls under the cost rule below; a one-off change at the impact is affordable if it is kept
small.

## Mineral comets

Same loop. At impact a mineral comet blasts the planet's own air away, in proportion to its mass: 0.7 kg of air
per kg of comet by default (`MineralRemovalPerKg`), taken from each gas in its share of the air
(`CelestialRules.MineralRemovedMoles`). It is the tool for thinning a thick world such as Venus. The game gives
an ore unit no mass that counts (a rocket's cargo weighs 1 kg per filled slot, not by what it holds), so a unit
Cut moves into a mineral comet weighs `MineralKgPerUnit`, 2.592 kg, what a unit of water ice weighs (stage 4
decisions). Its removal of air at the impact goes by that mass, before `CometMassScale`, which is the comet's
weight in flight only.

## Cost rule

Every mechanic states what it costs per comet and where its cap is. Anything that runs every tick, or whose
cost grows with area, is out unless it is cheap.

- **One pass on the host at impact.** Every structure gets its distance once, which picks its effect from one
  table (destroyed, heat damage, wave check, untouched), applied when the wave reaches it. One pass over the
  players. Built in stage 7 (*Near the impact*): the pass logs its count and its time.
- **Nothing per tick afterwards** except the darker sky, which is built.
- **Clients** get the one event already sent; the game syncs structure damage and its own explosions.
- **Damaging rocks:** at most about 40 per comet, only where the pass found a structure or player within a few
  metres, each a game explosion of 3 m or less. Rocks over empty ground are visual only.
- **Out:** hot comet gas in the air near the impact (millions of air cells), fire spreading from it (runs every
  tick), digging terrain (cost grows with the cube of the radius).
- **The sky body** costs what the game's moons cost.

## Readouts

On a Satellite dish, on the host where logic runs (0.23.0, *Ground fire control*): its order (Throttle, and
Orientation, a compass bearing from 0.24.0), the comet it holds a link with (CelestialHash), the watts reaching the
nearest comet over what the link needs (Ratio), the burn's Progress (1 once it has committed the comet), and the
comet's Fuel, Mass and Thrust. Where it lands is shown on the Map
motherboard, not read out: the chip is the maths. Fuel and Δv left for a comet in flight, and Δv still needed for
its route, are not read out: the location panel's comet line shows them, and a comet in flight has no device of
its own to carry them. The payload bay's readouts of stages 5 and 6 are gone.

## Balance

A comet is K x its site's gas. The table was worked at 60 % arriving; at the 70 % above, every count is
about 15 % lower. Comets needed to bring Mars to about 50 kPa:

| Planet size | K = 1 | K = 5 | K = 20 |
|---|---|---|---|
| Standard (1/20) | ~110 | ~23 | ~6 |
| Long (1/4) | ~560 | ~110 | ~28 |

Calculated from the game's site rules and the losses above, not measured. Planet size and K trade against
each other, but the wave follows each comet's absolute moles, so on a bigger planet every comet hits harder.
K = 5 at Standard size is the default, derived from LU's third-of-a-planet rule (the config table below),
which makes a median comet about 2.3M mol there. K follows the planet's size (stage 3 decisions, below): 1 on
Short, 25 on Long, so the rule holds on every size.

## What building it needs that the game does not do

- **The sky body.** The game has no way to add one after load, but its public code is enough. The mod must
  save it, send it to every player and re-add it after every load, on the host, each client and a dedicated
  server (telescope logic runs there). It must be added so the telescope's background thread cannot see the
  list change under it. Built in stage 5: nothing of the body itself is saved or sent, because the comet list
  already is and the body follows from it; the lists are replaced whole, never changed in place.
- **The rocket's celestial tracker** only handles the first 12 sky bodies. On Mars the comet would be the 13th,
  so that tracker cannot aim at it. The Ground Telescope has no such limit.
- **New rocket actions** mean patching the rocket's action lookup, its progress bars and the actions panel,
  with the save keeping the game's own mode and a sidecar for ours, so a save still loads without the mod.

## Configuration: Celestial terraforming

LU, 2026-10-21: every tuning number gets a calculated, fact-based default and is configurable, all in one config
section, `Celestial terraforming`.

- **Each default is derived, not picked.** Beside each one, this document gives the game facts and the
  arithmetic it comes from. Where no game fact applies, it says what the number is set to achieve and how that
  was worked out.
- **The host's values rule.** The host decides every comet; values that clients compute with (the orbit, the
  sky rule, the disc) are sent to them with TR's planet sync, as other settings already are.
- **Ranges live in one place.** Each setting is declared once, with its key, default and range
  (`Comets.CelestialSettings`, `src/Comets/CelestialTuning.cs`); the config editor, a world's settings file, the
  planet sync and `terraform set` all check against it.
- **Each world keeps its own.** They are world settings like the rest (`SIDECAR.md`): the config decides what a
  new world starts with, and `terraform set <Key> <value>` changes the world being played. All of them are sent
  with the planet sync (layout 6, `MULTIPLAYER.md`).
- **Held to their derivation.** `CelestialRules.Check`, at load and in `tools/PatchCheck`, fails if a default
  drifts from the arithmetic below wherever the arithmetic can be written down.

| Setting | What it sets | Default | Derived from |
|---|---|---|---|
| CometsEnabled | whether comets are on for the world: everything on this page, the console comet and the comet commands | off | Not a tuning number. LU, 2026-10-21: comets are experimental, off by default and enabled at the player's own risk. A switch of its own, not one of the numbers, so it is a plain on or off in the config, the world's file and the sync (*Comets off*, below) |
| CutSharePerCycle | share of K times the site's gas added to the comet per Cut cycle | 0.001 | A drill head holds 100 and loses 1 with a chance of 0.1 / Health each cycle, so a Basic head (Health 1) lasts 1,000 cycles on average and an Ice head (Health 2) 2,000. 1 / 1,000 makes a whole comet one Basic head's life and half an Ice head's: with the head made for ice, no trip home for a new head on average. It is also the 1,000 cycles that mining out a middling Frozen Vapors site takes (Density 3, Richness 2, Size 2.5, by the game's depletion rule), so a comet costs the drilling of a typical site: 1,000 x (10 - 0.4 x 3) s = 2.4 h with one head of speed 1 |
| CometSizeMultiplier | K on a Standard-size planet: a comet's gas, once the whole site is cut, as a multiple of the site's. The K in force follows the planet's size (`CelestialRules.SizeMultiplier`) | 5 | LU's rule that one site never delivers a third of a planet, read as a third of the air the planet needs before you can breathe outside without a suit. At Standard size (250,000 outdoor cells) that need is 125 mol per cell on Mars and 121 on the Moon (`BALANCE.md`), so a third is 10.08M mol for the Moon. The biggest ice site on Mars's or the Moon's map holds 2,785,190 mol (Density 8, Richness 3, Size 7: 116,050 units of 24 mol by the game's own sum, which it shows rounded to 100,000). At 70 % arriving, K x 0.7 x 2.785M under 10.08M gives K under 5.17: the largest whole K is 5. What a planet needs grows with its size and a site does not, so the K in force is this times the planet's size over 1/20, never under 1: Short (1/100) 1, Long (1/4) 25. The third then holds on every shipped size: Short 1.95M mol against 2.02M, Long 48.7M against 50.4M; `CelestialRules.Check` holds it at all three |
| OrbitSeconds | real seconds for one orbit of a comet waiting at Entry, on every world; one pass per orbit | 372 | Phobos, the fastest body in Mars's sky, goes round it in 360 x 0.3189 / (687 x 4.494e-4) = 371.9 real seconds (its period, Mars's year, and Mars's sky clock `OrbitalSimulation.TimeScale`), and the Ground Telescope tracks it. A comet no faster across the sky stays trackable. Half the orbit, 186 s, is above the horizon (the game puts the observer at the planet's centre): long enough to read a telescope and burn. 3.2 passes in a 20 minute day. Each world's `Orbit.Period` is 372 x its own period x its TimeScale / 360 (`CelestialRules.OrbitPeriodDays`) |
| OrbitInclinationDegrees | the orbit's tilt to the planet's equator; with the orbit time it sets how far the line moves between passes (the design's `LineShiftPerOrbit`, which is not a number of its own) | 60 | Between passes the ground turns 360 x 372 / 1,200 = 112 degrees (`CelestialRules.TurnPerOrbitDegrees`). A pad's zenith sits 90 - latitude from the planet's axis and the orbit's pole i from it, so over a day the angle between them sweeps from their difference to their sum, and passes go straight overhead when that sweep crosses 90 degrees, which is when i is at least the latitude (`CelestialRules.ClosestPass`). The shipped world farthest from its equator is Mimas, at -58.4; the next whole ten above it is 60, so every shipped world gets passes straight overhead. On Mars (13.5) a day's passes then come within 0 to 73.5 degrees of overhead at their highest, so the line's nearest point sweeps from the pad out to 0.41 R, 2.1 km |
| LandingExtentMetres | the landing area's half-width, metres from the middle of the map on either axis, never less than the map's own (0.24.0) | 8192 | The game's world extent: past 8,192 m from the origin on any axis the base game deletes everything at the next load (`WorldGrid.WORLD_EXTENTS`, 81,920 tenths of a metre, by `GameManager.DeleteOutOfBoundsObjects`). On every shipped world it leaves a band 6,144 m wide past the 4,096 m map. From a base anywhere on the map, the biggest rocket comet on a Long planet (53.3M mol landing, breaking windows out to 4,950 m) can be thrown to where it spares that base and still land inside: 2,048 + 4,950 = 6,998 m. It does not grow with the planet's size (LU). `FireControl.Check` holds the default to the extent and `CelestialRules.Check` the Long comet inside it. It replaces `DiscRadiusMetres` (5,100 m, stage 2 to 0.23.1: twice the biggest rocket comet's safe distance, shrunk with the drawn curvature and grown with the planet's size), which a world's file that recorded it keeps unread |
| EntryWindowSeconds | how long a comet falls once its burn has brought it down; every player is warned as it starts; and from 0.24.0 how far a throw carries it, this many metres for every m/s | 50 | A landing rocket starts down at its leg's Δv, 400 m/s (2 x the map's OrbitDistance of 200), from the game's default re-entry height of 25,000 m (ReEntryProfile Low). Falling freely under Mars's gravity of 3.7 m/s^2 it reaches the ground in (-400 + sqrt(400^2 + 2 x 3.7 x 25,000)) / 3.7 = 50.6 s (`CelestialRules.FallSeconds`). Vulcan and Venus (gravity clamped to 5.5) 47.2 s, the Moon 56.1 s, Mimas 58.3 s: one figure, Mars's, rounded |
| CometLinkWatts | the watts that must reach a parked comet for its engines to answer a Satellite dish (0.23.0) | 180 | From 0.25.0, what the Small Satellite Dish at its full 200 W puts on a comet as far off its boresight as the Ground Telescope still holds one, 5 degrees (`GroundTelescope.PARTIAL_ALIGNMENT`), by the game's own angle multiplier: 200 x 0.9 = 180 W (`FireControl.LinkWattsDerived`). The cheapest dish has to point as well as the telescope sees; at full power the Medium one (7,500 W) holds the link within 74.25 degrees and the Large one (50,000 W) within 154, for the power they draw while they command. Until 0.25.0, 6,000 W, the low end of the game's hardest contacts (`tradeables.xml` MinimumWattsToContact 6,000 to 8,000 W), which only the two slow dishes could reach |
| OrbitSpeed | a parked comet's speed in its orbit (0.23.0); from 0.24.0 only how much a push to the side of its track before it is committed wastes | 400 | A rocket brought from Entry to the ground in the game starts down at its leg's Δv, 2 x the map's OrbitDistance of 200, straight down onto its pad with no drift (`Rocket.cs`): in the game's own terms all of an orbit's speed taken off is a vertical fall from it at 400 m/s. Phobos's real orbital speed, 2.14 km/s, would make every burn six times longer than a pass |
| DeorbitDeltaV | the backward Δv that commits a parked comet to coming down (0.23.0) | 108.5 | A round orbit of radius r over a planet of radius R comes down once its speed is cut to sqrt(2 R / (r + R)) of itself. The parked orbit is Phobos's, 9,376 km (`celestialbodies.xml`), over Mars's radius, 3,389.5 km (a real figure: the game has none): 400 x (1 - sqrt(2 / 3.766)) = 108.5. `FireControl.Check` holds the default to this. Until 0.24.0 the rule took the radius ratio back from the two settings to work out where along its path a burn landed |
| GroundZeroMetresAt1e6 | r0 at 1e6 mol; the zones grow from it with the cube root of the moles | 186 | The wave rule (`COMET.md` section 3), dP = 400 x (n / 1e7)^(2/3) x (2000 / d)^2 kPa. The strongest limit any structure has is the Reinforced Wall's 10,000 kPa; at 1e6 mol the wave passes it inside d = 2000 x sqrt(400 x 0.1^(2/3) / 10,000) = 185.7 m. Ground zero, where everything goes whatever its limit, is where the wave already breaks everything. A fixed peak's distance goes as n^(1/3), so the zones' cube root is the wave's own |
| FireballHeatFactor | how far the fireball's heat reaches, as a multiple of the fireball drawn from the comet's yield; above 1 the fireball is drawn as far as its heat | 1 | What is seen burning and what burns agree: the heat reaches exactly as far as the fireball is drawn, its largest radius by Glasstone and Dolan's 180 W^0.4 ft for a surface burst (`CometYield.FireballLawMetres`), 625 m at 1e6 mol and 1,570 m at 1e7. It replaces stage 2's FireballRadiusFactor (2.24 x r0, where the wave falls to the full-force push), which the drawn fireball is 1.3 (1e5) to 2.4 (1e9) times (decisions, stage 7) |
| DebrisRadiusFactor | the reach of the falling rocks as a multiple of r0 | 7.07 | Where the wave falls to 200 kPa, the weakest limit that breaks (ordinary windows and glass doors, `COMET.md`) and where the hard push starts (`CometRules.ThrownHardKPa`): sqrt(10,000 / 200) = 7.071 times r0, 1,315 m at 1e6 mol. No rock does harm outside the ground the wave already damages. It stays wider than the drawn fireball at every size up to the wave's cap (1.3 times at 1e9), and the show throws its rocks to exactly this edge (`COMET.md`, "Against the damage") |
| MaxDamagingRocks | the cap on rocks that hit | 40 | No game fact sets it; set to keep the cost rule. The show draws its debris rain at 7 pieces a second, falling off over 12 s, from 4 to 35 s after the impact: 7 x 12 x (1 - e^(-31 / 12)) = 78 pieces. A rock that hits must be one a player could have seen fall, so at most 78; half of them, 40, is at most 1.3 game explosions of 3 m or less a second over the 31 s, each the cost of one grenade |
| GasArrivingShare | share of the gas left after the trip that reaches the planet | 0.7 | No game fact: a rocket that crashes in the game puts all its fuel into the world (`Rocket.Explode`), which LU ruled out ("only part of the gas reaches the planet"). Kept at the approved design's 70 % (Decisions, below). K is derived through it |
| CometMassScale | a comet's weight in flight as a share of what the ice or ore cut from its site weighs; the extra gas K gives weighs nothing | 0.39 | The largest hundredth at which the heaviest comet a Mars map can make (K x a D8 R3 S7 site of silanol ice, 2.4M mol cut, 372.4 t, from Lost Moon Fragments, 2,058.5 delta-v, two engines) takes no more time hauling its fuel in a big fuel rocket than cutting it took: 6.84 trips of 100,302 mol in 994 s against 1,000 cycles of 6.8 s. The fuel rocket and the trips are in the stage 4 decisions, below |
| MineralKgPerUnit | what a unit of ore cut into a mineral comet weighs, before CometMassScale | 2.592 | A unit of water ice by the game's figures: 24 mol, every shipped ice site's unit, at the game's 108 g/mol for water. No game fact gives ore a mass that counts |
| FuelLitresPerSecond | litres of the rocket's fuel stores whose 2:1 premix the Fuel action moves into the comet each second | 200 | A Turbo Volume Pump moves 100 L a 0.5 s tick at its Maximum (LIVE, atmospherics.md), the pump a fuel rocket hands its fuel across with |
| MineralRemovalPerKg | kilograms of the planet's air a mineral comet removes per kilogram of comet | 0.7 | No game fact: the game gives an ore unit no mass that counts. Set for symmetry: a mineral comet takes away the mass of air an ice comet of the same mass brings, 0.7 kg per kg at 70 % arriving, so thinning a thick world costs as much comet as thickening a thin one by the same mass of air. On Venus (the game's molar masses: carbon dioxide 44, hydrochloric acid 36, nitrogen 64 g/mol, mean 43.1) that is 16.3 mol per kg |

Fixed, not settings, because they are game facts: the Pumped Gas engine's 16.39 kN (measured) at 36 mol/s, its
500 kg, the 2:1 methane to oxygen burn (`Combustion.ResultMethaneOxygen`), the gases' molar masses
(`Mole.MolarMass`), each world's curvature, sky clock and day. `tools/PatchCheck` reads the game's own molar
masses and burn ratio from the installed game and checks the worked examples above against them. `CorrectionMetresPerDeltaV`
(the reserve's steering, stage 2 to 0.22.6) is gone in 0.23.0: nothing steers in the fall. `DiscRadiusMetres` (the
landing disc, stage 2 to 0.23.1) is gone in 0.24.0. A world's file that recorded either keeps the entry unread.
Each world's map size is a game fact too, read from the game (`VoxelConstants.Offset`).

## Decisions made while building

Stage 2 (0.17.0). Each: the decision, the goal it serves, the alternative and why it lost. Goals are numbered as
in *What it is judged against*.

| Decision | Serves | Alternative, and why it lost |
|---|---|---|
| The thirteen settings are world settings, recorded in each world's file and changed with `terraform set` | `SIDECAR.md`'s rule that every setting that affects a world lives in that world's own file | Config only: tuning a new world would change the next comet of every older world |
| A comet weighs by the game's molar masses (water 108 g/mol), so it is about six times heavier than this design first assumed | 4, the game's own pieces: a rocket's fuel weighs by the same figures, and a comet flies by the rocket's rule | Physical molar masses (water 18): a comet and the rocket feeding it would weigh their gas by two different rules |
| A whole comet is 1,000 Cut cycles (0.1 % a cycle), not 10 cycles (10 %) | LU's "more work at the site makes a bigger comet"; 4, the game's mining and head wear | 10 %: a whole comet in about 90 s, a head barely worn, so the work never decides anything |
| K = 5, from the third-of-a-planet rule at Standard size and the site's true contents | LU's rule that one site never delivers a third of a planet | K = 6 from the 100,000 units the game shows: the site really holds 116,050, and K = 6 brings 16 % over the third. Not decided: on Short the rule holds only at K = 1; that is LU's call with the default planet size |
| The disc shrinks with the world's drawn curvature (retired in 0.24.0 with the disc; its sight rule lives on in the console comet's `CometRules.SeenMetres`) | 3, never out of sight, on every world | One radius everywhere: on Vulcan and the Moon most of the disc's far half would be below the drawn horizon. Cost: there, the biggest comets' safe distance lies beyond the tracked half and needs reserve to reach |
| R = 5,100 m, twice the biggest rocket comet's safe distance (retired in 0.24.0 with the disc) | 1, a tracked landing can be made at a safe distance; 3, every tracked landing is seen; 2, a blind burn often lands near the pad | The 8 km of the earlier table: a blind burn near the base far less likely, and small comets out of sight at the edge |
| The orbit's tilt is the setting, and the line's shift between passes follows from it and the day | the approved mechanic: the line comes from the comet's real place in the game's sky | A line-shift number of its own: it would move the line by a rule the sky does not follow, so the telescope and the line would disagree |
| 60 degrees of tilt | 1 and 6: every shipped world's pad gets passes straight overhead, so the line can be brought to any part of the disc near the pad | An equatorial orbit: off the equator no pass ever comes overhead, and the line hardly moves from pass to pass |
| 372 s an orbit, Phobos's | 1: trackable by the Ground Telescope, as Phobos is; a pass in view for three minutes | 120 s, for a line that moves only 36 degrees a pass: the comet would cross the sky three times faster than anything the game shows |
| Steering is T / 2 metres per m/s, capped by the engines' Δv in the fall | 7, a big comet steers little; exact at the cap | T per m/s: twice the largest steer the kinematics allow |
| One fall time, Mars's 50 s, for every world | 5, simple | Per world from its gravity: 47 to 58 s, a spread smaller than the tuning matters |
| The zones end where the wave crosses game thresholds (10,000, 2,000 and 200 kPa); in stage 7 the fireball's moved to the drawn fireball (below) | 4, the game's own limits; the zones and the wave never disagree | The earlier 150 m, 2.5 and 8 picked by eye: ground zero inside where the wave already breaks everything, and rocks that could hit beyond it |
| The engines are counted at the measured 16.39 kN, not the 4 % more `RocketsBurnCompletely` gives a real engine | 4: the one thrust measured in the game | The modelled 16.95 kN: not measured |
| 70 % arriving, as the approved design text has it | LU's "only part of the gas reaches the planet" | 60 %, the earlier balance table's figure: no fact favours it, and every comet count there is about a sixth higher |
| A mineral comet takes 0.7 kg of air per kg | symmetry with an ice comet, so Venus costs as much comet per tonne of air as Mars | A momentum or energy estimate from the game's 590 m/s impact: 0.01 to 0.1 kg per kg, too little for a tool LU wants for thinning Venus |
| 40 damaging rocks, half the 78 the show draws | the cost rule | All 78: twice the explosions for rocks that land only where the pass already found something |
| All thirteen values ride the planet sync, not only those a client computes with | 5, one rule rather than a choice per setting; 108 bytes a planet update | Sending only the orbit and the disc: each later stage would have to revisit the list |
| No `terraform comet sky` command in this stage | 5, no shipped code without a use | A console readout of the sky rule: its proof in the game comes with the sky body, stage 5, where a telescope reading gives it real inputs |

### Stages 3 and 4 (from reference/comet-map-actions.md)

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| The comet is the mod's own map object that copies the rocket travel step, not a real `Rocket` | 4, 5 | A real `Rocket` with no parts: an empty rocket network is never saved and is deregistered (the comet vanishes on load), thrust and mass come from real engine devices, and every list of rockets (map icons, Transfer, panels, launch mounts) would pick it up |
| No avionics unit on the comet. Its destination is always Entry. The rocket at the site starts its flight with a Launch action, and a rocket at Entry aims it with its own payload bay's PositionX/PositionZ and fires the burn with a Deorbit action | 4, 5 | An avionics unit fitted at Rig: the game has no avionics item, only the kit that builds the device, so the unit would be mod state with no logic surface of its own. The payload bay already has PositionX/Z, the drop's own aim |
| Engines are Rigged by carrying Pumped Gas engine kits inside a Payload Delivery Container and using the game's Deploy action at the comet's site | 4, 5 | A new Rig action and a new payload item: Deploy never exists at a site in the game, so reusing it there is unambiguous and needs one prefix |
| Cut is a subclass of the game's mining action; the yield goes into the comet instead of ice | 4 | A separate Cut cycle: it would have to copy the miner's timing and head wear, which the game ties to the mining action |
| The comet's state lives in an extra file inside the `.save` zip, not in the per-world sidecar | 5, and saves stay consistent | The sidecar is one file per world, so loading an older autosave would pair a newer comet with an older site. The game extracts and then deletes unknown entries without the mod, and the file rolls back with its save |
| New rocket modes are saved as a game mode, with the real mode in the mod's save file | saves stay loadable | Saving an undefined mode throws after the save file is opened, so the save fails; loading an unknown mode name without the mod fails the whole save |
| Clients compute the comet's map position from the departure event (start time on the shared clock, route, mass, thrust, fuel), sent once by the instant message and in the planet sync for joiners | 5, multiplayer | Sending its progress every frame: the travel rule is deterministic, so one event is enough |
| Fuel is taken on the host from the rocket's tanks and pipe networks, never the engine chamber, in a postfix on the rocket's atmosphere step | 4 | Taking it elsewhere races the engines drawing propellant |
| The size multiplier K follows the planet size: 5 at Standard (1/20), times the world's size over 1/20, never under 1 (Short 1, Long 25) | LU's rule that one site never delivers a third of a planet, on every size: what a planet needs scales with its size, so K must too | One K for every size: on Short a K = 5 comet brings more than the whole planet needs |
| Fuel per trip is judged in stage 4, when a rocket's real fuel capacity is measured. A 248 t water comet needs about 323,000 mol from Frozen Vapors with two engines; if that is more trips than the work of Cut, the comet's mass gets a configurable scale with a derived default, as the game already leaves mined cargo weightless | 4 and the player's experience: the Fuel stage must be work, not a wall | Deciding a scale now: there is no measured fuel capacity yet to derive it from |

### Stage 3, as built (0.18.0)

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| A flight is kept as the state it set off with (gas, mass, engines, fuel, route, hops) and its start on the clock; where it is is the rule's at the time flown, worked out wherever it is needed | 5, and saves and players agree: a save, a load and every client compute the same place from the same numbers | Stepping its progress every frame and keeping that: a value to send every frame, and machines that drift apart |
| The clock is `OrbitalSimulation.System.TotalRealTimeSeconds` | 5: the game saves it and sends it to every player in every state update, and the impact show already runs on it | `NetworkTime.time`: not saved, so a flight could not carry on after a load |
| The mass falls continuously as the fuel burns, not at each 0.5 s draw | 5: one formula of the time flown | The game's 0.5 s draws: a flight would depend on where in the draw cycle it was sent; the continuous rule is within 0.2 % of the game's ticks, checked against them |
| Delta-v gained past a node carries into the next hop | 5: a pure function of time | The game zeroes Progress at a node, losing at most one 0.02 s fixed step of delta-v, under 0.01 % of a hop; copying that makes the place depend on frame timing |
| Each hop's delta-v is the game's `NodeTransit.GetDistance` when it set off, kept with the comet | 4: the game's own figure, difficulty included; a flight already under way is not changed by anything later | Working the hops out again at a load: a later change of difficulty would move a comet mid-flight |
| A save keeps the seconds a flight had flown, and the flight goes back on the clock when the game restores its own clock (`OrbitalSimulation.DeserializeSave`), flying on from those seconds: the moment it went back on the clock and the seconds flown then are kept apart, not folded into a start time | saves stay exact: the place after the load is the place at the save, to the last bit (`CometMap.CheckSave` in `tools/PatchCheck`) | Keeping its start on the clock: the map is rebuilt before the clock comes back, a save from before the game kept its clock restarts it, and a start worked back from a large clock moves the place by a rounding error |
| The save writes every fraction as text of 17 significant digits | the same | The serializer's own double format: whether it reads back to the last bit depends on the runtime |
| A load renumbers every node a comet refers to. Each node in the save's map is found again on the rebuilt map without its id (Entry and the low-orbit hub by role, a static node by its template, a site as the load rebuilt it from its own record, noted in a postfix on `SpaceMapNode.Create(SiteNodeReference)`), and once the game has given every node its id for the session (`Referencable.AssignNewIdToDuplicates`, near the end of the load) each comet's site and route move to those ids. Found on bt: the load counts no space map node when it sets the next free id (`Referencable.FindAndSetNextReferenceId`), the low-orbit hub takes a fresh id first (`SpaceMap.CreateLowOrbitHub`, id 0), so a site saved with the highest id in the save loses its id to the hub (`Referencable.RegisterAs` refuses a taken id) and gets a new one at the end of the load: Water Vapor 268 came back 269, the hub took 268 | saves stay consistent | Keeping the game's id, as `RocketSaveData` does: a rocket saved at such a site would come back linked to the hub by the same rule (from the code, not seen in play) |
| Entry is found by its role wherever it is needed; the route keeps its id only as a record | the low-orbit hub's id changes at every load, and nothing about a comet should rest on an id the game does not keep | Entry by id: stable today, but the only node the comet's arrival rests on |
| A comet that runs dry stays where it is for good, and one that arrives stays parked at Entry; nothing in stage 3 removes a comet | LU's "no rescue if it runs dry"; Entry is where stage 6 brings it down from | A way to clear comets: nothing needs one until Cut and Rig make them in play |
| Every player gets the whole list after any change, and with the planet sync; a joining player's game replaces its list with the host's each time, settles a flight at the same clock but logs nothing | 5: a few hundred bytes now and then, one rule | Messages per kind of change: more code for a list that is small |
| A comet holds its site while it waits and every node of its route until it arrives; the host's two ways of removing a site skip a held one, and the remove button is greyed out | the comet keeps a place on the map to stand at or fly between | Guarding `SpaceMapNode.DeRegister` itself: it also runs on players' games when the host removes a node, and in the game's clean-up after a load |
| No comet is made unless its save is installed | saves stay consistent: a comet that could not be saved would vanish at the next load | Making it anyway with a warning |
| The size multiplier is K on a Standard planet, and the K in force is that times the planet's size over 1/20, never under 1, worked out from the planet as it is now, so it follows `terraform size` too | LU's third-of-a-planet rule on every size | A K fixed when the world is made: a rescale would leave it wrong. 0 meaning "follow the size": two meanings in one number |
| `terraform comet make`, `send` and `list` are debug verbs; a site is named by its number in the verb's own list, its name or its template id, and only discovered sites count | testing stage 3 live before Cut, Rig and Fuel exist | Making comets at any node: comets come from sites |
| The map icon is the game's rocket icon tinted icy blue, with an asteroid picture from the game's own map icons, placed a little below any rocket at the same node | told apart from rockets at a glance | Art of its own: none in the repo yet |

The map icon is drawn by every machine from its own copy of the comets, as rockets' are; it is the one part of
stage 3 a headless run cannot show.

### Stage 4, as built (0.19.0)

The actions. Cut, Fuel, Burn and Launch are new rocket modes, the byte values 9 to 12 the game's `RocketMode`
leaves free; Rig is the game's own Deploy. Each is offered at a site by `SpaceMapNode.HasAction` and
`IsActionAvailable` (answered before the game's own switch, which throws on a mode it does not know), started
by `GetAction`, listed in the location panel by `Rocket.ActionProgressables` (the miners for Cut and Burn, and a
line for the comet), and has a button on the rocket map screen copied from the game's Mine button. One answer,
`CometActions.Refusal`, decides every one of those questions, on the host and on each client from its own copy
of the comets.

| Action | Where | What runs it | What it does |
|---|---|---|---|
| Cut | an ice or mineral site, not mined out, its comet not full | `CutAction`, a subclass of the game's `RocketMine`: the miners' own timing and head wear | each cycle `MineableDeposit.MineDeposit` (prefix) depletes the site as the game does (`OnDepositMined`, first), grows the site's comet by `CelestialRules.CutAdds`, makes the comet on the first cycle, and returns 0 units with the miner's own last prefab, so no ice is made and a stack the miner was part way through is kept |
| Rig | a site with a comet waiting | the game's `RocketDeploy` and the payload bay's own 20 s deploy | `DeliveryPayload.OnDeploy` (prefix) turns each Pumped Gas engine kit in the container into an engine, 500 kg each |
| Fuel | a site with a comet waiting | `FuelAction`; the transfer is a postfix on `Rocket.RocketAtmospherics`, on the game tick just before the engines draw | `CelestialRules.PremixTransfer` from each tank and pipe network, gas and liquid in their shares, into the comet's fuel |
| Burn | a site with an ice comet holding methane and oxygen | `BurnAction`, a `RocketMine` that skips the mined-out check | each cycle, through the same prefix, `CelestialRules.AfterBurn`: methane and oxygen two to one into fuel; the site is not touched |
| Launch | a site with a comet that has engines and fuel | `LaunchAction` | sends the comet to Entry (stage 3's send) once, logs the rule's arrival time or where its fuel runs out, and puts the rocket back to idle |

The save. A comet mode is never written into the game's own save: a postfix on `RocketSaveData(Rocket)` writes
any mode the game does not define as None, so the save cannot throw and the unmodded game loads it as an idle
rocket. The real mode goes into the comets entry (`tr-comets.xml`, version 2), by the rocket's ReferenceId,
which the game restores with the rocket, and goes back to the rocket once the loaded game is running, where
the game checks it as any mode it is given. The comet itself gains its kind, its ore and its Cut cycles in the
entry; a version 1 entry reads as ice comets with no cycles.

The network. The modes travel as the game's own do, a raw byte, which the game does not check. Each comet now
carries its kind, ore and Cut cycles (its own layout byte, 2). An action that changes a comet every tick (Cut,
Fuel, Burn) sends the list to every player at most every 2 s.

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| **A comet weighs what was cut from its site, times `CometMassScale` = 0.39; the extra gas K gives weighs nothing.** Measured from the game: a big fuel rocket (LU's tanker hull, 1,120 kg dry, 8,120 L of gas capsule tanks and lines) filled the game's way (`RocketCommand.Refuel`: 30 MPa at 215 K, 16.78 mol/L) carries 136,272 mol; on Mars it climbs to orbit in 287 s on 10,325 mol, flies out by the rocket rule, keeps back the tanker's 100 kg (6,250 mol) to land on, and hands over 114,143 mol at a Frozen Vapors site (a 630 s trip), 102,664 at the Oxygenated Ice Cluster and 100,302 at Lost Moon Fragments (994 s), not counting refilling on the ground. With every mole of K's gas weighing, as stage 3 had it, the median comet (2.3M mol of water, 248 t) needs 2.8 trips from Frozen Vapors, but the biggest Mars comets (K x a D8 R3 S7 site's 2.4M mol) need 11.5 trips (oxygen ice), 51 (water ice) and 87 (silanol ice at Lost Moon, 1,862 t): a wall. The default is the largest hundredth at which the heaviest of them, silanol from Lost Moon with two engines, takes no more time hauling its fuel (6.84 trips, 6,797 s) than cutting it took (1,000 cycles at density 8 with one head of speed 1, 6,800 s); then the median comet needs 0.22 trips, oxygen ice 0.94, water ice 3.99. K's gas weighing nothing makes the Fuel stage the same work on every planet size, as K makes Cut the same work | the Fuel stage is work, not a wall; LU's "more work makes a bigger comet" stays with Cut | All of the comet weighing at the game's molar masses: 87 trips for the heaviest. A scale on all of it without K's exemption: 0.08 at Standard, but five times the hauling on Long. The game's own precedent, mined cargo weighing nothing (0): no comet would be heavy, and a big comet must steer little (goal 7). `CelestialRules.Check` holds the default to this arithmetic |
| A mineral comet's ore weighs `MineralKgPerUnit` = 2.592 kg a unit, before the scale: what a unit of water ice weighs by the game's figures (every shipped ice site gives 24 mol a unit, water 108 g/mol) | `MineralRemovalPerKg`'s symmetry: a mineral comet weighs, and so takes away, what an ice comet cut the same way brings | No game fact: the game gives an ore unit no mass that counts. A unit of the heaviest ice (silanol, 3.72 kg): an ice the maps hold little of |
| Fuel moves `FuelLitresPerSecond` = 200 litres of the rocket's stores a second: what a Turbo Volume Pump moves, 100 L a 0.5 s tick (LIVE `Maximum`, atmospherics.md), the pump a fuel rocket hands its fuel over with. A full tanker's 102,000 mol cross in about 90 to 110 s | 4, the game's own pieces | One engine's draw, 36 mol/s: a trip's fuel would take 47 minutes to cross |
| Fuel takes only what pairs two to one, from tanks and pipe networks, gas and liquid in their shares, and never an engine's chamber; it runs until the player stops it | the engines burn 2:1 (`Combustion.ResultMethaneOxygen`); the chamber is reset every tick (research section 9) | Keeping back a reserve for the trip home: the mod would have to guess the landing the game's autopilot flies; a player's chip can read the tanks and set the mode |
| Burn is a drill action with the game's timing and head wear, each cycle asking `CutSharePerCycle` times the head's ice yield of the comet as it stands; the site is not mined | the design: "the drill heads turn its ice into propellant"; head wear is its cost | A rate of its own, with no heads: burning would cost nothing but time. Burn as part of Fuel: no way to choose between hauling and burning. A mole of fuel weighs its full 16 g while the comet's own weighs it scaled, so a mole burnt adds 9.8 g to the comet in flight on Short and 14.8 g at Standard |
| The site's gas is `TotalOreAtLocation`, the game's own rounded figure, times a unit of the first ice its miners cut | 4: the figure the game shows the player | The unrounded sum the K derivation used (116,050 units against 100,000): a comet bigger than the site the player is shown, and the third-of-a-planet rule only holds more surely with the smaller one |
| Rig is the game's Deploy, and the payload the game's Pumped Gas engine kit in a Payload Delivery Container; a kit counts as many engines as it would build | 4, 5 | A new kit or a new action: nothing the game does not already have |
| The comet modes are written as None in the game's save, the real mode in the comets entry by the rocket's ReferenceId | saves stay loadable, with and without the mod | Writing Mine for Cut: the unmodded game would mine the site for real, and with the mod a mode the entry could not restore would mine too |
| Launch sends the comet whether or not its fuel covers the route, and says which | LU's "no rescue if it runs dry": a bad plan has a bad outcome | Refusing a comet short of fuel: the rule's arrival is a prediction the player can read first, in the comet's line and in `terraform comet list` |
| **The disc follows the planet's size above Standard**: it grows by twice what K adds to the biggest rocket comet's safe distance, so half of it is that safe distance, rounded up as at Standard, on every size: 5,450 m on Long (half 2,725 m against 2,720 m), 5,750 m on a full-size planet, by stage 4's safe distance (8,852 and 15,406 m by stage 7's, which keeps the viewer outside the drawn fireball); never below the setting, so 5,100 m on Short (`CelestialRules.DiscRadiusAt`). The cost: on Long the smallest show (scale 0.4, seen out to 2,614 m) can land just past where it clears the drawn horizon at the edge of the tracked half | goal 1, a tracked landing at a safe distance, on every size | Leaving the disc as set: on Long the biggest comets could not be brought down at a safe distance while in sight. Shrinking it on Short too: no goal needs it, and small comets are easier to see nearer |
| A site's comet is the first one waiting there; Cut grows it, makes one only when none waits, and refuses one of the other kind (a debug-made ice comet at a mineral site) | one comet per site in play; Cut never mixes ice and ore | A comet per rocket: two rockets cutting one site would make two half comets |
| The comet actions are offered only once every one of their patches is in, the save's guard last, and only with the comets' save installed | saves stay loadable; one patch the game no longer fits costs all four actions, never a broken save | Offering each action whose own patch went in: a mode could then reach a save with nothing to keep it out |
| While an action changes a comet every tick the host sends the whole list at most every 2 s, and at once for anything else | 5, a few hundred bytes now and then | Every change at once: Fuel changes the comet twice a second |
| The rocket in `-CometActions` is spawned from the game's prefabs and joined with the calls the game's load makes (`RocketData`, `AdoptFromLoad`, `RefreshRocket`), stood at sites with `SetCurrentNode`, its parts' power held on by the driver | the proof calls the actions' own code paths in a real rocket | Building it into the hull's cells: a headless run has no player to place parts, and the cells' exact geometry is prefab data |

### Stage 5, as built (0.20.0)

The rows on the payload bay's aim, its readouts and Deorbit record what 0.20.0 to 0.22.6 did; 0.23.0 replaced them (*Ground fire control*).

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| The parked comet is the game's own `CelestialBody`, made from a template of its own and joined to the planet's list of the bodies circling it and to the sky's two private lists of every body | 4, the game's own sky: the telescope, the Celestial Scanner and the sky's own placing all work on it unchanged | A body of the mod's own drawn on the sky: no telescope could see it |
| Every list is replaced whole and published by one reference write, never changed in place. The Ground Telescope looks through the list of every body from the occlusion thread (`GroundTelescope.OnThreadUpdate`, `OrbitalSimulation.RaycastSky`), which the game runs beside the main thread with no lock, and the Rocket Celestial Tracker counts and indexes it from the logic tick on the game tick's thread; both read the list's field afresh each time, so either holds the old list or the new, and neither is touched again. The game writes the lists only while a world loads | the telescope's thread never sees the list change under it (the research's "collection modified" risk) | The game's own `Celestial.Add`, which appends in place: an append while the occlusion thread is going through the list throws there, in the thread that runs every structure. Waiting for a moment the thread does not run: there is none, it loops on its own |
| A body's direction is set before it is published | a telescope never sees it with no direction | Leaving it to the next frame's placing: Unity takes the angle to a zero vector as 0, so for that frame every telescope would lock onto it whatever its aim |
| Nothing of the body is saved or sent. Every machine makes it from the comet list it already has: the orbit from the comet's id, the world and the host's settings, its place from the sky's clock, which the game sends | 5, multiplayer: the same place on every machine with nothing more on the wire | Sending the body or its elements: everything they are made of is already sent |
| The orbit's pole is `OrbitInclinationDegrees` from the planet's axis, tilted toward the side away from the sky frame's own pole, and turned into the frame's inclination and node (in radians, as the game uses them), which is what the telescope reads | the approved design, an orbit tilted to the planet's equator, and stage 2's derivation of the 60° | The tilt as the frame's own inclination: the tilt to the equator would then depend on how far each world's axis leans (25.8° on Mars), and the derivation that brings passes overhead everywhere would not hold |
| The orbit's radius is Phobos's 9,376 km on every world | 5: the game has no radius or mass for the planet a low orbit could be worked out from, and the radius changes only the telescope's distance readings | Kepler's law from the period: the sky's clock gives a 372 s orbit a period of 23.8 days on Venus, so a radius of 166,000 km |
| Comets parked together start the golden angle (137.5°) apart round their orbit, by id | two never stand in the same place in the sky, which the telescope could not tell apart | All at the same start: they would orbit as one |
| The comet bodies come after every body of the world, in comet id order | the sky's list is the same on every machine, so a tracker's index (saved and sent) means the same body | The order comets arrived in: a player who joins later would have them in another order |
| When the list changes anywhere but at its end, every Rocket Celestial Tracker pointing at or past the change is set back to the first body | a tracker never asks for an index past the end of a shorter list, which throws each logic tick | Leaving the index: the game's own setter guards only a new index, not a list that shrinks under an old one |
| No game prefab: a glow and a tail drawn by the mod 180 m out along the body's direction, hidden below the horizon | 3, the comet is seen; 5, cheap | A rocky body prefab: placed at the true scaled distance, 0.6 m from the camera at Phobos's radius, and sized to a nucleus a few kilometres across, under a pixel. A star sprite: from a pool of twenty shared with the world's own, a point with no tail, and rebound to its body by id when first shown |
| Every payload bay on a rocket at Entry aims, each with its own target; they aim the first comet parked there, by id | 6, each player's rocket aims for itself; 5, one rule | One aiming rocket per comet: the game has no rule to pick one |
| The disc is centred on the ground launch pad nearest the bay's target, or on the target where the map has no pad | 6, a player aiming near their own base gets their own pad; nothing to keep | The pad the rocket launched from: the game keeps no such pad for a rocket in space |
| The bay's readouts are TargetX and TargetZ (the landing now), DistanceKm (to the nearest structure), TimeToDestination (to the next highest) and Maximum (the reach, metres), NaN where nothing is aimed | the design's free values, on the device that aims | The avionics: it reads out the rocket, not the drop; a device of the mod's own: nothing in the game to build it from |
| The time to the next pass is to the comet's next highest point in the sky | the moment in a pass when its point comes nearest the pad, which is what a burn is timed by | The time until it rises: says nothing about where it would land |
| The structures on the ground are gathered once a second and the nearest worked out every frame | 5, the cost rule; the reading follows a landing that slides tens of metres a second | A scan of every structure every frame: grows with the base |
| The bays' targets go with the comet list (layout 3), sent when one changes, at most every 2 s | the icons stand in the same place on every machine | Not sending them: a joining player's game has no target, since the game neither saves nor sends a bay's |
| The Map motherboard's icons are drawn into the panel's own trackable icons in a postfix, not added to the game's list of trackables, and named in the map's own text when it is clicked | 4, the panel's own icon; nothing saved | An entry in the game's list of trackables: the panel draws only beacons from it, and the handheld Tracker steps through it as world things, so it would be a blank stop there. A beacon spawned in the world: a world thing, saved |
| The icons show only with the map's trackables switch on | as the panel's beacons | Always: a switch the player set would not hide them |
| The Ground Telescope's Vertical is the angle down from straight up, not the height | the game's dish: Vertical 0 points up and 90 along the horizon (`LargeRotatable.SetDishRotation`) | The design's "height": a chip set by it would point at the wrong part of the sky |
| `-CometSky` aims the telescope every frame by its own Horizontal and Vertical at the rule's bearing of the body's direction | the proof judges the telescope's own lock and readings, and that the bearing is what the dish takes | Aiming once at a predicted direction: the dish takes its direction a step late (`LargeRotatable`), so a single long slew ends off by that step. The lock is judged once the telescope's own Horizontal and Vertical have put the dish within 1° of the comet for 2 s, not after a fixed time: the dish turns 180 x its MovementSpeed degrees a second (3.6°/s, measured on bt), so a big turn takes most of a minute, and the time allowed is twice the longest turn plus 30 s |

### Stage 6, as built (0.21.0)

The rows on the payload bay's aim, its readouts and Deorbit record what 0.20.0 to 0.22.6 did; 0.23.0 replaced them (*Ground fire control*).

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| Deorbit is a new rocket mode (13) offered at Entry, fired once like Launch | 4, the game's own action machinery; saves stay loadable by the stage 4 guard | Deploy at Entry with a flag: Deploy at Entry is the game's own payload drop |
| The landing is the aim of the last frame, the same values the bay reads out | the readout a player or a chip timed the burn by is where it lands | Working the sky point out again at the burn: it would differ from the readout by however far the comet moved since |
| The burn spends what the steer takes, by the rocket equation; leaving orbit costs nothing more; leftover fuel is not delivered | the design's "fuel left at Entry steers it"; "every mole burned is a mole the planet never gets" | A deorbit Δv of its own: no figure in the design to derive it from. Delivering the leftover premix: the comet's gas is what was cut |
| A steer toward a target past the disc is charged for the whole steer, though the landing stops at the edge | the burn burnt toward the target; the disc is the landing's rule, not the burn's | Charging only to the edge: the burn would know where the landing rule will stop it |
| Untracked is a target that is not a number; a bay nobody has set aims at the world's origin, 0, 0 | 4, the payload drop's own default target; a chip clears a target with NaN | Remembering whether a chip ever wrote the target: the game neither saves nor sends it, so another state to keep and send |
| An untracked disc is centred on the pad nearest the world's origin | the same pad on every machine; 3, it stays near a pad | The rocket's own pad: the game keeps none for a rocket in space |
| One comet comes down at a time, until its show has ended | the impact event is one at a time: a second would end the first's show and its wave | Several events at once: a director of many, for no goal |
| A shorter sky list waits for the game tick's main-thread moment, a postfix on `GlobalAtmosphereLiquid.UpdateLiquid`, refused unless the tick's own code still orders it before the logic tick | closes stage 5's window: no tracker indexes past a shorter list | A lock: the game's readers take none. Never shortening (a dead body left in the list): the Celestial Scanner draws every body, through the ground |
| The fall is `EntryWindowSeconds`, and the show starts 15 s before its end, as the console comet's does; for the first 35 s the comet is in neither the sky nor a show | 4, 5: the console comet's show unchanged | A show as long as the fall: the show's timeline is built around its 15 s approach |
| The gas is delivered by the fall, at the end of it, not by the show | the gas is in exactly when the comet is gone, whatever a save or a late-joining show does | The show's delivery: dropped at a save during the show, and skipped by a show that starts late |
| A fall survives a save and lands at the same clock time; its event is made again | the comet is a real object until it lands; LU's "no rescue": a comet brought down comes down | Dropping it, as a save drops a console comet's event: the gas would be lost |
| Deorbit is not put back after a load | the bay's target it aims by is not kept by the game | Putting it back: it would fire at the world's origin before a chip set the target again |
| Each machine warns its own player on the console, as a chat message is printed | "every player, their own distance"; 6, the game's own message route | The game's alert window: it blocks the screen. One chat message from the host: one text, so no player's own distance |
| A mineral comet's size is the moles of air it takes, its air read at the impact | the wave and the zones go by moles; an ice comet of the same mass is the same size; the air it takes is the air there when it lands | Its ore mass: not a size the wave rule takes. The air at the burn: it can change in the 50 s |
| The air a mineral comet takes is every gas in the tank, not its liquids | the design's "air"; a sea is not blasted away | The whole tank: a sea would lose its water to a comet |
| A comet's id is never given again in the same session | the sky body's hash, the warnings and the landings are by id | The lowest free id: a comet made during a fall would share its id |
| `terraform comet stop` ends a rocket comet's show and not its fall | LU's "no rescue": it is a debug verb for the show | Calling the fall off too: a comet brought down could be taken back |
| The impact comes in along the comet's bearing from the pad, at the console comet's 24 degrees | it comes from the side of the sky it was in | A random side: unrelated to where the comet was |
| The falls ride the comet list (layout 4), sent at once and with the planet sync, and only what a player's game shows and warns with: the comet, its kind, size, impact and fall on the clock | 5, one list for every comet; a player who joins mid-fall is warned too | A message of their own: a second route to keep in step, and none for a player who joins later |
| The impact's height is read from the voxels as the console comet's is; with none to read, the launch pad's height | 4, the console comet's own ground rule | The host's own height: a dedicated server has none |

### Stage 7, as built (0.22.0)

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| **The fireball's heat reaches as far as the fireball is drawn**: its yield's largest radius, 54.9 m x (2W)^0.4, times `FireballHeatFactor` (1). 249 m at 1e5 mol, 625 m at 1e6, 1,570 m at 1e7, 3,943 m at 1e8, 9,906 m at 1e9 | LU's standing intent that what is seen and what is done agree | Stage 2's 2.24 x r0 (where the wave falls to 2,000 kPa): the drawn fireball is 1.3 (1e5, 249 against 193 m) to 2.4 (1e9, 9,906 against 4,166 m) times it, so a player in drawn fire took no heat. Drawing the fireball at that zone and keeping the law for its timing: a 2 Mt fireball drawn 898 m across where Glasstone and Dolan give 1,570 m |
| The setting is a new key, `FireballHeatFactor`, a multiple of the drawn fireball; `FireballRadiusFactor` is gone | a world's file that recorded 2.24 cannot be read as a multiple of a different radius | The old key with a new meaning: an older world would burn out to 2.24 times its fireball. A world's file with only the old key takes the config's value for the new one (`SIDECAR.md`) |
| Ground zero and the falling rocks stay at their wave thresholds, 10,000 and 200 kPa | 4, the game's own limits; nothing drawn contradicts them | Following the drawing there too: the show throws its rocks to exactly the falling rocks' edge, and ground zero is inside the drawn fireball at every size above 2,300 mol, so neither disagrees with what is drawn |
| **The burn is the game's lava rate, 25 a second, for the fireball's growth and thermal pulse (10 t_max)**, the same all through the fireball: 41 at 1e5, 112 at 1e6, 308 at 1e7, 370 for the largest rocket comet, 847 at 1e8, 2,333 at 1e9 | 4, the game's one heat damage by place; one number per comet, so it can be judged | The thermal pulse's power-weighted length, 2.22 t_max: 25 at 1e6, a 219 kt fireball barely scorching a window. The drawn glow, heat times time until it fades (`CometLook.BallHeat`): 268 at 1e6 and 561 at 1e7, everything of the game's usual health gone, no different from ground zero. Falling off with distance by the drawn ball's foot on the ground: the ball rises with the cloud from the first second, so its foot reaches only 0.89 R (1e5) to 0.23 R (1e9), a rule of the drawing's own and not the law's (Open, below) |
| The burn and the rocks only reach what faces the outside, by the wave's own test, and players outdoors | the rooms around a structure shield it, as they do from the wave | Every structure: a window deep inside a base would burn through the walls around it |
| The wave still acts in the fireball and the falling rocks, after the burn | a window in the fireball breaks as one just outside it does | The heat in place of the wave: a window 300 m from a 1e6 comet would be scorched and stand while one at 1.2 km breaks |
| Ground zero removes a structure by the game's own removal of one its damage destroys, whatever its limit, indoors or out | "every structure destroyed whatever its limit" | The wave's break: a structure with a broken model would stand as a wreck at the impact, and only those facing the outside would go |
| A player at ground zero is given their whole health as Burn | the game's own death by damage, synced as any death | Setting them dead directly: skips the damage route the game shows and logs |
| **Rocks land on places, not at random**: the ground in 2 m squares, a square with a structure facing the outside or a player outdoors a place; each place by its chance, nearest first, until `MaxDamagingRocks` | the cost rule (only where something is, at most the cap); a big comet's rocks fall most where the fireball ends | Landing the show's 78 drawn rocks at random: over a 1e6 comet's falling rocks (4.2 km^2) a given square is hit about once in 13,000 comets, so damaging rocks would almost never happen. Every place hit: no thinning with distance, and the cap taken by whatever the pass met first |
| The chance is 1 at the inner edge and falls as the inverse cube of the distance, an ejecta blanket's thinning (McGetchin, Settle and Head 1973): 6.8 % at the outer edge for 1e5, 10.7 % for 1e6, 43 % for 1e9 | a falling rock's density from crater ejecta, cheap | A flat chance: as many rocks at the outer edge as by the fireball |
| A rock is the game's suit-burst explosion, `Explosion.Explode(200, position, 2.3)`, made of its own pieces, landing on the place's structure or player: that one takes the whole 200 Brute wherever its colliders are, each other thing within 1 m the force falling to nothing at 2.3 m, each thing once | the cost rule's 3 m or less; the game's own smallest explosion that damages anything; a rock that lands on something damages it | A grenade (1,600 at 4.3 m): past the cost rule. A circuit housing's (50 at 1 m): it damages nothing, since the game damages only inside the whole metres below the radius. `Explosion.Explode` itself (0.22.0): it finds things by their colliders inside a 1 m sphere, so a hollow structure (a frame's beams are 1.22 m from its middle at their nearest) took nothing, as on bt, and a thing with many colliders took 200 for each |
| A rock comes down when a 45 degree throw that lands there would, `sqrt(2 d / g)` under the world's gravity, never before the wave; on a world with no gravity 30 s after the wave | ballistics, as the show throws them; 18 to 27 s on Mars for a 1e6 comet, inside the drawn rain's 4 to 35 s | All at the wave: rocks landing before they could have flown there |
| **The console comet's safe distance keeps section 2's table and is never inside 1.25 times the larger of the drawn fireball and ground zero**: from 1.97e7 mol up the fireball sets it, 3,276 m at 3.6e7, 4,929 m at 1e8, 12,382 m at 1e9 | the viewer outside what is drawn burning and what is destroyed: the drawn fire reaches 0.997 R (`CometLook.DrawnFireballShare`; 1.18 R with the 0.22 fireball's boils), and 1.25 stands past it | Section 2's table alone: from 3.7e7 mol the drawn fireball covered the nearest allowed point (1e8's 3.9 km against 2.75 km, 1e9's 9.9 km against 3 km). The fireball alone, with no floor: a 1e5 comet would land 311 m off and its wave there, 770 kPa, break every window, wall and hatch |
| The peak at the safe distance falls from 1e8 up: 306 kPa at 1e8 (windows and composite walls break; shutters at 350 hold), 225 kPa at 1e9 (windows only), where section 3 had 982 and 3,830 kPa | follows from the row above; reinforced windows still hold at every size | Keeping the old peaks: would need the comet nearer than its own fireball |
| The landing disc on planets above Standard follows the new safe distance through its own rule: Standard and Short unchanged (5,100 m), Long 8,852 m (was 5,450), a full-size planet 15,406 m (was 5,750) | the disc's derivation, a tracked landing reaching a safe distance | Leaving the disc on the old safe distance: on Long the biggest comet (76M mol, fireball 3.5 km) could not be brought down outside its own drawn fireball while in sight. Cost: on Long a blind burn lands near the pad less often (Open) |
| **Loudness is the wave's peak where the listener is**, to the 0.6 against the 50 kPa that throws a player (Stevens' power law, half as loud for every 10 dB less), never under 0.1; at the console safe distance 0.26 (1e4), 0.55 (1e5), full from 1e6 | the sound follows the wave a listener feels, from the yield and the distance | The 0.16 log scale, 0.45 + 0.2 x scale: a comet heard the same 2 km and 20 km off. The yield alone at a fixed distance: a rocket comet across the map as loud as one at the pad |
| **The darker sky's depth is 0.55 (1 - e^(-tau)), tau as the yield to the 1/2** (the dust over the cap's area, the cap growing as W^(1/4)), 0.15 at 1e5: 0.053 at 1e4, 0.349 at 1e6, 0.527 at 1e7, 0.55 from 1e8 | the sky follows the yield as the rest of the show does | The 0.16 log scale: 0.25 at 1e6 and 0.35 at 1e7, and a 1e4 comet as dark as a 1e5 one |
| The storm loop after the sound passes follows the loudness alone | one rule for every sound | The 0.16 log scale on top of the loudness |

### Stage 8, as built (0.22.1)

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| The harness has its own dedicated server and its own client, copied into `G:\TRStage8`, each with its own data folder by StationeersLaunchPad's `SavePathOverride` | bt's other servers, its own game and its real saves are never touched | LiveCheck's `-TestServer`: it refuses whenever bt's servers run, stops its server the moment a client starts, and forces two other mods and a password |
| One driver plugin for both ends, its role from the environment, the two ends trading what they saw through small files in the run's folder | the mod's own networking is what is proved, so the harness adds none: it never touches `Mod.Networking` | A driver message of its own over LaunchPadBooster: a second path between the games beside the one under test |
| Values are compared at a clock one end names: the server writes what it has at its clock, the client works its own out at that same clock by the mod's rules | the same, to the last bits, on every machine, whatever the frames and the network delay | Comparing what each shows in its own frame: never the same moment, so only a tolerance as wide as a frame's motion |
| The client joins with the game's own `join` command 1.25 s after the game's data has loaded | the way StationeersLaunchPad's own auto-join does it; the game's `-join` launch argument runs before the main menu exists | `-join` on the command line |
| The console comet is called by the client with the game's `serverrun`, and a joined player's command is aimed from that player (`CometInvoker`) | "where you are looking" for a player on a dedicated server | The first player online only: on a server with several players the comet would come down by whoever joined first |
| In phase load the server is held paused until the client has joined again | the fall lands with the client there, at the clock it was saved to land at | Letting it run: 42 s of the fall left, less than a client takes to load |
| `MaxDamagingRocks` is 0 for the run | the suit damage judged is the wave's alone | Leaving rocks on: a rock may land on the player, whose damage then cannot be told from the wave's |
| Once the player is in, the server adds 1,000 mol of carbon dioxide to its planet, and the client must read that new state with the planet sync, besides several states over two sync windows after the join | a change is seen to arrive: a new world's planet does not move from one sync to the next, so states that are all the same say nothing about which were sent after the join (bt's first run read one, at the join) | Comparing states only: in a quiet world every one is the same |
| The client moves its own player as `Human.ForceSetPosition` moves one on the host (the rigidbody as well as the transform), turns it through the camera controller as the game's scripted spawns do, and waits until the server has the body there and turned that way before anything is judged by where it stands | the push, the suit damage and the console comet's aim are judged where the player really is, on both machines | Setting the transform alone, as the game's `teleport` command does: the owner's rigidbody is interpolated and puts the transform back, so neither game moved the body (bt's second run) |
| Every launch's `modconfig.xml` holds only the core and the two mods, written again before it, with LaunchPad's `RetainWorkshopMods` off, and each launch judges at its start that exactly those two loaded from its own folder | the game's own mod menu adds every Steam Workshop item to `modconfig.xml`, enabled, so bt's second client launch loaded 47 Workshop mods, the published Terraforming Reloaded beside ours | Trusting the folder's mod list to stay as written: the game rewrites it |
| A joined player leaves the landing capsule they arrive in the game's way (`Human.ExitAnything`) before the driver moves them; the server opens and unlocks a capsule still locked a minute later, as the end of a landing does | the player stands outdoors where the run says, on both machines | Moving a seated body: the seat holds it, so neither game moved it (bt's third run) |
| Every client launch starts from the first launch's StationeersLaunchPad state: the mod pack the first launch made is removed and `ModProfile` cleared | bt's second client launch stopped on the splash, its log ending where SLP waits for its countdown, which a pack question stops with nothing logged | Leaving SLP's state: each later launch depends on what the one before left |
| The comet's route is charted by its parent nodes' chart points, the game's own charting, before the client opens the rocket map | a player sees a site only once it is charted, and the rocket map draws only charted nodes and the sites under them; a new world has only Entry charted (bt's first run: Mars, its orbit and one uncharted node) | Opening the map on the rocket's own avionics: which nodes it draws does not depend on the rocket, and the driver's rocket, made from parts, has no avionics a motherboard can link to |

## Proof as it is built

LU, 2026-10-21: prove each mechanic works as it is built, and that it still works once joined to the rest.

Each piece is done only when all three hold:

1. **The rule is checked on its own.** Every rule that decides an outcome (the sky rule, the reach, the travel
   arithmetic, the zones, the losses) is a pure function with a self-check that runs at load and in
   `tools/PatchCheck`, with mutants that must fail, as `CometRules` and `FireRule` are checked today.
2. **It works in the game.** A headless run on bt drives it end to end and prints the line that proves it, read
   back from the log. A rendered run on bt shoots it where it is visual.
3. **It survives integration.** After each piece, the earlier pieces' runs are run again on the same build, and
   the standing TR regression (`run.ps1`, `-SaveLoad`, `-Reset`, one `-Model`) still passes. Save and load in
   the middle of every stage is part of each run.

Build order, each stage proven before the next starts:

| Stage | Piece | Proof in the game |
|---|---|---|
| 1 | the two show bugs: impact height and the curved distant ground | rig shot: the impact sits on the ground the player sees |
| 2 | the config section, and the pure rules | PatchCheck with mutants |
| 3 | the comet as a map object, flying by the rocket rule, saved and loaded | a comet with set mass, thrust and fuel reaches Entry in the calculated time, and one short of fuel stops where calculated |
| 4 | Cut, Rig, Fuel, Burn and Launch actions | the comet's moles, mass and fuel after each action match the rules |
| 5 | the sky body, the telescope, the Map motherboard icons | the telescope locks on and reads the calculated values; the icon sits where the sky rule says |
| 6 | the deorbit and the landing | landings land where the rule says, with and without reserve, and an untracked burn lands in the disc |
| 7 | the impact zones | structures at measured distances end as the table says |
| 8 | multiplayer | a dedicated server and a rendered client on bt see the same comet, icon and impact |

**Status (2026-10-21, 0.22.4): all eight stages proven on bt, each with its earlier stages run again on the
same build.**

| Stage | Proved by |
|---|---|
| 1 | CometShot: every frame after impact `height PASS` and `on the drawn ground PASS` |
| 2 | the per-world file carries the `Celestial` block; the rules' self-check at load and PatchCheck's mutants |
| 3 | `-CometFlight`: arrival within 0.02 s of the rule, a stranded comet where the rule puts it, a save in flight resumed, every node found again after a load |
| 4 | `-CometActions`: Cut, Rig, Burn, Fuel and Launch against the rule tick by tick, across a save, and the save loaded without the mod |
| 5 | `-CometSky` on Mars2 and Vulcan2: the frame against the game's Sun, the aim, the telescope locked within 0.07 degrees reading the rule's orbit, relock after a load, a storm blanking the orbit readings, the save loaded without the mod |
| 6 | `-CometLand`: a tracked comet 0 m from its target, one past its reach at its reach along the line, an untracked one inside the disc, gas and a mineral comet's removal per gas to the rule, a fall across a save |
| 7 | `-CometZones`: 54 structures against the table on a console and a rocket comet, falling rocks, one pass, every structure kept across a load |
| 8 | Stage 8 (`tools/Stage8`): 59 judged lines on a dedicated server and a rendered client, `Stage8 OK` |

The standing regression (`run.ps1`, `-SaveLoad`, `-Reset`, `-Sidecar`, `-Model -World Venus -SetAir`) passed on
the same build.

**0.23.0, ground fire control:** proof (1) holds: `FireControl.Check` at load and in `tools/PatchCheck` with eleven
wrong rules it must catch (a dish that ignores its pointing, a link below the horizon, a burn's Δv over the mass it
started with, full-throttle fuel at any throttle, a sideways push counted toward coming down, a lead falling in a
straight line, a longer burn landing further ahead, a push to the right landing to the left, no turn of the ground
under the fall, the Δv still needed worked for a straight-back push, and a burn past its fuel), and the game's own
dish multiplier, called from the installed game, is the rule's every quarter degree. Proof (2), `run.ps1
-CometFireControl`, is written and not yet run, nor are the comet runs it changed (`-CometSky`, `-CometLand`,
`-CometZones`, `-CometDebug`, Stage 8); they are for bt.

**0.24.0, landing on and off the map:** proof (1) holds: `FireControl.Check` and `CometRules.Check` at load and in
`tools/PatchCheck` with their wrong rules (*Landing on and off the map*, "Proof (0.24.0)"), and the save's check with
a committed burn, an uncommitted one and a 0.23 one. Proof (2) is written for every comet run whose landing changed
and is not yet run; it is for bt.

Stage 8 is the multiplayer proof, `tools/Stage8` (0.22.1), written, not yet run: a dedicated server and a rendered
client of their own on bt, judged line by line (`tools/Stage8/README.md`). Building it confirmed, from the code,
that a console comet on a dedicated server was aimed from the scene's main camera, which a batch-mode scene keeps
and never draws; 0.22.1 aims it from the player who ran it, else the first player online (`CometViewpoint`,
checked at load and by `tools/PatchCheck` with five wrong rules, `COMET.md` section 2). The run also covers what no
headless run can: stage 3's map icon, stage 5's Map motherboard icons and sky body on a client, stage 6's warning
on a player's own console, and stage 7's push and suit damage on a player.

Stage 7 is in 0.22.0, proof (1) and (2) written, (2) not yet run: `CometZones` (the zones, the heat zone at the drawn
fireball, the burn, the rocks' chance, cap, order and time) is checked at load, chained into the comet rules'
verdict, and by `tools/PatchCheck`, which hands it ten wrong rules it must catch (the heat at stage 2's 2.24 r0, the
zones judged outermost first, a burn that fades toward the edge, one for the pulse's peak alone, one past the
fireball's edge, rocks past the cap, rocks past the falling rocks, a flat chance, the farthest first, rocks before
the wave), and `CometRules` (the safe distance outside 1.25 times the drawn fireball and ground zero, the loudness,
the sky's depth) four more (the 0.16 safe distance, the bare fireball with no margin, a loudness that ignores the
listener, the 0.16 sky). `tools/LiveCheck/run.ps1 -CometZones` is the in-game proof (`VERIFICATION.md`), for bt: a
console comet and an untracked rocket comet, each landing by a line of real structures, every one's end state
judged, the pass judged against the world's structure count, and every state read back after a save and a load.
Players at ground zero, in the fireball and under the rocks need a run with players, stage 8.

Stage 6 is in 0.21.0, proof (1) and (2) written, (2) not yet run: `CelestialRules.SteerFuelMoles`, `Descend`,
`ArrivingGas` and `MineralRemoval` are checked at load and by `tools/PatchCheck`, which hands the check seven more
wrong rules it must catch (a burn that spends the whole reserve whatever it steers, one worked as thrust over the
full mass, an untracked burn steered toward the pad, a steer charged only up to the disc's edge, an ice comet
whose gas arrives whole, a mineral comet that takes all its air from one gas, and one that takes the same moles
of every gas); `CometSkyBodies.SafePointOrder` is fed the game tick's own calls from Mono.Cecil, and four wrong
orders it must refuse; the warning has its own check; the save's check carries two falls through a save and a
load to the same clock time. `tools/LiveCheck/run.ps1 -CometLand` is the in-game proof (`VERIFICATION.md`), for
bt. What a player reads on their own console needs a run with players, stage 8.

Stage 5 is in 0.20.0, proof (1) and (2) written, (2) not yet run: `CometSkyRules` (Unity's rotations worked
in doubles, the day's angle, the scene rotation, a body seen from the planet, a round orbit's place, the
orbit's pole from the planet's axis, bearings, the telescope's angles and the time to the comet's next
highest) is checked at load, where the sky body is refused without it, and by `tools/PatchCheck`, which hands
the check thirteen wrong rules it must catch (the scene rotation in the wrong order, the latitude flipped, the
longitude left out, a body seen from itself, a day of one degree of orbit, a backward turn counted forward,
the node in degrees, the tilt from the frame instead of the equator, a bearing from east, a height along north,
the telescope tipped up by the height, the next pass as the comet rising, and the anomaly's ratio upside down)
and binds the three parts to their targets. `tools/LiveCheck/run.ps1 -CometSky` is the in-game proof
(`VERIFICATION.md`), for bt; it holds the game's own Sun to the rule's frame. The glow and the Map
motherboard's drawing need a rendered run.

Stage 4 is in 0.19.0, proof (1) and (2) written, (2) not yet run: `CelestialRules.CutAdds`, `FlightKg`,
`PremixTransfer`, `BurnWanted`, `AfterBurn`, `FuelNeeded` and `DiscRadiusAt`, and the defaults of
`CometMassScale`, `MineralKgPerUnit` and `FuelLitresPerSecond`, are checked at load and by `tools/PatchCheck`,
which hands the check nine more wrong rules it must catch (a Cut past the cap, a Cut that ignores the head, K's
gas weighing, fuel that moves what is not premix, fuel moved one to one, fuel that ignores the stores' volume,
a Burn that takes nothing from the comet, fuel needed without its own weight, and a disc that ignores the
planet's size), and binds the actions' patches to their targets. `tools/LiveCheck/run.ps1 -CometActions` is the
in-game proof (`VERIFICATION.md`), for bt.

Stage 3 is in 0.18.0, proof (1) and (2) written, (2) not yet run: `CelestialRules.PositionAt`,
`DeltaVAfter` and `SizeMultiplier` are checked at load and by `tools/PatchCheck`, which also hands the check
six more wrong rules it must catch (a flight whose mass does not fall, one that gains speed once its fuel is
gone, progress counted over the whole route rather than the hop, a comet that runs dry and is still put at
the end, a size multiplier that ignores the planet's size, and one that falls under 1); PatchCheck binds the
save, the icon and the guard to their targets. `tools/LiveCheck/run.ps1 -CometFlight` is the in-game proof
(`VERIFICATION.md`), for bt. The map icon cannot be checked headless, where the map is never drawn; it needs
a rendered run.

Stage 2 is in 0.17.0: `src/Comets/CelestialTuning.cs` (the settings) and `src/Comets/CelestialRules.cs` (the
rules), checked at load (the log says so) and by `tools/PatchCheck`, which also hands the check nineteen wrong
rules it must catch and reads the game's own molar masses and burn ratio under the worked examples.

## Staging a situation in a game

Debug verbs (0.22.5), host only, for setting up each comet situation by hand in a creative game and checking it
by eye, without discovering sites, flying rockets out or waiting out a flight. Each does what the game, or the
comet rule, does at the end of the slow part it skips:

| Verb | What it does | What it stands for |
|---|---|---|
| `terraform comet discover [ice\|mineral]` | a new site of that kind (either when left out), at the node nearest orbit that can still discover one, and the way to that node charted; prints the site's number and name | a Discover scan completing: the node's discovery points back to 0 and the game's own `SpaceMapNode.CreateSite`, its random pick narrowed to sites of that kind; charting as Chart scans chart, by the parent's chart points |
| `terraform comet rocket` | every rocket by number: its name, where it is, what it is doing, its miners and drill heads, its payload bays and what is in them, its fuel tanks and the premix in each | |
| `terraform comet rocket <n> <site>\|entry` | a rocket already in space ends its trip at that site (a number or name from `terraform comet make`) or at Entry, now | the game's own trip: its destination (`Rocket.ChangeTarget`), then hop by hop the game's `rocket instantmove` and its own travel step, which at the end runs the game's arrival (the rocket log's line, idle, the avionics' auto shut-off) and clears the trip. Refused for a rocket on its pad, climbing, landing or crewed |
| `terraform comet rocket <n> [<site>\|entry] fill` | tops up the rocket's fuel tanks with 2:1 methane and oxygen, empty ones too; on the pad as well | the game's own `rocket refuel` figure, 30 MPa counted at 215 K, of the premix the Fuel action takes |
| `terraform comet arrive <id>` | a comet in flight reaches Entry now, with the fuel the rule leaves it, and parks in the sky | its flight moved to the end the rule gives it, as if it had set off that long ago; every machine settles it as it settles any flight. A comet the rule runs dry is refused, with where it runs out |
| `terraform comet arrive <id> strand` | a comet that runs dry stops now where its fuel would run out, for good | the same, to where the rule strands it |
| `terraform comet down <id> [<throw m/s> [<bearing>]]` | a parked comet that is up in the sky is committed now, laid on the map from the world's origin, and thrown that fast on that compass bearing; by default not thrown, so it lands at the point under it | a dish's burn ending now (*Landing on and off the map*): the fuel the rocket rule says committing it and the throw cost is spent, and it lands where the rule puts that burn. Refused below the horizon, for fuel that cannot give it, a comet burning, or another coming down |

What every situation starts from, in a creative world:

| Step | Do |
|---|---|
| 0 | `terraform set CometsEnabled true`: comets are experimental and off until a world turns them on. |
| 1 | Build a rocket on a launch pad: an engine mount with a Pumped Gas engine, avionics, a battery and a gas fuel tank, plus the parts the situation below asks for. |
| 2 | `terraform comet discover ice` (and `terraform comet discover mineral` for a mineral comet). Note the site number it prints. |
| 3 | `terraform comet rocket` for the rocket's number, then `terraform comet rocket <n> fill`. |
| 4 | Launch it to Entry with the game's own controls. The climb runs at the game's own speed; the verb only ends trips in space. |
| 5 | `terraform comet rocket <n> <site>` puts it at the site, or `entry` back at Entry. `terraform comet list` shows every comet. |

### Map flight

| Step | Do |
|---|---|
| Build | nothing more |
| Make and send | `terraform comet make <site> 100000 Water engines=2 fuel=40000`, then `terraform comet send <id>`; `make` says first whether that fuel reaches orbit |
| Check | the comet's icon moves on the rocket map; `terraform comet list` shows its hop, its fuel and when it reaches orbit |
| Skip the wait | `terraform comet arrive <id>` |
| Running dry | `terraform comet make <site> 1000000 Water engines=1 fuel=5000`, send it; `terraform comet arrive <id>` refuses and says where it runs out; `terraform comet arrive <id> strand` leaves it there |

### Parked in the sky

| Step | Do |
|---|---|
| Build | nothing more; a Celestial Scanner to see it marked through the ground |
| Commands | make and send as above, then `terraform comet arrive <id>` |
| Check | the comet's glow and tail cross the sky once every `OrbitSeconds` (372 s); `terraform comet list` says it is in orbit |

### Tracking: Ground Telescope and Map motherboard

| Step | Do |
|---|---|
| Build | a Ground Telescope built facing north, with a chip or logic writers for its Horizontal and Vertical; a computer with a Map motherboard, its trackables switch on; a Small Satellite Dish built facing north, powered, its Setting at 200 W (a Medium or Large dish holds the link from further off, for more power), with logic writers for its Horizontal and Vertical |
| Commands | a comet parked as above |
| Check | while the comet is up, the telescope reads its bearing as Orientation and its angle down from straight up as SolarAngle, to 5°; with Horizontal and Vertical set to those it locks on, and copied again every tick it stays locked as the comet moves; within 2° it reads its orbit. The Small dish with Horizontal at Orientation plus 180 and Vertical at SolarAngle reads Ratio about 1, closer pointing more, and the comet's CelestialHash once it is 1 or more; its TargetX and TargetZ read the point under the comet, and the Map motherboard shows that point (icy blue), which slides as it passes |

### Cut

| Step | Do |
|---|---|
| Build | a Rocket Miner with a drill head (an Ice drill head cuts ice best) |
| Commands | `terraform comet rocket <n> <ice site>`, then the Cut button on the rocket map screen |
| Check | each drill cycle grows the site's comet (`terraform comet list`, the location panel's comet line); a mineral site makes a mineral comet |

### Rig

| Step | Do |
|---|---|
| Build | a Large payload bay holding a Payload Delivery Container with Pumped Gas engine kits |
| Commands | a comet waiting at the site, by Cut or by `terraform comet make <site> 100000 Water engines=0 fuel=0`; `terraform comet rocket <n> <site>`; the game's Deploy |
| Check | when the deploy finishes, each kit is an engine on the comet and the kits are gone; the container stays |

### Fuel

| Step | Do |
|---|---|
| Build | gas fuel tanks; `terraform comet rocket <n> fill` fills them |
| Commands | a comet waiting at the site; `terraform comet rocket <n> <site>`; the Fuel button, and stop it when you like |
| Check | the comet's fuel grows by what pairs two to one in 200 L of the rocket's stores a second; nitrogen or a methane excess stays behind |

### Burn

| Step | Do |
|---|---|
| Build | a Rocket Miner with a drill head |
| Commands | `terraform comet make <site> 6000 Methane:2 Oxygen:1 engines=0 fuel=0` (no Mars site holds both, so a debug comet); `terraform comet rocket <n> <site>`; the Burn button |
| Check | each drill cycle turns the comet's methane and oxygen into its fuel, two to one; the site is not touched |

### Launch

| Step | Do |
|---|---|
| Build | nothing more |
| Commands | a comet with engines and fuel waiting at the site (Rig and Fuel, or `terraform comet make <site> 100000 Water engines=2 fuel=40000`); `terraform comet rocket <n> <site>`; the Launch button; `terraform comet arrive <id>` to skip the flight |
| Check | the rocket goes back to idle; the comet flies to Entry, or runs dry where `make` said |

### Bringing it down: a dish's burn

| Step | Do |
|---|---|
| Build | as for tracking, with a chip or logic writers for the dish's Throttle and Orientation, and a power supply for the dish's whole Setting while it burns (200 W for the Small dish) |
| Commands | a comet parked at Entry and well up in the sky; the dish following it (Ratio 1 or more), from the telescope's Orientation and SolarAngle or its own Ratio; Throttle 100 and Orientation the compass bearing straight back along the way the dish's TargetX and TargetZ slide; once Progress reads 1, Orientation the bearing to throw it on; then Throttle 0 when TargetX and TargetZ reach the target |
| Check | Progress rises, Fuel falls; until it reads 1 the dish's TargetX and TargetZ and the Map motherboard's icon say where it will start down; from then on where it lands if the burn ends now, 50 m further for every m/s thrown; at Throttle 0 every player is warned and it lands there 50 s later. Throttle 0 before Progress 1 leaves it parked with less fuel; turning the dish away ends the burn as Throttle 0 does |
| Skip it | `terraform comet down <id>` (it lands at the point under it, from the world's origin), or `terraform comet down <id> <throw> <bearing>` to throw it |

### Impact zones

| Step | Do |
|---|---|
| Build | structures out from where the comet will land: in ground zero, in the fireball, in the falling rocks, out in the wave (the radii for its size are in *Near the impact*) |
| Commands | bring a rocket comet down as above, thrown to land beside them (from the point under it to them: the throw is the distance over 50 s, on the bearing toward them); `terraform set MaxDamagingRocks <n>` sets the cap on rocks that hit |
| Check | what stands, breaks, burns or is hit by a rock against *Near the impact*'s table; the log's `[TR comet] event N impact at ...` line says what the pass found |

### The console comet

| Step | Do |
|---|---|
| Build | nothing |
| Commands | `terraform comet 1000000 CarbonDioxide` where you look, `turn=<deg>` and `range=<m>` to move it, `K=<kelvin>` for its gas's temperature, `preview` to see it without its gas; `terraform comet stop` ends a show |
| Check | the show, the wave and the gas (`terraform status`); it never comes down nearer a structure or player than is safe for its size (the falling rocks' reach), so it cannot stand in for the impact zones close in, and no further than its fireball is seen unless it must (the reply says so); a preview with `range=` lands there |

### Staging verbs, as built (0.22.5)

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| `discover` makes the site by the game's own call at the end of a discovery (`CreateSite`, the node's points back to 0), with the random pick narrowed to sites of the kind asked | the game's own site, sent to every player and saved with the map; every one of a node's nine site slots goes to a site of the kind wanted | Setting the node's points to its difficulty and trying again until the kind comes up: every miss stays on the map and takes one of the node's nine slots |
| The node is the nearest to orbit, by the game's route, that has a template of the kind and a free slot; the way to it is charted as Chart scans chart it | a rocket can scan only at a charted node, and a new world has only Entry charted | Only nodes already charted: the verb would refuse in a new world, the game it is for |
| A trip is ended by the game's own destination and travel step, hop by hop as `rocket instantmove` ends one | the arrival's every effect is the game's: the rocket log's line, idle, the avionics' auto shut-off, the trip cleared, every field flagged to every player, the node in the save | `SetCurrentNode` alone: the destination, the transit and the mode stay as they were, with no arrival in the rocket log |
| Only a rocket in space, not one crewed | a rocket's parts stand on its pad until it flies; the game sends a crewed rocket only to a launch pad | Moving a rocket off its pad: its structures would stay on the pad, or be moved by a path the game never takes |
| `fill` is the game's own refuel figure, 30 MPa counted at 215 K, of exact 2:1 premix, into every fuel tank, empty ones too | the Fuel stage staged with what Fuel takes; the game's own figure | The game's `rocket refuel`: it skips an empty tank and any store holding anything but methane and oxygen, and splits 0.666 to 0.334 |
| `arrive` moves the flight's start back by the whole flight, and lets the frame's settling park it | one way a flight ends, the rule's, the same on every machine and in the save | Writing the comet as parked: a second way for a flight to end, with its fuel and its start for clients and saves to be told separately |
| A comet that runs dry is never brought to Entry; `strand` stops it where it runs out | LU's "no rescue if it runs dry" | Parking it anyway: a debug verb that makes a plan work that the rule says fails |
| Rockets are numbered by the game's id | the numbers hold while no rocket is built or lost; a rocket's name has spaces | By name: the console splits arguments at spaces |
| `down` (0.23.0) is a burn ending now, its Δv given backward and to the right, at full throttle from the fuel the comet has, from the pad nearest the world's origin; from 0.24.0 a burn committing the comet straight back from the world's origin and throwing it at a speed on a bearing (*Landing on and off the map*, decisions) | it lands through the same landing a dish's burn ends in, by the same rule | A burn of that much from a dish: the verb is for staging what follows the burn, and needs no dish |

`tools/LiveCheck/run.ps1 -CometDebug` is the in-game proof (`VERIFICATION.md`), for bt.

## Comets off

`CometsEnabled` (0.22.5), a world setting, off by default. Every comet feature asks one question,
`Gate.CometsEnabled()`: this world's switch and the mod live (`Gate.Enabled()`), field reads only; a joining
player's game asks the host's switch, which arrives with the host's planet (sync layout 8), and has comets off
until then whatever its own config says.

Off:

- **Nothing is offered.** The comet actions (Cut, Fuel, Burn, Launch) are not offered at any node, their
  buttons are hidden, and Deploy at a site is the game's own again (it does nothing there), so a Payload
  Delivery Container of engine kits stays as it is. A drill cycle a rocket was part way through makes nothing.
- **Nothing is shown.** No comet icon on the rocket map, no comet in the sky (it leaves at the game tick's
  main-thread moment, as a comet brought down does), so no telescope lock, no Map motherboard icons, and a
  Satellite dish has no Throttle, Orientation or comet readouts: a chip writing them errors, as on any device
  that does not take them.
- **Nothing is answered.** The console comet and every comet command say comets are experimental and off for this
  world, with the `terraform set CometsEnabled true` that turns them on.
- **Time stops for comets, and nothing is lost.** On the host, every flight, fall and burn on the clock is taken
  off it where it stands, exactly as a save takes one off, and the impact event in force is called off, as
  `terraform comet stop` calls one off. Saved while off, they are written as they stand; loaded while off they
  stay off the clock. When comets are on again each goes back on the clock from the second it stopped at, and a
  fall's impact event is made again, as after a load.
- **A rocket running a comet action goes idle**, the game's own idle, and its action is kept: saved with the
  world while off (the same comets entry, the game's own entry saying idle), and taken up again when comets are on,
  as after a load. A burn goes on, as after a load, once comets are on and its comet is back in the sky. From
  0.25.0 a rocket whose action the game's server tick reaches before the frame's stand-down is stood down the same
  way, from the action's own Evaluate (`CometActions.Evaluated`): until then the game closed the refused action and
  idled the rocket with its action lost (bt REPORT-035, `-CometDebug`).
- The comets entry of the save is written and read while off as when on, and a site a comet holds stays on the
  map, so turning comets off never costs a comet.

| Decision | Goal served | Alternative, and why it lost |
|---|---|---|
| Off stops a flight or a fall where it stands, by the same off-the-clock state a save leaves it in, and it goes on from there when comets are on | off means off: nothing of a comet happens while the player has said no; and nothing is lost | Letting a flight or fall run on by the clock while off: a comet the player cannot see would arrive, and one coming down would land and hit a base with comets off |
| A rocket in a comet action goes idle and takes it up again when comets are on | no rocket stuck in an action nothing runs, and none loses what it was doing | Leaving it in the mode: an action the node no longer offers, which the panel cannot show; dropping the action: the player sets it again by hand |
| A joining player's game has comets off until the host's switch arrives, its own config aside | everyone sees what the host's world decides | Its own config until the host's arrives: comets shown for a moment on a world that has them off |
| The console comet is behind the same switch | off means off, for the prototype too | Leaving it on: comets would still come down in a world that turned them off |

## Open

- Ground fire control (0.23.0) has been built in play but no burn has been run there: `CometLinkWatts` (180 W from
  0.25.0), `OrbitSpeed` (400 m/s) and `DeorbitDeltaV` (108.5 m/s) are LU's to revisit after play, as is whether a
  heavy comet, which needs engines in proportion to come down within a pass, asks too much of Rig.
- A dish's whole Setting drawn while it commands a burn is built and bound, but no run has had a dish on a cable
  network: the headless runs hold the dish powered with no cable, where the game asks no draw of it.
- The Medium Satellite Dish's boresight follows its animator; whether a dedicated server with no camera runs that
  animator, so a Medium dish holds a link there, is not known. The game's trading on a dedicated server suggests
  it does. The runs use the Large dish and, from 0.25.0 in `-CometFireControl`, the Small one, whose boresights are
  set directly.

- Burning the comet: no single ice site on Mars's map holds both methane and oxygen (volatiles come with
  carbon dioxide, oxygen with nitrogen), so a comet can feed its own engines only if Cut mixes two sites. The
  hydrazine site's ice burns alone in the game, but the rule here burns only methane with oxygen.
- The default planet size. K follows it now, so it no longer decides whether the third-of-a-planet rule holds.
- `CometMassScale` (0.39) and the disc following the planet's size were decided in stage 4 (above); both are
  LU's to revisit.
- What a mineral comet's impact leaves (a mound of ore) is still to come; its removal of air is built (stage 6).
- Between a comet's burn and its show, 35 s, nothing of it is seen; the warning says when it lands.
- A map icon of its own for a comet: it borrows an asteroid picture from the game's map icons.
- That a Ground Telescope built facing north looks north at Horizontal 0 and straight up at Vertical 0 is read
  from the code; how the dish sits in its model is prefab data. `-CometSky` aims one by the rule and must lock.
- The glow's size and brightness, and how it looks by day, are untuned: a rendered run on bt shoots it.
- Fuel and Δv left, and Δv still needed, are not read out on any device yet (*Readouts*).
- Whether a landing past Mars's 4 km of terrain looks right on the far curved ground.
- The drawn fireball rises with the cloud from the first second, so its foot on the ground reaches only 0.89 R
  (1e5) to 0.23 R (1e9) of the heat zone, which is its largest radius aloft. Holding the ball on the ground through
  its growth would make the foot reach R; a look change, LU's call.
- The bearing a dish takes is the warning's and the telescope's, north +z; the game's own helmet compass shows the
  player's facing plus 180 (`PlayerStateWindow`), so a player steering by the helmet's number reads 180 degrees off.
  LU's call whether chips and the docs should say so, or the bearing follow the helmet.
- Landing on and off the map (0.24.0) has not been played or run live: the commitment, the throw, the band, the
  console comet's new safe distance and sight, and the 0.23 save path are proven by the pure checks only until bt
  runs `-CometFireControl`, `-CometLand`, `-CometDebug`, `-CometZones`, `-CometSky` and Stage 8.
- How a landing out on the band looks (past the terrain the game draws no ground, and the terrain's own rim can hide
  a small comet's fireball from a base) is still for a rendered run.
- Where players can build: Vulcan and Mimas have no play bounds, so a base can stand right at the voxel edge, and
  Venus's file names Europa's region, so its bounds may not bind. A dish standing off the map lays the point under
  the comet from the nearest point on it.
- What the players' heat, kill and rocks look like from a player's seat: stage 8.
