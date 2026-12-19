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
            report.SummaryLine = Loc.T(
                "Player not loaded yet — enter Hideout or a zone and click again.",
                "Персонаж ещё не загружен — зайди в Убежище или на карту и нажми снова.");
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

        string archetype = isCi ? $"CI ({maxEs} ES)" : isHybrid ? Loc.T($"Hybrid ({maxHp} HP + {maxEs} ES)", $"Гибрид ({maxHp} ХП + {maxEs} ЭЩ)") : Loc.T($"Life ({maxHp} HP)", $"ХП ({maxHp} HP)");
        report.SummaryLine = Loc.T(
            $"{archetype} | Block {atkBlock}%/{spellBlock}% | Res F:{fireRes}({uncFire}) C:{coldRes}({uncCold}) L:{lightRes}({uncLight}) Ch:{chaosRes} | ShockAvoid:{shockAvoid}%",
            $"{archetype} | Блок {atkBlock}%/{spellBlock}% | Резы О:{fireRes}({uncFire}) Х:{coldRes}({uncCold}) М:{lightRes}({uncLight}) Хаос:{chaosRes} | Иммун к шоку:{shockAvoid}%");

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
            Ban("ele_reflect", Loc.T("No 100% Elemental Reflect immunity detected", "Нет 100% иммунитета к отражению стихий"));
        else
            report.SafeNotes.Add(Loc.T("Ele Reflect is SAFE (100% reflect immunity detected)", "Отражение стихий БЕЗОПАСНО (есть 100% иммунитет)"));

        if (!physReflectImmune && strictXpMode)
            Ban("phys_reflect", Loc.T("Strict mode: no 100% Physical Reflect immunity", "Строгий режим: нет 100% иммунитета к отражению физ. урона"));

        // 2. Recovery (Regen & Leech)
        if (usesRegen || isHybrid)
        {
            Ban("no_regen", hasZo
                ? Loc.T("Zealot's Oath / ES regen depends on regeneration", "Zealot's Oath / реген ЭЩ зависит от регенерации")
                : Loc.T("Build relies on Life/ES regeneration", "Билд зависит от регенерации ХП/ЭЩ"));
            Ban("less_recovery", Loc.T("Cuts both regen and leech recovery heavily", "Сильно режет и регенерацию, и похищение"));
        }
        if (usesLeech || !isCi)
            Ban("cannot_leech", Loc.T("Build relies on Life/Mana leech for sustain", "Билд зависит от похищения ХП/маны"));

        // 3. Block
        if (usesBlock)
            Ban("less_block", Loc.T($"Your build relies on Block ({atkBlock}% atk / {spellBlock}% spell)", $"Билд зависит от блока ({atkBlock}% атак / {spellBlock}% чар)"));

        // 4. Resistances & Overcap
        Ban("minus_max_res", Loc.T("Biggest multiplier to incoming elemental damage", "Сильнейший множитель входящего стихийного урона"));
        Ban("ele_pen", Loc.T("Monsters penetrate elemental resistances (lethal in T16/T17)", "Враги пробивают стихийные резисты (смертельно в T16/T17)"));

        // With Atlas Map Modifier Effect nodes (+50..80%), Elemental Weakness cuts ~35-45% ele resists
        if (minEleOvercap < 40)
            Ban("ele_weakness", Loc.T($"Low ele res overcap (min overcap: {minEleOvercap}% < 40% -> Ele Weakness + Atlas effect drops you below 75%!)", $"Малый запас резистов (мин. запас: +{minEleOvercap}% < 40% — Уязвимость к стихиям с Атласом уронит ниже 75%!)"));
        else
            report.SafeNotes.Add(Loc.T($"Elemental Weakness is manageable (overcap +{minEleOvercap}%)", $"Уязвимость к стихиям терпима (запас +{minEleOvercap}%)"));

        // 5. Chaos & CI
        if (isCi)
        {
            report.SafeNotes.Add(Loc.T("Chaos mods (Extra Chaos, Poison, Desecrated Ground, Wither) are FREE (Chaos Inoculation!)", "Хаос-моды (Доп. хаос, Отравление, Оскверн. земля, Истощение) БЕЗОПАСНЫ (Иммунитет к хаосу!)"));
        }
        else
        {
            if (chaosRes < 70 || strictXpMode)
            {
                Ban("extra_chaos", Loc.T($"Chaos Res is {chaosRes}% (and bypasses ES on hybrid!)", $"Сопротивление хаосу {chaosRes}% (и хаос бьёт мимо ЭЩ на гибриде!)"));
                Ban("desecrated_ground", Loc.T("Chaos DoT ground bypasses ES and Block", "Осквернённая земля бьёт мимо ЭЩ и блока"));
            }
            if (chaosRes < 60 || strictXpMode)
            {
                Ban("poison_on_hit", Loc.T($"Chaos DoT stacks fast with {chaosRes}% Chaos Res", $"Яд быстро стакается при {chaosRes}% сопротивления хаосу"));
                Ban("wither", Loc.T("Wither increases Chaos damage taken up to +90%", "Истощение увеличивает получаемый урон хаосом до +90%"));
            }
        }

        // 6. Charges
        if (maxEnd >= 4)
            Ban("steal_charges", Loc.T($"You scale {maxEnd} Endurance Charges — losing them cuts mitigation drastically", $"У тебя {maxEnd} зарядов выносливости — их потеря резко режет защиту"));

        // 7. Crit
        if (!critImmune)
        {
            if (!hasAg || strictXpMode)
                Ban("crit", hasAg
                    ? Loc.T("Strict XP: if Animate Guardian moves away, enemy crits can one-shot", "Строгий XP: если Animate Guardian отойдёт, криты врагов могут ваншотнуть")
                    : Loc.T("No 100% crit damage immunity detected", "Нет 100% защиты от крит-урона"));
            else
                report.SafeNotes.Add(Loc.T("Monster Crit left unbanned (Animate Guardian nearby — enable Strict XP if AG dies/lags behind)", "Криты врагов не забанены (Animate Guardian рядом — включи Строгий XP, если он отстаёт)"));
        }
        else
        {
            report.SafeNotes.Add(Loc.T("Monster Crit is SAFE (100% reduced extra crit damage)", "Криты врагов БЕЗОПАСНЫ (100% защита от крит-урона)"));
        }

        // 8. Shock
        if (shockAvoid < 100 && strictXpMode)
            Ban("shocked_ground", Loc.T($"Shock Avoid is {shockAvoid}% (< 100%) — Shocked Ground amplifies all hits", $"Защита от шока {shockAvoid}% (< 100%) — заряженная земля усиливает все удары"));

        // 9. Auras & Armour (Strict mode or aura-heavy builds)
        if (auraCount >= 3 && strictXpMode)
            Ban("less_aura", Loc.T($"Detected {auraCount} active auras/buffs", $"Обнаружено {auraCount} активных аур/баффов"));

        if (strictXpMode)
        {
            Ban("overwhelm_phys", Loc.T("Strict XP: prevents physical one-shots through Armour", "Строгий XP: защищает от физ. ваншотов сквозь броню"));
            Ban("less_armour", Loc.T("Strict XP: protects physical mitigation", "Строгий XP: сохраняет физ. защиту"));
            Ban("vulnerability", Loc.T("Strict XP: +30% physical damage taken & bleed", "Строгий XP: +30% физ. урона по тебе и кровотечение"));
        }

        return report;
    }

    private static string GetRuleName(string ruleId)
    {
        var r = MapCrafter.Rules.FirstOrDefault(x => x.Id == ruleId);
        return r?.DisplayName ?? ruleId;
    }
}
