using System.Collections.Generic;
using System.Windows.Forms;
using ExileCore.Shared.Attributes;
using ExileCore.Shared.Interfaces;
using ExileCore.Shared.Nodes;

namespace DeathRecap;

public class DeathRecapSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new ToggleNode(true);

    [Menu("Language / Язык", "Auto (matches Path of Exile language), Russian, or English")]
    public ListNode Language { get; set; } = new ListNode
    {
        Values = new List<string> { "Auto", "Russian", "English" },
        Value = "Auto"
    };

    [Menu("Toggle window hotkey", "Open / close DeathRecap window manually")]
    public HotkeyNodeV2 ToggleWindowHotkey { get; set; } = new HotkeyNodeV2(Keys.F7);

    // ==================== 1. MODULE MASTER SWITCHES (ZERO CPU WHEN OFF) ====================
    [Menu("[Module] Death Recap (Core)", "Black-box HP/ES/flask timeline, lag detector, death analysis & screenshots. OFF = 0 CPU")]
    public ToggleNode EnableDeathRecapModule { get; set; } = new ToggleNode(true);

    [Menu("[Module] Map Crafter (T1-T16 & T17)", "Stash/Inventory map highlights, hover verdict, T17 & Juice calculator. OFF = 0 CPU")]
    public ToggleNode EnableMapCrafterModule { get; set; } = new ToggleNode(true);

    [Menu("[Module] Combat Alerts", "Bomb alerts, DoT/degen detector, live safety, altar warnings, death spot. OFF = 0 CPU")]
    public ToggleNode EnableCombatAlertsModule { get; set; } = new ToggleNode(true);

    [Menu("[Module] XP Tracker", "Live XP/hour bar, ETA and per-map XP leaderboard. OFF = 0 CPU")]
    public ToggleNode EnableXpTrackerModule { get; set; } = new ToggleNode(true);

    [Menu("[Module] Poe.Ninja Prices", "Show live Chaos/Divine item prices in inventory & stash with auto-refresh. OFF = 0 CPU")]
    public ToggleNode EnableNinjaPriceModule { get; set; } = new ToggleNode(true);

    // ==================== 2. DEATH RECAP & MINI OVERLAY ====================
    [Menu("On-death popup mode", "Mini Overlay (compact corner card), Full Window (F7), or Off")]
    public ListNode AutoOpenMode { get; set; } = new ListNode
    {
        Values = new List<string> { "Mini Overlay", "Full Window", "Off" },
        Value = "Mini Overlay"
    };

    [Menu("Auto-open recap on death (legacy)", "Kept for backward compatibility; use On-death popup mode above")]
    public ToggleNode AutoOpenOnDeath { get; set; } = new ToggleNode(true);

    [Menu("Mini overlay auto-hide (sec)", "0 = stay until closed manually")]
    public RangeNode<int> MiniOverlayDurationSec { get; set; } = new RangeNode<int>(0, 0, 120);

    [Menu("Record Near-Death events", "Save moments when HP+ES drops below threshold without dying")]
    public ToggleNode RecordNearDeaths { get; set; } = new ToggleNode(true);

    [Menu("Near-Death threshold (% pool)", "Trigger Near-Death if HP+ES drops below this % after being >60%")]
    public RangeNode<int> NearDeathThresholdPct { get; set; } = new RangeNode<int>(25, 5, 50);

    [Menu("Near-Death cooldown (sec)")]
    public RangeNode<int> NearDeathCooldownSec { get; set; } = new RangeNode<int>(12, 3, 60);

    [Menu("Black-box history window (sec)", "Seconds of HP/ES, flask & buff history kept before death")]
    public RangeNode<int> HistoryWindowSec { get; set; } = new RangeNode<int>(6, 3, 15);

    [Menu("Enemy scan radius", "Radius around player to scan Rare/Unique monsters and effects")]
    public RangeNode<int> EnemyScanRadius { get; set; } = new RangeNode<int>(85, 30, 150);

    [Menu("Lag detector: ping spike (ms)", "Mark death as lag/desync if ping exceeds this threshold before death")]
    public RangeNode<int> LagLatencyThresholdMs { get; set; } = new RangeNode<int>(250, 80, 1500);

    [Menu("Lag detector: low FPS / freeze", "Mark death as client freeze if FPS drops below this value or frame pauses")]
    public RangeNode<int> LagFpsThreshold { get; set; } = new RangeNode<int>(15, 5, 45);

    [Menu("Exclude lag deaths from auto-ban", "Do not count lag/desync deaths toward map mod auto-ban statistics")]
    public ToggleNode ExcludeLagDeathsFromAutoBan { get; set; } = new ToggleNode(true);

    [Menu("Auto-screenshot on death", "Save PNG screenshot of the game window when you die")]
    public ToggleNode AutoScreenshotOnDeath { get; set; } = new ToggleNode(true);

    [Menu("Max saved screenshots")]
    public RangeNode<int> MaxScreenshots { get; set; } = new RangeNode<int>(30, 5, 200);

    [Menu("Max saved records")]
    public RangeNode<int> MaxSavedRecords { get; set; } = new RangeNode<int>(100, 10, 500);

    // ==================== 3. COMBAT ALERTS & AUDIO / TTS ====================
    [Menu("Show Map Risk Banner", "Warn on map entry if map or altars have mods you died to frequently")]
    public ToggleNode ShowMapRiskBanner { get; set; } = new ToggleNode(true);

    [Menu("Min deaths for risk warning", "Past deaths on a map mod required to show warning")]
    public RangeNode<int> MapRiskMinDeaths { get; set; } = new RangeNode<int>(2, 1, 10);

    [Menu("Live Safety Alerts in combat", "Warn immediately if Ele Res drops <75%, AG leaves range, or Sentinel disappears")]
    public ToggleNode ShowLiveSafetyAlerts { get; set; } = new ToggleNode(true);

    [Menu("Live Degen / DoT Alert", "Show what is draining your ES/HP over time (Bleed, Ignite, Poison, Ground)")]
    public ToggleNode ShowLiveDegenAlert { get; set; } = new ToggleNode(true);

    [Menu("Eater / Exarch Altar Warning", "Highlight dangerous downsides on Eldritch Altars directly on screen")]
    public ToggleNode ShowAltarWarnings { get; set; } = new ToggleNode(true);

    [Menu("Live Bomb / Hazard Alert", "Warn when Volatile, Detonate Dead, Lightning Mirage or Mana Siphoner spawns nearby")]
    public ToggleNode ShowBombAlerts { get; set; } = new ToggleNode(true);

    [Menu("Bomb Alert radius", "Detection radius for dangerous ground bombs & effects")]
    public RangeNode<int> BombAlertRadius { get; set; } = new RangeNode<int>(34, 15, 65);

    [Menu("Death Spot & Killer Marker", "After re-entering portal, highlight where you died and mark the killer mob if still alive")]
    public ToggleNode ShowDeathSpotAndKiller { get; set; } = new ToggleNode(true);

    [Menu("Audio Alert Mode", "Off, Beep, Custom WAV (config/DeathRecap/sounds/), Windows TTS, or WAV + TTS")]
    public ListNode AudioAlertMode { get; set; } = new ListNode
    {
        Values = new List<string> { "Off", "Beep", "Custom WAV", "Windows TTS", "WAV + TTS" },
        Value = "Beep"
    };

    [Menu("Audio: Bomb / Volatile / DD", "Play sound or TTS when deadly bomb appears nearby")]
    public ToggleNode BombAlertSound { get; set; } = new ToggleNode(true);

    [Menu("Audio: Ground Degen / DoT", "Play sound or TTS when heavy DoT drains your pool")]
    public ToggleNode DegenAlertSound { get; set; } = new ToggleNode(false);

    [Menu("Audio: Safety Alert", "Play sound or TTS if resists drop or Sentinel/AG disappears")]
    public ToggleNode SafetyAlertSound { get; set; } = new ToggleNode(false);

    [Menu("Audio: Craft STOP-SAFE", "Play chime or TTS when hovered map rolls into SAFE / JUICY")]
    public ToggleNode CraftStopSound { get; set; } = new ToggleNode(true);

    [Menu("Audio / TTS volume", "Volume for WAV sounds and Windows TTS (0..100)")]
    public RangeNode<int> AudioVolume { get; set; } = new RangeNode<int>(70, 0, 100);

    [Menu("TTS speech speed", "Windows TTS speech rate (-3 slow .. +6 fast, default +2)")]
    public RangeNode<int> TtsSpeechRate { get; set; } = new RangeNode<int>(2, -3, 6);

    [Menu("[OPT-IN] Auto-Panic Key (e.g. F9 Logout)", "OFF by default. Automatically presses chosen key (e.g. Awakened PoE Trade F9 logout) when HP or HP+ES drops below threshold in combat")]
    public ToggleNode EnableAutoPanicKey { get; set; } = new ToggleNode(false);

    [Menu("Auto-Panic: Key to press", "Key sent when triggered (default F9)")]
    public HotkeyNodeV2 AutoPanicHotkey { get; set; } = new HotkeyNodeV2(Keys.F9);

    [Menu("Auto-Panic: Trigger below HP % (0 = off)", "Press key when current Life drops below this % of Max Life")]
    public RangeNode<int> AutoPanicHpPct { get; set; } = new RangeNode<int>(40, 0, 95);

    [Menu("Auto-Panic: Trigger below HP+ES Pool % (0 = off)", "Press key when combined (Life + ES) drops below this % of total pool")]
    public RangeNode<int> AutoPanicPoolPct { get; set; } = new RangeNode<int>(35, 0, 95);

    [Menu("Auto-Panic: Cooldown (sec)", "Minimum seconds between automatic key presses (prevents spam)")]
    public RangeNode<int> AutoPanicCooldownSec { get; set; } = new RangeNode<int>(5, 1, 30);

    // ==================== 4. MAP CRAFTER ====================
    [Menu("Highlight maps in Inventory & Stash", "Draw Gold/Green/Orange/Red borders on maps while crafting")]
    public ToggleNode HighlightMapsInStashAndInv { get; set; } = new ToggleNode(true);

    [Menu("Show Hovered Map Verdict", "Show instant Safe / Reroll breakdown next to cursor when hovering any map")]
    public ToggleNode ShowHoveredMapTooltip { get; set; } = new ToggleNode(true);

    [Menu("Craft Assistant: Show Batch Bar", "Show compact summary bar of Safe / Prep / Reroll / Bricked maps when stash or inventory is open")]
    public ToggleNode ShowCraftBatchBar { get; set; } = new ToggleNode(true);

    [Menu("Harvest (Sacred Flora): Highlight roots on map", "Highlight rolled Sacred Flora bushes on map (Jackpot / Good / Reroll)")]
    public ToggleNode ShowSacredFloraScanner { get; set; } = new ToggleNode(true);

    [Menu("Harvest (Sacred Flora): STOP-SAFE sound on Jackpot", "Play chime when a rolled Harvest bush hits one of your selected Jackpot mods")]
    public ToggleNode SacredFloraJackpotSound { get; set; } = new ToggleNode(true);

    // ==================== 5. XP TRACKER ====================
    [Menu("Show XP Tracker HUD", "Compact live XP/hour, % to next level, ETA and current map XP bar")]
    public ToggleNode ShowXpHud { get; set; } = new ToggleNode(true);

    [Menu("Low XP/min exit hint (sec)", "Warn 'Next map!' if no meaningful XP is gained for this many seconds in a map")]
    public RangeNode<int> LowXpStallSeconds { get; set; } = new RangeNode<int>(28, 15, 90);

    // ==================== 6. POE.NINJA PRICES ====================
    [Menu("Poe.Ninja: League", "Auto detects active league from game client (SSF maps to trade league)")]
    public ListNode NinjaLeague { get; set; } = new ListNode
    {
        Values = new List<string> { "Auto", "Standard", "Hardcore" },
        Value = "Auto"
    };

    [Menu("Poe.Ninja: Auto-refresh (minutes)", "How often to update prices from poe.ninja in background")]
    public RangeNode<int> NinjaRefreshMinutes { get; set; } = new RangeNode<int>(10, 2, 120);

    [Menu("Poe.Ninja: Show prices in Inventory", "Draw Chaos/Divine value directly on items in player inventory")]
    public ToggleNode ShowPricesInInventory { get; set; } = new ToggleNode(true);

    [Menu("Poe.Ninja: Show prices in Stash", "Draw Chaos/Divine value on items in open stash tab")]
    public ToggleNode ShowPricesInStash { get; set; } = new ToggleNode(false);

    [Menu("Poe.Ninja: Show price on Hover", "Show item price & stack total next to cursor on hover")]
    public ToggleNode ShowPriceOnHover { get; set; } = new ToggleNode(true);

    [Menu("Poe.Ninja: Show Inventory Total Bar", "Show total Chaos & Divine value of all items in open inventory")]
    public ToggleNode ShowInventoryTotalBar { get; set; } = new ToggleNode(true);

    [Menu("Poe.Ninja: Min value to show (Chaos)", "Hide slot price label below this Chaos threshold to keep UI clean")]
    public RangeNode<int> MinDisplayChaosValue { get; set; } = new RangeNode<int>(1, 0, 100);

    [Menu("Poe.Ninja: High-value highlight (Chaos)", "Highlight expensive items in bright gold/purple above this Chaos value")]
    public RangeNode<int> HighValueChaosThreshold { get; set; } = new RangeNode<int>(20, 5, 500);

    // ==================== 7. VISUAL HUD POSITIONING (DRAG & DROP) ====================
    [Menu("Edit HUD Positions (Drag with Mouse)", "Show preview banners and drag any alert/HUD bar anywhere on screen")]
    public ToggleNode EditHudPositions { get; set; } = new ToggleNode(false);

    [Menu("XP HUD X position")]
    public RangeNode<int> XpHudPosX { get; set; } = new RangeNode<int>(20, 0, 3840);
    [Menu("XP HUD Y position")]
    public RangeNode<int> XpHudPosY { get; set; } = new RangeNode<int>(175, 0, 2160);

    [Menu("Craft Batch Bar X")]
    public RangeNode<int> CraftBatchPosX { get; set; } = new RangeNode<int>(20, 0, 3840);
    [Menu("Craft Batch Bar Y")]
    public RangeNode<int> CraftBatchPosY { get; set; } = new RangeNode<int>(212, 0, 2160);

    [Menu("Map Risk Banner X")]
    public RangeNode<int> MapRiskPosX { get; set; } = new RangeNode<int>(20, 0, 3840);
    [Menu("Map Risk Banner Y")]
    public RangeNode<int> MapRiskPosY { get; set; } = new RangeNode<int>(250, 0, 2160);

    [Menu("Live Safety Banner X")]
    public RangeNode<int> LiveSafetyPosX { get; set; } = new RangeNode<int>(20, 0, 3840);
    [Menu("Live Safety Banner Y")]
    public RangeNode<int> LiveSafetyPosY { get; set; } = new RangeNode<int>(340, 0, 2160);

    [Menu("Bomb Alert Banner X")]
    public RangeNode<int> BombAlertPosX { get; set; } = new RangeNode<int>(760, 0, 3840);
    [Menu("Bomb Alert Banner Y")]
    public RangeNode<int> BombAlertPosY { get; set; } = new RangeNode<int>(115, 0, 2160);

    [Menu("Live Degen Banner X")]
    public RangeNode<int> LiveDegenPosX { get; set; } = new RangeNode<int>(720, 0, 3840);
    [Menu("Live Degen Banner Y")]
    public RangeNode<int> LiveDegenPosY { get; set; } = new RangeNode<int>(158, 0, 2160);

    [Menu("Craft STOP Banner X")]
    public RangeNode<int> CraftStopPosX { get; set; } = new RangeNode<int>(740, 0, 3840);
    [Menu("Craft STOP Banner Y")]
    public RangeNode<int> CraftStopPosY { get; set; } = new RangeNode<int>(68, 0, 2160);

    [Menu("Mini Death Recap X")]
    public RangeNode<int> MiniRecapPosX { get; set; } = new RangeNode<int>(20, 0, 3840);
    [Menu("Mini Death Recap Y")]
    public RangeNode<int> MiniRecapPosY { get; set; } = new RangeNode<int>(420, 0, 2160);

    [Menu("Inventory Price Bar X")]
    public RangeNode<int> InvPriceBarPosX { get; set; } = new RangeNode<int>(1280, 0, 3840);
    [Menu("Inventory Price Bar Y")]
    public RangeNode<int> InvPriceBarPosY { get; set; } = new RangeNode<int>(540, 0, 2160);

    [Menu("Reset ALL plugin settings to defaults", "Restore default HUD positions, thresholds and toggles")]
    public ButtonNode ResetToDefaults { get; set; } = new ButtonNode();

    public void ApplyDefaults()
    {
        Enable.Value = true;
        Language.Value = "Auto";

        EnableDeathRecapModule.Value = true;
        EnableMapCrafterModule.Value = true;
        EnableCombatAlertsModule.Value = true;
        EnableXpTrackerModule.Value = true;
        EnableNinjaPriceModule.Value = true;

        AutoOpenMode.Value = "Mini Overlay";
        AutoOpenOnDeath.Value = true;
        MiniOverlayDurationSec.Value = 0;
        RecordNearDeaths.Value = true;
        NearDeathThresholdPct.Value = 25;
        NearDeathCooldownSec.Value = 12;
        HistoryWindowSec.Value = 6;
        EnemyScanRadius.Value = 85;
        LagLatencyThresholdMs.Value = 250;
        LagFpsThreshold.Value = 15;
        ExcludeLagDeathsFromAutoBan.Value = true;
        AutoScreenshotOnDeath.Value = true;
        MaxScreenshots.Value = 30;
        MaxSavedRecords.Value = 100;

        ShowMapRiskBanner.Value = true;
        MapRiskMinDeaths.Value = 2;
        ShowLiveSafetyAlerts.Value = true;
        ShowLiveDegenAlert.Value = true;
        ShowAltarWarnings.Value = true;
        ShowBombAlerts.Value = true;
        BombAlertRadius.Value = 34;
        ShowDeathSpotAndKiller.Value = true;

        AudioAlertMode.Value = "Beep";
        BombAlertSound.Value = true;
        DegenAlertSound.Value = false;
        SafetyAlertSound.Value = false;
        CraftStopSound.Value = true;
        AudioVolume.Value = 70;
        TtsSpeechRate.Value = 2;

        EnableAutoPanicKey.Value = false;
        AutoPanicHpPct.Value = 40;
        AutoPanicPoolPct.Value = 35;
        AutoPanicCooldownSec.Value = 5;

        HighlightMapsInStashAndInv.Value = true;
        ShowHoveredMapTooltip.Value = true;
        ShowCraftBatchBar.Value = true;
        ShowSacredFloraScanner.Value = true;
        SacredFloraJackpotSound.Value = true;

        ShowXpHud.Value = true;
        LowXpStallSeconds.Value = 28;

        NinjaLeague.Value = "Auto";
        NinjaRefreshMinutes.Value = 10;
        ShowPricesInInventory.Value = true;
        ShowPricesInStash.Value = false;
        ShowPriceOnHover.Value = true;
        ShowInventoryTotalBar.Value = true;
        MinDisplayChaosValue.Value = 1;
        HighValueChaosThreshold.Value = 20;

        EditHudPositions.Value = false;
        ResetHudPositions();
    }

    public void ResetHudPositions()
    {
        XpHudPosX.Value = 20; XpHudPosY.Value = 175;
        CraftBatchPosX.Value = 20; CraftBatchPosY.Value = 212;
        MapRiskPosX.Value = 20; MapRiskPosY.Value = 250;
        LiveSafetyPosX.Value = 20; LiveSafetyPosY.Value = 340;
        BombAlertPosX.Value = 760; BombAlertPosY.Value = 115;
        LiveDegenPosX.Value = 720; LiveDegenPosY.Value = 158;
        CraftStopPosX.Value = 740; CraftStopPosY.Value = 68;
        MiniRecapPosX.Value = 20; MiniRecapPosY.Value = 420;
        InvPriceBarPosX.Value = 1280; InvPriceBarPosY.Value = 540;
    }
}
