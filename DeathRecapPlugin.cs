using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Media;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ExileCore;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.Elements;
using ExileCore.PoEMemory.Elements.InventoryElements;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using ImGuiNET;
using Newtonsoft.Json;

namespace DeathRecap;

public class DeathRecapPlugin : BaseSettingsPlugin<DeathRecapSettings>
{
    private readonly List<TickSnapshot> _ringBuffer = new(320);
    private readonly List<HitAttackerSample> _hitAttackerBuffer = new(40);
    private readonly List<DeathRecord> _history = new();

    private Dictionary<string, int> _baselineMapStats = new(StringComparer.OrdinalIgnoreCase);
    private bool _baselineCaptured;
    private uint _lastRecordedRunsAreaHash;
    private List<MapModEntry> _currentMapMods = new();
    private List<MapModEntry> _currentAltarMods = new();
    private Dictionary<string, int> _mapModDeathCounts = new(StringComparer.OrdinalIgnoreCase);

    // Character-specific Map Crafting Profile & Batch Counters
    private string _activeCharName = "Default";
    private CharacterMapProfile _mapProfile = new();
    private BuildAnalysisReport _lastBuildScan;
    private int _visibleJuicyMaps;
    private int _visibleSafeMaps;
    private int _visiblePrepMaps;
    private int _visibleLowQpMaps;
    private int _visibleCautionMaps;
    private int _visibleRerollMaps;
    private int _visibleBrickedMaps;

    // Craft STOP-SAFE live state (detects when hovered map rolls into Safe/Juicy!)
    private long _lastHoverMapAddr;
    private MapCraftVerdict _lastHoverMapVerdict = MapCraftVerdict.Safe;
    private double _craftStopBannerUntil;
    private string _craftStopBannerText = "";

    // Death Spot & Killer Highlight (Feature 2)
    private uint _lastDeathAreaHash;
    private Vector3 _lastDeathWorldPos;
    private bool _hasDeathSpot;
    private readonly HashSet<uint> _lastDeathKillerIds = new();

    // XP Tracker & Map Run Log
    private readonly XpTracker _xpTracker = new();
    private double _lastXpPollTime;

    // Live Bomb / Hazard Alert (Feature 3) & Live Degen Alert
    private readonly List<string> _activeBombs = new();
    private double _lastBombScanTime;
    private double _lastBombSoundTime = -999;
    private string _liveDegenText = "";
    private double _liveDegenUntil;

    // Timers & state
    private double _lastSampleTime;
    private double _lastMapPollTime;
    private double _lastHitScanTime;
    private double _lastSafetyCheckTime;
    private double _lastNearDeathTime = -999;

    private bool _wasAlive;
    private bool _recordedCurrentDeath;
    private bool _showWindow;
    private int _selectedIndex = -1;
    private bool _filterDeathsOnly;
    private bool _statsActiveCharOnly = true;
    private string _toastText = "";
    private double _toastUntil;
    private string _historyPath = "";
    private string _screenshotsDir = "";

    private bool _everSawAg;
    private bool _everSawSentinel;
    private readonly List<string> _liveSafetyWarnings = new();

    private static readonly Vector4 ColRed = new(1f, 0.32f, 0.32f, 1f);
    private static readonly Vector4 ColOrange = new(1f, 0.65f, 0.22f, 1f);
    private static readonly Vector4 ColYellow = new(1f, 0.90f, 0.35f, 1f);
    private static readonly Vector4 ColGreen = new(0.35f, 0.92f, 0.48f, 1f);
    private static readonly Vector4 ColCyan = new(0.35f, 0.85f, 1f, 1f);
    private static readonly Vector4 ColPurple = new(0.82f, 0.45f, 1f, 1f);
    private static readonly Vector4 ColGold = new(1f, 0.84f, 0.10f, 1f);
    private static readonly Vector4 ColWhite = new(0.92f, 0.95f, 1f, 1f);
    private static readonly Vector4 ColGray = new(0.70f, 0.74f, 0.80f, 1f);

    private static readonly (string Token, string Label)[] BombRules =
    {
        ("Volatile", "VOLATILE CORE"),
        ("DetonateDead", "DETONATE DEAD"),
        ("CorpseExplosion", "CORPSE EXPLOSION"),
        ("LightningMirage", "LIGHTNING MIRAGE"),
        ("ManaSiphoner", "MANA SIPHONER"),
        ("BearTrap", "BEAR TRAP"),
        ("Meteor", "METEOR"),
        ("SearingExarch", "EXARCH HAZARD"),
        ("ShaperBeam", "SHAPER BEAM"),
        ("StormCall", "STORM CALL"),
    };

    public override bool Initialise()
    {
        Name = "DeathRecap";
        Loc.Refresh(Settings.Language.Value);
        _historyPath = Path.Combine(ConfigDirectory, "death_history.json");
        _screenshotsDir = Path.Combine(ConfigDirectory, "screenshots");
        LoadHistory();
        RebuildModDeathStats();
        LoadCharacterMapProfile("Default");
        _xpTracker.Initialize(ConfigDirectory);
        Settings.ResetToDefaults.OnPressed += () =>
        {
            Settings.ApplyDefaults();
            Loc.Refresh(Settings.Language.Value, GameController?.Area?.CurrentArea?.DisplayName);
            ShowToast(Loc.T("All settings reset to defaults!", "Все настройки сброшены по умолчанию!"));
        };
        return true;
    }

    public override void AreaChange(AreaInstance area)
    {
        Loc.Refresh(Settings.Language.Value, area?.DisplayName ?? area?.Name);
        _ringBuffer.Clear();
        _hitAttackerBuffer.Clear();
        _liveSafetyWarnings.Clear();
        _activeBombs.Clear();
        _wasAlive = false;
        _recordedCurrentDeath = false;
        _baselineMapStats.Clear();
        _baselineCaptured = false;
        _currentMapMods.Clear();
        _currentAltarMods.Clear();
        EnsureCharacterProfileLoaded();
        PollMapAndAltarMods();

        bool isCombat = area != null && !area.IsTown && !area.IsHideout && !area.IsPeaceful;
        var hash = GameController.IngameState?.Data?.CurrentAreaHash ?? 0;
        var nowSec = GameController.ElapsedMs / 1000.0;
        _xpTracker.OnAreaChange(_activeCharName, area?.DisplayName ?? area?.Name ?? "Area", area?.RealLevel ?? 0, hash, isCombat, nowSec);
    }

    public override Job Tick()
    {
        try
        {
            return TickInternal();
        }
        catch
        {
            return null;
        }
    }

    private Job TickInternal()
    {
        if (!Settings.Enable.Value) return null;

        if (Settings.ToggleWindowHotkey.PressedOnce())
            _showWindow = !_showWindow;

        if (!GameController.InGame || GameController.IsLoading) return null;

        Loc.Refresh(Settings.Language.Value, GameController.Area?.CurrentArea?.DisplayName);
        EnsureCharacterProfileLoaded();

        var area = GameController.Area?.CurrentArea;
        bool isCombatArea = area != null && !area.IsTown && !area.IsHideout && !area.IsPeaceful;
        var nowSecGlobal = GameController.ElapsedMs / 1000.0;

        // Update XP Tracker every 0.5s (both in maps and hideout)
        if (nowSecGlobal - _lastXpPollTime >= 0.5)
        {
            _lastXpPollTime = nowSecGlobal;
            try
            {
                var pComp = GameController.Player?.GetComponent<Player>();
                if (pComp != null && pComp.Level > 0)
                    _xpTracker.Update(pComp.Level, pComp.XP, isCombatArea, nowSecGlobal, Settings.LowXpStallSeconds.Value);
            }
            catch { /* safe ignore */ }
        }

        if (!isCombatArea)
        {
            _wasAlive = false;
            _recordedCurrentDeath = false;
            _liveSafetyWarnings.Clear();
            _activeBombs.Clear();
            return null;
        }

        var player = GameController.Player;
        if (player == null || !player.IsValid) return null;

        var life = player.GetComponent<Life>();
        if (life == null || life.MaxHP <= 0) return null;

        var nowSec = GameController.ElapsedMs / 1000.0;
        var isDead = player.IsDead || life.CurHP <= 0;

        // Re-poll MapStats every 2.5s to catch Eater/Exarch Altars mid-map
        if (nowSec - _lastMapPollTime >= 2.5)
        {
            _lastMapPollTime = nowSec;
            PollMapAndAltarMods();
        }

        // Feature 3: Live Bomb / Hazard scan every 150ms in combat
        if (!isDead && Settings.ShowBombAlerts.Value && nowSec - _lastBombScanTime >= 0.15)
        {
            _lastBombScanTime = nowSec;
            ScanNearbyBombs(nowSec);
        }
        else if (isDead)
        {
            _activeBombs.Clear();
        }

        // Sample black box at ~20 Hz (every 50 ms)
        if (nowSec - _lastSampleTime >= 0.05 || isDead)
        {
            _lastSampleTime = nowSec;
            var prevSnap = _ringBuffer.Count > 0 ? _ringBuffer[^1] : null;
            var snap = CaptureTickSnapshot(player, life, nowSec);
            _ringBuffer.Add(snap);

            var cutoff = nowSec - Math.Max(3, Settings.HistoryWindowSec.Value);
            while (_ringBuffer.Count > 0 && _ringBuffer[0].TimeSec < cutoff)
                _ringBuffer.RemoveAt(0);
            while (_hitAttackerBuffer.Count > 0 && _hitAttackerBuffer[0].TimeSec < cutoff)
                _hitAttackerBuffer.RemoveAt(0);

            if (prevSnap != null && nowSec - _lastHitScanTime >= 0.12)
            {
                var lost = Math.Max(0, prevSnap.Pool - snap.Pool);
                var pctLost = (float)lost / snap.MaxPool * 100f;
                if (pctLost >= 12f || isDead)
                {
                    _lastHitScanTime = nowSec;
                    CaptureSpikeAttackers(nowSec);
                }
            }

            if (!isDead && Settings.ShowLiveSafetyAlerts.Value && nowSec - _lastSafetyCheckTime >= 0.35)
            {
                _lastSafetyCheckTime = nowSec;
                UpdateLiveSafetyAlerts(snap);
            }

            if (!isDead && Settings.ShowLiveDegenAlert.Value)
                UpdateLiveDegenDetector(nowSec, snap);

            if (!isDead)
            {
                _wasAlive = true;
                _recordedCurrentDeath = false;

                if (Settings.RecordNearDeaths.Value &&
                    nowSec - _lastNearDeathTime >= Settings.NearDeathCooldownSec.Value &&
                    snap.PoolPct <= Settings.NearDeathThresholdPct.Value)
                {
                    var hadHealthyPool = _ringBuffer.Any(s => nowSec - s.TimeSec <= 2.5 && s.PoolPct >= 60f);
                    if (hadHealthyPool)
                    {
                        _lastNearDeathTime = nowSec;
                        PollMapAndAltarMods();
                        var ndRec = BuildDeathRecord(player, life, isNearDeath: true);
                        SaveRecord(ndRec);
                    }
                }
            }
            else if (_wasAlive && !_recordedCurrentDeath)
            {
                _recordedCurrentDeath = true;
                _wasAlive = false;
                _liveSafetyWarnings.Clear();
                _activeBombs.Clear();

                PollMapAndAltarMods();
                var deathRec = BuildDeathRecord(player, life, isNearDeath: false);

                // Feature 2: Save Death Spot & Killer Entity IDs for portal re-entry highlight
                _lastDeathAreaHash = GameController.IngameState?.Data?.CurrentAreaHash ?? 0;
                _lastDeathWorldPos = player.PosNum;
                _hasDeathSpot = _lastDeathAreaHash != 0;
                _lastDeathKillerIds.Clear();
                foreach (var a in deathRec.CaughtAttackers)
                    if (a.EntityId != 0) _lastDeathKillerIds.Add(a.EntityId);
                foreach (var t in deathRec.NearbyThreats.Take(3))
                    if (t.EntityId != 0 && (t.Rarity == "Unique" || t.Rarity == "Rare"))
                        _lastDeathKillerIds.Add(t.EntityId);

                if (Settings.AutoScreenshotOnDeath.Value)
                    deathRec.ScreenshotPath = CaptureDeathScreenshotAsync();

                SaveRecord(deathRec);

                if (Settings.AutoOpenOnDeath.Value)
                {
                    _showWindow = true;
                    _selectedIndex = 0;
                }
            }
        }

        return null;
    }

    public override void Render()
    {
        try
        {
            RenderInternal();
        }
        catch { /* never crash ExileApi render loop */ }
    }

    private void RenderInternal()
    {
        if (!Settings.Enable.Value || !GameController.InGame) return;

        if (Settings.ShowDeathSpotAndKiller.Value)
            RenderDeathSpotAndKillerMarkers();

        if (Settings.ShowAltarWarnings.Value)
            RenderEldritchAltarWarnings();

        if (Settings.HighlightMapsInStashAndInv.Value)
            RenderStashAndInventoryMapHighlights();

        if (Settings.ShowCraftBatchBar.Value)
            RenderCraftBatchBar();

        if (Settings.ShowHoveredMapTooltip.Value)
            RenderHoveredMapVerdict();

        if (GameController.ElapsedMs / 1000.0 < _craftStopBannerUntil)
            RenderCraftStopBanner();

        if (Settings.ShowXpHud.Value)
            RenderXpHud();

        if (Settings.ShowMapRiskBanner.Value)
            RenderMapRiskBanner();

        if (Settings.ShowLiveSafetyAlerts.Value && _liveSafetyWarnings.Count > 0)
            RenderLiveSafetyBanner();

        if (Settings.ShowBombAlerts.Value && _activeBombs.Count > 0)
            RenderBombAlertBanner();

        if (Settings.ShowLiveDegenAlert.Value && GameController.ElapsedMs / 1000.0 < _liveDegenUntil && !string.IsNullOrEmpty(_liveDegenText))
            RenderLiveDegenBanner();

        if (_showWindow)
            RenderMainWindow();
    }

    private void EnsureCharacterProfileLoaded()
    {
        try
        {
            var pComp = GameController.Player?.GetComponent<Player>();
            var charName = pComp?.PlayerName;
            if (!string.IsNullOrWhiteSpace(charName) && !string.Equals(charName, _activeCharName, StringComparison.Ordinal))
            {
                LoadCharacterMapProfile(charName);
            }
        }
        catch { /* safe ignore */ }
    }

    private string GetProfilePath(string charName)
    {
        var safe = string.Concat(charName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return Path.Combine(ConfigDirectory, $"map_profile_{safe}.json");
    }

    private void LoadCharacterMapProfile(string charName)
    {
        _activeCharName = string.IsNullOrWhiteSpace(charName) ? "Default" : charName;
        var path = GetProfilePath(_activeCharName);
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonConvert.DeserializeObject<CharacterMapProfile>(File.ReadAllText(path));
                if (loaded != null)
                {
                    _mapProfile = loaded;
                    _mapProfile.CharacterName = _activeCharName;
                    _mapProfile.BannedRuleIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    _mapProfile.ModMapRuns ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    RebuildModDeathStats();
                    return;
                }
            }
        }
        catch { /* ignore */ }

        _mapProfile = new CharacterMapProfile { CharacterName = _activeCharName };
        if (GameController?.Player != null && GameController.Player.IsValid)
            _lastBuildScan = BuildAnalyzer.AnalyzeAndConfigure(GameController, _mapProfile, strictXpMode: false);
        else
            MapCrafter.ApplyPresetGuardianBlock(_mapProfile);
        RebuildModDeathStats();
        SaveCharacterMapProfile();
    }

    private void SaveCharacterMapProfile()
    {
        try
        {
            var path = GetProfilePath(_activeCharName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonConvert.SerializeObject(_mapProfile, Formatting.Indented));
        }
        catch { /* ignore */ }
    }

    private void ScanNearbyBombs(double nowSec)
    {
        _activeBombs.Clear();
        try
        {
            var byType = GameController.EntityListWrapper?.ValidEntitiesByType;
            if (byType == null) return;

            var maxDist = Settings.BombAlertRadius.Value;
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void CheckList(EntityType type)
            {
                if (!byType.TryGetValue(type, out var entities)) return;
                foreach (var e in entities)
                {
                    if (e == null || !e.IsValid || e.DistancePlayer > maxDist) continue;
                    var meta = e.Metadata ?? "";
                    foreach (var (tok, label) in BombRules)
                    {
                        if (meta.Contains(tok, StringComparison.OrdinalIgnoreCase))
                        {
                            var msg = $"{label} (dist {e.DistancePlayer:F0})";
                            if (found.Add(label))
                                _activeBombs.Add(msg);
                            break;
                        }
                    }
                }
            }

            CheckList(EntityType.Effect);
            CheckList(EntityType.Monster);

            if (_activeBombs.Count > 0 && Settings.BombAlertSound.Value && nowSec - _lastBombSoundTime >= 2.5)
            {
                _lastBombSoundTime = nowSec;
                try { SystemSounds.Exclamation.Play(); } catch { /* ignore */ }
            }
        }
        catch { /* safe ignore */ }
    }

    private void RenderEldritchAltarWarnings()
    {
        try
        {
            var labels = GameController.IngameState?.IngameUi?.ItemsOnGroundLabelElement?.LabelsOnGround;
            if (labels == null || labels.Count == 0) return;

            var dl = ImGui.GetBackgroundDrawList();
            foreach (var lbl in labels)
            {
                if (lbl?.ItemOnGround == null || lbl.Label == null || !lbl.Label.IsVisible) continue;
                var meta = lbl.ItemOnGround.Metadata ?? "";
                if (!meta.Contains("TangleAltar", StringComparison.OrdinalIgnoreCase) &&
                    !meta.Contains("CleansingFireAltar", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Each altar has 2 option panels (usually Children[0] and Children[1] or nested text blocks)
                var optionElements = new List<ExileCore.PoEMemory.Element>();
                CollectAltarOptionPanels(lbl.Label, optionElements, 0);

                foreach (var optEl in optionElements)
                {
                    if (!optEl.IsVisible) continue;
                    var rect = optEl.GetClientRect();
                    if (rect.Width < 80 || rect.Height < 25) continue;

                    var txt = CollectAllText(optEl, 0);
                    if (string.IsNullOrWhiteSpace(txt)) continue;

                    var (risk, reasons) = MapModCatalog.EvaluateAltarText(txt);
                    Vector4 col = risk switch
                    {
                        ModRiskLevel.Critical => ColRed,
                        ModRiskLevel.High => ColOrange,
                        ModRiskLevel.Medium => ColYellow,
                        _ => ColGreen
                    };
                    uint uCol = ImGui.ColorConvertFloat4ToU32(col);
                    uint uBg = ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.06f, 0.10f, 0.90f));

                    var p1 = new Vector2(rect.Left, rect.Top);
                    var p2 = new Vector2(rect.Right, rect.Bottom);
                    dl.AddRect(p1, p2, uCol, 3f);
                    if (risk >= ModRiskLevel.High)
                        dl.AddRect(p1 + new Vector2(1, 1), p2 - new Vector2(1, 1), uCol, 3f);

                    string badge = risk >= ModRiskLevel.High
                        ? $"[ОПАСНО!] {string.Join(" | ", reasons.Take(2))}"
                        : (risk == ModRiskLevel.Medium ? $"[ОСТОРОЖНО] {string.Join(" | ", reasons.Take(1))}" : "[БЕЗОПАСНО]");
                    var ts = ImGui.CalcTextSize(badge);
                    var tp = new Vector2(rect.Left, Math.Max(4, rect.Top - ts.Y - 4));
                    dl.AddRectFilled(tp - new Vector2(4, 2), tp + ts + new Vector2(4, 2), uBg, 3f);
                    dl.AddText(tp, uCol, badge);
                }
            }
        }
        catch { /* safe ignore */ }
    }

    private static void CollectAltarOptionPanels(ExileCore.PoEMemory.Element el, List<ExileCore.PoEMemory.Element> results, int depth)
    {
        if (el == null || depth > 4) return;
        var children = el.Children;
        if (children == null || children.Count == 0) return;

        // Altar root typically has 2 sibling option containers of similar width (>140px)
        if (children.Count == 2 && depth <= 2)
        {
            var r0 = children[0].GetClientRect();
            var r1 = children[1].GetClientRect();
            if (r0.Width > 120 && r1.Width > 120 && r0.Height > 30 && r1.Height > 30)
            {
                results.Add(children[0]);
                results.Add(children[1]);
                return;
            }
        }
        foreach (var ch in children)
            CollectAltarOptionPanels(ch, results, depth + 1);
    }

    private static string CollectAllText(ExileCore.PoEMemory.Element el, int depth)
    {
        if (el == null || depth > 5) return "";
        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrWhiteSpace(el.Text))
            sb.AppendLine(el.Text);
        if (el.Children != null)
        {
            foreach (var ch in el.Children)
                sb.Append(CollectAllText(ch, depth + 1));
        }
        return sb.ToString();
    }

    private void RenderDeathSpotAndKillerMarkers()
    {
        if (!_hasDeathSpot) return;
        var curHash = GameController.IngameState?.Data?.CurrentAreaHash ?? 0;
        if (curHash == 0 || curHash != _lastDeathAreaHash) return;

        var cam = GameController.IngameState?.Camera;
        if (cam == null) return;

        var dl = ImGui.GetBackgroundDrawList();

        // 1. Draw Death Spot marker
        try
        {
            var scr = cam.WorldToScreen(_lastDeathWorldPos);
            if (scr.X > 10 && scr.Y > 10 && scr.X < cam.Width - 10 && scr.Y < cam.Height - 10)
            {
                var p = new Vector2(scr.X, scr.Y);
                uint colRed = ImGui.ColorConvertFloat4ToU32(ColRed);
                uint colBg = ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.08f, 0.12f, 0.85f));
                dl.AddCircle(p, 16f, colRed, 24, 2.5f);
                dl.AddLine(p + new Vector2(-10, -10), p + new Vector2(10, 10), colRed, 2.5f);
                dl.AddLine(p + new Vector2(10, -10), p + new Vector2(-10, 10), colRed, 2.5f);
                var label = "DEATH SPOT";
                var ts = ImGui.CalcTextSize(label);
                var tp = p + new Vector2(-ts.X / 2f, -34f);
                dl.AddRectFilled(tp - new Vector2(4, 2), tp + ts + new Vector2(4, 2), colBg, 3f);
                dl.AddText(tp, colRed, label);
            }
        }
        catch { /* ignore */ }

        // 2. Highlight still-alive killer/suspect Rare/Unique mobs
        if (_lastDeathKillerIds.Count == 0) return;
        try
        {
            var byType = GameController.EntityListWrapper?.ValidEntitiesByType;
            if (byType == null || !byType.TryGetValue(EntityType.Monster, out var monsters)) return;

            uint colOrange = ImGui.ColorConvertFloat4ToU32(ColOrange);
            uint colBg = ImGui.ColorConvertFloat4ToU32(new Vector4(0.15f, 0.04f, 0.04f, 0.88f));

            foreach (var e in monsters)
            {
                if (e == null || !e.IsValid || !e.IsAlive || !e.IsHostile) continue;
                if (!_lastDeathKillerIds.Contains(e.Id)) continue;

                var scr = cam.WorldToScreen(e.PosNum);
                if (scr.X < 10 || scr.Y < 10 || scr.X > cam.Width - 10 || scr.Y > cam.Height - 10) continue;

                var p = new Vector2(scr.X, scr.Y);
                dl.AddCircle(p, 24f, colOrange, 28, 3.0f);
                var tag = $"[!] KILLER: {e.RenderName}";
                var ts = ImGui.CalcTextSize(tag);
                var tp = p + new Vector2(-ts.X / 2f, -44f);
                dl.AddRectFilled(tp - new Vector2(5, 2), tp + ts + new Vector2(5, 2), colBg, 3f);
                dl.AddText(tp, colOrange, tag);
            }
        }
        catch { /* ignore */ }
    }

    private void RenderStashAndInventoryMapHighlights()
    {
        _visibleJuicyMaps = 0;
        _visibleSafeMaps = 0;
        _visiblePrepMaps = 0;
        _visibleLowQpMaps = 0;
        _visibleCautionMaps = 0;
        _visibleRerollMaps = 0;
        _visibleBrickedMaps = 0;

        try
        {
            var ui = GameController.IngameState?.IngameUi;
            if (ui == null) return;

            var dl = ImGui.GetBackgroundDrawList();

            // Inventory
            var invPanel = ui.InventoryPanel;
            if (invPanel != null && invPanel.IsVisible)
            {
                var playerInv = invPanel[InventoryIndex.PlayerInventory];
                DrawMapHighlightsForInventory(playerInv, dl);
            }

            // Visible Stash (including nested sub-inventories like Map Stash)
            var stash = ui.StashElement;
            if (stash != null && stash.IsVisible)
            {
                var vis = stash.VisibleStash;
                if (vis != null && vis.IsVisible)
                {
                    DrawMapHighlightsForInventory(vis, dl);
                    if (vis.SubInventories != null)
                    {
                        foreach (var sub in vis.SubInventories)
                        {
                            if (sub != null && sub.IsVisible)
                                DrawMapHighlightsForInventory(sub, dl);
                        }
                    }
                }
            }
        }
        catch { /* safe ignore */ }
    }

    private void DrawMapHighlightsForInventory(Inventory inv, ImDrawListPtr dl)
    {
        if (inv == null) return;
        IList<NormalInventoryItem> items;
        try { items = inv.VisibleInventoryItems; } catch { return; }
        if (items == null || items.Count == 0) return;

        foreach (var slot in items)
        {
            if (slot == null || slot.Item == null || !MapCrafter.IsMapEntity(slot.Item)) continue;

            var rect = slot.GetClientRect();
            if (rect.Width < 10 || rect.Height < 10) continue;

            var eval = MapCrafter.EvaluateMapItem(slot.Item, _mapProfile, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value);
            Vector4 col;
            switch (eval.Verdict)
            {
                case MapCraftVerdict.Juicy:
                    col = ColGold;
                    _visibleJuicyMaps++;
                    _visibleSafeMaps++;
                    break;
                case MapCraftVerdict.Safe:
                    col = ColGreen;
                    _visibleSafeMaps++;
                    break;
                case MapCraftVerdict.NeedsPrep:
                    col = ColWhite;
                    _visiblePrepMaps++;
                    break;
                case MapCraftVerdict.LowQuantOrPack:
                    col = ColCyan;
                    _visibleLowQpMaps++;
                    break;
                case MapCraftVerdict.Caution:
                    col = ColOrange;
                    _visibleCautionMaps++;
                    break;
                case MapCraftVerdict.BrickedCorrupted:
                    col = ColPurple;
                    _visibleBrickedMaps++;
                    break;
                default:
                    col = ColRed;
                    _visibleRerollMaps++;
                    break;
            }

            var p1 = new Vector2(rect.Left + 2, rect.Top + 2);
            var p2 = new Vector2(rect.Right - 2, rect.Bottom - 2);
            bool isBad = eval.Verdict == MapCraftVerdict.DangerReroll || eval.Verdict == MapCraftVerdict.BrickedCorrupted;
            bool isJuicy = eval.Verdict == MapCraftVerdict.Juicy;
            uint uCol = ImGui.ColorConvertFloat4ToU32(col);
            uint uFill = ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, isBad ? 0.24f : isJuicy ? 0.18f : 0.10f));

            dl.AddRectFilled(p1, p2, uFill, 2f);
            dl.AddRect(p1, p2, uCol, 2f);
            if (isBad || isJuicy)
                dl.AddRect(p1 + new Vector2(1, 1), p2 - new Vector2(1, 1), uCol, 2f);

            if (isBad)
            {
                dl.AddLine(p1 + new Vector2(4, 4), p2 - new Vector2(4, 4), uCol, 1.8f);
                dl.AddLine(new Vector2(p2.X - 4, p1.Y + 4), new Vector2(p1.X + 4, p2.Y - 4), uCol, 1.8f);
            }

            dl.AddText(p1 + new Vector2(3, 1), uCol, eval.ShortBadge);
        }
    }

    private void RenderCraftBatchBar()
    {
        int total = _visibleSafeMaps + _visiblePrepMaps + _visibleLowQpMaps + _visibleCautionMaps + _visibleRerollMaps + _visibleBrickedMaps;
        if (total == 0) return;

        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        ImGui.SetNextWindowPos(new Vector2(Settings.XpHudPosX.Value, Settings.XpHudPosY.Value + 36), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.84f);
        if (ImGui.Begin("##DeathRecapCraftBatchBar", flags))
        {
            ImGui.TextColored(ColGray, Loc.T($"MAPS ({total}):", $"КАРТЫ ({total}):"));
            ImGui.SameLine();
            ImGui.TextColored(ColGreen, Loc.T($"READY: {_visibleSafeMaps}", $"ГОТОВО: {_visibleSafeMaps}"));
            if (_visibleJuicyMaps > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColGold, Loc.T($"(JUICY: {_visibleJuicyMaps})", $"(ЖИРНЫХ: {_visibleJuicyMaps})"));
            }
            if (_visiblePrepMaps > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColWhite, Loc.T($"| PREP: {_visiblePrepMaps}", $"| ПОДГОТ: {_visiblePrepMaps}"));
            }
            if (_visibleLowQpMaps > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColCyan, Loc.T($"| LOW Q/P: {_visibleLowQpMaps}", $"| МАЛО Q/P: {_visibleLowQpMaps}"));
            }
            if (_visibleCautionMaps > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColOrange, Loc.T($"| CAUTION: {_visibleCautionMaps}", $"| ОСТОРОЖНО: {_visibleCautionMaps}"));
            }
            if (_visibleRerollMaps > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColRed, Loc.T($"| REROLL: {_visibleRerollMaps}", $"| РЕРОЛЛ: {_visibleRerollMaps}"));
            }
            if (_visibleBrickedMaps > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColPurple, Loc.T($"| BRICKED: {_visibleBrickedMaps}", $"| СЛОМАНО: {_visibleBrickedMaps}"));
            }
        }
        ImGui.End();
    }

    private void RenderCraftStopBanner()
    {
        var cam = GameController.IngameState?.Camera;
        float cx = cam != null && cam.Width > 200 ? cam.Width / 2f - 170f : 680f;
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        ImGui.SetNextWindowPos(new Vector2(cx, 68f), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.92f);
        if (ImGui.Begin("##DeathRecapCraftStop", flags))
        {
            ImGui.TextColored(ColGreen, ">>> " + _craftStopBannerText + " <<<");
        }
        ImGui.End();
    }

    private void RenderHoveredMapVerdict()
    {
        try
        {
            var uiHover = GameController.IngameState?.UIHover;
            if (uiHover == null || !uiHover.IsVisible)
            {
                _lastHoverMapAddr = 0;
                return;
            }

            var hoverIcon = uiHover.AsObject<HoverItemIcon>();
            var item = hoverIcon?.Item;
            if (item == null || !MapCrafter.IsMapEntity(item))
            {
                _lastHoverMapAddr = 0;
                return;
            }

            var eval = MapCrafter.EvaluateMapItem(item, _mapProfile, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value);

            // Detect live roll transition on the SAME hovered map: unsafe/prep -> SAFE or JUICY!
            bool nowGood = eval.Verdict == MapCraftVerdict.Safe || eval.Verdict == MapCraftVerdict.Juicy;
            bool wasNotGood = _lastHoverMapVerdict != MapCraftVerdict.Safe && _lastHoverMapVerdict != MapCraftVerdict.Juicy;
            if (item.Address == _lastHoverMapAddr && wasNotGood && nowGood)
            {
                _craftStopBannerText = eval.Verdict == MapCraftVerdict.Juicy
                    ? Loc.T($"STOP - JUICY SAFE MAP! (Q:{eval.Quantity}% P:{eval.PackSize}%)", $"СТОП — ЖИРНАЯ БЕЗОПАСНАЯ КАРТА! (Q:{eval.Quantity}% P:{eval.PackSize}%)")
                    : Loc.T($"STOP - SAFE MAP! (Q:{eval.Quantity}% P:{eval.PackSize}%)", $"СТОП — КАРТА БЕЗОПАСНА! (Q:{eval.Quantity}% P:{eval.PackSize}%)");
                _craftStopBannerUntil = GameController.ElapsedMs / 1000.0 + 2.5;
                if (Settings.CraftStopSound.Value)
                {
                    try { SystemSounds.Asterisk.Play(); } catch { /* ignore */ }
                }
            }
            _lastHoverMapAddr = item.Address;
            _lastHoverMapVerdict = eval.Verdict;

            var mouseX = GameController.IngameState.MousePosX;
            var mouseY = GameController.IngameState.MousePosY;

            var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                        ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
            ImGui.SetNextWindowPos(new Vector2(mouseX + 22, Math.Max(10, mouseY - 10)), ImGuiCond.Always);
            ImGui.SetNextWindowBgAlpha(0.92f);

            if (ImGui.Begin("##DeathRecapHoveredMap", flags))
            {
                var (title, col) = eval.Verdict switch
                {
                    MapCraftVerdict.Juicy => (Loc.T("JUICY & SAFE!", "ЖИРНАЯ И БЕЗОПАСНАЯ!"), ColGold),
                    MapCraftVerdict.Safe => (Loc.T("SAFE TO RUN", "БЕЗОПАСНО БЕЖАТЬ"), ColGreen),
                    MapCraftVerdict.NeedsPrep => (Loc.T("NEEDS PREP", "НУЖНА ПОДГОТОВКА"), ColWhite),
                    MapCraftVerdict.LowQuantOrPack => (Loc.T("SAFE, LOW Q/P", "БЕЗОПАСНА, МАЛО Q/P"), ColCyan),
                    MapCraftVerdict.Caution => (Loc.T("CAUTION", "ОСТОРОЖНО"), ColOrange),
                    MapCraftVerdict.BrickedCorrupted => (Loc.T("BRICKED (CORRUPTED)", "СЛОМАНА (ОСКВЕРН.)"), ColPurple),
                    _ => (Loc.T("DANGER - REROLL!", "ОПАСНО — РЕРОЛЛ!"), ColRed)
                };

                ImGui.TextColored(col, $"[{title}] {eval.MapName}");
                ImGui.TextColored(ColYellow, Loc.T($"NEXT ORB: {eval.NextOrbHint}", $"СЛЕД. СФЕРА: {eval.NextOrbHint}"));
                if (eval.Quantity > 0 || eval.PackSize > 0 || eval.Quality > 0)
                    ImGui.TextColored(ColGray, Loc.T(
                        $"Quant: +{eval.Quantity}% | Pack: +{eval.PackSize}% | Qual: {eval.Quality}% | Risk: {eval.HighRiskModCount}/{_mapProfile.MaxHighRiskCombo}",
                        $"Quant: +{eval.Quantity}% | Pack: +{eval.PackSize}% | Кач-во: {eval.Quality}% | Риск: {eval.HighRiskModCount}/{_mapProfile.MaxHighRiskCombo}"));

                foreach (var b in eval.BannedReasons)
                    ImGui.TextColored(ColRed, " X " + b);
                foreach (var w in eval.WarningReasons)
                    ImGui.TextColored(ColOrange, " ! " + w);
            }
            ImGui.End();
        }
        catch { /* safe ignore */ }
    }

    private void PollMapAndAltarMods()
    {
        try
        {
            var stats = GameController.IngameState?.Data?.MapStats;
            if (stats == null || stats.Count == 0) return;

            var cleanStats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in stats)
            {
                if (kv.Value == 0) continue;
                var keyStr = kv.Key.ToString();
                if (keyStr.Contains("ItemQuantity", StringComparison.OrdinalIgnoreCase) ||
                    keyStr.Contains("ItemRarity", StringComparison.OrdinalIgnoreCase) ||
                    keyStr.Contains("PackSize", StringComparison.OrdinalIgnoreCase))
                    continue;
                cleanStats[keyStr] = kv.Value;
            }

            bool justCapturedBaseline = false;
            if (!_baselineCaptured && cleanStats.Count > 0)
            {
                _baselineMapStats = new Dictionary<string, int>(cleanStats, StringComparer.OrdinalIgnoreCase);
                _baselineCaptured = true;
                justCapturedBaseline = true;
            }

            var mapMods = new List<MapModEntry>();
            var altarMods = new List<MapModEntry>();

            foreach (var kv in cleanStats)
            {
                bool isNewOrIncreased = false;
                int displayVal = kv.Value;

                if (_baselineCaptured)
                {
                    if (!_baselineMapStats.TryGetValue(kv.Key, out var baseVal))
                        isNewOrIncreased = true;
                    else if (kv.Value != baseVal)
                    {
                        isNewOrIncreased = true;
                        displayVal = kv.Value - baseVal;
                    }
                }

                if (isNewOrIncreased)
                    altarMods.Add(MapModCatalog.ClassifyMapStat(kv.Key, displayVal, isAltarOrMidMap: true));

                mapMods.Add(MapModCatalog.ClassifyMapStat(kv.Key, kv.Value, isAltarOrMidMap: isNewOrIncreased && !_baselineMapStats.ContainsKey(kv.Key)));
            }

            _currentMapMods = mapMods.OrderByDescending(m => m.Risk).ThenBy(m => m.Label).ToList();
            _currentAltarMods = altarMods.OrderByDescending(m => m.Risk).ThenBy(m => m.Label).ToList();

            if (justCapturedBaseline)
                RecordMapModRuns(_currentMapMods);
        }
        catch { /* safe ignore */ }
    }

    private void RecordMapModRuns(List<MapModEntry> mapMods)
    {
        try
        {
            var area = GameController.Area?.CurrentArea;
            if (area == null || area.IsTown || area.IsHideout || area.IsPeaceful) return;

            var areaHash = GameController.IngameState?.Data?.CurrentAreaHash ?? 0;
            if (areaHash == 0 || areaHash == _lastRecordedRunsAreaHash) return;

            var keys = mapMods
                .Where(m => !m.IsAltarOrMidMap && m.Risk >= ModRiskLevel.Medium && !string.IsNullOrWhiteSpace(m.StatKey))
                .Select(m => m.StatKey)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            _lastRecordedRunsAreaHash = areaHash;
            if (keys.Count == 0) return;

            _mapProfile.ModMapRuns ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in keys)
            {
                _mapProfile.ModMapRuns.TryGetValue(key, out var runs);
                _mapProfile.ModMapRuns[key] = runs + 1;
            }
            SaveCharacterMapProfile();
        }
        catch { /* safe ignore */ }
    }

    private void CaptureSpikeAttackers(double nowSec)
    {
        try
        {
            var byType = GameController.EntityListWrapper?.ValidEntitiesByType;
            if (byType == null || !byType.TryGetValue(EntityType.Monster, out var monsters)) return;

            var maxDist = Settings.EnemyScanRadius.Value;
            foreach (var e in monsters)
            {
                if (e == null || !e.IsValid || !e.IsAlive || !e.IsHostile) continue;
                if (e.DistancePlayer > maxDist || e.Rarity < MonsterRarity.Rare) continue;

                var actor = e.GetComponent<Actor>();
                var skillName = actor?.CurrentAction?.Skill?.Name;
                if (string.IsNullOrWhiteSpace(skillName)) continue;

                var dangerMods = new List<string>();
                try
                {
                    var omp = e.GetComponent<ObjectMagicProperties>();
                    if (omp?.Mods != null)
                    {
                        foreach (var m in omp.Mods)
                            if (MapModCatalog.IsDangerousMonsterMod(m)) dangerMods.Add(m);
                    }
                }
                catch { /* safe ignore */ }

                _hitAttackerBuffer.Add(new HitAttackerSample
                {
                    TimeSec = nowSec,
                    EntityId = e.Id,
                    MonsterName = string.IsNullOrWhiteSpace(e.RenderName) ? ShortMetadata(e.Metadata) : e.RenderName,
                    Rarity = e.Rarity.ToString(),
                    SkillName = skillName,
                    Distance = e.DistancePlayer,
                    DangerousMods = dangerMods
                });
            }

            while (_hitAttackerBuffer.Count > 40)
                _hitAttackerBuffer.RemoveAt(0);
        }
        catch { /* safe ignore */ }
    }

    private void UpdateLiveSafetyAlerts(TickSnapshot snap)
    {
        _liveSafetyWarnings.Clear();
        ScanFriendlyMinions(snap.Defenses);

        if (snap.Defenses.HasAnimateGuardianNearby) _everSawAg = true;
        if (snap.Defenses.HasSentinelOfRadiance) _everSawSentinel = true;

        if (snap.Defenses.ResistsAvailable)
        {
            if (snap.Defenses.FireRes < 75) _liveSafetyWarnings.Add($"LOW FIRE RES: {snap.Defenses.FireRes}%!");
            if (snap.Defenses.ColdRes < 75) _liveSafetyWarnings.Add($"LOW COLD RES: {snap.Defenses.ColdRes}%!");
            if (snap.Defenses.LightRes < 75) _liveSafetyWarnings.Add($"LOW LIGHTNING RES: {snap.Defenses.LightRes}%!");
        }

        if (_everSawAg && !snap.Defenses.HasAnimateGuardianNearby)
            _liveSafetyWarnings.Add("ANIMATE GUARDIAN OUT OF RANGE / DEAD (no crit immunity!)");

        if (_everSawSentinel && !snap.Defenses.HasSentinelOfRadiance)
            _liveSafetyWarnings.Add("SENTINEL OF RADIANCE MISSING (-20% hit mitigation!)");
    }

    private string CaptureDeathScreenshotAsync()
    {
        try
        {
            Directory.CreateDirectory(_screenshotsDir);
            var fileName = $"death_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            var fullPath = Path.Combine(_screenshotsDir, fileName);

            var rect = GameController.Window.GetWindowRectangleTimeCache;
            int x = Math.Max(0, (int)rect.Left);
            int y = Math.Max(0, (int)rect.Top);
            int w = (int)rect.Width;
            int h = (int)rect.Height;
            if (w <= 100 || h <= 100)
            {
                var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
                x = bounds.X; y = bounds.Y; w = bounds.Width; h = bounds.Height;
            }

            Task.Run(() =>
            {
                try
                {
                    using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(x, y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                    }
                    bmp.Save(fullPath, ImageFormat.Png);
                    CleanupOldScreenshots();
                }
                catch { /* ignore screenshot failures */ }
            });

            return fullPath;
        }
        catch { return ""; }
    }

    private void CleanupOldScreenshots()
    {
        try
        {
            var files = new DirectoryInfo(_screenshotsDir)
                .GetFiles("death_*.png")
                .OrderByDescending(f => f.CreationTimeUtc)
                .Skip(Settings.MaxScreenshots.Value)
                .ToList();
            foreach (var f in files) f.Delete();
        }
        catch { /* ignore */ }
    }

    private TickSnapshot CaptureTickSnapshot(Entity player, Life life, double nowSec)
    {
        var snap = new TickSnapshot
        {
            TimeSec = nowSec,
            CurHp = Math.Max(0, life.CurHP),
            MaxHp = Math.Max(1, life.MaxHP),
            CurEs = Math.Max(0, life.CurES),
            MaxEs = Math.Max(0, life.MaxES),
            CurMana = Math.Max(0, life.CurMana),
            MaxMana = Math.Max(0, life.MaxMana),
        };

        try
        {
            var buffs = player.Buffs;
            if (buffs != null)
            {
                var seenFlaskSlots = new HashSet<int>();
                foreach (var b in buffs)
                {
                    if (b == null || string.IsNullOrEmpty(b.Name)) continue;
                    var low = b.Name.ToLowerInvariant();

                    if (b.FlaskSlot >= 0 && b.FlaskSlot <= 4 && seenFlaskSlots.Add(b.FlaskSlot))
                    {
                        snap.Defenses.ActiveFlaskCount++;
                        var fn = string.IsNullOrWhiteSpace(b.DisplayName) ? b.Name : b.DisplayName;
                        if (!snap.Defenses.ActiveFlaskNames.Contains(fn))
                            snap.Defenses.ActiveFlaskNames.Add(fn);
                    }

                    if (low == "endurance_charge") snap.Defenses.EnduranceCharges = (int)b.BuffCharges;
                    else if (low == "power_charge") snap.Defenses.PowerCharges = (int)b.BuffCharges;
                    else if (low == "frenzy_charge") snap.Defenses.FrenzyCharges = (int)b.BuffCharges;
                    else if (low == "rage") snap.Defenses.Rage = (int)b.BuffCharges;
                    else if (low.Contains("fortif")) snap.Defenses.HasFortify = true;
                    else if (low.Contains("molten_shell") || low.Contains("steelskin") || low.Contains("immortal_call") || low.Contains("arcane_cloak") || low.Contains("bone_armour"))
                    {
                        snap.Defenses.HasGuardSkill = true;
                        snap.Defenses.GuardSkillName = string.IsNullOrWhiteSpace(b.DisplayName) ? b.Name : b.DisplayName;
                    }
                    else if (low.Contains("mana_infused") || low.Contains("staff_buff"))
                    {
                        snap.Defenses.HasManaInfusedStaff = true;
                    }
                    else if (low.Contains("sentinel_of_radiance") || low.Contains("radiant_crusade") || low.Contains("radiance_sentinel"))
                    {
                        snap.Defenses.HasSentinelOfRadiance = true;
                    }

                    var (isDebuff, label, risk) = MapModCatalog.ClassifyBuff(b.Name, b.DisplayName);
                    if (isDebuff)
                    {
                        var srcName = "";
                        var srcSkill = "";
                        try
                        {
                            srcName = b.SourceEntity?.RenderName ?? "";
                            srcSkill = b.SourceSkill?.Name ?? "";
                        }
                        catch { /* safe ignore */ }

                        snap.Debuffs.Add(new BuffSnapshot
                        {
                            Name = b.Name,
                            DisplayName = label,
                            Charges = Math.Max(1, Math.Max((int)b.BuffCharges, (int)b.BuffStacks)),
                            Timer = b.Timer,
                            SourceName = srcName,
                            SourceSkill = srcSkill,
                            Risk = risk
                        });
                    }
                }
            }
        }
        catch { /* safe ignore */ }

        try
        {
            var stats = player.Stats;
            if (stats != null && stats.Count > 0)
            {
                if (stats.TryGetValue(GameStat.FireDamageResistancePct, out var fr)) { snap.Defenses.FireRes = fr; snap.Defenses.ResistsAvailable = true; }
                if (stats.TryGetValue(GameStat.ColdDamageResistancePct, out var cr)) snap.Defenses.ColdRes = cr;
                if (stats.TryGetValue(GameStat.LightningDamageResistancePct, out var lr)) snap.Defenses.LightRes = lr;
                if (stats.TryGetValue(GameStat.ChaosDamageResistancePct, out var chr)) snap.Defenses.ChaosRes = chr;
            }
        }
        catch { /* safe ignore */ }

        return snap;
    }

    private DeathRecord BuildDeathRecord(Entity player, Life life, bool isNearDeath)
    {
        var area = GameController.Area?.CurrentArea;
        var rec = new DeathRecord
        {
            Timestamp = DateTime.Now,
            CharacterName = _activeCharName,
            IsNearDeath = isNearDeath,
            AreaName = area?.DisplayName ?? area?.Name ?? "Unknown Area",
            AreaLevel = area?.RealLevel ?? GameController.IngameState?.Data?.CurrentAreaLevel ?? 0,
            MaxHp = Math.Max(1, life.MaxHP),
            MaxEs = Math.Max(0, life.MaxES),
            RemainingEsAtDeath = Math.Max(0, life.CurES),
            MapMods = _currentMapMods.ToList(),
            AltarMods = _currentAltarMods.ToList(),
        };

        var snaps = _ringBuffer.ToList();
        if (snaps.Count > 0)
        {
            var last = snaps[^1];
            rec.HpGraph = snaps.Select(s => (float)s.CurHp).ToArray();
            rec.EsGraph = snaps.Select(s => (float)s.CurEs).ToArray();

            var recentCutoff = last.TimeSec - 2.0;
            var debuffMap = new Dictionary<string, BuffSnapshot>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in snaps.Where(x => x.TimeSec >= recentCutoff))
            {
                foreach (var d in s.Debuffs)
                {
                    if (!debuffMap.TryGetValue(d.Name, out var existing) || d.Charges > existing.Charges)
                        debuffMap[d.Name] = d;
                }
            }
            rec.DebuffsAtDeath = debuffMap.Values.OrderByDescending(d => d.Risk).ThenByDescending(d => d.Charges).ToList();

            var lastAlive = snaps.LastOrDefault(s => s.CurHp > 0) ?? last;
            rec.DefensesAtDeath = lastAlive.Defenses;
            ScanFriendlyMinions(rec.DefensesAtDeath);

            rec.CaughtAttackers = _hitAttackerBuffer
                .Where(a => last.TimeSec - a.TimeSec <= 2.0)
                .GroupBy(a => $"{a.MonsterName}|{a.SkillName}")
                .Select(g => g.OrderBy(x => x.Distance).First())
                .OrderBy(a => a.Distance)
                .Take(6)
                .ToList();

            int largestHit = 0;
            int maxPool = Math.Max(1, rec.MaxHp + rec.MaxEs);
            double firstDropTime = last.TimeSec;

            for (int i = 1; i < snaps.Count; i++)
            {
                var prev = snaps[i - 1];
                var cur = snaps[i];
                var hpLoss = Math.Max(0, prev.CurHp - cur.CurHp);
                var esLoss = Math.Max(0, prev.CurEs - cur.CurEs);
                var totLoss = hpLoss + esLoss;
                if (totLoss <= 0) continue;

                var pct = (float)totLoss / maxPool * 100f;
                if (totLoss > largestHit) largestHit = totLoss;

                if (pct >= 4f || cur.CurHp == 0)
                {
                    if (last.TimeSec - cur.TimeSec <= 3.5 && cur.TimeSec < firstDropTime)
                        firstDropTime = cur.TimeSec;

                    var matchedAttacker = _hitAttackerBuffer
                        .Where(a => Math.Abs(a.TimeSec - cur.TimeSec) <= 0.25)
                        .OrderBy(a => a.Distance)
                        .FirstOrDefault();

                    rec.Spikes.Add(new DamageSpike
                    {
                        SecondsBefore = (float)Math.Max(0, last.TimeSec - cur.TimeSec),
                        HpLost = hpLoss,
                        EsLost = esLoss,
                        PoolPctLost = pct,
                        PoolAfter = cur.Pool,
                        Note = cur.CurHp == 0 ? "FATAL HIT" : (pct >= 45f ? "BIG HIT" : ""),
                        SuspectedAttacker = matchedAttacker != null ? $"{matchedAttacker.MonsterName}: {matchedAttacker.SkillName}" : ""
                    });
                }
            }

            var lastHigh = snaps.LastOrDefault(s => s.PoolPct >= 75f && last.TimeSec - s.TimeSec <= 5.0);
            rec.TimeToDieSec = lastHigh != null
                ? (float)Math.Max(0.05, last.TimeSec - lastHigh.TimeSec)
                : (float)Math.Max(0.05, last.TimeSec - firstDropTime);

            rec.LargestSingleHit = largestHit;
            rec.LargestHitPct = (float)largestHit / maxPool * 100f;

            if (isNearDeath)
                rec.Category = DeathCategory.NearDeath;
            else if (rec.MaxEs >= 400 && rec.RemainingEsAtDeath >= rec.MaxEs * 0.20f)
                rec.Category = DeathCategory.ChaosBypassEs;
            else if (rec.TimeToDieSec <= 0.30f || rec.LargestHitPct >= 65f)
                rec.Category = DeathCategory.OneShot;
            else if (rec.TimeToDieSec >= 1.20f && rec.LargestHitPct < 22f)
                rec.Category = DeathCategory.DegenDot;
            else
                rec.Category = DeathCategory.BurstHits;
        }
        else
        {
            rec.Category = isNearDeath ? DeathCategory.NearDeath : DeathCategory.OneShot;
        }

        ScanNearbyThreats(rec);
        MapModCatalog.BuildVerdict(rec);
        return rec;
    }

    private void ScanFriendlyMinions(DefenseSnapshot def)
    {
        try
        {
            var monsters = GameController.EntityListWrapper?.ValidEntitiesByType;
            if (monsters == null || !monsters.TryGetValue(EntityType.Monster, out var list)) return;

            foreach (var e in list)
            {
                if (e == null || !e.IsValid || !e.IsAlive || e.IsHostile) continue;
                var meta = e.Metadata ?? "";
                var rname = e.RenderName ?? "";
                if (meta.Contains("AnimatedArmour", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("AnimateGuardian", StringComparison.OrdinalIgnoreCase) ||
                    rname.Contains("Animate Guardian", StringComparison.OrdinalIgnoreCase) ||
                    rname.Contains("Аниматрон", StringComparison.OrdinalIgnoreCase))
                {
                    if (e.DistancePlayer <= 85f)
                        def.HasAnimateGuardianNearby = true;
                }
                else if (meta.Contains("Radiance", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Radiant", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("CrusadeSentinel", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("TemplarSentinel", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("GuardianSentinel", StringComparison.OrdinalIgnoreCase) ||
                         rname.Contains("Sentinel of Radiance", StringComparison.OrdinalIgnoreCase) ||
                         rname.Contains("Страж сияния", StringComparison.OrdinalIgnoreCase))
                {
                    if (e.DistancePlayer <= 110f)
                        def.HasSentinelOfRadiance = true;
                }
            }
        }
        catch { /* safe ignore */ }
    }

    private void ScanNearbyThreats(DeathRecord rec)
    {
        var maxDist = Settings.EnemyScanRadius.Value;
        try
        {
            var byType = GameController.EntityListWrapper?.ValidEntitiesByType;
            if (byType == null) return;

            if (byType.TryGetValue(EntityType.Monster, out var monsters))
            {
                var threats = new List<NearbyThreat>();
                foreach (var e in monsters)
                {
                    if (e == null || !e.IsValid || !e.IsHostile) continue;
                    if (e.DistancePlayer > maxDist) continue;
                    if (e.Rarity < MonsterRarity.Magic) continue;

                    var mods = new List<string>();
                    var dangerMods = new List<string>();
                    try
                    {
                        var omp = e.GetComponent<ObjectMagicProperties>();
                        if (omp?.Mods != null)
                        {
                            foreach (var m in omp.Mods)
                            {
                                if (string.IsNullOrWhiteSpace(m)) continue;
                                mods.Add(m);
                                if (MapModCatalog.IsDangerousMonsterMod(m))
                                    dangerMods.Add(m);
                            }
                        }
                    }
                    catch { /* safe ignore */ }

                    var curSkill = "";
                    try
                    {
                        var actor = e.GetComponent<Actor>();
                        curSkill = actor?.CurrentAction?.Skill?.Name ?? "";
                    }
                    catch { /* safe ignore */ }

                    threats.Add(new NearbyThreat
                    {
                        EntityId = e.Id,
                        Name = string.IsNullOrWhiteSpace(e.RenderName) ? ShortMetadata(e.Metadata) : e.RenderName,
                        Rarity = e.Rarity.ToString(),
                        Metadata = e.Metadata ?? "",
                        Distance = e.DistancePlayer,
                        CurrentSkill = curSkill,
                        Mods = mods,
                        DangerousMods = dangerMods
                    });
                }

                rec.NearbyThreats = threats
                    .OrderByDescending(t => t.Rarity == "Unique" ? 3 : t.Rarity == "Rare" ? 2 : 1)
                    .ThenBy(t => t.Distance)
                    .Take(10)
                    .ToList();
            }

            if (byType.TryGetValue(EntityType.Effect, out var effects))
            {
                var effList = new List<NearbyEffect>();
                foreach (var e in effects)
                {
                    if (e == null || !e.IsValid || e.DistancePlayer > 45f) continue;
                    if (!MapModCatalog.IsDangerousEffect(e.Metadata)) continue;
                    effList.Add(new NearbyEffect
                    {
                        Name = ShortMetadata(e.Metadata),
                        Metadata = e.Metadata ?? "",
                        Distance = e.DistancePlayer
                    });
                }
                rec.NearbyEffects = effList
                    .GroupBy(x => x.Name)
                    .Select(g => g.OrderBy(x => x.Distance).First())
                    .OrderBy(x => x.Distance)
                    .Take(10)
                    .ToList();
            }
        }
        catch { /* safe ignore */ }
    }

    private void AddTestDeathRecord()
    {
        var rec = new DeathRecord
        {
            Timestamp = DateTime.Now,
            CharacterName = _activeCharName,
            IsNearDeath = false,
            IsTestRecord = true,
            AreaName = "T16 Jungle Valley (TEST)",
            AreaLevel = 83,
            Category = DeathCategory.OneShot,
            MaxHp = 4201,
            MaxEs = 2701,
            LargestSingleHit = 6902,
            LargestHitPct = 100f,
            TimeToDieSec = 0.15f,
            RemainingEsAtDeath = 0,
            HpGraph = new float[] { 4201, 4201, 4201, 4201, 3900, 3900, 4150, 4201, 4201, 0 },
            EsGraph = new float[] { 2701, 2701, 2701, 2701, 1400, 1900, 2500, 2701, 2701, 0 },
            DefensesAtDeath = new DefenseSnapshot
            {
                ActiveFlaskCount = 2,
                EnduranceCharges = 0,
                Rage = 40,
                HasSentinelOfRadiance = true,
                HasAnimateGuardianNearby = false,
                FireRes = 77,
                ColdRes = 76,
                LightRes = 62,
                ChaosRes = 75,
                ResistsAvailable = true
            },
            DebuffsAtDeath = new List<BuffSnapshot>
            {
                new() { Name = "shocked", DisplayName = "Shocked (increased damage taken!)", Charges = 28, Timer = 2.0f, SourceName = "Storm Strider Rare", SourceSkill = "LightningMirage", Risk = ModRiskLevel.Critical },
                new() { Name = "curse_elemental_weakness", DisplayName = "Curse: Elemental Weakness", Charges = 1, Timer = 9.0f, Risk = ModRiskLevel.Critical }
            },
            MapMods = new List<MapModEntry>
            {
                MapModCatalog.ClassifyMapStat("MapPlayerMaximumAllElementalResistances", -12),
                MapModCatalog.ClassifyMapStat("MapMonstersCriticalStrikeMultiplier", 45),
                MapModCatalog.ClassifyMapStat("MapMonstersExtraLightningDamage", 110),
            },
            AltarMods = new List<MapModEntry>
            {
                MapModCatalog.ClassifyMapStat("MapMonstersAdditionalElementalResistancePenetration", 15, isAltarOrMidMap: true)
            },
            CaughtAttackers = new List<HitAttackerSample>
            {
                new() { MonsterName = "Soul Eater Essence Mob", Rarity = "Rare", SkillName = "LightningSlam", Distance = 18f, DangerousMods = new() { "SoulEater", "StormStrider" } }
            },
            NearbyThreats = new List<NearbyThreat>
            {
                new() { Name = "Soul Eater Essence Mob", Rarity = "Rare", Metadata = "Metadata/Monsters/Essence/EssenceMonster", Distance = 18f, CurrentSkill = "LightningSlam", DangerousMods = new() { "SoulEater", "StormStrider" } }
            },
            Spikes = new List<DamageSpike>
            {
                new() { SecondsBefore = 0.85f, HpLost = 301, EsLost = 1301, PoolPctLost = 23f, PoolAfter = 5300, Note = "" },
                new() { SecondsBefore = 0.00f, HpLost = 4201, EsLost = 2701, PoolPctLost = 100f, PoolAfter = 0, Note = "FATAL HIT", SuspectedAttacker = "Soul Eater Essence Mob: LightningSlam" }
            }
        };
        MapModCatalog.BuildVerdict(rec);
        SaveRecord(rec);
        _selectedIndex = 0;
        ShowToast("Test death added!");
    }

    private void SaveRecord(DeathRecord rec)
    {
        _history.Insert(0, rec);
        while (_history.Count > Settings.MaxSavedRecords.Value)
            _history.RemoveAt(_history.Count - 1);

        RebuildModDeathStats();
        PersistHistory();
    }

    private bool MatchesActiveCharacter(string recordCharName)
    {
        if (string.IsNullOrWhiteSpace(_activeCharName) ||
            string.Equals(_activeCharName, "Default", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.IsNullOrWhiteSpace(recordCharName) ||
            string.Equals(recordCharName, "Default", StringComparison.OrdinalIgnoreCase))
            return false;
        return string.Equals(recordCharName, _activeCharName, StringComparison.OrdinalIgnoreCase);
    }

    private void RebuildModDeathStats()
    {
        _mapModDeathCounts.Clear();
        foreach (var r in _history.Where(x => !x.IsNearDeath && !x.IsTestRecord && MatchesActiveCharacter(x.CharacterName)))
        {
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in r.MapMods.Where(x => x.Risk >= ModRiskLevel.Medium))
            {
                if (!seenKeys.Add(m.StatKey)) continue;
                _mapModDeathCounts.TryGetValue(m.StatKey, out var c);
                _mapModDeathCounts[m.StatKey] = c + 1;
            }
        }
    }

    private void LoadHistory()
    {
        try
        {
            if (File.Exists(_historyPath))
            {
                var json = File.ReadAllText(_historyPath);
                var list = JsonConvert.DeserializeObject<List<DeathRecord>>(json);
                if (list != null) _history.AddRange(list);
            }
        }
        catch { /* ignore corrupted history */ }
    }

    private void PersistHistory()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_historyPath)!);
            File.WriteAllText(_historyPath, JsonConvert.SerializeObject(_history, Formatting.Indented));
        }
        catch { /* ignore IO errors */ }
    }

    private static void CopyToClipboardSafe(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            var t = new Thread(() =>
            {
                try { Clipboard.SetText(text); } catch { /* ignore */ }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }
        catch { /* ignore */ }
    }

    private static string Esc(string s) => string.IsNullOrEmpty(s) ? "" : s.Replace("%", "%%");

    private void ShowToast(string msg)
    {
        _toastText = msg;
        _toastUntil = GameController.ElapsedMs / 1000.0 + 2.8;
    }

    private void RenderXpHud()
    {
        if (_xpTracker.CurrentLevel <= 0) return;

        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        ImGui.SetNextWindowPos(new Vector2(Settings.XpHudPosX.Value, Settings.XpHudPosY.Value), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.80f);
        if (ImGui.Begin("##DeathRecapXpHud", flags))
        {
            double netPctH = _xpTracker.GetSessionNetPctPerHour();
            double netMH = _xpTracker.GetSessionNetMillionsPerHour();
            var eta = _xpTracker.GetEtaToNextLevel();

            ImGui.TextColored(ColCyan, Loc.T($"Lvl {_xpTracker.CurrentLevel} ({_xpTracker.CurrentLevelPct:F2}%%)", $"Ур. {_xpTracker.CurrentLevel} ({_xpTracker.CurrentLevelPct:F2}%%)"));
            ImGui.SameLine();
            ImGui.TextColored(netPctH >= 0 ? ColGreen : ColRed, Loc.T($"| {netPctH:+0.0;-0.0;0.0}%%/h ({netMH:+0.0;-0.0;0.0}M/h)", $"| {netPctH:+0.0;-0.0;0.0}%%/ч ({netMH:+0.0;-0.0;0.0}M/ч)"));
            ImGui.SameLine();
            ImGui.TextColored(ColGray, Loc.T($"| ETA: {eta}", $"| До апа: {eta}"));

            var run = _xpTracker.ActiveRun;
            if (run != null)
            {
                var dur = TimeSpan.FromSeconds(run.DurationSec);
                ImGui.SameLine();
                ImGui.TextColored(ColWhite, Loc.T($"| Map: {run.NetLevelPct:+0.00;-0.00;0.00}%% ({(int)dur.TotalMinutes}:{dur.Seconds:D2})", $"| Карта: {run.NetLevelPct:+0.00;-0.00;0.00}%% ({(int)dur.TotalMinutes}:{dur.Seconds:D2})"));
            }

            if (_xpTracker.SessionLostXp > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColRed, Loc.T($"| Lost: -{_xpTracker.XpToLevelPct(_xpTracker.SessionLostXp):F1}%%", $"| Потери: -{_xpTracker.XpToLevelPct(_xpTracker.SessionLostXp):F1}%%"));
            }

            if (_xpTracker.LowXpAlert)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColYellow, Loc.T("| [Low XP/min -> Next map!]", "| [Мало XP/мин -> След. карта!]"));
            }
        }
        ImGui.End();
    }

    private void RenderMapRiskBanner()
    {
        var area = GameController.Area?.CurrentArea;
        if (area == null || area.IsTown || area.IsHideout || area.IsPeaceful) return;
        if (_currentMapMods.Count == 0 && _currentAltarMods.Count == 0) return;

        var minDeaths = Settings.MapRiskMinDeaths.Value;
        var minRate = _mapProfile.AutoBanMinDeathRatePct;
        var risky = new List<string>();
        foreach (var m in _currentMapMods.Where(x => x.Risk >= ModRiskLevel.High))
        {
            if (!_mapModDeathCounts.TryGetValue(m.StatKey, out var deaths) || deaths < minDeaths) continue;
            int runs = 0;
            _mapProfile.ModMapRuns?.TryGetValue(m.StatKey, out runs);
            int effRuns = Math.Max(runs, deaths);
            float rate = effRuns > 0 ? (float)deaths / effRuns * 100f : 0f;
            if (minRate > 0 && rate < minRate) continue;
            var detail = runs > 0 ? $"{deaths}/{effRuns} = {rate:F0}%" : Loc.T($"{deaths} deaths", $"смертей: {deaths}");
            risky.Add($"{m.Label} ({detail})");
        }

        var badAltars = _currentAltarMods
            .Where(a => a.Risk >= ModRiskLevel.High)
            .Select(a => a.Label)
            .ToList();

        if (risky.Count == 0 && badAltars.Count == 0) return;

        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        ImGui.SetNextWindowPos(new Vector2(Settings.XpHudPosX.Value, Settings.XpHudPosY.Value + 72), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.78f);
        if (ImGui.Begin("##DeathRecapRiskBanner", flags))
        {
            if (risky.Count > 0)
            {
                ImGui.TextColored(ColRed, Loc.T("RISKY MAP (mods from your past deaths):", "ОПАСНАЯ КАРТА (моды из твоих смертей):"));
                foreach (var line in risky.Take(4))
                    ImGui.TextColored(ColOrange, " - " + line);
            }
            if (badAltars.Count > 0)
            {
                ImGui.TextColored(ColPurple, Loc.T("DANGEROUS ALTAR MODS ACTIVE:", "ОПАСНЫЕ МОДЫ АЛТАРЯ:"));
                foreach (var line in badAltars.Take(3))
                    ImGui.TextColored(ColYellow, " - " + line);
            }
        }
        ImGui.End();
    }

    private void RenderLiveSafetyBanner()
    {
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        ImGui.SetNextWindowPos(new Vector2(Settings.XpHudPosX.Value, Settings.XpHudPosY.Value + 165), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.84f);
        if (ImGui.Begin("##DeathRecapLiveSafety", flags))
        {
            foreach (var w in _liveSafetyWarnings)
                ImGui.TextColored(ColRed, "[!] " + w);
        }
        ImGui.End();
    }

    private void UpdateLiveDegenDetector(double nowSec, TickSnapshot latest)
    {
        try
        {
            var window = _ringBuffer.Where(s => nowSec - s.TimeSec <= 0.75).ToList();
            if (window.Count < 8) return;

            int dropTicks = 0;
            int totalDrop = 0;
            int maxSingleTickDrop = 0;
            for (int i = 1; i < window.Count; i++)
            {
                int d = window[i - 1].Pool - window[i].Pool;
                if (d > 0)
                {
                    dropTicks++;
                    totalDrop += d;
                    if (d > maxSingleTickDrop) maxSingleTickDrop = d;
                }
            }

            double dt = Math.Max(0.25, window[^1].TimeSec - window[0].TimeSec);
            int ratePerSec = (int)(totalDrop / dt);
            bool isSmoothDrain = dropTicks >= 5 && maxSingleTickDrop < latest.MaxPool * 0.30f && ratePerSec >= 150;

            if (!isSmoothDrain) return;

            var causes = new List<string>();
            foreach (var deb in latest.Debuffs)
            {
                var low = deb.Name.ToLowerInvariant();
                if (low.Contains("bleed") || low.Contains("corrupted_blood") || low.Contains("ignite") ||
                    low.Contains("poison") || low.Contains("ground_") || low.Contains("degen") ||
                    low.Contains("siphoner") || low.Contains("burn") || low.Contains("caustic") ||
                    low.Contains("desecrat") || low.Contains("blood") || deb.Risk >= ModRiskLevel.High)
                {
                    var label = deb.Charges > 1 ? $"{deb.DisplayName} x{deb.Charges}" : deb.DisplayName;
                    if (!causes.Contains(label)) causes.Add(label);
                }
            }

            // If no matching debuff found, check ground effects right under player's feet!
            if (causes.Count == 0)
            {
                var byType = GameController.EntityListWrapper?.ValidEntitiesByType;
                if (byType != null && byType.TryGetValue(EntityType.Effect, out var effects))
                {
                    foreach (var e in effects)
                    {
                        if (e == null || !e.IsValid || e.DistancePlayer > 18f) continue;
                        if (MapModCatalog.IsDangerousEffect(e.Metadata))
                        {
                            causes.Add(Loc.T("Ground/effect: ", "Лужа/эффект: ") + ShortMetadata(e.Metadata));
                            if (causes.Count >= 2) break;
                        }
                    }
                }
            }

            // Fallback: list any remaining timed non-flask buffs that might be a new league DoT
            if (causes.Count == 0 && latest.Debuffs.Count > 0)
                causes.Add(latest.Debuffs[0].DisplayName);

            var reasonStr = causes.Count > 0 ? string.Join(", ", causes.Take(3)) : Loc.T("Unknown degen (ground/enemy aura — move!)", "Неизвестная постепенка (лужа/аура врага — отойди!)");
            _liveDegenText = Loc.T($"[DEGEN -{ratePerSec}/sec] {reasonStr}", $"[ПОСТЕПЕНКА -{ratePerSec}/сек] {reasonStr}");
            _liveDegenUntil = nowSec + 1.1;
        }
        catch { /* safe ignore */ }
    }

    private void RenderLiveDegenBanner()
    {
        var cam = GameController.IngameState?.Camera;
        float cx = cam != null && cam.Width > 200 ? cam.Width / 2f - 210f : 640f;
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        ImGui.SetNextWindowPos(new Vector2(cx, 158f), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.88f);
        if (ImGui.Begin("##DeathRecapLiveDegen", flags))
        {
            ImGui.TextColored(ColOrange, Esc(_liveDegenText));
        }
        ImGui.End();
    }

    private void RenderBombAlertBanner()
    {
        var cam = GameController.IngameState?.Camera;
        float cx = cam != null && cam.Width > 200 ? cam.Width / 2f - 150f : 700f;
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        ImGui.SetNextWindowPos(new Vector2(cx, 120f), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.88f);
        if (ImGui.Begin("##DeathRecapBombAlert", flags))
        {
            foreach (var b in _activeBombs.Take(3))
                ImGui.TextColored(ColYellow, Loc.T("[DODGE!] ", "[ОТХОДИ!] ") + b);
        }
        ImGui.End();
    }

    private void RenderMainWindow()
    {
        ImGui.SetNextWindowSize(new Vector2(840, 610), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin(Loc.T($"DeathRecap & Map Crafter — {_activeCharName} (F8)", $"DeathRecap и Крафт карт — {_activeCharName} (F8)"), ref _showWindow))
        {
            ImGui.End();
            return;
        }

        if (ImGui.BeginTabBar("##DeathRecapTabs"))
        {
            if (ImGui.BeginTabItem(Loc.T("Death Recap##tab1", "Разбор смерти##tab1")))
            {
                RenderDeathDetailTab();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem(Loc.T("Map Crafter & Blacklist##tab2", "Крафт карт и Бан-лист##tab2")))
            {
                RenderMapCrafterTab();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem(Loc.T("XP & Maps##tab3", "Опыт и Карты##tab3")))
            {
                RenderXpTab();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem(Loc.T($"History ({_history.Count})##tab4", $"История ({_history.Count})##tab4")))
            {
                RenderHistoryTab();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem(Loc.T("Deadly Mods & Stats##tab5", "Смертельные моды##tab5")))
            {
                RenderStatsTab();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem(Loc.T("Current Map & Altars##tab6", "Текущая карта##tab6")))
            {
                RenderCurrentMapTab();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }

        ImGui.End();
    }

    private void RenderMapCrafterTab()
    {
        ImGui.TextColored(ColCyan, Loc.T($"Map Safety Profile for: {_activeCharName}", $"Профиль безопасности карт: {_activeCharName}"));
        if (_visibleSafeMaps + _visibleRerollMaps + _visibleCautionMaps > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(ColGreen, Loc.T($"  | Visible Maps: {_visibleSafeMaps} SAFE", $"  | Видно карт: {_visibleSafeMaps} ГОТОВО"));
            ImGui.SameLine();
            ImGui.TextColored(ColOrange, Loc.T($"{_visibleCautionMaps} CAUTION", $"{_visibleCautionMaps} ОСТОРОЖНО"));
            ImGui.SameLine();
            ImGui.TextColored(ColRed, Loc.T($"{_visibleRerollMaps} REROLL", $"{_visibleRerollMaps} РЕРОЛЛ"));
        }

        // Auto-Detect My Build (primary buttons!)
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.52f, 0.28f, 1f));
        if (ImGui.Button(Loc.T("Auto-Detect My Build (Farm)", "Определить билд (Фарм)")))
        {
            _lastBuildScan = BuildAnalyzer.AnalyzeAndConfigure(GameController, _mapProfile, strictXpMode: false);
            SaveCharacterMapProfile();
            ShowToast(Loc.T($"Auto-configured {_mapProfile.BannedRuleIds.Count} mods for {_activeCharName}!", $"Настроено {_mapProfile.BannedRuleIds.Count} модов для {_activeCharName}!"));
        }
        ImGui.PopStyleColor();
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.18f, 0.40f, 0.68f, 1f));
        if (ImGui.Button(Loc.T("Auto-Detect My Build (Strict XP)", "Определить билд (Строгий XP)")))
        {
            _lastBuildScan = BuildAnalyzer.AnalyzeAndConfigure(GameController, _mapProfile, strictXpMode: true);
            SaveCharacterMapProfile();
            ShowToast(Loc.T($"Strict XP: configured {_mapProfile.BannedRuleIds.Count} mods!", $"Строгий XP: настроено {_mapProfile.BannedRuleIds.Count} модов!"));
        }
        ImGui.PopStyleColor();
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Sync from My Deaths", "Подтянуть из смертей")))
        {
            int added = MapCrafter.SyncBannedFromDeaths(_mapProfile, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value);
            SaveCharacterMapProfile();
            ShowToast(Loc.T($"Added {added} mods from your death history!", $"Добавлено {added} модов из истории смертей!"));
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Clear All", "Очистить всё")))
        {
            _mapProfile.BannedRuleIds.Clear();
            _lastBuildScan = null;
            SaveCharacterMapProfile();
            ShowToast(Loc.T("Blacklist cleared.", "Чёрный список очищен."));
        }

        if (_lastBuildScan != null && !string.IsNullOrEmpty(_lastBuildScan.SummaryLine))
        {
            ImGui.TextColored(ColYellow, Loc.T("Scan: ", "Скан: ") + _lastBuildScan.SummaryLine);
            if (ImGui.CollapsingHeader(Loc.T($"Why these {_lastBuildScan.BannedExplanations.Count} mods were auto-banned (click to view)", $"Почему забанены эти {_lastBuildScan.BannedExplanations.Count} модов (нажми чтобы открыть)")))
            {
                foreach (var ex in _lastBuildScan.BannedExplanations)
                    ImGui.TextColored(ColOrange, " - " + ex);
                foreach (var sf in _lastBuildScan.SafeNotes)
                    ImGui.TextColored(ColGreen, " + " + sf);
            }
        }

        // Combo limit, Min Quantity, Min Pack Size & Juicy thresholds
        ImGui.Spacing();
        int maxCombo = _mapProfile.MaxHighRiskCombo;
        ImGui.SetNextItemWidth(130);
        if (ImGui.SliderInt(Loc.T("Max Risk Combo", "Макс. комбо риска"), ref maxCombo, 0, 5))
        {
            _mapProfile.MaxHighRiskCombo = maxCombo;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        int minQ = _mapProfile.MinItemQuantity;
        ImGui.SetNextItemWidth(130);
        if (ImGui.SliderInt(Loc.T("Min Quant %", "Мин. Quant %"), ref minQ, 0, 120))
        {
            _mapProfile.MinItemQuantity = minQ;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        int minP = _mapProfile.MinPackSize;
        ImGui.SetNextItemWidth(130);
        if (ImGui.SliderInt(Loc.T("Min Pack %", "Мин. Pack %"), ref minP, 0, 50))
        {
            _mapProfile.MinPackSize = minP;
            SaveCharacterMapProfile();
        }

        int jQ = _mapProfile.JuicyMinQuantity;
        ImGui.SetNextItemWidth(130);
        if (ImGui.SliderInt(Loc.T("Juicy Quant %", "Жирная Quant %"), ref jQ, 0, 150))
        {
            _mapProfile.JuicyMinQuantity = jQ;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        int jP = _mapProfile.JuicyMinPackSize;
        ImGui.SetNextItemWidth(130);
        if (ImGui.SliderInt(Loc.T("Juicy Pack %", "Жирная Pack %"), ref jP, 0, 60))
        {
            _mapProfile.JuicyMinPackSize = jP;
            SaveCharacterMapProfile();
        }

        bool autoBan = _mapProfile.AutoBanFromDeaths;
        if (ImGui.Checkbox(Loc.T($"Auto-ban after {Settings.MapRiskMinDeaths.Value}+ deaths", $"Авто-бан от {Settings.MapRiskMinDeaths.Value}+ смертей"), ref autoBan))
        {
            _mapProfile.AutoBanFromDeaths = autoBan;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        int minDeathRate = _mapProfile.AutoBanMinDeathRatePct;
        ImGui.SetNextItemWidth(115);
        if (ImGui.SliderInt(Loc.T("Min Death %", "Порог смертн. %"), ref minDeathRate, 0, 100))
        {
            _mapProfile.AutoBanMinDeathRatePct = minDeathRate;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        bool reqQual = _mapProfile.Require20Quality;
        if (ImGui.Checkbox(Loc.T("Chisel to 20% hint", "Подсказка Резцов 20%"), ref reqQual))
        {
            _mapProfile.Require20Quality = reqQual;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        bool vaalHint = _mapProfile.SuggestVaalOnSafe;
        if (ImGui.Checkbox(Loc.T("Suggest Vaal on Safe", "Советовать Ваал"), ref vaalHint))
        {
            _mapProfile.SuggestVaalOnSafe = vaalHint;
            SaveCharacterMapProfile();
        }

        // Live generated Crafting Regex (includes both manual and auto-banned rules)
        var craftRegex = MapCrafter.BuildCraftRegex(_mapProfile, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value);
        ImGui.Separator();
        ImGui.TextColored(ColGreen, Loc.T($"CRAFTING REGEX ({craftRegex.Length}/250 chars) — paste into Stash search:", $"REGEX ДЛЯ ТАЙНИКА ({craftRegex.Length}/250 симв.) — вставь в поиск тайника:"));
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Copy Craft Regex", "Копировать Regex")))
        {
            CopyToClipboardSafe(craftRegex);
            ShowToast(Loc.T("Craft Regex copied to clipboard!", "Regex скопирован в буфер!"));
        }
        if (GameController.ElapsedMs / 1000.0 < _toastUntil)
        {
            ImGui.SameLine();
            ImGui.TextColored(ColGreen, Esc(_toastText));
        }
        if (!string.IsNullOrEmpty(craftRegex))
            ImGui.TextWrapped(craftRegex);
        else
            ImGui.TextColored(ColGray, Loc.T("Select mods below to generate regex.", "Выбери моды ниже, чтобы собрать regex."));

        ImGui.Separator();
        ImGui.TextColored(ColYellow, Loc.T($"BANNED MAP MODS ({MapCrafter.Rules.Length} rules — checked or [AUTO] = Red X + excluded in Regex):", $"ЧЁРНЫЙ СПИСОК МОДОВ ({MapCrafter.Rules.Length} правил — галочка или [АВТО] = красный X + в Regex):"));

        // Two-column checklist of all map rules
        ImGui.BeginChild("##MapRulesScroll", new Vector2(0, 0));
        ImGui.Columns(2, "##MapRulesCols", false);
        for (int i = 0; i < MapCrafter.Rules.Length; i++)
        {
            var rule = MapCrafter.Rules[i];
            bool banned = _mapProfile.BannedRuleIds.Contains(rule.Id);
            var mortality = MapCrafter.EvaluateRuleMortality(rule, _mapProfile, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value);
            var statTag = MapCrafter.FormatMortalityTag(mortality);
            var autoTag = (!banned && mortality.IsAutoBanned) ? Loc.T(" [AUTO]", " [АВТО]") : "";
            var label = $"{rule.DisplayName}{statTag}{autoTag}##{rule.Id}";

            ImGui.PushStyleColor(ImGuiCol.Text, (banned || mortality.IsAutoBanned) ? ColRed : RiskColor(rule.Risk));
            if (ImGui.Checkbox(label, ref banned))
            {
                if (banned) _mapProfile.BannedRuleIds.Add(rule.Id);
                else _mapProfile.BannedRuleIds.Remove(rule.Id);
                SaveCharacterMapProfile();
            }
            ImGui.PopStyleColor();
            ImGui.NextColumn();
        }
        ImGui.Columns(1);
        ImGui.EndChild();
    }

    private void RenderDeathDetailTab()
    {
        if (_history.Count == 0)
        {
            ImGui.TextColored(ColGray, Loc.T("No deaths or near-deaths recorded yet.", "Смертей и просадок пока не записано."));
            ImGui.TextColored(ColGray, Loc.T("This window will auto-open as soon as you die in a combat zone.", "Окно откроется само, как только ты умрёшь в боевой зоне."));
            ImGui.Spacing();
            if (ImGui.Button(Loc.T("Add Test Death (preview UI)", "Добавить тест-смерть (проверить окно)")))
                AddTestDeathRecord();
            return;
        }

        if (_selectedIndex < 0 || _selectedIndex >= _history.Count)
            _selectedIndex = 0;

        var rec = _history[_selectedIndex];
        var catColor = rec.Category switch
        {
            DeathCategory.ChaosBypassEs => ColPurple,
            DeathCategory.OneShot => ColRed,
            DeathCategory.BurstHits => ColOrange,
            DeathCategory.DegenDot => ColYellow,
            _ => ColCyan
        };

        ImGui.TextColored(catColor, $"[{rec.CategoryLabel}]");
        ImGui.SameLine();
        ImGui.Text(Loc.T(
            $"{rec.AreaName} (lvl {rec.AreaLevel}) | {rec.LeagueMechanic} - {rec.Timestamp:HH:mm:ss dd.MM}",
            $"{rec.AreaName} (ур. {rec.AreaLevel}) | {rec.LeagueMechanic} - {rec.Timestamp:HH:mm:ss dd.MM}"));

        if (ImGui.SmallButton(Loc.T("Copy Report", "Скопировать отчёт")))
        {
            CopyToClipboardSafe(MapModCatalog.BuildClipboardReport(rec));
            ShowToast(Loc.T("Report copied to clipboard!", "Отчёт скопирован в буфер!"));
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Screenshots", "Скриншоты")))
        {
            try
            {
                Directory.CreateDirectory(_screenshotsDir);
                Process.Start(new ProcessStartInfo { FileName = _screenshotsDir, UseShellExecute = true });
            }
            catch { /* ignore */ }
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Test", "Тест")))
            AddTestDeathRecord();
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Reset Settings", "Сброс настроек")))
        {
            Settings.ApplyDefaults();
            Loc.Refresh(Settings.Language.Value, GameController?.Area?.CurrentArea?.DisplayName);
            ShowToast(Loc.T("Settings reset!", "Настройки сброшены!"));
        }

        if (GameController.ElapsedMs / 1000.0 < _toastUntil)
        {
            ImGui.SameLine();
            ImGui.TextColored(ColGreen, Esc(_toastText));
        }

        ImGui.Text(Esc(Loc.T(
            $"Pool: {rec.MaxHp} HP + {rec.MaxEs} ES | Max Hit: -{rec.LargestSingleHit} ({rec.LargestHitPct:F0}%) | Time to die: {rec.TimeToDieSec:F2}s | ES left: {rec.RemainingEsAtDeath}",
            $"Пул: {rec.MaxHp} ХП + {rec.MaxEs} ЭЩ | Макс. удар: -{rec.LargestSingleHit} ({rec.LargestHitPct:F0}%) | Время падения: {rec.TimeToDieSec:F2}с | Остаток ЭЩ: {rec.RemainingEsAtDeath}")));
        ImGui.Separator();

        ImGui.TextColored(ColYellow, Loc.T("WHY YOU DIED (SUMMARY):", "ПОЧЕМУ ТЫ УМЕР (ПРОСТОЙ РАЗБОР):"));
        foreach (var line in rec.VerdictLines)
            ImGui.TextWrapped(Esc(" • " + line));

        if (rec.Recommendations.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(ColGreen, Loc.T("WHAT TO DO:", "ЧТО СДЕЛАТЬ:"));
            foreach (var r in rec.Recommendations)
                ImGui.TextWrapped(Esc(" → " + r));
        }

        if (rec.MissingDefenses.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(ColOrange, Loc.T("MISSING DEFENSES:", "НЕ РАБОТАЛО ИЗ ЗАЩИТ:"));
            foreach (var m in rec.MissingDefenses)
                ImGui.TextWrapped(Esc(" ! " + m));
        }

        ImGui.Separator();

        if (rec.HpGraph.Length > 1)
        {
            ImGui.Columns(2, "##Graphs", false);
            ImGui.PushStyleColor(ImGuiCol.PlotLines, ColRed);
            ImGui.PlotLines(Loc.T("HP (last sec)", "ХП (посл. сек)"), ref rec.HpGraph[0], rec.HpGraph.Length, 0, $"Max HP: {rec.MaxHp}", 0, rec.MaxHp, new Vector2(-1, 60));
            ImGui.PopStyleColor();
            ImGui.NextColumn();
            if (rec.MaxEs > 0)
            {
                ImGui.PushStyleColor(ImGuiCol.PlotLines, ColCyan);
                ImGui.PlotLines(Loc.T("ES (last sec)", "ЭЩ (посл. сек)"), ref rec.EsGraph[0], rec.EsGraph.Length, 0, $"Max ES: {rec.MaxEs}", 0, rec.MaxEs, new Vector2(-1, 60));
                ImGui.PopStyleColor();
            }
            ImGui.Columns(1);
        }

        if (ImGui.CollapsingHeader(Loc.T($"Details: Debuffs ({rec.DebuffsAtDeath.Count})##deb", $"Подробности: Дебаффы ({rec.DebuffsAtDeath.Count})##deb")))
        {
            if (rec.DebuffsAtDeath.Count == 0)
                ImGui.TextColored(ColGray, Loc.T("  No dangerous debuffs recorded.", "  Опасных дебаффов не зафиксировано."));
            else
            {
                foreach (var d in rec.DebuffsAtDeath)
                    ImGui.TextColored(RiskColor(d.Risk), Esc($" • {d.DisplayName} x{d.Charges} ({d.Timer:F1}{Loc.T("s", "с")})"));
            }
        }

        var badMods = rec.MapMods.Where(m => m.Risk >= ModRiskLevel.Medium).ToList();
        var badAltars = rec.AltarMods.Where(a => a.Risk >= ModRiskLevel.Medium).ToList();
        if (ImGui.CollapsingHeader(Loc.T($"Details: Dangerous Map & Altar Mods ({badMods.Count + badAltars.Count})##mods", $"Подробности: Опасные моды карты и алтарей ({badMods.Count + badAltars.Count})##mods")))
        {
            foreach (var a in badAltars)
                ImGui.TextColored(ColPurple, Esc($" • {a.Label}"));
            foreach (var m in badMods)
                ImGui.TextColored(RiskColor(m.Risk), Esc($" • {m.Label}"));
            if (badMods.Count == 0 && badAltars.Count == 0)
                ImGui.TextColored(ColGray, Loc.T("  No dangerous map mods found.", "  Опасных модов карты не найдено."));
        }

        if (ImGui.CollapsingHeader(Loc.T($"Details: Nearby Enemies ({rec.NearbyThreats.Count}) & Damage Timeline ({rec.Spikes.Count})##en", $"Подробности: Враги рядом ({rec.NearbyThreats.Count}) и таймлайн урона ({rec.Spikes.Count})##en")))
        {
            foreach (var t in rec.NearbyThreats.Take(6))
            {
                var col = t.Rarity == "Unique" ? ColOrange : t.Rarity == "Rare" ? ColYellow : ColGray;
                var modsTxt = t.DangerousMods.Count > 0
                    ? Loc.T(" | Danger: ", " | Опасно: ") + string.Join(", ", t.DangerousMods.Select(MapModCatalog.TranslateMonsterMod).Distinct())
                    : "";
                ImGui.TextColored(col, Esc(Loc.T(
                    $" • [{t.Rarity}] {t.Name} (dist {t.Distance:F0}){modsTxt}",
                    $" • [{t.Rarity}] {t.Name} (дист. {t.Distance:F0}){modsTxt}")));
            }
            ImGui.Separator();
            foreach (var s in rec.Spikes.TakeLast(10))
            {
                var c = s.PoolPctLost >= 40f || s.PoolAfter == 0 ? ColRed : ColOrange;
                ImGui.TextColored(c, Esc(Loc.T(
                    $" -{s.SecondsBefore:F2}s: -{s.HpLost} HP / -{s.EsLost} ES (total -{s.TotalLost}, {s.PoolPctLost:F0}%) -> left {s.PoolAfter} {s.Note}",
                    $" -{s.SecondsBefore:F2}с: -{s.HpLost} ХП / -{s.EsLost} ЭЩ (итого -{s.TotalLost}, {s.PoolPctLost:F0}%) -> осталось {s.PoolAfter} {s.Note}")));
            }
        }
    }

    private void RenderXpTab()
    {
        double earnedPct = _xpTracker.XpToLevelPct(_xpTracker.SessionGrossXp);
        double lostPct = _xpTracker.XpToLevelPct(_xpTracker.SessionLostXp);
        double netPct = earnedPct - lostPct;
        var activeTs = TimeSpan.FromSeconds(_xpTracker.SessionActiveSec);

        ImGui.TextColored(ColCyan, Loc.T(
            $"Level {_xpTracker.CurrentLevel} ({_xpTracker.CurrentLevelPct:F2}%%)  |  ETA to {_xpTracker.CurrentLevel + 1}: {_xpTracker.GetEtaToNextLevel()}",
            $"Уровень {_xpTracker.CurrentLevel} ({_xpTracker.CurrentLevelPct:F2}%%)  |  До {_xpTracker.CurrentLevel + 1} ур.: {_xpTracker.GetEtaToNextLevel()}"));
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Reset Session", "Сбросить сессию")))
        {
            _xpTracker.ResetSession(GameController.ElapsedMs / 1000.0);
            ShowToast(Loc.T("XP session reset.", "Сессия опыта сброшена."));
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Clear Map Log", "Очистить журнал")))
        {
            _xpTracker.ClearHistory();
            ShowToast(Loc.T("Map XP log cleared.", "Журнал карт очищен."));
        }

        ImGui.Text(Loc.T(
            $"Combat time: {(int)activeTs.TotalMinutes}m {activeTs.Seconds:D2}s  |  Gross XP/h: +{_xpTracker.GetSessionGrossPctPerHour():F1}%%/h  |  Net XP/h: {_xpTracker.GetSessionNetPctPerHour():+0.0;-0.0;0.0}%%/h ({_xpTracker.GetSessionNetMillionsPerHour():+0.0;-0.0;0.0}M/h)",
            $"В бою: {(int)activeTs.TotalMinutes}м {activeTs.Seconds:D2}с  |  Грязный XP/ч: +{_xpTracker.GetSessionGrossPctPerHour():F1}%%/ч  |  Чистый XP/ч: {_xpTracker.GetSessionNetPctPerHour():+0.0;-0.0;0.0}%%/ч ({_xpTracker.GetSessionNetMillionsPerHour():+0.0;-0.0;0.0}M/ч)"));
        ImGui.TextColored(ColGreen, Loc.T($"Session Earned: +{earnedPct:F2}%%", $"Набрано за сессию: +{earnedPct:F2}%%"));
        ImGui.SameLine();
        ImGui.TextColored(lostPct > 0 ? ColRed : ColGray, Loc.T($" | Lost on Deaths ({_xpTracker.SessionDeaths}): -{lostPct:F2}%%", $" | Потеряно на смертях ({_xpTracker.SessionDeaths}): -{lostPct:F2}%%"));
        ImGui.SameLine();
        ImGui.TextColored(netPct >= 0 ? ColCyan : ColRed, Loc.T($" | Net: {netPct:+0.00;-0.00;0.00}%%", $" | Итого: {netPct:+0.00;-0.00;0.00}%%"));

        if (_xpTracker.ActiveRun != null)
        {
            var r = _xpTracker.ActiveRun;
            var d = TimeSpan.FromSeconds(r.DurationSec);
            ImGui.TextColored(ColYellow, Loc.T(
                $"Active Map: {r.AreaName} (lvl {r.AreaLevel}) | {(int)d.TotalMinutes}:{d.Seconds:D2} | Net {r.NetLevelPct:+0.00;-0.00;0.00}%% ({r.NetPctPerHour:+0.0;-0.0;0.0}%%/h) | Deaths: {r.Deaths}",
                $"Текущая карта: {r.AreaName} (ур. {r.AreaLevel}) | {(int)d.TotalMinutes}:{d.Seconds:D2} | Чистый {r.NetLevelPct:+0.00;-0.00;0.00}%% ({r.NetPctPerHour:+0.0;-0.0;0.0}%%/ч) | Смертей: {r.Deaths}"));
        }

        ImGui.Separator();

        var runs = _xpTracker.Runs;
        if (runs.Count == 0)
        {
            ImGui.TextColored(ColGray, Loc.T("Finish 1-2 maps to see your Map XP/hour leaderboard here.", "Пройди 1–2 карты, чтобы увидеть рейтинг карт по XP/час."));
            return;
        }

        // Leaderboard: Best Maps by Net XP/hour
        ImGui.TextColored(ColGreen, Loc.T("BEST MAPS BY NET XP/HOUR:", "ЛУЧШИЕ КАРТЫ ПО ЧИСТОМУ XP/ЧАС:"));
        var byMap = runs
            .GroupBy(r => r.AreaName)
            .Select(g => new
            {
                Area = g.Key,
                Count = g.Count(),
                AvgDur = g.Average(x => x.DurationSec),
                AvgNetPct = g.Average(x => x.NetLevelPct),
                AvgGrossPctH = g.Average(x => x.GrossPctPerHour),
                AvgNetPctH = g.Average(x => x.NetPctPerHour),
                Deaths = g.Sum(x => x.Deaths)
            })
            .OrderByDescending(x => x.AvgNetPctH)
            .Take(10)
            .ToList();

        foreach (var bm in byMap)
        {
            var dur = TimeSpan.FromSeconds(bm.AvgDur);
            var col = bm.Deaths > 0 ? ColOrange : (bm.AvgNetPctH >= 20 ? ColGreen : ColWhite);
            ImGui.TextColored(col, Loc.T(
                $" - {bm.Area} ({bm.Count} runs, avg {(int)dur.TotalMinutes}:{dur.Seconds:D2}): avg {bm.AvgNetPct:+0.00;-0.00;0.00}%%/map | Net {bm.AvgNetPctH:+0.0;-0.0;0.0}%%/h (Gross +{bm.AvgGrossPctH:F1}%%/h) | Deaths: {bm.Deaths}",
                $" - {bm.Area} ({bm.Count} карт, ср. {(int)dur.TotalMinutes}:{dur.Seconds:D2}): ср. {bm.AvgNetPct:+0.00;-0.00;0.00}%%/карта | Чист. {bm.AvgNetPctH:+0.0;-0.0;0.0}%%/ч (Грязн. +{bm.AvgGrossPctH:F1}%%/ч) | Смертей: {bm.Deaths}"));
        }

        ImGui.Separator();
        ImGui.TextColored(ColCyan, Loc.T($"RECENT MAPS ({runs.Count}):", $"ПОСЛЕДНИЕ КАРТЫ ({runs.Count}):"));
        ImGui.BeginChild("##XpRunsScroll", new Vector2(0, 0));
        foreach (var r in runs.Take(40))
        {
            var dur = TimeSpan.FromSeconds(r.DurationSec);
            var col = r.Deaths > 0 ? ColRed : (r.NetLevelPct >= 1.5 ? ColGreen : ColGray);
            ImGui.TextColored(col, Loc.T(
                $" {r.Timestamp:dd.MM HH:mm} | {r.AreaName} (lvl {r.AreaLevel}) | {(int)dur.TotalMinutes}:{dur.Seconds:D2} | {r.NetLevelPct:+0.00;-0.00;0.00}%% ({r.NetPctPerHour:+0.0;-0.0;0.0}%%/h) | +{r.GrossXpGained / 1_000_000.0:F2}M | Deaths: {r.Deaths}",
                $" {r.Timestamp:dd.MM HH:mm} | {r.AreaName} (ур. {r.AreaLevel}) | {(int)dur.TotalMinutes}:{dur.Seconds:D2} | {r.NetLevelPct:+0.00;-0.00;0.00}%% ({r.NetPctPerHour:+0.0;-0.0;0.0}%%/ч) | +{r.GrossXpGained / 1_000_000.0:F2}M | Смертей: {r.Deaths}"));
        }
        ImGui.EndChild();
    }

    private void RenderHistoryTab()
    {
        ImGui.Checkbox(Loc.T("Deaths only (hide Near-Death)", "Только смерти (скрыть просадки)"), ref _filterDeathsOnly);
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Add Test Death", "Добавить тест")))
            AddTestDeathRecord();
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Reset Settings", "Сброс настроек")))
        {
            Settings.ApplyDefaults();
            Loc.Refresh(Settings.Language.Value, GameController?.Area?.CurrentArea?.DisplayName);
            ShowToast(Loc.T("Settings reset to defaults!", "Настройки сброшены по умолчанию!"));
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Clear History", "Очистить историю")))
        {
            _history.Clear();
            _selectedIndex = -1;
            RebuildModDeathStats();
            PersistHistory();
        }
        ImGui.Separator();

        for (int i = 0; i < _history.Count; i++)
        {
            var r = _history[i];
            if (_filterDeathsOnly && r.IsNearDeath) continue;
            var label = $"{r.Timestamp:dd.MM HH:mm} | [{r.CategoryLabel}] | {r.LeagueMechanic} | {r.AreaName} ({Loc.T("lvl", "ур.")} {r.AreaLevel}) | -{r.LargestSingleHit} ({r.LargestHitPct:F0}%)##row{i}";
            if (ImGui.Selectable(label, i == _selectedIndex))
                _selectedIndex = i;
        }
    }

    private void RenderStatsTab()
    {
        ImGui.Checkbox(Loc.T($"Only {_activeCharName}", $"Только {_activeCharName}"), ref _statsActiveCharOnly);
        ImGui.SameLine();

        var scopedHistory = _statsActiveCharOnly
            ? _history.Where(x => MatchesActiveCharacter(x.CharacterName)).ToList()
            : _history;

        var deaths = scopedHistory.Where(x => !x.IsNearDeath && !x.IsTestRecord).ToList();
        var includeTests = deaths.Count == 0;
        if (includeTests) deaths = scopedHistory.Where(x => !x.IsNearDeath).ToList();

        ImGui.Text(Loc.T(
            $"| Deaths: {deaths.Count} (Near-Death: {scopedHistory.Count(x => x.IsNearDeath)}){(includeTests && deaths.Count > 0 ? " [test]" : "")}",
            $"| Смертей: {deaths.Count} (Просадок: {scopedHistory.Count(x => x.IsNearDeath)}){(includeTests && deaths.Count > 0 ? " [тест]" : "")}"));
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Copy Session Summary", "Скопировать сводку за сессию")))
        {
            CopyToClipboardSafe(MapModCatalog.BuildSessionSummaryReport(_activeCharName, scopedHistory, _xpTracker));
            ShowToast(Loc.T("Session summary copied!", "Сводка за сессию скопирована!"));
        }
        if (GameController.ElapsedMs / 1000.0 < _toastUntil)
        {
            ImGui.SameLine();
            ImGui.TextColored(ColGreen, Esc(_toastText));
        }
        if (deaths.Count == 0)
        {
            ImGui.TextColored(ColGray, Loc.T("Record 2-3 deaths to see which map mods & mechanics kill you most often.", "Запиши 2–3 смерти, чтобы увидеть, какие моды карт и механики убивают тебя чаще всего."));
            return;
        }

        var modGroups = deaths
            .SelectMany(d => d.MapMods.Where(m => m.Risk >= ModRiskLevel.Medium).GroupBy(m => m.StatKey, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
            .GroupBy(m => m.StatKey, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var key = g.Key;
                var cnt = g.Count();
                int runs = 0;
                if (_statsActiveCharOnly && _mapProfile.ModMapRuns != null)
                    _mapProfile.ModMapRuns.TryGetValue(key, out runs);
                int effRuns = Math.Max(runs, cnt);
                float rate = effRuns > 0 ? (float)cnt / effRuns * 100f : 0f;
                return new { Key = key, Sample = g.First(), Label = g.First().Label.Split(':')[0], Count = cnt, Runs = runs, EffRuns = effRuns, Rate = rate, Risk = g.First().Risk };
            })
            .OrderByDescending(x => x.Runs > 0 ? x.Rate : 0f)
            .ThenByDescending(x => x.Count)
            .ThenByDescending(x => x.Risk)
            .ToList();

        var minDeaths = Settings.MapRiskMinDeaths.Value;
        var minRate = _mapProfile.AutoBanMinDeathRatePct;
        var deadlyForRegex = modGroups
            .Where(x => x.Count >= minDeaths && (minRate <= 0 || x.Runs == 0 || x.Rate >= minRate))
            .Select(x => x.Sample)
            .ToList();
        if (deadlyForRegex.Count == 0)
            deadlyForRegex = modGroups.Select(x => x.Sample).ToList();

        var regex = MapModCatalog.BuildMapRerollRegex(deadlyForRegex);
        if (!string.IsNullOrEmpty(regex))
        {
            ImGui.Separator();
            ImGui.TextColored(ColGreen, Loc.T($"AUTO DEATH-HISTORY REGEX ({regex.Length}/250 chars):", $"АВТО-REGEX ПО ИСТОРИИ СМЕРТЕЙ ({regex.Length}/250 симв.):"));
            ImGui.SameLine();
            if (ImGui.SmallButton(Loc.T("Copy Death Regex", "Копировать Death Regex")))
            {
                CopyToClipboardSafe(regex);
                ShowToast(Loc.T("Death regex copied!", "Death Regex скопирован!"));
            }
            if (GameController.ElapsedMs / 1000.0 < _toastUntil)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColGreen, Esc(_toastText));
            }
            ImGui.TextWrapped(regex);
        }

        ImGui.Separator();
        ImGui.TextColored(ColRed, Loc.T("TOP MAP MODS YOU DIE TO MOST OFTEN:", "ТОП МОДОВ КАРТ ПО СМЕРТНОСТИ:"));
        foreach (var mg in modGroups.Take(12))
        {
            var pctOfDeaths = (float)mg.Count / deaths.Count * 100f;
            var runInfo = mg.Runs > 0
                ? Loc.T($" | {mg.Count}/{mg.EffRuns} maps = {mg.Rate:F0}% lethal", $" | {mg.Count}/{mg.EffRuns} карт = {mg.Rate:F0}% смертн.")
                : "";
            ImGui.TextColored(RiskColor(mg.Risk), Loc.T(
                $" - {mg.Label}: {mg.Count} deaths ({pctOfDeaths:F0}% of deaths){runInfo}",
                $" - {mg.Label}: {mg.Count} смертей ({pctOfDeaths:F0}% всех смертей){runInfo}"));
        }

        ImGui.Spacing();
        ImGui.TextColored(ColPurple, Loc.T("DEADLIEST MECHANICS:", "САМЫЕ ОПАСНЫЕ МЕХАНИКИ:"));
        foreach (var grp in deaths.GroupBy(d => d.LeagueMechanic).OrderByDescending(g => g.Count()))
        {
            var cnt = grp.Count();
            ImGui.Text(Loc.T(
                $" - {grp.Key}: {cnt} deaths ({(float)cnt / deaths.Count * 100f:F0}%)",
                $" - {grp.Key}: {cnt} смертей ({(float)cnt / deaths.Count * 100f:F0}%)"));
        }

        ImGui.Spacing();
        ImGui.TextColored(ColOrange, Loc.T("TOP DEBUFFS AT DEATH:", "ТОП ДЕБАФФОВ ПРИ СМЕРТИ:"));
        var debGroups = deaths
            .SelectMany(d => d.DebuffsAtDeath.Where(b => b.Risk >= ModRiskLevel.Medium))
            .GroupBy(b => b.DisplayName)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(10)
            .ToList();
        foreach (var dg in debGroups)
            ImGui.Text($" - {dg.Name}: {dg.Count} ({(float)dg.Count / deaths.Count * 100f:F0}%)");

        ImGui.Spacing();
        ImGui.TextColored(ColCyan, Loc.T("DEATH TYPES:", "ТИПЫ СМЕРТЕЙ:"));
        foreach (var grp in deaths.GroupBy(d => d.CategoryLabel).OrderByDescending(g => g.Count()))
        {
            var cnt = grp.Count();
            ImGui.Text($" - {grp.Key}: {cnt} ({(float)cnt / deaths.Count * 100f:F0}%)");
        }
    }

    private void RenderCurrentMapTab()
    {
        var area = GameController.Area?.CurrentArea;
        ImGui.Text(Loc.T(
            $"Current area: {area?.DisplayName ?? area?.Name ?? "-"} (lvl {area?.RealLevel ?? 0})",
            $"Текущая зона: {area?.DisplayName ?? area?.Name ?? "-"} (ур. {area?.RealLevel ?? 0})"));
        ImGui.Separator();

        if (_currentAltarMods.Count > 0)
        {
            ImGui.TextColored(ColPurple, Loc.T($"ALTAR / MID-MAP MODS ADDED AFTER ENTRY ({_currentAltarMods.Count}):", $"МОДЫ АЛТАРЕЙ, ДОБАВЛЕННЫЕ НА КАРТЕ ({_currentAltarMods.Count}):"));
            foreach (var a in _currentAltarMods)
                ImGui.TextColored(RiskColor(a.Risk), $" - {a.Label}");
            ImGui.Separator();
        }

        if (_currentMapMods.Count == 0)
        {
            ImGui.TextColored(ColGray, Loc.T("No map mods (Town/Hideout or non-map area).", "Модов карты нет (город, убежище или обычная локация)."));
            return;
        }

        ImGui.TextColored(ColCyan, Loc.T($"ALL MAP MODS ({_currentMapMods.Count}):", $"ВСЕ МОДЫ КАРТЫ ({_currentMapMods.Count}):"));
        foreach (var m in _currentMapMods)
        {
            _mapModDeathCounts.TryGetValue(m.StatKey, out var pastDeaths);
            int runs = 0;
            _mapProfile.ModMapRuns?.TryGetValue(m.StatKey, out runs);
            int effRuns = Math.Max(runs, pastDeaths);
            float rate = effRuns > 0 ? (float)pastDeaths / effRuns * 100f : 0f;
            var suffix = pastDeaths > 0
                ? (runs > 0
                    ? Loc.T($"  [!] {pastDeaths}/{effRuns} maps = {rate:F0}% lethal", $"  [!] {pastDeaths}/{effRuns} карт = {rate:F0}% смертн.")
                    : Loc.T($"  [!] died on this mod: {pastDeaths}x", $"  [!] смертей на этом моде: {pastDeaths}"))
                : "";
            bool highRisk = pastDeaths >= Settings.MapRiskMinDeaths.Value &&
                            (_mapProfile.AutoBanMinDeathRatePct <= 0 || runs == 0 || rate >= _mapProfile.AutoBanMinDeathRatePct);
            ImGui.TextColored(highRisk ? ColRed : RiskColor(m.Risk), $" - {m.Label}{suffix}");
        }
    }

    private static Vector4 RiskColor(ModRiskLevel risk) => risk switch
    {
        ModRiskLevel.Critical => ColRed,
        ModRiskLevel.High => ColOrange,
        ModRiskLevel.Medium => ColYellow,
        _ => ColGray
    };

    private static string ShortMetadata(string meta)
    {
        if (string.IsNullOrWhiteSpace(meta)) return "Unknown";
        var parts = meta.Split('/');
        return parts.Length > 0 ? parts[^1] : meta;
    }
}
