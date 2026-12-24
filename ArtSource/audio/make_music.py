"""Makes the game's music (T72) from CC0 tracks on OpenGameArt; docs/ASSETS.md names each one's page and author.

Run from the repo root:  python ArtSource/audio/make_music.py [--src DIR]
Each source file is downloaded into DIR (default Build/MusicSource, outside git) unless it is already there. Then, track
by track: the silence before and after is cut (not from a track its author made to loop), the ending is folded onto the
start so that the track loops with neither a gap nor a click, the level is set to -18 LUFS (true peak at most -1 dBTP),
and it is written as Ogg Vorbis to ElementGuardians/Assets/_Project/Resources/Audio/Music/<track>.ogg (Audio.TrackOf).
Every file written is decoded again and checked: its length, its level and, for a loop, its seam. Deterministic.
Requires ffmpeg on PATH and numpy. Unity encodes the files again on import (Scripts/Editor/AudioImport.cs).
"""
import argparse
import os
import re
import subprocess
import sys
import urllib.parse
import urllib.request

import numpy as np

RATE = 44100
TARGET, CEILING = -18.0, -1.0   # integrated loudness, LUFS; true peak, dBTP
QUALITY = 5                     # libvorbis -q, about 160 kbit/s
WINDOW = int(0.05 * RATE)       # silence is measured in 50 ms windows
SILENCE = -55.0                 # dB under the loudest window: silence
DECLICK = int(0.01 * RATE)      # where an ending is folded onto it, the start fades in over 10 ms
OUT = os.path.join("ElementGuardians", "Assets", "_Project", "Resources", "Audio", "Music")
PAGE, FILES = "https://opengameart.org/content/", "https://opengameart.org/sites/default/files/"

# track: (OpenGameArt page, its file, cut the silence before and after?, its end). The end: the seconds of the ending
# folded onto the start (0: its author made it loop, it stays as it is), or None: a piece with an ending, played once
# (Audio.Loops). The menu's loop jumps at its seam (a click): folding 10 ms smooths it.
TRACKS = {
    "menu": ("medieval-the-old-tower-inn", "Loop_The_Old_Tower_Inn.wav", False, 0.01),
    "highland": ("the-field-of-dreams", "the_field_of_dreams.mp3", True, 3.0),   # its last chord rings for ~3 s
    "forest": ("dark-forest-theme", "GameMusic_ForestTheme_24_0.mp3", True, 1.0),   # its last second falls away
    "desert": ("desert-theme", "caravan.ogg.ogg", True, 1.5),   # a drone that fades in over 1.5 s
    "tundra": ("snowfall", "Snowfall%20%28Looped%20ver.%29_0.ogg", False, 0),
    "volcano": ("cave-theme", "cave%20themeb4.ogg", True, 8.0),   # fades in over ~10 s, out over ~8 s
    "boss": ("boss-battle-music", "Juhani%20Junkala%20-%20Epic%20Boss%20Battle%20%5BSeamlessly%20Looping%5D.wav", False, 0),
    "victory": ("medieval-victory-theme", "victory.wav", True, None),
    "defeat": ("medieval-defeat-theme", "defeat.wav", True, None),
}


def fetch(src, file):
    path = os.path.join(src, urllib.parse.unquote(file))
    if not os.path.exists(path):
        request = urllib.request.Request(FILES + file, headers={"User-Agent": "asset-fetch/1.0"})
        data = urllib.request.urlopen(request, timeout=300).read()
        with open(path, "wb") as f:
            f.write(data)
    return path


def decode(path):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", path, "-f", "f32le", "-ac", "2", "-ar", str(RATE), "-"],
                         capture_output=True, check=True).stdout
    return np.frombuffer(raw, dtype="<f4").reshape(-1, 2).astype(np.float64)


def pcm(x):
    return x.astype("<f4").tobytes()


def levels(x):
    """The level of each 50 ms window, dB."""
    m = len(x) // WINDOW
    rms = np.sqrt((x[: m * WINDOW] ** 2).mean(axis=1).reshape(m, WINDOW).mean(axis=1))
    return 20 * np.log10(np.maximum(rms, 1e-9))


def cut(x):
    """Without the silence before and after; one window of it stays on either side."""
    e = levels(x)
    sound = np.nonzero(e > e.max() + SILENCE)[0]
    return x[max(0, (sound[0] - 1) * WINDOW): min(len(x), (sound[-1] + 2) * WINDOW)]


def fold(x, seconds):
    """The last `seconds` laid over the start, fading out, and the start fading in over 10 ms. Played in a loop, the
    end runs on into the start: no gap, no jump."""
    f = int(round(seconds * RATE))
    k = min(f, DECLICK)
    fade_in = np.ones(f)
    fade_in[:k] = np.sin(0.5 * np.pi * np.arange(k) / k)
    fade_out = np.cos(0.5 * np.pi * np.arange(f) / f)
    y = x[: len(x) - f].copy()
    y[:f] = x[:f] * fade_in[:, None] + x[len(x) - f:] * fade_out[:, None]
    return y


def fade_out(x):
    """A piece played once ends at zero: its last window fades out."""
    y = x.copy()
    y[-WINDOW:] *= np.cos(0.5 * np.pi * np.arange(WINDOW) / WINDOW)[:, None]
    return y


def loudness(x):
    """Integrated loudness (LUFS) and true peak (dBTP), as ffmpeg's EBU R128 meter measures them."""
    log = subprocess.run(["ffmpeg", "-hide_banner", "-nostats", "-f", "f32le", "-ar", str(RATE), "-ac", "2", "-i", "-",
                          "-af", "ebur128=peak=true", "-f", "null", "-"], input=pcm(x), capture_output=True, check=True)
    summary = log.stderr.decode("utf-8", "replace").rsplit("Summary:", 1)[1]
    lufs = float(re.search(r"I:\s+(-?[\d.]+|-inf) LUFS", summary).group(1))
    peak = float(re.search(r"Peak:\s+(-?[\d.]+|-inf) dBFS", summary).group(1))
    return lufs, peak


def encode(x, path, page):
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(RATE), "-ac", "2", "-i", "-",
                    "-c:a", "libvorbis", "-q:a", str(QUALITY), "-fflags", "+bitexact", "-flags:a", "+bitexact",
                    "-metadata", f"comment={PAGE}{page} (CC0 1.0)", path], input=pcm(x), check=True)


def check(path, y, loops):
    """The file as Unity will read it: the length it was given, the level, and a loop's seam no rougher than the
    track's own steps from sample to sample, with sound on both sides of it."""
    z = decode(path)
    assert len(z) == len(y), f"{path}: {len(z)} samples, {len(y)} written"
    lufs, peak = loudness(z)
    assert abs(lufs - TARGET) <= 0.5 or peak >= CEILING - 0.5, f"{path}: {lufs:.1f} LUFS at {peak:.1f} dBTP"
    assert peak <= CEILING + 0.7, f"{path}: true peak {peak:.1f} dBTP"
    if loops:
        steps = np.abs(np.diff(z, axis=0)).mean(axis=1)
        seam = np.abs(z[-1] - z[0]).mean()
        assert seam <= np.percentile(steps, 99.9), f"{path}: the seam jumps {seam:.4f}"
        e = levels(z)
        assert min(e[0], e[-1]) > e.max() + SILENCE, f"{path}: silence at the seam"
    return lufs, peak


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--src", default=os.path.join("Build", "MusicSource"), help="where the downloaded source files are kept")
    src = ap.parse_args().src
    os.makedirs(src, exist_ok=True)
    os.makedirs(OUT, exist_ok=True)
    print(f"{'track':10}{'source s':>10}{'track s':>9}{'gain dB':>9}{'LUFS':>7}{'dBTP':>7}{'KB':>7}")
    for track, (page, file, cuts, end) in TRACKS.items():
        x = decode(fetch(src, file))
        y = cut(x) if cuts else x
        y = fade_out(y) if end is None else fold(y, end) if end > 0 else y
        lufs, peak = loudness(y)
        gain = min(TARGET - lufs, CEILING - peak)   # the level asked for, unless the peaks would go over the ceiling
        y = y * 10 ** (gain / 20)
        path = os.path.join(OUT, track + ".ogg")
        encode(y, path, page)
        lufs, peak = check(path, y, end is not None)
        print(f"{track:10}{len(x) / RATE:10.2f}{len(y) / RATE:9.2f}{gain:+9.1f}{lufs:7.1f}{peak:7.1f}{os.path.getsize(path) // 1024:7}")


if __name__ == "__main__":
    sys.exit(main())
