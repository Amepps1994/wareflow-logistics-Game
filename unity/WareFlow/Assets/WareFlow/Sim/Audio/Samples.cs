using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Audio
{
    /// <summary>
    /// The continuous sounds whose levels follow the view (and the weather): engines, forklift motors, the yard, the rain
    /// on the yard, the rain drumming on the warehouse roof (heard from inside), and the conveyors' rollers running.
    /// </summary>
    public enum LoopChannel { engine, forklift, ambience, rain, roof, conveyor }

    /// <summary>Loop levels, 0 (silent) to 1 (full).</summary>
    public sealed class LoopLevels
    {
        public double engine, forklift, ambience, rain, roof, conveyor;

        public double this[LoopChannel ch]
        {
            get
            {
                switch (ch)
                {
                    case LoopChannel.engine: return engine;
                    case LoopChannel.forklift: return forklift;
                    case LoopChannel.ambience: return ambience;
                    case LoopChannel.rain: return rain;
                    case LoopChannel.roof: return roof;
                    default: return conveyor;
                }
            }
            set
            {
                switch (ch)
                {
                    case LoopChannel.engine: engine = value; break;
                    case LoopChannel.forklift: forklift = value; break;
                    case LoopChannel.ambience: ambience = value; break;
                    case LoopChannel.rain: rain = value; break;
                    case LoopChannel.roof: roof = value; break;
                    default: conveyor = value; break;
                }
            }
        }

        public LoopLevels Clone() => (LoopLevels)MemberwiseClone();
    }

    /// <summary>A stretch of a decoded loop to play round (seconds into the buffer).</summary>
    public struct LoopSpan
    {
        public double start, end;
    }

    /// <summary>
    /// Sound sample files and loop channels (the original `audio/samples.ts`).
    ///
    /// Every sound is an MP3 in Resources/Audio (the original's public/audio), made from freely licensed recordings by the
    /// original's scripts/build-audio.py (credits in <see cref="Credits"/> and Resources/Audio/CREDITS.md). Pure data and
    /// helpers, no engine, so the mapping can be tested without Unity.
    /// </summary>
    public static class Samples
    {
        public static readonly LoopChannel[] LOOP_CHANNELS =
        {
            LoopChannel.engine, LoopChannel.forklift, LoopChannel.ambience, LoopChannel.rain, LoopChannel.roof, LoopChannel.conveyor,
        };

        /// <summary>Sample file (name without extension) for every sound id, in the original's order.</summary>
        static readonly (SoundId id, string file)[] SOUND_FILE_LIST =
        {
            (SoundId.click, "click"),
            (SoundId.chime, "chime"),
            (SoundId.success, "success"),
            (SoundId.warning, "warning"),
            (SoundId.cash, "cash"),
            (SoundId.loadClunk, "load-clunk"),
            (SoundId.reverseBeep, "reverse-beep"),
            (SoundId.dockDoor, "dock-door"),
            (SoundId.forkLift, "fork-lift"),
            (SoundId.scan, "scan"),
            (SoundId.rackClunk, "rack-clunk"),
            (SoundId.breakdown, "breakdown"),
            // continuous sounds, normally carried by the loop channels below
            (SoundId.engineIdle, "engine-idle"),
            (SoundId.forklift, "forklift-motor"),
        };

        public static readonly IReadOnlyDictionary<SoundId, string> SOUND_FILES = Map(SOUND_FILE_LIST);

        /// <summary>
        /// Sample file for each loop channel; the rain, the roof and the conveyor are made by the game itself
        /// (Game/SoundSynth.cs, the original's audioService.ts), so they have none (null).
        /// </summary>
        public static readonly IReadOnlyDictionary<LoopChannel, string> LOOP_FILES = new Dictionary<LoopChannel, string>
        {
            [LoopChannel.engine] = "engine-idle",
            [LoopChannel.forklift] = "forklift-motor",
            [LoopChannel.ambience] = "yard-ambience",
            [LoopChannel.rain] = null,
            [LoopChannel.roof] = null,
            [LoopChannel.conveyor] = null,
        };

        /// <summary>Length of each loop in seconds (LOOP in scripts/build-audio.py cuts them to exactly this; the rain's is its generated buffer).</summary>
        public static readonly IReadOnlyDictionary<LoopChannel, double> LOOP_SECONDS = new Dictionary<LoopChannel, double>
        {
            [LoopChannel.engine] = 1.375,
            [LoopChannel.forklift] = 1.6,
            [LoopChannel.ambience] = 12,
            [LoopChannel.rain] = 4,
            // (not a multiple of the rain's, so the two never line up)
            [LoopChannel.roof] = 3.7,
            [LoopChannel.conveyor] = 2.4,
        };

        static IReadOnlyDictionary<SoundId, string> Map((SoundId id, string file)[] list)
        {
            var d = new Dictionary<SoundId, string>();
            foreach (var (id, file) in list) d[id] = file;
            return d;
        }

        /// <summary>
        /// The site's life (realism pass, November 2026): the day's birdsong and the night's bed (loops, their lengths in
        /// LIFE_LOOP_SECONDS) and a truck's cab door. The game's life layer plays them (Game/GameAudioLife.cs), not the
        /// soundscape; scripts/build-audio-life.py makes them.
        /// </summary>
        public static readonly IReadOnlyList<string> LIFE_FILES = new[] { "birds-day", "night-ambience", "cab-door" };

        public static readonly IReadOnlyDictionary<string, double> LIFE_LOOP_SECONDS = new Dictionary<string, double>
        {
            ["birds-day"] = 16,
            ["night-ambience"] = 15,
        };

        /// <summary>
        /// The road's traffic (world pass, November 2026): cars and lorries going by (one-shots started so their loudest
        /// moment, TRAFFIC_PASS_PEAK seconds in, falls as the vehicle passes the view) and the distant road's hum (a loop,
        /// its length in TRAFFIC_LOOP_SECONDS). The game's traffic layer plays them (Game/GameAudioTraffic.cs);
        /// scripts/build-audio-traffic.py makes them.
        /// </summary>
        public static readonly IReadOnlyList<string> TRAFFIC_FILES = new[] { "car-pass", "car-pass-2", "lorry-pass", "road-distant" };

        public static readonly IReadOnlyDictionary<string, double> TRAFFIC_LOOP_SECONDS = new Dictionary<string, double>
        {
            ["road-distant"] = 12,
        };

        public static readonly IReadOnlyDictionary<string, double> TRAFFIC_PASS_PEAK = new Dictionary<string, double>
        {
            ["car-pass"] = 3.5,
            ["car-pass-2"] = 3.5,
            ["lorry-pass"] = 5.0,
        };

        /// <summary>
        /// World pass 5 (November 2026): the gulls over the site by day and the break area's talk (loops, their lengths in
        /// WORLD5_LOOP_SECONDS). The game's world 5 layer plays them (Game/GameAudioWorld5.cs); scripts/build-audio-world5.py
        /// makes them.
        /// </summary>
        public static readonly IReadOnlyList<string> WORLD5_FILES = new[] { "gulls", "break-chatter" };

        public static readonly IReadOnlyDictionary<string, double> WORLD5_LOOP_SECONDS = new Dictionary<string, double>
        {
            ["gulls"] = 22,
            ["break-chatter"] = 18,
        };

        /// <summary>Every distinct file the game loads, the one-shots' first, then the loops', then the site's life, the road's traffic and world pass 5's, each once.</summary>
        public static List<string> SampleFiles()
        {
            var o = new List<string>();
            foreach (var (_, file) in SOUND_FILE_LIST) if (!o.Contains(file)) o.Add(file);
            foreach (var ch in LOOP_CHANNELS)
            {
                var f = LOOP_FILES[ch];
                if (!string.IsNullOrEmpty(f) && !o.Contains(f)) o.Add(f);
            }
            foreach (var f in LIFE_FILES) if (!o.Contains(f)) o.Add(f);
            foreach (var f in TRAFFIC_FILES) if (!o.Contains(f)) o.Add(f);
            foreach (var f in WORLD5_FILES) if (!o.Contains(f)) o.Add(f);
            return o;
        }

        /// <summary>Encoder plus decoder delay of an MP3 made by LAME (576 + 529 samples at 44.1 kHz).</summary>
        public const double MP3_PRIMING = 1105.0 / 44100;

        /// <summary>
        /// Loop points for a decoded loop buffer, or null to loop the whole buffer.
        ///
        /// A decoder that honours the MP3's gapless header decodes exactly the loop length, and the whole buffer loops
        /// seamlessly. One that keeps the encoder's priming (near-silence at the start, `quietHead`) and/or padding (at
        /// the end) returns a few tens of milliseconds more: then only the real loop is played. A buffer of any other
        /// length (a replaced recording) loops whole.
        /// </summary>
        public static LoopSpan? LoopWindow(double duration, double loopSeconds, bool quietHead)
        {
            double extra = duration - loopSeconds;
            if (extra < 0.005 || extra > 0.1) return null;
            double start = quietHead ? MP3_PRIMING : 0;
            return new LoopSpan { start = start, end = start + loopSeconds };
        }

        /// <summary>
        /// True when a decoded buffer starts with near-silence (a decoder that kept the encoder's priming): the first 20 ms
        /// of its first channel are under a tenth of the whole buffer's level. `data` is interleaved, `channels` to a frame.
        /// </summary>
        public static bool QuietHead(float[] data, int channels, int sampleRate)
        {
            if (data == null || channels < 1) return false;
            int frames = data.Length / channels;
            int head = Math.Min(frames, (int)Math.Round(0.02 * sampleRate, MidpointRounding.AwayFromZero));
            double headSum = 0;
            for (int i = 0; i < head; i++)
            {
                double v = data[i * channels];
                headSum += v * v;
            }
            double sum = 0;
            int step = Math.Max(1, frames / 20000);
            int n = 0;
            for (int i = 0; i < frames; i += step, n++)
            {
                double v = data[i * channels];
                sum += v * v;
            }
            double headRms = Math.Sqrt(headSum / Math.Max(1, head));
            double rms = Math.Sqrt(sum / Math.Max(1, n));
            return headRms < rms * 0.1;
        }
    }
}
