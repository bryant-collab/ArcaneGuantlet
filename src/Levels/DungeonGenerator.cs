using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Levels;

/// <summary>
/// Pure-C# deterministic 20-floor (+ Endless Loop 21+) procedural dungeon generator.
/// Uses only <see cref="DeterministicRng"/> seeded from (runSeed, floorNumber).
/// </summary>
public static class DungeonGenerator
{
    private const float GeneratorCheckRadius = 0.96f;
    private const float PickupCheckRadius = 0.45f;
    private const float TorchMinSpacingSq = 4.5f * 4.5f;
    private const int MinTorchCount = 10;
    private const int MaxTorchCount = 18;
    private const int MaxPlacedEnemies = 22;

    private static readonly FloorPickupKind[] UpgradePool =
    [
        FloorPickupKind.UpgradeIronbarkDraught,
        FloorPickupKind.UpgradeArcaneDraught,
        FloorPickupKind.UpgradeOgresDraught,
        FloorPickupKind.UpgradeQuicksilverDraught,
        FloorPickupKind.UpgradeBerserkersDraught,
        FloorPickupKind.UpgradeMulesSatchel,
    ];

    private static readonly FloorPickupKind[] AmuletPool =
    [
        FloorPickupKind.AmuletShadowCloak,
        FloorPickupKind.AmuletAegisWard,
        FloorPickupKind.AmuletStenchCharm,
        FloorPickupKind.AmuletMirrorRune,
        FloorPickupKind.AmuletBlinkStone,
        FloorPickupKind.AmuletInfernoSigil,
    ];

    private static readonly Vector2I[] CardinalDirs =
    [
        new Vector2I(1, 0),
        new Vector2I(-1, 0),
        new Vector2I(0, 1),
        new Vector2I(0, -1),
    ];

    private struct RoomDraft
    {
        public int X;
        public int Z;
        public int Width;
        public int Height;
        public bool IsStartRoom;
        public bool IsExitRoom;
        public bool IsBossRoom;
        public bool IsSecretRoom;

        public Vector2I Center => new(X + Width / 2, Z + Height / 2);

        public bool Contains(int gx, int gz)
        {
            return gx >= X && gx < X + Width && gz >= Z && gz < Z + Height;
        }
    }

    private readonly record struct DoorSpanCandidate(
        int StartX,
        int StartZ,
        int Length,
        bool IsHorizontal);

    private readonly record struct AlcoveCandidate(
        int EntranceX,
        int EntranceZ,
        int InteriorX,
        int InteriorZ,
        int InteriorW,
        int InteriorH);

    /// <summary>
    /// Returns true for Floor 10, Floor 20, and every 10th floor in Endless Loop.
    /// </summary>
    public static bool IsBossFloor(int floorNumber)
    {
        return floorNumber >= 10 && floorNumber % 10 == 0;
    }

    /// <summary>
    /// Returns true only when warping from <paramref name="currentFloor"/> to <paramref name="targetFloor"/>
    /// is valid and strictly never skips past a boss floor.
    /// </summary>
    public static bool CanWarpSafelyToFloor(int currentFloor, int targetFloor)
    {
        if (IsBossFloor(currentFloor) || targetFloor <= currentFloor + 1)
        {
            return false;
        }

        for (int f = currentFloor + 1; f < targetFloor; f++)
        {
            if (IsBossFloor(f))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Deterministically generates one of the handcrafted Timed Treasure Rooms for
    /// (<paramref name="runSeed"/>, <paramref name="sourceFloor"/>).
    /// </summary>
    public static DungeonMap GenerateTreasureRoom(ulong runSeed, int sourceFloor, int playerCount = 1)
    {
        return HandcraftedRooms.BuildTimedTreasureRoom(runSeed, sourceFloor, playerCount);
    }

    /// <summary>
    /// Deterministically generates a complete, soft-lock-free dungeon floor for
    /// (<paramref name="runSeed"/>, <paramref name="floorNumber"/>).
    /// </summary>
    public static DungeonMap GenerateFloor(ulong runSeed, int floorNumber, int playerCount = 1)
    {
        int floor = Math.Max(1, floorNumber);
        int clampedPlayers = MultiplayerBalance.ClampPlayerCount(playerCount);
        ulong floorSeed = DeriveFloorSeed(runSeed, floor);
        var rng = new DeterministicRng(floorSeed);
        bool isBossFloor = IsBossFloor(floor);

        GetGridDimensions(floor, isBossFloor, out int width, out int height, out int targetRoomCount);

        var tiles = new DungeonTile[width * height];
        InitializeWallsAndPerimeter(tiles, width, height);

        int bossOriginX = width - 1 - HandcraftedRooms.BossArenaWidth;
        int bossOriginZ = (height - HandcraftedRooms.BossArenaHeight) / 2;
        int maxRoomRightX = isBossFloor ? bossOriginX - 2 : width - 2;

        // 1. Place non-overlapping rectangular procedural rooms (at least 7x7 each).
        List<RoomDraft> rooms = GenerateRooms(width, height, maxRoomRightX, targetRoomCount, rng);
        for (int i = 0; i < rooms.Count; i++)
        {
            CarveRect(tiles, width, height, rooms[i].X, rooms[i].Z, rooms[i].Width, rooms[i].Height);
        }

        // 2. Connect procedural rooms with 3-tile-wide corridors (MST + 1..2 loop edges).
        ConnectRoomsWithCorridors(tiles, width, height, rooms, rng);

        var reservedTiles = new bool[width * height];
        var pickups = new List<DungeonPickupSpawn>(32);
        var generators = new List<DungeonGeneratorSpawn>(12);
        var enemies = new List<DungeonEnemySpawn>(MaxPlacedEnemies + 1);
        var preplacedTorches = new List<DungeonTorchPlacement>(8);

        int startRoomIdx;
        int exitRoomIdx;
        Vector2I exitTile;

        if (isBossFloor)
        {
            // 3a. Stamp handcrafted Bone Dragon Boss Arena at the far east end of the floor.
            HandcraftedRooms.BossArenaStampResult bossStamp = HandcraftedRooms.StampBossArena(
                tiles,
                width,
                height,
                reservedTiles,
                bossOriginX,
                bossOriginZ,
                floor,
                enemies,
                pickups,
                preplacedTorches,
                clampedPlayers);

            // Connect the easternmost procedural room to the Boss Arena via a 3-tile-wide grand entry corridor.
            int anchorRoomIdx = SelectBossCorridorAnchorRoom(rooms, bossOriginZ + HandcraftedRooms.BossArenaHeight / 2);
            CarveGrandBossCorridor(tiles, width, height, rooms[anchorRoomIdx], bossOriginX, bossStamp.EntryCorridorZ);

            // Reserve the immediate 3-tile threshold entering the boss chamber.
            reservedTiles[(bossStamp.EntryCorridorZ - 1) * width + (bossOriginX - 1)] = true;
            reservedTiles[bossStamp.EntryCorridorZ * width + (bossOriginX - 1)] = true;
            reservedTiles[(bossStamp.EntryCorridorZ + 1) * width + (bossOriginX - 1)] = true;

            exitRoomIdx = rooms.Count;
            rooms.Add(new RoomDraft
            {
                X = bossStamp.RoomX,
                Z = bossStamp.RoomZ,
                Width = bossStamp.RoomWidth,
                Height = bossStamp.RoomHeight,
                IsStartRoom = false,
                IsExitRoom = true,
                IsBossRoom = true,
                IsSecretRoom = false,
            });

            // Anti-shortcut rule: place Start Room at maximum BFS walking distance from the Boss Arena.
            startRoomIdx = SelectFurthestStartRoomFromBoss(
                tiles,
                width,
                height,
                rooms,
                exitRoomIdx,
                new Vector2I(bossOriginX, bossStamp.EntryCorridorZ));

            RoomDraft s = rooms[startRoomIdx];
            s.IsStartRoom = true;
            rooms[startRoomIdx] = s;

            exitTile = bossStamp.ExitTile;
        }
        else
        {
            // 3b. Pick Start Room and Exit Room at maximum BFS walking distance.
            SelectStartAndExitRooms(tiles, width, height, rooms, out startRoomIdx, out exitRoomIdx);

            RoomDraft exitRoom = rooms[exitRoomIdx];
            exitTile = exitRoom.Center;
            tiles[exitTile.Y * width + exitTile.X].Kind = DungeonTileKind.ExitStairs;
            reservedTiles[exitTile.Y * width + exitTile.X] = true;
        }

        RoomDraft startRoom = rooms[startRoomIdx];

        // 4. Place 4 well-spaced HeroSpawns in Start Room.
        Vector2I[] heroSpawnTiles = PickHeroSpawnTiles(startRoom);
        var heroSpawns = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            heroSpawns[i] = GridToWorld(heroSpawnTiles[i].X, heroSpawnTiles[i].Y, width, height);
            reservedTiles[heroSpawnTiles[i].Y * width + heroSpawnTiles[i].X] = true;
        }

        // 5. Optional Exit Warp (strictly never placed on or skipping past a boss floor) and Treasure Portal.
        Vector2I? exitWarpTile = null;
        int exitWarpTargetFloor = 0;
        if (!isBossFloor && floor >= 3 && floor % 3 == 0)
        {
            int candidateTarget = (floor >= 6 && rng.NextInt(3) == 0 && CanWarpSafelyToFloor(floor, floor + 3))
                ? floor + 3
                : floor + 2;

            if (CanWarpSafelyToFloor(floor, candidateTarget)
                && TryPickSpecialFeatureTile(tiles, width, height, rooms, reservedTiles, startRoomIdx, exitRoomIdx, rng, out Vector2I warpTile))
            {
                tiles[warpTile.Y * width + warpTile.X].Kind = DungeonTileKind.ExitWarp;
                reservedTiles[warpTile.Y * width + warpTile.X] = true;
                exitWarpTile = warpTile;
                exitWarpTargetFloor = candidateTarget;
            }
        }

        Vector2I? treasurePortalTile = null;
        if (ShouldSpawnTreasurePortal(floor))
        {
            if (TryPickSpecialFeatureTile(tiles, width, height, rooms, reservedTiles, startRoomIdx, exitRoomIdx, rng, out Vector2I portalTile))
            {
                tiles[portalTile.Y * width + portalTile.X].Kind = DungeonTileKind.TreasurePortal;
                reservedTiles[portalTile.Y * width + portalTile.X] = true;
                treasurePortalTile = portalTile;
            }
        }

        // 6. Connected Doors + guaranteed pre-door Bone Keys.
        PlaceConnectedDoors(
            tiles,
            width,
            height,
            rooms,
            reservedTiles,
            heroSpawnTiles[0],
            startRoomIdx,
            exitRoomIdx,
            floor,
            pickups,
            rng);

        // 7. Breakable Cracked Wall alcoves (1..2 per floor) with loot.
        PlaceCrackedWallAlcoves(tiles, width, height, reservedTiles, floor, pickups, rng);

        // 8. Secret Wall alcove (1 per floor) with bonus loot.
        PlaceSecretWallRoom(tiles, width, height, rooms, reservedTiles, floor, pickups, rng);

        // 9. Teleporters on floors >= 2 (never inside Start, Exit, or Boss rooms).
        var teleporters = new List<DungeonTeleporterPair>(2);
        if (floor >= 2)
        {
            PlaceTeleporters(tiles, width, height, rooms, reservedTiles, floor, teleporters, rng);
        }

        // 10. Decorative Pillars in larger procedural rooms (verified not to break connectivity).
        DungeonBiome biome = BiomeTheme.GetBiomeForFloor(floor);
        PlacePillars(tiles, width, height, rooms, reservedTiles, heroSpawnTiles[0], exitTile, biome, rng);

        // 11. Connectivity & Soft-Lock Guarantee BEFORE entity/pickup finalization.
        EnsureExitReachableWithoutSoftLock(tiles, width, height, heroSpawnTiles[0], exitTile, pickups);

        // 12. Wall-mounted Torches (preserving handcrafted Boss Arena torches on boss floors).
        List<DungeonTorchPlacement> torches = PlaceTorches(tiles, width, height, rooms, preplacedTorches, rng);

        // 13. Escalating Generators, Enemies, Pickups, and Biome Floor Splotches.
        PlaceGenerators(tiles, width, height, rooms, reservedTiles, isBossFloor, floor, generators, rng);
        PlaceEnemies(tiles, width, height, rooms, reservedTiles, isBossFloor, floor, generators, enemies, rng);
        PlaceFloorPickups(tiles, width, height, rooms, reservedTiles, isBossFloor, floor, clampedPlayers, generators, pickups, rng);

        var hazards = new List<DungeonHazardSpawn>(16);
        PlaceBiomeHazards(tiles, width, height, rooms, reservedTiles, biome, floor, generators, pickups, hazards, rng);

        // 14. Build immutable room descriptors and final DungeonMap.
        var finalRooms = new DungeonRoomRect[rooms.Count];
        for (int i = 0; i < rooms.Count; i++)
        {
            RoomDraft r = rooms[i];
            finalRooms[i] = new DungeonRoomRect(
                r.X,
                r.Z,
                r.Width,
                r.Height,
                r.IsStartRoom,
                r.IsExitRoom,
                r.IsBossRoom,
                r.IsSecretRoom);
        }

        return new DungeonMap(
            floorNumber: floor,
            floorSeed: floorSeed,
            width: width,
            height: height,
            isBossFloor: isBossFloor,
            isTreasureRoom: false,
            tiles: tiles,
            heroSpawns: heroSpawns,
            exitTile: exitTile,
            isExitLocked: isBossFloor,
            exitWarpTile: exitWarpTile,
            exitWarpTargetFloor: exitWarpTargetFloor,
            treasurePortalTile: treasurePortalTile,
            teleporters: teleporters.ToArray(),
            generatorSpawns: generators.ToArray(),
            enemySpawns: enemies.ToArray(),
            pickupSpawns: pickups.ToArray(),
            torchPlacements: torches.ToArray(),
            rooms: finalRooms,
            hazardSpawns: hazards.ToArray());
    }

    private static ulong DeriveFloorSeed(ulong runSeed, int floorNumber)
    {
        ulong z = runSeed
            ^ (unchecked((ulong)(uint)floorNumber) * 0x9E3779B97F4A7C15UL)
            ^ 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    private static bool ShouldSpawnTreasurePortal(int floor)
    {
        if (IsBossFloor(floor))
        {
            return false;
        }

        return floor is 3 or 7 or 12 or 16
            || (floor > 20 && floor % 4 == 3);
    }

    private static void GetGridDimensions(int floor, bool isBossFloor, out int width, out int height, out int targetRooms)
    {
        if (isBossFloor)
        {
            if (floor <= 14)
            {
                width = 55;
                height = 31;
                targetRooms = 6;
            }
            else
            {
                width = 59;
                height = 33;
                targetRooms = 7;
            }

            return;
        }

        if (floor <= 4)
        {
            width = 37;
            height = 29;
            targetRooms = 5 + (floor >= 3 ? 1 : 0);
        }
        else if (floor <= 9)
        {
            width = 43;
            height = 31;
            targetRooms = 6 + (floor >= 7 ? 1 : 0);
        }
        else if (floor <= 14)
        {
            width = 47;
            height = 33;
            targetRooms = 7 + (floor >= 12 ? 1 : 0);
        }
        else
        {
            width = 51;
            height = 35;
            targetRooms = 8 + (floor >= 17 ? 1 : 0);
        }
    }

    private static void InitializeWallsAndPerimeter(DungeonTile[] tiles, int width, int height)
    {
        for (int gz = 0; gz < height; gz++)
        {
            int row = gz * width;
            bool zBorder = gz == 0 || gz == height - 1;
            for (int gx = 0; gx < width; gx++)
            {
                bool isOuter = zBorder || gx == 0 || gx == width - 1;
                tiles[row + gx] = new DungeonTile
                {
                    Kind = DungeonTileKind.Wall,
                    IsOuterPerimeter = isOuter,
                };
            }
        }
    }

    private static List<RoomDraft> GenerateRooms(
        int width,
        int height,
        int maxRoomRightX,
        int targetRoomCount,
        DeterministicRng rng)
    {
        var rooms = new List<RoomDraft>(targetRoomCount + 1);
        int playableW = maxRoomRightX - 2;
        int maxRoomW = playableW >= 37 ? 10 : 9;
        int maxRoomH = height >= 31 ? 9 : 8;
        const int minRoomSize = 7;
        const int padding = 2;

        int attempts = 400;
        for (int attempt = 0; attempt < attempts && rooms.Count < targetRoomCount; attempt++)
        {
            int rw = rng.NextInt(minRoomSize, maxRoomW + 1);
            int rh = rng.NextInt(minRoomSize, maxRoomH + 1);

            int maxX = maxRoomRightX - rw;
            int maxZ = height - 2 - rh;
            if (maxX < 2 || maxZ < 2)
            {
                continue;
            }

            int rx = rng.NextInt(2, maxX + 1);
            int rz = rng.NextInt(2, maxZ + 1);

            if (OverlapsExisting(rooms, rx, rz, rw, rh, padding))
            {
                continue;
            }

            rooms.Add(new RoomDraft
            {
                X = rx,
                Z = rz,
                Width = rw,
                Height = rh,
            });
        }

        // Deterministic grid fallback if random placement yielded fewer than 5 rooms.
        if (rooms.Count < 5)
        {
            rooms.Clear();
            int cols = 3;
            int rows = 2;
            int innerW = Math.Max(12, maxRoomRightX - 2);
            int innerH = height - 4;
            int cellW = innerW / cols;
            int cellH = innerH / rows;

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    int rw = Math.Clamp(cellW - 2, minRoomSize, maxRoomW);
                    int rh = Math.Clamp(cellH - 2, minRoomSize, maxRoomH);
                    int cellOriginX = 2 + c * cellW;
                    int cellOriginZ = 2 + r * cellH;
                    int rx = Math.Clamp(cellOriginX, 2, Math.Max(2, maxRoomRightX - rw));
                    int rz = Math.Clamp(cellOriginZ, 2, Math.Max(2, height - 2 - rh));

                    if (!OverlapsExisting(rooms, rx, rz, rw, rh, 1))
                    {
                        rooms.Add(new RoomDraft
                        {
                            X = rx,
                            Z = rz,
                            Width = rw,
                            Height = rh,
                        });
                    }
                }
            }
        }

        return rooms;
    }

    private static bool OverlapsExisting(List<RoomDraft> rooms, int x, int z, int w, int h, int pad)
    {
        for (int i = 0; i < rooms.Count; i++)
        {
            RoomDraft other = rooms[i];
            bool disjoint = x + w + pad <= other.X
                || other.X + other.Width + pad <= x
                || z + h + pad <= other.Z
                || other.Z + other.Height + pad <= z;
            if (!disjoint)
            {
                return true;
            }
        }

        return false;
    }

    private static void CarveRect(DungeonTile[] tiles, int width, int height, int x, int z, int w, int h)
    {
        int x0 = Math.Max(1, x);
        int z0 = Math.Max(1, z);
        int x1 = Math.Min(width - 2, x + w - 1);
        int z1 = Math.Min(height - 2, z + h - 1);

        for (int gz = z0; gz <= z1; gz++)
        {
            int row = gz * width;
            for (int gx = x0; gx <= x1; gx++)
            {
                if (!tiles[row + gx].IsOuterPerimeter)
                {
                    tiles[row + gx].Kind = DungeonTileKind.Floor;
                }
            }
        }
    }

    private static void ConnectRoomsWithCorridors(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        DeterministicRng rng)
    {
        int n = rooms.Count;
        if (n <= 1)
        {
            return;
        }

        var connected = new bool[n];
        var edgeExists = new bool[n * n];
        connected[0] = true;
        int connectedCount = 1;

        // Prim's MST for guaranteed full connectivity.
        while (connectedCount < n)
        {
            int bestA = -1;
            int bestB = -1;
            int bestDist = int.MaxValue;

            for (int a = 0; a < n; a++)
            {
                if (!connected[a])
                {
                    continue;
                }

                Vector2I ca = rooms[a].Center;
                for (int b = 0; b < n; b++)
                {
                    if (connected[b])
                    {
                        continue;
                    }

                    Vector2I cb = rooms[b].Center;
                    int dist = Math.Abs(ca.X - cb.X) + Math.Abs(ca.Y - cb.Y);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestA = a;
                        bestB = b;
                    }
                }
            }

            if (bestA < 0 || bestB < 0)
            {
                break;
            }

            CarveWideCorridor(tiles, width, height, rooms[bestA].Center, rooms[bestB].Center, rng.NextInt(2) == 0);
            connected[bestB] = true;
            edgeExists[bestA * n + bestB] = true;
            edgeExists[bestB * n + bestA] = true;
            connectedCount++;
        }

        // Add 1..2 loop corridors for classic Gauntlet navigation variety.
        int desiredLoops = n >= 7 ? 2 : 1;
        for (int loop = 0; loop < desiredLoops; loop++)
        {
            int bestA = -1;
            int bestB = -1;
            int bestDist = int.MaxValue;

            for (int a = 0; a < n; a++)
            {
                Vector2I ca = rooms[a].Center;
                for (int b = a + 1; b < n; b++)
                {
                    if (edgeExists[a * n + b])
                    {
                        continue;
                    }

                    Vector2I cb = rooms[b].Center;
                    int dist = Math.Abs(ca.X - cb.X) + Math.Abs(ca.Y - cb.Y);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestA = a;
                        bestB = b;
                    }
                }
            }

            if (bestA < 0)
            {
                break;
            }

            CarveWideCorridor(tiles, width, height, rooms[bestA].Center, rooms[bestB].Center, rng.NextInt(2) == 0);
            edgeExists[bestA * n + bestB] = true;
            edgeExists[bestB * n + bestA] = true;
        }
    }

    private static void CarveWideCorridor(
        DungeonTile[] tiles,
        int width,
        int height,
        Vector2I from,
        Vector2I to,
        bool horizontalFirst)
    {
        if (horizontalFirst)
        {
            CarveHorizontalStrip(tiles, width, height, from.X, to.X, from.Y);
            CarveVerticalStrip(tiles, width, height, from.Y, to.Y, to.X);
        }
        else
        {
            CarveVerticalStrip(tiles, width, height, from.Y, to.Y, from.X);
            CarveHorizontalStrip(tiles, width, height, from.X, to.X, to.Y);
        }
    }

    private static void CarveHorizontalStrip(DungeonTile[] tiles, int width, int height, int x0, int x1, int z)
    {
        int minX = Math.Clamp(Math.Min(x0, x1), 1, width - 2);
        int maxX = Math.Clamp(Math.Max(x0, x1), 1, width - 2);
        int z0 = Math.Clamp(z - 1, 1, height - 4);

        for (int gx = minX; gx <= maxX; gx++)
        {
            CarveFloorIfInterior(tiles, width, gx, z0);
            CarveFloorIfInterior(tiles, width, gx, z0 + 1);
            CarveFloorIfInterior(tiles, width, gx, z0 + 2);
        }
    }

    private static void CarveVerticalStrip(DungeonTile[] tiles, int width, int height, int z0, int z1, int x)
    {
        int minZ = Math.Clamp(Math.Min(z0, z1), 1, height - 2);
        int maxZ = Math.Clamp(Math.Max(z0, z1), 1, height - 2);
        int x0 = Math.Clamp(x - 1, 1, width - 4);

        for (int gz = minZ; gz <= maxZ; gz++)
        {
            CarveFloorIfInterior(tiles, width, x0, gz);
            CarveFloorIfInterior(tiles, width, x0 + 1, gz);
            CarveFloorIfInterior(tiles, width, x0 + 2, gz);
        }
    }

    private static void CarveFloorIfInterior(DungeonTile[] tiles, int width, int gx, int gz)
    {
        int idx = gz * width + gx;
        if (!tiles[idx].IsOuterPerimeter)
        {
            tiles[idx].Kind = DungeonTileKind.Floor;
        }
    }

    private static int SelectBossCorridorAnchorRoom(List<RoomDraft> rooms, int bossCenterZ)
    {
        int bestIdx = 0;
        int bestRightEdge = int.MinValue;
        int bestZDelta = int.MaxValue;

        for (int i = 0; i < rooms.Count; i++)
        {
            int rightEdge = rooms[i].X + rooms[i].Width;
            int zDelta = Math.Abs(rooms[i].Center.Y - bossCenterZ);
            if (rightEdge > bestRightEdge || (rightEdge == bestRightEdge && zDelta < bestZDelta))
            {
                bestRightEdge = rightEdge;
                bestZDelta = zDelta;
                bestIdx = i;
            }
        }

        return bestIdx;
    }

    private static void CarveGrandBossCorridor(
        DungeonTile[] tiles,
        int width,
        int height,
        RoomDraft anchorRoom,
        int bossOriginX,
        int entryCorridorZ)
    {
        int anchorX = Math.Clamp(anchorRoom.Center.X, 2, bossOriginX - 4);
        int anchorZ = anchorRoom.Center.Y;

        // Vertical leg stays strictly west of the boss chamber divider wall (bossOriginX - 1).
        CarveVerticalStrip(tiles, width, height, anchorZ, entryCorridorZ, anchorX);
        // Horizontal 3-tile-wide grand entry corridor punches straight into the Boss Arena west entrance.
        CarveHorizontalStrip(tiles, width, height, anchorX, bossOriginX, entryCorridorZ);
    }

    private static int SelectFurthestStartRoomFromBoss(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        int bossRoomIdx,
        Vector2I bossEntranceTile)
    {
        var distGrid = new int[width * height];
        var queue = new Queue<int>(width * height / 2);
        ComputeBfsDistances(tiles, width, height, bossEntranceTile, distGrid, queue);

        int bestIdx = 0;
        int bestBfsDist = -1;
        int bestWestX = int.MaxValue;

        for (int i = 0; i < rooms.Count; i++)
        {
            if (i == bossRoomIdx)
            {
                continue;
            }

            Vector2I center = rooms[i].Center;
            int d = distGrid[center.Y * width + center.X];
            if (d < 0)
            {
                continue;
            }

            if (d > bestBfsDist || (d == bestBfsDist && rooms[i].X < bestWestX))
            {
                bestBfsDist = d;
                bestWestX = rooms[i].X;
                bestIdx = i;
            }
        }

        return bestIdx;
    }

    private static void SelectStartAndExitRooms(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        out int startRoomIdx,
        out int exitRoomIdx)
    {
        int n = rooms.Count;
        startRoomIdx = 0;
        exitRoomIdx = Math.Max(0, n - 1);

        int bestBfsDist = -1;
        int bestEuclidSq = -1;
        var distGrid = new int[width * height];
        var queue = new Queue<int>(width * height / 2);

        for (int a = 0; a < n; a++)
        {
            ComputeBfsDistances(tiles, width, height, rooms[a].Center, distGrid, queue);
            for (int b = 0; b < n; b++)
            {
                if (a == b)
                {
                    continue;
                }

                Vector2I cb = rooms[b].Center;
                int d = distGrid[cb.Y * width + cb.X];
                if (d < 0)
                {
                    continue;
                }

                Vector2I ca = rooms[a].Center;
                int dx = ca.X - cb.X;
                int dz = ca.Y - cb.Y;
                int euclidSq = dx * dx + dz * dz;

                if (d > bestBfsDist || (d == bestBfsDist && euclidSq > bestEuclidSq))
                {
                    bestBfsDist = d;
                    bestEuclidSq = euclidSq;
                    startRoomIdx = a;
                    exitRoomIdx = b;
                }
            }
        }

        RoomDraft s = rooms[startRoomIdx];
        s.IsStartRoom = true;
        rooms[startRoomIdx] = s;

        RoomDraft e = rooms[exitRoomIdx];
        e.IsExitRoom = true;
        e.IsBossRoom = false;
        rooms[exitRoomIdx] = e;
    }

    private static void ComputeBfsDistances(
        DungeonTile[] tiles,
        int width,
        int height,
        Vector2I origin,
        int[] distGrid,
        Queue<int> queue,
        bool allowLockedDoors = false)
    {
        Array.Fill(distGrid, -1);
        queue.Clear();

        int startIdx = origin.Y * width + origin.X;
        distGrid[startIdx] = 0;
        queue.Enqueue(startIdx);

        while (queue.Count > 0)
        {
            int idx = queue.Dequeue();
            int gx = idx % width;
            int gz = idx / width;
            int nextDist = distGrid[idx] + 1;

            for (int d = 0; d < 4; d++)
            {
                int nx = gx + CardinalDirs[d].X;
                int nz = gz + CardinalDirs[d].Y;
                if ((uint)nx >= (uint)width || (uint)nz >= (uint)height)
                {
                    continue;
                }

                int nIdx = nz * width + nx;
                if (distGrid[nIdx] >= 0)
                {
                    continue;
                }

                DungeonTile neighbor = tiles[nIdx];
                bool passable = IsWalkableForNavigation(in neighbor)
                    || (allowLockedDoors && neighbor.Kind == DungeonTileKind.LockedDoor);
                if (!passable)
                {
                    continue;
                }

                distGrid[nIdx] = nextDist;
                queue.Enqueue(nIdx);
            }
        }
    }

    private static Vector2I[] PickHeroSpawnTiles(RoomDraft startRoom)
    {
        int cx = startRoom.X + startRoom.Width / 2;
        int cz = startRoom.Z + startRoom.Height / 2;
        int x0 = Math.Clamp(cx - 1, startRoom.X, startRoom.X + startRoom.Width - 2);
        int z0 = Math.Clamp(cz - 1, startRoom.Z, startRoom.Z + startRoom.Height - 2);

        return
        [
            new Vector2I(x0, z0),
            new Vector2I(x0 + 1, z0),
            new Vector2I(x0, z0 + 1),
            new Vector2I(x0 + 1, z0 + 1),
        ];
    }

    private static bool TryPickSpecialFeatureTile(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        int startRoomIdx,
        int exitRoomIdx,
        DeterministicRng rng,
        out Vector2I chosen)
    {
        var candidates = new List<Vector2I>(32);
        for (int i = 0; i < rooms.Count; i++)
        {
            if (i == startRoomIdx || i == exitRoomIdx || rooms[i].IsSecretRoom)
            {
                continue;
            }

            RoomDraft room = rooms[i];
            for (int gz = room.Z + 1; gz < room.Z + room.Height - 1; gz++)
            {
                for (int gx = room.X + 1; gx < room.X + room.Width - 1; gx++)
                {
                    int idx = gz * width + gx;
                    if (tiles[idx].Kind == DungeonTileKind.Floor && !reservedTiles[idx])
                    {
                        candidates.Add(new Vector2I(gx, gz));
                    }
                }
            }
        }

        if (candidates.Count == 0)
        {
            // Fallback to any unreserved room floor tile (including edges) if interior tiles were exhausted.
            for (int i = 0; i < rooms.Count; i++)
            {
                if (i == startRoomIdx || i == exitRoomIdx || rooms[i].IsSecretRoom || rooms[i].IsBossRoom)
                {
                    continue;
                }

                RoomDraft room = rooms[i];
                for (int gz = room.Z; gz < room.Z + room.Height; gz++)
                {
                    for (int gx = room.X; gx < room.X + room.Width; gx++)
                    {
                        int idx = gz * width + gx;
                        if (tiles[idx].Kind == DungeonTileKind.Floor && !reservedTiles[idx])
                        {
                            candidates.Add(new Vector2I(gx, gz));
                        }
                    }
                }
            }
        }

        if (candidates.Count == 0)
        {
            chosen = Vector2I.Zero;
            return false;
        }

        chosen = candidates[rng.NextInt(candidates.Count)];
        return true;
    }

    private static void PlaceConnectedDoors(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        Vector2I startTile,
        int startRoomIdx,
        int exitRoomIdx,
        int floor,
        List<DungeonPickupSpawn> pickups,
        DeterministicRng rng)
    {
        var candidates = new List<DoorSpanCandidate>(32);
        RoomDraft startRoom = rooms[startRoomIdx];
        RoomDraft exitRoom = rooms[exitRoomIdx];

        // Scan horizontal chokepoints (2..3 contiguous floor tiles bounded by walls left & right, floor above & below).
        for (int gz = 2; gz < height - 2; gz++)
        {
            for (int gx = 2; gx < width - 3; gx++)
            {
                if (tiles[gz * width + (gx - 1)].Kind != DungeonTileKind.Wall)
                {
                    continue;
                }

                for (int len = 2; len <= 3 && gx + len < width - 1; len++)
                {
                    if (tiles[gz * width + (gx + len)].Kind != DungeonTileKind.Wall)
                    {
                        continue;
                    }

                    bool valid = true;
                    for (int k = 0; k < len; k++)
                    {
                        int x = gx + k;
                        int idx = gz * width + x;
                        if (tiles[idx].Kind != DungeonTileKind.Floor
                            || reservedTiles[idx]
                            || startRoom.Contains(x, gz)
                            || exitRoom.Contains(x, gz)
                            || tiles[(gz - 1) * width + x].Kind != DungeonTileKind.Floor
                            || tiles[(gz + 1) * width + x].Kind != DungeonTileKind.Floor)
                        {
                            valid = false;
                            break;
                        }
                    }

                    if (valid)
                    {
                        candidates.Add(new DoorSpanCandidate(gx, gz, len, IsHorizontal: true));
                    }
                }
            }
        }

        // Scan vertical chokepoints (2..3 contiguous floor tiles bounded by walls top & bottom, floor left & right).
        for (int gx = 2; gx < width - 2; gx++)
        {
            for (int gz = 2; gz < height - 3; gz++)
            {
                if (tiles[(gz - 1) * width + gx].Kind != DungeonTileKind.Wall)
                {
                    continue;
                }

                for (int len = 2; len <= 3 && gz + len < height - 1; len++)
                {
                    if (tiles[(gz + len) * width + gx].Kind != DungeonTileKind.Wall)
                    {
                        continue;
                    }

                    bool valid = true;
                    for (int k = 0; k < len; k++)
                    {
                        int z = gz + k;
                        int idx = z * width + gx;
                        if (tiles[idx].Kind != DungeonTileKind.Floor
                            || reservedTiles[idx]
                            || startRoom.Contains(gx, z)
                            || exitRoom.Contains(gx, z)
                            || tiles[z * width + (gx - 1)].Kind != DungeonTileKind.Floor
                            || tiles[z * width + (gx + 1)].Kind != DungeonTileKind.Floor)
                        {
                            valid = false;
                            break;
                        }
                    }

                    if (valid)
                    {
                        candidates.Add(new DoorSpanCandidate(gx, gz, len, IsHorizontal: false));
                    }
                }
            }
        }

        Shuffle(candidates, rng);

        int maxDoorGroups = floor >= 4 ? 2 : 1;
        int placedGroups = 0;
        var placedDoorCenters = new List<Vector2I>(2);
        var reachable = new bool[width * height];
        var queue = new Queue<int>(width * height / 2);

        for (int i = 0; i < candidates.Count && placedGroups < maxDoorGroups; i++)
        {
            DoorSpanCandidate span = candidates[i];
            Vector2I spanCenter = span.IsHorizontal
                ? new Vector2I(span.StartX + span.Length / 2, span.StartZ)
                : new Vector2I(span.StartX, span.StartZ + span.Length / 2);

            bool tooClose = false;
            for (int p = 0; p < placedDoorCenters.Count; p++)
            {
                int dist = Math.Abs(placedDoorCenters[p].X - spanCenter.X) + Math.Abs(placedDoorCenters[p].Y - spanCenter.Y);
                if (dist < 5)
                {
                    tooClose = true;
                    break;
                }
            }

            if (tooClose)
            {
                continue;
            }

            // Re-verify all tiles in span are still plain floor.
            bool stillClean = true;
            for (int k = 0; k < span.Length; k++)
            {
                int x = span.IsHorizontal ? span.StartX + k : span.StartX;
                int z = span.IsHorizontal ? span.StartZ : span.StartZ + k;
                if (tiles[z * width + x].Kind != DungeonTileKind.Floor)
                {
                    stillClean = false;
                    break;
                }
            }

            if (!stillClean)
            {
                continue;
            }

            int groupId = placedGroups + 1;
            for (int k = 0; k < span.Length; k++)
            {
                int x = span.IsHorizontal ? span.StartX + k : span.StartX;
                int z = span.IsHorizontal ? span.StartZ : span.StartZ + k;
                int idx = z * width + x;
                tiles[idx].Kind = DungeonTileKind.LockedDoor;
                tiles[idx].DoorGroupId = groupId;
                tiles[idx].IsOpen = false;
            }

            // Verify all previously placed keys remain reachable from startTile without crossing any closed door,
            // and that a new reachable Bone Key can be placed so reachable pre-door keys >= totalPlacedDoorGroups.
            MarkReachableWithoutClosedDoors(tiles, width, height, startTile, reachable, queue);
            int reachableExistingKeys = CountReachableBoneKeys(pickups, reachable, width, height);
            if (reachableExistingKeys >= placedGroups
                && TryPickReachableKeyTile(tiles, width, height, rooms, reservedTiles, reachable, startRoomIdx, rng, out Vector2I keyTile))
            {
                for (int k = 0; k < span.Length; k++)
                {
                    int x = span.IsHorizontal ? span.StartX + k : span.StartX;
                    int z = span.IsHorizontal ? span.StartZ : span.StartZ + k;
                    reservedTiles[z * width + x] = true;
                }

                reservedTiles[keyTile.Y * width + keyTile.X] = true;
                pickups.Add(new DungeonPickupSpawn(
                    FloorPickupKind.BoneKey,
                    GridToWorld(keyTile.X, keyTile.Y, width, height)));

                placedDoorCenters.Add(spanCenter);
                placedGroups++;
            }
            else
            {
                // Revert door group if it disconnects a prior key or no pre-door key spot exists.
                for (int k = 0; k < span.Length; k++)
                {
                    int x = span.IsHorizontal ? span.StartX + k : span.StartX;
                    int z = span.IsHorizontal ? span.StartZ : span.StartZ + k;
                    int idx = z * width + x;
                    tiles[idx].Kind = DungeonTileKind.Floor;
                    tiles[idx].DoorGroupId = 0;
                    tiles[idx].IsOpen = false;
                }
            }
        }
    }

    private static int CountReachableBoneKeys(
        List<DungeonPickupSpawn> pickups,
        bool[] reachable,
        int width,
        int height)
    {
        int count = 0;
        for (int i = 0; i < pickups.Count; i++)
        {
            if (pickups[i].Kind != FloorPickupKind.BoneKey)
            {
                continue;
            }

            Vector2I cell = WorldToGrid(pickups[i].Position, width, height);
            if ((uint)cell.X < (uint)width
                && (uint)cell.Y < (uint)height
                && reachable[cell.Y * width + cell.X])
            {
                count++;
            }
        }

        return count;
    }

    private static bool TryPickReachableKeyTile(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        bool[] reachable,
        int startRoomIdx,
        DeterministicRng rng,
        out Vector2I chosen)
    {
        var nonStartCandidates = new List<Vector2I>(32);
        var startCandidates = new List<Vector2I>(16);

        for (int i = 0; i < rooms.Count; i++)
        {
            if (rooms[i].IsSecretRoom)
            {
                continue;
            }

            RoomDraft room = rooms[i];
            List<Vector2I> bucket = i == startRoomIdx ? startCandidates : nonStartCandidates;
            for (int gz = room.Z; gz < room.Z + room.Height; gz++)
            {
                for (int gx = room.X; gx < room.X + room.Width; gx++)
                {
                    int idx = gz * width + gx;
                    if (reachable[idx] && !reservedTiles[idx] && tiles[idx].Kind == DungeonTileKind.Floor)
                    {
                        bucket.Add(new Vector2I(gx, gz));
                    }
                }
            }
        }

        if (nonStartCandidates.Count > 0)
        {
            chosen = nonStartCandidates[rng.NextInt(nonStartCandidates.Count)];
            return true;
        }

        if (startCandidates.Count > 0)
        {
            chosen = startCandidates[rng.NextInt(startCandidates.Count)];
            return true;
        }

        chosen = Vector2I.Zero;
        return false;
    }

    private static void PlaceCrackedWallAlcoves(
        DungeonTile[] tiles,
        int width,
        int height,
        bool[] reservedTiles,
        int floor,
        List<DungeonPickupSpawn> pickups,
        DeterministicRng rng)
    {
        DungeonBiome biome = BiomeTheme.GetBiomeForFloor(floor);
        int targetCount = floor >= 4 ? 2 : 1;
        if (biome is DungeonBiome.BlightedCisterns or DungeonBiome.ObsidianFoundry)
        {
            targetCount++;
        }
        List<AlcoveCandidate> candidates = FindAlcoveCandidates(tiles, width, height, reservedTiles, alcoveW: 2, alcoveH: 2);
        Shuffle(candidates, rng);

        int placed = 0;
        for (int i = 0; i < candidates.Count && placed < targetCount; i++)
        {
            AlcoveCandidate c = candidates[i];
            if (!IsAlcoveStillCarvable(tiles, width, height, c))
            {
                continue;
            }

            CarveAlcove(tiles, width, c, DungeonTileKind.CrackedWall, reservedTiles);

            // Populate alcove with loot (Gold Hoard + food or upgrade/amulet).
            Vector2 lootA = GridToWorld(c.InteriorX, c.InteriorZ, width, height);
            Vector2 lootB = GridToWorld(c.InteriorX + c.InteriorW - 1, c.InteriorZ + c.InteriorH - 1, width, height);

            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.GoldHoard, lootA, 150 + floor * 10));
            FloorPickupKind bonusKind = floor >= 3 && rng.NextInt(2) == 0
                ? AmuletPool[rng.NextInt(AmuletPool.Length)]
                : (floor >= 2 && placed == 0
                    ? UpgradePool[rng.NextInt(UpgradePool.Length)]
                    : FloorPickupKind.RoastHaunch);
            pickups.Add(new DungeonPickupSpawn(bonusKind, lootB));

            placed++;
        }
    }

    private static void PlaceSecretWallRoom(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        int floor,
        List<DungeonPickupSpawn> pickups,
        DeterministicRng rng)
    {
        List<AlcoveCandidate> candidates = FindAlcoveCandidates(tiles, width, height, reservedTiles, alcoveW: 2, alcoveH: 2);
        Shuffle(candidates, rng);

        for (int i = 0; i < candidates.Count; i++)
        {
            AlcoveCandidate c = candidates[i];
            if (!IsAlcoveStillCarvable(tiles, width, height, c))
            {
                continue;
            }

            CarveAlcove(tiles, width, c, DungeonTileKind.SecretWall, reservedTiles);
            rooms.Add(new RoomDraft
            {
                X = c.InteriorX,
                Z = c.InteriorZ,
                Width = c.InteriorW,
                Height = c.InteriorH,
                IsSecretRoom = true,
            });

            Vector2 lootA = GridToWorld(c.InteriorX, c.InteriorZ, width, height);
            Vector2 lootB = GridToWorld(c.InteriorX + c.InteriorW - 1, c.InteriorZ + c.InteriorH - 1, width, height);

            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.GoldHoard, lootA, 250 + floor * 15));
            FloorPickupKind secretBonus = rng.NextInt(2) == 0
                ? UpgradePool[rng.NextInt(UpgradePool.Length)]
                : AmuletPool[rng.NextInt(AmuletPool.Length)];
            pickups.Add(new DungeonPickupSpawn(secretBonus, lootB));
            break;
        }
    }

    private static List<AlcoveCandidate> FindAlcoveCandidates(
        DungeonTile[] tiles,
        int width,
        int height,
        bool[] reservedTiles,
        int alcoveW,
        int alcoveH)
    {
        var results = new List<AlcoveCandidate>(32);

        // Check all 4 cardinal directions protruding from an unreserved open floor edge into solid interior walls.
        for (int gz = 2; gz < height - 2; gz++)
        {
            for (int gx = 2; gx < width - 2; gx++)
            {
                if (tiles[gz * width + gx].Kind != DungeonTileKind.Wall)
                {
                    continue;
                }

                // Northward alcove (floor at gz+1, entrance at gz, interior at gz-alcoveH..gz-1)
                if (gz + 1 < height - 1)
                {
                    int southIdx = (gz + 1) * width + gx;
                    if (tiles[southIdx].Kind == DungeonTileKind.Floor && !reservedTiles[southIdx])
                    {
                        var cand = new AlcoveCandidate(gx, gz, gx, gz - alcoveH, alcoveW, alcoveH);
                        if (IsAlcoveStillCarvable(tiles, width, height, cand))
                        {
                            results.Add(cand);
                        }
                    }
                }

                // Southward alcove (floor at gz-1, entrance at gz, interior at gz+1..gz+alcoveH)
                if (gz - 1 >= 1)
                {
                    int northIdx = (gz - 1) * width + gx;
                    if (tiles[northIdx].Kind == DungeonTileKind.Floor && !reservedTiles[northIdx])
                    {
                        var cand = new AlcoveCandidate(gx, gz, gx, gz + 1, alcoveW, alcoveH);
                        if (IsAlcoveStillCarvable(tiles, width, height, cand))
                        {
                            results.Add(cand);
                        }
                    }
                }

                // Westward alcove (floor at gx+1, entrance at gx, interior at gx-alcoveW..gx-1)
                if (gx + 1 < width - 1)
                {
                    int eastIdx = gz * width + (gx + 1);
                    if (tiles[eastIdx].Kind == DungeonTileKind.Floor && !reservedTiles[eastIdx])
                    {
                        var cand = new AlcoveCandidate(gx, gz, gx - alcoveW, gz, alcoveW, alcoveH);
                        if (IsAlcoveStillCarvable(tiles, width, height, cand))
                        {
                            results.Add(cand);
                        }
                    }
                }

                // Eastward alcove (floor at gx-1, entrance at gx, interior at gx+1..gx+alcoveW)
                if (gx - 1 >= 1)
                {
                    int westIdx = gz * width + (gx - 1);
                    if (tiles[westIdx].Kind == DungeonTileKind.Floor && !reservedTiles[westIdx])
                    {
                        var cand = new AlcoveCandidate(gx, gz, gx + 1, gz, alcoveW, alcoveH);
                        if (IsAlcoveStillCarvable(tiles, width, height, cand))
                        {
                            results.Add(cand);
                        }
                    }
                }
            }
        }

        return results;
    }

    private static bool IsAlcoveStillCarvable(
        DungeonTile[] tiles,
        int width,
        int height,
        AlcoveCandidate c)
    {
        if (c.InteriorX < 1 || c.InteriorZ < 1
            || c.InteriorX + c.InteriorW > width - 1
            || c.InteriorZ + c.InteriorH > height - 1)
        {
            return false;
        }

        int entranceIdx = c.EntranceZ * width + c.EntranceX;
        if (tiles[entranceIdx].Kind != DungeonTileKind.Wall || tiles[entranceIdx].IsOuterPerimeter)
        {
            return false;
        }

        // Every tile inside the alcove and its 1-tile surrounding shell (except the entrance) must be solid Wall.
        for (int gz = c.InteriorZ - 1; gz <= c.InteriorZ + c.InteriorH; gz++)
        {
            for (int gx = c.InteriorX - 1; gx <= c.InteriorX + c.InteriorW; gx++)
            {
                if ((uint)gx >= (uint)width || (uint)gz >= (uint)height)
                {
                    return false;
                }

                if (gx == c.EntranceX && gz == c.EntranceZ)
                {
                    continue;
                }

                bool inside = gx >= c.InteriorX && gx < c.InteriorX + c.InteriorW
                    && gz >= c.InteriorZ && gz < c.InteriorZ + c.InteriorH;
                DungeonTile tile = tiles[gz * width + gx];
                if (inside && tile.IsOuterPerimeter)
                {
                    return false;
                }

                if (tile.Kind != DungeonTileKind.Wall)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static void CarveAlcove(
        DungeonTile[] tiles,
        int width,
        AlcoveCandidate c,
        DungeonTileKind entranceKind,
        bool[] reservedTiles)
    {
        int entranceIdx = c.EntranceZ * width + c.EntranceX;
        tiles[entranceIdx].Kind = entranceKind;
        tiles[entranceIdx].IsOpen = false;
        if (entranceKind == DungeonTileKind.CrackedWall)
        {
            tiles[entranceIdx].HitPoints = DungeonMap.DefaultCrackedWallHp;
            tiles[entranceIdx].MaxHitPoints = DungeonMap.DefaultCrackedWallHp;
        }

        reservedTiles[entranceIdx] = true;

        for (int gz = c.InteriorZ; gz < c.InteriorZ + c.InteriorH; gz++)
        {
            for (int gx = c.InteriorX; gx < c.InteriorX + c.InteriorW; gx++)
            {
                int idx = gz * width + gx;
                tiles[idx].Kind = DungeonTileKind.Floor;
                reservedTiles[idx] = true;
            }
        }
    }

    private static void PlaceTeleporters(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        int floor,
        List<DungeonTeleporterPair> teleporters,
        DeterministicRng rng)
    {
        DungeonBiome biome = BiomeTheme.GetBiomeForFloor(floor);
        int desiredPairs = floor >= 8 ? 2 : 1;
        if (biome == DungeonBiome.AstralSanctum)
        {
            desiredPairs++;
        }
        var eligibleRoomIndices = new List<int>(rooms.Count);
        for (int i = 0; i < rooms.Count; i++)
        {
            RoomDraft room = rooms[i];
            if (!room.IsSecretRoom && !room.IsStartRoom && !room.IsExitRoom && !room.IsBossRoom)
            {
                eligibleRoomIndices.Add(i);
            }
        }

        Shuffle(eligibleRoomIndices, rng);

        int cursor = 0;
        for (int pair = 0; pair < desiredPairs && cursor + 1 < eligibleRoomIndices.Count; pair++)
        {
            RoomDraft roomA = rooms[eligibleRoomIndices[cursor++]];
            RoomDraft roomB = rooms[eligibleRoomIndices[cursor++]];

            if (!TryPickInteriorFreeRoomTile(tiles, width, height, roomA, reservedTiles, rng, out Vector2I tileA)
                || !TryPickInteriorFreeRoomTile(tiles, width, height, roomB, reservedTiles, rng, out Vector2I tileB))
            {
                continue;
            }

            int pairId = teleporters.Count + 1;
            int idxA = tileA.Y * width + tileA.X;
            int idxB = tileB.Y * width + tileB.X;
            tiles[idxA].Kind = DungeonTileKind.Teleporter;
            tiles[idxA].TeleporterPairId = pairId;
            tiles[idxB].Kind = DungeonTileKind.Teleporter;
            tiles[idxB].TeleporterPairId = pairId;

            reservedTiles[idxA] = true;
            reservedTiles[idxB] = true;

            teleporters.Add(new DungeonTeleporterPair(
                pairId,
                tileA,
                tileB,
                GridToWorld(tileA.X, tileA.Y, width, height),
                GridToWorld(tileB.X, tileB.Y, width, height)));
        }
    }

    private static void PlacePillars(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        Vector2I startTile,
        Vector2I exitTile,
        DungeonBiome biome,
        DeterministicRng rng)
    {
        var distGrid = new int[width * height];
        var queue = new Queue<int>(width * height / 2);
        bool densePillars = biome is DungeonBiome.ObsidianFoundry or DungeonBiome.AshenOssuary;
        int maxPerRoom = densePillars ? 4 : 2;

        for (int i = 0; i < rooms.Count; i++)
        {
            RoomDraft room = rooms[i];
            if (room.IsStartRoom || room.IsSecretRoom || room.IsBossRoom)
            {
                continue;
            }

            if (room.Width < 5 || room.Height < 5)
            {
                continue;
            }

            // Candidate symmetric interior pillar spots inset by 2 tiles in spacious rooms
            // so players keep a full 2-tile maneuvering lane around every pillar.
            int inset = (room.Width >= 7 && room.Height >= 7) ? 2 : 1;
            Vector2I[] spots = densePillars && room.Width >= 7 && room.Height >= 7
                ? [
                    new Vector2I(room.X + inset, room.Z + inset),
                    new Vector2I(room.X + room.Width - 1 - inset, room.Z + room.Height - 1 - inset),
                    new Vector2I(room.X + room.Width - 1 - inset, room.Z + inset),
                    new Vector2I(room.X + inset, room.Z + room.Height - 1 - inset),
                ]
                : [
                    new Vector2I(room.X + inset, room.Z + inset),
                    new Vector2I(room.X + room.Width - 1 - inset, room.Z + room.Height - 1 - inset),
                ];

            int placedInRoom = 0;
            for (int s = 0; s < spots.Length && placedInRoom < maxPerRoom; s++)
            {
                if (!densePillars && rng.NextInt(3) == 0)
                {
                    continue;
                }
                if (densePillars && rng.NextInt(5) == 0)
                {
                    continue;
                }

                Vector2I p = spots[s];
                int idx = p.Y * width + p.X;
                if (tiles[idx].Kind != DungeonTileKind.Floor || reservedTiles[idx])
                {
                    continue;
                }

                tiles[idx].Kind = DungeonTileKind.Pillar;
                ComputeBfsDistances(tiles, width, height, startTile, distGrid, queue, allowLockedDoors: true);
                if (distGrid[exitTile.Y * width + exitTile.X] >= 0)
                {
                    reservedTiles[idx] = true;
                    placedInRoom++;
                }
                else
                {
                    tiles[idx].Kind = DungeonTileKind.Floor;
                }
            }
        }
    }

    private static void EnsureExitReachableWithoutSoftLock(
        DungeonTile[] tiles,
        int width,
        int height,
        Vector2I startTile,
        Vector2I exitTile,
        List<DungeonPickupSpawn> pickups)
    {
        if (IsExitReachableWithKeys(tiles, width, height, startTile, exitTile, pickups))
        {
            return;
        }

        // Clear all locked doors so no key soft-lock can ever occur.
        for (int i = 0; i < tiles.Length; i++)
        {
            if (tiles[i].Kind == DungeonTileKind.LockedDoor)
            {
                tiles[i].Kind = DungeonTileKind.Floor;
                tiles[i].DoorGroupId = 0;
                tiles[i].IsOpen = false;
            }
        }

        if (IsExitReachableWithKeys(tiles, width, height, startTile, exitTile, pickups))
        {
            return;
        }

        // Ultimate defensive safeguard: carve a direct 2-tile corridor to the exit.
        CarveWideCorridor(tiles, width, height, startTile, exitTile, horizontalFirst: true);
        tiles[exitTile.Y * width + exitTile.X].Kind = DungeonTileKind.ExitStairs;
    }

    private static bool IsExitReachableWithKeys(
        DungeonTile[] tiles,
        int width,
        int height,
        Vector2I startTile,
        Vector2I exitTile,
        List<DungeonPickupSpawn> pickups)
    {
        // Order-independent worst-case safety check:
        // 1. Count all distinct closed LockedDoor groups on the map.
        int maxGroupId = 0;
        for (int i = 0; i < tiles.Length; i++)
        {
            if (tiles[i].Kind == DungeonTileKind.LockedDoor && !tiles[i].IsOpen && tiles[i].DoorGroupId > maxGroupId)
            {
                maxGroupId = tiles[i].DoorGroupId;
            }
        }

        int totalClosedDoorGroups = 0;
        if (maxGroupId > 0)
        {
            var groupPresent = new bool[maxGroupId + 1];
            for (int i = 0; i < tiles.Length; i++)
            {
                if (tiles[i].Kind == DungeonTileKind.LockedDoor && !tiles[i].IsOpen)
                {
                    int g = tiles[i].DoorGroupId;
                    if (g > 0 && !groupPresent[g])
                    {
                        groupPresent[g] = true;
                        totalClosedDoorGroups++;
                    }
                }
            }
        }

        // 2. Verify enough Bone Keys are reachable from startTile WITHOUT crossing any closed door
        //    to unlock EVERY closed door group on the floor (so even worst-case dead-end unlocking cannot soft-lock).
        if (totalClosedDoorGroups > 0)
        {
            var reachableBeforeDoors = new bool[width * height];
            var preQueue = new Queue<int>(width * height / 2);
            MarkReachableWithoutClosedDoors(tiles, width, height, startTile, reachableBeforeDoors, preQueue);
            int preDoorKeys = CountReachableBoneKeys(pickups, reachableBeforeDoors, width, height);
            if (preDoorKeys < totalClosedDoorGroups)
            {
                return false;
            }
        }

        // 3. Verify ExitTile is reachable once doors can be unlocked.
        var distGrid = new int[width * height];
        var queue = new Queue<int>(width * height / 2);
        ComputeBfsDistances(tiles, width, height, startTile, distGrid, queue, allowLockedDoors: true);
        return distGrid[exitTile.Y * width + exitTile.X] >= 0;
    }

    private static List<DungeonTorchPlacement> PlaceTorches(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        List<DungeonTorchPlacement> preplacedTorches,
        DeterministicRng rng)
    {
        var candidates = new List<DungeonTorchPlacement>(128);

        for (int gz = 0; gz < height; gz++)
        {
            for (int gx = 0; gx < width; gx++)
            {
                DungeonTile tile = tiles[gz * width + gx];
                if (tile.Kind != DungeonTileKind.Wall)
                {
                    continue;
                }

                for (int d = 0; d < 4; d++)
                {
                    int nx = gx + CardinalDirs[d].X;
                    int nz = gz + CardinalDirs[d].Y;
                    if ((uint)nx >= (uint)width || (uint)nz >= (uint)height)
                    {
                        continue;
                    }

                    if (tiles[nz * width + nx].Kind != DungeonTileKind.Floor)
                    {
                        continue;
                    }

                    if (IsInsideSecretOrBossRoom(rooms, nx, nz))
                    {
                        continue;
                    }

                    Vector2 wallCenter = GridToWorld(gx, gz, width, height);
                    var normal = new Vector2(CardinalDirs[d].X, CardinalDirs[d].Y);
                    Vector2 pos = wallCenter + normal * (DungeonMap.TileSize * 0.48f);
                    candidates.Add(new DungeonTorchPlacement(pos, normal));
                }
            }
        }

        Shuffle(candidates, rng);

        int targetProceduralTorches = Math.Clamp(MinTorchCount + (width - 21) / 2, MinTorchCount, MaxTorchCount);
        int totalCap = preplacedTorches.Count + targetProceduralTorches;
        var selected = new List<DungeonTorchPlacement>(totalCap);
        selected.AddRange(preplacedTorches);

        for (int i = 0; i < candidates.Count && selected.Count < totalCap; i++)
        {
            DungeonTorchPlacement cand = candidates[i];
            bool tooClose = false;
            for (int j = 0; j < selected.Count; j++)
            {
                if (selected[j].Position.DistanceSquaredTo(cand.Position) < TorchMinSpacingSq)
                {
                    tooClose = true;
                    break;
                }
            }

            if (!tooClose)
            {
                selected.Add(cand);
            }
        }

        return selected;
    }

    private static void PlaceGenerators(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        bool isBossFloor,
        int floor,
        List<DungeonGeneratorSpawn> generators,
        DeterministicRng rng)
    {
        int targetCount = floor switch
        {
            <= 4 => 3 + floor / 2,
            <= 12 => 5 + (floor - 5) / 2,
            <= 20 => 7 + (floor - 13) / 2,
            _ => Math.Min(12, 9 + (floor - 20) / 3),
        };

        var candidateTiles = CollectNonStartRoomFloorTiles(tiles, width, rooms, reservedTiles, excludeBossRoom: isBossFloor);
        Shuffle(candidateTiles, rng);

        int obeliskCount = 0;
        const float minGenSpacingSq = 3.2f * 3.2f;

        for (int i = 0; i < candidateTiles.Count && generators.Count < targetCount; i++)
        {
            Vector2I cell = candidateTiles[i];
            Vector2 worldPos = GridToWorld(cell.X, cell.Y, width, height);

            if (!IsCircleWalkableOnGrid(tiles, width, height, worldPos, GeneratorCheckRadius))
            {
                continue;
            }

            bool tooClose = false;
            for (int g = 0; g < generators.Count; g++)
            {
                if (generators[g].Position.DistanceSquaredTo(worldPos) < minGenSpacingSq)
                {
                    tooClose = true;
                    break;
                }
            }

            if (tooClose)
            {
                continue;
            }

            GeneratorKind kind = PickGeneratorKindForFloor(floor, obeliskCount < 2, rng);
            if (kind == GeneratorKind.BlackObelisk)
            {
                obeliskCount++;
            }

            int tier = PickTierForFloor(floor, rng);
            generators.Add(new DungeonGeneratorSpawn(kind, tier, worldPos));
            reservedTiles[cell.Y * width + cell.X] = true;
        }
    }

    private static void PlaceEnemies(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        bool isBossFloor,
        int floor,
        List<DungeonGeneratorSpawn> generators,
        List<DungeonEnemySpawn> enemies,
        DeterministicRng rng)
    {
        int targetEnemies = floor switch
        {
            <= 4 => 4 + floor,
            <= 12 => 7 + (floor - 5),
            <= 20 => 11 + (floor - 13) * 3 / 4,
            _ => Math.Min(MaxPlacedEnemies, 16 + (floor - 20) / 2),
        };
        targetEnemies = Math.Min(targetEnemies, MaxPlacedEnemies);

        int initialEnemyCount = enemies.Count;
        int totalCap = initialEnemyCount + targetEnemies;

        var candidateTiles = CollectNonStartRoomFloorTiles(tiles, width, rooms, reservedTiles, excludeBossRoom: isBossFloor);
        Shuffle(candidateTiles, rng);

        int reaperCount = 0;
        const float minEnemySpacingSq = 1.6f * 1.6f;

        for (int i = 0; i < candidateTiles.Count && enemies.Count < totalCap; i++)
        {
            Vector2I cell = candidateTiles[i];
            Vector2 worldPos = GridToWorld(cell.X, cell.Y, width, height);

            EnemyKind kind = PickEnemyKindForFloor(floor, reaperCount < 1, rng);
            EnemyProfile profile = EnemyData.GetProfile(kind);

            if (!IsCircleWalkableOnGrid(tiles, width, height, worldPos, profile.CollisionRadius))
            {
                continue;
            }

            if (OverlapsAnyGenerator(generators, worldPos, profile.CollisionRadius + 0.35f)
                || OverlapsAnyEnemy(enemies, worldPos, minEnemySpacingSq))
            {
                continue;
            }

            if (kind == EnemyKind.Reaper)
            {
                reaperCount++;
            }

            int tier = PickTierForFloor(floor, rng);
            enemies.Add(new DungeonEnemySpawn(kind, tier, worldPos, IsBoss: false));
        }
    }

    private static void PlaceFloorPickups(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        bool isBossFloor,
        int floor,
        int playerCount,
        List<DungeonGeneratorSpawn> generators,
        List<DungeonPickupSpawn> pickups,
        DeterministicRng rng)
    {
        var candidateTiles = CollectNonStartRoomFloorTiles(tiles, width, rooms, reservedTiles, excludeBossRoom: isBossFloor);
        Shuffle(candidateTiles, rng);

        int cursor = 0;

        bool TryTakePickupPos(out Vector2 worldPos)
        {
            while (cursor < candidateTiles.Count)
            {
                Vector2I cell = candidateTiles[cursor++];
                int idx = cell.Y * width + cell.X;
                if (reservedTiles[idx])
                {
                    continue;
                }

                Vector2 pos = GridToWorld(cell.X, cell.Y, width, height);
                if (!IsCircleWalkableOnGrid(tiles, width, height, pos, PickupCheckRadius))
                {
                    continue;
                }

                if (OverlapsAnyGenerator(generators, pos, PickupCheckRadius + 0.25f))
                {
                    continue;
                }

                reservedTiles[idx] = true;
                worldPos = pos;
                return true;
            }

            worldPos = Vector2.Zero;
            return false;
        }

        // Extra Bone Keys (1..2).
        int extraKeys = floor >= 6 ? 2 : 1;
        for (int i = 0; i < extraKeys && TryTakePickupPos(out Vector2 pos); i++)
        {
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.BoneKey, pos));
        }

        // Food (Roast Haunch & Mead Flask: scaled with player count to match party health drain).
        int foodCount = MultiplayerBalance.GetFloorFoodCount(floor, playerCount);
        for (int i = 0; i < foodCount && TryTakePickupPos(out Vector2 pos); i++)
        {
            FloorPickupKind foodKind = rng.NextInt(2) == 0
                ? FloorPickupKind.RoastHaunch
                : FloorPickupKind.MeadFlask;
            pickups.Add(new DungeonPickupSpawn(foodKind, pos));
        }

        // Occasional Tainted Mead trap on floors 5+.
        if (floor >= 5 && rng.NextInt(3) == 0 && TryTakePickupPos(out Vector2 taintedPos))
        {
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.TaintedMead, taintedPos));
        }

        // Soul Vials (scaled with player count so every hero can trigger class potions).
        int vialCount = MultiplayerBalance.GetFloorSoulVialCount(floor, playerCount);
        for (int i = 0; i < vialCount && TryTakePickupPos(out Vector2 pos); i++)
        {
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.SoulVial, pos));
        }

        // Gold Hoards (6..10 on open floor; alcoves already add 2..3 more).
        int goldCount = Math.Clamp(5 + floor / 3, 5, 10);
        for (int i = 0; i < goldCount && TryTakePickupPos(out Vector2 pos); i++)
        {
            int goldValue = 100 + (floor / 4) * 25;
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.GoldHoard, pos, goldValue));
        }

        // Permanent Upgrades (scaled with player count starting Floor 2).
        int upgradeCount = MultiplayerBalance.GetFloorUpgradeCount(floor, playerCount);
        for (int i = 0; i < upgradeCount && TryTakePickupPos(out Vector2 upgPos); i++)
        {
            pickups.Add(new DungeonPickupSpawn(UpgradePool[rng.NextInt(UpgradePool.Length)], upgPos));
        }

        // Timed Amulet (1 per floor starting Floor 3; 2 on floors 12+).
        int amuletCount = floor >= 12 ? 2 : (floor >= 3 ? 1 : 0);
        for (int i = 0; i < amuletCount && TryTakePickupPos(out Vector2 pos); i++)
        {
            pickups.Add(new DungeonPickupSpawn(AmuletPool[rng.NextInt(AmuletPool.Length)], pos));
        }

        // Deep-floor Cursed Chest & Black Vial (floors 10+).
        if (floor >= 10 && TryTakePickupPos(out Vector2 chestPos))
        {
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.CursedChest, chestPos));
        }

        if (floor >= 13 && rng.NextInt(2) == 0 && TryTakePickupPos(out Vector2 blackVialPos))
        {
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.BlackVial, blackVialPos));
        }

        // Rare Soul Ankh (floors 8+, 20% deterministic chance).
        if (floor >= 8 && rng.NextInt(5) == 0 && TryTakePickupPos(out Vector2 ankhPos))
        {
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.SoulAnkh, ankhPos));
        }
    }

    private static void PlaceBiomeHazards(
        DungeonTile[] tiles,
        int width,
        int height,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        DungeonBiome biome,
        int floor,
        List<DungeonGeneratorSpawn> generators,
        List<DungeonPickupSpawn> pickups,
        List<DungeonHazardSpawn> hazards,
        DeterministicRng rng)
    {
        BiomeHazardKind hazardKind = biome switch
        {
            DungeonBiome.BlightedCisterns => BiomeHazardKind.SporeMushroom,
            DungeonBiome.ObsidianFoundry => BiomeHazardKind.LavaPool,
            DungeonBiome.AstralSanctum => BiomeHazardKind.ArcaneRune,
            DungeonBiome.AshenOssuary => BiomeHazardKind.BoneCluster,
            _ => BiomeHazardKind.None,
        };

        if (hazardKind == BiomeHazardKind.None)
        {
            return;
        }

        float radius = hazardKind switch
        {
            BiomeHazardKind.SporeMushroom => 0.62f,
            BiomeHazardKind.LavaPool => 0.86f,
            BiomeHazardKind.ArcaneRune => 0.72f,
            BiomeHazardKind.BoneCluster => 0.68f,
            _ => 0.65f,
        };

        int targetCount = hazardKind == BiomeHazardKind.LavaPool
            ? Math.Clamp(6 + (floor / 4), 6, 11)
            : Math.Clamp(8 + (floor / 3), 8, 14);

        // Collect strictly interior room tiles (inset >= 1 from room walls) so hazards never block doorways/corridors.
        var candidates = new List<Vector2I>(64);
        for (int i = 0; i < rooms.Count; i++)
        {
            RoomDraft room = rooms[i];
            if (room.IsStartRoom || room.IsSecretRoom || room.IsBossRoom)
            {
                continue;
            }

            if (room.Width < 5 || room.Height < 5)
            {
                continue;
            }

            for (int gz = room.Z + 1; gz <= room.Z + room.Height - 2; gz++)
            {
                for (int gx = room.X + 1; gx <= room.X + room.Width - 2; gx++)
                {
                    int idx = gz * width + gx;
                    if (tiles[idx].Kind != DungeonTileKind.Floor || reservedTiles[idx])
                    {
                        continue;
                    }

                    candidates.Add(new Vector2I(gx, gz));
                }
            }
        }

        Shuffle(candidates, rng);

        const float minGeneratorDistSq = 1.9f * 1.9f;
        const float minPickupDistSq = 1.35f * 1.35f;
        const float minHazardDistSq = 2.75f * 2.75f;

        for (int i = 0; i < candidates.Count && hazards.Count < targetCount; i++)
        {
            Vector2I tile = candidates[i];
            Vector2 pos = GridToWorld(tile.X, tile.Y, width, height);

            bool blocked = false;
            for (int g = 0; g < generators.Count; g++)
            {
                if (generators[g].Position.DistanceSquaredTo(pos) < minGeneratorDistSq)
                {
                    blocked = true;
                    break;
                }
            }

            if (blocked)
            {
                continue;
            }

            for (int p = 0; p < pickups.Count; p++)
            {
                if (pickups[p].Position.DistanceSquaredTo(pos) < minPickupDistSq)
                {
                    blocked = true;
                    break;
                }
            }

            if (blocked)
            {
                continue;
            }

            for (int h = 0; h < hazards.Count; h++)
            {
                if (hazards[h].Position.DistanceSquaredTo(pos) < minHazardDistSq)
                {
                    blocked = true;
                    break;
                }
            }

            if (blocked)
            {
                continue;
            }

            hazards.Add(new DungeonHazardSpawn(hazardKind, pos, radius));
        }
    }

    private static GeneratorKind PickGeneratorKindForFloor(int floor, bool allowObelisk, DeterministicRng rng)
    {
        DungeonBiome biome = BiomeTheme.GetBiomeForFloor(floor);

        // Floors 1-4 (first Sunken Keep) stay within the introductory generator roster.
        if (floor <= 4)
        {
            return rng.NextInt(10) switch
            {
                < 4 => GeneratorKind.BonePile,
                < 7 => GeneratorKind.HauntedCrypt,
                _ => GeneratorKind.GoblinHut,
            };
        }

        // Biome-weighted generator tables for floors 5+ and Endless Loop.
        bool canObelisk = allowObelisk && floor >= 13;
        return biome switch
        {
            DungeonBiome.SunkenKeep => rng.NextInt(canObelisk ? 12 : 11) switch
            {
                < 4 => GeneratorKind.BonePile,
                < 7 => GeneratorKind.HauntedCrypt,
                < 9 => GeneratorKind.GoblinHut,
                9 => GeneratorKind.HellPortal,
                10 => GeneratorKind.RitualCircle,
                _ => GeneratorKind.BlackObelisk,
            },
            DungeonBiome.BlightedCisterns => rng.NextInt(canObelisk ? 12 : 11) switch
            {
                < 4 => GeneratorKind.BonePile,
                < 7 => GeneratorKind.GoblinHut,
                < 9 => GeneratorKind.HauntedCrypt,
                9 => GeneratorKind.RitualCircle,
                10 => GeneratorKind.HellPortal,
                _ => GeneratorKind.BlackObelisk,
            },
            DungeonBiome.ObsidianFoundry => rng.NextInt(canObelisk ? 12 : 11) switch
            {
                < 5 => GeneratorKind.HellPortal,
                < 8 => GeneratorKind.GoblinHut,
                < 10 => GeneratorKind.BonePile,
                10 => GeneratorKind.HauntedCrypt,
                _ => GeneratorKind.BlackObelisk,
            },
            DungeonBiome.AstralSanctum => rng.NextInt(canObelisk ? 12 : 10) switch
            {
                < 5 => GeneratorKind.RitualCircle,
                < 8 => GeneratorKind.HauntedCrypt,
                8 => GeneratorKind.HellPortal,
                9 => GeneratorKind.BonePile,
                _ => GeneratorKind.BlackObelisk,
            },
            DungeonBiome.AshenOssuary => rng.NextInt(canObelisk ? 12 : 10) switch
            {
                < 4 => GeneratorKind.HauntedCrypt,
                < 6 => GeneratorKind.BonePile,
                < 8 => GeneratorKind.RitualCircle,
                8 => GeneratorKind.HellPortal,
                9 => GeneratorKind.GoblinHut,
                _ => GeneratorKind.BlackObelisk,
            },
            _ => GeneratorKind.BonePile,
        };
    }

    private static EnemyKind PickEnemyKindForFloor(int floor, bool allowReaper, DeterministicRng rng)
    {
        DungeonBiome biome = BiomeTheme.GetBiomeForFloor(floor);

        // Floors 1-4 (first Sunken Keep) teach the classic core roster + early Kobold Pickpockets.
        if (floor <= 4)
        {
            return rng.NextInt(floor >= 3 ? 10 : 8) switch
            {
                < 4 => EnemyKind.Ghoul,
                < 6 => EnemyKind.Wraith,
                < 8 => EnemyKind.GoblinBomber,
                _ => EnemyKind.KoboldPickpocket,
            };
        }

        bool canReaper = allowReaper && floor >= 15;
        bool canArchmage = floor >= 13;

        return biome switch
        {
            DungeonBiome.SunkenKeep => rng.NextInt(canReaper ? 14 : 13) switch
            {
                < 4 => EnemyKind.Ghoul,
                < 7 => EnemyKind.Wraith,
                < 9 => EnemyKind.GoblinBomber,
                9 or 10 => EnemyKind.KoboldPickpocket,
                11 => EnemyKind.Hellhound,
                12 => canArchmage ? EnemyKind.CultArchmage : EnemyKind.CultistShade,
                _ => EnemyKind.Reaper,
            },
            DungeonBiome.BlightedCisterns => rng.NextInt(canReaper ? 15 : 14) switch
            {
                < 3 => EnemyKind.CorrosiveSlime,
                < 6 => EnemyKind.BloodLeech,
                < 9 => EnemyKind.Ghoul,
                < 11 => EnemyKind.GoblinBomber,
                11 => EnemyKind.Wraith,
                12 => EnemyKind.KoboldPickpocket,
                13 => EnemyKind.CursedHex,
                _ => EnemyKind.Reaper,
            },
            DungeonBiome.ObsidianFoundry => rng.NextInt(canReaper ? 15 : 14) switch
            {
                < 5 => EnemyKind.Hellhound,
                < 8 => EnemyKind.GoblinBomber,
                < 10 => EnemyKind.Ghoul,
                10 => EnemyKind.CorrosiveSlime,
                11 => EnemyKind.KoboldPickpocket,
                12 => EnemyKind.Wraith,
                13 => canArchmage ? EnemyKind.CultArchmage : EnemyKind.CultistShade,
                _ => EnemyKind.Reaper,
            },
            DungeonBiome.AstralSanctum => rng.NextInt(canReaper ? 15 : 13) switch
            {
                < 4 => EnemyKind.CultistShade,
                < 7 => EnemyKind.CultArchmage,
                < 9 => EnemyKind.CursedHex,
                < 11 => EnemyKind.Wraith,
                11 => EnemyKind.Hellhound,
                12 => EnemyKind.KoboldPickpocket,
                _ => EnemyKind.Reaper,
            },
            DungeonBiome.AshenOssuary => rng.NextInt(canReaper ? 16 : 13) switch
            {
                < 4 => EnemyKind.Wraith,
                < 6 => EnemyKind.Ghoul,
                < 8 => EnemyKind.CultArchmage,
                < 10 => EnemyKind.Hellhound,
                10 => EnemyKind.CursedHex,
                11 => EnemyKind.CultistShade,
                12 => EnemyKind.BloodLeech,
                _ => EnemyKind.Reaper,
            },
            _ => EnemyKind.Ghoul,
        };
    }

    private static int PickTierForFloor(int floor, DeterministicRng rng)
    {
        if (floor <= 2)
        {
            return 1;
        }

        if (floor <= 4)
        {
            return rng.NextInt(100) < 35 ? 2 : 1;
        }

        if (floor <= 8)
        {
            return rng.NextInt(100) < 60 ? 2 : 1;
        }

        if (floor <= 12)
        {
            int r = rng.NextInt(100);
            if (r < 25)
            {
                return 3;
            }

            return r < 80 ? 2 : 1;
        }

        if (floor <= 20)
        {
            return rng.NextInt(100) < 55 ? 3 : 2;
        }

        // Endless loop (21+): heavily weighted toward Tier 3.
        int tier3Chance = Math.Min(90, 65 + (floor - 20) * 3);
        return rng.NextInt(100) < tier3Chance ? 3 : 2;
    }

    private static List<Vector2I> CollectNonStartRoomFloorTiles(
        DungeonTile[] tiles,
        int width,
        List<RoomDraft> rooms,
        bool[] reservedTiles,
        bool excludeBossRoom)
    {
        var list = new List<Vector2I>(128);
        for (int i = 0; i < rooms.Count; i++)
        {
            RoomDraft r = rooms[i];
            if (r.IsStartRoom || r.IsSecretRoom || (excludeBossRoom && r.IsBossRoom))
            {
                continue;
            }

            for (int gz = r.Z; gz < r.Z + r.Height; gz++)
            {
                for (int gx = r.X; gx < r.X + r.Width; gx++)
                {
                    int idx = gz * width + gx;
                    if (tiles[idx].Kind == DungeonTileKind.Floor && !reservedTiles[idx])
                    {
                        list.Add(new Vector2I(gx, gz));
                    }
                }
            }
        }

        return list;
    }

    private static bool TryPickInteriorFreeRoomTile(
        DungeonTile[] tiles,
        int width,
        int height,
        RoomDraft room,
        bool[] reservedTiles,
        DeterministicRng rng,
        out Vector2I chosen)
    {
        int minX = Math.Max(1, room.X + 1);
        int maxX = Math.Min(width - 2, room.X + room.Width - 2);
        int minZ = Math.Max(1, room.Z + 1);
        int maxZ = Math.Min(height - 2, room.Z + room.Height - 2);

        var list = new List<Vector2I>(Math.Max(1, (maxX - minX + 1) * (maxZ - minZ + 1)));
        for (int gz = minZ; gz <= maxZ; gz++)
        {
            for (int gx = minX; gx <= maxX; gx++)
            {
                int idx = gz * width + gx;
                if (tiles[idx].Kind != DungeonTileKind.Floor || reservedTiles[idx])
                {
                    continue;
                }

                if (IsWalkableForNavigation(in tiles[idx - 1])
                    && IsWalkableForNavigation(in tiles[idx + 1])
                    && IsWalkableForNavigation(in tiles[idx - width])
                    && IsWalkableForNavigation(in tiles[idx + width]))
                {
                    list.Add(new Vector2I(gx, gz));
                }
            }
        }

        if (list.Count > 0)
        {
            chosen = list[rng.NextInt(list.Count)];
            return true;
        }

        return TryPickFreeRoomTile(tiles, width, room, reservedTiles, rng, out chosen);
    }

    private static bool TryPickFreeRoomTile(
        DungeonTile[] tiles,
        int width,
        RoomDraft room,
        bool[] reservedTiles,
        DeterministicRng rng,
        out Vector2I chosen)
    {
        var list = new List<Vector2I>(room.Width * room.Height);
        for (int gz = room.Z; gz < room.Z + room.Height; gz++)
        {
            for (int gx = room.X; gx < room.X + room.Width; gx++)
            {
                int idx = gz * width + gx;
                if (tiles[idx].Kind == DungeonTileKind.Floor && !reservedTiles[idx])
                {
                    list.Add(new Vector2I(gx, gz));
                }
            }
        }

        if (list.Count == 0)
        {
            chosen = Vector2I.Zero;
            return false;
        }

        chosen = list[rng.NextInt(list.Count)];
        return true;
    }

    private static void MarkReachableWithoutClosedDoors(
        DungeonTile[] tiles,
        int width,
        int height,
        Vector2I origin,
        bool[] reachable,
        Queue<int> queue)
    {
        Array.Fill(reachable, false);
        queue.Clear();

        int startIdx = origin.Y * width + origin.X;
        reachable[startIdx] = true;
        queue.Enqueue(startIdx);

        while (queue.Count > 0)
        {
            int idx = queue.Dequeue();
            int gx = idx % width;
            int gz = idx / width;

            for (int d = 0; d < 4; d++)
            {
                int nx = gx + CardinalDirs[d].X;
                int nz = gz + CardinalDirs[d].Y;
                if ((uint)nx >= (uint)width || (uint)nz >= (uint)height)
                {
                    continue;
                }

                int nIdx = nz * width + nx;
                if (reachable[nIdx] || !IsWalkableForNavigation(in tiles[nIdx]))
                {
                    continue;
                }

                reachable[nIdx] = true;
                queue.Enqueue(nIdx);
            }
        }
    }

    private static bool IsWalkableForNavigation(in DungeonTile tile)
    {
        return tile.Kind switch
        {
            DungeonTileKind.Floor => true,
            DungeonTileKind.Teleporter => true,
            DungeonTileKind.ExitStairs => true,
            DungeonTileKind.ExitWarp => true,
            DungeonTileKind.TreasurePortal => true,
            DungeonTileKind.LockedDoor => tile.IsOpen,
            _ => false,
        };
    }

    private static bool IsCircleWalkableOnGrid(
        DungeonTile[] tiles,
        int width,
        int height,
        Vector2 worldPos,
        float radius)
    {
        float halfTile = DungeonMap.TileSize * 0.5f;
        float rSq = radius * radius;
        Vector2I minCell = WorldToGrid(new Vector2(worldPos.X - radius, worldPos.Y - radius), width, height);
        Vector2I maxCell = WorldToGrid(new Vector2(worldPos.X + radius, worldPos.Y + radius), width, height);

        for (int gz = minCell.Y; gz <= maxCell.Y; gz++)
        {
            for (int gx = minCell.X; gx <= maxCell.X; gx++)
            {
                bool solid = (uint)gx >= (uint)width
                    || (uint)gz >= (uint)height
                    || !IsWalkableForNavigation(in tiles[gz * width + gx]);
                if (!solid)
                {
                    continue;
                }

                Vector2 tileCenter = GridToWorld(gx, gz, width, height);
                float cx = Math.Clamp(worldPos.X, tileCenter.X - halfTile, tileCenter.X + halfTile);
                float cz = Math.Clamp(worldPos.Y, tileCenter.Y - halfTile, tileCenter.Y + halfTile);
                float dx = worldPos.X - cx;
                float dz = worldPos.Y - cz;
                if (dx * dx + dz * dz < rSq - 1e-6f)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsInsideSecretOrBossRoom(List<RoomDraft> rooms, int gx, int gz)
    {
        for (int i = 0; i < rooms.Count; i++)
        {
            if ((rooms[i].IsSecretRoom || rooms[i].IsBossRoom) && rooms[i].Contains(gx, gz))
            {
                return true;
            }
        }

        return false;
    }

    private static bool OverlapsAnyGenerator(List<DungeonGeneratorSpawn> generators, Vector2 pos, float extraRadius)
    {
        for (int i = 0; i < generators.Count; i++)
        {
            float minDist = GeneratorData.GetProfile(generators[i].Kind).CollisionRadius + extraRadius;
            if (generators[i].Position.DistanceSquaredTo(pos) < minDist * minDist)
            {
                return true;
            }
        }

        return false;
    }

    private static bool OverlapsAnyEnemy(List<DungeonEnemySpawn> enemies, Vector2 pos, float minSpacingSq)
    {
        for (int i = 0; i < enemies.Count; i++)
        {
            if (enemies[i].Position.DistanceSquaredTo(pos) < minSpacingSq)
            {
                return true;
            }
        }

        return false;
    }

    private static Vector2 GridToWorld(int gx, int gz, int width, int height)
    {
        float worldX = (gx - (width - 1) * 0.5f) * DungeonMap.TileSize;
        float worldZ = (gz - (height - 1) * 0.5f) * DungeonMap.TileSize;
        return new Vector2(worldX, worldZ);
    }

    private static Vector2I WorldToGrid(Vector2 worldPos, int width, int height)
    {
        int gx = (int)MathF.Floor(worldPos.X / DungeonMap.TileSize + width * 0.5f);
        int gz = (int)MathF.Floor(worldPos.Y / DungeonMap.TileSize + height * 0.5f);
        return new Vector2I(gx, gz);
    }

    private static void Shuffle<T>(List<T> list, DeterministicRng rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.NextInt(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
