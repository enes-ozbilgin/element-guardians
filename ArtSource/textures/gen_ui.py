"""Generates the UI frames and the project's own icons (T37, SPEC-v3 §7.1), and brings in the CC0 icons.

Run from the repo root:  python ArtSource/textures/gen_ui.py [--preview out.png] [--kenney DIR]
Writes ElementGuardians/Assets/_Project/Art/Ui/Frames/*.png and borders.json (each frame's 9-slice border in pixels,
left, bottom, right, top; read by EG.EditorTools.UiImport): carved stone with a gold edge; T90 adds the parts of the main
menu's and the HUD's carved stone (direction A, chosen in AC-U14; T107 dropped the other's): slot, well, keycap, medallion,
the rune rule, and a disc for the weapons' tier pips.
Writes the icons no CC0 pack had (water, earth, staff, phoenix rune; T90: three kinds of spell and the two mouse buttons)
to Art/Ui/Icons/, white on transparent like the rest.
--kenney DIR: DIR holds Kenney's three CC0 packs as downloaded from OpenGameArt (docs/ASSETS.md) in
game-icons/pack.zip, expansion/pack.zip and board/pack.zip; the icons in KENNEY are copied out of them, renamed, and
fitted to the same 128 px canvas. Deterministic (fixed seeds). Requires Pillow + numpy.
"""
import io
import json
import os
import sys
import zipfile

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

OUT = os.path.join("ElementGuardians", "Assets", "_Project", "Art", "Ui", "Frames")
ICONS = os.path.join("ElementGuardians", "Assets", "_Project", "Art", "Ui", "Icons")
ICON, GLYPH = 128, 104   # every icon: a 128 px canvas, its glyph fitted into a 104 px box

# The CC0 icons (file name in Art/Ui/Icons <- pack, path in the pack's zip). Kenney, CC0 1.0.
G, E, B = "game-icons", "expansion", "board"
KENNEY = {
    "element_fire": (B, "PNG/Double (128px)/fire.png"), "element_air": (E, "PNG/White/2x/cloud.png"),
    "weapon_sword": (B, "PNG/Double (128px)/sword.png"), "weapon_book": (B, "PNG/Double (128px)/book_closed.png"),
    "item_health_potion": (B, "PNG/Double (128px)/flask_full.png"), "item_mana_potion": (B, "PNG/Double (128px)/flask_half.png"),
    "item_gem": (E, "PNG/White/2x/diamond.png"),
    "stat_strength": (E, "PNG/White/2x/fightFist.png"), "stat_magic": (B, "PNG/Double (128px)/exploding.png"),
    "stat_vitality": (B, "PNG/Double (128px)/suit_hearts.png"), "stat_agility": (G, "PNG/White/2x/fastForward.png"),
    "stat_luck": (B, "PNG/Double (128px)/dice.png"),
    "ui_settings": (G, "PNG/White/2x/gear.png"), "ui_close": (G, "PNG/White/2x/cross.png"), "ui_confirm": (G, "PNG/White/2x/checkmark.png"),
    "ui_back": (G, "PNG/White/2x/return.png"), "ui_arrow_left": (G, "PNG/White/2x/arrowLeft.png"), "ui_arrow_right": (G, "PNG/White/2x/arrowRight.png"),
    "ui_arrow_up": (G, "PNG/White/2x/arrowUp.png"), "ui_arrow_down": (G, "PNG/White/2x/arrowDown.png"), "ui_home": (G, "PNG/White/2x/home.png"),
    "ui_exit": (G, "PNG/White/2x/exit.png"), "ui_play": (G, "PNG/White/2x/right.png"), "ui_pause": (G, "PNG/White/2x/pause.png"),
    "ui_sound_on": (G, "PNG/White/2x/audioOn.png"), "ui_sound_off": (G, "PNG/White/2x/audioOff.png"),
    "ui_music_on": (G, "PNG/White/2x/musicOn.png"), "ui_music_off": (G, "PNG/White/2x/musicOff.png"),
    "ui_locked": (G, "PNG/White/2x/locked.png"), "ui_unlocked": (G, "PNG/White/2x/unlocked.png"), "ui_info": (G, "PNG/White/2x/information.png"),
    "ui_warning": (G, "PNG/White/2x/warning.png"), "ui_question": (G, "PNG/White/2x/question.png"), "ui_plus": (G, "PNG/White/2x/plus.png"),
    "ui_minus": (G, "PNG/White/2x/minus.png"), "ui_trophy": (G, "PNG/White/2x/trophy.png"), "ui_star": (G, "PNG/White/2x/star.png"),
    "ui_save": (G, "PNG/White/2x/save.png"), "ui_multiplayer": (G, "PNG/White/2x/multiplayer.png"), "ui_singleplayer": (G, "PNG/White/2x/singleplayer.png"),
    "ui_gamepad": (G, "PNG/White/2x/gamepad.png"), "ui_mouse": (G, "PNG/White/2x/mouse.png"), "ui_keyboard": (E, "PNG/White/2x/keyLarge.png"),
    "ui_target": (G, "PNG/White/2x/target.png"), "ui_menu": (G, "PNG/White/2x/menuList.png"), "ui_fullscreen": (G, "PNG/White/2x/larger.png"),
    "ui_shop": (G, "PNG/White/2x/shoppingBasket.png"), "ui_gold": (E, "PNG/White/2x/coin.png"), "ui_flag": (E, "PNG/White/2x/flag.png"),
    "ui_shield": (B, "PNG/Double (128px)/shield.png"), "ui_death": (B, "PNG/Double (128px)/skull.png"), "ui_boss": (B, "PNG/Double (128px)/crown_a.png"),
    "ui_cooldown": (B, "PNG/Double (128px)/hourglass.png"), "ui_level": (B, "PNG/Double (128px)/structure_gate.png"),
    "ui_party": (B, "PNG/Double (128px)/pawns.png"), "ui_bag": (B, "PNG/Double (128px)/pouch.png"),
}
SS = 4   # supersampling for clean chamfers and rings

STONE_DARK = np.array([0.105, 0.112, 0.135])
STONE = np.array([0.175, 0.185, 0.215])
STONE_LIGHT = np.array([0.255, 0.265, 0.300])
GOLD = np.array([0.86, 0.69, 0.36])
GOLD_DARK = np.array([0.46, 0.34, 0.15])
RUNE = np.array([0.36, 0.78, 0.86])


def noise(w, h, seed, scale=6):
    """Smooth value noise in [0, 1] (bilinear upsampling of a coarse random grid)."""
    rng = np.random.default_rng(seed)
    g = rng.random((h // scale + 2, w // scale + 2))
    img = Image.fromarray((g * 255).astype(np.uint8)).resize((w, h), Image.BILINEAR)
    return np.asarray(img, dtype=np.float32) / 255.0


def chamfer_mask(w, h, inset, cut, bottom=True):
    """A rectangle inset by `inset` with 45-degree corner cuts of `cut` (supersampled, then reduced): alpha in [0, 1]."""
    W, H, i, c = w * SS, h * SS, inset * SS, cut * SS
    m = Image.new("L", (W, H), 0)
    if bottom:
        pts = [(i + c, i), (W - i - c, i), (W - i, i + c), (W - i, H - i - c), (W - i - c, H - i), (i + c, H - i), (i, H - i - c), (i, i + c)]
    else:   # a tab: open at the bottom, cut only on top
        pts = [(i + c, i), (W - i - c, i), (W - i, i + c), (W - i, H), (i, H), (i, i + c)]
    ImageDraw.Draw(m).polygon(pts, fill=255)
    return np.asarray(m.resize((w, h), Image.LANCZOS), dtype=np.float32) / 255.0


def ring_mask(w, h, inset, cut, width, bottom=True):
    """The band between two chamfer outlines: a frame line `width` px wide."""
    return np.clip(chamfer_mask(w, h, inset, cut, bottom) - chamfer_mask(w, h, inset + width, max(cut - width * 0.4, 1), bottom), 0, 1)


def compose(w, h, layers):
    """Paints layers of (colour, alpha mask) over transparency; returns an RGBA uint8 image."""
    rgb = np.zeros((h, w, 3), np.float32)
    a = np.zeros((h, w), np.float32)
    for colour, mask in layers:
        colour = np.broadcast_to(colour, (h, w, 3)) if np.ndim(colour) == 1 else colour
        rgb = rgb * (1 - mask[..., None]) + colour * mask[..., None]
        a = a + mask * (1 - a)
    out = np.dstack([np.clip(rgb, 0, 1), np.clip(a, 0, 1)])
    return Image.fromarray((out * 255).astype(np.uint8), "RGBA")


def stone(w, h, seed, top, bottom):
    """A stone face: a vertical gradient from `top` to `bottom` with two scales of grain."""
    t = np.linspace(0, 1, h, dtype=np.float32)[:, None, None]
    base = top * (1 - t) + bottom * t
    grain = (noise(w, h, seed, 9) - 0.5) * 0.06 + (noise(w, h, seed + 1, 3) - 0.5) * 0.035
    return np.clip(base + grain[..., None], 0, 1)


def studs(w, h, inset, size):
    """Small gold diamonds in the four corners."""
    W, H = w * SS, h * SS
    m = Image.new("L", (W, H), 0)
    d = ImageDraw.Draw(m)
    for cx, cy in ((inset, inset), (w - inset, inset), (inset, h - inset), (w - inset, h - inset)):
        cx, cy, s = cx * SS, cy * SS, size * SS
        d.polygon([(cx, cy - s), (cx + s, cy), (cx, cy + s), (cx - s, cy)], fill=255)
    return np.asarray(m.resize((w, h), Image.LANCZOS), dtype=np.float32) / 255.0


def runes(w, h, y0, y1, x0, x1, seed):
    """A faint row of rune strokes between x0 and x1 (the arena's runes, as a carved inlay)."""
    rng = np.random.default_rng(seed)
    W, H = w * SS, h * SS
    m = Image.new("L", (W, H), 0)
    d = ImageDraw.Draw(m)
    x = x0
    while x < x1 - 6:
        gw = rng.integers(5, 8)
        for _ in range(rng.integers(2, 4)):
            ax, ay = x + rng.integers(0, gw), rng.integers(y0, y1)
            bx, by = x + rng.integers(0, gw), rng.integers(y0, y1)
            d.line([(ax * SS, ay * SS), (bx * SS, by * SS)], fill=255, width=SS)
        x += gw + 4
    return np.asarray(m.resize((w, h), Image.LANCZOS), dtype=np.float32) / 255.0


def panel():
    w = h = 160
    body = chamfer_mask(w, h, 2, 16)
    face = stone(w, h, 11, STONE * 1.04, STONE_DARK * 1.1)
    edge_shadow = np.clip(chamfer_mask(w, h, 2, 16) - chamfer_mask(w, h, 7, 14), 0, 1) * 0.7
    inner_shadow = np.clip(chamfer_mask(w, h, 12, 10) - chamfer_mask(w, h, 22, 6), 0, 1) * 0.25
    rune_band = runes(w, h, 4, 9, 30, w - 30, 5) * 0.35
    img = compose(w, h, [
        (face, body),   # opaque: a dialog's panel must hide the controls under it (T38)
        (STONE_DARK * 0.6, edge_shadow),
        (STONE_DARK * 0.8, inner_shadow * body),
        (GOLD_DARK, ring_mask(w, h, 9, 12, 3)),
        (GOLD, ring_mask(w, h, 10, 11, 1.4)),
        (RUNE, rune_band),
        (GOLD, studs(w, h, 10, 4)),
    ])
    return img, [36, 36, 36, 36]


def button():
    w, h = 128, 64
    body = chamfer_mask(w, h, 1, 9)
    face = stone(w, h, 21, STONE_LIGHT * 1.08, STONE * 0.92)
    top_light = np.clip(chamfer_mask(w, h, 4, 7) - chamfer_mask(w, h, 4, 7) * np.linspace(1, 0, h)[:, None] ** 0.25, 0, 1) * 0
    shine = (np.linspace(1, 0, h, dtype=np.float32)[:, None] ** 6) * chamfer_mask(w, h, 4, 7) * 0.18
    img = compose(w, h, [
        (face, body),
        (np.array([1.0, 1.0, 1.0]), shine + top_light),
        (GOLD_DARK, ring_mask(w, h, 1, 9, 3)),
        (GOLD, ring_mask(w, h, 2, 8, 1.3)),
    ])
    return img, [22, 22, 22, 22]


def tab(selected):
    w, h = 128, 56
    body = chamfer_mask(w, h, 1, 10, bottom=False)
    top, bottom = (STONE_LIGHT * 1.12, STONE * 1.0) if selected else (STONE * 0.95, STONE_DARK * 1.05)
    face = stone(w, h, 31 + selected, top, bottom)
    line = ring_mask(w, h, 1, 10, 3 if selected else 2, bottom=False)
    img = compose(w, h, [
        (face, body),
        (GOLD_DARK if not selected else GOLD, line),
        (GOLD, ring_mask(w, h, 2, 9, 1.2, bottom=False) * (1.0 if selected else 0.35)),
    ])
    return img, [22, 0, 22, 22]


def rounded(w, h, inset, radius):
    W, H = w * SS, h * SS
    m = Image.new("L", (W, H), 0)
    ImageDraw.Draw(m).rounded_rectangle([inset * SS, inset * SS, W - inset * SS - 1, H - inset * SS - 1], radius=radius * SS, fill=255)
    return np.asarray(m.resize((w, h), Image.LANCZOS), dtype=np.float32) / 255.0


def slider_track():
    w, h = 64, 18
    groove = rounded(w, h, 1, 8)
    inner = rounded(w, h, 3, 6)
    shade = np.linspace(0.55, 1.0, h, dtype=np.float32)[:, None] * inner
    img = compose(w, h, [
        (GOLD_DARK, groove),
        (STONE_DARK * 0.55, inner),
        (STONE_DARK, shade * 0.6),
    ])
    return img, [9, 9, 9, 9]


def slider_fill():
    w, h = 64, 18
    fill = rounded(w, h, 3, 6)
    shine = (np.linspace(1, 0, h, dtype=np.float32)[:, None] ** 3) * fill * 0.35
    img = compose(w, h, [(np.array([0.86, 0.86, 0.86]), fill), (np.array([1.0, 1.0, 1.0]), shine)])   # white: tinted in Unity
    return img, [9, 9, 9, 9]


def slider_handle():
    w = h = 40
    yy, xx = np.mgrid[0:h * SS, 0:w * SS] / SS
    r = np.hypot(xx - w / 2, yy - h / 2)
    def disc(radius):
        m = (r <= radius).astype(np.float32)
        return np.asarray(Image.fromarray((m * 255).astype(np.uint8)).resize((w, h), Image.LANCZOS), dtype=np.float32) / 255.0
    gem_shade = np.clip(1.15 - np.hypot(np.arange(w)[None, :] - w * 0.4, np.arange(h)[:, None] - h * 0.38) / (w * 0.45), 0.35, 1.0)
    img = compose(w, h, [
        (GOLD_DARK, disc(18.5)),
        (GOLD, disc(16.5)),
        (STONE_DARK * 0.8, disc(12.5)),
        (RUNE[None, None, :] * gem_shade[..., None], disc(10.5)),
        (np.array([1.0, 1.0, 1.0]), disc(3.2) * 0.0 + np.clip(disc(4.0) - 0.0, 0, 1) * (np.hypot(np.arange(w)[None, :] - 16, np.arange(h)[:, None] - 15) < 4) * 0.6),
    ])
    return img, [0, 0, 0, 0]


# ---------- T90: the parts of the main menu and the HUD (SPEC-v4 §9.2) ----------
# Direction A "carved stone" (chosen, AC-U14): a slot, a keycap and a medallion in the panels' stone and gold; a carved rune
# rule under the logo; a disc. The white ones are tinted in Unity.

WHITE = np.array([1.0, 1.0, 1.0])
INK_DARK = np.array([0.02, 0.025, 0.035])


def reduce(m, w, h):
    """A supersampled mask (L, w*SS x h*SS) brought down to w x h: alpha in [0, 1]."""
    return np.asarray(m.resize((w, h), Image.LANCZOS), dtype=np.float32) / 255.0


def box(w, h, x0, y0, x1, y1, radius):
    """A rounded rectangle from (x0, y0) to (x1, y1) px with corners of `radius` px."""
    m = Image.new("L", (w * SS, h * SS), 0)
    ImageDraw.Draw(m).rounded_rectangle([x0 * SS, y0 * SS, x1 * SS - 1, y1 * SS - 1], radius=radius * SS, fill=255)
    return reduce(m, w, h)


def circle(w, h, r, cx=None, cy=None):
    """A disc of radius `r` px, centred unless told."""
    cx, cy = (w / 2 if cx is None else cx), (h / 2 if cy is None else cy)
    m = Image.new("L", (w * SS, h * SS), 0)
    ImageDraw.Draw(m).ellipse([(cx - r) * SS, (cy - r) * SS, (cx + r) * SS, (cy + r) * SS], fill=255)
    return reduce(m, w, h)


def diamond(w, h, cx, cy, r):
    """A square standing on its corner, `r` px from its centre to each corner."""
    m = Image.new("L", (w * SS, h * SS), 0)
    ImageDraw.Draw(m).polygon([(cx * SS, (cy - r) * SS), ((cx + r) * SS, cy * SS), (cx * SS, (cy + r) * SS), ((cx - r) * SS, cy * SS)], fill=255)
    return reduce(m, w, h)


def white(mask):
    """A part Unity tints: white everywhere, `mask` its alpha (compose darkens what it fades: a dark fringe once tinted)."""
    h, w = mask.shape
    return Image.fromarray((np.dstack([np.ones((h, w, 3), np.float32), np.clip(mask, 0, 1)]) * 255).astype(np.uint8), "RGBA")


def slot():
    """A: a carved slot for an icon: a chamfered stone rim with the gold edge round a dark, sunken well."""
    w = h = 112
    body, well = chamfer_mask(w, h, 1, 12), chamfer_mask(w, h, 14, 8)
    rim = stone(w, h, 41, STONE_LIGHT * 1.12, STONE * 0.8)
    floor = stone(w, h, 43, STONE_DARK * 0.4, STONE_DARK * 0.72)   # lighter below: the light falls in from above
    lip = np.clip(well - chamfer_mask(w, h, 21, 5), 0, 1) * np.linspace(1, 0.15, h, dtype=np.float32)[:, None]
    img = compose(w, h, [
        (rim, body),
        (GOLD_DARK, ring_mask(w, h, 1, 12, 3)),
        (GOLD, ring_mask(w, h, 2, 11, 1.3)),
        (STONE_DARK * 0.3, ring_mask(w, h, 11, 10, 3)),
        (floor, well),
        (INK_DARK, lip * 0.6),
    ])
    return img, [30, 30, 30, 30]


def keycap():
    """A: a key badge: a small dark stone keycap in a gold rim, its face lit from above, a darker lip below it."""
    w, h = 48, 44
    face = box(w, h, 4, 3, w - 4, h - 8, 6)
    shine = face * (np.linspace(1, 0, h, dtype=np.float32)[:, None] ** 3) * 0.16
    img = compose(w, h, [
        (GOLD, box(w, h, 0, 0, w, h, 9)),
        (GOLD_DARK, box(w, h, 1.5, 1.5, w - 1.5, h - 1.5, 8)),
        (STONE_DARK * 0.45, box(w, h, 3, 3, w - 3, h - 3, 7)),
        (stone(w, h, 51, STONE * 1.2, STONE_DARK * 0.95), face),
        (WHITE, shine),
    ])
    return img, [14, 14, 14, 14]


def medallion():
    """A: a round stone medallion in a gold ring, studded at its four points: an element's icon sits in it."""
    w = h = 128
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    light = np.clip(1.2 - np.hypot(xx - w * 0.38, yy - h * 0.34) / (w * 0.6), 0.5, 1.15)   # lit from the upper left
    face = np.clip(stone(w, h, 61, STONE_LIGHT * 1.05, STONE_DARK * 1.15) * light[..., None], 0, 1)
    well_shadow = np.clip(circle(w, h, 52) - circle(w, h, 47, w / 2, h / 2 + 4), 0, 1)
    studs = np.clip(sum(diamond(w, h, cx, cy, 5.5) for cx, cy in ((64, 5), (123, 64), (64, 123), (5, 64))), 0, 1)
    img = compose(w, h, [
        (GOLD_DARK, circle(w, h, 62)),
        (GOLD, circle(w, h, 60.2)),
        (GOLD_DARK, circle(w, h, 57.8)),
        (face, circle(w, h, 56.5)),
        (INK_DARK, well_shadow * 0.55),
        (GOLD_DARK, np.clip(studs * 1.6, 0, 1)),
        (GOLD, studs),
    ])
    return img, [0, 0, 0, 0]


def rule_stone():
    """A: the logo's carved rune rule: a gold line with rune strokes beside a gem at its middle, small diamonds at its ends."""
    w, h = 560, 48
    cx, cy = w / 2, h / 2
    marks = runes(w, h, int(cy) - 14, int(cy) - 6, int(cx) - 170, int(cx) - 36, 7) + runes(w, h, int(cy) + 6, int(cy) + 14, int(cx) + 36, int(cx) + 170, 8)
    img = compose(w, h, [
        (GOLD_DARK, box(w, h, 18, cy - 2.5, w - 18, cy + 2.5, 2)),
        (GOLD, box(w, h, 20, cy - 0.9, w - 20, cy + 0.9, 1)),
        (GOLD_DARK, np.clip(diamond(w, h, 16, cy, 8) + diamond(w, h, w - 16, cy, 8), 0, 1)),
        (GOLD, np.clip(diamond(w, h, 16, cy, 5.5) + diamond(w, h, w - 16, cy, 5.5), 0, 1)),
        (GOLD, np.clip(marks, 0, 1) * 0.85),
        (GOLD_DARK, diamond(w, h, cx, cy, 21)),
        (GOLD, diamond(w, h, cx, cy, 18)),
        (STONE_DARK * 0.6, diamond(w, h, cx, cy, 12)),
        (RUNE, diamond(w, h, cx, cy, 8.5)),
        (WHITE, diamond(w, h, cx - 2.5, cy - 2.5, 2.5) * 0.7),
    ])
    return img, [0, 0, 0, 0]


def disc():
    """A white disc: the weapon slots' tier pips."""
    w = h = 128
    return white(circle(w, h, 63)), [0, 0, 0, 0]


def well():
    """A: the slot's well in white, the slot's own size: its dials, laid over the whole slot, fill the well only."""
    w = h = 112
    return white(chamfer_mask(w, h, 14, 8)), [0, 0, 0, 0]


def rim():
    """T110: the slot's edge alone, in white and a little wider than the slot's gold: laid over a slot and tinted, a
    weapon's tier (UiKit.TierColor: bronze, silver, gold)."""
    w = h = 112
    return white(ring_mask(w, h, 1, 12, 4.5)), [30, 30, 30, 30]


GLOW = 14   # how far the focus glow reaches out past a control (UiKit.Glow lays the frame out by this much)


def focus():
    """The keyboard focus (T38): a soft glow along a control's chamfered edge, white (UiKit tints it gold) and clear
    inside. The edge line sits GLOW px in from the frame's sides, on the control's own edge."""
    w = h = 72
    edge = ring_mask(w, h, GLOW, 9, 2.0)
    blur = np.asarray(Image.fromarray((edge * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(4)), dtype=np.float32) / 255.0
    img = compose(w, h, [(np.array([1.0, 1.0, 1.0]), np.clip(edge + blur * 2.2, 0, 1))])
    return img, [GLOW + 14] * 4


# ---------- icons ----------

def fit(glyph):
    """A white-on-transparent glyph cropped and fitted into the GLYPH box of an ICON canvas (one size for every icon)."""
    glyph = glyph.convert("RGBA")
    box = glyph.getbbox()
    if box:
        glyph = glyph.crop(box)
    k = GLYPH / max(glyph.size)
    glyph = glyph.resize((max(1, round(glyph.width * k)), max(1, round(glyph.height * k))), Image.LANCZOS)
    canvas = Image.new("RGBA", (ICON, ICON), (255, 255, 255, 0))
    canvas.alpha_composite(glyph, ((ICON - glyph.width) // 2, (ICON - glyph.height) // 2))
    return canvas


def glyph(draw_fn):
    """Draws a mask at 4x on a 512 px canvas (255: the shape, 0: cut out) and returns it as a white glyph."""
    m = Image.new("L", (512, 512), 0)
    draw_fn(ImageDraw.Draw(m))
    white = Image.new("RGBA", m.size, (255, 255, 255, 0))
    white.putalpha(m)
    return white


def icon_water(d):
    d.ellipse([136, 196, 376, 436], fill=255)                     # the round body of the drop
    d.polygon([(256, 56), (150, 268), (362, 268)], fill=255)        # its point
    d.arc([176, 236, 336, 396], 115, 195, fill=0, width=24)         # a curved highlight cut into the left side


def icon_earth(d):
    d.polygon([(40, 420), (200, 120), (300, 300), (360, 210), (472, 420)], fill=255)   # two peaks
    d.polygon([(200, 120), (160, 196), (186, 186), (206, 210), (230, 180), (240, 196)], fill=0)   # the snow line
    for y, x0, x1 in ((330, 118, 300), (380, 84, 430)):            # strata
        d.line([(x0, y), (x1, y + 12)], fill=0, width=14)


def icon_staff(d):
    d.line([(130, 470), (300, 190)], fill=255, width=64)            # the shaft (thick: the icon is fitted by its long diagonal)
    d.ellipse([250, 20, 470, 240], fill=255)                        # the orb
    d.ellipse([298, 68, 422, 192], fill=0)                          # its hollow
    d.ellipse([326, 96, 394, 164], fill=255)                        # the stone in it
    d.polygon([(206, 262), (330, 300), (300, 352), (176, 314)], fill=255)   # the crossguard
    d.ellipse([96, 436, 164, 504], fill=255)                        # the foot


def icon_phoenix_rune(d):
    d.polygon([(256, 20), (466, 138), (466, 374), (256, 492), (46, 374), (46, 138)], fill=255)   # the rune stone
    d.polygon([(256, 70), (318, 250), (256, 214), (194, 250)], fill=0)                          # the flame tongue
    d.polygon([(256, 232), (420, 150), (340, 318), (256, 300), (172, 318), (92, 150)], fill=0)  # spread wings
    d.polygon([(256, 300), (312, 432), (256, 400), (200, 432)], fill=0)                         # the tail


# T90: a spell's slot shows what kind of spell it is, in its element's colour (SpellFamily: the ward and the melee family
# use the shield and the sword); a mouse button's key badge shows the mouse with that button pressed.

def icon_bolt(d):
    d.polygon([(306, 82), (434, 206), (40, 472)], fill=255)            # the tail, narrowing away
    d.ellipse([280, 52, 460, 232], fill=255)                            # the head
    d.ellipse([376, 92, 420, 136], fill=0)                              # its glint
    d.line([(236, 56), (96, 196)], fill=255, width=24)                  # streaks beside it
    d.line([(456, 276), (316, 416)], fill=255, width=24)


def icon_beam(d):
    d.line([(150, 362), (470, 42)], fill=255, width=84)                  # the ray
    d.line([(96, 300), (330, 66)], fill=255, width=20)                  # its edges
    d.line([(212, 416), (446, 182)], fill=255, width=20)
    d.ellipse([30, 322, 190, 482], fill=255)                            # where it leaves the hand
    for k in range(8):
        a = k * np.pi / 4
        d.line([(110 + 70 * np.cos(a), 402 + 70 * np.sin(a)), (110 + 104 * np.cos(a), 402 + 104 * np.sin(a))], fill=255, width=22)


def icon_burst(d):
    d.ellipse([186, 186, 326, 326], fill=255)                           # the core
    d.ellipse([106, 106, 406, 406], outline=255, width=34)              # the ring it strikes
    for k in range(8):
        a = k * np.pi / 4 + np.pi / 8
        d.line([(256 + 186 * np.cos(a), 256 + 186 * np.sin(a)), (256 + 252 * np.cos(a), 256 + 252 * np.sin(a))], fill=255, width=30)


def icon_mouse(side):
    def draw(d):
        d.rounded_rectangle([136, 24, 376, 488], radius=120, fill=255)  # the body
        d.rounded_rectangle([176, 64, 336, 448], radius=84, fill=0)     # hollow: an outline
        d.rectangle([136, 212, 376, 252], fill=255)                     # the buttons' lower edge
        d.rectangle([236, 24, 276, 232], fill=255)                      # the split between them
        d.rectangle([176, 64, 236, 212] if side == "left" else [276, 64, 336, 212], fill=255)   # the pressed one
    return draw


OWN_ICONS = {"element_water": icon_water, "element_earth": icon_earth, "weapon_staff": icon_staff, "item_phoenix_rune": icon_phoenix_rune,
             "spell_bolt": icon_bolt, "spell_beam": icon_beam, "spell_burst": icon_burst,
             "mouse_left": icon_mouse("left"), "mouse_right": icon_mouse("right")}


def write_icons(kenney_dir):
    os.makedirs(ICONS, exist_ok=True)
    for name, draw in OWN_ICONS.items():
        fit(glyph(draw)).save(os.path.join(ICONS, name + ".png"))
    print("wrote", len(OWN_ICONS), "own icons")
    if not kenney_dir:
        return
    packs = {n: zipfile.ZipFile(os.path.join(kenney_dir, n, "pack.zip")) for n in (G, E, B)}
    for name, (pack, path) in KENNEY.items():
        fit(Image.open(io.BytesIO(packs[pack].read(path)))).save(os.path.join(ICONS, name + ".png"))
    with open(os.path.join(ICONS, "Kenney-License.txt"), "wb") as f:   # the packs' own licence text (CC0)
        f.write(packs[G].read("license.txt"))
    print("copied", len(KENNEY), "Kenney icons")


FRAMES = {
    "panel": panel, "button": button, "tab": lambda: tab(False), "tab_selected": lambda: tab(True),
    "slider_track": slider_track, "slider_fill": slider_fill, "slider_handle": slider_handle, "focus": focus,
    "slot": slot, "well": well, "keycap": keycap, "medallion": medallion, "rule_stone": rule_stone, "disc": disc,
    "rim": rim,
}


def main():
    os.makedirs(OUT, exist_ok=True)
    borders, images = {}, {}
    for name, make in FRAMES.items():
        img, border = make()
        img.save(os.path.join(OUT, name + ".png"))
        borders[name + ".png"] = border
        images[name] = img
        print("wrote", name, img.size, "border", border)
    with open(os.path.join(OUT, "borders.json"), "w", newline="\n") as f:
        json.dump(borders, f, indent=1)
    write_icons(sys.argv[sys.argv.index("--kenney") + 1] if "--kenney" in sys.argv else None)
    if "--preview" in sys.argv:   # the frames stretched the way 9-slicing stretches them, on a scene-like background
        out = sys.argv[sys.argv.index("--preview") + 1]
        bg = Image.new("RGBA", (900, 420), (58, 72, 52, 255))
        def sliced(img, border, size):
            l, b, r, t = border
            w, h = img.size
            res = Image.new("RGBA", size, (0, 0, 0, 0))
            W, H = size
            xs = [(0, l, 0, l), (l, w - r, l, W - r), (w - r, w, W - r, W)]
            ys = [(0, t, 0, t), (t, h - b, t, H - b), (h - b, h, H - b, H)]
            for sx0, sx1, dx0, dx1 in xs:
                for sy0, sy1, dy0, dy1 in ys:
                    if sx1 > sx0 and sy1 > sy0 and dx1 > dx0 and dy1 > dy0:
                        res.paste(img.crop((sx0, sy0, sx1, sy1)).resize((dx1 - dx0, dy1 - dy0), Image.BILINEAR), (dx0, dy0))
            return res
        bg.alpha_composite(sliced(images["panel"], borders["panel.png"], (520, 380)), (20, 20))
        bg.alpha_composite(sliced(images["tab_selected"], borders["tab_selected.png"], (150, 52)), (40, 34))
        bg.alpha_composite(sliced(images["tab"], borders["tab.png"], (150, 52)), (192, 34))
        for i in range(3):
            bg.alpha_composite(sliced(images["button"], borders["button.png"], (300, 60)), (60, 110 + i * 74))
        bg.alpha_composite(sliced(images["slider_track"], borders["slider_track.png"], (300, 18)), (580, 120))
        fill = sliced(images["slider_fill"], borders["slider_fill.png"], (190, 18))
        tint = Image.new("RGBA", fill.size, (220, 176, 92, 255))
        bg.alpha_composite(Image.composite(Image.blend(fill, tint, 0.55), Image.new("RGBA", fill.size, (0, 0, 0, 0)), fill), (580, 120))
        bg.alpha_composite(images["slider_handle"], (750, 109))
        bg.alpha_composite(sliced(images["button"], borders["button.png"], (220, 90)), (580, 200))
        bg.save(out)
        print("preview", out)


if __name__ == "__main__":
    main()
