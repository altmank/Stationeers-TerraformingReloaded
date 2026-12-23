using System;
using System.Collections.Generic;
using System.Globalization;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// The check of <see cref="CometVoices{TSource}"/> on a made-up pool that lends its sources again as the game's
    /// does. Run by tools/PatchCheck, on the shipped rule and on wrong ones it must catch.
    /// </summary>
    public static class CometVoicesCheck
    {
        /// <summary>One source of the pool. Clips 0 is a source at rest.</summary>
        public sealed class Source
        {
            public int Clips;
            public double Left;
        }

        private sealed class Pool
        {
            private readonly List<Source> _sources = new List<Source>();

            /// <summary>Plays clips on the first source at rest, as the game does, so a finished one is used again at once.</summary>
            public Source Start(int clips, double seconds)
            {
                Source source = _sources.Find(s => s.Clips == 0);
                if (source == null)
                {
                    source = new Source();
                    _sources.Add(source);
                }
                source.Clips = clips;
                source.Left = seconds;
                return source;
            }

            public void Pass(double seconds)
            {
                foreach (Source source in _sources)
                {
                    source.Left -= seconds;
                    if (source.Left <= 0.0)
                    {
                        source.Clips = 0;
                    }
                }
            }

            public bool AnyPlays(int clips) => _sources.Exists(s => s.Clips == clips);
        }

        public const int Gust = 1;
        public const int Boom = 2;
        public const int GameSound = 3;
        public const int Rush = 4;

        /// <summary>A looping sound never finishes by itself.</summary>
        private const double Looping = double.PositiveInfinity;

        private static bool Plays(Source source, int clips) => source.Clips != 0 && source.Clips == clips;

        private static void Stop(Source source, int clips) => source.Clips = 0;

        /// <summary>Null when the rule holds, else what is wrong with it.</summary>
        /// <param name="make">Makes the rule under test from "plays these clips" and "stop these clips".</param>
        public static string Check(Func<Func<Source, int, bool>, Action<Source, int>, CometVoices<Source>> make)
        {
            CultureInfo c = CultureInfo.InvariantCulture;

            // The gust loops, and nothing but the show ends it.
            Pool pool = new Pool();
            CometVoices<Source> voices = make(Plays, Stop);
            voices.Own(pool.Start(Gust, Looping), Gust);
            voices.Own(pool.Start(Boom, 2.0), Boom);
            pool.Pass(10.0);
            voices.EndAll();
            if (pool.AnyPlays(Gust))
            {
                return "a looping gust the show started still blows after the show has ended";
            }
            if (voices.Count != 0)
            {
                return string.Format(c, "a show that has ended still holds {0} sounds", voices.Count);
            }

            // Called off part way: what has not finished yet stops too.
            pool = new Pool();
            voices = make(Plays, Stop);
            voices.Own(pool.Start(Boom, 18.0), Boom);
            voices.Own(pool.Start(Gust, Looping), Gust);
            pool.Pass(1.0);
            voices.EndAll();
            if (pool.AnyPlays(Boom) || pool.AnyPlays(Gust))
            {
                return "a show called off part way leaves a sound of its own playing";
            }

            // The pool gave a finished source to another sound of the game, which is not the show's to stop.
            pool = new Pool();
            voices = make(Plays, Stop);
            voices.Own(pool.Start(Boom, 2.0), Boom);
            pool.Pass(3.0);
            pool.Start(GameSound, Looping);
            voices.EndAll();
            if (!pool.AnyPlays(GameSound))
            {
                return "the show's end stops a sound of the game on a source the show had finished with";
            }

            // The same, when the game's sound is the very clips the show played: only letting go in time tells them apart.
            pool = new Pool();
            voices = make(Plays, Stop);
            voices.Own(pool.Start(Gust, 2.0), Gust);
            pool.Pass(3.0);
            voices.LetGoOfFinished();
            pool.Start(Gust, Looping);
            voices.EndAll();
            if (!pool.AnyPlays(Gust))
            {
                return "the show's end stops the game's own gust on a source the show had let go of";
            }

            // Many short sounds, one after the other, each on a source of its own: only the one playing is held.
            pool = new Pool();
            voices = make(Plays, Stop);
            int most = 0;
            for (int i = 0; i < 200; i++)
            {
                voices.Own(pool.Start(Boom, 1.0), Boom);
                most = Math.Max(most, voices.Count);
                pool.Pass(1.5);
                pool.Start(GameSound, Looping);
            }
            if (most > 1)
            {
                return string.Format(c, "sounds that have finished are still held: {0} at once with one playing", most);
            }

            // One source lent to the show again and again, each time before the show has let go of it.
            pool = new Pool();
            voices = make(Plays, Stop);
            for (int i = 0; i < 10; i++)
            {
                voices.Own(pool.Start(Boom, 1.0), Boom);
                pool.Pass(1.5);
            }
            if (voices.Count > 1)
            {
                return string.Format(c, "one source is held {0} times", voices.Count);
            }

            // The air rush ends at the impact, and the gust goes on.
            pool = new Pool();
            voices = make(Plays, Stop);
            Source rush = voices.Own(pool.Start(Rush, Looping), Rush);
            voices.Own(pool.Start(Gust, Looping), Gust);
            voices.End(rush, Rush);
            if (pool.AnyPlays(Rush) || voices.Count != 1)
            {
                return string.Format(c, "a sound ended by itself is {0}, with {1} held where one is left", pool.AnyPlays(Rush) ? "still playing" : "silent", voices.Count);
            }
            if (!pool.AnyPlays(Gust))
            {
                return "ending one sound of the show stops another";
            }

            // Nothing is played where there is no sound: a dedicated server.
            voices = make(Plays, Stop);
            if (voices.Own(null, Gust) != null || voices.Count != 0 || voices.Plays(null, Gust))
            {
                return "a sound the game did not start is held";
            }
            voices.End(null, Gust);

            // A show ends twice: now, and when Unity destroys its object at the end of the frame.
            pool = new Pool();
            voices = make(Plays, Stop);
            voices.Own(pool.Start(Gust, Looping), Gust);
            voices.EndAll();
            pool.Start(Gust, Looping);
            voices.EndAll();
            if (!pool.AnyPlays(Gust))
            {
                return "the second end of a show stops a sound started after the first";
            }
            return null;
        }
    }
}
