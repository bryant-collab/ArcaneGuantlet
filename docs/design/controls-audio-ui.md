# Arcane Gauntlet — Controls, Audio & UI

> Status: **Core rules locked** (2026-12-05).

## Controls & Input

- **Players per machine:** **1 player per PC** (Solo or Online Co-op; no local couch co-op).
- **Movement:** `WASD` / Left Stick.
- **Aiming:** Independent aim with **Mouse** or **Right Stick** (twin-stick / mouse-aim).
- **Primary Attack (Ranged):** Dedicated fire button (`LMB` / Right Trigger).
- **Melee:** Dedicated melee button (`RMB` or `E` / Face Button or Left Trigger) rather than bump-to-melee.
- **Potion & Drop:** Dedicated buttons to drink a carried Soul Vial (`Q` / `Space`) or drop a carried item (`G` / `R`) on the floor for teammates.
- **Pause / Menu:** Dedicated pause/menu button (`Esc` / `Start`).
- **Respawn / Continue:** Dedicated respawn button (`Space` / Gamepad `A`) for Solo Arcade Continue when fallen with enough score. All keyboard/mouse actions are rebindable in the Keybinds menu (`user://keybinds.json`).

## Audio Direction

- **Music:** **Synthesized dark-fantasy retro** — original looping dungeon tracks (FM/chiptune organ, bass drones, arcade synth) generated directly for the project.
- **SFX:** Crisp synthesized arcade/dark-fantasy sound effects (spear throws, club impacts, stone chips, spells, door unlocks, gold chimes, generator cracks).
- **Status Alerts (Non-TTS):** Instead of robotic TTS announcer lines, critical events use **distinct non-text visual HUD cues + signature alert chimes**:
  - Low health: flashing **Roast Haunch** icon in the player's HUD card + urgent warning chime.
  - Food shot: brief shattered-flask icon flash + comedic sting.
  - Reaper / Boss arrival: pulsing skull/boss cue + dramatic sting.
  - *(Audio hooks stay modular so optional voiced announcer lines can be dropped in later if ever desired.)*

## HUD & Persistence

- **HUD Layout:** **Classic Gauntlet right-hand sidebar** showing all 4 hero slots (portrait, player name, HP, score, carried keys, and carried Soul Vials) plus active timed amulet indicators.
- **Solo Respawn Prompt:** When a solo player dies with enough score for an Arcade Continue, a centered HUD prompt displays `"Press <key> to respawn"` using the player's current **Respawn** keybind (default `Space`), along with the score cost and decline key (`Esc` / Pause keybind).
- **Persistence:** **Local High Score Table** only (no mid-run save/resume).
- **Player Names:** Players enter their **display name in the lobby** (or solo start screen) so scores are recorded on the high score table.

## Open Questions
- None for now.
