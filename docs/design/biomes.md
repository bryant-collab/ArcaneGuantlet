# Arcane Gauntlet — Biomes & Environmental Progression

> Status: **Core biome progression & floor hazards locked** (2026-12-11). Phase 1 uses colored walls/pillars, biome lighting/fog, procedural 3D floor splotches/hazards, and enemy/feature weighting. Phase 2 upgrades each biome with dedicated painted textures and Blender props once image-generation assets are authored.

## Campaign & Endless Mapping

The 20-floor campaign divides evenly into **5 biomes of 4 floors each**, creating a vertical descent from a classic stone dungeon down to the **Bone Dragon** finale on Floor 20:

| Floors | Endless Floors (mod 20) | Biome | Floor Splotch / Hazard | Boss / Finale |
|---|---|---|---|---|
| **1–4** | 21–24, 41–44, … | **The Sunken Keep** *(Dungeon)* | None (clean baseline) | — |
| **5–8** | 25–28, 45–48, … | **The Blighted Cisterns** *(Fungal)* | **Spore Mushrooms** — reverse controls (2.75s) on touch & destroyed; shootable to clear | — |
| **9–12** | 29–32, 49–52, … | **The Obsidian Foundry** *(Volcanic)* | **Lava Splotches** — periodic burn damage to heroes & non-Hellhound ground enemies | Floor 10 Mini-Boss |
| **13–16** | 33–36, 53–56, … | **The Astral Sanctum** *(Arcane)* | **Arcane Runes** — 0.55s arming telegraph on touch/shot, then AoE blast (hurts all) & consumed | — |
| **17–20** | 37–40, 57–60, … | **The Ashen Ossuary** *(Dragon's Necropolis)* | **Scattered Bones** — wake 1–2 Ghouls on touch & destroyed; shootable/smashable to clear safely | Floor 20 **Bone Dragon** |
| *Bonus* | *Any* | **The Gilded Vault** | None (Timed Treasure Room) | Timed loot rush |

## Visual Readability Rule

Because the four heroes rely on strong primary identity colors (**Red** Grokk, **Blue** Vesper, **Yellow** Malachar, **Green** Nyx) on a shared screen:
- **Floors stay neutral dark stone** across all five biomes so heroes and biome floor splotches both read effortlessly.
- **Walls, pillars, torches, and fog** carry each biome's color identity.

---

## Biome & Hazard Specifications

### 1. The Sunken Keep *(Floors 1–4 — Dungeon)*
- **Atmosphere:** Classic grey stone dungeon with warm amber wall torches and moonlight fill.
- **Floor Splotches:** None — clean baseline while players learn enemies, doors, and pickups.
- **Signature Threats:** Ghouls (Bone Piles), Wraiths (Haunted Crypts), Goblin Bombers (Goblin Huts), early Kobold Pickpockets.

### 2. The Blighted Cisterns *(Floors 5–8 — Fungal)*
- **Atmosphere:** Mossy teal-tinted stonework with bioluminescent teal spore-lanterns and damp mist.
- **Floor Splotches — Spore Mushrooms:**
  - Stepping on a mushroom **reverses the hero's movement controls for 2.75 seconds** and destroys the mushroom.
  - Players can **shoot or melee** a mushroom from a safe distance to pop it harmlessly before crossing.
- **Signature Threats:** Corrosive Slimes, Blood Leeches, Ghouls, Goblin Bombers, plus extra Cracked Wall alcoves.

### 3. The Obsidian Foundry *(Floors 9–12 — Volcanic)*
- **Atmosphere:** Charred crimson-basalt walls and pillars lit by bright molten-orange braziers.
- **Floor Splotches — Lava Pools:**
  - Persistent glowing lava pools that deal **periodic burn damage (every 0.45s)** to anyone standing in them.
  - Also burns ground enemies (except **Hellhounds**, which are fire-immune), rewarding clever kiting.
  - Never placed in doorways or narrow choke points that would block a required path.
- **Signature Threats:** Hellhounds (Hell Portals), Goblin Bombers, Ghouls, plus denser pillar cover.

### 4. The Astral Sanctum *(Floors 13–16 — Arcane)*
- **Atmosphere:** Deep indigo-violet stonework with vivid violet arcane sconces and twilight fog.
- **Floor Splotches — Arcane Runes:**
  - Stepping on a rune (ignored while invisible via Shadowstep/Shadow Cloak) or hitting it with a projectile/melee attack **arms it for 0.55 seconds** (rapid bright flash + chime).
  - Detonates in an **AoE blast** damaging both heroes and nearby enemies, consuming the rune — allowing clever players to trigger runes against hordes.
- **Signature Threats:** Cultist Shades (Ritual Circles), Cult Archmages, Cursed Hex, Wraiths, plus extra Teleporter pairs.

### 5. The Ashen Ossuary *(Floors 17–20 — Dragon's Necropolis)*
- **Atmosphere:** Pale bleached-bone walls and pillars contrasting against dark stone floors and cold cyan soulfire torches.
- **Floor Splotches — Scattered Bones:**
  - Flat, low-profile bone clusters (visually distinct from tall 3D Bone Pile generators).
  - Stepping on them (ignored while invisible via Shadowstep/Shadow Cloak) **destroys the bones and wakes 1–2 Ghouls** offset slightly from the hero so spawns never cause unfair instant hits.
  - Players can **shoot or melee** scattered bones to smash them safely before stepping over them.
- **Signature Threats:** The Reaper (Black Obelisks), Wraiths (Haunted Crypts), Tier-3 elites across the roster, culminating in the **Bone Dragon**.

---

## Implementation Phases

### Phase 1 — Code & Procedural 3D Hazards *(Implemented)*
- Neutral stone floors paired with colored biome walls, pillars, torch lights/flames, and fog via `BiomeTheme`.
- Deterministic biome floor splotch placement in `DungeonGenerator` (`SporeMushroom`, `LavaPool`, `ArcaneRune`, `BoneCluster`).
- Full simulation rules in `GameSimulation` (control reversal, lava burn ticks for heroes & ground enemies, armed rune telegraph + AoE blast, bone-cluster undead wake, projectile/melee clearing) + NPC hazard avoidance in `NpcTeammateAI`.
- Procedural 3D floor splotch visuals in `DungeonRenderer`, confused hero visual cue in `HeroController`, and biome name in `GameHud`.

### Phase 2 — Dedicated Textures & Modular Props *(Pending Image Generation / Blender Pass)*
When image-generation quota is available again, upgrade each biome with custom painterly textures and modular Blender `.glb` assets:

| Biome | Custom Wall / Floor Decals | Modular 3D Assets (`.glb`) |
|---|---|---|
| **The Sunken Keep** | Keep existing `dungeon_floor.png` / `dungeon_wall.png` | Wall banners, iron floor grates, cobweb corners |
| **The Blighted Cisterns** | Mossy wall texture + painted mushroom/moss floor decals | Stylized glowing mushroom clusters, hanging root vines |
| **The Obsidian Foundry** | Basalt wall texture + animated magma fissure decal | Hanging iron chains, jagged lava crust rims |
| **The Astral Sanctum** | Carved obsidian-indigo wall texture + painted rune sigils | Floating crystal sconces, arcane bookstands |
| **The Ashen Ossuary** | Catacomb-niche bone wall texture + painted bone-scatter decals | Ribcage bone arches, skull braziers, flat bone clusters |
