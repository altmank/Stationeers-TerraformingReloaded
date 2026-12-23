using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Motherboards;
using HarmonyLib;
using TerraformingReloaded.Patching;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// The Ground Telescope's coarse sighting of a parked comet (docs/COMET-ROCKETS.md, "Tracking"): while a parked
    /// comet is above the horizon and the telescope is on, powered, built and open, it reads the comet's compass
    /// bearing as Orientation and its angle down from straight up as SolarAngle, each to the nearest 5 degrees
    /// (<see cref="CometSkyRules.Sighting"/>), so a telescope built facing north and turned to them is inside its
    /// lock, and one turned to them every tick keeps it while the comet crosses the sky. With several comets up it
    /// reads the one nearest its boresight; in a storm (when the game blanks its orbit readings) or with none up,
    /// both are NaN. Two logic values the game leaves unused on a Ground Telescope.
    ///
    /// The host judges every telescope on the main thread, once a frame, from the directions the game's sky shows
    /// the comets in; logic reads what it published.
    /// </summary>
    public static class CometTelescope
    {
        private const double SlowSeconds = 1.0;

        /// <summary>What a telescope sights, as the host found it this frame. A plain struct: net472 has no IsExternalInit.</summary>
        public readonly struct Sighting
        {
            /// <summary>The comet sighted, 0 with none.</summary>
            public readonly int CometId;

            /// <summary>The direction the game's sky showed it in when it was sighted.</summary>
            public readonly SkyVector Seen;

            public readonly TelescopeAim Aim;

            public Sighting(int cometId, SkyVector seen, TelescopeAim aim)
            {
                CometId = cometId;
                Seen = seen;
                Aim = aim;
            }
        }

        /// <summary>A parked comet in the sky, as the host judges telescopes against it this frame.</summary>
        public readonly struct Up
        {
            public readonly int CometId;
            public readonly SkyVector Seen;

            public Up(int cometId, SkyVector seen)
            {
                CometId = cometId;
                Seen = seen;
            }
        }

        private static volatile Dictionary<long, Sighting> _sightings = new Dictionary<long, Sighting>();
        private static List<GroundTelescope> _telescopes = new List<GroundTelescope>();
        private static double _slowAt = double.NegativeInfinity;

        /// <summary>A telescope's sighting as the host last found it; any thread. Null for one with nothing sighted.</summary>
        public static Sighting? SightingOf(long telescopeId) => _sightings.TryGetValue(telescopeId, out Sighting found) ? found : (Sighting?)null;

        /// <summary>The logic values the sighting reads out on a Ground Telescope.</summary>
        public static bool IsReadout(LogicType type) => type == LogicType.Orientation || type == LogicType.SolarAngle;

        /// <summary>The telescope's two patches: it can read the sighting, and reads it.</summary>
        public static void Apply(Harmony harmony)
        {
            Type telescope = typeof(GroundTelescope);
            MethodInfo canRead = AccessTools.DeclaredMethod(telescope, nameof(GroundTelescope.CanLogicRead), new[] { typeof(LogicType) });
            MethodInfo read = AccessTools.DeclaredMethod(telescope, nameof(GroundTelescope.GetLogicValue), new[] { typeof(LogicType) });
            if (canRead == null || read == null)
            {
                throw new MissingMethodException("a Ground Telescope no longer answers its own logic where the comet sighting expects");
            }
            harmony.Patch(canRead, postfix: Body(nameof(CanLogicReadPostfix)));
            harmony.Patch(read, postfix: Body(nameof(GetLogicValuePostfix)));
        }

        private static HarmonyMethod Body(string name) =>
            new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CometTelescope), name) ?? throw new MissingMethodException(nameof(CometTelescope), name));

        [HarmonyPatch(typeof(GroundTelescope), nameof(GroundTelescope.CanLogicRead))]
        private static void CanLogicReadPostfix(GroundTelescope __instance, LogicType logicType, ref bool __result)
        {
            if (!__result && IsReadout(logicType) && Gate.CometsEnabled() && __instance.IsStructureCompleted)
            {
                __result = true;
            }
        }

        [HarmonyPatch(typeof(GroundTelescope), nameof(GroundTelescope.GetLogicValue))]
        private static void GetLogicValuePostfix(GroundTelescope __instance, LogicType logicType, ref double __result)
        {
            if (!IsReadout(logicType) || !Gate.CometsEnabled() || !__instance.IsStructureCompleted)
            {
                return;
            }
            Sighting? found = SightingOf(__instance.ReferenceId);
            __result = found == null ? double.NaN : logicType == LogicType.Orientation ? found.Value.Aim.Horizontal : found.Value.Aim.Vertical;
        }

        /// <summary>Nothing sighted: a world start, comets off, or no sky.</summary>
        internal static void Clear()
        {
            if (_sightings.Count > 0)
            {
                _sightings = new Dictionary<long, Sighting>();
            }
            if (_telescopes.Count > 0)
            {
                _telescopes = new List<GroundTelescope>();
            }
            _slowAt = double.NegativeInfinity;
        }

        /// <summary>Host, main thread, every frame: each telescope's sighting of the parked comets above the horizon.</summary>
        internal static void Judge(List<Up> comets, double now)
        {
            if (now - _slowAt >= SlowSeconds || now < _slowAt)
            {
                _slowAt = now;
                _telescopes = Telescopes();
            }
            Dictionary<long, Sighting> sightings = new Dictionary<long, Sighting>();
            SkyVector[] seen = comets.ConvertAll(c => c.Seen).ToArray();
            bool storm = Weather.WeatherManager.IsWeatherEventRunning;
            foreach (GroundTelescope telescope in _telescopes)
            {
                if (telescope == null || telescope.IsBeingDestroyed || storm || seen.Length == 0
                    || !telescope.IsStructureCompleted || !telescope.OnOff || !telescope.Powered || !telescope.IsOpen)
                {
                    continue;
                }
                UnityEngine.Vector3 f = telescope.DishForward;
                int nearest = CometSkyRules.Shipped.Nearest(new SkyVector(f.x, f.y, f.z), seen);
                if (nearest < 0)
                {
                    continue;
                }
                Up comet = comets[nearest];
                sightings[telescope.ReferenceId] = new Sighting(comet.CometId, comet.Seen, CometSkyRules.Shipped.Sighting(CometSkyRules.Shipped.BearingOf(comet.Seen)));
            }
            _sightings = sightings;
        }

        /// <summary>Every Ground Telescope on the ground. Main thread.</summary>
        private static List<GroundTelescope> Telescopes()
        {
            List<GroundTelescope> telescopes = new List<GroundTelescope>();
            GridController.AllStructuresPool.ForEach((Action<Structure>)(structure =>
            {
                if (structure is GroundTelescope telescope && !telescope.IsBeingDestroyed)
                {
                    telescopes.Add(telescope);
                }
            }));
            return telescopes;
        }
    }
}
