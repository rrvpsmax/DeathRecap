using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;

namespace DeathRecap;

public enum MapCraftVerdict
{
    Juicy,
    Safe,
    NeedsPrep,
    LowQuantOrPack,
    Caution,
    DangerReroll,
    BrickedCorrupted
}

public class MapSafetyRule
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string NameRu { get; init; } = "";
    public ModRiskLevel Risk { get; init; } = ModRiskLevel.High;
    public string[] ItemTextMatchers { get; init; } = Array.Empty<string>();
    public string[] ItemTextMatchersRu { get; init; } = Array.Empty<string>();
    public string[] StatKeyMatchers { get; init; } = Array.Empty<string>();
    public string RegexToken { get; init; } = "";
    public string RegexTokenRu { get; init; } = "";

    public string DisplayName => Loc.IsRu && !string.IsNullOrEmpty(NameRu) ? NameRu : Name;
}

public class CharacterMapProfile
{
    public string CharacterName { get; set; } = "Default";
    public HashSet<string> BannedRuleIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int MaxHighRiskCombo { get; set; } = 2;
    public int MinItemQuantity { get; set; } = 0;
    public int MinPackSize { get; set; } = 0;
    public int JuicyMinQuantity { get; set; } = 100;
    public int JuicyMinPackSize { get; set; } = 30;
    public bool Require20Quality { get; set; } = true;
    public bool SuggestVaalOnSafe { get; set; } = false;
    public bool AutoBanFromDeaths { get; set; } = true;
    public int AutoBanMinDeathRatePct { get; set; } = 30;
    public Dictionary<string, int> ModMapRuns { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public readonly struct RuleMortalityInfo
{
    public int Deaths { get; init; }
    public int Runs { get; init; }
    public float DeathRatePct { get; init; }
    public bool IsAutoBanned { get; init; }
}

public class MapEvaluationResult
{
    public MapCraftVerdict Verdict { get; set; } = MapCraftVerdict.Safe;
    public string MapName { get; set; } = "";
    public string NextOrbHint { get; set; } = "READY";
    public string ShortBadge { get; set; } = "OK";
    public int Quantity { get; set; }
    public int PackSize { get; set; }
    public int Quality { get; set; }
    public bool IsCorrupted { get; set; }
    public bool IsUnidentified { get; set; }
    public ItemRarity Rarity { get; set; } = ItemRarity.Normal;
    public List<string> BannedReasons { get; set; } = new();
    public List<string> WarningReasons { get; set; } = new();
    public int HighRiskModCount { get; set; }
}

public static class MapCrafter
{
    private static readonly Regex QuantRegex = new(@"(?:Item Quantity|Количество предметов):\s*\+?(\d+)%", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PackRegex = new(@"(?:Monster Pack Size|Размер групп монстров):\s*\+?(\d+)%", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static readonly MapSafetyRule[] Rules =
    {
        new() { Id = "ele_reflect", Name = "Elemental Reflect", NameRu = "Отражение урона от стихий", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "reflect", "elemental damage" }, ItemTextMatchersRu = new[] { "отража", "урона от стихий" }, StatKeyMatchers = new[] { "elemental_reflect" }, RegexToken = "tal d", RegexTokenRu = "урона от стих" },
        new() { Id = "phys_reflect", Name = "Physical Reflect", NameRu = "Отражение физического урона", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "reflect", "physical damage" }, ItemTextMatchersRu = new[] { "отража", "физического урона" }, StatKeyMatchers = new[] { "physical_reflect" }, RegexToken = "f phys", RegexTokenRu = "физического у" },
        new() { Id = "no_regen", Name = "Cannot Regenerate Life/ES/Mana", NameRu = "Нельзя регенерировать ХП/ману/ЭЩ", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "cannot regenerate" }, ItemTextMatchersRu = new[] { "не могут регенерировать" }, StatKeyMatchers = new[] { "no_life_or_mana_regen", "cannot_regenerate" }, RegexToken = "not reg", RegexTokenRu = "не могут рег" },
        new() { Id = "cannot_leech", Name = "Cannot Leech", NameRu = "Нельзя похищать ресурсы", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "cannot leech" }, ItemTextMatchersRu = new[] { "нельзя похищать ресурсы" }, StatKeyMatchers = new[] { "cannot_leech" }, RegexToken = "cannot lee", RegexTokenRu = "похищать рес" },
        new() { Id = "minus_max_res", Name = "-Max Elemental Resistances", NameRu = "Минус к максимуму сопротивлений", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "maximum resistances" }, ItemTextMatchersRu = new[] { "к максимуму всех сопротивлений" }, StatKeyMatchers = new[] { "maximum_all_elemental_resistances" }, RegexToken = "-\\d+% max", RegexTokenRu = "к максимуму всех" },
        new() { Id = "less_block", Name = "Reduced Block Chance", NameRu = "Снижен шанс блока", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "reduced chance to block" }, ItemTextMatchersRu = new[] { "шанс блока снижен" }, StatKeyMatchers = new[] { "reduced_block_chance" }, RegexToken = "block", RegexTokenRu = "шанс блока сниж" },
        new() { Id = "ele_pen", Name = "Monsters Penetrate Ele Res", NameRu = "Монстры пробивают сопротивления стихиям", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "penetrate", "elemental resistances" }, ItemTextMatchersRu = new[] { "пробивает", "сопротивлений стихиям" }, StatKeyMatchers = new[] { "additional_elemental_resistance_penetration" }, RegexToken = "penetr", RegexTokenRu = "пробивает" },
        new() { Id = "less_recovery", Name = "Less Recovery Rate (Life/ES)", NameRu = "Меньше скорости восстановления ХП/ЭЩ", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "less recovery rate" }, ItemTextMatchersRu = new[] { "скорость восстановления", "меньше" }, StatKeyMatchers = new[] { "reduced_recovery_rate" }, RegexToken = "less rec", RegexTokenRu = "скорость восст" },
        new() { Id = "crit", Name = "Monster Crit Chance & Multi", NameRu = "Шанс и множитель крита монстров", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "critical strike multiplier" }, ItemTextMatchersRu = new[] { "к множителю критического удара" }, StatKeyMatchers = new[] { "critical_strike_multiplier", "critical_strike_chance" }, RegexToken = "crit", RegexTokenRu = "множителю крит" },
        new() { Id = "steal_charges", Name = "Monsters Steal Charges on Hit", NameRu = "Монстры похищают заряды при ударе", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "steal power, frenzy and endurance" }, ItemTextMatchersRu = new[] { "похищают заряды" }, StatKeyMatchers = new[] { "steal_charges" }, RegexToken = "steal", RegexTokenRu = "похищают зар" },
        new() { Id = "overwhelm_phys", Name = "Overwhelm Physical DR", NameRu = "Подавление снижения физ. урона", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "overwhelm", "physical damage reduction" }, ItemTextMatchersRu = new[] { "подавляют", "снижени", "физического урона" }, StatKeyMatchers = new[] { "overwhelm_physical" }, RegexToken = "overwh", RegexTokenRu = "подавляют" },
        new() { Id = "extra_chaos", Name = "Extra Chaos Damage", NameRu = "Доп. урон хаосом", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra chaos damage" }, ItemTextMatchersRu = new[] { "дополнительного урона хаосом" }, StatKeyMatchers = new[] { "extra_chaos_damage" }, RegexToken = "extra ch", RegexTokenRu = "урона хаосом" },
        new() { Id = "extra_fire", Name = "Extra Fire Damage", NameRu = "Доп. урон от огня", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra physical damage as fire" }, ItemTextMatchersRu = new[] { "в виде урона от огня" }, StatKeyMatchers = new[] { "extra_fire_damage" }, RegexToken = "as fire", RegexTokenRu = "виде урона от ог" },
        new() { Id = "extra_cold", Name = "Extra Cold Damage", NameRu = "Доп. урон от холода", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra physical damage as cold" }, ItemTextMatchersRu = new[] { "в виде урона от холода" }, StatKeyMatchers = new[] { "extra_cold_damage" }, RegexToken = "as cold", RegexTokenRu = "виде урона от хо" },
        new() { Id = "extra_light", Name = "Extra Lightning Damage", NameRu = "Доп. урон от молнии", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra physical damage as lightning" }, ItemTextMatchersRu = new[] { "в виде урона от молнии" }, StatKeyMatchers = new[] { "extra_lightning_damage" }, RegexToken = "as light", RegexTokenRu = "виде урона от мо" },
        new() { Id = "less_aura", Name = "Reduced Effect of Non-Curse Auras", NameRu = "Ослабление эффекта аур не-проклятий", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "reduced effect of non-curse auras" }, ItemTextMatchersRu = new[] { "ослабление эффекта аур" }, StatKeyMatchers = new[] { "reduced_aura_effect" }, RegexToken = "non-curse", RegexTokenRu = "эффекта аур" },
        new() { Id = "less_armour", Name = "Reduced Armour", NameRu = "Меньше брони у игроков", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "less armour" }, ItemTextMatchersRu = new[] { "меньше брони" }, StatKeyMatchers = new[] { "reduced_armour" }, RegexToken = "less arm", RegexTokenRu = "меньше брони" },
        new() { Id = "ele_weakness", Name = "Curse: Elemental Weakness", NameRu = "Проклятие: Уязвимость к стихиям", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "elemental weakness" }, ItemTextMatchersRu = new[] { "уязвимостью к стихиям" }, StatKeyMatchers = new[] { "curse_with_elemental_weakness" }, RegexToken = "weakn", RegexTokenRu = "уязвимостью к ст" },
        new() { Id = "vulnerability", Name = "Curse: Vulnerability", NameRu = "Проклятие: Беззащитность", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "vulnerability" }, ItemTextMatchersRu = new[] { "беззащитностью" }, StatKeyMatchers = new[] { "curse_with_vulnerability" }, RegexToken = "vulner", RegexTokenRu = "беззащитностью" },
        new() { Id = "monster_dmg", Name = "Increased Monster Damage", NameRu = "Увеличение урона монстров", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "increased monster damage" }, ItemTextMatchersRu = new[] { "увеличение урона монстров" }, StatKeyMatchers = new[] { "monster_damage" }, RegexToken = "ster dam", RegexTokenRu = "урона монстров" },
        new() { Id = "turbo", Name = "Turbo Speed (Atk/Cast/Move)", NameRu = "Скорость атаки/чар/передвижения монстров", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "increased monster movement speed" }, ItemTextMatchersRu = new[] { "скорости передвижения монстров" }, StatKeyMatchers = new[] { "monster_speed", "monster_attack_speed", "monster_cast_speed" }, RegexToken = "er mov", RegexTokenRu = "передвижения м" },
        new() { Id = "projectiles", Name = "Additional Projectiles", NameRu = "Дополнительные снаряды монстров", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "additional projectiles" }, ItemTextMatchersRu = new[] { "дополнительных снарядов" }, StatKeyMatchers = new[] { "additional_projectiles" }, RegexToken = "projectil", RegexTokenRu = "дополнительных сн" },
        new() { Id = "poison_on_hit", Name = "Monsters Poison on Hit", NameRu = "Монстры отравляют при ударе", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "poison on hit" }, ItemTextMatchersRu = new[] { "отравляют при нанесении удара" }, StatKeyMatchers = new[] { "poison_on_hit" }, RegexToken = "poison on", RegexTokenRu = "отравляют при" },
        new() { Id = "shocked_ground", Name = "Shocked Ground", NameRu = "Участки заряженной земли", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "shocked ground" }, ItemTextMatchersRu = new[] { "заряженной земли" }, StatKeyMatchers = new[] { "shocked_ground" }, RegexToken = "shocked g", RegexTokenRu = "заряженной з" },
        new() { Id = "desecrated_ground", Name = "Desecrated Ground (Chaos)", NameRu = "Участки осквернённой земли", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "desecrated ground" }, ItemTextMatchersRu = new[] { "осквернённой земли" }, StatKeyMatchers = new[] { "desecrated_ground" }, RegexToken = "desecrat", RegexTokenRu = "осквернённой з" },
        new() { Id = "less_flask", Name = "Reduced Flask Charges Gained", NameRu = "Уменьшение зарядов флакона", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "reduced flask charges" }, ItemTextMatchersRu = new[] { "уменьшение зарядов флакона" }, StatKeyMatchers = new[] { "reduced_flask_charges" }, RegexToken = "flask ch", RegexTokenRu = "зарядов флакона" },
        new() { Id = "wither", Name = "Monsters Inflict Wither", NameRu = "Монстры накладывают Истощение", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "withered on hit" }, ItemTextMatchersRu = new[] { "накладывают истощение" }, StatKeyMatchers = new[] { "wither" }, RegexToken = "wither", RegexTokenRu = "накладывают ист" },
        new() { Id = "enfeeble", Name = "Curse: Enfeeble", NameRu = "Проклятие: Слабость", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "enfeeble" }, ItemTextMatchersRu = new[] { "слабостью" }, StatKeyMatchers = new[] { "curse_with_enfeeble" }, RegexToken = "enfeeb", RegexTokenRu = "слабостью" },
        new() { Id = "temp_chains", Name = "Curse: Temporal Chains", NameRu = "Проклятие: Путы времени", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "temporal chains" }, ItemTextMatchersRu = new[] { "путами времени" }, StatKeyMatchers = new[] { "curse_with_temporal_chains" }, RegexToken = "temporal", RegexTokenRu = "путами врем" },
        new() { Id = "monster_aoe", Name = "Increased Monster AoE", NameRu = "Увеличение области действия монстров", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "increased area of effect" }, ItemTextMatchersRu = new[] { "увеличение области действия" }, StatKeyMatchers = new[] { "area_of_effect" }, RegexToken = "area of", RegexTokenRu = "области дейст" },
        new() { Id = "bleed_on_hit", Name = "Monsters Bleed on Hit", NameRu = "Монстры накладывают кровотечение", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "bleeding on hit" }, ItemTextMatchersRu = new[] { "кровотечение при нанесении удара" }, StatKeyMatchers = new[] { "bleed_on_hit" }, RegexToken = "bleed on", RegexTokenRu = "кровотечение при" },
        new() { Id = "impale", Name = "Monsters Impale on Hit", NameRu = "Атаки монстров накладывают Прокол", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "impale" }, ItemTextMatchersRu = new[] { "наложить прокол при нанесении удара" }, StatKeyMatchers = new[] { "impale" }, RegexToken = "impale", RegexTokenRu = "прокол при нан" },
        new() { Id = "burning_ground", Name = "Burning Ground", NameRu = "Участки горящей земли", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "burning ground" }, ItemTextMatchersRu = new[] { "горящей земли" }, StatKeyMatchers = new[] { "burning_ground" }, RegexToken = "burning g", RegexTokenRu = "горящей з" },
        new() { Id = "chilled_ground", Name = "Chilled Ground", NameRu = "Участки замёрзшей земли", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "chilled ground" }, ItemTextMatchersRu = new[] { "замерзшей земли" }, StatKeyMatchers = new[] { "chilled_ground" }, RegexToken = "chilled g", RegexTokenRu = "замерзшей з" },
        new() { Id = "less_suppress", Name = "Reduced Spell Suppression", NameRu = "Меньше подавленного урона от чар", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "suppress spell damage" }, ItemTextMatchersRu = new[] { "подавленного урона от чар" }, StatKeyMatchers = new[] { "reduced_chance_to_suppress" }, RegexToken = "suppres", RegexTokenRu = "подавленного ур" },
        new() { Id = "exposure", Name = "Monsters Inflict Exposure", NameRu = "Восприимчивость", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "exposure" }, ItemTextMatchersRu = new[] { "восприимчивость" }, StatKeyMatchers = new[] { "exposure" }, RegexToken = "expos", RegexTokenRu = "восприимчив" },
    };

    public static bool IsMapEntity(Entity entity)
    {
        if (entity == null || !entity.IsValid) return false;
        var path = entity.Path ?? entity.Metadata ?? "";
        return path.Contains("Metadata/Items/Maps/", StringComparison.OrdinalIgnoreCase);
    }

    public static void ApplyPresetGuardianBlock(CharacterMapProfile profile)
    {
        profile.BannedRuleIds.Clear();
        foreach (var id in new[] { "ele_reflect", "no_regen", "cannot_leech", "minus_max_res", "less_block", "less_recovery", "steal_charges", "ele_pen" })
            profile.BannedRuleIds.Add(id);
        profile.MaxHighRiskCombo = 2;
    }

    public static void ApplyPresetStrictXpPush(CharacterMapProfile profile)
    {
        ApplyPresetGuardianBlock(profile);
        foreach (var id in new[] { "crit", "overwhelm_phys", "extra_chaos", "less_aura", "ele_weakness", "shocked_ground" })
            profile.BannedRuleIds.Add(id);
        profile.MaxHighRiskCombo = 1;
    }

    public static int SyncBannedFromDeaths(CharacterMapProfile profile, Dictionary<string, int> mapModDeathCounts, int minDeaths)
    {
        int added = 0;
        foreach (var rule in Rules)
        {
            var m = EvaluateRuleMortality(rule, profile, mapModDeathCounts, minDeaths, ignoreAutoBanToggle: true);
            if (m.IsAutoBanned && profile.BannedRuleIds.Add(rule.Id))
                added++;
        }
        return added;
    }

    public static int CountRuleDeaths(MapSafetyRule rule, Dictionary<string, int> mapModDeathCounts)
    {
        if (mapModDeathCounts == null || mapModDeathCounts.Count == 0) return 0;
        int maxCount = 0;
        foreach (var kv in mapModDeathCounts)
        {
            var low = kv.Key.ToLowerInvariant();
            if (rule.StatKeyMatchers.Any(m => low.Contains(m)))
                maxCount = Math.Max(maxCount, kv.Value);
        }
        return maxCount;
    }

    public static int CountRuleRuns(MapSafetyRule rule, Dictionary<string, int> modMapRuns)
    {
        if (modMapRuns == null || modMapRuns.Count == 0) return 0;
        int maxCount = 0;
        foreach (var kv in modMapRuns)
        {
            var low = kv.Key.ToLowerInvariant();
            if (rule.StatKeyMatchers.Any(m => low.Contains(m)))
                maxCount = Math.Max(maxCount, kv.Value);
        }
        return maxCount;
    }

    public static RuleMortalityInfo EvaluateRuleMortality(
        MapSafetyRule rule,
        CharacterMapProfile profile,
        Dictionary<string, int> mapModDeathCounts,
        int minDeathsForAutoBan,
        bool ignoreAutoBanToggle = false)
    {
        int deaths = CountRuleDeaths(rule, mapModDeathCounts);
        int runs = CountRuleRuns(rule, profile?.ModMapRuns);
        int effectiveRuns = Math.Max(runs, deaths);
        float ratePct = effectiveRuns > 0 ? (float)deaths / effectiveRuns * 100f : 0f;
        int minRate = profile?.AutoBanMinDeathRatePct ?? 30;
        bool toggleOk = ignoreAutoBanToggle || (profile?.AutoBanFromDeaths ?? false);
        bool autoBanned = toggleOk && deaths >= minDeathsForAutoBan && (minRate <= 0 || ratePct >= minRate);

        return new RuleMortalityInfo
        {
            Deaths = deaths,
            Runs = runs,
            DeathRatePct = ratePct,
            IsAutoBanned = autoBanned
        };
    }

    public static string FormatMortalityTag(RuleMortalityInfo m)
    {
        if (m.Deaths <= 0) return "";
        if (m.Runs > 0)
            return $" ({m.Deaths}/{Math.Max(m.Runs, m.Deaths)} = {m.DeathRatePct:F0}%)";
        return Loc.IsRu ? $" (смертей: {m.Deaths})" : $" (died {m.Deaths}x)";
    }

    public static MapEvaluationResult EvaluateMapItem(Entity mapEntity, CharacterMapProfile profile, Dictionary<string, int> mapModDeathCounts, int minDeathsForAutoBan)
    {
        var res = new MapEvaluationResult
        {
            MapName = string.IsNullOrWhiteSpace(mapEntity.RenderName) ? "Map" : mapEntity.RenderName
        };

        try
        {
            var baseComp = mapEntity.GetComponent<Base>();
            if (baseComp != null)
            {
                if (!string.IsNullOrWhiteSpace(baseComp.Name)) res.MapName = baseComp.Name;
                res.IsCorrupted = baseComp.isCorrupted;
            }

            var qualComp = mapEntity.GetComponent<Quality>();
            if (qualComp != null) res.Quality = qualComp.ItemQuality;

            var mods = mapEntity.GetComponent<Mods>();
            if (mods == null) return res;

            res.Rarity = mods.ItemRarity;
            res.IsUnidentified = !mods.Identified;

            if (res.IsUnidentified)
            {
                res.Verdict = MapCraftVerdict.NeedsPrep;
                res.NextOrbHint = res.IsCorrupted
                    ? Loc.T("UNID CORRUPTED (CAREFUL!)", "НЕОПОЗН. ОСКВЕРН. (ОСТОРОЖНО!)")
                    : Loc.T("WISDOM SCROLL", "СВИТОК МУДРОСТИ");
                res.ShortBadge = "ID";
                res.WarningReasons.Add(Loc.T("Unidentified map (mods hidden!)", "Неопознанная карта (моды скрыты!)"));
                return res;
            }

            // White (Normal) map -> Needs Chisel / Alchemy
            if (res.Rarity == ItemRarity.Normal)
            {
                res.Verdict = MapCraftVerdict.NeedsPrep;
                if (res.IsCorrupted)
                {
                    res.NextOrbHint = Loc.T("WHITE CORRUPTED", "БЕЛАЯ ОСКВЕРН.");
                    res.ShortBadge = "W";
                }
                else if (profile.Require20Quality && res.Quality < 20)
                {
                    res.NextOrbHint = Loc.T($"CHISEL ({res.Quality}% -> 20%) then ALCH", $"РЕЗЕЦ ({res.Quality}% -> 20%), затем АЛХИМИЯ");
                    res.ShortBadge = "CH";
                }
                else
                {
                    res.NextOrbHint = Loc.T("ALCHEMY ORB", "СФЕРА АЛХИМИИ");
                    res.ShortBadge = "A";
                }
                return res;
            }

            var lines = new List<string>();
            if (mods.HumanStats != null) lines.AddRange(mods.HumanStats);
            if (mods.HumanImpStats != null) lines.AddRange(mods.HumanImpStats);
            if (mods.ExplicitMods != null)
            {
                foreach (var em in mods.ExplicitMods)
                {
                    if (!string.IsNullOrWhiteSpace(em?.Name)) lines.Add(em.Name);
                    if (!string.IsNullOrWhiteSpace(em?.RawName)) lines.Add(em.RawName);
                }
            }

            // Parse Quantity & Pack Size
            foreach (var l in lines)
            {
                var mq = QuantRegex.Match(l);
                if (mq.Success && int.TryParse(mq.Groups[1].Value, out var q))
                    res.Quantity = Math.Max(res.Quantity, q);
                var mp = PackRegex.Match(l);
                if (mp.Success && int.TryParse(mp.Groups[1].Value, out var ps))
                    res.PackSize = Math.Max(res.PackSize, ps);
            }

            var matchedRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var low = line.ToLowerInvariant();

                foreach (var rule in Rules)
                {
                    if (matchedRules.Contains(rule.Id)) continue;
                    bool enMatch = rule.ItemTextMatchers.Length > 0 && rule.ItemTextMatchers.All(tok => low.Contains(tok));
                    bool ruMatch = !enMatch && rule.ItemTextMatchersRu.Length > 0 && rule.ItemTextMatchersRu.All(tok => low.Contains(tok));
                    if (!enMatch && !ruMatch) continue;

                    matchedRules.Add(rule.Id);
                    var mortality = EvaluateRuleMortality(rule, profile, mapModDeathCounts, minDeathsForAutoBan);
                    bool isManuallyBanned = profile.BannedRuleIds.Contains(rule.Id);
                    bool isAutoBanned = mortality.IsAutoBanned;

                    if (rule.Risk >= ModRiskLevel.High)
                        res.HighRiskModCount++;

                    if (isManuallyBanned || isAutoBanned)
                    {
                        var tag = FormatMortalityTag(mortality);
                        var autoTag = (!isManuallyBanned && isAutoBanned) ? Loc.T(" [AUTO]", " [АВТО]") : "";
                        res.BannedReasons.Add($"{rule.DisplayName}{tag}{autoTag}");
                    }
                    else if (mortality.Deaths > 0 || rule.Risk >= ModRiskLevel.High)
                    {
                        var tag = FormatMortalityTag(mortality);
                        res.WarningReasons.Add($"{rule.DisplayName}{tag}");
                    }
                }
            }

            // Evaluate final verdict & Next Orb Hint
            if (res.BannedReasons.Count > 0 || (profile.MaxHighRiskCombo > 0 && res.HighRiskModCount > profile.MaxHighRiskCombo))
            {
                if (res.BannedReasons.Count == 0)
                    res.BannedReasons.Add(Loc.T(
                        $"Combo risk: {res.HighRiskModCount} high-risk mods (limit: {profile.MaxHighRiskCombo})",
                        $"Опасное комбо: {res.HighRiskModCount} тяжёлых модов (лимит: {profile.MaxHighRiskCombo})"));

                if (res.IsCorrupted)
                {
                    res.Verdict = MapCraftVerdict.BrickedCorrupted;
                    res.NextOrbHint = Loc.T("BRICKED (CORRUPTED - SKIP / VENDOR)", "СЛОМАНА (ОСКВЕРН. — ПРОПУСТИТЬ)");
                    res.ShortBadge = "XX";
                }
                else
                {
                    res.Verdict = MapCraftVerdict.DangerReroll;
                    res.NextOrbHint = res.Rarity == ItemRarity.Magic
                        ? Loc.T("SCOUR + ALCH", "СФЕРА ОЧИЩЕНИЯ + АЛХИМИИ")
                        : Loc.T("CHAOS ORB (or SCOUR+ALCH)", "СФЕРА ХАОСА (или ОЧИЩЕНИЕ+АЛХИМИЯ)");
                    res.ShortBadge = "X";
                }
                return res;
            }

            // Magic map without banned mods -> upgrade to Rare
            if (res.Rarity == ItemRarity.Magic && !res.IsCorrupted)
            {
                res.Verdict = MapCraftVerdict.NeedsPrep;
                res.NextOrbHint = Loc.T("REGAL or SCOUR + ALCH", "СФЕРА ЦАРЕЙ или ОЧИЩЕНИЕ + АЛХИМИЯ");
                res.ShortBadge = "M";
                return res;
            }

            bool lowQ = profile.MinItemQuantity > 0 && res.Quantity > 0 && res.Quantity < profile.MinItemQuantity;
            bool lowP = profile.MinPackSize > 0 && res.PackSize > 0 && res.PackSize < profile.MinPackSize;
            if (lowQ || lowP)
            {
                res.Verdict = MapCraftVerdict.LowQuantOrPack;
                if (lowQ) res.WarningReasons.Add(Loc.T($"Low Quantity: {res.Quantity}% < {profile.MinItemQuantity}%", $"Мало Quant: {res.Quantity}% < {profile.MinItemQuantity}%"));
                if (lowP) res.WarningReasons.Add(Loc.T($"Low Pack Size: {res.PackSize}% < {profile.MinPackSize}%", $"Мало Pack Size: {res.PackSize}% < {profile.MinPackSize}%"));
                res.NextOrbHint = res.IsCorrupted
                    ? Loc.T("RUN (CORRUPTED, LOW Q/P)", "БЕЖАТЬ (ОСКВЕРН., НИЗКИЙ Q/P)")
                    : Loc.T("CHAOS (for higher Quant/Pack)", "ХАОС (поднять Quant/Pack)");
                res.ShortBadge = lowQ ? "Q" : "P";
                return res;
            }

            if (res.WarningReasons.Count > 0)
            {
                res.Verdict = MapCraftVerdict.Caution;
                res.NextOrbHint = (!res.IsCorrupted && profile.SuggestVaalOnSafe)
                    ? Loc.T("SAFE-ISH -> VAAL or RUN", "ОСТОРОЖНО -> ВААЛ или БЕЖАТЬ")
                    : Loc.T("RUN WITH CARE", "БЕЖАТЬ ОСТОРОЖНО");
                res.ShortBadge = "!";
                return res;
            }

            bool isJuicy = (profile.JuicyMinQuantity > 0 && res.Quantity >= profile.JuicyMinQuantity) ||
                           (profile.JuicyMinPackSize > 0 && res.PackSize >= profile.JuicyMinPackSize);
            if (isJuicy)
            {
                res.Verdict = MapCraftVerdict.Juicy;
                res.NextOrbHint = (!res.IsCorrupted && profile.SuggestVaalOnSafe)
                    ? Loc.T("JUICY! VAAL or RUN WITH SCARABS", "ЖИРНАЯ! ВААЛ или СО СКАРАБЕЯМИ")
                    : Loc.T("JUICY! SAVE FOR SCARABS", "ЖИРНАЯ! ОСТАВЬ ПОД СКАРАБЕИ");
                res.ShortBadge = "BIG";
            }
            else
            {
                res.Verdict = MapCraftVerdict.Safe;
                res.NextOrbHint = (!res.IsCorrupted && profile.SuggestVaalOnSafe)
                    ? Loc.T("SAFE -> VAAL ORB", "БЕЗОПАСНА -> СФЕРА ВААЛ")
                    : Loc.T("READY TO RUN", "ГОТОВА К ЗАБЕГУ");
                res.ShortBadge = "OK";
            }
        }
        catch { /* safe ignore */ }

        return res;
    }

    public static string BuildCraftRegex(
        CharacterMapProfile profile,
        Dictionary<string, int> mapModDeathCounts = null,
        int minDeathsForAutoBan = 2,
        int maxLen = 250)
    {
        var tokens = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool useRuRegex = Loc.IsGameClientRu;
        foreach (var r in Rules)
        {
            bool isBanned = profile.BannedRuleIds.Contains(r.Id);
            if (!isBanned && mapModDeathCounts != null)
                isBanned = EvaluateRuleMortality(r, profile, mapModDeathCounts, minDeathsForAutoBan).IsAutoBanned;
            if (!isBanned) continue;
            var tok = (useRuRegex && !string.IsNullOrWhiteSpace(r.RegexTokenRu)) ? r.RegexTokenRu : r.RegexToken;
            if (string.IsNullOrWhiteSpace(tok)) continue;
            if (seen.Add(tok))
                tokens.Add(tok);
        }

        var parts = new List<string>();
        if (tokens.Count > 0)
        {
            var sb = new StringBuilder("!\"");
            bool first = true;
            foreach (var t in tokens)
            {
                var add = (first ? "" : "|") + t;
                if (sb.Length + add.Length + 45 > maxLen) break;
                sb.Append(add);
                first = false;
            }
            sb.Append('"');
            parts.Add(sb.ToString());
        }

        if (profile.MinItemQuantity >= 50 && profile.MinItemQuantity <= 140)
            parts.Add(BuildMinPercentRegex(useRuRegex ? "во пр" : "m q", profile.MinItemQuantity));

        if (profile.MinPackSize >= 20 && profile.MinPackSize <= 60)
            parts.Add(BuildMinPercentRegex(useRuRegex ? "р груп" : "iz", profile.MinPackSize));

        var full = string.Join(" ", parts);
        return full.Length > maxLen ? full[..maxLen] : full;
    }

    private static string BuildMinPercentRegex(string keyPrefix, int minVal)
    {
        int tens = (minVal / 10) * 10;
        if (tens >= 100)
        {
            int d = (tens - 100) / 10;
            return $"\"{keyPrefix}.*1[{d}-9]\\d%\"";
        }
        int startDigit = tens / 10;
        return $"\"{keyPrefix}.*([{startDigit}-9]\\d|1\\d\\d)%\"";
    }
}
