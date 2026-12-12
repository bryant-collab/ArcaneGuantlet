using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using ArcaneGuantlet.Levels;
using Godot;

namespace ArcaneGuantlet.Audio;

/// <summary>
/// Looping dark-fantasy retro music tracks managed by <see cref="AudioManager"/>.
/// </summary>
public enum MusicTrack
{
    None = 0,
    Title = 1,
    /// <summary>The Sunken Keep biome theme (default dungeon theme).</summary>
    Dungeon = 2,
    Boss = 3,
    TreasureRoom = 4,
    BlightedCisterns = 5,
    ObsidianFoundry = 6,
    AstralSanctum = 7,
    AshenOssuary = 8,
}

/// <summary>
/// Synthesized retro dark-fantasy sound effects managed by <see cref="AudioManager"/>.
/// </summary>
public enum SfxId
{
    SpearThrow = 0,
    ClubSmash = 1,
    StoneShard = 2,
    ImpFire = 3,
    DaggerThrow = 4,
    MeleeSwing = 5,
    DoorUnlock = 6,
    GoldPickup = 7,
    FoodEat = 8,
    FoodShotSting = 9,
    LowHpChime = 10,
    ReaperSting = 11,
    PotionBlast = 12,
    GeneratorCrack = 13,
    GeneratorBreak = 14,
    Revive = 15,
    HeroHurt = 16,
    HeroDeath = 17,
    EnemyDie = 18,
    FloorExit = 19,
    UiClick = 20,
    UiConfirm = 21,
    BombExplode = 22,
}

/// <summary>
/// Central audio controller for Arcane Gauntlet.
/// Handles looping music with smooth crossfades, a pooled SFX mixer with per-effect rate limiting,
/// simulation event hooks, and runtime WAV loading fallback when Godot has not imported .wav assets yet.
/// </summary>
public partial class AudioManager : Node
{
    public const int DefaultSfxPoolSize = 16;
    public const float DefaultCrossfadeDuration = 0.65f;
    public const int LowHpWarningThreshold = 200;
    public const int CriticalHpWarningThreshold = 100;
    public const double LowHpChimeIntervalSeconds = 2.6;
    public const double CriticalHpChimeIntervalSeconds = 1.4;

    private const float MuteVolumeDb = -80.0f;
    private const float BaseMusicGainDb = -7.0f;
    private const float BaseSfxGainDb = -3.0f;
    private const float MinAudibleLinear = 0.0001f;

    private static readonly Dictionary<MusicTrack, string> MusicPaths = new()
    {
        [MusicTrack.Title] = "res://assets/audio/music/title_theme.wav",
        [MusicTrack.Dungeon] = "res://assets/audio/music/dungeon_theme.wav",
        [MusicTrack.BlightedCisterns] = "res://assets/audio/music/blighted_cisterns_theme.wav",
        [MusicTrack.ObsidianFoundry] = "res://assets/audio/music/obsidian_foundry_theme.wav",
        [MusicTrack.AstralSanctum] = "res://assets/audio/music/astral_sanctum_theme.wav",
        [MusicTrack.AshenOssuary] = "res://assets/audio/music/ashen_ossuary_theme.wav",
        [MusicTrack.Boss] = "res://assets/audio/music/boss_theme.wav",
        [MusicTrack.TreasureRoom] = "res://assets/audio/music/treasure_room.wav",
    };

    private static readonly Dictionary<SfxId, string> SfxPaths = new()
    {
        [SfxId.SpearThrow] = "res://assets/audio/sfx/spear_throw.wav",
        [SfxId.ClubSmash] = "res://assets/audio/sfx/club_smash.wav",
        [SfxId.StoneShard] = "res://assets/audio/sfx/stone_shard.wav",
        [SfxId.ImpFire] = "res://assets/audio/sfx/imp_fire.wav",
        [SfxId.DaggerThrow] = "res://assets/audio/sfx/dagger_throw.wav",
        [SfxId.MeleeSwing] = "res://assets/audio/sfx/melee_swing.wav",
        [SfxId.DoorUnlock] = "res://assets/audio/sfx/door_unlock.wav",
        [SfxId.GoldPickup] = "res://assets/audio/sfx/gold_pickup.wav",
        [SfxId.FoodEat] = "res://assets/audio/sfx/food_eat.wav",
        [SfxId.FoodShotSting] = "res://assets/audio/sfx/food_shot_sting.wav",
        [SfxId.LowHpChime] = "res://assets/audio/sfx/low_hp_chime.wav",
        [SfxId.ReaperSting] = "res://assets/audio/sfx/reaper_sting.wav",
        [SfxId.PotionBlast] = "res://assets/audio/sfx/potion_blast.wav",
        [SfxId.GeneratorCrack] = "res://assets/audio/sfx/generator_crack.wav",
        [SfxId.GeneratorBreak] = "res://assets/audio/sfx/generator_break.wav",
        [SfxId.Revive] = "res://assets/audio/sfx/revive.wav",
        [SfxId.HeroHurt] = "res://assets/audio/sfx/hero_hurt.wav",
        [SfxId.HeroDeath] = "res://assets/audio/sfx/hero_death.wav",
        [SfxId.EnemyDie] = "res://assets/audio/sfx/enemy_die.wav",
        [SfxId.FloorExit] = "res://assets/audio/sfx/floor_exit.wav",
        [SfxId.UiClick] = "res://assets/audio/sfx/ui_click.wav",
        [SfxId.UiConfirm] = "res://assets/audio/sfx/ui_confirm.wav",
        [SfxId.BombExplode] = "res://assets/audio/sfx/bomb_explode.wav",
    };

    /// <summary>
    /// Minimum seconds between consecutive triggers of the same SFX to prevent clipping in horde combat.
    /// </summary>
    private static readonly Dictionary<SfxId, double> SfxCooldowns = new()
    {
        [SfxId.SpearThrow] = 0.06,
        [SfxId.ClubSmash] = 0.08,
        [SfxId.StoneShard] = 0.06,
        [SfxId.ImpFire] = 0.07,
        [SfxId.DaggerThrow] = 0.05,
        [SfxId.MeleeSwing] = 0.07,
        [SfxId.DoorUnlock] = 0.12,
        [SfxId.GoldPickup] = 0.05,
        [SfxId.FoodEat] = 0.10,
        [SfxId.FoodShotSting] = 0.25,
        [SfxId.LowHpChime] = 0.80,
        [SfxId.ReaperSting] = 1.50,
        [SfxId.PotionBlast] = 0.15,
        [SfxId.GeneratorCrack] = 0.08,
        [SfxId.GeneratorBreak] = 0.12,
        [SfxId.Revive] = 0.20,
        [SfxId.HeroHurt] = 0.14,
        [SfxId.HeroDeath] = 0.30,
        [SfxId.EnemyDie] = 0.055,
        [SfxId.FloorExit] = 0.25,
        [SfxId.UiClick] = 0.03,
        [SfxId.UiConfirm] = 0.06,
        [SfxId.BombExplode] = 0.08,
    };

    private readonly Dictionary<MusicTrack, AudioStream> _musicStreams = new();
    private readonly Dictionary<SfxId, AudioStream> _sfxStreams = new();
    private readonly Dictionary<SfxId, double> _lastSfxPlayTime = new();
    private readonly HashSet<string> _warnedPaths = new();
    private readonly HashSet<uint> _knownReaperIds = new();

    private AudioStreamPlayer[] _sfxPool = Array.Empty<AudioStreamPlayer>();
    private float[] _sfxPoolBaseDb = Array.Empty<float>();
    private int _sfxNextIndex;

    private AudioStreamPlayer? _activeMusicPlayer;
    private AudioStreamPlayer? _fadingMusicPlayer;
    private float _crossfadeElapsed;
    private float _crossfadeDuration = DefaultCrossfadeDuration;
    private bool _isCrossfading;

    private bool _isInitialized;
    private double _clockSeconds;
    private double _lowHpChimeTimer;
    private int _lastObservedFloor = -1;
    private bool _lastObservedTreasureRoom;

    public float MasterVolume { get; private set; } = 1.0f;
    public float MusicVolume { get; private set; } = 0.75f;
    public float SfxVolume { get; private set; } = 0.90f;
    public bool IsMuted { get; private set; }
    public MusicTrack CurrentMusicTrack { get; private set; } = MusicTrack.None;

    public override void _Ready()
    {
        EnsureInitialized();

        // If PlayMusic was requested before entering the scene tree, start it now.
        if (CurrentMusicTrack != MusicTrack.None &&
            (_activeMusicPlayer == null || !_activeMusicPlayer.Playing))
        {
            MusicTrack pending = CurrentMusicTrack;
            CurrentMusicTrack = MusicTrack.None;
            PlayMusic(pending);
        }
    }

    public override void _Process(double delta)
    {
        _clockSeconds += delta;

        if (!_isInitialized || !_isCrossfading)
        {
            return;
        }

        _crossfadeElapsed += (float)delta;
        float t = _crossfadeDuration > 0.001f
            ? Math.Clamp(_crossfadeElapsed / _crossfadeDuration, 0.0f, 1.0f)
            : 1.0f;

        ApplyMusicVolumes(t);

        if (t >= 1.0f)
        {
            _isCrossfading = false;
            if (_fadingMusicPlayer != null && _fadingMusicPlayer.Playing)
            {
                _fadingMusicPlayer.Stop();
            }
        }
    }

    /// <summary>
    /// Starts or crossfades to the requested looping music track.
    /// Passing <see cref="MusicTrack.None"/> fades out and stops music playback.
    /// </summary>
    public void PlayMusic(MusicTrack track)
    {
        if (track == CurrentMusicTrack && _activeMusicPlayer != null && _activeMusicPlayer.Playing)
        {
            return;
        }

        CurrentMusicTrack = track;

        if (!IsInsideTree())
        {
            return;
        }

        EnsureInitialized();

        if (track == MusicTrack.None)
        {
            if (_activeMusicPlayer != null && _activeMusicPlayer.Playing)
            {
                (_fadingMusicPlayer, _activeMusicPlayer) = (_activeMusicPlayer, _fadingMusicPlayer);
                if (_activeMusicPlayer != null)
                {
                    _activeMusicPlayer.Stop();
                    _activeMusicPlayer.Stream = null;
                }

                _crossfadeElapsed = 0.0f;
                _crossfadeDuration = DefaultCrossfadeDuration;
                _isCrossfading = true;
                ApplyMusicVolumes(0.0f);
            }
            return;
        }

        if (!_musicStreams.TryGetValue(track, out AudioStream? stream))
        {
            return;
        }

        // Swap players so the previously playing track fades out smoothly while the new track fades in.
        bool hadPreviousTrack = _activeMusicPlayer != null && _activeMusicPlayer.Playing;
        (_fadingMusicPlayer, _activeMusicPlayer) = (_activeMusicPlayer, _fadingMusicPlayer);

        if (_activeMusicPlayer == null)
        {
            return;
        }

        _activeMusicPlayer.Stream = stream;
        _activeMusicPlayer.PitchScale = 1.0f;

        if (hadPreviousTrack)
        {
            _crossfadeElapsed = 0.0f;
            _crossfadeDuration = DefaultCrossfadeDuration;
            _isCrossfading = true;
            ApplyMusicVolumes(0.0f);
        }
        else
        {
            _isCrossfading = false;
            if (_fadingMusicPlayer != null && _fadingMusicPlayer.Playing)
            {
                _fadingMusicPlayer.Stop();
            }

            ApplyMusicVolumes(1.0f);
        }

        _activeMusicPlayer.Play();
    }

    /// <summary>
    /// Stops all music playback cleanly.
    /// </summary>
    public void StopMusic()
    {
        PlayMusic(MusicTrack.None);
    }

    /// <summary>
    /// Plays a pooled sound effect with per-SFX rate limiting, volume offset, and pitch scaling.
    /// </summary>
    public void PlaySfx(SfxId id, float volumeDb = 0.0f, float pitchScale = 1.0f)
    {
        if (!IsInsideTree() || IsMuted)
        {
            return;
        }

        EnsureInitialized();

        if (!_sfxStreams.TryGetValue(id, out AudioStream? stream))
        {
            return;
        }

        double cooldown = SfxCooldowns.TryGetValue(id, out double cd) ? cd : 0.05;
        if (_lastSfxPlayTime.TryGetValue(id, out double lastTime) &&
            (_clockSeconds - lastTime) < cooldown)
        {
            return;
        }

        _lastSfxPlayTime[id] = _clockSeconds;

        int slotIndex = AcquireSfxChannel();
        AudioStreamPlayer player = _sfxPool[slotIndex];
        _sfxPoolBaseDb[slotIndex] = volumeDb;

        player.Stream = stream;
        player.PitchScale = Math.Clamp(pitchScale, 0.5f, 2.0f);
        player.VolumeDb = ComputeSfxVolumeDb(volumeDb);
        player.Play();
    }

    public void SetMasterVolume(float linear)
    {
        MasterVolume = Math.Clamp(linear, 0.0f, 1.0f);
        RefreshActiveVolumes();
    }

    public void SetMusicVolume(float linear)
    {
        MusicVolume = Math.Clamp(linear, 0.0f, 1.0f);
        RefreshActiveVolumes();
    }

    public void SetSfxVolume(float linear)
    {
        SfxVolume = Math.Clamp(linear, 0.0f, 1.0f);
        RefreshActiveVolumes();
    }

    public void SetMuted(bool muted)
    {
        IsMuted = muted;
        RefreshActiveVolumes();
    }

    /// <summary>
    /// Maps a discrete deterministic <see cref="SimEvent"/> to the corresponding retro SFX.
    /// Safe to invoke for every event emitted by <see cref="GameSimulation.Step"/>.
    /// </summary>
    public void HandleSimEvent(in SimEvent simEvent)
    {
        switch (simEvent.Kind)
        {
            case SimEventKind.ProjectileSpawned:
                HandleProjectileSpawned(simEvent);
                break;

            case SimEventKind.ProjectileImpacted:
                if (simEvent.ProjectileKind == ProjectileKind.Fireball
                    && (simEvent.ImpactReason == ProjectileImpactReason.Wall
                        || simEvent.ImpactReason == ProjectileImpactReason.TargetHit
                        || simEvent.ImpactReason == ProjectileImpactReason.GroundImpact))
                {
                    PlaySfx(SfxId.BombExplode, volumeDb: -6.0f, pitchScale: 1.32f);
                }
                break;

            case SimEventKind.HeroMeleeSwing:
                if (simEvent.HeroClass == HeroClass.Grokk)
                {
                    PlaySfx(SfxId.ClubSmash, volumeDb: -1.0f);
                }
                else
                {
                    PlaySfx(SfxId.MeleeSwing, volumeDb: -2.0f);
                }
                break;

            case SimEventKind.HeroDamaged:
                PlaySfx(SfxId.HeroHurt, volumeDb: 0.0f);
                break;

            case SimEventKind.HeroDefeated:
                PlaySfx(SfxId.HeroDeath, volumeDb: 1.0f);
                break;

            case SimEventKind.PotionTriggered:
                PlaySfx(SfxId.PotionBlast, volumeDb: 0.5f);
                break;

            case SimEventKind.SanctuaryBloomActivated:
                PlaySfx(SfxId.Revive, volumeDb: -1.0f, pitchScale: 1.15f);
                break;

            case SimEventKind.AllyResourceTransferred:
                PlaySfx(SfxId.GoldPickup, volumeDb: -6.5f, pitchScale: simEvent.Value == 0 ? 1.45f : 1.24f);
                break;

            case SimEventKind.BombExploded:
            case SimEventKind.HazardExploded:
                PlaySfx(SfxId.BombExplode, volumeDb: 0.5f);
                break;

            case SimEventKind.HazardTriggered:
                PlaySfx(
                    simEvent.Value == (int)ArcaneGuantlet.Levels.BiomeHazardKind.ArcaneRune
                        ? SfxId.LowHpChime
                        : SfxId.GeneratorCrack,
                    volumeDb: -2.5f,
                    pitchScale: simEvent.Value == (int)ArcaneGuantlet.Levels.BiomeHazardKind.SporeMushroom ? 1.25f : 1.0f);
                break;

            case SimEventKind.HazardDestroyed:
                PlaySfx(SfxId.GeneratorCrack, volumeDb: -3.5f, pitchScale: 1.15f);
                break;

            case SimEventKind.StoneFormHit:
            case SimEventKind.AegisWardBlocked:
                PlaySfx(SfxId.StoneShard, volumeDb: -4.0f, pitchScale: 0.85f);
                break;

            case SimEventKind.PickupCollected:
                HandlePickupCollected(simEvent);
                break;

            case SimEventKind.PickupDestroyed:
                HandlePickupDestroyed(simEvent);
                break;

            case SimEventKind.CursedChestTriggered:
                PlaySfx(SfxId.HeroHurt, volumeDb: -1.0f, pitchScale: 0.82f);
                break;

            case SimEventKind.DoorUnlocked:
            case SimEventKind.SecretWallRevealed:
                PlaySfx(SfxId.DoorUnlock, volumeDb: 0.0f);
                break;

            case SimEventKind.WallCracked:
            case SimEventKind.GeneratorDamaged:
            case SimEventKind.GeneratorTierDown:
                PlaySfx(SfxId.GeneratorCrack, volumeDb: -2.0f);
                break;

            case SimEventKind.WallBroken:
            case SimEventKind.GeneratorDestroyed:
                PlaySfx(SfxId.GeneratorBreak, volumeDb: 0.5f);
                break;

            case SimEventKind.EnemyKilled:
                PlaySfx(SfxId.EnemyDie, volumeDb: -3.0f);
                break;

            case SimEventKind.BossDefeated:
                PlaySfx(SfxId.GeneratorBreak, volumeDb: 1.5f, pitchScale: 0.78f);
                break;

            case SimEventKind.HeroRevived:
                PlaySfx(SfxId.Revive, volumeDb: 1.0f);
                break;

            case SimEventKind.HeroReachedExit:
                PlaySfx(SfxId.FloorExit, volumeDb: -2.0f, pitchScale: 1.18f);
                break;

            case SimEventKind.FloorTransitioned:
            case SimEventKind.ExitWarpTriggered:
            case SimEventKind.HeroTeleported:
            case SimEventKind.TreasureRoomEntered:
            case SimEventKind.TreasureRoomEnded:
                PlaySfx(SfxId.FloorExit, volumeDb: 0.0f);
                break;
        }
    }

    /// <summary>
    /// Resets per-match tracking state (known Reapers, low-HP chime timer, floor cache) when starting a new run.
    /// </summary>
    public void ResetSessionState()
    {
        _knownReaperIds.Clear();
        _lowHpChimeTimer = 0.0;
        _lastObservedFloor = -1;
        _lastObservedTreasureRoom = false;
    }

    /// <summary>
    /// Maps a <see cref="DungeonBiome"/> to its dedicated looping music track.
    /// </summary>
    public static MusicTrack GetMusicTrackForBiome(DungeonBiome biome)
    {
        return biome switch
        {
            DungeonBiome.SunkenKeep => MusicTrack.Dungeon,
            DungeonBiome.BlightedCisterns => MusicTrack.BlightedCisterns,
            DungeonBiome.ObsidianFoundry => MusicTrack.ObsidianFoundry,
            DungeonBiome.AstralSanctum => MusicTrack.AstralSanctum,
            DungeonBiome.AshenOssuary => MusicTrack.AshenOssuary,
            DungeonBiome.GildedVault => MusicTrack.TreasureRoom,
            _ => MusicTrack.Dungeon,
        };
    }

    /// <summary>
    /// Updates continuous simulation-driven audio cues each frame:
    /// - Automatic music selection across biome themes, Boss, and TreasureRoom tracks.
    /// - Periodic low-HP warning chime for the local player's hero.
    /// - Dramatic Reaper arrival sting when a new Reaper appears on the floor.
    /// </summary>
    public void UpdateFromSimulation(GameSimulation simulation, int localPlayerSlot, double delta)
    {
        if (simulation == null)
        {
            return;
        }

        // Reset floor-scoped tracking whenever the floor or treasure room changes.
        if (simulation.CurrentFloor != _lastObservedFloor ||
            simulation.IsInTreasureRoom != _lastObservedTreasureRoom)
        {
            _lastObservedFloor = simulation.CurrentFloor;
            _lastObservedTreasureRoom = simulation.IsInTreasureRoom;
            _knownReaperIds.Clear();
        }

        // Scan active enemies once for Boss presence and newly arrived Reapers.
        bool hasLivingBoss = false;
        bool newReaperArrived = false;
        IReadOnlyList<SimEnemyState> enemies = simulation.Enemies.Enemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            SimEnemyState enemy = enemies[i];
            if (!enemy.IsAlive)
            {
                continue;
            }

            if (enemy.Kind == EnemyKind.BoneDragon)
            {
                hasLivingBoss = true;
            }
            else if (enemy.Kind == EnemyKind.Reaper)
            {
                if (_knownReaperIds.Add(enemy.Id))
                {
                    newReaperArrived = true;
                }
            }
        }

        if (newReaperArrived)
        {
            PlaySfx(SfxId.ReaperSting, volumeDb: 1.0f);
        }

        // Switch music cleanly according to room / floor / biome state.
        MusicTrack desiredTrack;
        if (simulation.IsInTreasureRoom || (simulation.CurrentMap?.IsTreasureRoom ?? false))
        {
            desiredTrack = MusicTrack.TreasureRoom;
        }
        else if (hasLivingBoss || (simulation.CurrentMap?.IsBossFloor ?? false))
        {
            desiredTrack = MusicTrack.Boss;
        }
        else
        {
            DungeonBiome biome = simulation.CurrentMap?.Biome
                ?? BiomeTheme.GetBiomeForFloor(simulation.CurrentFloor, isTreasureRoom: false);
            desiredTrack = GetMusicTrackForBiome(biome);
        }

        if (CurrentMusicTrack != desiredTrack)
        {
            PlayMusic(desiredTrack);
        }

        // Local hero low-HP periodic warning chime.
        UpdateLowHpWarning(simulation, localPlayerSlot, delta);
    }

    private void UpdateLowHpWarning(GameSimulation simulation, int localPlayerSlot, double delta)
    {
        if (localPlayerSlot < 0 || localPlayerSlot >= simulation.Heroes.Count)
        {
            _lowHpChimeTimer = 0.0;
            return;
        }

        SimHeroState hero = simulation.Heroes[localPlayerSlot];
        if (!hero.IsInPlay || hero.Health <= 0 || hero.Health > LowHpWarningThreshold)
        {
            _lowHpChimeTimer = 0.0;
            return;
        }

        _lowHpChimeTimer -= delta;
        if (_lowHpChimeTimer <= 0.0)
        {
            bool isCritical = hero.Health <= CriticalHpWarningThreshold;
            PlaySfx(SfxId.LowHpChime, volumeDb: isCritical ? 0.5f : -1.5f, pitchScale: isCritical ? 1.08f : 1.0f);
            _lowHpChimeTimer = isCritical ? CriticalHpChimeIntervalSeconds : LowHpChimeIntervalSeconds;
        }
    }

    private void HandleProjectileSpawned(in SimEvent simEvent)
    {
        switch (simEvent.ProjectileKind)
        {
            case ProjectileKind.TuskSpear:
                PlaySfx(SfxId.SpearThrow, volumeDb: -2.0f);
                break;
            case ProjectileKind.StoneShard:
                PlaySfx(SfxId.StoneShard, volumeDb: -2.0f);
                break;
            case ProjectileKind.Fireball:
                PlaySfx(SfxId.ImpFire, volumeDb: -1.5f, pitchScale: 0.90f);
                break;
            case ProjectileKind.PoisonedDagger:
                PlaySfx(SfxId.DaggerThrow, volumeDb: -2.5f);
                break;
            case ProjectileKind.ImpTurretBolt:
                PlaySfx(SfxId.ImpFire, volumeDb: -5.5f, pitchScale: 1.18f);
                break;
            case ProjectileKind.ImpFelBolt:
                PlaySfx(SfxId.ImpFire, volumeDb: -8.5f, pitchScale: 1.38f);
                break;
            case ProjectileKind.EnemyFireball:
                PlaySfx(SfxId.ImpFire, volumeDb: -4.5f, pitchScale: 0.85f);
                break;
            case ProjectileKind.DragonBreath:
                PlaySfx(SfxId.ImpFire, volumeDb: -1.5f, pitchScale: 0.68f);
                break;
            case ProjectileKind.GoblinBomb:
                PlaySfx(SfxId.SpearThrow, volumeDb: -4.0f, pitchScale: 0.82f);
                break;
            case ProjectileKind.EnemyHexBolt:
                PlaySfx(SfxId.ImpFire, volumeDb: -5.0f, pitchScale: 1.25f);
                break;
            case ProjectileKind.StarlightBolt:
                PlaySfx(SfxId.DaggerThrow, volumeDb: -3.5f, pitchScale: 1.48f);
                break;
        }
    }

    private void HandlePickupCollected(in SimEvent simEvent)
    {
        FloorPickupKind kind = (FloorPickupKind)simEvent.SourceSlot;
        switch (kind)
        {
            case FloorPickupKind.RoastHaunch:
            case FloorPickupKind.MeadFlask:
                PlaySfx(SfxId.FoodEat, volumeDb: 0.0f);
                break;

            case FloorPickupKind.TaintedMead:
            case FloorPickupKind.BlackVial:
                PlaySfx(SfxId.HeroHurt, volumeDb: -1.0f, pitchScale: 0.9f);
                break;

            case FloorPickupKind.SoulAnkh:
                PlaySfx(SfxId.Revive, volumeDb: -1.0f, pitchScale: 1.1f);
                break;

            default:
                PlaySfx(SfxId.GoldPickup, volumeDb: -1.0f);
                break;
        }
    }

    private void HandlePickupDestroyed(in SimEvent simEvent)
    {
        FloorPickupKind kind = (FloorPickupKind)simEvent.TargetSlot;
        switch (kind)
        {
            case FloorPickupKind.RoastHaunch:
            case FloorPickupKind.MeadFlask:
            case FloorPickupKind.TaintedMead:
                PlaySfx(SfxId.FoodShotSting, volumeDb: 0.5f);
                break;

            case FloorPickupKind.SoulVial:
            case FloorPickupKind.BlackVial:
                PlaySfx(SfxId.PotionBlast, volumeDb: -3.0f, pitchScale: 1.15f);
                break;
        }
    }

    private void EnsureInitialized()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;

        _activeMusicPlayer = new AudioStreamPlayer { Name = "MusicPlayerA" };
        _fadingMusicPlayer = new AudioStreamPlayer { Name = "MusicPlayerB" };
        AddChild(_activeMusicPlayer);
        AddChild(_fadingMusicPlayer);

        _sfxPool = new AudioStreamPlayer[DefaultSfxPoolSize];
        _sfxPoolBaseDb = new float[DefaultSfxPoolSize];
        for (int i = 0; i < DefaultSfxPoolSize; i++)
        {
            var player = new AudioStreamPlayer { Name = $"SfxPlayer{i}" };
            AddChild(player);
            _sfxPool[i] = player;
        }

        PreloadStreams();
        RefreshActiveVolumes();
    }

    private void PreloadStreams()
    {
        foreach (KeyValuePair<MusicTrack, string> kvp in MusicPaths)
        {
            AudioStream? stream = LoadAudioStream(kvp.Value, loop: true);
            if (stream != null)
            {
                _musicStreams[kvp.Key] = stream;
            }
        }

        foreach (KeyValuePair<SfxId, string> kvp in SfxPaths)
        {
            AudioStream? stream = LoadAudioStream(kvp.Value, loop: false);
            if (stream != null)
            {
                _sfxStreams[kvp.Key] = stream;
            }
        }
    }

    private AudioStream? LoadAudioStream(string resPath, bool loop)
    {
        AudioStream? stream = null;

        // Try Godot's imported resource pipeline first.
        if (ResourceLoader.Exists(resPath))
        {
            stream = ResourceLoader.Load<AudioStream>(resPath);
            if (stream is AudioStreamWav importedWav && loop)
            {
                // Duplicate so we can safely enable looping without mutating shared cache state.
                if (importedWav.Duplicate() is AudioStreamWav dup)
                {
                    ConfigureWavLoop(dup);
                    stream = dup;
                }
            }
        }

        // Fallback: parse raw PCM WAV directly so first launch works even before Godot imports .wav files.
        if (stream == null)
        {
            stream = LoadWavFromFile(resPath, loop);
        }

        if (stream == null && _warnedPaths.Add(resPath))
        {
            GD.PushWarning($"[AudioManager] Could not load audio asset: {resPath}");
        }

        return stream;
    }

    private static void ConfigureWavLoop(AudioStreamWav wav)
    {
        int bytesPerSample = wav.Format == AudioStreamWav.FormatEnum.Format16Bits ? 2 : 1;
        int channels = wav.Stereo ? 2 : 1;
        int frameBytes = Math.Max(1, bytesPerSample * channels);
        int frameCount = wav.Data.Length / frameBytes;

        wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
        wav.LoopBegin = 0;
        wav.LoopEnd = frameCount;
    }

    private static AudioStreamWav? LoadWavFromFile(string resPath, bool loop)
    {
        if (!FileAccess.FileExists(resPath))
        {
            return null;
        }

        using FileAccess? file = FileAccess.Open(resPath, FileAccess.ModeFlags.Read);
        if (file == null)
        {
            return null;
        }

        ulong fileLen = file.GetLength();
        if (fileLen < 44)
        {
            return null;
        }

        byte[] bytes = file.GetBuffer((long)fileLen);
        if (bytes.Length < 44)
        {
            return null;
        }

        // Verify "RIFF" and "WAVE" headers.
        if (bytes[0] != (byte)'R' || bytes[1] != (byte)'I' || bytes[2] != (byte)'F' || bytes[3] != (byte)'F' ||
            bytes[8] != (byte)'W' || bytes[9] != (byte)'A' || bytes[10] != (byte)'V' || bytes[11] != (byte)'E')
        {
            return null;
        }

        ushort audioFormat = 0;
        ushort numChannels = 1;
        int sampleRate = 22050;
        ushort bitsPerSample = 16;
        byte[]? pcmData = null;

        int offset = 12;
        while (offset + 8 <= bytes.Length)
        {
            uint chunkSize = BitConverter.ToUInt32(bytes, offset + 4);
            int dataStart = offset + 8;

            bool isFmt = bytes[offset] == (byte)'f' && bytes[offset + 1] == (byte)'m' &&
                         bytes[offset + 2] == (byte)'t' && bytes[offset + 3] == (byte)' ';
            bool isData = bytes[offset] == (byte)'d' && bytes[offset + 1] == (byte)'a' &&
                          bytes[offset + 2] == (byte)'t' && bytes[offset + 3] == (byte)'a';

            if (isFmt && chunkSize >= 16 && dataStart + 16 <= bytes.Length)
            {
                audioFormat = BitConverter.ToUInt16(bytes, dataStart);
                numChannels = BitConverter.ToUInt16(bytes, dataStart + 2);
                sampleRate = BitConverter.ToInt32(bytes, dataStart + 4);
                bitsPerSample = BitConverter.ToUInt16(bytes, dataStart + 14);
            }
            else if (isData && dataStart <= bytes.Length)
            {
                int available = Math.Min((int)chunkSize, bytes.Length - dataStart);
                pcmData = new byte[available];
                Buffer.BlockCopy(bytes, dataStart, pcmData, 0, available);
            }

            // Chunks are word-aligned (padded to even byte boundary).
            long nextOffset = (long)dataStart + chunkSize + (chunkSize & 1u);
            if (nextOffset <= offset || nextOffset > bytes.Length)
            {
                break;
            }

            offset = (int)nextOffset;
        }

        if (audioFormat != 1 || pcmData == null || pcmData.Length == 0 ||
            (bitsPerSample != 8 && bitsPerSample != 16))
        {
            return null;
        }

        var wav = new AudioStreamWav
        {
            Format = bitsPerSample == 16
                ? AudioStreamWav.FormatEnum.Format16Bits
                : AudioStreamWav.FormatEnum.Format8Bits,
            MixRate = sampleRate,
            Stereo = numChannels >= 2,
            Data = pcmData,
        };

        if (loop)
        {
            ConfigureWavLoop(wav);
        }

        return wav;
    }

    private int AcquireSfxChannel()
    {
        for (int i = 0; i < _sfxPool.Length; i++)
        {
            int idx = (_sfxNextIndex + i) % _sfxPool.Length;
            if (!_sfxPool[idx].Playing)
            {
                _sfxNextIndex = (idx + 1) % _sfxPool.Length;
                return idx;
            }
        }

        // All channels busy: steal next round-robin channel cleanly.
        int stolen = _sfxNextIndex;
        _sfxNextIndex = (_sfxNextIndex + 1) % _sfxPool.Length;
        return stolen;
    }

    private void RefreshActiveVolumes()
    {
        if (!_isInitialized)
        {
            return;
        }

        float fadeProgress = _isCrossfading && _crossfadeDuration > 0.001f
            ? Math.Clamp(_crossfadeElapsed / _crossfadeDuration, 0.0f, 1.0f)
            : 1.0f;

        ApplyMusicVolumes(fadeProgress);

        for (int i = 0; i < _sfxPool.Length; i++)
        {
            if (_sfxPool[i].Playing)
            {
                _sfxPool[i].VolumeDb = ComputeSfxVolumeDb(_sfxPoolBaseDb[i]);
            }
        }
    }

    private void ApplyMusicVolumes(float fadeProgress)
    {
        float baseLinear = IsMuted ? 0.0f : MasterVolume * MusicVolume;
        float activeLinear = baseLinear * fadeProgress;
        float fadingLinear = baseLinear * (1.0f - fadeProgress);

        if (_activeMusicPlayer != null)
        {
            _activeMusicPlayer.VolumeDb = LinearToGainDb(activeLinear, BaseMusicGainDb);
        }

        if (_fadingMusicPlayer != null)
        {
            _fadingMusicPlayer.VolumeDb = LinearToGainDb(fadingLinear, BaseMusicGainDb);
        }
    }

    private float ComputeSfxVolumeDb(float perCallOffsetDb)
    {
        if (IsMuted)
        {
            return MuteVolumeDb;
        }

        float linear = MasterVolume * SfxVolume;
        return LinearToGainDb(linear, BaseSfxGainDb + perCallOffsetDb);
    }

    private static float LinearToGainDb(float linear, float baseOffsetDb)
    {
        if (linear <= MinAudibleLinear)
        {
            return MuteVolumeDb;
        }

        return Mathf.LinearToDb(linear) + baseOffsetDb;
    }
}
