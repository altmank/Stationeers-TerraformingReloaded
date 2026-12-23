using System;
using System.Globalization;
using System.Xml.Serialization;
using Assets.Scripts.Networking;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// A parked comet's burn under way (docs/COMET-ROCKETS.md, "Ground fire control" and "Landing on and off the
    /// map"): held as its stretch in force (the commanding dish and where it stands, its throttle and the compass
    /// bearing it pushes on, and the way the comet's point was moving across the ground when the stretch began) and
    /// where the burn stood when that stretch began: what it had given against the comet's orbit, whether that had
    /// committed the comet to coming down, the point it committed at and the throw since, and the fuel spent. Where
    /// the burn stands at any moment is the rule's (<see cref="At"/>, <see cref="FireControl.Advance"/>), so every
    /// machine works it out alike from the same numbers. Never changed once made: a change is a new one.
    /// </summary>
    internal sealed class CometBurn
    {
        public readonly int CometId;

        /// <summary>The dish commanding the stretch in force.</summary>
        public readonly long DishId;

        /// <summary>0 to 1: the share of full thrust, and of full draw.</summary>
        public readonly double Throttle;

        /// <summary>The compass bearing the engines push on, 0 to 360, clockwise from north.</summary>
        public readonly double Orientation;

        /// <summary>Where the commanding dish stands: the point under the comet is laid on the map from it.</summary>
        public readonly double DishX;
        public readonly double DishY;
        public readonly double DishZ;

        /// <summary>The compass bearing the comet's point was moving on across the ground when the stretch began; NaN when not known.</summary>
        public readonly double Track;

        /// <summary>What the burn had given, backward along the track and to the right, before it committed the comet, when the stretch began.</summary>
        public readonly double Backward;
        public readonly double Right;

        /// <summary>The comet was committed to coming down when the stretch began, at this point, at this clock and sky time.</summary>
        public readonly bool Committed;
        public readonly double CommitX;
        public readonly double CommitZ;
        public readonly double CommitClock;
        public readonly double CommitSimulationTime;

        /// <summary>The throw since it was committed, m/s east and north, when the stretch began.</summary>
        public readonly double ThrowEast;
        public readonly double ThrowNorth;

        /// <summary>Fuel the burn had spent, and seconds it had run, when the stretch began.</summary>
        public readonly double Spent;
        public readonly double BurnSeconds;

        /// <summary>When the stretch went on the clock: its start, or when a burn read from a save went back on. NaN off the clock.</summary>
        public readonly double MarkClock;

        /// <summary>Seconds into the stretch at <see cref="MarkClock"/>.</summary>
        public readonly double MarkSeconds;

        /// <summary>When the whole burn began, on the clock, for the log.</summary>
        public readonly double StartClock;

        public CometBurn(int cometId, long dishId, double throttle, double orientation, double dishX, double dishY, double dishZ, double track,
            double backward, double right, bool committed, double commitX, double commitZ, double commitClock, double commitSimulationTime, double throwEast, double throwNorth,
            double spent, double burnSeconds, double markClock, double markSeconds, double startClock)
        {
            CometId = cometId;
            DishId = dishId;
            Throttle = throttle;
            Orientation = orientation;
            DishX = dishX;
            DishY = dishY;
            DishZ = dishZ;
            Track = track;
            Backward = backward;
            Right = right;
            Committed = committed;
            CommitX = commitX;
            CommitZ = commitZ;
            CommitClock = commitClock;
            CommitSimulationTime = commitSimulationTime;
            ThrowEast = throwEast;
            ThrowNorth = throwNorth;
            Spent = spent;
            BurnSeconds = burnSeconds;
            MarkClock = markClock;
            MarkSeconds = markSeconds;
            StartClock = startClock;
        }

        /// <summary>A burn starting now, with nothing given yet.</summary>
        public static CometBurn Starting(int cometId, long dishId, double throttle, double orientation, double dishX, double dishY, double dishZ, double track, double clock) =>
            new CometBurn(cometId, dishId, throttle, orientation, dishX, dishY, dishZ, track, 0.0, 0.0, false, double.NaN, double.NaN, double.NaN, double.NaN, 0.0, 0.0,
                0.0, 0.0, clock, 0.0, clock);

        public bool OnClock => !double.IsNaN(MarkClock);

        /// <summary>Seconds into the stretch in force at <paramref name="clock"/>; off the clock, what it had run then.</summary>
        public double SegmentSecondsAt(double clock) => OnClock ? Math.Max(0.0, MarkSeconds + (clock - MarkClock)) : MarkSeconds;

        private Burnt From => new Burnt(Backward, Right, Committed, ThrowEast, ThrowNorth, 0.0, 0.0, false, double.NaN);

        private Burnt Worked(MapComet comet, double seconds, double orbitSpeed, double deorbitDeltaV) =>
            FireControl.Shipped.Advance(From, comet.CometKg, comet.Engines, Math.Max(0.0, comet.FuelAtEntry - Spent), Throttle, Orientation, Track, seconds,
                orbitSpeed, deorbitDeltaV, comet.FuelKgPerMole);

        /// <summary>
        /// Where this burn stands at <paramref name="clock"/>, for this comet, by the rule. A comet committed during the
        /// stretch in force has its commitment clock here but not its point, which needs the sky
        /// (CometFireControl.Settled).
        /// </summary>
        public BurnState At(MapComet comet, double clock, double orbitSpeed, double deorbitDeltaV)
        {
            double fuel = Math.Max(0.0, comet.FuelAtEntry - Spent);
            double seconds = SegmentSecondsAt(clock);
            Burnt b = Worked(comet, seconds, orbitSpeed, deorbitDeltaV);
            double lasts = FireControl.SecondsOfFuel(comet.Engines, fuel, Throttle);
            double fuelOutClock = OnClock && !double.IsInfinity(lasts) ? MarkClock + (lasts - MarkSeconds) : double.NaN;
            bool justNow = !Committed && b.Committed;
            double commitClock = Committed ? CommitClock : justNow && OnClock ? MarkClock + (b.CommitAfter - MarkSeconds) : double.NaN;
            return new BurnState(b.Backward, b.Right, Spent + b.Spent, Math.Max(0.0, fuel - b.Spent), BurnSeconds + b.Seconds, b.FuelOut, fuelOutClock,
                b.Committed, commitClock, Committed ? CommitSimulationTime : double.NaN, Committed ? CommitX : double.NaN, Committed ? CommitZ : double.NaN,
                b.ThrowEast, b.ThrowNorth);
        }

        /// <summary>
        /// A burn that the stretch in force has just committed, made into the stretch from that moment: everything up to
        /// the commitment folded in, the point it committed at (<paramref name="commit"/>, at sky time
        /// <paramref name="commitSimulationTime"/>), and the rest of the stretch thrown. On the clock at
        /// <paramref name="clock"/>, as far into it as the stretch had run past the commitment.
        /// </summary>
        public CometBurn CommittedAt(MapComet comet, double clock, double orbitSpeed, double deorbitDeltaV, GroundPoint commit, double commitSimulationTime)
        {
            double seconds = SegmentSecondsAt(clock);
            Burnt b = Worked(comet, seconds, orbitSpeed, deorbitDeltaV);
            if (Committed || !b.Committed)
            {
                return this;
            }
            Burnt then = Worked(comet, b.CommitAfter, orbitSpeed, deorbitDeltaV);
            double into = Math.Max(0.0, seconds - b.CommitAfter);
            double commitClock = OnClock ? clock - into : double.NaN;
            return new CometBurn(CometId, DishId, Throttle, Orientation, DishX, DishY, DishZ, Track, then.Backward, then.Right, true, commit.X, commit.Z, commitClock,
                commitSimulationTime, 0.0, 0.0, Spent + then.Spent, BurnSeconds + then.Seconds, OnClock ? clock : double.NaN, into, StartClock);
        }

        /// <summary>A new stretch from <paramref name="clock"/>: where the burn stands then (<paramref name="at"/>, settled) folded in, the new command in force.</summary>
        public CometBurn Segmented(BurnState at, double clock, long dishId, double throttle, double orientation, double dishX, double dishY, double dishZ, double track) =>
            new CometBurn(CometId, dishId, throttle, orientation, dishX, dishY, dishZ, track, at.Backward, at.Right, at.Committed,
                at.Committed ? at.CommitX : double.NaN, at.Committed ? at.CommitZ : double.NaN, at.Committed ? at.CommitClock : double.NaN,
                at.Committed ? at.CommitSimulationTime : double.NaN, at.ThrowEast, at.ThrowNorth, at.Spent, at.Seconds, clock, 0.0, StartClock);

        /// <summary>Taken off the clock where it stands, as a save or comets turned off take it.</summary>
        public CometBurn OffClock(double clock) =>
            new CometBurn(CometId, DishId, Throttle, Orientation, DishX, DishY, DishZ, Track, Backward, Right, Committed, CommitX, CommitZ, CommitClock, CommitSimulationTime,
                ThrowEast, ThrowNorth, Spent, BurnSeconds, double.NaN, SegmentSecondsAt(clock), StartClock);

        /// <summary>Back on the clock: from now it goes on from the second it stood at.</summary>
        public CometBurn BackOnClock(double clock) =>
            new CometBurn(CometId, DishId, Throttle, Orientation, DishX, DishY, DishZ, Track, Backward, Right, Committed, CommitX, CommitZ, CommitClock, CommitSimulationTime,
                ThrowEast, ThrowNorth, Spent, BurnSeconds, clock, MarkSeconds, StartClock);

        /// <summary>The same stretch with the comet's track as it is now, for a burn read from a save that had none.</summary>
        public CometBurn WithTrack(double track) =>
            new CometBurn(CometId, DishId, Throttle, Orientation, DishX, DishY, DishZ, track, Backward, Right, Committed, CommitX, CommitZ, CommitClock, CommitSimulationTime,
                ThrowEast, ThrowNorth, Spent, BurnSeconds, MarkClock, MarkSeconds, StartClock);

        /// <summary>What is wrong with it as read from a save or the wire, or null. Nothing read is trusted.</summary>
        public string Refusal()
        {
            if (!Finite(Throttle) || Throttle < 0.0 || Throttle > 1.0 || !Finite(Orientation) || Orientation < 0.0 || Orientation >= 360.0
                || double.IsInfinity(Track) || (!double.IsNaN(Track) && (Track < 0.0 || Track > 360.0)))
            {
                return "a throttle, a bearing or a track out of range";
            }
            if (!Finite(DishX) || !Finite(DishY) || !Finite(DishZ) || Math.Abs(DishX) > 1e7 || Math.Abs(DishY) > 1e7 || Math.Abs(DishZ) > 1e7)
            {
                return "a dish that is not a point in the world";
            }
            if (!Finite(Backward) || !Finite(Right) || Math.Abs(Backward) > 1e7 || Math.Abs(Right) > 1e7 || !Finite(Spent) || Spent < 0.0 || Spent > CometMap.MaxFuel
                || !Finite(ThrowEast) || !Finite(ThrowNorth) || Math.Abs(ThrowEast) > 1e7 || Math.Abs(ThrowNorth) > 1e7)
            {
                return "a burn's delta-v or fuel out of range";
            }
            if (Committed && (!Finite(CommitX) || !Finite(CommitZ) || Math.Abs(CommitX) > 1e7 || Math.Abs(CommitZ) > 1e7 || double.IsInfinity(CommitClock) || double.IsInfinity(CommitSimulationTime)))
            {
                return "a commitment that is not a point in the world";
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
            writer.WriteDouble(DishX);
            writer.WriteDouble(DishY);
            writer.WriteDouble(DishZ);
            writer.WriteDouble(Track);
            writer.WriteDouble(Backward);
            writer.WriteDouble(Right);
            writer.WriteBoolean(Committed);
            writer.WriteDouble(CommitX);
            writer.WriteDouble(CommitZ);
            writer.WriteDouble(CommitClock);
            writer.WriteDouble(CommitSimulationTime);
            writer.WriteDouble(ThrowEast);
            writer.WriteDouble(ThrowNorth);
            writer.WriteDouble(Spent);
            writer.WriteDouble(BurnSeconds);
            writer.WriteDouble(MarkClock);
            writer.WriteDouble(MarkSeconds);
            writer.WriteDouble(StartClock);
        }

        /// <summary>One whole burn from the host; throws on a shape no host of this build writes, so the caller drops the lot.</summary>
        public static CometBurn Read(RocketBinaryReader reader)
        {
            int id = reader.ReadInt32();
            long dish = reader.ReadInt64();
            double throttle = reader.ReadDouble();
            double orientation = reader.ReadDouble();
            double x = reader.ReadDouble();
            double y = reader.ReadDouble();
            double z = reader.ReadDouble();
            double track = reader.ReadDouble();
            double backward = reader.ReadDouble();
            double right = reader.ReadDouble();
            bool committed = reader.ReadBoolean();
            double commitX = reader.ReadDouble();
            double commitZ = reader.ReadDouble();
            double commitClock = reader.ReadDouble();
            double commitSim = reader.ReadDouble();
            double throwEast = reader.ReadDouble();
            double throwNorth = reader.ReadDouble();
            double spent = reader.ReadDouble();
            double burnSeconds = reader.ReadDouble();
            double markClock = reader.ReadDouble();
            double markSeconds = reader.ReadDouble();
            double startClock = reader.ReadDouble();
            CometBurn burn = new CometBurn(id, dish, throttle, orientation, x, y, z, track, backward, right, committed, commitX, commitZ, commitClock, commitSim, throwEast, throwNorth,
                spent, burnSeconds, markClock, markSeconds, startClock);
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
                At = Exact(DishX) + " " + Exact(DishY) + " " + Exact(DishZ),
                Track = Exact(Track),
                Backward = Exact(Backward),
                Right = Exact(Right),
                Committed = Committed,
                Commit = Committed ? Exact(CommitX) + " " + Exact(CommitZ) : null,
                CommitClock = Committed ? Exact(CommitClock) : null,
                CommitSimulationTime = Committed ? Exact(CommitSimulationTime) : null,
                Throw = Exact(ThrowEast) + " " + Exact(ThrowNorth),
                Spent = Exact(Spent),
                BurnSeconds = Exact(BurnSeconds),
                Seconds = Exact(off.MarkSeconds),
            };
        }

        /// <summary>
        /// A burn as a save recorded it, or null with why not. It comes back off the clock, where it stood. A burn from
        /// a version 4 save (0.23) stood at a pad, with no track and nothing thrown: it is taken from that pad, its
        /// orientation read as a compass bearing, and it is given the comet's track when it goes back on the clock.
        /// </summary>
        public static CometBurn FromRecord(CometBurnRecord record, out string refused)
        {
            refused = null;
            if (record == null)
            {
                refused = "nothing";
                return null;
            }
            double[] at = Numbers(record.At ?? record.Pad, 3);
            double[] commit = Numbers(record.Commit, 2);
            double[] thrown = record.Throw == null ? new[] { 0.0, 0.0 } : Numbers(record.Throw, 2);
            double track = record.Track == null ? double.NaN : Number(record.Track);
            double orientation = Number(record.Orientation);
            CometBurn burn = new CometBurn(record.Comet, record.Dish, Number(record.Throttle), double.IsNaN(orientation) ? double.NaN : CometFireControl.Orientation(orientation),
                at[0], at[1], at[2], track, Number(record.Backward), Number(record.Right), record.Committed, commit[0], commit[1],
                record.Committed ? Number(record.CommitClock) : double.NaN, record.Committed ? Number(record.CommitSimulationTime) : double.NaN, thrown[0], thrown[1],
                Number(record.Spent), Number(record.BurnSeconds), double.NaN, Number(record.Seconds), double.NaN);
            refused = burn.Refusal();
            return refused == null ? burn : null;
        }

        private static string Exact(double value) => value.ToString("G17", CultureInfo.InvariantCulture);

        private static double Number(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : double.NaN;

        private static double[] Numbers(string text, int count)
        {
            string[] parts = (text ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            double[] numbers = new double[count];
            for (int i = 0; i < count; i++)
            {
                numbers[i] = i < parts.Length ? Number(parts[i]) : double.NaN;
            }
            return numbers;
        }

        /// <summary>The burn in one line, every number round-trip exact: how a save and its load are compared.</summary>
        public string Describe(double clock)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "burn of comet {0} | dish {1} at ({2:R}, {3:R}, {4:R}) | throttle {5:R} | bearing {6:R} | track {7:R} | stretch from backward {8:R} right {9:R}, {10}, thrown east {11:R} north {12:R}, spent {13:R} after {14:R} s | {15:R} s into it",
                CometId, DishId, DishX, DishY, DishZ, Throttle, Orientation, Track, Backward, Right,
                Committed ? string.Format(CultureInfo.InvariantCulture, "committed at ({0:R}, {1:R}) at clock {2:R}", CommitX, CommitZ, CommitClock) : "not committed",
                ThrowEast, ThrowNorth, Spent, BurnSeconds, SegmentSecondsAt(clock));
        }
    }

    /// <summary>Where a burn stands at one moment. A plain struct: net472 has no IsExternalInit.</summary>
    public readonly struct BurnState
    {
        /// <summary>What it gave against the comet's orbit, backward along its track and to the right, before committing it.</summary>
        public readonly double Backward;
        public readonly double Right;
        public readonly double Spent;

        /// <summary>The fuel the comet has left.</summary>
        public readonly double FuelLeft;

        /// <summary>Seconds the whole burn has run.</summary>
        public readonly double Seconds;

        /// <summary>The fuel ran out in the stretch in force; it ran out at <see cref="FuelOutClock"/>.</summary>
        public readonly bool FuelOut;

        public readonly double FuelOutClock;

        /// <summary>The comet is committed to coming down: when, and the point under it then (NaN until the sky has given it).</summary>
        public readonly bool Committed;
        public readonly double CommitClock;
        public readonly double CommitSimulationTime;
        public readonly double CommitX;
        public readonly double CommitZ;

        /// <summary>The throw since it was committed, m/s east and north.</summary>
        public readonly double ThrowEast;
        public readonly double ThrowNorth;

        public BurnState(double backward, double right, double spent, double fuelLeft, double seconds, bool fuelOut, double fuelOutClock,
            bool committed, double commitClock, double commitSimulationTime, double commitX, double commitZ, double throwEast, double throwNorth)
        {
            Backward = backward;
            Right = right;
            Spent = spent;
            FuelLeft = fuelLeft;
            Seconds = seconds;
            FuelOut = fuelOut;
            FuelOutClock = fuelOutClock;
            Committed = committed;
            CommitClock = commitClock;
            CommitSimulationTime = commitSimulationTime;
            CommitX = commitX;
            CommitZ = commitZ;
            ThrowEast = throwEast;
            ThrowNorth = throwNorth;
        }

        /// <summary>The same state with its commitment's point and sky time, as the sky gives them.</summary>
        public BurnState WithCommitPoint(GroundPoint point, double commitSimulationTime) =>
            new BurnState(Backward, Right, Spent, FuelLeft, Seconds, FuelOut, FuelOutClock, Committed, CommitClock, commitSimulationTime, point.X, point.Z, ThrowEast, ThrowNorth);

        /// <summary>The throw's speed across the ground, m/s.</summary>
        public double Thrown => Math.Sqrt(ThrowEast * ThrowEast + ThrowNorth * ThrowNorth);

        /// <summary>The commitment point is known.</summary>
        public bool HasCommitPoint => Committed && !double.IsNaN(CommitX) && !double.IsNaN(CommitZ);
    }

    /// <summary>
    /// A dish holding a link with a parked comet, as the host found it this frame (docs/COMET-ROCKETS.md, "Ground
    /// fire control"): what it orders and where it stands. Sent with the comets so every machine draws the same
    /// icons. A plain struct: net472 has no IsExternalInit.
    /// </summary>
    public readonly struct FireLink
    {
        public readonly long DishId;
        public readonly int CometId;

        /// <summary>0 to 1.</summary>
        public readonly double Throttle;

        /// <summary>The compass bearing ordered, 0 to 360.</summary>
        public readonly double Orientation;

        /// <summary>Where the dish stands.</summary>
        public readonly double X;
        public readonly double Y;
        public readonly double Z;

        public FireLink(long dishId, int cometId, double throttle, double orientation, double x, double y, double z)
        {
            DishId = dishId;
            CometId = cometId;
            Throttle = throttle;
            Orientation = orientation;
            X = x;
            Y = y;
            Z = z;
        }

        public bool SameAs(FireLink other) => DishId == other.DishId && CometId == other.CometId && Throttle.Equals(other.Throttle) && Orientation.Equals(other.Orientation)
            && X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

        internal void Write(RocketBinaryWriter writer)
        {
            writer.WriteInt64(DishId);
            writer.WriteInt32(CometId);
            writer.WriteDouble(Throttle);
            writer.WriteDouble(Orientation);
            writer.WriteDouble(X);
            writer.WriteDouble(Y);
            writer.WriteDouble(Z);
        }

        internal static FireLink Read(RocketBinaryReader reader)
        {
            FireLink link = new FireLink(reader.ReadInt64(), reader.ReadInt32(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
            bool finite = !double.IsNaN(link.X + link.Y + link.Z + link.Orientation + link.Throttle) && !double.IsInfinity(link.X + link.Y + link.Z);
            if (!finite || link.Throttle < 0.0 || link.Throttle > 1.0 || link.Orientation < 0.0 || link.Orientation >= 360.0)
            {
                throw new InvalidOperationException("the host sent dish " + link.DishId + "'s link with a throttle, a bearing or a place out of range");
            }
            return link;
        }
    }

    /// <summary>A burn under way as a save records it (CometSaveFile, version 5), every fraction text of seventeen significant digits.</summary>
    public class CometBurnRecord
    {
        [XmlAttribute]
        public int Comet;

        [XmlAttribute]
        public long Dish;

        public string Throttle;

        /// <summary>The compass bearing (version 5); version 4's angle from straight back along the comet's path.</summary>
        public string Orientation;

        /// <summary>Where the commanding dish stands, x y z (version 5).</summary>
        public string At;

        /// <summary>Version 4: the launch pad nearest the dish, x y z.</summary>
        public string Pad;

        /// <summary>The compass bearing of the comet's track when the stretch began (version 5).</summary>
        public string Track;

        public string Backward;
        public string Right;

        /// <summary>Version 5: committed to coming down, at this point (x z), clock and sky time, and the throw since (east north).</summary>
        [XmlAttribute]
        public bool Committed;

        public string Commit;
        public string CommitClock;
        public string CommitSimulationTime;
        public string Throw;

        public string Spent;
        public string BurnSeconds;

        /// <summary>Seconds into the stretch in force at the save.</summary>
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
        public readonly double DishX;
        public readonly double DishY;
        public readonly double DishZ;
        public readonly double Track;
        public readonly bool OnClock;
        public readonly double MarkClock;
        public readonly double MarkSeconds;
        public readonly double StartClock;

        /// <summary>What the stretch in force began from.</summary>
        public readonly double SegmentBackward;
        public readonly double SegmentRight;
        public readonly double SegmentSpent;
        public readonly double SegmentBurnSeconds;
        public readonly bool SegmentCommitted;

        /// <summary>Where it stands now, by the rule, its commitment point given where the sky allows.</summary>
        public readonly BurnState Now;

        /// <summary>The Progress a dish reads out now: 1 once the comet is committed.</summary>
        public readonly double Progress;

        internal BurnView(CometBurn burn, BurnState now, double progress)
        {
            CometId = burn.CometId;
            DishId = burn.DishId;
            Throttle = burn.Throttle;
            Orientation = burn.Orientation;
            DishX = burn.DishX;
            DishY = burn.DishY;
            DishZ = burn.DishZ;
            Track = burn.Track;
            OnClock = burn.OnClock;
            MarkClock = burn.MarkClock;
            MarkSeconds = burn.MarkSeconds;
            StartClock = burn.StartClock;
            SegmentBackward = burn.Backward;
            SegmentRight = burn.Right;
            SegmentSpent = burn.Spent;
            SegmentBurnSeconds = burn.BurnSeconds;
            SegmentCommitted = burn.Committed;
            Now = now;
            Progress = progress;
        }
    }
}
