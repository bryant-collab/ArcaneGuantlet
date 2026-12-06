# Arcane Gauntlet — Items, Pickups & Death

> Status: **All rules locked** (2026-12-05). Numbers are starting values for playtesting.

## Core Rules

1. **Health drain:** every player loses **1 health per second**, as in the original. Food is a constant race.
2. **Inventory:** keys and Soul Vials are carried, with a **base limit of 10 items** (raised by Mule's Satchel).
3. **Dropping:** players can **drop any carried item** (keys, Soul Vials) on the floor for a teammate to pick up.
   - A dropped Soul Vial is a floor potion like any other, so anyone can **shoot it** for the half-strength blast.
   - **Intended trick:** a player can drop their own vial and shoot it for an instant blast without drinking it.
4. **Permanent upgrades are lost on death,** even if the player is revived.

## Core Pickups

| Item | Effect | Shootable? |
|---|---|---|
| **Roast Haunch** | +100 health | No |
| **Mead Flask** | +100 health | Yes, destroyed ("Grokk shot the food!") |
| **Tainted Mead** | −100 health | Yes, destroyed safely |
| **Bone Key** | Opens one door. Carried. | No |
| **Gold Hoard** | Score | No |
| **Cursed Chest** | Large score. May release enemies or a trap. | No |
| **Soul Vial** | Carried. Triggers your class potion effect. | Yes, half-strength blast with the shooter's effect |
| **Black Vial** | Damages you if drunk | Yes, still detonates the blast |

## Permanent Stat Upgrades

Kept until the player dies.

| Upgrade | Boost |
|---|---|
| **Ironbark Draught** | Armor |
| **Arcane Draught** | Magic power |
| **Ogre's Draught** | Shot power |
| **Quicksilver Draught** | Shot speed |
| **Berserker's Draught** | Melee power |
| **Mule's Satchel** | Carry capacity |

## Amulets (Timed, ~15s)

| Amulet | Effect |
|---|---|
| **Shadow Cloak** | Enemies lose track of you (aggro shifts to teammates) |
| **Aegis Ward** | No damage taken. Health drain still applies. |
| **Stench Charm** | Enemies flee from you |
| **Mirror Rune** | Shots bounce off walls |
| **Blink Stone** | Walk through walls |
| **Inferno Sigil** | Shots pierce through enemies |

## Hero Interactions

- **Troll Hide:** Grokk gets +125 health from food.
- **Imp Fetch:** grabs Gold Hoards only, never Cursed Chests, keys, food, or vials.
- **Shadow Cloak + Shadowstep:** they stack. Enemies retarget to teammates as normal.

## Death & Revival (Co-op)

1. When a player's health reaches 0, they drop a **Soul Stone** where they fell. Their carried items spill onto the floor.
2. The fallen player **spectates** teammates.
3. A living teammate **stands on the Soul Stone for 3 seconds** to revive them. Taking damage interrupts the revive.
4. The revived player returns with **300 health** and **no permanent upgrades**.
5. **Cost:** the revived player loses score. Proposed: **1,000 points, plus 500 more for each later revive in the same level**. Score cannot drop below 0.
6. If **every** player is dead at once with no Soul Ankh available, **the run is over**.

## Death in Solo Play

Chosen: **Arcade Continue + Soul Ankh**.

- **Arcade Continue:** on death, if the player has enough score to cover the cost, a centered HUD prompt displays `"Press <key> to respawn"` using the player's current **Respawn** keybind (default `Space`, rebindable in Keybinds) along with the score cost and decline key (`Esc` / Pause). Paying the score revives on the spot, like putting in another coin. The cost rises with each use (1,000 → 2,000 → 4,000...). If they can't pay (or decline), it's game over.
- **Soul Ankh:** a rare pickup (max 1 carried) that **auto-revives for free** when the player dies. In co-op it also lets a teammate **revive instantly** instead of standing on the stone for 3 seconds.

Alternatives considered (rejected; Hardcore may return as an optional mode):

| Option | Pros | Cons |
|---|---|---|
| Checkpoint shrines (respawn at the last shrine and pay score) | Forgiving, familiar | Breaks the "one long run" arcade flow |
| Hardcore toggle (no revives) | Great for veterans | Too punishing as the default |
| AI companion that can revive | Mirrors co-op | Large AI and dev cost |

## Open Questions
- None for now.
