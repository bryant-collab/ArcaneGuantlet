using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Gameplay actions that can be rebound to keyboard keys or mouse buttons.
/// </summary>
public enum BindableAction
{
    MoveUp = 0,
    MoveDown = 1,
    MoveLeft = 2,
    MoveRight = 3,
    Fire = 4,
    Melee = 5,
    Potion = 6,
    Drop = 7,
    Pause = 8,
    Respawn = 9,
}

/// <summary>
/// Distinguishes unbound slots, keyboard keys, and mouse buttons.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InputBindingKind
{
    None = 0,
    Key = 1,
    MouseButton = 2,
}

/// <summary>
/// A single keyboard key or mouse button binding.
/// </summary>
public readonly record struct InputBinding(InputBindingKind Kind, long Code)
{
    public static readonly InputBinding None = new(InputBindingKind.None, 0);

    [JsonIgnore]
    public bool IsEmpty => Kind == InputBindingKind.None || Code == 0;

    public static InputBinding FromKey(Key key)
    {
        return key == Key.None || key == Key.Unknown
            ? None
            : new InputBinding(InputBindingKind.Key, (long)key);
    }

    public static InputBinding FromMouseButton(MouseButton button)
    {
        return button is MouseButton.Left
            or MouseButton.Right
            or MouseButton.Middle
            or MouseButton.Xbutton1
            or MouseButton.Xbutton2
            ? new InputBinding(InputBindingKind.MouseButton, (long)button)
            : None;
    }

    public bool IsPressed()
    {
        return Kind switch
        {
            InputBindingKind.Key => Code != 0 && Input.IsKeyPressed((Key)Code),
            InputBindingKind.MouseButton => Code != 0 && Input.IsMouseButtonPressed((MouseButton)Code),
            _ => false,
        };
    }

    public string GetDisplayName()
    {
        if (IsEmpty)
        {
            return "—";
        }

        if (Kind == InputBindingKind.MouseButton)
        {
            return (MouseButton)Code switch
            {
                MouseButton.Left => "LMB",
                MouseButton.Right => "RMB",
                MouseButton.Middle => "MMB",
                MouseButton.Xbutton1 => "Mouse 4",
                MouseButton.Xbutton2 => "Mouse 5",
                _ => $"Mouse {Code}",
            };
        }

        if (Kind == InputBindingKind.Key)
        {
            Key key = (Key)Code;
            return key switch
            {
                Key.Space => "Space",
                Key.Escape => "Esc",
                Key.Up => "Up",
                Key.Down => "Down",
                Key.Left => "Left",
                Key.Right => "Right",
                Key.Shift => "Shift",
                Key.Ctrl => "Ctrl",
                Key.Alt => "Alt",
                Key.Tab => "Tab",
                Key.Enter => "Enter",
                Key.KpEnter => "Num Enter",
                Key.Backspace => "Backspace",
                Key.Delete => "Delete",
                Key.Insert => "Insert",
                Key.Home => "Home",
                Key.End => "End",
                Key.Pageup => "PgUp",
                Key.Pagedown => "PgDn",
                Key.Key0 => "0",
                Key.Key1 => "1",
                Key.Key2 => "2",
                Key.Key3 => "3",
                Key.Key4 => "4",
                Key.Key5 => "5",
                Key.Key6 => "6",
                Key.Key7 => "7",
                Key.Key8 => "8",
                Key.Key9 => "9",
                Key.Bracketleft => "[",
                Key.Bracketright => "]",
                Key.Semicolon => ";",
                Key.Apostrophe => "'",
                Key.Comma => ",",
                Key.Period => ".",
                Key.Slash => "/",
                Key.Backslash => "\\",
                Key.Minus => "-",
                Key.Equal => "=",
                Key.Quoteleft => "`",
                _ => FormatKeyFallback(key),
            };
        }

        return "—";
    }

    private static string FormatKeyFallback(Key key)
    {
        string osName = OS.GetKeycodeString(key);
        if (!string.IsNullOrWhiteSpace(osName))
        {
            return osName;
        }

        return key.ToString();
    }
}

/// <summary>
/// Primary and optional secondary binding for one <see cref="BindableAction"/>.
/// </summary>
public readonly record struct ActionBindingPair(InputBinding Primary, InputBinding Secondary)
{
    public bool IsPressed()
    {
        return Primary.IsPressed() || Secondary.IsPressed();
    }

    public string GetShortSummary()
    {
        if (!Primary.IsEmpty && !Secondary.IsEmpty)
        {
            return $"{Primary.GetDisplayName()} / {Secondary.GetDisplayName()}";
        }

        if (!Primary.IsEmpty)
        {
            return Primary.GetDisplayName();
        }

        if (!Secondary.IsEmpty)
        {
            return Secondary.GetDisplayName();
        }

        return "Unbound";
    }
}

/// <summary>
/// Metadata describing a bindable gameplay action for UI display.
/// </summary>
public readonly record struct BindableActionMetadata(
    BindableAction Action,
    string DisplayName,
    string GamepadHint,
    ActionBindingPair DefaultBindings);

/// <summary>
/// Local JSON persistence and runtime lookup for Arcane Gauntlet keybinds (`user://keybinds.json`).
/// Supports keyboard keys and mouse buttons with primary and secondary slots per action.
/// </summary>
public sealed class KeybindStore
{
    public const string DefaultFilePath = "user://keybinds.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly BindableActionMetadata[] ActionDefinitions =
    {
        new(
            BindableAction.MoveUp,
            "Move Up",
            "Left Stick Up",
            new ActionBindingPair(InputBinding.FromKey(Key.W), InputBinding.FromKey(Key.Up))),
        new(
            BindableAction.MoveDown,
            "Move Down",
            "Left Stick Down",
            new ActionBindingPair(InputBinding.FromKey(Key.S), InputBinding.FromKey(Key.Down))),
        new(
            BindableAction.MoveLeft,
            "Move Left",
            "Left Stick Left",
            new ActionBindingPair(InputBinding.FromKey(Key.A), InputBinding.FromKey(Key.Left))),
        new(
            BindableAction.MoveRight,
            "Move Right",
            "Left Stick Right",
            new ActionBindingPair(InputBinding.FromKey(Key.D), InputBinding.FromKey(Key.Right))),
        new(
            BindableAction.Fire,
            "Ranged Attack",
            "RT",
            new ActionBindingPair(InputBinding.FromMouseButton(MouseButton.Left), InputBinding.None)),
        new(
            BindableAction.Melee,
            "Melee Attack",
            "LT / A / RB",
            new ActionBindingPair(InputBinding.FromMouseButton(MouseButton.Right), InputBinding.FromKey(Key.E))),
        new(
            BindableAction.Potion,
            "Use Soul Vial",
            "Y / LB",
            new ActionBindingPair(InputBinding.FromKey(Key.Q), InputBinding.FromKey(Key.Space))),
        new(
            BindableAction.Drop,
            "Drop Item",
            "B / X",
            new ActionBindingPair(InputBinding.FromKey(Key.G), InputBinding.FromKey(Key.R))),
        new(
            BindableAction.Pause,
            "Pause / Menu",
            "Start",
            new ActionBindingPair(InputBinding.FromKey(Key.Escape), InputBinding.None)),
        new(
            BindableAction.Respawn,
            "Respawn",
            "A",
            new ActionBindingPair(InputBinding.FromKey(Key.Space), InputBinding.None)),
    };

    public static IReadOnlyList<BindableActionMetadata> Actions => ActionDefinitions;

    private readonly Dictionary<BindableAction, ActionBindingPair> _bindings = new();

    public string FilePath { get; }

    public event Action? Changed;

    public KeybindStore(string filePath = DefaultFilePath)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath;
        ApplyDefaultsInternal();
    }

    public static BindableActionMetadata GetMetadata(BindableAction action)
    {
        for (int i = 0; i < ActionDefinitions.Length; i++)
        {
            if (ActionDefinitions[i].Action == action)
            {
                return ActionDefinitions[i];
            }
        }

        return ActionDefinitions[0];
    }

    public ActionBindingPair GetBindings(BindableAction action)
    {
        return _bindings.TryGetValue(action, out ActionBindingPair pair)
            ? pair
            : GetMetadata(action).DefaultBindings;
    }

    public InputBinding GetBinding(BindableAction action, bool isSecondary)
    {
        ActionBindingPair pair = GetBindings(action);
        return isSecondary ? pair.Secondary : pair.Primary;
    }

    public bool IsActionPressed(BindableAction action)
    {
        return GetBindings(action).IsPressed();
    }

    public bool IsAnyBoundMouseButtonPressed()
    {
        foreach (ActionBindingPair pair in _bindings.Values)
        {
            if ((pair.Primary.Kind == InputBindingKind.MouseButton && pair.Primary.IsPressed())
                || (pair.Secondary.Kind == InputBindingKind.MouseButton && pair.Secondary.IsPressed()))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Assigns <paramref name="binding"/> to the given action slot, resolving any duplicate binding
    /// on another action (or the opposite slot of the same action), and persists to disk.
    /// Returns the conflicting action that was unbound, if any.
    /// </summary>
    public BindableAction? SetBinding(BindableAction action, bool isSecondary, InputBinding binding)
    {
        BindableAction? clearedConflict = null;

        if (!binding.IsEmpty)
        {
            foreach (BindableActionMetadata meta in ActionDefinitions)
            {
                ActionBindingPair current = GetBindings(meta.Action);
                bool matchPrimary = current.Primary == binding;
                bool matchSecondary = current.Secondary == binding;

                if (!matchPrimary && !matchSecondary)
                {
                    continue;
                }

                if (meta.Action == action)
                {
                    if ((isSecondary && matchSecondary) || (!isSecondary && matchPrimary))
                    {
                        // Already bound to this exact slot.
                        return null;
                    }

                    // Moving binding between primary/secondary on the same action.
                    _bindings[action] = isSecondary
                        ? new ActionBindingPair(InputBinding.None, binding)
                        : new ActionBindingPair(binding, InputBinding.None);
                    NormalizeSlotOrder(action);
                    Save();
                    Changed?.Invoke();
                    return null;
                }

                if (meta.Action != action && !AreActionsMutuallyExclusive(action, meta.Action))
                {
                    continue;
                }

                // Clear conflict from the other action.
                InputBinding newPrimary = matchPrimary ? InputBinding.None : current.Primary;
                InputBinding newSecondary = matchSecondary ? InputBinding.None : current.Secondary;
                _bindings[meta.Action] = new ActionBindingPair(newPrimary, newSecondary);
                NormalizeSlotOrder(meta.Action);
                clearedConflict = meta.Action;
            }
        }

        ActionBindingPair target = GetBindings(action);
        _bindings[action] = isSecondary
            ? new ActionBindingPair(target.Primary, binding)
            : new ActionBindingPair(binding, target.Secondary);

        NormalizeSlotOrder(action);
        Save();
        Changed?.Invoke();
        return clearedConflict;
    }

    /// <summary>
    /// Clears the specified binding slot and persists to disk.
    /// </summary>
    public void ClearBinding(BindableAction action, bool isSecondary)
    {
        SetBinding(action, isSecondary, InputBinding.None);
    }

    /// <summary>
    /// Restores all actions to their default keybinds and persists to disk.
    /// </summary>
    public void ResetToDefaults()
    {
        ApplyDefaultsInternal();
        Save();
        Changed?.Invoke();
    }

    /// <summary>
    /// Loads saved keybinds from disk. Missing or malformed files fall back to defaults.
    /// </summary>
    public void Load()
    {
        ApplyDefaultsInternal();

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

            Dictionary<string, PersistedBindingPair>? loaded =
                JsonSerializer.Deserialize<Dictionary<string, PersistedBindingPair>>(json, SerializerOptions);
            if (loaded == null)
            {
                return;
            }

            foreach (BindableActionMetadata meta in ActionDefinitions)
            {
                if (!loaded.TryGetValue(meta.Action.ToString(), out PersistedBindingPair? entry) || entry == null)
                {
                    continue;
                }

                InputBinding primary = SanitizeBinding(entry.Primary);
                InputBinding secondary = SanitizeBinding(entry.Secondary);
                if (!primary.IsEmpty && primary == secondary)
                {
                    secondary = InputBinding.None;
                }

                _bindings[meta.Action] = new ActionBindingPair(primary, secondary);
                NormalizeSlotOrder(meta.Action);
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"KeybindStore.Load failed for '{FilePath}': {ex.Message}");
            ApplyDefaultsInternal();
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// Persists the current keybind table to disk as formatted JSON.
    /// </summary>
    public bool Save()
    {
        try
        {
            using FileAccess? file = FileAccess.Open(FilePath, FileAccess.ModeFlags.Write);
            if (file == null)
            {
                GD.PushWarning($"KeybindStore.Save could not open '{FilePath}' for writing: {FileAccess.GetOpenError()}");
                return false;
            }

            Dictionary<string, PersistedBindingPair> payload = new(ActionDefinitions.Length);
            foreach (BindableActionMetadata meta in ActionDefinitions)
            {
                ActionBindingPair pair = GetBindings(meta.Action);
                payload[meta.Action.ToString()] = new PersistedBindingPair
                {
                    Primary = pair.Primary,
                    Secondary = pair.Secondary,
                };
            }

            string json = JsonSerializer.Serialize(payload, SerializerOptions);
            file.StoreString(json);
            return true;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"KeybindStore.Save failed for '{FilePath}': {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Builds a concise single-line summary of the active controls for the main menu footer.
    /// </summary>
    public string FormatControlsFooter()
    {
        string moveSummary = FormatMoveSummary();
        string fireSummary = FormatPrimaryOrSecondary(BindableAction.Fire);
        string meleeSummary = GetBindings(BindableAction.Melee).GetShortSummary();
        string potionSummary = FormatPrimaryOrSecondary(BindableAction.Potion);
        string dropSummary = FormatPrimaryOrSecondary(BindableAction.Drop);
        string pauseSummary = FormatPrimaryOrSecondary(BindableAction.Pause);

        return $"{moveSummary} / Left Stick: Move   •   Mouse / Right Stick: Aim   •   " +
            $"{fireSummary} / RT: Ranged   •   {meleeSummary}: Melee   •   " +
            $"{potionSummary}: Soul Vial   •   {dropSummary}: Drop Item   •   {pauseSummary}: Menu";
    }

    private string FormatMoveSummary()
    {
        string up = GetBinding(BindableAction.MoveUp, false).GetDisplayName();
        string left = GetBinding(BindableAction.MoveLeft, false).GetDisplayName();
        string down = GetBinding(BindableAction.MoveDown, false).GetDisplayName();
        string right = GetBinding(BindableAction.MoveRight, false).GetDisplayName();

        if (up.Length == 1 && left.Length == 1 && down.Length == 1 && right.Length == 1)
        {
            return $"{up}{left}{down}{right}";
        }

        return $"{up}/{left}/{down}/{right}";
    }

    private string FormatPrimaryOrSecondary(BindableAction action)
    {
        ActionBindingPair pair = GetBindings(action);
        if (!pair.Primary.IsEmpty)
        {
            return pair.Primary.GetDisplayName();
        }

        if (!pair.Secondary.IsEmpty)
        {
            return pair.Secondary.GetDisplayName();
        }

        return "Unbound";
    }

    private static bool AreActionsMutuallyExclusive(BindableAction a, BindableAction b)
    {
        if (a == b)
        {
            return true;
        }

        // Respawn is only evaluated while fallen on the Solo Continue prompt, so it can safely
        // share a key (such as Space) with live-combat actions while still avoiding Pause/Decline.
        if (a == BindableAction.Respawn || b == BindableAction.Respawn)
        {
            BindableAction other = a == BindableAction.Respawn ? b : a;
            return other == BindableAction.Pause;
        }

        return true;
    }

    private void ApplyDefaultsInternal()
    {
        _bindings.Clear();
        foreach (BindableActionMetadata meta in ActionDefinitions)
        {
            _bindings[meta.Action] = meta.DefaultBindings;
        }
    }

    private void NormalizeSlotOrder(BindableAction action)
    {
        ActionBindingPair pair = GetBindings(action);
        if (pair.Primary.IsEmpty && !pair.Secondary.IsEmpty)
        {
            _bindings[action] = new ActionBindingPair(pair.Secondary, InputBinding.None);
        }
    }

    private static InputBinding SanitizeBinding(InputBinding binding)
    {
        return binding.Kind switch
        {
            InputBindingKind.Key when binding.Code != 0 => InputBinding.FromKey((Key)binding.Code),
            InputBindingKind.MouseButton when binding.Code != 0 => InputBinding.FromMouseButton((MouseButton)binding.Code),
            _ => InputBinding.None,
        };
    }

    private sealed class PersistedBindingPair
    {
        public InputBinding Primary { get; set; } = InputBinding.None;
        public InputBinding Secondary { get; set; } = InputBinding.None;
    }
}
