using System;
using static WareFlow.Game.LifeSynth;

namespace WareFlow.Game
{
    /// <summary>
    /// Real-world pass 7's sounds, made by the game itself as LifeSynth and WorldSynth5 make theirs: rendered once into mono
    /// samples at the output rate from tones and seeded noise, so they sound the same every time; nothing of anyone
    /// else's is in them.
    ///
    /// - A reefer's fridge unit running (a loop): the small diesel's thudding idle, the compressor's whine and the
    ///   condenser fans' rush with their blade beat.
    /// - Barn doors opening (the cam handle and locking bar thrown, the hinges' creak, the door slapping back against the
    ///   side and the catch dropping over it) and shutting (the swing, the slam, the bar driven home).
    /// - A ship's horn far off in fog: one long low blast, softened by the distance, its echoes coming back off the water.
    /// - An airliner passing high over: a slow rising and falling roar, brighter as it comes and duller as it goes.
    /// </summary>
    public static class WorldSynth7
    {
        /// <summary>A loop `n` samples long from `d` (n plus a crossfade's worth), its tail faded into its head so it runs round without a seam.</summary>
        static float[] Join(float[] d, int n, int fade)
        {
            var o = new float[n];
            Array.Copy(d, o, n);
            for (int i = 0; i < fade && n + i < d.Length; i++)
            {
                double k = (double)i / fade;
                o[i] = (float)(o[i] * k + d[n + i] * (1 - k));
            }
            return o;
        }

        /// <summary>A transport refrigeration unit at work, a loop of `seconds`: diesel idle, compressor and fans.</summary>
        public static float[] FridgeUnit(int rate, double seconds)
        {
            int n = (int)(rate * seconds);
            int m = n + rate / 2;
            var fan = Band(rate, m / (double)rate + 0.01, 140, 1000, 27171, 4);
            var clatter = Band(rate, m / (double)rate + 0.01, 500, 1800, 27373, 4);
            var d = new float[m];
            // whole cycles in the loop: the engine's firing (a small two-cylinder at about 1,500 rpm), the compressor and the fans' blade beat
            double fire = Math.Floor(25 * seconds + 0.5) / seconds;
            double whine = Math.Floor(352 * seconds + 0.5) / seconds;
            double blade = Math.Floor(62 * seconds + 0.5) / seconds;
            double sway = Math.Max(1, Math.Floor(0.5 * seconds + 0.5)) / seconds;
            for (int i = 0; i < m; i++)
            {
                double t = (double)i / rate;
                double ph = (t * fire) % 1;
                // each firing a soft thud with its harmonics, the valve gear's clatter on top
                double thud = Math.Exp(-ph * 9) * (Math.Sin(2 * Math.PI * fire * t) * 0.5 + Math.Sin(2 * Math.PI * fire * 2 * t) * 0.35 + Math.Sin(2 * Math.PI * fire * 3 * t) * 0.2);
                double v = thud * 0.9 + clatter[i] * 0.1 * Math.Exp(-ph * 14);
                v += Math.Sin(2 * Math.PI * whine * t) * 0.025 * (0.8 + 0.2 * Math.Sin(2 * Math.PI * sway * t));
                v += fan[i] * 0.7 * (0.82 + 0.18 * Math.Sin(2 * Math.PI * blade * t));
                d[i] = (float)v;
            }
            var o = Join(d, n, rate / 2);
            Level(o, 0.5);
            return o;
        }

        /// <summary>A short metallic clank at `at` seconds: a strike and a few inharmonic partials ringing off.</summary>
        static void Clank(float[] d, int rate, double at, double f0, double amp, double decay, float[] noise)
        {
            for (int i = (int)(at * rate); i < d.Length; i++)
            {
                double t = (double)i / rate - at;
                if (t > 0.6) break;
                double hit = noise[i] * Math.Exp(-t * 120);
                double ring = (Math.Sin(2 * Math.PI * f0 * t) * 0.5 + Math.Sin(2 * Math.PI * f0 * 2.43 * t) * 0.3 + Math.Sin(2 * Math.PI * f0 * 4.1 * t) * 0.18) * Math.Exp(-t * decay);
                d[i] += (float)((hit * 0.35 + ring) * amp);
            }
        }

        /// <summary>A hollow thud: a big door or panel meeting another, its low body and a short rattle.</summary>
        static void Thud(float[] d, int rate, double at, double amp, float[] noise)
        {
            for (int i = (int)(at * rate); i < d.Length; i++)
            {
                double t = (double)i / rate - at;
                if (t > 0.7) break;
                double body = (Math.Sin(2 * Math.PI * 88 * t) * 0.7 + Math.Sin(2 * Math.PI * 236 * t) * 0.35) * Math.Exp(-t * 16);
                double rattle = noise[i] * Math.Exp(-t * 35) * 0.45;
                d[i] += (float)((body + rattle) * amp);
            }
        }

        /// <summary>A hinge's creak from `from` to `to` seconds: a dry squeal stuttering as the hinge sticks and slips.</summary>
        static void Creak(float[] d, int rate, double from, double to, double amp, uint seed)
        {
            var r = Seeded(seed);
            double ph = 0, slip = 0;
            for (int i = (int)(from * rate); i < (int)(to * rate) && i < d.Length; i++)
            {
                double t = (double)i / rate - from, u = t / (to - from);
                double f = 640 + 260 * Math.Sin(Math.PI * u) + 40 * (r() - 0.5);
                ph += 2 * Math.PI * f / rate;
                slip += 2 * Math.PI * (34 + 10 * Math.Sin(7 * u)) / rate;
                double stick = Math.Max(0, Math.Sin(slip));
                double e = Math.Sin(Math.PI * u);
                d[i] += (float)((Math.Sin(ph) * 0.6 + Math.Sin(ph * 2.01) * 0.25) * stick * stick * e * amp);
            }
        }

        /// <summary>A driver opening barn doors: the bar thrown, the creak of the swing, the door back against the side and its catch (1.7 s).</summary>
        public static float[] DoorsOpen(int rate)
        {
            double len = 1.7;
            var d = new float[(int)(rate * len)];
            var noise = Band(rate, len, 300, 2800, 31313, 3);
            var low = Band(rate, len, 60, 900, 31414, 2);
            Clank(d, rate, 0.02, 520, 0.8, 22, noise);
            Clank(d, rate, 0.14, 610, 0.5, 26, noise);
            Creak(d, rate, 0.25, 1.15, 0.22, 3131);
            Thud(d, rate, 1.2, 0.9, low);
            Clank(d, rate, 1.32, 1450, 0.35, 30, noise);
            Level(d, 0.5);
            return d;
        }

        /// <summary>A driver shutting barn doors: the swing's creak, the slam, the locking bar driven home (1.4 s).</summary>
        public static float[] DoorsShut(int rate)
        {
            double len = 1.4;
            var d = new float[(int)(rate * len)];
            var noise = Band(rate, len, 300, 2800, 32323, 3);
            var low = Band(rate, len, 60, 900, 32424, 2);
            Creak(d, rate, 0.02, 0.62, 0.18, 3232);
            Thud(d, rate, 0.66, 1.1, low);
            Clank(d, rate, 0.7, 480, 0.6, 18, noise);
            Clank(d, rate, 1.0, 560, 0.75, 24, noise);
            Level(d, 0.5);
            return d;
        }

        /// <summary>
        /// A ship's horn far off in fog (6 s): one low blast near 100 Hz swelling up and dying away, its upper harmonics
        /// taken off by the distance, and its echoes coming back off the water a beat later and fainter.
        /// </summary>
        public static float[] ShipHorn(int rate)
        {
            double len = 6.0;
            int n = (int)(rate * len);
            var dry = new float[n];
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double e = Env(t, 0.0, 0.35, 3.2, 0.7);
                double f = 104 * (1 + 0.004 * Math.Sin(2 * Math.PI * 4.6 * t));
                ph += 2 * Math.PI * f / rate;
                double v = 0;
                for (int h = 1; h <= 7; h++) v += Math.Sin(ph * h) / h * (h <= 3 ? 1 : 0.5);
                dry[i] = (float)(v * e);
            }
            // the distance: a gentle low-pass, then the echoes
            var o = new float[n];
            double y = 0, k = Lp(520, rate);
            for (int i = 0; i < n; i++)
            {
                y += (dry[i] - y) * k;
                o[i] = (float)y;
            }
            var w = (float[])o.Clone();
            foreach (var (delay, g) in new[] { (0.43, 0.34), (0.97, 0.2), (1.62, 0.11) })
            {
                int off = (int)(delay * rate);
                for (int i = off; i < n; i++) w[i] += (float)(o[i - off] * g);
            }
            Level(w, 0.5);
            return w;
        }

        /// <summary>An airliner high over the site (24 s): a deep roar swelling and fading, brighter on its way in and duller going away.</summary>
        public static float[] Airliner(int rate)
        {
            double len = 24;
            int n = (int)(rate * len);
            var low = Band(rate, len, 40, 320, 33333, 4);
            var mid = Band(rate, len, 250, 1000, 33434, 4);
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate, u = t / len;
                // nearest at 45 % of the way through; the whine of the engines ahead of it, the rumble behind
                double near = Math.Exp(-Math.Pow((u - 0.45) / 0.22, 2));
                double ahead = Math.Exp(-Math.Pow((u - 0.36) / 0.16, 2));
                double fade = Math.Min(1, Math.Min(t / 2.0, (len - t) / 2.5));
                d[i] = (float)((low[i] * 1.3 * near + mid[i] * 0.45 * ahead) * fade);
            }
            Level(d, 0.5);
            return d;
        }
    }
}
