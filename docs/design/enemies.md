# Arcane Gauntlet — Enemies & Generators

> Status: **Core roster and extras locked** (2026-12-05). Numbers are starting values for playtesting.

## Design Rules

1. Each enemy keeps the **behavior of the original Gauntlet monster** it replaces. Only the theme changes.
2. Enemies and generators come in **3 tiers**, like the original. Higher tiers have more health and hit harder, and each tier is shown by a color or visual variant.
3. Hitting a generator **knocks it down one tier** before it is destroyed. Its spawns match its current tier.

## Roster

| Original | Enemy | Generator | Behavior |
|---|---|---|---|
| Ghost | **Wraith** | Haunted Crypt | Flies straight at players and explodes on contact. Can only be shot, not meleed. |
| Grunt | **Ghoul** | Bone Pile | Basic melee swarmer that rushes the nearest player. |
| Demon | **Hellhound** | Hell Portal | Spits fireballs at range and bites in melee. |
| Lobber | **Goblin Bomber** | Goblin Hut | Lobs bombs over walls and runs away from players. |
| Sorcerer | **Cultist Shade** | Ritual Circle | Blinks invisible and is immune to shots while unseen. |
| Death | **The Reaper** | Black Obelisk | Drains health on touch, then vanishes. Can only be killed by a potion. |

## Enemy Details

### Wraith (Ghost)
- **Look:** Tattered spectral shroud with a skull face and a pale blue glow.
- **Attack:** Contact explosion. It dies when it hits a player.
- **Rule:** Immune to melee. Players must shoot it.

### Ghoul (Grunt)
- **Look:** Hunched, grey-skinned corpse-eater with long claws.
- **Attack:** Repeated claw swipes in melee.
- **Rule:** The "fodder" enemy. It appears in big swarms.

### Hellhound (Demon)
- **Look:** Charred black hound with glowing cracks of magma.
- **Attack:** Fireball at range and a bite up close.
- **Rule:** The main ranged threat in open rooms.

### Goblin Bomber (Lobber)
- **Look:** Scrawny goblin with a satchel of fizzing bombs.
- **Attack:** Arcing bombs that fly over walls.
- **Rule:** Keeps its distance and flees when approached.

### Cultist Shade (Sorcerer)
- **Look:** Robed figure that flickers in and out of sight.
- **Attack:** Melee touch.
- **Rule:** Periodically turns invisible. Shots pass through it while it is invisible.

### The Reaper (Death)
- **Look:** Classic hooded reaper with a scythe.
- **Attack:** Drains health on contact (up to a cap, as in the original), then vanishes.
- **Rule:** Immune to shots and melee. **Only potions kill it**, for a big score bonus.

## Interactions With Hero Abilities

| Ability | Effect on Enemies |
|---|---|
| Petrify (Gargoyle) | Freezes all enemies **except the Reaper**. Generators are unaffected. |
| Shadowstep (Shadow Elf) | All enemies lose track of Nyx, including Shades and the Reaper. |
| Imp Turret (Demonologist) | Targets the nearest enemy. Cannot hit invisible Shades or the Reaper. |
| Bloodrage (Troll) | Bonus damage applies to generators too, so Grokk is the generator breaker. |
| Sanctuary Bloom (Fairy) | Medium-low damage kills the Reaper as normal, while healing all living heroes and pausing health drain. |
| Wing Gust (Fairy) | Knocks back non-boss enemies in the melee arc. Generators and the Bone Dragon are unaffected. |

## Extras (Inspired by Later Gauntlet Entries)

These enemies have **no generators**. They are placed by the level designer or appear in deeper levels to add variety.

| Inspiration | Enemy | Behavior |
|---|---|---|
| Thief | **Kobold Pickpocket** | Sprints at the richest player, steals a potion or treasure, and flees toward the exit. Killing it drops the loot plus a bonus. |
| Mugger | **Blood Leech** | Latches on and drains health over time until shot off by a teammate or killed. |
| "It" | **Cursed Hex** | A floating rune that marks a player on touch. Every enemy targets the marked player until they pass the mark to someone else by touching them. |
| Super Sorcerer | **Cult Archmage** | Teleports around the room and fires hex bolts. Invisible between teleports. |
| Acid Puddle | **Corrosive Slime** | A slow, unkillable hazard that wanders and burns anyone who steps in it. |
| Dragon | **Bone Dragon** (boss) | A large multi-tile boss with a breath attack and many hit points. It guards key levels and requires a team effort to kill. |

### Extras Interactions

| Ability | Effect |
|---|---|
| Imp Fetch (Demonologist) | Auto-grabs loot dropped by a killed Kobold. |
| Shadowstep (Shadow Elf) | If Nyx is Hexed, the Hex jumps to the nearest teammate. The co-op tension is intended. |
| Petrify (Gargoyle) | Freezes the Kobold, Leech, and Archmage. The Slime and Bone Dragon are only slowed. |
| Stone Form (Gargoyle) | Leeches cannot latch onto a Gargoyle in Stone Form. |
| Hovering Grace (Fairy) | Mythic flies safely over Corrosive Slime and floor-step hazards without taking damage. |
| Wing Gust (Fairy) | Knocks back Kobolds, Blood Leeches, and Archmages. The Slime and Bone Dragon are immune to knockback. |

## Open Questions
- None for now.
