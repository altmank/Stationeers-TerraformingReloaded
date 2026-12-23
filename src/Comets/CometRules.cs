using System;
using System.Globalization;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// Every number an impact is judged by, in one place (docs/COMET.md sections 2, 3, 5, 7 and 8): how
    /// big a comet is drawn, how far from anyone it must land, the pressure wave and what it does to
    /// structures and to a player outdoors, how loud it is, and how dark the sky goes afterwards. Plain arithmetic with
    /// no game or Unity calls, so tools/PatchCheck runs <see cref="Check(CometRules)"/> outside the
    /// game. The parts are virtual so PatchCheck can hand the check wrong rules and see each caught.
    ///
    /// This is a game rule, not a physical model: the comet's size sets the damage, and the planet's
    /// air does not enter into it.
    /// </summary>
    public class CometRules
    {
        public static readonly CometRules Shipped = new CometRules();

        /// <summary>Metres a second, for the sound and the wave alike.</summary>
        public const double SpeedOfSound = 340.0;

        /// <summary>
        /// How far past the drawn fireball, and past ground zero, a console comet lands from anyone, as a
        /// multiple of the larger: the fireball's boils bulge out to 0.85 R plus half a 0.55 R boil grown 1.2
        /// times, 1.18 R (<see cref="CometLook"/>), and this stands a little past them.
        /// </summary>
        public const double SafeFireballMargin = 1.25;

        /// <summary>A standing player's eye above the ground, metres, for what they see over the drawn horizon.</summary>
        public const double EyeMetres = 1.8;

        /// <summary>The range= a console comet takes: 300 m to 20 km from the player.</summary>
        public const double NearestRange = 300.0;
        public const double FarthestRange = 20000.0;

        /// <summary>The wave of a comet this size, at this distance, peaks at this overpressure.</summary>
        public const double ReferenceMoles = 1e7;
        public const double ReferenceMetres = 2000.0;
        public const double ReferencePeakKPa = 400.0;

        /// <summary>
        /// The wave stops growing where the show stops growing: a comet past this many moles is drawn,
        /// placed and felt as one of exactly this many, so the safe distance still holds every
        /// reinforced window and wall in one piece.
        /// </summary>
        public const double WaveMolesCap = 1e9;

        /// <summary>The wave is worked out no closer than this, so a point at the impact is finite.</summary>
        public const double NearestMetres = 100.0;

        /// <summary>The game's own share of a limit past which a structure is stressed (Thing.StressedRatio).</summary>
        public const double StressRatio = 0.8;

        /// <summary>A player outdoors is thrown a bit above this peak, and hard above <see cref="ThrownHardKPa"/>.</summary>
        public const double ThrownKPa = 50.0;
        public const double ThrownHardKPa = 200.0;

        /// <summary>Where the hardest push reaches its full strength.</summary>
        public const double FullForceKPa = 2000.0;

        /// <summary>The game caps a player's speed here without a jetpack (DynamicThing.MaxMovementSpeed).</summary>
        public const double MaxPlayerSpeed = 20.0;

        /// <summary>
        /// The impulse handed to the game's own collision damage for a hard push. The game scales it by
        /// the suit (3 for every suit built on SuitBase) and passes up to 6 times that through as stun
        /// (the space suit), so the worst case is 18 stun per unit; 100 stun knocks a player out.
        /// </summary>
        public const double SuitImpulseFrom = 2.0;
        public const double SuitImpulseTo = 4.0;
        public const double WorstStunPerImpulse = 18.0;
        public const double KnockoutStun = 100.0;

        /// <summary>The sky's depth at <see cref="SkyReferenceMoles"/>, and the most it can dim.</summary>
        public const double SkyDimSmallest = 0.15;
        public const double SkyDimLargest = 0.55;

        /// <summary>The comet the darker sky's smallest depth is stated for: a hundred thousand moles, the 0.16 show's "small".</summary>
        public const double SkyReferenceMoles = 1e5;

        /// <summary>
        /// The sound is at full loudness where the wave is strong enough to throw a player (<see cref="ThrownKPa"/>),
        /// and never quieter than this share of it.
        /// </summary>
        public const double QuietestLoudness = 0.1;

        /// <summary>Loudness goes as the sound's pressure to this power: it halves for every 10 dB less (Stevens' power law).</summary>
        public const double LoudnessExponent = 0.6;
        public const double SkyFallSeconds = 30.0;
        public const double SkyRecoverSeconds = 300.0;

        /// <summary>The camera shake the game accepts at most (CameraController.SetCameraShake).</summary>
        public const double MaxShake = 2.5;

        /// <summary>
        /// How big the show is drawn, from how much the comet brings, on a log scale: 0.5 at 10,000
        /// mol, 1 at 100,000, 1.5 at a million, 2 at ten million, 3 from a billion up, never below 0.4.
        /// </summary>
        public virtual double Scale(double moles)
        {
            return Math.Max(0.4, Math.Min(3.0, (Math.Log10(Math.Max(1.0, moles)) - 3.0) / 2.0));
        }

        /// <summary>
        /// How far the falling rocks reach, metres: <see cref="CelestialTuning.DebrisRadiusFactor"/> times ground zero,
        /// where the wave falls to the 200 kPa the weakest window takes. Past it nothing breaks.
        /// </summary>
        public double RocksReachMetres(double moles, CelestialTuning tuning) =>
            tuning.DebrisRadiusFactor * CelestialRules.Shipped.GroundZeroMetres(moles, tuning.GroundZeroMetresAt1e6);

        /// <summary>
        /// How close to a structure or a player a console comet of this size may land, in metres, by the world's
        /// zones: the falling rocks' reach, where the wave falls to the weakest window's 200 kPa, so nothing breaks, no
        /// rock comes down and no suit is damaged; and never inside <see cref="SafeFireballMargin"/> times the larger of
        /// the drawn fireball and ground zero, so nobody is in what is drawn burning or in what the impact destroys.
        /// </summary>
        public virtual double SafeDistance(double moles, CelestialTuning tuning)
        {
            double fireball = CometYield.Shipped.For(moles, tuning).FireballMetres;
            double groundZero = CelestialRules.Shipped.GroundZeroMetres(moles, tuning.GroundZeroMetresAt1e6);
            return Math.Max(RocksReachMetres(moles, tuning), SafeFireballMargin * Math.Max(fireball, groundZero));
        }

        /// <summary>
        /// How far a standing player sees the top of something this many metres high above the drawn ground, on a
        /// world drawn with this curvature: the terrain shader lowers ground by 0.001 x ((d - 144) x curvature)^2
        /// (<see cref="CometGround"/>), so with k = 0.001 x curvature^2, out to 144 + sqrt(eye / k) + sqrt(height / k).
        /// A world drawn flat sees everything.
        /// </summary>
        public virtual double SeenMetres(double heightMetres, double curvature)
        {
            if (!(curvature > 0.0))
            {
                return double.PositiveInfinity;
            }
            double k = 0.001 * curvature * curvature;
            return CometGround.CurveStartMetres + Math.Sqrt(EyeMetres / k) + Math.Sqrt(Math.Max(0.0, heightMetres) / k);
        }

        /// <summary>How far a console comet's fireball is seen above the drawn horizon from where it was called: its top, the fireball's largest radius.</summary>
        public double FireballSeenMetres(double moles, CelestialTuning tuning, double curvature) =>
            SeenMetres(CometYield.Shipped.For(moles, tuning).FireballMetres, curvature);

        /// <summary>
        /// Where a console comet comes down from the player, before anything is in its way: <paramref name="asked"/>
        /// (range=) or the safe distance, held to the safe distance and to where its fireball is seen. A preview with a
        /// range= lands there as asked, with nothing held: nothing it does reaches anything. Where the safe distance
        /// is past what is seen, safety wins and the comet lands out of sight.
        /// </summary>
        public virtual ConsoleRange RangeFor(double? asked, bool preview, double safe, double seen)
        {
            if (preview && asked.HasValue)
            {
                return new ConsoleRange(Math.Max(NearestRange, Math.Min(FarthestRange, asked.Value)), false, RangeNote.None);
            }
            double first = Math.Max(asked ?? safe, safe);
            RangeNote note = asked.HasValue && asked.Value < safe ? RangeNote.InsideSafe : RangeNote.None;
            if (first > seen)
            {
                if (safe <= seen)
                {
                    first = seen;
                    note = RangeNote.PastSight;
                }
                else
                {
                    first = safe;
                    note = RangeNote.OutOfSight;
                }
            }
            return new ConsoleRange(first, true, note);
        }

        /// <summary>
        /// The wave's peak overpressure in kPa <paramref name="metres"/> from the impact:
        /// 400 x (moles / 1e7)^(2/3) x (2000 / d)^2.
        /// </summary>
        public virtual double PeakKPa(double moles, double metres)
        {
            double felt = Math.Min(Math.Max(0.0, moles), WaveMolesCap);
            double d = Math.Max(NearestMetres, metres);
            double ratio = ReferenceMetres / d;
            return ReferencePeakKPa * Math.Pow(felt / ReferenceMoles, 2.0 / 3.0) * ratio * ratio;
        }

        /// <summary>Seconds from the impact until the sound and the wave reach a point this far away.</summary>
        public double ArrivalSeconds(double metres) => Math.Max(0.0, metres) / SpeedOfSound;

        /// <summary>Whether a structure with this limit, in kPa, breaks under this peak.</summary>
        public bool Breaks(double peakKPa, double limitKPa) => limitKPa > 0.0 && peakKPa > limitKPa;

        /// <summary>Whether it holds but creaks: past the game's stressed share of its limit.</summary>
        public bool Creaks(double peakKPa, double limitKPa) => limitKPa > 0.0 && peakKPa > StressRatio * limitKPa && peakKPa <= limitKPa;

        /// <summary>
        /// What the wave does to a player outdoors: a velocity change away from the impact and upward,
        /// and for the hardest band an impulse for the game's own suit damage. The upward part is what
        /// gets a standing player off the ground, where the game halves their speed every step.
        /// </summary>
        public virtual Push PushFor(double peakKPa)
        {
            if (!(peakKPa > 0.0))
            {
                return new Push(0.0, 0.0, 0.0, 0);
            }
            if (peakKPa < ThrownKPa)
            {
                double t = peakKPa / ThrownKPa;
                return new Push(Lerp(1.0, 4.0, t), Lerp(0.5, 1.5, t), 0.0, 1);
            }
            if (peakKPa <= ThrownHardKPa)
            {
                double t = (peakKPa - ThrownKPa) / (ThrownHardKPa - ThrownKPa);
                return new Push(Lerp(6.0, 12.0, t), Lerp(3.0, 5.0, t), 0.0, 2);
            }
            double hard = Clamp01(Math.Log10(peakKPa / ThrownHardKPa) / Math.Log10(FullForceKPa / ThrownHardKPa));
            double up = Lerp(6.0, 8.0, hard);
            // Held where the most upward push still leaves the whole within the game's cap.
            double away = Math.Min(Lerp(14.0, 20.0, hard), Math.Sqrt(MaxPlayerSpeed * MaxPlayerSpeed - 8.0 * 8.0));
            return new Push(away, up, Lerp(SuitImpulseFrom, SuitImpulseTo, hard), 3);
        }

        /// <summary>The camera shake when the wave reaches the player, indoors or out.</summary>
        public virtual double Shake(double peakKPa)
        {
            if (!(peakKPa > 0.0))
            {
                return 0.0;
            }
            return Math.Min(MaxShake, 0.4 + 0.7 * Math.Log10(1.0 + peakKPa / 5.0));
        }

        /// <summary>
        /// How loud this machine plays an impact, 0 to 1 of the game's volume, from the wave's peak where its
        /// listener is: full where the wave throws a player, and as the loudness a listener hears, the peak
        /// to the 0.6 (Stevens' power law: half as loud for every 10 dB less), never under
        /// <see cref="QuietestLoudness"/>.
        /// </summary>
        public virtual double Loudness(double peakKPa)
        {
            if (!(peakKPa > 0.0))
            {
                return QuietestLoudness;
            }
            return Math.Max(QuietestLoudness, Math.Min(1.0, Math.Pow(peakKPa / ThrownKPa, LoudnessExponent)));
        }

        /// <summary>
        /// The darker sky's depth for a comet this size: the dust's optical depth over its cap goes as the
        /// yield over the cap's area, W / W^(1/2) (the cap's width grows as the cloud's top, W^(1/4)), and the
        /// sky dims as 1 - e^(-depth) of the most it may, <see cref="SkyDimLargest"/>, stated
        /// <see cref="SkyDimSmallest"/> at <see cref="SkyReferenceMoles"/>. No deeper past the wave's cap.
        /// </summary>
        public virtual double SkyDepth(double moles)
        {
            double felt = Math.Min(Math.Max(0.0, moles), WaveMolesCap);
            double reference = -Math.Log(1.0 - SkyDimSmallest / SkyDimLargest);
            return SkyDimLargest * (1.0 - Math.Exp(-reference * Math.Sqrt(felt / SkyReferenceMoles)));
        }

        /// <summary>
        /// How much dimmer the sky, the ambient light and the sun are, 0 to 1, this long after the
        /// impact: down to <see cref="SkyDepth"/> over the first 30 s, back over 5 minutes.
        /// </summary>
        public virtual double SkyDim(double moles, double secondsSinceImpact)
        {
            if (!(secondsSinceImpact > 0.0))
            {
                return 0.0;
            }
            double depth = SkyDepth(moles);
            if (secondsSinceImpact <= SkyFallSeconds)
            {
                return depth * SmoothStep(secondsSinceImpact / SkyFallSeconds);
            }
            return depth * (1.0 - SmoothStep((secondsSinceImpact - SkyFallSeconds) / SkyRecoverSeconds));
        }

        /// <summary>Seconds after the impact when the sky is back to what it was.</summary>
        public static double SkyClearSeconds => SkyFallSeconds + SkyRecoverSeconds;

        private static double Lerp(double from, double to, double t) => from + (to - from) * Clamp01(t);

        private static double Clamp01(double t) => t < 0.0 ? 0.0 : t > 1.0 ? 1.0 : t;

        private static double SmoothStep(double t)
        {
            t = Clamp01(t);
            return t * t * (3.0 - 2.0 * t);
        }

        private static readonly Lazy<string> ShippedVerdict = new Lazy<string>(() =>
        {
            try
            {
                return Check(Shipped) ?? CometYield.Verdict ?? CometLook.Verdict ?? CometZones.Verdict ?? CometViewpoint.Verdict;
            }
            catch (Exception e)
            {
                return "the check itself failed: " + e.Message;
            }
        });

        /// <summary>
        /// The shipped rules' own check, the show's sizes from the yield the wave implies
        /// (<see cref="CometYield"/>), how its cloud and flash are drawn from them (<see cref="CometLook"/>)
        /// what it does near the impact (<see cref="CometZones"/>) and whose view a console comet is aimed from
        /// (<see cref="CometViewpoint"/>), run once: null when they hold, else the
        /// first case that does not.
        /// </summary>
        public static string Verdict => ShippedVerdict.Value;

        /// <summary>
        /// docs/COMET.md's tables worked through, and the rules swept for the shape they must have.
        /// Returns the first case that does not hold, or null.
        /// </summary>
        public static string Check(CometRules rules)
        {
            CultureInfo c = CultureInfo.InvariantCulture;

            (double Moles, double Scale)[] scales = { (1.0, 0.4), (1e4, 0.5), (1e5, 1.0), (1e6, 1.5), (1e7, 2.0), (1e8, 2.5), (1e9, 3.0), (1e12, 3.0) };
            foreach (var (moles, scale) in scales)
            {
                double got = rules.Scale(moles);
                if (Math.Abs(got - scale) > 1e-9)
                {
                    return string.Format(c, "a comet of {0:0.#E+0} mol is drawn at scale {1}, expected {2}", moles, got, scale);
                }
            }

            // Section 2's table: the safe distance is the falling rocks' reach, where the wave falls to the
            // weakest window's 200 kPa, so at it nothing breaks; it stops growing with the wave at 1e9 mol.
            CelestialTuning zones = CelestialTuning.Defaults;
            (double Moles, double Safe)[] table =
            {
                (1e4, 283.3), (1e5, 610.4), (1e6, 1315.0), (1e7, 2833.1), (1e8, 6103.8), (1e9, 13150.2), (1e12, 13150.2),
            };
            foreach (var (moles, safe) in table)
            {
                double distance = rules.SafeDistance(moles, zones);
                if (Math.Abs(distance - safe) > 0.1)
                {
                    return string.Format(c, "a comet of {0:0.#E+0} mol must land {1:0.#} m from anyone, expected {2} m", moles, distance, safe);
                }
                double at = rules.PeakKPa(moles, distance);
                if (rules.Breaks(at, ThrownHardKPa) || at < 0.99 * ThrownHardKPa)
                {
                    return string.Format(c, "a comet of {0:0.#E+0} mol peaks at {1:0.###} kPa at its safe distance of {2:0.#} m: windows break there, or it is not where they would", moles, at, distance);
                }
            }
            // Nobody stands in what is drawn burning, in what the impact destroys or under its rocks, whatever the
            // world's zones: with the heat reaching five times the fireball the margin past the fireball decides,
            // with the rocks at ground zero the margin past ground zero.
            CelestialTuning widest = zones
                .With(CelestialSettings.GroundZeroMetresAt1e6, CelestialSettings.GroundZeroMetresAt1e6.Range.Max)
                .With(CelestialSettings.FireballHeatFactor, CelestialSettings.FireballHeatFactor.Range.Max);
            CelestialTuning hot = zones.With(CelestialSettings.FireballHeatFactor, CelestialSettings.FireballHeatFactor.Range.Max);
            CelestialTuning narrow = zones.With(CelestialSettings.DebrisRadiusFactor, CelestialSettings.DebrisRadiusFactor.Range.Min);
            double outline = CometLook.ShippedDrawnFireballShare;
            if (!(SafeFireballMargin > outline))
            {
                return string.Format(c, "the safe distance stands {0} times the fireball out, inside its drawn fire at {1:0.###}", SafeFireballMargin, outline);
            }
            foreach (CelestialTuning t in new[] { zones, widest, hot, narrow })
            {
                double last = 0.0;
                for (double moles = 1.0; moles <= 1e12; moles *= 2.0)
                {
                    double distance = rules.SafeDistance(moles, t);
                    double fireball = CometYield.Shipped.For(moles, t).FireballMetres;
                    double groundZero = CelestialRules.Shipped.GroundZeroMetres(moles, t.GroundZeroMetresAt1e6);
                    double rocks = rules.RocksReachMetres(moles, t);
                    double asks = Math.Max(rocks, SafeFireballMargin * Math.Max(fireball, groundZero));
                    if (distance < SafeFireballMargin * fireball - 1e-6 || distance < SafeFireballMargin * groundZero - 1e-6 || distance < rocks - 1e-6)
                    {
                        return string.Format(c, "a comet of {0:0.#E+0} mol lands {1:N0} m from anyone, inside {2} times its fireball ({3:N0} m) or its ground zero ({4:N0} m), or under its falling rocks ({5:N0} m)",
                            moles, distance, SafeFireballMargin, fireball, groundZero, rocks);
                    }
                    if (distance > asks + 1e-6)
                    {
                        return string.Format(c, "a comet of {0:0.#E+0} mol lands {1:N0} m from anyone, further than its falling rocks and fireball ask ({2:N0} m)", moles, distance, asks);
                    }
                    if (distance < last - 1e-6 || rules.Breaks(rules.PeakKPa(moles, distance), 8000.0))
                    {
                        return string.Format(c, "a comet of {0:0.#E+0} mol: the safe distance {1:N0} m shrinks with the size, or a reinforced window breaks there", moles, distance);
                    }
                    last = distance;
                }
            }

            // Sight: a 1e5 comet's fireball over Mars's drawn ground is seen out to 1,949 m; further on a world drawn
            // flatter, nearer on one drawn more curved, and everywhere on one drawn flat.
            double seenMars = rules.FireballSeenMetres(1e5, zones, 0.3);
            if (Math.Abs(seenMars - 1949.0) > 2.0 || !(rules.FireballSeenMetres(1e5, zones, 0.25) > seenMars) || !(rules.FireballSeenMetres(1e5, zones, 0.5) < seenMars)
                || !double.IsPositiveInfinity(rules.SeenMetres(10.0, 0.0)) || Math.Abs(rules.SeenMetres(0.0, 0.3) - (CometGround.CurveStartMetres + Math.Sqrt(EyeMetres / 9e-5))) > 1e-9)
            {
                return string.Format(c, "a 1e5 comet's fireball is seen out to {0:0.#} m on Mars, expected 1,949 m, or sight does not shrink as the world is drawn more curved", seenMars);
            }
            // Where a console comet lands from the player: range= held to the safe distance and to sight, safety first;
            // a preview where it is asked.
            (double? Asked, bool Preview, double Safe, double Seen, double Range, bool Search, RangeNote Note)[] ranges =
            {
                (null, false, 2833.0, 4463.0, 2833.0, true, RangeNote.None),
                (4000.0, false, 2833.0, 4463.0, 4000.0, true, RangeNote.None),
                (500.0, false, 2833.0, 4463.0, 2833.0, true, RangeNote.InsideSafe),
                (6000.0, false, 2833.0, 4463.0, 4463.0, true, RangeNote.PastSight),
                (null, false, 2833.0, 2736.0, 2833.0, true, RangeNote.OutOfSight),
                (500.0, false, 2833.0, 2736.0, 2833.0, true, RangeNote.OutOfSight),
                (500.0, true, 2833.0, 4463.0, 500.0, false, RangeNote.None),
                (15000.0, true, 2833.0, 4463.0, 15000.0, false, RangeNote.None),
                (null, true, 2833.0, 4463.0, 2833.0, true, RangeNote.None),
            };
            foreach (var r in ranges)
            {
                ConsoleRange got = rules.RangeFor(r.Asked, r.Preview, r.Safe, r.Seen);
                if (Math.Abs(got.Metres - r.Range) > 1e-9 || got.Search != r.Search || got.Note != r.Note)
                {
                    return string.Format(c, "a console comet{0} with range={1}, safe at {2} m and seen to {3} m, lands at {4} m ({5}, {6}); expected {7} m ({8}, {9})",
                        r.Preview ? " preview" : "", r.Asked.HasValue ? r.Asked.Value.ToString(c) : "none", r.Safe, r.Seen, got.Metres, got.Search ? "held clear" : "as asked", got.Note, r.Range,
                        r.Search ? "held clear" : "as asked", r.Note);
                }
            }
            if (Math.Abs(rules.PeakKPa(1e7, 4000.0) * 4.0 - rules.PeakKPa(1e7, 2000.0)) > 1e-9)
            {
                return "the peak does not fall with the square of the distance";
            }
            if (double.IsInfinity(rules.PeakKPa(1e9, 0.0)) || double.IsNaN(rules.PeakKPa(1e9, 0.0)))
            {
                return "the peak at the impact itself is not finite";
            }
            if (Math.Abs(rules.ArrivalSeconds(3400.0) - 10.0) > 1e-9)
            {
                return "the wave does not travel at 340 m/s";
            }
            if (!rules.Creaks(170.0, 200.0) || rules.Creaks(150.0, 200.0) || rules.Creaks(210.0, 200.0) || rules.Breaks(200.0, 200.0) || rules.Breaks(1e6, -1.0))
            {
                return "a structure creaks past 80 % of its limit and breaks past all of it, and one with no limit never breaks";
            }

            // Section 5's bands, swept.
            Push previous = rules.PushFor(0.01);
            for (double kpa = 0.01; kpa < 1e5; kpa *= 1.05)
            {
                Push push = rules.PushFor(kpa);
                double total = Math.Sqrt(push.Away * push.Away + push.Up * push.Up);
                string band = kpa < ThrownKPa ? "below 50 kPa" : kpa <= ThrownHardKPa ? "50 to 200 kPa" : "above 200 kPa";
                bool fits = kpa < ThrownKPa
                    ? push.Band == 1 && push.Away >= 1.0 && push.Away <= 4.0 && push.Up > 0.0 && push.Up < push.Away && push.SuitImpulse == 0.0
                    : kpa <= ThrownHardKPa
                        ? push.Band == 2 && push.Away >= 6.0 && push.Away <= 12.0 && push.Up >= 3.0 && push.Up <= 5.0 && push.SuitImpulse == 0.0
                        : push.Band == 3 && push.Away >= 14.0 && push.Up >= 6.0 && push.Up <= 8.0 && push.SuitImpulse >= SuitImpulseFrom && push.SuitImpulse <= SuitImpulseTo;
                if (!fits)
                {
                    return string.Format(c, "at {0:0.###} kPa ({1}) the push is {2:0.###} m/s away, {3:0.###} up, suit impulse {4:0.###}, band {5}",
                        kpa, band, push.Away, push.Up, push.SuitImpulse, push.Band);
                }
                if (total > MaxPlayerSpeed + 1e-9)
                {
                    return string.Format(c, "at {0:0.###} kPa a player is pushed at {1:0.###} m/s, past the game's cap of 20", kpa, total);
                }
                if (push.Band == previous.Band && (push.Away < previous.Away - 1e-9 || push.Up < previous.Up - 1e-9 || push.SuitImpulse < previous.SuitImpulse - 1e-9))
                {
                    return string.Format(c, "within a band the push must grow with the peak; at {0:0.###} kPa it shrank", kpa);
                }
                if (push.SuitImpulse * WorstStunPerImpulse >= KnockoutStun)
                {
                    return string.Format(c, "at {0:0.###} kPa the suit damage can knock a player out", kpa);
                }
                double shake = rules.Shake(kpa);
                if (shake < 0.0 || shake > MaxShake || shake < rules.Shake(kpa / 1.05) - 1e-9)
                {
                    return string.Format(c, "at {0:0.###} kPa the camera shake is {1:0.###}", kpa, shake);
                }
                previous = push;
            }
            if (rules.PushFor(0.0).Away != 0.0 || rules.PushFor(double.NaN).Away != 0.0)
            {
                return "no wave pushes nobody";
            }

            // Section 7: as loud as the wave is strong where the listener is.
            if (Math.Abs(rules.Loudness(ThrownKPa) - 1.0) > 1e-9 || rules.Loudness(1e5) != 1.0 || rules.Loudness(0.0) != QuietestLoudness || rules.Loudness(1e-6) != QuietestLoudness
                || Math.Abs(rules.Loudness(ThrownKPa / Math.Sqrt(10.0)) - Math.Pow(10.0, -0.3)) > 1e-9)
            {
                return string.Format(c, "the sound is {0:0.###} as loud where the wave throws a player and {1:0.###} 10 dB below that: expected full, and half (Stevens)",
                    rules.Loudness(ThrownKPa), rules.Loudness(ThrownKPa / Math.Sqrt(10.0)));
            }
            double louder = 0.0;
            for (double kpa = 0.01; kpa < 1e4; kpa *= 1.1)
            {
                double loud = rules.Loudness(kpa);
                if (loud < louder - 1e-12 || loud < QuietestLoudness || loud > 1.0)
                {
                    return string.Format(c, "at {0:0.###} kPa the sound is {1:0.###} as loud", kpa, loud);
                }
                louder = loud;
            }

            // Section 8: the darker sky, as deep as the yield's dust over its cap.
            foreach (var (moles, depth) in new[] { (SkyReferenceMoles, SkyDimSmallest), (1e6, 0.349), (1e7, 0.527), (1e9, SkyDimLargest), (1e12, SkyDimLargest) })
            {
                double deepest = rules.SkyDim(moles, SkyFallSeconds);
                if (Math.Abs(deepest - depth) > (depth == SkyDimLargest ? 1e-4 : 1e-3))
                {
                    return string.Format(c, "a comet of {0:0.#E+0} mol dims the sky to {1:0.###}, expected {2}", moles, deepest, depth);
                }
                if (rules.SkyDim(moles, 0.0) != 0.0 || Math.Abs(rules.SkyDim(moles, SkyClearSeconds)) > 1e-9 || rules.SkyDim(moles, SkyClearSeconds + 60.0) != 0.0)
                {
                    return string.Format(c, "a comet of {0:0.#E+0} mol dims the sky before the impact or after it has cleared", moles);
                }
                double last = 0.0;
                for (double s = 0.5; s <= SkyClearSeconds + 1.0; s += 0.5)
                {
                    double dim = rules.SkyDim(moles, s);
                    bool falling = s <= SkyFallSeconds;
                    if (dim < -1e-12 || dim > SkyDimLargest + 1e-12 || (falling ? dim < last - 1e-12 : dim > last + 1e-12))
                    {
                        return string.Format(c, "a comet of {0:0.#E+0} mol, {1} s after the impact the sky dims {2:0.####}", moles, s, dim);
                    }
                    last = dim;
                }
            }
            foreach (double moles in new[] { 1e3, 1e5, 1e6, 1e7 })
            {
                double here = -Math.Log(1.0 - rules.SkyDepth(moles) / SkyDimLargest);
                double there = -Math.Log(1.0 - rules.SkyDepth(4.0 * moles) / SkyDimLargest);
                if (Math.Abs(there / here - 2.0) > 1e-6)
                {
                    return string.Format(c, "four times the comet of {0:0.#E+0} mol does not double the dust's optical depth (the yield over the cap's area, W^(1/2)): x{1:0.####}", moles, there / here);
                }
            }
            return null;
        }

        /// <summary>
        /// Where a console comet is to come down from the player (<see cref="RangeFor"/>): the metres to start from,
        /// whether it is held clear of every structure and player by the safe distance from there out, and what the
        /// reply says about it. A plain struct: net472 has no IsExternalInit.
        /// </summary>
        public readonly struct ConsoleRange
        {
            public readonly double Metres;
            public readonly bool Search;
            public readonly RangeNote Note;

            public ConsoleRange(double metres, bool search, RangeNote note)
            {
                Metres = metres;
                Search = search;
                Note = note;
            }
        }

        /// <summary>What a console comet's reply says about where it comes down.</summary>
        public enum RangeNote
        {
            None,

            /// <summary>range= was nearer than is safe: it comes down at the safe distance.</summary>
            InsideSafe,

            /// <summary>range= was past where its fireball is seen: it comes in to there.</summary>
            PastSight,

            /// <summary>It must land further than its fireball is seen: only its cloud shows.</summary>
            OutOfSight,
        }

        /// <summary>What the wave does to one player. A plain struct: net472 has no IsExternalInit.</summary>
        public readonly struct Push
        {
            /// <summary>Velocity change away from the impact, metres a second.</summary>
            public readonly double Away;

            /// <summary>Velocity change upward, metres a second.</summary>
            public readonly double Up;

            /// <summary>The impulse for the game's own collision damage; 0 for none.</summary>
            public readonly double SuitImpulse;

            /// <summary>0 for no wave, then 1 to 3 from the gentlest band.</summary>
            public readonly int Band;

            public Push(double away, double up, double suitImpulse, int band)
            {
                Away = away;
                Up = up;
                SuitImpulse = suitImpulse;
                Band = band;
            }
        }
    }
}
