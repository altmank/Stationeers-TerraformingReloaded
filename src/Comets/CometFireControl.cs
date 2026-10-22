using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using HarmonyLib;
using Objects.Rockets;
using TerraformingReloaded.Patching;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// Ground fire control (docs/COMET-ROCKETS.md, "Ground fire control"): a parked comet's engines run only while a
    /// Satellite dish holds a link with it, by the dish's own pieces (<see cref="FireControl.Linked"/>), and a chip
    /// orders them through two logic values the game leaves unused on a dish, Throttle and Orientation. The host
    /// judges every link and runs every burn, in segments (<see cref="CometBurn"/>); a burn that ends having brought
    /// the comet down hands it to <see cref="CometLand.BringDown"/>, one that ends short leaves it parked with its fuel
    /// spent. Every machine works out the Map motherboard's icon from the links and burns the host sends.
    ///
    /// Main thread for <see cref="Step"/>; the orders are written from the logic tick's thread, and the readouts and
    /// the power draw read what the main thread published.
    /// </summary>
    public static class CometFireControl
    {
        /// <summary>How often the dishes on the ground are gathered again.</summary>
        private const double SlowSeconds = 1.0;

        /// <summary>A dish's order for a comet's engines, as logic wrote it: Throttle 0 to 100, Orientation in degrees.</summary>
        public readonly struct Order
        {
            public readonly double Throttle;
            public readonly double Orientation;

            public Order(double throttle, double orientation)
            {
                Throttle = throttle;
                Orientation = orientation;
            }
        }

        /// <summary>What a dish reads out, as the host found it this frame. A plain struct: net472 has no IsExternalInit.</summary>
        public readonly struct Reading
        {
            /// <summary>The comet it holds a link with, 0 with none.</summary>
            public readonly int CometId;

            /// <summary>The parked comet above the horizon nearest its boresight, 0 with none in view.</summary>
            public readonly int NearestId;

            public readonly int Hash;
            public readonly double AngleDegrees;
            public readonly double HeightDegrees;
            public readonly double Watts;
            public readonly double Ratio;
            public readonly bool Working;
            public readonly double Progress;
            public readonly double Fuel;
            public readonly double Mass;
            public readonly double Thrust;

            public Reading(int cometId, int nearestId, int hash, double angleDegrees, double heightDegrees, double watts, double ratio, bool working, double progress,
                double fuel, double mass, double thrust)
            {
                CometId = cometId;
                NearestId = nearestId;
                Hash = hash;
                AngleDegrees = angleDegrees;
                HeightDegrees = heightDegrees;
                Watts = watts;
                Ratio = ratio;
                Working = working;
                Progress = progress;
                Fuel = fuel;
                Mass = mass;
                Thrust = thrust;
            }

            public bool Linked => CometId != 0;
        }

        /// <summary>What an icon on the Map motherboard stands for.</summary>
        public enum ViewKind
        {
            /// <summary>Linked, not burning: the point under the comet now, the ground track.</summary>
            Under,

            /// <summary>Burning, not yet brought down: where it lands if the burn goes on as ordered until it just comes down.</summary>
            OnceDown,

            /// <summary>Burning and brought down: where it lands if the burn ends now.</summary>
            IfEndedNow,
        }

        /// <summary>One link as this machine draws it on the Map motherboard. A plain struct: net472 has no IsExternalInit.</summary>
        public readonly struct View
        {
            public readonly int CometId;
            public readonly long DishId;
            public readonly ViewKind Kind;
            public readonly double X;
            public readonly double Z;

            /// <summary>OnceDown: real seconds from now until the burn as ordered brings it down. 0 otherwise.</summary>
            public readonly double SecondsToComeDown;

            public readonly double PadX;
            public readonly double PadZ;
            public readonly double Clock;

            public View(int cometId, long dishId, ViewKind kind, double x, double z, double secondsToComeDown, double padX, double padZ, double clock)
            {
                CometId = cometId;
                DishId = dishId;
                Kind = kind;
                X = x;
                Z = z;
                SecondsToComeDown = secondsToComeDown;
                PadX = padX;
                PadZ = padZ;
                Clock = clock;
            }

            public string Name => Kind == ViewKind.IfEndedNow ? "Comet " + CometId + ": lands here if the burn ends now"
                : Kind == ViewKind.OnceDown ? "Comet " + CometId + ": lands here once the burn brings it down"
                : "Comet " + CometId + ": the point under it now";
        }

        /// <summary>A burn that has ended, as the host ended it, for tools/LiveCheck. A plain struct: net472 has no IsExternalInit.</summary>
        public readonly struct Ended
        {
            public readonly int CometId;
            public readonly long DishId;
            public readonly double StartClock;
            public readonly double EndClock;
            public readonly BurnState State;
            public readonly double Progress;
            public readonly bool CameDown;
            public readonly string Why;

            public Ended(int cometId, long dishId, double startClock, double endClock, BurnState state, double progress, bool cameDown, string why)
            {
                CometId = cometId;
                DishId = dishId;
                StartClock = startClock;
                EndClock = endClock;
                State = state;
                Progress = progress;
                CameDown = cameDown;
                Why = why;
            }
        }

        private static readonly ConcurrentDictionary<long, Order> Orders = new ConcurrentDictionary<long, Order>();
        private static readonly List<Ended> EndedBurns = new List<Ended>();
        private static volatile Dictionary<long, Reading> _readings = new Dictionary<long, Reading>();
        private static volatile View[] _views = new View[0];
        private static volatile bool _installed;
        private static long _drawing;
        private static List<SatelliteDish> _dishes = new List<SatelliteDish>();
        private static double _slowAt = double.NegativeInfinity;
        private static AccessTools.FieldRef<SatelliteDish, float> _fov;
        private static int _faults;

        /// <summary>Fire control is installed (Patcher's "comet fire control").</summary>
        public static bool Installed => _installed;

        /// <summary>The dish whose cable network is drawing its whole Setting for the burn in force, 0 with none.</summary>
        public static long Drawing => System.Threading.Interlocked.Read(ref _drawing);

        /// <summary>The icons this machine draws now, one for each link; any thread.</summary>
        public static View[] Views => _views;

        /// <summary>Every burn the host has ended this session, in order; for tools/LiveCheck.</summary>
        public static Ended[] EndedBurnsSoFar()
        {
            lock (EndedBurns)
            {
                return EndedBurns.ToArray();
            }
        }

        /// <summary>A dish's readings as the host last found them; any thread. Null for a dish it has not judged.</summary>
        public static Reading? ReadingOf(long dishId) => _readings.TryGetValue(dishId, out Reading reading) ? reading : (Reading?)null;

        /// <summary>A dish's order, as logic wrote it; none is Throttle 0, Orientation 0.</summary>
        public static Order OrderOf(long dishId) => Orders.TryGetValue(dishId, out Order order) ? order : new Order(0.0, 0.0);

        /// <summary>Every burn under way as this machine sees it now, for the console and tools/LiveCheck.</summary>
        public static BurnView[] Burns()
        {
            CometBurn[] burns = CometMap.Burns;
            List<BurnView> views = new List<BurnView>();
            double now = CometEvent.Clock;
            CelestialTuning tuning = Effective.Celestial;
            foreach (CometBurn burn in burns)
            {
                MapComet comet = CometMap.Find(burn.CometId);
                if (comet == null)
                {
                    continue;
                }
                BurnState state = burn.At(comet, now);
                views.Add(new BurnView(burn, state, FireControl.Shipped.Progress(state.Backward, state.Right, tuning.OrbitSpeed, tuning.DeorbitDeltaV)));
            }
            return views.ToArray();
        }

        /// <summary>Where a comet's burn stands at a moment on the shared clock, by the rule, from this machine's copy; null with no burn.</summary>
        public static BurnState? StateAt(int cometId, double clock)
        {
            CometBurn burn = CometMap.BurnOf(cometId);
            MapComet comet = CometMap.Find(cometId);
            return burn == null || comet == null ? (BurnState?)null : burn.At(comet, clock);
        }

        /// <summary>
        /// Where a comet comes down if its burn ends at a moment on the shared clock, by the rule, from this machine's
        /// copies: what the Map motherboard shows once the burn has brought it down. Null with no burn, one off the
        /// clock, or one that has not brought it down by then.
        /// </summary>
        public static FireImpact? ImpactIfEndedAt(int cometId, double clock)
        {
            CometBurn burn = CometMap.BurnOf(cometId);
            MapComet comet = CometMap.Find(cometId);
            CometSkyBodies.Shown shown = CometSkyBodies.For(cometId);
            SkyFrame? frame = CometSkyBodies.Frame();
            if (burn == null || !burn.OnClock || comet == null || shown == null || frame == null)
            {
                return null;
            }
            CelestialTuning tuning = Effective.Celestial;
            BurnState state = burn.At(comet, clock);
            return FireControl.Shipped.Impact(CometSkyRules.Shipped, frame.Value, shown.Orbit, SimulationTimeAt(clock, frame.Value), tuning.EntryWindowSeconds,
                state.Backward, state.Right, tuning.OrbitSpeed, tuning.DeorbitDeltaV, burn.PadX, burn.PadZ, DiscRadius(tuning));
        }

        // ---- the parts -------------------------------------------------------------------------------------------

        /// <summary>
        /// Patcher's "comet fire control": the landing's parts (CometLand.Apply), the rules' own check, the game's
        /// dish multiplier held to the rule's, and the dish's five patches.
        /// </summary>
        public static void Apply(Harmony harmony)
        {
            string rules = FireControl.Verdict;
            if (rules != null)
            {
                throw new InvalidOperationException("the fire control rules did not pass their own check: " + rules);
            }
            CometLand.Apply();
            MethodInfo share = AccessTools.DeclaredMethod(typeof(SatelliteDish), "DegreesToWattageMultiplierPlaceholder", new[] { typeof(float) });
            if (share == null)
            {
                throw new MissingMethodException("a Satellite dish no longer works out the watts reaching a contact where fire control expects");
            }
            string differs = CompareShare(share, out bool compared);
            if (differs != null)
            {
                throw new InvalidOperationException("the game's dish multiplier is not the rule's: " + differs);
            }
            if (!compared)
            {
                Log.Warn("[TR comet fire] The game's dish multiplier could not be called outside a dish to hold it to the rule's; the rule's is used, as read from the code.");
            }
            ApplyDishPatches(harmony);
            _installed = true;
        }

        /// <summary>The dish's five patches, on their own, so tools/PatchCheck can bind them where the landing's parts are not in.</summary>
        public static void ApplyDishPatches(Harmony harmony)
        {
            Type dish = typeof(SatelliteDish);
            MethodInfo canRead = AccessTools.DeclaredMethod(dish, nameof(SatelliteDish.CanLogicRead), new[] { typeof(LogicType) });
            MethodInfo canWrite = AccessTools.DeclaredMethod(dish, nameof(SatelliteDish.CanLogicWrite), new[] { typeof(LogicType) });
            MethodInfo read = AccessTools.DeclaredMethod(dish, nameof(SatelliteDish.GetLogicValue), new[] { typeof(LogicType) });
            MethodInfo write = AccessTools.DeclaredMethod(dish, nameof(SatelliteDish.SetLogicValue), new[] { typeof(LogicType), typeof(double) });
            MethodInfo power = AccessTools.DeclaredMethod(dish, "GetUsedPower");
            if (canRead == null || canWrite == null || read == null || write == null || power == null || power.ReturnType != typeof(float))
            {
                throw new MissingMethodException("a Satellite dish no longer answers its own logic or works out its power where fire control expects");
            }
            if (AccessTools.Field(dish, "dishFov")?.FieldType == typeof(float))
            {
                _fov = AccessTools.FieldRefAccess<SatelliteDish, float>("dishFov");
            }
            harmony.Patch(canRead, postfix: Body(nameof(CanLogicReadPostfix)));
            harmony.Patch(canWrite, postfix: Body(nameof(CanLogicWritePostfix)));
            harmony.Patch(read, postfix: Body(nameof(GetLogicValuePostfix)));
            harmony.Patch(write, postfix: Body(nameof(SetLogicValuePostfix)));
            harmony.Patch(power, postfix: Body(nameof(GetUsedPowerPostfix)));
        }

        private static HarmonyMethod Body(string name) =>
            new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CometFireControl), name) ?? throw new MissingMethodException(nameof(CometFireControl), name));

        /// <summary>
        /// The game's own multiplier (a dish's DegreesToWattageMultiplierPlaceholder, which reads nothing of its dish)
        /// against <see cref="FireControl.WattsShare"/>, every quarter degree from 0 to 180. Null when they agree, else
        /// where they differ; <paramref name="compared"/> is false when the game's could not be called here.
        /// </summary>
        public static string CompareShare(MethodInfo share, out bool compared)
        {
            compared = false;
            Func<float, float> game;
            try
            {
                game = (Func<float, float>)Delegate.CreateDelegate(typeof(Func<float, float>), null, share);
            }
            catch (Exception)
            {
                return null;
            }
            for (int i = 0; i <= 720; i++)
            {
                float degrees = i / 4f;
                float theirs;
                try
                {
                    theirs = game(degrees);
                }
                catch (Exception)
                {
                    return null;
                }
                double ours = FireControl.Shipped.WattsShare(degrees);
                if (Math.Abs(theirs - ours) > 1e-5 * Math.Max(1.0, Math.Abs(ours)) + 1e-6)
                {
                    return string.Format(CultureInfo.InvariantCulture, "{0} degrees off: the game's {1}, the rule's {2}", degrees, theirs, ours);
                }
            }
            compared = true;
            return null;
        }

        /// <summary>The logic values fire control reads out on a dish.</summary>
        public static bool IsReadout(LogicType type) =>
            IsOrder(type) || type == LogicType.CelestialHash || type == LogicType.Ratio || type == LogicType.Progress || type == LogicType.Fuel
            || type == LogicType.Mass || type == LogicType.Thrust;

        /// <summary>The logic values a chip writes a comet's order with.</summary>
        public static bool IsOrder(LogicType type) => type == LogicType.Throttle || type == LogicType.Orientation;

        private static void CanLogicReadPostfix(SatelliteDish __instance, LogicType logicType, ref bool __result)
        {
            if (!__result && IsReadout(logicType) && Gate.CometsEnabled() && __instance.IsStructureCompleted)
            {
                __result = true;
            }
        }

        private static void CanLogicWritePostfix(SatelliteDish __instance, LogicType logicType, ref bool __result)
        {
            if (!__result && IsOrder(logicType) && Gate.CometsEnabled() && __instance.IsStructureCompleted)
            {
                __result = true;
            }
        }

        private static void SetLogicValuePostfix(SatelliteDish __instance, LogicType logicType, double value)
        {
            if (!IsOrder(logicType) || !Gate.CometsEnabled() || !__instance.IsStructureCompleted)
            {
                return;
            }
            long id = __instance.ReferenceId;
            Order was = OrderOf(id);
            Orders[id] = logicType == LogicType.Throttle ? new Order(Throttle(value), was.Orientation) : new Order(was.Throttle, Orientation(value));
        }

        /// <summary>A Throttle as written, 0 to 100; anything that is not a number is 0.</summary>
        public static double Throttle(double value) => double.IsNaN(value) ? 0.0 : Math.Max(0.0, Math.Min(100.0, value));

        /// <summary>An Orientation as written, turned into -180 to 180; anything that is not a number is 0.</summary>
        public static double Orientation(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return 0.0;
            }
            double turned = ((value % 360.0) + 360.0) % 360.0;
            return turned > 180.0 ? turned - 360.0 : turned;
        }

        private static void GetLogicValuePostfix(SatelliteDish __instance, LogicType logicType, ref double __result)
        {
            if (!IsReadout(logicType) || !Gate.CometsEnabled() || !__instance.IsStructureCompleted)
            {
                return;
            }
            try
            {
                __result = ReadOut(__instance.ReferenceId, logicType);
            }
            catch (Exception e)
            {
                __result = double.NaN;
                Fault("A dish's comet readout could not be worked out: " + e.Message);
            }
        }

        /// <summary>What a dish reads out through one of fire control's logic values; NaN where it holds no link.</summary>
        public static double ReadOut(long dishId, LogicType type)
        {
            Order order = OrderOf(dishId);
            switch (type)
            {
                case LogicType.Throttle:
                    return order.Throttle;
                case LogicType.Orientation:
                    return order.Orientation;
            }
            Reading? found = ReadingOf(dishId);
            if (found == null)
            {
                return double.NaN;
            }
            Reading reading = found.Value;
            if (type == LogicType.Ratio)
            {
                return reading.Ratio;
            }
            if (!reading.Linked)
            {
                return double.NaN;
            }
            switch (type)
            {
                case LogicType.CelestialHash:
                    return reading.Hash;
                case LogicType.Progress:
                    return reading.Progress;
                case LogicType.Fuel:
                    return reading.Fuel;
                case LogicType.Mass:
                    return reading.Mass;
                case LogicType.Thrust:
                    return reading.Thrust;
                default:
                    return double.NaN;
            }
        }

        /// <summary>The dish commanding a burn draws its whole Setting from its cable network, as it does interrogating a trader.</summary>
        private static void GetUsedPowerPostfix(SatelliteDish __instance, ref float __result)
        {
            if (__result >= 0f && __instance.OnOff && __instance.ReferenceId == Drawing && Drawing != 0L && Gate.CometsEnabled())
            {
                __result = Math.Max(__result, __instance.Setting);
            }
        }

        // ---- the world -------------------------------------------------------------------------------------------

        /// <summary>Every world start: nothing of the last world's orders, links or icons is left.</summary>
        internal static void WorldStart()
        {
            Orders.Clear();
            lock (EndedBurns)
            {
                EndedBurns.Clear();
            }
            _readings = new Dictionary<long, Reading>();
            _views = new View[0];
            System.Threading.Interlocked.Exchange(ref _drawing, 0L);
            _dishes = new List<SatelliteDish>();
            _slowAt = double.NegativeInfinity;
        }

        /// <summary>The orders to save: every dish with one that is not Throttle 0, Orientation 0.</summary>
        internal static List<CometDishRecord> OrdersForSave()
        {
            List<CometDishRecord> saved = new List<CometDishRecord>();
            foreach (KeyValuePair<long, Order> order in Orders)
            {
                if (order.Value.Throttle != 0.0 || order.Value.Orientation != 0.0)
                {
                    saved.Add(new CometDishRecord
                    {
                        Id = order.Key,
                        Throttle = order.Value.Throttle.ToString("R", CultureInfo.InvariantCulture),
                        Orientation = order.Value.Orientation.ToString("R", CultureInfo.InvariantCulture),
                    });
                }
            }
            saved.Sort((a, b) => a.Id.CompareTo(b.Id));
            return saved;
        }

        /// <summary>The orders a save holds, each checked as a logic write would be.</summary>
        internal static void OrdersFromSave(List<CometDishRecord> records)
        {
            Orders.Clear();
            foreach (CometDishRecord record in records)
            {
                double throttle = double.TryParse(record.Throttle, NumberStyles.Float, CultureInfo.InvariantCulture, out double t) ? Throttle(t) : 0.0;
                double orientation = double.TryParse(record.Orientation, NumberStyles.Float, CultureInfo.InvariantCulture, out double o) ? Orientation(o) : 0.0;
                Orders[record.Id] = new Order(throttle, orientation);
                Log.Info(string.Format(CultureInfo.InvariantCulture, "[TR comet fire] loaded dish {0}'s order: throttle {1:R}, orientation {2:R}", record.Id, throttle, orientation));
            }
        }

        // ---- every frame -------------------------------------------------------------------------------------------

        /// <summary>Main thread, every frame, on every machine: on the host the links and the burn; everywhere the icons.</summary>
        internal static void Step()
        {
            if (!_installed)
            {
                return;
            }
            SpaceMapNode entry = SpaceMap.Current?.EntryNode;
            if (entry == null || GameManager.GameState != GameState.Running)
            {
                return;
            }
            SkyFrame? frame = CometSkyBodies.Frame();
            if (!Gate.CometsEnabled() || frame == null)
            {
                if (_views.Length > 0 || _readings.Count > 0)
                {
                    _views = new View[0];
                    _readings = new Dictionary<long, Reading>();
                }
                System.Threading.Interlocked.Exchange(ref _drawing, 0L);
                return;
            }
            double now = CometEvent.Clock;
            CelestialTuning tuning = Effective.Celestial;
            if (!NetworkManager.IsClient)
            {
                Command(entry, frame.Value, now, tuning);
            }
            _views = MakeViews(frame.Value, now, tuning);
        }

        /// <summary>The sky's own time at a moment on the shared clock: the sky runs at its time scale of the clock.</summary>
        public static double SimulationTimeAt(double clock, SkyFrame frame) =>
            (OrbitalSimulation.System?.SimulationTimeSeconds ?? 0.0) + (clock - CometEvent.Clock) * frame.TimeScale;

        /// <summary>A parked comet in the sky, as the host judges dishes against it this frame.</summary>
        private readonly struct Parked
        {
            public readonly MapComet Comet;
            public readonly CometSkyBodies.Shown Shown;
            public readonly SkyVector Seen;
            public readonly double Height;

            public Parked(MapComet comet, CometSkyBodies.Shown shown, SkyVector seen, double height)
            {
                Comet = comet;
                Shown = shown;
                Seen = seen;
                Height = height;
            }
        }

        /// <summary>Host: every dish judged, the links published, the burn run.</summary>
        private static void Command(SpaceMapNode entry, SkyFrame frame, double now, CelestialTuning tuning)
        {
            if (now - _slowAt >= SlowSeconds || now < _slowAt)
            {
                _slowAt = now;
                _dishes = Dishes();
            }
            List<Parked> parked = new List<Parked>();
            foreach (CometSkyBodies.Shown shown in CometSkyBodies.All)
            {
                MapComet comet = CometMap.Find(shown.CometId);
                if (comet == null || comet.State != MapCometState.Arrived || shown.Body == null)
                {
                    continue;
                }
                UnityEngine.Vector3 v = shown.Body.WorldVector;
                SkyVector seen = new SkyVector(v.x, v.y, v.z);
                parked.Add(new Parked(comet, shown, seen, CometSkyRules.Shipped.BearingOf(seen).Height));
            }
            List<UnityEngine.Vector3> pads = Pads(entry);
            FireControl rules = FireControl.Shipped;
            Dictionary<long, Reading> readings = new Dictionary<long, Reading>();
            List<FireLink> links = new List<FireLink>();
            Dictionary<long, int> hashes = new Dictionary<long, int>();
            foreach (SatelliteDish dish in _dishes)
            {
                if (dish == null || dish.IsBeingDestroyed)
                {
                    continue;
                }
                UnityEngine.Vector3 f = dish.DishForward;
                SkyVector forward = new SkyVector(f.x, f.y, f.z);
                Parked? best = null;
                double bestAngle = double.PositiveInfinity;
                foreach (Parked one in parked)
                {
                    double angle = SkyVector.AngleDegrees(forward, one.Seen);
                    if (one.Height > 0.0 && angle < bestAngle)
                    {
                        best = one;
                        bestAngle = angle;
                    }
                }
                bool working = dish.IsStructureCompleted && dish.OnOff && dish.Powered && !dish.IsBroken;
                if (best == null)
                {
                    readings[dish.ReferenceId] = new Reading(0, 0, 0, double.NaN, double.NaN, double.NaN, double.NaN, working, double.NaN, double.NaN, double.NaN, double.NaN);
                    continue;
                }
                Parked target = best.Value;
                double fov = _fov != null ? _fov(dish) : FireControl.DishFovDegrees;
                double watts = dish.Setting * rules.WattsShare(bestAngle);
                bool linked = rules.Linked(working, target.Height, bestAngle, fov, dish.Setting, tuning.CometLinkWatts);
                Order order = OrderOf(dish.ReferenceId);
                readings[dish.ReferenceId] = new Reading(linked ? target.Comet.Id : 0, target.Comet.Id, target.Shown.Body.Hash, bestAngle, target.Height, watts,
                    watts / tuning.CometLinkWatts, working, 0.0, double.NaN, double.NaN, FireControl.Thrust(target.Comet.Engines, order.Throttle / 100.0));
                if (linked)
                {
                    UnityEngine.Vector3 at = dish.ThingTransformPosition;
                    NearestPad(pads, at.x, at.z, out double padX, out double padY, out double padZ, at.y);
                    links.Add(new FireLink(dish.ReferenceId, target.Comet.Id, order.Throttle / 100.0, order.Orientation, padX, padY, padZ));
                }
            }
            links.Sort((a, b) => a.DishId.CompareTo(b.DishId));
            CometMap.SetLinks(links.ToArray());
            long drawing = Burn(links, frame, now, tuning);
            System.Threading.Interlocked.Exchange(ref _drawing, drawing);
            // What each linked dish reads out of its comet, the burn in force included.
            Dictionary<long, Reading> filled = new Dictionary<long, Reading>(readings.Count);
            foreach (KeyValuePair<long, Reading> pair in readings)
            {
                Reading r = pair.Value;
                MapComet comet = r.Linked ? CometMap.Find(r.CometId) : null;
                if (comet == null)
                {
                    filled[pair.Key] = r;
                    continue;
                }
                CometBurn burn = CometMap.BurnOf(comet.Id);
                BurnState? state = burn != null ? burn.At(comet, now) : (BurnState?)null;
                double fuel = state?.FuelLeft ?? comet.FuelAtEntry;
                double progress = state == null ? 0.0 : rules.Progress(state.Value.Backward, state.Value.Right, tuning.OrbitSpeed, tuning.DeorbitDeltaV);
                double mass = comet.CometKg + CelestialRules.EngineMassKg * comet.Engines + fuel * comet.FuelKgPerMole;
                filled[pair.Key] = new Reading(r.CometId, r.NearestId, r.Hash, r.AngleDegrees, r.HeightDegrees, r.Watts, r.Ratio, r.Working, progress, fuel, mass, r.Thrust);
            }
            _readings = filled;
        }

        /// <summary>
        /// Host: the burn in force goes on, changes segment, or ends; with none, one starts for the first linked dish,
        /// by id, ordering a Throttle. Returns the dish commanding it, 0 with none.
        /// </summary>
        private static long Burn(List<FireLink> links, SkyFrame frame, double now, CelestialTuning tuning)
        {
            long commanding = 0L;
            foreach (CometBurn found in CometMap.Burns)
            {
                CometBurn burn = found;
                MapComet comet = CometMap.Find(burn.CometId);
                if (comet == null || comet.State != MapCometState.Arrived)
                {
                    CometMap.BurnEnded(burn.CometId, 0.0);
                    continue;
                }
                if (!burn.OnClock)
                {
                    // A burn read from a save, or stopped while comets were off, goes on once its comet is back in the sky.
                    if (CometSkyBodies.For(comet.Id) == null)
                    {
                        continue;
                    }
                    burn = burn.BackOnClock(now);
                    CometMap.BurnChanged(burn);
                    Log.Info(string.Format(CultureInfo.InvariantCulture, "[TR comet fire] comet {0}'s burn goes on from clock {1:R}, {2:R} s into its segment: {3}",
                        comet.Id, now, burn.MarkSeconds, burn.Describe(now)));
                }
                FireLink? commander = Commander(links, comet.Id);
                BurnState state = burn.At(comet, now);
                if (state.FuelOut)
                {
                    End(burn, comet, Math.Min(now, state.FuelOutClock), frame, tuning, "its fuel ran out");
                    continue;
                }
                if (commander == null)
                {
                    End(burn, comet, now, frame, tuning, Why(links, comet.Id));
                    continue;
                }
                FireLink c = commander.Value;
                if (c.DishId != burn.DishId || !c.Throttle.Equals(burn.Throttle) || !c.Orientation.Equals(burn.Orientation) || !c.PadX.Equals(burn.PadX) || !c.PadZ.Equals(burn.PadZ))
                {
                    CometBurn next = burn.Segmented(comet, now, c.DishId, c.Throttle, c.Orientation, c.PadX, c.PadY, c.PadZ);
                    CometMap.BurnChanged(next);
                    Log.Info(string.Format(CultureInfo.InvariantCulture, "[TR comet fire] comet {0}'s burn takes a new segment at clock {1:R}: {2}", comet.Id, now, next.Describe(now)));
                }
                commanding = c.DishId;
            }
            if (CometMap.Burns.Length > 0 || CometLand.Busy())
            {
                return commanding;
            }
            foreach (FireLink link in links)
            {
                MapComet comet = link.Throttle > 0.0 ? CometMap.Find(link.CometId) : null;
                if (comet == null || comet.State != MapCometState.Arrived || comet.Engines <= 0 || !(comet.FuelAtEntry > 0.0) || CometSkyBodies.For(comet.Id) == null)
                {
                    continue;
                }
                CometBurn burn = new CometBurn(comet.Id, link.DishId, link.Throttle, link.Orientation, link.PadX, link.PadY, link.PadZ, 0.0, 0.0, 0.0, 0.0, now, 0.0, now);
                if (CometMap.BurnStarted(burn) == null)
                {
                    Log.Info(string.Format(CultureInfo.InvariantCulture, "[TR comet fire] comet {0}'s burn starts at clock {1:R}, commanded by dish {2}: {3} | {4:R} mol of fuel, {5:R} kg, {6} engines",
                        comet.Id, now, link.DishId, burn.Describe(now), comet.FuelAtEntry, comet.CometKg, comet.Engines));
                    return link.DishId;
                }
            }
            return commanding;
        }

        /// <summary>The dish commanding a comet's engines: the lowest id holding a link with it and ordering a Throttle.</summary>
        private static FireLink? Commander(List<FireLink> links, int cometId)
        {
            foreach (FireLink link in links)
            {
                if (link.CometId == cometId && link.Throttle > 0.0)
                {
                    return link;
                }
            }
            return null;
        }

        private static string Why(List<FireLink> links, int cometId)
        {
            foreach (FireLink link in links)
            {
                if (link.CometId == cometId)
                {
                    return "the order is Throttle 0";
                }
            }
            return "no dish holds the link";
        }

        /// <summary>Host: a burn ends at <paramref name="endClock"/>. Brought down, it comes down; short of that, the comet stays parked with what it burnt gone.</summary>
        private static void End(CometBurn burn, MapComet comet, double endClock, SkyFrame frame, CelestialTuning tuning, string why)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            BurnState state = burn.At(comet, endClock);
            double progress = FireControl.Shipped.Progress(state.Backward, state.Right, tuning.OrbitSpeed, tuning.DeorbitDeltaV);
            Log.Info(string.Format(c, "[TR comet fire] comet {0}'s burn ends at clock {1:R} ({2}) after {3:R} s: backward {4:R} m/s, right {5:R} m/s, Progress {6:R}, {7:R} mol spent, {8:R} left",
                comet.Id, endClock, why, state.Seconds, state.Backward, state.Right, progress, state.Spent, state.FuelLeft));
            if (progress >= 1.0)
            {
                string refused = CometLand.BringDown(comet, endClock, SimulationTimeAt(endClock, frame), state, burn.DishId, burn.PadX, burn.PadY, burn.PadZ, burn.StartClock,
                    "dish " + burn.DishId + "'s burn, " + why);
                if (refused == null)
                {
                    Remember(new Ended(comet.Id, burn.DishId, burn.StartClock, endClock, state, progress, true, why));
                    return;
                }
                Log.Warn("[TR comet fire] Comet " + comet.Id + " could not be brought down (" + refused + "); it stays parked with the fuel the burn spent gone.");
            }
            CometMap.BurnEnded(comet.Id, state.Spent);
            Remember(new Ended(comet.Id, burn.DishId, burn.StartClock, endClock, state, progress, false, why));
            Log.Info(string.Format(c, "[TR comet fire] comet {0} stays parked: the burn did not bring it down; {1:R} mol of fuel left", comet.Id, state.FuelLeft));
        }

        private static void Remember(Ended ended)
        {
            lock (EndedBurns)
            {
                EndedBurns.Add(ended);
            }
        }

        /// <summary>Every Satellite dish on the ground, built or not, by id. Main thread.</summary>
        private static List<SatelliteDish> Dishes()
        {
            List<SatelliteDish> dishes = new List<SatelliteDish>();
            GridController.AllStructuresPool.ForEach((Action<Structure>)(structure =>
            {
                if (structure is SatelliteDish dish && !dish.IsBeingDestroyed)
                {
                    dishes.Add(dish);
                }
            }));
            dishes.Sort((a, b) => a.ReferenceId.CompareTo(b.ReferenceId));
            // A dish's order goes when the dish does; one the game still knows by its id keeps it.
            foreach (long id in Orders.Keys)
            {
                if (!dishes.Exists(d => d.ReferenceId == id) && Referencable.Find<SatelliteDish>(id) == null)
                {
                    Orders.TryRemove(id, out _);
                }
            }
            return dishes;
        }

        // ---- the icons -------------------------------------------------------------------------------------------

        /// <summary>Every machine: one icon for each link the host sent, from the burns it sent, by the rule on the shared clock.</summary>
        private static View[] MakeViews(SkyFrame frame, double now, CelestialTuning tuning)
        {
            FireLink[] links = CometMap.Links;
            if (links.Length == 0)
            {
                return new View[0];
            }
            FireControl rules = FireControl.Shipped;
            double radius = DiscRadius(tuning);
            double simNow = SimulationTimeAt(now, frame);
            List<View> views = new List<View>(links.Length);
            foreach (FireLink link in links)
            {
                MapComet comet = CometMap.Find(link.CometId);
                CometSkyBodies.Shown shown = CometSkyBodies.For(link.CometId);
                if (comet == null || comet.State != MapCometState.Arrived || shown == null)
                {
                    continue;
                }
                CometBurn burn = CometMap.BurnOf(comet.Id);
                if (burn != null && burn.OnClock && burn.DishId == link.DishId)
                {
                    BurnState state = burn.At(comet, now);
                    if (rules.ComesDown(state.Backward, state.Right, tuning.OrbitSpeed, tuning.DeorbitDeltaV))
                    {
                        FireImpact? hit = rules.Impact(CometSkyRules.Shipped, frame, shown.Orbit, simNow, tuning.EntryWindowSeconds, state.Backward, state.Right,
                            tuning.OrbitSpeed, tuning.DeorbitDeltaV, burn.PadX, burn.PadZ, radius);
                        if (hit != null)
                        {
                            views.Add(new View(comet.Id, link.DishId, ViewKind.IfEndedNow, hit.Value.Ground.X, hit.Value.Ground.Z, 0.0, burn.PadX, burn.PadZ, now));
                        }
                        continue;
                    }
                    double more = rules.DeltaVToComeDown(state.Backward, state.Right, burn.Orientation, tuning.OrbitSpeed, tuning.DeorbitDeltaV);
                    double seconds = rules.SecondsFor(comet.CometKg, comet.Engines, state.FuelLeft, burn.Throttle, more, comet.FuelKgPerMole);
                    if (double.IsNaN(seconds))
                    {
                        continue;
                    }
                    FireControl.Along(more, burn.Orientation, out double backward, out double right);
                    FireImpact? once = rules.Impact(CometSkyRules.Shipped, frame, shown.Orbit, simNow + seconds * frame.TimeScale, tuning.EntryWindowSeconds,
                        state.Backward + backward, state.Right + right, tuning.OrbitSpeed, tuning.DeorbitDeltaV, burn.PadX, burn.PadZ, radius);
                    if (once != null)
                    {
                        views.Add(new View(comet.Id, link.DishId, ViewKind.OnceDown, once.Value.Ground.X, once.Value.Ground.Z, seconds, burn.PadX, burn.PadZ, now));
                    }
                    continue;
                }
                SkyVector seen = CometSkyRules.Shipped.CometDirection(frame, shown.Orbit, simNow);
                GroundPoint under = CelestialRules.Shipped.SkyPoint(link.PadX, link.PadZ, seen.X, seen.Y, seen.Z, radius);
                views.Add(new View(comet.Id, link.DishId, ViewKind.Under, under.X, under.Z, 0.0, link.PadX, link.PadZ, now));
            }
            return views.ToArray();
        }

        // ---- the disc and the pads -------------------------------------------------------------------------------

        /// <summary>The disc in force on this world and planet size.</summary>
        public static double DiscRadius(CelestialTuning tuning)
        {
            double curvature = WorldSetting.Current?.Data?.TerrainSettings?.Curvature?.Value ?? 0f;
            double size = CometMap.PlanetSize();
            return tuning.DiscRadiusAt(curvature, size > 0.0 ? size : CelestialRules.StandardPlanetSize);
        }

        /// <summary>Where a rocket comes to rest on each launch pad on the ground under Entry.</summary>
        public static List<UnityEngine.Vector3> Pads(SpaceMapNode entry)
        {
            List<UnityEngine.Vector3> pads = new List<UnityEngine.Vector3>();
            foreach (NodeConnection connection in entry.ChildConnections)
            {
                SpaceMapNode child = connection?.Child;
                if (child?.NodeType == NodeType.LaunchPad && child.Owner != null && !child.Owner.IsOrbital)
                {
                    pads.Add(child.Owner.RocketTransformPosition);
                }
            }
            return pads;
        }

        /// <summary>The pad nearest a point, along the ground, with where a rocket rests on it; the point itself at <paramref name="y"/>, and false, with no pad.</summary>
        public static bool NearestPad(List<UnityEngine.Vector3> pads, double x, double z, out double padX, out double padY, out double padZ, double y = 0.0)
        {
            padX = x;
            padY = y;
            padZ = z;
            double best = double.PositiveInfinity;
            foreach (UnityEngine.Vector3 pad in pads)
            {
                double dx = pad.x - x;
                double dz = pad.z - z;
                double d = dx * dx + dz * dz;
                if (d < best)
                {
                    best = d;
                    padX = pad.x;
                    padY = pad.y;
                    padZ = pad.z;
                }
            }
            return best < double.PositiveInfinity;
        }

        // ---- staging -----------------------------------------------------------------------------------------------

        /// <summary>
        /// Host, main thread (terraform comet down): a burn of this Δv has just ended, from the pad nearest the world's
        /// origin: the fuel the rocket rule says it costs is spent, and the comet comes down where the rule puts that
        /// burn ending now. Null on success, else why not.
        /// </summary>
        internal static string Down(int id, double backward, double right, out string done)
        {
            done = null;
            CultureInfo c = CultureInfo.InvariantCulture;
            if (!_installed)
            {
                return "Fire control is off for this game build: see the log.";
            }
            MapComet comet = CometMap.Find(id);
            if (comet == null || comet.State != MapCometState.Arrived)
            {
                return "Comet " + id + " is not parked at Entry. terraform comet list shows the comets.";
            }
            if (CometSkyBodies.For(id) == null)
            {
                return "Comet " + id + " is not in the sky yet; try again in a moment.";
            }
            if (CometMap.BurnOf(id) != null)
            {
                return "Comet " + id + " is burning now: its dish brings it down, or not, when the burn ends.";
            }
            if (CometLand.Busy())
            {
                return "Another comet is coming down, or its show is still playing.";
            }
            SkyFrame? frame = CometSkyBodies.Frame();
            SpaceMapNode entry = SpaceMap.Current?.EntryNode;
            if (frame == null || entry == null)
            {
                return "There is no sky to bring it down through.";
            }
            CelestialTuning tuning = Effective.Celestial;
            FireControl rules = FireControl.Shipped;
            if (!rules.ComesDown(backward, right, tuning.OrbitSpeed, tuning.DeorbitDeltaV))
            {
                return string.Format(c, "A burn of {0:0.#} m/s backward and {1:0.#} m/s to the right does not bring comet {2} down: it needs a Progress of 1, and that is {3:0.###}.",
                    backward, right, id, rules.Progress(backward, right, tuning.OrbitSpeed, tuning.DeorbitDeltaV));
            }
            double deltaV = Math.Sqrt(backward * backward + right * right);
            double fuel = comet.FuelAtEntry;
            double seconds = rules.SecondsFor(comet.CometKg, comet.Engines, fuel, 1.0, deltaV, comet.FuelKgPerMole);
            if (double.IsNaN(seconds))
            {
                return string.Format(c, "Comet {0}'s fuel cannot give {1:0.#} m/s: its {2:N0} mol and {3} engines give at most {4:0.#} m/s.",
                    id, deltaV, fuel, comet.Engines, CelestialRules.Shipped.DeltaVAfter(comet.CometKg, comet.Engines, fuel, 1e12, comet.FuelKgPerMole));
            }
            Push push = rules.Segment(comet.CometKg, comet.Engines, fuel, 1.0, seconds, comet.FuelKgPerMole);
            double now = CometEvent.Clock;
            NearestPad(Pads(entry), 0.0, 0.0, out double padX, out double padY, out double padZ);
            BurnState state = new BurnState(backward, right, push.Spent, Math.Max(0.0, fuel - push.Spent), seconds, false, double.NaN);
            string refused = CometLand.BringDown(comet, now, SimulationTimeAt(now, frame.Value), state, 0L, padX, padY, padZ, now - seconds, "terraform comet down");
            if (refused != null)
            {
                return "Comet " + id + " could not be brought down: " + refused + ".";
            }
            LandingView landing = Array.Find(CometLand.Falling(), l => l.CometId == id);
            done = string.Format(c, "Comet {0} comes down as a burn of {1:0.#} m/s backward and {2:0.#} m/s to the right ending now would bring it: {3:N0} mol of fuel spent, as {4:0.#} s at full throttle. It lands {5:0.#} degrees round its orbit, at ({6:N0}, {7:N0}), in {8:N0} s.",
                id, backward, right, push.Spent, seconds, landing.LeadDegrees, landing.ImpactX, landing.ImpactZ, landing.FallSeconds);
            return null;
        }

        internal static void Fault(string message)
        {
            if (++_faults <= 5)
            {
                Log.Warn("[TR comet fire] " + message);
            }
        }
    }
}
