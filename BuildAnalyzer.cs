using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore;
using ExileCore.PoEMemory.Components;
using ExileCore.Shared.Enums;

namespace DeathRecap;

public class BuildAnalysisReport
{
    public string SummaryLine { get; set; } = "";
    public List<string> BannedExplanations { get; set; } = new();
    public List<string> SafeNotes { get; set; } = new();
}

public static class BuildAnalyzer
{
    public static BuildAnalysisReport AnalyzeAndConfigure(GameController gc, CharacterMapProfile profile, bool strictXpMode)
    {
        var report = new BuildAnalysisReport();
        var player = gc?.Player;
        if (player == null || !player.IsValid)
        {
            report.SummaryLine = "Player not loaded yet — enter Hideout or a zone and click again.";
            return report;
        }

        var life = player.GetComponent<Life>();
        var stats = player.Stats ?? new Dictionary<GameStat, int>();

        int maxHp = life?.MaxHP ?? 0;
        int maxEs = life?.MaxES ?? 0;

        int Stat(GameStat gs) => stats.TryGetValue(gs, out var v) ? v : 0;

        bool isCi = Stat(GameStat.KeystoneChaosInoculation) > 0 || (maxHp <= 1 && maxEs >= 500);
        bool isHybrid = !isCi && maxHp >= 1000 && maxEs >= 500;
        bool hasZo = Stat(GameStat.KeystoneZealotsOath) > 0;

        int fireRes = Stat(GameStat.FireDamageResistancePct);
        int coldRes = Stat(GameStat.ColdDamageResistancePct);
        int lightRes = Stat(GameStat.LightningDamageResistancePct);
        int chaosRes = Stat(GameStat.ChaosDamageResistancePct);

        int uncFire = Stat(GameStat.UncappedFireDamageResistancePct);
        int uncCold = Stat(GameStat.UncappedColdDamageResistancePct);
        int uncLight = Stat(GameStat.UncappedLightningDamageResistancePct);

        // If uncapped is 0 (stat not reported), fall back to capped value
        if (uncFire == 0 && fireRes != 0) uncFire = fireRes;
        if (uncCold == 0 && coldRes != 0) uncCold = coldRes;
        if (uncLight == 0 && lightRes != 0) uncLight = lightRes;

        int fireOvercap = uncFire - Math.Max(75, fireRes);
        int coldOvercap = uncCold - Math.Max(75, coldRes);
        int lightOvercap = uncLight - Math.Max(75, lightRes);
        int minEleOvercap = Math.Min(fireOvercap, Math.Min(coldOvercap, lightOvercap));

        int atkBlock = Math.Max(Stat(GameStat.CombinedBaseBlockPct), Math.Max(Stat(GameStat.StaffBlockPct), Stat(GameStat.ShieldBlockPct)));
        int spellBlock = Stat(GameStat.SpellBlockPct);
        bool usesBlock = atkBlock >= 30 || spellBlock >= 30;

        int maxEnd = Stat(GameStat.MaxEnduranceCharges);
        int shockAvoid = Math.Max(Stat(GameStat.AvoidShockPct), Stat(GameStat.BaseAvoidShockPct));

        bool eleReflectImmune = Stat(GameStat.CannotBeKilledByElementalReflect) > 0 || Stat(GameStat.ElementalReflectDamageTakenPct) <= -100;
        bool physReflectImmune = Stat(GameStat.PhysicalReflectDamageTakenPct) <= -100;
        bool critImmune = Stat(GameStat.SelfTakeNoExtraDamageFromCriticalStrikes) > 0;

        bool usesRegen = hasZo ||
                         Stat(GameStat.LifeRegenerationRatePerMinutePct) > 0 ||
                         Stat(GameStat.TotalBaseLifeRegenerationRatePerMinutePct) > 0 ||
                         Stat(GameStat.BaseLifeRegenerationRatePerMinute) > 60;

        bool usesLeech = Stat(GameStat.LifeLeechFromAnyDamagePermyriad) > 0 ||
                         Stat(GameStat.ManaLeechFromAnyDamagePermyriad) > 0 ||
                         Stat(GameStat.MainHandLifeLeechFromPhysicalAttackDamagePermyriad) > 0 ||
                         Stat(GameStat.MainHandManaLeechFromPhysicalAttackDamagePermyriad) > 0;

        // Check buffs for auras / minions / flasks / staff
        int auraCount = 0;
        bool hasAg = false;
        try
        {
            if (player.Buffs != null)
            {
                foreach (var b in player.Buffs)
                {
                    if (b == null || string.IsNullOrEmpty(b.Name)) continue;
                    var low = b.Name.ToLowerInvariant();
                    if (low.Contains("aura") || low.Contains("herald") || low.Contains("determination") ||
                        low.Contains("grace") || low.Contains("discipline") || low.Contains("anger") ||
                        low.Contains("wrath") || low.Contains("hatred") || low.Contains("mana_infused"))
                        auraCount++;
                }
            }

            if (gc.EntityListWrapper?.ValidEntitiesByType != null &&
                gc.EntityListWrapper.ValidEntitiesByType.TryGetValue(EntityType.Monster, out var mobs))
            {
                hasAg = mobs.Any(e => e != null && e.IsValid && e.IsAlive && !e.IsHostile &&
                                      (e.Metadata ?? "").Contains("AnimatedArmour", StringComparison.OrdinalIgnoreCase));
            }
        }
        catch { /* safe ignore */ }

        string archetype = isCi ? $"CI ({maxEs} ES)" : isHybrid ? $"Hybrid ({maxHp} HP + {maxEs} ES)" : $"Life ({maxHp} HP)";
        report.SummaryLine = $"{archetype} | Block {atkBlock}%/{spellBlock}% | Res F:{fireRes}({uncFire}) C:{coldRes}({uncCold}) L:{lightRes}({uncLight}) Ch:{chaosRes} | ShockAvoid:{shockAvoid}%";

        // Rebuild blacklist cleanly based on detected character stats
        profile.BannedRuleIds.Clear();
        profile.MaxHighRiskCombo = strictXpMode ? 1 : 2;

        void Ban(string ruleId, string reason)
        {
            if (profile.BannedRuleIds.Add(ruleId))
                report.BannedExplanations.Add($"{GetRuleName(ruleId)} -> {reason}");
        }

        // 1. Reflect
        if (!eleReflectImmune)
            Ban("ele_reflect", "No 100% Elemental Reflect immunity detected");
        else
            report.SafeNotes.Add("Ele Reflect is SAFE (100% reflect immunity detected)");

        if (!physReflectImmune && strictXpMode)
            Ban("phys_reflect", "Strict mode: no 100% Physical Reflect immunity");

        // 2. Recovery (Regen & Leech)
        if (usesRegen || isHybrid)
        {
            Ban("no_regen", hasZo ? "Zealot's Oath / ES regen depends on regeneration" : "Build relies on Life/ES regeneration");
            Ban("less_recovery", "Cuts both regen and leech recovery heavily");
        }
        if (usesLeech || !isCi)
            Ban("cannot_leech", "Build relies on Life/Mana leech for sustain");

        // 3. Block
        if (usesBlock)
            Ban("less_block", $"Your build relies on Block ({atkBlock}% atk / {spellBlock}% spell)");

        // 4. Resistances & Overcap
        Ban("minus_max_res", "Biggest multiplier to incoming elemental damage");
        Ban("ele_pen", "Monsters penetrate elemental resistances (lethal in T16/T17)");

        if (minEleOvercap < 25)
            Ban("ele_weakness", $"Low ele res overcap (min overcap: {minEleOvercap}% -> Ele Weakness drops you below 75%!)");
        else
            report.SafeNotes.Add($"Elemental Weakness is manageable (overcap +{minEleOvercap}%)");

        // 5. Chaos & CI
        if (isCi)
        {
            report.SafeNotes.Add("Chaos mods (Extra Chaos, Poison, Desecrated Ground, Wither) are FREE (Chaos Inoculation!)");
        }
        else
        {
            if (chaosRes < 70 || strictXpMode)
            {
                Ban("extra_chaos", $"Chaos Res is {chaosRes}% (and bypasses ES on hybrid!)");
                Ban("desecrated_ground", "Chaos DoT ground bypasses ES and Block");
            }
            if (chaosRes < 60 || strictXpMode)
            {
                Ban("poison_on_hit", $"Chaos DoT stacks fast with {chaosRes}% Chaos Res");
                Ban("wither", "Wither increases Chaos damage taken up to +90%");
            }
        }

        // 6. Charges
        if (maxEnd >= 4)
            Ban("steal_charges", $"You scale {maxEnd} Endurance Charges — losing them cuts mitigation drastically");

        // 7. Crit
        if (!critImmune)
        {
            if (!hasAg || strictXpMode)
                Ban("crit", hasAg ? "Strict XP: if Animate Guardian moves away, enemy crits can one-shot" : "No 100% crit damage immunity detected");
            else
                report.SafeNotes.Add("Monster Crit left unbanned (Animate Guardian nearby — enable Strict XP if AG dies/lags behind)");
        }
        else
        {
            report.SafeNotes.Add("Monster Crit is SAFE (100% reduced extra crit damage)");
        }

        // 8. Shock
        if (shockAvoid < 100 && strictXpMode)
            Ban("shocked_ground", $"Shock Avoid is {shockAvoid}% (< 100%) — Shocked Ground amplifies all hits");

        // 9. Auras & Armour (Strict mode or aura-heavy builds)
        if (auraCount >= 3 && strictXpMode)
            Ban("less_aura", $"Detected {auraCount} active auras/buffs");

        if (strictXpMode)
        {
            Ban("overwhelm_phys", "Strict XP: prevents physical one-shots through Armour");
            Ban("less_armour", "Strict XP: protects physical mitigation");
            Ban("vulnerability", "Strict XP: +30% physical damage taken & bleed");
        }

        return report;
    }

    private static string GetRuleName(string ruleId)
    {
        var r = MapCrafter.Rules.FirstOrDefault(x => x.Id == ruleId);
        return r?.Name ?? ruleId;
    }
}
