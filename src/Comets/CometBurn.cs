using System;
using System.Globalization;
using System.Xml.Serialization;
using Assets.Scripts.Networking;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// A parked comet's burn under way (docs/COMET-ROCKETS.md, "Ground fire control"): held as its segment in force
    /// (the commanding dish, its throttle and orientation, the pad the landing's disc is around) and what the burn had
    /// given and spent when that segment began, with the moment the segment went on the clock. Where the burn stands
    /// at any moment is the rule's (<see cref="At"/>), so every machine works it out alike from the same numbers.
    /// Never changed once made: a change is a new one.
    /// </summary>
    internal sealed class CometBurn
    {
        public readonly int CometId;

        /// <summary>The dish commanding the segment in force.</summary>
        public readonly long DishId;

        /// <summary>0 to 1: the share of full thrust, and of full draw.</summary>
        public readonly double Throttle;

        /// <summary>Degrees from straight back along the comet's path, positive to the right of its travel.</summary>
        public readonly double Orientation;

        /// <summary>The launch pad nearest the commanding dish (the dish itself on a map with none): the landing's disc is around it.</summary>
        public readonly double PadX;
        public readonly double PadY;
        public readonly double PadZ;

        /// <summary>What the burn had given, backward along the path and to the right, and spent, when the segment in force began.</summary>
        public readonly double Backward;
        public readonly double Right;
        public readonly double Spent;

        /// <summary>Seconds the burn had run when the segment in force began.</summary>
        public readonly double BurnSeconds;

        /// <summary>When the segment went on the clock: its start, or when a burn read from a save went back on. NaN off the clock.</summary>
        public readonly double MarkClock;

        /// <summary>Seconds into the segment at <see cref="MarkClock"/>.</summary>
        public readonly double MarkSeconds;

        /// <summary>When the whole burn began, on the clock, for the log.</summary>
        public readonly double StartClock;

        public CometBurn(int cometId, long dishId, double throttle, double orientation, double padX, double padY, double padZ, double backward, double right, double spent,
            double burnSeconds, double markClock, double markSeconds, double startClock)
        {
            CometId = cometId;
            DishId = dishId;
            Throttle = throttle;
            Orientation = orientation;
            PadX = padX;
            PadY = padY;
            PadZ = padZ;
            Backward = backward;
            Right = right;
            Spent = spent;
            BurnSeconds = burnSeconds;
            MarkClock = markClock;
            MarkSeconds = markSeconds;
            StartClock = startClock;
        }

        public bool OnClock => !double.IsNaN(MarkClock);

        /// <summary>Seconds into the segment in force at <paramref name="clock"/>; off the clock, what it had run then.</summary>
        public double SegmentSecondsAt(double clock) => OnClock ? Math.Max(0.0, MarkSeconds + (clock - MarkClock)) : MarkSeconds;

        /// <summary>Where this burn stands at <paramref name="clock"/>, for this comet, by the rule.</summary>
        public BurnState At(MapComet comet, double clock)
        {
            double fuel = Math.Max(0.0, comet.FuelAtEntry - Spent);
            double seconds = SegmentSecondsAt(clock);
            double lasts = FireControl.SecondsOfFuel(comet.Engines, fuel, Throttle);
            double burnt = Math.Min(seconds, lasts);
            Push push = FireControl.Shipped.Segment(comet.CometKg, comet.Engines, fuel, Throttle, burnt, comet.FuelKgPerMole);
            FireControl.Along(push.DeltaV, Orientation, out double backward, out double right);
            double fuelOutClock = OnClock && !double.IsInfinity(lasts) ? MarkClock + (lasts - MarkSeconds) : double.NaN;
            return new BurnState(Backward + backward, Right + right, Spent + push.Spent, Math.Max(0.0, fuel - push.Spent), BurnSeconds + burnt,
                seconds >= lasts, fuelOutClock);
        }

        /// <summary>A new segment from <paramref name="clock"/>: what the burn has given folded in, the new command in force.</summary>
        public CometBurn Segmented(MapComet comet, double clock, long dishId, double throttle, double orientation, double padX, double padY, double padZ)
        {
            BurnState now = At(comet, clock);
            return new CometBurn(CometId, dishId, throttle, orientation, padX, padY, padZ, now.Backward, now.Right, now.Spent, now.Seconds, clock, 0.0, StartClock);
        }

        /// <summary>Taken off the clock where it stands, as a save or comets turned off take it.</summary>
        public CometBurn OffClock(double clock) =>
            new CometBurn(CometId, DishId, Throttle, Orientation, PadX, PadY, PadZ, Backward, Right, Spent, BurnSeconds, double.NaN, SegmentSecondsAt(clock), StartClock);

        /// <summary>Back on the clock: from now it goes on from the second it stood at.</summary>
        public CometBurn BackOnClock(double clock) =>
            new CometBurn(CometId, DishId, Throttle, Orientation, PadX, PadY, PadZ, Backward, Right, Spent, BurnSeconds, clock, MarkSeconds, StartClock);

        /// <summary>What is wrong with it as read from a save or the wire, or null. Nothing read is trusted.</summary>
        public string Refusal()
        {
            if (!Finite(Throttle) || Throttle < 0.0 || Throttle > 1.0 || !Finite(Orientation) || Math.Abs(Orientation) > 180.0)
            {
                return "a throttle or an orientation out of range";
            }
            if (!Finite(PadX) || !Finite(PadY) || !Finite(PadZ) || Math.Abs(PadX) > 1e7 || Math.Abs(PadY) > 1e7 || Math.Abs(PadZ) > 1e7)
            {
                return "a pad that is not a point in the world";
            }
            if (!Finite(Backward) || !Finite(Right) || Math.Abs(Backward) > 1e7 || Math.Abs(Right) > 1e7 || !Finite(Spent) || Spent < 0.0 || Spent > CometMap.MaxFuel)
            {
                return "a burn's delta-v or fuel out of range";
            }
            if (!Finite(BurnSeconds) || BurnSeconds < 0.0 || !Finite(MarkSeconds) || MarkSeconds < 0.0 || double.IsInfinity(MarkClock) || double.IsInfinity(StartClock))
            {
                return "a burn's time out of range";
            }
            return null;
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        // ---- the wire ------------------------------------------------------------------------------------------

        public void Write(RocketBinaryWriter writer)
        {
            writer.WriteInt32(CometId);
            writer.WriteInt64(DishId);
            writer.WriteDouble(Throttle);
            writer.WriteDouble(Orientation);
            writer.WriteDouble(PadX);
            writer.WriteDouble(PadY);
            writer.WriteDouble(PadZ);
            writer.WriteDouble(Backward);
            writer.WriteDouble(Right);
            writer.WriteDouble(Spent);
            writer.WriteDouble(BurnSeconds);
            writer.WriteDouble(MarkClock);
            writer.WriteDouble(MarkSeconds);
            writer.WriteDouble(StartClock);
        }

        /// <summary>One whole burn from the host; throws on a shape no host of this build writes, so the caller drops the lot.</summary>
        public static CometBurn Read(RocketBinaryReader reader)
        {
            CometBurn burn = new CometBurn(reader.ReadInt32(), reader.ReadInt64(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(),
                reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
            string wrong = burn.Refusal();
            if (wrong != null)
            {
                throw new InvalidOperationException("the host sent the burn of comet " + burn.CometId + " with " + wrong);
            }
            return burn;
        }

        // ---- the save ------------------------------------------------------------------------------------------

        public CometBurnRecord ToRecord(double clock)
        {
            CometBurn off = OffClock(clock);
            return new CometBurnRecord
            {
                Comet = CometId,
                Dish = DishId,
                Throttle = Exact(Throttle),
                Orientation = Exact(Orientation),
                Pad = Exact(PadX) + " " + Exact(PadY) + " " + Exact(PadZ),
                Backward = Exact(Backward),
                Right = Exact(Right),
                Spent = Exact(Spent),
                BurnSeconds = Exact(BurnSeconds),
                Seconds = Exact(off.MarkSeconds),
            };
        }

        /// <summary>A burn as a save recorded it, or null with why not. It comes back off the clock, where it stood.</summary>
        public static CometBurn FromRecord(CometBurnRecord record, out string refused)
        {
            refused = null;
            if (record == null)
            {
                refused = "nothing";
                return null;
            }
            string[] pad = (record.Pad ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            CometBurn burn = new CometBurn(record.Comet, record.Dish, Number(record.Throttle), Number(record.Orientation),
                pad.Length > 0 ? Number(pad[0]) : double.NaN, pad.Length > 1 ? Number(pad[1]) : double.NaN, pad.Length > 2 ? Number(pad[2]) : double.NaN,
                Number(record.Backward), Number(record.Right), Number(record.Spent), Number(record.BurnSeconds), double.NaN, Number(record.Seconds), double.NaN);
            refused = burn.Refusal();
            return refused == null ? burn : null;
        }

        private static string Exact(double value) => value.ToString("G17", CultureInfo.InvariantCulture);

        private static double Number(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : double.NaN;

        /// <summary>The burn in one line, every number round-trip exact: how a save and its load are compared.</summary>
        public string Describe(double clock)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "burn of comet {0} | dish {1} | throttle {2:R} | orientation {3:R} | pad ({4:R}, {5:R}, {6:R}) | segment from backward {7:R} right {8:R} spent {9:R} after {10:R} s | {11:R} s into it",
                CometId, DishId, Throttle, Orientation, PadX, PadY, PadZ, Backward, Right, Spent, BurnSeconds, SegmentSecondsAt(clock));
        }
    }

    /// <summary>Where a burn stands at one moment. A plain struct: net472 has no IsExternalInit.</summary>
    public readonly struct BurnState
    {
        public readonly double Backward;
        public readonly double Right;
        public readonly double Spent;

        /// <summary>The fuel the comet has left.</summary>
        public readonly double FuelLeft;

        /// <summary>Seconds the whole burn has run.</summary>
        public readonly double Seconds;

        /// <summary>The fuel ran out in the segment in force; it ran out at <see cref="FuelOutClock"/>.</summary>
        public readonly bool FuelOut;

        public readonly double FuelOutClock;

        public BurnState(double backward, double right, double spent, double fuelLeft, double seconds, bool fuelOut, double fuelOutClock)
        {
            Backward = backward;
            Right = right;
            Spent = spent;
            FuelLeft = fuelLeft;
            Seconds = seconds;
            FuelOut = fuelOut;
            FuelOutClock = fuelOutClock;
        }
    }

    /// <summary>
    /// A dish holding a link with a parked comet, as the host found it this frame (docs/COMET-ROCKETS.md, "Ground
    /// fire control"): what it orders and the pad nearest it. Sent with the comets so every machine draws the same
    /// icons. A plain struct: net472 has no IsExternalInit.
    /// </summary>
    public readonly struct FireLink
    {
        public readonly long DishId;
        public readonly int CometId;

        /// <summary>0 to 1.</summary>
        public readonly double Throttle;

        public readonly double Orientation;
        public readonly double PadX;
        public readonly double PadY;
        public readonly double PadZ;

        public FireLink(long dishId, int cometId, double throttle, double orientation, double padX, double padY, double padZ)
        {
            DishId = dishId;
            CometId = cometId;
            Throttle = throttle;
            Orientation = orientation;
            PadX = padX;
            PadY = padY;
            PadZ = padZ;
        }

        public bool SameAs(FireLink other) => DishId == other.DishId && CometId == other.CometId && Throttle.Equals(other.Throttle) && Orientation.Equals(other.Orientation)
            && PadX.Equals(other.PadX) && PadY.Equals(other.PadY) && PadZ.Equals(other.PadZ);

        internal void Write(RocketBinaryWriter writer)
        {
            writer.WriteInt64(DishId);
            writer.WriteInt32(CometId);
            writer.WriteDouble(Throttle);
            writer.WriteDouble(Orientation);
            writer.WriteDouble(PadX);
            writer.WriteDouble(PadY);
            writer.WriteDouble(PadZ);
        }

        internal static FireLink Read(RocketBinaryReader reader)
        {
            FireLink link = new FireLink(reader.ReadInt64(), reader.ReadInt32(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
            bool finite = !double.IsNaN(link.PadX + link.PadY + link.PadZ + link.Orientation + link.Throttle) && !double.IsInfinity(link.PadX + link.PadY + link.PadZ);
            if (!finite || link.Throttle < 0.0 || link.Throttle > 1.0 || Math.Abs(link.Orientation) > 180.0)
            {
                throw new InvalidOperationException("the host sent dish " + link.DishId + "'s link with a throttle, an orientation or a pad out of range");
            }
            return link;
        }
    }

    /// <summary>A burn under way as a save records it (CometSaveFile, version 4), every fraction text of seventeen significant digits.</summary>
    public class CometBurnRecord
    {
        [XmlAttribute]
        public int Comet;

        [XmlAttribute]
        public long Dish;

        public string Throttle;
        public string Orientation;

        /// <summary>x y z.</summary>
        public string Pad;

        public string Backward;
        public string Right;
        public string Spent;
        public string BurnSeconds;

        /// <summary>Seconds into the segment in force at the save.</summary>
        public string Seconds;
    }

    /// <summary>A Satellite dish's order for a comet's engines as a save records it, by the dish's ReferenceId.</summary>
    public class CometDishRecord
    {
        [XmlAttribute]
        public long Id;

        /// <summary>0 to 100, as logic wrote it.</summary>
        [XmlAttribute]
        public string Throttle;

        [XmlAttribute]
        public string Orientation;
    }

    /// <summary>A burn under way as this machine sees it, for the console and tools/LiveCheck. A plain struct: net472 has no IsExternalInit.</summary>
    public readonly struct BurnView
    {
        public readonly int CometId;
        public readonly long DishId;
        public readonly double Throttle;
        public readonly double Orientation;
        public readonly double PadX;
        public readonly double PadY;
        public readonly double PadZ;
        public readonly bool OnClock;
        public readonly double MarkClock;
        public readonly double MarkSeconds;
        public readonly double StartClock;

        /// <summary>What the segment in force began from.</summary>
        public readonly double SegmentBackward;
        public readonly double SegmentRight;
        public readonly double SegmentSpent;
        public readonly double SegmentBurnSeconds;

        /// <summary>Where it stands now, by the rule.</summary>
        public readonly BurnState Now;

        /// <summary>The rule's Progress now: 1 or more and it comes down when the burn ends.</summary>
        public readonly double Progress;

        internal BurnView(CometBurn burn, BurnState now, double progress)
        {
            CometId = burn.CometId;
            DishId = burn.DishId;
            Throttle = burn.Throttle;
            Orientation = burn.Orientation;
            PadX = burn.PadX;
            PadY = burn.PadY;
            PadZ = burn.PadZ;
            OnClock = burn.OnClock;
            MarkClock = burn.MarkClock;
            MarkSeconds = burn.MarkSeconds;
            StartClock = burn.StartClock;
            SegmentBackward = burn.Backward;
            SegmentRight = burn.Right;
            SegmentSpent = burn.Spent;
            SegmentBurnSeconds = burn.BurnSeconds;
            Now = now;
            Progress = progress;
        }
    }
}
