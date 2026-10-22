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
    /// fire control"). A launch pad and a Large Satellite Dish at 7,500 W, held on and powered by the driver and
    /// pointed by its own angles (LiveDish).
    ///
    /// Phase "make", a new world. Four comets are made at a site the game's own discovery made, sent, and brought to
    /// Entry at once (terraform comet arrive). Each case takes the next comet that is well up in the sky:
    ///   link      on the first: pointed 15 degrees off, no link, the Ratio the dish's own rule gives; pointed at it,
    ///             the link, its CelestialHash, fuel, mass and thrust read out; unpowered, no link;
    ///   idle      Throttle 100 while pointed off: no burn, no fuel spent;
    ///   A         pointed at it, Throttle 100 pushing 20 degrees to the right: a burn by the rocket rule, the Map
    ///             motherboard's icon where the rule puts a burn ending in that frame; Throttle 0 past Progress 2:
    ///             it lands at the rule's point for the burn's own record;
    ///   B         pushing 15 degrees to the left, the dish turned 30 degrees away past Progress 1.5 with Throttle
    ///             still 100: the link lost, it lands at the rule's point for the burn it had;
    ///   C         Throttle 0 at Progress 0.3: it stays parked, in the sky, with the rule's fuel left;
    ///   D         3 s into a burn, the world saved.
    /// Phase "load": D's burn back on the clock once its comet is in the sky, the dish still pointed at it, carried
    /// on to Progress 1.5 and ended: it lands at the rule's point. Phase "vanilla" is CometFireVanilla.
    /// </summary>
    internal sealed class CometFireCheck
    {
        private const uint StartTick = 20;
        private const double StageSeconds = 900.0;
        private const double DishWatts = 7500.0;
        private const double OffDegrees = 15.0;
        private const double AwayDegrees = 30.0;
        private const double HighEnough = 25.0;
        private const double StillUpLater = 15.0;
        private const double LaterSeconds = 45.0;
        private const int Engines = 4;
        private const double SpareFuel = 30000.0;
        private const double SaveAfterSeconds = 3.0;

        private readonly ManualLogSource _log;
        private readonly Action<string[]> _command;
        private readonly bool _load;

        private enum Stage { Setup, Parking, Pick, LinkOff, LinkOn, Unpowered, Repowered, Idle, Burning, Falling, Impact, Clear, Saved, Done }

        private Stage _stage = Stage.Setup;
        private double _stageClock;
        private int _frames;
        private bool _failed;

        private readonly List<int> _comets = new List<int>();
        private readonly HashSet<int> _used = new HashSet<int>();
        private LiveDish _dish;
        private int _case;
        private int _cometId;
        private CometView _before;
        private double _fuelAtStart;
        private double _orientation;
        private double _off;
        private double _burnSeenAt = double.NaN;
        private CometFireControl.View? _lastIcon;
        private FireImpact? _lastRule;
        private double _lastIconClock;
        private bool _loadedBack;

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

        private string Case => _load ? "D" : "ABCD"[_case].ToString();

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
            Info(string.Format(C, "parts | fire control {0} | landing {1} | sky body {2} | rules {3} | planet size {4:R} | world {5} | link {6} W, orbit {7} m/s, down at {8} m/s",
                CometFireControl.Installed ? "installed" : "MISSING", CometLand.Installed ? "installed" : "MISSING", CometSkyBodies.Installed ? "installed" : "MISSING",
                FireControl.Verdict ?? CelestialRules.Verdict ?? "pass", CometMap.PlanetSize(), WorldSetting.Current?.Id, Effective.Celestial.CometLinkWatts,
                Effective.Celestial.OrbitSpeed, Effective.Celestial.DeorbitDeltaV));
            if (map?.EntryNode == null || !CometFireControl.Installed || !CometLand.Installed || FireControl.Verdict != null || CelestialRules.Verdict != null)
            {
                Fail("no space map, or a comet part is not installed");
                return;
            }
            SpaceMapNode site = FireRig.Discover(map);
            if (site == null)
            {
                Fail("discovery made no site on the map");
                return;
            }
            double route = FireRig.RouteDeltaV(site);
            double premix = CelestialRules.PremixKgPerMole(Mole.MolarMass(Chemistry.GasType.Methane), Mole.MolarMass(Chemistry.GasType.Oxygen));
            int index = CometMap.Sites().IndexOf(site) + 1;
            var made = new (string Amount, string[] Contents)[]
            {
                ("100000", new[] { "Water" }),
                ("60000", new[] { "CarbonDioxide" }),
                ("40000", new[] { "Water:50", "CarbonDioxide:50" }),
                ("60000", new[] { "Nitrogen:50", "CarbonDioxide:50" }),
            };
            foreach (var comet in made)
            {
                HashSet<int> before = new HashSet<int>(CometMap.Views().Select(v => v.Id));
                List<string> args = new List<string> { "comet", "make", index.ToString(C), comet.Amount };
                args.AddRange(comet.Contents);
                _command(args.Concat(new[] { "engines=" + Engines.ToString(C), "fuel=0" }).ToArray());
                CometView probe = CometMap.Views().FirstOrDefault(v => !before.Contains(v.Id));
                if (probe.Id == 0)
                {
                    Fail("the mod's make verb made no comet of " + comet.Amount);
                    return;
                }
                before.Add(probe.Id);
                double fuel = 1.02 * CelestialRules.Shipped.FuelNeeded(probe.CometKg + SpareFuel * premix, Engines, route, premix) + SpareFuel;
                _command(args.Concat(new[] { "engines=" + Engines.ToString(C), "fuel=" + fuel.ToString("R", C) }).ToArray());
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
            _dish = LiveDish.Spawn(new Vector3(40f, 350f, -40f), out string why);
            if (_dish == null)
            {
                Fail(why);
                return;
            }
            int setting = _dish.Setting(DishWatts);
            _dish.Hold();
            string calibrated = _dish.Calibrate(out string line);
            List<Vector3> pads = CometFireControl.Pads(map.EntryNode);
            Info(string.Format(C, "set up | comets {0} from {1} ({2:R} delta-v) | pad {3} | dish {4}, Setting {5} | {6}",
                string.Join(",", _comets), site.DisplayName, route, pads.Count > 0 ? "on the map" : "MISSING", _dish.Id, setting, line));
            if (calibrated != null || pads.Count == 0 || setting != (int)DishWatts)
            {
                Fail(calibrated ?? (pads.Count == 0 ? "the launch pad is not on the map under Entry" : "the dish did not take a Setting of 7,500 W"));
                return;
            }
            Next(Stage.Parking);
        }

        private void WaitParked()
        {
            CometView[] views = CometMap.Views();
            if (!_comets.All(id => views.Any(v => v.Id == id && v.State == MapCometState.Arrived) && CometSkyBodies.For(id) != null))
            {
                Overdue("the four comets parking at Entry and going into the sky");
                return;
            }
            Info("parked | " + string.Join(" | ", _comets.Select(id => string.Format(C, "comet {0} fuel {1:R} kg {2:R}", id, views.First(v => v.Id == id).FuelLeft, views.First(v => v.Id == id).CometKg))));
            _case = 0;
            Next(Stage.Pick);
        }

        // ---- picking a comet that is up, and pointing at it ------------------------------------------------------

        /// <summary>The next unused comet well up in the sky and still up 45 s later, by the rule; 0 while none is.</summary>
        private int Up()
        {
            SkyFrame? frame = CometSkyBodies.Frame();
            if (frame == null)
            {
                return 0;
            }
            double later = CometFireControl.SimulationTimeAt(Clock + LaterSeconds, frame.Value);
            foreach (int id in _comets)
            {
                CometSkyBodies.Shown shown = CometSkyBodies.For(id);
                if (_used.Contains(id) || shown == null)
                {
                    continue;
                }
                double now = CometSkyRules.Shipped.BearingOf(FireRig.Seen(shown.Body)).Height;
                double then = CometSkyRules.Shipped.BearingOf(CometSkyRules.Shipped.CometDirection(frame.Value, shown.Orbit, later)).Height;
                if (now >= HighEnough && then >= StillUpLater)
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
            int id = Up();
            if (id == 0)
            {
                Overdue("a comet well up in the sky", 1200.0);
                return;
            }
            _cometId = id;
            _used.Add(id);
            _before = CometMap.Views().First(v => v.Id == id);
            _fuelAtStart = _before.FuelLeft;
            _orientation = _case == 0 ? 20.0 : _case == 1 ? -15.0 : 0.0;
            _off = 0.0;
            _burnSeenAt = double.NaN;
            _lastIcon = null;
            _lastRule = null;
            Order(0.0, _orientation);
            Info(string.Format(C, "case {0} | comet {1} at height {2:0.#} | fuel {3:R} | kg {4:R} | engines {5}", Case, id,
                CometSkyRules.Shipped.BearingOf(FireRig.SeenNow(id)).Height, _fuelAtStart, _before.CometKg, _before.Engines));
            Next(_case == 0 ? Stage.LinkOff : Stage.Burning);
            if (_case != 0)
            {
                Order(100.0, _orientation);
            }
        }

        private void Order(double throttle, double orientation)
        {
            _dish.Dish.SetLogicValue(LogicType.Throttle, throttle);
            _dish.Dish.SetLogicValue(LogicType.Orientation, orientation);
        }

        private double Aim(double off)
        {
            return _dish.Point(FireRig.SeenNow(_cometId), off);
        }

        private CometFireControl.Reading? Reading() => CometFireControl.ReadingOf(_dish.Id);

        // ---- the link ------------------------------------------------------------------------------------------

        private void LinkOff()
        {
            double off = Aim(OffDegrees);
            if (_frames < 4)
            {
                return;
            }
            CometFireControl.Reading? r = Reading();
            double expected = DishWatts * FireControl.Shipped.WattsShare(off) / Effective.Celestial.CometLinkWatts;
            double ratio = _dish.Dish.GetLogicValue(LogicType.Ratio);
            bool readable = _dish.Dish.CanLogicRead(LogicType.Ratio) && _dish.Dish.CanLogicRead(LogicType.CelestialHash) && _dish.Dish.CanLogicWrite(LogicType.Throttle)
                && _dish.Dish.CanLogicWrite(LogicType.Orientation);
            bool pass = r != null && !r.Value.Linked && r.Value.NearestId == _cometId && Math.Abs(r.Value.AngleDegrees - off) < 0.2 && Math.Abs(ratio - expected) < 0.01
                && expected < 1.0 && double.IsNaN(_dish.Dish.GetLogicValue(LogicType.CelestialHash)) && readable;
            Info(string.Format(C, "link off {0} | comet {1} | the dish {2:0.###} deg off it (judged {3:0.###}) | Ratio {4:R}, the dish's rule {5:R} | CelestialHash {6} | linked {7} | logic readable and writable {8}",
                pass ? "PASS" : "FAIL", _cometId, off, r?.AngleDegrees, ratio, expected, _dish.Dish.GetLogicValue(LogicType.CelestialHash), r?.Linked, readable));
            if (!pass)
            {
                Fail("a dish 15 degrees off a comet holds the link, or reads out what the dish's own rule does not give");
                return;
            }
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
            bool icon = CometFireControl.Views.Any(v => v.CometId == _cometId && v.DishId == _dish.Id && v.Kind == CometFireControl.ViewKind.Under);
            bool pass = r != null && r.Value.Linked && r.Value.CometId == _cometId && off < 2.0 && Math.Abs(ratio - DishWatts / Effective.Celestial.CometLinkWatts) < 1e-9
                && hash == shown.Body.Hash && fuel == view.FuelLeft && Math.Abs(readMass - mass) < 1e-6 * mass && thrust == 0.0 && progress == 0.0 && icon && CometFireControl.Burns().Length == 0;
            Info(string.Format(C, "link on {0} | comet {1} | the dish {2:0.######} deg off it | Ratio {3:R} | CelestialHash {4:R}, the body's {5} | Fuel {6:R} (the comet's {7:R}) | Mass {8:R} (by its parts {9:R}) | Thrust {10:R} at Throttle 0 | Progress {11:R} | the Map motherboard's point under it {12}",
                pass ? "PASS" : "FAIL", _cometId, off, ratio, hash, shown.Body.Hash, fuel, view.FuelLeft, readMass, mass, thrust, progress, icon ? "there" : "MISSING"));
            if (!pass)
            {
                Fail("a dish pointed at a comet at 7,500 W does not hold the link, or reads out what is not the comet's");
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
            bool pass = r != null && !r.Value.Linked && !r.Value.Working && !_dish.Dish.Powered && double.IsNaN(_dish.Dish.GetLogicValue(LogicType.CelestialHash));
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
            Order(100.0, _orientation);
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
                && _dish.Dish.GetLogicValue(LogicType.Throttle) == 100.0 && _dish.Dish.GetLogicValue(LogicType.Orientation) == _orientation;
            Info(string.Format(C, "no link no burn {0} | comet {1} | Throttle {2:R}, Orientation {3:R} on the dish 15 deg off for {4:0.#} s | burns {5} | fuel {6:R}, was {7:R}",
                pass ? "PASS" : "FAIL", _cometId, _dish.Dish.GetLogicValue(LogicType.Throttle), _dish.Dish.GetLogicValue(LogicType.Orientation), Clock - _stageClock,
                CometFireControl.Burns().Length, view.FuelLeft, _fuelAtStart));
            if (!pass)
            {
                Fail("the comet's engines ran, or its fuel was spent, with no dish holding the link");
                return;
            }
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
                Info(string.Format(C, "burn {0} started | comet {1} | dish {2} | throttle {3:R} | orientation {4:R} | at clock {5:R}", Case, _cometId, burn.DishId, burn.Throttle,
                    burn.Orientation, burn.StartClock));
                if (burn.DishId != _dish.Id || burn.Throttle != 1.0 || burn.Orientation != _orientation)
                {
                    Fail("the burn is not commanded by the dish, at its Throttle and Orientation");
                    return;
                }
            }
            if (CometSkyRules.Shipped.BearingOf(FireRig.SeenNow(_cometId)).Height < 3.0)
            {
                Fail("comet " + _cometId + " set before its case was done");
                return;
            }
            double progress = burn.Progress;
            CometFireControl.View icon = CometFireControl.Views.FirstOrDefault(v => v.CometId == _cometId);
            if (icon.CometId == _cometId)
            {
                _lastIcon = icon;
                _lastIconClock = icon.Clock;
                _lastRule = CometFireControl.ImpactIfEndedAt(_cometId, icon.Clock);
            }
            switch (_case)
            {
                case 0 when progress >= 2.0:
                    Order(0.0, _orientation);
                    Next(Stage.Falling);
                    break;
                case 1 when progress >= 1.5:
                    _off = AwayDegrees;
                    Aim(_off);
                    Next(Stage.Falling);
                    break;
                case 2 when progress >= 0.3:
                    Order(0.0, _orientation);
                    Next(Stage.Falling);
                    break;
                case 3 when _load && progress >= 1.5:
                    Order(0.0, _orientation);
                    Next(Stage.Falling);
                    break;
                case 3 when !_load && Clock - _burnSeenAt >= SaveAfterSeconds:
                    Save(burn);
                    break;
            }
        }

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
            double deltaV = Math.Sqrt(l.Backward * l.Backward + l.Right * l.Right);
            double rule = FireRig.RuleDeltaV(_before.CometKg, _before.Engines, _fuelAtStart, l.Spent, kg);
            double angle = Math.Atan2(l.Right, l.Backward) * 180.0 / Math.PI;
            double seconds = l.Spent / (_before.Engines * CelestialRules.EngineMolesPerSecond);
            FireImpact? found = FireRig.RuleImpact(l);
            GroundPoint ground = found == null ? new GroundPoint(double.NaN, double.NaN) : FireRig.OnTheGround(found.Value.Ground);
            double off = Math.Sqrt((ground.X - l.ImpactX) * (ground.X - l.ImpactX) + (ground.Z - l.ImpactZ) * (ground.Z - l.ImpactZ));
            bool record = l.Backward == ended.State.Backward && l.Right == ended.State.Right && l.Spent == ended.State.Spent && l.DishId == _dish.Id;
            bool burn = Math.Abs(deltaV - rule) <= 1e-9 * Math.Max(1.0, rule) && Math.Abs(angle - _orientation) < 1e-6 && Math.Abs(l.BurnSeconds - seconds) <= 1e-9 * Math.Max(1.0, seconds)
                && Math.Abs(l.FuelLeft - (_fuelAtStart - l.Spent)) <= 1e-9 * Math.Max(1.0, _fuelAtStart) && ended.Progress >= 1.0;
            bool fall = Math.Abs(l.FallSeconds - tuning.EntryWindowSeconds) < 1e-9 && Math.Abs(l.ImpactClock - (ended.EndClock + l.FallSeconds)) < 1e-6
                && CometLand.EventFor(_cometId, out double eventClock, out Vector3 eventImpact) && Math.Abs(eventClock - l.ImpactClock) < 1e-6 && !CometMap.Views().Any(v => v.Id == _cometId);
            // The Map motherboard's icon in the last frame of the burn is the rule's for a burn ending then, and the landing a frame's burn from it.
            double iconRule = _lastIcon == null || _lastRule == null ? double.NaN
                : Math.Max(Math.Abs(_lastIcon.Value.X - _lastRule.Value.Ground.X), Math.Abs(_lastIcon.Value.Z - _lastRule.Value.Ground.Z));
            double iconGap = _lastIcon == null ? double.NaN
                : Math.Sqrt((_lastIcon.Value.X - l.ImpactX) * (_lastIcon.Value.X - l.ImpactX) + (_lastIcon.Value.Z - l.ImpactZ) * (_lastIcon.Value.Z - l.ImpactZ));
            bool icon = _lastIcon != null && _lastIcon.Value.Kind == CometFireControl.ViewKind.IfEndedNow && iconRule <= 1e-6 && iconGap < 150.0;
            string why = _case == 1 ? "no dish holds the link" : "the order is Throttle 0";
            bool reason = ended.Why == why && ended.CameDown;
            bool pass = found != null && off <= 0.01 && record && burn && fall && icon && reason;
            Info(string.Format(C,
                "burn {0} {1} | comet {2} | ended at clock {3:R}: {4} | backward {5:R} right {6:R} m/s, {7:R} m/s at {8:R} deg (ordered {9:R}) | the rocket rule's {10:R} m/s for {11:R} mol from {12:R} | {13:R} s | Progress {14:R} | lands {15:R} deg round, at ({16:R}, {17:R}, {18:R}), the rule's ({19:R}, {20:R}) {21:E2} m off | pad ({22:R}, {23:R}) disc {24:R} | at clock {25:R} after {26:R} s | the icon in the burn's last frame ({27:R}, {28:R}) at clock {29:R}: the rule's then {30:E2} m off, {31:0.###} m from the landing",
                Case, pass ? "PASS" : "FAIL", _cometId, ended.EndClock, ended.Why, l.Backward, l.Right, deltaV, angle, _orientation, rule, l.Spent, _fuelAtStart, l.BurnSeconds, ended.Progress,
                l.LeadDegrees, l.ImpactX, l.ImpactY, l.ImpactZ, ground.X, ground.Z, off, l.PadX, l.PadZ, l.Radius, l.ImpactClock, l.FallSeconds,
                _lastIcon?.X, _lastIcon?.Z, _lastIconClock, iconRule, iconGap));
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
            double rule = FireRig.RuleDeltaV(_before.CometKg, _before.Engines, _fuelAtStart, ended.State.Spent, kg);
            bool parked = view.Id == _cometId && view.State == MapCometState.Arrived && CometSkyBodies.For(_cometId) != null && !CometLand.Falling().Any(l => l.CometId == _cometId);
            bool fuel = Math.Abs(view.FuelLeft - (_fuelAtStart - ended.State.Spent)) <= 1e-9 * Math.Max(1.0, _fuelAtStart) && ended.State.Spent > 0.0;
            bool burn = Math.Abs(deltaV - rule) <= 1e-9 * Math.Max(1.0, rule) && ended.Progress < 1.0 && !ended.CameDown && ended.Why == "the order is Throttle 0"
                && CometFireControl.Burns().Length == 0;
            bool pass = parked && fuel && burn;
            Info(string.Format(C, "short {0} {1} | comet {2} | ended at clock {3:R} at Progress {4:R}: {5:R} m/s, the rocket rule's {6:R} for {7:R} mol | parked {8}, in the sky {9} | fuel {10:R}, {11:R} less {12:R}",
                Case, pass ? "PASS" : "FAIL", _cometId, ended.EndClock, ended.Progress, deltaV, rule, ended.State.Spent, view.State, CometSkyBodies.For(_cometId) != null, view.FuelLeft,
                _fuelAtStart, ended.State.Spent));
            if (!pass)
            {
                Fail("a burn too short to bring comet " + _cometId + " down did not leave it parked with the rule's fuel");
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
            _command(new[] { "comet", "stop" });
            if (_load)
            {
                Info("done");
                _stage = Stage.Done;
                return;
            }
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
            Info(string.Format(C, "saving | comet {0} burning {1:R} s, Progress {2:R} | at clock {3:R}", _cometId, state?.Seconds, burn.Progress, Clock));
            Info(string.Format(C, "ids | comet {0} | dish {1} | fuel at start {2} | kg {3} | engines {4} | orientation {5}",
                _cometId, _dish.Id, _fuelAtStart.ToString("R", C), _before.CometKg.ToString("R", C), _before.Engines, _orientation.ToString("R", C)));
            if (burn.Progress >= 1.0)
            {
                Fail("comet " + _cometId + "'s burn had already brought it down at the save; the load would have nothing to carry on");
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
                _orientation = FireRig.Double("TR_LIVECHECK_COMETFIRE_ORIENTATION");
                _stageClock = Clock;
                if (_dish == null || _cometId == 0)
                {
                    Fail("the load has no dish " + FireRig.Long("TR_LIVECHECK_COMETFIRE_DISH") + " or no comet to carry on");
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

        /// <summary>The saved burn back on the clock once its comet is in the sky, as the save left it, and the dish holding the link again.</summary>
        private void WaitBack()
        {
            BurnView burn = CometFireControl.Burns().FirstOrDefault(b => b.CometId == _cometId);
            if (burn.CometId != _cometId || !burn.OnClock)
            {
                if (CometSkyBodies.For(_cometId) != null)
                {
                    Aim(0.0);
                }
                Overdue("comet " + _cometId + "'s burn back on the clock after the load", 120.0);
                return;
            }
            Aim(0.0);
            CometView view = CometMap.Views().FirstOrDefault(v => v.Id == _cometId);
            _before = view;
            CometFireControl.Order order = CometFireControl.OrderOf(_dish.Id);
            bool pass = view.State == MapCometState.Arrived && burn.DishId == _dish.Id && order.Throttle == 100.0 && order.Orientation == _orientation
                && burn.Throttle == 1.0 && burn.Orientation == _orientation && Math.Abs(view.FuelLeft + burn.Now.Spent - _fuelAtStart) <= 1e-9 * Math.Max(1.0, _fuelAtStart)
                && burn.Progress < 1.0;
            _loadedBack = pass;
            Info(string.Format(C, "loaded burn {0} | comet {1} | back on the clock at {2:R}, {3:R} s into its segment | dish {4} order: Throttle {5:R}, Orientation {6:R} | spent {7:R} of the {8:R} it started with | Progress {9:R}",
                pass ? "PASS" : "FAIL", _cometId, burn.MarkClock, burn.MarkSeconds, burn.DishId, order.Throttle, order.Orientation, burn.Now.Spent, _fuelAtStart, burn.Progress));
            if (!pass)
            {
                Fail("the burn did not come back as it was saved, with its dish's order");
                return;
            }
            _case = 3;
            _burnSeenAt = Clock;
            Next(Stage.Burning);
        }
    }

    /// <summary>
    /// -CometFireControl, phase "vanilla": the save phase make wrote, a comet burning and three parked, loaded by the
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
