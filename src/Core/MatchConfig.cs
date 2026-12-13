using System;
using ArcaneGuantlet.Entities;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Lobby/match configuration for a single player slot (0..3).
/// </summary>
public sealed class PlayerSlotConfig
{
    public int SlotIndex { get; set; }
    public bool Occupied { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public HeroClass HeroClass { get; set; } = HeroClass.Grokk;
    public bool Ready { get; set; }
    public bool IsNpc { get; set; }
    public StatBoostLoadout StatBoosts { get; set; } = new();
    public HeroClothingColors ClothingColors { get; set; } = HeroClothingColors.Default;

    public PlayerSlotConfig()
    {
    }

    public PlayerSlotConfig(
        int slotIndex,
        bool occupied,
        string displayName,
        HeroClass heroClass,
        bool ready,
        bool isNpc = false,
        StatBoostLoadout? statBoosts = null,
        HeroClothingColors? clothingColors = null)
    {
        SlotIndex = slotIndex;
        Occupied = occupied;
        DisplayName = displayName;
        HeroClass = heroClass;
        Ready = ready;
        IsNpc = occupied && isNpc;
        StatBoosts = statBoosts != null ? statBoosts.Clone() : new StatBoostLoadout();
        ClothingColors = clothingColors ?? HeroClothingColors.Default;
    }

    public PlayerSlotConfig Clone()
    {
        return new PlayerSlotConfig(SlotIndex, Occupied, DisplayName, HeroClass, Ready, IsNpc, StatBoosts, ClothingColors);
    }

    public static string FormatNpcDisplayName(HeroClass heroClass)
    {
        HeroProfile profile = HeroData.GetProfile(heroClass);
        return MatchConfig.SanitizeDisplayName($"{profile.DisplayName} (Bot)");
    }
}

/// <summary>
/// Complete run configuration produced by the Title Screen (Solo) or Lobby Screen (Co-op)
/// and consumed when initializing a dungeon run.
/// </summary>
public sealed class MatchConfig
{
    public const string DefaultPlayerName = "Hero";
    public const int MaxDisplayNameLength = 18;
    public const int DefaultPort = 28960;

    public bool IsOnlineCoop { get; set; }
    public bool IsHost { get; set; } = true;
    public string JoinCode { get; set; } = string.Empty;
    public string HostAddress { get; set; } = string.Empty;
    public int HostPort { get; set; } = DefaultPort;
    public bool FriendlyFireEnabled { get; set; }
    public GameDifficulty Difficulty { get; set; } = GameplaySettingsStore.DefaultDifficulty;
    public float CustomSpawnRate { get; set; } = GameplaySettingsStore.DefaultCustomSpawnRate;
    public ulong Seed { get; set; }
    public int LocalSlot { get; set; }
    public PlayerSlotConfig[] Slots { get; }

    public MatchConfig()
    {
        Slots = new PlayerSlotConfig[GameSimulation.MaxPlayers];
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            Slots[i] = new PlayerSlotConfig(
                slotIndex: i,
                occupied: false,
                displayName: string.Empty,
                heroClass: (HeroClass)i,
                ready: false);
        }

        Seed = GenerateRandomSeed();
    }

    public PlayerSlotConfig LocalPlayer =>
        Slots[Math.Clamp(LocalSlot, 0, GameSimulation.MaxPlayers - 1)];

    public int OccupiedSlotCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < Slots.Length; i++)
            {
                if (Slots[i].Occupied)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public bool IsHeroTakenByOtherSlot(HeroClass heroClass, int excludingSlot)
    {
        for (int i = 0; i < Slots.Length; i++)
        {
            if (i == excludingSlot)
            {
                continue;
            }

            if (Slots[i].Occupied && Slots[i].HeroClass == heroClass)
            {
                return true;
            }
        }

        return false;
    }

    public MatchConfig Clone()
    {
        MatchConfig copy = new()
        {
            IsOnlineCoop = IsOnlineCoop,
            IsHost = IsHost,
            JoinCode = JoinCode,
            HostAddress = HostAddress,
            HostPort = HostPort,
            FriendlyFireEnabled = FriendlyFireEnabled,
            Difficulty = Difficulty,
            CustomSpawnRate = CustomSpawnRate,
            Seed = Seed,
            LocalSlot = LocalSlot,
        };

        for (int i = 0; i < Slots.Length; i++)
        {
            copy.Slots[i] = Slots[i].Clone();
        }

        return copy;
    }

    public static MatchConfig CreateSolo(
        string? displayName,
        HeroClass heroClass,
        ulong? seed = null,
        GameDifficulty difficulty = GameplaySettingsStore.DefaultDifficulty,
        float customSpawnRate = GameplaySettingsStore.DefaultCustomSpawnRate,
        HeroClothingColors? clothingColors = null)
    {
        MatchConfig config = new()
        {
            IsOnlineCoop = false,
            IsHost = true,
            JoinCode = string.Empty,
            FriendlyFireEnabled = false,
            Difficulty = difficulty,
            CustomSpawnRate = GameplaySettingsStore.SanitizeCustomSpawnRate(customSpawnRate),
            Seed = seed ?? GenerateRandomSeed(),
            LocalSlot = 0,
        };

        config.Slots[0] = new PlayerSlotConfig(
            slotIndex: 0,
            occupied: true,
            displayName: SanitizeDisplayName(displayName),
            heroClass: heroClass,
            ready: true,
            clothingColors: clothingColors);

        return config;
    }

    public static MatchConfig CreateHostLobby(
        string? displayName,
        HeroClass heroClass,
        string? joinCode = null,
        bool friendlyFireEnabled = false,
        ulong? seed = null,
        GameDifficulty difficulty = GameplaySettingsStore.DefaultDifficulty,
        float customSpawnRate = GameplaySettingsStore.DefaultCustomSpawnRate,
        HeroClothingColors? clothingColors = null)
    {
        MatchConfig config = new()
        {
            IsOnlineCoop = true,
            IsHost = true,
            JoinCode = string.IsNullOrWhiteSpace(joinCode) ? GeneratePlaceholderJoinCode() : joinCode.Trim().ToUpperInvariant(),
            FriendlyFireEnabled = friendlyFireEnabled,
            Difficulty = difficulty,
            CustomSpawnRate = GameplaySettingsStore.SanitizeCustomSpawnRate(customSpawnRate),
            Seed = seed ?? GenerateRandomSeed(),
            LocalSlot = 0,
        };

        config.Slots[0] = new PlayerSlotConfig(
            slotIndex: 0,
            occupied: true,
            displayName: SanitizeDisplayName(displayName),
            heroClass: heroClass,
            ready: true,
            clothingColors: clothingColors);

        return config;
    }

    public static string SanitizeDisplayName(string? rawName, string fallback = DefaultPlayerName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return fallback;
        }

        string trimmed = rawName.Trim();
        if (trimmed.Length > MaxDisplayNameLength)
        {
            trimmed = trimmed[..MaxDisplayNameLength].TrimEnd();
        }

        return string.IsNullOrWhiteSpace(trimmed) ? fallback : trimmed;
    }

    public static ulong GenerateRandomSeed()
    {
        ulong raw = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        return raw == 0 ? 1337UL : raw;
    }

    public static string GeneratePlaceholderJoinCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        Span<char> buffer = stackalloc char[12];
        for (int i = 0; i < buffer.Length; i++)
        {
            if (i == 4 || i == 9)
            {
                buffer[i] = '-';
            }
            else
            {
                buffer[i] = alphabet[Random.Shared.Next(alphabet.Length)];
            }
        }

        return new string(buffer);
    }
}
