using System;
using static WareFlow.Game.LifeSynth;

namespace WareFlow.Game
{
    /// <summary>
    /// Real-world pass 8's sounds, made by the game itself as the earlier passes' are: rendered once into mono samples at
    /// the output rate from tones and seeded noise, so they sound the same every time; nothing of anyone else's is in them.
    ///
    /// - A lorry's diesel starting: the starter motor's whine cranking the engine over against its compression, the
    ///   engine catching with a cough, flaring up and settling to its idle, and the air dryer's purge as the brakes'
    ///   compressor cuts out.
    /// - The engine switched off: the idle running down through a last shudder to silence.
    /// </summary>
    public static class WorldSynth8
    {
        /// <summary>
        /// A diesel's firing at the frequency `f(t)` (Hz) from `from` to `to` seconds into `d`: each firing a soft thud with
        /// its harmonics and a short burst of the band noise `n` (the valve gear and exhaust), at `amp(t)`.
        /// </summary>
        static void Firing(float[] d, int rate, double from, double to, Func<double, double> f, Func<double, double> amp, float[] n)
        {
            double ph = 0;
            for (int i = (int)(from * rate); i < d.Length && i < to * rate; i++)
            {
                double t = (double)i / rate;
                ph += f(t) / rate;
                double p = ph % 1;
                double thud = Math.Exp(-p * 7) * (Math.Sin(2 * Math.PI * ph) * 0.55 + Math.Sin(4 * Math.PI * ph) * 0.35 + Math.Sin(6 * Math.PI * ph) * 0.2);
                d[i] += (float)((thud + n[i] * 0.35 * Math.Exp(-p * 10)) * amp(t));
            }
        }

        /// <summary>A lorry's engine started from cold-ish: cranking (about 1 s), catching, a flare of revs and the idle settling; the air dryer's purge at the end.</summary>
        public static float[] EngineStart(int rate)
        {
            const double len = 3.4;
            int n = (int)(rate * len);
            var d = new float[n];
            var grit = Band(rate, len + 0.01, 300, 2600, 81101, 3);
            var exhaust = Band(rate, len + 0.01, 40, 420, 81203, 3);
            var hiss = Band(rate, len + 0.01, 1800, 7000, 81307, 2);
            // the starter: its motor's whine with the engine's compression strokes slowing and quickening it
            double wph = 0;
            for (int i = 0; i < (int)(1.15 * rate); i++)
            {
                double t = (double)i / rate;
                double comp = 0.55 + 0.45 * Math.Cos(2 * Math.PI * 9.5 * t);
                wph += (150 + 30 * comp + 25 * t) / rate;
                double env = Math.Min(1, t * 12) * Math.Min(1, (1.15 - t) * 10);
                d[i] += (float)((Math.Sin(2 * Math.PI * wph) * 0.18 + Math.Sin(4 * Math.PI * wph) * 0.08 + grit[i] * 0.22) * (0.6 + 0.4 * comp) * env);
                // the engine turning over: a low chuff at each compression
                d[i] += (float)(exhaust[i] * 0.5 * Math.Pow(0.5 + 0.5 * Math.Cos(2 * Math.PI * 9.5 * t), 3) * env);
            }
            // it catches: a cough, a flare to about 1,100 rpm, back to the idle (a six's firing at ~30 Hz) and quieter
            Firing(d, rate, 0.95, len, t => t < 1.05 ? 12 : t < 1.5 ? 12 + (55 - 12) * (t - 1.05) / 0.45 : 30 + 25 * Math.Exp(-(t - 1.5) * 3.2),
                t => Math.Min(1, (t - 0.95) * 18) * (t < 1.6 ? 1.0 : 0.55 + 0.45 * Math.Exp(-(t - 1.6) * 2.5)) * Math.Min(1, (len - t) * 2.5), exhaust);
            // the air dryer's purge
            for (int i = (int)(2.75 * rate); i < n; i++)
            {
                double t = (double)i / rate - 2.75;
                d[i] += (float)(hiss[i] * 0.35 * Math.Exp(-t * 7) * Math.Min(1, t * 60));
            }
            Level(d, 0.6);
            return d;
        }

        /// <summary>A lorry's engine switched off: half a second of idle, then running down through a shudder to silence.</summary>
        public static float[] EngineStop(int rate)
        {
            const double len = 1.8;
            int n = (int)(rate * len);
            var d = new float[n];
            var exhaust = Band(rate, len + 0.01, 40, 420, 82211, 3);
            Firing(d, rate, 0, len, t => t < 0.45 ? 30 : Math.Max(3, 30 * Math.Exp(-(t - 0.45) * 2.6)),
                t => Math.Min(1, t * 20) * (t < 0.45 ? 0.7 : 0.7 * Math.Exp(-(t - 0.45) * 1.9)), exhaust);
            // the last shudder as it stops, the cab rocking on its mounts
            for (int i = (int)(1.15 * rate); i < n; i++)
            {
                double t = (double)i / rate - 1.15;
                d[i] += (float)((Math.Sin(2 * Math.PI * 9 * t) * 0.5 + exhaust[i] * 0.4) * 0.35 * Math.Exp(-t * 6) * Math.Min(1, t * 30));
            }
            Level(d, 0.5);
            return d;
        }
    }
}
