using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Objects.Rockets;
using TerraformingReloaded.Comets;
using TerraformingReloaded.Patching;
using UnityEngine;

namespace TerraformingReloaded.LiveCheck
{
    /// <summary>
    /// A Satellite Dish for the comet runs (docs/COMET-ROCKETS.md, "Ground fire control"), the Large one or the
    /// Small one, spawned from the game's prefab, held on and powered by the driver in place of a cable and a
    /// battery, and pointed by setting its own angles as a load sets them: a run judges the link the dish's own
    /// boresight gives, not how a player turns it.
    ///
    /// Its angles are calibrated against the dish itself: where its own DishForward points at Horizontal 0 and 90
    /// with Vertical on the horizon, and straight up at Vertical 0, so the prefab's own way round is what is used.
    /// </summary>
    internal sealed class LiveDish
    {
        public const string Prefab = "StructureLargeSatelliteDish";

        public const string SmallPrefab = "StructureSmallSatelliteDish";

        public readonly SatelliteDish Dish;
        private double _bearingAtZero = double.NaN;
        private double _turn = 1.0;
        private bool _holdPower = true;

        private LiveDish(SatelliteDish dish)
        {
            Dish = dish;
        }

        public static LiveDish Spawn(Vector3 at, out string why, string prefab = Prefab)
        {
            SatelliteDish dish = FireRig.Spawn<SatelliteDish>(prefab, at);
            why = dish == null ? prefab + " did not spawn" : null;
            return dish == null ? null : new LiveDish(dish);
        }

        public static LiveDish Find(long id) => Referencable.Find<SatelliteDish>(id) is SatelliteDish dish ? new LiveDish(dish) : null;

        public long Id => Dish.ReferenceId;

        /// <summary>The dish's own boresight, as the link is judged by.</summary>
        public SkyVector Forward
        {
            get
            {
                Vector3 f = Dish.DishForward;
                return new SkyVector(f.x, f.y, f.z);
            }
        }

        /// <summary>Every frame: on and powered while held, as a battery on its cable would keep it.</summary>
        public void Hold()
        {
            if (!Dish.OnOff)
            {
                OnServer.Interact(Dish.InteractOnOff, 1);
            }
            if (_holdPower && !Dish.Powered)
            {
                OnServer.Interact(Dish.InteractPowered, 1);
            }
        }

        /// <summary>Its power cut, as a flat battery leaves it, or given back.</summary>
        public void Power(bool on)
        {
            _holdPower = on;
            OnServer.Interact(Dish.InteractPowered, on ? 1 : 0);
        }

        /// <summary>Its Setting written as logic writes it (clamped to the prefab's own range), and what it holds then.</summary>
        public int Setting(double watts)
        {
            Dish.SetLogicValue(Assets.Scripts.Objects.Motherboards.LogicType.Setting, watts);
            return Dish.Setting;
        }

        /// <summary>Its angles set as a load sets them, the targets with them so the dish does not turn back, in the logic's degrees.</summary>
        public void Set(double horizontalDegrees, double verticalDegrees)
        {
            double h = ((horizontalDegrees % 360.0) + 360.0) % 360.0 / 360.0;
            double v = Math.Max(0.0, Math.Min(90.0, verticalDegrees)) / 90.0;
            Dish.RotatableBehaviour.TargetHorizontal = h;
            Dish.RotatableBehaviour.TargetVertical = v;
            // The dish sets its boresight only when an angle changes, so each is moved off and back.
            Dish.Horizontal = (h + 0.5) % 1.0;
            Dish.Vertical = v > 0.5 ? 0.0 : 1.0;
            Dish.Horizontal = h;
            Dish.Vertical = v;
            // The Small dish takes its DishForward before it turns (SmallSatelliteDish's angle setters), so its
            // boresight trails by one change: a last change too small to matter leaves it on these angles.
            Dish.Horizontal = h > 0.5 ? h - 1e-9 : h + 1e-9;
        }

        /// <summary>Where Horizontal 0 points along the horizon and which way Horizontal turns it, from the dish's own boresight. Null when it holds, else why not.</summary>
        public string Calibrate(out string line)
        {
            Set(0.0, 0.0);
            SkyVector up = Forward;
            Set(0.0, 90.0);
            SkyVector zero = Forward;
            Set(90.0, 90.0);
            SkyVector quarter = Forward;
            Bearing b0 = CometSkyRules.Shipped.BearingOf(zero);
            Bearing b1 = CometSkyRules.Shipped.BearingOf(quarter);
            double step = ((b1.Azimuth - b0.Azimuth) % 360.0 + 540.0) % 360.0 - 180.0;
            _bearingAtZero = b0.Azimuth;
            _turn = step >= 0.0 ? 1.0 : -1.0;
            line = string.Format(CultureInfo.InvariantCulture, "dish {0} at {1}: Vertical 0 points {2:0.###} deg from straight up; Vertical 90 at Horizontal 0 bears {3:0.###} at height {4:0.###}, at Horizontal 90 bears {5:0.###} ({6:+0.###;-0.###} deg)",
                Id, Dish.ThingTransformPosition, SkyVector.AngleDegrees(up, SkyVector.Up), b0.Azimuth, b0.Height, b1.Azimuth, step);
            if (SkyVector.AngleDegrees(up, SkyVector.Up) > 1.0 || Math.Abs(b0.Height) > 1.0 || Math.Abs(Math.Abs(step) - 90.0) > 1.0)
            {
                return "the dish's angles do not turn its boresight as a dish's should: " + line;
            }
            return null;
        }

        /// <summary>
        /// Pointed at a direction, or <paramref name="offDegrees"/> further down from straight up than it, along its
        /// bearing (up toward overhead where that would pass the horizon). Returns the angle its own boresight then
        /// makes with the direction.
        /// </summary>
        public double Point(SkyVector direction, double offDegrees = 0.0)
        {
            Bearing bearing = CometSkyRules.Shipped.BearingOf(direction);
            double down = 90.0 - bearing.Height;
            double vertical = down + offDegrees <= 90.0 ? down + offDegrees : down - offDegrees;
            Set((bearing.Azimuth - _bearingAtZero) * _turn, vertical);
            return SkyVector.AngleDegrees(Forward, direction);
        }

        /// <summary>The angle between its boresight and a direction, degrees.</summary>
        public double Off(SkyVector direction) => SkyVector.AngleDegrees(Forward, direction);
    }

    /// <summary>What the comet runs share: spawning, a site by the game's discovery, the planet's moles, and the rule's landing for a burn.</summary>
    internal static class FireRig
    {
        public static readonly CultureInfo C = CultureInfo.InvariantCulture;

        public static double Clock => OrbitalSimulation.System?.TotalRealTimeSeconds ?? 0.0;

        public static T Spawn<T>(string prefabName, Vector3 position) where T : Structure
        {
            Thing prefab = Prefab.Find(prefabName);
            if (prefab == null)
            {
                return null;
            }
            T made = OnServer.Create<T>(prefab, position, Quaternion.identity);
            if (made != null && made.BuildStates != null && made.BuildStates.Count > 0)
            {
                made.CurrentBuildStateIndex = made.BuildStates.Count - 1;
            }
            return made;
        }

        /// <summary>Where a rocket comes to rest on each launch pad on the ground under Entry.</summary>
        public static List<Vector3> Pads(SpaceMapNode entry)
        {
            List<Vector3> pads = new List<Vector3>();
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

        /// <summary>A new site with a deposit by the game's own discovery, at the nodes nearest the orbit first; null when none.</summary>
        public static SpaceMapNode Discover(SpaceMap map)
        {
            foreach (SpaceMapNode parent in map.Nodes.Where(n => n?.DiscoverData != null && n.DiscoverData.SiteGenerations.Count > 0).OrderBy(n => RouteDeltaV(n)).ToList())
            {
                for (int tries = 0; tries < 6; tries++)
                {
                    HashSet<SpaceMapNode> before = new HashSet<SpaceMapNode>(CometMap.Sites());
                    parent.DiscoverPoints = parent.DiscoverData.Difficulty;
                    SpaceMapNode made = CometMap.Sites().FirstOrDefault(s => !before.Contains(s));
                    if (made == null)
                    {
                        break;
                    }
                    if (made.Deposit != null && made.Deposit.TotalOreAtLocation > 0)
                    {
                        return made;
                    }
                }
            }
            return null;
        }

        public static double RouteDeltaV(SpaceMapNode node)
        {
            if (node == SpaceMap.Current.EntryNode || !SpaceMapPathFinder.GetPath(node, SpaceMap.Current.EntryNode, out List<Assets.Scripts.Serialization.NodeTransit> path) || path == null)
            {
                return 0.0;
            }
            return path.Sum(t => (double)t.GetDistance());
        }

        /// <summary>Every mole of the planet: the tank and its three reservoirs, read under the tank lock.</summary>
        public static double PlanetMoles()
        {
            double total = double.NaN;
            Planet.UnderTankLock(() =>
            {
                GlobalGasMix tank = PlanetaryAtmosphereSimulation.GetGlobalGasMix();
                if (tank == null)
                {
                    return;
                }
                total = tank.TotalQuantity().ToDouble();
                foreach (GlobalGasMix reservoir in Planet.ReservoirMixes())
                {
                    total += reservoir?.TotalQuantity().ToDouble() ?? 0.0;
                }
            });
            return total;
        }

        public static SkyVector Seen(Celestial body)
        {
            Vector3 v = body.WorldVector;
            return new SkyVector(v.x, v.y, v.z);
        }

        /// <summary>The comet's direction as the game's own sky shows it now, or a zero vector when it is not in the sky.</summary>
        public static SkyVector SeenNow(int cometId)
        {
            CometSkyBodies.Shown shown = CometSkyBodies.For(cometId);
            return shown?.Body == null ? new SkyVector(0.0, 0.0, 0.0) : Seen(shown.Body);
        }

        /// <summary>
        /// Where the rule commits a comet for the burn a landing records: the point under it at the sky time it was
        /// committed, laid on the map from the dish it records (the world's origin for the staging verb). NaN when
        /// there is no sky.
        /// </summary>
        public static GroundPoint RuleCommitPoint(LandingView landing, out double heightDegrees)
        {
            heightDegrees = double.NaN;
            SkyFrame? frame = CometSkyBodies.Frame();
            if (frame == null)
            {
                return new GroundPoint(double.NaN, double.NaN);
            }
            SkyOrbit orbit = CometSkyBodies.OrbitOf(frame.Value, landing.CometId);
            SkyVector seen = CometSkyRules.Shipped.CometDirection(frame.Value, orbit, landing.CommitSimulationTime);
            heightDegrees = CometSkyRules.Shipped.BearingOf(seen).Height;
            return FireControl.Shipped.CommitPoint(landing.DishX, landing.DishZ, seen, CometFireControl.MapHalf());
        }

        /// <summary>Where the rule lands a comet committed at <paramref name="commit"/> with the throw a landing records, through its fall, in its landing area.</summary>
        public static GroundPoint RuleLanding(LandingView landing, GroundPoint commit) =>
            FireControl.Shipped.Landing(commit, landing.ThrowEast, landing.ThrowNorth, landing.FallSeconds, landing.Extent);

        /// <summary>Metres between two points on the ground.</summary>
        public static double Apart(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

        /// <summary>Whether a point is on the map, the square of the voxel world's half-width.</summary>
        public static bool OnTheMap(double x, double z) => Math.Abs(x) <= CometFireControl.MapHalf() + 1e-6 && Math.Abs(z) <= CometFireControl.MapHalf() + 1e-6;

        /// <summary>The compass bearing of the throw a landing records, and how fast it is.</summary>
        public static double ThrowBearing(LandingView landing, out double speed)
        {
            speed = Math.Sqrt(landing.ThrowEast * landing.ThrowEast + landing.ThrowNorth * landing.ThrowNorth);
            return FireControl.BearingOf(landing.ThrowEast, landing.ThrowNorth);
        }

        /// <summary>The way the point under a parked comet moves on the ground now, from the world's origin, and the bearing straight back along it.</summary>
        public static double BackAlongTrack(int cometId, double dishX, double dishZ)
        {
            SkyFrame? frame = CometSkyBodies.Frame();
            return frame == null ? double.NaN : CometFireControl.Orientation(CometFireControl.TrackAt(cometId, dishX, dishZ, frame.Value, Clock) + 180.0);
        }

        /// <summary>A bearing for a log line: "none" for a throw of nothing, which has no direction.</summary>
        public static string BearingText(double bearing) => double.IsNaN(bearing) ? "none" : bearing.ToString("R", C);

        /// <summary>A comet's height in the sky by the rule, this many real seconds from now.</summary>
        public static double HeightIn(int cometId, double seconds)
        {
            SkyFrame? frame = CometSkyBodies.Frame();
            CometSkyBodies.Shown shown = CometSkyBodies.For(cometId);
            if (frame == null || shown == null)
            {
                return double.NaN;
            }
            return CometSkyRules.Shipped.BearingOf(CometSkyRules.Shipped.CometDirection(frame.Value, shown.Orbit, CometFireControl.SimulationTimeAt(Clock + seconds, frame.Value))).Height;
        }

        /// <summary>The fuel by the rocket rule a burn spent to give this Δv from a comet with this fuel aboard at its start, at one throttle all through.</summary>
        public static double RuleDeltaV(double cometKg, int engines, double fuelAtStart, double spent, double kgPerMole) =>
            CelestialRules.Shipped.DeltaVAfter(cometKg, engines, fuelAtStart, spent / (engines * CelestialRules.EngineMolesPerSecond), kgPerMole);

        public static long Long(string name) =>
            long.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, C, out long value) ? value : 0L;

        public static double Double(string name) =>
            double.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Float, C, out double value) ? value : double.NaN;
    }
}
