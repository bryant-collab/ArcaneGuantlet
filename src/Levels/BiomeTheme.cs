using System;
using Godot;

namespace ArcaneGuantlet.Levels;

/// <summary>
/// The five dark-fantasy dungeon biomes (4 floors each across the 20-floor campaign,
/// cycling in Endless Mode) plus the dedicated Gilded Vault theme for Timed Treasure Rooms.
/// </summary>
public enum DungeonBiome : byte
{
    SunkenKeep = 0,
    BlightedCisterns = 1,
    ObsidianFoundry = 2,
    AstralSanctum = 3,
    AshenOssuary = 4,
    GildedVault = 5,
}

/// <summary>
/// Immutable visual, surface, lighting, and HUD theme definition for a <see cref="DungeonBiome"/>.
/// Floor tints stay dark enough so all four hero identity colors
/// (Red Grokk, Blue Vesper, Yellow Malachar, Green Nyx) remain crisp and readable.
/// </summary>
public sealed class BiomeTheme
{
    public required DungeonBiome Biome { get; init; }
    public required string DisplayName { get; init; }
    public required string HudLabel { get; init; }

    // WorldEnvironment & DirectionalLight3D
    public required Color BackgroundColor { get; init; }
    public required Color AmbientLightColor { get; init; }
    public required float AmbientLightEnergy { get; init; }
    public required Color FogLightColor { get; init; }
    public required float FogDensity { get; init; }
    public required float GlowIntensity { get; init; }
    public required float GlowBloom { get; init; }
    public required Color DirectionalLightColor { get; init; }
    public required float DirectionalLightEnergy { get; init; }

    // Architecture material tints & surface feel (multiplied onto modular stone textures / GLB materials)
    public required Color FloorTint { get; init; }
    public required float FloorRoughness { get; init; }
    public required Color WallTint { get; init; }
    public required Color PillarTint { get; init; }

    // Wall torches / braziers
    public required Color TorchLightColor { get; init; }
    public required float TorchBaseEnergy { get; init; }
    public required float TorchOmniRange { get; init; }
    public required Color TorchFlameAlbedo { get; init; }
    public required Color TorchFlameEmission { get; init; }
    public required float TorchFlameEmissionEnergy { get; init; }

    // HUD plaque accent
    public required Color HudAccentColor { get; init; }

    private static readonly BiomeTheme SunkenKeepTheme = new()
    {
        Biome = DungeonBiome.SunkenKeep,
        DisplayName = "The Sunken Keep",
        HudLabel = "THE SUNKEN KEEP",
        BackgroundColor = new Color(0.03f, 0.035f, 0.055f),
        AmbientLightColor = new Color(0.22f, 0.25f, 0.36f),
        AmbientLightEnergy = 0.75f,
        FogLightColor = new Color(0.06f, 0.07f, 0.11f),
        FogDensity = 0.014f,
        GlowIntensity = 0.45f,
        GlowBloom = 0.15f,
        DirectionalLightColor = new Color(0.62f, 0.70f, 0.92f),
        DirectionalLightEnergy = 0.55f,
        FloorTint = Colors.White,
        FloorRoughness = 0.88f,
        WallTint = Colors.White,
        PillarTint = Colors.White,
        TorchLightColor = new Color(1.0f, 0.62f, 0.26f),
        TorchBaseEnergy = 2.4f,
        TorchOmniRange = 8.0f,
        TorchFlameAlbedo = new Color(1.0f, 0.72f, 0.22f),
        TorchFlameEmission = new Color(1.0f, 0.52f, 0.12f),
        TorchFlameEmissionEnergy = 3.2f,
        HudAccentColor = new Color(0.82f, 0.74f, 0.52f),
    };

    private static readonly BiomeTheme BlightedCisternsTheme = new()
    {
        Biome = DungeonBiome.BlightedCisterns,
        DisplayName = "The Blighted Cisterns",
        HudLabel = "THE BLIGHTED CISTERNS",
        BackgroundColor = new Color(0.018f, 0.055f, 0.058f),
        AmbientLightColor = new Color(0.14f, 0.36f, 0.33f),
        AmbientLightEnergy = 0.80f,
        FogLightColor = new Color(0.04f, 0.13f, 0.13f),
        FogDensity = 0.019f,
        GlowIntensity = 0.52f,
        GlowBloom = 0.18f,
        DirectionalLightColor = new Color(0.42f, 0.82f, 0.76f),
        DirectionalLightEnergy = 0.52f,
        // Keep floor near-neutral stone so teal Spore Mushrooms & all 4 heroes pop clearly
        FloorTint = new Color(0.90f, 0.94f, 0.92f),
        FloorRoughness = 0.80f,
        WallTint = new Color(0.48f, 0.82f, 0.68f),
        PillarTint = new Color(0.42f, 0.76f, 0.62f),
        // Bioluminescent teal spore lanterns
        TorchLightColor = new Color(0.24f, 0.98f, 0.82f),
        TorchBaseEnergy = 2.85f,
        TorchOmniRange = 9.0f,
        TorchFlameAlbedo = new Color(0.42f, 1.0f, 0.88f),
        TorchFlameEmission = new Color(0.14f, 0.94f, 0.78f),
        TorchFlameEmissionEnergy = 3.6f,
        HudAccentColor = new Color(0.42f, 0.86f, 0.78f),
    };

    private static readonly BiomeTheme ObsidianFoundryTheme = new()
    {
        Biome = DungeonBiome.ObsidianFoundry,
        DisplayName = "The Obsidian Foundry",
        HudLabel = "THE OBSIDIAN FOUNDRY",
        BackgroundColor = new Color(0.065f, 0.022f, 0.016f),
        AmbientLightColor = new Color(0.40f, 0.19f, 0.13f),
        AmbientLightEnergy = 0.76f,
        FogLightColor = new Color(0.15f, 0.048f, 0.026f),
        FogDensity = 0.017f,
        GlowIntensity = 0.58f,
        GlowBloom = 0.20f,
        DirectionalLightColor = new Color(0.98f, 0.54f, 0.34f),
        DirectionalLightEnergy = 0.54f,
        // Keep floor neutral dark stone so bright Lava Splotches & Red/Yellow heroes pop clearly
        FloorTint = new Color(0.86f, 0.82f, 0.80f),
        FloorRoughness = 0.86f,
        WallTint = new Color(0.76f, 0.38f, 0.28f),
        PillarTint = new Color(0.64f, 0.30f, 0.24f),
        // Molten forge braziers
        TorchLightColor = new Color(1.0f, 0.38f, 0.10f),
        TorchBaseEnergy = 3.2f,
        TorchOmniRange = 9.5f,
        TorchFlameAlbedo = new Color(1.0f, 0.52f, 0.14f),
        TorchFlameEmission = new Color(1.0f, 0.30f, 0.04f),
        TorchFlameEmissionEnergy = 4.0f,
        HudAccentColor = new Color(0.95f, 0.56f, 0.30f),
    };

    private static readonly BiomeTheme AstralSanctumTheme = new()
    {
        Biome = DungeonBiome.AstralSanctum,
        DisplayName = "The Astral Sanctum",
        HudLabel = "THE ASTRAL SANCTUM",
        BackgroundColor = new Color(0.036f, 0.020f, 0.078f),
        AmbientLightColor = new Color(0.28f, 0.19f, 0.48f),
        AmbientLightEnergy = 0.80f,
        FogLightColor = new Color(0.095f, 0.055f, 0.18f),
        FogDensity = 0.017f,
        GlowIntensity = 0.58f,
        GlowBloom = 0.20f,
        DirectionalLightColor = new Color(0.74f, 0.58f, 1.0f),
        DirectionalLightEnergy = 0.56f,
        // Keep floor neutral slate so glowing violet Arcane Runes pop clearly
        FloorTint = new Color(0.88f, 0.86f, 0.94f),
        FloorRoughness = 0.82f,
        WallTint = new Color(0.56f, 0.44f, 0.92f),
        PillarTint = new Color(0.64f, 0.50f, 0.98f),
        // Vivid violet-magenta arcane sconces
        TorchLightColor = new Color(0.80f, 0.36f, 1.0f),
        TorchBaseEnergy = 2.95f,
        TorchOmniRange = 9.0f,
        TorchFlameAlbedo = new Color(0.88f, 0.52f, 1.0f),
        TorchFlameEmission = new Color(0.74f, 0.24f, 1.0f),
        TorchFlameEmissionEnergy = 3.8f,
        HudAccentColor = new Color(0.78f, 0.58f, 0.98f),
    };

    private static readonly BiomeTheme AshenOssuaryTheme = new()
    {
        Biome = DungeonBiome.AshenOssuary,
        DisplayName = "The Ashen Ossuary",
        HudLabel = "THE ASHEN OSSUARY",
        BackgroundColor = new Color(0.020f, 0.030f, 0.046f),
        AmbientLightColor = new Color(0.23f, 0.29f, 0.38f),
        AmbientLightEnergy = 0.76f,
        FogLightColor = new Color(0.065f, 0.098f, 0.14f),
        FogDensity = 0.018f,
        GlowIntensity = 0.54f,
        GlowBloom = 0.18f,
        DirectionalLightColor = new Color(0.76f, 0.88f, 1.0f),
        DirectionalLightEnergy = 0.60f,
        // Neutral dark stone floor contrasted with pale bleached-bone walls & scattered floor bones
        FloorTint = new Color(0.84f, 0.86f, 0.90f),
        FloorRoughness = 0.90f,
        WallTint = new Color(1.08f, 1.04f, 0.94f),
        PillarTint = new Color(1.14f, 1.10f, 0.98f),
        // Cold ghostly soulfire torches
        TorchLightColor = new Color(0.34f, 0.84f, 1.0f),
        TorchBaseEnergy = 2.95f,
        TorchOmniRange = 9.0f,
        TorchFlameAlbedo = new Color(0.66f, 0.94f, 1.0f),
        TorchFlameEmission = new Color(0.26f, 0.78f, 1.0f),
        TorchFlameEmissionEnergy = 3.9f,
        HudAccentColor = new Color(0.64f, 0.88f, 0.98f),
    };

    private static readonly BiomeTheme GildedVaultTheme = new()
    {
        Biome = DungeonBiome.GildedVault,
        DisplayName = "The Gilded Vault",
        HudLabel = "THE GILDED VAULT",
        BackgroundColor = new Color(0.055f, 0.040f, 0.018f),
        AmbientLightColor = new Color(0.40f, 0.31f, 0.17f),
        AmbientLightEnergy = 0.86f,
        FogLightColor = new Color(0.12f, 0.09f, 0.042f),
        FogDensity = 0.011f,
        GlowIntensity = 0.56f,
        GlowBloom = 0.18f,
        DirectionalLightColor = new Color(1.0f, 0.88f, 0.58f),
        DirectionalLightEnergy = 0.66f,
        FloorTint = new Color(1.02f, 0.88f, 0.58f),
        FloorRoughness = 0.52f,
        WallTint = new Color(1.06f, 0.88f, 0.52f),
        PillarTint = new Color(1.10f, 0.92f, 0.54f),
        TorchLightColor = new Color(1.0f, 0.82f, 0.30f),
        TorchBaseEnergy = 2.9f,
        TorchOmniRange = 9.0f,
        TorchFlameAlbedo = new Color(1.0f, 0.90f, 0.42f),
        TorchFlameEmission = new Color(1.0f, 0.76f, 0.20f),
        TorchFlameEmissionEnergy = 3.6f,
        HudAccentColor = new Color(1.0f, 0.84f, 0.34f),
    };

    /// <summary>
    /// Maps a 1-based floor number (including Endless Loop 21+) to its <see cref="DungeonBiome"/>.
    /// Floors 1-4: Sunken Keep, 5-8: Blighted Cisterns, 9-12: Obsidian Foundry,
    /// 13-16: Astral Sanctum, 17-20: Ashen Ossuary (cycles every 20 floors).
    /// </summary>
    public static DungeonBiome GetBiomeForFloor(int floorNumber, bool isTreasureRoom = false)
    {
        if (isTreasureRoom)
        {
            return DungeonBiome.GildedVault;
        }

        int clamped = Math.Max(1, floorNumber);
        int cycleIndex = ((clamped - 1) / 4) % 5;
        return (DungeonBiome)cycleIndex;
    }

    public static BiomeTheme ForBiome(DungeonBiome biome)
    {
        return biome switch
        {
            DungeonBiome.SunkenKeep => SunkenKeepTheme,
            DungeonBiome.BlightedCisterns => BlightedCisternsTheme,
            DungeonBiome.ObsidianFoundry => ObsidianFoundryTheme,
            DungeonBiome.AstralSanctum => AstralSanctumTheme,
            DungeonBiome.AshenOssuary => AshenOssuaryTheme,
            DungeonBiome.GildedVault => GildedVaultTheme,
            _ => SunkenKeepTheme,
        };
    }

    public static BiomeTheme ForFloor(int floorNumber, bool isTreasureRoom = false)
    {
        return ForBiome(GetBiomeForFloor(floorNumber, isTreasureRoom));
    }
}
