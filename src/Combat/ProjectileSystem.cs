using System;
using System.Collections.Generic;
using ArcaneGuantlet.Levels;
using Godot;

namespace ArcaneGuantlet.Combat;

/// <summary>
/// Distinct projectile archetypes for playable heroes, turrets, and enemies.
/// </summary>
public enum ProjectileKind : byte
{
    TuskSpear = 0,
    StoneShard = 1,
    Fireball = 2,
    PoisonedDagger = 3,
    ImpTurretBolt = 4,
    EnemyFireball = 5,
    GoblinBomb = 6,
    EnemyHexBolt = 7,
    DragonBreath = 8,
    ImpFelBolt = 9,
    StarlightBolt = 10,
}

/// <summary>
/// Identifies the faction/source that fired a projectile.
/// </summary>
public enum ProjectileOwnerKind : byte
{
    Hero = 0,
    Enemy = 1,
    ImpTurret = 2,
}

/// <summary>
/// Reason a projectile terminated on a simulation tick.
/// </summary>
public enum ProjectileImpactReason : byte
{
    None = 0,
    Wall = 1,
    Expired = 2,
    TargetHit = 3,
    GroundImpact = 4,
}

/// <summary>
/// Discrete deterministic projectile lifecycle event emitted during a tick.
/// </summary>
public enum ProjectileEventKind : byte
{
    Spawned = 0,
    Impacted = 1,
}

/// <summary>
/// Lightweight value-type event emitted by <see cref="ProjectileSystem"/> for presentation VFX/audio.
/// </summary>
public readonly record struct ProjectileEvent(
    ProjectileEventKind EventKind,
    uint ProjectileId,
    ProjectileKind Kind,
    ProjectileOwnerKind OwnerKind,
    int OwnerSlot,
    Vector2 Position,
    Vector2 Direction,
    ProjectileImpactReason ImpactReason,
    int TargetSlot);

/// <summary>
/// Lightweight value-type record of a projectile hitting a breakable or secret dungeon tile.
/// </summary>
public readonly record struct ProjectileTileHit(
    Vector2I Tile,
    DungeonTileKind TileKind,
    int Damage,
    int OwnerSlot,
    Vector2 HitPos);

/// <summary>
/// Parameter block for spawning a deterministic projectile.
/// </summary>
public readonly record struct ProjectileSpawnRequest(
    ProjectileKind Kind,
    ProjectileOwnerKind OwnerKind,
    int OwnerSlot,
    Vector2 Origin,
    Vector2 Direction,
    float Speed,
    float Radius,
    int Damage,
    float Lifetime,
    bool AppliesVenom = false,
    bool IsLobbed = false,
    float InitialHeight = 0.0f,
    float InitialVerticalVelocity = 0.0f,
    float Gravity = 0.0f,
    int RemainingBounces = 0,
    bool PiercesEnemies = false,
    float SplashRadius = 0.0f,
    float SplashDamageFraction = 0.0f,
    float AllyResourceTransferAmount = 0.0f);

/// <summary>
/// Deterministic simulation state for a single active projectile.
/// Pure C# data container with zero Godot scene-tree dependencies.
/// </summary>
public sealed class SimProjectile
{
    public uint Id { get; internal set; }
    public Vector2 PrevPosition { get; internal set; }
    public Vector2 Position { get; internal set; }
    public Vector2 Velocity { get; internal set; }
    public float Radius { get; internal set; }
    public int Damage { get; internal set; }
    public float RemainingLifetime { get; internal set; }
    public int OwnerSlot { get; internal set; }
    public ProjectileOwnerKind OwnerKind { get; internal set; }
    public ProjectileKind Kind { get; internal set; }
    public bool IsActive { get; internal set; }
    public bool AppliesVenom { get; internal set; }

    // Optional lob/arc fields for bombs and arcing attacks (Phase 3.3+).
    public bool IsLobbed { get; internal set; }
    public float PrevHeight { get; internal set; }
    public float Height { get; internal set; }
    public float VerticalVelocity { get; internal set; }
    public float Gravity { get; internal set; }

    // Amulet modifiers (Mirror Rune bounces, Inferno Sigil enemy piercing).
    public int RemainingBounces { get; internal set; }
    public bool PiercesEnemies { get; internal set; }

    // Area-of-effect splash parameters (e.g. Malachar's Fireball).
    public float SplashRadius { get; internal set; }
    public float SplashDamageFraction { get; internal set; }
    public float AllyResourceTransferAmount { get; internal set; }
    private HashSet<uint>? _hitEnemyIds;

    public bool HasHitEnemy(uint enemyId)
    {
        return _hitEnemyIds != null && _hitEnemyIds.Contains(enemyId);
    }

    internal bool TryRegisterEnemyHit(uint enemyId)
    {
        _hitEnemyIds ??= new HashSet<uint>(4);
        return _hitEnemyIds.Add(enemyId);
    }

    internal void ClearHitEnemies()
    {
        _hitEnemyIds?.Clear();
    }

    internal SimProjectile(uint id)
    {
        Id = id;
    }
}

/// <summary>
/// Pure C# deterministic projectile simulation system.
/// Contains no Godot Node inheritance and no non-deterministic RNG calls.
/// </summary>
public sealed class ProjectileSystem
{
    private const float DirectionEpsilonSq = 0.000001f;

    private readonly List<SimProjectile> _projectiles = new(64);
    private readonly Stack<SimProjectile> _projectilePool = new(64);
    private readonly List<ProjectileEvent> _tickEvents = new(32);
    private readonly List<ProjectileTileHit> _tickTileHits = new(16);
    private uint _nextId = 1;

    public IReadOnlyList<SimProjectile> Projectiles => _projectiles;
    public IReadOnlyList<ProjectileEvent> Events => _tickEvents;
    public IReadOnlyList<ProjectileTileHit> TickTileHits => _tickTileHits;

    /// <summary>
    /// Clears per-tick events. Call once at the start of each simulation tick before spawning/stepping.
    /// </summary>
    public void ClearTickEvents()
    {
        _tickEvents.Clear();
        _tickTileHits.Clear();
    }

    /// <summary>
    /// Removes all projectiles and resets per-tick events.
    /// </summary>
    public void ClearAll()
    {
        _projectiles.Clear();
        _tickEvents.Clear();
        _tickTileHits.Clear();
    }

    internal void ApplyClientSnapshot(IReadOnlyList<ArcaneGuantlet.Net.ProjectileSnapshot> snapshots)
    {
        int count = snapshots.Count;
        for (int i = 0; i < count; i++)
        {
            ArcaneGuantlet.Net.ProjectileSnapshot s = snapshots[i];

            SimProjectile proj;
            if (i < _projectiles.Count)
            {
                proj = _projectiles[i];
                proj.Id = s.Id;
            }
            else
            {
                proj = new SimProjectile(s.Id);
                _projectiles.Add(proj);
            }

            proj.Kind = s.Kind;
            proj.OwnerKind = s.OwnerKind;
            proj.OwnerSlot = s.OwnerSlot;
            proj.Position = s.Position;
            proj.PrevPosition = s.Position;
            proj.Velocity = s.Velocity;
            proj.Height = s.Height;
            proj.PrevHeight = s.Height;
            proj.IsLobbed = s.IsLobbed;
            proj.IsActive = true;
        }

        if (_projectiles.Count > count)
        {
            _projectiles.RemoveRange(count, _projectiles.Count - count);
        }
    }

    /// <summary>
    /// Spawns a new deterministic projectile and records a <see cref="ProjectileEventKind.Spawned"/> event.
    /// </summary>
    public SimProjectile Spawn(in ProjectileSpawnRequest request)
    {
        Vector2 origin = SanitizeVector(request.Origin);
        Vector2 dir = NormalizeSafe(request.Direction);
        float speed = float.IsFinite(request.Speed) ? MathF.Max(0.0f, request.Speed) : 0.0f;
        float radius = float.IsFinite(request.Radius) ? MathF.Max(0.05f, request.Radius) : 0.2f;
        float lifetime = float.IsFinite(request.Lifetime) ? MathF.Max(0.01f, request.Lifetime) : 1.0f;
        float initialHeight = float.IsFinite(request.InitialHeight) ? MathF.Max(0.0f, request.InitialHeight) : 0.0f;
        float verticalVel = float.IsFinite(request.InitialVerticalVelocity) ? request.InitialVerticalVelocity : 0.0f;
        float gravity = float.IsFinite(request.Gravity) ? MathF.Max(0.0f, request.Gravity) : 0.0f;
        float splashRadius = float.IsFinite(request.SplashRadius) ? MathF.Max(0.0f, request.SplashRadius) : 0.0f;
        float splashFraction = float.IsFinite(request.SplashDamageFraction)
            ? Math.Clamp(request.SplashDamageFraction, 0.0f, 1.0f)
            : 0.0f;

        SimProjectile projectile;
        if (_projectilePool.Count > 0)
        {
            projectile = _projectilePool.Pop();
            projectile.Id = _nextId++;
            projectile.ClearHitEnemies();
        }
        else
        {
            projectile = new SimProjectile(_nextId++);
        }

        projectile.PrevPosition = origin;
        projectile.Position = origin;
        projectile.Velocity = dir * speed;
        projectile.Radius = radius;
        projectile.Damage = Math.Max(0, request.Damage);
        projectile.RemainingLifetime = lifetime;
        projectile.OwnerSlot = request.OwnerSlot;
        projectile.OwnerKind = request.OwnerKind;
        projectile.Kind = request.Kind;
        projectile.IsActive = true;
        projectile.AppliesVenom = request.AppliesVenom;
        projectile.IsLobbed = request.IsLobbed;
        projectile.PrevHeight = initialHeight;
        projectile.Height = initialHeight;
        projectile.VerticalVelocity = verticalVel;
        projectile.Gravity = gravity;
        projectile.RemainingBounces = Math.Max(0, request.RemainingBounces);
        projectile.PiercesEnemies = request.PiercesEnemies;
        projectile.SplashRadius = splashRadius;
        projectile.SplashDamageFraction = splashFraction;
        projectile.AllyResourceTransferAmount = float.IsFinite(request.AllyResourceTransferAmount)
            ? MathF.Max(0.0f, request.AllyResourceTransferAmount)
            : 0.0f;

        _projectiles.Add(projectile);
        _tickEvents.Add(new ProjectileEvent(
            ProjectileEventKind.Spawned,
            projectile.Id,
            projectile.Kind,
            projectile.OwnerKind,
            projectile.OwnerSlot,
            projectile.Position,
            dir,
            ProjectileImpactReason.None,
            TargetSlot: -1));

        return projectile;
    }

    /// <summary>
    /// Marks a projectile inactive and emits an <see cref="ProjectileEventKind.Impacted"/> event.
    /// </summary>
    public void Deactivate(SimProjectile projectile, ProjectileImpactReason reason, int targetSlot = -1)
    {
        if (!projectile.IsActive)
        {
            return;
        }

        projectile.IsActive = false;
        Vector2 dir = NormalizeSafe(projectile.Velocity);
        _tickEvents.Add(new ProjectileEvent(
            ProjectileEventKind.Impacted,
            projectile.Id,
            projectile.Kind,
            projectile.OwnerKind,
            projectile.OwnerSlot,
            projectile.Position,
            dir,
            reason,
            targetSlot));
    }

    /// <summary>
    /// Advances all active projectiles by one fixed timestep and resolves dungeon interior
    /// and playable-bounds wall impacts (including Mirror Rune ricochet bounces).
    /// </summary>
    public void Step(float fixedDelta, Rect2 playableBounds, DungeonMap? dungeonMap = null)
    {
        _tickTileHits.Clear();
        Rect2 bounds = playableBounds.Abs();
        float dt = float.IsFinite(fixedDelta) ? MathF.Max(0.0f, fixedDelta) : 0.0f;

        for (int i = 0; i < _projectiles.Count; i++)
        {
            SimProjectile proj = _projectiles[i];
            if (!proj.IsActive)
            {
                continue;
            }

            proj.PrevPosition = proj.Position;
            proj.PrevHeight = proj.Height;

            proj.Position += proj.Velocity * dt;
            proj.RemainingLifetime -= dt;

            if (dungeonMap != null
                && dungeonMap.TrySweepProjectileCollision(
                    proj.PrevPosition,
                    proj.Position,
                    proj.Radius,
                    out Vector2 hitPos,
                    out Vector2 hitNormal,
                    out Vector2I hitTile,
                    out DungeonTileKind hitKind))
            {
                if ((proj.OwnerKind is ProjectileOwnerKind.Hero or ProjectileOwnerKind.ImpTurret)
                    && hitKind is DungeonTileKind.CrackedWall or DungeonTileKind.SecretWall)
                {
                    _tickTileHits.Add(new ProjectileTileHit(
                        hitTile,
                        hitKind,
                        proj.Damage,
                        proj.OwnerSlot,
                        hitPos));
                }

                if (!proj.IsLobbed && proj.RemainingBounces > 0)
                {
                    float dot = proj.Velocity.Dot(hitNormal);
                    if (dot < 0.0f)
                    {
                        proj.Velocity -= 2.0f * dot * hitNormal;
                    }

                    proj.Position = hitPos + hitNormal * 0.02f;
                    proj.RemainingBounces--;
                }
                else
                {
                    proj.Position = hitPos;
                    Deactivate(proj, ProjectileImpactReason.Wall);
                    continue;
                }
            }

            if (proj.IsLobbed)
            {
                proj.VerticalVelocity -= proj.Gravity * dt;
                proj.Height += proj.VerticalVelocity * dt;
                if (proj.Height <= 0.0f)
                {
                    proj.Height = 0.0f;
                    proj.Position = ClampToBounds(proj.Position, bounds, proj.Radius);
                    Deactivate(proj, ProjectileImpactReason.GroundImpact);
                    continue;
                }
            }

            if (HitsOuterBounds(proj.Position, bounds, proj.Radius))
            {
                if (!proj.IsLobbed && proj.RemainingBounces > 0)
                {
                    float minX = bounds.Position.X + proj.Radius;
                    float maxX = bounds.End.X - proj.Radius;
                    float minZ = bounds.Position.Y + proj.Radius;
                    float maxZ = bounds.End.Y - proj.Radius;

                    bool hitX = proj.Position.X < minX || proj.Position.X > maxX;
                    bool hitZ = proj.Position.Y < minZ || proj.Position.Y > maxZ;
                    float vx = hitX ? -proj.Velocity.X : proj.Velocity.X;
                    float vz = hitZ ? -proj.Velocity.Y : proj.Velocity.Y;

                    proj.Velocity = new Vector2(vx, vz);
                    proj.Position = ClampToBounds(proj.Position, bounds, proj.Radius);
                    proj.RemainingBounces--;
                }
                else
                {
                    proj.Position = ClampToBounds(proj.Position, bounds, proj.Radius);
                    Deactivate(proj, ProjectileImpactReason.Wall);
                    continue;
                }
            }

            if (proj.RemainingLifetime <= 0.0f)
            {
                Deactivate(proj, ProjectileImpactReason.Expired);
            }
        }
    }

    /// <summary>
    /// Compacts inactive projectiles out of the active list while preserving deterministic order.
    /// </summary>
    public void PruneInactive()
    {
        int writeIndex = 0;
        for (int readIndex = 0; readIndex < _projectiles.Count; readIndex++)
        {
            SimProjectile proj = _projectiles[readIndex];
            if (proj.IsActive)
            {
                _projectiles[writeIndex++] = proj;
            }
            else if (_projectilePool.Count < 128)
            {
                proj.ClearHitEnemies();
                _projectilePool.Push(proj);
            }
        }

        if (writeIndex < _projectiles.Count)
        {
            _projectiles.RemoveRange(writeIndex, _projectiles.Count - writeIndex);
        }
    }

    private static bool HitsOuterBounds(Vector2 pos, Rect2 bounds, float radius)
    {
        float minX = bounds.Position.X + radius;
        float maxX = bounds.End.X - radius;
        float minZ = bounds.Position.Y + radius;
        float maxZ = bounds.End.Y - radius;

        return pos.X < minX || pos.X > maxX || pos.Y < minZ || pos.Y > maxZ;
    }

    private static Vector2 ClampToBounds(Vector2 pos, Rect2 bounds, float radius)
    {
        float minX = bounds.Position.X + radius;
        float maxX = bounds.End.X - radius;
        float clampedX = minX > maxX
            ? bounds.Position.X + bounds.Size.X * 0.5f
            : Math.Clamp(pos.X, minX, maxX);

        float minZ = bounds.Position.Y + radius;
        float maxZ = bounds.End.Y - radius;
        float clampedZ = minZ > maxZ
            ? bounds.Position.Y + bounds.Size.Y * 0.5f
            : Math.Clamp(pos.Y, minZ, maxZ);

        return new Vector2(clampedX, clampedZ);
    }

    private static Vector2 SanitizeVector(Vector2 value)
    {
        float x = float.IsFinite(value.X) ? value.X : 0.0f;
        float y = float.IsFinite(value.Y) ? value.Y : 0.0f;
        return new Vector2(x, y);
    }

    private static Vector2 NormalizeSafe(Vector2 value)
    {
        Vector2 safe = SanitizeVector(value);
        float lenSq = safe.LengthSquared();
        if (lenSq <= DirectionEpsilonSq)
        {
            return Vector2.Right;
        }

        return safe / MathF.Sqrt(lenSq);
    }
}
