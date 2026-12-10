using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Levels;

/// <summary>
/// Pure-C# handcrafted room stamps and layouts for Bone Dragon Boss Arenas
/// and Timed Treasure Rooms. Zero Godot <c>Node</c> dependencies.
/// </summary>
public static class HandcraftedRooms
{
    public const int BossArenaWidth = 13;
    public const int BossArenaHeight = 11;

    public const int TreasureRoomWidth = 17;
    public const int TreasureRoomHeight = 13;
    public const int TreasureRoomLayoutCount = 3;

    private const float TorchWallOffset = DungeonMap.TileSize * 0.48f;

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

    /// <summary>
    /// Result metadata returned when stamping a handcrafted Bone Dragon Boss Arena
    /// onto a boss floor's tile grid.
    /// </summary>
    public readonly record struct BossArenaStampResult(
        int RoomX,
        int RoomZ,
        int RoomWidth,
        int RoomHeight,
        Vector2I ExitTile,
        int EntryCorridorZ,
        DungeonEnemySpawn BossSpawn);

    private readonly record struct TorchWallSpec(int WallX, int WallZ, int NormalX, int NormalZ);

    // Layout 0: Grand Vault (17x13) — central gilded nave with 6 pillars,
    // west CrackedWall vault, and east SecretWall vault. 23 GoldHoards + 2 RoastHaunches + 2 bonus items.
    private static readonly string[] GrandVaultLayout =
    [
        "#################",
        "####.G..E..G.####",
        "####.P.G.G.P.####",
        "#B.#.G..F..G.#.B#",
        "#U.C.G.G.G.G.S.U#",
        "####.P.G.G.P.####",
        "####.G..G..G.####",
        "####.P.G.G.P.####",
        "####.G..F..G.####",
        "####..G...G..####",
        "####...H.H...####",
        "####...H.H...####",
        "#################",
    ];

    private static readonly TorchWallSpec[] GrandVaultTorches =
    [
        new(6, 0, 0, 1),
        new(10, 0, 0, 1),
        new(6, 12, 0, -1),
        new(10, 12, 0, -1),
        new(3, 2, 1, 0),
        new(3, 6, 1, 0),
        new(3, 10, 1, 0),
        new(13, 2, -1, 0),
        new(13, 6, -1, 0),
        new(13, 10, -1, 0),
    ];

    // Layout 1: Four-Pillar Treasury (17x13) — open treasure court with 4 grand pillars,
    // NW CrackedWall vault, and NE SecretWall vault. 24 GoldHoards + 2 RoastHaunches + 2 bonus items.
    private static readonly string[] FourPillarTreasuryLayout =
    [
        "#################",
        "#B.#....E....#.B#",
        "#U.C.G.G.G.G.S.U#",
        "####.........####",
        "#.G..P.G.G.P..G.#",
        "#.G.....F.....G.#",
        "#..G.G..G..G.G..#",
        "#.G.....G.....G.#",
        "#.G..P.G.G.P..G.#",
        "####....F....####",
        "####...H.H...####",
        "####...H.H...####",
        "#################",
    ];

    private static readonly TorchWallSpec[] FourPillarTreasuryTorches =
    [
        new(6, 0, 0, 1),
        new(10, 0, 0, 1),
        new(6, 12, 0, -1),
        new(10, 12, 0, -1),
        new(0, 4, 1, 0),
        new(0, 8, 1, 0),
        new(16, 4, -1, 0),
        new(16, 8, -1, 0),
        new(3, 1, 1, 0),
        new(13, 1, -1, 0),
        new(3, 10, 1, 0),
        new(13, 10, -1, 0),
    ];

    // Layout 2: Twin Galleries (17x13) — dual north-south gilded halls with central crossing,
    // SW CrackedWall vault, and SE SecretWall vault. 24 GoldHoards + 2 RoastHaunches + 2 bonus items.
    private static readonly string[] TwinGalleriesLayout =
    [
        "#################",
        "#G.G....E....G.G#",
        "#..P..G.#.G..P..#",
        "#.G...G.#.G...G.#",
        "#.....G.#.G.....#",
        "#.G.G...F...G.G.#",
        "#..P....#....P..#",
        "#.G.G...#...G.G.#",
        "####....#....####",
        "#B.#..G.F.G..#.B#",
        "#U.C...H.H...S.U#",
        "####...H.H...####",
        "#################",
    ];

    private static readonly TorchWallSpec[] TwinGalleriesTorches =
    [
        new(5, 0, 0, 1),
        new(11, 0, 0, 1),
        new(6, 12, 0, -1),
        new(10, 12, 0, -1),
        new(0, 2, 1, 0),
        new(0, 6, 1, 0),
        new(16, 2, -1, 0),
        new(16, 6, -1, 0),
        new(8, 3, -1, 0),
        new(8, 3, 1, 0),
        new(8, 7, -1, 0),
        new(8, 7, 1, 0),
    ];

    /// <summary>
    /// Returns the Bone Dragon boss tier for a given boss floor:
    /// Tier 1 on Floor 10, Tier 2 on Floor 20, Tier 3 on Floor 30+.
    /// </summary>
    public static int GetBossTierForFloor(int floorNumber)
    {
        if (floorNumber >= 30)
        {
            return 3;
        }

        return floorNumber >= 20 ? 2 : 1;
    }

    /// <summary>
    /// Stamps the handcrafted 13x11 Bone Dragon Boss Arena at (<paramref name="originX"/>, <paramref name="originZ"/>)
    /// on the far east end of a boss floor, reserving all interior tiles so procedural passes never overwrite it.
    /// </summary>
    public static BossArenaStampResult StampBossArena(
        DungeonTile[] tiles,
        int mapWidth,
        int mapHeight,
        bool[] reservedTiles,
        int originX,
        int originZ,
        int floorNumber,
        List<DungeonEnemySpawn> enemies,
        List<DungeonPickupSpawn> pickups,
        List<DungeonTorchPlacement> torches,
        int playerCount = 1)
    {
        if (originX < 1 || originZ < 1
            || originX + BossArenaWidth > mapWidth - 1
            || originZ + BossArenaHeight > mapHeight - 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(originX),
                $"Boss arena ({BossArenaWidth}x{BossArenaHeight}) at ({originX},{originZ}) does not fit inside {mapWidth}x{mapHeight}.");
        }

        // 1. Carve clean 13x11 interior floor and reserve every tile in the chamber.
        for (int lz = 0; lz < BossArenaHeight; lz++)
        {
            int gz = originZ + lz;
            int row = gz * mapWidth;
            for (int lx = 0; lx < BossArenaWidth; lx++)
            {
                int gx = originX + lx;
                int idx = row + gx;
                tiles[idx] = new DungeonTile
                {
                    Kind = DungeonTileKind.Floor,
                    IsOuterPerimeter = false,
                };
                reservedTiles[idx] = true;
            }
        }

        // 2. Place 4 symmetrical stone pillars framing the arena with a 2-tile outer lane and a wide 7x5 central court
        //    (x = 3..9, z = 3..7) completely unobstructed for the Bone Dragon (radius 1.45f).
        ReadOnlySpan<Vector2I> pillarOffsets =
        [
            new Vector2I(2, 2),
            new Vector2I(10, 2),
            new Vector2I(2, 8),
            new Vector2I(10, 8),
        ];

        for (int i = 0; i < pillarOffsets.Length; i++)
        {
            int px = originX + pillarOffsets[i].X;
            int pz = originZ + pillarOffsets[i].Y;
            tiles[pz * mapWidth + px].Kind = DungeonTileKind.Pillar;
        }

        // 3. Place ExitStairs at the far eastern alcove center (locked until Bone Dragon is defeated).
        var exitTile = new Vector2I(originX + BossArenaWidth - 1, originZ + BossArenaHeight / 2);
        tiles[exitTile.Y * mapWidth + exitTile.X].Kind = DungeonTileKind.ExitStairs;

        // 4. Spawn Bone Dragon at center-east of the boss chamber with guaranteed 1.45m clearance.
        var bossTile = new Vector2I(originX + 7, originZ + BossArenaHeight / 2);
        Vector2 bossPos = GridToWorld(bossTile.X, bossTile.Y, mapWidth, mapHeight);
        float bossRadius = EnemyData.BoneDragon.CollisionRadius;

        if (!IsCircleWalkableOnGrid(tiles, mapWidth, mapHeight, bossPos, bossRadius))
        {
            bossTile = new Vector2I(originX + 6, originZ + BossArenaHeight / 2);
            bossPos = GridToWorld(bossTile.X, bossTile.Y, mapWidth, mapHeight);
        }

        int bossTier = GetBossTierForFloor(floorNumber);
        var bossSpawn = new DungeonEnemySpawn(EnemyKind.BoneDragon, bossTier, bossPos, IsBoss: true);
        enemies.Add(bossSpawn);

        // 5. Place tactical supply pickups in the north and south boss room alcoves (scaled by party size).
        ReadOnlySpan<Vector2I> foodSlots =
        [
            new Vector2I(originX + 6, originZ),
            new Vector2I(originX + 4, originZ),
            new Vector2I(originX + 8, originZ),
        ];
        int bossFoodCount = Math.Min(foodSlots.Length, MultiplayerBalance.GetBossArenaFoodCount(playerCount));
        for (int i = 0; i < bossFoodCount; i++)
        {
            Vector2 pos = GridToWorld(foodSlots[i].X, foodSlots[i].Y, mapWidth, mapHeight);
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.RoastHaunch, pos));
        }

        ReadOnlySpan<Vector2I> vialSlots =
        [
            new Vector2I(originX + 6, originZ + BossArenaHeight - 1),
            new Vector2I(originX + 4, originZ + BossArenaHeight - 1),
        ];
        int bossVialCount = Math.Min(vialSlots.Length, MultiplayerBalance.GetBossArenaVialCount(playerCount));
        for (int i = 0; i < bossVialCount; i++)
        {
            Vector2 pos = GridToWorld(vialSlots[i].X, vialSlots[i].Y, mapWidth, mapHeight);
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.SoulVial, pos));
        }

        // 6. Add 8 symmetrical wall torches framing the boss chamber (north, south, east, west walls).
        //    The grand entry corridor enters at local z = 4..6, so west wall torches at local z = 1 and z = 9 remain intact.
        ReadOnlySpan<TorchWallSpec> bossTorches =
        [
            new(originX + 3, originZ - 1, 0, 1),
            new(originX + 9, originZ - 1, 0, 1),
            new(originX + 3, originZ + BossArenaHeight, 0, -1),
            new(originX + 9, originZ + BossArenaHeight, 0, -1),
            new(originX + BossArenaWidth, originZ + 2, -1, 0),
            new(originX + BossArenaWidth, originZ + 8, -1, 0),
            new(originX - 1, originZ + 1, 1, 0),
            new(originX - 1, originZ + 9, 1, 0),
        ];

        AddValidatedTorches(tiles, mapWidth, mapHeight, bossTorches, torches);

        // Grand entry corridor enters centered at local z = 5 (spanning z = 4, 5, and 6).
        int entryCorridorZ = originZ + BossArenaHeight / 2;

        return new BossArenaStampResult(
            RoomX: originX,
            RoomZ: originZ,
            RoomWidth: BossArenaWidth,
            RoomHeight: BossArenaHeight,
            ExitTile: exitTile,
            EntryCorridorZ: entryCorridorZ,
            BossSpawn: bossSpawn);
    }

    /// <summary>
    /// Deterministically builds one of 3 handcrafted Timed Treasure Room layouts (17x13)
    /// for (<paramref name="runSeed"/>, <paramref name="sourceFloor"/>).
    /// Zero enemies and zero generators; packed with Gold Hoards, food, and hidden vault loot.
    /// </summary>
    public static DungeonMap BuildTimedTreasureRoom(ulong runSeed, int sourceFloor, int playerCount = 1)
    {
        int floor = Math.Max(1, sourceFloor);
        ulong treasureSeed = DeriveTreasureSeed(runSeed, floor);
        var rng = new DeterministicRng(treasureSeed);

        int layoutIndex = rng.NextInt(TreasureRoomLayoutCount);
        string[] layout = layoutIndex switch
        {
            0 => GrandVaultLayout,
            1 => FourPillarTreasuryLayout,
            _ => TwinGalleriesLayout,
        };

        TorchWallSpec[] torchSpecs = layoutIndex switch
        {
            0 => GrandVaultTorches,
            1 => FourPillarTreasuryTorches,
            _ => TwinGalleriesTorches,
        };

        const int width = TreasureRoomWidth;
        const int height = TreasureRoomHeight;

        var tiles = new DungeonTile[width * height];
        var heroSpawnList = new List<Vector2>(4);
        var pickups = new List<DungeonPickupSpawn>(32);
        Vector2I exitTile = new(width / 2, 1);
        bool foundExit = false;

        int standardGoldValue = 150 + floor * 15;
        int bonusGoldValue = 400 + floor * 25;

        for (int gz = 0; gz < height; gz++)
        {
            string rowStr = layout[gz];
            int rowOffset = gz * width;
            bool zBorder = gz == 0 || gz == height - 1;

            for (int gx = 0; gx < width; gx++)
            {
                bool isOuter = zBorder || gx == 0 || gx == width - 1;
                char ch = rowStr[gx];
                int idx = rowOffset + gx;

                DungeonTile tile = new()
                {
                    Kind = DungeonTileKind.Floor,
                    IsOuterPerimeter = isOuter,
                };

                switch (ch)
                {
                    case '#':
                        tile.Kind = DungeonTileKind.Wall;
                        break;
                    case 'P':
                        tile.Kind = DungeonTileKind.Pillar;
                        break;
                    case 'C':
                        tile.Kind = DungeonTileKind.CrackedWall;
                        tile.HitPoints = DungeonMap.DefaultCrackedWallHp;
                        tile.MaxHitPoints = DungeonMap.DefaultCrackedWallHp;
                        tile.IsOpen = false;
                        break;
                    case 'S':
                        tile.Kind = DungeonTileKind.SecretWall;
                        tile.IsOpen = false;
                        break;
                    case 'E':
                        tile.Kind = DungeonTileKind.ExitStairs;
                        exitTile = new Vector2I(gx, gz);
                        foundExit = true;
                        break;
                    case 'H':
                        tile.Kind = DungeonTileKind.Floor;
                        heroSpawnList.Add(GridToWorld(gx, gz, width, height));
                        break;
                    case 'G':
                        tile.Kind = DungeonTileKind.Floor;
                        pickups.Add(new DungeonPickupSpawn(
                            FloorPickupKind.GoldHoard,
                            GridToWorld(gx, gz, width, height),
                            standardGoldValue));
                        break;
                    case 'B':
                        tile.Kind = DungeonTileKind.Floor;
                        pickups.Add(new DungeonPickupSpawn(
                            FloorPickupKind.GoldHoard,
                            GridToWorld(gx, gz, width, height),
                            bonusGoldValue));
                        break;
                    case 'F':
                        tile.Kind = DungeonTileKind.Floor;
                        pickups.Add(new DungeonPickupSpawn(
                            FloorPickupKind.RoastHaunch,
                            GridToWorld(gx, gz, width, height)));
                        break;
                    case 'U':
                        tile.Kind = DungeonTileKind.Floor;
                        FloorPickupKind bonusKind = rng.NextInt(2) == 0
                            ? UpgradePool[rng.NextInt(UpgradePool.Length)]
                            : AmuletPool[rng.NextInt(AmuletPool.Length)];
                        pickups.Add(new DungeonPickupSpawn(
                            bonusKind,
                            GridToWorld(gx, gz, width, height)));
                        break;
                    default:
                        tile.Kind = isOuter ? DungeonTileKind.Wall : DungeonTileKind.Floor;
                        break;
                }

                tiles[idx] = tile;
            }
        }

        if (!foundExit)
        {
            tiles[exitTile.Y * width + exitTile.X].Kind = DungeonTileKind.ExitStairs;
        }

        int clampedPlayers = MultiplayerBalance.ClampPlayerCount(playerCount);
        if (clampedPlayers >= 3)
        {
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.RoastHaunch, GridToWorld(7, 9, width, height)));
        }

        if (clampedPlayers >= 4)
        {
            pickups.Add(new DungeonPickupSpawn(FloorPickupKind.RoastHaunch, GridToWorld(9, 9, width, height)));
        }

        Vector2[] heroSpawns = heroSpawnList.Count == 4
            ? heroSpawnList.ToArray()
            :
            [
                GridToWorld(7, 10, width, height),
                GridToWorld(9, 10, width, height),
                GridToWorld(7, 11, width, height),
                GridToWorld(9, 11, width, height),
            ];

        var torches = new List<DungeonTorchPlacement>(torchSpecs.Length);
        AddValidatedTorches(tiles, width, height, torchSpecs, torches);

        DungeonRoomRect[] rooms = BuildTreasureRoomDescriptors(layoutIndex);

        var map = new DungeonMap(
            floorNumber: floor,
            floorSeed: treasureSeed,
            width: width,
            height: height,
            isBossFloor: false,
            isTreasureRoom: true,
            tiles: tiles,
            heroSpawns: heroSpawns,
            exitTile: exitTile,
            isExitLocked: false,
            exitWarpTile: null,
            exitWarpTargetFloor: 0,
            treasurePortalTile: null,
            teleporters: Array.Empty<DungeonTeleporterPair>(),
            generatorSpawns: Array.Empty<DungeonGeneratorSpawn>(),
            enemySpawns: Array.Empty<DungeonEnemySpawn>(),
            pickupSpawns: pickups.ToArray(),
            torchPlacements: torches.ToArray(),
            rooms: rooms);

        return map;
    }

    private static DungeonRoomRect[] BuildTreasureRoomDescriptors(int layoutIndex)
    {
        return layoutIndex switch
        {
            0 =>
            [
                new DungeonRoomRect(4, 1, 9, 11, IsStartRoom: true, IsExitRoom: true, IsBossRoom: false, IsSecretRoom: false),
                new DungeonRoomRect(1, 3, 2, 2, IsStartRoom: false, IsExitRoom: false, IsBossRoom: false, IsSecretRoom: true),
                new DungeonRoomRect(14, 3, 2, 2, IsStartRoom: false, IsExitRoom: false, IsBossRoom: false, IsSecretRoom: true),
            ],
            1 =>
            [
                new DungeonRoomRect(1, 1, 15, 11, IsStartRoom: true, IsExitRoom: true, IsBossRoom: false, IsSecretRoom: false),
                new DungeonRoomRect(1, 1, 2, 2, IsStartRoom: false, IsExitRoom: false, IsBossRoom: false, IsSecretRoom: true),
                new DungeonRoomRect(14, 1, 2, 2, IsStartRoom: false, IsExitRoom: false, IsBossRoom: false, IsSecretRoom: true),
            ],
            _ =>
            [
                new DungeonRoomRect(1, 1, 15, 11, IsStartRoom: true, IsExitRoom: true, IsBossRoom: false, IsSecretRoom: false),
                new DungeonRoomRect(1, 9, 2, 2, IsStartRoom: false, IsExitRoom: false, IsBossRoom: false, IsSecretRoom: true),
                new DungeonRoomRect(14, 9, 2, 2, IsStartRoom: false, IsExitRoom: false, IsBossRoom: false, IsSecretRoom: true),
            ],
        };
    }

    private static void AddValidatedTorches(
        DungeonTile[] tiles,
        int width,
        int height,
        ReadOnlySpan<TorchWallSpec> specs,
        List<DungeonTorchPlacement> torches)
    {
        for (int i = 0; i < specs.Length; i++)
        {
            TorchWallSpec s = specs[i];
            if ((uint)s.WallX >= (uint)width || (uint)s.WallZ >= (uint)height)
            {
                continue;
            }

            if (tiles[s.WallZ * width + s.WallX].Kind != DungeonTileKind.Wall)
            {
                continue;
            }

            int fx = s.WallX + s.NormalX;
            int fz = s.WallZ + s.NormalZ;
            if ((uint)fx >= (uint)width || (uint)fz >= (uint)height)
            {
                continue;
            }

            DungeonTileKind facingKind = tiles[fz * width + fx].Kind;
            if (facingKind != DungeonTileKind.Floor && facingKind != DungeonTileKind.ExitStairs)
            {
                continue;
            }

            Vector2 wallCenter = GridToWorld(s.WallX, s.WallZ, width, height);
            var normal = new Vector2(s.NormalX, s.NormalZ);
            Vector2 pos = wallCenter + normal * TorchWallOffset;
            torches.Add(new DungeonTorchPlacement(pos, normal));
        }
    }

    private static ulong DeriveTreasureSeed(ulong runSeed, int sourceFloor)
    {
        ulong z = runSeed
            ^ (unchecked((ulong)(uint)sourceFloor) * 0x517CC1B727220A95UL)
            ^ 0x94D049BB133111EBUL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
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
                    || !IsWalkableTile(in tiles[gz * width + gx]);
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

    private static bool IsWalkableTile(in DungeonTile tile)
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
}
