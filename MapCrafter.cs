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
    public ModRiskLevel Risk { get; init; } = ModRiskLevel.High;
    public string[] ItemTextMatchers { get; init; } = Array.Empty<string>();
    public string[] StatKeyMatchers { get; init; } = Array.Empty<string>();
    public string RegexToken { get; init; } = "";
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
    private static readonly Regex QuantRegex = new(@"Item Quantity:\s*\+?(\d+)%", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PackRegex = new(@"Monster Pack Size:\s*\+?(\d+)%", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static readonly MapSafetyRule[] Rules =
    {
        new() { Id = "ele_reflect", Name = "Elemental Reflect", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "reflect", "elemental damage" }, StatKeyMatchers = new[] { "elemental_reflect" }, RegexToken = "tal d" },
        new() { Id = "phys_reflect", Name = "Physical Reflect", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "reflect", "physical damage" }, StatKeyMatchers = new[] { "physical_reflect" }, RegexToken = "f phys" },
        new() { Id = "no_regen", Name = "Cannot Regenerate Life/ES/Mana", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "cannot regenerate" }, StatKeyMatchers = new[] { "no_life_or_mana_regen", "cannot_regenerate" }, RegexToken = "not reg" },
        new() { Id = "cannot_leech", Name = "Cannot Leech", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "cannot leech" }, StatKeyMatchers = new[] { "cannot_leech" }, RegexToken = "cannot lee" },
        new() { Id = "minus_max_res", Name = "-Max Elemental Resistances", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "maximum resistances" }, StatKeyMatchers = new[] { "maximum_all_elemental_resistances" }, RegexToken = "-\\d+% max" },
        new() { Id = "less_block", Name = "Reduced Block Chance", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "reduced chance to block" }, StatKeyMatchers = new[] { "reduced_block_chance" }, RegexToken = "block" },
        new() { Id = "ele_pen", Name = "Monsters Penetrate Ele Res", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "penetrate", "elemental resistances" }, StatKeyMatchers = new[] { "additional_elemental_resistance_penetration" }, RegexToken = "penetr" },
        new() { Id = "less_recovery", Name = "Less Recovery Rate (Life/ES)", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "less recovery rate" }, StatKeyMatchers = new[] { "reduced_recovery_rate" }, RegexToken = "less rec" },
        new() { Id = "crit", Name = "Monster Crit Chance & Multi", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "critical strike multiplier" }, StatKeyMatchers = new[] { "critical_strike_multiplier", "critical_strike_chance" }, RegexToken = "crit" },
        new() { Id = "steal_charges", Name = "Monsters Steal Charges on Hit", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "steal power, frenzy and endurance" }, StatKeyMatchers = new[] { "steal_charges" }, RegexToken = "steal" },
        new() { Id = "overwhelm_phys", Name = "Overwhelm Physical DR", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "overwhelm", "physical damage reduction" }, StatKeyMatchers = new[] { "overwhelm_physical" }, RegexToken = "overwh" },
        new() { Id = "extra_chaos", Name = "Extra Chaos Damage", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra chaos damage" }, StatKeyMatchers = new[] { "extra_chaos_damage" }, RegexToken = "extra ch" },
        new() { Id = "extra_fire", Name = "Extra Fire Damage", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra physical damage as fire" }, StatKeyMatchers = new[] { "extra_fire_damage" }, RegexToken = "as fire" },
        new() { Id = "extra_cold", Name = "Extra Cold Damage", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra physical damage as cold" }, StatKeyMatchers = new[] { "extra_cold_damage" }, RegexToken = "as cold" },
        new() { Id = "extra_light", Name = "Extra Lightning Damage", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra physical damage as lightning" }, StatKeyMatchers = new[] { "extra_lightning_damage" }, RegexToken = "as light" },
        new() { Id = "less_aura", Name = "Reduced Effect of Non-Curse Auras", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "reduced effect of non-curse auras" }, StatKeyMatchers = new[] { "reduced_aura_effect" }, RegexToken = "non-curse" },
        new() { Id = "less_armour", Name = "Reduced Armour", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "less armour" }, StatKeyMatchers = new[] { "reduced_armour" }, RegexToken = "less arm" },
        new() { Id = "ele_weakness", Name = "Curse: Elemental Weakness", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "elemental weakness" }, StatKeyMatchers = new[] { "curse_with_elemental_weakness" }, RegexToken = "weakn" },
        new() { Id = "vulnerability", Name = "Curse: Vulnerability", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "vulnerability" }, StatKeyMatchers = new[] { "curse_with_vulnerability" }, RegexToken = "vulner" },
        new() { Id = "monster_dmg", Name = "Increased Monster Damage", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "increased monster damage" }, StatKeyMatchers = new[] { "monster_damage" }, RegexToken = "ster dam" },
        new() { Id = "turbo", Name = "Turbo Speed (Atk/Cast/Move)", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "increased monster movement speed" }, StatKeyMatchers = new[] { "monster_speed", "monster_attack_speed", "monster_cast_speed" }, RegexToken = "er mov" },
        new() { Id = "projectiles", Name = "Additional Projectiles", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "additional projectiles" }, StatKeyMatchers = new[] { "additional_projectiles" }, RegexToken = "projectil" },
        new() { Id = "poison_on_hit", Name = "Monsters Poison on Hit", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "poison on hit" }, StatKeyMatchers = new[] { "poison_on_hit" }, RegexToken = "poison on" },
        new() { Id = "shocked_ground", Name = "Shocked Ground", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "shocked ground" }, StatKeyMatchers = new[] { "shocked_ground" }, RegexToken = "shocked g" },
        new() { Id = "desecrated_ground", Name = "Desecrated Ground (Chaos)", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "desecrated ground" }, StatKeyMatchers = new[] { "desecrated_ground" }, RegexToken = "desecrat" },
        new() { Id = "less_flask", Name = "Reduced Flask Charges Gained", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "reduced flask charges" }, StatKeyMatchers = new[] { "reduced_flask_charges" }, RegexToken = "flask ch" },
        new() { Id = "wither", Name = "Monsters Inflict Wither", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "withered on hit" }, StatKeyMatchers = new[] { "wither" }, RegexToken = "wither" },
        new() { Id = "enfeeble", Name = "Curse: Enfeeble", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "enfeeble" }, StatKeyMatchers = new[] { "curse_with_enfeeble" }, RegexToken = "enfeeb" },
        new() { Id = "temp_chains", Name = "Curse: Temporal Chains", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "temporal chains" }, StatKeyMatchers = new[] { "curse_with_temporal_chains" }, RegexToken = "temporal" },
        new() { Id = "monster_aoe", Name = "Increased Monster AoE", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "increased area of effect" }, StatKeyMatchers = new[] { "area_of_effect" }, RegexToken = "area of" },
        new() { Id = "bleed_on_hit", Name = "Monsters Bleed on Hit", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "bleeding on hit" }, StatKeyMatchers = new[] { "bleed_on_hit" }, RegexToken = "bleed on" },
        new() { Id = "impale", Name = "Monsters Impale on Hit", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "impale" }, StatKeyMatchers = new[] { "impale" }, RegexToken = "impale" },
        new() { Id = "burning_ground", Name = "Burning Ground", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "burning ground" }, StatKeyMatchers = new[] { "burning_ground" }, RegexToken = "burning g" },
        new() { Id = "chilled_ground", Name = "Chilled Ground", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "chilled ground" }, StatKeyMatchers = new[] { "chilled_ground" }, RegexToken = "chilled g" },
        new() { Id = "less_suppress", Name = "Reduced Spell Suppression", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "suppress spell damage" }, StatKeyMatchers = new[] { "reduced_chance_to_suppress" }, RegexToken = "suppres" },
        new() { Id = "exposure", Name = "Monsters Inflict Exposure", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "exposure" }, StatKeyMatchers = new[] { "exposure" }, RegexToken = "expos" },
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
        return $" (died {m.Deaths}x)";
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
                res.NextOrbHint = res.IsCorrupted ? "UNID CORRUPTED (CAREFUL!)" : "WISDOM SCROLL";
                res.ShortBadge = "ID";
                res.WarningReasons.Add("Unidentified map (mods hidden!)");
                return res;
            }

            // White (Normal) map -> Needs Chisel / Alchemy
            if (res.Rarity == ItemRarity.Normal)
            {
                res.Verdict = MapCraftVerdict.NeedsPrep;
                if (res.IsCorrupted)
                {
                    res.NextOrbHint = "WHITE CORRUPTED";
                    res.ShortBadge = "W";
                }
                else if (profile.Require20Quality && res.Quality < 20)
                {
                    res.NextOrbHint = $"CHISEL ({res.Quality}% -> 20%) then ALCH";
                    res.ShortBadge = "CH";
                }
                else
                {
                    res.NextOrbHint = "ALCHEMY ORB";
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
                    if (!rule.ItemTextMatchers.All(tok => low.Contains(tok))) continue;

                    matchedRules.Add(rule.Id);
                    var mortality = EvaluateRuleMortality(rule, profile, mapModDeathCounts, minDeathsForAutoBan);
                    bool isManuallyBanned = profile.BannedRuleIds.Contains(rule.Id);
                    bool isAutoBanned = mortality.IsAutoBanned;

                    if (rule.Risk >= ModRiskLevel.High)
                        res.HighRiskModCount++;

                    if (isManuallyBanned || isAutoBanned)
                    {
                        var tag = FormatMortalityTag(mortality);
                        var autoTag = (!isManuallyBanned && isAutoBanned) ? " [AUTO]" : "";
                        res.BannedReasons.Add($"{rule.Name}{tag}{autoTag}");
                    }
                    else if (mortality.Deaths > 0 || rule.Risk >= ModRiskLevel.High)
                    {
                        var tag = FormatMortalityTag(mortality);
                        res.WarningReasons.Add($"{rule.Name}{tag}");
                    }
                }
            }

            // Evaluate final verdict & Next Orb Hint
            if (res.BannedReasons.Count > 0 || (profile.MaxHighRiskCombo > 0 && res.HighRiskModCount > profile.MaxHighRiskCombo))
            {
                if (res.BannedReasons.Count == 0)
                    res.BannedReasons.Add($"Combo risk: {res.HighRiskModCount} high-risk mods (limit: {profile.MaxHighRiskCombo})");

                if (res.IsCorrupted)
                {
                    res.Verdict = MapCraftVerdict.BrickedCorrupted;
                    res.NextOrbHint = "BRICKED (CORRUPTED - SKIP / VENDOR)";
                    res.ShortBadge = "XX";
                }
                else
                {
                    res.Verdict = MapCraftVerdict.DangerReroll;
                    res.NextOrbHint = res.Rarity == ItemRarity.Magic ? "SCOUR + ALCH" : "CHAOS ORB (or SCOUR+ALCH)";
                    res.ShortBadge = "X";
                }
                return res;
            }

            // Magic map without banned mods -> upgrade to Rare
            if (res.Rarity == ItemRarity.Magic && !res.IsCorrupted)
            {
                res.Verdict = MapCraftVerdict.NeedsPrep;
                res.NextOrbHint = "REGAL or SCOUR + ALCH";
                res.ShortBadge = "M";
                return res;
            }

            bool lowQ = profile.MinItemQuantity > 0 && res.Quantity > 0 && res.Quantity < profile.MinItemQuantity;
            bool lowP = profile.MinPackSize > 0 && res.PackSize > 0 && res.PackSize < profile.MinPackSize;
            if (lowQ || lowP)
            {
                res.Verdict = MapCraftVerdict.LowQuantOrPack;
                if (lowQ) res.WarningReasons.Add($"Low Quantity: {res.Quantity}% < {profile.MinItemQuantity}%");
                if (lowP) res.WarningReasons.Add($"Low Pack Size: {res.PackSize}% < {profile.MinPackSize}%");
                res.NextOrbHint = res.IsCorrupted ? "RUN (CORRUPTED, LOW Q/P)" : "CHAOS (for higher Quant/Pack)";
                res.ShortBadge = lowQ ? "Q" : "P";
                return res;
            }

            if (res.WarningReasons.Count > 0)
            {
                res.Verdict = MapCraftVerdict.Caution;
                res.NextOrbHint = (!res.IsCorrupted && profile.SuggestVaalOnSafe) ? "SAFE-ISH -> VAAL or RUN" : "RUN WITH CARE";
                res.ShortBadge = "!";
                return res;
            }

            bool isJuicy = (profile.JuicyMinQuantity > 0 && res.Quantity >= profile.JuicyMinQuantity) ||
                           (profile.JuicyMinPackSize > 0 && res.PackSize >= profile.JuicyMinPackSize);
            if (isJuicy)
            {
                res.Verdict = MapCraftVerdict.Juicy;
                res.NextOrbHint = (!res.IsCorrupted && profile.SuggestVaalOnSafe) ? "JUICY! VAAL or RUN WITH SCARABS" : "JUICY! SAVE FOR SCARABS";
                res.ShortBadge = "BIG";
            }
            else
            {
                res.Verdict = MapCraftVerdict.Safe;
                res.NextOrbHint = (!res.IsCorrupted && profile.SuggestVaalOnSafe) ? "SAFE -> VAAL ORB" : "READY TO RUN";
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

        foreach (var r in Rules)
        {
            bool isBanned = profile.BannedRuleIds.Contains(r.Id);
            if (!isBanned && mapModDeathCounts != null)
                isBanned = EvaluateRuleMortality(r, profile, mapModDeathCounts, minDeathsForAutoBan).IsAutoBanned;
            if (!isBanned) continue;
            if (string.IsNullOrWhiteSpace(r.RegexToken)) continue;
            if (seen.Add(r.RegexToken))
                tokens.Add(r.RegexToken);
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
            parts.Add(BuildMinPercentRegex("m q", profile.MinItemQuantity));

        if (profile.MinPackSize >= 20 && profile.MinPackSize <= 60)
            parts.Add(BuildMinPercentRegex("iz", profile.MinPackSize));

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
