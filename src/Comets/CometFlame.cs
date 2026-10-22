using System;
using System.Collections.Generic;
using System.Globalization;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// The fireball's puff of flame, as a sheet of frames: a turbulent, self-luminous mass, hottest
    /// where it is thickest and cooling toward its edge, which breaks up into tongues of flame and
    /// ragged wisps rather than ending in a circle. A texel's colour is its heat, white-hot through
    /// yellow, orange and red to dark soot, and the show's tint cools the whole of it as the fireball
    /// cools. Unlike a ball's face it is not darker toward its rim and has no outline, so many of them
    /// crossing each other make one mass of fire. The frames churn into each other and the last into
    /// the first, so a puff stepping through them from any frame never jumps.
    ///
    /// Plain arithmetic with its own noise and no game or Unity calls, so tools/PatchCheck and the
    /// load check measure the very texture the game draws (<see cref="Check(CometFlame)"/>). The parts
    /// are virtual so PatchCheck can hand the check wrong flames and see each caught.
    /// </summary>
    public class CometFlame
    {
        public static readonly CometFlame Shipped = new CometFlame();

        /// <summary>Frames across and down; a particle system steps through them top-left first.</summary>
        public const int Tiles = 4;

        public const int Frames = Tiles * Tiles;

        /// <summary>The frame size the game draws: 512 by 512 for the sheet.</summary>
        public const int GameFrame = 128;

        /// <summary>How hard the turbulence eats into the thin edge, 0 to 1: the higher, the more ragged.</summary>
        public virtual double Erosion => 0.75;

        /// <summary>How far tongues of flame reach out past the body and fall short of it between them, as a share of its radius.</summary>
        public virtual double Tongues => 0.34;

        /// <summary>How much hotter the thick heart of the flame is than its thin edge: 0 is one heat throughout.</summary>
        public virtual double HeatFall => 1.0;

        private const int Seed = 7331;

        /// <summary>The body's radius as a share of the frame's, so the tongues and the fraying have room inside the quad.</summary>
        private const double Body = 1.2;

        /// <summary>How far the turbulence pushes the flame about, as a share of the radius.</summary>
        private const double Warp = 0.16;

        /// <summary>How far each frame moves on from the last, round circles in the noise, so the flame churns and loops.</summary>
        private const double Roll = 0.3;

        private const double TongueRoll = 0.25;

        /// <summary>How smoothly a thick flame saturates, and how opaque full density is drawn.</summary>
        private const double Opacity = 2.2;

        /// <summary>
        /// One frame, <paramref name="size"/> texels square, rows from the bottom up as a texture holds
        /// them: each texel's opacity and its heat, both 0 to 1 (see <see cref="Colour"/>).
        /// </summary>
        public virtual void Frame(int frame, int size, float[] alpha, float[] heat)
        {
            if (alpha.Length < size * size || heat.Length < size * size)
            {
                throw new ArgumentException("the arrays are smaller than the frame");
            }
            Noise noise = Noise.Make(Seed);
            double phase = 2.0 * Math.PI * frame / Frames;
            double cos = Math.Cos(phase), sin = Math.Sin(phase);
            // Two layers of noise turn round circles against each other, so the flame churns, and the
            // last frame runs on into the first.
            double ax = Roll * cos, ay = Roll * sin, bx = 23.1 - Roll * sin, by = 7.7 + Roll * cos;
            double tx = TongueRoll * cos, ty = TongueRoll * sin;
            double erosion = Erosion, tongues = Tongues, fall = HeatFall;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    double px = (x + 0.5) / size * 2.0 - 1.0;
                    double py = (y + 0.5) / size * 2.0 - 1.0;
                    int at = y * size + x;
                    double zx = px / Body, zy = py / Body;
                    // Turbulent: the flame pushed about by its own noise before it is read.
                    double wx = zx + Warp * noise.Smooth(zx * 1.7 + ax + 3.1, zy * 1.7 + ay + 8.3);
                    double wy = zy + Warp * noise.Smooth(zx * 1.7 + bx, zy * 1.7 + by);
                    double r = Math.Sqrt(wx * wx + wy * wy);
                    // The edge pushed out into lobes and licks of flame and pulled in between them, by noise
                    // read round the circle and only slowly outward, so licks are drawn out from the middle
                    // without streaking into it, a different way each frame.
                    double ux = r > 1e-9 ? wx / r : 1.0, uy = r > 1e-9 ? wy / r : 0.0;
                    double lobe = noise.Smooth(ux * 1.2 + tx + 41.0, uy * 1.2 + ty + 17.0);
                    double lick = noise.Smooth(ux * 3.2 + 1.6 * r - ty + 5.0, uy * 3.2 + tx + 29.0);
                    // Only toward the edge: the heart is the same churn every way.
                    double outer = Clamp01((r - 0.35) / 0.55);
                    double edge = 1.0 + tongues * (0.5 * lobe + 0.9 * lick) * outer * outer * (3.0 - 2.0 * outer);
                    double q = Clamp01(r / Math.Max(0.55, edge));
                    double body = Math.Pow(1.0 - q * q * (3.0 - 2.0 * q), 1.1);
                    double churn = Turbulence(noise, wx, wy, ax, ay, bx, by);
                    // The turbulence thickens and thins the body and eats its thin edge into wisps.
                    double d = body * (0.85 + 0.6 * (churn - 0.5)) - erosion * (1.0 - churn) * (1.0 - body) * 0.8;
                    double a = d > 0.0 ? (1.0 - Math.Exp(-Opacity * d)) / (1.0 - Math.Exp(-Opacity)) : 0.0;
                    double window = Clamp01((1.0 - Math.Sqrt(px * px + py * py)) / 0.12);
                    a = Clamp01(a) * window * window;
                    alpha[at] = (float)a;
                    // Hottest where it is thickest; bright cells and darker lanes in the churn.
                    double cells = Clamp01(0.5 + 1.3 * (churn - 0.5));
                    double h = Math.Pow(body, 1.0 * fall) * (1.0 - 0.08 * fall + 0.4 * fall * (cells - 0.5)) * (1.0 - 0.45 * fall * (1.0 - Clamp01(a * 1.3)));
                    heat[at] = (float)Clamp01(fall > 0.0 ? h : 0.75);
                }
            }
        }

        /// <summary>
        /// The colour of a heat, 0 to 1: dark soot, deep red, orange, yellow, white-hot, as a glowing
        /// body runs through as it heats. Linear between the stops.
        /// </summary>
        public static void Colour(double heat, out double r, out double g, out double b)
        {
            double h = Clamp01(heat) * (Ramp.Length - 1);
            int i = Math.Min(Ramp.Length - 2, (int)Math.Floor(h));
            double t = h - i;
            r = Ramp[i][0] + (Ramp[i + 1][0] - Ramp[i][0]) * t;
            g = Ramp[i][1] + (Ramp[i + 1][1] - Ramp[i][1]) * t;
            b = Ramp[i][2] + (Ramp[i + 1][2] - Ramp[i][2]) * t;
        }

        private static readonly double[][] Ramp =
        {
            new[] { 0.10, 0.06, 0.05 },
            new[] { 0.42, 0.09, 0.04 },
            new[] { 0.80, 0.25, 0.06 },
            new[] { 0.98, 0.50, 0.13 },
            new[] { 1.00, 0.76, 0.34 },
            new[] { 1.00, 0.95, 0.80 },
        };

        /// <summary>
        /// The whole sheet, <see cref="Tiles"/> by <see cref="Tiles"/> frames of <paramref name="frame"/>
        /// texels, as RGBA bytes, rows from the bottom up, frame 0 top-left.
        /// </summary>
        public byte[] Sheet(int frame)
        {
            int size = frame * Tiles;
            byte[] pixels = new byte[size * size * 4];
            float[] alpha = new float[frame * frame];
            float[] heat = new float[frame * frame];
            for (int f = 0; f < Frames; f++)
            {
                Frame(f, frame, alpha, heat);
                int column = f % Tiles;
                int row = Tiles - 1 - f / Tiles;
                for (int y = 0; y < frame; y++)
                {
                    for (int x = 0; x < frame; x++)
                    {
                        int at = ((row * frame + y) * size + column * frame + x) * 4;
                        Colour(heat[y * frame + x], out double r, out double g, out double b);
                        pixels[at] = (byte)Math.Round(r * 255.0);
                        pixels[at + 1] = (byte)Math.Round(g * 255.0);
                        pixels[at + 2] = (byte)Math.Round(b * 255.0);
                        pixels[at + 3] = (byte)Math.Round(alpha[y * frame + x] * 255.0);
                    }
                }
            }
            return pixels;
        }

        /// <summary>Turbulence, octave on octave of the noise's size, 0 to 1: rounded billows with creases between them, as rolling fire has.</summary>
        private static double Turbulence(Noise noise, double x, double y, double ax, double ay, double bx, double by)
        {
            double sum = 0.0, amplitude = 0.5, frequency = 2.2, total = 0.0;
            for (int octave = 0; octave < 4; octave++)
            {
                double a = noise.Smooth(x * frequency + ax, y * frequency + ay);
                double b = noise.Smooth(x * frequency + bx, y * frequency + by);
                sum += amplitude * Math.Abs(0.6 * a + 0.4 * b);
                total += amplitude;
                amplitude *= 0.5;
                frequency *= 2.07;
            }
            return Clamp01(sum / total * 1.9);
        }

        private static double Clamp01(double x) => x < 0.0 ? 0.0 : x > 1.0 ? 1.0 : x;

        // ------------------------------------------------------------------ the check

        /// <summary>The frame size the check measures at. The flame is drawn from continuous noise, so it is the same flame at any size.</summary>
        public const int CheckFrame = 64;

        /// <summary>The middle of the flame (inside a fifth of its radius) is at least this opaque, on average: a body of fire, not a glow.</summary>
        public const double CoreAlphaAtLeast = 0.7;

        /// <summary>The edge, from 90 % of the middle's opacity to 10 % of it on average round the flame, spans at least this share of the radius.</summary>
        public const double EdgeShareAtLeast = 0.3;

        /// <summary>
        /// Round the flame where it is half as opaque as its middle on average, its opacity varies from
        /// place to place by at least this share of that average: tongues and gaps, not a round outline.
        /// </summary>
        public const double BreakupAtLeast = 0.3;

        /// <summary>Opacity changes by at most this much per unit of radius in all but the steepest 1 % of texels: no crisp outline.</summary>
        public const double AlphaSlopeAtMost = 12.0;

        /// <summary>The heart (inside a quarter of the radius) is at least this hot, and the edge at least this much cooler, opacity-weighted.</summary>
        public const double HeartHeatAtLeast = 0.6;

        public const double EdgeCoolerBy = 0.2;

        /// <summary>The heat in the heart varies by at least this much, opacity-weighted: it boils with cells and lanes, not one flat colour.</summary>
        public const double HeartChurnAtLeast = 0.04;

        /// <summary>The mean change in opacity from one frame to the next is at most this: a particle steps through the frames without blending them.</summary>
        public const double StepAtMost = 0.035;

        /// <summary>What the check measures of a flame, over all its frames.</summary>
        public readonly struct Measures
        {
            public readonly double Core;

            public readonly double EdgeFrom;

            public readonly double EdgeTo;

            public readonly double Breakup;

            public readonly double Rim;

            public readonly double Corner;

            public readonly double AlphaSlope;

            public readonly double HeartHeat;

            public readonly double EdgeHeat;

            public readonly double HeartChurn;

            public readonly double Step;

            public readonly double Wrap;

            /// <summary>The radius, as a share of the frame's, inside which 99 % of the flame's opacity lies: how far out it is drawn.</summary>
            public readonly double Outer;

            public Measures(double core, double edgeFrom, double edgeTo, double breakup, double rim, double corner, double alphaSlope,
                double heartHeat, double edgeHeat, double heartChurn, double step, double wrap, double outer)
            {
                Outer = outer;
                Core = core;
                EdgeFrom = edgeFrom;
                EdgeTo = edgeTo;
                Breakup = breakup;
                Rim = rim;
                Corner = corner;
                AlphaSlope = alphaSlope;
                HeartHeat = heartHeat;
                EdgeHeat = edgeHeat;
                HeartChurn = heartChurn;
                Step = step;
                Wrap = wrap;
            }

            public override string ToString()
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "core {0:0.00} opaque, edge from {1:0.00} to {2:0.00} of the radius, 99 % of it inside {12:0.00}, broken up {3:0.00} at half opacity, rim {4:0.000}, corner {5:0.000}, steepest opacity {6:0.0} per radius, heat {7:0.00} in the heart and {8:0.00} at the edge, heart churn {9:0.000}, frame step {10:0.000}, wrap {11:0.000}",
                    Core, EdgeFrom, EdgeTo, Breakup, Rim, Corner, AlphaSlope, HeartHeat, EdgeHeat, HeartChurn, Step, Wrap, Outer);
            }
        }

        /// <summary>The flame measured at <see cref="CheckFrame"/>, over all its frames.</summary>
        public static Measures Measure(CometFlame flame)
        {
            int size = CheckFrame;
            int rings = size / 2;
            double[] ringAlpha = new double[rings];
            double[] ringCount = new double[rings];
            float[][] alphas = new float[Frames][];
            float[][] heats = new float[Frames][];
            double corner = 0.0;
            var slopes = new List<double>();
            double perRadius = size / 2.0;
            for (int f = 0; f < Frames; f++)
            {
                float[] alpha = new float[size * size];
                float[] heat = new float[size * size];
                flame.Frame(f, size, alpha, heat);
                alphas[f] = alpha;
                heats[f] = heat;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        int at = y * size + x;
                        double a = alpha[at], h = heat[at];
                        if (!(a >= 0.0 && a <= 1.0 && h >= 0.0 && h <= 1.0))
                        {
                            return new Measures(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);
                        }
                        double px = (x + 0.5) / size * 2.0 - 1.0;
                        double py = (y + 0.5) / size * 2.0 - 1.0;
                        int ring = (int)(Math.Sqrt(px * px + py * py) * rings);
                        if (ring < rings)
                        {
                            ringAlpha[ring] += a;
                            ringCount[ring] += 1.0;
                        }
                        else
                        {
                            corner = Math.Max(corner, a);
                        }
                        if (x + 1 < size && y + 1 < size)
                        {
                            double dx = alpha[at + 1] - a, dy = alpha[at + size] - a;
                            slopes.Add(Math.Sqrt(dx * dx + dy * dy) * perRadius);
                        }
                    }
                }
            }
            double[] profile = new double[rings];
            for (int i = 0; i < rings; i++)
            {
                profile[i] = ringCount[i] > 0.0 ? ringAlpha[i] / ringCount[i] : 0.0;
            }
            double core = 0.0, coreCount = 0.0;
            for (int i = 0; i < rings / 5; i++)
            {
                core += ringAlpha[i];
                coreCount += ringCount[i];
            }
            core /= coreCount;
            double edgeFrom = Crossing(profile, 0.9 * core), edgeTo = Crossing(profile, 0.1 * core), half = Crossing(profile, 0.5 * core);

            // Round the flame at its half-opacity radius, and the heat in its heart and at its edge.
            double ringSum = 0.0, ringSquares = 0.0, ringN = 0.0;
            double heartHeat = 0.0, heartWeight = 0.0, heartSquares = 0.0, edgeHeat = 0.0, edgeWeight = 0.0;
            for (int f = 0; f < Frames; f++)
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        int at = y * size + x;
                        double px = (x + 0.5) / size * 2.0 - 1.0;
                        double py = (y + 0.5) / size * 2.0 - 1.0;
                        double r = Math.Sqrt(px * px + py * py);
                        double a = alphas[f][at], h = heats[f][at];
                        if (Math.Abs(r - half) < 1.0 / rings)
                        {
                            ringSum += a;
                            ringSquares += a * a;
                            ringN += 1.0;
                        }
                        if (r < 0.25)
                        {
                            heartHeat += a * h;
                            heartSquares += a * h * h;
                            heartWeight += a;
                        }
                        else if (r >= edgeFrom && r <= edgeTo)
                        {
                            edgeHeat += a * h;
                            edgeWeight += a;
                        }
                    }
                }
            }
            double ringMean = ringN > 0.0 ? ringSum / ringN : 0.0;
            double breakup = ringMean > 1e-9 ? Math.Sqrt(Math.Max(0.0, ringSquares / ringN - ringMean * ringMean)) / ringMean : 0.0;
            double heartMean = heartWeight > 0.0 ? heartHeat / heartWeight : 0.0;
            double churn = heartWeight > 0.0 ? Math.Sqrt(Math.Max(0.0, heartSquares / heartWeight - heartMean * heartMean)) : 0.0;
            double step = 0.0, wrap = 0.0;
            for (int f = 0; f < Frames; f++)
            {
                double change = Change(alphas[f], alphas[(f + 1) % Frames]);
                if (f + 1 < Frames)
                {
                    step = Math.Max(step, change);
                }
                else
                {
                    wrap = change;
                }
            }
            double held = 0.0, all = 0.0, outer = 1.0;
            for (int i = 0; i < rings; i++)
            {
                all += ringAlpha[i];
            }
            for (int i = 0; i < rings; i++)
            {
                held += ringAlpha[i];
                if (held >= 0.99 * all)
                {
                    outer = (i + 1.0) / rings;
                    break;
                }
            }
            return new Measures(core, edgeFrom, edgeTo, breakup, profile[rings - 1], corner, Percentile(slopes, 0.99),
                heartMean, edgeWeight > 0.0 ? edgeHeat / edgeWeight : 0.0, churn, step, wrap, outer);
        }

        /// <summary>
        /// The flame against what fire needs: a body hottest at its heart and boiling there, cooling to
        /// a soft, wide edge broken into tongues and gaps rather than a circle, nothing at the quad's
        /// border, no crisp outline, and frames that run on into each other, the last into the first.
        /// Returns the first case that does not hold, or null.
        /// </summary>
        public static string Check(CometFlame flame) => Judge(Measure(flame));

        public static string Judge(Measures m)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            if (double.IsNaN(m.Core))
            {
                return "the fireball's flame has a texel out of range";
            }
            if (m.Core < CoreAlphaAtLeast)
            {
                return string.Format(c, "the fireball's flame is {0:0.###} opaque in its middle, under {1}: a glow, not a body of fire", m.Core, CoreAlphaAtLeast);
            }
            if (m.EdgeTo - m.EdgeFrom < EdgeShareAtLeast)
            {
                return string.Format(c, "the fireball's flame falls from 90 % to 10 % of its opacity between {0:0.###} and {1:0.###} of its radius, over {2:0.###} of it against at least {3}: a ball with a hard edge",
                    m.EdgeFrom, m.EdgeTo, m.EdgeTo - m.EdgeFrom, EdgeShareAtLeast);
            }
            if (m.Breakup < BreakupAtLeast)
            {
                return string.Format(c, "the fireball's flame varies by {0:0.###} round its edge against at least {1}: a round outline, not tongues of flame", m.Breakup, BreakupAtLeast);
            }
            if (m.Rim > 0.01 || m.Corner > 0.004)
            {
                return string.Format(c, "the fireball's flame is still {0:0.###} opaque at the rim of its circle and {1:0.###} outside it: its quad would show", m.Rim, m.Corner);
            }
            if (m.AlphaSlope > AlphaSlopeAtMost)
            {
                return string.Format(c, "the fireball's flame changes opacity by {0:0.#} per radius in its steepest 1 % against at most {1}: a crisp outline", m.AlphaSlope, AlphaSlopeAtMost);
            }
            if (m.HeartHeat < HeartHeatAtLeast || m.HeartHeat - m.EdgeHeat < EdgeCoolerBy)
            {
                return string.Format(c, "the fireball's flame is {0:0.###} hot in its heart and {1:0.###} at its edge: it must be at least {2} hot there and {3} cooler at the edge, a fire hottest where it is thickest",
                    m.HeartHeat, m.EdgeHeat, HeartHeatAtLeast, EdgeCoolerBy);
            }
            if (m.HeartChurn < HeartChurnAtLeast)
            {
                return string.Format(c, "the fireball's flame varies in heat by {0:0.###} in its heart against at least {1}: one flat colour, not boiling fire", m.HeartChurn, HeartChurnAtLeast);
            }
            if (m.Step > StepAtMost)
            {
                return string.Format(c, "the fireball's flame changes {0:0.###} from one frame to the next against at most {1}: it flickers as it steps through them", m.Step, StepAtMost);
            }
            if (m.Wrap > 1.5 * m.Step + 1e-9)
            {
                return string.Format(c, "the fireball's flame changes {0:0.###} from its last frame to its first against at most {1:0.###} between any two others: it jumps when its frames wrap", m.Wrap, m.Step);
            }
            return null;
        }

        private static double Crossing(double[] profile, double level)
        {
            for (int i = 0; i < profile.Length; i++)
            {
                if (profile[i] < level)
                {
                    if (i == 0)
                    {
                        return 0.0;
                    }
                    double t = (profile[i - 1] - level) / (profile[i - 1] - profile[i]);
                    return (i - 0.5 + t) / profile.Length;
                }
            }
            return 1.0;
        }

        private static double Percentile(List<double> values, double share)
        {
            values.Sort();
            return values.Count == 0 ? 0.0 : values[Math.Min(values.Count - 1, (int)(share * values.Count))];
        }

        private static double Change(float[] a, float[] b)
        {
            double sum = 0.0;
            for (int i = 0; i < a.Length; i++)
            {
                sum += Math.Abs(a[i] - b[i]);
            }
            return sum / a.Length;
        }

        /// <summary>Gradient noise in the plane, -1 to 1, smooth everywhere, from a seed: the same on every machine.</summary>
        private sealed class Noise
        {
            private readonly int[] _perm = new int[512];
            private readonly double[] _gx = new double[256];
            private readonly double[] _gy = new double[256];

            public static Noise Make(int seed)
            {
                Noise noise = new Noise();
                Random random = new Random(seed * 31 + 7);
                int[] p = new int[256];
                for (int i = 0; i < 256; i++)
                {
                    p[i] = i;
                    double angle = 2.0 * Math.PI * i / 256.0;
                    noise._gx[i] = Math.Cos(angle);
                    noise._gy[i] = Math.Sin(angle);
                }
                for (int i = 255; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    (p[i], p[j]) = (p[j], p[i]);
                }
                for (int i = 0; i < 512; i++)
                {
                    noise._perm[i] = p[i & 255];
                }
                return noise;
            }

            public double Smooth(double x, double y)
            {
                double fx = Math.Floor(x), fy = Math.Floor(y);
                int ix = (int)fx & 255, iy = (int)fy & 255;
                double tx = x - fx, ty = y - fy;
                double u = tx * tx * tx * (tx * (tx * 6.0 - 15.0) + 10.0);
                double v = ty * ty * ty * (ty * (ty * 6.0 - 15.0) + 10.0);
                double n00 = Dot(_perm[_perm[ix] + iy], tx, ty);
                double n10 = Dot(_perm[_perm[ix + 1] + iy], tx - 1.0, ty);
                double n01 = Dot(_perm[_perm[ix] + iy + 1], tx, ty - 1.0);
                double n11 = Dot(_perm[_perm[ix + 1] + iy + 1], tx - 1.0, ty - 1.0);
                double a = n00 + (n10 - n00) * u;
                double b = n01 + (n11 - n01) * u;
                return 1.4142 * (a + (b - a) * v);
            }

            private double Dot(int hash, double x, double y) => _gx[hash] * x + _gy[hash] * y;
        }
    }
}
