using System;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// The sounds the game makes itself rather than plays from a file (the original `audio/audioService.ts`): the rain on
    /// the yard, the rain drumming on the warehouse roof heard from inside, the conveyors' rollers, and a small synth
    /// for each one-shot, played only if its sample is missing so the game never depends on the files. Each is rendered
    /// once into mono samples at the output rate; GameAudio turns them into clips.
    /// </summary>
    public static class SoundSynth
    {
        /// <summary>A seeded random source, so the made-here loops sound the same every time the game starts.</summary>
        static Func<double> Seeded(uint seed)
        {
            uint s = seed;
            return () =>
            {
                s = unchecked(s * 1664525u + 1013904223u);
                return s / 4294967296.0;
            };
        }

        /// <summary>Level a buffer to `peak` and cross-fade its last `fade` seconds into its first, so it loops without a click.</summary>
        static void LevelAndJoin(float[] data, int rate, double peak, double fade)
        {
            int len = data.Length;
            double top = 0;
            for (int i = 0; i < len; i++) top = Math.Max(top, Math.Abs(data[i]));
            double gain = top > 0 ? peak / top : 1;
            for (int i = 0; i < len; i++) data[i] = (float)(data[i] * gain);
            int n = (int)Math.Floor(rate * fade);
            for (int i = 0; i < n && i < len; i++)
            {
                double t = (double)i / n;
                data[i] = (float)(data[i] * t + data[len - n + i] * (1 - t));
            }
        }

        /// <summary>
        /// Rain, made rather than recorded (so the game keeps its promise that every sound is free): a few seconds of noise
        /// shaped like rain on a yard and a roof, with a soft patter of heavier drops, levelled to sit under the ambience.
        /// </summary>
        public static float[] Rain(int rate, double seconds)
        {
            var rnd = new Random();
            int len = (int)Math.Floor(rate * seconds);
            var data = new float[len];
            // pink-ish noise (a one-pole low-pass over white) for the wash, and a second, deeper band for the roof
            double lp = 0;
            double lp2 = 0;
            for (int i = 0; i < len; i++)
            {
                double w = rnd.NextDouble() * 2 - 1;
                lp += (w - lp) * 0.18;
                lp2 += (lp - lp2) * 0.035;
                data[i] = (float)(lp * 0.55 + lp2 * 0.9);
            }
            // heavier drops: short decaying ticks scattered through the loop
            int drops = (int)Math.Floor(seconds * 28);
            for (int d = 0; d < drops; d++)
            {
                int at = (int)Math.Floor(rnd.NextDouble() * (len - rate * 0.03));
                double amp = 0.25 + rnd.NextDouble() * 0.45;
                int dur = (int)Math.Floor(rate * (0.004 + rnd.NextDouble() * 0.012));
                for (int j = 0; j < dur && at + j < len; j++) data[at + j] += (float)((rnd.NextDouble() * 2 - 1) * amp * (1 - (double)j / dur));
            }
            // level, and a seamless join: the first and last few hundred samples cross-fade into each other
            LevelAndJoin(data, rate, 0.6, 0.05);
            return data;
        }

        /// <summary>
        /// Rain on the warehouse's steel roof, heard from inside: a deeper, denser wash than the rain on the yard, with the
        /// soft ring of drops on sheet metal (short sine bursts high in the sheet's range) and a low drum of the panels.
        /// </summary>
        public static float[] RoofRain(int rate, double seconds)
        {
            int len = (int)Math.Floor(rate * seconds);
            var data = new float[len];
            var r = Seeded(4242);
            double lp = 0;
            double lp2 = 0;
            for (int i = 0; i < len; i++)
            {
                double w = r() * 2 - 1;
                lp += (w - lp) * 0.09;
                lp2 += (lp - lp2) * 0.02;
                data[i] = (float)(lp * 0.5 + lp2 * 1.4);
            }
            // drops ringing on the sheet: a few hundred short, decaying sine bursts
            int drops = (int)Math.Floor(seconds * 70);
            for (int d = 0; d < drops; d++)
            {
                int at = (int)Math.Floor(r() * (len - rate * 0.05));
                double f = 900 + r() * 1700;
                double amp = 0.05 + r() * 0.12;
                int dur = (int)Math.Floor(rate * (0.012 + r() * 0.03));
                for (int j = 0; j < dur && at + j < len; j++) data[at + j] += (float)(Math.Sin(2 * Math.PI * f * j / rate) * amp * Math.Exp(-6.0 * j / dur));
            }
            LevelAndJoin(data, rate, 0.55, 0.06);
            return data;
        }

        /// <summary>
        /// Conveyor rollers running under loads: the drive's low hum (whole cycles in the loop), the steady clack of rollers
        /// passing under a load (16 to the loop), and a soft wash of belt noise. Made here, levelled to sit under the yard.
        /// </summary>
        public static float[] Conveyor(int rate, double seconds)
        {
            int len = (int)Math.Floor(rate * seconds);
            var data = new float[len];
            var r = Seeded(777);
            double lp = 0;
            // whole cycles of the hum and its harmonics over the loop, so it joins without a step
            double hum = Math.Floor(100 * seconds + 0.5) / seconds;
            for (int i = 0; i < len; i++)
            {
                double t = (double)i / rate;
                lp += (r() * 2 - 1 - lp) * 0.06;
                double wobble = 1 + 0.15 * Math.Sin(2 * Math.PI * t / seconds);
                data[i] = (float)((Math.Sin(2 * Math.PI * hum * t) * 0.35 + Math.Sin(2 * Math.PI * 2 * hum * t) * 0.12 + Math.Sin(2 * Math.PI * 3 * hum * t) * 0.05) * wobble + lp * 0.5);
            }
            const int clacks = 16;
            for (int k = 0; k < clacks; k++)
            {
                int at = (int)Math.Floor((k + 0.15 * (r() - 0.5)) / clacks * len);
                double amp = 0.18 + r() * 0.08;
                int dur = (int)Math.Floor(rate * 0.008);
                for (int j = 0; j < dur && at + j < len; j++)
                    if (at + j >= 0) data[at + j] += (float)((r() * 2 - 1) * amp * (1 - (double)j / dur));
            }
            LevelAndJoin(data, rate, 0.5, 0.03);
            return data;
        }

        // ------------------------------------------------------------------ one-shot fallbacks

        enum Wave { sine, triangle, square, sawtooth }

        /// <summary>A buffer the one-shot's parts are mixed into, growing as they are added.</summary>
        sealed class Mix
        {
            public readonly int rate;
            public float[] data = new float[0];

            public Mix(int rate) => this.rate = rate;

            public void Reach(int n)
            {
                if (n <= data.Length) return;
                var d = new float[n];
                Array.Copy(data, d, data.Length);
                data = d;
            }
        }

        /// <summary>
        /// An oscillator note, as the original's tone(): its frequency gliding exponentially by `slide` Hz over the note
        /// (never below 30 Hz), its level rising from silence to `vol` in 12 ms and dying away exponentially by `dur`.
        /// </summary>
        static void Tone(Mix m, double t, double freq, double dur, Wave type = Wave.sine, double vol = 0.3, double slide = 0)
        {
            int rate = m.rate;
            int start = (int)Math.Floor(t * rate);
            int n = (int)Math.Ceiling((dur + 0.02) * rate);
            m.Reach(start + n);
            double f1 = Math.Max(30, freq + slide);
            const double FLOOR = 0.0001;
            const double ATTACK = 0.012;
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                double tau = (double)i / rate;
                double f = slide != 0 && tau < dur ? freq * Math.Pow(f1 / freq, tau / dur) : slide != 0 ? f1 : freq;
                double g = tau < ATTACK ? FLOOR * Math.Pow(vol / FLOOR, tau / ATTACK)
                    : tau < dur ? vol * Math.Pow(FLOOR / vol, (tau - ATTACK) / Math.Max(1e-6, dur - ATTACK))
                    : FLOOR;
                double p = phase - Math.Floor(phase);
                double v;
                switch (type)
                {
                    case Wave.triangle: v = p < 0.25 ? 4 * p : p < 0.75 ? 2 - 4 * p : 4 * p - 4; break;
                    case Wave.square: v = p < 0.5 ? 1 : -1; break;
                    case Wave.sawtooth: v = 2 * p - 1; break;
                    default: v = Math.Sin(2 * Math.PI * p); break;
                }
                m.data[start + i] += (float)(v * g);
                phase += f / rate;
            }
        }

        /// <summary>
        /// A burst of white noise dying away linearly over `dur`, through a low-pass at `cutoff` (WebAudio's biquad with
        /// its default Q of 1 dB), at `vol`; as the original's noise().
        /// </summary>
        static void Noise(Mix m, Random rnd, double t, double dur, double cutoff, double vol)
        {
            int rate = m.rate;
            int start = (int)Math.Floor(t * rate);
            int len = (int)Math.Floor(rate * dur);
            // a short tail for the filter to ring out
            int n = len + (int)(rate * 0.03);
            m.Reach(start + n);
            double w0 = 2 * Math.PI * Math.Min(cutoff, rate * 0.49) / rate;
            double alpha = Math.Sin(w0) / (2 * Math.Pow(10, 1 / 20.0));
            double cos = Math.Cos(w0);
            double a0 = 1 + alpha;
            double b0 = (1 - cos) / 2 / a0, b1 = (1 - cos) / a0, b2 = (1 - cos) / 2 / a0;
            double a1 = -2 * cos / a0, a2 = (1 - alpha) / a0;
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < n; i++)
            {
                double x = i < len ? (rnd.NextDouble() * 2 - 1) * (1 - (double)i / len) : 0;
                double y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1;
                x1 = x;
                y2 = y1;
                y1 = y;
                m.data[start + i] += (float)(y * vol);
            }
        }

        /// <summary>
        /// The fallback for a one-shot whose sample is missing, rendered at `rate` (the original's SOUND_REGISTRY synths,
        /// note for note). Played at the sound's own gain, as the sample would be.
        /// </summary>
        public static float[] OneShot(SoundId id, int rate)
        {
            var m = new Mix(rate);
            var rnd = new Random();
            switch (id)
            {
                case SoundId.click:
                    Tone(m, 0, 1300, 0.05, Wave.triangle, 0.14);
                    break;
                case SoundId.chime:
                    Tone(m, 0, 880, 0.35, Wave.sine, 0.18);
                    Tone(m, 0.11, 1320, 0.45, Wave.sine, 0.14);
                    break;
                case SoundId.success:
                    Tone(m, 0, 660, 0.22, Wave.triangle, 0.16);
                    Tone(m, 0.09, 880, 0.25, Wave.triangle, 0.15);
                    Tone(m, 0.18, 1175, 0.4, Wave.triangle, 0.13);
                    break;
                case SoundId.warning:
                    Tone(m, 0, 520, 0.18, Wave.square, 0.07);
                    Tone(m, 0.2, 390, 0.26, Wave.square, 0.07);
                    break;
                case SoundId.cash:
                    Tone(m, 0, 1568, 0.12, Wave.sine, 0.12);
                    Tone(m, 0.07, 2093, 0.3, Wave.sine, 0.1);
                    break;
                case SoundId.loadClunk:
                    Noise(m, rnd, 0, 0.16, 380, 0.45);
                    break;
                case SoundId.reverseBeep:
                    for (int i = 0; i < 3; i++) Tone(m, i * 0.42, 1040, 0.22, Wave.square, 0.05);
                    break;
                // foley on live events: a roll-up door, a mast lifting, a scanner and its printer, a pallet on a rack, a motor failing
                case SoundId.dockDoor:
                    Noise(m, rnd, 0, 1.2, 900, 0.18);
                    break;
                case SoundId.forkLift:
                    Tone(m, 0, 240, 0.7, Wave.sawtooth, 0.025, 90);
                    break;
                case SoundId.scan:
                    Tone(m, 0, 2200, 0.06, Wave.square, 0.05);
                    Tone(m, 0.09, 2200, 0.06, Wave.square, 0.05);
                    break;
                case SoundId.rackClunk:
                    Noise(m, rnd, 0, 0.2, 1400, 0.4);
                    break;
                case SoundId.breakdown:
                    Noise(m, rnd, 0, 0.9, 260, 0.3);
                    Tone(m, 0, 160, 1.1, Wave.sawtooth, 0.04, -110);
                    break;
                // engines and forklift motors are continuous loops; these one-shots remain for scripted use
                case SoundId.forklift:
                    Tone(m, 0, 180, 0.5, Wave.sawtooth, 0.03, 120);
                    break;
                case SoundId.engineIdle:
                    Noise(m, rnd, 0, 0.8, 140, 0.25);
                    break;
            }
            return m.data;
        }
    }
}
