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

    [Menu("Auto-open recap on death", "Automatically open compact recap window right after death")]
    public ToggleNode AutoOpenOnDeath { get; set; } = new ToggleNode(true);

    [Menu("Toggle window hotkey", "Open / close DeathRecap window manually")]
    public HotkeyNodeV2 ToggleWindowHotkey { get; set; } = new HotkeyNodeV2(Keys.F8);

    [Menu("Record Near-Death events", "Save moments when HP+ES drops below threshold without dying")]
    public ToggleNode RecordNearDeaths { get; set; } = new ToggleNode(true);

    [Menu("Near-Death threshold (% pool)", "Trigger Near-Death if HP+ES drops below this % after being >60%")]
    public RangeNode<int> NearDeathThresholdPct { get; set; } = new RangeNode<int>(25, 5, 50);

    [Menu("Near-Death cooldown (sec)")]
    public RangeNode<int> NearDeathCooldownSec { get; set; } = new RangeNode<int>(12, 3, 60);

    [Menu("Black-box history window (sec)", "Seconds of HP/ES & debuff history kept before death")]
    public RangeNode<int> HistoryWindowSec { get; set; } = new RangeNode<int>(6, 3, 15);

    [Menu("Enemy scan radius", "Radius around player to scan Rare/Unique monsters and effects")]
    public RangeNode<int> EnemyScanRadius { get; set; } = new RangeNode<int>(85, 30, 150);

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

    [Menu("Bomb Alert sound beep", "Play short Windows alert sound when a deadly bomb appears nearby")]
    public ToggleNode BombAlertSound { get; set; } = new ToggleNode(false);

    [Menu("Death Spot & Killer Marker", "After re-entering portal, highlight where you died and mark the killer mob if still alive")]
    public ToggleNode ShowDeathSpotAndKiller { get; set; } = new ToggleNode(true);

    [Menu("Highlight maps in Inventory & Stash", "Draw Green (Safe) / Orange (Caution) / Red (Reroll) borders on maps while crafting")]
    public ToggleNode HighlightMapsInStashAndInv { get; set; } = new ToggleNode(true);

    [Menu("Show Hovered Map Verdict", "Show instant Safe / Reroll breakdown next to cursor when hovering any map")]
    public ToggleNode ShowHoveredMapTooltip { get; set; } = new ToggleNode(true);

    [Menu("Craft Assistant: STOP-SAFE sound", "Play short chime when the hovered map rolls into SAFE / JUICY")]
    public ToggleNode CraftStopSound { get; set; } = new ToggleNode(true);

    [Menu("Craft Assistant: Show Batch Bar", "Show compact summary bar of Safe / Prep / Reroll / Bricked maps when stash or inventory is open")]
    public ToggleNode ShowCraftBatchBar { get; set; } = new ToggleNode(true);

    [Menu("Show XP Tracker HUD", "Compact live XP/hour, % to next level, ETA and current map XP bar")]
    public ToggleNode ShowXpHud { get; set; } = new ToggleNode(true);

    [Menu("XP HUD X position", "Horizontal position of the XP bar on screen")]
    public RangeNode<int> XpHudPosX { get; set; } = new RangeNode<int>(20, 0, 2500);

    [Menu("XP HUD Y position", "Vertical position of the XP bar (default 175 = below buffs/debuffs)")]
    public RangeNode<int> XpHudPosY { get; set; } = new RangeNode<int>(175, 0, 1400);

    [Menu("Low XP/min exit hint (sec)", "Warn 'Next map!' if no meaningful XP is gained for this many seconds in a map")]
    public RangeNode<int> LowXpStallSeconds { get; set; } = new RangeNode<int>(28, 15, 90);

    [Menu("Auto-screenshot on death", "Save PNG screenshot of the game window when you die")]
    public ToggleNode AutoScreenshotOnDeath { get; set; } = new ToggleNode(true);

    [Menu("Max saved screenshots")]
    public RangeNode<int> MaxScreenshots { get; set; } = new RangeNode<int>(30, 5, 200);

    [Menu("Max saved records")]
    public RangeNode<int> MaxSavedRecords { get; set; } = new RangeNode<int>(100, 10, 500);

    [Menu("Reset ALL plugin settings to defaults", "Restore default HUD positions, thresholds and toggles")]
    public ButtonNode ResetToDefaults { get; set; } = new ButtonNode();

    public void ApplyDefaults()
    {
        Enable.Value = true;
        Language.Value = "Auto";
        AutoOpenOnDeath.Value = true;
        RecordNearDeaths.Value = true;
        NearDeathThresholdPct.Value = 25;
        NearDeathCooldownSec.Value = 12;
        HistoryWindowSec.Value = 6;
        EnemyScanRadius.Value = 85;
        ShowMapRiskBanner.Value = true;
        MapRiskMinDeaths.Value = 2;
        ShowLiveSafetyAlerts.Value = true;
        ShowLiveDegenAlert.Value = true;
        ShowAltarWarnings.Value = true;
        ShowBombAlerts.Value = true;
        BombAlertRadius.Value = 34;
        BombAlertSound.Value = false;
        ShowDeathSpotAndKiller.Value = true;
        HighlightMapsInStashAndInv.Value = true;
        ShowHoveredMapTooltip.Value = true;
        CraftStopSound.Value = true;
        ShowCraftBatchBar.Value = true;
        ShowXpHud.Value = true;
        XpHudPosX.Value = 20;
        XpHudPosY.Value = 175;
        LowXpStallSeconds.Value = 28;
        AutoScreenshotOnDeath.Value = true;
        MaxScreenshots.Value = 30;
        MaxSavedRecords.Value = 100;
    }
}
