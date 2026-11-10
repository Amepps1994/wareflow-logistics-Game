"""Build the Unity game's world pass 5 sound samples (November 2026).

Two beds the game had no sound for: the gulls that soar over the site by day (their calls, now and then, from
high up), and the murmur of people talking over their tea in the break area (indistinct through the hall's
noise). The recordings are Joseph Sardin's (with Axeline T. for the second), published on BigSoundBank under
CC0 1.0; each is downloaded from its published file and checked against the SHA-256 below, then cut,
filtered, levelled and encoded as a mono 96 kbit/s MP3 the same way as the rest of the sound set (it reuses
scripts/build-audio.py's helpers). The files go to the Unity project's Resources/Audio, and their credits
replace the block between the "world 5 sounds" markers in its CREDITS.md.

The loops' lengths (LOOP) must match WORLD5_LOOP_SECONDS in Sim/Audio/Samples.cs (AudioTests checks it).

Usage: python3 scripts/build-audio-world5.py [out_dir]    (needs ffmpeg, numpy, scipy)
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
    'gulls': Recording('https://bigsoundbank.com/UPLOAD/ogg/2573.ogg', '356913aa0ffcbaa5860436981b4193aa73c168730f2b1b29c53735d1f60e7073',
                       'Gulls on the Harbor (BigSoundBank #2573)', 'https://bigsoundbank.com/gulls-on-the-harbor-s2573.html'),
    'talk': Recording('https://bigsoundbank.com/UPLOAD/ogg/3542.ogg', '1cbe88a39f25646fa75b129beb75b1013ee295cc199b6794e71892469cf2863f',
                      'Small Restaurant Conversations (BigSoundBank #3542)', 'https://bigsoundbank.com/small-restaurant-conversations-s3542.html',
                      author='Joseph Sardin & Axeline T. (BigSoundBank)'),
}

# loop lengths in seconds; must match WORLD5_LOOP_SECONDS in Sim/Audio/Samples.cs
LOOP = {'gulls': 22.0, 'chatter': 18.0}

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


def gulls() -> np.ndarray:
    """Gulls calling now and then, further off (the harbour's quieter middle, its water and boats filtered out), a seamless loop."""
    x = ba.filt(load('gulls'), 'highpass', 420, 4)
    y = ba.make_loop(ba.cut(x, 53.0, 30.0), LOOP['gulls'], start=0.5, search=0.05, xfade=1.5)
    return ba.cfilt(y, 'lowpass', 7000, 2)


def chatter() -> np.ndarray:
    """A dozen people talking over a meal, indistinct: band-limited as if heard across the hall, a seamless loop."""
    x = load('talk')
    y = ba.make_loop(ba.cut(x, 99.5, 26.0), LOOP['chatter'], start=0.5, search=0.05, xfade=1.5)
    return ba.cfilt(ba.cfilt(y, 'highpass', 160, 2), 'lowpass', 2200, 2)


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
    'gulls': Sound(gulls, -30, ba.loop_loudness, ['gulls'], 'Loop: gulls calling over the site by day.',
                   f'High-passed at 420 Hz and low-passed at 7 kHz (the harbour\'s water and boats taken out), cut from the recording\'s quieter middle into a seamless {LOOP["gulls"]:g} s loop.'),
    'break-chatter': Sound(chatter, -28, ba.loop_loudness, ['talk'], 'Loop: people talking over their tea in the break area, heard indistinctly.',
                           f'Band-limited to 160 Hz to 2.2 kHz (so no word is made out) and cut into a seamless {LOOP["chatter"]:g} s loop.'),
}

BEGIN, END = '<!-- world 5 sounds: made by scripts/build-audio-world5.py -->', '<!-- end of world 5 sounds -->'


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
