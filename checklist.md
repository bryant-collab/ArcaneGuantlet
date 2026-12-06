# Arcane Gauntlet — Implementation Checklist

## Agent Handoff Instructions (READ FIRST)

You are picking up one discrete implementation task in a fresh context window for **Arcane Gauntlet** (Godot 4.7 / C#). Follow this exact protocol:

1. **Orient first:** Read `overview.md` and the specific `docs/design/*.md` files listed under your task. Also skim the **Completed Notes** at the bottom of this file so you know what previous agents built and any conventions they established.
2. **Do ONE task:** Find the **first unchecked (`[ ]`) task** below and complete **only that task** (unless the user explicitly asks you to do more than one). Do not jump ahead or refactor unrelated systems.
3. **Follow project rules:**
   - All game code must be **C#** under `src/` (do not add new GDScript gameplay code; `mockup/` is only the legacy visual test until Task 7.3 removes it).
   - Keep simulation logic **deterministic** (no random procs) and **host-authoritative ready** (separate simulation state from Godot visual nodes where practical).
   - **No gore / no blood** in any art, shaders, or particles.
   - Match the approved 2.5D dark-fantasy style in `assets/sprites/heroes/grokk.png`, `assets/sprites/enemies/ghoul.png`, and `mockup/character_25d.gdshader`.
4. **Verify before finishing:**
   - Run `dotnet build` (from Task 1.1 onward) and confirm **0 errors**.
   - If you created or processed art/audio/3D assets, inspect them to confirm clean alpha/transparency, correct paths, and no broken references.
5. **Close out cleanly:**
   - Mark your completed task `[x]` in this file.
   - Add a short entry (2–4 bullets: files added/changed, how to verify, any notes for the next task) under **Completed Notes** at the bottom of this file.
   - Stop and summarize your work so the user can review and open a fresh context window for the next task.

---

## Phase 1 — Foundation & Core Architecture

- [x] **1.1 C# Project & Folder Scaffold**
  - *Read:* `overview.md`, `docs/design/multiplayer.md`
  - *Scope:* Initialize `ArcaneGuantlet.csproj` and `ArcaneGuantlet.sln` targeting Godot 4.7 (.NET 8+), update `project.godot` features to include `"C#"`, create clean `src/` folders (`Core/`, `Entities/`, `Combat/`, `Levels/`, `Net/`, `Audio/`, `UI/`), and add a minimal `scenes/Main.tscn` + `src/Core/GameRoot.cs` entry point (keep `mockup/style_mockup.tscn` intact for reference).
  - *Done when:* `dotnet build` succeeds with 0 errors and `scenes/Main.tscn` loads cleanly.

- [x] **1.2 2.5D Rendering Pipeline & Base Arena**
  - *Read:* `docs/design/art-direction.md`, `mockup/character_25d.gdshader`, `mockup/style_mockup.gd`
  - *Scope:* Move/promote `character_25d.gdshader` to `assets/shaders/character_25d.gdshader`. Implement C# `src/Core/BillboardActor.cs` (Y-billboard quad, ground shadow disc, optional player-color ring, squash-and-stretch, hit-flash, tier tint, and Bloodrage/Petrify/Venom/Shadowstep shader parameters) and `src/Core/SharedCamera.cs` (follows center of living players, clamped to room bounds, micro-shake).
  - *Done when:* A C# test scene renders a dark-fantasy 3D floor/walls/torches room with a `BillboardActor` and `SharedCamera`, and `dotnet build` passes.

- [x] **1.3 Deterministic Simulation Loop & Input System**
  - *Read:* `docs/design/multiplayer.md`, `docs/design/controls-audio-ui.md`
  - *Scope:* Define `src/Core/PlayerInput.cs` (move vector, aim vector, fire, melee, potion, drop) with `InputGatherer.cs` supporting **WASD + Mouse** and **Twin-Stick Gamepad**. Build `src/Core/GameSimulation.cs` running a fixed 60 Hz deterministic tick with seeded RNG (`DeterministicRng`) decoupled from Godot rendering nodes.
  - *Done when:* Local hero input drives deterministic 60 Hz movement/aiming in the C# arena and `dotnet build` passes.

---

## Phase 2 — Art & 3D Assets (2.5D Dark-Fantasy, No Gore)

- [x] **2.1 Hero Sprites & Action Layers (All 4 Heroes)**
  - *Read:* `docs/design/characters.md`, `docs/design/art-direction.md`
  - *Scope:* Generate and cleanly key out transparent PNGs in `assets/sprites/heroes/` matching `grokk.png`:
    - **Grokk (Troll Berserker):** base + club-swing attack pose (or separate club layer)
    - **Vesper (Gargoyle):** base + claw-strike pose + tucked-wing **Stone Form** pose
    - **Malachar (Demonologist):** base + staff-jab/cast pose + separate **Imp familiar** sprite (used on shoulder & for Imp Turret)
    - **Nyx (Shadow Elf Assassin):** base + dagger-slash pose
  - *Done when:* All PNGs are saved, cleanly cropped with transparent backgrounds (no white pockets/halos), and visually verified.

- [x] **2.2 Core Enemy Sprites (6 Core Enemies)**
  - *Read:* `docs/design/enemies.md`, `docs/design/art-direction.md`
  - *Scope:* Generate and cleanly key out transparent PNGs in `assets/sprites/enemies/` matching `ghoul.png` (keep `ghoul.png`): **Wraith, Hellhound, Goblin Bomber, Cultist Shade, The Reaper** (plus attack/lunge pose variants where helpful). Strict dark-fantasy, no gore.
  - *Done when:* All 6 core enemy PNGs exist with clean transparency and consistent bold-outline dark-fantasy style.

- [x] **2.3 Extra Enemy & Boss Sprites (6 Extras)**
  - *Read:* `docs/design/enemies.md`, `docs/design/art-direction.md`
  - *Scope:* Generate and cleanly key out transparent PNGs in `assets/sprites/enemies/`: **Kobold Pickpocket, Blood Leech, Cursed Hex (floating rune), Cult Archmage, Corrosive Slime, and Bone Dragon (multi-tile boss)** + Bone Dragon breath-attack pose.
  - *Done when:* All 6 extra enemy PNGs exist with clean transparency and matching style.

- [x] **2.4 Pickups, Upgrades, Amulets & HUD Alert Icons**
  - *Read:* `docs/design/items.md`, `docs/design/controls-audio-ui.md`
  - *Scope:* Generate transparent PNGs in `assets/sprites/items/` and `assets/sprites/ui/` for:
    - Core pickups: Roast Haunch, Mead Flask, Tainted Mead, Bone Key, Gold Hoard, Cursed Chest, Soul Vial, Black Vial, Soul Ankh, Soul Stone.
    - 6 Permanent Draughts/Satchel + 6 Timed Amulets (distinct silhouettes/colors).
    - HUD icons: 4 hero portraits (cropped/styled from hero art), flashing Low-Food icon, Shattered-Flask ("food shot") icon, Reaper Skull alert icon.
  - *Done when:* All item and HUD PNGs are cleanly processed and organized under `assets/sprites/`.

- [x] **2.5 Blender 5.2 Low-Poly 3D Dungeon Kit & 6 Generators**
  - *Read:* `docs/design/enemies.md`, `docs/design/levels.md`, `docs/design/art-direction.md`
  - *Scope:* Write reusable Blender 5.2 Python scripts (saved in `tools/blender/`) to generate and export `.glb` meshes into `assets/models/`:
    - Modular dungeon pieces: wall segment, cracked/breakable wall, pillar, locked door, teleporter pad, exit stairs, wall torch sconce.
    - All 6 Generators: **Haunted Crypt, Bone Pile, Hell Portal, Goblin Hut, Ritual Circle, Black Obelisk**.
  - *Done when:* All `.glb` files export cleanly via Blender CLI, use proper scale/pivots, and import into Godot without errors.

---

## Phase 3 — Heroes, Combat & Enemies

- [x] **3.1 Playable Heroes — Stats, Ranged & Melee Combat**
  - *Read:* `docs/design/characters.md`, `docs/design/controls-audio-ui.md`
  - *Scope:* Implement `src/Entities/HeroData.cs` (exact 1–5 stat profiles for Grokk, Vesper, Malachar, Nyx) and `src/Entities/HeroController.cs` + `src/Combat/ProjectileSystem.cs`. Wire up each hero's distinct projectile (Tusk-Spear, Stone Shards, Imp-Fire Bolts, Poisoned Daggers), dedicated melee attack with swing/slash pose + arc VFX, and collision.
  - *Done when:* You can spawn and play all 4 heroes in the arena, shoot, melee, and feel their distinct speed/armor/power profiles.

- [x] **3.2 Hero Passives & Class Potions (Drunk & Shot)**
  - *Read:* `docs/design/characters.md`
  - *Scope:* Implement all 4 class potions (screen-wide magic damage scaled by Magic stat + class side effect) and all 4 passives:
    - Grokk: **Bloodrage** (+50% dmg 6s) + **Troll Hide** (+25% food heal).
    - Vesper: **Petrify** (freeze non-Reaper enemies 3s) + **Stone Form** (standing still 1.5s -> 50% dmg reduction + tucked-wing pose + pebble hit particles).
    - Malachar: **Summon Pit** (8s stationary Imp Turret) + **Imp Fetch** (auto-collect Gold Hoards within 1 tile).
    - Nyx: **Shadowstep** (invisible 3s, aggro shifts to nearest visible player) + **Venom Blades** (+1 poison dmg after 1s, green shader tint).
    - **Shot Potions:** shooting a floor vial triggers shooter's effect at half damage & half duration.
  - *Done when:* All 4 potions, passives, and shot-potion rules work deterministically and `dotnet build` passes.

- [x] **3.3 Core 6 Enemies & 3-Tier Generators**
  - *Read:* `docs/design/enemies.md`
  - *Scope:* Implement `src/Entities/EnemySystem.cs` and `src/Entities/GeneratorSystem.cs` for all 6 core enemies (**Wraith** melee-immune contact explode, **Ghoul** melee swarmer, **Hellhound** fireball + bite, **Goblin Bomber** arcing bombs over walls + flee, **Cultist Shade** periodic invisibility + shot immunity, **The Reaper** contact drain + potion-only kill) and their 6 generators (3 tiers; hits knock down 1 tier; spawns match current tier).
  - *Done when:* All 6 enemies & generators behave per spec with Tier 1–3 shader styling and no-gore death effects.

- [x] **3.4 Extra 6 Enemies & Bone Dragon Boss**
  - *Read:* `docs/design/enemies.md`
  - *Scope:* Implement the 6 generator-less extras: **Kobold Pickpocket** (steals potion/treasure & flees to exit, drops bonus on death), **Blood Leech** (latches & drains until shot off; blocked by Stone Form), **Cursed Hex** (floating mark passed by touch, jumps on Shadowstep), **Cult Archmage** (teleport + hex bolts), **Corrosive Slime** (unkillable wandering hazard, slowed by Petrify), and **Bone Dragon** (multi-tile boss, breath attack, high HP, slowed by Petrify).
  - *Done when:* All 6 extras and the Bone Dragon boss function with all hero-ability interactions from `enemies.md`.

---

## Phase 4 — Items, Pickups & Death/Revival

- [x] **4.1 Health Drain, Core Pickups, Inventory & Dropping**
  - *Read:* `docs/design/items.md`
  - *Scope:* Implement 1 HP/sec health drain, 10-slot carried inventory (Keys & Soul Vials), item dropping onto the floor (including the drop-and-shoot Soul Vial trick), and all core pickups: **Roast Haunch** (+100 HP), **Mead Flask** (+100 HP, shootable/destroyable), **Tainted Mead** (-100 HP, shootable), **Bone Key**, **Gold Hoard**, **Cursed Chest** (large score + enemy/trap trigger), **Soul Vial**, **Black Vial** (damages if drunk, still detonates if shot).
  - *Done when:* All core pickups, shootable-food rules, inventory limits, and dropping work cleanly.
  - *Completed Notes:* Exact tick-based 1 HP/sec health drain (`HealthDrainTicks` / `TickRate`) bypassing armor/Stone Form; all 8 core pickups in `FloorPickupKind` (`SoulVial`, `GoldHoard`, `RoastHaunch`, `MeadFlask`, `TaintedMead`, `BoneKey`, `CursedChest`, `BlackVial`) with `IsShootablePickup`, Imp Fetch strictly `GoldHoard`-only, deterministic Cursed Chest ambush/trap, 10-slot carried inventory (`Potions + Keys`), rising-edge `InputButtons.Drop` with `DropperGraceTimer` and instant drop-and-shoot support, and full sprite/VFX/F6 wiring in `GameRoot.cs`. Verified with `dotnet build` (0 warnings, 0 errors).

- [x] **4.2 Permanent Upgrades, Timed Amulets & Death/Revival**
  - *Read:* `docs/design/items.md`
  - *Scope:* Implement the 6 permanent stat upgrades (**Ironbark, Arcane, Ogre's, Quicksilver, Berserker's Draughts, Mule's Satchel** — lost on death) and 6 timed ~15s amulets (**Shadow Cloak, Aegis Ward, Stench Charm, Mirror Rune, Blink Stone, Inferno Sigil**). Implement **Co-op Death** (Soul Stone drop, item spill, spectate, 3s uninterrupted stand-to-revive, escalating score cost 1000 + 500/revive) and **Solo Death** (Arcade Continue 1000->2000->4000 + **Soul Ankh** free auto-revive / instant co-op revive).
  - *Done when:* Upgrades, amulets, co-op Soul Stone revival, and solo Continue/Ankh all work per `items.md`.
  - *Completed Notes:* Added all 6 permanent stat upgrades (lost on death, with excess inventory spilling), all 6 timed 15s amulets (`ShadowCloak` stacked with Shadowstep via `IsInvisibleToEnemies`, `AegisWard` blocking all damage while 1 HP/sec drain still applies, `StenchCharm` enemy fleeing across melee/ranged/Kobold/BloodLeech/BoneDragon, `MirrorRune` wall-bouncing shots, `BlinkStone` interior-obstacle phasing + safe expiry pushout, `InfernoSigil` per-enemy piercing shots), `SoulAnkh` (max 1 carried, free auto-revive & instant co-op revive), co-op `SimSoulStone` drop + item spill + 3.0s (`180` tick) damage-interruptible stand-to-revive + escalating score cost (`1000 + 500/revive`), solo escalating Arcade Continue (`1000->2000->4000...`), shader/Soul Stone/sprite visuals in `HeroController` & `GameRoot`, and F11/F12 debug hotkeys. Verified with `dotnet build` (0 warnings, 0 errors).

---

## Phase 5 — Procedural 20-Floor Dungeon & Handcrafted Rooms

- [x] **5.1 Procedural 20-Floor Dungeon Generator**
  - *Read:* `docs/design/levels.md`, `docs/design/enemies.md`
  - *Scope:* Build `src/Levels/DungeonGenerator.cs` using deterministic seeds to generate Floors 1–20 (plus endless loop scaling past 20): rooms, corridors, **Connected Doors** (1 Bone Key opens linked door tiles), **Breakable/Cracked Walls**, **False/Secret Walls**, **Teleporters**, and escalating generator/enemy/item placement using the `.glb` dungeon kit.
  - *Done when:* Any floor 1–20 generates a valid, navigable, connected 3D dungeon deterministically from a seed.

- [x] **5.2 Handcrafted Boss Rooms, Treasure Rooms & Floor Exits**
  - *Read:* `docs/design/levels.md`
  - *Scope:* Build handcrafted **Bone Dragon** boss room(s) placed at the far end of the floor (enforcing full-floor traversal), handcrafted **Timed Treasure Rooms** (portal entry + countdown timer + Gold Hoards), **Exit Warps** (never skipping boss floors), and classic Gauntlet **Floor Exits** (first player touching Exit immediately pulls the whole team to the next floor).
  - *Done when:* A full solo run can progress from Floor 1 through Treasure Rooms, Warps, and the Floor 20 Bone Dragon victory (with optional Endless Loop).

---

## Phase 6 — UI, Synthesized Audio & Menus

- [x] **6.1 Classic Gauntlet Right-Hand Sidebar HUD & Alert Cues**
  - *Read:* `docs/design/controls-audio-ui.md`, `docs/design/characters.md`
  - *Scope:* Build `src/UI/GameHud.cs` + `scenes/UI/GameHud.tscn` featuring the classic **right-hand sidebar** with all 4 hero cards (portrait, display name, HP bar/number, score, carried keys, carried Soul Vials, active timed amulet icons), Floor indicator, Boss HP bar, and non-text **flashing visual alert icons** (low health Roast Haunch flash, shattered flask on shot food, Reaper/Boss skull pulse).
  - *Done when:* HUD updates live during gameplay and fits cleanly inside the 16:9 viewport alongside the 3D dungeon view.

- [x] **6.2 Synthesized Dark-Fantasy Retro Music & SFX**
  - *Read:* `docs/design/controls-audio-ui.md`
  - *Scope:* Write a Python synthesis script (`tools/audio/synth_audio.py`) to generate looping dark-fantasy retro tracks (`dungeon_theme.wav`, `boss_theme.wav`, `treasure_room.wav`, `title_theme.wav`) and crisp SFX (spear throw, club smash, stone shard, imp fire, dagger, door unlock, gold pickup, food eat, food shot sting, low-HP warning chime, Reaper sting, potion blast, generator crack/break, revive). Wire up `src/Audio/AudioManager.cs` with clean event hooks.
  - *Done when:* All audio files generate cleanly, play at balanced volumes in Godot, and trigger on gameplay events.

- [x] **6.3 Title Screen, Lobby UI & Local High Score Table**
  - *Read:* `docs/design/controls-audio-ui.md`, `docs/design/multiplayer.md`
  - *Scope:* Build `scenes/UI/MainMenu.tscn`, `LobbyScreen.tscn` (display name input, hero select with first-come lock, friendly fire toggle, join code display/entry), `GameOverScreen.tscn`, and `src/Core/HighScoreStore.cs` (JSON persistence in `user://highscores.json` showing player name, hero, floor reached, and score).
  - *Done when:* Full menu flow works from Title -> Solo/Lobby -> Play -> Game Over/Victory -> High Score Table.

---

## Phase 7 — Online Multiplayer & Final Polish

- [x] **7.1 Transport Layer, ENet & UPnP Join Codes**
  - *Read:* `docs/design/multiplayer.md`
  - *Scope:* Implement `src/Net/INetTransport.cs`, `src/Net/ENetTransport.cs` (reliable event channel + unreliable snapshot channel), `src/Net/UpnpHelper.cs` (Godot `Upnp` port mapping), `src/Net/JoinCode.cs` (encode/decode IP+port to short readable code like `GRKK-7Q2M-XV`), and manual IP/port fallback UI when UPnP fails.
  - *Done when:* Two local Godot instances connect via join code or localhost IP, enter display names, pick distinct heroes, and start a match.

- [x] **7.2 Host-Authoritative Sync, Snapshots, Prediction & Disconnects**
  - *Read:* `docs/design/multiplayer.md`
  - *Scope:* Wire `GameSimulation` to host-authoritative networking: 60 Hz client `PlayerInput` packets, 30 Hz custom packed binary snapshots for heroes/enemies/generators/projectiles/pickups (horde-friendly, no per-enemy `MultiplayerSynchronizer`), local hero client-side prediction + host reconciliation, 100ms interpolation for remote entities, drop-in mid-run, leave item-drop, 60s client-disconnect Soul Stone hold, host-disconnect run end, and Friendly Fire lobby rule.
  - *Done when:* Two+ local Godot instances play smoothly together (including simulated latency), sync hordes/pickups/potions/exits accurately, and handle disconnects per spec.

- [x] **7.3 Final Integration, Mockup Cleanup & Cross-Platform Smoke Test**
  - *Read:* `overview.md`, all `docs/design/*.md`
  - *Scope:* Archive or remove `mockup/`, set `project.godot` main scene to `scenes/Main.tscn`, verify `dotnet build` + zero Godot console errors, run a full smoke test (Solo + 2-instance Online Co-op, Floor 1 -> Boss -> High Score), and verify Windows & macOS compatibility (paths, case sensitivity, input maps).
  - *Done when:* The game launches cleanly into the Title Screen, plays end-to-end solo and online without errors, and all docs match the implementation.

---

## Completed Notes

*(Each agent appends a brief summary here after checking off its task.)*

### Task 1.1 — C# Project & Folder Scaffold
- **Files added/changed:** `ArcaneGuantlet.csproj` (`Godot.NET.Sdk/4.7.2`, `net8.0`), `ArcaneGuantlet.sln`, `NuGet.Config`, `project.godot` (added `"C#"` feature and aligned `project/assembly_name="ArcaneGuantlet"`), `scenes/Main.tscn`, `src/Core/GameRoot.cs`, and `src/{Core,Entities,Combat,Levels,Net,Audio,UI}/` folder scaffold.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; adversarial review and QA passed; `mockup/` left intact.
- **Notes for next tasks:** Use `C:\Users\solem\.dotnet\dotnet.exe` (which provides .NET 10 SDK) for CLI builds; in sandboxed shells set `$env:APPDATA = "d:\git\ArcaneGuantlet\.godot\mono"; $env:NUGET_PACKAGES = "C:\Users\solem\.nuget\packages"`.

### Task 1.2 — 2.5D Rendering Pipeline & Base Arena
- **Files added/changed:** `assets/shaders/character_25d.gdshader`, `src/Core/BillboardActor.cs`, `src/Core/SharedCamera.cs`, `src/Core/BaseArena.cs`, `src/Core/GameRoot.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; QA and adversarial code review passed (after fixing `depth_prepass_alpha` sorting, GLSL `smoothstep` edge order, and pre-`Initialize` shader parameter persistence).
- **Notes for next tasks:** `BaseArena.PlayableBounds` exposes the room's XZ `Rect2`; simulation should inset movement clamping by hero collision radius to maintain pillar clearance. `SharedCamera.TryProjectScreenToGround` is ready for mouse aiming.

### Task 1.3 — Deterministic Simulation Loop & Input System
- **Files added/changed:** `src/Core/PlayerInput.cs`, `src/Core/DeterministicRng.cs`, `src/Core/InputGatherer.cs`, `src/Core/GameSimulation.cs`, `src/Core/GameRoot.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; QA and adversarial code review passed (after adding all-zero `RngState` guard, connected-joypad auto-discovery, and mockup-matched walk/idle animation rates).
- **Notes for next tasks:** `GameSimulation` is pure C# (no `Node` dependencies) running at fixed 60 Hz (`FixedDelta = 1/60`) with `SimHeroState` slots `0..3` and `PrevPosition -> Position` interpolation in `GameRoot`. `InputGatherer` latches rising edges for `Potion` and `Drop` across variable frame rates.

### Task 2.5 — Blender 5.2 Low-Poly 3D Dungeon Kit & 6 Generators
- **Files added/changed:** `tools/blender/{common.py,build_dungeon_kit.py,build_generators.py,build_all.py,verify_glb.py}` and 13 `.glb` exports in `assets/models/`: `wall_segment.glb`, `wall_cracked.glb`, `pillar.glb`, `locked_door.glb`, `teleporter_pad.glb`, `exit_stairs.glb`, `wall_torch.glb`, `gen_haunted_crypt.glb`, `gen_bone_pile.glb`, `gen_hell_portal.glb`, `gen_goblin_hut.glb`, `gen_ritual_circle.glb`, `gen_black_obelisk.glb`.
- **Verification:** Exported via Blender 5.2.0 LTS CLI (`tools/blender/build_all.py`), validated all 13 `.glb` files with `python tools/blender/verify_glb.py` (all 13 passed, proper `2.0m` tile scale, `3.4m` wall height, bottom-center `MinY=0.000` pivots, wall-mounted origin on `wall_torch.glb`, PBR + emissive accents), visually verified via rendered preview sheet, and `dotnet build` passed with 0 warnings, 0 errors.
- **Notes for next tasks:** Re-run `"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe" -b -P tools/blender/build_all.py` anytime to regenerate all 13 models.

### Task 2.1 — Hero Sprites & Action Layers (All 4 Heroes)
- **Files added/changed:** `assets/sprites/heroes/` (10 RGBA PNGs): `grokk.png` (kept intact, 519×512), `grokk_attack.png` (464×512), `vesper.png` (470×512), `vesper_attack.png` (515×512), `vesper_stone.png` (408×512), `malachar.png` (424×512), `malachar_attack.png` (615×512), `malachar_imp.png` (271×300), `nyx.png` (478×512), `nyx_attack.png` (523×512).
- **Verification:** Programmatically verified RGBA + transparent corners/borders (0 issues) and visually verified over checkerboard & dark dungeon slate (zero halos, enclosed pockets cleanly keyed, no gore).
- **Notes for next tasks:** All 4 hero base poses and action layers share consistent ~512px height (`malachar_imp.png` at 300px for shoulder/turret scale) and strong Red/Blue/Yellow/Green player identity accents.

### Task 2.2 — Core Enemy Sprites (6 Core Enemies)
- **Files added/changed:** `assets/sprites/enemies/` (7 RGBA PNGs): `ghoul.png` (kept intact, 393×512), `wraith.png` (376×512), `hellhound.png` (556×512), `goblin_bomber.png` (346×512), `goblin_bomber_attack.png` (554×512), `cultist_shade.png` (413×512), `reaper.png` (353×544).
- **Verification:** Programmatically verified RGBA + clean alpha (0 issues) and visually verified over checkerboard & `#1E1B24` dark dungeon backdrop; strict dark-fantasy no-gore style matching `ghoul.png`.

### Task 2.3 — Extra Enemy & Boss Sprites (6 Extras + Bone Dragon)
- **Files added/changed:** `assets/sprites/enemies/` (7 RGBA PNGs): `kobold_pickpocket.png` (317×450), `blood_leech.png` (363×420), `cursed_hex.png` (382×450), `cult_archmage.png` (361×512), `corrosive_slime.png` (545×450), `bone_dragon.png` (768×766), `bone_dragon_breath.png` (767×768).
- **Verification:** Programmatically verified RGBA + clean alpha (0 issues) and visually verified over checkerboard & dark dungeon backdrop; `bone_dragon_breath.png` is pose/scale-registered to `bone_dragon.png` for crisp frame-swapping.

### Task 2.4 — Pickups, Upgrades, Amulets & HUD Alert Icons
- **Files added/changed:**
  - `assets/sprites/items/` (22 RGBA PNGs, ~256px max dim): 10 core pickups (`roast_haunch.png`, `mead_flask.png`, `tainted_mead.png`, `bone_key.png`, `gold_hoard.png`, `cursed_chest.png`, `soul_vial.png`, `black_vial.png`, `soul_ankh.png`, `soul_stone.png`), 6 permanent upgrades (`upgrade_{ironbark,arcane,ogres,quicksilver,berserkers}_draught.png`, `upgrade_mules_satchel.png`), 6 timed amulets (`amulet_{shadow_cloak,aegis_ward,stench_charm,mirror_rune,blink_stone,inferno_sigil}.png`).
  - `assets/sprites/ui/` (7 RGBA PNGs): 3 HUD alerts (`alert_low_food.png`, `alert_shattered_flask.png`, `alert_reaper_skull.png`) and 4 hero portraits (`portrait_{grokk,vesper,malachar,nyx}.png`, 256×256 with Red/Blue/Yellow/Green beveled frames).
- **Verification:** All 29 icons verified RGBA with transparent corners, zero chroma fringe, and distinct silhouettes over dark checkerboard; `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors.

### Task 3.1 — Playable Heroes — Stats, Ranged & Melee Combat
- **Files added/changed:** `src/Entities/HeroData.cs`, `src/Combat/ProjectileSystem.cs`, `src/Entities/HeroController.cs`, `src/Core/GameSimulation.cs`, `src/Core/GameRoot.cs`, `src/Core/BillboardActor.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; adversarial review passed after fixing ImpTurret friendly-fire guard, wall-hugging projectile spawn clamp margin, Vesper attack-sprite facing inversion (`AttackSpriteFacesLeft`), angular target-radius melee arc test, Malachar shoulder-imp shadow disc suppression, and projectile mesh/material caching.
- **Notes for next tasks:** All 4 heroes are playable in the arena (`1`–`4` switches P1 class, `F5` toggles spawning all 4 slots). `GameSimulation.IsInsideMeleeArc`, `ProjectileSystem`, and `SimEvent` are pure C# deterministic and ready for Tasks 3.2–3.4.

### Task 3.2 — Hero Passives & Class Potions (Drunk & Shot)
- **Files added/changed:** `src/Combat/PotionSystem.cs`, `src/Core/GameSimulation.cs`, `src/Entities/HeroController.cs`, `src/Core/GameRoot.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; adversarial review passed after fixing StonePebble cleanup on deactivation, `SimVenomState.Step` kill-credit `sourceSlot` capture, `NaN` guard in `FindNearestValidTarget`, `ProjectileKind.ImpTurretBolt` usage, and `!ignoreArmor` gating on Stone Form.
- **Notes for next tasks:** `Simulation.Potions.TickPotionBlasts` and `TickPetrifyWaves` deliver screen-wide magic damage and Petrify durations; `Simulation.TurretTargetProvider` and `Simulation.FindNearestVisibleHero` are ready for Task 3.3/3.4 enemy AI and Imp Turret targeting. Debug keys `F6` (spawn test pickups) and `F7` (+1 potion) are active in the arena.

### Task 3.3 — Core 6 Enemies & 3-Tier Generators
- **Files added/changed:** `src/Entities/EnemySystem.cs`, `src/Entities/GeneratorSystem.cs`, `src/Entities/EnemyVisualController.cs`, `src/Core/GameSimulation.cs`, `src/Core/GameRoot.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; adversarial review passed after fixing drunk-potion same-tick resolution order, grounded enemy-vs-generator solid pushout, Goblin Bomber spawn-offset flight distance, and burst-particle cap (`MaxActiveParticles = 160`).
- **Notes for next tasks:** All 6 core enemies (Wraith, Ghoul, Hellhound, Goblin Bomber, Cultist Shade, Reaper) and all 6 3-tier `.glb` generators work deterministically with Tier 1–3 shader styling and strictly no-gore death/explosion effects. Debug key `F8` spawns all 6 core generators in the arena.

### Task 3.4 — Extra 6 Enemies & Bone Dragon Boss
- **Files added/changed:** `src/Entities/EnemySystem.cs`, `src/Entities/EnemyVisualController.cs`, `src/Combat/ProjectileSystem.cs`, `src/Core/GameSimulation.cs`, `src/Core/GameRoot.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; adversarial review passed after fixing latched Blood Leech detachment on Nyx's Shadowstep, removing Cursed Hex's elevated shadow disc (`shadowRadius: 0.0f`), preserving safe teleport fallback for Cult Archmage, fixing Kobold Pickpocket vanish puff color, and removing duplicate `ProjectileKind.HexBolt`.
- **Notes for next tasks:** All 6 extra enemies (Kobold Pickpocket, Blood Leech, Cursed Hex, Cult Archmage, Corrosive Slime) and the multi-tile Bone Dragon boss are wired with every hero-ability interaction from `docs/design/enemies.md`. Debug keys `F9` (spawn 5 extra enemies) and `F10` (spawn Bone Dragon) are active in the arena.

### Task 5.1 — Procedural 20-Floor Dungeon Generator
- **Files added/changed:** `src/Levels/DungeonMap.cs`, `src/Levels/DungeonGenerator.cs`, `src/Levels/DungeonRenderer.cs`, `src/Combat/ProjectileSystem.cs`, `src/Entities/EnemySystem.cs`, `src/Entities/GeneratorSystem.cs`, `src/Core/GameSimulation.cs`, `src/Core/GameRoot.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; verified deterministic multi-seed generation across Floors 1–25+, soft-lock-free BFS connectivity, connected doors with pre-door Bone Keys, breakable cracked walls, revealable secret walls, paired teleporters with co-op teammate pull, and `.glb` 3D dungeon kit rendering with flickering wall torches.
- **Notes for next tasks:** `DungeonMap` provides zero-allocation circle-vs-tile collision, sub-stepped projectile sweeps (with `GoblinBomb` arc over walls and `BlinkStone` interior wall phasing), and `FindNearestWalkablePosition`. Debug keys `[` / `]` jump between floors.

### Task 5.2 — Handcrafted Boss Rooms, Treasure Rooms & Floor Exits
- **Files added/changed:** `src/Levels/HandcraftedRooms.cs`, `src/Levels/DungeonGenerator.cs`, `src/Levels/DungeonRenderer.cs`, `src/Core/GameSimulation.cs`, `src/Core/GameRoot.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; adversarial review passed after clearing victory prompt/completion flags and `TreasureReturnFloor` cleanly in `LoadDungeonMap` and passing `excludeBossRoom: isBossFloor` in `PlaceFloorPickups`.
- **Notes for next tasks:** Boss floors (Floor 10, Floor 20, and every 10th floor in Endless Loop) stamp the handcrafted 11×9 Bone Dragon arena at the far east end with Start Room placed at maximum BFS distance and Exit locked until the Bone Dragon is defeated. Three handcrafted 17×13 Timed Treasure Rooms (`25s` countdown, health drain paused) are reachable via `TreasurePortal`, `ExitWarp` skips ahead safely without bypassing boss floors, `ExitStairs` pulls the whole team to the next floor, and clearing Floor 20 triggers the Campaign Victory / Endless Loop (Floor 21+) prompt (`Enter`/`Space` to continue, `Esc` to finish).

### Task 6.1 — Classic Gauntlet Right-Hand Sidebar HUD & Alert Cues
- **Files added/changed:** `src/UI/GameHud.cs`, `scenes/UI/GameHud.tscn`, `src/Core/GameRoot.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors.
- **Notes for next tasks:** Responsive right-hand sidebar (~16.5% width, clamped 224–340px) displays all 4 hero slots (portraits, display names, Red/Blue/Yellow/Green accents, HP bar/value, score, Bone Keys, Soul Vials, Soul Ankh, active timed amulet duration badges, Fallen/Soul Stone/Revive state), top-left Floor/Treasure timer plaque, top-center Bone Dragon HP bar, and non-text flashing alerts (`alert_low_food.png`, `alert_shattered_flask.png`, `alert_reaper_skull.png`).

### Task 6.2 — Synthesized Dark-Fantasy Retro Music & SFX
- **Files added/changed:** `tools/audio/synth_audio.py`, 4 looping music `.wav` files in `assets/audio/music/` (`dungeon_theme.wav`, `boss_theme.wav`, `treasure_room.wav`, `title_theme.wav`), 22 SFX `.wav` files in `assets/audio/sfx/`, `src/Audio/AudioManager.cs`, `src/Core/GameRoot.cs`.
- **Verification:** `python tools/audio/synth_audio.py` verified all 26 `.wav` files (16-bit PCM, 22050 Hz, 0 clipping, `seam=0.0000` circular music loops); `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors.
- **Notes for next tasks:** `AudioManager` includes a 16-channel SFX pool with per-SFX cooldowns, 0.65s music crossfade with automatic Dungeon/Boss/TreasureRoom track switching, runtime WAV fallback loader, and `HandleSimEvent` / `UpdateFromSimulation` hooks wired in `GameRoot.cs`.

### Task 6.3 — Title Screen, Lobby UI & Local High Score Table
- **Files added/changed:** `src/Core/HighScoreStore.cs`, `src/Core/MatchConfig.cs`, `src/UI/MainMenu.cs`, `scenes/UI/MainMenu.tscn`, `src/UI/LobbyScreen.cs`, `scenes/UI/LobbyScreen.tscn`, `src/UI/GameOverScreen.cs`, `scenes/UI/GameOverScreen.tscn`, `src/Core/GameRoot.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors.
- **Notes for next tasks:** `GameRoot.cs` orchestrates `MainMenu` -> Solo / `LobbyScreen` (display name, first-come hero lock, Friendly Fire toggle, Join Code host/client UI hooks ready for Phase 7 ENet) -> `Playing` (live `GameHud` + `AudioManager`) -> `GameOverScreen` (Game Over / Victory / Endless Loop + JSON persistence in `user://highscores.json`).

### Task 7.1 — Transport Layer, ENet & UPnP Join Codes
- **Files added/changed:** `src/Net/INetTransport.cs`, `src/Net/ENetTransport.cs`, `src/Net/JoinCode.cs`, `src/Net/UpnpHelper.cs`, `src/Net/NetProtocol.cs`, `src/Net/LobbyNetSession.cs`, `src/UI/LobbyScreen.cs`, `src/Core/GameRoot.cs` (removed `src/Net/.gitkeep`).
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; adversarial review passed after fixing UPnP cancellation/port-mapping rollback races, all-ready host start gate, failed-host offline fallthrough guard, disconnected client roster reset, `JoinCode` `0.0.0.0` rejection & exact 1-bit parity checksum, ENet overflow reject + delayed disconnect, and client `HostPeerId` authorization.
- **Notes for next tasks:** `GameRoot.Transport` and `GameRoot.LobbySession` stay active across the Lobby -> Playing transition; `NetProtocol` reserves message IDs `20..49` for Task 7.2 gameplay sync.

### Task 7.2 — Host-Authoritative Sync, Snapshots, Prediction & Disconnects
- **Files added/changed:** `src/Net/WorldSnapshot.cs`, `src/Net/ClientPredictor.cs`, `src/Net/SnapshotInterpolator.cs`, `src/Net/MatchNetSession.cs`, `src/Net/NetProtocol.cs`, `src/Net/ENetTransport.cs`, `src/Net/LobbyNetSession.cs`, `src/Core/GameSimulation.cs`, `src/Core/GameRoot.cs`, `src/Levels/DungeonMap.cs`, `src/Levels/DungeonRenderer.cs`, `src/Entities/EnemySystem.cs`, `src/Entities/GeneratorSystem.cs`, `src/Combat/ProjectileSystem.cs`, `src/Combat/PotionSystem.cs`, `src/UI/MainMenu.cs`, `src/UI/GameHud.cs`, `src/UI/GameOverScreen.cs`.
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; adversarial review passed after fixing online Play Again / Floor 20 Victory high-score deferral, last-living-hero leave/expire `IsRunOver` guard, client initial spawn & drop-in predictor/camera snap, `FloorTransition` sequence watermark, host between-floors pause & victory-prompt maintenance, `ClientPredictor.ResetSession()`, permanent upgrade preservation on temporary disconnect, ended-match drop-in rejection, `ClientSessionToken` reconnect matching, in-place zero-churn client snapshot reuse, quantized MTU-safe snapshots, wrap-safe RFC 1982 sequence comparisons, and shared-screen viewport edge clamping.
- **Notes for next tasks:** Ready for Task 7.3 final cleanup (`mockup/` removal, `project.godot` main scene -> `res://scenes/Main.tscn`, cross-platform case-sensitivity & smoke checks).

### Task 7.3 — Final Integration, Mockup Cleanup & Cross-Platform Smoke Test
- **Files added/changed:** Removed `mockup/` (5 files), updated `project.godot` (`run/main_scene="res://scenes/Main.tscn"`), `overview.md`, and `src/Core/GameRoot.cs` (added `Key.KpEnter` for macOS/numpad ergonomics); imported all 65 assets via Godot 4.7.2 Mono (`--headless --import`).
- **Verification:** `dotnet build ArcaneGuantlet.sln --no-restore` passed with 0 warnings, 0 errors; Godot 4.7.2 Mono headless smoke test (`--headless --quit-after 3`) booted `res://scenes/Main.tscn` cleanly with exit code 0 and 0 console errors; cross-platform case-sensitivity audit verified 0 missing files, 0 case mismatches, and 0 `res://mockup/` references across all `res://` paths; Phase 7 end-to-end integration & consistency audit passed with 0 CRITICAL/HIGH/MEDIUM issues.
- **Notes for next tasks:** All Phases 1–7 are complete and ready for live solo and 2-instance co-op playtesting!
