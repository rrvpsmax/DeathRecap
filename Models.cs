using System;
using System.Collections.Generic;

namespace DeathRecap;

public enum DeathCategory
{
    OneShot,
    BurstHits,
    DegenDot,
    ChaosBypassEs,
    NearDeath
}

public enum ModRiskLevel
{
    Info = 0,
    Medium = 1,
    High = 2,
    Critical = 3
}

public enum TimelineEventKind
{
    FlaskUsed,
    FlaskEnded,
    DefenseLost,
    DefenseGained,
    ChargesDropped,
    LagSpike
}

public class TimelineEvent
{
    public float SecondsBefore { get; set; }
    public float NormalizedX { get; set; } // 0..1 position along HP/ES graph
    public TimelineEventKind Kind { get; set; }
    public string ShortTag { get; set; } = "";
    public string Description { get; set; } = "";
}

public class TickSnapshot
{
    public double TimeSec { get; set; }
    public int CurHp { get; set; }
    public int MaxHp { get; set; }
    public int CurEs { get; set; }
    public int MaxEs { get; set; }
    public int CurMana { get; set; }
    public int MaxMana { get; set; }
    public int LatencyMs { get; set; }
    public float OverlayFps { get; set; }
    public float GameTimeGapMs { get; set; }
    public int Pool => CurHp + CurEs;
    public int MaxPool => Math.Max(1, MaxHp + MaxEs);
    public float PoolPct => (float)Pool / MaxPool * 100f;
    public List<BuffSnapshot> Debuffs { get; set; } = new();
    public DefenseSnapshot Defenses { get; set; } = new();
}

public class BuffSnapshot
{
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public int Charges { get; set; }
    public float Timer { get; set; }
    public string SourceName { get; set; } = "";
    public string SourceSkill { get; set; } = "";
    public ModRiskLevel Risk { get; set; } = ModRiskLevel.Info;
}

public class DefenseSnapshot
{
    public int ActiveFlaskCount { get; set; }
    public List<string> ActiveFlaskNames { get; set; } = new();
    public int EnduranceCharges { get; set; }
    public int PowerCharges { get; set; }
    public int FrenzyCharges { get; set; }
    public int Rage { get; set; }
    public bool HasFortify { get; set; }
    public int FortifyStacks { get; set; }
    public bool HasElusive { get; set; }
    public int ElusiveEffect { get; set; }
    public bool HasGuardSkill { get; set; }
    public string GuardSkillName { get; set; } = "";
    public bool HasManaInfusedStaff { get; set; }
    public bool HasSentinelOfRadiance { get; set; }
    public bool HasAnimateGuardianNearby { get; set; }
    public bool CharacterUsesSentinel { get; set; }
    public bool CharacterUsesAnimateGuardian { get; set; }
    public int FireRes { get; set; }
    public int ColdRes { get; set; }
    public int LightRes { get; set; }
    public int ChaosRes { get; set; }
    public bool ResistsAvailable { get; set; }
}

public class DamageSpike
{
    public float SecondsBefore { get; set; }
    public int HpLost { get; set; }
    public int EsLost { get; set; }
    public int TotalLost => HpLost + EsLost;
    public float PoolPctLost { get; set; }
    public int PoolAfter { get; set; }
    public string Note { get; set; } = "";
    public string SuspectedAttacker { get; set; } = "";
    public List<string> AttackerMods { get; set; } = new();
}

public class HitAttackerSample
{
    public double TimeSec { get; set; }
    public uint EntityId { get; set; }
    public string MonsterName { get; set; } = "";
    public string Rarity { get; set; } = "";
    public string SkillName { get; set; } = "";
    public float Distance { get; set; }
    public List<string> AllMods { get; set; } = new();
    public List<string> DangerousMods { get; set; } = new();
}

public class NearbyThreat
{
    public uint EntityId { get; set; }
    public string Name { get; set; } = "";
    public string Rarity { get; set; } = "";
    public string Metadata { get; set; } = "";
    public float Distance { get; set; }
    public string CurrentSkill { get; set; } = "";
    public List<string> Mods { get; set; } = new();
    public List<string> DangerousMods { get; set; } = new();
}

public class NearbyEffect
{
    public string Name { get; set; } = "";
    public string Metadata { get; set; } = "";
    public float Distance { get; set; }
}

public class MapModEntry
{
    public string StatKey { get; set; } = "";
    public string Label { get; set; } = "";
    public int Value { get; set; }
    public ModRiskLevel Risk { get; set; } = ModRiskLevel.Info;
    public bool IsAltarOrMidMap { get; set; }
    public string RegexToken { get; set; } = "";
}

public class DeathRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string CharacterName { get; set; } = "";
    public bool IsNearDeath { get; set; }
    public bool IsTestRecord { get; set; }
    public string AreaName { get; set; } = "";
    public int AreaLevel { get; set; }
    public string LeagueMechanic { get; set; } = "Regular Map";
    public DeathCategory Category { get; set; }
    public string CategoryLabel { get; set; } = "";
    public string ScreenshotPath { get; set; } = "";

    public int MaxHp { get; set; }
    public int MaxEs { get; set; }
    public int LargestSingleHit { get; set; }
    public float LargestHitPct { get; set; }
    public float TimeToDieSec { get; set; }
    public int RemainingEsAtDeath { get; set; }
    public float WindowDurationSec { get; set; } = 6f;

    // Lag / Freeze diagnostics
    public int PeakLatencyMs { get; set; }
    public int AvgLatencyMs { get; set; }
    public float MinFps { get; set; }
    public float MaxFrameGapMs { get; set; }
    public bool IsLagSuspected { get; set; }
    public string LagReason { get; set; } = "";

    public List<string> VerdictLines { get; set; } = new();
    public List<string> MissingDefenses { get; set; } = new();
    public List<string> Recommendations { get; set; } = new();

    public float[] HpGraph { get; set; } = Array.Empty<float>();
    public float[] EsGraph { get; set; } = Array.Empty<float>();
    public List<TimelineEvent> TimelineEvents { get; set; } = new();
    public List<DamageSpike> Spikes { get; set; } = new();
    public List<HitAttackerSample> CaughtAttackers { get; set; } = new();
    public List<BuffSnapshot> DebuffsAtDeath { get; set; } = new();
    public DefenseSnapshot DefensesAtDeath { get; set; } = new();
    public List<MapModEntry> MapMods { get; set; } = new();
    public List<MapModEntry> AltarMods { get; set; } = new();
    public List<NearbyThreat> NearbyThreats { get; set; } = new();
    public List<NearbyEffect> NearbyEffects { get; set; } = new();
}
