using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Supported display presentation modes.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DisplayWindowMode
{
    Windowed = 0,
    Fullscreen = 1,
}

/// <summary>
/// Immutable width/height resolution pair.
/// </summary>
public readonly record struct ResolutionOption(int Width, int Height)
{
    public Vector2I ToVector2I() => new(Width, Height);

    public string FormatLabel(bool isNative = false)
    {
        return isNative ? $"{Width} × {Height} (Native)" : $"{Width} × {Height}";
    }
}

/// <summary>
/// Local JSON persistence and runtime window application for Arcane Gauntlet display settings
/// (<c>user://display_settings.json</c>). Supports windowed vs. fullscreen mode and resolution selection.
/// </summary>
public sealed class DisplaySettingsStore
{
    public const string DefaultFilePath = "user://display_settings.json";
    public const int DefaultWidth = 1280;
    public const int DefaultHeight = 720;
    public const int MinWidth = 800;
    public const int MinHeight = 600;
    public const DisplayWindowMode DefaultWindowMode = DisplayWindowMode.Windowed;
    public const bool DefaultLockCursorInFullscreen = true;
    public const bool DefaultShowMultiplayerNameplates = true;

    private static readonly ResolutionOption[] StandardResolutions =
    {
        new(1280, 720),
        new(1366, 768),
        new(1600, 900),
        new(1920, 1080),
        new(2560, 1440),
        new(3840, 2160),
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public string FilePath { get; }
    public DisplayWindowMode WindowMode { get; private set; } = DefaultWindowMode;
    public ResolutionOption Resolution { get; private set; } = new(DefaultWidth, DefaultHeight);
    public bool LockCursorInFullscreen { get; private set; } = DefaultLockCursorInFullscreen;

    /// <summary>
    /// True when the OS cursor should be confined to the game window (Fullscreen mode with cursor lock enabled).
    /// </summary>
    public bool ShouldConfineCursor => WindowMode == DisplayWindowMode.Fullscreen && LockCursorInFullscreen;

    public bool ShowCombatReticle { get; private set; } = true;
    public bool ShowAimChevron { get; private set; } = true;
    public bool ShowAimTether { get; private set; } = true;
    public bool ShowMultiplayerNameplates { get; private set; } = DefaultShowMultiplayerNameplates;

    public event Action? Changed;

    /// <summary>
    /// Raised when the fullscreen cursor lock option changes.
    /// </summary>
    public event Action? CursorLockChanged;

    /// <summary>
    /// Raised when any local-only aim clarity option (reticle, chevron, tether) changes.
    /// </summary>
    public event Action? AimAssistChanged;

    /// <summary>
    /// Raised when the overhead multiplayer nameplate visibility option changes.
    /// </summary>
    public event Action? MultiplayerNameplatesChanged;

    public DisplaySettingsStore(string filePath = DefaultFilePath)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath;
    }

    /// <summary>
    /// Returns the list of selectable resolutions for the current monitor, including standard presets
    /// that fit on the current screen, the monitor's native resolution, and the currently saved resolution.
    /// </summary>
    public IReadOnlyList<ResolutionOption> GetAvailableResolutions(out ResolutionOption? nativeResolution)
    {
        nativeResolution = TryGetCurrentScreenResolution();
        List<ResolutionOption> options = new(StandardResolutions.Length + 2);

        void TryAddUnique(ResolutionOption candidate)
        {
            if (candidate.Width < MinWidth || candidate.Height < MinHeight)
            {
                return;
            }

            for (int i = 0; i < options.Count; i++)
            {
                if (options[i] == candidate)
                {
                    return;
                }
            }

            options.Add(candidate);
        }

        foreach (ResolutionOption preset in StandardResolutions)
        {
            if (nativeResolution.HasValue
                && (preset.Width > nativeResolution.Value.Width || preset.Height > nativeResolution.Value.Height)
                && preset != new ResolutionOption(DefaultWidth, DefaultHeight))
            {
                continue;
            }

            TryAddUnique(preset);
        }

        if (nativeResolution.HasValue)
        {
            TryAddUnique(nativeResolution.Value);
        }

        TryAddUnique(Resolution);

        options.Sort((a, b) =>
        {
            int widthCompare = a.Width.CompareTo(b.Width);
            return widthCompare != 0 ? widthCompare : a.Height.CompareTo(b.Height);
        });

        return options;
    }

    /// <summary>
    /// Updates the display mode and resolution, applies them to the game window, and persists to disk.
    /// </summary>
    public void SetDisplaySettings(DisplayWindowMode mode, ResolutionOption resolution, bool applyImmediately = true)
    {
        ResolutionOption sanitized = SanitizeResolution(resolution);
        bool changed = WindowMode != mode || Resolution != sanitized;

        WindowMode = mode;
        Resolution = sanitized;

        if (applyImmediately)
        {
            ApplyToWindow();
        }

        Save();

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Updates whether the cursor is confined to the window in fullscreen mode, applies the cursor mode immediately,
    /// and persists to disk.
    /// </summary>
    public void SetLockCursorInFullscreen(bool lockCursor, bool applyImmediately = true)
    {
        if (LockCursorInFullscreen == lockCursor)
        {
            return;
        }

        LockCursorInFullscreen = lockCursor;

        if (applyImmediately && !IsHeadlessDisplay())
        {
            bool isHidden = Input.MouseMode == Input.MouseModeEnum.Hidden
                || Input.MouseMode == Input.MouseModeEnum.ConfinedHidden;
            ApplyCursorMode(isHidden);
        }

        Save();
        CursorLockChanged?.Invoke();
    }

    /// <summary>
    /// Updates the local-only aim clarity options and persists them. Applied immediately.
    /// </summary>
    public void SetAimAssist(bool combatReticle, bool aimChevron, bool aimTether)
    {
        if (ShowCombatReticle == combatReticle && ShowAimChevron == aimChevron && ShowAimTether == aimTether)
        {
            return;
        }

        ShowCombatReticle = combatReticle;
        ShowAimChevron = aimChevron;
        ShowAimTether = aimTether;
        Save();
        AimAssistChanged?.Invoke();
    }

    /// <summary>
    /// Updates whether overhead P1-P4 player nameplates are shown during multiplayer matches and persists to disk.
    /// </summary>
    public void SetShowMultiplayerNameplates(bool show)
    {
        if (ShowMultiplayerNameplates == show)
        {
            return;
        }

        ShowMultiplayerNameplates = show;
        Save();
        MultiplayerNameplatesChanged?.Invoke();
    }

    /// <summary>
    /// Restores default display settings (1280×720 Windowed, cursor locked in fullscreen), applies them, and persists to disk.
    /// </summary>
    public void ResetToDefaults(bool applyImmediately = true)
    {
        bool lockChanged = LockCursorInFullscreen != DefaultLockCursorInFullscreen;
        bool nameplatesChanged = ShowMultiplayerNameplates != DefaultShowMultiplayerNameplates;
        LockCursorInFullscreen = DefaultLockCursorInFullscreen;
        ShowMultiplayerNameplates = DefaultShowMultiplayerNameplates;
        SetDisplaySettings(DefaultWindowMode, new ResolutionOption(DefaultWidth, DefaultHeight), applyImmediately);
        if (lockChanged)
        {
            CursorLockChanged?.Invoke();
        }
        if (nameplatesChanged)
        {
            MultiplayerNameplatesChanged?.Invoke();
        }
    }

    /// <summary>
    /// Loads saved display settings from disk. Missing or malformed files fall back to defaults.
    /// </summary>
    public void Load()
    {
        WindowMode = DefaultWindowMode;
        Resolution = new ResolutionOption(DefaultWidth, DefaultHeight);
        LockCursorInFullscreen = DefaultLockCursorInFullscreen;
        ShowCombatReticle = true;
        ShowAimChevron = true;
        ShowAimTether = true;
        ShowMultiplayerNameplates = DefaultShowMultiplayerNameplates;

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

            PersistedDisplaySettings? loaded =
                JsonSerializer.Deserialize<PersistedDisplaySettings>(json, SerializerOptions);
            if (loaded == null)
            {
                return;
            }

            WindowMode = Enum.IsDefined(typeof(DisplayWindowMode), loaded.WindowMode)
                ? loaded.WindowMode
                : DefaultWindowMode;
            Resolution = SanitizeResolution(new ResolutionOption(loaded.Width, loaded.Height));
            LockCursorInFullscreen = loaded.LockCursorInFullscreen;
            ShowCombatReticle = loaded.ShowCombatReticle;
            ShowAimChevron = loaded.ShowAimChevron;
            ShowAimTether = loaded.ShowAimTether;
            ShowMultiplayerNameplates = loaded.ShowMultiplayerNameplates;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"DisplaySettingsStore.Load failed for '{FilePath}': {ex.Message}");
            WindowMode = DefaultWindowMode;
            Resolution = new ResolutionOption(DefaultWidth, DefaultHeight);
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// Persists the current display settings to disk as formatted JSON.
    /// </summary>
    public bool Save()
    {
        try
        {
            using FileAccess? file = FileAccess.Open(FilePath, FileAccess.ModeFlags.Write);
            if (file == null)
            {
                GD.PushWarning($"DisplaySettingsStore.Save could not open '{FilePath}' for writing: {FileAccess.GetOpenError()}");
                return false;
            }

            PersistedDisplaySettings payload = new()
            {
                WindowMode = WindowMode,
                Width = Resolution.Width,
                Height = Resolution.Height,
                LockCursorInFullscreen = LockCursorInFullscreen,
                ShowCombatReticle = ShowCombatReticle,
                ShowAimChevron = ShowAimChevron,
                ShowAimTether = ShowAimTether,
                ShowMultiplayerNameplates = ShowMultiplayerNameplates,
            };

            string json = JsonSerializer.Serialize(payload, SerializerOptions);
            file.StoreString(json);
            return true;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"DisplaySettingsStore.Save failed for '{FilePath}': {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Applies the active cursor confinement and visibility mode to Godot's <see cref="Input.MouseMode"/>.
    /// Safely no-ops when running under the headless display driver.
    /// </summary>
    public void ApplyCursorMode(bool hidden = false)
    {
        if (IsHeadlessDisplay())
        {
            return;
        }

        if (hidden)
        {
            Input.MouseMode = ShouldConfineCursor
                ? Input.MouseModeEnum.ConfinedHidden
                : Input.MouseModeEnum.Hidden;
        }
        else
        {
            Input.MouseMode = ShouldConfineCursor
                ? Input.MouseModeEnum.Confined
                : Input.MouseModeEnum.Visible;
        }
    }

    /// <summary>
    /// Applies the active window mode and resolution to the main Godot window.
    /// Safely no-ops when running under the headless display driver.
    /// </summary>
    public void ApplyToWindow()
    {
        if (IsHeadlessDisplay())
        {
            return;
        }

        if (WindowMode == DisplayWindowMode.Fullscreen)
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
            ApplyCursorMode();
            return;
        }

        ApplyCursorMode();
        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, false);

        Vector2I targetSize = Resolution.ToVector2I();
        DisplayServer.WindowSetSize(targetSize);

        int screen = DisplayServer.WindowGetCurrentScreen();
        Rect2I usableRect = DisplayServer.ScreenGetUsableRect(screen);
        if (usableRect.Size.X > 0 && usableRect.Size.Y > 0)
        {
            int posX = usableRect.Position.X + Math.Max(0, (usableRect.Size.X - targetSize.X) / 2);
            int posY = usableRect.Position.Y + Math.Max(0, (usableRect.Size.Y - targetSize.Y) / 2);
            DisplayServer.WindowSetPosition(new Vector2I(posX, posY));
        }
    }

    private static ResolutionOption? TryGetCurrentScreenResolution()
    {
        if (IsHeadlessDisplay())
        {
            return null;
        }

        int screen = DisplayServer.WindowGetCurrentScreen();
        Vector2I screenSize = DisplayServer.ScreenGetSize(screen);
        if (screenSize.X < MinWidth || screenSize.Y < MinHeight)
        {
            return null;
        }

        return new ResolutionOption(screenSize.X, screenSize.Y);
    }

    private static bool IsHeadlessDisplay()
    {
        string driverName = DisplayServer.GetName();
        return string.IsNullOrWhiteSpace(driverName)
            || string.Equals(driverName, "headless", StringComparison.OrdinalIgnoreCase);
    }

    private static ResolutionOption SanitizeResolution(ResolutionOption resolution)
    {
        if (resolution.Width < MinWidth || resolution.Height < MinHeight)
        {
            return new ResolutionOption(DefaultWidth, DefaultHeight);
        }

        return resolution;
    }

    private sealed class PersistedDisplaySettings
    {
        public DisplayWindowMode WindowMode { get; set; } = DefaultWindowMode;
        public int Width { get; set; } = DefaultWidth;
        public int Height { get; set; } = DefaultHeight;
        public bool LockCursorInFullscreen { get; set; } = DefaultLockCursorInFullscreen;
        public bool ShowCombatReticle { get; set; } = true;
        public bool ShowAimChevron { get; set; } = true;
        public bool ShowAimTether { get; set; } = true;
        public bool ShowMultiplayerNameplates { get; set; } = DefaultShowMultiplayerNameplates;
    }
}
