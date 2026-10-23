using System;
using System.Globalization;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// The rules of ground fire control (docs/COMET-ROCKETS.md, "Ground fire control" and "Landing on and off the
    /// map"): when a Satellite dish holds the link with a parked comet, what its engines give and spend in a burn,
    /// when the burn commits the comet to coming down, and where it lands. Plain arithmetic with no game or Unity
    /// calls: the dish's angle, the sky's directions, the map's size and the comet's orbit come in as arguments, so
    /// tools/PatchCheck runs <see cref="Check(FireControl)"/> outside the game. The parts are virtual so PatchCheck
    /// can hand the check wrong rules and see each caught.
    ///
    /// Directions on the ground are compass bearings: degrees clockwise from north (+z) through east (+x), the
    /// convention of the warning a fall gives (CometLand.Compass) and of the comet's bearing in the sky.
    /// </summary>
    public class FireControl
    {
        public static readonly FireControl Shipped = new FireControl();

        // ---- game facts the defaults are derived from ------------------------------------------------------

        /// <summary>The map's distance from Entry to a ground pad (rocketlocations.xml OrbitDistance, 200 on every map).</summary>
        public const double OrbitDistance = 200.0;

        /// <summary>Mars's mean radius, km. A real figure: the game has no radius for any planet.</summary>
        public const double MarsRadiusKm = 3389.5;

        /// <summary>The most each dish can put out, as the game clamps its Setting (read live: Small 200, Medium 7,500, Large 50,000 W).</summary>
        public const double SmallDishWatts = 200.0;

        public const double MediumDishWatts = 7500.0;
        public const double LargeDishWatts = 50000.0;

        /// <summary>Every dish's field of view (its prefab's dishFov, read live on all three).</summary>
        public const double DishFovDegrees = 360.0;

        /// <summary>
        /// Past this many metres from the origin on any axis the game deletes everything at the next load
        /// (WorldGrid.WORLD_EXTENTS, 81,920 tenths of a metre, by GameManager.DeleteOutOfBoundsObjects): where the
        /// game's world ends.
        /// </summary>
        public const double WorldExtentMetres = 81920.0 / 10.0;

        /// <summary>The map every shipped world loads: TerrainSettings WorldSize 4,096 m, so 2,048 m from its middle to its edge.</summary>
        public const double ShippedMapHalfMetres = 2048.0;

        // ---- the link ------------------------------------------------------------------------------------------

        /// <summary>
        /// The watts a comet's link needs by default: what a Small dish at its full 200 W puts on a comet as far off
        /// its boresight as the Ground Telescope still holds one (<see cref="CometSkyRules.TelescopeLockDegrees"/>),
        /// by the game's own multiplier: 200 x 0.9 = 180 W. The Small dish then has to point as well as the
        /// telescope sees; a bigger dish holds the link further off for the more power it draws while it commands.
        /// </summary>
        public static double LinkWattsDerived() => SmallDishWatts * Shipped.WattsShare(CometSkyRules.TelescopeLockDegrees);

        /// <summary>
        /// The share of a dish's Setting that reaches something this many degrees off its boresight: the game's
        /// own DegreesToWattageMultiplierPlaceholder, worked in doubles. 1 within 2 degrees, then straight lines to
        /// 0.9 at 5, 0.1 at 22.5, 0.05 at 45, 0.01 at 90 and 0.001 at 180.
        /// </summary>
        public virtual double WattsShare(double degrees)
        {
            if (double.IsNaN(degrees))
            {
                return 0.0;
            }
            if (degrees <= 2.0)
            {
                return 1.0;
            }
            if (degrees <= 5.0)
            {
                return Line(2.0, 5.0, 1.0, 0.9, degrees);
            }
            if (degrees <= 22.5)
            {
                return Line(5.0, 22.5, 0.9, 0.1, degrees);
            }
            if (degrees <= 45.0)
            {
                return Line(22.5, 45.0, 0.1, 0.05, degrees);
            }
            if (degrees <= 90.0)
            {
                return Line(45.0, 90.0, 0.05, 0.01, degrees);
            }
            return Line(90.0, 180.0, 0.01, 0.001, degrees);
        }

        private static double Line(double from, double to, double atFrom, double atTo, double value) => (value - from) * (atTo - atFrom) / (to - from) + atFrom;

        /// <summary>
        /// Whether a dish holds the link with a comet: the dish built, on and powered (<paramref name="working"/>),
        /// the comet above the horizon, inside the dish's field of view, and the watts reaching it, its Setting times
        /// <see cref="WattsShare"/> of the angle off its boresight, at least <paramref name="neededWatts"/>. The game's
        /// own test for holding a trader's interrogation, with the planet in the way below the horizon.
        /// </summary>
        public virtual bool Linked(bool working, double heightDegrees, double degreesOff, double fovDegrees, double settingWatts, double neededWatts)
        {
            return working && heightDegrees > 0.0 && degreesOff < fovDegrees / 2.0 && settingWatts * WattsShare(degreesOff) >= neededWatts;
        }

        // ---- the burn ------------------------------------------------------------------------------------------

        /// <summary>
        /// What one stretch of a burn gives: <paramref name="seconds"/> at <paramref name="throttle"/> (0 to 1) of full
        /// thrust, from a comet of this flight mass with these engines and this fuel aboard. Thrust and draw both go as
        /// the throttle, as the Pumped Gas engine's do, so it is the rocket rule's full burn of throttle x seconds
        /// (<see cref="CelestialRules.DeltaVAfter"/>), and no more than the fuel aboard.
        /// </summary>
        public virtual Push Segment(double cometKg, int engines, double fuelMoles, double throttle, double seconds, double fuelKgPerMole)
        {
            double full = Math.Max(0.0, Math.Min(1.0, throttle)) * Math.Max(0.0, seconds);
            if (engines <= 0 || !(fuelMoles > 0.0) || !(full > 0.0))
            {
                return new Push(0.0, 0.0);
            }
            double spent = Math.Min(fuelMoles, engines * CelestialRules.EngineMolesPerSecond * full);
            return new Push(CelestialRules.Shipped.DeltaVAfter(cometKg, engines, fuelMoles, full, fuelKgPerMole), spent);
        }

        /// <summary>Seconds at <paramref name="throttle"/> until this fuel is gone; infinite at no throttle or with no engines.</summary>
        public static double SecondsOfFuel(int engines, double fuelMoles, double throttle)
        {
            double draw = Math.Max(0, engines) * CelestialRules.EngineMolesPerSecond * Math.Max(0.0, Math.Min(1.0, throttle));
            return draw > 0.0 ? Math.Max(0.0, fuelMoles) / draw : double.PositiveInfinity;
        }

        /// <summary>A push of this Δv at this angle from straight back along the comet's track: how much is backward and how much to the right of its travel.</summary>
        public static void Along(double deltaV, double pushDegrees, out double backward, out double right)
        {
            double angle = pushDegrees * Math.PI / 180.0;
            backward = deltaV * Math.Cos(angle);
            right = deltaV * Math.Sin(angle);
        }

        /// <summary>The comet's speed once a burn has given it this much backward and to the right, from its round orbit's <paramref name="orbitSpeed"/>.</summary>
        public static double SpeedLeft(double backward, double right, double orbitSpeed)
        {
            double along = orbitSpeed - backward;
            return Math.Sqrt(along * along + right * right);
        }

        /// <summary>
        /// How far a burn is toward bringing the comet down: the speed it has taken off its orbit over the
        /// <paramref name="deorbitDeltaV"/> that brings it down. The burn commits the comet the moment this reaches 1.
        /// </summary>
        public virtual double Progress(double backward, double right, double orbitSpeed, double deorbitDeltaV)
        {
            return deorbitDeltaV > 0.0 ? (orbitSpeed - SpeedLeft(backward, right, orbitSpeed)) / deorbitDeltaV : double.PositiveInfinity;
        }

        /// <summary>
        /// The Δv more, pushed at <paramref name="pushDegrees"/> from straight back along the track, that commits the
        /// comet from a burn that has given this much so far: 0 when it already would, NaN when that push never does
        /// (too far to the side, or forward). The least x with |(V - backward - x cos θ, right + x sin θ)| = V - D.
        /// </summary>
        public virtual double DeltaVToComeDown(double backward, double right, double pushDegrees, double orbitSpeed, double deorbitDeltaV)
        {
            double along = orbitSpeed - backward;
            double kept = orbitSpeed - deorbitDeltaV;
            double now = along * along + right * right;
            if (now <= kept * kept)
            {
                return 0.0;
            }
            double angle = pushDegrees * Math.PI / 180.0;
            double b = along * Math.Cos(angle) - right * Math.Sin(angle);
            double disc = b * b - (now - kept * kept);
            if (disc < 0.0 || b <= 0.0)
            {
                return double.NaN;
            }
            double x = b - Math.Sqrt(disc);
            return x >= 0.0 ? x : double.NaN;
        }

        /// <summary>
        /// Seconds at <paramref name="throttle"/> for this much more Δv by the rocket rule, from the comet as it stands;
        /// NaN when the fuel aboard cannot give it or nothing burns.
        /// </summary>
        public virtual double SecondsFor(double cometKg, int engines, double fuelMoles, double throttle, double deltaV, double fuelKgPerMole)
        {
            double share = Math.Max(0.0, Math.Min(1.0, throttle));
            if (!(deltaV > 0.0))
            {
                return deltaV == 0.0 ? 0.0 : double.NaN;
            }
            if (engines <= 0 || !(share > 0.0) || !(fuelKgPerMole > 0.0) || !(fuelMoles > 0.0))
            {
                return double.NaN;
            }
            double dry = Math.Max(0.0, cometKg) + CelestialRules.EngineMassKg * engines;
            double fuelKg = fuelMoles * fuelKgPerMole;
            double flow = engines * CelestialRules.EngineMolesPerSecond * fuelKgPerMole;
            double exhaust = engines * CelestialRules.EngineThrustNewtons / flow;
            double needed = (dry + fuelKg) * (1.0 - Math.Exp(-deltaV / exhaust));
            return needed <= fuelKg ? needed / (flow * share) : double.NaN;
        }

        /// <summary>The engines' thrust at this throttle, N.</summary>
        public static double Thrust(int engines, double throttle) => Math.Max(0, engines) * CelestialRules.EngineThrustNewtons * Math.Max(0.0, Math.Min(1.0, throttle));

        // ---- directions on the ground ------------------------------------------------------------------------

        /// <summary>A compass bearing as a direction on the ground: its east (+x) and north (+z) parts.</summary>
        public static void Compass(double bearingDegrees, out double east, out double north)
        {
            double angle = bearingDegrees * Math.PI / 180.0;
            east = Math.Sin(angle);
            north = Math.Cos(angle);
        }

        /// <summary>The compass bearing of a direction on the ground, 0 to 360; NaN for none.</summary>
        public static double BearingOf(double east, double north)
        {
            if (!(east * east + north * north > 0.0))
            {
                return double.NaN;
            }
            double bearing = Math.Atan2(east, north) * 180.0 / Math.PI;
            return bearing < 0.0 ? bearing + 360.0 : bearing;
        }

        /// <summary>An angle turned into -180 to 180.</summary>
        public static double Half(double degrees)
        {
            double turned = ((degrees % 360.0) + 360.0) % 360.0;
            return turned > 180.0 ? turned - 360.0 : turned;
        }

        /// <summary>
        /// A push at compass bearing <paramref name="pushBearing"/> seen from a comet whose point on the ground is
        /// moving toward <paramref name="trackBearing"/>: its angle from straight back along that track, positive to the
        /// right of the travel seen from above. With no track known the whole push counts as straight back.
        /// </summary>
        public virtual double PushFromTrack(double pushBearing, double trackBearing)
        {
            return double.IsNaN(trackBearing) ? 0.0 : Half(trackBearing + 180.0 - pushBearing);
        }

        // ---- the map ---------------------------------------------------------------------------------------------

        /// <summary>
        /// How far it is from a point to the edge of the map, the square |x|, |z| &lt;= <paramref name="half"/>, along a
        /// compass bearing. A point off the map is taken from the nearest point on it.
        /// </summary>
        public virtual double ToEdge(double x, double z, double bearingDegrees, double half)
        {
            Compass(bearingDegrees, out double east, out double north);
            double ox = Math.Max(-half, Math.Min(half, x));
            double oz = Math.Max(-half, Math.Min(half, z));
            double alongX = east > 1e-12 ? (half - ox) / east : east < -1e-12 ? (-half - ox) / east : double.PositiveInfinity;
            double alongZ = north > 1e-12 ? (half - oz) / north : north < -1e-12 ? (-half - oz) / north : double.PositiveInfinity;
            return Math.Max(0.0, Math.Min(alongX, alongZ));
        }

        /// <summary>
        /// The point under the comet by the sky rule laid on the map: from <paramref name="centreX"/>,
        /// <paramref name="centreZ"/> (the commanding dish, taken onto the map), in the comet's compass bearing, at
        /// the distance to the map's edge along that bearing times (90 - its height) / 90. Straight overhead is the
        /// dish, the horizon the map's edge; below the horizon it stays at the edge, so the point is always on the
        /// map. <paramref name="seen"/> is the direction the sky shows the comet in (x east, y up, z north), of any length.
        /// </summary>
        public virtual GroundPoint CommitPoint(double centreX, double centreZ, SkyVector seen, double half)
        {
            double ox = Math.Max(-half, Math.Min(half, centreX));
            double oz = Math.Max(-half, Math.Min(half, centreZ));
            double length = seen.Length;
            double flat = Math.Sqrt(seen.X * seen.X + seen.Z * seen.Z);
            if (!(length > 0.0) || !(flat > 1e-12 * length))
            {
                return new GroundPoint(ox, oz);
            }
            double height = Math.Asin(Math.Max(-1.0, Math.Min(1.0, seen.Y / length))) * 180.0 / Math.PI;
            double bearing = BearingOf(seen.X, seen.Z);
            double share = Math.Max(0.0, Math.Min(1.0, (90.0 - height) / 90.0));
            double distance = ToEdge(ox, oz, bearing, half) * share;
            Compass(bearing, out double east, out double north);
            return new GroundPoint(ox + east * distance, oz + north * distance);
        }

        /// <summary>
        /// The way the point under the comet is moving across the ground, as a compass bearing, from where the sky
        /// shows the comet a moment before and a moment after: the way the Map motherboard's point slides. Where that
        /// point does not move (pinned under the comet or in a corner of the map), the way the comet moves across the
        /// sky; NaN when neither moves.
        /// </summary>
        public virtual double TrackBearing(double centreX, double centreZ, SkyVector before, SkyVector after, double half)
        {
            GroundPoint from = CommitPoint(centreX, centreZ, before, half);
            GroundPoint to = CommitPoint(centreX, centreZ, after, half);
            double dx = to.X - from.X;
            double dz = to.Z - from.Z;
            if (dx * dx + dz * dz > 1e-12)
            {
                return BearingOf(dx, dz);
            }
            SkyVector a = before.Normalized;
            SkyVector b = after.Normalized;
            return BearingOf(b.X - a.X, b.Z - a.Z);
        }

        /// <summary>The half-width of the square a comet may land in: the setting, never less than the map's own.</summary>
        public static double LandingExtent(double settingMetres, double mapHalfMetres) => Math.Max(Math.Max(0.0, settingMetres), Math.Max(0.0, mapHalfMetres));

        /// <summary>
        /// Where a committed comet lands: the commitment point moved by the throw's speed across the ground
        /// (<paramref name="throwEast"/>, <paramref name="throwNorth"/>, m/s) carried through the fall's
        /// <paramref name="fallSeconds"/>. A landing past the square |x|, |z| &lt;= <paramref name="extent"/> comes
        /// down where the line from the commitment point to it crosses the square's edge.
        /// </summary>
        public virtual GroundPoint Landing(GroundPoint commit, double throwEast, double throwNorth, double fallSeconds, double extent)
        {
            double px = Math.Max(-extent, Math.Min(extent, commit.X));
            double pz = Math.Max(-extent, Math.Min(extent, commit.Z));
            double dx = throwEast * Math.Max(0.0, fallSeconds);
            double dz = throwNorth * Math.Max(0.0, fallSeconds);
            double share = 1.0;
            if (px + dx > extent)
            {
                share = Math.Min(share, (extent - px) / dx);
            }
            else if (px + dx < -extent)
            {
                share = Math.Min(share, (-extent - px) / dx);
            }
            if (pz + dz > extent)
            {
                share = Math.Min(share, (extent - pz) / dz);
            }
            else if (pz + dz < -extent)
            {
                share = Math.Min(share, (-extent - pz) / dz);
            }
            share = Math.Max(0.0, share);
            return new GroundPoint(px + dx * share, pz + dz * share);
        }

        // ---- a burn, stretch by stretch ----------------------------------------------------------------------

        /// <summary>
        /// Seconds into a stretch at <paramref name="throttle"/> until the burn commits the comet, from what it has
        /// given so far (<paramref name="backward"/>, <paramref name="right"/>) pushing at <paramref name="pushDegrees"/>
        /// from straight back along its track; 0 when it already would; NaN when this stretch never does.
        /// </summary>
        public virtual double SecondsToCommit(double cometKg, int engines, double fuelMoles, double throttle, double backward, double right, double pushDegrees,
            double orbitSpeed, double deorbitDeltaV, double fuelKgPerMole)
        {
            double more = DeltaVToComeDown(backward, right, pushDegrees, orbitSpeed, deorbitDeltaV);
            return double.IsNaN(more) ? double.NaN : SecondsFor(cometKg, engines, fuelMoles, throttle, more, fuelKgPerMole);
        }

        /// <summary>
        /// Where a burn stands after <paramref name="seconds"/> more of one stretch: a throttle and a push at compass
        /// bearing <paramref name="pushBearing"/>, from <paramref name="from"/> with <paramref name="fuelMoles"/> aboard.
        /// Until the burn commits the comet, the push is taken against the track it was given at
        /// (<paramref name="trackBearing"/>) and only its parts backward and to the right count, toward Progress. The
        /// moment Progress reaches 1 the comet is committed, for good: from then on every m/s the engines give is the
        /// throw, along the push's bearing on the ground. The fuel runs out where the rocket rule says.
        /// </summary>
        public virtual Burnt Advance(Burnt from, double cometKg, int engines, double fuelMoles, double throttle, double pushBearing, double trackBearing, double seconds,
            double orbitSpeed, double deorbitDeltaV, double fuelKgPerMole)
        {
            double lasts = SecondsOfFuel(engines, fuelMoles, throttle);
            double asked = Math.Max(0.0, seconds);
            double burnt = Math.Min(asked, lasts);
            double backward = from.Backward;
            double right = from.Right;
            double throwEast = from.ThrowEast;
            double throwNorth = from.ThrowNorth;
            bool committed = from.Committed;
            double commitAfter = double.NaN;
            double spent = 0.0;
            double left = burnt;
            double fuel = fuelMoles;
            if (!committed)
            {
                double angle = PushFromTrack(pushBearing, trackBearing);
                double need = SecondsToCommit(cometKg, engines, fuel, throttle, backward, right, angle, orbitSpeed, deorbitDeltaV, fuelKgPerMole);
                bool commits = !double.IsNaN(need) && need <= burnt;
                double before = commits ? need : burnt;
                Push first = Segment(cometKg, engines, fuel, throttle, before, fuelKgPerMole);
                Along(first.DeltaV, angle, out double b, out double r);
                backward += b;
                right += r;
                spent += first.Spent;
                fuel -= first.Spent;
                left = burnt - before;
                if (commits)
                {
                    committed = true;
                    commitAfter = need;
                }
            }
            if (committed && left > 0.0)
            {
                Push then = Segment(cometKg, engines, fuel, throttle, left, fuelKgPerMole);
                Compass(pushBearing, out double east, out double north);
                throwEast += then.DeltaV * east;
                throwNorth += then.DeltaV * north;
                spent += then.Spent;
            }
            return new Burnt(backward, right, committed, throwEast, throwNorth, spent, burnt, asked >= lasts, commitAfter);
        }

        // ---- the check -----------------------------------------------------------------------------------------

        private static readonly Lazy<string> ShippedVerdict = new Lazy<string>(() =>
        {
            try
            {
                return Check(Shipped);
            }
            catch (Exception e)
            {
                return "the check itself failed: " + e.Message;
            }
        });

        /// <summary>The shipped rules' own check, run once: null when they hold, else the first case that does not.</summary>
        public static string Verdict => ShippedVerdict.Value;

        /// <summary>
        /// The rules worked through on cases with known answers, and the defaults held to their derivation.
        /// Returns the first case that does not hold, or null.
        /// </summary>
        public static string Check(FireControl rules)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            CelestialTuning tuning = CelestialTuning.Defaults;
            double V = tuning.OrbitSpeed;
            double D = tuning.DeorbitDeltaV;
            double T = tuning.EntryWindowSeconds;

            // ---- the defaults' derivation.
            double linkWatts = LinkWattsDerived();
            if (Math.Abs(tuning.CometLinkWatts - linkWatts) > 1e-9 || Math.Abs(linkWatts - 180.0) > 1e-9)
            {
                return string.Format(c, "the watts a comet's link needs are {0} W; a Small dish at full power holding it as far off as the Ground Telescope's lock reaches gives {1:R}",
                    tuning.CometLinkWatts, linkWatts);
            }
            if (V != 2.0 * OrbitDistance)
            {
                return "a comet's orbit speed is not the game's own speed down from orbit, twice the map's OrbitDistance";
            }
            double derived = V * (1.0 - Math.Sqrt(2.0 / (1.0 + CometSkyRules.CometOrbitKm / MarsRadiusKm)));
            if (Math.Abs(D - derived) > 0.01)
            {
                return string.Format(c, "the delta-v that brings a comet down is {0} m/s; from Phobos's orbit over Mars's radius it is {1:0.##}", D, derived);
            }
            if (tuning.LandingExtentMetres != WorldExtentMetres)
            {
                return string.Format(c, "the landing area reaches {0} m from the middle of the map; the game's world ends at {1} m", tuning.LandingExtentMetres, WorldExtentMetres);
            }

            // ---- the link: the game's multiplier, and the dishes at their full power.
            foreach (var (degrees, share) in new[] { (0.0, 1.0), (2.0, 1.0), (3.5, 0.95), (5.0, 0.9), (13.75, 0.5), (22.5, 0.1), (33.75, 0.075), (45.0, 0.05), (67.5, 0.03), (90.0, 0.01), (135.0, 0.0055), (180.0, 0.001) })
            {
                if (Math.Abs(rules.WattsShare(degrees) - share) > 1e-12)
                {
                    return string.Format(c, "{0} degrees off a dish's boresight gets {1} of its watts, the game's rule gives {2}", degrees, rules.WattsShare(degrees), share);
                }
            }
            double need = tuning.CometLinkWatts;
            // At full power a Small dish holds it within 5 degrees, a Medium one within 74.25 and a Large one within
            // 154; a Small dish under 180 W never does.
            bool small = rules.Linked(true, 30.0, 4.99, DishFovDegrees, SmallDishWatts, need) && !rules.Linked(true, 30.0, 5.01, DishFovDegrees, SmallDishWatts, need)
                && !rules.Linked(true, 30.0, 0.0, DishFovDegrees, need - 1.0, need);
            bool medium = rules.Linked(true, 30.0, 74.2, DishFovDegrees, MediumDishWatts, need) && !rules.Linked(true, 30.0, 74.3, DishFovDegrees, MediumDishWatts, need);
            bool large = rules.Linked(true, 30.0, 153.9, DishFovDegrees, LargeDishWatts, need) && !rules.Linked(true, 30.0, 154.1, DishFovDegrees, LargeDishWatts, need);
            if (!small || !medium || !large)
            {
                return "a Small dish at full power does not hold the link within 5 degrees and no further, a Medium one within 74.25, a Large one within 154, or a Small one under 180 W holds it at all";
            }
            if (rules.Linked(true, -0.5, 0.0, DishFovDegrees, LargeDishWatts, need) || rules.Linked(false, 30.0, 0.0, DishFovDegrees, LargeDishWatts, need)
                || rules.Linked(true, 30.0, 10.0, 20.0, LargeDishWatts, need) || !rules.Linked(true, 0.1, 0.0, DishFovDegrees, LargeDishWatts, need))
            {
                return "a link is held with a comet below the horizon, by a dish that is off, unpowered or unbuilt, or outside its field of view, or not held just above the horizon";
            }

            // ---- the burn's thrust and fuel: the rocket rule at throttle x seconds.
            const double kg = 0.016;
            Push full = rules.Segment(18400.0, 2, 20000.0, 1.0, 60.0, kg);
            Push half = rules.Segment(18400.0, 2, 20000.0, 0.5, 120.0, kg);
            double ruled = CelestialRules.Shipped.DeltaVAfter(18400.0, 2, 20000.0, 60.0, kg);
            if (Math.Abs(full.DeltaV - ruled) > 1e-9 || Math.Abs(half.DeltaV - ruled) > 1e-9 || Math.Abs(full.Spent - 4320.0) > 1e-9 || Math.Abs(half.Spent - 4320.0) > 1e-9)
            {
                return string.Format(c, "a minute at full throttle gives {0:R} m/s on {1:R} mol and two minutes at half {2:R} on {3:R}; the rocket rule gives {4:R} on 4,320 for both",
                    full.DeltaV, full.Spent, half.DeltaV, half.Spent, ruled);
            }
            // Mass falls as it burns: the second half of a long burn gives more than the first.
            Push first = rules.Segment(18400.0, 2, 20000.0, 1.0, 100.0, kg);
            Push second = rules.Segment(18400.0, 2, 20000.0 - first.Spent, 1.0, 100.0, kg);
            if (!(second.DeltaV > first.DeltaV) || Math.Abs(first.DeltaV + second.DeltaV - rules.Segment(18400.0, 2, 20000.0, 1.0, 200.0, kg).DeltaV) > 1e-6)
            {
                return "a burn in two stretches does not give what it gives in one, the mass falling as the fuel burns";
            }
            Push dry = rules.Segment(18400.0, 2, 1000.0, 1.0, 1e6, kg);
            if (Math.Abs(dry.Spent - 1000.0) > 1e-9 || Math.Abs(dry.DeltaV - CelestialRules.Shipped.DeltaVAfter(18400.0, 2, 1000.0, 1e9, kg)) > 1e-9
                || rules.Segment(18400.0, 0, 1000.0, 1.0, 10.0, kg).DeltaV != 0.0 || rules.Segment(18400.0, 2, 1000.0, 0.0, 10.0, kg).Spent != 0.0)
            {
                return "a burn gives past its fuel, or with no engines or no throttle";
            }
            // The worked example: 18.4 t, two engines, 20,000 mol aboard; committing it takes 4,690 mol and 65 s.
            double seconds = rules.SecondsFor(18400.0, 2, 20000.0, 1.0, D, kg);
            Push example = rules.Segment(18400.0, 2, 20000.0, 1.0, seconds, kg);
            if (Math.Abs(seconds - 65.1) > 0.1 || Math.Abs(example.Spent - 4691.0) > 2.0 || Math.Abs(example.DeltaV - D) > 1e-6
                || !double.IsNaN(rules.SecondsFor(18400.0, 2, 100.0, 1.0, D, kg)) || Math.Abs(rules.SecondsFor(18400.0, 2, 20000.0, 0.5, D, kg) - 2.0 * seconds) > 1e-9)
            {
                return string.Format(c, "an 18.4 t comet with two engines commits in {0:0.0} s on {1:0} mol, expected 65.1 s and 4,691 mol", seconds, example.Spent);
            }

            // ---- committing: Progress, the speed off the orbit; a push to the side only makes it faster.
            if (Math.Abs(rules.Progress(D, 0.0, V, D) - 1.0) > 1e-12 || rules.Progress(0.0, 300.0, V, D) > 0.0 || rules.Progress(D * 0.999, 0.0, V, D) >= 1.0
                || Math.Abs(rules.Progress(V, 0.0, V, D) - V / D) > 1e-12)
            {
                return "a backward burn of the delta-v that commits it is not Progress 1, or a burn to the side counts toward it";
            }
            double back60b = 60.0 * Math.Cos(Math.PI / 6.0);
            double back60r = 60.0 * Math.Sin(Math.PI / 6.0);
            double more = rules.DeltaVToComeDown(back60b, back60r, 30.0, V, D);
            Along(60.0 + more, 30.0, out double backAll, out double rightAll);
            if (Math.Abs(rules.DeltaVToComeDown(0.0, 0.0, 0.0, V, D) - D) > 1e-9 || Math.Abs(rules.Progress(backAll, rightAll, V, D) - 1.0) > 1e-9
                || !double.IsNaN(rules.DeltaVToComeDown(0.0, 0.0, 90.0, V, D)) || !double.IsNaN(rules.DeltaVToComeDown(0.0, 0.0, 180.0, V, D))
                || rules.DeltaVToComeDown(200.0, 0.0, 0.0, V, D) != 0.0)
            {
                return "the delta-v still needed to commit it does not commit it, along the push in force, or a push to the side or forward is said to";
            }

            // ---- a compass bearing against the track: the comet's point moving north.
            if (Math.Abs(rules.PushFromTrack(180.0, 0.0)) > 1e-12 || Math.Abs(rules.PushFromTrack(90.0, 0.0) - 90.0) > 1e-12 || Math.Abs(rules.PushFromTrack(270.0, 0.0) + 90.0) > 1e-12
                || Math.Abs(Math.Abs(rules.PushFromTrack(0.0, 0.0)) - 180.0) > 1e-12 || Math.Abs(rules.PushFromTrack(300.0, 120.0)) > 1e-12 || rules.PushFromTrack(45.0, double.NaN) != 0.0)
            {
                return "a push at a compass bearing is not taken from straight back along the comet's track, positive to the right of its travel";
            }

            // ---- the map: the sky rule laid on a 4,096 m map from the dish.
            const double H = ShippedMapHalfMetres;
            (double CX, double CZ, double Bearing, double Height, double X, double Z)[] points =
            {
                (0.0, 0.0, 0.0, 90.0, 0.0, 0.0),             // straight overhead: the dish
                (0.0, 0.0, 90.0, 0.0, H, 0.0),               // on the horizon to the east: the map's edge
                (0.0, 0.0, 90.0, 45.0, H / 2.0, 0.0),        // 45 degrees up in the east: halfway
                (1500.0, 0.0, 90.0, 10.0, 1500.0 + 548.0 * 80.0 / 90.0, 0.0),   // a dish near the east edge, low in the east
                (1500.0, 0.0, 270.0, 10.0, 1500.0 - 3548.0 * 80.0 / 90.0, 0.0), // and low in the west
                (0.0, 0.0, 45.0, 0.0, H, H),                 // on the horizon to the north-east: the corner
                (0.0, 0.0, 180.0, -20.0, 0.0, -H),           // below the horizon: still the edge
                (3000.0, 500.0, 90.0, 30.0, H, 500.0),       // a dish off the map: from the nearest point on it
            };
            foreach (var (cx, cz, bearing, height, ex, ez) in points)
            {
                double b = bearing * Math.PI / 180.0;
                double h = height * Math.PI / 180.0;
                SkyVector seen = new SkyVector(Math.Sin(b) * Math.Cos(h), Math.Sin(h), Math.Cos(b) * Math.Cos(h)) * 3.0;
                GroundPoint p = rules.CommitPoint(cx, cz, seen, H);
                if (Math.Abs(p.X - ex) > 1e-6 || Math.Abs(p.Z - ez) > 1e-6)
                {
                    return string.Format(c, "a comet {0} degrees up at a bearing of {1} commits from a dish at ({2}, {3}) at ({4:0.###}, {5:0.###}); the map's sky rule puts it at ({6:0.###}, {7:0.###})",
                        height, bearing, cx, cz, p.X, p.Z, ex, ez);
                }
            }
            for (double bearing = 0.0; bearing < 360.0; bearing += 7.5)
            {
                for (double height = -30.0; height <= 90.0; height += 5.0)
                {
                    double b = bearing * Math.PI / 180.0;
                    double h = height * Math.PI / 180.0;
                    GroundPoint p = rules.CommitPoint(-1800.0, 900.0, new SkyVector(Math.Sin(b) * Math.Cos(h), Math.Sin(h), Math.Cos(b) * Math.Cos(h)), H);
                    if (Math.Abs(p.X) > H + 1e-6 || Math.Abs(p.Z) > H + 1e-6)
                    {
                        return string.Format(c, "a comet {0} degrees up at a bearing of {1} commits at ({2:0.#}, {3:0.#}), off a map {4} m across", height, bearing, p.X, p.Z, 2.0 * H);
                    }
                }
            }
            // The track: a comet climbing out of the east toward overhead moves its point west, toward the dish.
            SkyVector low = new SkyVector(Math.Cos(Math.PI * 60.0 / 180.0), Math.Sin(Math.PI * 60.0 / 180.0), 0.0);
            SkyVector higher = new SkyVector(Math.Cos(Math.PI * 61.0 / 180.0), Math.Sin(Math.PI * 61.0 / 180.0), 0.0);
            if (Math.Abs(rules.TrackBearing(0.0, 0.0, low, higher, H) - 270.0) > 1e-6)
            {
                return string.Format(c, "a comet climbing out of the east moves its point toward {0:0.###}, expected west (270)", rules.TrackBearing(0.0, 0.0, low, higher, H));
            }

            // ---- where it lands: the commitment point, and 50 m for every m/s thrown, held to the landing area.
            double extent = LandingExtent(tuning.LandingExtentMetres, H);
            GroundPoint origin = new GroundPoint(0.0, 0.0);
            GroundPoint thrown100 = rules.Landing(origin, 100.0, 0.0, T, extent);
            GroundPoint thrown50 = rules.Landing(origin, 50.0, 0.0, T, extent);
            GroundPoint none = rules.Landing(new GroundPoint(300.0, -200.0), 0.0, 0.0, T, extent);
            if (Math.Abs(thrown100.X - 100.0 * T) > 1e-9 || Math.Abs(thrown100.Z) > 1e-9 || Math.Abs(thrown50.X - 50.0 * T) > 1e-9
                || none.X != 300.0 || none.Z != -200.0)
            {
                return string.Format(c, "a throw of 100 m/s east lands at ({0:0.#}, {1:0.#}) and one of 50 at ({2:0.#}, {3:0.#}); the fall's {4} s put them at {5} and {6} m east",
                    thrown100.X, thrown100.Z, thrown50.X, thrown50.Z, T, 100.0 * T, 50.0 * T);
            }
            GroundPoint over = rules.Landing(origin, 200.0, 100.0, T, extent);
            GroundPoint corner = rules.Landing(new GroundPoint(-1000.0, 1000.0), -500.0, -500.0, T, extent);
            if (Math.Abs(over.X - extent) > 1e-6 || Math.Abs(over.Z - extent / 2.0) > 1e-6 || Math.Abs(corner.X + extent) > 1e-6 || Math.Abs(corner.Z - (1000.0 - (extent - 1000.0))) > 1e-6
                || LandingExtent(100.0, H) != H)
            {
                return string.Format(c, "a throw past the landing area lands at ({0:0.#}, {1:0.#}), not where its line crosses the edge {2} m out, or the area is smaller than the map",
                    over.X, over.Z, extent);
            }

            // ---- a burn, stretch by stretch: 18.4 t, two engines, 20,000 mol, the comet's point moving north (0).
            const double cometKg = 18400.0;
            const double fuel = 20000.0;
            Burnt start = Burnt.None;
            double toCommit = rules.SecondsToCommit(cometKg, 2, fuel, 1.0, 0.0, 0.0, 0.0, V, D, kg);
            Burnt atCommit = rules.Advance(start, cometKg, 2, fuel, 1.0, 180.0, 0.0, toCommit, V, D, kg);
            if (!atCommit.Committed || Math.Abs(atCommit.CommitAfter - toCommit) > 1e-12 || Math.Abs(rules.Progress(atCommit.Backward, atCommit.Right, V, D) - 1.0) > 1e-9
                || atCommit.ThrowEast != 0.0 || atCommit.ThrowNorth != 0.0 || Math.Abs(toCommit - seconds) > 1e-9)
            {
                return "a burn straight back for the seconds that commit it does not commit it exactly, or throws it before it is committed";
            }
            // Straight back (south) to 200 m/s in all: 91.5 m/s thrown south, 4,575 m from where it committed.
            double toTwoHundred = rules.SecondsFor(cometKg, 2, fuel, 1.0, 200.0, kg);
            Burnt whole = rules.Advance(start, cometKg, 2, fuel, 1.0, 180.0, 0.0, toTwoHundred, V, D, kg);
            GroundPoint landed = rules.Landing(origin, whole.ThrowEast, whole.ThrowNorth, T, extent);
            if (!whole.Committed || Math.Abs(whole.ThrowNorth + (200.0 - D)) > 1e-6 || Math.Abs(whole.ThrowEast) > 1e-9 || Math.Abs(landed.Z + 4575.0) > 1e-3
                || Math.Abs(whole.Spent - rules.Segment(cometKg, 2, fuel, 1.0, toTwoHundred, kg).Spent) > 1e-9)
            {
                return string.Format(c, "a burn of 200 m/s straight back throws it {0:0.###} m/s north and {1:0.###} east, landing {2:0.#} m north; expected 91.5 m/s south and 4,575 m",
                    whole.ThrowNorth, whole.ThrowEast, landed.Z);
            }
            // The same burn in two stretches, and one cut short: short lands on the same line, nearer.
            Burnt part = rules.Advance(start, cometKg, 2, fuel, 1.0, 180.0, 0.0, 0.6 * toTwoHundred, V, D, kg);
            Burnt rest = rules.Advance(part, cometKg, 2, fuel - part.Spent, 1.0, 180.0, 0.0, 0.4 * toTwoHundred, V, D, kg);
            GroundPoint shortLanding = rules.Landing(origin, part.ThrowEast, part.ThrowNorth, T, extent);
            if (Math.Abs(rest.ThrowNorth - whole.ThrowNorth) > 1e-6 || Math.Abs(rest.ThrowEast - whole.ThrowEast) > 1e-9 || Math.Abs(part.Spent + rest.Spent - whole.Spent) > 1e-6
                || !(shortLanding.Z < 0.0) || !(shortLanding.Z > landed.Z) || Math.Abs(shortLanding.X) > 1e-9)
            {
                return string.Format(c, "a burn in two stretches throws it {0:0.###} m/s, in one {1:0.###}; one cut short lands at ({2:0.#}, {3:0.#}), not between where it committed and (0, {4:0.#})",
                    rest.ThrowNorth, whole.ThrowNorth, shortLanding.X, shortLanding.Z, landed.Z);
            }
            // The throw goes where the bearing says, whatever the track: east from a comet moving north-east.
            Burnt eastward = rules.Advance(atCommit, cometKg, 2, fuel - atCommit.Spent, 1.0, 90.0, 30.0, 10.0, V, D, kg);
            if (!(eastward.ThrowEast > 1.0) || Math.Abs(eastward.ThrowNorth) > 1e-9)
            {
                return string.Format(c, "a push at a bearing of 90 after it is committed throws it ({0:0.###}, {1:0.###}) m/s east and north, not east", eastward.ThrowEast, eastward.ThrowNorth);
            }
            // Committed for good: pushing forward after that never takes it back to its orbit.
            Burnt forward = rules.Advance(atCommit, cometKg, 2, fuel - atCommit.Spent, 1.0, 0.0, 0.0, 120.0, V, D, kg);
            if (!forward.Committed || !(forward.ThrowNorth > 100.0) || forward.Backward != atCommit.Backward || forward.Right != atCommit.Right)
            {
                return "a comet pushed forward once it is committed is no longer committed, or the push still counts against its orbit";
            }
            // Before it is committed, a push to the side only adds to its speed: nothing is thrown, nothing commits.
            Burnt sideways = rules.Advance(start, cometKg, 2, fuel, 1.0, 90.0, 0.0, 30.0, V, D, kg);
            if (sideways.Committed || sideways.ThrowEast != 0.0 || sideways.ThrowNorth != 0.0 || !(sideways.Right > 10.0) || Math.Abs(sideways.Backward) > 1e-9)
            {
                return "a push to the side before the comet is committed throws it, commits it, or does not count to the right of its travel";
            }
            // The fuel runs out where the rocket rule says, committed or not.
            Burnt dryRun = rules.Advance(start, cometKg, 2, 3000.0, 1.0, 180.0, 0.0, 1e4, V, D, kg);
            if (!dryRun.FuelOut || Math.Abs(dryRun.Spent - 3000.0) > 1e-9 || dryRun.Committed || Math.Abs(dryRun.Seconds - 3000.0 / 72.0) > 1e-9)
            {
                return "a burn whose fuel runs out short of committing the comet runs past its fuel, or commits it";
            }
            return null;
        }
    }

    /// <summary>What a stretch of a burn gives and spends. A plain struct: net472 has no IsExternalInit.</summary>
    public readonly struct Push
    {
        public readonly double DeltaV;
        public readonly double Spent;

        public Push(double deltaV, double spent)
        {
            DeltaV = deltaV;
            Spent = spent;
        }
    }

    /// <summary>
    /// Where a burn stands by the rule (<see cref="FireControl.Advance"/>): what it has given backward along the
    /// comet's track and to the right before committing it, whether it has, and the throw since, east and north,
    /// m/s; and for the last stretch worked, the fuel it spent, the seconds it burnt, whether the fuel ran out, and
    /// how far into it the comet was committed (NaN when not in it). A plain struct: net472 has no IsExternalInit.
    /// </summary>
    public readonly struct Burnt
    {
        public static readonly Burnt None = new Burnt(0.0, 0.0, false, 0.0, 0.0, 0.0, 0.0, false, double.NaN);

        public readonly double Backward;
        public readonly double Right;
        public readonly bool Committed;
        public readonly double ThrowEast;
        public readonly double ThrowNorth;
        public readonly double Spent;
        public readonly double Seconds;
        public readonly bool FuelOut;
        public readonly double CommitAfter;

        public Burnt(double backward, double right, bool committed, double throwEast, double throwNorth, double spent, double burnt, bool fuelOut, double commitAfter)
        {
            Backward = backward;
            Right = right;
            Committed = committed;
            ThrowEast = throwEast;
            ThrowNorth = throwNorth;
            Spent = spent;
            Seconds = burnt;
            FuelOut = fuelOut;
            CommitAfter = commitAfter;
        }
    }
}
