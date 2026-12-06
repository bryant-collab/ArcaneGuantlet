using System;
using System.Collections.Generic;
using System.Text.Json;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Single persisted entry in the local Arcane Gauntlet high score table.
/// </summary>
public sealed record HighScoreEntry
{
    public string PlayerName { get; init; } = "Hero";
    public string HeroClass { get; init; } = nameof(Entities.HeroClass.Grokk);
    public int FloorReached { get; init; } = 1;
    public int Score { get; init; }
    public bool Victory { get; init; }
    public string RecordedUtc { get; init; } = string.Empty;

    public HighScoreEntry()
    {
    }

    public HighScoreEntry(
        string playerName,
        string heroClass,
        int floorReached,
        int score,
        bool victory,
        string? recordedUtc = null)
    {
        PlayerName = MatchConfig.SanitizeDisplayName(playerName);
        HeroClass = string.IsNullOrWhiteSpace(heroClass)
            ? nameof(Entities.HeroClass.Grokk)
            : heroClass.Trim();
        FloorReached = Math.Max(1, floorReached);
        Score = Math.Max(0, score);
        Victory = victory;
        RecordedUtc = string.IsNullOrWhiteSpace(recordedUtc)
            ? DateTime.UtcNow.ToString("O")
            : recordedUtc.Trim();
    }

    public static HighScoreEntry Create(
        string playerName,
        HeroClass heroClass,
        int floorReached,
        int score,
        bool victory,
        DateTime? recordedUtc = null)
    {
        HeroProfile profile = HeroData.GetProfile(heroClass);
        return new HighScoreEntry(
            playerName,
            profile.DisplayName,
            floorReached,
            score,
            victory,
            (recordedUtc ?? DateTime.UtcNow).ToUniversalTime().ToString("O"));
    }
}

/// <summary>
/// Local JSON persistence for the Arcane Gauntlet high score table (`user://highscores.json`).
/// Keeps the top entries sorted by Score descending, then FloorReached descending.
/// </summary>
public sealed class HighScoreStore
{
    public const string DefaultFilePath = "user://highscores.json";
    public const int DefaultMaxEntries = 15;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly List<HighScoreEntry> _entries = new(DefaultMaxEntries);

    public string FilePath { get; }
    public int MaxEntries { get; }
    public IReadOnlyList<HighScoreEntry> Entries => _entries;

    public HighScoreStore(string filePath = DefaultFilePath, int maxEntries = DefaultMaxEntries)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath;
        MaxEntries = Math.Clamp(maxEntries, 1, 50);
    }

    /// <summary>
    /// Loads high score entries from disk. Missing or malformed files yield an empty table.
    /// </summary>
    public IReadOnlyList<HighScoreEntry> Load()
    {
        _entries.Clear();

        if (!FileAccess.FileExists(FilePath))
        {
            return _entries;
        }

        try
        {
            using FileAccess? file = FileAccess.Open(FilePath, FileAccess.ModeFlags.Read);
            if (file == null)
            {
                return _entries;
            }

            string json = file.GetAsText();
            if (string.IsNullOrWhiteSpace(json))
            {
                return _entries;
            }

            List<HighScoreEntry>? loaded = JsonSerializer.Deserialize<List<HighScoreEntry>>(json, SerializerOptions);
            if (loaded != null)
            {
                foreach (HighScoreEntry entry in loaded)
                {
                    if (entry == null)
                    {
                        continue;
                    }

                    _entries.Add(NormalizeEntry(entry));
                }

                SortAndTrim();
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"HighScoreStore.Load failed for '{FilePath}': {ex.Message}");
            _entries.Clear();
        }

        return _entries;
    }

    /// <summary>
    /// Persists the current high score table to disk as formatted JSON.
    /// </summary>
    public bool Save()
    {
        try
        {
            using FileAccess? file = FileAccess.Open(FilePath, FileAccess.ModeFlags.Write);
            if (file == null)
            {
                GD.PushWarning($"HighScoreStore.Save could not open '{FilePath}' for writing: {FileAccess.GetOpenError()}");
                return false;
            }

            string json = JsonSerializer.Serialize(_entries, SerializerOptions);
            file.StoreString(json);
            return true;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"HighScoreStore.Save failed for '{FilePath}': {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Inserts a score into the table, sorts and trims to <see cref="MaxEntries"/>, persists to disk,
    /// and returns the 1-based rank of the inserted entry (or -1 if it did not make the table).
    /// </summary>
    public int AddScore(HighScoreEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        HighScoreEntry normalized = NormalizeEntry(entry);
        _entries.Add(normalized);
        SortAndTrim();
        Save();

        for (int i = 0; i < _entries.Count; i++)
        {
            if (ReferenceEquals(_entries[i], normalized) || _entries[i].Equals(normalized))
            {
                return i + 1;
            }
        }

        return -1;
    }

    /// <summary>
    /// Returns true if <paramref name="score"/> beats the current #1 entry (or the board is empty and score &gt; 0).
    /// </summary>
    public bool IsNewTopScore(int score)
    {
        if (score <= 0)
        {
            return false;
        }

        return _entries.Count == 0 || score > _entries[0].Score;
    }

    /// <summary>
    /// Returns true if <paramref name="score"/> would qualify for the high score table.
    /// </summary>
    public bool QualifiesForBoard(int score)
    {
        if (score <= 0)
        {
            return false;
        }

        return _entries.Count < MaxEntries || score > _entries[^1].Score;
    }

    /// <summary>
    /// Clears all stored high scores and saves an empty table to disk.
    /// </summary>
    public void Clear()
    {
        _entries.Clear();
        Save();
    }

    private static HighScoreEntry NormalizeEntry(HighScoreEntry entry)
    {
        return new HighScoreEntry(
            entry.PlayerName,
            entry.HeroClass,
            entry.FloorReached,
            entry.Score,
            entry.Victory,
            entry.RecordedUtc);
    }

    private void SortAndTrim()
    {
        _entries.Sort(static (a, b) =>
        {
            int scoreCompare = b.Score.CompareTo(a.Score);
            if (scoreCompare != 0)
            {
                return scoreCompare;
            }

            int floorCompare = b.FloorReached.CompareTo(a.FloorReached);
            if (floorCompare != 0)
            {
                return floorCompare;
            }

            int victoryCompare = b.Victory.CompareTo(a.Victory);
            if (victoryCompare != 0)
            {
                return victoryCompare;
            }

            return string.CompareOrdinal(a.RecordedUtc, b.RecordedUtc);
        });

        if (_entries.Count > MaxEntries)
        {
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
        }
    }
}
