using System;
using System.IO;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using TerraformingReloaded.Patching;
using Util.Commands;

namespace TerraformingReloaded
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "xceled.stationeers.terraformingreloaded";
        public const string PluginName = "Terraforming Reloaded";
        public const string PluginVersion = "0.25.2";

        /// <summary>The game build the patches were last checked against. Advisory only.</summary>
        private const string TestedGameVersion = "0.2.6437.27829";

        /// <summary>The AppDomain slot holding the path of the copy of the mod that started first in this game.</summary>
        private const string LoadedSlot = "xceled.stationeers.terraformingreloaded.loaded";

        private void Awake()
        {
            Log.InfoSink = Logger.LogInfo;
            Log.WarnSink = Logger.LogWarning;
            Log.ErrorSink = Logger.LogError;

            // Two copies in one game (a Workshop subscription beside a local copy, both enabled) are two assemblies,
            // each with statics of its own; the second would find the tank's call sites already rewritten by the
            // first and report a failed conversion. The process-wide slot says which copy started first.
            string here = typeof(Plugin).Assembly.Location;
            if (AppDomain.CurrentDomain.GetData(LoadedSlot) is string first && first != here)
            {
                Logger.LogError($"Terraforming Reloaded is loaded twice ({first} and {here}); only the first is active. Keep one copy: disable or remove the other.");
                return;
            }
            AppDomain.CurrentDomain.SetData(LoadedSlot, here);

            BindConfig();

            if (!Settings.Enabled)
            {
                Logger.LogInfo("Disabled in config; nothing patched.");
                return;
            }

            try
            {
                Climate.Load(Path.Combine(Paths.ConfigPath, "TerraformingReloaded.curves.xml"));
            }
            catch (Exception e)
            {
                Logger.LogError("Response curves failed to load; worlds without their own curves will not change temperature. " + e);
            }

            Patcher.Report report;
            try
            {
                report = Patcher.Apply(new Harmony(PluginGuid));
            }
            catch (Exception e)
            {
                Gate.Arm(false);
                Logger.LogError("Patching failed; the planet is left as shipped. " + e);
                return;
            }

            if (report.Armed)
            {
                Logger.LogInfo("Active: " + string.Join(", ", report.Applied));
            }

            try
            {
                string version = Assets.Scripts.GameManager.GetGameVersion();
                if (!string.IsNullOrEmpty(version) && !version.Contains(TestedGameVersion))
                {
                    Logger.LogInfo($"Game is {version}; last checked against {TestedGameVersion}. The patches verify themselves, so this is only a note.");
                }
            }
            catch (Exception)
            {
                // A version string is not worth failing over.
            }

            try
            {
                RegisterSync();
            }
            catch (Exception e)
            {
                Logger.LogWarning("Multiplayer sync is off: this StationeersLaunchPad has no mod networking. Single player and hosting are unaffected; clients will not see the changed planet. " + e.Message);
            }

            string comets = Comets.CometRules.Verdict ?? Comets.CometGround.Verdict;
            if (comets == null)
            {
                Logger.LogInfo("Comet rules checked: the safe distance, how far a fireball is seen and where a console comet comes down, the wave, the push, the sound, the sky, the show drawn from its yield, the zones near the impact, whose view a console comet is aimed from, the ground under an impact and its drop on curved worlds.");
            }
            else
            {
                Logger.LogWarning("Comets are off: their rules did not pass their own check (" + comets + ").");
            }
            string celestial = Comets.CelestialRules.Verdict;
            if (celestial == null)
            {
                Logger.LogInfo("Celestial terraforming rules checked: flight by the rocket rule, a comet's place along its route over time, the size multiplier against the planet's size, what Cut makes, the orbit, the impact zones, the losses, and the defaults' derivations, the landing area's reach among them.");
            }
            else
            {
                Logger.LogWarning("Celestial terraforming rules did not pass their own check (" + celestial + ").");
            }

            try
            {
                TerraformCommand.CurvesPath = Path.Combine(Paths.ConfigPath, "TerraformingReloaded.curves.xml");
                CommandLine.AddCommand("terraform", new TerraformCommand());
            }
            catch (Exception e)
            {
                Logger.LogWarning("Console command not registered: " + e.Message);
            }
        }

        private float _nextStatus;
        private bool _statusFailed;

        /// <summary>
        /// Status to the log on a timer, for diagnosing. On the main thread and independent of the
        /// game tick on purpose: it still reports when the simulation is paused or the planet is off,
        /// which is exactly when someone needs it.
        /// </summary>
        private void Update()
        {
            double seconds = Settings.StatusLogSeconds;
            if (seconds <= 0.0 || _statusFailed || UnityEngine.Time.unscaledTime < _nextStatus)
            {
                return;
            }
            _nextStatus = UnityEngine.Time.unscaledTime + (float)Math.Max(1.0, seconds);
            try
            {
                Logger.LogInfo(TerraformCommand.Status());
            }
            catch (Exception e)
            {
                _statusFailed = true;
                Logger.LogWarning("Status readout failed and is now off: " + e);
            }
        }

        // Its own method, never inlined: the LaunchPadBooster types resolve when this is compiled,
        // which is what lets Awake catch their absence.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RegisterSync() => Sync.Register(PluginName, PluginVersion);

        private void BindConfig()
        {
            // StationeersLaunchPad's in-game config editor shows every entry bound here. It reads the
            // value range for bounds, and these tags for the label, the order, the number format and
            // whether to warn that a restart is needed. They are plain BCL pairs, so nothing here
            // depends on LaunchPad.
            Bind("General", "Enabled", Settings.Enabled, "Master switch. Off leaves the game exactly as shipped.",
                v => Settings.Enabled = v, null, "Enabled", 0, null, true);
            Bind("General", "DynamicSky", Settings.DynamicSky, "Let the sky thin and thicken with the planet air.",
                v => Settings.DynamicSky = v, null, "Sky follows the air", 1, world: true);

            // The size slider always shows the size in force, so a player can see what each preset
            // means, and is greyed out and ignored unless the preset is Custom. Showing a preset's size
            // means writing it into the slider's entry, and BepInEx saves every write, so the share a
            // player typed for Custom is kept in a hidden entry of its own and put back when they
            // choose Custom again.
            ConfigEntry<PlanetSizePreset> preset = null;
            ConfigEntry<double> custom = null;
            ConfigEntry<double> typed = null;
            Action<bool> dimCustom = null;
            bool showing = false;
            Action applySize = () =>
            {
                if (preset == null || custom == null || typed == null || showing)
                {
                    return;
                }
                bool isCustom = preset.Value == PlanetSizePreset.Custom;
                double size = isCustom ? typed.Value : PresetSize(preset.Value);
                showing = true;
                try
                {
                    if (custom.Value != size)
                    {
                        custom.Value = size;
                    }
                }
                finally
                {
                    showing = false;
                }
                Settings.PlanetSize = size;
                dimCustom?.Invoke(!isCustom);
            };
            preset = Bind("Pace", "PlanetSize", PlanetSizePreset.Standard,
                "How big the planet is, which sets how long terraforming takes and nothing else: the air, pressure and temperature you start with are the same at any size.",
                _ => applySize(), null, "Planet size", 5);
            custom = Bind("Pace", "CustomPlanetSize", 0.05,
                "Planet size as a share of the shipped planet. Shows the size of the preset chosen above; used when Planet size is Custom. 0.05 is one twentieth. Time to terraform scales in proportion.",
                v =>
                {
                    // Only a player's own edit, made while Custom is chosen, is theirs to keep.
                    if (!showing && typed != null && preset != null && preset.Value == PlanetSizePreset.Custom)
                    {
                        typed.Value = v;
                    }
                    applySize();
                },
                new AcceptableValueRange<double>(0.0001, 10.0), "Custom planet size", 6, "%.4f",
                disabled: preset.Value != PlanetSizePreset.Custom);
            // Seeded from the slider on the first start of this version, which is the best record of
            // what the player last had there, so an existing custom size carries over.
            typed = Bind("Pace", "CustomPlanetSizeTyped", custom.Value,
                "The share typed for Custom, kept while a preset is shown in Custom planet size.",
                _ => applySize(), new AcceptableValueRange<double>(0.0001, 10.0), visible: false);
            // With Custom chosen the two differ at a start only when the file was changed by hand, and the
            // size the player sees there is the one that counts. With a preset chosen it is the preset's.
            if (preset.Value == PlanetSizePreset.Custom && typed.Value != custom.Value)
            {
                typed.Value = custom.Value;
            }
            dimCustom = Dimmer(custom);
            applySize();

            Bind("Climate", "GhgResponseScale", Settings.GhgResponseScale,
                "Strength of the greenhouse response on worlds that ship without one. 0 turns it off. Mars is not affected by this. On worlds that start hot under greenhouse air (Venus, Vulcan) the warming side is fixed by where the world starts and where bare rock would be, so this only changes their cooling side.",
                v => Settings.GhgResponseScale = v,
                Bounds(Limits.GhgResponseScale), "Greenhouse strength", 10, "%.2f", world: true);
            Bind("Climate", "DensityResponseScale", Settings.DensityResponseScale,
                "How quickly thickening air evens out day and night on worlds that ship without a density response. 0 turns it off, above 1 it bites sooner. Air thick enough to end the swing ends it at any strength. Mars is not affected by this.",
                v => Settings.DensityResponseScale = v,
                Bounds(Limits.DensityResponseScale), "Air density strength", 11, "%.2f", world: true);
            Bind("Climate", "AirlessAlbedo", Settings.AirlessAlbedo,
                "Share of sunlight an airless world (Moon, Mimas) reflects. Sets the temperature its first air settles toward: lower is warmer.",
                v => Settings.AirlessAlbedo = v,
                Bounds(Limits.AirlessAlbedo), "Airless world reflectivity", 12, "%.2f", world: true);
            Bind("Climate", "MaxPressureKPa", Settings.MaxPressureKPa,
                "Ceiling on the planet air pressure. 0 means no ceiling. DESTRUCTIVE: whenever a planet is above its ceiling, at its hottest hour, the excess air is deleted for good and the loss is saved. Set it below a world's starting pressure and most of its air is gone within a day.",
                v => Settings.MaxPressureKPa = v, Bounds(Limits.MaxPressureKPa), "Pressure ceiling (kPa)", 13, "%.0f", world: true);
            Bind("Climate", "WeatherOnWeatherlessWorlds", Settings.WeatherOnWeatherlessWorlds,
                "Let filled clouds rain and snow on worlds that ship with no weather of their own, such as Mimas. Clouds only fill once you have given the world air.",
                v => Settings.WeatherOnWeatherlessWorlds = v, null, "Rain or snow on worlds with no weather", 14, world: true);

            Bind("Heat", "ExternalHeatHalfLifeMinutes", Settings.ExternalHeatHalfLifeMinutes,
                "Heat your base and vented gas add to the planet fades like a planet radiating to space. Real-time minutes for it to halve. 0 never fades, which lets it build without limit.",
                v => Settings.ExternalHeatHalfLifeMinutes = v,
                Bounds(Limits.ExternalHeatHalfLifeMinutes), "Added heat half-life (min)", 20, "%.0f", world: true);
            Bind("Heat", "MaxExternalOffsetKelvin", Settings.MaxExternalOffsetKelvin,
                "Most that added heat may shift the planet temperature, in kelvin, either way.",
                v => Settings.MaxExternalOffsetKelvin = v,
                Bounds(Limits.MaxExternalOffsetKelvin), "Added heat limit (K)", 21, "%.0f", world: true);

            // Storms. Two independent rules, either of which stops a world scheduling its own storm,
            // and every threshold one of them uses (docs/STORMS.md). Their own section because Climate
            // already carries five settings and nine more would swamp it.
            Bind("Storms", "StormsStopWhenStripped", Settings.StormsStopWhenStripped,
                "Once most of a world's starting air is gone, it stops scheduling its own storm. Does not apply to solar storms.",
                v => Settings.StormsStopWhenStripped = v, null, "Stripping the air stops storms", 50, world: true);
            Bind("Storms", "StrippedAtmosphereShare", Settings.StrippedAtmosphereShare,
                "Share of the air the world started with, below which storms stop. 0 means every last mole.",
                v => Settings.StrippedAtmosphereShare = v, Bounds(Limits.StrippedAtmosphereShare), "Stripped below (% of start)", 51, "%.1f", world: true);
            Bind("Storms", "StormsStopWhenAtmosphereIsMild", Settings.StormsStopWhenAtmosphereIsMild,
                "A world whose air is temperate, thick and clean stops scheduling its own storm.",
                v => Settings.StormsStopWhenAtmosphereIsMild = v, null, "Mild air stops storms", 52, world: true);
            Bind("Storms", "MildAtmosphereColdestKelvin", Settings.MildAtmosphereColdestKelvin,
                "Coldest the air may get across a day, in kelvin, and still count as mild.",
                v => Settings.MildAtmosphereColdestKelvin = v, Bounds(Limits.MildAtmosphereColdestKelvin), "Coldest air (K)", 53, "%.2f", world: true);
            Bind("Storms", "MildAtmosphereHottestKelvin", Settings.MildAtmosphereHottestKelvin,
                "Hottest the air may get across a day, in kelvin, and still count as mild.",
                v => Settings.MildAtmosphereHottestKelvin = v, Bounds(Limits.MildAtmosphereHottestKelvin), "Hottest air (K)", 54, "%.2f", world: true);
            Bind("Storms", "MildAtmosphereMinPressureKpa", Settings.MildAtmosphereMinPressureKpa,
                "Least air pressure that counts as mild.",
                v => Settings.MildAtmosphereMinPressureKpa = v, Bounds(Limits.MildAtmosphereMinPressureKpa), "Minimum pressure (kPa)", 55, "%.2f", world: true);
            Bind("Storms", "MildAtmosphereMaxPressureKpa", Settings.MildAtmosphereMaxPressureKpa,
                "Most air pressure that counts as mild.",
                v => Settings.MildAtmosphereMaxPressureKpa = v, Bounds(Limits.MildAtmosphereMaxPressureKpa), "Maximum pressure (kPa)", 56, "%.2f", world: true);
            Bind("Storms", "MildAtmosphereMaxToxinsKpa", Settings.MildAtmosphereMaxToxinsKpa,
                "Most toxic gas allowed, in kilopascals, measured at the hottest point of the day.",
                v => Settings.MildAtmosphereMaxToxinsKpa = v, Bounds(Limits.MildAtmosphereMaxToxinsKpa), "Most toxins (kPa)", 57, "%.2f", world: true);
            Bind("Storms", "MildAtmosphereStopsSolarStorms", Settings.MildAtmosphereStopsSolarStorms,
                "Air shields radiation, so a mild world stops solar storms as well. Off by default: on the Moon they give four times normal solar power.",
                v => Settings.MildAtmosphereStopsSolarStorms = v, null, "Mild air stops solar storms too", 58, world: true);
            Bind("Storms", "StormFloorKelvin", Settings.StormFloorKelvin,
                "Coldest a storm may take the planet, in kelvin. 0 means no floor. While a storm runs, its cold never takes the planet below this; a planet already colder without the storm stays where it is. Only the storm's own effect is limited. A world saved without this setting has no floor until you set one for that world.",
                v => Settings.StormFloorKelvin = v, Bounds(Limits.StormFloorKelvin), "Storm floor (K)", 59, "%.2f", world: true);
            Bind("Storms", "StormCeilingKelvin", Settings.StormCeilingKelvin,
                "Hottest a storm may take the planet, in kelvin. 0 means no ceiling. While a storm runs, its heat never takes the planet above this; a planet already hotter without the storm stays where it is. Only the storm's own effect is limited. A world saved without this setting has no ceiling until you set one for that world.",
                v => Settings.StormCeilingKelvin = v, Bounds(Limits.StormCeilingKelvin), "Storm ceiling (K)", 60, "%.2f", world: true);

            // Trace gases. Their own section: they decide how outdoor air near a base draws from the
            // planet, which is neither climate nor storms.
            Bind("Trace gases", "TraceGasGatheringEnabled", Settings.TraceGasGatheringEnabled,
                "EXPERIMENTAL, off by default. A gas the planet's air holds only a trace of gathers in the outdoor air beside your base, where it burns off or reaches your intakes, instead of lingering thinly over the whole planet for hours. Every mole comes out of the planet's air; nothing is created. The two settings below tune it.",
                v => Settings.TraceGasGatheringEnabled = v, null, "Trace gases gather (experimental)", 60, world: true);
            Bind("Trace gases", "TraceGasGathering", Settings.TraceGasGathering,
                "Speed at the trace line: how many times faster than any other gas the outdoor air beside your base draws a gas the planet holds just under the trace line. Default 200, settable 1 to 2000; 1 turns gathering off. Below the line the speed doubles for every factor of ten, up to 10x the line speed.",
                v => Settings.TraceGasGathering = v, Bounds(Limits.TraceGasGathering), "Speed at the trace line (x)", 61, "%.0f", world: true);
            Bind("Trace gases", "TraceGasLine", Settings.TraceGasLine,
                "Below how much a gas counts as a trace, in moles per outdoor cell (8,000 litres) of the planet's air. The default is a hundred times the least the game keeps in a cell, and well under the thinnest gas any world starts with. 0 turns gathering off.",
                v => Settings.TraceGasLine = v, Bounds(Limits.TraceGasLine), "Trace below (mol per cell)", 62, "%.5f", world: true);

            // Space. Its own section: it decides where gas released above the space line goes, which
            // is none of climate, storms or trace gases, and it is the second setting that deletes.
            Bind("Space", "SpaceDeletesGas", Settings.SpaceDeletesGas,
                "DESTRUCTIVE, off by default. Gas released at or above 1,000 m, where rockets in space are, is deleted instead of drifting back down to the planet, so venting from a rocket in space takes gas off the planet for good. What is deleted is saved as gone. In multiplayer the host's world setting applies to everyone, so gas any player vents in space is deleted. A world saved without this setting has it off until you turn it on for that world.",
                v => Settings.SpaceDeletesGas = v, null, "Gas released in space is deleted", 70, world: true);

            // Rockets. Its own section: it decides how an engine burns, which is none of the above.
            Bind("Rockets", "RocketsBurnCompletely", Settings.RocketsBurnCompletely,
                "On by default. Rocket engines burn all of the propellant that runs out first, instead of 96 % of it, so a mix with exactly the right amount of oxidiser, or too little, leaves no oxygen in the exhaust to start fires on a world whose air burns. A mix with too much oxidiser still blows the extra out. Engines give about 4 % more thrust for the same propellant. A rocket's automatic landing counts on the most thrust that rocket has ever had, so after flying with this on, turning it off (or switching to a mix with much more fuel) can bring a landing in too fast instead of calling it off. With this on, about 68 % methane to 32 % oxygen gives the thrust a 2:1 mix gives without it. A world saved without this setting takes the config's.",
                v => Settings.RocketsBurnCompletely = v, null, "Rocket engines burn completely", 80, world: true);

            // Fire. Its own section: it decides whether the planet's own air burns, which is none of the above.
            Bind("Fire", "PlanetAirBurns", Settings.PlanetAirBurns,
                "Off by default. When the planet's air holds a fuel and an oxidiser and would catch fire (its hottest hour is past the point where that air lights by itself, or a fire outdoors touches it), it burns as one big cell, by the game's own burning rules. While it burns, it stops handing the outdoor air the gas it is using up, so gas that drains from a leak never comes back to burn around your base. The heat warms the planet with no limit and fades like any other added heat; a big burn becomes a heat wave. A world saved without this setting takes the config's.",
                v => Settings.PlanetAirBurns = v, null, "The planet's air burns", 90, world: true);
            Bind("Fire", "PlanetHoldsBackWhileIgnitable", Settings.PlanetHoldsBackWhileIgnitable,
                "Off by default; acts only with PlanetAirBurns on. Whenever the planet's air would light itself (its hottest hour is past the point where that air lights by itself), the planet holds back from the outdoor air the gas its fire would use up, burning or not, even before there is any. On Vulcan that is every oxidiser, all the time, so the tick a leak drains into the planet hands none of it to the outdoor air around your base. Off, it is held back only while the planet burns, and that first tick's share reaches every outdoor cell beside open ground. A world saved without this setting takes the config's.",
                v => Settings.PlanetHoldsBackWhileIgnitable = v, null, "Hold back what would burn whenever the air would light", 91, world: true);
            Bind("Trace gases", "PlanetKeepsTraceGas", Settings.PlanetKeepsTraceGas,
                "Off by default. The game deletes any gas an outdoor cell holds less than 0.00001 mol of, so a gas the planet's air holds so little of that one outdoor cell's draw of it falls under that is drawn and deleted every tick by every outdoor cell beside open ground, until it is gone. On, the planet keeps such a gas instead of handing it out: nothing is deleted, and none of it reaches the outdoor air. A world saved without this setting takes the config's.",
                v => Settings.PlanetKeepsTraceGas = v, null, "The planet keeps gas too thin for outdoor air", 63, world: true);

            // Celestial terraforming. The switch for comets, then one entry for every tuning number of
            // comets made and brought down by rocket, each declared once with its default and range
            // (Comets.CelestialSettings).
            Bind(Comets.CelestialSettings.Section, "CometsEnabled", Settings.CometsEnabled,
                "EXPERIMENTAL, off by default. Enable at your own risk. Comets: cut from ice and mineral sites on the space map by rocket, flown to the planet's orbit, seen in the sky and brought down where you aim them, bringing gas or blasting air away, with an impact that can wreck a base, yours included. Also the console comet and the comet debug commands. Turned off in a world that has comets, they stay as they are, stopped where they were, and carry on when it is turned on again. In multiplayer the host's world setting applies to everyone. A world saved without this setting takes the config's.",
                v => Settings.CometsEnabled = v, null, "Comets (experimental)", Comets.CelestialSettings.FirstOrder - 1, world: true);
            foreach (Comets.CelestialSetting setting in Comets.CelestialSettings.All)
            {
                Comets.CelestialSetting one = setting;
                Bind(Comets.CelestialSettings.Section, one.Key, one.Default, one.Description,
                    v => Settings.Celestial = Settings.Celestial.With(one, v),
                    Bounds(one.Range), one.Label, Comets.CelestialSettings.FirstOrder + one.Index, one.Format, world: true);
            }

            Bind("Multiplayer", "SyncIntervalSeconds", Settings.SyncIntervalSeconds,
                "How often the host sends the planet state to clients.",
                v => Settings.SyncIntervalSeconds = v, new AcceptableValueRange<double>(1.0, 120.0), "Sync interval (s)", 30, "%.0f");

            Bind("Diagnostics", "StatusLogSeconds", Settings.StatusLogSeconds,
                "Write the terraform status to the log this often, in seconds. 0 is off. The console command shows the same thing.",
                v => Settings.StatusLogSeconds = v, new AcceptableValueRange<double>(0.0, 3600.0), "Status to log every (s)", 40, "%.0f");

            // The values in force start as the config, because no world is being played yet. The
            // pressure ceiling is not seeded, and cannot be: a ceiling belongs to a world.
            Sidecar.SeedFromConfig();
        }

        /// <summary>
        /// The config editor's bounds for a setting, built from the one declaration in
        /// <see cref="Limits"/>. The same numbers check what comes out of a world's settings file,
        /// so a hand-edited file cannot hold a value the editor itself would refuse, and changing a
        /// range in one place cannot leave the other behind.
        /// </summary>
        private static AcceptableValueRange<double> Bounds(Range limits)
        {
            return new AcceptableValueRange<double>(limits.Min, limits.Max);
        }

        private ConfigEntry<T> Bind<T>(string section, string key, T fallback, string description, Action<T> apply,
            AcceptableValueBase range = null, string label = null, int order = 0, string format = null, bool restart = false,
            bool? disabled = null, bool world = false, bool visible = true)
        {
            if (world)
            {
                // Said in the entry itself, because the config editor is where a player would
                // otherwise expect a change to reach the world they are in.
                description += " Only new worlds take this value. To change a world already started, use terraform set " + key + " <value> while playing it.";
            }
            var tags = new System.Collections.Generic.List<object> { new System.Collections.Generic.KeyValuePair<string, int>("Order", order) };
            if (disabled.HasValue)
            {
                tags.Add(new System.Collections.Generic.KeyValuePair<string, bool>("Disabled", disabled.Value));
            }
            if (!visible)
            {
                tags.Add(new System.Collections.Generic.KeyValuePair<string, bool>("Visible", false));
            }
            if (label != null)
            {
                tags.Add(new System.Collections.Generic.KeyValuePair<string, string>("DisplayName", label));
            }
            if (format != null)
            {
                tags.Add(new System.Collections.Generic.KeyValuePair<string, string>("Format", format));
            }
            if (restart)
            {
                tags.Add(new System.Collections.Generic.KeyValuePair<string, bool>("RequireRestart", true));
                description += " Needs a restart.";
            }
            ConfigEntry<T> entry = Config.Bind(new ConfigDefinition(section, key), fallback, new ConfigDescription(description, range, tags.ToArray()));
            apply(entry.Value);
            if (!restart)
            {
                // A restart setting really does wait for the restart. A world setting reaches the
                // values in force only while no world is being played (Sidecar.ConfigEdited).
                entry.SettingChanged += (_, __) =>
                {
                    apply(entry.Value);
                    if (world)
                    {
                        Sidecar.ConfigEdited();
                    }
                };
            }
            return entry;
        }

        private static double PresetSize(PlanetSizePreset preset)
        {
            switch (preset)
            {
                case PlanetSizePreset.Short: return 0.01;
                case PlanetSizePreset.Long: return 0.25;
                case PlanetSizePreset.UnmoddedBaseline: return 1.0;
                default: return 0.05;
            }
        }

        /// <summary>
        /// Greys an entry out in the config editor, and lets that be changed while the game runs.
        /// StationeersLaunchPad reads a "Disabled" tag when it builds its rows, and rebuilds them
        /// whenever any setting changes, so writing the tag is enough; the array it reads is the one
        /// passed to ConfigDescription, which keeps the reference. An entry bound without the tag
        /// gets a switch that does nothing, so a LaunchPad that ignores the tag costs nothing either:
        /// the setting still has no effect, it just is not shown as having none.
        /// </summary>
        private static Action<bool> Dimmer(ConfigEntryBase entry)
        {
            object[] tags = entry.Description.Tags;
            for (int i = 0; i < tags.Length; i++)
            {
                if (tags[i] is System.Collections.Generic.KeyValuePair<string, bool> pair && pair.Key == "Disabled")
                {
                    int slot = i;
                    return on => tags[slot] = new System.Collections.Generic.KeyValuePair<string, bool>("Disabled", on);
                }
            }
            return _ => { };
        }
    }
}
