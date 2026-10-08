"""Generate WareFlow's sound samples offline (synthesised, then encoded to MP3).

Writes public/audio/*.mp3 in this project (or the folder given as the first
argument). Every sound is built from oscillators, filtered noise and
envelopes; nothing is recorded. To use real recordings instead, replace the
files with your own under the same names.

One-shots are levelled to a loudness target each, so the set has a fixed
balance (UI clicks quiet, warnings noticeable, loops soft); the game applies
its own volume on top. Loops are periodic by construction: every oscillator
and modulator completes a whole number of cycles per loop, noise is shaped in
the frequency domain (which is circular) and filters run in their steady
state, so the end flows into the start without a seam or a cross-fade dip.

Usage: python3 scripts/gen-audio.py [out_dir]    (needs numpy, scipy, ffmpeg)
"""
import os
import subprocess
import sys
import tempfile

import numpy as np
from scipy import signal
from scipy.io import wavfile

SR = 44100
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'public', 'audio')
rng = np.random.default_rng(20481)


def n_of(dur):
    return int(round(SR * dur))


def t_of(dur):
    return np.arange(n_of(dur)) / SR


def env_exp(n, tau, attack=0.004):
    t = np.arange(n) / SR
    a = np.clip(t / attack, 0, 1)
    return a * np.exp(-t / tau)


def lowpass(x, hz, order=4):
    b, a = signal.butter(order, hz / (SR / 2), 'low')
    return signal.lfilter(b, a, x)


def highpass(x, hz, order=2):
    b, a = signal.butter(order, hz / (SR / 2), 'high')
    return signal.lfilter(b, a, x)


def bandpass(x, lo, hi, order=2):
    b, a = signal.butter(order, [lo / (SR / 2), hi / (SR / 2)], 'band')
    return signal.lfilter(b, a, x)


def noise(n):
    return rng.standard_normal(n)


def bell(freq, dur, tau, partials=((1, 1.0), (2.76, 0.32), (5.4, 0.12), (8.93, 0.05))):
    t = t_of(dur)
    out = np.zeros_like(t)
    for ratio, amp in partials:
        out += amp * np.sin(2 * np.pi * freq * ratio * t) * np.exp(-t / (tau / (1 + 0.6 * (ratio - 1))))
    return out * np.clip(t / 0.002, 0, 1)


def place(dst, src, at):
    i = int(at * SR)
    end = min(len(dst), i + len(src))
    dst[i:end] += src[: end - i]


def fade(x, fin=0.003, fout=0.02):
    n_in = int(SR * fin)
    n_out = int(SR * fout)
    x = x.copy()
    if n_in:
        x[:n_in] *= np.linspace(0, 1, n_in)
    if n_out:
        x[-n_out:] *= np.linspace(1, 0, n_out)
    return x


# ---------------------------------------------------------------------------
# Loudness (ITU-R BS.1770 K-weighting) and levelling


def _biquad(kind, fc, q, gain_db=0.0):
    a_ = 10 ** (gain_db / 40)
    w0 = 2 * np.pi * fc / SR
    alpha = np.sin(w0) / (2 * q)
    c = np.cos(w0)
    if kind == 'shelf':
        b = [a_ * ((a_ + 1) + (a_ - 1) * c + 2 * np.sqrt(a_) * alpha), -2 * a_ * ((a_ - 1) + (a_ + 1) * c), a_ * ((a_ + 1) + (a_ - 1) * c - 2 * np.sqrt(a_) * alpha)]
        a = [(a_ + 1) - (a_ - 1) * c + 2 * np.sqrt(a_) * alpha, 2 * ((a_ - 1) - (a_ + 1) * c), (a_ + 1) - (a_ - 1) * c - 2 * np.sqrt(a_) * alpha]
    else:
        b = [(1 + c) / 2, -(1 + c), (1 + c) / 2]
        a = [1 + alpha, -2 * c, 1 - alpha]
    return np.array(b) / a[0], np.array(a) / a[0]


K_SHELF = _biquad('shelf', 1681.974450955533, 0.7071752369554196, 3.999843853973347)
K_HIGHPASS = _biquad('highpass', 38.13547087602444, 0.5003270373238773)


def k_weight(x):
    return signal.lfilter(*K_HIGHPASS, signal.lfilter(*K_SHELF, x))


def lufs(mean_square):
    return -0.691 + 10 * np.log10(max(mean_square, 1e-12))


def short_term_max(x, win=0.1):
    """Loudest 100 ms of a one-shot (LUFS); short sounds are judged by their peak loudness."""
    n = n_of(win)
    y = k_weight(np.concatenate([x, np.zeros(n)])) ** 2
    return lufs(np.max(np.convolve(y, np.ones(n) / n, mode='valid')))


def loop_loudness(x):
    """Mean loudness of a loop (LUFS), measured on its steady state."""
    return lufs(np.mean(circular(k_weight, x) ** 2))


def level(x, target, measure, ceiling=0.89):
    """Scale a sound to a loudness target; the peak stays under the ceiling (-1 dBFS)."""
    y = x * 10 ** ((target - measure(x)) / 20)
    peak = np.max(np.abs(y))
    if peak > ceiling:
        print(f'  peak-limited by {20 * np.log10(peak / ceiling):.1f} dB', file=sys.stderr)
        y *= ceiling / peak
    return y


# ---------------------------------------------------------------------------
# Periodic building blocks for loops


def snap(freq, period):
    """Nearest frequency that completes a whole number of cycles per loop."""
    return max(1, round(freq * period)) / period


def periodic_noise(n, lo=None, hi=None, order=2):
    """Unit-RMS noise band-limited in the frequency domain: exactly periodic over n samples."""
    spec = np.fft.rfft(noise(n))
    f = np.fft.rfftfreq(n, 1 / SR)
    h = np.ones_like(f)
    if hi is not None:
        h /= np.sqrt(1 + (f / hi) ** (2 * order))
    if lo is not None:
        h /= np.sqrt(1 + (lo / np.maximum(f, 1e-6)) ** (2 * order))
    h[0] = 0
    y = np.fft.irfft(spec * h, n)
    return y / (np.std(y) or 1)


def circular(fn, x):
    """Run a causal filter over a periodic signal in its steady state (three periods, keep the middle)."""
    n = len(x)
    return fn(np.concatenate([x, x, x]))[n:2 * n]


def circ_convolve(x, kernel):
    """Periodic signal convolved with a (shorter) impulse response, wrapping around the loop."""
    k = np.zeros(len(x))
    k[: len(kernel)] = kernel
    return np.fft.irfft(np.fft.rfft(x) * np.fft.rfft(k), len(x))


def drift(period, n, parts):
    """Slow periodic modulation: sum of (depth, cycles per loop, phase) sines; integrates to zero."""
    t = np.arange(n) / SR
    return sum(d * np.sin(2 * np.pi * c * t / period + p) for d, c, p in parts)


def phase(freq, period, n, mod=0.0):
    """Oscillator phase (radians) for `freq` snapped to the loop, with relative pitch modulation `mod`."""
    f = snap(freq, period) * (1 + mod)
    return 2 * np.pi * np.cumsum(f * np.ones(n)) / SR


# ---------------------------------------------------------------------------
# One-shots


def click():
    n = int(SR * 0.07)
    x = bandpass(noise(n), 1800, 5200) * env_exp(n, 0.006, 0.0005) * 0.6
    x += np.sin(2 * np.pi * 2350 * t_of(0.07)) * env_exp(n, 0.012, 0.0008) * 0.5
    return fade(x, 0.0005, 0.01)


def chime():
    x = np.zeros(int(SR * 1.3))
    place(x, bell(880, 1.2, 0.5), 0)
    place(x, bell(1318.5, 1.0, 0.45) * 0.8, 0.11)
    return fade(x, 0.001, 0.08)


def success():
    x = np.zeros(int(SR * 1.15))
    for i, f in enumerate((659.3, 880, 1174.7)):
        t = t_of(0.7)
        note = (np.sin(2 * np.pi * f * t) + 0.25 * np.sin(2 * np.pi * f * 4 * t) * np.exp(-t / 0.05)) * env_exp(len(t), 0.22, 0.002)
        place(x, note * (0.9 - 0.1 * i), i * 0.095)
    return fade(x, 0.001, 0.06)


def warning():
    x = np.zeros(int(SR * 0.62))
    for f, at in ((523.3, 0.0), (392.0, 0.22)):
        t = t_of(0.26)
        sq = signal.square(2 * np.pi * f * t) * 0.5 + np.sin(2 * np.pi * f * t) * 0.5
        e = np.clip(t / 0.01, 0, 1) * np.clip((0.26 - t) / 0.05, 0, 1)
        place(x, lowpass(sq * e, 2400), at)
    return fade(x, 0.001, 0.03)


def cash():
    x = np.zeros(int(SR * 0.75))
    place(x, bell(1568, 0.5, 0.18) * 0.8, 0.0)
    place(x, bell(2093, 0.7, 0.3), 0.065)
    n = int(SR * 0.03)
    place(x, highpass(noise(n), 5000) * env_exp(n, 0.006) * 0.25, 0.0)
    return fade(x, 0.0005, 0.05)


def load_clunk():
    dur = 0.42
    t = t_of(dur)
    n = len(t)
    f = 95 * np.exp(-t / 0.08) + 48
    thump = np.sin(2 * np.pi * np.cumsum(f) / SR) * env_exp(n, 0.07, 0.001)
    body = lowpass(noise(n), 420) * env_exp(n, 0.05, 0.0008) * 0.9
    rattle = bandpass(noise(n), 1500, 4200) * env_exp(n, 0.025, 0.0005) * 0.18
    ring = np.sin(2 * np.pi * 612 * t) * env_exp(n, 0.09) * 0.05
    return fade(thump + body + rattle + ring, 0.0005, 0.06)


def reverse_beep():
    x = np.zeros(int(SR * 1.3))
    for k in range(3):
        t = t_of(0.24)
        tone = np.sin(2 * np.pi * 1040 * t) + 0.3 * np.sin(2 * np.pi * 2080 * t) + 0.12 * np.sin(2 * np.pi * 3120 * t)
        e = np.clip(t / 0.006, 0, 1) * np.clip((0.24 - t) / 0.01, 0, 1)
        place(x, np.tanh(tone * 1.6) * e, k * 0.42)
    return fade(x, 0.0005, 0.02)


# ---------------------------------------------------------------------------
# Loops (periodic)


def engine_idle():
    """Diesel idle: firing pulses through body resonances, a lope, knock and rumble."""
    period = 3.0
    n = n_of(period)
    fire = snap(30.0, period)  # ~600 rpm six-cylinder
    cycles = int(round(fire * period))
    wander = drift(period, n, ((0.025, 1, 0.0), (0.01, 3, 1.1)))
    cyc = np.cumsum(fire * (1 + wander)) / SR
    at = np.searchsorted(cyc, np.arange(cycles) + 0.5)
    amp = (0.8 + 0.2 * rng.random(cycles)) * np.where(np.arange(cycles) % 2, 0.72, 1.0)  # uneven pairs: the lope
    pulses = np.zeros(n)
    pulses[at] = amp
    kt = t_of(0.09)
    thump = (np.sin(2 * np.pi * 92 * kt) * np.exp(-kt / 0.02)
             + 0.55 * np.sin(2 * np.pi * 184 * kt + 0.4) * np.exp(-kt / 0.012)
             + 0.3 * np.sin(2 * np.pi * 410 * kt + 1.0) * np.exp(-kt / 0.006)
             + 0.2 * np.sin(2 * np.pi * 690 * kt + 2.0) * np.exp(-kt / 0.004)) * np.clip(kt / 0.0015, 0, 1)
    body = circ_convolve(pulses, thump)
    knock_gate = circ_convolve(pulses * (0.6 + 0.4 * rng.random(n)), np.exp(-t_of(0.03) / 0.0045))
    knock = periodic_noise(n, 700, 2600, 3) * knock_gate * 0.2
    breath = circ_convolve(pulses, np.hanning(n_of(0.03)))
    rumble = periodic_noise(n, 25, 160) * (0.45 + 0.55 * breath / breath.max()) * 0.35
    return circular(lambda y: highpass(y, 28), body + knock + rumble)


def forklift_motor():
    """Electric forklift driving: motor whine, inverter tone, gear hum and tyre noise."""
    period = 3.0
    n = n_of(period)
    speed = drift(period, n, ((0.012, 1, 0.0), (0.005, 2, 1.3)))  # small speed changes, repeat per loop
    whine = (0.1 * np.sin(phase(1840, period, n, speed))
             + 0.045 * np.sin(phase(920, period, n, speed))
             + 0.03 * np.sin(phase(3680, period, n, speed)))
    inverter = 0.012 * np.sin(phase(4000, period, n))
    hum = circular(lambda y: lowpass(y, 700), signal.sawtooth(phase(118, period, n, speed))) * 0.22
    rolling = drift(period, n, ((0.15, 3, 0.4),))
    tyres = periodic_noise(n, 250, 1400) * 0.12 * (1 + rolling)
    hiss = periodic_noise(n, 2500, 7000) * 0.015
    return whine + inverter + hum + tyres + hiss


def ambience():
    """Distant traffic and open air with slow swells; no distinct events, so the loop doesn't stand out."""
    period = 10.0
    n = n_of(period)
    traffic = periodic_noise(n, 35, 240) * (0.75 + drift(period, n, ((0.2, 1, 0.0), (0.08, 3, 0.7))))
    far = periodic_noise(n, 300, 900) * 0.22 * (0.8 + drift(period, n, ((0.2, 2, 2.0),)))
    air = periodic_noise(n, 900, 3500) * 0.12 * (0.65 + drift(period, n, ((0.35, 2, 1.0),)))
    hiss = periodic_noise(n, 3000, 8000) * 0.03
    return traffic + far + air + hiss


# name: (builder, loudness target in LUFS, how it's measured)
SOUNDS = {
    'click': (click, -24, short_term_max),
    'chime': (chime, -17, short_term_max),
    'success': (success, -16, short_term_max),
    'warning': (warning, -13, short_term_max),
    'cash': (cash, -17, short_term_max),
    'load-clunk': (load_clunk, -15, short_term_max),
    'reverse-beep': (reverse_beep, -18, short_term_max),
    'engine-idle': (engine_idle, -22, loop_loudness),
    'forklift-motor': (forklift_motor, -25, loop_loudness),
    'yard-ambience': (ambience, -22, loop_loudness),
}


def main():
    os.makedirs(OUT, exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        for name, (fn, target, measure) in SOUNDS.items():
            x = level(fn(), target, measure).astype(np.float32)
            wav = os.path.join(tmp, f'{name}.wav')
            wavfile.write(wav, SR, (np.clip(x, -1, 1) * 32767).astype(np.int16))
            mp3 = os.path.join(OUT, f'{name}.mp3')
            subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-i', wav, '-map_metadata', '-1', '-fflags', '+bitexact', '-ac', '1', '-ar', '44100', '-codec:a', 'libmp3lame', '-b:a', '96k', mp3], check=True)
            print(f'{name}.mp3  {len(x) / SR:.2f}s  {measure(x.astype(np.float64)):.1f} LUFS  peak {20 * np.log10(np.max(np.abs(x))):.1f} dBFS  {os.path.getsize(mp3) // 1024} KB')


if __name__ == '__main__':
    main()
