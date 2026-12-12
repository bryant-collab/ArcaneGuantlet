using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Local JSON persistence for permanent stat boosts (<c>user://stat_boosts.json</c>).
/// Keeps Single Player (<see cref="Solo"/>) and Multiplayer (<see cref="Multiplayer"/>)
/// boost profiles completely independent and tied to the local user's game instance.
/// </summary>
public sealed class StatBoostStore
{
    public const string DefaultFilePath = "user://stat_boosts.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private sealed class PersistedPayload
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, int> Solo { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> Multiplayer { get; set; } = new(StringComparer.Ordinal);
    }

    public string FilePath { get; }
    public StatBoostLoadout Solo { get; } = new();
    public StatBoostLoadout Multiplayer { get; } = new();

    public event Action? Changed;

    public StatBoostStore(string filePath = DefaultFilePath)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath;
    }

    public StatBoostLoadout GetProfile(bool isMultiplayer)
    {
        return isMultiplayer ? Multiplayer : Solo;
    }

    public StatBoostLoadout GetProfileSnapshot(bool isMultiplayer)
    {
        return GetProfile(isMultiplayer).Clone();
    }

    public void Load()
    {
        Solo.Clear();
        Multiplayer.Clear();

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

            PersistedPayload? payload = JsonSerializer.Deserialize<PersistedPayload>(json, SerializerOptions);
            if (payload != null)
            {
                Solo.LoadFromDictionary(payload.Solo);
                Multiplayer.LoadFromDictionary(payload.Multiplayer);
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"StatBoostStore.Load failed for '{FilePath}': {ex.Message}");
            Solo.Clear();
            Multiplayer.Clear();
        }
    }

    public bool Save()
    {
        try
        {
            using FileAccess? file = FileAccess.Open(FilePath, FileAccess.ModeFlags.Write);
            if (file == null)
            {
                GD.PushWarning($"StatBoostStore.Save could not open '{FilePath}' for writing: {FileAccess.GetOpenError()}");
                return false;
            }

            PersistedPayload payload = new()
            {
                Version = 1,
                Solo = Solo.ToDictionary(),
                Multiplayer = Multiplayer.ToDictionary(),
            };

            string json = JsonSerializer.Serialize(payload, SerializerOptions);
            file.StoreString(json);
            return true;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"StatBoostStore.Save failed for '{FilePath}': {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Records a purchased stat boost rank for either Solo or Multiplayer and immediately saves to disk.
    /// </summary>
    public bool RecordPurchase(bool isMultiplayer, StatBoostId id, int newRank)
    {
        StatBoostLoadout profile = GetProfile(isMultiplayer);
        int previous = profile.GetRank(id);
        profile.SetRank(id, Math.Max(previous, newRank));
        bool saved = Save();
        Changed?.Invoke();
        return saved;
    }
}
