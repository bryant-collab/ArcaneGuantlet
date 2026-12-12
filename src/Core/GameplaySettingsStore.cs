using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Selectable game difficulty modes affecting mob spawn rate and revival rules.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GameDifficulty : byte
{
    Easy = 0,
    Normal = 1,
    Hard = 2,
    Hardcore = 3,
    Custom = 4,
}

/// <summary>
/// Local JSON persistence for Arcane Gauntlet gameplay settings (<c>user://gameplay_settings.json</c>),
/// including the selected <see cref="GameDifficulty"/>.
/// </summary>
public sealed class GameplaySettingsStore
{
    public const string DefaultFilePath = "user://gameplay_settings.json";
    public const GameDifficulty DefaultDifficulty = GameDifficulty.Normal;
    public const float MinCustomSpawnRate = 0.1f;
    public const float MaxCustomSpawnRate = 100.0f;
    public const float DefaultCustomSpawnRate = 1.0f;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public string FilePath { get; }
    public GameDifficulty Difficulty { get; private set; } = DefaultDifficulty;
    public float CustomSpawnRate { get; private set; } = DefaultCustomSpawnRate;

    public event Action? Changed;

    public GameplaySettingsStore(string filePath = DefaultFilePath)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath;
    }

    public static GameDifficulty SanitizeDifficulty(byte raw)
    {
        return raw <= (byte)GameDifficulty.Custom
            ? (GameDifficulty)raw
            : DefaultDifficulty;
    }

    public static float SanitizeCustomSpawnRate(float raw)
    {
        return float.IsFinite(raw)
            ? Math.Clamp(raw, MinCustomSpawnRate, MaxCustomSpawnRate)
            : DefaultCustomSpawnRate;
    }

    public static string GetDisplayName(GameDifficulty difficulty)
    {
        return difficulty switch
        {
            GameDifficulty.Easy => "Easy",
            GameDifficulty.Normal => "Normal",
            GameDifficulty.Hard => "Hard",
            GameDifficulty.Hardcore => "Hardcore",
            GameDifficulty.Custom => "Custom",
            _ => "Normal",
        };
    }

    public string GetDescription()
    {
        return GetDescription(Difficulty, CustomSpawnRate);
    }

    public static string GetDescription(GameDifficulty difficulty, float customSpawnRate = DefaultCustomSpawnRate)
    {
        return difficulty switch
        {
            GameDifficulty.Custom => $"Custom mob spawn rate ({SanitizeCustomSpawnRate(customSpawnRate):0.#}x normal). Standard revives enabled.",
            GameDifficulty.Easy => "Lower mob spawn rate (65%). Standard revives enabled.",
            GameDifficulty.Normal => "Standard mob spawn rate (100%). Standard revives enabled.",
            GameDifficulty.Hard => "Increased mob spawn rate (200%). Standard revives enabled.",
            GameDifficulty.Hardcore => "Increased mob spawn rate (200%). No revives — death is permanent.",
            _ => "Standard mob spawn rate (100%). Standard revives enabled.",
        };
    }

    public void SetCustomSpawnRate(float rate)
    {
        float sanitized = SanitizeCustomSpawnRate(rate);
        bool changed = !Mathf.IsEqualApprox(CustomSpawnRate, sanitized);
        CustomSpawnRate = sanitized;
        Save();

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    public void SetDifficulty(GameDifficulty difficulty)
    {
        GameDifficulty sanitized = Enum.IsDefined(typeof(GameDifficulty), difficulty)
            ? difficulty
            : DefaultDifficulty;

        bool changed = Difficulty != sanitized;
        Difficulty = sanitized;
        Save();

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    public void ResetToDefaults()
    {
        SetCustomSpawnRate(DefaultCustomSpawnRate);
        SetDifficulty(DefaultDifficulty);
    }

    public void Load()
    {
        Difficulty = DefaultDifficulty;
        CustomSpawnRate = DefaultCustomSpawnRate;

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

            PersistedGameplaySettings? loaded =
                JsonSerializer.Deserialize<PersistedGameplaySettings>(json, SerializerOptions);
            if (loaded == null)
            {
                return;
            }

            Difficulty = Enum.IsDefined(typeof(GameDifficulty), loaded.Difficulty)
                ? loaded.Difficulty
                : DefaultDifficulty;
            CustomSpawnRate = SanitizeCustomSpawnRate(loaded.CustomSpawnRate);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"GameplaySettingsStore.Load failed for '{FilePath}': {ex.Message}");
            Difficulty = DefaultDifficulty;
        }

        Changed?.Invoke();
    }

    public bool Save()
    {
        try
        {
            using FileAccess? file = FileAccess.Open(FilePath, FileAccess.ModeFlags.Write);
            if (file == null)
            {
                GD.PushWarning($"GameplaySettingsStore.Save could not open '{FilePath}' for writing: {FileAccess.GetOpenError()}");
                return false;
            }

            PersistedGameplaySettings payload = new()
            {
                Difficulty = Difficulty,
                CustomSpawnRate = CustomSpawnRate,
            };

            string json = JsonSerializer.Serialize(payload, SerializerOptions);
            file.StoreString(json);
            return true;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"GameplaySettingsStore.Save failed for '{FilePath}': {ex.Message}");
            return false;
        }
    }

    private sealed class PersistedGameplaySettings
    {
        public GameDifficulty Difficulty { get; set; } = DefaultDifficulty;
        public float CustomSpawnRate { get; set; } = DefaultCustomSpawnRate;
    }
}
