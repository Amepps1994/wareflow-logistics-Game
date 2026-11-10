"""Build the Unity game's road-traffic sound samples (world pass, November 2026).

Cars and lorries going by on the public road in front of the site, and the distant road's hum (and the
interstate's, louder, on the Regional site). The recordings are Joseph Sardin's, published on BigSoundBank
under CC0 1.0; each is downloaded from its published file and checked against the SHA-256 below, then cut,
filtered, levelled and encoded as a mono 96 kbit/s MP3 the same way as the rest of the sound set (it reuses
scripts/build-audio.py's helpers). The files go to the Unity project's Resources/Audio, and their credits
replace the block between the "traffic sounds" markers in its CREDITS.md.

A pass-by keeps the recording's own approach and recede (its Doppler and the tyres' rise and fall); the game
starts it so that its loudest moment (PEAK, seconds into the file; must match TRAFFIC_PASS_PEAK in
Sim/Audio/Samples.cs) falls as the vehicle passes the view.

Usage: python3 scripts/build-audio-traffic.py [out_dir]    (needs ffmpeg, numpy, scipy)
"""
import hashlib
import importlib.util
import os
import subprocess
import sys
import tempfile
import urllib.request
from dataclasses import dataclass

import numpy as np
from scipy import signal
from scipy.io import wavfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
_spec = importlib.util.spec_from_file_location('build_audio', os.path.join(ROOT, 'scripts', 'build-audio.py'))
ba = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(ba)

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'unity', 'WareFlow', 'Assets', 'WareFlow', 'Resources', 'Audio')
SR = ba.SR
CACHE = os.path.join(ba.CACHE, 'bigsoundbank')


@dataclass
class Recording:
    url: str
    sha256: str
    title: str
    page: str
    author: str = 'Joseph Sardin (BigSoundBank)'
    license: str = 'CC0 1.0'


RECORDINGS = {
    'car3': Recording('https://bigsoundbank.com/UPLOAD/ogg/2987.ogg', '0d6d2fedbefa8aa4d2b0245978b34f711e2f94c2aca5c96eb1f50a5ff073b4f9',
                      'Car passing 50km/h #3 (BigSoundBank #2987)', 'https://bigsoundbank.com/car-passing-50km-h-3-s2987.html'),
    'car12': Recording('https://bigsoundbank.com/UPLOAD/ogg/2996.ogg', 'cc4e298c2ba6d03c3652caa29a97bb99687c10a19cf206ae8ae856060be98808',
                       'Car passing 50km/h #12 (BigSoundBank #2996)', 'https://bigsoundbank.com/car-passing-50km-h-12-s2996.html'),
    'truck1': Recording('https://bigsoundbank.com/UPLOAD/ogg/2999.ogg', '067958b38f91f4fb8d8aa0bd581fc4d03723b34311d23c8edaa619c6750bbdec',
                        'Truck, passage 50km/h #1 (BigSoundBank #2999)', 'https://bigsoundbank.com/truck-passage-50km-h-1-s2999.html'),
    'highway': Recording('https://bigsoundbank.com/UPLOAD/ogg/0122.ogg', 'f5e2a1b654cd99280bd96b6abb2be960b9540132dbc104262ff8a3574aa469a6',
                         'Highway (BigSoundBank #0122)', 'https://bigsoundbank.com/highway-s0122.html'),
}

# seconds into each pass-by where it is loudest; must match TRAFFIC_PASS_PEAK in Sim/Audio/Samples.cs
PEAK = {'car-pass': 3.5, 'car-pass-2': 3.5, 'lorry-pass': 5.0}
# loop lengths in seconds; must match TRAFFIC_LOOP_SECONDS in Sim/Audio/Samples.cs
LOOP = {'road': 12.0}

_decoded: dict[str, np.ndarray] = {}


def fetch(rid: str) -> str:
    """The recording's file in the cache, downloaded once and checked against its SHA-256."""
    r = RECORDINGS[rid]
    os.makedirs(CACHE, exist_ok=True)
    path = os.path.join(CACHE, os.path.basename(r.url))
    def ok() -> bool:
        if not os.path.isfile(path):
            return False
        with open(path, 'rb') as f:
            return hashlib.sha256(f.read()).hexdigest() == r.sha256
    if not ok():
        print(f'downloading {r.url}', file=sys.stderr)
        req = urllib.request.Request(r.url, headers={'User-Agent': 'wareflow-audio-build'})
        with urllib.request.urlopen(req, timeout=60) as resp, open(path, 'wb') as f:
            f.write(resp.read())
        if not ok():
            raise SystemExit(f'{r.url}: SHA-256 does not match {r.sha256}')
    return path


def load(rid: str) -> np.ndarray:
    """A recording as mono float64 at 44.1 kHz (channels averaged)."""
    if rid not in _decoded:
        raw = subprocess.run(['ffmpeg', '-v', 'error', '-i', fetch(rid), '-ac', '1', '-ar', str(SR), '-f', 'f32le', '-'], check=True, capture_output=True).stdout
        _decoded[rid] = np.frombuffer(raw, dtype='<f4').astype(np.float64)
    return _decoded[rid].copy()


def loudest(x: np.ndarray, win: float = 0.3) -> float:
    """When (s) a recording is loudest, its 300 ms energy smoothed: the moment a vehicle passes the microphone."""
    n = ba.n_of(win)
    env = np.convolve(x ** 2, np.ones(n) / n, mode='same')
    return float(np.argmax(env)) / SR


def pass_by(rid: str, pre: float, post: float, highpass: float) -> np.ndarray:
    """A vehicle going by: `pre` seconds of its approach, its pass, `post` of it going away, faded at each end."""
    x = ba.filt(load(rid), 'highpass', highpass)
    t = loudest(x)
    a = max(0.0, t - pre)
    y = ba.cut(x, a, pre + post)
    if t - a < pre:
        y = np.concatenate([np.zeros(ba.n_of(pre - (t - a))), y])
    print(f'  {rid}: loudest at {t:.2f}s', file=sys.stderr)
    return ba.fade(y, 1.2, 1.4)


def car_pass() -> np.ndarray:
    """A car passing at 30 mph: tyres on asphalt and a quiet engine, Doppler and all."""
    return pass_by('car3', PEAK['car-pass'], 3.0, 45)


def car_pass_2() -> np.ndarray:
    """Another car passing, for variety."""
    return pass_by('car12', PEAK['car-pass-2'], 3.0, 45)


def lorry_pass() -> np.ndarray:
    """An artic going by at about 30 mph: the diesel and the tyres, the trailer's rattle as it goes."""
    return pass_by('truck1', PEAK['lorry-pass'], 4.5, 35)


def road_distant() -> np.ndarray:
    """The roads beyond the site: the highway recording, low-passed as if heard from further off, cut into a seamless loop."""
    x = load('highway')
    y = ba.make_loop(ba.cut(x, 4.0, 30.0), LOOP['road'], start=1.0, search=0.05, xfade=2.0)
    return ba.cfilt(ba.cfilt(y, 'highpass', 35), 'lowpass', 3200, 2)


@dataclass
class Sound:
    build: object
    target: float
    measure: object
    sources: list[str]
    what: str
    edits: str
    license: str = 'CC0 1.0'


SOUNDS = {
    'car-pass': Sound(car_pass, -15, ba.short_term_max, ['car3'], 'A car going by on the public road, played as it passes the view.',
                      f'High-passed at 45 Hz, cut to {PEAK["car-pass"]:g} s of its approach and 3 s after it passes, faded at each end.'),
    'car-pass-2': Sound(car_pass_2, -15, ba.short_term_max, ['car12'], 'Another car going by, for variety.',
                        f'High-passed at 45 Hz, cut to {PEAK["car-pass-2"]:g} s of its approach and 3 s after it passes, faded at each end.'),
    'lorry-pass': Sound(lorry_pass, -13, ba.short_term_max, ['truck1'], 'A lorry, van or bus going by on the public road.',
                        f'High-passed at 35 Hz, cut to {PEAK["lorry-pass"]:g} s of its approach and 4.5 s after it passes, faded at each end.'),
    'road-distant': Sound(road_distant, -30, ba.loop_loudness, ['highway'], 'Loop: the roads beyond the site, louder by the interstate on the Regional site.',
                          f'Band-limited to 35 Hz to 3.2 kHz and cut into a seamless {LOOP["road"]:g} s loop.'),
}

BEGIN, END = '<!-- traffic sounds: made by scripts/build-audio-traffic.py -->', '<!-- end of traffic sounds -->'


def credit_block() -> str:
    lines = [BEGIN, '']
    for name, snd in SOUNDS.items():
        lines.append(f'## {name}.mp3 ({snd.license})')
        lines.append('')
        lines.append(f'{snd.what} {snd.edits}')
        lines.append('')
        for rid in snd.sources:
            r = RECORDINGS[rid]
            lines.append(f'- "{r.title}" by {r.author}, {r.license}: {r.page}.')
            lines.append(f'  Downloaded from {r.url} (SHA-256 {r.sha256}).')
        lines.append('')
    lines.append(END)
    return '\n'.join(lines)


def write_credits() -> None:
    path = os.path.join(OUT, 'CREDITS.md')
    text = open(path, encoding='utf8').read()
    block = credit_block()
    if BEGIN in text and END in text:
        a, b = text.index(BEGIN), text.index(END) + len(END)
        text = text[:a] + block + text[b:]
    else:
        at = text.index('## Made by the game')
        text = text[:at] + block + '\n\n' + text[at:]
    with open(path, 'w', encoding='utf8', newline='\n') as f:
        f.write(text)


def main() -> None:
    os.makedirs(OUT, exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        for name, snd in SOUNDS.items():
            print(name, file=sys.stderr)
            x = ba.level(snd.build(), snd.target, snd.measure).astype(np.float32)
            wav = os.path.join(tmp, f'{name}.wav')
            wavfile.write(wav, SR, (np.clip(x, -1, 1) * 32767).astype(np.int16))
            mp3 = os.path.join(OUT, f'{name}.mp3')
            subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-i', wav, '-map_metadata', '-1', '-fflags', '+bitexact', '-ac', '1', '-ar', str(SR), '-codec:a', 'libmp3lame', '-b:a', '96k', mp3], check=True)
            print(f'{name}.mp3  {len(x) / SR:.3f}s  {snd.measure(x.astype(np.float64)):.1f} LUFS  peak {20 * np.log10(np.max(np.abs(x))):.1f} dBFS  {os.path.getsize(mp3) // 1024} KB')
    write_credits()


if __name__ == '__main__':
    main()
