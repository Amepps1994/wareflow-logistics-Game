"""Build the Unity game's "site life" sound samples (realism pass, November 2026).

The day's birds, the yard at night and a truck's cab door, made the same way as the
rest of the sound set (scripts/build-audio.py, whose fetching, looping and levelling
this script reuses): each recording is fetched from its public Git repository at a
pinned commit, cut, filtered, looped or trimmed, levelled, and encoded as a mono
96 kbit/s MP3. The files go to the Unity project's Resources/Audio, and their
credits replace the block between the "life sounds" markers in its CREDITS.md.

The site's other new sounds (reversing alarms, air brakes, the forklift horn, the
dock leveller, the hall's room tone) are made by the game itself (Game/LifeSynth.cs)
and need no file.

Usage: python3 scripts/build-audio-life.py [out_dir]    (needs git, ffmpeg, numpy, scipy)
"""
import importlib.util
import os
import subprocess
import sys
import tempfile

import numpy as np
from scipy.io import wavfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
_spec = importlib.util.spec_from_file_location('build_audio', os.path.join(ROOT, 'scripts', 'build-audio.py'))
ba = importlib.util.module_from_spec(_spec)
sys.argv = sys.argv[:1] + sys.argv[1:]
_spec.loader.exec_module(ba)

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'unity', 'WareFlow', 'Assets', 'WareFlow', 'Resources', 'Audio')
SR = ba.SR

# the recordings, from the same CC-Sounds commit the yard ambience and the reversing beep come from
ba.SOURCES.update({
    'springDay': ba.Source(
        'cc-sounds', 'sound/CC-Sounds/environment/weather/weather_sunny/weather_sunny_spring.ogg',
        'Sunny spring day, birdsong (Freesound #574108)', 'Modding',
        'https://freesound.org/people/Modding/sounds/574108/', 'CC0 1.0',
        'Cut for CC-Sounds, whose collection is licensed CC BY-SA 4.0.'),
    'cloudyNight': ba.Source(
        'cc-sounds', 'sound/CC-Sounds/environment/weather/night/cloudy_night.ogg',
        'Cloudy night outdoors (Freesound #259987)', 'beambot',
        'https://freesound.org/people/beambot/sounds/259987/', 'CC0 1.0',
        'Cut for CC-Sounds, whose collection is licensed CC BY-SA 4.0.'),
    'carDoor': ba.Source(
        'cc-sounds', 'sound/CC-Sounds/vehicle_close/door/close_car_door.ogg',
        'Closing a car door (Freesound #208695)', 'monotraum',
        'https://freesound.org/people/monotraum/sounds/208695/', 'CC0 1.0',
        'Cut for CC-Sounds, whose collection is licensed CC BY-SA 4.0.'),
})

# loop lengths in seconds; must match LOOP_SECONDS in Sim/Audio/Samples.cs
LOOP = {'birds': 16.0, 'night': 15.0}


def birds_day() -> np.ndarray:
    """Songbirds on a sunny spring morning, without the recording's low rumble (the yard's bed carries that)."""
    x = ba.load('springDay')
    y = ba.make_loop(ba.cut(x, 0.5, 19.0), LOOP['birds'], start=0.2, search=0.05, xfade=1.5)
    return ba.cfilt(ba.cfilt(y, 'highpass', 1400, 4), 'lowpass', 9500, 2)


def night_ambience() -> np.ndarray:
    """A still, overcast night outdoors: distant traffic and air, high-passed of its wind rumble."""
    x = ba.load('cloudyNight')
    y = ba.make_loop(ba.cut(x, 0.3, 18.0), LOOP['night'], start=0.2, search=0.05, xfade=1.5)
    return ba.cfilt(ba.cfilt(y, 'highpass', 45), 'lowpass', 6500, 2)


def cab_door() -> np.ndarray:
    """A truck's cab door shutting: a car door slowed to a heavier, deeper slam."""
    x = ba.load('carDoor')
    x = ba.cut(x, max(0.0, ba.onset(x) - 0.01), 0.5)
    x = ba.shelf(ba.pitch(x, 0.8), 260, 3.5)
    return ba.fade(ba.filt(x, 'highpass', 50), 0.002, 0.18)


SOUNDS = {
    'birds-day': ba.Sound(
        birds_day, -31, ba.loop_loudness, ['springDay'], 'Loop: birdsong round the site by day, heard outdoors.',
        f'High-passed at 1.4 kHz, low-passed at 9.5 kHz and cut into a seamless {LOOP["birds"]:g} s loop.', 'CC BY-SA 4.0'),
    'night-ambience': ba.Sound(
        night_ambience, -27, ba.loop_loudness, ['cloudyNight'], 'Loop: the yard at night, in place of the day\'s bed.',
        f'Band-limited to 45 Hz to 6.5 kHz and cut into a seamless {LOOP["night"]:g} s loop.', 'CC BY-SA 4.0'),
    'cab-door': ba.Sound(
        cab_door, -16, ba.short_term_max, ['carDoor'], 'A driver shutting their cab door at a loading bay.',
        'Slowed to 0.8 times its speed, 3.5 dB more below 260 Hz, trimmed to 0.6 s.', 'CC BY-SA 4.0'),
}

BEGIN, END = '<!-- life sounds: made by scripts/build-audio-life.py -->', '<!-- end of life sounds -->'


def credit_block() -> str:
    lines = [BEGIN, '']
    for name, snd in SOUNDS.items():
        lines.append(f'## {name}.mp3 ({snd.license})')
        lines.append('')
        lines.append(f'{snd.what} {snd.edits}')
        lines.append('')
        for sid in snd.sources:
            s = ba.SOURCES[sid]
            r = ba.REPOS[s.repo]
            via = f' {s.via}' if s.via else ''
            lines.append(f'- "{s.title}" by {s.author}, {s.license}: {s.link}.{via}')
            lines.append(f'  Taken from {r.name}: {r.url}/blob/{r.commit}/{s.path.replace(" ", "%20")}')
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
        # before the closing notes on the sounds the game makes itself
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
