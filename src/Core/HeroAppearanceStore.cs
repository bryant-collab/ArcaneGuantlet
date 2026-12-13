using System;
using System.Collections.Generic;
using System.Text.Json;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Per-hero primary and secondary clothing color overrides.
/// When <see cref="UseCustomPrimary"/> or <see cref="UseCustomSecondary"/> is <c>false</c>,
/// that clothing zone preserves the original baked PBR artwork untouched.
/// </summary>
public readonly struct HeroClothingColors : IEquatable<HeroClothingColors>
{
    public static readonly HeroClothingColors Default = new(
        useCustomPrimary: false,
        primaryColor: Colors.White,
        useCustomSecondary: false,
        secondaryColor: Colors.White);

    public bool UseCustomPrimary { get; }
    public Color PrimaryColor { get; }
    public bool UseCustomSecondary { get; }
    public Color SecondaryColor { get; }

    public bool HasAnyOverride => UseCustomPrimary || UseCustomSecondary;

    public HeroClothingColors(
        bool useCustomPrimary,
        Color primaryColor,
        bool useCustomSecondary,
        Color secondaryColor)
    {
        UseCustomPrimary = useCustomPrimary;
        PrimaryColor = SanitizeOpaque(primaryColor);
        UseCustomSecondary = useCustomSecondary;
        SecondaryColor = SanitizeOpaque(secondaryColor);
    }

    public static HeroClothingColors Custom(Color primaryColor, Color secondaryColor)
    {
        return new HeroClothingColors(true, primaryColor, true, secondaryColor);
    }

    public HeroClothingColors WithPrimary(Color primaryColor)
    {
        return new HeroClothingColors(true, primaryColor, UseCustomSecondary, SecondaryColor);
    }

    public HeroClothingColors WithSecondary(Color secondaryColor)
    {
        return new HeroClothingColors(UseCustomPrimary, PrimaryColor, true, secondaryColor);
    }

    public Color GetEffectivePrimary(HeroProfile profile)
    {
        return UseCustomPrimary ? PrimaryColor : profile.DefaultPrimaryClothingColor;
    }

    public Color GetEffectiveSecondary(HeroProfile profile)
    {
        return UseCustomSecondary ? SecondaryColor : profile.DefaultSecondaryClothingColor;
    }

    public uint ToPackedPrimaryRgba()
    {
        return PackRgbFlag(UseCustomPrimary, PrimaryColor);
    }

    public uint ToPackedSecondaryRgba()
    {
        return PackRgbFlag(UseCustomSecondary, SecondaryColor);
    }

    public static HeroClothingColors FromPacked(uint packedPrimary, uint packedSecondary)
    {
        UnpackRgbFlag(packedPrimary, out bool usePrimary, out Color primary);
        UnpackRgbFlag(packedSecondary, out bool useSecondary, out Color secondary);
        return new HeroClothingColors(usePrimary, primary, useSecondary, secondary);
    }

    private static uint PackRgbFlag(bool enabled, Color color)
    {
        Color c = SanitizeOpaque(color);
        uint r = (uint)Math.Clamp((int)MathF.Round(c.R * 255.0f), 0, 255);
        uint g = (uint)Math.Clamp((int)MathF.Round(c.G * 255.0f), 0, 255);
        uint b = (uint)Math.Clamp((int)MathF.Round(c.B * 255.0f), 0, 255);
        uint flag = enabled ? 1u : 0u;
        return (flag << 24) | (r << 16) | (g << 8) | b;
    }

    private static void UnpackRgbFlag(uint packed, out bool enabled, out Color color)
    {
        enabled = ((packed >> 24) & 0xFFu) != 0u;
        float r = ((packed >> 16) & 0xFFu) / 255.0f;
        float g = ((packed >> 8) & 0xFFu) / 255.0f;
        float b = (packed & 0xFFu) / 255.0f;
        color = new Color(r, g, b, 1.0f);
    }

    private static Color SanitizeOpaque(Color color)
    {
        float r = float.IsFinite(color.R) ? Math.Clamp(color.R, 0.0f, 1.0f) : 1.0f;
        float g = float.IsFinite(color.G) ? Math.Clamp(color.G, 0.0f, 1.0f) : 1.0f;
        float b = float.IsFinite(color.B) ? Math.Clamp(color.B, 0.0f, 1.0f) : 1.0f;
        return new Color(r, g, b, 1.0f);
    }

    public bool Equals(HeroClothingColors other)
    {
        return UseCustomPrimary == other.UseCustomPrimary
            && UseCustomSecondary == other.UseCustomSecondary
            && (!UseCustomPrimary || ColorsClose(PrimaryColor, other.PrimaryColor))
            && (!UseCustomSecondary || ColorsClose(SecondaryColor, other.SecondaryColor));
    }

    public override bool Equals(object? obj) => obj is HeroClothingColors other && Equals(other);

    public override int GetHashCode()
    {
        return HashCode.Combine(
            UseCustomPrimary,
            UseCustomPrimary ? ToPackedPrimaryRgba() : 0u,
            UseCustomSecondary,
            UseCustomSecondary ? ToPackedSecondaryRgba() : 0u);
    }

    public static bool operator ==(HeroClothingColors left, HeroClothingColors right) => left.Equals(right);
    public static bool operator !=(HeroClothingColors left, HeroClothingColors right) => !left.Equals(right);

    private static bool ColorsClose(Color a, Color b)
    {
        return MathF.Abs(a.R - b.R) < 0.004f
            && MathF.Abs(a.G - b.G) < 0.004f
            && MathF.Abs(a.B - b.B) < 0.004f;
    }
}

/// <summary>
/// Named quick-pick primary/secondary color scheme shown in the customization UI.
/// </summary>
public readonly struct HeroClothingPreset
{
    public string Name { get; }
    public Color Primary { get; }
    public Color Secondary { get; }

    public HeroClothingPreset(string name, Color primary, Color secondary)
    {
        Name = name;
        Primary = primary;
        Secondary = secondary;
    }
}

/// <summary>
/// Named user-saved clothing color preset persisted locally on the player's machine.
/// </summary>
public readonly struct SavedClothingPreset
{
    public string Name { get; }
    public HeroClothingColors Colors { get; }

    public SavedClothingPreset(string name, HeroClothingColors colors)
    {
        Name = name;
        Colors = colors;
    }
}

/// <summary>
/// Local JSON persistence for per-hero clothing colors and named user-saved color presets
/// (<c>user://hero_appearance.json</c>), shared across Solo and Online Co-op.
/// </summary>
public sealed class HeroAppearanceStore
{
    public const string DefaultFilePath = "user://hero_appearance.json";
    public const int MaxPresetNameLength = 24;
    public const int MaxSavedPresets = 40;

    public static readonly HeroClothingPreset[] CuratedPresets =
    [
        new("Crimson", new Color(0.76f, 0.14f, 0.18f), new Color(0.92f, 0.74f, 0.24f)),
        new("Sapphire", new Color(0.16f, 0.36f, 0.78f), new Color(0.84f, 0.88f, 0.96f)),
        new("Emerald", new Color(0.14f, 0.56f, 0.32f), new Color(0.88f, 0.72f, 0.28f)),
        new("Amethyst", new Color(0.46f, 0.18f, 0.68f), new Color(0.32f, 0.90f, 0.86f)),
        new("Obsidian", new Color(0.15f, 0.14f, 0.18f), new Color(0.92f, 0.26f, 0.20f)),
        new("Ivory", new Color(0.86f, 0.82f, 0.74f), new Color(0.76f, 0.56f, 0.18f)),
        new("Ember", new Color(0.84f, 0.34f, 0.10f), new Color(0.22f, 0.18f, 0.20f)),
        new("Frost", new Color(0.24f, 0.68f, 0.82f), new Color(0.14f, 0.24f, 0.44f)),
    ];

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly Dictionary<HeroClass, HeroClothingColors> _colorsByHero = new();
    private readonly List<SavedClothingPreset> _savedPresets = new();

    public string FilePath { get; }
    public IReadOnlyList<SavedClothingPreset> SavedPresets => _savedPresets;

    public event Action<HeroClass>? Changed;
    public event Action? PresetsChanged;

    public HeroAppearanceStore(string filePath = DefaultFilePath)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath;
    }

    public HeroClothingColors GetColors(HeroClass heroClass)
    {
        return _colorsByHero.TryGetValue(heroClass, out HeroClothingColors colors)
            ? colors
            : HeroClothingColors.Default;
    }

    public void SetColors(HeroClass heroClass, HeroClothingColors colors, bool save = true)
    {
        HeroClothingColors current = GetColors(heroClass);
        if (!colors.HasAnyOverride)
        {
            _colorsByHero.Remove(heroClass);
        }
        else
        {
            _colorsByHero[heroClass] = colors;
        }

        if (save)
        {
            Save();
        }

        if (current != colors)
        {
            Changed?.Invoke(heroClass);
        }
    }

    public void ResetHero(HeroClass heroClass)
    {
        SetColors(heroClass, HeroClothingColors.Default, save: true);
    }

    public static string SanitizePresetName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return string.Empty;
        }

        string trimmed = rawName.Trim();
        if (trimmed.Length > MaxPresetNameLength)
        {
            trimmed = trimmed[..MaxPresetNameLength].TrimEnd();
        }

        return trimmed;
    }

    /// <summary>
    /// Saves or overwrites a named color preset locally so it can be reloaded in both Solo and Co-op.
    /// </summary>
    public bool SavePreset(string? rawName, HeroClothingColors colors)
    {
        string name = SanitizePresetName(rawName);
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        int existingIdx = FindSavedPresetIndex(name);
        var entry = new SavedClothingPreset(name, colors);
        if (existingIdx >= 0)
        {
            _savedPresets[existingIdx] = entry;
        }
        else
        {
            if (_savedPresets.Count >= MaxSavedPresets)
            {
                _savedPresets.RemoveAt(0);
            }

            _savedPresets.Add(entry);
        }

        Save();
        PresetsChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Deletes a named user-saved color preset by name (case-insensitive).
    /// </summary>
    public bool DeletePreset(string? rawName)
    {
        string name = SanitizePresetName(rawName);
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        int idx = FindSavedPresetIndex(name);
        if (idx < 0)
        {
            return false;
        }

        _savedPresets.RemoveAt(idx);
        Save();
        PresetsChanged?.Invoke();
        return true;
    }

    private int FindSavedPresetIndex(string name)
    {
        for (int i = 0; i < _savedPresets.Count; i++)
        {
            if (string.Equals(_savedPresets[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    public void Load()
    {
        _colorsByHero.Clear();
        _savedPresets.Clear();

        if (!FileAccess.FileExists(FilePath))
        {
            return;
        }

        try
        {
            using FileAccess? file = FileAccess.Open(FilePath, FileAccess.ModeFlags.Read);
            if (file == null)
            {
                return;
            }

            string json = file.GetAsText();
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            PersistedHeroAppearance? loaded =
                JsonSerializer.Deserialize<PersistedHeroAppearance>(json, SerializerOptions);
            if (loaded == null)
            {
                return;
            }

            if (loaded.Heroes != null)
            {
                foreach (KeyValuePair<string, PersistedHeroColors> kvp in loaded.Heroes)
                {
                    if (!Enum.TryParse<HeroClass>(kvp.Key, ignoreCase: true, out HeroClass heroClass))
                    {
                        continue;
                    }

                    PersistedHeroColors entry = kvp.Value;
                    if (entry == null)
                    {
                        continue;
                    }

                    Color primary = ParseHexOrDefault(entry.PrimaryHex, Colors.White);
                    Color secondary = ParseHexOrDefault(entry.SecondaryHex, Colors.White);
                    var colors = new HeroClothingColors(
                        entry.UseCustomPrimary,
                        primary,
                        entry.UseCustomSecondary,
                        secondary);

                    if (colors.HasAnyOverride)
                    {
                        _colorsByHero[heroClass] = colors;
                    }
                }
            }

            if (loaded.SavedPresets != null)
            {
                foreach (PersistedSavedPreset preset in loaded.SavedPresets)
                {
                    if (preset == null)
                    {
                        continue;
                    }

                    string cleanName = SanitizePresetName(preset.Name);
                    if (string.IsNullOrEmpty(cleanName) || FindSavedPresetIndex(cleanName) >= 0)
                    {
                        continue;
                    }

                    Color primary = ParseHexOrDefault(preset.PrimaryHex, Colors.White);
                    Color secondary = ParseHexOrDefault(preset.SecondaryHex, Colors.White);
                    var colors = new HeroClothingColors(
                        preset.UseCustomPrimary,
                        primary,
                        preset.UseCustomSecondary,
                        secondary);
                    _savedPresets.Add(new SavedClothingPreset(cleanName, colors));

                    if (_savedPresets.Count >= MaxSavedPresets)
                    {
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"HeroAppearanceStore.Load failed for '{FilePath}': {ex.Message}");
            _colorsByHero.Clear();
            _savedPresets.Clear();
        }
    }

    public bool Save()
    {
        try
        {
            var persisted = new PersistedHeroAppearance();
            foreach (KeyValuePair<HeroClass, HeroClothingColors> kvp in _colorsByHero)
            {
                if (!kvp.Value.HasAnyOverride)
                {
                    continue;
                }

                persisted.Heroes[kvp.Key.ToString()] = new PersistedHeroColors
                {
                    UseCustomPrimary = kvp.Value.UseCustomPrimary,
                    PrimaryHex = kvp.Value.PrimaryColor.ToHtml(includeAlpha: false),
                    UseCustomSecondary = kvp.Value.UseCustomSecondary,
                    SecondaryHex = kvp.Value.SecondaryColor.ToHtml(includeAlpha: false),
                };
            }

            foreach (SavedClothingPreset preset in _savedPresets)
            {
                persisted.SavedPresets.Add(new PersistedSavedPreset
                {
                    Name = preset.Name,
                    UseCustomPrimary = preset.Colors.UseCustomPrimary,
                    PrimaryHex = preset.Colors.PrimaryColor.ToHtml(includeAlpha: false),
                    UseCustomSecondary = preset.Colors.UseCustomSecondary,
                    SecondaryHex = preset.Colors.SecondaryColor.ToHtml(includeAlpha: false),
                });
            }

            using FileAccess? file = FileAccess.Open(FilePath, FileAccess.ModeFlags.Write);
            if (file == null)
            {
                GD.PushWarning($"HeroAppearanceStore.Save could not open '{FilePath}' for writing.");
                return false;
            }

            string json = JsonSerializer.Serialize(persisted, SerializerOptions);
            file.StoreString(json);
            return true;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"HeroAppearanceStore.Save failed for '{FilePath}': {ex.Message}");
            return false;
        }
    }

    private static Color ParseHexOrDefault(string? html, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return fallback;
        }

        try
        {
            return Color.FromHtml(html);
        }
        catch
        {
            return fallback;
        }
    }

    private sealed class PersistedHeroAppearance
    {
        public Dictionary<string, PersistedHeroColors> Heroes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<PersistedSavedPreset> SavedPresets { get; set; } = new();
    }

    private sealed class PersistedHeroColors
    {
        public bool UseCustomPrimary { get; set; }
        public string PrimaryHex { get; set; } = "ffffff";
        public bool UseCustomSecondary { get; set; }
        public string SecondaryHex { get; set; } = "ffffff";
    }

    private sealed class PersistedSavedPreset
    {
        public string Name { get; set; } = string.Empty;
        public bool UseCustomPrimary { get; set; }
        public string PrimaryHex { get; set; } = "ffffff";
        public bool UseCustomSecondary { get; set; }
        public string SecondaryHex { get; set; } = "ffffff";
    }
}
