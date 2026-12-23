using System;
using System.Linq;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Networking;
using LaunchPadBooster;
using LaunchPadBooster.Networking;
using TerraformingReloaded.Patching;

namespace TerraformingReloaded
{
    /// <summary>
    /// The game never sends the planet tank to clients; each client builds its own from the world
    /// file and would go on seeing the untouched planet. This sends the host's.
    ///
    /// It rides LaunchPadBooster's per-mod sections, which are length-prefixed and skipped by a
    /// client that lacks this mod: the cells themselves are synced by the game, so such a client
    /// only misses the outdoor readings and sky. It can join at all only when both games run some
    /// mod that uses LaunchPadBooster networking, because touching Mod.Networking adds a join header
    /// that a game without it neither sends nor accepts.
    ///
    /// The payload is the game's own save object for the tank, walked by reflection, so a gas added
    /// in a later game version is carried without a change here. Host and client run the same game
    /// build, so they walk the same fields in the same order.
    ///
    /// After it come the host's world settings that a client's game evaluates itself: the three
    /// temperature response settings and whether the sky follows the air. A client runs the
    /// temperature formula and rebuilds the sky locally, so without them it would use its own config
    /// for a world whose settings are the host's.
    ///
    /// Then come whether the host's world deletes gas released in space, and how much it has
    /// deleted, for the joining player's readout. Nothing on their game acts on them: the deleting
    /// happens where the mixing runs, which is the host.
    ///
    /// Then come the host's storm floor and ceiling, which the temperature formula applies, so a
    /// client evaluating it during a storm reads what the host reads.
    ///
    /// Then comes the comet event in force on the host, if any (docs/COMET.md section 1). The host
    /// also sends it the moment it is called, as its own message; this copy is for a player who
    /// joins in the middle of it or whose message was lost, and who picks the show up at the time it
    /// has reached.
    ///
    /// Then come the host's Celestial terraforming settings, every one of them, so a joining player's
    /// game works out a comet's orbit, the sky rule's disc and anything else it shows of a comet from
    /// the host's numbers (docs/COMET-ROCKETS.md, "Configuration: Celestial terraforming").
    ///
    /// Then come the comets on the space map, each as the state it is in or set off with, so a joining
    /// player's game places every flight by the same rule on the clock it shares with the host. The
    /// host also sends the list the moment it changes, as its own message.
    ///
    /// Last comes whether comets are on for the host's world (CometsEnabled), which decides on every
    /// player's game whether comets are shown and offered at all.
    ///
    /// The leading byte says what follows. LaunchPadBooster refuses a join between different
    /// versions of the mod, so both ends normally write and read the same layout; the byte still lets
    /// a reader take the planet alone from <see cref="PlanetOnly"/> and skip a layout it does not
    /// know, rather than misread it. The layout of a byte value never changes: a new layout takes a
    /// new value.
    /// </summary>
    public sealed class Sync : IJoinSuffixSerializer, IUpdateSuffixSerializer
    {
        private const byte Nothing = 0;
        private const byte PlanetOnly = 1;
        private const byte PlanetAndSettings = 2;
        private const byte PlanetSettingsAndSpace = 3;
        private const byte PlanetSettingsSpaceAndStormBounds = 4;
        private const byte PlanetSettingsSpaceStormBoundsAndComet = 5;
        private const byte PlanetSettingsSpaceStormBoundsCometAndCelestial = 6;
        private const byte PlanetSettingsSpaceStormBoundsCometCelestialAndMap = 7;
        private const byte PlanetSettingsSpaceStormBoundsCometCelestialMapAndSwitch = 8;

        private static readonly FieldInfo[] MixFields = typeof(GlobalGasMixSaveData)
            .GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(f => f.FieldType == typeof(DoubleReference))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .ToArray();

        private int _faults;

        /// <summary>
        /// Kept apart from the plugin's Awake so that a LaunchPadBooster too old to have this API
        /// fails here, where it can be caught, and costs multiplayer sync rather than the whole mod.
        /// </summary>
        public static void Register(string name, string version)
        {
            Mod mod = new Mod(name, version);
            Sync sync = new Sync();
            mod.Networking.Required = false;
            mod.Networking.JoinSuffixSerializer = sync;
            mod.Networking.UpdateSuffixSerializer = sync;
            // On its own: a LaunchPadBooster without mod messages costs the instant comet delivery,
            // not the planet sync, which carries the comet too. The director is made here so it is
            // there for a comet that arrives with the planet sync; failing that, the first comet
            // command makes it.
            try
            {
                Comets.CometDirector.Install();
                Comets.CometNet.Register(mod);
            }
            catch (Exception e)
            {
                Log.Warn("Comets reach joined players with the planet sync only, up to its interval late: this StationeersLaunchPad has no mod messages. " + e.Message);
            }
        }

        public void SerializeJoinSuffix(RocketBinaryWriter writer) => Write(writer, true);

        public void DeserializeJoinSuffix(RocketBinaryReader reader) => Read(reader);

        public void SerializeUpdateSuffix(RocketBinaryWriter writer)
        {
            // Called for every state update the host sends, every 50 to 100 ms, so several per game
            // tick. Deciding from the tick number keeps this stateless: every update in a two tick
            // window carries the planet, about 20 of them, and a client applies each one whole, so
            // repeats cost bandwidth and nothing else.
            double seconds = Math.Max(1.0, Settings.SyncIntervalSeconds);
            uint every = (uint)Math.Max(2.0, Math.Round(seconds / Math.Max(0.05, GameManager.GameTickSpeedSeconds)));
            Write(writer, GameManager.GameTickCount % every < 2);
        }

        public void DeserializeUpdateSuffix(RocketBinaryReader reader) => Read(reader);

        private void Write(RocketBinaryWriter writer, bool due)
        {
            PlanetaryAtmosphereSaveData data = null;
            if (due && Gate.Enabled())
            {
                try
                {
                    data = PlanetaryAtmosphereSimulation.Save();
                }
                catch (Exception e)
                {
                    Fault("Could not snapshot the planet for clients: " + e.Message);
                }
            }
            if (data?.GlobalGasMix == null || data.LiquidClouds == null || data.IceClouds == null || data.IceCaps == null)
            {
                writer.WriteByte(Nothing);
                return;
            }
            writer.WriteByte(PlanetSettingsSpaceStormBoundsCometCelestialMapAndSwitch);
            writer.WriteInt32(MixFields.Length);
            WriteMix(writer, data.GlobalGasMix);
            WriteMix(writer, data.LiquidClouds);
            WriteMix(writer, data.IceClouds);
            WriteMix(writer, data.IceCaps);
            writer.WriteDouble(data.LatentOffset?.Value ?? 0.0);
            writer.WriteDouble(data.ExternalOffset?.Value ?? 0.0);
            writer.WriteDouble(Effective.GhgResponseScale);
            writer.WriteDouble(Effective.DensityResponseScale);
            writer.WriteDouble(Effective.AirlessAlbedo);
            writer.WriteBoolean(Effective.DynamicSky);
            writer.WriteBoolean(Effective.SpaceDeletesGas);
            writer.WriteBoolean(Space.Installed);
            writer.WriteDouble(Space.LostMoles);
            StormBounds bounds = Effective.StormBounds;
            WriteBound(writer, bounds.FloorKelvin);
            WriteBound(writer, bounds.CeilingKelvin);
            Comets.CometEvent comet = Comets.CometDirector.ForSync();
            writer.WriteBoolean(comet != null);
            comet?.Write(writer);
            double[] celestial = Effective.Celestial.ToArray();
            writer.WriteInt32(celestial.Length);
            foreach (double value in celestial)
            {
                writer.WriteDouble(value);
            }
            Comets.CometMap.Write(writer, Comets.CometMap.All);
            writer.WriteBoolean(Effective.CometsEnabled);
        }

        private static double[] ReadCelestial(RocketBinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > 1000)
            {
                throw new InvalidOperationException("the host's Celestial terraforming settings claim " + count + " values");
            }
            double[] values = new double[count];
            for (int i = 0; i < count; i++)
            {
                values[i] = reader.ReadDouble();
            }
            return values;
        }

        private static void WriteBound(RocketBinaryWriter writer, double? kelvin)
        {
            writer.WriteBoolean(kelvin.HasValue);
            writer.WriteDouble(kelvin ?? 0.0);
        }

        private static double? ReadBound(RocketBinaryReader reader)
        {
            bool set = reader.ReadBoolean();
            double kelvin = reader.ReadDouble();
            return set ? kelvin : (double?)null;
        }

        /// <summary>
        /// The host's world settings a client's game evaluates itself. A plain struct, not a record:
        /// net472 has no IsExternalInit.
        /// </summary>
        private readonly struct HostSettings
        {
            public readonly double GhgResponseScale;
            public readonly double DensityResponseScale;
            public readonly double AirlessAlbedo;
            public readonly bool DynamicSky;

            public HostSettings(RocketBinaryReader reader)
            {
                GhgResponseScale = reader.ReadDouble();
                DensityResponseScale = reader.ReadDouble();
                AirlessAlbedo = reader.ReadDouble();
                DynamicSky = reader.ReadBoolean();
            }
        }

        /// <summary>What the host's world does with gas released in space, for the readout only.</summary>
        private readonly struct HostSpace
        {
            public readonly bool Deletes;
            public readonly bool Installed;
            public readonly double LostMoles;

            public HostSpace(RocketBinaryReader reader)
            {
                Deletes = reader.ReadBoolean();
                Installed = reader.ReadBoolean();
                LostMoles = reader.ReadDouble();
            }
        }

        private void Read(RocketBinaryReader reader)
        {
            try
            {
                byte kind = reader.ReadByte();
                if (kind < PlanetOnly || kind > PlanetSettingsSpaceStormBoundsCometCelestialMapAndSwitch)
                {
                    return;
                }
                // A different field count means a different game build. The section is bounded by
                // LaunchPadBooster, so walking away mid-payload is safe.
                if (reader.ReadInt32() != MixFields.Length)
                {
                    Fault("Host sent a planet state this game build cannot read. Ignored.");
                    return;
                }
                PlanetaryAtmosphereSaveData data = new PlanetaryAtmosphereSaveData
                {
                    GlobalGasMix = ReadMix(reader),
                    LiquidClouds = ReadMix(reader),
                    IceClouds = ReadMix(reader),
                    IceCaps = ReadMix(reader),
                    LatentOffset = new DoubleReference(reader.ReadDouble()),
                    ExternalOffset = new DoubleReference(reader.ReadDouble()),
                };
                HostSettings? settings = kind >= PlanetAndSettings ? new HostSettings(reader) : (HostSettings?)null;
                HostSpace? space = kind >= PlanetSettingsAndSpace ? new HostSpace(reader) : (HostSpace?)null;
                StormBounds bounds = kind >= PlanetSettingsSpaceAndStormBounds
                    ? new StormBounds(ReadBound(reader), ReadBound(reader))
                    : null;
                Comets.CometEvent comet = kind >= PlanetSettingsSpaceStormBoundsAndComet && reader.ReadBoolean()
                    ? Comets.CometEvent.Read(reader)
                    : null;
                double[] celestial = kind >= PlanetSettingsSpaceStormBoundsCometAndCelestial ? ReadCelestial(reader) : null;
                Comets.FireLink[] links = null;
                Comets.CometLanding[] landings = null;
                Comets.CometBurn[] burns = null;
                Comets.MapComet[] map = kind >= PlanetSettingsSpaceStormBoundsCometCelestialAndMap ? Comets.CometMap.Read(reader, out links, out landings, out burns) : null;
                // A host from before the switch had comets on; one that sends it decides it.
                bool comets = kind < PlanetSettingsSpaceStormBoundsCometCelestialMapAndSwitch || reader.ReadBoolean();
                if (!NetworkManager.IsClient || PlanetaryAtmosphereSimulation.GetGlobalGasMix() == null)
                {
                    return;
                }
                if (comet != null)
                {
                    Comets.CometDirector.FromHost(comet);
                }
                if (map != null)
                {
                    Comets.CometMap.FromHost(map, links, landings, burns);
                }
                // Every take and clone divides by the tank volume.
                if (data.GlobalGasMix.Volume.Value <= 0.0 || data.LiquidClouds.Volume.Value <= 0.0
                    || data.IceClouds.Volume.Value <= 0.0 || data.IceCaps.Volume.Value <= 0.0)
                {
                    Fault("Host sent a planet state with no volume. Ignored.");
                    return;
                }
                // The revision only decides whether Load discards old saves; this is live data.
                PlanetaryAtmosphereSimulation.Load(data, int.MaxValue);
                if (settings.HasValue)
                {
                    Apply(settings.Value);
                }
                if (space.HasValue)
                {
                    Space.FromHost(space.Value.Deletes, space.Value.Installed, space.Value.LostMoles);
                }
                if (bounds != null)
                {
                    Apply(bounds);
                }
                if (celestial != null)
                {
                    Apply(celestial);
                }
                Effective.CometsEnabled = comets;
                Gate.SetHostPlanet(true);
            }
            catch (Exception e)
            {
                Fault("Could not apply the host's planet state: " + e.Message);
            }
        }

        /// <summary>
        /// Checked against the same ranges as a world's settings file: a value the config editor
        /// would refuse leaves this game's own in place for that one setting.
        /// </summary>
        private void Apply(in HostSettings host)
        {
            if (Limits.GhgResponseScale.Holds(host.GhgResponseScale))
            {
                Effective.GhgResponseScale = host.GhgResponseScale;
            }
            else
            {
                Fault("Host sent a greenhouse response outside what the setting accepts. This game's own is used.");
            }
            if (Limits.DensityResponseScale.Holds(host.DensityResponseScale))
            {
                Effective.DensityResponseScale = host.DensityResponseScale;
            }
            else
            {
                Fault("Host sent an air density response outside what the setting accepts. This game's own is used.");
            }
            if (Limits.AirlessAlbedo.Holds(host.AirlessAlbedo))
            {
                Effective.AirlessAlbedo = host.AirlessAlbedo;
            }
            else
            {
                Fault("Host sent an airless reflectivity outside what the setting accepts. This game's own is used.");
            }
            Effective.DynamicSky = host.DynamicSky;
            Sidecar.TakenFromHost();
        }

        /// <summary>
        /// The host's storm bounds, checked against the same ranges as a world's settings file: a
        /// bound the config editor would refuse leaves this game's own in place for that bound.
        /// </summary>
        private void Apply(StormBounds host)
        {
            StormBounds own = Effective.StormBounds;
            double? floor = Accepted(host.FloorKelvin, Limits.StormFloorKelvin, own.FloorKelvin, "storm floor");
            double? ceiling = Accepted(host.CeilingKelvin, Limits.StormCeilingKelvin, own.CeilingKelvin, "storm ceiling");
            if (floor != own.FloorKelvin || ceiling != own.CeilingKelvin)
            {
                Effective.StormBounds = new StormBounds(floor, ceiling);
            }
        }

        /// <summary>
        /// The host's Celestial terraforming settings, each checked against its own range from the one
        /// declaration a world's settings file is checked against: one the config editor would refuse
        /// keeps this game's own for that setting. A host with a different list of settings is a
        /// different build, and its list is not read at all.
        /// </summary>
        private void Apply(double[] host)
        {
            Comets.CelestialSetting[] all = Comets.CelestialSettings.All;
            if (host.Length != all.Length)
            {
                Fault("Host sent " + host.Length + " Celestial terraforming settings where this build has " + all.Length + ". This game's own are used.");
                return;
            }
            Comets.CelestialTuning taken = Effective.Celestial;
            foreach (Comets.CelestialSetting setting in all)
            {
                double value = host[setting.Index];
                if (setting.Range.Holds(value))
                {
                    taken = taken.With(setting, value);
                }
                else
                {
                    Fault("Host sent a " + setting.Key + " outside what the setting accepts. This game's own is used.");
                }
            }
            Effective.Celestial = taken;
        }

        private double? Accepted(double? host, Range range, double? own, string what)
        {
            if (!host.HasValue || range.AboveMin.Holds(host.Value))
            {
                return host;
            }
            Fault("Host sent a " + what + " outside what the setting accepts. This game's own is used.");
            return own;
        }

        private static void WriteMix(RocketBinaryWriter writer, GlobalGasMixSaveData mix)
        {
            foreach (FieldInfo field in MixFields)
            {
                writer.WriteDouble((field.GetValue(mix) as DoubleReference)?.Value ?? 0.0);
            }
        }

        private static GlobalGasMixSaveData ReadMix(RocketBinaryReader reader)
        {
            GlobalGasMixSaveData mix = new GlobalGasMixSaveData();
            foreach (FieldInfo field in MixFields)
            {
                double value = reader.ReadDouble();
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    value = 0.0;
                }
                field.SetValue(mix, new DoubleReference(value));
            }
            return mix;
        }

        private void Fault(string message)
        {
            if (++_faults <= 3)
            {
                Log.Warn(message);
            }
        }
    }
}
