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

public enum JuiceStrategy
{
    BalancedQuantPack = 0,
    PackSizeFocus = 1,       // Expedition / Harvest
    T17MoreScarabs = 2,      // T17 Scarab farm
    T17MoreCurrency = 3,     // T17 Currency farm
    T17MoreMaps = 4,         // T17 Map drop farm
    CustomThresholds = 5
}

public class MapSafetyRule
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string NameRu { get; init; } = "";
    public ModRiskLevel Risk { get; init; } = ModRiskLevel.High;
    public bool IsT17 { get; init; } = false;
    public string[] ItemTextMatchers { get; init; } = Array.Empty<string>();
    public string[] ItemTextMatchersRu { get; init; } = Array.Empty<string>();
    public string[] RawModMatchers { get; init; } = Array.Empty<string>();
    public string[] StatKeyMatchers { get; init; } = Array.Empty<string>();
    public string RegexToken { get; init; } = "";
    public string RegexTokenRu { get; init; } = "";

    public string DisplayName => Loc.IsRu && !string.IsNullOrEmpty(NameRu) ? NameRu : Name;
}

public class CharacterMapProfile
{
    public string CharacterName { get; set; } = "Default";
    public HashSet<string> BannedRuleIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> BannedT17RuleIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int MaxHighRiskCombo { get; set; } = 2;
    public int MinItemQuantity { get; set; } = 0;
    public int MinPackSize { get; set; } = 0;
    public int JuicyMinQuantity { get; set; } = 100;
    public int JuicyMinPackSize { get; set; } = 30;
    public int JuicyMinMoreScarabs { get; set; } = 100;
    public int JuicyMinMoreCurrency { get; set; } = 100;
    public int JuicyMinMoreMaps { get; set; } = 100;
    public JuiceStrategy FarmStrategy { get; set; } = JuiceStrategy.BalancedQuantPack;
    public bool Require20Quality { get; set; } = true;
    public bool SuggestVaalOnSafe { get; set; } = false;
    public bool AutoBanFromDeaths { get; set; } = true;
    public int AutoBanMinDeathRatePct { get; set; } = 30;
    public Dictionary<string, int> ModMapRuns { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> SacredFloraJackpotIds { get; set; } = null;
    public bool SacredFloraRequireT3Combo { get; set; } = true;
    public int SacredFloraProfileVersion { get; set; } = 0;
}

public readonly struct RuleMortalityInfo
{
    public int Deaths { get; init; }
    public int Runs { get; init; }
    public float DeathRatePct { get; init; }
    public bool IsAutoBanned { get; init; }
}

public readonly struct RerollEstimate
{
    public float CleanChancePct { get; init; }
    public float JuicyChancePct { get; init; }
    public float AvgChaosClean { get; init; }
    public float AvgChaosJuicy { get; init; }
    public int BannedModCount { get; init; }
}

public class MapEvaluationResult
{
    public MapCraftVerdict Verdict { get; set; } = MapCraftVerdict.Safe;
    public string MapName { get; set; } = "";
    public bool IsT17Map { get; set; }
    public int MapTier { get; set; }
    public string NextOrbHint { get; set; } = "READY";
    public string ShortBadge { get; set; } = "OK";
    public int Quantity { get; set; }
    public int PackSize { get; set; }
    public int MoreScarabs { get; set; }
    public int MoreCurrency { get; set; }
    public int MoreMaps { get; set; }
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
    private static readonly Regex MoreScarabsRegex = new(@"(?:More Scarabs|Больше скарабеев|скарабеев):\s*\+?(\d+)%|(\d+)%\s+(?:more Scarabs|больше скарабеев)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MoreCurrencyRegex = new(@"(?:More Currency|Больше валюты|валюты):\s*\+?(\d+)%|(\d+)%\s+(?:more Currency|больше валюты)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MoreMapsRegex = new(@"(?:More Maps|Больше карт):\s*\+?(\d+)%|(\d+)%\s+(?:more Maps|больше карт)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] T17BaseNames =
    {
        "Abomination", "Citadel", "Fortress", "Sanctuary", "Ziggurat",
        "Мерзость", "Цитадель", "Крепость", "Святилище", "Зиккурат",
        "Nightmare"
    };

    public static readonly MapSafetyRule[] StandardRules =
    {
        new() { Id = "ele_reflect", Name = "Elemental Reflect", NameRu = "Отражение урона от стихий", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "reflect", "elemental damage" }, ItemTextMatchersRu = new[] { "отража", "урона от стихий" }, RawModMatchers = new[] { "elementalreflect" }, StatKeyMatchers = new[] { "elemental_reflect" }, RegexToken = "tal d", RegexTokenRu = "урона от стих" },
        new() { Id = "phys_reflect", Name = "Physical Reflect", NameRu = "Отражение физического урона", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "reflect", "physical damage" }, ItemTextMatchersRu = new[] { "отража", "физического урона" }, RawModMatchers = new[] { "physicalreflect" }, StatKeyMatchers = new[] { "physical_reflect" }, RegexToken = "f phys", RegexTokenRu = "физического у" },
        new() { Id = "no_regen", Name = "Cannot Regenerate Life/ES/Mana", NameRu = "Нельзя регенерировать ХП/ману/ЭЩ", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "cannot regenerate" }, ItemTextMatchersRu = new[] { "не могут регенерировать" }, RawModMatchers = new[] { "nolifeormanaregen", "cannotregenerate", "noregen" }, StatKeyMatchers = new[] { "no_life_or_mana_regen", "cannot_regenerate" }, RegexToken = "not reg", RegexTokenRu = "не могут рег" },
        new() { Id = "cannot_leech", Name = "Cannot Leech", NameRu = "Нельзя похищать ресурсы", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "cannot leech" }, ItemTextMatchersRu = new[] { "нельзя похищать" }, RawModMatchers = new[] { "cannotbeleech", "cannotleech", "noleech" }, StatKeyMatchers = new[] { "cannot_leech" }, RegexToken = "cannot lee", RegexTokenRu = "похищать рес" },
        new() { Id = "minus_max_res", Name = "-Max Elemental Resistances", NameRu = "Минус к максимуму сопротивлений", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "maximum resistances" }, ItemTextMatchersRu = new[] { "максимуму", "сопротивлени" }, RawModMatchers = new[] { "maxresists", "maximumresist" }, StatKeyMatchers = new[] { "maximum_all_elemental_resistances" }, RegexToken = "-\\d+% max", RegexTokenRu = "к максимуму" },
        new() { Id = "less_block", Name = "Reduced Block Chance", NameRu = "Снижен шанс блока", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "reduced chance to block" }, ItemTextMatchersRu = new[] { "шанс", "блока" }, RawModMatchers = new[] { "reducedblock", "lessblock" }, StatKeyMatchers = new[] { "reduced_block_chance" }, RegexToken = "block", RegexTokenRu = "шанса блока" },
        new() { Id = "ele_pen", Name = "Monsters Penetrate Ele Res", NameRu = "Монстры пробивают сопротивления стихиям", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "penetrate", "elemental resistances" }, ItemTextMatchersRu = new[] { "пробива", "сопротивлени", "стихи" }, RawModMatchers = new[] { "penetrateselemental", "elementalpenetration", "elementalresistancepenetration" }, StatKeyMatchers = new[] { "additional_elemental_resistance_penetration" }, RegexToken = "penetr", RegexTokenRu = "пробивает" },
        new() { Id = "less_recovery", Name = "Less Recovery Rate (Life/ES)", NameRu = "Меньше скорости восстановления ХП/ЭЩ", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "less recovery rate" }, ItemTextMatchersRu = new[] { "скорост", "восстановлен", "меньше" }, RawModMatchers = new[] { "reducedregen", "reducedrecovery", "lessrecovery" }, StatKeyMatchers = new[] { "reduced_recovery_rate" }, RegexToken = "less rec", RegexTokenRu = "восстановлен" },
        new() { Id = "crit", Name = "Monster Crit Chance & Multi", NameRu = "Шанс и множитель крита монстров", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "critical strike multiplier" }, ItemTextMatchersRu = new[] { "критического удара" }, RawModMatchers = new[] { "criticalstrike", "monstercrit" }, StatKeyMatchers = new[] { "critical_strike_multiplier", "critical_strike_chance" }, RegexToken = "crit", RegexTokenRu = "критического у" },
        new() { Id = "steal_charges", Name = "Monsters Steal Charges on Hit", NameRu = "Монстры похищают заряды при ударе", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "steal power, frenzy and endurance" }, ItemTextMatchersRu = new[] { "похищают заряды" }, RawModMatchers = new[] { "stealcharges", "stealscharges" }, StatKeyMatchers = new[] { "steal_charges" }, RegexToken = "steal", RegexTokenRu = "похищают зар" },
        new() { Id = "overwhelm_phys", Name = "Overwhelm Physical DR", NameRu = "Подавление снижения физ. урона", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "overwhelm", "physical damage reduction" }, ItemTextMatchersRu = new[] { "подавляют", "физического урона" }, RawModMatchers = new[] { "overwhelmphysical" }, StatKeyMatchers = new[] { "overwhelm_physical" }, RegexToken = "overwh", RegexTokenRu = "подавляют" },
        new() { Id = "extra_chaos", Name = "Extra Chaos Damage", NameRu = "Доп. урон хаосом", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra chaos damage" }, ItemTextMatchersRu = new[] { "дополнительного", "хаосом" }, RawModMatchers = new[] { "addedchaosdamage", "extrachaos" }, StatKeyMatchers = new[] { "extra_chaos_damage" }, RegexToken = "extra ch", RegexTokenRu = "урона хаосом" },
        new() { Id = "extra_fire", Name = "Extra Fire Damage", NameRu = "Доп. урон от огня", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra physical damage as fire" }, ItemTextMatchersRu = new[] { "дополнительного", "урона от огня" }, RawModMatchers = new[] { "addedfiredamage", "extrafire" }, StatKeyMatchers = new[] { "extra_fire_damage" }, RegexToken = "as fire", RegexTokenRu = "урона от огня" },
        new() { Id = "extra_cold", Name = "Extra Cold Damage", NameRu = "Доп. урон от холода", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra physical damage as cold" }, ItemTextMatchersRu = new[] { "дополнительного", "урона от холода" }, RawModMatchers = new[] { "addedcolddamage", "extracold" }, StatKeyMatchers = new[] { "extra_cold_damage" }, RegexToken = "as cold", RegexTokenRu = "урона от холода" },
        new() { Id = "extra_light", Name = "Extra Lightning Damage", NameRu = "Доп. урон от молнии", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "extra physical damage as lightning" }, ItemTextMatchersRu = new[] { "дополнительного", "урона от молнии" }, RawModMatchers = new[] { "addedlightningdamage", "extralightning" }, StatKeyMatchers = new[] { "extra_lightning_damage" }, RegexToken = "as light", RegexTokenRu = "урона от молнии" },
        new() { Id = "less_aura", Name = "Reduced Effect of Non-Curse Auras", NameRu = "Ослабление эффекта аур не-проклятий", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "reduced effect of non-curse auras" }, ItemTextMatchersRu = new[] { "эффект", "аур" }, RawModMatchers = new[] { "reducedauraeffect", "lessauraeffect" }, StatKeyMatchers = new[] { "reduced_aura_effect" }, RegexToken = "non-curse", RegexTokenRu = "эффекта" },
        new() { Id = "less_armour", Name = "Reduced Armour", NameRu = "Меньше брони у игроков", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "less armour" }, ItemTextMatchersRu = new[] { "меньше брони" }, RawModMatchers = new[] { "reducedarmour", "lessarmour", "reducedblockandarmour" }, StatKeyMatchers = new[] { "reduced_armour" }, RegexToken = "less arm", RegexTokenRu = "меньше брони" },
        new() { Id = "ele_weakness", Name = "Curse: Elemental Weakness", NameRu = "Проклятие: Уязвимость к стихиям", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "elemental weakness" }, ItemTextMatchersRu = new[] { "уязвимост", "к стихиям" }, RawModMatchers = new[] { "curseelementalweakness", "elementalweakness" }, StatKeyMatchers = new[] { "curse_with_elemental_weakness" }, RegexToken = "weakn", RegexTokenRu = "уязвимост" },
        new() { Id = "vulnerability", Name = "Curse: Vulnerability", NameRu = "Проклятие: Беззащитность", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "vulnerability" }, ItemTextMatchersRu = new[] { "беззащитност" }, RawModMatchers = new[] { "cursevulnerability" }, StatKeyMatchers = new[] { "curse_with_vulnerability" }, RegexToken = "vulner", RegexTokenRu = "беззащитност" },
        new() { Id = "monster_dmg", Name = "Increased Monster Damage", NameRu = "Увеличение урона монстров", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "increased monster damage" }, ItemTextMatchersRu = new[] { "урон", "монстров", "увелич" }, RawModMatchers = new[] { "mapmonsterdamagemap", "mapmonsterdamage2", "mapmonsterdamage3", "mapmonsterdamagenightmare" }, StatKeyMatchers = new[] { "monster_damage" }, RegexToken = "ster dam", RegexTokenRu = "урона монстров" },
        new() { Id = "turbo", Name = "Turbo Speed (Atk/Cast/Move)", NameRu = "Скорость атаки/чар/передвижения монстров", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "increased monster movement speed" }, ItemTextMatchersRu = new[] { "скорост", "передвижения монстров" }, RawModMatchers = new[] { "mapmonsterfast", "monsterspeed" }, StatKeyMatchers = new[] { "monster_speed", "monster_attack_speed", "monster_cast_speed" }, RegexToken = "er mov", RegexTokenRu = "передвижения м" },
        new() { Id = "projectiles", Name = "Additional Projectiles", NameRu = "Дополнительные снаряды монстров", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "additional projectiles" }, ItemTextMatchersRu = new[] { "дополнительн", "снаряд" }, RawModMatchers = new[] { "multipleprojectiles", "additionalprojectiles" }, StatKeyMatchers = new[] { "additional_projectiles" }, RegexToken = "projectil", RegexTokenRu = "снаряд" },
        new() { Id = "poison_on_hit", Name = "Monsters Poison on Hit", NameRu = "Монстры отравляют при ударе", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "poison on hit" }, ItemTextMatchersRu = new[] { "отравляют", "удар" }, RawModMatchers = new[] { "monsterpoison", "poisononhit" }, StatKeyMatchers = new[] { "poison_on_hit" }, RegexToken = "poison on", RegexTokenRu = "отравляют при" },
        new() { Id = "shocked_ground", Name = "Shocked Ground", NameRu = "Участки заряженной земли", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "shocked ground" }, ItemTextMatchersRu = new[] { "заряженной земли" }, RawModMatchers = new[] { "shockedground" }, StatKeyMatchers = new[] { "shocked_ground" }, RegexToken = "shocked g", RegexTokenRu = "заряженной з" },
        new() { Id = "desecrated_ground", Name = "Desecrated Ground (Chaos)", NameRu = "Участки осквернённой земли", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "desecrated ground" }, ItemTextMatchersRu = new[] { "оскверн", "земли" }, RawModMatchers = new[] { "desecratedground" }, StatKeyMatchers = new[] { "desecrated_ground" }, RegexToken = "desecrat", RegexTokenRu = "оскверн" },
        new() { Id = "less_flask", Name = "Reduced Flask Charges Gained", NameRu = "Уменьшение зарядов флакона", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "reduced flask charges" }, ItemTextMatchersRu = new[] { "зарядов флакон" }, RawModMatchers = new[] { "reducedflaskcharges", "lessflaskcharges" }, StatKeyMatchers = new[] { "reduced_flask_charges" }, RegexToken = "flask ch", RegexTokenRu = "зарядов флакона" },
        new() { Id = "wither", Name = "Monsters Inflict Wither", NameRu = "Монстры накладывают Истощение", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "withered on hit" }, ItemTextMatchersRu = new[] { "истощени" }, RawModMatchers = new[] { "monsterwither", "witheredonhit" }, StatKeyMatchers = new[] { "wither" }, RegexToken = "wither", RegexTokenRu = "истощени" },
        new() { Id = "enfeeble", Name = "Curse: Enfeeble", NameRu = "Проклятие: Слабость", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "enfeeble" }, ItemTextMatchersRu = new[] { "слабост" }, RawModMatchers = new[] { "curseenfeeble" }, StatKeyMatchers = new[] { "curse_with_enfeeble" }, RegexToken = "enfeeb", RegexTokenRu = "слабост" },
        new() { Id = "temp_chains", Name = "Curse: Temporal Chains", NameRu = "Проклятие: Путы времени", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "temporal chains" }, ItemTextMatchersRu = new[] { "пут", "времени" }, RawModMatchers = new[] { "cursetemporalchains", "temporalchains" }, StatKeyMatchers = new[] { "curse_with_temporal_chains" }, RegexToken = "temporal", RegexTokenRu = "времени" },
        new() { Id = "monster_aoe", Name = "Increased Monster AoE", NameRu = "Увеличение области действия монстров", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "increased area of effect" }, ItemTextMatchersRu = new[] { "област", "действия монстров" }, RawModMatchers = new[] { "monsterareaofeffect", "monsterincreasedarea" }, StatKeyMatchers = new[] { "area_of_effect" }, RegexToken = "area of", RegexTokenRu = "области дейст" },
        new() { Id = "bleed_on_hit", Name = "Monsters Bleed on Hit", NameRu = "Монстры накладывают кровотечение", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "bleeding on hit" }, ItemTextMatchersRu = new[] { "кровотечени", "удар" }, RawModMatchers = new[] { "monsterbleed", "bleedingonhit" }, StatKeyMatchers = new[] { "bleed_on_hit" }, RegexToken = "bleed on", RegexTokenRu = "кровотечени" },
        new() { Id = "impale", Name = "Monsters Impale on Hit", NameRu = "Атаки монстров накладывают Прокол", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "impale" }, ItemTextMatchersRu = new[] { "прокол", "удар" }, RawModMatchers = new[] { "monsterimpale", "impaleonhit" }, StatKeyMatchers = new[] { "impale" }, RegexToken = "impale", RegexTokenRu = "прокол" },
        new() { Id = "burning_ground", Name = "Burning Ground", NameRu = "Участки горящей земли", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "burning ground" }, ItemTextMatchersRu = new[] { "горящей земли" }, RawModMatchers = new[] { "burningground" }, StatKeyMatchers = new[] { "burning_ground" }, RegexToken = "burning g", RegexTokenRu = "горящей з" },
        new() { Id = "chilled_ground", Name = "Chilled Ground", NameRu = "Участки замёрзшей земли", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "chilled ground" }, ItemTextMatchersRu = new[] { "рзшей земли" }, RawModMatchers = new[] { "chilledground" }, StatKeyMatchers = new[] { "chilled_ground" }, RegexToken = "chilled g", RegexTokenRu = "рзшей з" },
        new() { Id = "less_suppress", Name = "Reduced Spell Suppression", NameRu = "Меньше подавленного урона от чар", Risk = ModRiskLevel.Medium,
            ItemTextMatchers = new[] { "suppress spell damage" }, ItemTextMatchersRu = new[] { "подавлен", "урона от чар" }, RawModMatchers = new[] { "reducedsuppress", "lesssuppress", "reducedchancetosuppress" }, StatKeyMatchers = new[] { "reduced_chance_to_suppress" }, RegexToken = "suppres", RegexTokenRu = "подавлен" },
        new() { Id = "exposure", Name = "Monsters Inflict Exposure", NameRu = "Восприимчивость", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "exposure" }, ItemTextMatchersRu = new[] { "восприимчивост" }, RawModMatchers = new[] { "monsterexposure", "inflictexposure" }, StatKeyMatchers = new[] { "exposure" }, RegexToken = "expos", RegexTokenRu = "восприимчив" },
    };

    public static readonly MapSafetyRule[] T17Rules =
    {
        new() { Id = "t17_shaper_touched", IsT17 = true, Name = "[T17] Shaper-Touched Rares", NameRu = "[T17] Редкие под касанием Создателя", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "shaper-touched" }, ItemTextMatchersRu = new[] { "касания создателя" }, StatKeyMatchers = new[] { "shaper_touched" }, RegexToken = "shaper-t", RegexTokenRu = "касания соз" },
        new() { Id = "t17_sawblades", IsT17 = true, Name = "[T17] Bloodstained Sawblades", NameRu = "[T17] Окровавленные пилы", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "sawblades" }, ItemTextMatchersRu = new[] { "окровавленные пилы" }, StatKeyMatchers = new[] { "sawblade" }, RegexToken = "sawbl", RegexTokenRu = "окровавл" },
        new() { Id = "t17_drowning", IsT17 = true, Name = "[T17] Drowning Orbs", NameRu = "[T17] Утопляющие сферы", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "drowning orbs" }, ItemTextMatchersRu = new[] { "утопляющие сферы" }, StatKeyMatchers = new[] { "drowning" }, RegexToken = "drown", RegexTokenRu = "утопля" },
        new() { Id = "t17_volatile_cores", IsT17 = true, Name = "[T17] Volatile Cores on Rare death", NameRu = "[T17] Volatile Cores от редких мобов", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "volatile cores" }, ItemTextMatchersRu = new[] { "летучих ядер" }, StatKeyMatchers = new[] { "volatile_core" }, RegexToken = "volatile", RegexTokenRu = "летучих яд" },
        new() { Id = "t17_petrification", IsT17 = true, Name = "[T17] Petrification Statues", NameRu = "[T17] Статуи окаменения", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "petrification statues" }, ItemTextMatchersRu = new[] { "окаменения" }, StatKeyMatchers = new[] { "petrif" }, RegexToken = "petrif", RegexTokenRu = "окаменен" },
        new() { Id = "t17_awakener_desolation", IsT17 = true, Name = "[T17] Awakener's Desolation", NameRu = "[T17] Запустение Пробудителя", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "awakener", "desolation" }, ItemTextMatchersRu = new[] { "запустени", "пробудител" }, StatKeyMatchers = new[] { "awakener" }, RegexToken = "desolat", RegexTokenRu = "запустени" },
        new() { Id = "t17_marked_for_death", IsT17 = true, Name = "[T17] Marked for Death", NameRu = "[T17] Метка смерти (+50% урона, нет регена)", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "marked for death" }, ItemTextMatchersRu = new[] { "меткой смерти" }, StatKeyMatchers = new[] { "marked_for_death" }, RegexToken = "marked for", RegexTokenRu = "меткой смерт" },
        new() { Id = "t17_action_speed", IsT17 = true, Name = "[T17] Reduced Action Speed per skill", NameRu = "[T17] Снижение скорости действий", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "reduced action speed" }, ItemTextMatchersRu = new[] { "скорость действий" }, StatKeyMatchers = new[] { "action_speed" }, RegexToken = "action sp", RegexTokenRu = "скорость дейст" },
        new() { Id = "t17_less_aoe", IsT17 = true, Name = "[T17] Players have Less AoE", NameRu = "[T17] Меньше области действия игрока", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "players have", "less area of effect" }, ItemTextMatchersRu = new[] { "игроков", "меньше области действия" }, StatKeyMatchers = new[] { "player_less_area" }, RegexToken = "less area", RegexTokenRu = "меньше област" },
        new() { Id = "t17_less_cdr", IsT17 = true, Name = "[T17] Less Cooldown Recovery", NameRu = "[T17] Снижение перезарядки умений", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "less cooldown recovery" }, ItemTextMatchersRu = new[] { "скорость перезарядки" }, StatKeyMatchers = new[] { "cooldown_recovery" }, RegexToken = "cooldown", RegexTokenRu = "перезаряд" },
        new() { Id = "t17_remove_5pct", IsT17 = true, Name = "[T17] Remove 5% Life/ES on hit", NameRu = "[T17] Снимают 5% ХП/ЭЩ при ударе", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "remove 5% of life" }, ItemTextMatchersRu = new[] { "удаляют 5%" }, StatKeyMatchers = new[] { "remove_life_and_es" }, RegexToken = "remove 5%", RegexTokenRu = "удаляют 5%" },
        new() { Id = "t17_no_dmg_3s", IsT17 = true, Name = "[T17] Deal No Damage 3s / 10s", NameRu = "[T17] Нет урона 3 сек из 10", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "deal no damage for 3" }, ItemTextMatchersRu = new[] { "не наносят урона в течение 3" }, StatKeyMatchers = new[] { "no_damage_3_seconds" }, RegexToken = "3 out of", RegexTokenRu = "в течение 3" },
        new() { Id = "t17_less_defences", IsT17 = true, Name = "[T17] Players have Less Defences", NameRu = "[T17] Снижены все защиты игрока", Risk = ModRiskLevel.Critical,
            ItemTextMatchers = new[] { "less defences" }, ItemTextMatchersRu = new[] { "меньше защит" }, StatKeyMatchers = new[] { "less_defences" }, RegexToken = "less defen", RegexTokenRu = "меньше защит" },
        new() { Id = "t17_tentacles", IsT17 = true, Name = "[T17] Unstable Tentacle Fiends", NameRu = "[T17] Нестабильные щупальца", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "tentacle fiends" }, ItemTextMatchersRu = new[] { "щупал" }, StatKeyMatchers = new[] { "tentacle" }, RegexToken = "tentacl", RegexTokenRu = "щупал" },
        new() { Id = "t17_exarch_runes", IsT17 = true, Name = "[T17] Searing Exarch Runes", NameRu = "[T17] Руны Пылающего экзарха", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "runes of the searing exarch" }, ItemTextMatchersRu = new[] { "руны", "экзарх" }, StatKeyMatchers = new[] { "searing_exarch_rune" }, RegexToken = "runes of", RegexTokenRu = "руны" },
        new() { Id = "t17_maven", IsT17 = true, Name = "[T17] Maven Interferes", NameRu = "[T17] Вмешательство Мейвен", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "maven interferes" }, ItemTextMatchersRu = new[] { "мейвен вмешивается" }, StatKeyMatchers = new[] { "maven_interfere" }, RegexToken = "maven", RegexTokenRu = "мейвен" },
        new() { Id = "t17_union_souls", IsT17 = true, Name = "[T17] Union of Souls", NameRu = "[T17] Союз душ", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "union of souls" }, ItemTextMatchersRu = new[] { "союз душ" }, StatKeyMatchers = new[] { "union_of_souls" }, RegexToken = "union of", RegexTokenRu = "союз душ" },
        new() { Id = "t17_monster_suppress", IsT17 = true, Name = "[T17] Monsters +100% Suppress", NameRu = "[T17] Монстры подавляют 100% чар", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "monsters have +100%", "suppress" }, ItemTextMatchersRu = new[] { "монстры", "подавить", "чар" }, StatKeyMatchers = new[] { "monster_suppress" }, RegexToken = "100% ch", RegexTokenRu = "100% шанс под" },
        new() { Id = "t17_extra_rare_mods", IsT17 = true, Name = "[T17] Rare Monsters +2 Modifiers", NameRu = "[T17] У редких монстров +2 мода", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "rare monsters each have", "additional modifier" }, ItemTextMatchersRu = new[] { "редкие монстры", "дополнительных свойств" }, StatKeyMatchers = new[] { "additional_rare_mod" }, RegexToken = "each have", RegexTokenRu = "дополнительных св" },
        new() { Id = "t17_random_ele", IsT17 = true, Name = "[T17] Extra Random Element (180%+)", NameRu = "[T17] Доп. урон случайной стихией", Risk = ModRiskLevel.High,
            ItemTextMatchers = new[] { "physical damage as extra damage of a random element" }, ItemTextMatchersRu = new[] { "случайной стихии" }, StatKeyMatchers = new[] { "physical_as_extra_random" }, RegexToken = "random ele", RegexTokenRu = "случайной стих" },
    };

    public static readonly MapSafetyRule[] Rules = StandardRules.Concat(T17Rules).ToArray();

    public static bool IsMapEntity(Entity entity)
    {
        if (entity == null || !entity.IsValid) return false;
        var path = entity.Path ?? entity.Metadata ?? "";
        return path.Contains("Metadata/Items/Maps/", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsT17MapEntity(Entity entity, string baseName = null)
    {
        if (entity == null || !entity.IsValid) return false;
        int tier = SafeExileApi.GetMapTier(entity);
        if (tier >= 17) return true;
        var path = entity.Path ?? entity.Metadata ?? "";
        if (path.Contains("Tier17", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("Nightmare", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("UberMap", StringComparison.OrdinalIgnoreCase))
            return true;
        var name = baseName ?? entity.RenderName ?? "";
        return T17BaseNames.Any(t => name.Contains(t, StringComparison.OrdinalIgnoreCase));
    }

    public static void ApplyPresetGuardianBlock(CharacterMapProfile profile)
    {
        profile.BannedRuleIds.Clear();
        foreach (var id in new[] { "ele_reflect", "no_regen", "cannot_leech", "minus_max_res", "less_block", "less_recovery", "steal_charges", "ele_pen" })
            profile.BannedRuleIds.Add(id);
        profile.MaxHighRiskCombo = 2;
        ApplyDefaultT17Bans(profile);
    }

    public static void ApplyPresetStrictXpPush(CharacterMapProfile profile)
    {
        ApplyPresetGuardianBlock(profile);
        foreach (var id in new[] { "crit", "overwhelm_phys", "extra_chaos", "less_aura", "ele_weakness", "shocked_ground" })
            profile.BannedRuleIds.Add(id);
        profile.MaxHighRiskCombo = 1;
    }

    public static void ApplyDefaultT17Bans(CharacterMapProfile profile)
    {
        profile.BannedT17RuleIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (profile.BannedT17RuleIds.Count == 0)
        {
            foreach (var id in new[]
            {
                "t17_drowning", "t17_sawblades", "t17_volatile_cores", "t17_petrification",
                "t17_awakener_desolation", "t17_marked_for_death", "t17_action_speed",
                "t17_remove_5pct", "t17_no_dmg_3s", "t17_less_defences"
            })
                profile.BannedT17RuleIds.Add(id);
        }
    }

    public static void ApplyJuiceStrategyPreset(CharacterMapProfile profile, JuiceStrategy strategy)
    {
        profile.FarmStrategy = strategy;
        switch (strategy)
        {
            case JuiceStrategy.BalancedQuantPack:
                profile.JuicyMinQuantity = 100;
                profile.JuicyMinPackSize = 30;
                break;
            case JuiceStrategy.PackSizeFocus:
                profile.MinPackSize = 25;
                profile.JuicyMinQuantity = 0;
                profile.JuicyMinPackSize = 35;
                break;
            case JuiceStrategy.T17MoreScarabs:
                profile.JuicyMinMoreScarabs = 110;
                break;
            case JuiceStrategy.T17MoreCurrency:
                profile.JuicyMinMoreCurrency = 110;
                break;
            case JuiceStrategy.T17MoreMaps:
                profile.JuicyMinMoreMaps = 110;
                break;
        }
    }

    public static string GetStrategyLabel(JuiceStrategy strategy) => strategy switch
    {
        JuiceStrategy.BalancedQuantPack => Loc.T("Balanced (Quant / Pack)", "Баланс (Quant / Pack)"),
        JuiceStrategy.PackSizeFocus => Loc.T("Pack Size (Expedition / Harvest)", "Pack Size (Экспедиция / Жатва)"),
        JuiceStrategy.T17MoreScarabs => Loc.T("T17: More Scarabs", "T17: Больше скарабеев"),
        JuiceStrategy.T17MoreCurrency => Loc.T("T17: More Currency", "T17: Больше валюты"),
        JuiceStrategy.T17MoreMaps => Loc.T("T17: More Maps", "T17: Больше карт"),
        _ => Loc.T("Custom Thresholds", "Свои пороги")
    };

    public static bool IsRuleBanned(CharacterMapProfile profile, MapSafetyRule rule)
    {
        if (profile == null || rule == null) return false;
        if (rule.IsT17)
            return profile.BannedT17RuleIds != null && profile.BannedT17RuleIds.Contains(rule.Id);
        return profile.BannedRuleIds != null && profile.BannedRuleIds.Contains(rule.Id);
    }

    public static void SetRuleBanned(CharacterMapProfile profile, MapSafetyRule rule, bool banned)
    {
        if (profile == null || rule == null) return;
        var set = rule.IsT17
            ? (profile.BannedT17RuleIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase))
            : (profile.BannedRuleIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        if (banned) set.Add(rule.Id);
        else set.Remove(rule.Id);
    }

    public static int SyncBannedFromDeaths(CharacterMapProfile profile, Dictionary<string, int> mapModDeathCounts, int minDeaths)
    {
        int added = 0;
        foreach (var rule in Rules)
        {
            var m = EvaluateRuleMortality(rule, profile, mapModDeathCounts, minDeaths, ignoreAutoBanToggle: true);
            if (m.IsAutoBanned && !IsRuleBanned(profile, rule))
            {
                SetRuleBanned(profile, rule, true);
                added++;
            }
        }
        return added;
    }

    public static int CountRuleDeaths(MapSafetyRule rule, Dictionary<string, int> mapModDeathCounts)
    {
        if (mapModDeathCounts == null || mapModDeathCounts.Count == 0) return 0;
        int maxCount = 0;
        foreach (var kv in mapModDeathCounts)
        {
            var norm = MapModCatalog.NormalizeStatKey(kv.Key);
            if (rule.StatKeyMatchers.Any(m => norm.Contains(MapModCatalog.NormalizeStatKey(m))))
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
            var norm = MapModCatalog.NormalizeStatKey(kv.Key);
            if (rule.StatKeyMatchers.Any(m => norm.Contains(MapModCatalog.NormalizeStatKey(m))))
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

    /// <summary>
    /// Statistical estimator of expected Chaos Orbs needed to roll a clean / juicy map
    /// based on banned mod count and target Juice strategy thresholds.
    /// </summary>
    public static RerollEstimate EstimateRerollCost(CharacterMapProfile profile, bool isT17Mode, Dictionary<string, int> mapModDeathCounts, int minDeathsForAutoBan)
    {
        var activePool = isT17Mode ? Rules : StandardRules;
        int totalPoolSize = isT17Mode ? 78 : 56; // approx distinct affix families in T17 / T16
        int avgModsPerRare = isT17Mode ? 6 : 5;

        int bannedCount = 0;
        foreach (var r in activePool)
        {
            bool banned = IsRuleBanned(profile, r) ||
                          EvaluateRuleMortality(r, profile, mapModDeathCounts, minDeathsForAutoBan).IsAutoBanned;
            if (banned) bannedCount++;
        }

        // Approximate probability that none of avgModsPerRare hits a banned family
        double pClean = 1.0;
        int remainingTotal = totalPoolSize;
        int remainingSafe = Math.Max(1, totalPoolSize - bannedCount);
        for (int i = 0; i < avgModsPerRare; i++)
        {
            pClean *= (double)Math.Max(0, remainingSafe - i) / Math.Max(1, remainingTotal - i);
        }
        pClean = Math.Clamp(pClean, 0.005, 0.99);

        // Additional multiplier for reaching Juicy strategy thresholds
        double juiceFactor = profile.FarmStrategy switch
        {
            JuiceStrategy.PackSizeFocus => profile.JuicyMinPackSize >= 35 ? 0.28 : 0.48,
            JuiceStrategy.T17MoreScarabs => profile.JuicyMinMoreScarabs >= 140 ? 0.14 : (profile.JuicyMinMoreScarabs >= 100 ? 0.28 : 0.45),
            JuiceStrategy.T17MoreCurrency => profile.JuicyMinMoreCurrency >= 140 ? 0.14 : (profile.JuicyMinMoreCurrency >= 100 ? 0.28 : 0.45),
            JuiceStrategy.T17MoreMaps => profile.JuicyMinMoreMaps >= 140 ? 0.16 : (profile.JuicyMinMoreMaps >= 100 ? 0.30 : 0.48),
            _ => (profile.JuicyMinQuantity >= 100 || profile.JuicyMinPackSize >= 30) ? 0.38 : 0.65
        };

        double pJuicy = Math.Clamp(pClean * juiceFactor, 0.002, pClean);

        return new RerollEstimate
        {
            CleanChancePct = (float)(pClean * 100.0),
            JuicyChancePct = (float)(pJuicy * 100.0),
            AvgChaosClean = (float)(1.0 / pClean),
            AvgChaosJuicy = (float)(1.0 / pJuicy),
            BannedModCount = bannedCount
        };
    }

    public static MapEvaluationResult EvaluateMapItem(Entity mapEntity, CharacterMapProfile profile, Dictionary<string, int> mapModDeathCounts, int minDeathsForAutoBan)
    {
        var res = new MapEvaluationResult
        {
            MapName = string.IsNullOrWhiteSpace(mapEntity.RenderName) ? "Map" : mapEntity.RenderName,
            MapTier = SafeExileApi.GetMapTier(mapEntity)
        };

        try
        {
            var baseComp = mapEntity.GetComponent<Base>();
            if (baseComp != null)
            {
                if (!string.IsNullOrWhiteSpace(baseComp.Name)) res.MapName = baseComp.Name;
                res.IsCorrupted = baseComp.isCorrupted;
            }

            res.IsT17Map = IsT17MapEntity(mapEntity, res.MapName);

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
            var rawLines = new List<string>();
            if (mods.HumanStats != null) lines.AddRange(mods.HumanStats);
            if (mods.HumanImpStats != null) lines.AddRange(mods.HumanImpStats);
            if (mods.ExplicitMods != null)
            {
                foreach (var em in mods.ExplicitMods)
                {
                    if (!string.IsNullOrWhiteSpace(em?.Name))
                    {
                        lines.Add(em.Name);
                        rawLines.Add(em.Name);
                    }
                    if (!string.IsNullOrWhiteSpace(em?.RawName))
                    {
                        lines.Add(em.RawName);
                        rawLines.Add(em.RawName);
                    }
                }
            }

            // Parse Quantity, Pack Size & T17 More Scarabs / More Currency / More Maps
            foreach (var l in lines)
            {
                var mq = QuantRegex.Match(l);
                if (mq.Success && int.TryParse(mq.Groups[1].Value, out var q))
                    res.Quantity = Math.Max(res.Quantity, q);

                var mp = PackRegex.Match(l);
                if (mp.Success && int.TryParse(mp.Groups[1].Value, out var ps))
                    res.PackSize = Math.Max(res.PackSize, ps);

                int ms = ExtractRegexInt(MoreScarabsRegex, l);
                if (ms > 0) { res.MoreScarabs = Math.Max(res.MoreScarabs, ms); res.IsT17Map = true; }

                int mc = ExtractRegexInt(MoreCurrencyRegex, l);
                if (mc > 0) { res.MoreCurrency = Math.Max(res.MoreCurrency, mc); res.IsT17Map = true; }

                int mm = ExtractRegexInt(MoreMapsRegex, l);
                if (mm > 0) { res.MoreMaps = Math.Max(res.MoreMaps, mm); res.IsT17Map = true; }
            }

            var compactRawLines = rawLines
                .Select(s => s.ToLowerInvariant().Replace("_", "").Replace(" ", "").Replace("-", ""))
                .Distinct()
                .ToList();

            var matchedRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in Rules)
            {
                bool matched = false;
                foreach (var line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var low = line.ToLowerInvariant();
                    bool enMatch = rule.ItemTextMatchers.Length > 0 && rule.ItemTextMatchers.All(tok => low.Contains(tok));
                    bool ruMatch = !enMatch && rule.ItemTextMatchersRu.Length > 0 && rule.ItemTextMatchersRu.All(tok => low.Contains(tok));
                    if (enMatch || ruMatch)
                    {
                        matched = true;
                        break;
                    }
                }

                // Language-independent fallback via internal PoE mod IDs (ExplicitMods RawName/Name)
                if (!matched && rule.RawModMatchers.Length > 0)
                {
                    foreach (var compact in compactRawLines)
                    {
                        if (rule.RawModMatchers.Any(tok => compact.Contains(tok)))
                        {
                            matched = true;
                            break;
                        }
                    }
                }

                if (!matched || !matchedRules.Add(rule.Id)) continue;

                var mortality = EvaluateRuleMortality(rule, profile, mapModDeathCounts, minDeathsForAutoBan);
                bool isManuallyBanned = IsRuleBanned(profile, rule);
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
                    res.NextOrbHint = res.IsT17Map
                        ? Loc.T("CHAOS ORB (T17 reroll)", "СФЕРА ХАОСА (реролл T17)")
                        : (res.Rarity == ItemRarity.Magic
                            ? Loc.T("SCOUR + ALCH", "СФЕРА ОЧИЩЕНИЯ + АЛХИМИИ")
                            : Loc.T("CHAOS ORB (or SCOUR+ALCH)", "СФЕРА ХАОСА (или ОЧИЩЕНИЕ+АЛХИМИЯ)"));
                    res.ShortBadge = "X";
                }
                return res;
            }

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

            var (isJuicy, juicyBadge, juicyReason) = EvaluateJuicyByStrategy(res, profile);
            if (isJuicy)
            {
                res.Verdict = MapCraftVerdict.Juicy;
                res.NextOrbHint = (!res.IsCorrupted && !res.IsT17Map && profile.SuggestVaalOnSafe)
                    ? Loc.T($"JUICY ({juicyReason})! VAAL or RUN", $"ЖИРНАЯ ({juicyReason})! ВААЛ или БЕЖАТЬ")
                    : Loc.T($"JUICY ({juicyReason})! SAVE FOR SCARABS", $"ЖИРНАЯ ({juicyReason})! ПОД СКАРАБЕИ");
                res.ShortBadge = juicyBadge;
            }
            else
            {
                res.Verdict = MapCraftVerdict.Safe;
                res.NextOrbHint = (!res.IsCorrupted && !res.IsT17Map && profile.SuggestVaalOnSafe)
                    ? Loc.T("SAFE -> VAAL ORB", "БЕЗОПАСНА -> СФЕРА ВААЛ")
                    : Loc.T("READY TO RUN", "ГОТОВА К ЗАБЕГУ");
                res.ShortBadge = res.IsT17Map ? "T17" : "OK";
            }
        }
        catch { /* safe ignore */ }

        return res;
    }

    private static (bool IsJuicy, string Badge, string Reason) EvaluateJuicyByStrategy(MapEvaluationResult res, CharacterMapProfile profile)
    {
        switch (profile.FarmStrategy)
        {
            case JuiceStrategy.PackSizeFocus:
                if (profile.JuicyMinPackSize > 0 && res.PackSize >= profile.JuicyMinPackSize)
                    return (true, "PK+", $"Pack +{res.PackSize}%");
                return (false, "", "");

            case JuiceStrategy.T17MoreScarabs:
                if (profile.JuicyMinMoreScarabs > 0 && res.MoreScarabs >= profile.JuicyMinMoreScarabs)
                    return (true, "SCR", $"Scarabs +{res.MoreScarabs}%");
                return (false, "", "");

            case JuiceStrategy.T17MoreCurrency:
                if (profile.JuicyMinMoreCurrency > 0 && res.MoreCurrency >= profile.JuicyMinMoreCurrency)
                    return (true, "CUR", $"Currency +{res.MoreCurrency}%");
                return (false, "", "");

            case JuiceStrategy.T17MoreMaps:
                if (profile.JuicyMinMoreMaps > 0 && res.MoreMaps >= profile.JuicyMinMoreMaps)
                    return (true, "MAP", $"Maps +{res.MoreMaps}%");
                return (false, "", "");

            default:
                if (res.IsT17Map)
                {
                    if (profile.JuicyMinMoreScarabs > 0 && res.MoreScarabs >= profile.JuicyMinMoreScarabs)
                        return (true, "SCR", $"Scarabs +{res.MoreScarabs}%");
                    if (profile.JuicyMinMoreCurrency > 0 && res.MoreCurrency >= profile.JuicyMinMoreCurrency)
                        return (true, "CUR", $"Currency +{res.MoreCurrency}%");
                    if (profile.JuicyMinMoreMaps > 0 && res.MoreMaps >= profile.JuicyMinMoreMaps)
                        return (true, "MAP", $"Maps +{res.MoreMaps}%");
                }
                if (profile.JuicyMinQuantity > 0 && res.Quantity >= profile.JuicyMinQuantity)
                    return (true, "BIG", $"Q+{res.Quantity}%");
                if (profile.JuicyMinPackSize > 0 && res.PackSize >= profile.JuicyMinPackSize)
                    return (true, "BIG", $"P+{res.PackSize}%");
                return (false, "", "");
        }
    }

    private static int ExtractRegexInt(Regex rx, string text)
    {
        var m = rx.Match(text);
        if (!m.Success) return 0;
        for (int g = 1; g < m.Groups.Count; g++)
        {
            if (m.Groups[g].Success && int.TryParse(m.Groups[g].Value, out var val))
                return val;
        }
        return 0;
    }

    public static string BuildCraftRegex(
        CharacterMapProfile profile,
        Dictionary<string, int> mapModDeathCounts = null,
        int minDeathsForAutoBan = 2,
        bool t17Mode = false,
        int maxLen = 250)
    {
        var tokens = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool useRuRegex = Loc.IsGameClientRu;
        var sourceRules = t17Mode ? T17Rules.Concat(StandardRules) : StandardRules;
        foreach (var r in sourceRules)
        {
            bool isBanned = IsRuleBanned(profile, r);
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

        if (!t17Mode && profile.MinItemQuantity >= 50 && profile.MinItemQuantity <= 140)
            parts.Add(BuildMinPercentRegex(useRuRegex ? "во пр" : "m q", profile.MinItemQuantity));

        if (profile.MinPackSize >= 20 && profile.MinPackSize <= 60)
            parts.Add(BuildMinPercentRegex(useRuRegex ? "р груп" : "iz", profile.MinPackSize));

        if (t17Mode && profile.FarmStrategy == JuiceStrategy.T17MoreScarabs && profile.JuicyMinMoreScarabs >= 50)
            parts.Add(BuildMinPercentRegex(useRuRegex ? "скараб" : "scarab", Math.Min(190, profile.JuicyMinMoreScarabs)));
        else if (t17Mode && profile.FarmStrategy == JuiceStrategy.T17MoreCurrency && profile.JuicyMinMoreCurrency >= 50)
            parts.Add(BuildMinPercentRegex(useRuRegex ? "валют" : "curren", Math.Min(190, profile.JuicyMinMoreCurrency)));
        else if (t17Mode && profile.FarmStrategy == JuiceStrategy.T17MoreMaps && profile.JuicyMinMoreMaps >= 50)
            parts.Add(BuildMinPercentRegex(useRuRegex ? "карт" : "more m", Math.Min(190, profile.JuicyMinMoreMaps)));

        var full = string.Join(" ", parts);
        return full.Length > maxLen ? full[..maxLen] : full;
    }

    private static string BuildMinPercentRegex(string keyPrefix, int minVal)
    {
        int tens = (minVal / 10) * 10;
        if (tens >= 100)
        {
            int d = Math.Clamp((tens - 100) / 10, 0, 9);
            return $"\"{keyPrefix}.*1[{d}-9]\\d%\"";
        }
        int startDigit = Math.Clamp(tens / 10, 1, 9);
        return $"\"{keyPrefix}.*([{startDigit}-9]\\d|1\\d\\d)%\"";
    }
}
