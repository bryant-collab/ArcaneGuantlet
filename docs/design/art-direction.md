# Arcane Gauntlet — Art Direction

> Status: **Visual style locked** (2026-12-05) after reviewing the playable 2.5D mockup.

## Core Visual Style

- **Format:** **2.5D** — a **3D low-poly dungeon environment** paired with **stylized 2D cutout characters and enemies** (similar in presentation to *Cult of the Lamb* or *Don't Starve*).
- **Theme:** **Dark fantasy, no gore.** Moody stone dungeons, flickering torchlight, arcane runes, and eerie monsters — spooky and atmospheric rather than bloody or graphic.
- **No-gore combat feedback:** Hits and deaths use impact flashes, stone pebbles (for the Gargoyle), spectral dust, sparks, embers, and poofs of smoke instead of blood or viscera.

## Environment (3D Low-Poly)

- Modular 3D low-poly stone walls, floors, pillars, doorways, traps, and props built for **Godot 4.7**.
- Stylized painterly stone textures paired with Godot's real-time 3D lighting, biome-themed floor/wall/pillar color & roughness, torch/brazier point lights, soft shadows, and subtle atmospheric fog (see [biomes.md](biomes.md) for per-biome palettes and the Phase 2 texture/prop roadmap).
- **Generators** (Haunted Crypt, Bone Pile, Hell Portal, Goblin Hut, Ritual Circle, Black Obelisk) are 3D low-poly landmarks with glowing emissive accents that visually step down across **3 tiers** as they take damage.

## Characters & Enemies (Stylized 2D Cutouts)

- **Style:** Bold dark ink outlines, painterly dark-fantasy shading, chunky readable silhouettes designed for a shared-screen top-down angled camera with large enemy hordes.
- **Color coding:** Strong player identity colors (**Red** Grokk, **Blue** Vesper, **Yellow** Malachar, **Green** Nyx, **Moonlight Cyan** Mythic) so all five heroes stay easy to track in chaos.
- **Animation:** Dedicated attack/action poses and/or separate weapon/limb layers (club swings, spear throws, dagger slashes, claw swipes, casting, Gargoyle's **Stone Form**, and Mythic's **continuous wing-flap flight** with elevated hover bob and a short, faint moonlight-cyan fairy dust trail) animated in Godot alongside movement hops, directional leans, slash arcs, hit-flashes, and death dissolves.
- **3D Tooling:** Blender 5.2 is available for authoring modular low-poly 3D dungeon pieces, props, and generators exported as `.glb`.

## Tiers & Status Effects (Godot Shaders)

Rather than multiplying sprite sheets, visual variants are driven by shaders and materials:

| Effect | Visual Treatment |
|---|---|
| **Enemy Tiers 1–3** | Shader palette shift, subtle scale bump, and outline/emissive accent per tier |
| **Bloodrage (Troll)** | Fiery red rim glow + pulsing scale aura |
| **Petrify (Gargoyle)** | Desaturated stone-grey shader + frozen pose |
| **Venom Blades (Shadow Elf)** | Sickly green tint + rising toxic motes |
| **Shadowstep / Shadow Cloak** | Semi-transparent dark silhouette fade |
| **Cultist Shade Invisibility** | Flickering translucent ghostly shimmer |
| **Sanctuary Bloom (Sylvan Fairy)** | Soft moonlight-cyan aura shimmer + rising lunar dust motes |
| **Fae Aura (Sylvan Fairy)** | Faint translucent moonlight-cyan ground ring + delicate lunar filigree marking the exact drain-slowdown radius |

## Open Questions
- None for now.
