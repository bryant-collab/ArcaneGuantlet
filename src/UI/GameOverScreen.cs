using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// End-of-run overlay supporting both GAME OVER and VICTORY states.
/// Displays the run summary (player name, hero, floor reached, final score, high-score badge),
/// the updated Local High Score Table, and Play Again / Return to Title / Continue Endless actions.
/// </summary>
public partial class GameOverScreen : Control
{
    public event Action? PlayAgainRequested;
    public event Action? ReturnToTitleRequested;
    public event Action? ContinueEndlessRequested;
    public event Action? HeroStatBoostsRequested;

    private PanelContainer? _modalCard;
    private Label? _bannerLabel;
    private Label? _subtitleLabel;
    private Label? _highScoreBadgeLabel;

    private TextureRect? _heroPortrait;
    private Label? _playerNameLabel;
    private Label? _heroClassLabel;
    private Label? _floorValueLabel;
    private Label? _scoreValueLabel;

    private VBoxContainer? _leaderboardRowsContainer;
    private Button? _heroStatBoostsButton;
    private Button? _continueEndlessButton;
    private Button? _playAgainButton;
    private Button? _returnTitleButton;

    private HighScoreEntry? _currentEntry;
    private HeroClass _currentHeroClass = HeroClass.Grokk;
    private bool _isVictory;
    private bool _isNewTopScore;
    private int _achievedRank = -1;
    private bool _canContinueEndless;
    private bool _allowPlayAgain = true;
    private IReadOnlyList<HighScoreEntry> _leaderboard = Array.Empty<HighScoreEntry>();
    private bool _uiBuilt;

    private static readonly Color BgOverlay = new(0.035f, 0.030f, 0.050f, 0.90f);
    private static readonly Color PanelStone = new(0.105f, 0.098f, 0.135f, 0.98f);
    private static readonly Color PanelRecessed = new(0.075f, 0.070f, 0.098f, 0.96f);
    private static readonly Color BorderBronze = new(0.52f, 0.40f, 0.21f, 0.92f);
    private static readonly Color BorderGold = new(0.90f, 0.74f, 0.36f, 1.0f);
    private static readonly Color BorderCrimson = new(0.76f, 0.20f, 0.20f, 0.98f);
    private static readonly Color TextParchment = new(0.94f, 0.90f, 0.82f, 1.0f);
    private static readonly Color TextMuted = new(0.66f, 0.62f, 0.56f, 1.0f);
    private static readonly Color TextGold = new(0.94f, 0.78f, 0.42f, 1.0f);
    private static readonly Color TextCrimson = new(0.94f, 0.34f, 0.30f, 1.0f);

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        BuildUi();
        _uiBuilt = true;
        ApplyCurrentResultToUi();
    }

    /// <summary>
    /// Populates the screen for a completed run, optionally recording the score into <see cref="HighScoreStore"/>.
    /// </summary>
    public void ShowResult(
        string playerName,
        HeroClass heroClass,
        int floorReached,
        int finalScore,
        bool isVictory,
        bool canContinueEndless = false,
        HighScoreStore? highScoreStore = null,
        bool recordScore = true,
        bool allowPlayAgain = true)
    {
        HighScoreStore store = highScoreStore ?? new HighScoreStore();
        store.Load();

        bool isNewTop = store.IsNewTopScore(finalScore);
        HighScoreEntry entry = HighScoreEntry.Create(playerName, heroClass, floorReached, finalScore, isVictory);
        int rank = recordScore ? store.AddScore(entry) : -1;

        _currentEntry = entry;
        _currentHeroClass = heroClass;
        _isVictory = isVictory;
        _isNewTopScore = isNewTop && rank == 1;
        _achievedRank = rank;
        _canContinueEndless = isVictory && canContinueEndless;
        _allowPlayAgain = allowPlayAgain;
        _leaderboard = new List<HighScoreEntry>(store.Entries);

        Visible = true;
        if (_uiBuilt)
        {
            ApplyCurrentResultToUi();
        }
    }

    /// <summary>
    /// Populates the screen directly from an existing <see cref="HighScoreEntry"/> and leaderboard snapshot.
    /// </summary>
    public void ShowResult(
        HighScoreEntry entry,
        HeroClass heroClass,
        bool isNewTopScore,
        int achievedRank,
        bool canContinueEndless,
        IReadOnlyList<HighScoreEntry> leaderboard)
    {
        ArgumentNullException.ThrowIfNull(entry);

        _currentEntry = entry;
        _currentHeroClass = heroClass;
        _isVictory = entry.Victory;
        _isNewTopScore = isNewTopScore;
        _achievedRank = achievedRank;
        _canContinueEndless = entry.Victory && canContinueEndless;
        _leaderboard = leaderboard ?? Array.Empty<HighScoreEntry>();

        Visible = true;
        if (_uiBuilt)
        {
            ApplyCurrentResultToUi();
        }
    }

    public void UpdateDisplayedScore(int score)
    {
        if (_currentEntry != null)
        {
            _currentEntry = _currentEntry with { Score = Math.Max(0, score) };
        }

        if (_scoreValueLabel != null)
        {
            _scoreValueLabel.Text = Math.Max(0, score).ToString("N0");
        }
    }

    private void BuildUi()
    {
        ColorRect backdrop = new()
        {
            Color = BgOverlay,
            MouseFilter = MouseFilterEnum.Stop,
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        CenterContainer center = new();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);

        _modalCard = CreateStonePanel(PanelStone, BorderCrimson, 3, 28, 22);
        _modalCard.CustomMinimumSize = new Vector2(860, 580);
        center.AddChild(_modalCard);

        VBoxContainer rootCol = new();
        rootCol.AddThemeConstantOverride("separation", 12);
        _modalCard.AddChild(rootCol);

        // Banner + Subtitle + High Score Badge
        VBoxContainer headerBox = new()
        {
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        headerBox.AddThemeConstantOverride("separation", 4);
        rootCol.AddChild(headerBox);

        _bannerLabel = new Label
        {
            Text = "GAME OVER",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _bannerLabel.AddThemeFontSizeOverride("font_size", 42);
        _bannerLabel.AddThemeColorOverride("font_color", TextCrimson);
        _bannerLabel.AddThemeColorOverride("font_outline_color", new Color(0.08f, 0.04f, 0.04f, 1.0f));
        _bannerLabel.AddThemeConstantOverride("outline_size", 5);
        headerBox.AddChild(_bannerLabel);

        _subtitleLabel = new Label
        {
            Text = "Your torch has faded in the depths...",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _subtitleLabel.AddThemeFontSizeOverride("font_size", 15);
        _subtitleLabel.AddThemeColorOverride("font_color", TextMuted);
        headerBox.AddChild(_subtitleLabel);

        _highScoreBadgeLabel = new Label
        {
            Text = string.Empty,
            HorizontalAlignment = HorizontalAlignment.Center,
            Visible = false,
        };
        _highScoreBadgeLabel.AddThemeFontSizeOverride("font_size", 16);
        _highScoreBadgeLabel.AddThemeColorOverride("font_color", TextGold);
        headerBox.AddChild(_highScoreBadgeLabel);

        // Run Summary Strip
        PanelContainer summaryPanel = CreateStonePanel(PanelRecessed, BorderBronze, 2, 16, 12);
        rootCol.AddChild(summaryPanel);

        HBoxContainer summaryRow = new();
        summaryRow.AddThemeConstantOverride("separation", 16);
        summaryPanel.AddChild(summaryRow);

        _heroPortrait = new TextureRect
        {
            CustomMinimumSize = new Vector2(64, 64),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        };
        summaryRow.AddChild(_heroPortrait);

        VBoxContainer identityCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        summaryRow.AddChild(identityCol);

        _playerNameLabel = new Label
        {
            Text = "Hero",
        };
        _playerNameLabel.AddThemeFontSizeOverride("font_size", 22);
        _playerNameLabel.AddThemeColorOverride("font_color", TextParchment);
        identityCol.AddChild(_playerNameLabel);

        _heroClassLabel = new Label
        {
            Text = "Grokk — Troll Berserker",
        };
        _heroClassLabel.AddThemeFontSizeOverride("font_size", 14);
        _heroClassLabel.AddThemeColorOverride("font_color", TextMuted);
        identityCol.AddChild(_heroClassLabel);

        summaryRow.AddChild(BuildStatTile("FLOOR REACHED", out _floorValueLabel));
        summaryRow.AddChild(BuildStatTile("FINAL SCORE", out _scoreValueLabel, isGold: true));

        // High Score Table
        Label tableTitle = new()
        {
            Text = "LOCAL HIGH SCORES",
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        tableTitle.AddThemeFontSizeOverride("font_size", 15);
        tableTitle.AddThemeColorOverride("font_color", TextGold);
        rootCol.AddChild(tableTitle);

        HBoxContainer tableHeader = CreateScoreRow("#", "PLAYER", "HERO", "FLOOR", "SCORE", "OUTCOME", TextGold, isHeader: true);
        rootCol.AddChild(tableHeader);

        HSeparator sep = new();
        rootCol.AddChild(sep);

        ScrollContainer scroll = new()
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 210),
        };
        rootCol.AddChild(scroll);

        _leaderboardRowsContainer = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _leaderboardRowsContainer.AddThemeConstantOverride("separation", 5);
        scroll.AddChild(_leaderboardRowsContainer);

        // Action Buttons
        HBoxContainer buttonsRow = new()
        {
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        buttonsRow.AddThemeConstantOverride("separation", 14);
        rootCol.AddChild(buttonsRow);

        _heroStatBoostsButton = CreateStyledButton("HERO STAT BOOSTS", isPrimary: true);
        _heroStatBoostsButton.CustomMinimumSize = new Vector2(210, 44);
        _heroStatBoostsButton.Visible = false;
        _heroStatBoostsButton.Pressed += () => HeroStatBoostsRequested?.Invoke();
        buttonsRow.AddChild(_heroStatBoostsButton);

        _continueEndlessButton = CreateStyledButton("CONTINUE ENDLESS", isPrimary: true);
        _continueEndlessButton.CustomMinimumSize = new Vector2(220, 44);
        _continueEndlessButton.Visible = false;
        _continueEndlessButton.Pressed += () => ContinueEndlessRequested?.Invoke();
        buttonsRow.AddChild(_continueEndlessButton);

        _playAgainButton = CreateStyledButton("PLAY AGAIN", isPrimary: true);
        _playAgainButton.CustomMinimumSize = new Vector2(190, 44);
        _playAgainButton.Pressed += () => PlayAgainRequested?.Invoke();
        buttonsRow.AddChild(_playAgainButton);

        _returnTitleButton = CreateStyledButton("RETURN TO TITLE");
        _returnTitleButton.CustomMinimumSize = new Vector2(210, 44);
        _returnTitleButton.Pressed += () => ReturnToTitleRequested?.Invoke();
        buttonsRow.AddChild(_returnTitleButton);
    }

    private void ApplyCurrentResultToUi()
    {
        if (_modalCard == null || _bannerLabel == null || _subtitleLabel == null || _highScoreBadgeLabel == null)
        {
            return;
        }

        Color accentBorder = _isVictory ? BorderGold : BorderCrimson;
        _modalCard.AddThemeStyleboxOverride("panel", CreateStyleBox(PanelStone, accentBorder, 3, 28, 22));

        _bannerLabel.Text = _isVictory ? "VICTORY!" : "GAME OVER";
        _bannerLabel.AddThemeColorOverride("font_color", _isVictory ? TextGold : TextCrimson);

        _subtitleLabel.Text = _isVictory
            ? "The Bone Dragon has fallen — the Arcane Gauntlet is conquered!"
            : "Your torch has faded in the depths of the Gauntlet.";

        if (_isNewTopScore)
        {
            _highScoreBadgeLabel.Text = "★ NEW #1 HIGH SCORE! ★";
            _highScoreBadgeLabel.Visible = true;
        }
        else if (_achievedRank > 0)
        {
            _highScoreBadgeLabel.Text = $"★ RANK #{_achievedRank} ON THE HIGH SCORE TABLE ★";
            _highScoreBadgeLabel.Visible = true;
        }
        else
        {
            _highScoreBadgeLabel.Visible = false;
        }

        HeroProfile profile = HeroData.GetProfile(_currentHeroClass);
        if (_heroPortrait != null)
        {
            _heroPortrait.Texture = LoadTextureSafe(profile.PortraitSpritePath);
        }

        if (_playerNameLabel != null)
        {
            _playerNameLabel.Text = _currentEntry?.PlayerName ?? MatchConfig.DefaultPlayerName;
        }

        if (_heroClassLabel != null)
        {
            _heroClassLabel.Text = $"{profile.DisplayName} — {profile.Title}";
            _heroClassLabel.AddThemeColorOverride("font_color", profile.PlayerColor with { A = 1.0f });
        }

        if (_floorValueLabel != null)
        {
            _floorValueLabel.Text = $"Floor {_currentEntry?.FloorReached ?? 1}";
        }

        if (_scoreValueLabel != null)
        {
            _scoreValueLabel.Text = (_currentEntry?.Score ?? 0).ToString("N0");
        }

        if (_heroStatBoostsButton != null)
        {
            _heroStatBoostsButton.Visible = _isVictory;
        }

        if (_continueEndlessButton != null)
        {
            _continueEndlessButton.Visible = _canContinueEndless;
        }

        if (_playAgainButton != null)
        {
            _playAgainButton.Visible = _allowPlayAgain;
        }

        PopulateLeaderboardRows();
    }

    private void PopulateLeaderboardRows()
    {
        if (_leaderboardRowsContainer == null)
        {
            return;
        }

        foreach (Node child in _leaderboardRowsContainer.GetChildren())
        {
            child.QueueFree();
        }

        if (_leaderboard.Count == 0)
        {
            Label empty = new()
            {
                Text = "No high scores recorded yet.",
                HorizontalAlignment = HorizontalAlignment.Center,
                CustomMinimumSize = new Vector2(0, 80),
            };
            empty.AddThemeFontSizeOverride("font_size", 14);
            empty.AddThemeColorOverride("font_color", TextMuted);
            _leaderboardRowsContainer.AddChild(empty);
            return;
        }

        for (int i = 0; i < _leaderboard.Count; i++)
        {
            HighScoreEntry entry = _leaderboard[i];
            bool isCurrent = _currentEntry != null && entry.Equals(_currentEntry);
            Color rowText = isCurrent || i == 0 ? TextGold : TextParchment;
            Color rowBg = isCurrent
                ? new Color(0.22f, 0.17f, 0.09f, 0.92f)
                : i % 2 == 0
                    ? PanelRecessed
                    : new Color(0.09f, 0.085f, 0.12f, 0.85f);
            Color rowBorder = isCurrent
                ? BorderGold
                : new Color(0.28f, 0.23f, 0.16f, 0.45f);

            PanelContainer rowPanel = CreateStonePanel(rowBg, rowBorder, isCurrent ? 2 : 1, 10, 5);
            rowPanel.AddChild(CreateScoreRow(
                $"#{i + 1}",
                isCurrent ? $"{entry.PlayerName} (You)" : entry.PlayerName,
                entry.HeroClass,
                $"Floor {entry.FloorReached}",
                entry.Score.ToString("N0"),
                entry.Victory ? "VICTORY" : "FALLEN",
                rowText,
                isHeader: false));
            _leaderboardRowsContainer.AddChild(rowPanel);
        }
    }

    private static Control BuildStatTile(string caption, out Label valueLabel, bool isGold = false)
    {
        PanelContainer tile = CreateStonePanel(new Color(0.09f, 0.085f, 0.12f, 0.92f), BorderBronze, 1, 14, 8);
        tile.CustomMinimumSize = new Vector2(150, 0);

        VBoxContainer col = new()
        {
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        col.AddThemeConstantOverride("separation", 2);
        tile.AddChild(col);

        Label capLbl = new()
        {
            Text = caption,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        capLbl.AddThemeFontSizeOverride("font_size", 11);
        capLbl.AddThemeColorOverride("font_color", TextMuted);
        col.AddChild(capLbl);

        valueLabel = new Label
        {
            Text = "0",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        valueLabel.AddThemeFontSizeOverride("font_size", 22);
        valueLabel.AddThemeColorOverride("font_color", isGold ? TextGold : TextParchment);
        col.AddChild(valueLabel);

        return tile;
    }

    private static HBoxContainer CreateScoreRow(
        string rank,
        string name,
        string hero,
        string floor,
        string score,
        string outcome,
        Color textColor,
        bool isHeader)
    {
        HBoxContainer row = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        row.AddThemeConstantOverride("separation", 10);

        int fontSize = isHeader ? 12 : 14;
        row.AddChild(MakeCell(rank, 48, textColor, fontSize, HorizontalAlignment.Left));
        row.AddChild(MakeCell(name, 200, textColor, fontSize, HorizontalAlignment.Left, expand: true));
        row.AddChild(MakeCell(hero, 110, textColor, fontSize, HorizontalAlignment.Left));
        row.AddChild(MakeCell(floor, 90, textColor, fontSize, HorizontalAlignment.Right));
        row.AddChild(MakeCell(score, 120, isHeader ? textColor : TextGold, fontSize, HorizontalAlignment.Right));
        row.AddChild(MakeCell(outcome, 90, outcome == "VICTORY" ? TextGold : TextMuted, fontSize, HorizontalAlignment.Right));
        return row;
    }

    private static Label MakeCell(string text, float minWidth, Color color, int fontSize, HorizontalAlignment align, bool expand = false)
    {
        Label lbl = new()
        {
            Text = text,
            CustomMinimumSize = new Vector2(minWidth, 0),
            HorizontalAlignment = align,
            SizeFlagsHorizontal = expand ? SizeFlags.ExpandFill : SizeFlags.ShrinkBegin,
            ClipText = true,
        };
        lbl.AddThemeFontSizeOverride("font_size", fontSize);
        lbl.AddThemeColorOverride("font_color", color);
        return lbl;
    }

    private static Texture2D? LoadTextureSafe(string resourcePath)
    {
        if (string.IsNullOrWhiteSpace(resourcePath) || !ResourceLoader.Exists(resourcePath))
        {
            return null;
        }

        return ResourceLoader.Load<Texture2D>(resourcePath);
    }

    private static PanelContainer CreateStonePanel(Color fill, Color border, int borderWidth, int padX, int padY)
    {
        PanelContainer panel = new();
        panel.AddThemeStyleboxOverride("panel", CreateStyleBox(fill, border, borderWidth, padX, padY));
        return panel;
    }

    private static StyleBoxFlat CreateStyleBox(Color fill, Color border, int borderWidth, int padX, int padY)
    {
        return new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = border,
            BorderWidthLeft = borderWidth,
            BorderWidthTop = borderWidth,
            BorderWidthRight = borderWidth,
            BorderWidthBottom = borderWidth,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
            ContentMarginLeft = padX,
            ContentMarginRight = padX,
            ContentMarginTop = padY,
            ContentMarginBottom = padY,
        };
    }

    private static Button CreateStyledButton(string text, bool isPrimary = false)
    {
        Color normalFill = isPrimary
            ? new Color(0.24f, 0.18f, 0.09f, 0.98f)
            : new Color(0.14f, 0.13f, 0.18f, 0.96f);

        Color hoverFill = isPrimary
            ? new Color(0.34f, 0.25f, 0.12f, 1.0f)
            : new Color(0.20f, 0.18f, 0.25f, 1.0f);

        Color border = isPrimary ? BorderGold : BorderBronze;

        Button btn = new()
        {
            Text = text,
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        btn.AddThemeFontSizeOverride("font_size", 16);
        btn.AddThemeColorOverride("font_color", isPrimary ? TextGold : TextParchment);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(normalFill, border, 2, 16, 8));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(hoverFill, BorderGold, 2, 16, 8));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 2, 16, 8));
        return btn;
    }
}
