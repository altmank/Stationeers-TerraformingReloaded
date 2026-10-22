using System;
using System.Globalization;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// The rules of ground fire control (docs/COMET-ROCKETS.md, "Ground fire control"): when a Satellite dish holds
    /// the link with a parked comet, what its engines give and spend in a burn, whether the burn brings it down, and
    /// where. Plain arithmetic with no game or Unity calls: the dish's angle, the sky's frame and the comet's orbit
    /// come in as arguments, so tools/PatchCheck runs <see cref="Check(FireControl)"/> outside the game. The parts
    /// are virtual so PatchCheck can hand the check wrong rules and see each caught.
    /// </summary>
    public class FireControl
    {
        public static readonly FireControl Shipped = new FireControl();

        // ---- game facts the defaults are derived from ------------------------------------------------------

        /// <summary>The game's hardest contacts, its Large and Exotics traders, ask 6,000 to 8,000 W (tradeables.xml MinimumWattsToContact): the low end.</summary>
        public const double HardestContactWatts = 6000.0;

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

        // ---- the link ------------------------------------------------------------------------------------------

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
        /// What one segment of a burn gives: <paramref name="seconds"/> at <paramref name="throttle"/> (0 to 1) of full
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

        /// <summary>A push of this Δv in this direction: backward along the path and to the right of travel.</summary>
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
        /// <paramref name="deorbitDeltaV"/> that brings it down. 1 or more and it comes down when the burn ends.
        /// </summary>
        public virtual double Progress(double backward, double right, double orbitSpeed, double deorbitDeltaV)
        {
            return deorbitDeltaV > 0.0 ? (orbitSpeed - SpeedLeft(backward, right, orbitSpeed)) / deorbitDeltaV : double.PositiveInfinity;
        }

        /// <summary>Whether a burn that has given this much brings the comet down when it ends.</summary>
        public bool ComesDown(double backward, double right, double orbitSpeed, double deorbitDeltaV) => Progress(backward, right, orbitSpeed, deorbitDeltaV) >= 1.0;

        /// <summary>
        /// The orbit's radius over the planet's that bringing it down at <paramref name="deorbitDeltaV"/> implies: a
        /// round orbit of radius r over a planet of radius R comes down once its speed is cut to sqrt(2 R / (r + R)) of
        /// itself, so r / R = 2 / (1 - D / V)^2 - 1. Infinite when D is all of V.
        /// </summary>
        public static double RadiusRatio(double orbitSpeed, double deorbitDeltaV)
        {
            double kept = 1.0 - deorbitDeltaV / orbitSpeed;
            return kept > 0.0 ? 2.0 / (kept * kept) - 1.0 : double.PositiveInfinity;
        }

        /// <summary>
        /// How far round its orbit from where the burn ends the comet comes down, in degrees; NaN when the burn does
        /// not bring it down. The burn's end point becomes the orbit's farthest point; with u the speed left over the
        /// orbit's and the radius ratio ρ, the path meets the ground at cos ν = (ρ u^2 - 1) / (1 - u^2) from its
        /// nearest point, so 180 - ν round from the burn: 180 for a burn that just brings it down, 0 for one that takes
        /// all its speed off.
        /// </summary>
        public virtual double LeadDegrees(double backward, double right, double orbitSpeed, double deorbitDeltaV)
        {
            if (!ComesDown(backward, right, orbitSpeed, deorbitDeltaV))
            {
                return double.NaN;
            }
            double u = orbitSpeed > 0.0 ? SpeedLeft(backward, right, orbitSpeed) / orbitSpeed : 0.0;
            double ratio = RadiusRatio(orbitSpeed, deorbitDeltaV);
            if (!(u > 0.0) || double.IsInfinity(ratio))
            {
                return 0.0;
            }
            double cos = (ratio * u * u - 1.0) / (1.0 - u * u);
            return 180.0 - Math.Acos(Math.Max(-1.0, Math.Min(1.0, cos))) * 180.0 / Math.PI;
        }

        /// <summary>
        /// The direction from the planet's centre where the comet comes down, in the frame <paramref name="position"/>
        /// and <paramref name="travel"/> are given in (both of unit length: where the comet is at the burn's end and
        /// which way it is going). The burn leaves it moving along (V - backward) travel + right x (position x travel),
        /// position x travel being the right of travel seen from above the ground; it lands the lead round from the
        /// burn's end point that way. NaN in each part when it does not come down.
        /// </summary>
        public virtual SkyVector ImpactOffset(SkyVector position, SkyVector travel, double backward, double right, double orbitSpeed, double deorbitDeltaV)
        {
            double lead = LeadDegrees(backward, right, orbitSpeed, deorbitDeltaV);
            if (double.IsNaN(lead))
            {
                return new SkyVector(double.NaN, double.NaN, double.NaN);
            }
            SkyVector toRight = position.Cross(travel);
            SkyVector moving = (travel * (orbitSpeed - backward) + toRight * right).Normalized;
            double angle = lead * Math.PI / 180.0;
            return (position * Math.Cos(angle) + moving * Math.Sin(angle)).Normalized;
        }

        /// <summary>
        /// Where a burn that ends at sky time <paramref name="endSimulationTime"/> brings the comet down: its place and
        /// its way along its orbit then (the orbit's own places, as the sky shows them, CometSkyRules.CometDirection),
        /// the impact direction from <see cref="ImpactOffset"/>, seen as the sky shows it when the comet lands, the
        /// fall's <paramref name="fallSeconds"/> real seconds later, so the ground turns under it as it falls; then the
        /// sky rule puts it on the ground in the disc around the pad (CelestialRules.SkyPoint). Null when it does not
        /// come down.
        /// </summary>
        public virtual FireImpact? Impact(CometSkyRules sky, SkyFrame frame, SkyOrbit orbit, double endSimulationTime, double fallSeconds,
            double backward, double right, double orbitSpeed, double deorbitDeltaV, double padX, double padZ, double radius)
        {
            double lead = LeadDegrees(backward, right, orbitSpeed, deorbitDeltaV);
            if (double.IsNaN(lead))
            {
                return null;
            }
            double anomaly = sky.Anomaly(orbit, frame.PeriodDays, endSimulationTime);
            // The sky turns a body's planet-less-body vector into the direction it is seen in; the comet's own
            // places on its orbit, taken that way, are its position and its way along it.
            SkyVector position = (-sky.OrbitOffset(orbit, anomaly)).Normalized;
            SkyVector travel = (-sky.OrbitOffset(orbit, anomaly + 90.0)).Normalized;
            SkyVector offset = ImpactOffset(position, travel, backward, right, orbitSpeed, deorbitDeltaV);
            SkyVector seen = sky.SceneRotation(frame, endSimulationTime + Math.Max(0.0, fallSeconds) * frame.TimeScale).Rotate(offset).Normalized;
            GroundPoint ground = CelestialRules.Shipped.SkyPoint(padX, padZ, seen.X, seen.Y, seen.Z, radius);
            return new FireImpact(seen, ground, lead);
        }

        /// <summary>
        /// The Δv more, pushed at <paramref name="pushDegrees"/>, that brings the comet down from a burn that has given
        /// this much so far: 0 when it already does, NaN when that push never does (too far to the side, or forward).
        /// The least x with |(V - backward - x cos θ, right + x sin θ)| = V - D.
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
        /// The rules worked through on cases with known answers, and the three defaults held to their derivation.
        /// Returns the first case that does not hold, or null.
        /// </summary>
        public static string Check(FireControl rules)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            CelestialTuning tuning = CelestialTuning.Defaults;
            double V = tuning.OrbitSpeed;
            double D = tuning.DeorbitDeltaV;

            // ---- the defaults' derivation.
            if (tuning.CometLinkWatts != HardestContactWatts)
            {
                return "the watts a comet's link needs are not the game's hardest contacts', 6,000 W";
            }
            if (V != 2.0 * OrbitDistance)
            {
                return "a comet's orbit speed is not the game's own speed down from orbit, twice the map's OrbitDistance";
            }
            double derived = V * (1.0 - Math.Sqrt(2.0 / (1.0 + CometSkyRules.CometOrbitKm / MarsRadiusKm)));
            if (Math.Abs(D - derived) > 0.01 || Math.Abs(RadiusRatio(V, D) - CometSkyRules.CometOrbitKm / MarsRadiusKm) > 0.001)
            {
                return string.Format(c, "the delta-v that brings a comet down is {0} m/s; from Phobos's orbit over Mars's radius it is {1:0.##}", D, derived);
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
            bool medium = rules.Linked(true, 30.0, 7.1, DishFovDegrees, MediumDishWatts, need) && !rules.Linked(true, 30.0, 7.3, DishFovDegrees, MediumDishWatts, need);
            bool large = rules.Linked(true, 30.0, 22.0, DishFovDegrees, LargeDishWatts, need) && !rules.Linked(true, 30.0, 22.2, DishFovDegrees, LargeDishWatts, need);
            bool small = !rules.Linked(true, 30.0, 0.0, DishFovDegrees, SmallDishWatts, need);
            if (!medium || !large || !small)
            {
                return "a Medium dish at full power does not hold the link within 7.2 degrees and no further, a Large one within 22.1, or a Small one holds it at all";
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
                return "a burn in two segments does not give what it gives in one, the mass falling as the fuel burns";
            }
            Push dry = rules.Segment(18400.0, 2, 1000.0, 1.0, 1e6, kg);
            if (Math.Abs(dry.Spent - 1000.0) > 1e-9 || Math.Abs(dry.DeltaV - CelestialRules.Shipped.DeltaVAfter(18400.0, 2, 1000.0, 1e9, kg)) > 1e-9
                || rules.Segment(18400.0, 0, 1000.0, 1.0, 10.0, kg).DeltaV != 0.0 || rules.Segment(18400.0, 2, 1000.0, 0.0, 10.0, kg).Spent != 0.0)
            {
                return "a burn gives past its fuel, or with no engines or no throttle";
            }
            // The worked example: 18.4 t, two engines, 20,000 mol aboard; coming down takes 4,690 mol and 65 s.
            double seconds = rules.SecondsFor(18400.0, 2, 20000.0, 1.0, D, kg);
            Push example = rules.Segment(18400.0, 2, 20000.0, 1.0, seconds, kg);
            if (Math.Abs(seconds - 65.1) > 0.1 || Math.Abs(example.Spent - 4691.0) > 2.0 || Math.Abs(example.DeltaV - D) > 1e-6
                || !double.IsNaN(rules.SecondsFor(18400.0, 2, 100.0, 1.0, D, kg)) || Math.Abs(rules.SecondsFor(18400.0, 2, 20000.0, 0.5, D, kg) - 2.0 * seconds) > 1e-9)
            {
                return string.Format(c, "an 18.4 t comet with two engines comes down in {0:0.0} s on {1:0} mol, expected 65.1 s and 4,691 mol", seconds, example.Spent);
            }

            // ---- coming down, and where along the path.
            if (Math.Abs(rules.Progress(D, 0.0, V, D) - 1.0) > 1e-12 || rules.Progress(0.0, 300.0, V, D) > 0.0 || rules.ComesDown(D * 0.999, 0.0, V, D)
                || Math.Abs(rules.Progress(V, 0.0, V, D) - V / D) > 1e-12)
            {
                return "a backward burn of the delta-v that brings it down is not Progress 1, or a burn to the side counts toward it";
            }
            foreach (var (backward, lead) in new[] { (D, 180.0), (120.0, 134.2), (150.0, 97.6), (200.0, 65.7), (300.0, 28.1), (V, 0.0) })
            {
                double got = rules.LeadDegrees(backward, 0.0, V, D);
                if (!(Math.Abs(got - lead) < 0.1))
                {
                    return string.Format(c, "a burn of {0} m/s backward lands {1:0.##} degrees round its orbit, expected {2}", backward, got, lead);
                }
            }
            if (!double.IsNaN(rules.LeadDegrees(100.0, 0.0, V, D)) || !(rules.LeadDegrees(110.0, 0.0, V, D) > rules.LeadDegrees(111.0, 0.0, V, D)))
            {
                return "a burn short of bringing it down still lands, or a longer burn does not land nearer";
            }
            // 30 degrees to the right at 200 m/s: 96 degrees round, its path turned 24 degrees right; 45 degrees never.
            Along(200.0, 30.0, out double back30, out double right30);
            Along(200.0, 45.0, out double back45, out double right45);
            if (Math.Abs(rules.LeadDegrees(back30, right30, V, D) - 95.8) > 0.1 || !double.IsNaN(rules.LeadDegrees(back45, right45, V, D)))
            {
                return "a push 30 degrees to the right at 200 m/s does not land 95.8 degrees round, or one 45 degrees to the right comes down";
            }

            // ---- which way: comet overhead going west, so its right is north.
            SkyVector up = SkyVector.Up;
            SkyVector west = new SkyVector(-1.0, 0.0, 0.0);
            SkyVector north = SkyVector.Forward;
            SkyVector down = rules.ImpactOffset(up, west, V, 0.0, V, D);
            SkyVector farSide = rules.ImpactOffset(up, west, D, 0.0, V, D);
            SkyVector ahead = rules.ImpactOffset(up, west, 200.0, 0.0, V, D);
            SkyVector righted = rules.ImpactOffset(up, west, back30, right30, V, D);
            double a = 65.7 * Math.PI / 180.0;
            if (!Near(down, up, 1e-9) || !Near(farSide, -up, 1e-9) || Math.Abs(ahead.X + Math.Sin(a)) > 2e-3 || Math.Abs(ahead.Y - Math.Cos(a)) > 2e-3 || Math.Abs(ahead.Z) > 1e-12
                || !(righted.Z > 0.1) || !(righted.X < 0.0))
            {
                return "a burn of all its speed does not land straight below it, one that just brings it down on the far side, one of 200 m/s 66 degrees on along its path, or a push to the right does not move it to the right of its path";
            }

            // ---- on the ground: a sky that does not turn, a polar orbit straight overhead at the burn's end.
            const double R = 5100.0;
            SkyFrame still = new SkyFrame(SkyVector.Up, 90.0, 0.0, 0.0, 1e12, false, 1.0, 1.0);
            SkyOrbit polar = new SkyOrbit(372.0 / 360.0, 90.0, 0.0, 0.0, 1.0, 270.0);
            CometSkyRules sky = CometSkyRules.Shipped;
            if (SkyVector.AngleDegrees(sky.CometDirection(still, polar, 0.0), SkyVector.Up) > 1e-6)
            {
                return "the check's own comet is not overhead at the burn's end";
            }
            FireImpact? straight = rules.Impact(sky, still, polar, 0.0, 50.0, V, 0.0, V, D, 10.0, 20.0, R);
            FireImpact? edge = rules.Impact(sky, still, polar, 0.0, 50.0, D, 0.0, V, D, 10.0, 20.0, R);
            FireImpact? along = rules.Impact(sky, still, polar, 0.0, 50.0, 200.0, 0.0, V, D, 10.0, 20.0, R);
            FireImpact? tooShort = rules.Impact(sky, still, polar, 0.0, 50.0, 100.0, 0.0, V, D, 10.0, 20.0, R);
            double lead200 = rules.LeadDegrees(200.0, 0.0, V, D);
            if (straight == null || edge == null || along == null || tooShort != null
                || Math.Abs(straight.Value.Ground.X - 10.0) > 1e-3 || Math.Abs(straight.Value.Ground.Z - 20.0) > 1e-3
                || Math.Abs(Distance(edge.Value.Ground, 10.0, 20.0) - R) > 1e-3
                || Math.Abs(along.Value.Ground.X - (10.0 - R * lead200 / 180.0)) > 1e-3 || Math.Abs(along.Value.Ground.Z - 20.0) > 1e-3)
            {
                return "on the ground, a burn of all its speed does not land on the pad, one that just brings it down at the disc's edge, one of 200 m/s west of the pad by the lead, or a burn too short lands";
            }
            // The ground turns under it as it falls: a day of 200 s at the pole turns 90 degrees in the 50 s fall, so
            // the landing to the west of the pad comes down to the north of it.
            SkyFrame turning = new SkyFrame(SkyVector.Up, 90.0, 0.0, 0.0, 200.0, false, 1.0, 1.0);
            FireImpact? turned = rules.Impact(sky, turning, polar, 0.0, 50.0, 200.0, 0.0, V, D, 0.0, 0.0, R);
            if (turned == null || Math.Abs(turned.Value.Ground.X) > 1e-3 || Math.Abs(turned.Value.Ground.Z - R * lead200 / 180.0) > 1e-3)
            {
                return string.Format(c, "with the ground turning 90 degrees under it as it falls, it lands at ({0:0.#}, {1:0.#}), expected (0, {2:0.#})",
                    turned?.Ground.X, turned?.Ground.Z, R * lead200 / 180.0);
            }

            // ---- the Δv still needed to come down, for the push in force.
            Along(60.0, 30.0, out double back60, out double right60);
            double more = rules.DeltaVToComeDown(back60, right60, 30.0, V, D);
            Along(60.0 + more, 30.0, out double backAll, out double rightAll);
            if (Math.Abs(rules.DeltaVToComeDown(0.0, 0.0, 0.0, V, D) - D) > 1e-9 || Math.Abs(rules.Progress(backAll, rightAll, V, D) - 1.0) > 1e-9
                || !double.IsNaN(rules.DeltaVToComeDown(0.0, 0.0, 90.0, V, D)) || !double.IsNaN(rules.DeltaVToComeDown(0.0, 0.0, 180.0, V, D))
                || rules.DeltaVToComeDown(200.0, 0.0, 0.0, V, D) != 0.0)
            {
                return "the delta-v still needed to bring it down does not bring it down, along the push in force, or a push to the side or forward is said to";
            }
            return null;
        }

        private static bool Near(SkyVector a, SkyVector b, double tolerance) =>
            Math.Abs(a.X - b.X) <= tolerance && Math.Abs(a.Y - b.Y) <= tolerance && Math.Abs(a.Z - b.Z) <= tolerance;

        private static double Distance(GroundPoint p, double x, double z) => Math.Sqrt((p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z));
    }

    /// <summary>What a segment of a burn gives and spends. A plain struct: net472 has no IsExternalInit.</summary>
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

    /// <summary>Where a burn brings a comet down: the impact's direction as the sky shows it when it lands, the point on the ground, and how far round its orbit.</summary>
    public readonly struct FireImpact
    {
        public readonly SkyVector Seen;
        public readonly GroundPoint Ground;
        public readonly double LeadDegrees;

        public FireImpact(SkyVector seen, GroundPoint ground, double leadDegrees)
        {
            Seen = seen;
            Ground = ground;
            LeadDegrees = leadDegrees;
        }
    }
}
