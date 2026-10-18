"""Build WareFlow's sound samples from freely licensed recordings.

Every sample in public/audio is made from published sound files: recordings,
plus two interface sounds from Kenney (see SOURCES below; the script also
writes public/audio/CREDITS.md and src/game/audio/credits.ts from it). Each
source is fetched from its public Git repository at a pinned commit, sparse
and shallow so only the files used are downloaded, into a cache
(.cache/audio-sources, or $WF_AUDIO_CACHE). The recordings are then trimmed,
filtered, looped and levelled, and encoded as mono 96 kbit/s MP3s with ffmpeg.
Set $WF_AUDIO_WAV to a folder to also keep the levelled WAVs.

Loops are cut where the recording best matches itself one loop later,
cross-faded across the seam, and resampled by a fraction of a percent to the
exact length the game expects (LOOP_SECONDS in src/game/audio/samples.ts).
FFT resampling treats the cut as one period, so the loop stays seamless.
Filters on loops run in their steady state for the same reason.

One-shots are levelled to a loudness target each, so the set keeps a fixed
balance (UI clicks quiet, warnings noticeable, loops soft); the game applies
its own volume on top.

Usage: python3 scripts/build-audio.py [out_dir]    (needs git, ffmpeg, numpy, scipy)
"""
import os
import shutil
import subprocess
import sys
import tempfile
from dataclasses import dataclass

import numpy as np
from scipy import signal
from scipy.io import wavfile

SR = 44100
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'public', 'audio')
CACHE = os.environ.get('WF_AUDIO_CACHE', os.path.join(ROOT, '.cache', 'audio-sources'))
CREDITS_TS = os.path.join(ROOT, 'src', 'game', 'audio', 'credits.ts')


# ---------------------------------------------------------------------------
# Sources: where every recording comes from, and its licence


@dataclass(frozen=True)
class Repo:
    url: str
    commit: str
    name: str


@dataclass(frozen=True)
class Source:
    repo: str
    path: str
    title: str
    author: str
    link: str
    license: str
    via: str = ''


REPOS: dict[str, Repo] = {
    'altsfx': Repo('https://github.com/ALEX11BR/AltSFX', '415c375e46ec17682d12b0a61f618769d9ae66ea', 'AltSFX, a sound set for OpenTTD by ALEXbr'),
    'cc-sounds': Repo('https://github.com/Fris0uman/CDDA-Soundpacks', '02b65460a808624b500013d4b9aa71dccd968817', 'CC-Sounds, a sound pack for Cataclysm: DDA'),
    'adafruit': Repo('https://github.com/adafruit/Adafruit-Sound-Samples', '7675c60a47c025ab62f77b699d6460d22bb963b1', "Adafruit's sound samples"),
    'kenney-ui': Repo('https://github.com/Calinou/kenney-interface-sounds', '4596a49eaf5a533948d49a47467f606bcdea70ff', "Kenney's Interface Sounds, packaged by Calinou"),
}

SOURCES: dict[str, Source] = {
    'truck': Source(
        'altsfx', 'src/wav/25.wav', 'Truck engine', 'Joseph Sardin (BigSoundBank)',
        'https://bigsoundbank.com/detail-1145-truck-engine.html', 'CC0 1.0',
        'Edited by ALEXbr for AltSFX; that file is listed as CC0 too.'),
    'fans': Source(
        'altsfx', 'src/wav/03.wav', 'Industrial/Factory Fans', 'IanStarGem',
        'https://freesound.org/people/IanStarGem/sounds/269594/', 'CC0 1.0',
        'Edited by ALEXbr for AltSFX; that file is listed as CC0 too.'),
    'aircon': Source(
        'altsfx', 'src/wav/11.wav', 'AMBLM air conditioner rumble loop', 'LudwigMueller',
        'https://freesound.org/people/LudwigMueller/sounds/202517/', 'CC0 1.0',
        'Edited by ALEXbr for AltSFX; that file is listed as CC0 too.'),
    'outdoors': Source(
        'cc-sounds', 'sound/CC-Sounds/environment/weather/weather_cloudy/weather_cloudy_autumn.ogg',
        'Outdoor ambience, cloudy autumn day (Freesound #128940)', 'Apostolinkyyti',
        'https://freesound.org/people/Apostolinkyyti/sounds/128940/', 'CC0 1.0',
        'Cut for CC-Sounds, whose collection is licensed CC BY-SA 4.0.'),
    'beeper': Source(
        'cc-sounds', 'sound/CC-Sounds/vehicle/rear_beeper/rear_beeper.ogg',
        'Reversing beeper (Freesound #459993)', 'florianreichelt',
        'https://freesound.org/people/florianreichelt/sounds/459993/', 'CC0 1.0',
        'Cut for CC-Sounds, whose collection is licensed CC BY-SA 4.0.'),
    'pallet': Source(
        'adafruit', 'sounds of adafruit/Warehouse/pallet.wav', 'Warehouse: pallet', 'Adafruit Industries',
        'https://github.com/adafruit/Adafruit-Sound-Samples', 'CC0 1.0',
        'Recorded in the Adafruit warehouse ("sounds of adafruit").'),
    'till': Source(
        'adafruit', 'sonic-pi/perc_till.wav', 'Cash register (Sonic Pi sample perc_till)', 'Zott820',
        'https://freesound.org/people/Zott820/sounds/209578/', 'CC0 1.0',
        "Trimmed for Sonic Pi's sample set (CC0)."),
    'bell': Source(
        'adafruit', 'sonic-pi/perc_bell.wav', 'Bell (Sonic Pi sample perc_bell)', 'AlaskaRobotics',
        'https://freesound.org/people/AlaskaRobotics/sounds/221515/', 'CC0 1.0',
        "Trimmed for Sonic Pi's sample set (CC0)."),
    'click': Source(
        'kenney-ui', 'addons/kenney_interface_sounds/click_005.wav', 'Interface Sounds: click_005', 'Kenney',
        'https://kenney.nl/assets/interface-sounds', 'CC0 1.0'),
    'error': Source(
        'kenney-ui', 'addons/kenney_interface_sounds/error_006.wav', 'Interface Sounds: error_006', 'Kenney',
        'https://kenney.nl/assets/interface-sounds', 'CC0 1.0'),
    # foley (October 2026): a roll-up door, a mast lifting, a scanner and its printer, a pallet on a rack, a motor failing
    'drawerRoll': Source(
        'adafruit', 'sounds of adafruit/drawer_roll.wav', 'A drawer rolling (sounds of adafruit: drawer_roll)', 'Adafruit Industries',
        'https://github.com/adafruit/Adafruit-Sound-Samples', 'CC0 1.0',
        'Recorded at Adafruit ("sounds of adafruit").'),
    'elevator': Source(
        'adafruit', 'sounds of adafruit/elevator.wav', 'A lift motor (sounds of adafruit: elevator)', 'Adafruit Industries',
        'https://github.com/adafruit/Adafruit-Sound-Samples', 'CC0 1.0',
        'Recorded at Adafruit ("sounds of adafruit").'),
    'wireDeck': Source(
        'adafruit', 'sounds of adafruit/Warehouse/wire_deck_1.wav', 'Warehouse: wire deck', 'Adafruit Industries',
        'https://github.com/adafruit/Adafruit-Sound-Samples', 'CC0 1.0',
        'Recorded in the Adafruit warehouse ("sounds of adafruit").'),
    'labelPrint': Source(
        'adafruit', 'sounds of adafruit/Shipping/label_print.wav', 'Shipping: label print', 'Adafruit Industries',
        'https://github.com/adafruit/Adafruit-Sound-Samples', 'CC0 1.0',
        'Recorded in the Adafruit shipping department ("sounds of adafruit").'),
    'blip': Source(
        'kenney-ui', 'addons/kenney_interface_sounds/confirmation_001.wav', 'Interface Sounds: confirmation_001', 'Kenney',
        'https://kenney.nl/assets/interface-sounds', 'CC0 1.0'),
    'stall': Source(
        'altsfx', 'src/wav/15.wav', 'Car breaks down', 'm1a2t3z4',
        'https://freesound.org/people/m1a2t3z4/sounds/112212/', 'CC0 1.0',
        'Edited by ALEXbr for AltSFX; that file is listed as CC0 too.'),
}

# Loop lengths in seconds; must match LOOP_SECONDS in src/game/audio/samples.ts.
LOOP = {'engine': 1.375, 'forklift': 1.6, 'ambience': 12.0}


# ---------------------------------------------------------------------------
# Fetching and decoding


def fetch(repo_id: str) -> str:
    """Shallow, sparse checkout of the files this script uses from one repository (cached)."""
    repo = REPOS[repo_id]
    paths = sorted({s.path for s in SOURCES.values() if s.repo == repo_id})
    d = os.path.join(CACHE, f'{repo_id}-{repo.commit[:12]}')
    if all(os.path.isfile(os.path.join(d, p)) for p in paths):
        return d
    shutil.rmtree(d, ignore_errors=True)
    os.makedirs(d)

    def git(*args: str) -> None:
        subprocess.run(['git', '-C', d, *args], check=True, stdout=subprocess.DEVNULL)

    git('init', '-q')
    git('remote', 'add', 'origin', repo.url)
    git('config', 'core.sparseCheckout', 'true')
    with open(os.path.join(d, '.git', 'info', 'sparse-checkout'), 'w', encoding='utf8') as f:
        f.write(''.join(f'/{p}\n' for p in paths))
    print(f'fetching {len(paths)} file(s) from {repo.url} @ {repo.commit[:12]}', file=sys.stderr)
    git('fetch', '-q', '--depth', '1', '--filter=blob:none', 'origin', repo.commit)
    git('checkout', '-q', 'FETCH_HEAD')
    missing = [p for p in paths if not os.path.isfile(os.path.join(d, p))]
    if missing:
        raise SystemExit(f'{repo.url} @ {repo.commit}: missing {missing}')
    return d


_decoded: dict[str, np.ndarray] = {}


def load(source_id: str) -> np.ndarray:
    """A source recording as mono float64 at 44.1 kHz (channels averaged)."""
    if source_id not in _decoded:
        s = SOURCES[source_id]
        path = os.path.join(fetch(s.repo), s.path)
        raw = subprocess.run(['ffmpeg', '-v', 'error', '-i', path, '-ac', '1', '-ar', str(SR), '-f', 'f32le', '-'], check=True, capture_output=True).stdout
        _decoded[source_id] = np.frombuffer(raw, dtype='<f4').astype(np.float64)
    return _decoded[source_id].copy()


# ---------------------------------------------------------------------------
# Helpers


def n_of(seconds: float) -> int:
    return int(round(SR * seconds))


def cut(x: np.ndarray, start: float, dur: float | None = None) -> np.ndarray:
    a = n_of(start)
    return x[a:] if dur is None else x[a:a + n_of(dur)]


def fade(x: np.ndarray, fin: float = 0.003, fout: float = 0.02) -> np.ndarray:
    x = x.copy()
    n_in, n_out = n_of(fin), n_of(fout)
    if n_in:
        x[:n_in] *= np.linspace(0, 1, n_in)
    if n_out:
        x[-n_out:] *= np.linspace(1, 0, n_out) ** 2
    return x


def butter(kind: str, hz, order: int = 2):
    hz = np.atleast_1d(hz) / (SR / 2)
    return signal.butter(order, hz if len(hz) > 1 else hz[0], kind, output='sos')


def filt(x: np.ndarray, kind: str, hz, order: int = 2) -> np.ndarray:
    """Zero-phase filter for one-shots."""
    return signal.sosfiltfilt(butter(kind, hz, order), x)


def circular(fn, x: np.ndarray) -> np.ndarray:
    """Run a causal filter over a periodic signal in its steady state (three periods, keep the middle)."""
    n = len(x)
    return fn(np.concatenate([x, x, x]))[n:2 * n]


def cfilt(x: np.ndarray, kind: str, hz, order: int = 2) -> np.ndarray:
    """Filter for loops: steady state, so the loop stays seamless."""
    sos = butter(kind, hz, order)
    return circular(lambda y: signal.sosfilt(sos, y), x)


def shelf(x: np.ndarray, hz: float, gain_db: float, periodic: bool = False) -> np.ndarray:
    """Low shelf (gain_db at low frequencies, 0 dB above hz)."""
    low = (cfilt(x, 'lowpass', hz) if periodic else filt(x, 'lowpass', hz))
    return x + (10 ** (gain_db / 20) - 1) * low


def _corr(a: np.ndarray, b: np.ndarray) -> float:
    return float(np.dot(a, b) / (np.linalg.norm(a) * np.linalg.norm(b) + 1e-12))


def make_loop(x: np.ndarray, length: float, start: float = 0.0, search: float = 0.02, xfade: float = 0.3, band: tuple[float, float] | None = None) -> np.ndarray:
    """A seamless loop of exactly `length` seconds cut from recording x at `start`.

    The period L is the lag within ±search of `length` where the recording
    best matches itself over the cross-fade window (the waveform, or only the
    frequency `band` that matters most, such as an engine's low rumble). The
    head of the loop is cross-faded with what follows the cut, and the L
    samples are resampled to exactly length*SR as one period.
    """
    n, a, xf, s = n_of(length), n_of(start), n_of(xfade), n_of(search)
    if a + n + s + xf > len(x):
        raise ValueError('recording too short for this loop')
    probe = x if band is None else filt(x, 'bandpass', list(band))
    head = probe[a:a + xf]
    best_c, best_l = -2.0, n
    for lag in range(n - s, n + s + 1):
        c = _corr(head, probe[a + lag:a + lag + xf])
        if c > best_c:
            best_c, best_l = c, lag
    wave_c = _corr(x[a:a + xf], x[a + best_l:a + best_l + xf])
    y = x[a:a + best_l].copy()
    t = (np.arange(xf) + 0.5) / xf
    if wave_c > 0.5:  # correlated: plain linear cross-fade keeps the level
        w_in, w_out = t, 1 - t
    else:  # unrelated material: equal power
        w_in, w_out = np.sin(np.pi / 2 * t), np.cos(np.pi / 2 * t)
    y[:xf] = x[a:a + xf] * w_in + x[a + best_l:a + best_l + xf] * w_out
    print(f'  loop at {start:.2f}s: period {best_l / SR:.4f}s (match {best_c:.2f}{f" in {band[0]:g}-{band[1]:g} Hz" if band else ""}, waveform {wave_c:.2f}), resampled {100 * (n / best_l - 1):+.2f}%', file=sys.stderr)
    return signal.resample(y, n)


def pitch(x: np.ndarray, ratio: float) -> np.ndarray:
    """Play faster (ratio > 1, higher and shorter) or slower."""
    return signal.resample_poly(x, 1000, int(round(1000 * ratio)))


def place(dst: np.ndarray, src: np.ndarray, at: float, gain: float = 1.0) -> None:
    i = n_of(at)
    end = min(len(dst), i + len(src))
    dst[i:end] += gain * src[:end - i]


def rms(x: np.ndarray) -> float:
    return float(np.sqrt(np.mean(x ** 2)))


def steady(x: np.ndarray, window: float = 0.25) -> np.ndarray:
    """Even out slow level changes (an editor's fade, a drift) while keeping faster detail such as engine firing."""
    sos = signal.butter(2, 1 / window, 'low', fs=SR, output='sos')
    env = np.sqrt(np.maximum(signal.sosfiltfilt(sos, x ** 2), 1e-12))
    return x * np.clip(np.median(env) / env, 0.25, 4.0)


def onset(x: np.ndarray, threshold_db: float = -24) -> float:
    """First time (s) the 5 ms envelope comes within threshold_db of its peak."""
    return onsets(x, threshold_db)[0]


def onsets(x: np.ndarray, threshold_db: float = -20, min_gap: float = 0.08) -> list[float]:
    """Times (s) where the 5 ms envelope rises through threshold_db below the peak."""
    env = np.sqrt(np.convolve(x ** 2, np.ones(n_of(0.005)) / n_of(0.005), mode='same'))
    thr = env.max() * 10 ** (threshold_db / 20)
    above = np.concatenate([[False], env > thr])
    rises = np.flatnonzero(above[1:] & ~above[:-1])
    out: list[float] = []
    for r in rises:
        if not out or r / SR - out[-1] >= min_gap:
            out.append(r / SR)
    return out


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
# The game's sounds


@dataclass
class Sound:
    build: object
    target: float
    measure: object
    sources: list[str]
    what: str
    edits: str
    license: str = 'CC0 1.0'


def bell(ratio: float, dur: float) -> np.ndarray:
    """One strike of the bell, played at `ratio` times its pitch (about 1310 Hz) and cut to `dur` seconds."""
    x = load('bell')
    x = cut(x, max(0.0, onset(x) - 0.002), dur * ratio + 0.05)
    x = filt(x, 'highpass', 300)  # the recording carries some low hum
    return fade(pitch(x, ratio)[:n_of(dur)], 0.001, dur * 0.55)


def engine_idle() -> np.ndarray:
    """A diesel truck idling at about 590 rpm (firing at 29.4 Hz), between the start and the editor's fade-out."""
    x = cut(load('truck'), 0.9, 1.75)
    x = steady(filt(x, 'highpass', 25), 0.3)  # undo the fade-out that begins at 2 s
    return make_loop(x, LOOP['engine'], start=0.1, search=0.02, xfade=0.22, band=(25, 150))


def forklift_motor() -> np.ndarray:
    """An electric whirr for the forklifts: factory fans, raised in pitch so they read as a small fast motor."""
    x = cut(load('fans'), 0.5, 3.3)
    x = filt(pitch(x, 1.5), 'bandpass', [180, 7000])
    return make_loop(steady(x, 0.4), LOOP['forklift'], start=0.05, search=0.02, xfade=0.2)


def yard_ambience() -> np.ndarray:
    """A grey day outdoors (distant traffic, air) with the warehouse's air handling under it."""
    bed = make_loop(cut(load('outdoors'), 0.5, 20.0), LOOP['ambience'], start=0.2, search=0.05, xfade=1.5)
    bed = cfilt(cfilt(bed, 'highpass', 30), 'lowpass', 7000, 4)
    plant = make_loop(cut(load('aircon'), 0.2, 3.7), LOOP['ambience'] / 4, start=0.1, search=0.03, xfade=0.4)
    plant = cfilt(np.tile(plant, 4), 'lowpass', 2500)
    return bed / rms(bed) + 0.22 * plant / rms(plant)


def reverse_beep() -> np.ndarray:
    """Three beeps of a reversing alarm (1055 Hz), at its usual one-per-second cadence."""
    x = load('beeper')
    beep = fade(cut(x, 0.03, 0.42), 0.008, 0.025)
    out = np.zeros(n_of(2.25))
    for k in range(3):
        place(out, beep, k * 0.9)
    return filt(out, 'highpass', 200)


def load_clunk() -> np.ndarray:
    """A pallet set down on the warehouse floor."""
    x = load('pallet')
    x = cut(x, max(0.0, onset(x) - 0.004), 0.34)
    x = shelf(filt(x, 'highpass', 45), 220, 4)
    return fade(x, 0.002, 0.24)


def cash() -> np.ndarray:
    """A cash register: the drawer mechanism and its bell."""
    x = load('till')
    x = cut(x, max(0.0, onset(x) - 0.004), 1.4)
    return fade(filt(x, 'highpass', 90), 0.002, 0.6)


def chime() -> np.ndarray:
    """Two bell strikes a fifth apart (880 and 1319 Hz)."""
    out = np.zeros(n_of(1.35))
    place(out, bell(880 / 1310, 1.2), 0.0)
    place(out, bell(1318.5 / 1310, 1.2), 0.11, 0.8)
    return fade(out, 0.0, 0.1)


def success() -> np.ndarray:
    """Three rising bell strikes (659, 880, 1175 Hz)."""
    out = np.zeros(n_of(1.3))
    for i, f in enumerate((659.3, 880.0, 1174.7)):
        place(out, bell(f / 1310, 1.0), i * 0.095, 0.95 - 0.1 * i)
    return fade(out, 0.0, 0.1)


def click() -> np.ndarray:
    x = fade(filt(load('click'), 'highpass', 150), 0.0005, 0.01)
    return np.concatenate([x, np.zeros(n_of(0.06))])  # a little silence so the file decodes cleanly everywhere


def warning() -> np.ndarray:
    return fade(filt(load('error'), 'highpass', 60), 0.001, 0.03)


def dock_door() -> np.ndarray:
    """A roll-up dock door starting to move: a drawer's rollers slowed to the size of a door, with a thump as it starts."""
    x = load('drawerRoll')
    x = cut(x, max(0.0, onset(x) - 0.01), 1.3)
    x = pitch(x, 0.58)  # slower and deeper: a big steel curtain, not a drawer
    x = shelf(filt(x, 'highpass', 50), 180, 5)
    return fade(x[:n_of(1.9)], 0.004, 0.5)


def fork_lift() -> np.ndarray:
    """A forklift's hydraulics as the mast rises: the lift motor's run-up, band-limited to a whine."""
    x = load('elevator')
    x = cut(x, 0.55, 1.0)
    x = filt(pitch(x, 1.25), 'bandpass', [160, 5000])
    return fade(steady(x, 0.3), 0.03, 0.3)


def scan() -> np.ndarray:
    """A sorter's scanner reading a label (a quick blip, twice) and the label printer running off the new one."""
    blip = fade(filt(load('blip'), 'highpass', 400), 0.001, 0.06)[:n_of(0.14)]
    printer = load('labelPrint')
    printer = fade(cut(printer, max(0.0, onset(printer) - 0.01), 0.9), 0.005, 0.25)
    out = np.zeros(n_of(1.25))
    place(out, blip, 0.0, 0.9)
    place(out, blip, 0.1, 0.75)
    place(out, filt(printer, 'highpass', 150), 0.28, 0.8)
    return out


def rack_clunk() -> np.ndarray:
    """A pallet landing on a rack's wire deck: the strike and the deck's ring."""
    x = load('wireDeck')
    x = cut(x, max(0.0, onset(x) - 0.004), 0.6)
    x = filt(x, 'highpass', 60)
    return fade(x, 0.002, 0.3)


def breakdown() -> np.ndarray:
    """A forklift's motor failing: an engine sputtering and dying, slowed a little so it reads as a bigger machine."""
    x = load('stall')
    x = cut(x, max(0.0, onset(x) - 0.01), 1.15)
    x = filt(pitch(x, 0.85), 'lowpass', 5000)
    return fade(x, 0.004, 0.35)


# name: what it is made from, its loudness target (LUFS) and how that is measured
SOUNDS: dict[str, Sound] = {
    'click': Sound(click, -24, short_term_max, ['click'], 'Selecting something in the world.', 'High-passed at 150 Hz.'),
    'chime': Sound(chime, -17, short_term_max, ['bell'], 'Good news.', 'Two strikes of a recorded bell, re-pitched to 880 and 1319 Hz.'),
    'success': Sound(success, -16, short_term_max, ['bell'], 'Upgrades, level-ups, finished deliveries.', 'Three strikes of the same bell, re-pitched to 659, 880 and 1175 Hz.'),
    'warning': Sound(warning, -13, short_term_max, ['error'], 'Warnings and refused orders.', 'High-passed at 60 Hz.'),
    'cash': Sound(cash, -17, short_term_max, ['till'], 'Money in.', 'Trimmed to 1.4 s with a fade.'),
    'load-clunk': Sound(load_clunk, -15, short_term_max, ['pallet'], 'A pallet picked up or set down, a truck reaching the dock.', 'Trimmed to 0.34 s, a little more low end.'),
    'reverse-beep': Sound(
        reverse_beep, -18, short_term_max, ['beeper'], 'A truck starting to reverse onto a dock.',
        'One recorded beep repeated three times, 0.9 s apart.', 'CC BY-SA 4.0'),
    'dock-door': Sound(dock_door, -17, short_term_max, ['drawerRoll'], 'A dock door starting to open or close.', 'Slowed to 0.58 times its speed, a little more low end, trimmed to 1.9 s.'),
    'fork-lift': Sound(fork_lift, -21, short_term_max, ['elevator'], 'A forklift lifting its mast.', 'One second of the motor run-up, raised 1.25 times in pitch, band-limited to 160 Hz to 5 kHz.'),
    'scan': Sound(scan, -18, short_term_max, ['blip', 'labelPrint'], 'A sorter scanning a pallet and printing its label.', 'Two blips 0.1 s apart, then 0.9 s of the printer.'),
    'rack-clunk': Sound(rack_clunk, -15, short_term_max, ['wireDeck'], 'A pallet landing on a rack.', 'Trimmed to 0.6 s with a fade.'),
    'breakdown': Sound(breakdown, -15, short_term_max, ['stall'], 'A forklift breaking down.', 'Slowed to 0.85 times its speed, low-passed at 5 kHz, trimmed to 1.15 s.'),
    'engine-idle': Sound(
        engine_idle, -22, loop_loudness, ['truck'], 'Loop: trucks idling or manoeuvring near the view.',
        f'The idle after the engine starts, levelled and cut into a seamless {LOOP["engine"]} s loop.'),
    'forklift-motor': Sound(
        forklift_motor, -25, loop_loudness, ['fans'], 'Loop: forklifts driving near the view.',
        f'Raised 1.5 times in pitch, band-limited to 180 Hz to 7 kHz and cut into a seamless {LOOP["forklift"]} s loop.'),
    'yard-ambience': Sound(
        yard_ambience, -22, loop_loudness, ['outdoors', 'aircon'], 'Loop: the yard in the background.',
        f'A seamless {LOOP["ambience"]} s loop of the outdoor recording with the air conditioner rumble about 13 dB below it.',
        'CC BY-SA 4.0'),
}


# ---------------------------------------------------------------------------
# Credits


def credit_lines() -> list[str]:
    lines = [
        '# Sound credits',
        '',
        'Every sound in this folder is made from published, freely licensed sound',
        'files: the click and the warning tone are from Kenney\'s Interface Sounds,',
        'everything else is a recording. `scripts/build-audio.py` downloads the',
        'originals from the repositories below at the commits listed and makes these',
        'files from them. Each file is shared under the licence in its heading.',
        '',
    ]
    for name, snd in SOUNDS.items():
        lines.append(f'## {name}.mp3 ({snd.license})')
        lines.append('')
        lines.append(f'{snd.what} {snd.edits}')
        lines.append('')
        for sid in snd.sources:
            s = SOURCES[sid]
            r = REPOS[s.repo]
            via = f' {s.via}' if s.via else ''
            lines.append(f'- "{s.title}" by {s.author}, {s.license}: {s.link}.{via}')
            lines.append(f'  Taken from {r.name}: {r.url}/blob/{r.commit}/{s.path.replace(" ", "%20")}')
        lines.append('')
    lines.append('Licences: CC0 1.0 https://creativecommons.org/publicdomain/zero/1.0/ ·')
    lines.append('CC BY-SA 4.0 https://creativecommons.org/licenses/by-sa/4.0/')
    lines.append('')
    return lines


def write_credits_ts() -> None:
    rows = []
    for name, snd in SOUNDS.items():
        srcs = ', '.join(
            '{ title: %s, author: %s, license: %s, link: %s }' % tuple(_js(v) for v in (s.title, s.author, s.license, s.link))
            for s in (SOURCES[sid] for sid in snd.sources)
        )
        rows.append(f'  {{ file: {_js(name)}, license: {_js(snd.license)}, sources: [{srcs}] }},')
    body = '\n'.join(rows)
    text = (
        '/**\n'
        ' * Where every sound sample comes from and its licence. Generated by\n'
        ' * scripts/build-audio.py (public/audio/CREDITS.md has the edits); do not edit.\n'
        ' */\n'
        'export interface SoundSource {\n'
        '  title: string;\n'
        '  author: string;\n'
        '  license: string;\n'
        '  link: string;\n'
        '}\n'
        '\n'
        'export interface SoundCredit {\n'
        '  /** Sample file name without extension. */\n'
        '  file: string;\n'
        '  /** Licence of the sample file itself. */\n'
        '  license: string;\n'
        '  sources: readonly SoundSource[];\n'
        '}\n'
        '\n'
        f'export const SOUND_CREDITS: readonly SoundCredit[] = [\n{body}\n];\n'
    )
    with open(CREDITS_TS, 'w', encoding='utf8') as f:
        f.write(text)


def _js(v: str) -> str:
    return "'" + v.replace('\\', '\\\\').replace("'", "\\'") + "'"


# ---------------------------------------------------------------------------


def main() -> None:
    os.makedirs(OUT, exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        for name, snd in SOUNDS.items():
            print(name, file=sys.stderr)
            x = snd.build()
            x = level(x, snd.target, snd.measure).astype(np.float32)
            wav = os.path.join(tmp, f'{name}.wav')
            wavfile.write(wav, SR, (np.clip(x, -1, 1) * 32767).astype(np.int16))
            if os.environ.get('WF_AUDIO_WAV'):  # keep the levelled WAVs for inspection
                os.makedirs(os.environ['WF_AUDIO_WAV'], exist_ok=True)
                shutil.copy(wav, os.environ['WF_AUDIO_WAV'])
            mp3 = os.path.join(OUT, f'{name}.mp3')
            subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-i', wav, '-map_metadata', '-1', '-fflags', '+bitexact', '-ac', '1', '-ar', str(SR), '-codec:a', 'libmp3lame', '-b:a', '96k', mp3], check=True)
            print(f'{name}.mp3  {len(x) / SR:.3f}s  {snd.measure(x.astype(np.float64)):.1f} LUFS  peak {20 * np.log10(np.max(np.abs(x))):.1f} dBFS  {os.path.getsize(mp3) // 1024} KB')
    with open(os.path.join(OUT, 'CREDITS.md'), 'w', encoding='utf8') as f:
        f.write('\n'.join(credit_lines()))
    write_credits_ts()


if __name__ == '__main__':
    main()
