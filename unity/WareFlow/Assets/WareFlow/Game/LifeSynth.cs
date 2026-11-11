using System;

namespace WareFlow.Game
{
    /// <summary>
    /// The site's working sounds the game makes itself (realism pass, November 2026), as SoundSynth makes the rain:
    /// rendered once into mono samples at the output rate, from noise and tones, seeded so they sound the same every
    /// time. Nothing of anyone else's is in them.
    ///
    /// - A broadband ("white noise") reversing alarm, the pulsed hiss UK sites ask for on forklifts and many lorries now,
    ///   because it is heard where the vehicle is and not across the site: one pulse a second, a loop.
    /// - Air brakes: the short "pssht" of a truck coming to a stop, and the longer one of the parking brake.
    /// - A forklift's electric horn: two short toots.
    /// - A dock leveller: its pump's whine as the deck lifts, then the lip's clank on the trailer's floor.
    /// - A wheel chock set against a tyre: a dull rubber knock.
    /// - The hall's room tone: the air handling's low rumble and hum with the faint, far clatter of work, heard inside.
    /// </summary>
    public static class LifeSynth
    {
        internal static Func<double> Seeded(uint seed)
        {
            uint s = seed;
            return () =>
            {
                s = unchecked(s * 1664525u + 1013904223u);
                return s / 4294967296.0;
            };
        }

        /// <summary>A one-pole low-pass's coefficient for a cut-off (Hz) at a rate.</summary>
        internal static double Lp(double hz, int rate) => 1 - Math.Exp(-2 * Math.PI * hz / rate);

        internal static void Level(float[] d, double peak)
        {
            double top = 0;
            foreach (var v in d) top = Math.Max(top, Math.Abs(v));
            if (top <= 0) return;
            double g = peak / top;
            for (int i = 0; i < d.Length; i++) d[i] = (float)(d[i] * g);
        }

        /// <summary>A smooth envelope: up over `a` seconds from `at`, held, down over `r` seconds to `end`.</summary>
        internal static double Env(double t, double at, double a, double end, double r)
        {
            if (t < at || t > end) return 0;
            double up = a > 0 ? Math.Min(1, (t - at) / a) : 1;
            double down = r > 0 ? Math.Min(1, (end - t) / r) : 1;
            return Math.Min(up, down);
        }

        /// <summary>
        /// Band-limited noise between `lo` and `hi` Hz (one-pole filters, a few passes for a steeper edge), `seconds` long,
        /// run in for a moment first so it starts in its steady state.
        /// </summary>
        internal static float[] Band(int rate, double seconds, double lo, double hi, uint seed, int passes = 2)
        {
            int n = (int)(rate * seconds);
            int lead = rate / 10;
            var r = Seeded(seed);
            var o = new float[n];
            double[] hp = new double[passes], lp = new double[passes];
            double kl = Lp(hi, rate), kh = Lp(lo, rate);
            for (int i = -lead; i < n; i++)
            {
                double x = r() * 2 - 1;
                for (int p = 0; p < passes; p++)
                {
                    lp[p] += (x - lp[p]) * kl;
                    x = lp[p];
                }
                for (int p = 0; p < passes; p++)
                {
                    hp[p] += (x - hp[p]) * kh;
                    x -= hp[p];
                }
                if (i >= 0) o[i] = (float)x;
            }
            return o;
        }

        /// <summary>
        /// A broadband reversing alarm, one second a loop: a pulse of noise from about 400 Hz to 7 kHz for half a second
        /// (quick up, quick down), then quiet. Its loop starts on the pulse, so an alarm heard from the start sounds at once.
        /// </summary>
        public static float[] BroadbandAlarm(int rate)
        {
            const double period = 1.0;
            var d = Band(rate, period, 420, 6800, 9091, 2);
            for (int i = 0; i < d.Length; i++)
            {
                double t = (double)i / rate;
                // the pulse, with the slight shimmer such alarms have (two close bands beating)
                double shimmer = 0.85 + 0.15 * Math.Sin(2 * Math.PI * 23 * t);
                d[i] = (float)(d[i] * Env(t, 0.004, 0.018, 0.5, 0.03) * shimmer);
            }
            Level(d, 0.6);
            return d;
        }

        /// <summary>A truck's air brakes as it stops: a valve's tick and a short hiss, falling (0.6 s).</summary>
        public static float[] AirBrake(int rate)
        {
            double len = 0.62;
            var d = Band(rate, len, 1500, 9000, 3131, 2);
            var r = Seeded(77);
            for (int i = 0; i < d.Length; i++)
            {
                double t = (double)i / rate;
                double e = Env(t, 0.0, 0.012, len, 0.4) * Math.Exp(-t * 3.2);
                d[i] = (float)(d[i] * e);
                // the valve's tick at the start
                if (t < 0.006) d[i] += (float)((r() * 2 - 1) * 0.9 * (1 - t / 0.006));
            }
            Level(d, 0.55);
            return d;
        }

        /// <summary>The parking brake set as a truck parks: a long hiss that swells and dies, with a soft thump (1.3 s).</summary>
        public static float[] ParkBrake(int rate)
        {
            double len = 1.3;
            var hiss = Band(rate, len, 900, 8000, 4141, 2);
            var d = new float[hiss.Length];
            for (int i = 0; i < d.Length; i++)
            {
                double t = (double)i / rate;
                double e = Env(t, 0.02, 0.08, len, 0.6) * (0.7 + 0.3 * Math.Exp(-t * 2));
                double thump = t < 0.12 ? Math.Sin(2 * Math.PI * 70 * t) * Math.Exp(-t * 35) * 0.8 : 0;
                d[i] = (float)(hiss[i] * e + thump);
            }
            Level(d, 0.55);
            return d;
        }

        /// <summary>A forklift's electric horn: two toots, a buzzy diaphragm note near 420 Hz (0.42 s).</summary>
        public static float[] ForkliftHorn(int rate)
        {
            double len = 0.42;
            int n = (int)(rate * len);
            var d = new float[n];
            double lp = 0, k = Lp(2600, rate);
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double e = Env(t, 0.0, 0.006, 0.14, 0.012) + Env(t, 0.22, 0.006, 0.38, 0.02);
                if (e <= 0) { lp += (0 - lp) * k; d[i] = (float)lp; continue; }
                // a square-ish wave with its second partial a touch off, softly clipped, then rounded
                double f = 418;
                double x = Math.Sign(Math.Sin(2 * Math.PI * f * t)) * 0.6 + Math.Sin(2 * Math.PI * f * 2.01 * t) * 0.35 + Math.Sin(2 * Math.PI * f * 3 * t) * 0.2;
                x = Math.Tanh(1.6 * x);
                lp += (x * e - lp) * k;
                d[i] = (float)lp;
            }
            Level(d, 0.5);
            return d;
        }

        /// <summary>A dock leveller: the pump's whine as the deck lifts (about a second), then the lip's clank onto the trailer's floor (1.6 s).</summary>
        public static float[] Leveller(int rate)
        {
            double len = 1.6;
            int n = (int)(rate * len);
            var d = new float[n];
            var noise = Band(rate, len, 200, 3000, 5151, 1);
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                // the motor and pump: a hum at 100 Hz and its harmonics, a whine rising a little as it works
                double run = Env(t, 0, 0.12, 1.05, 0.15);
                double w = 2 * Math.PI * t;
                double motor = Math.Sin(w * 100) * 0.5 + Math.Sin(w * 200) * 0.3 + Math.Sin(w * 300) * 0.12;
                double whine = Math.Sin(w * (760 + 60 * t)) * 0.12;
                double pump = (motor + whine + noise[i] * 0.25) * run;
                // the clank: a few inharmonic partials of steel, struck at 1.08 s, dying fast
                double c = t - 1.08;
                double clank = c >= 0 ? (Math.Sin(2 * Math.PI * 233 * c) * 0.6 + Math.Sin(2 * Math.PI * 587 * c) * 0.45 + Math.Sin(2 * Math.PI * 1193 * c) * 0.3 + noise[i] * 1.2 * Math.Exp(-c * 60)) * Math.Exp(-c * 9) : 0;
                d[i] = (float)(pump * 0.55 + clank);
            }
            Level(d, 0.55);
            return d;
        }

        /// <summary>A wheel chock set against a tyre: a dull knock of rubber on rubber and the ground (0.18 s).</summary>
        public static float[] Chock(int rate)
        {
            double len = 0.18;
            var noise = Band(rate, len, 150, 1500, 6161, 1);
            var d = new float[noise.Length];
            for (int i = 0; i < d.Length; i++)
            {
                double t = (double)i / rate;
                d[i] = (float)((Math.Sin(2 * Math.PI * 110 * t) * 0.8 + noise[i] * 0.8) * Math.Exp(-t * 28));
            }
            Level(d, 0.5);
            return d;
        }

        /// <summary>
        /// The hall's room tone, a loop of `seconds`: the air handling's rumble (deep filtered noise) and hum (whole cycles of
        /// 50 Hz and its harmonics in the loop), a wash of air, and a few faint far knocks of work with a long hall's tail.
        /// The loop's ends are cross-faded so it joins without a click.
        /// </summary>
        public static float[] HallTone(int rate, double seconds)
        {
            int n = (int)(rate * seconds);
            var rumble = Band(rate, seconds + 0.5, 25, 180, 7171, 2);
            var air = Band(rate, seconds + 0.5, 300, 2400, 8181, 1);
            var d = new float[n + rate / 2];
            double hum = Math.Floor(50 * seconds + 0.5) / seconds;
            for (int i = 0; i < d.Length; i++)
            {
                double t = (double)i / rate;
                double v = i < rumble.Length ? rumble[i] * 1.6 : 0;
                if (i < air.Length) v += air[i] * 0.25;
                d[i] = (float)(v + Math.Sin(2 * Math.PI * hum * t) * 0.05 + Math.Sin(2 * Math.PI * hum * 2 * t) * 0.025);
            }
            // far knocks: a pallet set down, a cage's door, a beam hit, each with a long soft tail
            var r = Seeded(9191);
            double[] at = { 0.9, 3.4, 5.8 };
            foreach (double a in at)
            {
                double f0 = 90 + r() * 140, f1 = f0 * (2.3 + r() * 0.8);
                double amp = 0.18 + r() * 0.12;
                int i0 = (int)(a * rate);
                for (int j = 0; j < rate * 1.2 && i0 + j < d.Length; j++)
                {
                    double t = (double)j / rate;
                    double v = (Math.Sin(2 * Math.PI * f0 * t) + 0.5 * Math.Sin(2 * Math.PI * f1 * t)) * Math.Exp(-t * 7) * 0.6 + (r() * 2 - 1) * Math.Exp(-t * 3.5) * 0.25;
                    d[i0 + j] += (float)(v * amp);
                }
            }
            // join: the half second after the loop fades into its start
            int fade = rate / 2;
            var o = new float[n];
            Array.Copy(d, o, n);
            for (int i = 0; i < fade && i < n; i++)
            {
                double k = (double)i / fade;
                o[i] = (float)(o[i] * Math.Sqrt(k) + d[n + i] * Math.Sqrt(1 - k));
            }
            Level(o, 0.5);
            return o;
        }
    }
}
