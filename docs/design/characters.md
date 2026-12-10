# Arcane Gauntlet — Playable Characters

> Status: **Roster, names, potions, and passives locked** (2026-12-05). Numbers are starting values for playtesting.

## Design Rules

1. Each hero keeps the **stat profile of the original Gauntlet class** it replaces, so the 4-player balance and "feel" are preserved.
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

## Stat Profiles (relative, 1–5)

| Stat | Troll Berserker | Gargoyle | Demonologist | Shadow Elf |
|---|---|---|---|---|
| Armor | 3 | **5** | 1 | 2 |
| Shot Power | 3 | 3 | **5** | 2 |
| Shot Speed | 2 | 3 | 3 | **5** |
| Melee | **5** | 3 | 1 | 2 |
| Magic (Potion) | 1 | 3 | **5** | 3 |
| Move Speed | 2 | 3 | 3 | **5** |

## Potion & Passive Summary

| Hero | Potion Damage | Potion Side Effect | Passive |
|---|---|---|---|
| Troll Berserker | Low | **Bloodrage:** +50% melee & shot damage, +50% move speed for 6s | **Troll Hide:** food restores +25% more health |
| Gargoyle | Medium | **Petrify:** surviving enemies frozen 3s | **Stone Form:** after standing still 0.5s, take 50% less damage and gain +30% mana/stamina regen while not attacking |
| Demonologist | Very High | **Summon Pit:** an imp turret remains for 8s | **Imp Fetch:** imp auto-collects treasure within 1 tile |
| Shadow Elf | Medium | **Shadowstep:** invisible to enemies for 3s | **Venom Blades:** surviving dagger targets take +10 damage after 1s |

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
- **Projectile:** Fireball. Hard-hitting ranged blast (+20% base shot damage bonus) that deals **50% splash damage** to all enemies within **1.5 tiles** of impact.
- **Melee:** Feeble staff jab. Very weak.
- **Potion — Summon Pit:** A hellmouth opens and swallows the screen, the **strongest potion damage** in the game. A **stationary imp turret** stays behind for **8 seconds**, firing at the nearest enemy.
- **Passive — Imp Fetch:** The shoulder imp auto-grabs **treasure within 1 tile**. It does not take keys, food, or potions, so those remain fair to share.
- **Announcer:** "Demonologist shot the food!"

### Shadow Elf Assassin (Elf / Green)
- **Look:** Dark-skinned drow in a hooded leather cloak with venom-green blades.
- **Projectile:** Poisoned daggers. Very fast and rapid-fire.
- **Melee:** Quick dagger slashes. Weak.
- **Potion — Shadowstep:** A screen-wide burst of shadow blades does medium damage. Nyx then fades out and is **ignored by enemies for 3 seconds**. Attacking does not break the effect.
- **Passive — Venom Blades:** Enemies that survive a dagger hit take **+10 poison damage 1 second later**, shown as a green tint.
- **Announcer:** "Shadow Elf needs food, badly!"

## Shot Potions

As in the original, shooting a potion on the floor sets it off immediately at reduced strength. A shot potion uses the **shooter's** class effect at **half damage and half duration**:

| Hero | Drunk Potion | Shot Potion |
|---|---|---|
| Troll Berserker | Bloodrage 6s | Bloodrage 3s |
| Gargoyle | Petrify 3s | Petrify 1.5s |
| Demonologist | Imp turret 8s | Imp turret 4s |
| Shadow Elf | Shadowstep 3s | Shadowstep 1.5s |

## Shadowstep Aggro Rule

While Nyx is invisible, enemies targeting her **switch to the nearest visible player**. In solo play, they wander aimlessly. Teammates will feel it, which adds co-op tension and makes "Nyx ditched us!" moments part of the fun.

## Open Questions
- None for now.
