# Arcane Gauntlet — Game Overview

**Arcane Gauntlet** is a 1–5 player dark-fantasy arcade dungeon crawler inspired by classic *Gauntlet*, built in **Godot 4.7 (.NET / C#)** for Windows and macOS.

## Elevator Pitch

Five distinct heroes fight through **20 procedurally generated dungeon floors** (plus handcrafted Treasure Rooms and a **Bone Dragon** finale) while their health constantly drains at 1 HP per second. Players battle massive hordes of tiered monsters, smash enemy generators, share (or accidentally shoot) food and Soul Vials, and race for high scores — solo or together over **self-hosted online co-op** on a single shared screen.

## Core Pillars

- **Classic Gauntlet Feel, Modern Controls:** Constant health drain, 3-tier enemies and generators, shootable food and potions, connected doors, teleporters, secret walls, and immediate-pull floor exits — paired with responsive **WASD/Left-Stick movement**, **Mouse/Right-Stick aiming**, and a **dedicated melee button**.
- **2.5D Dark-Fantasy Aesthetic (No Gore):** A moody **3D low-poly stone dungeon** (with real-time torchlight, shadows, and Blender 5.2 modular props/generators) populated by **stylized, bold-outlined 2D cutout characters** with dedicated attack/action layers and Godot shaders for tiers and status effects. No blood or gore — combat feedback uses hit-flashes, sparks, stone chips, and spectral dust.
- **5 Distinct Heroes (1 per Player, No Duplicates):**
  - **Grokk (Troll Berserker — Red):** Strongest melee, **Bloodrage** potion (+50% dmg 6s), **Troll Hide** (+25% food heal).
  - **Vesper (Gargoyle — Blue):** Highest armor, **Petrify** potion (freezes enemies 3s), **Stone Form** (50% less damage after standing still 0.5s).
  - **Malachar (Demonologist — Yellow):** Strongest magic & shot power, **Summon Pit** potion (6s Imp Turret), **Imp Fetch** (auto-grabs nearby Gold Hoards).
  - **Nyx (Shadow Elf Assassin — Green):** Fastest move & shot speed, **Shadowstep** potion (invisible 3s, aggro shifts to teammates), **Venom Blades** (+10 delayed poison dmg).
  - **Mythic (Sylvan Fairy — Moonlight Cyan):** Always-flying support & aerial medic, **Starlight Bolt** (restores ally Magic or Stamina, whichever is lower), **Wing Gust** knockback melee, **Sanctuary Bloom** potion (team heal + 6s drain pause), **Hovering Grace** (floor-hazard immune & 1.5s revives).
- **Host-Authoritative Online Co-op:** 1 player per PC (solo or online), shared-screen camera, ENet UDP behind a swap-ready `INetTransport` (ready for future Steam relay integration), UPnP join codes, 60 Hz client inputs, 30 Hz packed horde snapshots, and deterministic rules (no random procs).
- **Retro Dark-Fantasy Presentation:** Classic Gauntlet **right-hand HUD sidebar** for all 5 heroes, **synthesized dark-fantasy retro music & SFX**, non-text flashing HUD alert icons with audio chimes, and a **local high-score table** with player display names entered in the lobby.

## Design Documentation Map

Read the relevant design docs before working on any subsystem:

| Document | Covers |
|---|---|
| [docs/design/characters.md](docs/design/characters.md) | 5 heroes, stat profiles, potions, shot potions, passives, milestone boosts, Shadowstep aggro |
| [docs/design/enemies.md](docs/design/enemies.md) | 6 core enemies + 6 generators (3 tiers), 6 extra enemies, Bone Dragon boss, ability interactions |
| [docs/design/items.md](docs/design/items.md) | Health drain, core pickups, inventory & dropping, 6 upgrades, 6 amulets, co-op & solo death/revive |
| [docs/design/levels.md](docs/design/levels.md) | 20 procedural floors, handcrafted boss/treasure rooms, classic Gauntlet gimmicks, endless loop |
| [docs/design/biomes.md](docs/design/biomes.md) | 5 dark-fantasy dungeon biomes (4 floors each), lighting/palettes, enemy weighting, Phase 2 asset roadmap |
| [docs/design/multiplayer.md](docs/design/multiplayer.md) | Godot 4.7 C# architecture, ENet + UPnP join codes, shared screen, lobby flow, disconnect rules |
| [docs/design/art-direction.md](docs/design/art-direction.md) | 2.5D dark-fantasy no-gore style, cutout animation approach, shaders, Blender 5.2 3D assets |
| [docs/design/controls-audio-ui.md](docs/design/controls-audio-ui.md) | Twin-stick/mouse controls, synthesized retro audio, HUD alert icons, classic sidebar, high scores |

## Tech Stack & Environment

- **Engine:** Godot 4.7 (.NET / C#), .NET 8+ SDK
- **3D Tooling:** Blender 5.2 (for modular `.glb` dungeon tiles & generators)
- **Project Entry Point & Layout:** `scenes/Main.tscn` (`src/Core/GameRoot.cs`) is the main scene; all game code lives in C# under `src/` with 2D/3D/audio/shader assets under `assets/`.
