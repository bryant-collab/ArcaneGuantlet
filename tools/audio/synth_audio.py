#!/usr/bin/env python3
"""
Arcane Gauntlet — Reproducible Dark-Fantasy Retro Audio Synthesizer.

Generates all looping music tracks (assets/audio/music/*.wav) and arcade/dark-fantasy
SFX (assets/audio/sfx/*.wav) using only the Python standard library so it runs
deterministically on any platform with zero external dependencies.

Format: 16-bit signed PCM, mono, 22050 Hz, peak-normalized with headroom (no clipping),
and circular-wrapped zero-crossing loop seams for music tracks.
"""

from __future__ import annotations

import array
import math
import os
import random
import struct
import sys
import wave
from pathlib import Path
from typing import Callable, List, Sequence, Tuple

SAMPLE_RATE = 22050
TWO_PI = 2.0 * math.pi
MAX_INT16 = 32767
# Keep a clean safety margin below full scale so zero samples clip.
PEAK_CEILING = 0.92


# ---------------------------------------------------------------------------
# Musical helpers
# ---------------------------------------------------------------------------

NOTE_SEMITONES = {
    "C": 0, "C#": 1, "Db": 1, "D": 2, "D#": 3, "Eb": 3,
    "E": 4, "F": 5, "F#": 6, "Gb": 6, "G": 7, "G#": 8,
    "Ab": 8, "A": 9, "A#": 10, "Bb": 10, "B": 11,
}


def note_freq(name: str) -> float:
    """Convert scientific pitch notation (e.g. 'D3', 'F#4', 'Bb2') to Hz."""
    if len(name) >= 2 and name[1] in ("#", "b"):
        pitch, octave = name[:2], int(name[2:])
    else:
        pitch, octave = name[0], int(name[1:])
    midi = (octave + 1) * 12 + NOTE_SEMITONES[pitch]
    return 440.0 * (2.0 ** ((midi - 69) / 12.0))


def clamp(v: float, lo: float = -1.0, hi: float = 1.0) -> float:
    if v < lo:
        return lo
    if v > hi:
        return hi
    return v


def soft_clip(x: float, drive: float = 1.0) -> float:
    return math.tanh(x * drive)


# ---------------------------------------------------------------------------
# Buffer utilities & WAV I/O
# ---------------------------------------------------------------------------

def make_buffer(duration_sec: float) -> List[float]:
    return [0.0] * int(round(duration_sec * SAMPLE_RATE))


def normalize_buffer(buf: List[float], target_peak: float = 0.85) -> List[float]:
    peak = max((abs(s) for s in buf), default=0.0)
    if peak < 1e-9:
        return buf
    scale = min(target_peak, PEAK_CEILING) / peak
    return [s * scale for s in buf]


def fade_edges(buf: List[float], fade_in_ms: float = 2.0, fade_out_ms: float = 4.0) -> None:
    n = len(buf)
    fi = min(n, int(SAMPLE_RATE * fade_in_ms / 1000.0))
    fo = min(n, int(SAMPLE_RATE * fade_out_ms / 1000.0))
    for i in range(fi):
        buf[i] *= i / max(1, fi)
    for i in range(fo):
        buf[n - 1 - i] *= i / max(1, fo)


def smooth_loop_seam(buf: List[float], xfade_ms: float = 4.0) -> None:
    """Ensure a click-free loop boundary by blending the very last few ms into sample 0."""
    n = len(buf)
    xf = min(n // 8, max(8, int(SAMPLE_RATE * xfade_ms / 1000.0)))
    # Blend end towards start so buf[n-1] smoothly approaches buf[0]
    start_val = buf[0]
    end_val = buf[n - 1]
    diff = start_val - end_val
    for i in range(xf):
        t = (i + 1) / xf
        # Smoothstep curve
        w = t * t * (3.0 - 2.0 * t)
        buf[n - xf + i] += diff * w * 0.5
        buf[i] -= diff * (1.0 - w) * 0.5


def write_wav(path: Path, samples: Sequence[float]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    pcm = array.array("h")
    limit = int(MAX_INT16 * PEAK_CEILING)
    for s in samples:
        val = int(round(clamp(s, -1.0, 1.0) * MAX_INT16))
        if val > limit:
            val = limit
        elif val < -limit:
            val = -limit
        pcm.append(val)
    if sys.byteorder != "little":
        pcm.byteswap()
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(SAMPLE_RATE)
        wf.writeframes(pcm.tobytes())


# ---------------------------------------------------------------------------
# Basic retro oscillators & envelopes
# ---------------------------------------------------------------------------

def adsr(t: float, dur: float, a: float, d: float, s: float, r: float) -> float:
    if t < 0.0:
        return 0.0
    if t < a:
        return t / max(1e-6, a)
    if t < a + d:
        return 1.0 - (1.0 - s) * ((t - a) / max(1e-6, d))
    if t < dur:
        return s
    if t < dur + r:
        return s * (1.0 - (t - dur) / max(1e-6, r))
    return 0.0


def add_fm_organ_note(
    buf: List[float],
    start_sec: float,
    dur_sec: float,
    freq: float,
    amp: float,
    mod_index: float = 1.6,
    mod_ratio: float = 2.0,
    attack: float = 0.015,
    release: float = 0.14,
    wrap: bool = True,
) -> None:
    """Dark-fantasy cathedral FM organ voice (drawbar harmonics + FM shimmer)."""
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    total = int(round((dur_sec + release) * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    w_car = TWO_PI * freq
    w_mod = TWO_PI * freq * mod_ratio
    w_sub = TWO_PI * freq * 0.5
    w_3rd = TWO_PI * freq * 3.0
    for i in range(total):
        t = i * inv_sr
        env = adsr(t, dur_sec, attack, 0.08, 0.78, release)
        if env <= 0.0:
            continue
        mod = math.sin(w_mod * t) * mod_index * (0.6 + 0.4 * math.exp(-t * 4.0))
        sig = (
            0.55 * math.sin(w_car * t + mod)
            + 0.25 * math.sin(w_sub * t)
            + 0.14 * math.sin(w_3rd * t)
        )
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * env * amp


def add_bass_note(
    buf: List[float],
    start_sec: float,
    dur_sec: float,
    freq: float,
    amp: float,
    drive: float = 1.8,
    release: float = 0.08,
    wrap: bool = True,
) -> None:
    """Punchy dark-fantasy retro FM/saw bass drone."""
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    total = int(round((dur_sec + release) * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    w = TWO_PI * freq
    for i in range(total):
        t = i * inv_sr
        env = adsr(t, dur_sec, 0.008, 0.06, 0.72, release)
        if env <= 0.0:
            continue
        # Warm FM bass with slight bite on attack
        bite = 1.4 * math.exp(-t * 14.0) + 0.35
        sig = math.sin(w * t + bite * math.sin(w * 2.0 * t)) + 0.35 * math.sin(w * 0.5 * t)
        sig = soft_clip(sig, drive)
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * env * amp


def add_arp_pluck(
    buf: List[float],
    start_sec: float,
    dur_sec: float,
    freq: float,
    amp: float,
    duty: float = 0.25,
    bright: float = 1.0,
    wrap: bool = True,
) -> None:
    """Crisp arcade pulse/harpsichord arpeggio pluck."""
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    total = int(round((dur_sec + 0.06) * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    for i in range(total):
        t = i * inv_sr
        env = adsr(t, dur_sec, 0.004, 0.07, 0.35, 0.05)
        if env <= 0.0:
            continue
        phase = (freq * t) % 1.0
        pulse = 1.0 if phase < duty else -1.0
        # Soften pulse with sine fundamental so it blends cleanly
        sig = 0.45 * pulse * bright + 0.55 * math.sin(TWO_PI * freq * t)
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * env * amp


def add_bell_chime(
    buf: List[float],
    start_sec: float,
    dur_sec: float,
    freq: float,
    amp: float,
    wrap: bool = True,
) -> None:
    """Metallic FM chime for treasure rooms and arcade sparkles."""
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    total = int(round(dur_sec * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    w = TWO_PI * freq
    w_m = TWO_PI * freq * 3.5
    for i in range(total):
        t = i * inv_sr
        env = math.exp(-t * 7.0) * min(1.0, t / 0.004)
        mod = math.sin(w_m * t) * 2.2 * math.exp(-t * 10.0)
        sig = math.sin(w * t + mod)
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * env * amp


def add_kick(buf: List[float], start_sec: float, amp: float, wrap: bool = True) -> None:
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    total = int(round(0.16 * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    phase = 0.0
    for i in range(total):
        t = i * inv_sr
        f = 46.0 + 135.0 * math.exp(-t * 32.0)
        phase += TWO_PI * f * inv_sr
        env = math.exp(-t * 22.0)
        sig = soft_clip(math.sin(phase) * 1.4, 1.3)
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * env * amp


def add_snare(buf: List[float], start_sec: float, amp: float, rng: random.Random, wrap: bool = True) -> None:
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    total = int(round(0.14 * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    lp = 0.0
    for i in range(total):
        t = i * inv_sr
        noise = rng.uniform(-1.0, 1.0)
        # Band-limit slightly for crisp retro snare
        lp += 0.45 * (noise - lp)
        hp = noise - lp * 0.6
        tone = math.sin(TWO_PI * (195.0 - 65.0 * t * 6.0) * t) * math.exp(-t * 30.0)
        env = math.exp(-t * 26.0)
        sig = (0.65 * hp + 0.35 * tone) * env
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * amp


def add_hat(buf: List[float], start_sec: float, amp: float, rng: random.Random, wrap: bool = True) -> None:
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    total = int(round(0.05 * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    prev = 0.0
    for i in range(total):
        t = i * inv_sr
        noise = rng.uniform(-1.0, 1.0)
        hp = noise - prev
        prev = noise
        env = math.exp(-t * 75.0)
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += hp * 0.5 * env * amp


def add_simple_delay(buf: List[float], delay_sec: float, feedback: float = 0.22, mix: float = 0.25) -> None:
    """Circular stereo-like slapback/cathedral echo that preserves exact loop continuity."""
    n = len(buf)
    d = int(round(delay_sec * SAMPLE_RATE)) % n
    wet = [0.0] * n
    for i in range(n):
        wet[i] = buf[(i - d) % n] * mix + buf[(i - 2 * d) % n] * (mix * feedback)
    for i in range(n):
        buf[i] += wet[i]


def add_flute_lead(
    buf: List[float],
    start_sec: float,
    dur_sec: float,
    freq: float,
    amp: float,
    vibrato_hz: float = 5.2,
    vibrato_depth: float = 0.012,
    wrap: bool = True,
) -> None:
    """Hollow, eerie cavern flute/reed voice with gentle delayed vibrato."""
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    release = 0.14
    total = int(round((dur_sec + release) * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    phase = 0.0
    for i in range(total):
        t = i * inv_sr
        env = adsr(t, dur_sec, 0.045, 0.08, 0.80, release)
        if env <= 0.0:
            continue
        vib_ramp = min(1.0, t / 0.18)
        f = freq * (1.0 + vibrato_depth * vib_ramp * math.sin(TWO_PI * vibrato_hz * t))
        phase += TWO_PI * f * inv_sr
        # Hollow odd-harmonic woodwind timbre (1st + 3rd + soft breathy 2nd)
        sig = (
            0.72 * math.sin(phase)
            + 0.18 * math.sin(phase * 3.0)
            + 0.10 * math.sin(phase * 2.0)
        )
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * env * amp


def add_water_drop(
    buf: List[float],
    start_sec: float,
    freq: float,
    amp: float,
    wrap: bool = True,
) -> None:
    """Cavernous resonant water-droplet plink with characteristic upward pitch chirp."""
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    total = int(round(0.11 * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    phase = 0.0
    for i in range(total):
        t = i * inv_sr
        f = freq * (1.0 + 0.55 * (1.0 - math.exp(-t * 36.0)))
        phase += TWO_PI * f * inv_sr
        env = min(1.0, t / 0.003) * math.exp(-t * 34.0)
        sig = math.sin(phase)
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * env * amp


def add_anvil_clang(
    buf: List[float],
    start_sec: float,
    amp: float,
    pitch_scale: float = 1.0,
    wrap: bool = True,
) -> None:
    """Inharmonic metallic forge anvil strike for industrial foundry rhythm."""
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    total = int(round(0.32 * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    f1 = 520.0 * pitch_scale
    f2 = 795.0 * pitch_scale
    f3 = 1380.0 * pitch_scale
    f4 = 2110.0 * pitch_scale
    for i in range(total):
        t = i * inv_sr
        attack_env = min(1.0, t / 0.0015)
        body = (
            0.38 * math.sin(TWO_PI * f1 * t + 1.8 * math.sin(TWO_PI * f2 * t) * math.exp(-t * 14.0)) * math.exp(-t * 11.0)
            + 0.30 * math.sin(TWO_PI * f2 * t) * math.exp(-t * 15.0)
            + 0.22 * math.sin(TWO_PI * f3 * t) * math.exp(-t * 22.0)
            + 0.16 * math.sin(TWO_PI * f4 * t) * math.exp(-t * 32.0)
        )
        sig = soft_clip(body * 1.4, 1.3) * attack_env
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * amp


def add_brass_stab(
    buf: List[float],
    start_sec: float,
    dur_sec: float,
    freq: float,
    amp: float,
    drive: float = 1.7,
    wrap: bool = True,
) -> None:
    """Gritty FM brass / molten horn voice with punchy harmonic swell."""
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    release = 0.10
    total = int(round((dur_sec + release) * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    w = TWO_PI * freq
    for i in range(total):
        t = i * inv_sr
        env = adsr(t, dur_sec, 0.018, 0.07, 0.80, release)
        if env <= 0.0:
            continue
        # Brassy harmonic bloom on attack
        idx_mod = 2.6 * (1.0 - math.exp(-t * 28.0)) * (0.55 + 0.45 * math.exp(-t * 5.0))
        sig = (
            0.65 * math.sin(w * t + idx_mod * math.sin(w * t))
            + 0.25 * math.sin(w * 2.0 * t)
            + 0.15 * math.sin(w * 0.5 * t)
        )
        sig = soft_clip(sig, drive)
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * env * amp


def add_astral_pad(
    buf: List[float],
    start_sec: float,
    dur_sec: float,
    freq: float,
    amp: float,
    wrap: bool = True,
) -> None:
    """Shimmering detuned cosmic pad with slow swell and crystalline overtone."""
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    release = 0.35
    total = int(round((dur_sec + release) * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    w1 = TWO_PI * freq * 0.9965
    w2 = TWO_PI * freq * 1.0035
    w_oct = TWO_PI * freq * 2.0
    for i in range(total):
        t = i * inv_sr
        env = adsr(t, dur_sec, 0.16, 0.18, 0.72, release)
        if env <= 0.0:
            continue
        shimmer = 0.22 * (0.5 + 0.5 * math.sin(TWO_PI * 1.8 * t))
        sig = (
            0.42 * math.sin(w1 * t)
            + 0.42 * math.sin(w2 * t)
            + shimmer * math.sin(w_oct * t + 0.8 * math.sin(TWO_PI * freq * 3.0 * t))
        )
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * env * amp


def add_bone_xylophone(
    buf: List[float],
    start_sec: float,
    freq: float,
    amp: float,
    wrap: bool = True,
) -> None:
    """Crisp rattling bone-xylophone / skeleton-mallet pluck for macabre ostinatos."""
    n = len(buf)
    s0 = int(round(start_sec * SAMPLE_RATE))
    total = int(round(0.16 * SAMPLE_RATE))
    inv_sr = 1.0 / SAMPLE_RATE
    w = TWO_PI * freq
    for i in range(total):
        t = i * inv_sr
        env = min(1.0, t / 0.002) * math.exp(-t * 24.0)
        # Woody/bony 1st + 2.98x overtone + quick transient click
        sig = (
            0.68 * math.sin(w * t)
            + 0.28 * math.sin(w * 2.98 * t) * math.exp(-t * 36.0)
            + 0.16 * math.sin(w * 5.2 * t) * math.exp(-t * 65.0)
        )
        idx = (s0 + i) % n if wrap else (s0 + i)
        if 0 <= idx < n:
            buf[idx] += sig * env * amp


# ---------------------------------------------------------------------------
# Music Tracks (seamless looping dark-fantasy retro FM/chiptune)
# ---------------------------------------------------------------------------

def synth_dungeon_theme() -> List[float]:
    """
    16 bars at 128 BPM = 30.00 seconds exact (661,500 samples).
    D harmonic minor / Phrygian dark-fantasy cathedral organ + driving bass + baroque arp
    in an A-B (8+8 bar) repeating structure.
    """
    bpm = 128.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    buf = make_buffer(bar * 16.0)
    rng = random.Random(101)

    # Chord progression (16 bars):
    # A: Dm - Bb - Gm - A7 | Dm - C - Bb - A7
    # B: Gm - C - F - Bb   | Gm - Dm/A - Bb - A7
    chords = [
        ("D2", ["D3", "F3", "A3", "D4"]),
        ("Bb1", ["Bb2", "D3", "F3", "Bb3"]),
        ("G1", ["G2", "Bb2", "D3", "G3"]),
        ("A1", ["A2", "C#3", "E3", "A3"]),
        ("D2", ["D3", "F3", "A3", "D4"]),
        ("C2", ["C3", "E3", "G3", "C4"]),
        ("Bb1", ["Bb2", "D3", "F3", "A3"]),
        ("A1", ["A2", "C#3", "E3", "G3"]),
        # B section
        ("G1", ["G2", "Bb2", "D3", "G3"]),
        ("C2", ["C3", "E3", "G3", "C4"]),
        ("F1", ["F2", "A2", "C3", "F3"]),
        ("Bb1", ["Bb2", "D3", "F3", "Bb3"]),
        ("G1", ["G2", "Bb2", "D3", "G3"]),
        ("A1", ["D3", "F3", "A3", "D4"]),
        ("Bb1", ["Bb2", "D3", "F3", "A3"]),
        ("A1", ["A2", "C#3", "E3", "G3"]),
    ]

    # Lead melody (step in 8th notes, note name, duration in 8th notes)
    melody = [
        # A section (bars 0-7)
        (0, "D4", 3), (3, "F4", 1), (4, "A4", 2), (6, "G4", 2),
        (8, "F4", 3), (11, "D4", 1), (12, "F4", 2), (14, "E4", 2),
        (16, "G4", 3), (19, "Bb4", 1), (20, "A4", 2), (22, "G4", 2),
        (24, "E4", 4), (28, "C#4", 2), (30, "E4", 2),
        (32, "D4", 2), (34, "A4", 2), (36, "Bb4", 2), (38, "A4", 2),
        (40, "G4", 2), (42, "F4", 2), (44, "E4", 2), (46, "G4", 2),
        (48, "F4", 3), (51, "E4", 1), (52, "D4", 2), (54, "F4", 2),
        (56, "E4", 4), (60, "C#4", 4),
        # B section (bars 8-15)
        (64, "G4", 3), (67, "A4", 1), (68, "Bb4", 2), (70, "D5", 2),
        (72, "C5", 3), (75, "Bb4", 1), (76, "A4", 2), (78, "G4", 2),
        (80, "A4", 3), (83, "C5", 1), (84, "F4", 2), (86, "A4", 2),
        (88, "Bb4", 4), (92, "A4", 2), (94, "G4", 2),
        (96, "G4", 2), (98, "Bb4", 2), (100, "D5", 2), (102, "C5", 2),
        (104, "A4", 3), (107, "F4", 1), (108, "A4", 2), (110, "D5", 2),
        (112, "Bb4", 2), (114, "A4", 2), (116, "G4", 2), (118, "F4", 2),
        (120, "E4", 4), (124, "A4", 2), (126, "C#4", 2),
    ]

    eighth = beat * 0.5
    sixteenth = beat * 0.25

    for b_idx, (bass_root, arp_notes) in enumerate(chords):
        t_bar = b_idx * bar
        in_b = b_idx >= 8
        # Pulsing bassline (8th-note gothic gallop)
        root_hz = note_freq(bass_root)
        for step in range(8):
            if step in (0, 2, 3, 4, 6, 7):
                mult = 1.0 if step in (0, 3, 4, 7) else 1.5
                add_bass_note(buf, t_bar + step * eighth, eighth * 0.82, root_hz * mult, 0.24)

        # Organ pad chord on beat 1 and beat 3
        for pad_t in (0.0, 2.0 * beat):
            for cn in arp_notes[:3]:
                add_fm_organ_note(buf, t_bar + pad_t, beat * 1.85, note_freq(cn), 0.065, mod_index=1.2)

        # Baroque harpsichord/arcade 16th-note arpeggio (alternating contour in B section)
        for step in range(16):
            idx = (len(arp_notes) - 1 - (step % len(arp_notes))) if in_b and (step // 4) % 2 == 1 else (step % len(arp_notes))
            note_name = arp_notes[idx]
            accent = 0.10 if step % 4 == 0 else 0.065
            add_arp_pluck(buf, t_bar + step * sixteenth, sixteenth * 0.8, note_freq(note_name), accent, duty=0.25)

        # Retro dungeon percussion
        for step in range(8):
            t_s = t_bar + step * eighth
            if step in (0, 4) or (in_b and step == 7 and b_idx in (11, 15)):
                add_kick(buf, t_s, 0.22 if step in (0, 4) else 0.16)
            if step in (2, 6):
                add_snare(buf, t_s, 0.13, rng)
            add_hat(buf, t_s, 0.055 if step % 2 == 0 else 0.035, rng)

    # Cathedral organ lead
    for step, n_name, dur_steps in melody:
        add_fm_organ_note(
            buf,
            step * eighth,
            dur_steps * eighth * 0.92,
            note_freq(n_name),
            0.19,
            mod_index=2.1,
            mod_ratio=2.0,
            attack=0.012,
            release=0.12,
        )

    add_simple_delay(buf, beat * 0.75, feedback=0.24, mix=0.18)
    smooth_loop_seam(buf, 6.0)
    return normalize_buffer(buf, 0.80)


def synth_boss_theme() -> List[float]:
    """
    16 bars at 150 BPM = 25.60 seconds exact (564,480 samples).
    Intense E Phrygian / tritone Bone Dragon boss battle theme in an A-B (8+8 bar) loop.
    """
    bpm = 150.0
    beat = 60.0 / bpm  # 0.4s
    bar = beat * 4.0   # 1.6s
    buf = make_buffer(bar * 16.0)
    rng = random.Random(202)

    eighth = beat * 0.5
    sixteenth = beat * 0.25

    # Aggressive E Phrygian / diminished progression (16 bars)
    bars = [
        # A section
        ("E1", ["E3", "G3", "B3", "E4"]),
        ("F1", ["F3", "A3", "C4", "F4"]),
        ("E1", ["E3", "G3", "Bb3", "E4"]),
        ("D1", ["D3", "F3", "A3", "D4"]),
        ("E1", ["E3", "G3", "B3", "E4"]),
        ("G1", ["G3", "Bb3", "Db4", "G4"]),
        ("F1", ["F3", "A3", "C4", "E4"]),
        ("B1", ["B2", "D#3", "F#3", "B3"]),
        # B section
        ("A1", ["A2", "C3", "E3", "A3"]),
        ("Bb1", ["Bb2", "D3", "F3", "Bb3"]),
        ("A1", ["A2", "C3", "E3", "A3"]),
        ("G1", ["G2", "B2", "D3", "G3"]),
        ("F1", ["F2", "A2", "C3", "F3"]),
        ("E1", ["E2", "G#2", "B2", "E3"]),
        ("F1", ["F2", "A2", "C3", "F3"]),
        ("B1", ["B2", "D#3", "F#3", "A3"]),
    ]

    riff = [
        # A section (bars 0-7)
        (0, "E4", 2), (2, "F4", 1), (3, "E4", 1), (4, "G4", 2), (6, "F4", 2),
        (8, "A4", 2), (10, "G4", 2), (12, "F4", 2), (14, "E4", 2),
        (16, "E4", 2), (18, "Bb4", 2), (20, "A4", 2), (22, "G4", 2),
        (24, "F4", 3), (27, "E4", 1), (28, "D4", 4),
        (32, "E4", 1), (33, "G4", 1), (34, "B4", 2), (36, "C5", 2), (38, "B4", 2),
        (40, "Bb4", 2), (42, "A4", 2), (44, "G4", 2), (46, "F4", 2),
        (48, "E4", 2), (50, "F4", 2), (52, "G4", 2), (54, "A4", 2),
        (56, "B4", 4), (60, "D#4", 2), (62, "F#4", 2),
        # B section (bars 8-15)
        (64, "A4", 2), (66, "C5", 2), (68, "E5", 2), (70, "D5", 2),
        (72, "Bb4", 2), (74, "D5", 2), (76, "F5", 2), (78, "E5", 2),
        (80, "C5", 2), (82, "A4", 2), (84, "E5", 2), (86, "C5", 2),
        (88, "B4", 3), (91, "A4", 1), (92, "G4", 4),
        (96, "A4", 2), (98, "F4", 2), (100, "C5", 2), (102, "A4", 2),
        (104, "G#4", 3), (107, "B4", 1), (108, "E5", 2), (110, "D5", 2),
        (112, "C5", 2), (114, "A4", 2), (116, "F4", 2), (118, "A4", 2),
        (120, "B4", 2), (122, "A4", 2), (124, "F#4", 2), (126, "D#4", 2),
    ]

    for b_idx, (bass_root, arp_notes) in enumerate(bars):
        t_bar = b_idx * bar
        root_hz = note_freq(bass_root)
        # Relentless 16th-note driving metal/arcade ostinato bass
        for step in range(16):
            if step % 2 == 0 or step in (7, 15):
                mult = 2.0 if step in (7, 15) else 1.0
                add_bass_note(buf, t_bar + step * sixteenth, sixteenth * 0.85, root_hz * mult, 0.25, drive=2.2)

        # Rapid danger arpeggio
        for step in range(16):
            nn = arp_notes[(step * 3) % len(arp_notes)]
            add_arp_pluck(buf, t_bar + step * sixteenth, sixteenth * 0.72, note_freq(nn), 0.085, duty=0.18, bright=1.15)

        # Heavy double-kick boss percussion
        for step in range(8):
            t_s = t_bar + step * eighth
            if step in (0, 1, 4, 6):
                add_kick(buf, t_s, 0.26)
            if step in (2, 6):
                add_snare(buf, t_s, 0.18, rng)
            add_hat(buf, t_s, 0.06, rng)

    # FM brass/organ lead stabs
    for step, n_name, dur_steps in riff:
        add_fm_organ_note(
            buf,
            step * eighth,
            dur_steps * eighth * 0.88,
            note_freq(n_name),
            0.22,
            mod_index=3.2,
            mod_ratio=1.0,
            attack=0.008,
            release=0.09,
        )

    add_simple_delay(buf, beat * 0.5, feedback=0.20, mix=0.14)
    smooth_loop_seam(buf, 5.0)
    return normalize_buffer(buf, 0.84)


def synth_treasure_room() -> List[float]:
    """
    16 bars at 150 BPM = 25.60 seconds exact (564,480 samples).
    Energetic, glittering retro arcade treasure scramble in G major / Lydian (A-B 8+8 bar loop).
    """
    bpm = 150.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    buf = make_buffer(bar * 16.0)
    rng = random.Random(303)

    eighth = beat * 0.5
    sixteenth = beat * 0.25

    chords = [
        # A section
        ("G2", ["G3", "B3", "D4", "G4"]),
        ("D2", ["D3", "F#3", "A3", "D4"]),
        ("E2", ["E3", "G3", "B3", "E4"]),
        ("C2", ["C3", "E3", "G3", "C4"]),
        ("G2", ["G3", "B3", "D4", "G4"]),
        ("A2", ["A3", "C#4", "E4", "A4"]),
        ("C2", ["C3", "E3", "G3", "B3"]),
        ("D2", ["D3", "F#3", "A3", "C4"]),
        # B section
        ("C2", ["C3", "E3", "G3", "C4"]),
        ("D2", ["D3", "F#3", "A3", "D4"]),
        ("B1", ["B2", "D3", "F#3", "B3"]),
        ("E2", ["E3", "G3", "B3", "E4"]),
        ("A1", ["A2", "C3", "E3", "A3"]),
        ("B1", ["B2", "D#3", "F#3", "B3"]),
        ("C2", ["C3", "E3", "G3", "C4"]),
        ("D2", ["D3", "F#3", "A3", "C4"]),
    ]

    melody = [
        # A section (bars 0-7)
        (0, "G4", 1), (1, "B4", 1), (2, "D5", 2), (4, "G5", 2), (6, "D5", 2),
        (8, "F#5", 2), (10, "E5", 1), (11, "D5", 1), (12, "A4", 2), (14, "D5", 2),
        (16, "E5", 2), (18, "B4", 2), (20, "G4", 2), (22, "B4", 2),
        (24, "C5", 2), (26, "E5", 2), (28, "G5", 2), (30, "E5", 2),
        (32, "D5", 1), (33, "G5", 1), (34, "B5", 2), (36, "A5", 1), (37, "G5", 1), (38, "D5", 2),
        (40, "E5", 2), (42, "C#5", 2), (44, "A4", 2), (46, "E5", 2),
        (48, "G5", 2), (50, "E5", 2), (52, "C5", 2), (54, "E5", 2),
        (56, "D5", 2), (58, "F#5", 2), (60, "A5", 4),
        # B section (bars 8-15)
        (64, "E5", 1), (65, "G5", 1), (66, "C6", 2), (68, "B5", 2), (70, "G5", 2),
        (72, "A5", 2), (74, "F#5", 2), (76, "D5", 2), (78, "A5", 2),
        (80, "B5", 2), (82, "F#5", 2), (84, "D5", 2), (86, "F#5", 2),
        (88, "G5", 2), (90, "E5", 2), (92, "B4", 2), (94, "E5", 2),
        (96, "C5", 1), (97, "E5", 1), (98, "A5", 2), (100, "G5", 2), (102, "E5", 2),
        (104, "F#5", 2), (106, "D#5", 2), (108, "B4", 2), (110, "F#5", 2),
        (112, "G5", 2), (114, "E5", 2), (116, "C5", 2), (118, "G5", 2),
        (120, "F#5", 2), (122, "A5", 2), (124, "D5", 2), (126, "F#5", 2),
    ]

    for b_idx, (bass_root, arp_notes) in enumerate(chords):
        t_bar = b_idx * bar
        root_hz = note_freq(bass_root)
        # Bouncy arcade octave bass
        for step in range(8):
            mult = 1.0 if step % 2 == 0 else 2.0
            add_bass_note(buf, t_bar + step * eighth, eighth * 0.65, root_hz * mult, 0.19, drive=1.2)

        # Sparkling 16th-note gold-coin arpeggio
        for step in range(16):
            nn = arp_notes[step % len(arp_notes)]
            add_arp_pluck(buf, t_bar + step * sixteenth, sixteenth * 0.7, note_freq(nn), 0.085, duty=0.5, bright=0.9)
            if step % 4 == 0:
                add_bell_chime(buf, t_bar + step * sixteenth, 0.25, note_freq(nn) * 2.0, 0.07)

        # Upbeat arcade groove
        for step in range(8):
            t_s = t_bar + step * eighth
            if step in (0, 4):
                add_kick(buf, t_s, 0.19)
            if step in (2, 6):
                add_snare(buf, t_s, 0.12, rng)
            add_hat(buf, t_s, 0.05, rng)

    for step, n_name, dur_steps in melody:
        add_bell_chime(buf, step * eighth, dur_steps * eighth * 1.1, note_freq(n_name), 0.16)
        add_arp_pluck(buf, step * eighth, dur_steps * eighth * 0.85, note_freq(n_name), 0.11, duty=0.25)

    add_simple_delay(buf, beat * 0.5, feedback=0.22, mix=0.16)
    smooth_loop_seam(buf, 5.0)
    return normalize_buffer(buf, 0.80)


def synth_title_theme() -> List[float]:
    """
    12 bars at 110 BPM (half-time majestic gothic feel) = 26.18 seconds exact.
    Solemn dark-fantasy cathedral organ + deep bass drone + haunted bell arpeggios
    in an A1-A2-B (4+4+4 bar) repeating form.
    """
    bpm = 110.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    buf = make_buffer(bar * 12.0)

    eighth = beat * 0.5
    quarter = beat

    chords = [
        # A section (bars 0-7)
        ("D1", ["D3", "A3", "D4", "F4"]),
        ("C1", ["C3", "G3", "C4", "E4"]),
        ("Bb1", ["Bb2", "F3", "Bb3", "D4"]),
        ("A1", ["A2", "E3", "A3", "C#4"]),
        ("G1", ["G2", "D3", "G3", "Bb3"]),
        ("F1", ["F2", "C3", "F3", "A3"]),
        ("E1", ["E2", "B2", "E3", "G3"]),
        ("A1", ["A2", "E3", "A3", "C#4"]),
        # B section (bars 8-11)
        ("Bb1", ["Bb2", "F3", "Bb3", "D4"]),
        ("C1", ["C3", "G3", "C4", "E4"]),
        ("D1", ["D3", "A3", "D4", "F4"]),
        ("A1", ["A2", "E3", "A3", "C#4"]),
    ]

    melody = [
        # A section (bars 0-7)
        (0, "A4", 4), (4, "F4", 2), (6, "D4", 2),
        (8, "G4", 4), (12, "E4", 4),
        (16, "F4", 4), (20, "D4", 2), (22, "F4", 2),
        (24, "E4", 6), (30, "C#4", 2),
        (32, "Bb4", 4), (36, "A4", 2), (38, "G4", 2),
        (40, "A4", 4), (44, "F4", 4),
        (48, "G4", 4), (52, "E4", 2), (54, "G4", 2),
        (56, "A4", 6), (62, "E4", 2),
        # B section (bars 8-11)
        (64, "D5", 4), (68, "Bb4", 2), (70, "F4", 2),
        (72, "C5", 4), (76, "G4", 2), (78, "E4", 2),
        (80, "A4", 4), (84, "F4", 2), (86, "D4", 2),
        (88, "E4", 4), (92, "C#4", 2), (94, "E4", 2),
    ]

    for b_idx, (drone_root, chord_notes) in enumerate(chords):
        t_bar = b_idx * bar
        # Deep cathedral pedal bass drone
        add_bass_note(buf, t_bar, bar * 0.96, note_freq(drone_root) * 2.0, 0.24, drive=1.4, release=0.25)

        # Full majestic cathedral organ chord
        for cn in chord_notes:
            add_fm_organ_note(buf, t_bar, bar * 0.92, note_freq(cn), 0.085, mod_index=1.4, attack=0.04, release=0.25)

        # Slow haunted bell arpeggio (quarter/eighth)
        for step in range(8):
            nn = chord_notes[step % len(chord_notes)]
            add_bell_chime(buf, t_bar + step * eighth, 0.45, note_freq(nn), 0.065)

    for step, n_name, dur_steps in melody:
        add_fm_organ_note(
            buf,
            step * eighth,
            dur_steps * eighth * 0.94,
            note_freq(n_name),
            0.20,
            mod_index=2.0,
            mod_ratio=2.0,
            attack=0.03,
            release=0.22,
        )

    add_simple_delay(buf, quarter * 1.5, feedback=0.28, mix=0.22)
    smooth_loop_seam(buf, 8.0)
    return normalize_buffer(buf, 0.78)


def synth_blighted_cisterns_theme() -> List[float]:
    """
    The Blighted Cisterns (Floors 5-8): 12 bars at 108 BPM = 26.67 seconds exact.
    Murky, bioluminescent subterranean cavern groove in C Dorian / Phrygian-tinged minor:
    deep pulsing cavern bass, eerie hollow flute melody, dripping water-droplet pings,
    and echoing damp percussion in an A1-A2-B (4+4+4 bar) repeating form.
    """
    bpm = 108.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    buf = make_buffer(bar * 12.0)
    rng = random.Random(404)

    eighth = beat * 0.5
    sixteenth = beat * 0.25

    # 12-bar murky C Dorian / minor progression:
    # A: Cm - Ab - Fm - G7 | Cm - Eb - Db - G7
    # B: Fm - Ab - Dm7b5 - G7
    chords = [
        ("C2", ["C3", "Eb3", "G3", "Bb3"]),
        ("Ab1", ["Ab2", "C3", "Eb3", "G3"]),
        ("F1", ["F2", "Ab2", "C3", "Eb3"]),
        ("G1", ["G2", "B2", "D3", "F3"]),
        ("C2", ["C3", "Eb3", "G3", "D4"]),
        ("Eb2", ["Eb3", "G3", "Bb3", "D4"]),
        ("Db2", ["Db3", "F3", "Ab3", "C4"]),
        ("G1", ["G2", "B2", "D3", "F3"]),
        # B section
        ("F1", ["F2", "Ab2", "C3", "Eb3"]),
        ("Ab1", ["Ab2", "C3", "Eb3", "G3"]),
        ("D2", ["D3", "F3", "Ab3", "C4"]),
        ("G1", ["G2", "B2", "D3", "F3"]),
    ]

    # Haunting hollow flute melody (step in 8th notes, note, duration in 8th notes)
    melody = [
        # A section (bars 0-7)
        (0, "G4", 3), (3, "Eb4", 1), (4, "F4", 2), (6, "D4", 2),
        (8, "Eb4", 4), (12, "C4", 2), (14, "Eb4", 2),
        (16, "F4", 3), (19, "Ab4", 1), (20, "G4", 2), (22, "F4", 2),
        (24, "D4", 4), (28, "B3", 2), (30, "D4", 2),
        (32, "C4", 2), (34, "Eb4", 2), (36, "G4", 2), (38, "A4", 2),
        (40, "Bb4", 3), (43, "G4", 1), (44, "Eb4", 4),
        (48, "F4", 2), (50, "Ab4", 2), (52, "G4", 2), (54, "F4", 2),
        (56, "D4", 4), (60, "G4", 2), (62, "F4", 2),
        # B section (bars 8-11)
        (64, "Ab4", 3), (67, "G4", 1), (68, "F4", 2), (70, "C5", 2),
        (72, "Bb4", 3), (75, "Ab4", 1), (76, "G4", 4),
        (80, "F4", 2), (82, "Ab4", 2), (84, "G4", 2), (86, "F4", 2),
        (88, "D4", 3), (91, "B3", 1), (92, "D4", 2), (94, "F4", 2),
    ]

    drop_pitches = ["C5", "Eb5", "G5", "Bb5", "D5", "F5"]

    for b_idx, (bass_root, arp_notes) in enumerate(chords):
        t_bar = b_idx * bar
        root_hz = note_freq(bass_root)

        # Creeping syncopated subterranean bass
        for step in (0, 3, 4, 6):
            mult = 1.5 if step == 6 else 1.0
            dur = eighth * (1.4 if step in (0, 4) else 0.85)
            add_bass_note(buf, t_bar + step * eighth, dur, root_hz * mult, 0.25, drive=1.45, release=0.11)

        # Damp bioluminescent pad swells
        for cn in arp_notes[:3]:
            add_astral_pad(buf, t_bar, bar * 0.88, note_freq(cn), 0.055)

        # Murky off-beat marimba/pluck arpeggio
        for step in range(16):
            if step in (0, 2, 3, 6, 8, 10, 11, 14):
                nn = arp_notes[(step // 2) % len(arp_notes)]
                add_arp_pluck(buf, t_bar + step * sixteenth, sixteenth * 0.9, note_freq(nn), 0.075, duty=0.42, bright=0.65)

        # Cavernous water-droplet pings on sparse syncopated steps
        for drop_step in (5, 13):
            dp = drop_pitches[(b_idx * 2 + (1 if drop_step == 13 else 0)) % len(drop_pitches)]
            add_water_drop(buf, t_bar + drop_step * sixteenth, note_freq(dp), 0.12)

        # Damp cavern percussion (syncopated murky groove)
        for step in range(8):
            t_s = t_bar + step * eighth
            if step in (0, 3, 4):
                add_kick(buf, t_s, 0.22 if step in (0, 4) else 0.15)
            if step in (2, 6):
                add_snare(buf, t_s, 0.11, rng)
            if step % 2 == 1:
                add_hat(buf, t_s, 0.048, rng)

    # Hollow flute lead
    for step, n_name, dur_steps in melody:
        add_flute_lead(
            buf,
            step * eighth,
            dur_steps * eighth * 0.92,
            note_freq(n_name),
            0.22,
        )

    add_simple_delay(buf, beat * 0.75, feedback=0.30, mix=0.24)
    smooth_loop_seam(buf, 6.0)
    return normalize_buffer(buf, 0.80)


def synth_obsidian_foundry_theme() -> List[float]:
    """
    The Obsidian Foundry (Floors 9-12): 16 bars at 128 BPM = 30.00 seconds exact.
    Heavy volcanic forge march in A Phrygian / Phrygian Dominant:
    pounding industrial bass, clanging metallic anvil strikes, gritty FM brass stabs,
    and relentless smithy percussion in an A-B (8+8 bar) repeating loop.
    """
    bpm = 128.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    buf = make_buffer(bar * 16.0)
    rng = random.Random(505)

    eighth = beat * 0.5
    sixteenth = beat * 0.25

    # 16-bar heavy volcanic A Phrygian progression:
    # A: Am - Bb - Gm - A | Am - Bb - C - E7
    # B: Dm - C - Bb - A  | Dm - Gm - Bb - E7
    chords = [
        ("A1", ["A2", "E3", "A3", "C4"]),
        ("Bb1", ["Bb2", "F3", "Bb3", "D4"]),
        ("G1", ["G2", "D3", "G3", "Bb3"]),
        ("A1", ["A2", "C#3", "E3", "A3"]),
        ("A1", ["A2", "E3", "A3", "C4"]),
        ("Bb1", ["Bb2", "F3", "Bb3", "D4"]),
        ("C2", ["C3", "G3", "C4", "E4"]),
        ("E1", ["E2", "G#2", "B2", "E3"]),
        # B section
        ("D1", ["D2", "A2", "D3", "F3"]),
        ("C2", ["C3", "G3", "C4", "E4"]),
        ("Bb1", ["Bb2", "F3", "Bb3", "D4"]),
        ("A1", ["A2", "C#3", "E3", "A3"]),
        ("D1", ["D2", "A2", "D3", "F3"]),
        ("G1", ["G2", "D3", "G3", "Bb3"]),
        ("Bb1", ["Bb2", "F3", "Bb3", "D4"]),
        ("E1", ["E2", "G#2", "B2", "E3"]),
    ]

    # Bold menacing FM brass lead
    melody = [
        # A section (bars 0-7)
        (0, "A4", 3), (3, "Bb4", 1), (4, "A4", 2), (6, "E4", 2),
        (8, "F4", 3), (11, "G4", 1), (12, "F4", 2), (14, "D4", 2),
        (16, "G4", 2), (18, "F4", 2), (20, "E4", 2), (22, "D4", 2),
        (24, "E4", 4), (28, "C#4", 2), (30, "E4", 2),
        (32, "A4", 2), (34, "C5", 2), (36, "Bb4", 2), (38, "A4", 2),
        (40, "F4", 2), (42, "G4", 2), (44, "Bb4", 2), (46, "A4", 2),
        (48, "G4", 3), (51, "A4", 1), (52, "G4", 2), (54, "E4", 2),
        (56, "E4", 4), (60, "G#4", 2), (62, "B4", 2),
        # B section (bars 8-15)
        (64, "D5", 3), (67, "C5", 1), (68, "A4", 2), (70, "F4", 2),
        (72, "G4", 3), (75, "A4", 1), (76, "G4", 2), (78, "E4", 2),
        (80, "F4", 2), (82, "G4", 2), (84, "Bb4", 2), (86, "A4", 2),
        (88, "A4", 4), (92, "E4", 2), (94, "C#4", 2),
        (96, "D4", 2), (98, "F4", 2), (100, "A4", 2), (102, "D5", 2),
        (104, "Bb4", 2), (106, "A4", 2), (108, "G4", 2), (110, "F4", 2),
        (112, "F4", 3), (115, "G4", 1), (116, "Bb4", 2), (118, "A4", 2),
        (120, "G#4", 4), (124, "B4", 2), (126, "E4", 2),
    ]

    for b_idx, (bass_root, arp_notes) in enumerate(chords):
        t_bar = b_idx * bar
        root_hz = note_freq(bass_root)

        # Heavy stomping industrial 8th-note bass
        for step in range(8):
            if step in (0, 1, 3, 4, 6, 7):
                mult = 2.0 if step == 7 else 1.0
                add_bass_note(buf, t_bar + step * eighth, eighth * 0.78, root_hz * mult, 0.27, drive=2.3, release=0.06)

        # Low brass power-chord hits on beat 1 and beat 3.5
        for cn in arp_notes[:2]:
            add_brass_stab(buf, t_bar, beat * 0.9, note_freq(cn), 0.11, drive=1.9)
            add_brass_stab(buf, t_bar + 3.0 * beat, beat * 0.75, note_freq(cn), 0.09, drive=1.9)

        # Driving molten 16th-note metallic arp
        for step in range(16):
            if step % 2 == 0 or step in (7, 15):
                nn = arp_notes[step % len(arp_notes)]
                add_arp_pluck(buf, t_bar + step * sixteenth, sixteenth * 0.72, note_freq(nn), 0.08, duty=0.18, bright=1.15)

        # Signature Forge Anvil strikes on beats 2 and 4 (alternating pitch slightly)
        add_anvil_clang(buf, t_bar + 1.0 * beat, 0.19, pitch_scale=1.0)
        add_anvil_clang(buf, t_bar + 3.0 * beat, 0.21, pitch_scale=0.92 if b_idx % 2 == 0 else 1.08)

        # Pounding industrial percussion
        for step in range(8):
            t_s = t_bar + step * eighth
            if step in (0, 3, 4, 6):
                add_kick(buf, t_s, 0.26 if step in (0, 4) else 0.19)
            if step in (2, 6):
                add_snare(buf, t_s, 0.16, rng)
            add_hat(buf, t_s, 0.06 if step % 2 == 0 else 0.035, rng)

    # Gritty FM brass melody
    for step, n_name, dur_steps in melody:
        add_brass_stab(
            buf,
            step * eighth,
            dur_steps * eighth * 0.88,
            note_freq(n_name),
            0.20,
            drive=1.8,
        )

    add_simple_delay(buf, beat * 0.5, feedback=0.18, mix=0.13)
    smooth_loop_seam(buf, 5.0)
    return normalize_buffer(buf, 0.82)


def synth_astral_sanctum_theme() -> List[float]:
    """
    The Astral Sanctum (Floors 13-16): 12 bars at 112 BPM = 25.71 seconds exact.
    Ethereal, eldritch arcane wizardry in F# minor / mystical Dorian:
    shimmering detuned cosmic pads, cascading starry celesta arpeggios,
    glassy bell-synth lead, and hypnotic pulsing arcane bass in an A1-A2-B (4+4+4 bar) loop.
    """
    bpm = 112.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    buf = make_buffer(bar * 12.0)
    rng = random.Random(606)

    eighth = beat * 0.5
    sixteenth = beat * 0.25

    # 12-bar mystical F# minor progression:
    # A: F#m - Dmaj7 - Bm7 - C#7 | F#m - E - Dmaj7 - C#7
    # B: A - E - Bm7 - C#7
    chords = [
        ("F#2", ["F#3", "A3", "C#4", "F#4", "A4"]),
        ("D2", ["D3", "F#3", "A3", "C#4", "F#4"]),
        ("B1", ["B2", "D3", "F#3", "A3", "D4"]),
        ("C#2", ["C#3", "F3", "G#3", "B3", "F4"]),
        ("F#2", ["F#3", "A3", "C#4", "E4", "A4"]),
        ("E2", ["E3", "G#3", "B3", "E4", "G#4"]),
        ("D2", ["D3", "F#3", "A3", "C#4", "E4"]),
        ("C#2", ["C#3", "F3", "G#3", "C#4", "F4"]),
        # B section
        ("A1", ["A2", "C#3", "E3", "A3", "C#4"]),
        ("E2", ["E3", "G#3", "B3", "E4", "G#4"]),
        ("B1", ["B2", "D3", "F#3", "A3", "D4"]),
        ("C#2", ["C#3", "F3", "G#3", "B3", "F4"]),
    ]

    # Floating arcane melody (layered glass bell + ethereal organ)
    melody = [
        # A section (bars 0-7)
        (0, "C#5", 3), (3, "A4", 1), (4, "F#4", 2), (6, "G#4", 2),
        (8, "A4", 4), (12, "F#4", 2), (14, "A4", 2),
        (16, "B4", 3), (19, "D5", 1), (20, "C#5", 2), (22, "B4", 2),
        (24, "G#4", 4), (28, "F4", 2), (30, "G#4", 2),
        (32, "A4", 2), (34, "C#5", 2), (36, "E5", 2), (38, "C#5", 2),
        (40, "B4", 3), (43, "A4", 1), (44, "G#4", 4),
        (48, "F#4", 2), (50, "A4", 2), (52, "C#5", 2), (54, "A4", 2),
        (56, "G#4", 4), (60, "C#5", 4),
        # B section (bars 8-11)
        (64, "E5", 3), (67, "F#5", 1), (68, "E5", 2), (70, "C#5", 2),
        (72, "B4", 3), (75, "C#5", 1), (76, "E5", 2), (78, "B4", 2),
        (80, "D5", 2), (82, "C#5", 2), (84, "B4", 2), (86, "A4", 2),
        (88, "G#4", 4), (92, "B4", 2), (94, "G#4", 2),
    ]

    for b_idx, (bass_root, arp_notes) in enumerate(chords):
        t_bar = b_idx * bar
        root_hz = note_freq(bass_root)

        # Hypnotic octave-pulsing arcane synth bass
        for step in range(8):
            mult = 1.0 if step % 2 == 0 else 2.0
            add_bass_note(buf, t_bar + step * eighth, eighth * 0.72, root_hz * mult * 0.5, 0.21, drive=1.25, release=0.09)

        # Lush shimmering cosmic pad chord
        for cn in arp_notes[:4]:
            add_astral_pad(buf, t_bar, bar * 0.94, note_freq(cn), 0.068)

        # Cascading starry 16th-note celesta arpeggio
        for step in range(16):
            nn = arp_notes[step % len(arp_notes)]
            hz = note_freq(nn)
            add_arp_pluck(buf, t_bar + step * sixteenth, sixteenth * 0.85, hz, 0.065, duty=0.5, bright=0.8)
            if step % 2 == 0:
                add_bell_chime(buf, t_bar + step * sixteenth, 0.28, hz * 2.0, 0.045)

        # Crisp hypnotic astral percussion
        for step in range(8):
            t_s = t_bar + step * eighth
            if step in (0, 4):
                add_kick(buf, t_s, 0.19)
            if step in (2, 6):
                add_snare(buf, t_s, 0.10, rng)
            add_hat(buf, t_s, 0.052 if step % 2 == 1 else 0.030, rng)

    # Glassy ethereal lead
    for step, n_name, dur_steps in melody:
        hz = note_freq(n_name)
        add_bell_chime(buf, step * eighth, dur_steps * eighth * 1.15, hz, 0.14)
        add_fm_organ_note(
            buf,
            step * eighth,
            dur_steps * eighth * 0.92,
            hz,
            0.13,
            mod_index=1.1,
            mod_ratio=3.0,
            attack=0.025,
            release=0.18,
        )

    add_simple_delay(buf, beat * 0.75, feedback=0.28, mix=0.22)
    smooth_loop_seam(buf, 6.0)
    return normalize_buffer(buf, 0.80)


def synth_ashen_ossuary_theme() -> List[float]:
    """
    The Ashen Ossuary (Floors 17-20): 16 bars at 132 BPM = 29.09 seconds exact.
    High-stakes gothic Danse Macabre in B harmonic minor:
    rattling bone-xylophone ostinato, solemn cathedral organ, galloping dark bass,
    and urgent climactic percussion leading up to the Bone Dragon (A-B 8+8 bar loop).
    """
    bpm = 132.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    buf = make_buffer(bar * 16.0)
    rng = random.Random(707)

    eighth = beat * 0.5
    sixteenth = beat * 0.25

    # 16-bar urgent B harmonic minor progression:
    # A: Bm - G - Em - F#7 | Bm - A - G - F#7
    # B: Em - A - D - G    | C#dim7 - F#7 - G - F#7
    chords = [
        ("B1", ["B2", "D3", "F#3", "B3"]),
        ("G1", ["G2", "B2", "D3", "G3"]),
        ("E1", ["E2", "G2", "B2", "E3"]),
        ("F#1", ["F#2", "A#2", "C#3", "F#3"]),
        ("B1", ["B2", "D3", "F#3", "B3"]),
        ("A1", ["A2", "C#3", "E3", "A3"]),
        ("G1", ["G2", "B2", "D3", "F#3"]),
        ("F#1", ["F#2", "A#2", "C#3", "E3"]),
        # B section
        ("E1", ["E2", "G2", "B2", "E3"]),
        ("A1", ["A2", "C#3", "E3", "A3"]),
        ("D2", ["D3", "F#3", "A3", "D4"]),
        ("G1", ["G2", "B2", "D3", "G3"]),
        ("C#2", ["C#3", "E3", "G3", "B3"]),
        ("F#1", ["F#2", "A#2", "C#3", "F#3"]),
        ("G1", ["G2", "B2", "D3", "G3"]),
        ("F#1", ["F#2", "A#2", "C#3", "E3"]),
    ]

    # Dramatic soaring gothic lead
    melody = [
        # A section (bars 0-7)
        (0, "F#4", 2), (2, "B4", 2), (4, "D5", 2), (6, "C#5", 2),
        (8, "B4", 3), (11, "A4", 1), (12, "G4", 2), (14, "B4", 2),
        (16, "E4", 2), (18, "G4", 2), (20, "B4", 2), (22, "A4", 2),
        (24, "F#4", 4), (28, "A#4", 2), (30, "C#5", 2),
        (32, "D5", 2), (34, "C#5", 2), (36, "B4", 2), (38, "F#4", 2),
        (40, "A4", 2), (42, "G4", 2), (44, "F#4", 2), (46, "E4", 2),
        (48, "G4", 3), (51, "F#4", 1), (52, "D4", 2), (54, "G4", 2),
        (56, "F#4", 4), (60, "A#4", 4),
        # B section (bars 8-15)
        (64, "E5", 2), (66, "D5", 2), (68, "B4", 2), (70, "G4", 2),
        (72, "C#5", 2), (74, "B4", 2), (76, "A4", 2), (78, "G4", 2),
        (80, "F#4", 2), (82, "A4", 2), (84, "D5", 2), (86, "F#5", 2),
        (88, "D5", 3), (91, "C#5", 1), (92, "B4", 4),
        (96, "C#5", 2), (98, "B4", 2), (100, "A4", 2), (102, "G4", 2),
        (104, "F#4", 2), (106, "A#4", 2), (108, "C#5", 2), (110, "E5", 2),
        (112, "D5", 2), (114, "B4", 2), (116, "G4", 2), (118, "B4", 2),
        (120, "A#4", 4), (124, "C#5", 2), (126, "A#4", 2),
    ]

    for b_idx, (bass_root, arp_notes) in enumerate(chords):
        t_bar = b_idx * bar
        root_hz = note_freq(bass_root)

        # Urgent galloping gothic bass
        for step in range(16):
            if step in (0, 2, 3, 4, 6, 8, 10, 11, 12, 14):
                mult = 2.0 if step in (3, 11) else 1.0
                add_bass_note(buf, t_bar + step * sixteenth, sixteenth * 0.85, root_hz * mult, 0.24, drive=2.0, release=0.06)

        # Dark cathedral organ swells
        for cn in arp_notes[:3]:
            add_fm_organ_note(buf, t_bar, bar * 0.90, note_freq(cn), 0.062, mod_index=1.7, attack=0.02, release=0.14)

        # Rattling bone-xylophone Danse Macabre 16th-note ostinato
        for step in range(16):
            nn = arp_notes[(step * 3) % len(arp_notes)]
            hz = note_freq(nn) * 2.0
            accent = 0.14 if step % 4 == 0 else 0.09
            add_bone_xylophone(buf, t_bar + step * sixteenth, hz, accent)

        # Climactic urgent percussion
        for step in range(8):
            t_s = t_bar + step * eighth
            if step in (0, 1, 4, 6):
                add_kick(buf, t_s, 0.24 if step in (0, 4) else 0.17)
            if step in (2, 6):
                add_snare(buf, t_s, 0.15, rng)
            add_hat(buf, t_s, 0.058 if step % 2 == 0 else 0.038, rng)

    # Soaring dramatic organ + harp-pluck doubled lead
    for step, n_name, dur_steps in melody:
        hz = note_freq(n_name)
        add_fm_organ_note(
            buf,
            step * eighth,
            dur_steps * eighth * 0.92,
            hz,
            0.19,
            mod_index=2.4,
            mod_ratio=2.0,
            attack=0.012,
            release=0.12,
        )
        add_bone_xylophone(buf, step * eighth, hz * 2.0, 0.07)

    add_simple_delay(buf, beat * 0.5, feedback=0.22, mix=0.16)
    smooth_loop_seam(buf, 5.0)
    return normalize_buffer(buf, 0.82)


# ---------------------------------------------------------------------------
# Sound Effects (23 crisp dark-fantasy retro SFX)
# ---------------------------------------------------------------------------

def sfx_spear_throw() -> List[float]:
    buf = make_buffer(0.22)
    rng = random.Random(1001)
    inv_sr = 1.0 / SAMPLE_RATE
    lp = 0.0
    phase = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        # Air whoosh + wooden/tusk pitch sweep
        noise = rng.uniform(-1.0, 1.0)
        cutoff = 0.08 + 0.35 * math.exp(-t * 14.0)
        lp += cutoff * (noise - lp)
        f = 520.0 * math.exp(-t * 9.0) + 140.0
        phase += TWO_PI * f * inv_sr
        env = math.sin(min(1.0, t / 0.025) * math.pi * 0.5) * math.exp(-t * 14.0)
        buf[i] = (0.62 * lp + 0.38 * math.sin(phase)) * env
    fade_edges(buf)
    return normalize_buffer(buf, 0.82)


def sfx_club_smash() -> List[float]:
    buf = make_buffer(0.28)
    rng = random.Random(1002)
    inv_sr = 1.0 / SAMPLE_RATE
    phase = 0.0
    lp = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        f = 190.0 * math.exp(-t * 18.0) + 42.0
        phase += TWO_PI * f * inv_sr
        thud = soft_clip(math.sin(phase) * 1.8, 1.8) * math.exp(-t * 12.0)
        noise = rng.uniform(-1.0, 1.0)
        lp += 0.28 * (noise - lp)
        crunch = lp * math.exp(-t * 20.0)
        buf[i] = 0.68 * thud + 0.45 * crunch
    fade_edges(buf, 1.0, 8.0)
    return normalize_buffer(buf, 0.88)


def sfx_stone_shard() -> List[float]:
    buf = make_buffer(0.18)
    rng = random.Random(1003)
    inv_sr = 1.0 / SAMPLE_RATE
    prev = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        noise = rng.uniform(-1.0, 1.0)
        hp = noise - prev * 0.7
        prev = noise
        # Crystalline stone clink (inharmonic FM partials)
        clink = (
            math.sin(TWO_PI * 1480.0 * t + 1.5 * math.sin(TWO_PI * 2210.0 * t)) * 0.5
            + math.sin(TWO_PI * 860.0 * t) * 0.5
        ) * math.exp(-t * 28.0)
        snap = hp * math.exp(-t * 38.0)
        buf[i] = 0.55 * clink + 0.50 * snap
    fade_edges(buf, 1.0, 5.0)
    return normalize_buffer(buf, 0.82)


def sfx_imp_fire() -> List[float]:
    buf = make_buffer(0.24)
    rng = random.Random(1004)
    inv_sr = 1.0 / SAMPLE_RATE
    lp = 0.0
    phase = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        noise = rng.uniform(-1.0, 1.0)
        lp += 0.32 * (noise - lp)
        f = 780.0 * math.exp(-t * 11.0) + 210.0
        phase += TWO_PI * f * inv_sr
        mod = math.sin(TWO_PI * 120.0 * t) * 2.5
        flame = math.sin(phase + mod) * math.exp(-t * 13.0)
        crackle = (noise - lp) * math.exp(-t * 16.0)
        buf[i] = 0.52 * flame + 0.48 * crackle
    fade_edges(buf, 1.5, 6.0)
    return normalize_buffer(buf, 0.82)


def sfx_dagger_throw() -> List[float]:
    buf = make_buffer(0.14)
    rng = random.Random(1005)
    inv_sr = 1.0 / SAMPLE_RATE
    phase = 0.0
    prev = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        f = 2200.0 * math.exp(-t * 22.0) + 650.0
        phase += TWO_PI * f * inv_sr
        zing = math.sin(phase + 0.8 * math.sin(phase * 2.7)) * math.exp(-t * 24.0)
        noise = rng.uniform(-1.0, 1.0)
        hp = (noise - prev) * 0.35 * math.exp(-t * 32.0)
        prev = noise
        buf[i] = 0.65 * zing + 0.35 * hp
    fade_edges(buf, 1.0, 4.0)
    return normalize_buffer(buf, 0.80)


def sfx_melee_swing() -> List[float]:
    buf = make_buffer(0.18)
    rng = random.Random(1006)
    inv_sr = 1.0 / SAMPLE_RATE
    lp = 0.0
    phase = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        env = math.sin(min(1.0, t / 0.035) * math.pi * 0.5) * math.exp(-t * 18.0)
        noise = rng.uniform(-1.0, 1.0)
        lp += (0.12 + 0.30 * env) * (noise - lp)
        f = 420.0 - 220.0 * (t / 0.18)
        phase += TWO_PI * max(80.0, f) * inv_sr
        buf[i] = (0.72 * lp + 0.28 * math.sin(phase)) * env
    fade_edges(buf, 1.0, 5.0)
    return normalize_buffer(buf, 0.80)


def sfx_door_unlock() -> List[float]:
    buf = make_buffer(0.45)
    rng = random.Random(1007)
    inv_sr = 1.0 / SAMPLE_RATE
    # Heavy stone/iron clunk at t=0
    for i in range(int(0.12 * SAMPLE_RATE)):
        t = i * inv_sr
        clunk = math.sin(TWO_PI * (140.0 * math.exp(-t * 20.0) + 55.0) * t) * math.exp(-t * 22.0)
        grit = rng.uniform(-1.0, 1.0) * 0.25 * math.exp(-t * 30.0)
        buf[i] += 0.7 * clunk + grit
    # Arcane unlock two-note chime
    add_bell_chime(buf, 0.08, 0.30, note_freq("A4"), 0.45, wrap=False)
    add_bell_chime(buf, 0.18, 0.26, note_freq("E5"), 0.55, wrap=False)
    fade_edges(buf, 1.0, 10.0)
    return normalize_buffer(buf, 0.84)


def sfx_gold_pickup() -> List[float]:
    buf = make_buffer(0.28)
    # Classic arcade B5 -> E6 coin sparkle
    add_bell_chime(buf, 0.00, 0.14, note_freq("B5"), 0.55, wrap=False)
    add_bell_chime(buf, 0.07, 0.21, note_freq("E6"), 0.65, wrap=False)
    fade_edges(buf, 1.0, 8.0)
    return normalize_buffer(buf, 0.82)


def sfx_food_eat() -> List[float]:
    buf = make_buffer(0.32)
    rng = random.Random(1009)
    inv_sr = 1.0 / SAMPLE_RATE
    # Quick crisp bite crunch
    for i in range(int(0.08 * SAMPLE_RATE)):
        t = i * inv_sr
        buf[i] += rng.uniform(-1.0, 1.0) * 0.28 * math.exp(-t * 42.0)
    # Warm restorative ascending triad (D4 -> F#4 -> A4 -> D5)
    for idx, nn in enumerate(["D4", "F#4", "A4", "D5"]):
        add_arp_pluck(buf, 0.03 + idx * 0.05, 0.11, note_freq(nn), 0.35, duty=0.5, bright=0.7, wrap=False)
    fade_edges(buf, 1.0, 8.0)
    return normalize_buffer(buf, 0.82)


def sfx_food_shot_sting() -> List[float]:
    """Comedic shattered-flask glass clink + downward retro womp-womp sting."""
    buf = make_buffer(0.46)
    rng = random.Random(1010)
    inv_sr = 1.0 / SAMPLE_RATE
    # Shattered flask glass tinkles
    for offset, freq in ((0.0, 2650.0), (0.025, 3180.0), (0.055, 2240.0)):
        add_bell_chime(buf, offset, 0.10, freq, 0.28, wrap=False)
    # Comedic downward pitch slide ("womp")
    phase = 0.0
    s0 = int(0.05 * SAMPLE_RATE)
    for i in range(s0, len(buf)):
        t = (i - s0) * inv_sr
        f = 420.0 * (0.42 ** (t / 0.36))
        phase += TWO_PI * f * inv_sr
        env = adsr(t, 0.32, 0.01, 0.06, 0.7, 0.08)
        womp = soft_clip(math.sin(phase) + 0.45 * math.sin(phase * 2.0), 1.5)
        buf[i] += womp * env * 0.55 + rng.uniform(-1.0, 1.0) * 0.08 * math.exp(-t * 25.0)
    fade_edges(buf, 1.0, 10.0)
    return normalize_buffer(buf, 0.84)


def sfx_low_hp_chime() -> List[float]:
    """Urgent but clean retro two-pulse health warning chime."""
    buf = make_buffer(0.36)
    for start, freq in ((0.0, note_freq("A5")), (0.14, note_freq("E5"))):
        add_arp_pluck(buf, start, 0.09, freq, 0.50, duty=0.35, bright=0.85, wrap=False)
        add_bell_chime(buf, start, 0.14, freq, 0.30, wrap=False)
    fade_edges(buf, 1.0, 8.0)
    return normalize_buffer(buf, 0.80)


def sfx_reaper_sting() -> List[float]:
    """Dramatic dark-fantasy organ tritone chord + eerie descending spectral wail."""
    buf = make_buffer(0.95)
    inv_sr = 1.0 / SAMPLE_RATE
    # Ominous D + Ab tritone cathedral organ stab
    for nn, amp in (("D2", 0.32), ("Ab2", 0.28), ("D3", 0.24), ("Ab3", 0.22), ("F4", 0.16)):
        add_fm_organ_note(buf, 0.0, 0.65, note_freq(nn), amp, mod_index=2.8, attack=0.015, release=0.28, wrap=False)
    # Eerie spectral wail with vibrato
    phase = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        vib = 18.0 * math.sin(TWO_PI * 6.5 * t)
        f = 740.0 * math.exp(-t * 1.1) + 210.0 + vib
        phase += TWO_PI * f * inv_sr
        env = adsr(t, 0.70, 0.08, 0.15, 0.55, 0.24)
        buf[i] += math.sin(phase) * env * 0.24
    fade_edges(buf, 2.0, 15.0)
    return normalize_buffer(buf, 0.86)


def sfx_potion_blast() -> List[float]:
    """Booming arcane shockwave + shimmering magical burst."""
    buf = make_buffer(0.55)
    rng = random.Random(1013)
    inv_sr = 1.0 / SAMPLE_RATE
    phase = 0.0
    lp = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        f = 240.0 * math.exp(-t * 10.0) + 38.0
        phase += TWO_PI * f * inv_sr
        boom = soft_clip(math.sin(phase) * 1.8, 1.7) * math.exp(-t * 6.5)
        noise = rng.uniform(-1.0, 1.0)
        lp += (0.06 + 0.35 * math.exp(-t * 8.0)) * (noise - lp)
        whoosh = lp * math.exp(-t * 5.5)
        buf[i] = 0.60 * boom + 0.45 * whoosh
    # Arcane sparkle chord on top
    for idx, nn in enumerate(["D5", "A5", "D6", "F6"]):
        add_bell_chime(buf, 0.02 + idx * 0.035, 0.34, note_freq(nn), 0.20, wrap=False)
    fade_edges(buf, 1.0, 14.0)
    return normalize_buffer(buf, 0.88)


def sfx_bomb_explode() -> List[float]:
    """Punchy grenade detonation: sharp crack, deep sub-bass concussion, roaring blast wave, and debris tail."""
    dur = 0.72
    buf = make_buffer(dur)
    rng = random.Random(1023)
    inv_sr = 1.0 / SAMPLE_RATE

    sub_phase = 0.0
    lp_roar = 0.0
    lp_rumble = 0.0
    lp_debris = 0.0
    prev_noise = 0.0

    # Irregular debris/shrapnel crackle bursts riding over the blast tail
    crackle_times = (0.055, 0.095, 0.145, 0.210, 0.285, 0.370)

    for i in range(len(buf)):
        t = i * inv_sr
        white = rng.uniform(-1.0, 1.0)
        hp = white - prev_noise * 0.85
        prev_noise = white

        # 1. Sharp initial detonation crack (0 - 45ms)
        crack_env = math.exp(-t * 68.0)
        crack = soft_clip((hp * 0.85 + white * 0.45) * 2.2, 1.8) * crack_env

        # 2. Deep sub-bass concussion thump (rapid pitch drop 165 Hz -> 30 Hz)
        sub_f = 135.0 * math.exp(-t * 22.0) + 30.0
        sub_phase += TWO_PI * sub_f * inv_sr
        sub_env = math.exp(-t * 7.5)
        sub = soft_clip(math.sin(sub_phase) * 1.9 + 0.35 * math.sin(sub_phase * 0.5), 1.6) * sub_env

        # 3. Roaring fireball blast wave (sweeping low-pass filtered noise)
        roar_cutoff = 0.04 + 0.48 * math.exp(-t * 6.5)
        lp_roar += roar_cutoff * (white - lp_roar)
        roar_attack = min(1.0, t / 0.008)
        roar_env = roar_attack * math.exp(-t * 4.8)
        roar = soft_clip(lp_roar * 2.6, 1.5) * roar_env

        # 4. Dark low-end explosion rumble tail
        lp_rumble += 0.045 * (white - lp_rumble)
        rumble_env = min(1.0, t / 0.025) * math.exp(-t * 3.4)
        rumble = lp_rumble * 2.4 * rumble_env

        # 5. Scattered stone/shrapnel crackle pops
        lp_debris += 0.32 * (hp - lp_debris)
        debris = 0.0
        for ct in crackle_times:
            dt = t - ct
            if 0.0 <= dt < 0.05:
                debris += lp_debris * math.exp(-dt * 75.0) * 0.42

        sig = 0.55 * crack + 0.62 * sub + 0.68 * roar + 0.48 * rumble + debris
        buf[i] = soft_clip(sig, 1.35)

    # Subtle dungeon stone slapback reflection (38ms and 82ms, low-passed)
    n = len(buf)
    d1 = int(0.038 * SAMPLE_RATE)
    d2 = int(0.082 * SAMPLE_RATE)
    wet = [0.0] * n
    echo_lp = 0.0
    for i in range(n):
        src = 0.0
        if i >= d1:
            src += buf[i - d1] * 0.24
        if i >= d2:
            src += buf[i - d2] * 0.13
        echo_lp += 0.18 * (src - echo_lp)
        wet[i] = echo_lp
    for i in range(n):
        buf[i] += wet[i]

    fade_edges(buf, 0.8, 25.0)
    return normalize_buffer(buf, 0.90)


def sfx_generator_crack() -> List[float]:
    """Brittle bone/stone fracture crunch + hollow knock."""
    buf = make_buffer(0.22)
    rng = random.Random(1014)
    inv_sr = 1.0 / SAMPLE_RATE
    prev = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        noise = rng.uniform(-1.0, 1.0)
        hp = noise - prev * 0.6
        prev = noise
        knock = math.sin(TWO_PI * (310.0 * math.exp(-t * 18.0) + 95.0) * t) * math.exp(-t * 20.0)
        crack1 = hp * math.exp(-t * 35.0)
        crack2 = hp * math.exp(-max(0.0, t - 0.045) * 40.0) if t > 0.045 else 0.0
        buf[i] = 0.50 * knock + 0.45 * crack1 + 0.35 * crack2
    fade_edges(buf, 1.0, 6.0)
    return normalize_buffer(buf, 0.84)


def sfx_generator_break() -> List[float]:
    """Shattering collapse + low rumble + triumphant dark chime."""
    buf = make_buffer(0.58)
    rng = random.Random(1015)
    inv_sr = 1.0 / SAMPLE_RATE
    lp = 0.0
    phase = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        f = 160.0 * math.exp(-t * 8.0) + 34.0
        phase += TWO_PI * f * inv_sr
        rumble = soft_clip(math.sin(phase) * 1.6, 1.6) * math.exp(-t * 5.0)
        noise = rng.uniform(-1.0, 1.0)
        lp += 0.24 * (noise - lp)
        debris = (noise * 0.5 + lp * 0.5) * math.exp(-t * 7.5)
        buf[i] = 0.55 * rumble + 0.45 * debris
    for idx, nn in enumerate(["D4", "A4", "D5"]):
        add_bell_chime(buf, 0.04 + idx * 0.05, 0.35, note_freq(nn), 0.22, wrap=False)
    fade_edges(buf, 1.0, 14.0)
    return normalize_buffer(buf, 0.88)


def sfx_revive() -> List[float]:
    """Uplifting arcane ascending arpeggio shimmer."""
    buf = make_buffer(0.68)
    notes = ["D4", "F#4", "A4", "D5", "F#5", "A5"]
    for idx, nn in enumerate(notes):
        t0 = idx * 0.065
        add_bell_chime(buf, t0, 0.38, note_freq(nn), 0.32, wrap=False)
        add_fm_organ_note(buf, t0, 0.16, note_freq(nn), 0.18, mod_index=1.5, attack=0.01, release=0.14, wrap=False)
    fade_edges(buf, 2.0, 15.0)
    return normalize_buffer(buf, 0.84)


def sfx_hero_hurt() -> List[float]:
    """Punchy retro damage thump + descending grit."""
    buf = make_buffer(0.24)
    rng = random.Random(1017)
    inv_sr = 1.0 / SAMPLE_RATE
    phase = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        f = 280.0 * math.exp(-t * 14.0) + 75.0
        phase += TWO_PI * f * inv_sr
        sq = 1.0 if math.sin(phase) >= 0.0 else -1.0
        sig = (0.55 * math.sin(phase) + 0.30 * sq + 0.25 * rng.uniform(-1.0, 1.0)) * math.exp(-t * 13.0)
        buf[i] = soft_clip(sig, 1.5)
    fade_edges(buf, 1.0, 8.0)
    return normalize_buffer(buf, 0.85)


def sfx_hero_death() -> List[float]:
    """Solemn descending dark-fantasy defeat cadence."""
    buf = make_buffer(0.95)
    notes = [("D4", 0.0, 0.20), ("C4", 0.18, 0.20), ("Bb3", 0.36, 0.20), ("A3", 0.54, 0.38)]
    for nn, start, dur in notes:
        add_fm_organ_note(buf, start, dur, note_freq(nn), 0.35, mod_index=2.2, attack=0.01, release=0.18, wrap=False)
        add_bass_note(buf, start, dur, note_freq(nn) * 0.5, 0.25, drive=1.5, release=0.15, wrap=False)
    fade_edges(buf, 2.0, 16.0)
    return normalize_buffer(buf, 0.85)


def sfx_enemy_die() -> List[float]:
    """Crisp arcade spectral puff + quick descending synth pop."""
    buf = make_buffer(0.20)
    rng = random.Random(1019)
    inv_sr = 1.0 / SAMPLE_RATE
    phase = 0.0
    lp = 0.0
    for i in range(len(buf)):
        t = i * inv_sr
        f = 580.0 * math.exp(-t * 18.0) + 90.0
        phase += TWO_PI * f * inv_sr
        pop = math.sin(phase) * math.exp(-t * 18.0)
        noise = rng.uniform(-1.0, 1.0)
        lp += 0.22 * (noise - lp)
        puff = lp * math.exp(-t * 15.0)
        buf[i] = 0.55 * pop + 0.45 * puff
    fade_edges(buf, 1.0, 6.0)
    return normalize_buffer(buf, 0.80)


def sfx_floor_exit() -> List[float]:
    """Mystical dungeon warp / staircase transition arpeggio."""
    buf = make_buffer(0.62)
    notes = ["D4", "A4", "F5", "A5", "D6"]
    for idx, nn in enumerate(notes):
        add_bell_chime(buf, idx * 0.06, 0.35, note_freq(nn), 0.32, wrap=False)
        add_arp_pluck(buf, idx * 0.06, 0.14, note_freq(nn) * 0.5, 0.22, duty=0.3, wrap=False)
    fade_edges(buf, 2.0, 14.0)
    return normalize_buffer(buf, 0.84)


def sfx_ui_click() -> List[float]:
    """Crisp minimal retro menu tick."""
    buf = make_buffer(0.055)
    inv_sr = 1.0 / SAMPLE_RATE
    for i in range(len(buf)):
        t = i * inv_sr
        env = math.exp(-t * 85.0)
        buf[i] = (0.65 * math.sin(TWO_PI * 1180.0 * t) + 0.35 * math.sin(TWO_PI * 2360.0 * t)) * env
    fade_edges(buf, 0.5, 2.0)
    return normalize_buffer(buf, 0.72)


def sfx_ui_confirm() -> List[float]:
    """Affirmative two-note dark-fantasy arcade confirm chime."""
    buf = make_buffer(0.24)
    add_bell_chime(buf, 0.00, 0.12, note_freq("D5"), 0.45, wrap=False)
    add_bell_chime(buf, 0.065, 0.17, note_freq("A5"), 0.55, wrap=False)
    fade_edges(buf, 1.0, 6.0)
    return normalize_buffer(buf, 0.78)


# ---------------------------------------------------------------------------
# Manifest & verification
# ---------------------------------------------------------------------------

MUSIC_TRACKS: List[Tuple[str, Callable[[], List[float]]]] = [
    ("dungeon_theme.wav", synth_dungeon_theme),
    ("blighted_cisterns_theme.wav", synth_blighted_cisterns_theme),
    ("obsidian_foundry_theme.wav", synth_obsidian_foundry_theme),
    ("astral_sanctum_theme.wav", synth_astral_sanctum_theme),
    ("ashen_ossuary_theme.wav", synth_ashen_ossuary_theme),
    ("boss_theme.wav", synth_boss_theme),
    ("treasure_room.wav", synth_treasure_room),
    ("title_theme.wav", synth_title_theme),
]

SFX_ASSETS: List[Tuple[str, Callable[[], List[float]]]] = [
    ("spear_throw.wav", sfx_spear_throw),
    ("club_smash.wav", sfx_club_smash),
    ("stone_shard.wav", sfx_stone_shard),
    ("imp_fire.wav", sfx_imp_fire),
    ("dagger_throw.wav", sfx_dagger_throw),
    ("melee_swing.wav", sfx_melee_swing),
    ("door_unlock.wav", sfx_door_unlock),
    ("gold_pickup.wav", sfx_gold_pickup),
    ("food_eat.wav", sfx_food_eat),
    ("food_shot_sting.wav", sfx_food_shot_sting),
    ("low_hp_chime.wav", sfx_low_hp_chime),
    ("reaper_sting.wav", sfx_reaper_sting),
    ("potion_blast.wav", sfx_potion_blast),
    ("bomb_explode.wav", sfx_bomb_explode),
    ("generator_crack.wav", sfx_generator_crack),
    ("generator_break.wav", sfx_generator_break),
    ("revive.wav", sfx_revive),
    ("hero_hurt.wav", sfx_hero_hurt),
    ("hero_death.wav", sfx_hero_death),
    ("enemy_die.wav", sfx_enemy_die),
    ("floor_exit.wav", sfx_floor_exit),
    ("ui_click.wav", sfx_ui_click),
    ("ui_confirm.wav", sfx_ui_confirm),
]


def verify_wav(path: Path, is_music: bool) -> Tuple[bool, str]:
    if not path.exists() or path.stat().st_size == 0:
        return False, f"MISSING OR EMPTY: {path}"
    with wave.open(str(path), "rb") as wf:
        ch = wf.getnchannels()
        sw = wf.getsampwidth()
        sr = wf.getframerate()
        frames = wf.getnframes()
        raw = wf.readframes(frames)
    if ch != 1 or sw != 2 or sr != SAMPLE_RATE or frames <= 0:
        return False, f"INVALID HEADER ({ch}ch, {sw*8}-bit, {sr}Hz, {frames} frames): {path}"
    samples = array.array("h")
    samples.frombytes(raw)
    if sys.byteorder != "little":
        samples.byteswap()
    peak = max(abs(s) for s in samples)
    clipped = sum(1 for s in samples if abs(s) >= MAX_INT16)
    rms = math.sqrt(sum(s * s for s in samples) / len(samples))
    peak_db = 20.0 * math.log10(max(1, peak) / MAX_INT16)
    rms_db = 20.0 * math.log10(max(1e-6, rms) / MAX_INT16)
    dur = frames / sr
    seam_info = ""
    if is_music:
        seam_diff = abs(samples[0] - samples[-1]) / MAX_INT16
        seam_info = f", seam={seam_diff:.4f}"
    ok = clipped == 0 and peak > 0
    return ok, f"{path.name:<22s} {dur:5.2f}s | peak={peak_db:6.2f} dBFS | rms={rms_db:6.2f} dBFS | clip={clipped}{seam_info}"


def main() -> int:
    repo_root = Path(__file__).resolve().parents[2]
    music_dir = repo_root / "assets" / "audio" / "music"
    sfx_dir = repo_root / "assets" / "audio" / "sfx"

    print(f"Synthesizing Arcane Gauntlet audio assets into {repo_root / 'assets' / 'audio'}...")
    all_ok = True

    print("\n--- Music Tracks ---")
    for filename, fn in MUSIC_TRACKS:
        out_path = music_dir / filename
        samples = fn()
        write_wav(out_path, samples)
        ok, report = verify_wav(out_path, is_music=True)
        print(f"  [{'OK' if ok else 'FAIL'}] {report}")
        all_ok = all_ok and ok

    print("\n--- Sound Effects ---")
    for filename, fn in SFX_ASSETS:
        out_path = sfx_dir / filename
        samples = fn()
        write_wav(out_path, samples)
        ok, report = verify_wav(out_path, is_music=False)
        print(f"  [{'OK' if ok else 'FAIL'}] {report}")
        all_ok = all_ok and ok

    total_files = len(MUSIC_TRACKS) + len(SFX_ASSETS)
    print(f"\nDone: {total_files} WAV files generated. Status: {'ALL OK' if all_ok else 'FAILED'}")
    return 0 if all_ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
