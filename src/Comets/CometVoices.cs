using System;
using System.Collections.Generic;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// The game sounds a show has started and has to end. The game lends its sources from a pool and takes a
    /// finished one back for any other sound, so a source is the show's only while it still plays the clips the
    /// show gave it. No Unity type is named here, so tools/PatchCheck can run it (<see cref="CometVoicesCheck"/>).
    /// Main thread only.
    /// </summary>
    public class CometVoices<TSource> where TSource : class
    {
        public readonly struct Voice
        {
            public readonly TSource Source;
            public readonly int Clips;

            public Voice(TSource source, int clips)
            {
                Source = source;
                Clips = clips;
            }
        }

        private readonly Func<TSource, int, bool> _plays;
        private readonly Action<TSource, int> _stop;
        protected readonly List<Voice> Held = new List<Voice>();

        /// <param name="plays">Whether a source still plays these clips.</param>
        /// <param name="stop">Stops these clips on a source.</param>
        public CometVoices(Func<TSource, int, bool> plays, Action<TSource, int> stop)
        {
            _plays = plays;
            _stop = stop;
        }

        public int Count => Held.Count;

        public bool Plays(TSource source, int clips) => source != null && _plays(source, clips);

        /// <summary>Takes a source just started into the show's keeping and hands it on; null when the game played nothing.</summary>
        public virtual TSource Own(TSource source, int clips)
        {
            LetGoOfFinished();
            if (source != null)
            {
                Held.RemoveAll(voice => voice.Source == source);
                Held.Add(new Voice(source, clips));
            }
            return source;
        }

        /// <summary>
        /// Forgets the sources that have finished. Called every frame, because the game may give one the very same
        /// clips next, and then nothing tells its sound from the show's.
        /// </summary>
        public virtual void LetGoOfFinished() => Held.RemoveAll(voice => !_plays(voice.Source, voice.Clips));

        /// <summary>Ends one sound, if the source still plays it.</summary>
        public virtual void End(TSource source, int clips)
        {
            if (source == null)
            {
                return;
            }
            if (_plays(source, clips))
            {
                _stop(source, clips);
            }
            Held.RemoveAll(voice => voice.Source == source && voice.Clips == clips);
        }

        /// <summary>Ends every sound the show started that still plays, and holds nothing after.</summary>
        public virtual void EndAll()
        {
            foreach (Voice voice in Held)
            {
                if (_plays(voice.Source, voice.Clips))
                {
                    _stop(voice.Source, voice.Clips);
                }
            }
            Held.Clear();
        }
    }
}
