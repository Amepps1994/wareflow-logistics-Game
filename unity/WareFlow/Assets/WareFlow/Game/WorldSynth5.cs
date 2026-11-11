using System;
using static WareFlow.Game.LifeSynth;

namespace WareFlow.Game
{
    /// <summary>
    /// World pass 5's working sounds the game makes itself (November 2026), as LifeSynth makes the alarms: rendered once
    /// into mono samples at the output rate, from noise and tones, seeded so they sound the same every time. Nothing of
    /// anyone else's is in them.
    ///
    /// - A forklift crossing a dock leveller: its front wheels, then its back ones, over the steel lip into the trailer
    ///   (two bangs with the plate's ring and rattle).
    /// - A handheld scanner's beep as a checker scans a pallet at the door.
    /// - A lorry pulling away from standing: the parking brake's release, then the diesel working up through its revs.
    /// - A battery charger's hum: the transformer at 100 Hz and its harmonics, the cooling fan's whirr (a loop).
    /// - The wind round the site: a low, gusting rush (a loop; WorldView's wind sets how hard it blows).
    /// - Pigeons going up together: the clatter of a flock's wings.
    /// - The gate barrier's motor as the arm lifts: its whirr and the stop's knock.
    /// </summary>
    public static class WorldSynth5
    {
        /// <summary>A forklift's two axles over a leveller's lip: two steel bangs 0.32 s apart, each ringing and rattling (0.9 s).</summary>
        public static float[] LevellerCross(int rate)
        {
            double len = 0.9;
            int n = (int)(rate * len);
            var d = new float[n];
            var noise = Band(rate, len, 300, 5000, 12121, 1);
            var r = Seeded(1313);
            foreach (double at in new[] { 0.02, 0.34 })
            {
                double f0 = 180 + r() * 30, amp = at < 0.1 ? 1.0 : 0.8;
                for (int i = (int)(at * rate); i < n; i++)
                {
                    double t = (double)i / rate - at;
                    // the strike, the plate's few inharmonic partials, and a short rattle of the lip in its hinge
                    double hit = noise[i] * 1.4 * Math.Exp(-t * 70);
                    double ring = (Math.Sin(2 * Math.PI * f0 * t) * 0.5 + Math.Sin(2 * Math.PI * f0 * 2.76 * t) * 0.35 + Math.Sin(2 * Math.PI * f0 * 5.4 * t) * 0.2) * Math.Exp(-t * 11);
                    double rattle = noise[i] * 0.35 * Math.Exp(-t * 18) * (0.5 + 0.5 * Math.Sign(Math.Sin(2 * Math.PI * 38 * t)));
                    d[i] += (float)((hit + ring + rattle) * amp);
                }
            }
            Level(d, 0.55);
            return d;
        }

        /// <summary>A handheld scanner's beep: a bright tone near 2.7 kHz, 90 ms, its edges softened.</summary>
        public static float[] ScannerBeep(int rate)
        {
            double len = 0.11;
            int n = (int)(rate * len);
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double e = Env(t, 0.003, 0.004, 0.095, 0.01);
                double x = Math.Sin(2 * Math.PI * 2730 * t) * 0.8 + Math.Sin(2 * Math.PI * 5460 * t) * 0.15;
                d[i] = (float)(x * e);
            }
            Level(d, 0.4);
            return d;
        }

        /// <summary>
        /// A lorry pulling away from standing (2.4 s): the parking brake released (a short hiss), then the diesel's note
        /// climbing from idle as the clutch takes up, a little rough at first, and easing as it gets going.
        /// </summary>
        public static float[] PullAway(int rate)
        {
            double len = 2.4;
            int n = (int)(rate * len);
            var d = new float[n];
            var hiss = Band(rate, 0.5, 1800, 9000, 14141, 2);
            var rumble = Band(rate, len, 30, 360, 15151, 4);
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double v = 0;
                if (i < hiss.Length) v += hiss[i] * 0.6 * Env(t, 0, 0.01, 0.42, 0.25);
                // firing rate: idle near 10 Hz (600 rpm, six cylinders: 30 Hz fundamental), up to about 1500 rpm
                double up = Math.Min(1, Math.Max(0, (t - 0.35) / 1.5));
                double fire = 30 + 45 * up * up * (3 - 2 * up) - 6 * Math.Max(0, t - 1.9);
                phase += 2 * Math.PI * fire / rate;
                double load = 0.45 + 0.55 * Math.Sin(Math.PI * Math.Min(1, Math.Max(0, (t - 0.3) / 2.0)));
                double note = (Math.Sin(phase) * 0.6 + Math.Sin(phase * 2) * 0.45 + Math.Sin(phase * 3) * 0.25 + Math.Sin(phase * 4.02) * 0.15) * load;
                // the exhaust's chuff with each firing
                double chuff = rumble[i] * (0.6 + 0.4 * Math.Max(0, Math.Sin(phase * 0.5))) * load;
                v += (note * 0.5 + chuff * 1.6) * Env(t, 0.25, 0.2, len, 0.5);
                d[i] = (float)v;
            }
            Level(d, 0.55);
            return d;
        }

        /// <summary>A battery charger's hum, a loop of `seconds`: whole cycles of 100 Hz and its harmonics, the fan's whirr and a slow beat in it.</summary>
        public static float[] ChargerHum(int rate, double seconds)
        {
            int n = (int)(rate * seconds);
            var fan = Band(rate, seconds + 0.5, 250, 1500, 16161, 3);
            var d = new float[n + rate / 2];
            double hum = Math.Floor(100 * seconds + 0.5) / seconds;
            double beat = Math.Max(1, Math.Floor(1.6 * seconds + 0.5)) / seconds;
            for (int i = 0; i < d.Length; i++)
            {
                double t = (double)i / rate;
                double v = Math.Sin(2 * Math.PI * hum * t) * 0.35 + Math.Sin(2 * Math.PI * hum * 2 * t) * 0.22 + Math.Sin(2 * Math.PI * hum * 3 * t) * 0.1 + Math.Sin(2 * Math.PI * hum * 5 * t) * 0.04;
                if (i < fan.Length) v += fan[i] * 0.9 * (0.85 + 0.15 * Math.Sin(2 * Math.PI * beat * t));
                d[i] = (float)v;
            }
            var o = Join(d, n, rate / 2);
            Level(o, 0.5);
            return o;
        }

        /// <summary>
        /// The wind round the site, a loop of `seconds`: deep rushing noise whose loudness and brightness rise and fall in
        /// uneven gusts (several a loop), with the faint whistle a gust draws from the fence and the cladding's edges.
        /// </summary>
        public static float[] Wind(int rate, double seconds)
        {
            int n = (int)(rate * seconds);
            int m = n + rate / 2;
            var low = Band(rate, m / (double)rate + 0.01, 40, 380, 17171, 4);
            var high = Band(rate, m / (double)rate + 0.01, 500, 2400, 18181, 2);
            var d = new float[m];
            // gusts: a few whole cycles of three slow waves, so the loop's ends agree
            double g1 = 2 / seconds, g2 = 3 / seconds, g3 = 5 / seconds;
            double whistle = 0;
            for (int i = 0; i < m; i++)
            {
                double t = (double)i / rate;
                double gust = 0.55 + 0.25 * Math.Sin(2 * Math.PI * g1 * t) + 0.15 * Math.Sin(2 * Math.PI * g2 * t + 1.3) + 0.1 * Math.Sin(2 * Math.PI * g3 * t + 0.4);
                gust = Math.Max(0.15, gust);
                whistle += 2 * Math.PI * (620 + 140 * gust) / rate;
                double v = low[i] * 1.6 * gust + high[i] * 0.5 * gust * gust + Math.Sin(whistle) * 0.012 * Math.Max(0, gust - 0.7);
                d[i] = (float)v;
            }
            var o = Join(d, n, rate / 2);
            Level(o, 0.5);
            return o;
        }

        /// <summary>A flock of pigeons going up together (1.6 s): many wings clapping and beating, fast at first, thinning out.</summary>
        public static float[] Wings(int rate)
        {
            double len = 1.6;
            int n = (int)(rate * len);
            var d = new float[n];
            var noise = Band(rate, len, 400, 4000, 19191, 2);
            var r = Seeded(2121);
            // a dozen birds, each beating at 8 to 11 a second from its own start, the first beats loudest (the clap)
            for (int b = 0; b < 12; b++)
            {
                double start = r() * 0.25, rateHz = 8 + r() * 3, gain = 0.5 + r() * 0.5;
                for (double at = start; at < len; at += 1 / rateHz)
                {
                    double fade = Math.Exp(-(at - start) * 1.6);
                    int i0 = (int)(at * rate);
                    int w = (int)(0.035 * rate);
                    for (int j = 0; j < w && i0 + j < n; j++)
                    {
                        double t = (double)j / rate;
                        d[i0 + j] += (float)(noise[i0 + j] * gain * fade * Math.Exp(-t * 90) * (at - start < 0.12 ? 1.6 : 1));
                    }
                }
            }
            Level(d, 0.5);
            return d;
        }

        /// <summary>The gate barrier's motor as the arm lifts (1.8 s): a geared whirr rising and settling, then the stop's soft knock.</summary>
        public static float[] BarrierMotor(int rate)
        {
            double len = 1.8;
            int n = (int)(rate * len);
            var d = new float[n];
            var noise = Band(rate, len, 200, 2500, 20202, 1);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double run = Env(t, 0, 0.12, 1.45, 0.15);
                double f = 140 + 60 * Math.Min(1, t / 0.4) - 25 * Math.Max(0, t - 1.1);
                ph += 2 * Math.PI * f / rate;
                double whirr = (Math.Sin(ph) * 0.5 + Math.Sin(ph * 2) * 0.3 + Math.Sin(ph * 7.5) * 0.08 + noise[i] * 0.25) * run;
                double k = t - 1.5;
                double knock = k >= 0 ? (Math.Sin(2 * Math.PI * 95 * k) * 0.8 + noise[i] * 0.5) * Math.Exp(-k * 30) : 0;
                d[i] = (float)(whirr * 0.6 + knock);
            }
            Level(d, 0.45);
            return d;
        }

        /// <summary>A loop of `n` samples from `d` (which runs `fade` past it), its end cross-faded into its start so it joins without a click.</summary>
        static float[] Join(float[] d, int n, int fade)
        {
            var o = new float[n];
            Array.Copy(d, o, n);
            for (int i = 0; i < fade && i < n && n + i < d.Length; i++)
            {
                double k = (double)i / fade;
                o[i] = (float)(o[i] * Math.Sqrt(k) + d[n + i] * Math.Sqrt(1 - k));
            }
            return o;
        }
    }
}
