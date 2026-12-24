"""Makes the game's sound effects (T73) from CC0 packs on OpenGameArt; docs/ASSETS.md names each sound's source and author.

Run from the repo root:  python ArtSource/audio/make_sfx.py [--src DIR]
Each pack's zip is downloaded into DIR (default Build/SfxSource, outside git) unless it is already there. Then, sound by
sound (Sfx.Table): the file is read from the zip, mixed to mono, the silence before and after is cut, a long one is cut
short with a fade, its loudest 100 ms are set to -12 dBFS (the peak at most -1 dBFS) so that Sfx.Table's levels alone set
the mix, and it is written as Ogg Vorbis to ElementGuardians/Assets/_Project/Resources/Audio/Sfx/<key>.ogg. Every file
written is decoded again and checked. Deterministic. Requires ffmpeg on PATH and numpy.
"""
import argparse
import os
import subprocess
import sys
import urllib.request
import zipfile

import numpy as np

RATE = 44100
LOUD, CEILING = -12.0, -1.0     # dBFS: the loudest 100 ms (RMS), the peak
QUALITY = 5                     # libvorbis -q
WINDOW = int(0.01 * RATE)       # silence is measured in 10 ms windows
SILENCE = -50.0                 # dB under the loudest window: silence
FADE_IN, FADE_OUT = int(0.002 * RATE), int(0.15 * RATE)   # where a cut falls inside the sound
OUT = os.path.join("ElementGuardians", "Assets", "_Project", "Resources", "Audio", "Sfx")
PAGE, FILES = "https://opengameart.org/content/", "https://opengameart.org/sites/default/files/"

# pack: (OpenGameArt page, its zip)
PACKS = {
    "combat": ("150-combat-sound-effects", "150gameeffectsounds.zip"),   # untamedpixels' gathering; LICENSES.txt names each source
    "rpg80": ("80-cc0-rpg-sfx", "80-CC0-RPG-SFX_0.zip"),               # rubberduck
    "rpgpack": ("rpg-sound-pack", "rpg_sound_pack.zip"),               # artisticdude
    "jingles": ("85-short-music-jingles", "jingleSounds_Kenney.zip"),  # Kenney
}

# key (Sfx.Table): (pack, file in its zip, longest it may last, s). A cast is heard several times a second: it stays short.
SOUNDS = {
    "cast_fire": ("combat", "04_magic_spells/Fire Spell Impact 4_s06.wav", 0.9),
    "cast_water": ("combat", "04_magic_spells/Water Spell Impact 4_s06.wav", 0.9),
    "cast_earth": ("combat", "04_magic_spells/Earth Spell Impact 2_s07.wav", 0.9),
    "cast_air": ("combat", "04_magic_spells/Wind Spell Impact 5_s07.wav", 0.9),
    "clash": ("combat", "03_explosions_destruction/BlastImpact_02_s01.wav", 2.0),
    "dash": ("rpgpack", "RPG Sound Pack/battle/swing.wav", 2.0),
    "hit_enemy": ("combat", "01_combat_melee/impact_punch_medium_000_48kHz_16bit_0.36s_bd322da3_s02.wav", 2.0),
    "hit_player": ("combat", "01_combat_melee/impact_punch_heavy_002_48kHz_16bit_0.46s_565485a1_s02.wav", 2.0),
    "telegraph": ("combat", "04_magic_spells/Retro Charge StereoUP 12_s05.wav", 2.0),
    "boss_attack": ("combat", "03_explosions_destruction/low_frequency_explosion_001_48kHz_16bit_1s_a63b8c61_s04.wav", 2.0),
    "phase": ("rpg80", "creature_roar_03.ogg", 2.0),
    "death": ("rpg80", "creature_die_01.ogg", 2.0),
    "victory": ("jingles", "OGG/jingles_PIZZA/jingles_PIZZA10.ogg", 2.0),   # rises: D E F# G
    "defeat": ("jingles", "OGG/jingles_PIZZA/jingles_PIZZA11.ogg", 2.0),    # falls: G F# E D
    "level_up": ("combat", "04_magic_spells/Healing Spell Impact 10_s08.wav", 2.0),
    "chest": ("rpg80", "item_coins_02.ogg", 2.0),
    "break": ("rpg80", "stones_02.ogg", 2.0),
    "revive": ("combat", "04_magic_spells/Healing Spell Impact 1_s08.wav", 2.0),
    "ui": ("rpgpack", "RPG Sound Pack/interface/interface1.wav", 2.0),
    "buy": ("rpgpack", "RPG Sound Pack/inventory/coin.wav", 2.0),
    "equip": ("rpgpack", "RPG Sound Pack/inventory/armor-light.wav", 2.0),
}


def fetch(src, zip_name):
    path = os.path.join(src, zip_name)
    if not os.path.exists(path):
        request = urllib.request.Request(FILES + zip_name, headers={"User-Agent": "asset-fetch/1.0"})
        data = urllib.request.urlopen(request, timeout=300).read()
        with open(path, "wb") as f:
            f.write(data)
    return path


def decode(data):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", "pipe:0", "-f", "f32le", "-ac", "1", "-ar", str(RATE), "-"],
                         input=data, capture_output=True, check=True).stdout
    return np.frombuffer(raw, dtype="<f4").astype(np.float64)


def levels(x, n):
    """The RMS level of each n-sample window, dB."""
    m = max(1, len(x) // n)
    padded = np.zeros(m * n)
    padded[: min(len(x), m * n)] = x[: m * n]
    return 20 * np.log10(np.maximum(np.sqrt((padded.reshape(m, n) ** 2).mean(axis=1)), 1e-9))


def shape(x, longest):
    """Without the silence before and after (one window of it stays), at most `longest` seconds, fading at either cut."""
    e = levels(x, WINDOW)
    sound = np.nonzero(e > e.max() + SILENCE)[0]
    y = x[max(0, (sound[0] - 1) * WINDOW): min(len(x), (sound[-1] + 2) * WINDOW)].copy()
    if len(y) > longest * RATE:
        y = y[: int(longest * RATE)]
        y[-FADE_OUT:] *= np.cos(0.5 * np.pi * np.arange(FADE_OUT) / FADE_OUT)
    y[:FADE_IN] *= np.sin(0.5 * np.pi * np.arange(FADE_IN) / FADE_IN)
    y[-WINDOW:] *= np.cos(0.5 * np.pi * np.arange(WINDOW) / WINDOW)   # ends at zero
    return y


def loudest(x):
    return levels(x, int(0.1 * RATE)).max() if len(x) >= int(0.1 * RATE) else levels(x, len(x)).max()


def encode(x, path, page):
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(RATE), "-ac", "1", "-i", "-",
                    "-c:a", "libvorbis", "-q:a", str(QUALITY), "-fflags", "+bitexact", "-flags:a", "+bitexact",
                    "-metadata", f"comment={PAGE}{page} (CC0 1.0)", path], input=x.astype("<f4").tobytes(), check=True)


def check(path, y, longest):
    """The file as Unity will read it: the length it was given, no longer than allowed, its level, its peak."""
    with open(path, "rb") as f:
        z = decode(f.read())
    # the length the file declares (what Unity plays): ffmpeg's decoder trims a short mono file's last block unreliably
    n = int(subprocess.run(["ffprobe", "-v", "error", "-show_entries", "stream=duration_ts", "-of", "csv=p=0", path],
                           capture_output=True, check=True, text=True).stdout)
    assert n == len(y), f"{path}: {n} samples, {len(y)} written"
    assert n <= longest * RATE + 1, f"{path}: {n / RATE:.2f} s"
    peak = 20 * np.log10(np.abs(z).max())
    assert peak <= CEILING + 0.5, f"{path}: peak {peak:.1f} dBFS"
    level = loudest(z)
    assert abs(level - LOUD) <= 0.5 or peak >= CEILING - 0.5, f"{path}: loudest 100 ms at {level:.1f} dBFS, peak {peak:.1f}"
    return level, peak


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--src", default=os.path.join("Build", "SfxSource"), help="where the downloaded zips are kept")
    src = ap.parse_args().src
    os.makedirs(src, exist_ok=True)
    os.makedirs(OUT, exist_ok=True)
    zips = {pack: zipfile.ZipFile(fetch(src, zip_name)) for pack, (_, zip_name) in PACKS.items()}
    print(f"{'sound':12}{'source s':>9}{'sound s':>8}{'gain dB':>8}{'loud':>7}{'peak':>7}{'KB':>5}")
    for key, (pack, member, longest) in SOUNDS.items():
        x = decode(zips[pack].read(member))
        y = shape(x, longest)
        gain = min(LOUD - loudest(y), CEILING - 20 * np.log10(np.abs(y).max()))   # unless the peak would go over
        y = y * 10 ** (gain / 20)
        path = os.path.join(OUT, key + ".ogg")
        encode(y, path, PACKS[pack][0])
        level, peak = check(path, y, longest)
        print(f"{key:12}{len(x) / RATE:9.2f}{len(y) / RATE:8.2f}{gain:+8.1f}{level:7.1f}{peak:7.1f}{os.path.getsize(path) // 1024:5}")


if __name__ == "__main__":
    sys.exit(main())
