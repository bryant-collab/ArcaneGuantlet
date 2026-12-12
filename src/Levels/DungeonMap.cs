using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Levels;

/// <summary>
/// Tile types for deterministic 2.0m-grid dungeon maps.
/// </summary>
public enum DungeonTileKind : byte
{
    Void = 0,
    Floor = 1,
    Wall = 2,
    Pillar = 3,
    LockedDoor = 4,
    CrackedWall = 5,
    SecretWall = 6,
    Teleporter = 7,
    ExitStairs = 8,
    ExitWarp = 9,
    TreasurePortal = 10,
}

/// <summary>
/// Per-tile state stored in <see cref="DungeonMap"/>.
/// </summary>
public struct DungeonTile
{
    public DungeonTileKind Kind;

    /// <summary>
    /// True for outer boundary walls — never bypassable even by Blink Stone.
    /// </summary>
    public bool IsOuterPerimeter;

    /// <summary>
    /// 0 = none; &gt;0 = contiguous connected door group unlocked by a single Bone Key.
    /// </summary>
    public int DoorGroupId;

    /// <summary>
    /// True once a <see cref="DungeonTileKind.LockedDoor"/> is unlocked,
    /// a <see cref="DungeonTileKind.CrackedWall"/> is broken,
    /// or a <see cref="DungeonTileKind.SecretWall"/> is revealed.
    /// </summary>
    public bool IsOpen;

    public int HitPoints;
    public int MaxHitPoints;

    /// <summary>
    /// 0 = none; &gt;0 = links paired <see cref="DungeonTileKind.Teleporter"/> pads.
    /// </summary>
    public int TeleporterPairId;
}

public readonly record struct DungeonTeleporterPair(
    int PairId,
    Vector2I TileA,
    Vector2I TileB,
    Vector2 WorldA,
    Vector2 WorldB);

public readonly record struct DungeonGeneratorSpawn(
    GeneratorKind Kind,
    int Tier,
    Vector2 Position);

public readonly record struct DungeonEnemySpawn(
    EnemyKind Kind,
    int Tier,
    Vector2 Position,
    bool IsBoss = false);

public readonly record struct DungeonPickupSpawn(
    FloorPickupKind Kind,
    Vector2 Position,
    int Value = 0);

public readonly record struct DungeonTorchPlacement(
    Vector2 Position,
    Vector2 FacingNormal);

/// <summary>
/// Interactive biome-specific floor splotch / hazard types.
/// </summary>
public enum BiomeHazardKind : byte
{
    None = 0,
    SporeMushroom = 1,
    LavaPool = 2,
    ArcaneRune = 3,
    BoneCluster = 4,
}

public readonly record struct DungeonHazardSpawn(
    BiomeHazardKind Kind,
    Vector2 Position,
    float Radius);

public readonly record struct DungeonRoomRect(
    int X,
    int Z,
    int Width,
    int Height,
    bool IsStartRoom,
    bool IsExitRoom,
    bool IsBossRoom,
    bool IsSecretRoom);

/// <summary>
/// Pure-C# deterministic dungeon map data model with zero-allocation hot-path
/// collision, walkability, and projectile sweep queries.
/// </summary>
public sealed class DungeonMap
{
    /// <summary>
    /// World meters per tile (matches the 2.0m .glb dungeon kit).
    /// </summary>
    public const float TileSize = 2.0f;

    public const int DefaultCrackedWallHp = 35;

    private const float HalfTile = TileSize * 0.5f;
    private const float TouchSkin = 0.04f;
    private const float OverlapEpsilon = 1e-6f;
    private const float SweepMaxStep = 0.15f;
    private const int SweepMaxSteps = 128;

    private readonly DungeonTile[] _tiles;
    private readonly DungeonTeleporterPair[] _teleporters;
    private readonly DungeonGeneratorSpawn[] _generatorSpawns;
    private readonly DungeonEnemySpawn[] _enemySpawns;
    private readonly DungeonPickupSpawn[] _pickupSpawns;
    private readonly DungeonTorchPlacement[] _torchPlacements;
    private readonly DungeonRoomRect[] _rooms;
    private readonly DungeonHazardSpawn[] _hazardSpawns;

    public int FloorNumber { get; }
    public ulong FloorSeed { get; }
    public int Width { get; }
    public int Height { get; }
    public bool IsBossFloor { get; }
    public bool IsTreasureRoom { get; }
    public DungeonBiome Biome => BiomeTheme.GetBiomeForFloor(FloorNumber, IsTreasureRoom);
    public Rect2 PlayableBounds { get; }
    public Vector2[] HeroSpawns { get; }

    public Vector2 ExitPosition { get; }
    public Vector2I ExitTile { get; }
    public bool IsExitLocked { get; private set; }

    public Vector2? ExitWarpPosition { get; }
    public Vector2I? ExitWarpTile { get; }
    public int ExitWarpTargetFloor { get; }

    public Vector2? TreasurePortalPosition { get; }
    public Vector2I? TreasurePortalTile { get; }

    public IReadOnlyList<DungeonTeleporterPair> Teleporters => _teleporters;
    public IReadOnlyList<DungeonGeneratorSpawn> GeneratorSpawns => _generatorSpawns;
    public IReadOnlyList<DungeonEnemySpawn> EnemySpawns => _enemySpawns;
    public IReadOnlyList<DungeonPickupSpawn> PickupSpawns => _pickupSpawns;
    public IReadOnlyList<DungeonTorchPlacement> TorchPlacements => _torchPlacements;
    public IReadOnlyList<DungeonRoomRect> Rooms => _rooms;
    public IReadOnlyList<DungeonHazardSpawn> HazardSpawns => _hazardSpawns;

    public DungeonMap(
        int floorNumber,
        ulong floorSeed,
        int width,
        int height,
        bool isBossFloor,
        bool isTreasureRoom,
        DungeonTile[] tiles,
        Vector2[] heroSpawns,
        Vector2I exitTile,
        bool isExitLocked,
        Vector2I? exitWarpTile,
        int exitWarpTargetFloor,
        Vector2I? treasurePortalTile,
        DungeonTeleporterPair[] teleporters,
        DungeonGeneratorSpawn[] generatorSpawns,
        DungeonEnemySpawn[] enemySpawns,
        DungeonPickupSpawn[] pickupSpawns,
        DungeonTorchPlacement[] torchPlacements,
        DungeonRoomRect[] rooms,
        DungeonHazardSpawn[]? hazardSpawns = null)
    {
        if (width < 3)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "Dungeon width must be at least 3.");
        }

        if (height < 3)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "Dungeon height must be at least 3.");
        }

        if (tiles == null || tiles.Length != width * height)
        {
            throw new ArgumentException("Tiles array must match width * height.", nameof(tiles));
        }

        if (heroSpawns == null || heroSpawns.Length != 4)
        {
            throw new ArgumentException("HeroSpawns must contain exactly 4 spawn positions.", nameof(heroSpawns));
        }

        FloorNumber = Math.Max(1, floorNumber);
        FloorSeed = floorSeed;
        Width = width;
        Height = height;
        IsBossFloor = isBossFloor;
        IsTreasureRoom = isTreasureRoom;
        _tiles = tiles;
        MarkExteriorBoundaryWalls();
        HeroSpawns = heroSpawns;

        ExitTile = exitTile;
        ExitPosition = GridToWorld(exitTile.X, exitTile.Y);
        IsExitLocked = isExitLocked;

        ExitWarpTile = exitWarpTile;
        ExitWarpPosition = exitWarpTile.HasValue ? GridToWorld(exitWarpTile.Value.X, exitWarpTile.Value.Y) : null;
        ExitWarpTargetFloor = exitWarpTile.HasValue ? exitWarpTargetFloor : 0;

        TreasurePortalTile = treasurePortalTile;
        TreasurePortalPosition = treasurePortalTile.HasValue
            ? GridToWorld(treasurePortalTile.Value.X, treasurePortalTile.Value.Y)
            : null;

        _teleporters = teleporters ?? Array.Empty<DungeonTeleporterPair>();
        _generatorSpawns = generatorSpawns ?? Array.Empty<DungeonGeneratorSpawn>();
        _enemySpawns = enemySpawns ?? Array.Empty<DungeonEnemySpawn>();
        _pickupSpawns = pickupSpawns ?? Array.Empty<DungeonPickupSpawn>();
        _torchPlacements = torchPlacements ?? Array.Empty<DungeonTorchPlacement>();
        _rooms = rooms ?? Array.Empty<DungeonRoomRect>();
        _hazardSpawns = hazardSpawns ?? Array.Empty<DungeonHazardSpawn>();

        // Playable bounds enclose interior tiles [1 .. Width-2] x [1 .. Height-2].
        Vector2 minTileCenter = GridToWorld(1, 1);
        float playableWidth = (Width - 2) * TileSize;
        float playableHeight = (Height - 2) * TileSize;
        PlayableBounds = new Rect2(
            minTileCenter.X - HalfTile,
            minTileCenter.Y - HalfTile,
            playableWidth,
            playableHeight);
    }

    /// <summary>
    /// Converts grid tile coordinates to world XZ center, centering the map around (0, 0).
    /// </summary>
    public Vector2 GridToWorld(int gx, int gz)
    {
        float worldX = (gx - (Width - 1) * 0.5f) * TileSize;
        float worldZ = (gz - (Height - 1) * 0.5f) * TileSize;
        return new Vector2(worldX, worldZ);
    }

    /// <summary>
    /// Converts a world XZ position to the enclosing grid tile coordinate.
    /// </summary>
    public Vector2I WorldToGrid(Vector2 worldPos)
    {
        float x = float.IsFinite(worldPos.X) ? worldPos.X : 0.0f;
        float z = float.IsFinite(worldPos.Y) ? worldPos.Y : 0.0f;
        int gx = (int)MathF.Floor(x / TileSize + Width * 0.5f);
        int gz = (int)MathF.Floor(z / TileSize + Height * 0.5f);
        return new Vector2I(gx, gz);
    }

    public bool InBounds(int gx, int gz)
    {
        return (uint)gx < (uint)Width && (uint)gz < (uint)Height;
    }

    public DungeonTile GetTile(int gx, int gz)
    {
        if (!InBounds(gx, gz))
        {
            return new DungeonTile
            {
                Kind = DungeonTileKind.Void,
                IsOuterPerimeter = true,
            };
        }

        return _tiles[gz * Width + gx];
    }

    /// <summary>
    /// Opens all closed <see cref="DungeonTileKind.LockedDoor"/> tiles sharing <paramref name="groupId"/>.
    /// Returns the number of newly unlocked door tiles.
    /// </summary>
    public int UnlockDoorGroup(int groupId, List<Vector2I>? unlockedTiles = null)
    {
        if (groupId <= 0)
        {
            return 0;
        }

        int unlockedCount = 0;
        for (int gz = 0; gz < Height; gz++)
        {
            int rowOffset = gz * Width;
            for (int gx = 0; gx < Width; gx++)
            {
                ref DungeonTile tile = ref _tiles[rowOffset + gx];
                if (tile.Kind == DungeonTileKind.LockedDoor
                    && tile.DoorGroupId == groupId
                    && !tile.IsOpen)
                {
                    tile.IsOpen = true;
                    unlockedCount++;
                    unlockedTiles?.Add(new Vector2I(gx, gz));
                }
            }
        }

        return unlockedCount;
    }

    /// <summary>
    /// Applies damage to an intact <see cref="DungeonTileKind.CrackedWall"/> tile.
    /// Sets <see cref="DungeonTile.IsOpen"/> to true when HP reaches 0.
    /// </summary>
    public bool DamageCrackedWall(int gx, int gz, int damage, out bool broken)
    {
        broken = false;
        if (!InBounds(gx, gz) || damage <= 0)
        {
            return false;
        }

        ref DungeonTile tile = ref _tiles[gz * Width + gx];
        if (tile.Kind != DungeonTileKind.CrackedWall || tile.IsOpen)
        {
            return false;
        }

        tile.HitPoints = Math.Max(0, tile.HitPoints - damage);
        if (tile.HitPoints <= 0)
        {
            tile.IsOpen = true;
            broken = true;
        }

        return true;
    }

    /// <summary>
    /// Reveals an unrevealed <see cref="DungeonTileKind.SecretWall"/> tile.
    /// Returns true if the wall was newly revealed.
    /// </summary>
    public bool RevealSecretWall(int gx, int gz)
    {
        if (!InBounds(gx, gz))
        {
            return false;
        }

        ref DungeonTile tile = ref _tiles[gz * Width + gx];
        if (tile.Kind != DungeonTileKind.SecretWall || tile.IsOpen)
        {
            return false;
        }

        tile.IsOpen = true;
        return true;
    }

    /// <summary>
    /// Looks up the paired destination pad for a <see cref="DungeonTileKind.Teleporter"/> tile.
    /// </summary>
    public bool TryGetTeleporterDestination(
        Vector2I padTile,
        out Vector2 destWorldPos,
        out Vector2I destTile,
        out int pairId)
    {
        destWorldPos = Vector2.Zero;
        destTile = Vector2I.Zero;
        pairId = 0;

        if (!InBounds(padTile.X, padTile.Y))
        {
            return false;
        }

        DungeonTile tile = _tiles[padTile.Y * Width + padTile.X];
        if (tile.Kind != DungeonTileKind.Teleporter || tile.TeleporterPairId <= 0)
        {
            return false;
        }

        for (int i = 0; i < _teleporters.Length; i++)
        {
            DungeonTeleporterPair pair = _teleporters[i];
            if (pair.TileA == padTile)
            {
                destWorldPos = pair.WorldB;
                destTile = pair.TileB;
                pairId = pair.PairId;
                return true;
            }

            if (pair.TileB == padTile)
            {
                destWorldPos = pair.WorldA;
                destTile = pair.TileA;
                pairId = pair.PairId;
                return true;
            }
        }

        return false;
    }

    public void UnlockExit()
    {
        IsExitLocked = false;
    }

    /// <summary>
    /// Captures all dynamic dungeon geometry mutations (unlocked doors, broken cracked walls,
    /// revealed secret walls, unlocked boss exit) for network synchronization.
    /// </summary>
    public void CaptureMutations(ArcaneGuantlet.Net.DungeonMutationState target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.UnlockedDoorGroups.Clear();
        target.BrokenCrackedWalls.Clear();
        target.RevealedSecretWalls.Clear();
        target.IsExitUnlocked = IsBossFloor && !IsExitLocked;

        HashSet<int>? seenDoors = null;
        for (int gz = 0; gz < Height; gz++)
        {
            int rowOffset = gz * Width;
            for (int gx = 0; gx < Width; gx++)
            {
                DungeonTile tile = _tiles[rowOffset + gx];
                if (!tile.IsOpen)
                {
                    continue;
                }

                switch (tile.Kind)
                {
                    case DungeonTileKind.LockedDoor when tile.DoorGroupId > 0:
                        seenDoors ??= new HashSet<int>();
                        if (seenDoors.Add(tile.DoorGroupId))
                        {
                            target.UnlockedDoorGroups.Add(tile.DoorGroupId);
                        }
                        break;

                    case DungeonTileKind.CrackedWall:
                        target.BrokenCrackedWalls.Add(new Vector2I(gx, gz));
                        break;

                    case DungeonTileKind.SecretWall:
                        target.RevealedSecretWalls.Add(new Vector2I(gx, gz));
                        break;
                }
            }
        }
    }

    /// <summary>
    /// Applies dynamic dungeon mutations received from the host so client collision geometry
    /// matches the host's map identically. Returns true if any tile or exit state changed.
    /// </summary>
    public bool ApplyMutations(ArcaneGuantlet.Net.DungeonMutationState mutations)
    {
        ArgumentNullException.ThrowIfNull(mutations);
        bool changed = false;

        if (mutations.IsExitUnlocked && IsExitLocked)
        {
            IsExitLocked = false;
            changed = true;
        }

        for (int i = 0; i < mutations.UnlockedDoorGroups.Count; i++)
        {
            if (UnlockDoorGroup(mutations.UnlockedDoorGroups[i]) > 0)
            {
                changed = true;
            }
        }

        for (int i = 0; i < mutations.BrokenCrackedWalls.Count; i++)
        {
            Vector2I cell = mutations.BrokenCrackedWalls[i];
            if (InBounds(cell.X, cell.Y))
            {
                ref DungeonTile tile = ref _tiles[cell.Y * Width + cell.X];
                if (tile.Kind == DungeonTileKind.CrackedWall && !tile.IsOpen)
                {
                    tile.HitPoints = 0;
                    tile.IsOpen = true;
                    changed = true;
                }
            }
        }

        for (int i = 0; i < mutations.RevealedSecretWalls.Count; i++)
        {
            Vector2I cell = mutations.RevealedSecretWalls[i];
            if (RevealSecretWall(cell.X, cell.Y))
            {
                changed = true;
            }
        }

        return changed;
    }

    public bool IsTileSolidForHero(int gx, int gz, bool ignoresInteriorWalls)
    {
        if (!InBounds(gx, gz))
        {
            return true;
        }

        DungeonTile tile = _tiles[gz * Width + gx];
        if (tile.Kind == DungeonTileKind.Void || tile.IsOuterPerimeter)
        {
            return true;
        }

        if (ignoresInteriorWalls)
        {
            return false;
        }

        return IsInteriorTileSolid(in tile);
    }

    public bool IsTileSolidForEnemy(int gx, int gz)
    {
        if (!InBounds(gx, gz))
        {
            return true;
        }

        DungeonTile tile = _tiles[gz * Width + gx];
        return tile.Kind == DungeonTileKind.Void || tile.IsOuterPerimeter || IsInteriorTileSolid(in tile);
    }

    public bool IsTileSolidForProjectile(int gx, int gz)
    {
        return IsTileSolidForEnemy(gx, gz);
    }

    public bool IsWalkableWorldPosition(Vector2 worldPos, float radius, bool ignoresInteriorWalls = false)
    {
        if (!float.IsFinite(worldPos.X) || !float.IsFinite(worldPos.Y))
        {
            return false;
        }

        float r = float.IsFinite(radius) ? MathF.Max(0.0f, radius) : 0.0f;
        if (r <= OverlapEpsilon)
        {
            Vector2I cell = WorldToGrid(worldPos);
            return !IsTileSolidForHero(cell.X, cell.Y, ignoresInteriorWalls);
        }

        Vector2I minCell = WorldToGrid(new Vector2(worldPos.X - r, worldPos.Y - r));
        Vector2I maxCell = WorldToGrid(new Vector2(worldPos.X + r, worldPos.Y + r));
        float rSq = r * r;

        for (int gz = minCell.Y; gz <= maxCell.Y; gz++)
        {
            for (int gx = minCell.X; gx <= maxCell.X; gx++)
            {
                if (!IsTileSolidForHero(gx, gz, ignoresInteriorWalls))
                {
                    continue;
                }

                Vector2 tileCenter = GridToWorld(gx, gz);
                float minX = tileCenter.X - HalfTile;
                float maxX = tileCenter.X + HalfTile;
                float minZ = tileCenter.Y - HalfTile;
                float maxZ = tileCenter.Y + HalfTile;

                float cx = Math.Clamp(worldPos.X, minX, maxX);
                float cz = Math.Clamp(worldPos.Y, minZ, maxZ);
                float dx = worldPos.X - cx;
                float dz = worldPos.Y - cz;
                if (dx * dx + dz * dz < rSq - OverlapEpsilon)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Resolves hero circle-vs-tile-AABB overlap (2 iterations for smooth corner sliding),
    /// detects bumped closed locked doors or unrevealed secret walls, and clamps to playable bounds.
    /// Zero allocations.
    /// </summary>
    public Vector2 ResolveCircleCollision(
        Vector2 pos,
        float radius,
        bool ignoresInteriorWalls,
        out Vector2I? touchedLockedDoor,
        out Vector2I? touchedSecretWall)
    {
        touchedLockedDoor = null;
        touchedSecretWall = null;

        Vector2 resolved = SanitizePosition(pos);
        float r = float.IsFinite(radius) ? MathF.Max(0.05f, radius) : 0.45f;
        float rSq = r * r;
        float touchR = r + TouchSkin;
        float touchRSq = touchR * touchR;

        for (int iter = 0; iter < 2; iter++)
        {
            bool pushed = false;
            Vector2I minCell = WorldToGrid(new Vector2(resolved.X - touchR, resolved.Y - touchR));
            Vector2I maxCell = WorldToGrid(new Vector2(resolved.X + touchR, resolved.Y + touchR));

            for (int gz = minCell.Y; gz <= maxCell.Y; gz++)
            {
                for (int gx = minCell.X; gx <= maxCell.X; gx++)
                {
                    bool solid = IsTileSolidForHero(gx, gz, ignoresInteriorWalls);
                    if (!solid)
                    {
                        continue;
                    }

                    Vector2 tileCenter = GridToWorld(gx, gz);
                    float minX = tileCenter.X - HalfTile;
                    float maxX = tileCenter.X + HalfTile;
                    float minZ = tileCenter.Y - HalfTile;
                    float maxZ = tileCenter.Y + HalfTile;

                    float cx = Math.Clamp(resolved.X, minX, maxX);
                    float cz = Math.Clamp(resolved.Y, minZ, maxZ);
                    float dx = resolved.X - cx;
                    float dz = resolved.Y - cz;
                    float distSq = dx * dx + dz * dz;

                    if (!ignoresInteriorWalls && distSq <= touchRSq && InBounds(gx, gz))
                    {
                        DungeonTile tile = _tiles[gz * Width + gx];
                        if (tile.Kind == DungeonTileKind.LockedDoor && !tile.IsOpen && touchedLockedDoor == null)
                        {
                            touchedLockedDoor = new Vector2I(gx, gz);
                        }
                        else if (tile.Kind == DungeonTileKind.SecretWall && !tile.IsOpen && touchedSecretWall == null)
                        {
                            touchedSecretWall = new Vector2I(gx, gz);
                        }
                    }

                    if (distSq < rSq)
                    {
                        resolved = PushCircleOutOfTile(resolved, r, minX, maxX, minZ, maxZ, dx, dz, distSq);
                        pushed = true;
                    }
                }
            }

            if (!pushed)
            {
                break;
            }
        }

        return ClampToPlayableBounds(resolved, r);
    }

    /// <summary>
    /// Resolves enemy circle-vs-tile-AABB overlap (2 iterations) and clamps to playable bounds.
    /// Zero allocations.
    /// </summary>
    public Vector2 ResolveEnemyCircleCollision(Vector2 pos, float radius)
    {
        Vector2 resolved = SanitizePosition(pos);
        float r = float.IsFinite(radius) ? MathF.Max(0.05f, radius) : 0.45f;
        float rSq = r * r;

        for (int iter = 0; iter < 2; iter++)
        {
            bool pushed = false;
            Vector2I minCell = WorldToGrid(new Vector2(resolved.X - r, resolved.Y - r));
            Vector2I maxCell = WorldToGrid(new Vector2(resolved.X + r, resolved.Y + r));

            for (int gz = minCell.Y; gz <= maxCell.Y; gz++)
            {
                for (int gx = minCell.X; gx <= maxCell.X; gx++)
                {
                    if (!IsTileSolidForEnemy(gx, gz))
                    {
                        continue;
                    }

                    Vector2 tileCenter = GridToWorld(gx, gz);
                    float minX = tileCenter.X - HalfTile;
                    float maxX = tileCenter.X + HalfTile;
                    float minZ = tileCenter.Y - HalfTile;
                    float maxZ = tileCenter.Y + HalfTile;

                    float cx = Math.Clamp(resolved.X, minX, maxX);
                    float cz = Math.Clamp(resolved.Y, minZ, maxZ);
                    float dx = resolved.X - cx;
                    float dz = resolved.Y - cz;
                    float distSq = dx * dx + dz * dz;

                    if (distSq < rSq)
                    {
                        resolved = PushCircleOutOfTile(resolved, r, minX, maxX, minZ, maxZ, dx, dz, distSq);
                        pushed = true;
                    }
                }
            }

            if (!pushed)
            {
                break;
            }
        }

        return ClampToPlayableBounds(resolved, r);
    }

    /// <summary>
    /// Sub-stepped circle movement along <paramref name="from"/> -&gt; <paramref name="to"/> against solid enemy tiles
    /// (walls, pillars, closed locked doors, intact cracked/secret walls, and outer bounds).
    /// Prevents large displacements such as knockback from tunneling through walls or doors,
    /// stopping or sliding cleanly against them instead. Zero allocations.
    /// </summary>
    public Vector2 SweepEnemyCircleCollision(Vector2 from, Vector2 to, float radius)
    {
        Vector2 start = SanitizePosition(from);
        Vector2 end = SanitizePosition(to);
        float r = float.IsFinite(radius) ? MathF.Max(0.05f, radius) : 0.45f;

        Vector2 current = ResolveEnemyCircleCollision(start, r);
        Vector2 travel = end - current;
        float dist = travel.Length();
        if (dist <= OverlapEpsilon)
        {
            return current;
        }

        float maxStep = MathF.Min(SweepMaxStep, MathF.Max(0.05f, r * 0.4f));
        int steps = Math.Clamp((int)MathF.Ceiling(dist / maxStep), 1, 512);
        Vector2 stepDelta = travel / steps;

        for (int s = 0; s < steps; s++)
        {
            Vector2 candidate = current + stepDelta;
            Vector2 resolved = ResolveEnemyCircleCollision(candidate, r);

            // Stop early if completely blocked head-on by a wall or door.
            if ((resolved - current).LengthSquared() <= 1e-8f)
            {
                break;
            }

            current = resolved;
        }

        return current;
    }

    /// <summary>
    /// Returns true if the segment <paramref name="from"/> -&gt; <paramref name="to"/> is unobstructed
    /// by solid walls, pillars, closed locked doors, or intact breakable/secret walls for a projectile
    /// of the given <paramref name="radius"/>. Uses fast 2D grid DDA traversal with zero allocations.
    /// </summary>
    public bool HasProjectileLineOfSight(Vector2 from, Vector2 to, float radius = 0.05f)
    {
        Vector2 safeFrom = SanitizePosition(from);
        Vector2 safeTo = SanitizePosition(to);
        float r = float.IsFinite(radius) ? MathF.Max(0.02f, radius) : 0.05f;
        Vector2 delta = safeTo - safeFrom;
        float distSq = delta.LengthSquared();

        // Fast 2D grid DDA along the ray, checking solid tiles (and expanded-AABB intersection for radius).
        float originX = -Width * HalfTile;
        float originZ = -Height * HalfTile;
        const float invTile = 1.0f / TileSize;

        float fx = (safeFrom.X - originX) * invTile;
        float fz = (safeFrom.Y - originZ) * invTile;
        float tx = (safeTo.X - originX) * invTile;
        float tz = (safeTo.Y - originZ) * invTile;

        int gx = (int)MathF.Floor(fx);
        int gz = (int)MathF.Floor(fz);
        int endGx = (int)MathF.Floor(tx);
        int endGz = (int)MathF.Floor(tz);

        if (IsTileSolidForProjectile(gx, gz))
        {
            return false;
        }

        if (distSq < 1e-8f)
        {
            return !HasSolidOverlapAtPoint(safeFrom, r);
        }

        float ddx = tx - fx;
        float ddz = tz - fz;
        int stepX = ddx >= 0.0f ? 1 : -1;
        int stepZ = ddz >= 0.0f ? 1 : -1;
        float tDeltaX = MathF.Abs(ddx) > 1e-6f ? MathF.Abs(1.0f / ddx) : float.PositiveInfinity;
        float tDeltaZ = MathF.Abs(ddz) > 1e-6f ? MathF.Abs(1.0f / ddz) : float.PositiveInfinity;
        float tMaxX = MathF.Abs(ddx) > 1e-6f
            ? ((ddx > 0.0f ? (gx + 1.0f - fx) : (fx - gx)) * tDeltaX)
            : float.PositiveInfinity;
        float tMaxZ = MathF.Abs(ddz) > 1e-6f
            ? ((ddz > 0.0f ? (gz + 1.0f - fz) : (fz - gz)) * tDeltaZ)
            : float.PositiveInfinity;

        int maxVisits = Math.Abs(endGx - gx) + Math.Abs(endGz - gz) + 2;
        for (int visit = 0; visit < maxVisits; visit++)
        {
            // Check 4-neighbors around current cell if segment passes within radius of a solid neighbor.
            if (r > 0.01f && SegmentHitsNeighborSolid(safeFrom, delta, gx, gz, r))
            {
                return false;
            }

            if (gx == endGx && gz == endGz)
            {
                break;
            }

            if (tMaxX < tMaxZ)
            {
                gx += stepX;
                tMaxX += tDeltaX;
            }
            else
            {
                gz += stepZ;
                tMaxZ += tDeltaZ;
            }

            if (IsTileSolidForProjectile(gx, gz))
            {
                return false;
            }
        }

        return true;
    }

    private bool HasSolidOverlapAtPoint(Vector2 pos, float r)
    {
        float rSq = r * r;
        Vector2I minCell = WorldToGrid(new Vector2(pos.X - r, pos.Y - r));
        Vector2I maxCell = WorldToGrid(new Vector2(pos.X + r, pos.Y + r));
        for (int gz = minCell.Y; gz <= maxCell.Y; gz++)
        {
            for (int gx = minCell.X; gx <= maxCell.X; gx++)
            {
                if (!IsTileSolidForProjectile(gx, gz))
                {
                    continue;
                }

                Vector2 c = GridToWorld(gx, gz);
                float cx = Math.Clamp(pos.X, c.X - HalfTile, c.X + HalfTile);
                float cz = Math.Clamp(pos.Y, c.Y - HalfTile, c.Y + HalfTile);
                float dx = pos.X - cx;
                float dz = pos.Y - cz;
                if (dx * dx + dz * dz < rSq)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool SegmentHitsNeighborSolid(Vector2 from, Vector2 delta, int gx, int gz, float r)
    {
        float expand = HalfTile + r;
        for (int oz = -1; oz <= 1; oz++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                if (ox == 0 && oz == 0)
                {
                    continue;
                }

                int nx = gx + ox;
                int nz = gz + oz;
                if (!IsTileSolidForProjectile(nx, nz))
                {
                    continue;
                }

                Vector2 center = GridToWorld(nx, nz);
                if (SegmentIntersectsAabb(from, delta, center.X - expand, center.X + expand, center.Y - expand, center.Y + expand))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool SegmentIntersectsAabb(
        Vector2 origin,
        Vector2 delta,
        float minX,
        float maxX,
        float minZ,
        float maxZ)
    {
        float tMin = 0.0f;
        float tMax = 1.0f;

        if (MathF.Abs(delta.X) < 1e-6f)
        {
            if (origin.X < minX || origin.X > maxX) return false;
        }
        else
        {
            float inv = 1.0f / delta.X;
            float t1 = (minX - origin.X) * inv;
            float t2 = (maxX - origin.X) * inv;
            if (t1 > t2) (t1, t2) = (t2, t1);
            if (t1 > tMin) tMin = t1;
            if (t2 < tMax) tMax = t2;
            if (tMin > tMax) return false;
        }

        if (MathF.Abs(delta.Y) < 1e-6f)
        {
            if (origin.Y < minZ || origin.Y > maxZ) return false;
        }
        else
        {
            float inv = 1.0f / delta.Y;
            float t1 = (minZ - origin.Y) * inv;
            float t2 = (maxZ - origin.Y) * inv;
            if (t1 > t2) (t1, t2) = (t2, t1);
            if (t1 > tMin) tMin = t1;
            if (t2 < tMax) tMax = t2;
            if (tMin > tMax) return false;
        }

        return tMax >= tMin;
    }

    /// <summary>
    /// Sub-stepped circle sweep along <paramref name="from"/> -&gt; <paramref name="to"/> against solid tiles.
    /// Returns an axis-aligned reflection normal ((+/-1, 0) or (0, +/-1)) plus hit tile coordinates and kind.
    /// Zero allocations.
    /// </summary>
    public bool TrySweepProjectileCollision(
        Vector2 from,
        Vector2 to,
        float radius,
        out Vector2 hitPos,
        out Vector2 hitNormal,
        out Vector2I hitTile,
        out DungeonTileKind hitKind)
    {
        hitPos = to;
        hitNormal = Vector2.Zero;
        hitTile = Vector2I.Zero;
        hitKind = DungeonTileKind.Void;

        Vector2 start = SanitizePosition(from);
        Vector2 end = SanitizePosition(to);
        float r = float.IsFinite(radius) ? MathF.Max(0.02f, radius) : 0.15f;
        float rSq = r * r;

        Vector2 travel = end - start;
        float dist = travel.Length();
        float stepSize = MathF.Min(SweepMaxStep, MathF.Max(0.02f, r * 0.5f));
        int steps = dist <= OverlapEpsilon
            ? 1
            : Math.Clamp((int)MathF.Ceiling(dist / stepSize), 1, SweepMaxSteps);

        for (int s = 0; s <= steps; s++)
        {
            float t = (float)s / steps;
            Vector2 sample = new(start.X + travel.X * t, start.Y + travel.Y * t);

            Vector2I minCell = WorldToGrid(new Vector2(sample.X - r, sample.Y - r));
            Vector2I maxCell = WorldToGrid(new Vector2(sample.X + r, sample.Y + r));

            bool foundHit = false;
            float bestDistSq = float.MaxValue;
            Vector2 bestNormal = Vector2.Zero;
            Vector2 bestPos = sample;
            Vector2I bestTile = Vector2I.Zero;
            DungeonTileKind bestKind = DungeonTileKind.Void;

            for (int gz = minCell.Y; gz <= maxCell.Y; gz++)
            {
                for (int gx = minCell.X; gx <= maxCell.X; gx++)
                {
                    if (!IsTileSolidForProjectile(gx, gz))
                    {
                        continue;
                    }

                    Vector2 tileCenter = GridToWorld(gx, gz);
                    float minX = tileCenter.X - HalfTile;
                    float maxX = tileCenter.X + HalfTile;
                    float minZ = tileCenter.Y - HalfTile;
                    float maxZ = tileCenter.Y + HalfTile;

                    float cx = Math.Clamp(sample.X, minX, maxX);
                    float cz = Math.Clamp(sample.Y, minZ, maxZ);
                    float dx = sample.X - cx;
                    float dz = sample.Y - cz;
                    float distSq = dx * dx + dz * dz;

                    if (distSq >= rSq || distSq >= bestDistSq)
                    {
                        continue;
                    }

                    Vector2 normal;
                    if (distSq > 1e-8f)
                    {
                        if (MathF.Abs(dx) >= MathF.Abs(dz))
                        {
                            normal = new Vector2(dx >= 0.0f ? 1.0f : -1.0f, 0.0f);
                        }
                        else
                        {
                            normal = new Vector2(0.0f, dz >= 0.0f ? 1.0f : -1.0f);
                        }
                    }
                    else
                    {
                        // Center is inside the tile: derive normal from the nearest AABB face (matches PushCircleOutOfTile).
                        float distLeft = sample.X - minX;
                        float distRight = maxX - sample.X;
                        float distTop = sample.Y - minZ;
                        float distBottom = maxZ - sample.Y;

                        float minPen = distLeft;
                        int side = 0;
                        if (distRight < minPen)
                        {
                            minPen = distRight;
                            side = 1;
                        }

                        if (distTop < minPen)
                        {
                            minPen = distTop;
                            side = 2;
                        }

                        if (distBottom < minPen)
                        {
                            side = 3;
                        }

                        normal = side switch
                        {
                            0 => new Vector2(-1.0f, 0.0f),
                            1 => new Vector2(1.0f, 0.0f),
                            2 => new Vector2(0.0f, -1.0f),
                            _ => new Vector2(0.0f, 1.0f),
                        };
                    }

                    Vector2 pushed = PushCircleOutOfTile(sample, r, minX, maxX, minZ, maxZ, dx, dz, distSq);
                    foundHit = true;
                    bestDistSq = distSq;
                    bestNormal = normal;
                    bestPos = pushed;
                    bestTile = new Vector2I(gx, gz);
                    bestKind = GetTile(gx, gz).Kind;
                }
            }

            if (foundHit)
            {
                hitPos = bestPos;
                hitNormal = bestNormal;
                hitTile = bestTile;
                hitKind = bestKind;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Expanding ring search from <see cref="WorldToGrid(Vector2)"/> to find the nearest valid
    /// non-solid tile center for Blink Stone expiry pushout, Soul Stone revival, item spills, or teleportation.
    /// Zero allocations.
    /// </summary>
    public Vector2 FindNearestWalkablePosition(Vector2 pos, float radius)
    {
        Vector2 safePos = SanitizePosition(pos);
        float r = float.IsFinite(radius) ? MathF.Max(0.05f, radius) : 0.45f;

        if (IsWalkableWorldPosition(safePos, r, ignoresInteriorWalls: false))
        {
            return safePos;
        }

        Vector2I origin = WorldToGrid(safePos);
        int startX = Math.Clamp(origin.X, 1, Width - 2);
        int startZ = Math.Clamp(origin.Y, 1, Height - 2);
        int maxRing = Math.Max(Width, Height);

        bool found = false;
        float bestDistSq = float.MaxValue;
        float bestDist = float.MaxValue;
        Vector2 bestWorld = HeroSpawns[0];

        for (int ring = 0; ring <= maxRing; ring++)
        {
            if (found && (ring - 1) * TileSize > bestDist)
            {
                break;
            }

            int minX = Math.Max(1, startX - ring);
            int maxX = Math.Min(Width - 2, startX + ring);
            int minZ = Math.Max(1, startZ - ring);
            int maxZ = Math.Min(Height - 2, startZ + ring);

            for (int gz = minZ; gz <= maxZ; gz++)
            {
                for (int gx = minX; gx <= maxX; gx++)
                {
                    if (ring > 0 && gx > minX && gx < maxX && gz > minZ && gz < maxZ)
                    {
                        continue;
                    }

                    if (IsTileSolidForHero(gx, gz, ignoresInteriorWalls: false))
                    {
                        continue;
                    }

                    Vector2 candidate = GridToWorld(gx, gz);
                    if (!IsWalkableWorldPosition(candidate, r, ignoresInteriorWalls: false))
                    {
                        continue;
                    }

                    float dSq = safePos.DistanceSquaredTo(candidate);
                    if (!found || dSq < bestDistSq)
                    {
                        found = true;
                        bestDistSq = dSq;
                        bestDist = MathF.Sqrt(dSq);
                        bestWorld = candidate;
                    }
                }
            }
        }

        return bestWorld;
    }

    private static bool IsInteriorTileSolid(in DungeonTile tile)
    {
        return tile.Kind switch
        {
            DungeonTileKind.Void => true,
            DungeonTileKind.Wall => true,
            DungeonTileKind.Pillar => true,
            DungeonTileKind.LockedDoor => !tile.IsOpen,
            DungeonTileKind.CrackedWall => !tile.IsOpen,
            DungeonTileKind.SecretWall => !tile.IsOpen,
            _ => false,
        };
    }

    /// <summary>
    /// Marks all unrendered exterior rock tiles connected to the outer map border AND
    /// the level boundary <see cref="DungeonTileKind.Wall"/> shell bordering them as
    /// <see cref="DungeonTile.IsOuterPerimeter"/> so wall-phasing items (Blink Stone)
    /// can pass through interior walls between rooms without escaping the level boundary.
    /// </summary>
    private void MarkExteriorBoundaryWalls()
    {
        int total = Width * Height;
        var exteriorVoid = new bool[total];
        var queue = new Queue<int>(Width * 2 + Height * 2);

        for (int gz = 0; gz < Height; gz++)
        {
            int rowOffset = gz * Width;
            bool zBorder = gz == 0 || gz == Height - 1;
            for (int gx = 0; gx < Width; gx++)
            {
                if (!zBorder && gx != 0 && gx != Width - 1)
                {
                    continue;
                }

                int idx = rowOffset + gx;
                _tiles[idx].IsOuterPerimeter = true;

                if (IsFullyEnclosedWallTile(gx, gz))
                {
                    exteriorVoid[idx] = true;
                    queue.Enqueue(idx);
                }
            }
        }

        ReadOnlySpan<int> cardDx = [-1, 1, 0, 0];
        ReadOnlySpan<int> cardDz = [0, 0, -1, 1];

        while (queue.Count > 0)
        {
            int curr = queue.Dequeue();
            int cx = curr % Width;
            int cz = curr / Width;

            for (int d = 0; d < 4; d++)
            {
                int nx = cx + cardDx[d];
                int nz = cz + cardDz[d];
                if (!InBounds(nx, nz))
                {
                    continue;
                }

                int nIdx = nz * Width + nx;
                if (exteriorVoid[nIdx])
                {
                    continue;
                }

                if (IsFullyEnclosedWallTile(nx, nz))
                {
                    exteriorVoid[nIdx] = true;
                    queue.Enqueue(nIdx);
                }
            }
        }

        for (int gz = 0; gz < Height; gz++)
        {
            int rowOffset = gz * Width;
            for (int gx = 0; gx < Width; gx++)
            {
                int idx = rowOffset + gx;
                if (exteriorVoid[idx])
                {
                    _tiles[idx].IsOuterPerimeter = true;
                    continue;
                }

                if (_tiles[idx].Kind != DungeonTileKind.Wall || _tiles[idx].IsOuterPerimeter)
                {
                    continue;
                }

                bool touchesExterior = false;
                for (int dz = -1; dz <= 1 && !touchesExterior; dz++)
                {
                    int nz = gz + dz;
                    if ((uint)nz >= (uint)Height)
                    {
                        continue;
                    }

                    int nRow = nz * Width;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0)
                        {
                            continue;
                        }

                        int nx = gx + dx;
                        if ((uint)nx < (uint)Width && exteriorVoid[nRow + nx])
                        {
                            touchesExterior = true;
                            break;
                        }
                    }
                }

                if (touchesExterior)
                {
                    _tiles[idx].IsOuterPerimeter = true;
                }
            }
        }
    }

    private bool IsFullyEnclosedWallTile(int gx, int gz)
    {
        DungeonTileKind selfKind = _tiles[gz * Width + gx].Kind;
        if (selfKind != DungeonTileKind.Wall && selfKind != DungeonTileKind.Void)
        {
            return false;
        }

        for (int dz = -1; dz <= 1; dz++)
        {
            int nz = gz + dz;
            if ((uint)nz >= (uint)Height)
            {
                continue;
            }

            int nRow = nz * Width;
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0)
                {
                    continue;
                }

                int nx = gx + dx;
                if ((uint)nx >= (uint)Width)
                {
                    continue;
                }

                DungeonTileKind nk = _tiles[nRow + nx].Kind;
                if (nk != DungeonTileKind.Wall && nk != DungeonTileKind.Void)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static Vector2 PushCircleOutOfTile(
        Vector2 pos,
        float radius,
        float minX,
        float maxX,
        float minZ,
        float maxZ,
        float dx,
        float dz,
        float distSq)
    {
        if (distSq > 1e-8f)
        {
            float dist = MathF.Sqrt(distSq);
            float push = radius - dist;
            return new Vector2(pos.X + (dx / dist) * push, pos.Y + (dz / dist) * push);
        }

        // Circle center is inside the tile AABB; push out through the nearest face.
        float distLeft = pos.X - minX;
        float distRight = maxX - pos.X;
        float distTop = pos.Y - minZ;
        float distBottom = maxZ - pos.Y;

        float minPen = distLeft;
        int side = 0;
        if (distRight < minPen)
        {
            minPen = distRight;
            side = 1;
        }

        if (distTop < minPen)
        {
            minPen = distTop;
            side = 2;
        }

        if (distBottom < minPen)
        {
            side = 3;
        }

        return side switch
        {
            0 => new Vector2(minX - radius, pos.Y),
            1 => new Vector2(maxX + radius, pos.Y),
            2 => new Vector2(pos.X, minZ - radius),
            _ => new Vector2(pos.X, maxZ + radius),
        };
    }

    private Vector2 ClampToPlayableBounds(Vector2 pos, float radius)
    {
        float minX = PlayableBounds.Position.X + radius;
        float maxX = PlayableBounds.End.X - radius;
        float minZ = PlayableBounds.Position.Y + radius;
        float maxZ = PlayableBounds.End.Y - radius;

        float clampedX = minX > maxX
            ? PlayableBounds.Position.X + PlayableBounds.Size.X * 0.5f
            : Math.Clamp(pos.X, minX, maxX);
        float clampedZ = minZ > maxZ
            ? PlayableBounds.Position.Y + PlayableBounds.Size.Y * 0.5f
            : Math.Clamp(pos.Y, minZ, maxZ);

        return new Vector2(clampedX, clampedZ);
    }

    private static Vector2 SanitizePosition(Vector2 pos)
    {
        float x = float.IsFinite(pos.X) ? pos.X : 0.0f;
        float z = float.IsFinite(pos.Y) ? pos.Y : 0.0f;
        return new Vector2(x, z);
    }
}
