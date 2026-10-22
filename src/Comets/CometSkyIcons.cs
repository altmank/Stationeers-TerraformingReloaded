using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Assets.Scripts;
using HarmonyLib;
using UI.Motherboard;
using UnityEngine;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// The Map motherboard's icon for each parked comet a Satellite dish holds a link with (docs/COMET-ROCKETS.md,
    /// "Ground fire control"): during its burn, where it lands if the burn ends now, or once the burn brings it
    /// down, sliding as the burn goes on; linked and not burning, the point under it now. Drawn with the panel's
    /// own trackable icon, in the same place a beacon's would be, while the map's trackables switch is on; named
    /// in the panel's own text when the map is clicked. Each machine draws them from its own copy of the comets,
    /// the links and the burns (CometFireControl), so they stand in the same place on every machine.
    ///
    /// They are not entries in the game's list of trackables. The panel draws only beacons from that list
    /// (MapMotherboardPanel.UpdateTrackables), and the handheld Tracker steps through it as world things, so
    /// an entry that is not a thing would be a blank stop there. Nothing here is a world thing, so nothing is
    /// saved: the icons are worked out again from the comets every time the panel updates.
    /// </summary>
    public static class CometSkyIcons
    {
        /// <summary>Where it lands, or the point under it: the comet's icy blue, as on the rocket map.</summary>
        private static readonly Color LandingColour = new Color(0.55f, 0.9f, 1f, 1f);

        private static AccessTools.FieldRef<MapMotherboardPanel, List<MapMotherboardPanelTrackableIconData>> _data;
        private static AccessTools.FieldRef<MapMotherboardPanel, TrackableCollection> _collection;
        private static AccessTools.FieldRef<MapMotherboardPanel, MapMotherboardPanelTrackableIcon> _prefab;
        private static AccessTools.FieldRef<MapMotherboardPanel, Transform> _parent;
        private static AccessTools.FieldRef<MapMotherboardPanel, RectTransform> _root;
        private static AccessTools.FieldRef<MapMotherboardPanelMouseHandler, MapMotherboardPanel> _clickedPanel;
        private static AccessTools.FieldRef<MapMotherboardPanelMouseHandler, StringBuilder> _clickedText;
        private static int _faults;

        public static void Apply(Harmony harmony)
        {
            MethodInfo update = AccessTools.DeclaredMethod(typeof(MapMotherboardPanel), nameof(MapMotherboardPanel.UpdateTrackables));
            MethodInfo click = AccessTools.DeclaredMethod(typeof(MapMotherboardPanelMouseHandler), nameof(MapMotherboardPanelMouseHandler.OnPointerClick));
            MethodInfo refill = AccessTools.DeclaredMethod(typeof(TrackableCollection).BaseType, "Update",
                new[] { typeof(List<MapMotherboardPanelTrackableIconData>), typeof(MapMotherboardPanelTrackableIcon), typeof(Transform) });
            if (update == null || click == null || refill == null)
            {
                throw new MissingMethodException("the Map motherboard no longer draws its trackables or answers a click where the comet's icons expect");
            }
            _data = AccessTools.FieldRefAccess<MapMotherboardPanel, List<MapMotherboardPanelTrackableIconData>>("_trackableData");
            _collection = AccessTools.FieldRefAccess<MapMotherboardPanel, TrackableCollection>("_trackables");
            _prefab = AccessTools.FieldRefAccess<MapMotherboardPanel, MapMotherboardPanelTrackableIcon>("_trackablePrefab");
            _parent = AccessTools.FieldRefAccess<MapMotherboardPanel, Transform>("_trackableParent");
            _root = AccessTools.FieldRefAccess<MapMotherboardPanel, RectTransform>("_mapRoot");
            _clickedPanel = AccessTools.FieldRefAccess<MapMotherboardPanelMouseHandler, MapMotherboardPanel>("_mapMotherboardPanel");
            _clickedText = AccessTools.FieldRefAccess<MapMotherboardPanelMouseHandler, StringBuilder>("_stringBuilder");
            harmony.Patch(update, postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CometSkyIcons), nameof(UpdatePostfix))));
            harmony.Patch(click, postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CometSkyIcons), nameof(ClickPostfix))));
        }

        /// <summary>The game's beacons are in the panel's list; the comet's icons join them and the panel is drawn again with both.</summary>
        private static void UpdatePostfix(MapMotherboardPanel __instance)
        {
            try
            {
                if (GameManager.IsBatchMode || __instance.TrackablesToggle == null || !__instance.TrackablesToggle.On)
                {
                    return;
                }
                CometFireControl.View[] icons = CometFireControl.Views;
                if (icons.Length == 0)
                {
                    return;
                }
                List<MapMotherboardPanelTrackableIconData> data = _data(__instance);
                TrackableCollection collection = _collection(__instance);
                RectTransform root = _root(__instance);
                if (data == null || collection == null || root == null)
                {
                    return;
                }
                foreach (CometFireControl.View icon in icons)
                {
                    data.Add(new MapMotherboardPanelTrackableIconData
                    {
                        Id = IconId(icon),
                        WorldPosition = new Vector3((float)icon.X, 0f, (float)icon.Z),
                        Scale = root.localScale.x,
                        Color = LandingColour,
                    });
                }
                collection.Update(data, _prefab(__instance), _parent(__instance));
            }
            catch (Exception e)
            {
                Fault(e);
            }
        }

        /// <summary>A click on the map: the panel's own text, then the comet's icons by name, where each stands and how far.</summary>
        private static void ClickPostfix(MapMotherboardPanelMouseHandler __instance)
        {
            try
            {
                CometFireControl.View[] icons = CometFireControl.Views;
                MapMotherboardPanel panel = _clickedPanel(__instance);
                StringBuilder text = _clickedText(__instance);
                if (icons.Length == 0 || panel == null || text == null)
                {
                    return;
                }
                text.AppendLine();
                text.Append(Describe(icons));
                panel.SetInfoText(text.ToString());
            }
            catch (Exception e)
            {
                Fault(e);
            }
        }

        /// <summary>An id of the panel's own kind that no beacon has: below every thing's, one for each dish's link.</summary>
        private static long IconId(CometFireControl.View icon) => -(1L << 42) - Math.Abs(icon.DishId);

        /// <summary>The icons as the map's text names them: what each stands for, where, and how far from the dish the point under the comet is laid out from.</summary>
        public static string Describe(CometFireControl.View[] icons)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            StringBuilder text = new StringBuilder();
            foreach (CometFireControl.View icon in icons)
            {
                double fromDish = Math.Sqrt((icon.X - icon.DishX) * (icon.X - icon.DishX) + (icon.Z - icon.DishZ) * (icon.Z - icon.DishZ));
                text.Append("<color=#8ce6ff>").Append(icon.Name).Append("</color> <color=grey>[")
                    .Append(Math.Round(icon.X).ToString(c)).Append(", ").Append(Math.Round(icon.Z).ToString(c)).Append("]</color>")
                    .Append(string.Format(c, ", {0:N0} m from the dish", fromDish));
                if (icon.Kind == CometFireControl.ViewKind.OnceDown)
                {
                    text.Append(string.Format(c, ", in {0:N0} s of burn", icon.SecondsToComeDown));
                }
                text.AppendLine();
            }
            return text.ToString();
        }

        private static void Fault(Exception e)
        {
            if (++_faults <= 3)
            {
                Log.Warn("[TR comet icons] A comet's icon on the Map motherboard could not be drawn: " + e.Message);
            }
        }
    }
}
