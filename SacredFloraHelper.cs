using System;
using System.Collections.Generic;
using System.Linq;

namespace DeathRecap;

public enum SacredFloraVerdict
{
    Normal,
    Reroll,
    Good,
    Jackpot,
    BossSpecimen
}

public sealed class SacredFloraModRule
{
    public string Id { get; init; } = "";
    public string NameEn { get; init; } = "";
    public string NameRu { get; init; } = "";
    public string ShortEn { get; init; } = "";
    public string ShortRu { get; init; } = "";
    /// <summary>1..6 = Harvest 3.30 top combo partner rank with Rare T3 Fauna (1 = best, 0 = not in top-6 table).</summary>
    public int ComboRank { get; init; }
    public bool DefaultJackpot { get; init; }
    public bool IsGoodMod { get; init; }
    public string[] MatchersEn { get; init; } = Array.Empty<string>();
    public string[] MatchersRu { get; init; } = Array.Empty<string>();
    public string[] InternalTokens { get; init; } = Array.Empty<string>();

    public string DisplayName => Loc.IsRu && !string.IsNullOrEmpty(NameRu) ? NameRu : NameEn;
    public string DisplayShort => Loc.IsRu && !string.IsNullOrEmpty(ShortRu) ? ShortRu : ShortEn;
}

public sealed class SacredFloraEval
{
    public SacredFloraVerdict Verdict { get; set; } = SacredFloraVerdict.Reroll;
    /// <summary>1..6 when a top-6 T3 combo hit (1 = best), 0 otherwise.</summary>
    public int BestComboRank { get; set; }
    public bool HasExtraT3 { get; set; }
    public List<SacredFloraModRule> Jackpots { get; } = new();
    public List<SacredFloraModRule> Goods { get; } = new();
    public string Signature { get; set; } = "";
}

/// <summary>
/// PoE 3.30 (Covens) Sacred Flora (Harvest Wild/Vivid/Primal Roots) mod evaluator.
/// Ranked around Harvest 3.30 profitable combinations (Rare T3 Sacred Fauna + top synergy mod #1..#6).
/// </summary>
public static class SacredFloraHelper
{
    public const string ExtraT3Id = "extra_t3";
    public const int CurrentProfileVersion = 2;

    public static readonly SacredFloraModRule[] Rules =
    {
        // === CORE ANCHOR FOR ALL TOP-6 COMBOS ===
        new()
        {
            Id = ExtraT3Id,
            NameEn = "[CORE] Spawns (2-4) additional Rare Tier 3 Sacred Fauna",
            NameRu = "[БАЗА] Доп. редкие монстры T3 (+2–4 редкой фауны 3 ур.)",
            ShortEn = "+Rare T3",
            ShortRu = "+Редкие T3",
            ComboRank = 0,
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "additional rare tier 3" },
            MatchersRu = new[] { "редкой священной фауны 3" },
            InternalTokens = new[] { "tier3", "additionalrare" }
        },

        // === TOP-6 SYNERGY PARTNERS WITH RARE T3 (ORDERED BEST -> GOOD) ===
        new()
        {
            Id = "lifeforce_qty",
            NameEn = "#1 [TOP] +Increased Quantity of Lifeforce (50-100%)",
            NameRu = "#1 [ТОП] +Количество жизненной силы (50–100%)",
            ShortEn = "+Lifeforce Qty",
            ShortRu = "+Жизн. сила",
            ComboRank = 1,
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "quantity of lifeforce" },
            MatchersRu = new[] { "жизненной силы" },
            InternalTokens = new[] { "lifeforcequantity", "lifeforce_quantity" }
        },
        new()
        {
            Id = "pack_size",
            NameEn = "#2 +Increased Pack Size (20-40%)",
            NameRu = "#2 +Размер групп монстров / фауны (20–40%)",
            ShortEn = "+Pack Size",
            ShortRu = "+Размер групп",
            ComboRank = 2,
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "pack size" },
            MatchersRu = new[] { "размер", "групп" },
            InternalTokens = new[] { "packsize" }
        },
        new()
        {
            Id = "more_fauna",
            NameEn = "#3 +Increased Sacred Fauna spawned (20-40%)",
            NameRu = "#3 +Количество священной фауны (20–40%)",
            ShortEn = "+Fauna Count",
            ShortRu = "+Кол-во фауны",
            ComboRank = 3,
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "sacred fauna spawned" },
            MatchersRu = new[] { "порождаемой священной фауны" },
            InternalTokens = new[] { "faunaspawned", "monstercount" }
        },
        new()
        {
            Id = "t3_decks",
            NameEn = "#4 +Additional Stacked Decks from Tier 3 (1-2)",
            NameRu = "#4 +Дополнительные колоды карт с T3 (1–2)",
            ShortEn = "+Stacked Decks",
            ShortRu = "+Колоды",
            ComboRank = 4,
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "stacked deck" },
            MatchersRu = new[] { "колод карт" },
            InternalTokens = new[] { "stackeddeck", "divination" }
        },
        new()
        {
            Id = "t3_threads",
            NameEn = "#5 +Additional Threads from Tier 3 (1-2)",
            NameRu = "#5 +Дополнительные нити с T3 (1–2)",
            ShortEn = "+Threads",
            ShortRu = "+Нити",
            ComboRank = 5,
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "additional thread" },
            MatchersRu = new[] { "дополнительных нит" },
            InternalTokens = new[] { "thread" }
        },
        new()
        {
            Id = "duplicated",
            NameEn = "#6 +Items dropped by Sacred Fauna are Duplicated",
            NameRu = "#6 +Дублирование выпадающих предметов (x2)",
            ShortEn = "Duplicated x2",
            ShortRu = "Дубликат x2",
            ComboRank = 6,
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "are duplicated" },
            MatchersRu = new[] { "дублируются" },
            InternalTokens = new[] { "duplicate" }
        },

        // === OPTIONAL EXTRA MODS (off by default as jackpot partner, toggleable in UI) ===
        new()
        {
            Id = "wisps_fauna",
            NameEn = "Sacred Fauna affected by (2000-4000) additional Wildwood Wisps",
            NameRu = "На фауну действует +2000–4000 огоньков Диколесья",
            ShortEn = "2-4k Wisps",
            ShortRu = "Огоньки 2-4k",
            ComboRank = 0,
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "additional wildwood wisps" },
            MatchersRu = new[] { "действует дополнительно", "огоньков" },
            InternalTokens = new[] { "additionalwisp", "fauna_wisp", "wildwoodwisp" }
        },
        new()
        {
            Id = "t3_currency",
            NameEn = "Tier 3 Sacred Fauna drop (2-3) additional Currency Items",
            NameRu = "С 3 уровня падает доп. Валюта (2–3)",
            ShortEn = "T3 Currency",
            ShortRu = "T3 Валюта",
            ComboRank = 0,
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "additional currency" },
            MatchersRu = new[] { "дополнительной валюты" },
            InternalTokens = new[] { "currency" }
        },
        new()
        {
            Id = "t3_uniques",
            NameEn = "Tier 3 Sacred Fauna drop 1 additional Unique Item",
            NameRu = "С 3 уровня падает доп. Уник (1)",
            ShortEn = "T3 Unique",
            ShortRu = "T3 Уник",
            ComboRank = 0,
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "additional unique" },
            MatchersRu = new[] { "дополнительных уникальных" },
            InternalTokens = new[] { "unique" }
        },
        new()
        {
            Id = "chance_rare",
            NameEn = "Sacred Fauna have (50-100)% increased chance to be Rare",
            NameRu = "+50–100% шанс фауны оказаться редкой",
            ShortEn = "+Rare Chance",
            ShortRu = "+Шанс редкой",
            ComboRank = 0,
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "chance to be rare" },
            MatchersRu = new[] { "оказаться редкой" },
            InternalTokens = new[] { "rarechance" }
        },
        new()
        {
            Id = "wisps_release",
            NameEn = "(25-50)% increased Wildwood Wisps released on completion",
            NameRu = "+25–50% огоньков при завершении события",
            ShortEn = "+Wisps Released",
            ShortRu = "+Огоньки на карту",
            ComboRank = 0,
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "wisps released on encounter" },
            MatchersRu = new[] { "выпускаемых при завершении" },
            InternalTokens = new[] { "wisprelease" }
        },
        new()
        {
            Id = "wisps_area",
            NameEn = "(40-80)% increased Monsters in Area affected by Wisps",
            NameRu = "+40–80% монстров в области под огоньками",
            ShortEn = "+Wisp Spread",
            ShortRu = "+Охват огоньков",
            ComboRank = 0,
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "monsters in area affected by wildwood" },
            MatchersRu = new[] { "монстров в области, оказывающихся под влиянием" },
            InternalTokens = new[] { "wispspread", "monstersaffected" }
        },
        new()
        {
            Id = "fully_linked",
            NameEn = "Items dropped by Sacred Fauna are fully linked (6L)",
            NameRu = "Выпадают предметы со всеми соединёнными гнёздами (6L)",
            ShortEn = "Fully Linked",
            ShortRu = "Все линки (6L)",
            ComboRank = 0,
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "are fully linked" },
            MatchersRu = new[] { "всеми соединёнными гнёздами" },
            InternalTokens = new[] { "fullylinked" }
        },
        new()
        {
            Id = "item_rarity",
            NameEn = "Sacred Fauna have (50-100)% increased Item Rarity",
            NameRu = "+50–100% редкость предметов с фауны",
            ShortEn = "+Item Rarity",
            ShortRu = "+Редкость",
            ComboRank = 0,
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "increased item rarity" },
            MatchersRu = new[] { "редкости выпадающих" },
            InternalTokens = new[] { "itemrarity" }
        },
        new()
        {
            Id = "all_three_colors",
            NameEn = "Vivid, Wild and Primal Sacred Fauna can spawn",
            NameRu = "Появляются все 3 цвета фауны (буйная, дикая, первобытная)",
            ShortEn = "All 3 Colors",
            ShortRu = "Все 3 цвета",
            ComboRank = 0,
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "vivid, wild and primal" },
            MatchersRu = new[] { "буйная, дикая и первобытная" },
            InternalTokens = new[] { "allcolour", "allcolor" }
        }
    };

    public static HashSet<string> GetDefaultJackpotIds()
    {
        return new HashSet<string>(
            Rules.Where(r => r.DefaultJackpot).Select(r => r.Id),
            StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsSacredFloraLabel(string metadata, string labelText)
    {
        var meta = metadata ?? "";
        if (meta.Contains("SacredFlora", StringComparison.OrdinalIgnoreCase) ||
            meta.Contains("HarvestTree", StringComparison.OrdinalIgnoreCase) ||
            meta.Contains("WildRoots", StringComparison.OrdinalIgnoreCase) ||
            meta.Contains("VividRoots", StringComparison.OrdinalIgnoreCase) ||
            meta.Contains("PrimalRoots", StringComparison.OrdinalIgnoreCase) ||
            meta.Contains("SacredSpecimen", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.IsNullOrWhiteSpace(labelText)) return false;
        var low = labelText.ToLowerInvariant();
        return low.Contains("дикие корни") ||
               low.Contains("буйные корни") ||
               low.Contains("первобытные корни") ||
               low.Contains("охраняется священной фауной") ||
               low.Contains("священной фауны") ||
               low.Contains("wild roots") ||
               low.Contains("vivid roots") ||
               low.Contains("primal roots") ||
               low.Contains("guarded by sacred fauna") ||
               low.Contains("sacred specimen") ||
               low.Contains("священный образец");
    }

    public static bool IsBossSpecimen(string metadata, string labelText)
    {
        var meta = metadata ?? "";
        if (meta.Contains("Specimen", StringComparison.OrdinalIgnoreCase) ||
            meta.Contains("HarvestBoss", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.IsNullOrWhiteSpace(labelText)) return false;
        var low = labelText.ToLowerInvariant();
        return low.Contains("sacred specimen") ||
               low.Contains("wild specimen") ||
               low.Contains("vivid specimen") ||
               low.Contains("primal specimen") ||
               low.Contains("священный образец") ||
               low.Contains("дикий образец") ||
               low.Contains("буйный образец") ||
               low.Contains("первобытный образец");
    }

    public static SacredFloraEval Evaluate(
        string labelText,
        IEnumerable<string> internalMods,
        HashSet<string> targetJackpotIds,
        bool isNormalRarity,
        bool isBoss,
        bool requireT3Combo = true)
    {
        var res = new SacredFloraEval();
        if (isBoss)
        {
            res.Verdict = SacredFloraVerdict.BossSpecimen;
            res.Signature = "BOSS";
            return res;
        }

        var targets = (targetJackpotIds != null && targetJackpotIds.Count > 0)
            ? targetJackpotIds
            : GetDefaultJackpotIds();

        var lowLines = (labelText ?? "")
            .ToLowerInvariant()
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var matchedAll = new List<SacredFloraModRule>();

        foreach (var rule in Rules)
        {
            if (lowLines.Any(line => MatchesRuleLine(rule, line)))
                matchedAll.Add(rule);
        }

        var extraT3Rule = matchedAll.FirstOrDefault(r => r.Id == ExtraT3Id);
        res.HasExtraT3 = extraT3Rule != null;

        if (requireT3Combo)
        {
            // GOLD Jackpot ONLY when Rare T3 Fauna is paired with at least one selected synergy partner (#1..#6 or custom checked)
            var partners = matchedAll
                .Where(r => r.Id != ExtraT3Id && targets.Contains(r.Id))
                .OrderBy(r => r.ComboRank > 0 ? r.ComboRank : 99)
                .ToList();

            if (res.HasExtraT3 && partners.Count > 0)
            {
                res.Jackpots.Add(extraT3Rule);
                res.Jackpots.AddRange(partners);
                var ranked = partners.FirstOrDefault(p => p.ComboRank > 0);
                res.BestComboRank = ranked?.ComboRank ?? 0;

                foreach (var r in matchedAll)
                {
                    if (!res.Jackpots.Contains(r) && r.IsGoodMod)
                        res.Goods.Add(r);
                }
                res.Verdict = SacredFloraVerdict.Jackpot;
            }
            else
            {
                // Single mod without T3 combo -> NEVER gold (e.g. solo +Lifeforce only drops ~500 lifeforce!)
                foreach (var r in matchedAll.OrderBy(x => x.Id == ExtraT3Id ? 0 : (x.ComboRank > 0 ? x.ComboRank : 99)))
                {
                    if (r.IsGoodMod)
                        res.Goods.Add(r);
                }

                if (isNormalRarity && res.Goods.Count == 0)
                    res.Verdict = SacredFloraVerdict.Normal;
                else if (res.Goods.Count > 0)
                    res.Verdict = SacredFloraVerdict.Good;
                else
                    res.Verdict = SacredFloraVerdict.Reroll;
            }
        }
        else
        {
            // Legacy single-mod mode (opt-out of combo requirement)
            foreach (var r in matchedAll)
            {
                if (targets.Contains(r.Id))
                    res.Jackpots.Add(r);
                else if (r.IsGoodMod)
                    res.Goods.Add(r);
            }

            if (res.Jackpots.Count > 0)
            {
                var ranked = res.Jackpots.Where(p => p.ComboRank > 0).OrderBy(p => p.ComboRank).FirstOrDefault();
                res.BestComboRank = (res.HasExtraT3 && ranked != null) ? ranked.ComboRank : 0;
                res.Verdict = SacredFloraVerdict.Jackpot;
            }
            else if (isNormalRarity && res.Goods.Count == 0)
                res.Verdict = SacredFloraVerdict.Normal;
            else if (res.Goods.Count > 0)
                res.Verdict = SacredFloraVerdict.Good;
            else
                res.Verdict = SacredFloraVerdict.Reroll;
        }

        res.Signature = $"{res.Verdict}:R{res.BestComboRank}:{string.Join(",", res.Jackpots.Select(x => x.Id))}:{string.Join(",", res.Goods.Select(x => x.Id))}";
        return res;
    }

    private static bool MatchesRuleLine(SacredFloraModRule rule, string lowLine)
    {
        if (string.IsNullOrEmpty(lowLine)) return false;

        switch (rule.Id)
        {
            case ExtraT3Id:
                // Must be spawning additional Rare Tier 3 fauna, NOT "Tier 3 fauna drop ..."
                return lowLine.Contains("additional rare tier 3") ||
                       (lowLine.Contains("spawns") && lowLine.Contains("tier 3") && lowLine.Contains("rare")) ||
                       lowLine.Contains("редкой священной фауны 3") ||
                       lowLine.Contains("редких монстров 3") ||
                       (lowLine.Contains("появля") && lowLine.Contains("редк") && lowLine.Contains("3 уровн"));

            case "lifeforce_qty":
                return lowLine.Contains("quantity of lifeforce") ||
                       (lowLine.Contains("количеств") && lowLine.Contains("жизненной силы"));

            case "pack_size":
                return lowLine.Contains("pack size") ||
                       (lowLine.Contains("размер") && lowLine.Contains("групп"));

            case "more_fauna":
                return lowLine.Contains("sacred fauna spawned") ||
                       lowLine.Contains("порождаемой священной фауны") ||
                       (lowLine.Contains("количеств") && lowLine.Contains("священной фауны"));

            case "t3_decks":
                return lowLine.Contains("stacked deck") ||
                       lowLine.Contains("колод карт") ||
                       (lowLine.Contains("дополнительн") && lowLine.Contains("колод"));

            case "t3_threads":
                return lowLine.Contains("additional thread") ||
                       lowLine.Contains("дополнительных нит") ||
                       lowLine.Contains("дополнительные нит") ||
                       lowLine.Contains("дополнительную нит") ||
                       (lowLine.Contains("дополнительн") && (lowLine.Contains(" нитей") || lowLine.Contains(" нити") || lowLine.Contains(" нить")));

            case "duplicated":
                return lowLine.Contains("items dropped by sacred fauna are duplicated") ||
                       lowLine.Contains("предметы дублируются") ||
                       lowLine.Contains("дублируются");

            case "wisps_fauna":
                return (lowLine.Contains("affected by") && lowLine.Contains("additional wildwood wisps")) ||
                       (lowLine.Contains("действует дополнительно") && lowLine.Contains("огоньков"));

            default:
                return rule.MatchersEn.Any(m => lowLine.Contains(m)) ||
                       rule.MatchersRu.Any(m => lowLine.Contains(m));
        }
    }
}
