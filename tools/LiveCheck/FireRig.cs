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
    /// A Large Satellite Dish for the comet runs (docs/COMET-ROCKETS.md, "Ground fire control"), spawned from the
    /// game's prefab, held on and powered by the driver in place of a cable and a battery, and pointed by setting
    /// its own angles as a load sets them: it turns 0.36 degrees a second, too slowly to follow a comet, and a run
    /// judges the link the dish's own boresight gives, not how a player turns it.
    ///
    /// Its angles are calibrated against the dish itself: where its own DishForward points at Horizontal 0 and 90
    /// with Vertical on the horizon, and straight up at Vertical 0, so the prefab's own way round is what is used.
    /// </summary>
    internal sealed class LiveDish
    {
        public const string Prefab = "StructureLargeSatelliteDish";

        public readonly SatelliteDish Dish;
        private double _bearingAtZero = double.NaN;
        private double _turn = 1.0;
        private bool _holdPower = true;

        private LiveDish(SatelliteDish dish)
        {
            Dish = dish;
        }

        public static LiveDish Spawn(Vector3 at, out string why)
        {
            SatelliteDish dish = FireRig.Spawn<SatelliteDish>(Prefab, at);
            why = dish == null ? "the Large Satellite Dish did not spawn" : null;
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

        /// <summary>Where the impact stands on the ground for a point the rule gives: the point itself inside the voxel world, the nearest edge column outside it (CometGround).</summary>
        public static GroundPoint OnTheGround(GroundPoint point)
        {
            if (TerrainSystem.VoxelTerrain.Octree == null)
            {
                return point;
            }
            CometGround.Column column = CometGround.Shipped.ColumnFor(point.X, point.Z, TerrainSystem.VoxelConstants.Offset);
            return new GroundPoint(column.X, column.Z);
        }

        /// <summary>
        /// Where the rule brings a comet down for the burn a landing records: its end on the sky's clock, what it
        /// gave, the pad and the disc, the orbit this world gives the comet, and the fall. Null when it does not come
        /// down by the rule.
        /// </summary>
        public static FireImpact? RuleImpact(LandingView landing)
        {
            SkyFrame? frame = CometSkyBodies.Frame();
            if (frame == null)
            {
                return null;
            }
            CelestialTuning tuning = Effective.Celestial;
            SkyOrbit orbit = CometSkyBodies.OrbitOf(frame.Value, landing.CometId);
            return FireControl.Shipped.Impact(CometSkyRules.Shipped, frame.Value, orbit, landing.EndSimulationTime, landing.FallSeconds, landing.Backward, landing.Right,
                tuning.OrbitSpeed, tuning.DeorbitDeltaV, landing.PadX, landing.PadZ, landing.Radius);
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
