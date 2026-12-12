# Arcane Gauntlet — Online Multiplayer

> Status: **Core decisions locked** (2026-12-05). Numbers are starting values for playtesting.

## Decisions

| Topic | Decision |
|---|---|
| Engine | **Godot 4.7 (.NET / C#)**, which requires the .NET 8 SDK or newer |
| Initial release | **Self-hosted internet play** (one player hosts, others connect directly) |
| Future | Steam: invites, relay servers, public matchmaking |
| Camera | **Shared screen only**. Separate cameras were considered and rejected because of the extra simulation and bandwidth cost. |
| Players per PC | **1 player per PC** (solo or online; no local couch co-op) |
| Duplicate heroes | **Not allowed**. Each hero can be picked by only one player. |
| Finding a game | **Join codes**. Public matchmaking comes later with Steam. |
| Host disconnects | **Run ends** for everyone |
| Friendly fire | **Lobby setting, off by default** |

## Architecture: Host-Authoritative

- The **host runs the entire simulation**: enemies, generators, pickups, damage, score, and death and revive.
- **Clients send only inputs** (movement, fire, potion, drop) to the host, about 60 times per second.
- **The host sends world snapshots** about 30 times per second.
- **Client-side prediction** makes the local hero move immediately. The host corrects it if needed.
- **Interpolation:** other players and enemies are drawn about 100ms in the past so they move smoothly.
- **Conflicts:** the host resolves ties, such as two players grabbing the same item.
- **Target:** playable at up to about 150ms ping.

### Godot Implementation Notes

- **Transport:** `ENetMultiplayerPeer` (UDP), using reliable channels for events and unreliable channels for snapshots.
- **Swap-ready:** all networking goes through our own interface (e.g. `INetTransport`), so Steam can later replace ENet without touching gameplay code. The community GodotSteam library provides a Steam peer.
- **Horde-friendly sync:** use a **custom packed snapshot system** for enemies instead of a `MultiplayerSynchronizer` per enemy. Hundreds of individually synced nodes would be too costly in bandwidth and CPU.
- **Deterministic gameplay rules** (no random procs, as already designed) keep prediction and corrections simple.

## Join Codes Without a Server

For the first release there is **no matchmaking server**:

1. The host's game finds its public IP address and opens a port automatically using Godot's built-in **UPnP** support.
2. The game turns the IP and port into a short, readable **join code**, e.g. `GRKK-7Q2M-XV`.
3. Clients enter the code, the game decodes the address, and connects directly.

**Fallbacks when UPnP fails** (some routers, mobile hotspots, or internet providers that share one public IP across many customers):
- Manual port forwarding (show the port and a help link in the host screen).
- A virtual LAN tool (Tailscale, ZeroTier, etc.), joined by direct IP.
- **Steam's relay servers** remove this problem entirely in the later release.

## Lobby Flow

```mermaid
flowchart LR
    A["Host: Create Lobby"] --> B["Join code shown"]
    B --> C["Players join with code"]
    C --> N["Players enter display name"]
    N --> D["Hero select (first come, locked)"]
    D --> E["Host sets options: friendly fire"]
    E --> F["All ready, host starts"]
```

## Camera

- **Shared screen only:** one screen for all players, and nobody can walk past its edges.
- The camera follows the **center of the living players**. Spectating (dead) players do not pull the camera.
- The host simulates only about one screen's area at full detail, plus a small buffer around it, which keeps CPU and bandwidth low.
- Every client receives the same snapshot, which keeps the network code simple.

## Join, Leave & Disconnect

| Situation | Behavior |
|---|---|
| **Drop-in** | Players can join mid-run with any free hero. They spawn next to a living player with starting health and 0 score. |
| **Leave** | The hero is removed and carried items drop to the floor. |
| **Client disconnect** | The hero becomes a Soul Stone. Their slot, hero, and score are held for **60 seconds** for reconnection. |
| **Host disconnect** | The run ends. Clients return to the main menu with a message. |
| **Pause** | No pausing during levels online. The host can pause between levels. |

## Friendly Fire (Lobby Setting)

- **Off (default):** shots and melee pass through teammates.
- **On:** only **direct** player shots and melee damage teammates — **except** Mythic's Starlight Bolt, which always acts as a friendly Magic/Stamina transfer (or passes through if the target's Magic and Stamina are both full). Everything else affects **enemies only**: potions (including shot vials), Bloodrage, Venom Blades poison, and the Imp Turret.

## Open Questions
- None for now.
