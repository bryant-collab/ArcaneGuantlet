# Arcane Gauntlet — Playable Characters

> Status: **Roster, names, potions, passives, and milestone boosts updated for 5-hero roster** (2026-12-12). Numbers are starting values for playtesting.

## Design Rules

1. The original 4 heroes keep the **stat profiles of the classic Gauntlet classes** they replace, while the 5th hero (**Mythic**) adds a dedicated **aerial support / sustain** niche for 1–5 player co-op.
2. **Potions:** every potion still does the classic screen-wide damage (scaled by the Magic stat) **plus a class-specific side effect**. Weak-magic heroes get a stronger side effect to compensate.
3. **Passives:** small and always-on, with no buttons or cooldowns. They add flavor without changing the core role.
4. **Netcode-friendly:** no random procs. All effects are deterministic so the host can simulate them simply.

## Roster

| Slot | Original | Hero | Player Color | Name |
|---|---|---|---|---|
| P1 | Warrior | **Troll Berserker** | Red | Grokk |
| P2 | Valkyrie | **Gargoyle** | Blue | Vesper |
| P3 | Wizard | **Demonologist** | Yellow | Malachar |
| P4 | Elf | **Shadow Elf Assassin** | Green | Nyx |
| P5 | New (Support) | **Sylvan Fairy** | Moonlight Cyan | Mythic |

## Stat Profiles (relative, 1–5)

| Stat | Troll Berserker | Gargoyle | Demonologist | Shadow Elf | Sylvan Fairy |
|---|---|---|---|---|---|
| Armor | 3 | **5** | 1 | 2 | 1 |
| Shot Power | 3 | 3 | **5** | 2 | 2 |
| Shot Speed | 2 | 3 | 3 | **5** | 4 |
| Melee | **5** | 3 | 1 | 2 | 1 |
| Magic (Potion) | 1 | 3 | **5** | 3 | **5** |
| Move Speed | 2 | 3 | 3 | **5** | 4 |

## Potion & Passive Summary

| Hero | Potion Damage | Potion Side Effect | Passive |
|---|---|---|---|
| Troll Berserker | Low | **Bloodrage:** +50% melee & shot damage, +50% move speed for 6s | **Troll Hide:** food restores +25% more health |
| Gargoyle | Medium | **Petrify:** surviving enemies frozen 3s | **Stone Form:** after standing still 0.5s, take 50% less damage and gain +30% mana/stamina regen while not attacking |
| Demonologist | Very High | **Summon Pit:** an imp turret remains for 6s | **Imp Fetch:** imp auto-collects treasure within 1 tile |
| Shadow Elf | Medium | **Shadowstep:** invisible to enemies for 3s | **Venom Blades:** surviving dagger targets take +10 damage after 1s |
| Sylvan Fairy | Medium-Low | **Sanctuary Bloom:** heals all living heroes (+75 HP) & pauses 1 HP/s health drain for 6s | **Hovering Grace:** always flying (immune to floor-step hazards) & revives Soul Stones in 1.5s |

## Character Details

### Troll Berserker (Warrior / Red)
- **Look:** Hulking moss-green troll with red war paint, tusks, and bone trophies.
- **Projectile:** Thrown tusk-spear. Slow and heavy, with solid impact.
- **Melee:** Massive fist or club swings. The best in the game.
- **Potion — Bloodrage:** A screen-wide roar does low damage (like the original Warrior's magic). The Troll then glows red and gains **+50% melee and shot damage and +50% movement speed for 6 seconds**.
- **Passive — Troll Hide:** Food restores **+25% more health**, with a green regeneration shimmer.
- **Announcer:** "Troll needs food, badly!"

### Gargoyle (Valkyrie / Blue)
- **Look:** Blue-grey stone sentinel with folded wings and glowing eyes.
- **Projectile:** Stone shards.
- **Melee:** Stone claws. Solid.
- **Potion — Petrify:** A stone-crack shockwave does medium damage. Surviving enemies turn grey and are **frozen for 3 seconds**. Generators and Death are unaffected.
- **Passive — Stone Form:** After standing still for **0.5 seconds**, the Gargoyle tucks in its wings, takes **50% less damage** until it moves, and gains **+30% mana and stamina regeneration rate** while in Stone Form and not attacking. This makes it a natural doorway-holder.
- **Visual flavor:** Hits chip pebbles off the sprite instead of drawing blood.
- **Announcer:** "Gargoyle is about to crumble!"

### Demonologist (Wizard / Yellow)
- **Look:** Hooded cultist in sulfur-yellow robes with a small imp familiar on one shoulder.
- **Projectile:** Fireball. Hard-hitting ranged blast that deals **40% splash damage** to all enemies within **1 tile** of impact.
- **Melee:** Feeble staff jab. Very weak.
- **Potion — Summon Pit:** A hellmouth opens and swallows the screen, the **strongest potion damage** in the game. A **stationary imp turret** stays behind for **6 seconds**, firing at the nearest enemy.
- **Passive — Imp Fetch:** The shoulder imp auto-grabs **treasure within 1 tile**. It does not take keys, food, or potions, so those remain fair to share.
- **Announcer:** "Demonologist shot the food!"

### Shadow Elf Assassin (Elf / Green)
- **Look:** Dark-skinned drow in a hooded leather cloak with venom-green blades.
- **Projectile:** Poisoned daggers. Very fast and rapid-fire.
- **Melee:** Quick dagger slashes. Weak.
- **Potion — Shadowstep:** A screen-wide burst of shadow blades does medium damage. Nyx then fades out and is **ignored by enemies for 3 seconds**. Attacking does not break the effect.
- **Passive — Venom Blades:** Enemies that survive a dagger hit take **+10 poison damage 1 second later**, shown as a green tint.
- **Announcer:** "Shadow Elf needs food, badly!"

### Sylvan Fairy (Support / Moonlight Cyan)
- **Look:** Slender dark-fantasy sylvan fae in a tattered twilight-leaf cloak with softly glowing moonlight-cyan gossamer wings and a luminous lunar accent.
- **Flight & Animation:** **Always flying** — uses a continuous **wing-flap animation cycle** instead of walking animations, hovers elevated above her ground shadow disc with a gentle bob, and leaves a **short, faint trail of moonlight-cyan fairy dust** as she moves.
- **Projectile — Starlight Bolt (Resource Transfer):** Fast moonlight-cyan bolt with light offensive damage (`Shot Power 2`), high mana pool (`130`), and fast mana regeneration (`26–28/s`).
  - **Ally Aid:** Shooting a living teammate deals **0 damage** (even with Friendly Fire enabled), consumes the bolt, and restores **the exact mana cost spent on the shot** to whichever of the target's resources—**Magic or Stamina**—is currently lower (by percentage; Magic wins ties). This lets her fuel both casters (Malachar) and melee fighters (Grokk, Vesper, Nyx).
  - **Full-Resource Pass-Through:** If the teammate is already at **100% Magic and 100% Stamina**, the bolt passes straight through them so Mythic is never body-blocked in tight corridors.
- **Melee — Wing Gust:** Wide (`~75°` half-angle), quick wing-flap blast that deals very low damage (`Melee 1`) but applies a **strong deterministic knockback** (~1.5–2 tiles) to enemies in the arc. Ideal for peeling swarms off herself, clearing Soul Stones during revives, or shoving enemies into floor hazards. Bosses and generators are immune to knockback.
- **Potion — Sanctuary Bloom:** A luminous moonlight wave deals medium-low screen-wide damage (still kills The Reaper), **heals all living heroes for +75 HP**, and **pauses the 1 HP/s health drain for 6 seconds**.
- **Passive — Fae Aura & Hovering Grace:**
  - **Fae Aura:** While alive, emits a faintly visible moonlight-cyan aura (`2.25` unit base radius) that slows health drain by **25%** for herself and nearby teammates inside the ring.
  - **Always Flying:** Hovers over ground-step hazards (`LavaPool`, `SporeMushroom`, `BoneCluster`, and `CorrosiveSlime`) without triggering or taking damage from them. Walls, closed doors, enemy projectiles, Goblin bombs, and detonating `ArcaneRune` blasts still affect her normally.
  - **Swift Revive:** Revives fallen teammates' Soul Stones in **1.5 seconds** instead of 3 seconds.
- **Visual flavor:** Hits shed sparkling moonlight dust; ally transfers trigger a brief cyan sparkle pulse.
- **Announcer:** "Fairy needs food, badly!"

## Shot Potions

As in the original, shooting a potion on the floor sets it off immediately at reduced strength. A shot potion uses the **shooter's** class effect at **half damage and half duration**:

| Hero | Drunk Potion | Shot Potion |
|---|---|---|
| Troll Berserker | Bloodrage 6s | Bloodrage 3s |
| Gargoyle | Petrify 3s | Petrify 1.5s |
| Demonologist | Imp turret 6s | Imp turret 3s |
| Shadow Elf | Shadowstep 3s | Shadowstep 1.5s |
| Sylvan Fairy | Sanctuary Bloom (+75 HP, 6s drain pause) | Sanctuary Bloom (+35 HP, 3s drain pause) |

## Milestone Stat Boosts (Levels 5, 10, 15, 20)

All heroes share the standard **Level 5**, **Level 10**, and **Level 15** generic purchase tiers in the Stat Boost Shop, and unlock **4 hero-specific purchase options at Level 20**:

- **Level 5 (Shared Generic):**
  - *Arcane Reserves* (+10% Max Magic & Max Stamina per rank, max 10) — expands Mythic's battery pool.
  - *Potion Blast Power* (+10% Soul Vial damage per rank, max 10).
  - *Carry Capacity* (+1 inventory slot per rank, max 5).
- **Level 10 (Shared Generic):**
  - *Max Health* (+50 HP per rank, max 10).
  - *Armor Plating* (+3% damage reduction per rank, max 10) — shores up Mythic's low base Armor.
  - *Movement Speed* (+1% per rank, max 20).
- **Level 15 (Shared Generic):**
  - *Melee Attack Radius* (+10% Wing Gust reach/arc, max 10), *Melee Attack Speed* (+10%, max 10), *Melee Damage* (+10%, max 10).
  - *Ranged Shot Damage* (+10%, max 10), *Ranged Attack Speed* (+10% faster Starlight Bolt & resource transfer rate, max 10).
  - *Magic & Stamina Regen* (+10% per rank, max 10) — core multiplier for Mythic's mana/stamina transfer loop.
- **Level 20 (Mythic Hero-Specific — 10 ranks each):**
  - **Starlight Infusion (`MythicStarlightTransfer`):** **+10% per rank** bonus Magic/Stamina restored to teammates by Starlight Bolt (scales ally transfer above 100% of Mythic's shot cost at higher ranks).
  - **Gale Force (`MythicWingGustForce`):** **+10% per rank** Wing Gust knockback distance and arc width.
  - **Sanctuary Potency (`MythicSanctuaryHeal`):** **+10% per rank** team heal amount from Sanctuary Bloom (+75 HP base → up to +150 HP at rank 10).
  - **Sanctuary Grace (`MythicSanctuaryDuration`):** **+10% per rank** Sanctuary Bloom health-drain pause duration (6s base → up to 12s at rank 10).
  - **Fae Aura Mastery (`MythicFaeAura`):** **+5% per rank** additional Fae Aura health-drain slowdown (25% base → up to 75% at rank 10) and **+10% per rank** Fae Aura radius (2.25 units base → up to 4.5 units at rank 10).

## Shadowstep Aggro Rule

While Nyx is invisible, enemies targeting her **switch to the nearest visible player**. In solo play, they wander aimlessly. Teammates will feel it, which adds co-op tension and makes "Nyx ditched us!" moments part of the fun.

## Open Questions
- None for now.
