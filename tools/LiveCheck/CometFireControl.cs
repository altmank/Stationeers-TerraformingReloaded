using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using BepInEx.Logging;
using Objects.Rockets;
using TerraformingReloaded.Comets;
using TerraformingReloaded.Patching;
using UnityEngine;

namespace TerraformingReloaded.LiveCheck
{
    /// <summary>
    /// -CometFireControl: comets brought down from the ground by a Satellite dish (docs/COMET-ROCKETS.md, "Ground
    /// fire control" and "Landing on and off the map"). A launch pad and a Small Satellite Dish at its full 200 W, held
    /// on and powered by the driver and pointed by its own angles (LiveDish), against the default CometLinkWatts of
    /// 180 W. Every burn pushes on a compass bearing; to commit a comet the driver pushes straight back along the way
    /// its point is moving on the ground, as a chip would. All through every burn the dish's TargetX and TargetZ must
    /// be the Map motherboard's icon for its link, and NaN with none.
    ///
    /// Phase "make", a new world. Seven comets are made at a site the game's own discovery made, sent, and brought to
    /// Entry at once (terraform comet arrive). Each case takes the next comet that suits it:
    ///   link      on the first: pointed 15 degrees off, no link, the Ratio the dish's own rule gives, TargetX and
    ///             TargetZ NaN; 4.5 degrees off, the link, and 5.5 off, none (it holds within 5 at 200 W); pointed at
    ///             it, the link, its CelestialHash, fuel, mass and thrust read out, and the Map motherboard's point
    ///             under it laid on the map from the dish, read out as TargetX and TargetZ; unpowered, no link;
    ///   idle      Throttle 100 while pointed off: no burn, no fuel spent;
    ///   A         a burn that commits the comet and goes on 3 s: it starts down at the point under it, laid on the map
    ///             from the dish, and lands thrown along its bearing, 50 m for every m/s after it was committed; the
    ///             Map motherboard's icon in the burn's last frame the rule's for a burn ending then;
    ///   B         committed, then the dish turned away 1.5 s into a throw planned for 4: it lands on the same line,
    ///             short of where the throw was going;
    ///   C         Throttle 0 at Progress 0.3: it stays parked, in the sky, with the rule's fuel left;
    ///   H         committed as it sets, a few degrees above the horizon: it starts down near the map's edge;
    ///   O         committed at the highest point of the highest pass to come: it starts down nearest the dish;
    ///   E         committed, then thrown outward past the map's edge: it lands in the band, and nothing breaks there;
    ///   D         committed and 2 s into its throw, the world saved.
    /// Phase "load": D's burn back on the clock once its comet is in the sky, committed where it was, carried on 1 s
    /// and ended: it lands at the rule's point for the burn's record. Phase "vanilla" is CometFireVanilla.
    /// </summary>
    internal sealed class CometFireCheck
    {
        private const uint StartTick = 20;
        private const double StageSeconds = 900.0;
        private const double DishWatts = FireControl.SmallDishWatts;
        private const double OffDegrees = 15.0;
        private const double EdgeInside = 4.5;
        private const double EdgeOutside = 5.5;
        private const double AwayDegrees = 30.0;
        private const double HighEnough = 25.0;
        private const double StillUpLater = 15.0;
        private const double LaterSeconds = 45.0;
        private const double SpareFuel = 30000.0;
        private const double ThrowSecondsA = 3.0;
        private const double LostAfterB = 1.5;
        private const double PlannedB = 4.0;
        private const double ThrowSecondsD = 2.0;
        private const double MoreAfterLoad = 1.0;
        private const double HighestLooksAhead = 1500.0;
        private const double HighestAtLeast = 60.0;
        private const double SettingAtMost = 4.0;
        private const int SettingEngines = 12;

        private readonly ManualLogSource _log;
        private readonly Action<string[]> _command;
        private readonly bool _load;

        private enum Stage { Setup, Parking, Pick, LinkOff, LinkEdge, LinkOn, Unpowered, Repowered, Idle, Burning, Falling, Impact, Band, Clear, Saved, Done }

        private Stage _stage = Stage.Setup;
        private double _stageClock;
        private int _frames;
        private bool _failed;

        private readonly List<int> _comets = new List<int>();
        private readonly HashSet<int> _used = new HashSet<int>();
        private LiveDish _dish;
        private int _case;
        private int _cometId;
        private double _kg;
        private int _engines;
        private double _fuelAtStart;
        private double _bearing;
        private double _track = double.NaN;
        private double _outward = double.NaN;
        private double _off;
        private double _burnSeenAt = double.NaN;
        private double _committedSeenAt = double.NaN;
        private double _highestClock = double.NaN;
        private int _highestComet;
        private CometFireControl.View? _lastIcon;
        private GroundPoint? _lastRule;
        private double _lastIconClock;

        // The dish's TargetX and TargetZ against the Map motherboard's icon, frame by frame through a burn.
        private int _readUnder;
        private int _readBefore;
        private int _readAfter;
        private int _readWrong;
        private string _readWrongWhat;
        private bool _edgeInside;
        private bool _endedAtOnce;
        private double _edgeInsideRatio;

        private CometFireCheck(ManualLogSource log, Action<string[]> command, bool load)
        {
            _log = log;
            _command = command;
            _load = load;
        }

        public static CometFireCheck FromEnvironment(ManualLogSource log, Action<string[]> command)
        {
            string phase = Environment.GetEnvironmentVariable("TR_LIVECHECK_COMETFIRE");
            return phase == "make" || phase == "load" ? new CometFireCheck(log, command, phase == "load") : null;
        }

        private static double Clock => FireRig.Clock;

        private static CultureInfo C => CultureInfo.InvariantCulture;

        private static double Premix => CelestialRules.PremixKgPerMole(Mole.MolarMass(Chemistry.GasType.Methane), Mole.MolarMass(Chemistry.GasType.Oxygen));

        private void Info(string line) => _log.LogInfo("LiveCheck: fire " + line);

        private void Fail(string why)
        {
            if (!_failed)
            {
                _failed = true;
                Info("FAIL " + why);
                _stage = Stage.Done;
            }
        }

        private void Next(Stage stage)
        {
            _stage = stage;
            _stageClock = Clock;
            _frames = 0;
            _around = double.NaN;
        }

        private bool Overdue(string what, double seconds = StageSeconds)
        {
            if (Clock - _stageClock > seconds)
            {
                Fail(what + " did not happen within " + seconds + " s");
                return true;
            }
            return false;
        }

        private const string Cases = "ABCHOED";

        private string Case => _load ? "D" : Cases[_case].ToString();

        // ---- main thread ------------------------------------------------------------------------------

        public void Step()
        {
            if (_stage == Stage.Done || _failed)
            {
                return;
            }
            try
            {
                _frames++;
                _dish?.Hold();
                if (_load)
                {
                    StepLoad();
                }
                else
                {
                    StepMake();
                }
            }
            catch (Exception e)
            {
                Fail("the driver threw: " + e);
            }
        }

        private void StepMake()
        {
            switch (_stage)
            {
                case Stage.Setup when GameManager.GameTickCount >= StartTick && Effective.CometsEnabled:
                    SetUp();
                    break;
                case Stage.Parking:
                    WaitParked();
                    break;
                case Stage.Pick:
                    Pick();
                    break;
                case Stage.LinkOff:
                    LinkOff();
                    break;
                case Stage.LinkEdge:
                    LinkEdge();
                    break;
                case Stage.LinkOn:
                    LinkOn();
                    break;
                case Stage.Unpowered:
                    Unpowered();
                    break;
                case Stage.Repowered:
                    Repowered();
                    break;
                case Stage.Idle:
                    Idle();
                    break;
                case Stage.Burning:
                    Burning();
                    break;
                case Stage.Falling:
                    Falling();
                    break;
                case Stage.Impact:
                    WaitImpact();
                    break;
                case Stage.Band:
                    WaitBand();
                    break;
                case Stage.Clear:
                    WaitClear();
                    break;
                case Stage.Saved when Clock - _stageClock >= 2.0:
                    Info("phase make done");
                    _stage = Stage.Done;
                    break;
            }
        }

        private void SetUp()
        {
            SpaceMap map = SpaceMap.Current;
            CelestialTuning tuning = Effective.Celestial;
            Info(string.Format(C, "parts | fire control {0} | landing {1} | sky body {2} | rules {3} | planet size {4:R} | world {5} | link {6} W (the default {12:R}), orbit {7} m/s, down at {8} m/s | map {9} m from its middle, landing area {10} m, fall {11} s",
                CometFireControl.Installed ? "installed" : "MISSING", CometLand.Installed ? "installed" : "MISSING", CometSkyBodies.Installed ? "installed" : "MISSING",
                FireControl.Verdict ?? CelestialRules.Verdict ?? "pass", CometMap.PlanetSize(), WorldSetting.Current?.Id, tuning.CometLinkWatts,
                tuning.OrbitSpeed, tuning.DeorbitDeltaV, CometFireControl.MapHalf(), CometFireControl.Extent(tuning), tuning.EntryWindowSeconds, FireControl.LinkWattsDerived()));
            if (map?.EntryNode == null || !CometFireControl.Installed || !CometLand.Installed || FireControl.Verdict != null || CelestialRules.Verdict != null)
            {
                Fail("no space map, or a comet part is not installed");
                return;
            }
            if (tuning.CometLinkWatts != FireControl.LinkWattsDerived())
            {
                Fail("the new world's CometLinkWatts is not the default a Small dish is judged against");
                return;
            }
            SpaceMapNode site = FireRig.Discover(map);
            if (site == null)
            {
                Fail("discovery made no site on the map");
                return;
            }
            double route = FireRig.RouteDeltaV(site);
            double premix = Premix;
            int index = CometMap.Sites().IndexOf(site) + 1;
            var made = new (string Amount, string[] Contents, int Engines)[]
            {
                ("100000", new[] { "Water" }, 4),
                ("60000", new[] { "CarbonDioxide" }, 4),
                ("40000", new[] { "Water:50", "CarbonDioxide:50" }, 4),
                ("60000", new[] { "Nitrogen:50", "CarbonDioxide:50" }, SettingEngines),
                ("50000", new[] { "CarbonDioxide" }, 4),
                ("30000", new[] { "Water" }, 4),
                ("80000", new[] { "CarbonDioxide" }, 4),
            };
            foreach (var comet in made)
            {
                HashSet<int> before = new HashSet<int>(CometMap.Views().Select(v => v.Id));
                List<string> args = new List<string> { "comet", "make", index.ToString(C), comet.Amount };
                args.AddRange(comet.Contents);
                string engines = "engines=" + comet.Engines.ToString(C);
                _command(args.Concat(new[] { engines, "fuel=0" }).ToArray());
                CometView probe = CometMap.Views().FirstOrDefault(v => !before.Contains(v.Id));
                if (probe.Id == 0)
                {
                    Fail("the mod's make verb made no comet of " + comet.Amount);
                    return;
                }
                before.Add(probe.Id);
                double fuel = 1.02 * CelestialRules.Shipped.FuelNeeded(probe.CometKg + SpareFuel * premix, comet.Engines, route, premix) + SpareFuel;
                _command(args.Concat(new[] { engines, "fuel=" + fuel.ToString("R", C) }).ToArray());
                int id = CometMap.Views().Select(v => v.Id).FirstOrDefault(i => !before.Contains(i));
                if (id == 0)
                {
                    Fail("the mod's make verb made no comet with fuel");
                    return;
                }
                _command(new[] { "comet", "send", id.ToString(C) });
                _command(new[] { "comet", "arrive", id.ToString(C) });
                _comets.Add(id);
            }
            FireRig.Spawn<LaunchMount>("StructureLaunchMount", new Vector3(300f, 300f, -400f));
            _dish = LiveDish.Spawn(new Vector3(40f, 350f, -40f), out string why, LiveDish.SmallPrefab);
            if (_dish == null)
            {
                Fail(why);
                return;
            }
            int setting = _dish.Setting(DishWatts);
            _dish.Hold();
            string calibrated = _dish.Calibrate(out string line);
            Info(string.Format(C, "set up | comets {0} from {1} ({2:R} delta-v) | dish {3}, Setting {4} | {5}",
                string.Join(",", _comets), site.DisplayName, route, _dish.Id, setting, line));
            if (calibrated != null || setting != (int)DishWatts)
            {
                Fail(calibrated ?? "the Small dish did not take a Setting of 200 W");
                return;
            }
            Next(Stage.Parking);
        }

        private void WaitParked()
        {
            CometView[] views = CometMap.Views();
            if (!_comets.All(id => views.Any(v => v.Id == id && v.State == MapCometState.Arrived) && CometSkyBodies.For(id) != null))
            {
                Overdue("the seven comets parking at Entry and going into the sky");
                return;
            }
            Info("parked | " + string.Join(" | ", _comets.Select(id => string.Format(C, "comet {0} fuel {1:R} kg {2:R} engines {3}", id, views.First(v => v.Id == id).FuelLeft,
                views.First(v => v.Id == id).CometKg, views.First(v => v.Id == id).Engines))));
            _case = 0;
            Next(Stage.Pick);
        }

        // ---- picking a comet that suits the case, and pointing at it ---------------------------------------------

        private Vector3 DishAt => _dish.Dish.ThingTransformPosition;

        /// <summary>Seconds of full throttle a comet as it is parked takes to commit, pushed straight back along its track.</summary>
        private static double CommitSeconds(CometView view) =>
            FireControl.Shipped.SecondsFor(view.CometKg, view.Engines, view.FuelLeft, 1.0, Effective.Celestial.DeorbitDeltaV, Premix);

        /// <summary>The next unused comet that suits the case in hand; 0 while none does.</summary>
        private int Suited()
        {
            CometView[] views = CometMap.Views();
            List<int> free = _comets.Where(i => !_used.Contains(i) && CometSkyBodies.For(i) != null).ToList();
            if (_case == 3)
            {
                // H: one setting, that commits a few degrees above the horizon.
                foreach (int id in free.Where(i => views.First(v => v.Id == i).Engines >= SettingEngines))
                {
                    double tc = CommitSeconds(views.First(v => v.Id == id));
                    double now = FireRig.HeightIn(id, 0.0);
                    double then = FireRig.HeightIn(id, tc + 0.1);
                    if (now > then && then > 1.0 && then <= SettingAtMost - 1.0)
                    {
                        return id;
                    }
                }
                return 0;
            }
            if (_case == 4)
            {
                // O: the highest point of the highest pass to come, the burn started to commit it there.
                if (_highestComet == 0)
                {
                    double best = double.NegativeInfinity;
                    foreach (int id in free.Where(i => views.First(v => v.Id == i).Engines < SettingEngines))
                    {
                        for (double t = 30.0; t <= HighestLooksAhead; t += 1.0)
                        {
                            double h = FireRig.HeightIn(id, t);
                            if (h > best)
                            {
                                best = h;
                                _highestComet = id;
                                _highestClock = Clock + t;
                            }
                        }
                    }
                    Info(string.Format(C, "highest pass | comet {0}, {1:0.###} degrees up at clock {2:R}, {3:0.#} s from now", _highestComet, best, _highestClock, _highestClock - Clock));
                    if (best < HighestAtLeast)
                    {
                        Fail(string.Format(C, "no pass in the next {0} s comes within {1} degrees of overhead (the highest {2:0.#})", HighestLooksAhead, 90.0 - HighestAtLeast, best));
                        return 0;
                    }
                }
                double start = _highestClock - CommitSeconds(views.First(v => v.Id == _highestComet));
                return Clock >= start ? _highestComet : 0;
            }
            foreach (int id in free)
            {
                if (views.First(v => v.Id == id).Engines >= SettingEngines || id == _highestComet)
                {
                    continue;
                }
                if (FireRig.HeightIn(id, 0.0) >= HighEnough && FireRig.HeightIn(id, LaterSeconds) >= StillUpLater)
                {
                    return id;
                }
            }
            return 0;
        }

        private void Pick()
        {
            if (CometLand.Busy())
            {
                Overdue("the last comet's show ending");
                return;
            }
            int id = Suited();
            if (id == 0)
            {
                Overdue("a comet in the sky where case " + Case + " needs it", 1800.0);
                return;
            }
            _cometId = id;
            _used.Add(id);
            CometView before = CometMap.Views().First(v => v.Id == id);
            _kg = before.CometKg;
            _engines = before.Engines;
            _fuelAtStart = before.FuelLeft;
            _off = 0.0;
            _burnSeenAt = double.NaN;
            _committedSeenAt = double.NaN;
            _outward = double.NaN;
            _track = double.NaN;
            _lastIcon = null;
            _lastRule = null;
            _readUnder = 0;
            _readBefore = 0;
            _readAfter = 0;
            _readWrong = 0;
            _readWrongWhat = null;
            Aim(0.0);
            _bearing = FireRig.BackAlongTrack(id, DishAt.x, DishAt.z);
            Order(0.0, _bearing);
            Info(string.Format(C, "case {0} | comet {1} at height {2:0.###} | fuel {3:R} | kg {4:R} | engines {5} | pushing on a bearing of {6:R}, straight back along its track, committing in {7:0.###} s at full throttle",
                Case, id, FireRig.HeightIn(id, 0.0), _fuelAtStart, _kg, _engines, _bearing, CommitSeconds(before)));
            Next(_case == 0 ? Stage.LinkOff : Stage.Burning);
            if (_case != 0)
            {
                Order(100.0, _bearing);
            }
        }

        private void Order(double throttle, double orientation)
        {
            _dish.Dish.SetLogicValue(LogicType.Throttle, throttle);
            _dish.Dish.SetLogicValue(LogicType.Orientation, orientation);
        }

        /// <summary>
        /// The dish pointed at the comet, or <paramref name="off"/> degrees off it, the way round it that keeps every
        /// other parked comet furthest from the boresight (chosen once a stage), so the comet under test stays the one
        /// nearest the boresight and no other is linked by mistake. Returns the angle the dish's own boresight makes
        /// with the comet.
        /// </summary>
        private double Aim(double off)
        {
            SkyVector comet = FireRig.SeenNow(_cometId);
            if (off == 0.0)
            {
                return _dish.Point(comet);
            }
            if (double.IsNaN(_around))
            {
                _around = ClearestAround(comet, off, out _clearance);
            }
            _dish.Point(OffBy(comet, off, _around));
            return _dish.Off(comet);
        }

        private double _around = double.NaN;
        private double _clearance = double.NaN;

        /// <summary>A direction <paramref name="off"/> degrees from <paramref name="comet"/>, <paramref name="around"/> degrees round it from the horizontal.</summary>
        private static SkyVector OffBy(SkyVector comet, double off, double around)
        {
            SkyVector c = comet.Normalized;
            SkyVector side = c.Cross(SkyVector.Up);
            side = side.Length > 1e-6 ? side.Normalized : c.Cross(SkyVector.Right).Normalized;
            SkyVector lift = side.Cross(c).Normalized;
            double o = off * Math.PI / 180.0;
            double a = around * Math.PI / 180.0;
            return c * Math.Cos(o) + (side * Math.Cos(a) + lift * Math.Sin(a)) * Math.Sin(o);
        }

        /// <summary>The way round the comet, every 15 degrees, that keeps the boresight above the horizon and furthest from every other parked comet up.</summary>
        private double ClearestAround(SkyVector comet, double off, out double clearance)
        {
            List<SkyVector> others = _comets.Where(id => id != _cometId && CometSkyBodies.For(id) != null).Select(FireRig.SeenNow)
                .Where(v => CometSkyRules.Shipped.BearingOf(v).Height > 0.0).ToList();
            double best = 0.0;
            clearance = double.NegativeInfinity;
            for (double around = 0.0; around < 360.0; around += 15.0)
            {
                SkyVector b = OffBy(comet, off, around);
                if (CometSkyRules.Shipped.BearingOf(b).Height < 2.0)
                {
                    continue;
                }
                double nearest = others.Count == 0 ? 180.0 : others.Min(v => SkyVector.AngleDegrees(b, v));
                if (nearest > clearance)
                {
                    clearance = nearest;
                    best = around;
                }
            }
            return best;
        }

        private CometFireControl.Reading? Reading() => CometFireControl.ReadingOf(_dish.Id);

        // ---- the link ------------------------------------------------------------------------------------------

        private void LinkOff()
        {
            double off = Aim(OffDegrees);
            CometFireControl.Reading? r = Reading();
            // The host gathers the dishes on the ground once a second, so a dish just built has no reading for up to that.
            if (_frames < 4 || r == null)
            {
                Overdue("dish " + _dish.Id + "'s first reading", 10.0);
                return;
            }
            double expected = DishWatts * FireControl.Shipped.WattsShare(off) / Effective.Celestial.CometLinkWatts;
            double ratio = _dish.Dish.GetLogicValue(LogicType.Ratio);
            bool readable = _dish.Dish.CanLogicRead(LogicType.Ratio) && _dish.Dish.CanLogicRead(LogicType.CelestialHash) && _dish.Dish.CanLogicWrite(LogicType.Throttle)
                && _dish.Dish.CanLogicWrite(LogicType.Orientation);
            readable = readable && _dish.Dish.CanLogicRead(LogicType.TargetX) && _dish.Dish.CanLogicRead(LogicType.TargetZ);
            bool noTarget = double.IsNaN(_dish.Dish.GetLogicValue(LogicType.TargetX)) && double.IsNaN(_dish.Dish.GetLogicValue(LogicType.TargetZ));
            bool pass = r != null && !r.Value.Linked && r.Value.NearestId == _cometId && Math.Abs(r.Value.AngleDegrees - off) < 0.2 && Math.Abs(ratio - expected) < 0.01
                && expected < 1.0 && double.IsNaN(_dish.Dish.GetLogicValue(LogicType.CelestialHash)) && readable && noTarget && _clearance > off;
            Info(string.Format(C, "link off {0} | comet {1} | the dish {2:0.###} deg off it (judged {3:0.###}) | Ratio {4:R}, the dish's rule {5:R} | CelestialHash {6} | TargetX {9:R} TargetZ {10:R} | linked {7} | logic readable and writable {8} | the nearest comet to the boresight {11}, the nearest other {12:0.###} deg off it",
                pass ? "PASS" : "FAIL", _cometId, off, r?.AngleDegrees, ratio, expected, _dish.Dish.GetLogicValue(LogicType.CelestialHash), r?.Linked, readable,
                _dish.Dish.GetLogicValue(LogicType.TargetX), _dish.Dish.GetLogicValue(LogicType.TargetZ), r?.NearestId, _clearance));
            if (!pass)
            {
                Fail("a dish 15 degrees off a comet holds the link, or reads out what the dish's own rule does not give");
                return;
            }
            _edgeInside = false;
            Next(Stage.LinkEdge);
        }

        /// <summary>The Small dish at 200 W against 180 W: 4.5 degrees off it holds the link, 5.5 off it does not.</summary>
        private void LinkEdge()
        {
            double want = _edgeInside ? EdgeOutside : EdgeInside;
            double off = Aim(want);
            if (_frames < 4)
            {
                return;
            }
            CometFireControl.Reading? r = Reading();
            double ratio = _dish.Dish.GetLogicValue(LogicType.Ratio);
            double expected = DishWatts * FireControl.Shipped.WattsShare(off) / Effective.Celestial.CometLinkWatts;
            bool shouldLink = !_edgeInside;
            bool right = r != null && r.Value.Linked == shouldLink && r.Value.NearestId == _cometId && Math.Abs(r.Value.AngleDegrees - off) < 0.2 && Math.Abs(ratio - expected) < 0.01
                && (shouldLink ? expected > 1.0 : expected < 1.0);
            if (!right)
            {
                Info(string.Format(C, "link edge FAIL | comet {0} | the dish {1:0.###} deg off it (judged {2:0.###}) | Ratio {3:R}, the dish's rule {4:R} | linked {5}, expected {6}",
                    _cometId, off, r?.AngleDegrees, ratio, expected, r?.Linked, shouldLink));
                Fail("a Small dish at 200 W did not hold the link within 5 degrees of a comet, or held it further off");
                return;
            }
            if (!_edgeInside)
            {
                _edgeInside = true;
                _edgeInsideRatio = ratio;
                _frames = 0;
                return;
            }
            Info(string.Format(C, "link edge PASS | comet {0} | Small dish at {1:R} W against {2:R} W: {3} deg off, the link, Ratio {4:R}; {5:0.###} deg off, none, Ratio {6:R}",
                _cometId, DishWatts, Effective.Celestial.CometLinkWatts, EdgeInside, _edgeInsideRatio, off, ratio));
            Next(Stage.LinkOn);
        }

        private void LinkOn()
        {
            double off = Aim(0.0);
            if (_frames < 4)
            {
                return;
            }
            CometFireControl.Reading? r = Reading();
            CometSkyBodies.Shown shown = CometSkyBodies.For(_cometId);
            CometView view = CometMap.Views().First(v => v.Id == _cometId);
            double mass = view.CometKg + CelestialRules.EngineMassKg * view.Engines + view.FuelLeft * Premix;
            double ratio = _dish.Dish.GetLogicValue(LogicType.Ratio);
            double hash = _dish.Dish.GetLogicValue(LogicType.CelestialHash);
            double fuel = _dish.Dish.GetLogicValue(LogicType.Fuel);
            double readMass = _dish.Dish.GetLogicValue(LogicType.Mass);
            double thrust = _dish.Dish.GetLogicValue(LogicType.Thrust);
            double progress = _dish.Dish.GetLogicValue(LogicType.Progress);
            CometFireControl.View icon = CometFireControl.Views.FirstOrDefault(v => v.CometId == _cometId && v.DishId == _dish.Id && v.Kind == CometFireControl.ViewKind.Under);
            SkyFrame? frame = CometSkyBodies.Frame();
            GroundPoint under = frame == null || icon.CometId != _cometId ? new GroundPoint(double.NaN, double.NaN)
                : CometFireControl.PointUnder(_cometId, icon.DishX, icon.DishZ, frame.Value, CometFireControl.SimulationTimeAt(icon.Clock, frame.Value));
            double targetX = _dish.Dish.GetLogicValue(LogicType.TargetX);
            double targetZ = _dish.Dish.GetLogicValue(LogicType.TargetZ);
            bool drawn = icon.CometId == _cometId && FireRig.Apart(icon.X, icon.Z, under.X, under.Z) < 1e-6 && FireRig.OnTheMap(icon.X, icon.Z)
                && Math.Abs(icon.DishX - DishAt.x) < 1e-3 && Math.Abs(icon.DishZ - DishAt.z) < 1e-3 && targetX == icon.X && targetZ == icon.Z;
            bool pass = r != null && r.Value.Linked && r.Value.CometId == _cometId && off < 2.0 && Math.Abs(ratio - DishWatts / Effective.Celestial.CometLinkWatts) < 1e-9
                && hash == shown.Body.Hash && fuel == view.FuelLeft && Math.Abs(readMass - mass) < 1e-6 * mass && thrust == 0.0 && progress == 0.0 && drawn && CometFireControl.Burns().Length == 0;
            Info(string.Format(C, "link on {0} | comet {1} | the dish {2:0.######} deg off it | Ratio {3:R} | CelestialHash {4:R}, the body's {5} | Fuel {6:R} (the comet's {7:R}) | Mass {8:R} (by its parts {9:R}) | Thrust {10:R} at Throttle 0 | Progress {11:R} | the Map motherboard's point under it ({12:R}, {13:R}), the map's sky rule from the dish ({14:R}, {15:R}), the dish's TargetX and TargetZ ({17:R}, {18:R}): {16}",
                pass ? "PASS" : "FAIL", _cometId, off, ratio, hash, shown.Body.Hash, fuel, view.FuelLeft, readMass, mass, thrust, progress, icon.X, icon.Z, under.X, under.Z,
                drawn ? "there" : "MISSING OR ELSEWHERE", targetX, targetZ));
            if (!pass)
            {
                Fail("a Small dish pointed at a comet at 200 W does not hold the link, or reads out what is not the comet's, or the Map motherboard does not draw the point under it from the dish, or TargetX and TargetZ are not that point");
                return;
            }
            _dish.Power(false);
            Next(Stage.Unpowered);
        }

        private void Unpowered()
        {
            Aim(0.0);
            if (_frames < 4)
            {
                return;
            }
            CometFireControl.Reading? r = Reading();
            bool pass = r != null && !r.Value.Linked && !r.Value.Working && !_dish.Dish.Powered && double.IsNaN(_dish.Dish.GetLogicValue(LogicType.CelestialHash))
                && double.IsNaN(_dish.Dish.GetLogicValue(LogicType.TargetX)) && double.IsNaN(_dish.Dish.GetLogicValue(LogicType.TargetZ));
            Info(string.Format(C, "link unpowered {0} | comet {1} | the dish powered {2}, pointed {3:0.######} deg off | linked {4}", pass ? "PASS" : "FAIL", _cometId, _dish.Dish.Powered,
                _dish.Off(FireRig.SeenNow(_cometId)), r?.Linked));
            if (!pass)
            {
                Fail("an unpowered dish holds the link");
                return;
            }
            _dish.Power(true);
            Next(Stage.Repowered);
        }

        private void Repowered()
        {
            Aim(0.0);
            CometFireControl.Reading? r = Reading();
            if (r == null || !r.Value.Linked)
            {
                Overdue("the link back once the dish is powered", 30.0);
                return;
            }
            Info(string.Format(C, "link repowered PASS | comet {0} | linked again {1:0.###} s after its power came back", _cometId, Clock - _stageClock));
            _bearing = FireRig.BackAlongTrack(_cometId, DishAt.x, DishAt.z);
            Order(100.0, _bearing);
            Next(Stage.Idle);
        }

        private void Idle()
        {
            Aim(OffDegrees);
            if (Clock - _stageClock < 2.0)
            {
                return;
            }
            CometView view = CometMap.Views().First(v => v.Id == _cometId);
            bool pass = CometFireControl.Burns().Length == 0 && view.FuelLeft == _fuelAtStart && Reading()?.Linked == false
                && _dish.Dish.GetLogicValue(LogicType.Throttle) == 100.0 && _dish.Dish.GetLogicValue(LogicType.Orientation) == _bearing;
            Info(string.Format(C, "no link no burn {0} | comet {1} | Throttle {2:R}, Orientation {3:R} on the dish 15 deg off for {4:0.#} s | burns {5} | fuel {6:R}, was {7:R}",
                pass ? "PASS" : "FAIL", _cometId, _dish.Dish.GetLogicValue(LogicType.Throttle), _dish.Dish.GetLogicValue(LogicType.Orientation), Clock - _stageClock,
                CometFireControl.Burns().Length, view.FuelLeft, _fuelAtStart));
            if (!pass)
            {
                Fail("the comet's engines ran, or its fuel was spent, with no dish holding the link");
                return;
            }
            _bearing = FireRig.BackAlongTrack(_cometId, DishAt.x, DishAt.z);
            Order(100.0, _bearing);
            Next(Stage.Burning);
        }

        // ---- the burn ------------------------------------------------------------------------------------------

        private void Burning()
        {
            Aim(_off);
            BurnView burn = CometFireControl.Burns().FirstOrDefault(b => b.CometId == _cometId);
            if (burn.CometId != _cometId)
            {
                if (!double.IsNaN(_burnSeenAt))
                {
                    Fail("comet " + _cometId + "'s burn ended before the driver ended it");
                    return;
                }
                Overdue("comet " + _cometId + "'s burn starting", 30.0);
                return;
            }
            if (double.IsNaN(_burnSeenAt))
            {
                _burnSeenAt = Clock;
                _track = burn.Track;
                Info(string.Format(C, "burn {0} started | comet {1} | dish {2} at ({3:R}, {4:R}) | throttle {5:R} | bearing {6:R} | track {7:R} | at clock {8:R}", Case, _cometId, burn.DishId,
                    burn.DishX, burn.DishZ, burn.Throttle, burn.Orientation, burn.Track, burn.StartClock));
                if (burn.DishId != _dish.Id || burn.Throttle != 1.0 || burn.Orientation != _bearing || Math.Abs(FireControl.Half(burn.Track + 180.0 - _bearing)) > 2.0)
                {
                    Fail("the burn is not commanded by the dish, at its Throttle and bearing, pushing back along the comet's track");
                    return;
                }
            }
            if (FireRig.HeightIn(_cometId, 0.0) < (_case == 3 ? 0.5 : 3.0))
            {
                Fail("comet " + _cometId + " set before its case was done");
                return;
            }
            double progress = burn.Progress;
            bool committed = burn.Now.Committed;
            if (committed && double.IsNaN(_committedSeenAt))
            {
                _committedSeenAt = Clock;
                Info(string.Format(C, "committed {0} | comet {1} | at clock {2:R}, at ({3:R}, {4:R}) | the dish reads Progress {5:R}", Case, _cometId, burn.Now.CommitClock, burn.Now.CommitX,
                    burn.Now.CommitZ, _dish.Dish.GetLogicValue(LogicType.Progress)));
            }
            CometFireControl.View icon = CometFireControl.Views.FirstOrDefault(v => v.CometId == _cometId);
            if (icon.CometId == _cometId)
            {
                _lastIcon = icon;
                _lastIconClock = icon.Clock;
                _lastRule = CometFireControl.LandingIfEndedAt(_cometId, icon.Clock);
            }
            ReadTarget();
            switch (_case)
            {
                case 0 when committed && Clock - _committedSeenAt >= ThrowSecondsA:
                    Order(0.0, _bearing);
                    Next(Stage.Falling);
                    break;
                case 1 when committed && Clock - _committedSeenAt >= LostAfterB:
                    _off = AwayDegrees;
                    Aim(_off);
                    Next(Stage.Falling);
                    break;
                case 2 when progress >= 0.3:
                    Order(0.0, _bearing);
                    Next(Stage.Falling);
                    break;
                case 3 when committed:
                case 4 when committed:
                    Order(0.0, _bearing);
                    Next(Stage.Falling);
                    break;
                case 5 when committed:
                    if (double.IsNaN(_outward))
                    {
                        // Thrown outward from the middle of the map, far enough past its edge to land in the band.
                        double px = burn.Now.CommitX;
                        double pz = burn.Now.CommitZ;
                        _outward = Math.Abs(px) + Math.Abs(pz) > 1.0 ? FireControl.BearingOf(px, pz) : 90.0;
                        Order(100.0, _outward);
                        Info(string.Format(C, "thrown outward {0} | comet {1} | from ({2:R}, {3:R}) on a bearing of {4:R}, {5:N0} m to the map's edge", Case, _cometId, px, pz, _outward,
                            FireControl.Shipped.ToEdge(px, pz, _outward, CometFireControl.MapHalf())));
                        break;
                    }
                    double needed = (FireControl.Shipped.ToEdge(burn.Now.CommitX, burn.Now.CommitZ, _outward, CometFireControl.MapHalf()) + 600.0) / Effective.Celestial.EntryWindowSeconds;
                    if (burn.Now.Thrown >= needed)
                    {
                        Order(0.0, _outward);
                        Next(Stage.Falling);
                    }
                    break;
                case 6 when !_load && committed && Clock - _committedSeenAt >= ThrowSecondsD:
                    Save(burn);
                    break;
                case 6 when _load && Clock - _burnSeenAt >= MoreAfterLoad:
                    Order(0.0, _bearing);
                    Next(Stage.Falling);
                    break;
            }
        }

        /// <summary>The dish's TargetX and TargetZ this frame: the Map motherboard's icon for its link, NaN with none.</summary>
        private void ReadTarget()
        {
            CometFireControl.View? mine = CometFireControl.ViewOf(_dish.Id);
            double x = _dish.Dish.GetLogicValue(LogicType.TargetX);
            double z = _dish.Dish.GetLogicValue(LogicType.TargetZ);
            bool same = mine == null ? double.IsNaN(x) && double.IsNaN(z) : x == mine.Value.X && z == mine.Value.Z;
            if (!same)
            {
                _readWrong++;
                _readWrongWhat = _readWrongWhat ?? string.Format(C, "TargetX {0:R} TargetZ {1:R} against the icon {2}", x, z,
                    mine == null ? "none" : string.Format(C, "{0} ({1:R}, {2:R})", mine.Value.Kind, mine.Value.X, mine.Value.Z));
                return;
            }
            if (mine == null)
            {
                return;
            }
            switch (mine.Value.Kind)
            {
                case CometFireControl.ViewKind.OnceDown:
                    _readBefore++;
                    break;
                case CometFireControl.ViewKind.IfEndedNow:
                    _readAfter++;
                    break;
                default:
                    _readUnder++;
                    break;
            }
        }

        /// <summary>The frames the dish's TargetX and TargetZ were judged in through this burn, for its line.</summary>
        private string ReadLine() => string.Format(C, "TargetX and TargetZ the icon's in {0} frames ({1} under it, {2} where it commits, {3} where it lands), {4} not{5}",
            _readUnder + _readBefore + _readAfter, _readUnder, _readBefore, _readAfter, _readWrong, _readWrongWhat == null ? "" : ": " + _readWrongWhat);

        private void Falling()
        {
            Aim(_off);
            CometFireControl.Ended ended = CometFireControl.EndedBurnsSoFar().LastOrDefault(e => e.CometId == _cometId);
            if (ended.CometId != _cometId)
            {
                Overdue("comet " + _cometId + "'s burn ending", 10.0);
                return;
            }
            if (_case == 2 && !_load)
            {
                JudgeParked(ended);
                return;
            }
            LandingView l = CometLand.Falling().FirstOrDefault(x => x.CometId == _cometId);
            if (l.CometId != _cometId)
            {
                Fail("comet " + _cometId + "'s burn ended (" + ended.Why + ", Progress " + ended.Progress.ToString("R", C) + ") and it is not falling");
                return;
            }
            JudgeLanding(ended, l);
        }

        /// <summary>The burn and the landing against the rule, from the comet as it was before the burn and the burn's own record.</summary>
        private void JudgeLanding(CometFireControl.Ended ended, LandingView l)
        {
            CelestialTuning tuning = Effective.Celestial;
            double kg = Premix;
            double T = tuning.EntryWindowSeconds;
            double half = CometFireControl.MapHalf();
            GroundPoint commit = FireRig.RuleCommitPoint(l, out double height);
            GroundPoint lands = FireRig.RuleLanding(l, commit);
            double thrownBearing = FireRig.ThrowBearing(l, out double thrown);
            double off = FireRig.Apart(lands.X, lands.Z, l.ImpactX, l.ImpactZ);
            double fromCommit = FireRig.Apart(l.ImpactX, l.ImpactZ, l.CommitX, l.CommitZ);
            double fromDish = FireRig.Apart(l.CommitX, l.CommitZ, l.DishX, l.DishZ);
            double toEdgeAlong = FireControl.Shipped.ToEdge(l.DishX, l.DishZ, FireControl.BearingOf(l.CommitX - l.DishX, l.CommitZ - l.DishZ), half);
            bool atEdge = Math.Max(Math.Abs(l.ImpactX), Math.Abs(l.ImpactZ)) >= l.Extent - 0.05;
            // Committing: the push on its bearing taken against the track the burn was given, by the rule's own Δv still needed.
            double angle = FireControl.Shipped.PushFromTrack(_bearing, _track);
            double toCommit = FireControl.Shipped.DeltaVToComeDown(0.0, 0.0, angle, tuning.OrbitSpeed, tuning.DeorbitDeltaV);
            FireControl.Along(toCommit, angle, out double backward, out double right);
            double atCommit = _engines * CelestialRules.EngineMolesPerSecond * FireControl.Shipped.SecondsFor(_kg, _engines, _fuelAtStart, 1.0, toCommit, kg);
            double ruleThrow = FireRig.RuleDeltaV(_kg, _engines, _fuelAtStart - atCommit, l.Spent - atCommit, kg);
            double ruleAll = FireRig.RuleDeltaV(_kg, _engines, _fuelAtStart, l.Spent, kg);
            bool record = l.Backward == ended.State.Backward && l.Right == ended.State.Right && l.Spent == ended.State.Spent && l.DishId == _dish.Id
                && l.ThrowEast == ended.State.ThrowEast && l.ThrowNorth == ended.State.ThrowNorth && l.CommitX == ended.State.CommitX && l.CommitZ == ended.State.CommitZ;
            bool committedRight = FireRig.Apart(commit.X, commit.Z, l.CommitX, l.CommitZ) <= 1e-6 && FireRig.OnTheMap(l.CommitX, l.CommitZ) && height > 0.0
                && Math.Abs(l.Backward - backward) <= 1e-6 * tuning.DeorbitDeltaV && Math.Abs(l.Right - right) <= 1e-6 * tuning.DeorbitDeltaV
                && l.MapHalf == half && l.Extent == CometFireControl.Extent(tuning);
            bool burn = Math.Abs(l.FuelLeft - (_fuelAtStart - l.Spent)) <= 1e-9 * Math.Max(1.0, _fuelAtStart) && ended.Progress == 1.0 && ended.CameDown
                && (_case == 5 ? thrown <= ruleAll - toCommit + 1e-6 * ruleAll : Math.Abs(toCommit + thrown - ruleAll) <= 1e-6 * ruleAll);
            // One bearing all through for A, B, H, O and D: the throw is all the rocket rule gave after the commitment, along it.
            bool straight = _case == 5 || (Math.Abs(thrown - ruleThrow) <= 1e-6 * Math.Max(1.0, ruleThrow) && (thrown < 1e-6 || Math.Abs(FireControl.Half(thrownBearing - _bearing)) < 1e-6));
            bool fall = Math.Abs(l.FallSeconds - T) < 1e-9 && Math.Abs(l.ImpactClock - (ended.EndClock + l.FallSeconds)) < 1e-6
                && CometLand.EventFor(_cometId, out double eventClock, out Vector3 eventImpact) && Math.Abs(eventClock - l.ImpactClock) < 1e-6 && !CometMap.Views().Any(v => v.Id == _cometId);
            bool within = Math.Abs(l.ImpactX) <= l.Extent + 0.01 && Math.Abs(l.ImpactZ) <= l.Extent + 0.01;
            bool special;
            string what;
            switch (_case)
            {
                case 1:
                    double planned = FireRig.RuleDeltaV(_kg, _engines, _fuelAtStart - atCommit, _engines * CelestialRules.EngineMolesPerSecond * PlannedB, kg);
                    special = thrown > 0.0 && thrown < planned && ended.Why == "no dish holds the link" && (Math.Abs(fromCommit - thrown * T) <= 0.05 || atEdge) && fromCommit < planned * T;
                    what = string.Format(C, "the link lost {0:0.###} m/s into a throw planned for {1:0.###}: {2:N0} m along the bearing, of the {3:N0} m planned", thrown, planned, fromCommit, planned * T);
                    break;
                case 3:
                    special = height <= SettingAtMost && Math.Abs(fromDish - toEdgeAlong * (90.0 - height) / 90.0) <= 1e-6 && toEdgeAlong - fromDish <= toEdgeAlong * SettingAtMost / 90.0 + 1e-6;
                    what = string.Format(C, "committed {0:0.###} deg above the horizon, {1:N1} m from the dish, {2:N1} m short of the map's edge along that bearing", height, fromDish, toEdgeAlong - fromDish);
                    break;
                case 4:
                    special = height >= HighestAtLeast && Math.Abs(fromDish - toEdgeAlong * (90.0 - height) / 90.0) <= 1e-6;
                    what = string.Format(C, "committed {0:0.###} deg up at the highest point of the highest pass, {1:N1} m from the dish, {2:0.###} of the way to the map's edge", height, fromDish,
                        toEdgeAlong > 0.0 ? fromDish / toEdgeAlong : 0.0);
                    break;
                case 5:
                    special = !FireRig.OnTheMap(l.ImpactX, l.ImpactZ) && within;
                    what = string.Format(C, "thrown {0:0.###} m/s on a bearing of {1:0.###}: lands {2:N0} m past the map's edge, inside the landing area {3:N0} m out", thrown, thrownBearing,
                        Math.Max(Math.Abs(l.ImpactX), Math.Abs(l.ImpactZ)) - half, l.Extent);
                    break;
                default:
                    special = thrown > 0.0 && (Math.Abs(fromCommit - thrown * T) <= 0.05 || (atEdge && fromCommit < thrown * T));
                    what = string.Format(C, "thrown {0:0.###} m/s, {1:N1} m from where it committed: {2:0.###} m for each m/s", thrown, fromCommit, thrown > 0.0 ? fromCommit / thrown : 0.0);
                    break;
            }
            // The Map motherboard's icon in the burn's last frame is the rule's for a burn ending then, and the landing a frame's throw from it.
            double iconRule = _lastIcon == null || _lastRule == null ? double.NaN : FireRig.Apart(_lastIcon.Value.X, _lastIcon.Value.Z, _lastRule.Value.X, _lastRule.Value.Z);
            double iconGap = _lastIcon == null ? double.NaN : FireRig.Apart(_lastIcon.Value.X, _lastIcon.Value.Z, l.ImpactX, l.ImpactZ);
            double slide = T * _engines * CelestialRules.EngineThrustNewtons / (_kg + CelestialRules.EngineMassKg * _engines) * Math.Max(0.0, ended.EndClock - _lastIconClock) + 1.0;
            bool icon = _case != 0 || (_lastIcon != null && _lastIcon.Value.Kind == CometFireControl.ViewKind.IfEndedNow && iconRule <= 1e-6 && iconGap <= slide);
            string why = _case == 1 ? "no dish holds the link" : "the order is Throttle 0";
            bool reason = ended.Why == why || (_load && ended.Why == "no dish holds the link");
            // The readout followed the icon every frame: where it commits until it was committed, where it lands after.
            bool readout = _readWrong == 0 && (_load || _readBefore > 0) && (!(_case == 0 || _case == 1 || _case == 5 || (_load && !_endedAtOnce)) || _readAfter > 0);
            bool pass = off <= 0.05 && record && committedRight && burn && straight && fall && within && special && icon && reason && readout;
            Info(string.Format(C,
                "burn {0} {1} | comet {2} | ended at clock {3:R}: {4} | committed at clock {5:R} at ({6:R}, {7:R}) {8:0.###} deg up, the rule's ({9:R}, {10:R}), from dish {11} at ({12:R}, {13:R}), {14:R} m/s back and {15:R} right, the rule's {16:R} and {17:R} | thrown {18:R} m/s on a bearing of {19:R} (pushed on {20:R}), the rocket rule's {21:R} after the commitment, {22:R} in all for {23:R} mol from {24:R} | lands ({25:R}, {26:R}, {27:R}), the rule's ({28:R}, {29:R}) {30:E2} m off | {31} | at clock {32:R} after {33:R} s | the icon in the burn's last frame ({34:R}, {35:R}) at clock {36:R}: the rule's then {37:E2} m off, {38:0.###} m from the landing (a frame's throw {39:0.###})",
                Case, pass ? "PASS" : "FAIL", _cometId, ended.EndClock, ended.Why, l.CommitClock, l.CommitX, l.CommitZ, height, commit.X, commit.Z, l.DishId, l.DishX, l.DishZ,
                l.Backward, l.Right, backward, right, thrown, FireRig.BearingText(thrownBearing), _case == 5 ? _outward : _bearing, ruleThrow, ruleAll, l.Spent, _fuelAtStart, l.ImpactX, l.ImpactY, l.ImpactZ,
                lands.X, lands.Z, off, what, l.ImpactClock, l.FallSeconds, _lastIcon?.X, _lastIcon?.Z, _lastIconClock, iconRule, iconGap, slide) + " | " + ReadLine());
            if (!pass)
            {
                Fail("comet " + _cometId + "'s burn did not land it where the rule puts that burn, or spent what the rule does not say");
                return;
            }
            Next(Stage.Impact);
        }

        private void JudgeParked(CometFireControl.Ended ended)
        {
            double kg = Premix;
            CometView view = CometMap.Views().FirstOrDefault(v => v.Id == _cometId);
            double deltaV = Math.Sqrt(ended.State.Backward * ended.State.Backward + ended.State.Right * ended.State.Right);
            double rule = FireRig.RuleDeltaV(_kg, _engines, _fuelAtStart, ended.State.Spent, kg);
            bool parked = view.Id == _cometId && view.State == MapCometState.Arrived && CometSkyBodies.For(_cometId) != null && !CometLand.Falling().Any(l => l.CometId == _cometId);
            bool fuel = Math.Abs(view.FuelLeft - (_fuelAtStart - ended.State.Spent)) <= 1e-9 * Math.Max(1.0, _fuelAtStart) && ended.State.Spent > 0.0;
            bool burn = Math.Abs(deltaV - rule) <= 1e-9 * Math.Max(1.0, rule) && ended.Progress < 1.0 && !ended.CameDown && !ended.State.Committed && ended.Why == "the order is Throttle 0"
                && ended.State.ThrowEast == 0.0 && ended.State.ThrowNorth == 0.0 && CometFireControl.Burns().Length == 0;
            bool readout = _readWrong == 0 && _readBefore > 0 && _readAfter == 0;
            bool pass = parked && fuel && burn && readout;
            Info(string.Format(C, "short {0} {1} | comet {2} | ended at clock {3:R} at Progress {4:R}: {5:R} m/s, the rocket rule's {6:R} for {7:R} mol | parked {8}, in the sky {9} | fuel {10:R}, {11:R} less {12:R}",
                Case, pass ? "PASS" : "FAIL", _cometId, ended.EndClock, ended.Progress, deltaV, rule, ended.State.Spent, view.State, CometSkyBodies.For(_cometId) != null, view.FuelLeft,
                _fuelAtStart, ended.State.Spent) + " | " + ReadLine());
            if (!pass)
            {
                Fail("a burn too short to commit comet " + _cometId + " did not leave it parked with the rule's fuel");
                return;
            }
            _case++;
            Next(Stage.Pick);
        }

        private void WaitImpact()
        {
            LandingDelivery delivery = CometLand.Deliveries().LastOrDefault(d => d.CometId == _cometId);
            if (delivery == null)
            {
                Overdue("comet " + _cometId + "'s impact", 120.0);
                return;
            }
            Info(string.Format(C, "impact {0} PASS | comet {1} landed at clock {2:R}", Case, _cometId, delivery.Clock));
            if (_case == 5 && !_load)
            {
                Next(Stage.Band);
                return;
            }
            _command(new[] { "comet", "stop" });
            if (_load)
            {
                Info("done");
                _stage = Stage.Done;
                return;
            }
            Next(Stage.Clear);
        }

        /// <summary>E landed in the band past the map's edge: once its zones have played out, nothing of the world was hit.</summary>
        private void WaitBand()
        {
            CometZoneReport report = CometZoneReport.Last;
            if (report == null || report.RocketComet != _cometId)
            {
                Overdue("comet " + _cometId + "'s zone pass", 30.0);
                return;
            }
            if (Clock < report.ImpactClock + report.LastSeconds + 2.0)
            {
                Overdue("comet " + _cometId + "'s zones playing out", 600.0);
                return;
            }
            bool pass = report.Destroyed == 0 && report.Burned == 0 && report.Broken == 0 && report.RocksLanded == 0 && report.Entries.Count == 0;
            Info(string.Format(C, "band {0} {1} | comet {2} landed at ({3:R}, {4:R}), {5:N0} m past the map's edge | the zone pass over {6} structures: {7} in a zone, {8} destroyed, {9} burned, {10} broken, {11} rocks",
                Case, pass ? "PASS" : "FAIL", _cometId, report.ImpactX, report.ImpactZ, Math.Max(Math.Abs(report.ImpactX), Math.Abs(report.ImpactZ)) - CometFireControl.MapHalf(),
                report.Structures, report.Entries.Count, report.Destroyed, report.Burned, report.Broken, report.RocksLanded));
            if (!pass)
            {
                Fail("a comet that landed past the map's edge hit something");
                return;
            }
            _command(new[] { "comet", "stop" });
            Next(Stage.Clear);
        }

        private void WaitClear()
        {
            if (CometLand.Busy())
            {
                Overdue("comet " + _cometId + "'s show ending", 600.0);
                return;
            }
            _case++;
            Next(Stage.Pick);
        }

        private void Save(BurnView burn)
        {
            BurnState? state = CometFireControl.StateAt(_cometId, Clock);
            Info(string.Format(C, "saving | comet {0} burning {1:R} s, committed {2} at ({3:R}, {4:R}), thrown {5:R} m/s | at clock {6:R}", _cometId, state?.Seconds, burn.Now.Committed,
                burn.Now.CommitX, burn.Now.CommitZ, burn.Now.Thrown, Clock));
            Info(string.Format(C, "ids | comet {0} | dish {1} | fuel at start {2} | kg {3} | engines {4} | orientation {5} | track {6}",
                _cometId, _dish.Id, _fuelAtStart.ToString("R", C), _kg.ToString("R", C), _engines, _bearing.ToString("R", C), _track.ToString("R", C)));
            if (!burn.Now.Committed || !(burn.Now.Thrown > 0.0) || !burn.SegmentCommitted)
            {
                Fail("comet " + _cometId + "'s burn was not committed and thrown, in a stretch that records it, at the save");
                return;
            }
            Util.Commands.CommandLine.Process("file save");
            Next(Stage.Saved);
        }

        // ---- phase load ------------------------------------------------------------------------------------------

        private void StepLoad()
        {
            if (GameManager.GameTickCount < 3)
            {
                return;
            }
            if (_dish == null)
            {
                _cometId = (int)FireRig.Long("TR_LIVECHECK_COMETFIRE_COMET");
                _dish = LiveDish.Find(FireRig.Long("TR_LIVECHECK_COMETFIRE_DISH"));
                _fuelAtStart = FireRig.Double("TR_LIVECHECK_COMETFIRE_FUEL");
                _bearing = FireRig.Double("TR_LIVECHECK_COMETFIRE_ORIENTATION");
                _track = FireRig.Double("TR_LIVECHECK_COMETFIRE_TRACK");
                _kg = FireRig.Double("TR_LIVECHECK_COMETFIRE_KG");
                _engines = (int)FireRig.Long("TR_LIVECHECK_COMETFIRE_ENGINES");
                _case = 6;
                _stageClock = Clock;
                if (_dish == null || _cometId == 0 || _engines <= 0 || double.IsNaN(_kg) || double.IsNaN(_track))
                {
                    Fail("the load has no dish " + FireRig.Long("TR_LIVECHECK_COMETFIRE_DISH") + ", no comet to carry on, or not what the save phase said of it");
                    return;
                }
                string calibrated = _dish.Calibrate(out string line);
                if (calibrated != null)
                {
                    Fail(calibrated);
                    return;
                }
                Info("loaded | " + line);
            }
            switch (_stage)
            {
                case Stage.Setup:
                    WaitBack();
                    break;
                case Stage.Burning:
                    Burning();
                    break;
                case Stage.Falling:
                    Falling();
                    break;
                case Stage.Impact:
                    WaitImpact();
                    break;
            }
        }

        /// <summary>The saved burn back on the clock once its comet is in the sky, committed where it was, and the dish holding the link again.</summary>
        private void WaitBack()
        {
            if (CometSkyBodies.For(_cometId) != null)
            {
                Aim(0.0);
            }
            BurnView burn = CometFireControl.Burns().FirstOrDefault(b => b.CometId == _cometId);
            if (burn.CometId != _cometId || !burn.OnClock)
            {
                if (CometFireControl.EndedBurnsSoFar().Any(e => e.CometId == _cometId))
                {
                    // Back on the clock in a frame before the dish was turned back to it: it came down as the save left it.
                    Info("loaded burn ended at once, the dish not yet back on the comet; judged as it landed");
                    _endedAtOnce = true;
                    Next(Stage.Falling);
                    return;
                }
                Overdue("comet " + _cometId + "'s burn back on the clock after the load", 120.0);
                return;
            }
            CometView view = CometMap.Views().FirstOrDefault(v => v.Id == _cometId);
            CometFireControl.Order order = CometFireControl.OrderOf(_dish.Id);
            bool pass = view.State == MapCometState.Arrived && burn.DishId == _dish.Id && order.Throttle == 100.0 && order.Orientation == _bearing
                && burn.Throttle == 1.0 && burn.Orientation == _bearing && burn.SegmentCommitted && burn.Now.Committed && burn.Now.HasCommitPoint
                && Math.Abs(view.FuelLeft + burn.Now.Spent - _fuelAtStart) <= 1e-9 * Math.Max(1.0, _fuelAtStart) && burn.Progress == 1.0;
            Info(string.Format(C, "loaded burn {0} | comet {1} | back on the clock at {2:R}, {3:R} s into its stretch | dish {4} order: Throttle {5:R}, Orientation {6:R} | committed at ({7:R}, {8:R}), thrown {9:R} m/s | spent {10:R} of the {11:R} it started with | Progress {12:R}",
                pass ? "PASS" : "FAIL", _cometId, burn.MarkClock, burn.MarkSeconds, burn.DishId, order.Throttle, order.Orientation, burn.Now.CommitX, burn.Now.CommitZ, burn.Now.Thrown,
                burn.Now.Spent, _fuelAtStart, burn.Progress));
            if (!pass)
            {
                Fail("the burn did not come back as it was saved, committed, with its dish's order");
                return;
            }
            _burnSeenAt = Clock;
            _committedSeenAt = Clock;
            Next(Stage.Burning);
        }
    }

    /// <summary>
    /// -CometFireControl, phase "vanilla": the save phase make wrote, a comet burning and the rest parked, loaded by the
    /// game without the mod. Only the game's own types. The dish must be there, the sky the world's own with no comet in it.
    /// </summary>
    internal sealed class CometFireVanilla
    {
        private readonly ManualLogSource _log;
        private bool _done;

        private CometFireVanilla(ManualLogSource log)
        {
            _log = log;
        }

        public static CometFireVanilla FromEnvironment(ManualLogSource log) =>
            Environment.GetEnvironmentVariable("TR_LIVECHECK_COMETFIRE") == "vanilla" ? new CometFireVanilla(log) : null;

        public void Step()
        {
            if (_done || GameManager.GameTickCount < 5)
            {
                return;
            }
            _done = true;
            long.TryParse(Environment.GetEnvironmentVariable("TR_LIVECHECK_COMETFIRE_DISH"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long dishId);
            SatelliteDish dish = Referencable.Find<SatelliteDish>(dishId);
            int bodies = OrbitalSimulation.IsValid ? OrbitalSimulation.GetCelestialCount() : -1;
            int comets = 0;
            for (int i = 0; i < Math.Max(0, bodies); i++)
            {
                if (OrbitalSimulation.GetCelestial(i)?.Id?.StartsWith("TRComet", StringComparison.Ordinal) == true)
                {
                    comets++;
                }
            }
            bool pass = dish != null && bodies > 0 && comets == 0;
            _log.LogInfo(string.Format(CultureInfo.InvariantCulture, "LiveCheck: fire vanilla {0} | dish {1} {2}, Setting {3} | sky bodies {4}, comets among them {5} | tick {6}",
                pass ? "PASS" : "FAIL", dishId, dish != null ? "loaded" : "MISSING", dish != null ? dish.Setting.ToString(CultureInfo.InvariantCulture) : "-", bodies, comets, GameManager.GameTickCount));
        }
    }
}
