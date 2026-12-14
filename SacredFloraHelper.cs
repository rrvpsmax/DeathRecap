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
    public List<SacredFloraModRule> Jackpots { get; } = new();
    public List<SacredFloraModRule> Goods { get; } = new();
    public string Signature { get; set; } = "";
}

/// <summary>
/// PoE 3.30 (Covens) Sacred Flora (Harvest Wild/Vivid/Primal Roots) mod evaluator.
/// Matches both official Russian & English label text (from PoEDB Wild_Roots) and internal mod IDs.
/// </summary>
public static class SacredFloraHelper
{
    public static readonly SacredFloraModRule[] Rules =
    {
        // === DEFAULT JACKPOT MODS (7) ===
        new()
        {
            Id = "duplicated",
            NameEn = "Items dropped by Sacred Fauna are Duplicated",
            NameRu = "Выпадающие предметы дублируются (x2 всё)",
            ShortEn = "Duplicated Loot x2",
            ShortRu = "Дубликат x2",
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "are duplicated" },
            MatchersRu = new[] { "предметы дублируются", "дублируются" },
            InternalTokens = new[] { "duplicate" }
        },
        new()
        {
            Id = "wisps_fauna",
            NameEn = "Sacred Fauna affected by (2000-4000) additional Wildwood Wisps",
            NameRu = "На фауну действует +2000–4000 огоньков Диколесья",
            ShortEn = "2-4k Wisps",
            ShortRu = "Огоньки 2-4k",
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "additional wildwood wisps" },
            MatchersRu = new[] { "действует дополнительно", "огоньков диколесья" },
            InternalTokens = new[] { "additionalwisp", "fauna_wisp", "wildwoodwisp" }
        },
        new()
        {
            Id = "lifeforce_qty",
            NameEn = "Sacred Fauna drop (50-100)% increased Quantity of Lifeforce",
            NameRu = "+50–100% количества жизненной силы",
            ShortEn = "+Lifeforce Qty",
            ShortRu = "+Жизн. сила",
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "quantity of lifeforce" },
            MatchersRu = new[] { "количество жизненной силы" },
            InternalTokens = new[] { "lifeforcequantity", "lifeforce_quantity" }
        },
        new()
        {
            Id = "extra_t3",
            NameEn = "Spawns (2-4) additional Rare Tier 3 Sacred Fauna",
            NameRu = "+2–4 редкой Священной фауны 3 уровня",
            ShortEn = "+Rare T3 Fauna",
            ShortRu = "+Редкие T3",
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "additional rare tier 3" },
            MatchersRu = new[] { "редкой священной фауны 3 уровня" },
            InternalTokens = new[] { "tier3", "additionalrare" }
        },
        new()
        {
            Id = "t3_threads",
            NameEn = "Tier 3 Sacred Fauna drop (1-2) additional Threads",
            NameRu = "С 3 уровня падают доп. Нити (1–2)",
            ShortEn = "T3 Threads",
            ShortRu = "T3 Нити",
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "additional threads" },
            MatchersRu = new[] { "дополнительных нитей" },
            InternalTokens = new[] { "thread" }
        },
        new()
        {
            Id = "t3_currency",
            NameEn = "Tier 3 Sacred Fauna drop (2-3) additional Currency Items",
            NameRu = "С 3 уровня падает доп. Валюта (2–3)",
            ShortEn = "T3 Currency",
            ShortRu = "T3 Валюта",
            DefaultJackpot = true,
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
            DefaultJackpot = true,
            IsGoodMod = true,
            MatchersEn = new[] { "additional unique" },
            MatchersRu = new[] { "дополнительных уникальных" },
            InternalTokens = new[] { "unique" }
        },

        // === OPTIONAL / GOOD MODS (off by default as jackpot, toggleable in UI) ===
        new()
        {
            Id = "t3_decks",
            NameEn = "Tier 3 Sacred Fauna drop (1-2) additional Stacked Decks",
            NameRu = "С 3 уровня падают доп. Колоды карт (1–2)",
            ShortEn = "T3 Decks",
            ShortRu = "T3 Колоды",
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "additional stacked decks" },
            MatchersRu = new[] { "дополнительных колод карт" },
            InternalTokens = new[] { "stackeddeck", "divination" }
        },
        new()
        {
            Id = "pack_size",
            NameEn = "Sacred Fauna have (20-40)% increased Pack Size",
            NameRu = "+20–40% размер группы Священной фауны",
            ShortEn = "+Pack Size",
            ShortRu = "+Размер группы",
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "increased pack size" },
            MatchersRu = new[] { "размера группы священной фауны" },
            InternalTokens = new[] { "packsize" }
        },
        new()
        {
            Id = "more_fauna",
            NameEn = "(20-40)% increased Sacred Fauna spawned",
            NameRu = "+20–40% количества порождаемой фауны",
            ShortEn = "+Fauna Count",
            ShortRu = "+Кол-во фауны",
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "increased sacred fauna spawned" },
            MatchersRu = new[] { "количества порождаемой священной фауны" },
            InternalTokens = new[] { "faunaspawned", "monstercount" }
        },
        new()
        {
            Id = "chance_rare",
            NameEn = "Sacred Fauna have (50-100)% increased chance to be Rare",
            NameRu = "+50–100% шанс фауны оказаться редкой",
            ShortEn = "+Rare Chance",
            ShortRu = "+Шанс редкой",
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
            DefaultJackpot = false,
            IsGoodMod = true,
            MatchersEn = new[] { "increased item rarity" },
            MatchersRu = new[] { "увеличение редкости выпадающих" },
            InternalTokens = new[] { "itemrarity" }
        },
        new()
        {
            Id = "all_three_colors",
            NameEn = "Vivid, Wild and Primal Sacred Fauna can spawn",
            NameRu = "Появляются все 3 цвета фауны (буйная, дикая, первобытная)",
            ShortEn = "All 3 Colors",
            ShortRu = "Все 3 цвета",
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
        bool isBoss)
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

        var lowText = (labelText ?? "").ToLowerInvariant();
        var normMods = (internalMods ?? Enumerable.Empty<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(MapModCatalog.NormalizeStatKey)
            .ToList();

        foreach (var rule in Rules)
        {
            bool matched = false;

            // Special compound check for Russian wisps on fauna to avoid colliding with wisp release
            if (rule.Id == "wisps_fauna")
            {
                if (lowText.Contains("additional wildwood wisps") ||
                    (lowText.Contains("действует дополнительно") && lowText.Contains("огоньков")))
                    matched = true;
            }
            else
            {
                if (rule.MatchersEn.Any(m => lowText.Contains(m)) ||
                    rule.MatchersRu.Any(m => lowText.Contains(m)))
                    matched = true;
            }

            if (!matched && normMods.Count > 0 && rule.InternalTokens.Length > 0)
            {
                foreach (var mod in normMods)
                {
                    if (rule.InternalTokens.Any(tok => mod.Contains(MapModCatalog.NormalizeStatKey(tok))))
                    {
                        matched = true;
                        break;
                    }
                }
            }

            if (!matched) continue;

            if (targets.Contains(rule.Id))
                res.Jackpots.Add(rule);
            else if (rule.IsGoodMod)
                res.Goods.Add(rule);
        }

        if (res.Jackpots.Count > 0)
            res.Verdict = SacredFloraVerdict.Jackpot;
        else if (isNormalRarity && res.Goods.Count == 0)
            res.Verdict = SacredFloraVerdict.Normal;
        else if (res.Goods.Count > 0)
            res.Verdict = SacredFloraVerdict.Good;
        else
            res.Verdict = SacredFloraVerdict.Reroll;

        res.Signature = $"{res.Verdict}:{string.Join(",", res.Jackpots.Select(x => x.Id))}:{string.Join(",", res.Goods.Select(x => x.Id))}";
        return res;
    }
}
