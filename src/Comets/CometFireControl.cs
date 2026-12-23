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
    /// Ground fire control (docs/COMET-ROCKETS.md, "Ground fire control" and "Landing on and off the map"): a parked
    /// comet's engines run only while a Satellite dish holds a link with it, by the dish's own pieces
    /// (<see cref="FireControl.Linked"/>), and a chip orders them through two logic values the game leaves unused on a
    /// dish, Throttle and Orientation (a compass bearing). The host judges every link and runs every burn, in stretches
    /// (<see cref="CometBurn"/>); the moment a burn commits the comet to coming down it records the point under the
    /// comet, laid on the map from the commanding dish, and a burn that ends committed hands the comet to
    /// <see cref="CometLand.BringDown"/>, one that ends short leaves it parked with its fuel spent. Every machine works
    /// out the Map motherboard's icon from the links and burns the host sends.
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

            /// <summary>Burning, not yet committed: where it commits if the burn goes on as ordered.</summary>
            OnceDown,

            /// <summary>Burning and committed: where it lands if the burn ends now.</summary>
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

            /// <summary>OnceDown: real seconds from now until the burn as ordered commits it. 0 otherwise.</summary>
            public readonly double SecondsToComeDown;

            /// <summary>Where the dish stands that the point under the comet is laid on the map from.</summary>
            public readonly double DishX;
            public readonly double DishZ;
            public readonly double Clock;

            public View(int cometId, long dishId, ViewKind kind, double x, double z, double secondsToComeDown, double dishX, double dishZ, double clock)
            {
                CometId = cometId;
                DishId = dishId;
                Kind = kind;
                X = x;
                Z = z;
                SecondsToComeDown = secondsToComeDown;
                DishX = dishX;
                DishZ = dishZ;
                Clock = clock;
            }

            public string Name => Kind == ViewKind.IfEndedNow ? "Comet " + CometId + ": lands here if the burn ends now"
                : Kind == ViewKind.OnceDown ? "Comet " + CometId + ": starts down here once the burn commits it"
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
            foreach (CometBurn burn in burns)
            {
                MapComet comet = CometMap.Find(burn.CometId);
                if (comet == null)
                {
                    continue;
                }
                BurnState state = Settled(burn, comet, now);
                views.Add(new BurnView(burn, state, ProgressOf(state)));
            }
            return views.ToArray();
        }

        /// <summary>The Progress a dish reads out for a burn standing here: 1 once the comet is committed, else the rule's.</summary>
        public static double ProgressOf(BurnState state)
        {
            CelestialTuning tuning = Effective.Celestial;
            return state.Committed ? 1.0 : FireControl.Shipped.Progress(state.Backward, state.Right, tuning.OrbitSpeed, tuning.DeorbitDeltaV);
        }

        /// <summary>Where a comet's burn stands at a moment on the shared clock, by the rule, from this machine's copy; null with no burn.</summary>
        public static BurnState? StateAt(int cometId, double clock)
        {
            CometBurn burn = CometMap.BurnOf(cometId);
            MapComet comet = CometMap.Find(cometId);
            return burn == null || comet == null ? (BurnState?)null : Settled(burn, comet, clock);
        }

        /// <summary>
        /// Where a comet comes down if its burn ends at a moment on the shared clock, by the rule, from this machine's
        /// copies: what the Map motherboard shows once the burn has committed it. Null with no burn, one off the clock,
        /// or one that has not committed it by then.
        /// </summary>
        public static GroundPoint? LandingIfEndedAt(int cometId, double clock)
        {
            CometBurn burn = CometMap.BurnOf(cometId);
            MapComet comet = CometMap.Find(cometId);
            if (burn == null || !burn.OnClock || comet == null)
            {
                return null;
            }
            BurnState state = Settled(burn, comet, clock);
            return state.HasCommitPoint ? LandingOf(state, Effective.Celestial) : (GroundPoint?)null;
        }

        /// <summary>Where a committed burn lands, standing as it does: its commitment point moved by its throw through the fall, held to the landing area.</summary>
        public static GroundPoint LandingOf(BurnState state, CelestialTuning tuning) =>
            FireControl.Shipped.Landing(new GroundPoint(state.CommitX, state.CommitZ), state.ThrowEast, state.ThrowNorth, tuning.EntryWindowSeconds, Extent(tuning));

        /// <summary>
        /// Where a burn stands at <paramref name="clock"/>, with the point it committed the comet at when that happened
        /// in the stretch in force: the point under the comet then, laid on the map from the stretch's dish. Every
        /// machine, from its own sky.
        /// </summary>
        internal static BurnState Settled(CometBurn burn, MapComet comet, double clock)
        {
            CelestialTuning tuning = Effective.Celestial;
            BurnState state = burn.At(comet, clock, tuning.OrbitSpeed, tuning.DeorbitDeltaV);
            if (!state.Committed || state.HasCommitPoint || double.IsNaN(state.CommitClock))
            {
                return state;
            }
            SkyFrame? frame = CometSkyBodies.Frame();
            if (frame == null)
            {
                return state;
            }
            double sim = SimulationTimeAt(state.CommitClock, frame.Value);
            return state.WithCommitPoint(PointUnder(comet.Id, burn.DishX, burn.DishZ, frame.Value, sim), sim);
        }

        /// <summary>The point under a parked comet at a sky time, laid on the map from a dish: the sky rule of the map.</summary>
        public static GroundPoint PointUnder(int cometId, double dishX, double dishZ, SkyFrame frame, double simulationTime)
        {
            SkyOrbit orbit = CometSkyBodies.For(cometId)?.Orbit ?? CometSkyBodies.OrbitOf(frame, cometId);
            SkyVector seen = CometSkyRules.Shipped.CometDirection(frame, orbit, simulationTime);
            return FireControl.Shipped.CommitPoint(dishX, dishZ, seen, MapHalf());
        }

        /// <summary>Half a real second either side of a moment: how the way the comet's point is moving is judged.</summary>
        private const double TrackSeconds = 0.5;

        /// <summary>The compass bearing the point under a parked comet is moving on at a moment on the clock, laid on the map from a dish.</summary>
        public static double TrackAt(int cometId, double dishX, double dishZ, SkyFrame frame, double clock)
        {
            SkyOrbit orbit = CometSkyBodies.For(cometId)?.Orbit ?? CometSkyBodies.OrbitOf(frame, cometId);
            SkyVector before = CometSkyRules.Shipped.CometDirection(frame, orbit, SimulationTimeAt(clock - TrackSeconds, frame));
            SkyVector after = CometSkyRules.Shipped.CometDirection(frame, orbit, SimulationTimeAt(clock + TrackSeconds, frame));
            return FireControl.Shipped.TrackBearing(dishX, dishZ, before, after, MapHalf());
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
            CometTelescope.Apply(harmony);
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
            || type == LogicType.Mass || type == LogicType.Thrust || type == LogicType.TargetX || type == LogicType.TargetZ;

        /// <summary>The logic values a chip writes a comet's order with.</summary>
        public static bool IsOrder(LogicType type) => type == LogicType.Throttle || type == LogicType.Orientation;

        [HarmonyPatch(typeof(SatelliteDish), nameof(SatelliteDish.CanLogicRead))]
        private static void CanLogicReadPostfix(SatelliteDish __instance, LogicType logicType, ref bool __result)
        {
            if (!__result && IsReadout(logicType) && Gate.CometsEnabled() && __instance.IsStructureCompleted)
            {
                __result = true;
            }
        }

        [HarmonyPatch(typeof(SatelliteDish), nameof(SatelliteDish.CanLogicWrite))]
        private static void CanLogicWritePostfix(SatelliteDish __instance, LogicType logicType, ref bool __result)
        {
            if (!__result && IsOrder(logicType) && Gate.CometsEnabled() && __instance.IsStructureCompleted)
            {
                __result = true;
            }
        }

        [HarmonyPatch(typeof(SatelliteDish), nameof(SatelliteDish.SetLogicValue))]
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

        /// <summary>An Orientation as written, a compass bearing turned into 0 to 360; anything that is not a number is 0, north.</summary>
        public static double Orientation(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return 0.0;
            }
            if (value >= 0.0 && value < 360.0)
            {
                return value;
            }
            double turned = ((value % 360.0) + 360.0) % 360.0;
            return turned >= 360.0 ? 0.0 : turned;
        }

        [HarmonyPatch(typeof(SatelliteDish), nameof(SatelliteDish.GetLogicValue))]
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
                case LogicType.TargetX:
                case LogicType.TargetZ:
                    View? view = ViewOf(dishId);
                    return view == null ? double.NaN : type == LogicType.TargetX ? view.Value.X : view.Value.Z;
                default:
                    return double.NaN;
            }
        }

        /// <summary>The Map motherboard's icon for a dish's link, as this machine draws it now; null with none.</summary>
        public static View? ViewOf(long dishId)
        {
            foreach (View view in _views)
            {
                if (view.DishId == dishId)
                {
                    return view;
                }
            }
            return null;
        }

        /// <summary>The dish commanding a burn draws its whole Setting from its cable network, as it does interrogating a trader.</summary>
        [HarmonyPatch(typeof(SatelliteDish), "GetUsedPower")]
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
            CometTelescope.Clear();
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
                CometTelescope.Clear();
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
            CometTelescope.Judge(parked.ConvertAll(p => new CometTelescope.Up(p.Comet.Id, p.Seen)), now);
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
                    links.Add(new FireLink(dish.ReferenceId, target.Comet.Id, order.Throttle / 100.0, order.Orientation, at.x, at.y, at.z));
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
                BurnState? state = burn != null ? Settled(burn, comet, now) : (BurnState?)null;
                double fuel = state?.FuelLeft ?? comet.FuelAtEntry;
                double progress = state == null ? 0.0 : ProgressOf(state.Value);
                double mass = comet.CometKg + CelestialRules.EngineMassKg * comet.Engines + fuel * comet.FuelKgPerMole;
                filled[pair.Key] = new Reading(r.CometId, r.NearestId, r.Hash, r.AngleDegrees, r.HeightDegrees, r.Watts, r.Ratio, r.Working, progress, fuel, mass, r.Thrust);
            }
            _readings = filled;
        }

        /// <summary>
        /// Host: the burn in force goes on, commits its comet, changes stretch, or ends; with none, one starts for the
        /// first linked dish, by id, ordering a Throttle. Returns the dish commanding it, 0 with none.
        /// </summary>
        private static long Burn(List<FireLink> links, SkyFrame frame, double now, CelestialTuning tuning)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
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
                    if (double.IsNaN(burn.Track) && !burn.Committed)
                    {
                        burn = burn.WithTrack(TrackAt(comet.Id, burn.DishX, burn.DishZ, frame, now));
                    }
                    CometMap.BurnChanged(burn);
                    Log.Info(string.Format(c, "[TR comet fire] comet {0}'s burn goes on from clock {1:R}, {2:R} s into its stretch: {3}",
                        comet.Id, now, burn.MarkSeconds, burn.Describe(now)));
                }
                BurnState state = Settled(burn, comet, now);
                if (!burn.Committed && state.HasCommitPoint)
                {
                    burn = burn.CommittedAt(comet, now, tuning.OrbitSpeed, tuning.DeorbitDeltaV, new GroundPoint(state.CommitX, state.CommitZ), state.CommitSimulationTime);
                    CometMap.BurnChanged(burn);
                    Log.Info(string.Format(c, "[TR comet fire] comet {0} is committed to coming down at clock {1:R}, at ({2:R}, {3:R}) under it, laid on the map from dish {4} at ({5:R}, {6:R}): {7}",
                        comet.Id, burn.CommitClock, burn.CommitX, burn.CommitZ, burn.DishId, burn.DishX, burn.DishZ, burn.Describe(now)));
                    state = Settled(burn, comet, now);
                }
                FireLink? commander = Commander(links, comet.Id);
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
                FireLink l = commander.Value;
                if (l.DishId != burn.DishId || !l.Throttle.Equals(burn.Throttle) || !l.Orientation.Equals(burn.Orientation) || !l.X.Equals(burn.DishX) || !l.Z.Equals(burn.DishZ))
                {
                    double track = state.Committed ? double.NaN : TrackAt(comet.Id, l.X, l.Z, frame, now);
                    CometBurn next = burn.Segmented(state, now, l.DishId, l.Throttle, l.Orientation, l.X, l.Y, l.Z, track);
                    CometMap.BurnChanged(next);
                    Log.Info(string.Format(c, "[TR comet fire] comet {0}'s burn takes a new stretch at clock {1:R}: {2}", comet.Id, now, next.Describe(now)));
                }
                commanding = l.DishId;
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
                CometBurn burn = CometBurn.Starting(comet.Id, link.DishId, link.Throttle, link.Orientation, link.X, link.Y, link.Z, TrackAt(comet.Id, link.X, link.Z, frame, now), now);
                if (CometMap.BurnStarted(burn) == null)
                {
                    Log.Info(string.Format(c, "[TR comet fire] comet {0}'s burn starts at clock {1:R}, commanded by dish {2}: {3} | {4:R} mol of fuel, {5:R} kg, {6} engines",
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

        /// <summary>Host: a burn ends at <paramref name="endClock"/>. Committed, it comes down; short of that, the comet stays parked with what it burnt gone.</summary>
        private static void End(CometBurn burn, MapComet comet, double endClock, SkyFrame frame, CelestialTuning tuning, string why)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            BurnState state = Settled(burn, comet, endClock);
            double progress = ProgressOf(state);
            Log.Info(string.Format(c, "[TR comet fire] comet {0}'s burn ends at clock {1:R} ({2}) after {3:R} s: backward {4:R} m/s, right {5:R} m/s, Progress {6:R}, {7}, {8:R} mol spent, {9:R} left",
                comet.Id, endClock, why, state.Seconds, state.Backward, state.Right, progress,
                state.Committed ? string.Format(c, "committed at ({0:R}, {1:R}), thrown {2:R} m/s east and {3:R} north", state.CommitX, state.CommitZ, state.ThrowEast, state.ThrowNorth) : "not committed",
                state.Spent, state.FuelLeft));
            if (state.Committed)
            {
                string refused = state.HasCommitPoint
                    ? CometLand.BringDown(comet, endClock, SimulationTimeAt(endClock, frame), state, burn.DishId, burn.DishX, burn.DishY, burn.DishZ, burn.StartClock,
                        "dish " + burn.DishId + "'s burn, " + why)
                    : "the point it was committed at could not be worked out";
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
            double half = MapHalf();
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
                    BurnState state = Settled(burn, comet, now);
                    if (state.Committed)
                    {
                        if (state.HasCommitPoint)
                        {
                            GroundPoint lands = LandingOf(state, tuning);
                            views.Add(new View(comet.Id, link.DishId, ViewKind.IfEndedNow, lands.X, lands.Z, 0.0, burn.DishX, burn.DishZ, now));
                        }
                        continue;
                    }
                    double angle = rules.PushFromTrack(burn.Orientation, burn.Track);
                    double seconds = rules.SecondsToCommit(comet.CometKg, comet.Engines, state.FuelLeft, burn.Throttle, state.Backward, state.Right, angle,
                        tuning.OrbitSpeed, tuning.DeorbitDeltaV, comet.FuelKgPerMole);
                    if (double.IsNaN(seconds))
                    {
                        continue;
                    }
                    GroundPoint once = rules.CommitPoint(burn.DishX, burn.DishZ, CometSkyRules.Shipped.CometDirection(frame, shown.Orbit, simNow + seconds * frame.TimeScale), half);
                    views.Add(new View(comet.Id, link.DishId, ViewKind.OnceDown, once.X, once.Z, seconds, burn.DishX, burn.DishZ, now));
                    continue;
                }
                GroundPoint under = rules.CommitPoint(link.X, link.Z, CometSkyRules.Shipped.CometDirection(frame, shown.Orbit, simNow), half);
                views.Add(new View(comet.Id, link.DishId, ViewKind.Under, under.X, under.Z, 0.0, link.X, link.Z, now));
            }
            return views.ToArray();
        }

        // ---- the map ---------------------------------------------------------------------------------------------

        /// <summary>
        /// The map's half-width on this world, metres: the voxel world's own (VoxelConstants.Offset), which the game
        /// sets from the world's TerrainSettings WorldSize when it loads the terrain.
        /// </summary>
        public static double MapHalf() => TerrainSystem.VoxelConstants.Offset;

        /// <summary>The landing area's half-width on this world: LandingExtentMetres, never less than the map's.</summary>
        public static double Extent(CelestialTuning tuning) => FireControl.LandingExtent(tuning.LandingExtentMetres, MapHalf());

        // ---- staging -----------------------------------------------------------------------------------------------

        /// <summary>
        /// Host, main thread (terraform comet down): a burn has just committed the comet where it is in the sky now,
        /// laid on the map from the world's origin, and has gone on to throw it <paramref name="throwSpeed"/> m/s on
        /// the compass bearing <paramref name="bearing"/>: the fuel the rocket rule says committing it straight back and
        /// then that throw cost is spent, and it comes down where the rule puts that burn ending now. Null on success,
        /// else why not.
        /// </summary>
        internal static string Down(int id, double throwSpeed, double bearing, out string done)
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
            CometSkyBodies.Shown shown = CometSkyBodies.For(id);
            if (shown == null)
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
            if (frame == null || SpaceMap.Current?.EntryNode == null)
            {
                return "There is no sky to bring it down through.";
            }
            if (!(throwSpeed >= 0.0))
            {
                return "The throw is a speed, 0 or more metres a second.";
            }
            double now = CometEvent.Clock;
            double simNow = SimulationTimeAt(now, frame.Value);
            SkyVector seen = CometSkyRules.Shipped.CometDirection(frame.Value, shown.Orbit, simNow);
            double height = CometSkyRules.Shipped.BearingOf(seen).Height;
            if (!(height > 0.0))
            {
                return string.Format(c, "Comet {0} is below the horizon ({1:0.#} degrees), where no dish could reach it; try again when it is up.", id, height);
            }
            CelestialTuning tuning = Effective.Celestial;
            FireControl rules = FireControl.Shipped;
            double deltaV = tuning.DeorbitDeltaV + throwSpeed;
            double fuel = comet.FuelAtEntry;
            double seconds = rules.SecondsFor(comet.CometKg, comet.Engines, fuel, 1.0, deltaV, comet.FuelKgPerMole);
            if (double.IsNaN(seconds))
            {
                return string.Format(c, "Comet {0}'s fuel cannot give {1:0.#} m/s, {2:0.#} to commit it and {3:0.#} to throw it: its {4:N0} mol and {5} engines give at most {6:0.#} m/s.",
                    id, deltaV, tuning.DeorbitDeltaV, throwSpeed, fuel, comet.Engines, CelestialRules.Shipped.DeltaVAfter(comet.CometKg, comet.Engines, fuel, 1e12, comet.FuelKgPerMole));
            }
            Push push = rules.Segment(comet.CometKg, comet.Engines, fuel, 1.0, seconds, comet.FuelKgPerMole);
            double orientation = Orientation(bearing);
            FireControl.Compass(orientation, out double east, out double north);
            GroundPoint commit = rules.CommitPoint(0.0, 0.0, seen, MapHalf());
            BurnState state = new BurnState(tuning.DeorbitDeltaV, 0.0, push.Spent, Math.Max(0.0, fuel - push.Spent), seconds, false, double.NaN,
                true, now, simNow, commit.X, commit.Z, throwSpeed * east, throwSpeed * north);
            string refused = CometLand.BringDown(comet, now, simNow, state, 0L, 0.0, 0.0, 0.0, now - seconds, "terraform comet down");
            if (refused != null)
            {
                return "Comet " + id + " could not be brought down: " + refused + ".";
            }
            LandingView landing = Array.Find(CometLand.Falling(), l => l.CometId == id);
            done = string.Format(c, "Comet {0} comes down as a burn from the world's origin would bring it, committing it now, {1:0.#} degrees up, and throwing it {2:0.#} m/s on a bearing of {3:0.#}: {4:N0} mol of fuel spent, as {5:0.#} s at full throttle. It starts down at ({6:N0}, {7:N0}) and lands at ({8:N0}, {9:N0}) in {10:N0} s.",
                id, height, throwSpeed, orientation, push.Spent, seconds, commit.X, commit.Z, landing.ImpactX, landing.ImpactZ, landing.FallSeconds);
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
