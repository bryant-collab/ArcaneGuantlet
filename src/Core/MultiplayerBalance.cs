using System;
using ArcaneGuantlet.Entities;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Central deterministic player-count scaling table (1–5 players) for combat durability,
/// horde pacing, floor/boss loot economy, and co-op revival tuning.
/// </summary>
public static class MultiplayerBalance
{
    /// <summary>Brief invulnerability granted to a hero immediately after Soul Stone revival.</summary>
    public const float PostReviveInvulnerabilityDuration = 1.5f;

    /// <summary>
    /// Generators only advance spawn timers while at least one living hero is within this distance,
    /// preventing distant off-screen rooms from saturating the global active enemy cap.
    /// </summary>
    public const float GeneratorActivationRadius = 18.0f;

    public static int ClampPlayerCount(int playerCount)
    {
        return Math.Clamp(playerCount, 1, GameSimulation.MaxPlayers);
    }

    public static float GetEnemyHealthMultiplier(EnemyKind kind, int playerCount)
    {
        // Multiplayer uses the same enemy health as single player across all difficulties.
        return 1.00f;
    }

    public static float GetReaperDrainCapMultiplier(int playerCount)
    {
        return ClampPlayerCount(playerCount) switch
        {
            2 => 1.25f,
            3 => 1.50f,
            4 => 1.75f,
            5 => 2.00f,
            _ => 1.00f,
        };
    }

    public static float GetGeneratorHealthMultiplier(int playerCount)
    {
        return ClampPlayerCount(playerCount) switch
        {
            2 => 1.30f,
            3 => 1.60f,
            4 => 1.90f,
            5 => 2.20f,
            _ => 1.00f,
        };
    }

    public static float GetDifficultySpawnRateMultiplier(GameDifficulty difficulty, float customSpawnRate = 1.0f)
    {
        return difficulty switch
        {
            GameDifficulty.Easy => 0.65f,
            GameDifficulty.Normal => 1.00f,
            GameDifficulty.Hard => 2.00f,
            GameDifficulty.Hardcore => 2.00f,
            GameDifficulty.Custom => GameplaySettingsStore.SanitizeCustomSpawnRate(customSpawnRate),
            _ => 1.00f,
        };
    }

    public static float GetGeneratorSpawnRateMultiplier(int playerCount, GameDifficulty difficulty = GameDifficulty.Normal, float customSpawnRate = 1.0f)
    {
        float partyMult = ClampPlayerCount(playerCount) switch
        {
            2 => 1.15f,
            3 => 1.30f,
            4 => 1.45f,
            5 => 1.60f,
            _ => 1.00f,
        };

        return partyMult * GetDifficultySpawnRateMultiplier(difficulty, customSpawnRate);
    }

    public static int GetMaxActiveEnemies(int playerCount)
    {
        return ClampPlayerCount(playerCount) switch
        {
            2 => 76,
            3 => 88,
            4 => 100,
            5 => 112,
            _ => EnemySystem.MaxActiveEnemies,
        };
    }

    public static int GetFloorFoodCount(int floor, int playerCount)
    {
        int baseFood = Math.Clamp(2 + floor / 6, 2, 4);
        float mult = ClampPlayerCount(playerCount) switch
        {
            2 => 1.50f,
            3 => 2.00f,
            4 => 2.50f,
            5 => 3.00f,
            _ => 1.00f,
        };

        return Math.Max(baseFood, (int)MathF.Round(baseFood * mult));
    }

    public static int GetFloorSoulVialCount(int floor, int playerCount)
    {
        int baseVials = Math.Clamp(1 + floor / 5, 1, 3);
        int bonus = ClampPlayerCount(playerCount) switch
        {
            2 => 1,
            3 => 1,
            4 => 2,
            5 => 3,
            _ => 0,
        };

        return baseVials + bonus;
    }

    public static int GetFloorUpgradeCount(int floor, int playerCount)
    {
        if (floor < 2)
        {
            return 0;
        }

        return ClampPlayerCount(playerCount) switch
        {
            2 => (floor % 2 == 0) ? 2 : 1,
            3 => 2,
            4 => (floor % 2 == 0) ? 3 : 2,
            5 => 3,
            _ => 1,
        };
    }

    public static int GetBossArenaFoodCount(int playerCount)
    {
        return ClampPlayerCount(playerCount) switch
        {
            2 => 2,
            3 => 2,
            4 => 3,
            5 => 4,
            _ => 1,
        };
    }

    public static int GetBossArenaVialCount(int playerCount)
    {
        return ClampPlayerCount(playerCount) switch
        {
            2 => 1,
            3 => 2,
            4 => 2,
            5 => 3,
            _ => 1,
        };
    }

    /// <summary>
    /// Faster Soul Stone channel when fewer living teammates are available to cover the reviver
    /// (2.0s with 1 survivor, 2.5s with 2, 3.0s with 3+).
    /// </summary>
    public static int GetCoopReviveTicks(int livingHeroCount)
    {
        return livingHeroCount switch
        {
            <= 1 => 2 * GameSimulation.TickRate,
            2 => (int)(2.5f * GameSimulation.TickRate),
            _ => GameSimulation.CoopReviveTicks,
        };
    }
}
