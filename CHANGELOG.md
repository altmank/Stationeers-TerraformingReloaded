# Changelog

## 0.25.2 (prototype)

Nothing in a save, a config or a chip needs changing. In multiplayer the host and every player need the same
version, as with every update.

- **A Passive Vent (Passthrough) no longer stops your base on game 0.2.6437.** That game update changed a call the mod
  uses at this vent. With 0.25.1, one such vent made an error on every tick, and the devices after it, pipes,
  breathing, power and logic chips stood still, even with the mod switched off in its settings. This version needs
  game 0.2.6437 or newer; on an older game build stay on 0.25.1.
- **Saving over another station no longer costs you your air.** If you typed `save` with the name of another
  station, your world took over that station's settings, among them its pressure limit, which could throw away most
  of your air at the next load. Your world now keeps its own settings there. Two of them are switched off in that
  save, because the other station's older saves share the folder: the pressure limit, and the deleting of gas
  released in space. Set them again with `terraform set` if you want them. What the other station had is kept beside
  the save in `terraforming-reloaded.replaced.xml`. If the save fails, that station keeps its own settings.
- **A custom planet size you write into the settings file by hand counts.** It is used for your next new world. Before,
  it was put back to the old size without a word.
- **Everyone sees a slow comet hit.** With the fall set longer than 75 seconds (`EntryWindowSeconds`; 50 is the
  default), only the host saw and heard the impact, while things broke around the other players. The darker sky
  afterwards and `terraform comet stop` work again too.
- **Your only comet lands after you switch comets off and on.** Switched while it was falling, it hung in the air
  until another comet was made. It now falls on from where it stopped.
- For those who run the mod's own tests: the scripts need PowerShell 7 (`pwsh`), and the model tests also run
  without it.

## 0.25.1 (prototype)

- **A comet's wind gust stops when its show ends.** It used to blow on for good. The other sounds of a comet stop too
  when it is called off or when the next comet's show takes over, and a sound the game itself plays is left alone.
- **A second comet starts from a clean sky.** One that comes down while the last one's cloud still stands now starts
  from the game's own view distance and sky, and leaves them as it found them.

## 0.25.0 (prototype)

Nothing in a save, a config or a chip needs changing.

- **The Small Satellite Dish commands a comet.** A dish needs 180 W on a comet to hold its link (`CometLinkWatts`,
  6,000 W in 0.23 and 0.24). At its full 200 W the Small dish holds the link while it points within 5
  degrees of the comet, as close as a Ground Telescope has to point to see it, and it turns fast enough to follow a
  comet across a low pass, which the Medium dish does not. A bigger dish holds the link from further off, about 74
  degrees for a Medium dish at its full 7,500 W and from almost anywhere in the sky for a Large one, but it draws
  its whole setting from its cable network for as long as it runs the comet's engines: a 150 second burn takes
  30 kJ through a Small dish and 1.1 MJ through a Medium one at full power.
- **The Ground Telescope points you at a comet.** While a comet waiting in orbit is above the horizon, the
  telescope reads the comet's compass bearing as `Orientation` and its angle down from straight up as `SolarAngle`,
  each to the nearest 5 degrees. On a telescope built facing north, set its Horizontal and Vertical to those two and
  it finds the comet; keep copying them and it follows the comet across the sky. With several comets up it reads the
  one nearest where it is pointing. Both read NaN during a storm (when its orbit readings go blank too) and when no
  comet is up.
- **The dish reads out where the comet comes down,** as `TargetX` and `TargetZ`, the point the Map motherboard
  shows for its link: the point under the comet while the dish holds the link and nothing burns; during a burn,
  where the comet starts down if the burn goes on as ordered; once the comet is committed, where it lands if the
  burn ends now. Both read NaN when the dish holds no link. A chip can cut the burn when the landing reaches its
  target, without working the landing out itself.
- **Pointing a dish where the telescope looks:** a Satellite Dish built facing north points its beam south at
  Horizontal 0, the opposite way to a telescope built the same way, so set the dish's Horizontal to the comet's
  bearing plus 180. The Small dish's Vertical is the angle down from straight up, as the telescope's is; the Medium
  dish's matches it only at 0, 45 and 90 degrees.
- **Turning comets off for a world no longer sometimes loses a rocket's comet action.** A rocket running Cut, Burn,
  Fuel or Launch always goes idle with its action kept, and takes it up again when comets are turned back on.
  Before, a rocket that the game checked in the same moment as the switch could drop its action for good.

## 0.24.0 (prototype)

**Where a comet lands has changed, and so has what a dish's Orientation means. Chips written for 0.23 must be
changed.** Orientation is now a compass bearing, degrees from north (0 north, 90 east, 180 south, 270 west, the same
directions the comet warning names), where 0.23 read it as an angle from straight back along the comet's path. A
chip that writes Orientation 0 now pushes north. Nothing else in a save or a config needs changing: the setting
`DiscRadiusMetres` is gone and a world that recorded it ignores it, a burn saved part way through carries on with its
angle read as a bearing, and a comet saved while falling lands where it was going to.

- **A burn that only just brings a comet down drops it onto the ground under it.** Push the opposite way to the one
  the comet's point on the Map motherboard is sliding. Once the burn has slowed the comet enough (108.5 m/s, the
  dish reads Progress 1) the comet is committed: it will come down when the burn ends, whatever the burn does next.
  It starts down at the point under it at that moment, laid on the map from the dish that commands it: the dish
  itself when the comet is straight overhead, the edge of the map when it is on the horizon. Before, a short burn
  landed half an orbit ahead, mostly past the edge of the ground you can walk on.
- **Whatever the engines give after that throws it across the ground,** along the dish's bearing, 50 metres for
  every metre a second, on the map or into the empty band past its edge, out to 8,192 m from the middle of the map,
  where the game's own world ends. A comet thrown further comes down on that edge. Point the bearing at a target and
  cut the burn at the right moment to land it there; lower the throttle for the last of the throw to place it more
  precisely. A burn cut short, or a link lost, lands it short, on the same line.
- **A burn that does not slow the comet enough** leaves it in orbit with that fuel gone, as before. Pushing to one
  side before it is committed only makes it faster.
- **The Map motherboard** shows where the comet will start down if the burn goes on as ordered, and once it is
  committed, where it lands if the burn ends now.
- **The landing area follows the map.** Each world's map size is read from the game, not set. The new setting
  `LandingExtentMetres` (8,192 m by default, no more than that) sets how far from the middle of the map a comet may
  land.
- **The console comet lands nearer, where you can see it.** `terraform comet <mol> <gas>` now lands just far enough
  away that its pressure wave breaks nothing, no rock falls near anyone and nobody stands in the fireball: 610 m for
  a comet of 100,000 mol, where it was 2,000 m, and 2,833 m for 10,000,000 mol, where its wave used to break
  windows. Someone standing outdoors there is thrown back but not hurt. `range=` is held
  to where the fireball shows above the horizon from where you stand; a comet too big to be both safe and seen
  lands at its safe distance and the reply says only its cloud will show. A preview now lands at `range=` exactly.
- **The host's debug command** is now `terraform comet down <id> [<throw m/s> [<bearing>]]`: it commits a comet
  that is up in the sky as a dish at the middle of the map would, and throws it that fast on that bearing. It is
  refused while the comet is below the horizon.

## 0.23.1

- **The sky stays as it is while a comet comes down.** From the moment a comet appeared until its cloud
  cleared, the sky was tinted as if it were tens of kilometres deep, and the planets, moons and star in it
  faded away; on Vulcan the black hole stopped showing. A preview (`terraform comet ... preview`) did the same.
  The sky and everything in it now look as they do without a comet for the whole show, and the comet, its
  fireball and its cloud are drawn as before.
- **Flying high during a comet's show no longer leaves the sky wrong afterwards.** If the show ended while you
  were high above the ground, the game kept the show's longer view distance once you came back down, and the
  sky stayed tinted until the world was loaded again.
- A show that cannot be drawn on your machine gives the view distance back at once, instead of when the
  comet's event ends.

## 0.23.0 (prototype)

**Bringing a comet down has changed: aiming with a rocket's payload bay and the Deorbit action are gone.** A comet
waiting in orbit is now brought down from the ground, by a Satellite Dish and a chip (below). A rocket built to aim
and bring down comets does nothing for them any more; build a dish instead. Comets already in orbit stay there and
come down the new way. Nothing else in a save or a config needs changing: the setting `CorrectionMetresPerDeltaV`
is gone, and a world that recorded it ignores it.

- **A dish holds a radio link with a comet.** Point a Medium or Large Satellite Dish at a comet in orbit, its power
  setting high enough, and it holds a link: the watts reaching the comet, the dish's setting times how well it is
  pointed (the game's own rule for reaching a trader), must be at least 6,000 W. At full power a Medium dish has to
  point within about 7 degrees of the comet and a Large one within about 22; a Small dish cannot reach it. The link
  drops when the comet sets, when the dish loses power, or when it points away.
- **A chip runs the comet's engines through the dish.** Write **Throttle** (0 to 100) and **Orientation** (degrees:
  0 pushes straight back along the comet's path, positive turns the push to the right of its travel) to the dish.
  The engines burn only while a dish holds the link, and the dish draws its whole power setting while they do. The
  dish reads out the comet it is linked with (CelestialHash), whether enough watts reach it (Ratio, 1 or more), how
  far the burn has gone toward bringing the comet down (Progress), and the comet's Fuel, Mass and Thrust. The Ground
  Telescope reads its orbit as before.
- **How a burn brings it down.** Pushing back slows the comet. Once a burn has taken enough speed off (108.5 m/s,
  Progress 1), the comet comes down when the burn ends: a burn that only just does lands far ahead along its path,
  out at the edge of the landing area, and a longer one lands nearer below where it was. Pushing to one side moves
  the landing that way. When you start picks which part of the ground it passes over. A burn that ends short of
  Progress 1 leaves the comet in orbit, with the fuel it burnt gone, to try again on a later pass. Every player is
  warned as it starts to fall, 50 seconds before it lands, as before, and nothing keeps it off a base.
- **The Map motherboard shows where it would come down,** moving as the burn goes on, and before a burn the point
  under the comet. It is a guide: the comet lands where the burn really ends.
- **Heavy comets need more engines.** A comet is above the horizon for at most about three minutes a pass, and the
  engines Rigged on it set how fast a burn goes: an 18 t comet with two engines needs about a minute of burn to come
  down at all (calculated, not measured).
- **Multiplayer:** any player's dish can command the comet; the host runs the burn, and every player sees the same
  burn and the same landing on their Map motherboard.
- **A save during a burn** carries on from where it was saved once the comet is back in the sky, with each dish's
  Throttle and Orientation kept.
- **New debug command for the host:** `terraform comet down <id> [<backward m/s> [<sideways m/s>]]` brings a comet in
  orbit down as a dish's burn of that much, ending now, would bring it, spending the fuel that burn takes. With no
  speed given it comes straight down.
- **New settings** in `Celestial terraforming`, per world: `CometLinkWatts` (6,000 W, the watts a dish must put on a
  comet), `OrbitSpeed` (400 m/s, what a burn takes off to drop a comet straight down) and `DeorbitDeltaV`
  (108.5 m/s, what a burn must take off before the comet comes down at all).

## 0.22.6 (prototype)

- **A comet's fireball looks like fire.** In 0.22 it was a smooth orange disc ringed with smaller orange discs,
  and read as a cluster of balls. It is now a churning mass of flame whose edge breaks into tongues and wisps,
  white-hot at its heart while it grows, cooling through yellow and orange to a dull red and then smoke as it
  rises into the column. It still reaches exactly as far as its heat burns, no farther and no less far. The
  glow inside the rising column and under the mushroom cap is drawn as fire too, and the rocks it throws fly as
  glowing streaks rather than dots. The fire takes more drawing than the old disc while it burns, for the first
  minute or so after a large impact.
- **`terraform comet rocket` lists a rocket that has never been given a task as idle.** It said "running
  Invalid".
- **`terraform comet rocket <n> <site>` now takes a rocket all the way to a site more than one stop away.** It
  stopped at the first stop on the way, still heading for the site.

## 0.22.5 (prototype)

- **Comets are now experimental and off by default.** Every world, new or saved, has no comets until you
  turn them on for it with `terraform set CometsEnabled true`, at your own risk (or `CometsEnabled` in the
  `Celestial terraforming` section of the config, for new worlds). Builds 0.16 to 0.22 had them always on; none
  of those was published, but a world played on one shows its comets again only once you turn them on. Off,
  nothing about comets is offered or shown, and the console comet and every comet command say they are off;
  a world's comets are kept as they are: one in flight or coming down stops where it is, a rocket running a
  comet action goes idle, and all of it carries on from where it stopped when comets are turned on again.
- **Debug commands for setting up a comet situation by hand**, for the host, to test each stage of a comet in a
  creative game without the long way round. `terraform comet discover [ice|mineral]` finds a new site of that
  kind, as a finished Discover scan would. `terraform comet rocket` lists the rockets, with what each carries for
  a comet; `terraform comet rocket <n> <site>|entry` ends the trip of a rocket already in space there at once, as
  if it had just flown there, and `fill` tops up its fuel tanks with 2:1 methane and oxygen.
  `terraform comet arrive <id>` brings a comet in flight to orbit now, with the fuel the trip would have left
  it; a comet that would run out of fuel is not brought in, and `terraform comet arrive <id> strand` leaves it
  where it would run out. Nothing changes for a game that does not use them.

## 0.22.4 (prototype)

- **Two copies of the mod in one game now say so.** With the Workshop copy and a local copy both enabled, the game
  loads both; the second used to report that the planet's methods "did not all convert" and leave the planet as
  shipped, which read like a broken install. It now logs `Terraforming Reloaded is loaded twice (<first> and <second>);
  only the first is active` and stays out of the way, and the first copy runs as normal. Keep one of the two.

## 0.22.3 (prototype)

- **A comet's cloud no longer drops out of sight partway through its rise.** The column of smoke used
  to be renewed in waves: its puffs all rose and faded together, and for a while nothing was left low enough to
  see before the next wave had climbed. It is now fed evenly, so it stands as one column the whole time. In the
  first minute the column is a little thinner than before.
- **The comet's own lines are in `BepInEx\LogOutput.log`** with the rest of the mod's, so a log sent with a report
  shows what a comet did. Before, they went only to the game's own log.

## 0.22.2 (prototype)

- **A falling rock that lands on a structure now always damages it.** It takes the rock's whole 200, however the
  structure is shaped; before, a rock that came down on something open, such as a frame's bare beams, could pass
  through it and do nothing. Anything else within a metre still takes less the further it is, and each thing a
  rock reaches is damaged once, where before something made of many parts could take the rock several times over.

## 0.22.1 (prototype)

- **On a dedicated server, `terraform comet` comes down in front of a player.** It is aimed from the player who
  ran it, when a player sends it from their own game with `serverrun` (both games need the same
  `ServerAuthSecret` in `setting.xml`), and otherwise from the first player online: where they stand and the way
  they face. Before, a dedicated server could aim it from a camera of its own that nobody sees, so `turn=` and
  `range=` meant nothing to the players. The safe distance from every player and every structure is unchanged.

## 0.22.0 (prototype)

- **Close to an impact, a comet does more than its pressure wave.** Worked out once, at the impact, for every
  structure and every player, and done as the wave reaches each one:
  - **Ground zero**: every structure there is destroyed, whatever it is built of, inside a base or out, and anyone
    standing there dies. Out to 186 m from where it lands for a comet of a million moles, 400 m for ten million.
  - **The fireball** burns what is in it: every structure facing the outside, and anyone outdoors, takes the burn
    damage of standing in lava for as long as the fireball takes to grow. About 110 for a million moles and 300 for
    ten million, where a Composite Window has 220 and a solar panel 445; a suit takes it in place of the person
    wearing it. The wave then breaks what it would break anyway. The heat reaches exactly as far as the fireball is
    drawn: 625 m for a million moles, 1.6 km for ten million.
  - **Falling rocks**, further out, to where the wave still breaks ordinary windows: a rock may come down on a
    structure, or on a player out in the open, as a small explosion. They come down most often just past the
    fireball and less and less further out, and a little after the wave. At most `MaxDamagingRocks` (40) a comet;
    rocks over open ground are only seen.
- **New setting `FireballHeatFactor`** (1): how far the fireball's heat reaches, as a multiple of the fireball as
  drawn. It replaces `FireballRadiusFactor`, which measured the fireball against ground zero. A world that had
  changed `FireballRadiusFactor` now takes `FireballHeatFactor` from the config; set it again with
  `terraform set FireballHeatFactor <value>`.
- **`terraform comet` never lands a comet so close that you stand in its fireball.** It keeps a quarter of the
  fireball's size beyond it, and beyond ground zero, from everything you have built and every player: 4.9 km for a
  hundred million moles and 12.4 km for a billion (2.75 and 3 km before). Up to ten million moles nothing changes.
- **Comets brought down by rocket on a Long or full-size planet** have a wider landing area, reaching 8.9 km and 15.4
  km from the launch pad (5.45 and 5.75 km before), so the biggest comet such a planet allows can
  still be brought down outside its own fireball while you watch it. Standard and Short planets are unchanged.
- **Comets are drawn at the size of the blast their wave implies.** A million moles is drawn as a 219 kiloton
  blast, a fireball reaching 625 m out and a cloud rising to 15 km; ten million as 2.2 megatons, 1.6 km and 27
  km. The cloud goes on rising and spreading for about five and a half minutes, and a second
  `terraform comet` waits until it is done.
- **Comet impacts read as the size they are from close by**: a glowing fireball with a boiling, darker-edged
  surface that cools from white through orange to red; a rising column of lit cloud as wide as the plume; a
  mushroom cap with a sunlit top and an underside lit warm by the fireball; a low dust surge rolling out along the
  ground. The impact flash no longer whites out the view for more than a few tenths of a second, so the ground
  stays readable. Fewer, larger particles.
- **The sound is as loud as the wave is strong where you are**: a big comet close by at full volume, a small or
  distant one quieter, by how loud sound seems to the ear.
- **The darker sky follows the comet's size**: a small comet barely dims it (5 % for ten thousand moles), a
  million moles by about a third, ten million and more by about half.

Nothing in an existing save needs changing. A config or world that set `FireballRadiusFactor` loses that value
(above).

## 0.21.0 (prototype)

- **Bring a comet down.** A new action on the rocket map screen, **Deorbit**, for a rocket at the planet's orbit
  while a comet waits there in the sky. It fires the comet's burn at once: the comet comes down where the
  rocket's payload bay says it would land at that moment (its TargetX and TargetZ readouts), steered toward the
  bay's PositionX and PositionZ as far as the comet's spare fuel allows, and the steering uses up that fuel.
  Time the burn by the bay's readouts, or by eye: a comet nearly overhead comes down near the launch pad.
- **No target, no steering.** Write NaN to the bay's PositionX or PositionZ and the burn is untracked: the comet
  comes down under where it is in the sky, near the launch pad nearest the middle of the map, with no fuel spent
  on steering. A bay whose target was never set aims at the middle of the map, as a payload drop would.
- **Everyone is warned.** The moment a comet is brought down, every player's console says when it lands and how
  far away from them, and which way. It falls for 50 seconds (`EntryWindowSeconds`), leaving the sky and the
  space map at once, and is seen coming in for the last 15 of them.
- **The landing.** It is the same impact as `terraform comet`, with its wave, its sound and its darker sky, but
  nothing keeps it away from a base: a comet lands where it is brought down, your own base included. An ice comet
  brings 70 % of its gas to the planet (`GasArrivingShare`). A mineral comet blasts the planet's own air away, 0.7
  kg of air for each kilogram of ore (`MineralRemovalPerKg`), every gas in the same share, so the mix stays as it
  was. Either way the planet's stored heat stays as it was: the new air arrives at the planet's own temperature.
- **One comet at a time.** Deorbit waits until the last comet has landed and its show is over.
- **Saves.** A save while a comet is falling keeps it, and after loading it lands at the time it would have. A
  save loads without the mod as before, the falling comet simply gone.
- `terraform comet make <site> <units> Ore engines=<n> fuel=<mol>` makes a mineral comet for testing, and
  `terraform comet list` shows comets on their way down. `terraform comet stop` ends a comet's show, but a comet
  brought down by rocket still lands.

Nothing in an existing config or save needs changing. A save from this version cannot be opened by 0.20.0 and
earlier with its comets: they would be left out.

## 0.20.0 (prototype)

- **A comet in orbit is in the sky.** Once a comet reaches the planet's orbit it circles the planet as a moon
  does, once every `OrbitSeconds` (372 s, as Phobos goes round Mars), rising, crossing the sky and setting, a
  little further round each time as the planet turns under it. Every player sees it in the same place. It
  shows as a small glow with a tail turned away from the sun, and the Celestial Scanner marks and names it.
- **The Ground Telescope can track it.** It locks onto the comet as onto any moon and reads its orbit. Built
  facing north, the telescope's Horizontal is the comet's compass bearing and its Vertical the comet's angle
  down from straight up. During a storm the orbit readings go blank while the lock stays.
- **Aiming a comet.** A rocket at the planet's orbit aims a comet waiting there with its payload bay's
  PositionX and PositionZ, the same target a payload drop uses. The bay then reads out where the comet would
  come down if it were brought down now (TargetX, TargetZ), how far that is from the nearest structure
  (DistanceKm), the seconds until the comet is next at its highest in the sky (TimeToDestination), and how far
  its spare fuel can move the landing, in metres (Maximum). The landing area is centred on the launch pad
  nearest the target. This version has no burn: a comet in orbit stays there.
- **The Map motherboard** shows two icons for an aimed comet, with its trackables switch on: the target in
  orange, and where it lands now in icy blue, which slides across the map as the comet passes overhead.
  Clicking the map names them.

Nothing in an existing config or save needs changing. A payload bay's target is not kept by the game when a
world is loaded, so a chip that aims a comet should set it again after a load.

## 0.19.0 (prototype)

- **Comets are made and sent by rocket.** Four new actions on the rocket map screen, at a site a rocket stands
  at, beside the game's own:
  - **Cut**, with a Rocket Miner and its drill heads at an ice or mineral site: every drill cycle grows the
    site's comet by a share of the site instead of making ice or ore, at the miner's own pace and with its own
    head wear, and the site is mined out as it would be by mining. An ice site makes an ice comet, which adds
    gas to the planet; a mineral site makes a mineral comet, which takes air away. Use the head made for the
    site: one that mines nothing there cuts nothing. The location panel shows how much of what the site can
    give the comet holds.
  - **Rig** is the game's own Deploy, offered at a site where a comet waits: put Pumped Gas engine kits in a
    Payload Delivery Container in the rocket's payload bay, and when the deploy finishes every kit becomes an
    engine on the comet. The container stays in the bay for the next load.
  - **Fuel** moves the methane and oxygen in the rocket's tanks and pipes into the comet, two of methane to one
    of oxygen, as fast as a Turbo Volume Pump would. Anything else in the tanks stays. It runs until you stop
    it, so keep back what the rocket needs to fly home and land.
  - **Burn** turns an ice comet's own methane and oxygen into its fuel, a drill cycle at a time. It saves
    trips, but every mole burnt is a mole the planet never gets.
  - **Launch** sends a comet that has engines and fuel to the planet's orbit. The panel shows how much fuel
    its route takes; a comet sent with less runs dry on the way and is lost.
- **A comet weighs less than its gas.** It weighs what was cut from its site, times the new
  `CometMassScale` setting (0.39); the extra gas the comet size setting gives weighs nothing, so a comet cut the
  same way weighs the same on every planet size. At 0.39 even the heaviest comet a Mars map can make needs no
  more time spent flying its fuel up to it than cutting it took.
- **Two more new settings:** `MineralKgPerUnit` (2.592 kg, what a unit of ore in a mineral comet weighs, the
  same as a unit of water ice) and `FuelLitresPerSecond` (200, how fast Fuel fills a comet).
- **On a planet larger than Standard, the landing area grows** with the biggest comet that planet allows, so a
  comet you can track can still be brought down far enough away from your base. Standard and Short planets
  are unchanged.
- **Saves stay loadable without the mod.** A rocket running a comet action is saved as idle in the game's own
  data and put back to work by the mod after the load.
- `terraform comet make` comets now weigh by the same rule, and `terraform comet list` shows a comet's ore and
  its Cut cycles.

Nothing in an existing config or save needs changing. The three new settings take their defaults; a world's
settings file gains them the next time it is written. A save from 0.18.0 loads its comets as ice comets, each
keeping the weight it was made with.

## 0.18.0 (prototype)

- **Comets on the space map.** A comet is now an object on the rocket map screen, with an icon of its own: an
  icy blue asteroid, told apart from rockets by its colour and its name when you hover over it. Sent from the
  site it waits at, it flies the whole way to the planet's orbit along the route a rocket would take, moving
  as a rocket with its mass, engines and fuel would, and parks there. If its fuel runs out on the way it stops
  where it is, for good. Its icon moves along the route as a rocket's does.
- **Saved with the world.** A save made while a comet is flying loads with it exactly where it was, and it
  carries on to arrive when it would have. The comets are stored inside the save file itself, so loading an
  older save brings back that save's comets. A save that holds comets still loads in the game without the mod,
  which ignores them.
- **Every player sees the same comets**, sent by the host when they change and to anyone who joins.
- **A site a comet is at, or flying from, cannot be removed from the map.**
- **Debug commands, for testing until comets are made by rocket:** `terraform comet make` lists the
  discovered sites, and `terraform comet make <site> <mol> <gas>[:<share>] ... engines=<n> fuel=<mol>` puts a
  comet at one; `terraform comet send <id>` sends it to the planet's orbit; `terraform comet list` shows every
  comet, where it is, its fuel, and when it arrives or runs dry. The host runs make and send.
- **Comet size follows the planet's size.** The `CometSizeMultiplier` setting is now the size on a
  Standard-size planet; the size in force grows and shrinks with the planet: five times larger on a Long
  planet, a fifth on a Short one, but never under 1. So one site never brings more than a third of the air a
  planet needs, whatever its size. `terraform comet list` shows the size in force.

Nothing in an existing config or save needs changing. A world that recorded `CometSizeMultiplier` keeps its
value, now read as the size at Standard planet size; nothing uses it in play yet.

## 0.17.0 (prototype)

- **New config section, Celestial terraforming.** Thirteen settings for comets made and brought down by
  rocket: how big Cut makes a comet and how many drill cycles that takes, how long its orbit is and how it is
  tilted while it waits to come down, how far from the launch pad it can land and how far its spare fuel can
  steer it, how far ground zero, the fireball and the falling rocks reach, how many rocks can hit, how much of
  an ice comet's gas reaches the planet and how much air a mineral comet takes away. Each default is worked out
  from the game's own rules and numbers, and `docs/COMET-ROCKETS.md` shows the arithmetic beside each one. In
  0.17.0 they change nothing in play: they take effect in the versions that add comets made by rocket.
- **Each world keeps its own**, like the mod's other world settings: the config decides what a new world starts
  with, and `terraform set <Key> <value>` changes the world you are playing. A world's settings file gains them
  the next time it is written; until then that world takes the config's.
- **In multiplayer the host's values apply**, sent to joining players with the planet. Host and joining
  players must run the same version, as before.

Nothing in an existing config or save needs changing.

## 0.16.1 (prototype)

- **A comet comes down on the ground you see.** On worlds whose distant ground curves away below the
  horizon, the game draws far-off ground lower the further it is from you: on Mars about 300 m lower at
  2 km. The explosion, the column and the cloud were drawn at the ground's true height, so they
  hung hundreds of metres in the air above the ground you could see. They now sit on it, for every player
  from wherever they stand, and stay on it as you move. The pressure wave and the sound still travel the
  true distance.
- **A comet lands at the height of the ground where it comes down**, not at the height you were standing
  at when you sent it. One that comes down past the edge of the world's terrain lands at the height of the
  nearest edge.

## 0.16.0 (prototype)

- **A comet's impact now reaches your base.** The bigger the comet, the stronger the pressure wave that
  spreads from where it lands, at the speed of sound. Windows, doors, walls and hatches that face the
  outside break the moment the wave reaches them, if it is stronger than they are built to take, and the
  air goes out through them as through any broken window. A window with a room on both sides, deep inside a
  base, is sheltered by the rooms around it and holds. Reinforced windows and walls hold against every comet.
  What breaks at the nearest a comet may land:

  | Comet | Nearest it lands | Breaks there |
  |---|---|---|
  | 100,000 mol | 2,000 m | nothing |
  | 1,000,000 mol | 2,250 m | nothing |
  | 10,000,000 mol | 2,500 m | ordinary windows and glass doors |
  | 100,000,000 mol | 2,750 m | also composite walls, window shutters and hatches |
  | 1,000,000,000 mol and up | 3,000 m | also airlocks |

  A base further away gets less: at twice the distance, a quarter of the push on its walls. This is a game
  rule set by the comet's size, not worked out from the planet's air, so a comet hits a base on thin-aired
  Mars as hard as one on Venus.
- **A comet always comes down in the distance.** It never lands nearer than 1,750 to 3,000 m (more for a
  bigger comet) to any structure or player, and never passes low over a base on its way in. Without
  `range=` it lands as near as that allows, where you are looking. If where you asked is too close, it lands
  further out or turns aside, and the reply says where.
- **Standing outside when the wave arrives is a risk.** A small comet gives a shove. A medium one throws you
  a few metres. A huge one throws you hard and damages your suit and helmet at once, so they leak until you
  repair them with duct tape. It is not strong enough to knock you out on its own. Everyone feels the ground shake, indoors too.
- **Everyone sees and hears it.** In multiplayer every player sees and hears the same comet at the same
  moment, wherever they are, and a player who joins while it is falling or settling sees the rest of it. The
  host's game decides everything and breaks the structures; each player is thrown on their own game. Host
  and joining players must all run this version.
- **The explosion shows what the comet is made of.** Water flashes out a white dome and climbs as a white
  column. A fuel (volatiles, hydrogen, hydrazine) with oxygen or nitrous oxide, brought by the comet or in
  the planet's air, bursts into a second, bigger fireball a moment later and glows longer. Carbon dioxide
  rolls out along the ground as a grey-white fog. Pollutant and hydrochloric acid leave a yellow-green haze
  that settles and lingers. Nitrogen and helium make the cloud shimmer blue-violet and the flash sharper. A
  mixed comet shows each, as strongly as its share.
- **It sounds like one.** An air rush and a roar build as it falls, and a sonic boom as it comes through the
  sky. The impact is silent: the sound arrives seconds later, as far behind the flash as the impact is away,
  first as a thump through the ground, then the boom and the long rumble, then the wind of the wave with
  glass breaking and creaking at the structures it reaches. Debris bursts in the sky afterwards and a storm
  passes. It all follows your volume settings, and thin air and your helmet muffle it like any other sound,
  so on an airless world you feel the thump and hear no boom.
- **The sky goes darker afterwards.** The dust thrown up dims the sky, the daylight and the sun, from 15 %
  for a small comet to 55 % for the largest, darkest after half a minute and back to normal after about five
  minutes. Only the look changes: solar panels make what they made before.
- **It reads better in daylight.** The smoke is thicker and rolls as it rises, the glow stays inside the
  cloud, and the fire no longer cuts hard edges into the ground.
- `preview` still shows and sounds the whole comet and darkens the sky, and now also breaks nothing and
  throws and hurts nobody, as well as adding no gas.

## 0.15.0 (prototype)

- **New: call a comet down on the planet.** `terraform comet <mol> <gas>:<share> ...` sends a comet
  at the planet, for example `terraform comet 1e6 CarbonDioxide:60 Water:25 NitrousOxide:15`. It
  appears high in the sky in front of you and falls for about 16 seconds. When it lands its gas goes
  into the planet's air, `<mol>` in all (for the whole planet), each gas getting its share. The fire,
  the mushroom cloud and the glow afterwards take the colours of the gases it brings. The sound
  arrives a few seconds after the flash, the further away the impact the longer the wait. More moles
  make a bigger impact. `turn=<deg>` brings it down to the right of where you are looking (negative
  for left), `range=<m>` sets how far away, `K=<kelvin>` how hot its gas arrives (left out, at the
  planet's own temperature, so it neither heats nor cools the planet), and `preview` shows it
  without adding anything. `terraform comet stop` calls it off. Host only, and only the host sees
  it: joining players get the gas but not the show.

## 0.14.0

- **New, off by default: a storm floor and ceiling.** Run `terraform set StormFloorKelvin <K>` and a
  storm on the world you are playing never takes the planet colder than that, or `terraform set
  StormCeilingKelvin <K>` and never hotter. Only the storm's own effect is limited: a planet that is
  already colder than the floor without the storm stays as cold as it is, and nothing changes while
  no storm runs. Use it when a world's storms would freeze the air out of the sky, for example a floor
  just above 220 K keeps carbon dioxide from freezing during a cold snap. Freezing, melting and the
  outdoor air all follow the limited temperature. It applies at once, to a storm already running too,
  and `terraform` shows both bounds under `storms:` and how much they are holding the planet back.
  `0` or `none` removes one. The config's `StormFloorKelvin` and `StormCeilingKelvin` (the `Storms`
  section) set what a new world starts with. A world saved before this version has neither, whatever
  the config says, until you set them for that world. In multiplayer the host's bounds apply to
  everyone, and host and joining players must both run this version.

## 0.13.2

- **Fixed a crash when rain turns to snow, or snow to rain.** When the clouds that make snow filled
  while it was raining, or the clouds that make rain filled while it was snowing, the game stopped
  the one and started the other from a part of the game that may not change what is on screen, and
  the whole game closed. This could happen on a world that rains and freezes in the same night. The
  switch now happens a moment later, at the next frame, with the same result as before: the weather
  that was running stops and the other one starts. In multiplayer the host makes the switch and
  everyone sees it, as with any change of weather. Nothing to do for existing worlds or configs.

## 0.13.1

- **Clearer config editor text.** Every world setting used to end with "This is what a NEW world
  starts with", which read as if new worlds started with that setting switched on. It now says what
  it means: only new worlds take the value in the config editor, and a world already started is
  changed with `terraform set <Key> <value>` while playing it. Nothing else changed.

## 0.13.0

- **New, off by default: the planet's air can catch fire.** Run `terraform set PlanetAirBurns on
  confirm` to turn it on for the world you are playing. When the planet's air holds a fuel and an
  oxidiser and would light by the game's own rules, it burns as one big fire, at the rate and with the
  products the game uses for any burning patch of air. It lights in two ways: its hottest hour of the
  day is past the point where that air lights by itself, or a fire outdoors touches it. While it
  burns, it stops handing the outdoor air the gas it is using up. Turn it on if leaks keep coming back
  to burn: without it, oxygen or nitrous oxide that drains from a leak into Vulcan's air is handed back
  to the outdoor air around your base and burns there. A leak still burns where it happens.
- **New, off by default: the planet can hold back what would burn before it lights.** Run `terraform
  set PlanetHoldsBackWhileIgnitable on`. It acts only while `PlanetAirBurns` is on, and it matters on a
  world hot enough to light its own air, such as Vulcan. The planet decides what to hold back once a
  tick, before the outdoor air draws from it, so in the tick a leak drains into the planet the fire
  has not lit yet, and every outdoor cell beside open ground draws a share of the leaked oxygen. On
  Vulcan by day those cells burn it at once, and the vents that keep those cells take 3 to 12 %
  damage per leak, as much 100 m from the leak as 16 m. With this on, the planet holds back the gas its fire would use up (on Vulcan, every oxidiser) for as long
  as its air is hot enough to light, even while it holds none of that gas, so a leak's first tick
  hands none of it out.
- **New, off by default: the planet keeps gas too thin for the outdoor air.** Run `terraform set
  PlanetKeepsTraceGas on`. The game deletes any gas an outdoor cell holds less than 0.00001 mol of.
  When the planet holds so little of a gas that one cell's draw of it falls under that, every outdoor
  cell beside open ground draws it and deletes it, every tick, until the planet has none left. With
  this on, the planet keeps such a gas instead: nothing is deleted, and none of it reaches the outdoor
  air. That includes oxygen a fire leaves behind, too little for the planet to burn.
- **The fire's heat is real and has no limit.** It joins the planet's added heat, which fades by half
  every hour by default, but the 50 K limit on added heat does not apply to it: a big burn becomes a
  heat wave, and a heat wave can keep the fire going. For scale, at Standard size (250,000 outdoor
  cells), 5,000 mol of oxygen burnt in Vulcan's air adds about 6 K; 3 million mol adds about 1,280 to
  1,360 K (more the cooler the planet is when it burns) and fills the air with carbon dioxide and
  pollutant.
- **Cold worlds catch fire only from a fire outdoors**, and a small fire goes out when that outdoor
  fire does: a fuel leak on Mars does not set the planet alight by itself.
- `terraform` shows whether the planet is burning and what, the heat it added, and what it holds back
  from the outdoor air, gas by gas, with the reason for each: while burning, armed hold-back (the
  setting above) or trace hold. All three are world settings; a new world takes them from the config's
  `Fire` and `Trace gases` sections.
- **Your saves:** a world saved before 0.13.0, or saved with 0.13.0 without these settings, loads with
  all three off until you turn them on for that world. Turning the fire on asks for `confirm` when the
  planet's air already holds a fuel and an oxidiser: it may catch fire at once, and the outdoor air
  around your base, which already holds its share of that mix, will burn it once.
- Trace gas gathering never gathers a gas the planet is holding back, for either reason.
- **Multiplayer:** the planet burns on the host; joining players see the result and the heat. Host
  and players need 0.13.0, as always.

## 0.12.0

- **New, on by default: rocket engines burn all of their propellant.** The game burns 96 % of
  whichever propellant runs out first and blows the other 4 % out with the exhaust. With a methane
  and oxygen premix that is oxygen in the air under the rocket, and the exhaust is lit, so on a world
  whose air burns (Vulcan) every launch and landing could start fires outside. Now an engine fed a
  2:1 methane and oxygen mix, or one with a little more methane, leaves no oxygen behind. A mix with
  more oxygen than 2:1 still blows the extra oxygen out, so mix 2:1 or slightly fuel-rich. Hydrazine
  burns completely too, where it left 4 % before. Unburnt methane from a fuel-rich mix still leaves in
  the exhaust and joins the planet's air, as before.
- **Engines give about 4 % more thrust from the same propellant**, because the 4 % that used to go
  out unburnt now burns, so a trip burns a little less. The thrust Stationpedia lists is unchanged.
- **Careful with automatic landings if you turn it off.** A rocket's automatic landing judges its
  approach by the most thrust that rocket has ever had. After flying with this on, turning it off (or
  switching to a mix with much more fuel) leaves the rocket about 4 % short of what the landing counts
  on, and a landing that should have been called off can come in too fast. To fly with it on at the
  thrust a 2:1 mix gave before, use about 68 % methane to 32 % oxygen.
- **Existing worlds get it too.** A world saved before 0.12.0 takes the config's setting, which is on.
  Turn it off for one world with `terraform set RocketsBurnCompletely off`, or for new worlds in the
  config's new `Rockets` section. `terraform` says which applies.
- **Multiplayer:** the host's engines decide; joining players see the thrust the host works out. Host
  and players need 0.12.0, as always.

## 0.11.7

- **Fixed: with a pressure ceiling set, loading a world deleted most of its air.** On the first
  planet tick after every load the ceiling measured the planet as the world ships, not as it was
  saved, and cut the planet by that much however far below the ceiling it really was: a Venus
  world with a 100 kPa ceiling lost 58 % of its air on every load. The ceiling now works out the
  pressure from the planet's own air at its temperature this moment, so it acts only when the
  planet really is over it, and then cuts it down to the ceiling. Air already lost this way is not
  given back.
- `terraform` and the pressure figures `terraform set`, `size` and `gas` print use the same
  reading, so they are right straight after a load too; `terraform` also shows the planet's
  temperature from that moment rather than 0 K before the first tick.
- **Multiplayer:** unchanged; the ceiling runs on the host only.

## 0.11.6

- **New, for testing: `terraform gas add <gas> <mol> [<K>]` and `terraform gas remove <gas> <mol|all> confirm`.**
  They put a gas straight into the planet's air or take it out, so a planet can be tried out without
  building the machines to get it there. The amount is for the whole planet; gas names are the
  game's own, as `addgas` takes them. Added gas arrives at the planet's own temperature unless you
  give one, so it neither heats nor cools the planet; removed gas takes its share of the planet's
  heat with it. The temperature still follows the air's own response to its new mix. The change is
  saved with the world and shows in `terraform`. Removing asks first. With a pressure ceiling set,
  air above it is deleted on the next planet tick, as always, and the command says so.
- **Multiplayer:** host only, like `terraform size`, `set` and `reset`; joining players see the
  result within a few seconds.

## 0.11.5

- **`terraform reset confirm` now also sets the gas lost to space back to 0.** The planet is back as
  the world ships, so the total starts again from nothing. Whether gas released in space is deleted
  is this world's setting, and the reset leaves it as it is, like every other setting in
  `terraform set`. Save after the reset to keep the 0; quitting without saving keeps the old planet
  and the old total.
- **Multiplayer:** joining players' `terraform` shows the 0 a few seconds after the host resets.

## 0.11.4

- **New, off by default: gas released in space can be deleted.** Normally gas released at or above
  1,000 m, where rockets in space are, drifts back down to the planet, so there is nowhere to throw gas
  away for good. Turn it on for a world with `terraform set SpaceDeletesGas on confirm` (it asks first,
  because what it deletes is gone for good and the loss is saved), or in the config's new `Space`
  section for new worlds. Then a rocket can carry unwanted gas up and vent it off the world.
  `terraform` shows how much has been lost to space.
- **Multiplayer:** the host's world setting applies to everyone; gas any player vents in
  space is deleted. Everyone's `terraform` shows the host's setting and the total. Host and
  players need 0.11.4, as always.
- **Existing worlds are unchanged:** a world saved before 0.11.4 has it off whatever the config says,
  like the pressure ceiling, until you turn it on for that world.
- **Rocket engines already delete their exhaust above 1,000 m**, in the unmodded game too, and a gas
  engine takes in whatever mixture it is fed; that is not new, and not affected by this setting.

## 0.11.3

- **Speed at the trace line can now be set from 1 to 2000** (default still 200). Below the line the
  speed doubles for every factor of ten, up to 10x the line speed, whatever the line speed is set to
  (so 2000 at the default). Trace gas gathering is still experimental and off by default.
- **Plainer wording** for this setting in the config, `terraform set` and these notes.

## 0.11.2

- **Trace gas gathering, still experimental and off by default, is twice as fast.** Speed at the
  trace line: 200 times faster than other gases (it was 100). Below the line the speed doubles for
  every factor of ten, up to a hard cap of 2000 times (it was 1000). In play on Vulcan a nitrous
  oxide spill cleared about 1.8 times faster for each doubling of the speed.
- **The trace line stays at a thousandth of a mole per outdoor cell.** Raising it drew steam, a real
  part of Vulcan's air, into the base as if it were a spill, so the extra speed comes from the
  speed setting instead.
- **To bring a world to 0.11.2's values:** `terraform set TraceGasGathering 200` and
  `terraform set TraceGasLine 0.001`.

## 0.11.1

- **Trace gas gathering is now experimental and off by default.** Turn it on for a world with
  `terraform set TraceGasGatheringEnabled on`, or in the config (`Trace gases gather (experimental)`)
  for new worlds and for worlds that have never recorded the switch. A world played on 0.11.0 has
  never recorded it, so it takes the config's off until you turn it on.
- **When on, it now helps larger spills, and harder the thinner the gas.** A gas counts as a trace
  below a thousandth of a mole per outdoor cell, ten times the old line: a spill of up to about 250
  moles on a Vulcan of the default size, where before anything over about 25 got no help. That is
  still a tenth of the thinnest gas any shipped world starts with, so no world's own air is touched.
  Just under the line a trace is drawn 100 times faster than other gases, and twice as fast again for
  every factor of ten it sits further below, up to 1,000 times, so the last of a spill does not
  linger.
- **The per-tick limit counts what the air beside the base keeps**, not what it hands straight back,
  so it no longer holds the rule back on an ordinary base. It still stops the whole of a trace
  arriving in a few ticks.
- **To bring a world that recorded 0.11.0's values up to 0.11.1's:** `terraform set TraceGasGathering
  100` and `terraform set TraceGasLine 0.001`.

## 0.11.0

- **A small spill of a gas the planet barely holds now clears around your base instead of lingering
  for hours.** When the planet's air holds only a trace of a gas, by default less than a
  ten-thousandth of a mole per outdoor cell, the outdoor air beside your base draws that gas from the
  planet 50 times faster than any other. Taking a furnace apart outside on Vulcan puts a few dozen
  moles of nitrous oxide into the planet's air. Before this, the air around the base went on burning
  for many hours while the planet let the gas go a trickle at a time, and no filter could catch an
  amount that small. Now it gathers where it is used up: it burns off beside the base several times
  sooner, and an intake there draws it in amounts a filter can separate. Every mole comes out of the
  planet's air; nothing is created or destroyed.
- **Expect the burn beside the base to be brighter while a spill clears**, on a world whose air
  burns. Afterwards it stops sooner than it would have. The same goes for the first air on a world
  that has none: the first few moles of each gas you release gather around your base before they
  spread.
- **Two new settings, in a new `Trace gases` section:** how many times faster a trace gas is drawn
  (1 turns it off) and the amount below which a gas counts as a trace (0 turns it off). Each world
  keeps its own. A world saved with an earlier version uses the config's values until you change
  them for it with `terraform set`. `terraform` lists the gases that are traces on the planet now.

## 0.10.1

- **The sky follows the air for everyone who joins a game with the mod, not only for the host.**
  Until now a joining player saw the world's shipped sky however far the host had changed the air.
  Their sky now follows the planet the host sends them, from the moment it arrives as they join, and
  the host's world decides whether the sky follows the air at all, for every player.
- **A joining player's outdoor temperature now matches the host's.** The host sends its world's
  greenhouse strength, air density strength and airless reflectivity with the planet, and a joining
  player's game works the temperature out with those. Before, it used the joining player's own
  config, so a host who had changed them for the world read a different temperature from everyone
  who joined.
- **Corrected: who can join.** Earlier versions said a player without this mod could still join a
  game that runs it. The connection is only allowed when both games also run another mod that
  syncs through StationeersLaunchPad; otherwise StationeersLaunchPad turns it away, and the same
  goes for a player with this mod joining a host without it. Have everyone install it, on the same
  version.

## 0.10.0

- **Storms now respond to what you have done to a world.** A world stops scheduling its own storms
  once you have taken away most of the air it started with, or once that air has become temperate,
  thick and clean. Neither rule does anything to a world you have not changed: an untouched world is
  at 100 % of its own starting air, and no world the game ships starts anywhere near mild, each one
  being far too cold, far too hot or far too thin. A storm already scheduled still arrives, one that
  is running is never cut short, and rain and snow are untouched.
- **Solar storms follow the opposite rule.** Taking the air away cannot stop radiation, so it never
  stops one. Mild air can, but only if you turn that on: on the Moon a solar storm is four times the
  normal solar power, and taking that away by default would be a surprise.
- **Every number either rule uses is a setting**, in a new `Storms` section, and there is no hidden
  rule: the share of the starting air below which storms stop, the coldest and hottest the air may
  get across a day, the pressure it must stay between, and the most toxic gas allowed. Like every
  setting that affects a world, each world keeps its own copy, changed with `terraform set`.
- **The mild rule is judged at the point in the orbit your world is at**, not year round, so a world
  near the edge of those bounds is calm in one season and stormy in another. `terraform` says which
  season it judged at, so an annual storm season is not a mystery.
- **`terraform` says why weather is or is not happening.** It never answers a bare no: every negative
  names the bound that failed, with the measured value and the bound beside it, and solar storms are
  reported separately because they follow the opposite rule.
- **Each world now keeps its own copy of every setting that affects it**, in a small
  `terraforming-reloaded.xml` beside its save: the pressure ceiling, both response strengths, the
  airless reflectivity, both added-heat settings, whether the sky follows the air, rain on worlds
  with no weather, and every storm setting. Until now one global config decided how every world
  behaved, so tuning it for a new save quietly changed, and in one case damaged, older ones.
- **The config now sets what a new world starts with, and nothing more.** Changing it no longer
  reaches a world you have already made, including the one you are playing. A world that recorded
  nothing for a setting takes it from the config.
- **An existing world loads with its pressure ceiling off, whatever your config says.** That is
  deliberate. A world made before this version carries no record of whether it ever had a ceiling,
  and applying your current one could delete most of its atmosphere in a day. Use
  `terraform set MaxPressureKPa <kPa> confirm` to set it for the world you are playing; the prompt
  tells you the planet's pressure now and how much air the first tick would delete.
- **New: `terraform set <key> <value>`.** Changes a setting for the world you are playing and no
  other, under the same key the config uses. `terraform set` alone lists them all. A change that
  deletes something for good asks first: setting or lowering the pressure ceiling, lowering the added
  heat limit, and making added heat fade sooner. Host only.
- `Sky follows the air` and the pressure ceiling no longer need a restart: the config only decides
  what a new world starts with.
- `terraform` reports which settings the world you are in is running on, and where they came from.
- Rain and snow now fall on worlds that ship with no weather of their own, such as Mimas, once you
  have given them enough air for clouds to fill. This was already possible and off by default; it is
  now on. The game saves no weather at all on such a world, so rain that is due or falling when you
  save is gone when you load; the water it came from is already back in the air, so nothing is lost. **Changing a default only reaches new installs**: BepInEx writes your config file the first
  time it runs, so an existing config keeps the old value until you change it yourself.
- Building into an occupied outdoor cell, and a cloud filling while other weather is already running,
  are both now covered by tests that can fail: each has a run that reproduces the defect with the fix
  taken out.
- Fixed: on a custom world whose planet declares no volume, the mod stood down correctly but said so
  three different wrong ways, one of them printing a pressure of NaN.
- **Custom planet size shows each preset's size**, greyed out, so you can see what Short, Standard, Long and
  Unmodded mean. It is only used when Planet size is Custom, and a size you typed there comes back when
  you choose Custom again.

## 0.9.1

- The `terraform` readout now shows the clouds and the ice caps: how much gas has frozen or
  condensed out of the air, which gas it is, and how close a cloud is to raining or snowing it back.
  Until now gas that left the sky had nowhere visible to go, and the only way to see it was a
  developer window that crashes partway through drawing itself.
- The full-size setting is called `Unmodded baseline` instead of `Shipped`, which meant nothing to
  anyone. If your config says `Shipped`, set it again.
- The time estimates were wrong and are now worked out properly. Adding gas is priced by the ice you
  have to mine, removing it by how fast vents can draw the planet through filters, and the two are
  added only where the route stops them overlapping. Venus drops from 208 hours to 40, Europa from
  748 to 220, Mimas from 516 to 360. Every world turns out to be limited by ice arriving, not by
  taking gas out.
- The store page and readme say what each world's project actually is, what each gas does to the
  temperature, and what a large base means in moles an hour.

## 0.9.0

First release. Everything is in, and every part of it is checked against the game by automated runs
rather than by long play.

- Outdoor air is finite. Gas vented outdoors stays on the planet, air drawn in is taken from it, and the
  planet's pressure, temperature, sky and weather follow. Progress is saved in the normal save file.
- Every world can be made habitable. Mars uses the game's own response. Elsewhere the mod supplies one,
  measured from each world's starting air, so an untouched world reads exactly as it does without the mod.
  Venus and Vulcan cool as their greenhouse air comes out, and thick air evens out a world's day and night.
  The Moon and Mimas get a starting temperature from their sunlight.
- The game's own rules still apply: a gas freezes out of the air below its freezing point and melts back
  when the planet warms, storms still come (milder on a world you have cooled), and fuel beside oxygen
  outdoors burns.
- Planet size sets how long it takes and nothing else: Short, Standard (default, about 75 hours for a mega
  base on Mars), Long, Unmodded baseline, or a custom share.
- `terraform` console command: status, `size <share> confirm`, `reset confirm`, `curves export`,
  `curves reload`. The status shows where gas that has frozen out of the air is being held, in the clouds
  and in the ice caps, and how close a cloud is to raining or snowing it back. The reset puts the planet
  back as the world ships and is the clean way to remove the mod.
- `terraform size <share> confirm` changes how big the planet you are playing is, and so how long
  terraforming it takes, without touching its air: pressure, mix and temperature come out exactly where
  they were, because the planet, its clouds and its ice caps all move together, and the air in your base
  and in every outdoor cell is left alone. Planet size is a number you have to pick before you have any
  feel for it, and the only other way to change your mind throws away everything you have done. On a
  planet wet enough to be near a sea it says first that the rescale would raise one or drain one, because
  the amount of liquid the game floods the outdoors at is fixed and does not follow planet size. The
  setting is left alone: it is still the default for a new world, and a saved planet keeps its own size.
- Custom worlds work without being added to the mod (WORLDS.md). The temperature response can be reshaped
  without a restart (CURVES.md).
- Multiplayer: the host's planet is sent to clients; clients without the mod can still join.
- Settings carry labels and ranges in the StationeersLaunchPad config editor.
- If a game update changes what the mod depends on, it switches the finite planet off, says why in the
  log, and keeps the temperature of a planet you have already changed.
- Fixes to the game's dormant planet code that only matter once it runs: saves no longer drain or
  double-count the planet, building over an outdoor cell no longer duplicates its gas, stored heat fades
  instead of building up for ever, bad gas mixtures cannot poison the save, rain and snow no longer
  overwrite running weather, the ice caps melt when the planet they sit on warms, the `terraform` readout
  no longer carries the offset of a storm that has ended, and the new-game menu shows the right pressure.
