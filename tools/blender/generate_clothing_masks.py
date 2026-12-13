"""
Generates RGB clothing color-mask textures (*_clothing_mask.png) for all 5 Arcane Gauntlet heroes.

Mask channel convention:
  R = Primary clothing region
  G = Secondary clothing / trim / leather / warpaint region
  B = Unused (reserved for future accent channel)
  Black (0, 0, 0) = Unmasked (skin, face, eyes, hair, wings, bone, silver metal)

Also prints the median sRGB luminance of each hero's primary & secondary regions
so HeroData can normalize recoloring accurately.

Run with:
  python tools/blender/generate_clothing_masks.py
  python tools/blender/generate_clothing_masks.py --preview <output_dir>
"""

from __future__ import annotations

import argparse
import os
import sys
import numpy as np
from PIL import Image, ImageFilter

HEROES_DIR = os.path.abspath(
    os.path.join(os.path.dirname(__file__), "..", "..", "assets", "models", "heroes")
)
MASK_SIZE = (1024, 1024)


def rgb_to_hsv_np(rgb: np.ndarray) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Vectorized RGB [0..1] -> (H [0..360), S [0..1], V [0..1])."""
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    cmax = np.maximum(np.maximum(r, g), b)
    cmin = np.minimum(np.minimum(r, g), b)
    delta = cmax - cmin

    h = np.zeros_like(cmax)
    mask = delta > 1e-6

    r_eq = mask & (cmax == r)
    g_eq = mask & (cmax == g)
    b_eq = mask & (cmax == b)

    h[r_eq] = (60.0 * (((g[r_eq] - b[r_eq]) / delta[r_eq]) % 6.0))
    h[g_eq] = (60.0 * (((b[g_eq] - r[g_eq]) / delta[g_eq]) + 2.0))
    h[b_eq] = (60.0 * (((r[b_eq] - g[b_eq]) / delta[b_eq]) + 4.0))
    h = np.mod(h, 360.0)

    s = np.where(cmax > 1e-6, delta / np.maximum(cmax, 1e-6), 0.0)
    v = cmax
    return h, s, v


def smooth_mask_channel(mask_bool: np.ndarray, radius: float = 1.2) -> np.ndarray:
    """Slightly feather a binary mask to eliminate harsh pixel stair-stepping at seams."""
    img = Image.fromarray((mask_bool.astype(np.uint8) * 255), mode="L")
    if radius > 0.0:
        img = img.filter(ImageFilter.GaussianBlur(radius=radius))
    return np.asarray(img, dtype=np.float32) / 255.0


def uv_box_mask(shape: tuple[int, int], u0: float, v0: float, u1: float, v1: float) -> np.ndarray:
    """Returns a boolean mask for normalized image coordinates x in [u0, u1], y in [v0, v1]."""
    h, w = shape
    ys = np.linspace(0.0, 1.0, h, endpoint=False)[:, None]
    xs = np.linspace(0.0, 1.0, w, endpoint=False)[None, :]
    return (xs >= u0) & (xs <= u1) & (ys >= v0) & (ys <= v1)


def generate_grokk_mask(rgb: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """
    Grokk (Troll Berserker):
      Primary (R): Brown leather kilt, belt, shoulder straps, wrist bracers, shin wraps.
      Secondary (G): Red tribal warpaint stripes on chest/arms/face.
      Unmasked: Olive-green skin, ivory bones/tusks, steel bracer rings, glowing eyes.
    """
    h, s, v = rgb_to_hsv_np(rgb)
    non_bg = v > 0.04

    # Exclude bright glowing yellow-orange eyes (high value + high saturation)
    eyes = (v > 0.62) & (s > 0.55) & (h >= 12.0) & (h <= 55.0)

    # Secondary: Crimson/rust tribal warpaint (red hue, medium value, distinct saturation)
    is_red_hue = (h <= 14.0) | (h >= 342.0)
    secondary = non_bg & (~eyes) & is_red_hue & (s >= 0.30) & (v >= 0.16) & (v <= 0.62)

    # Primary: Brown leather (warm hue 14..42, medium-dark value, moderate saturation; excludes ivory bones which have high V > 0.58)
    primary = (
        non_bg
        & (~eyes)
        & (~secondary)
        & (h >= 12.0)
        & (h <= 44.0)
        & (s >= 0.22)
        & (v >= 0.10)
        & (v <= 0.54)
    )
    # Also catch very dark leather shadows in the brown hue band
    dark_leather = (
        non_bg
        & (~eyes)
        & (~secondary)
        & (h >= 10.0)
        & (h <= 48.0)
        & (s >= 0.16)
        & (v >= 0.05)
        & (v <= 0.26)
    )
    primary = primary | dark_leather
    return primary, secondary


def generate_malachar_mask(rgb: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """
    Malachar (Demonologist):
      Primary (R): Golden-yellow robes, hood, cloak, sleeves, tunic, trousers.
      Secondary (G): Brown leather shoulder mantle, belts, pouches, boots, straps.
      Unmasked: Pinkish-peach hands, black hood void, glowing orange eyes, silver buckles.
    """
    h, s, v = rgb_to_hsv_np(rgb)
    non_bg = v > 0.06

    # Exclude peach/pink skin hands (hue < 24 or > 335, bright value > 0.50, low-med sat)
    hands = ((h <= 26.0) | (h >= 335.0)) & (v > 0.46) & (s < 0.52)

    # Exclude glowing orange eyes inside the dark hood island (right edge around u: 0.85..0.95, v: 0.33..0.44)
    eyes_box = uv_box_mask(h.shape, 0.85, 0.33, 0.95, 0.44)
    eyes = eyes_box & (v > 0.35) & (s > 0.45)

    # Primary: Golden-yellow robes (hue 33..64, value > 0.20, sat > 0.24)
    primary = (
        non_bg
        & (~hands)
        & (~eyes)
        & (h >= 33.0)
        & (h <= 64.0)
        & (s >= 0.22)
        & (v >= 0.20)
    )

    # Secondary: Brown leather mantle, belt, pouches, boots (hue 12..33, darker value <= 0.52, sat >= 0.20)
    secondary = (
        non_bg
        & (~hands)
        & (~eyes)
        & (~primary)
        & (h >= 12.0)
        & (h <= 33.0)
        & (s >= 0.20)
        & (v >= 0.08)
        & (v <= 0.52)
    )
    return primary, secondary


def generate_nyx_mask(rgb: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """
    Nyx (Shadow Elf Assassin):
      Primary (R): Dark charcoal-slate tunic, hood, armor plates, trousers, cloak.
      Secondary (G): Emerald/sage green trim, hood edging, belt gem.
      Unmasked: Blue-violet elf skin (face, chest, fingers), glowing neon-green eyes, brown leather belts/boots.
    """
    h, s, v = rgb_to_hsv_np(rgb)
    non_bg = v > 0.05

    # Face + neck/hair region at bottom-center (u: 0.38..0.52, v: 0.68..0.84)
    face_box = uv_box_mask(h.shape, 0.39, 0.68, 0.51, 0.81)
    glow_eyes = face_box & (h >= 80.0) & (h <= 165.0) & (v > 0.45)

    # Elf skin is cool blue-lavender-grey: hue 205..285, brighter value > 0.36
    skin = (h >= 200.0) & (h <= 290.0) & (v >= 0.36) & (s >= 0.06) & (s <= 0.35)
    # Also exclude face skin & dark hair strictly inside the face box
    face_protect = face_box & (v >= 0.10)

    # Secondary: Emerald/sage green trim (hue 95..175, moderate-high sat, not glowing eyes)
    secondary = (
        non_bg
        & (~glow_eyes)
        & (~face_protect)
        & (h >= 95.0)
        & (h <= 178.0)
        & (s >= 0.15)
        & (v >= 0.18)
        & (v <= 0.78)
    )

    # Brown leather straps/boots (hue 15..55, sat > 0.12) — keep as neutral brown
    brown_leather = (h >= 14.0) & (h <= 56.0) & (s >= 0.12) & (v >= 0.08) & (v <= 0.52)

    # Primary: Dark charcoal tunic/hood/pants/plates (low saturation, low-medium value, not skin/face/green/leather)
    primary = (
        non_bg
        & (~skin)
        & (~face_protect)
        & (~secondary)
        & (~brown_leather)
        & (s <= 0.18)
        & (v >= 0.08)
        & (v <= 0.38)
    )
    return primary, secondary


def generate_mythic_mask(rgb: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """
    Mythic (Sylvan Fairy):
      Primary (R): Deep forest-teal cloak, bodice, skirt.
      Secondary (G): Brown leather boots/belts/bracers + olive-green leaf trim.
      Unmasked: Pale cool-white skin, silver hair, bright icy-cyan wings, glowing cyan eyes.
    """
    h, s, v = rgb_to_hsv_np(rgb)
    non_bg = v > 0.05

    # Face region near top-right (u: 0.74..0.82, v: 0.05..0.16)
    face_box = uv_box_mask(h.shape, 0.74, 0.05, 0.82, 0.16)

    # Wings & pale skin are BRIGHT (v > 0.50) or cool silver-blue hair (h 200..260, low sat)
    bright_wings_or_skin = v > 0.48
    # Dilate bright icy-cyan wing pixels so dark wing-edge outlines are never caught in Primary
    icy_wings = (v > 0.54) & (h >= 160.0) & (h <= 212.0) & (s >= 0.14)
    wing_halo_img = Image.fromarray((icy_wings.astype(np.uint8) * 255), mode="L").filter(
        ImageFilter.MaxFilter(size=15)
    )
    wing_halo = np.asarray(wing_halo_img) > 0
    silver_hair = (h >= 195.0) & (h <= 265.0) & (s <= 0.28) & (v >= 0.28)

    # Primary: Deep forest-teal cloak & bodice (hue 150..202, dark-medium value 0.10..0.46, sat >= 0.18)
    primary = (
        non_bg
        & (~face_box)
        & (~bright_wings_or_skin)
        & (~wing_halo)
        & (~silver_hair)
        & (h >= 150.0)
        & (h <= 202.0)
        & (s >= 0.18)
        & (v >= 0.10)
        & (v <= 0.46)
    )

    # Secondary: Brown leather boots/belts/bracers (hue 14..56) + olive leaf trim (hue 56..148)
    brown_leather = (h >= 14.0) & (h <= 58.0) & (s >= 0.12) & (v >= 0.07) & (v <= 0.48)
    leaf_trim = (h >= 58.0) & (h <= 148.0) & (s >= 0.16) & (v >= 0.10) & (v <= 0.48)
    secondary = non_bg & (~face_box) & (~bright_wings_or_skin) & (~wing_halo) & (~primary) & (brown_leather | leaf_trim)
    return primary, secondary


def generate_vesper_mask(rgb: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """
    Vesper (Gargoyle):
      Primary (R): Deep indigo/royal-blue armor collar, wrist bracers, waist band.
      Secondary (G): Bright cyan-blue carved runes & gem inlays on collar and bracers.
      Unmasked: Grey stone skin, wings, horns, claws, glowing cyan eyes.
    """
    h, s, v = rgb_to_hsv_np(rgb)
    non_bg = v > 0.05

    # Exclude Vesper's glowing eyes in the 3 head UV islands
    eyes_1 = uv_box_mask(h.shape, 0.00, 0.14, 0.17, 0.27)
    eyes_2 = uv_box_mask(h.shape, 0.43, 0.15, 0.51, 0.23)
    eye_zones = (eyes_1 | eyes_2) & (v > 0.55) & (s > 0.25)

    # Secondary: Bright cyan runes & gems on the collar/bracers (hue 182..216, high sat > 0.36, bright v > 0.48)
    secondary = (
        non_bg
        & (~eye_zones)
        & (h >= 182.0)
        & (h <= 218.0)
        & (s >= 0.36)
        & (v >= 0.48)
    )

    # Primary: Royal-indigo collar & bracers (hue 216..268, distinct saturation >= 0.34; grey stone has sat < 0.28)
    primary = (
        non_bg
        & (~eye_zones)
        & (~secondary)
        & (h >= 216.0)
        & (h <= 268.0)
        & (s >= 0.34)
        & (v >= 0.14)
        & (v <= 0.72)
    )
    return primary, secondary


HERO_GENERATORS = {
    "grokk": generate_grokk_mask,
    "malachar": generate_malachar_mask,
    "nyx": generate_nyx_mask,
    "mythic": generate_mythic_mask,
    "vesper": generate_vesper_mask,
}


def simulate_recolor(
    rgb: np.ndarray,
    mask_r: np.ndarray,
    mask_g: np.ndarray,
    primary_rgb: tuple[float, float, float],
    secondary_rgb: tuple[float, float, float],
    base_luma_p: float,
    base_luma_s: float,
) -> np.ndarray:
    """Matches the Godot hero_clothing_recolor.gdshader math for visual verification."""
    luma = rgb[..., 0] * 0.299 + rgb[..., 1] * 0.587 + rgb[..., 2] * 0.114
    out = rgb.copy()

    # Primary
    norm_p = np.clip(luma / max(base_luma_p, 0.08), 0.12, 1.85)
    shade_p = norm_p * 0.70 + np.sqrt(norm_p) * 0.30
    rec_p = np.clip(np.array(primary_rgb, dtype=np.float32)[None, None, :] * shade_p[..., None], 0.0, 1.0)
    out = out * (1.0 - mask_r[..., None]) + rec_p * mask_r[..., None]

    # Secondary
    norm_s = np.clip(luma / max(base_luma_s, 0.08), 0.12, 1.85)
    shade_s = norm_s * 0.70 + np.sqrt(norm_s) * 0.30
    rec_s = np.clip(np.array(secondary_rgb, dtype=np.float32)[None, None, :] * shade_s[..., None], 0.0, 1.0)
    out = out * (1.0 - mask_g[..., None]) + rec_s * mask_g[..., None]

    return np.clip(out, 0.0, 1.0)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--preview", type=str, default=None, help="Optional dir to save mask & recolor previews")
    args = parser.parse_args()

    if args.preview:
        os.makedirs(args.preview, exist_ok=True)

    print(f"{'Hero':<10} {'Primary%':>8} {'Sec%':>8} {'PrimLuma':>9} {'SecLuma':>9}")
    print("-" * 50)

    for hero, gen_fn in HERO_GENERATORS.items():
        tex_path = os.path.join(HEROES_DIR, f"{hero}_texture_0.png")
        mask_path = os.path.join(HEROES_DIR, f"{hero}_clothing_mask.png")

        img = Image.open(tex_path).convert("RGB").resize(MASK_SIZE, Image.Resampling.BILINEAR)
        rgb = np.asarray(img, dtype=np.float32) / 255.0

        prim_bool, sec_bool = gen_fn(rgb)
        luma = rgb[..., 0] * 0.299 + rgb[..., 1] * 0.587 + rgb[..., 2] * 0.114

        prim_luma = float(np.median(luma[prim_bool])) if np.any(prim_bool) else 0.35
        sec_luma = float(np.median(luma[sec_bool])) if np.any(sec_bool) else 0.35

        # Smooth mask channels and ensure R + G <= 1.0
        r_ch = smooth_mask_channel(prim_bool, radius=1.0)
        g_ch = smooth_mask_channel(sec_bool, radius=1.0)
        total = r_ch + g_ch
        over = total > 1.0
        r_ch[over] /= total[over]
        g_ch[over] /= total[over]
        b_ch = np.zeros_like(r_ch)

        mask_rgb = np.stack([r_ch, g_ch, b_ch], axis=-1)
        mask_img = Image.fromarray((np.clip(mask_rgb, 0.0, 1.0) * 255.0).astype(np.uint8), mode="RGB")
        mask_img.save(mask_path, optimize=True)

        prim_pct = 100.0 * float(np.mean(prim_bool))
        sec_pct = 100.0 * float(np.mean(sec_bool))
        print(f"{hero:<10} {prim_pct:>7.2f}% {sec_pct:>7.2f}% {prim_luma:>9.3f} {sec_luma:>9.3f}")

        if args.preview:
            # Side-by-side preview: Mask (left) | Recolored Crimson+Gold (right)
            recolored = simulate_recolor(
                rgb,
                r_ch,
                g_ch,
                primary_rgb=(0.78, 0.14, 0.18),   # Crimson
                secondary_rgb=(0.92, 0.74, 0.22), # Royal Gold
                base_luma_p=prim_luma,
                base_luma_s=sec_luma,
            )
            half = (512, 512)
            m_small = mask_img.resize(half, Image.Resampling.BILINEAR)
            r_small = Image.fromarray((recolored * 255.0).astype(np.uint8), mode="RGB").resize(
                half, Image.Resampling.BILINEAR
            )
            combo = Image.new("RGB", (1024, 512))
            combo.paste(m_small, (0, 0))
            combo.paste(r_small, (512, 0))
            combo.save(os.path.join(args.preview, f"{hero}_preview.png"))

    print("-" * 50)
    print("Masks written to:", HEROES_DIR)
    return 0


if __name__ == "__main__":
    sys.exit(main())
