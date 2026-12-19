using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Windows.Forms;
using ExileCore;
using ExileCore.PoEMemory.Components;
using ExileCore.Shared.Nodes;
using ImGuiNET;
using Newtonsoft.Json;

namespace DeathRecap;

public partial class DeathRecapPlugin : BaseSettingsPlugin<DeathRecapSettings>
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

    // Sacred Flora (Harvest 3.30) overlay state (prevents sound spam per entity/roll)
    private readonly Dictionary<uint, string> _lastFloraSignatures = new();
    private bool _crafterFloraTab;
    private double _areaEnteredAtSec;
    private double _lastAutoPanicSec = -999;
    private string _activeCharName = "Default";
    private CharacterMapProfile _mapProfile = new();
    private BuildAnalysisReport _lastBuildScan;
    private bool _crafterT17Tab;
    private int _visibleJuicyMaps;
    private int _visibleSafeMaps;
    private int _visiblePrepMaps;
    private int _visibleLowQpMaps;
    private int _visibleCautionMaps;
    private int _visibleRerollMaps;
    private int _visibleBrickedMaps;

    // Craft STOP-SAFE live state
    private long _lastHoverMapAddr;
    private MapCraftVerdict _lastHoverMapVerdict = MapCraftVerdict.Safe;
    private double _craftStopBannerUntil;
    private string _craftStopBannerText = "";

    // Death Spot & Killer Highlight
    private uint _lastDeathAreaHash;
    private Vector3 _lastDeathWorldPos;
    private bool _hasDeathSpot;
    private readonly HashSet<uint> _lastDeathKillerIds = new();

    // Subsystems: XP Tracker, Audio/TTS, Poe.Ninja Prices
    private readonly XpTracker _xpTracker = new();
    private readonly AudioAlertManager _audio = new();
    private readonly NinjaPriceService _ninja = new();
    private double _lastXpPollTime;
    private double _lastNinjaPollTime;

    // Live Bomb / Hazard Alert & Live Degen Alert
    private readonly List<(string Label, AudioAlertKind AudioKind)> _activeBombs = new();
    private double _lastBombScanTime;
    private string _liveDegenText = "";
    private double _liveDegenUntil;

    // Timers & state
    private double _lastSampleTime;
    private double _lastGameTimeSec;
    private double _lastMapPollTime;
    private double _lastHitScanTime;
    private double _lastSafetyCheckTime;
    private double _lastNearDeathTime = -999;

    private bool _wasAlive;
    private bool _recordedCurrentDeath;
    private bool _showWindow;
    private bool _showMiniRecap;
    private double _miniRecapShownAtSec;
    private int _selectedIndex = -1;
    private bool _filterDeathsOnly;
    private bool _statsActiveCharOnly = true;
    private string _toastText = "";
    private double _toastUntil;
    private string _historyPath = "";
    private string _screenshotsDir = "";

    // Poe.Ninja live inventory summary
    private double _lastInvTotalChaos;
    private int _lastInvPricedCount;
    private readonly List<(string Name, int Stack, double TotalChaos)> _lastInvTopItems = new();
    private string _ninjaSearchQuery = "";

    private bool _everSawAg;
    private bool _everSawSentinel;
    private double _lastMinionScanTime;
    private bool _cachedHasAg;
    private bool _cachedHasSentinel;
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

    public override bool Initialise()
    {
        Name = "DeathRecap";
        Loc.Refresh(Settings.Language.Value);
        _historyPath = Path.Combine(ConfigDirectory, "death_history.json");
        _screenshotsDir = Path.Combine(ConfigDirectory, "screenshots");

        _audio.Initialize(ConfigDirectory, DirectoryFullName);
        _ninja.Initialize(ConfigDirectory);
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

    public override void Dispose()
    {
        _audio.Dispose();
        _ninja.Dispose();
        base.Dispose();
    }

    public override void AreaChange(AreaInstance area)
    {
        Loc.Refresh(Settings.Language.Value, area?.DisplayName ?? area?.Name);
        _ringBuffer.Clear();
        _hitAttackerBuffer.Clear();
        _liveSafetyWarnings.Clear();
        _activeBombs.Clear();
        _cachedHasAg = false;
        _cachedHasSentinel = false;
        _lastMinionScanTime = 0;
        _wasAlive = false;
        _recordedCurrentDeath = false;
        _lastGameTimeSec = 0;
        _baselineMapStats.Clear();
        _baselineCaptured = false;
        _currentMapMods.Clear();
        _currentAltarMods.Clear();
        _lastFloraSignatures.Clear();
        _areaEnteredAtSec = GameController.ElapsedMs / 1000.0;

        if (Settings.EnableDeathRecapModule.Value || Settings.EnableMapCrafterModule.Value || Settings.EnableCombatAlertsModule.Value)
            EnsureCharacterProfileLoaded();

        if (Settings.EnableDeathRecapModule.Value || Settings.EnableCombatAlertsModule.Value)
            PollMapAndAltarMods();

        if (Settings.EnableXpTrackerModule.Value)
        {
            bool isCombat = area != null && !area.IsTown && !area.IsHideout && !area.IsPeaceful;
            var hash = GameController.IngameState?.Data?.CurrentAreaHash ?? 0;
            var nowSec = GameController.ElapsedMs / 1000.0;
            _xpTracker.OnAreaChange(_activeCharName, area?.DisplayName ?? area?.Name ?? "Area", area?.RealLevel ?? 0, hash, isCombat, nowSec);
        }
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

        bool modRecap = Settings.EnableDeathRecapModule.Value;
        bool modCrafter = Settings.EnableMapCrafterModule.Value;
        bool modAlerts = Settings.EnableCombatAlertsModule.Value;
        bool modXp = Settings.EnableXpTrackerModule.Value;
        bool modPrices = Settings.EnableNinjaPriceModule.Value;

        // Zero-CPU fast exit if all subsystems are disabled
        if (!modRecap && !modCrafter && !modAlerts && !modXp && !modPrices)
            return null;

        Loc.Refresh(Settings.Language.Value, GameController.Area?.CurrentArea?.DisplayName);

        if (modRecap || modCrafter || modAlerts || modXp)
            EnsureCharacterProfileLoaded();

        var area = GameController.Area?.CurrentArea;
        bool isCombatArea = area != null && !area.IsTown && !area.IsHideout && !area.IsPeaceful;
        var nowSecGlobal = GameController.ElapsedMs / 1000.0;

        // Module 5: Poe.Ninja background auto-refresh (checked once per 5s, zero entity reads)
        if (modPrices && nowSecGlobal - _lastNinjaPollTime >= 5.0)
        {
            _lastNinjaPollTime = nowSecGlobal;
            _ninja.TickAutoRefresh(GameController, Settings);
        }

        // Module 4: XP Tracker (skipped completely when module OFF)
        if (modXp && nowSecGlobal - _lastXpPollTime >= 0.5)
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

        // Combat scanning is ONLY needed if Death Recap OR Combat Alerts are enabled!
        if (!modRecap && !modAlerts)
            return null;

        if (!isCombatArea)
        {
            _wasAlive = false;
            _recordedCurrentDeath = false;
            _liveSafetyWarnings.Clear();
            _activeBombs.Clear();
            _lastGameTimeSec = 0;
            return null;
        }

        var player = GameController.Player;
        if (player == null || !player.IsValid) return null;

        var life = player.GetComponent<Life>();
        if (life == null || life.MaxHP <= 0) return null;

        var isDead = player.IsDead || life.CurHP <= 0;

        // Opt-in Auto-Panic Key (e.g. F9 logout) — runs at full frame rate before heavy scans
        if (!isDead && Settings.EnableAutoPanicKey.Value)
            CheckAutoPanicKey(life, nowSecGlobal);

        // Poll Map & Altar stats every 2.5s (only if Recap or Map Risk Banner enabled)
        if ((modRecap || (modAlerts && Settings.ShowMapRiskBanner.Value)) && nowSecGlobal - _lastMapPollTime >= 2.5)
        {
            _lastMapPollTime = nowSecGlobal;
            PollMapAndAltarMods();
        }

        // Module 3: Live Bomb / Hazard scan every 150ms
        if (modAlerts && Settings.ShowBombAlerts.Value)
        {
            if (!isDead && nowSecGlobal - _lastBombScanTime >= 0.15)
            {
                _lastBombScanTime = nowSecGlobal;
                ScanNearbyBombs(nowSecGlobal);
            }
            else if (isDead)
            {
                _activeBombs.Clear();
            }
        }
        else if (_activeBombs.Count > 0)
        {
            _activeBombs.Clear();
        }

        // Determine if 20Hz black-box sampling is required
        bool needBlackBox = modRecap || (modAlerts && (Settings.ShowLiveSafetyAlerts.Value || Settings.ShowLiveDegenAlert.Value));
        if (!needBlackBox) return null;

        if (nowSecGlobal - _lastSampleTime >= 0.05 || (modRecap && isDead))
        {
            _lastSampleTime = nowSecGlobal;
            TickBlackBoxAndCombat(player, life, nowSecGlobal, isDead, modRecap, modAlerts);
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

        bool editMode = Settings.EditHudPositions.Value;
        bool modRecap = Settings.EnableDeathRecapModule.Value;
        bool modCrafter = Settings.EnableMapCrafterModule.Value;
        bool modAlerts = Settings.EnableCombatAlertsModule.Value;
        bool modXp = Settings.EnableXpTrackerModule.Value;
        bool modPrices = Settings.EnableNinjaPriceModule.Value;

        if (editMode)
            RenderHudEditBanner();

        // Module 3: Combat Alerts & World Markers
        if (modAlerts)
        {
            if (Settings.ShowDeathSpotAndKiller.Value)
                RenderDeathSpotAndKillerMarkers();

            if (Settings.ShowAltarWarnings.Value)
                RenderEldritchAltarWarnings();

            if (Settings.ShowSacredFloraScanner.Value)
                RenderSacredFloraOverlay();

            if (Settings.ShowMapRiskBanner.Value || editMode)
                RenderMapRiskBanner(editMode);

            if ((Settings.ShowLiveSafetyAlerts.Value && _liveSafetyWarnings.Count > 0) || editMode)
                RenderLiveSafetyBanner(editMode);

            if ((Settings.ShowBombAlerts.Value && _activeBombs.Count > 0) || editMode)
                RenderBombAlertBanner(editMode);

            if ((Settings.ShowLiveDegenAlert.Value && GameController.ElapsedMs / 1000.0 < _liveDegenUntil && !string.IsNullOrEmpty(_liveDegenText)) || editMode)
                RenderLiveDegenBanner(editMode);
        }

        // Module 2: Map Crafter
        bool hoveredIsMap = false;
        if (modCrafter)
        {
            if (Settings.HighlightMapsInStashAndInv.Value)
                RenderStashAndInventoryMapHighlights();

            if (Settings.ShowCraftBatchBar.Value || editMode)
                RenderCraftBatchBar(editMode);

            if (Settings.ShowHoveredMapTooltip.Value)
                hoveredIsMap = RenderHoveredMapVerdict();

            if (GameController.ElapsedMs / 1000.0 < _craftStopBannerUntil || editMode)
                RenderCraftStopBanner(editMode);
        }

        // Module 5: Poe.Ninja Prices
        if (modPrices)
        {
            RenderInventoryAndStashPrices(editMode, hoveredIsMap);
        }

        // Module 4: XP Tracker
        if (modXp && (Settings.ShowXpHud.Value || editMode))
        {
            RenderXpHud(editMode);
        }

        // Module 1: Compact Mini Death Recap Overlay
        if (modRecap && (_showMiniRecap || editMode))
        {
            RenderMiniDeathRecapOverlay(editMode);
        }

        if (_showWindow)
            RenderMainWindow();
    }

    /// <summary>
    /// Universal helper for all HUD banners: click-through (NoInputs) during combat,
    /// freely draggable with mouse when EditHudPositions is enabled, persisting X/Y directly to Settings.
    /// </summary>
    private bool BeginDraggableHud(
        string id,
        RangeNode<int> posX,
        RangeNode<int> posY,
        bool editMode,
        float bgAlpha = 0.84f,
        bool allowClicksInNormalMode = false)
    {
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;

        if (!editMode)
        {
            flags |= ImGuiWindowFlags.NoMove;
            if (!allowClicksInNormalMode)
                flags |= ImGuiWindowFlags.NoInputs;
            ImGui.SetNextWindowPos(new Vector2(posX.Value, posY.Value), ImGuiCond.Always);
        }
        else
        {
            ImGui.SetNextWindowPos(new Vector2(posX.Value, posY.Value), ImGuiCond.FirstUseEver);
            // Keep synced if user changed slider in F12
            ImGui.PushStyleColor(ImGuiCol.Border, ColCyan);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 2f);
        }

        ImGui.SetNextWindowBgAlpha(editMode ? Math.Max(0.90f, bgAlpha) : bgAlpha);
        bool open = ImGui.Begin(id, flags);

        if (editMode && open)
        {
            var cur = ImGui.GetWindowPos();
            int nx = Math.Clamp((int)MathF.Round(cur.X), posX.Min, posX.Max);
            int ny = Math.Clamp((int)MathF.Round(cur.Y), posY.Min, posY.Max);
            if (nx != posX.Value) posX.Value = nx;
            if (ny != posY.Value) posY.Value = ny;
        }

        if (editMode)
        {
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();
        }

        return open;
    }

    private void RenderHudEditBanner()
    {
        var cam = GameController.IngameState?.Camera;
        float cx = cam != null && cam.Width > 300 ? cam.Width / 2f - 220f : 620f;
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        ImGui.SetNextWindowPos(new Vector2(cx, 12f), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.95f);
        if (ImGui.Begin("##DeathRecapHudEditTopBar", flags))
        {
            ImGui.TextColored(ColCyan, Loc.T(
                "HUD EDIT MODE: Drag any banner with mouse",
                "РЕЖИМ НАСТРОЙКИ HUD: перетащи баннеры мышкой"));
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.55f, 0.28f, 1f));
            if (ImGui.SmallButton(Loc.T("Done & Lock", "Готово (закрепить)")))
                Settings.EditHudPositions.Value = false;
            ImGui.PopStyleColor();
            ImGui.SameLine();
            if (ImGui.SmallButton(Loc.T("Reset Pos", "Сброс позиций")))
                Settings.ResetHudPositions();
        }
        ImGui.End();
    }

    private void RenderMainWindow()
    {
        ImGui.SetNextWindowSize(new Vector2(880, 650), ImGuiCond.FirstUseEver);
        var hk = Settings.ToggleWindowHotkey.Value.Key.ToString();
        if (!ImGui.Begin(Loc.T($"DeathRecap & Tools — {_activeCharName} ({hk})###DeathRecapMain", $"DeathRecap и Инструменты — {_activeCharName} ({hk})###DeathRecapMain"), ref _showWindow))
        {
            ImGui.End();
            return;
        }

        // Top quick-action bar: HUD layout editor, Audio test, Module status indicator
        bool editHud = Settings.EditHudPositions.Value;
        ImGui.PushStyleColor(ImGuiCol.Button, editHud ? new Vector4(0.16f, 0.55f, 0.28f, 1f) : new Vector4(0.22f, 0.30f, 0.42f, 1f));
        if (ImGui.SmallButton(editHud ? Loc.T("Lock HUD Positions", "Закрепить позиции HUD") : Loc.T("Move Alerts (HUD)", "Двигать алерты (HUD)")))
            Settings.EditHudPositions.Value = !editHud;
        ImGui.PopStyleColor();

        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T($"Test Audio ({Settings.AudioAlertMode.Value})", $"Тест звука ({Settings.AudioAlertMode.Value})")))
        {
            _audio.PlayTest(Settings.AudioAlertMode.Value, Settings.AudioVolume.Value, Settings.TtsSpeechRate.Value);
            ShowToast(Loc.T("Audio/TTS test triggered!", "Тест звука/TTS запущен!"));
        }

        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Sounds Folder", "Папка звуков")))
        {
            try
            {
                Directory.CreateDirectory(_audio.SoundsDirectory);
                Process.Start(new ProcessStartInfo { FileName = _audio.SoundsDirectory, UseShellExecute = true });
            }
            catch { /* ignore */ }
        }

        ImGui.SameLine();
        ImGui.TextColored(ColGray, Loc.T(
            $"| Modules: R:{OnOff(Settings.EnableDeathRecapModule.Value)} C:{OnOff(Settings.EnableMapCrafterModule.Value)} A:{OnOff(Settings.EnableCombatAlertsModule.Value)} X:{OnOff(Settings.EnableXpTrackerModule.Value)} P:{OnOff(Settings.EnableNinjaPriceModule.Value)}",
            $"| Модули: Смерть:{OnOff(Settings.EnableDeathRecapModule.Value)} Крафт:{OnOff(Settings.EnableMapCrafterModule.Value)} Алерты:{OnOff(Settings.EnableCombatAlertsModule.Value)} XP:{OnOff(Settings.EnableXpTrackerModule.Value)} Цены:{OnOff(Settings.EnableNinjaPriceModule.Value)}"));

        if (GameController.ElapsedMs / 1000.0 < _toastUntil)
        {
            ImGui.SameLine();
            ImGui.TextColored(ColGreen, " " + Esc(_toastText));
        }

        ImGui.Separator();

        if (ImGui.BeginTabBar("##DeathRecapTabs"))
        {
            if (Settings.EnableDeathRecapModule.Value && ImGui.BeginTabItem(Loc.T("Death Recap##tab1", "Разбор смерти##tab1")))
            {
                RenderDeathDetailTab();
                ImGui.EndTabItem();
            }
            if (Settings.EnableMapCrafterModule.Value && ImGui.BeginTabItem(Loc.T("Map Crafter (T16/T17)##tab2", "Крафт карт (T16/T17)##tab2")))
            {
                RenderMapCrafterTab();
                ImGui.EndTabItem();
            }
            if (Settings.EnableNinjaPriceModule.Value && ImGui.BeginTabItem(Loc.T("Prices (poe.ninja)##tab7", "Цены (poe.ninja)##tab7")))
            {
                RenderNinjaPricesTab();
                ImGui.EndTabItem();
            }
            if (Settings.EnableXpTrackerModule.Value && ImGui.BeginTabItem(Loc.T("XP & Maps##tab3", "Опыт и Карты##tab3")))
            {
                RenderXpTab();
                ImGui.EndTabItem();
            }
            if (Settings.EnableDeathRecapModule.Value && ImGui.BeginTabItem(Loc.T($"History ({_history.Count})##tab4", $"История ({_history.Count})##tab4")))
            {
                RenderHistoryTab();
                ImGui.EndTabItem();
            }
            if (Settings.EnableDeathRecapModule.Value && ImGui.BeginTabItem(Loc.T("Deadly Mods##tab5", "Смертельные моды##tab5")))
            {
                RenderStatsTab();
                ImGui.EndTabItem();
            }
            if ((Settings.EnableDeathRecapModule.Value || Settings.EnableCombatAlertsModule.Value) &&
                ImGui.BeginTabItem(Loc.T("Current Map##tab6", "Текущая карта##tab6")))
            {
                RenderCurrentMapTab();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }

        ImGui.End();
    }

    private static string OnOff(bool v) => v ? "ON" : "off";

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
        var nextChar = string.IsNullOrWhiteSpace(charName) ? "Default" : charName;
        if (!string.Equals(_activeCharName, nextChar, StringComparison.Ordinal))
        {
            _everSawAg = false;
            _everSawSentinel = false;
            _cachedHasAg = false;
            _cachedHasSentinel = false;
            _lastMinionScanTime = 0;
        }
        _activeCharName = nextChar;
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
                    _mapProfile.BannedT17RuleIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    _mapProfile.ModMapRuns ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    _mapProfile.SacredFloraJackpotIds ??= SacredFloraHelper.GetDefaultJackpotIds();
                    bool migratedFlora = false;
                    if (_mapProfile.SacredFloraProfileVersion < SacredFloraHelper.CurrentProfileVersion)
                    {
                        _mapProfile.SacredFloraJackpotIds = SacredFloraHelper.GetDefaultJackpotIds();
                        _mapProfile.SacredFloraRequireT3Combo = true;
                        _mapProfile.SacredFloraProfileVersion = SacredFloraHelper.CurrentProfileVersion;
                        migratedFlora = true;
                    }
                    MapCrafter.ApplyDefaultT17Bans(_mapProfile);
                    RebuildModDeathStats();
                    if (migratedFlora) SaveCharacterMapProfile();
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
        _mapProfile.SacredFloraJackpotIds ??= SacredFloraHelper.GetDefaultJackpotIds();
        _mapProfile.SacredFloraRequireT3Combo = true;
        _mapProfile.SacredFloraProfileVersion = SacredFloraHelper.CurrentProfileVersion;
        MapCrafter.ApplyDefaultT17Bans(_mapProfile);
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
        bool skipLag = Settings.ExcludeLagDeathsFromAutoBan.Value;
        foreach (var r in _history.Where(x => !x.IsNearDeath && !x.IsTestRecord && (!skipLag || !x.IsLagSuspected) && MatchesActiveCharacter(x.CharacterName)))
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
                if (list != null)
                {
                    foreach (var rec in list)
                    {
                        rec.AreaName = MapModCatalog.CleanPoeName(rec.AreaName);
                        if (rec.MapMods != null)
                        {
                            for (int i = 0; i < rec.MapMods.Count; i++)
                            {
                                var m = rec.MapMods[i];
                                if (!string.IsNullOrWhiteSpace(m?.StatKey))
                                    rec.MapMods[i] = MapModCatalog.ClassifyMapStat(m.StatKey, m.Value, m.IsAltarOrMidMap);
                            }
                        }
                        if (rec.AltarMods != null)
                        {
                            for (int i = 0; i < rec.AltarMods.Count; i++)
                            {
                                var a = rec.AltarMods[i];
                                if (!string.IsNullOrWhiteSpace(a?.StatKey))
                                    rec.AltarMods[i] = MapModCatalog.ClassifyMapStat(a.StatKey, a.Value, isAltarOrMidMap: true);
                            }
                        }
                    }
                    _history.AddRange(list);
                }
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
