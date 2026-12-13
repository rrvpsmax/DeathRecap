using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DeathRecap;

public static class MapModCatalog
{
    private record ModRule(string Match, string Label, ModRiskLevel Risk, string RegexToken);

    private static readonly ModRule[] MapRules =
    {
        new("elemental_reflect", "Отражение стихийного урона (Ele Reflect)", ModRiskLevel.Critical, "tal d"),
        new("physical_reflect", "Отражение физ. урона (Phys Reflect)", ModRiskLevel.Critical, "f phys"),
        new("cannot_leech", "Нельзя похищать ХП/ману (Cannot Leech)", ModRiskLevel.Critical, "cannot lee"),
        new("no_life_or_mana_regen", "Нет регенерации ХП/ЭЩ/маны (No Regen)", ModRiskLevel.Critical, "not reg"),
        new("cannot_regenerate", "Нет регенерации (Cannot Regen)", ModRiskLevel.Critical, "not reg"),
        new("maximum_all_elemental_resistances", "Минус к макс. резистам (-Max Res)", ModRiskLevel.Critical, "-\\d+% max"),
        new("additional_elemental_resistance_penetration", "Пробивание стихийных резистов (Ele Pen)", ModRiskLevel.Critical, "penetr"),
        new("reduced_block_chance", "Снижение шанса блока (-Block)", ModRiskLevel.Critical, "block"),
        new("reduced_recovery_rate", "Снижено восстановление ХП/ЭЩ (Less Recovery)", ModRiskLevel.High, "less rec"),
        new("critical_strike_multiplier", "Крит-множитель врагов (Crit)", ModRiskLevel.High, "crit"),
        new("critical_strike_chance", "Шанс крита врагов (Crit Chance)", ModRiskLevel.High, "crit"),
        new("extra_fire_damage", "Доп. урон огнём (+Extra Fire)", ModRiskLevel.High, "as fire"),
        new("extra_cold_damage", "Доп. урон холодом (+Extra Cold)", ModRiskLevel.High, "as cold"),
        new("extra_lightning_damage", "Доп. урон молнией (+Extra Lightning)", ModRiskLevel.High, "as light"),
        new("extra_chaos_damage", "Доп. урон хаосом (+Extra Chaos)", ModRiskLevel.High, "extra ch"),
        new("curse_with_elemental_weakness", "Проклятие: Уязвимость к стихиям (Ele Weakness)", ModRiskLevel.High, "weakn"),
        new("curse_with_vulnerability", "Проклятие: Уязвимость (Vulnerability)", ModRiskLevel.High, "vulner"),
        new("curse_with_enfeeble", "Проклятие: Слабость (Enfeeble)", ModRiskLevel.Medium, "enfeeb"),
        new("curse_with_temporal_chains", "Проклятие: Путы времени (Temp Chains)", ModRiskLevel.Medium, "temporal"),
        new("steal_charges", "Враги крадут заряды при ударе (Steal Charges)", ModRiskLevel.High, "steal"),
        new("overwhelm_physical", "Враги игнорируют броню (Overwhelm Phys)", ModRiskLevel.High, "overwh"),
        new("monster_damage", "Повышенный урон врагов (+Damage)", ModRiskLevel.High, "ster dam"),
        new("monster_speed", "Турбо-скорость врагов (Turbo)", ModRiskLevel.High, "er mov"),
        new("monster_attack_speed", "Повышенная скорость атак врагов", ModRiskLevel.Medium, "attack speed"),
        new("additional_projectiles", "Доп. снаряды у врагов (+Projectiles)", ModRiskLevel.High, "projectil"),
        new("area_of_effect", "Увеличенный радиус скиллов врагов (+AoE)", ModRiskLevel.Medium, "area of"),
        new("poison_on_hit", "Враги отравляют при ударе (Poison)", ModRiskLevel.High, "poison on"),
        new("bleed_on_hit", "Враги вешают кровотечение (Bleed)", ModRiskLevel.High, "bleed on"),
        new("impale", "Враги вешают Прокол (Impale)", ModRiskLevel.High, "impale"),
        new("shocked_ground", "Шокирующая земля (Shocked Ground)", ModRiskLevel.High, "shocked g"),
        new("burning_ground", "Горящая земля (Burning Ground)", ModRiskLevel.Medium, "burning g"),
        new("desecrated_ground", "Осквернённая земля (Хаос DoT)", ModRiskLevel.High, "desecrat"),
        new("chilled_ground", "Охлаждающая земля (Chilled Ground)", ModRiskLevel.Medium, "chilled g"),
        new("reduced_aura_effect", "Снижен эффект твоих аур (-Aura Effect)", ModRiskLevel.High, "non-curse"),
        new("reduced_flask_charges", "Меньше зарядов фласок (-Flask Charges)", ModRiskLevel.Medium, "flask ch"),
        new("reduced_armour", "Снижение брони (-Armour)", ModRiskLevel.High, "less arm"),
        new("reduced_chance_to_suppress", "Снижение подавления чар (-Suppress)", ModRiskLevel.Medium, "suppres"),
        new("wither", "Враги вешают Увядание (+Хаос урон)", ModRiskLevel.High, "wither"),
        new("exposure", "Враги вешают Exposure (-Резы)", ModRiskLevel.High, "expos"),
        new("avoid_elemental_ailments", "Враги избегают стих. состояний", ModRiskLevel.Info, ""),
    };

    private static readonly (string Match, string Label, ModRiskLevel Risk)[] DebuffRules =
    {
        ("shocked", "Шок (увеличенный входящий урон!)", ModRiskLevel.Critical),
        ("corrupted_blood", "Осквернённая кровь (Corrupted Blood)", ModRiskLevel.Critical),
        ("bleeding", "Кровотечение (физ DoT)", ModRiskLevel.High),
        ("poison", "Яд (хаос DoT)", ModRiskLevel.High),
        ("ignited", "Поджог (огонь DoT)", ModRiskLevel.High),
        ("curse_vulnerability", "Проклятие: Vulnerability (+физ урон)", ModRiskLevel.High),
        ("curse_elemental_weakness", "Проклятие: Elemental Weakness (-стих. резы)", ModRiskLevel.Critical),
        ("curse_conductivity", "Проклятие: Conductivity (-рез молнии)", ModRiskLevel.Critical),
        ("curse_flammability", "Проклятие: Flammability (-рез огня)", ModRiskLevel.High),
        ("curse_frostbite", "Проклятие: Frostbite (-рез холода)", ModRiskLevel.High),
        ("curse_despair", "Проклятие: Despair (-рез хаоса)", ModRiskLevel.High),
        ("curse_assassins_mark", "Метка: Assassin's Mark (+криты по тебе)", ModRiskLevel.Critical),
        ("curse_punishment", "Проклятие: Punishment", ModRiskLevel.High),
        ("curse_temporal_chains", "Проклятие: Temporal Chains", ModRiskLevel.Medium),
        ("curse_enfeeble", "Проклятие: Enfeeble", ModRiskLevel.Medium),
        ("withered", "Увядание (до +90% урона хаосом!)", ModRiskLevel.Critical),
        ("brittle", "Хрупкость (враги критуют намного чаще!)", ModRiskLevel.Critical),
        ("scorched", "Опаление (-стих. резы!)", ModRiskLevel.Critical),
        ("sapped", "Истощение (Sapped)", ModRiskLevel.Medium),
        ("exposure", "Уязвимость к стихии (Exposure)", ModRiskLevel.High),
        ("impale", "Прокол (Impale)", ModRiskLevel.High),
        ("ground_burning", "Стоял на горящей земле", ModRiskLevel.Medium),
        ("ground_desecrated", "Стоял на осквернённой земле (хаос)", ModRiskLevel.High),
        ("ground_caustic", "Стоял на едкой земле (хаос)", ModRiskLevel.High),
        ("ground_shock", "Стоял на шокирующей земле", ModRiskLevel.High),
        ("mana_siphoner", "Кольцо Mana Siphoner (молния DoT!)", ModRiskLevel.Critical),
        ("lightning_mirage", "Lightning Mirage", ModRiskLevel.High),
        ("maim", "Увечье (Maim)", ModRiskLevel.Medium),
        ("hinder", "Замедление (Hinder)", ModRiskLevel.Medium),
        ("crushed", "Сокрушение (-физ защита!)", ModRiskLevel.High),
        ("covered_in_ash", "Покрыт пеплом (+20% урона огнём)", ModRiskLevel.High),
        ("intimidated", "Устрашён (+10% урона атаками)", ModRiskLevel.Medium),
        ("unnerved", "Обескуражен (+10% урона чарами)", ModRiskLevel.Medium),
        ("frozen", "Заморозка (Frozen)", ModRiskLevel.Critical),
        ("stun", "Оглушение (Stun)", ModRiskLevel.High),
        ("chilled", "Охлаждение (Chilled)", ModRiskLevel.Info),
    };

    private static readonly (string Token, string HumanRu)[] MonsterModTranslations =
    {
        ("OverwhelmPDR", "Игнор брони (Overwhelm)"),
        ("Overwhelm", "Игнор брони (Overwhelm)"),
        ("RemoveFlaskCharge", "Сжигает заряды фласок"),
        ("SoulEater", "Пожиратель душ (Soul Eater)"),
        ("ManaSiphoner", "Кольцо молнии (Mana Siphoner)"),
        ("Volatile", "Летящая бомба (Volatile)"),
        ("Detonate", "Взрыв трупов (Detonate Dead)"),
        ("Corpse", "Взрыв трупов"),
        ("Penetrat", "Пробивает резисты"),
        ("Crit", "Сильные криты"),
        ("Haste", "Ускорение (Haste)"),
        ("ExtraChaos", "Доп. урон хаосом"),
        ("Chaosweaver", "Урон хаосом"),
        ("StormStrider", "Молнии-клоны (Lightning Mirage)"),
        ("LightningMirage", "Молнии-клоны"),
        ("MagmaBarrier", "Огненный щит (Magma Barrier)"),
        ("Toxic", "Ядовитые шары (Toxic)"),
        ("Bleed", "Кровотечение"),
        ("Poison", "Яд"),
        ("Impale", "Прокол (Impale)"),
        ("Wither", "Увядание (+хаос урон)"),
        ("Executioner", "Нельзя хилиться выше 50% (Executioner)"),
        ("TemporalBubble", "Купол замедления (Temporal Bubble)"),
    };

    private static readonly string[] DangerousEffectTokens =
    {
        "Volatile", "Detonate", "CorpseExplosion", "BearTrap", "Caustic", "Desecrated",
        "BurningGround", "ShockedGround", "LightningMirage", "StormCall", "Meteor", "Slam",
        "Beam", "Laser", "Siphoner", "Degen", "Poison", "Toxic", "Magma", "Fireball", "Nova",
        "Spike", "Barrage", "Mortar", "Searing", "Exarch", "Eater", "Maven", "Shaper", "Elder",
        "Sirus", "Blood", "Tentacle", "Orb", "Ball", "GroundEffect", "Hazard"
    };

    private static readonly (string Token, string Mechanic)[] MechanicRules =
    {
        ("Essence", "Essence (Сущности)"),
        ("Expedition", "Expedition (Экспедиция)"),
        ("Harvest", "Harvest (Жатва)"),
        ("Affliction", "Delirium (Делириум)"),
        ("Delirium", "Delirium (Делириум)"),
        ("Ritual", "Ritual (Ритуал)"),
        ("Breach", "Breach (Разлом)"),
        ("Legion", "Legion (Легион)"),
        ("Blight", "Blight (Скверна)"),
        ("Betrayal", "Синдикат (Betrayal)"),
        ("Syndicate", "Синдикат (Betrayal)"),
        ("Abyss", "Abyss (Бездна)"),
        ("Ultimatum", "Ultimatum"),
        ("Cleansing", "Алтарь Экзарха"),
        ("Tangle", "Алтарь Пожирателя"),
        ("Exarch", "Экзарх"),
        ("Eater", "Пожиратель"),
        ("Maven", "Мейвен / Босс"),
        ("Strongbox", "Ларец (Strongbox)"),
        ("DetonateDead", "Взрыв трупов (DD)"),
    };

    public static string TranslateMonsterMod(string rawMod)
    {
        if (string.IsNullOrWhiteSpace(rawMod)) return "";
        foreach (var (tok, ru) in MonsterModTranslations)
        {
            if (rawMod.Contains(tok, StringComparison.OrdinalIgnoreCase))
                return ru;
        }
        return rawMod.Replace("MonsterMod", "");
    }

    public static bool IsDangerousMonsterMod(string mod)
    {
        if (string.IsNullOrWhiteSpace(mod)) return false;
        foreach (var (tok, _) in MonsterModTranslations)
        {
            if (mod.Contains(tok, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static MapModEntry ClassifyMapStat(string statKey, int value, bool isAltarOrMidMap = false)
    {
        var lower = statKey.ToLowerInvariant();
        foreach (var r in MapRules)
        {
            if (lower.Contains(r.Match))
            {
                var risk = r.Risk;
                if (r.Match == "maximum_all_elemental_resistances" && value >= 0)
                    risk = ModRiskLevel.Info;
                var prefix = isAltarOrMidMap ? "[АЛТАРЬ] " : "";
                return new MapModEntry
                {
                    StatKey = statKey,
                    Label = $"{prefix}{r.Label}: {FormatVal(value)}",
                    Value = value,
                    Risk = risk,
                    IsAltarOrMidMap = isAltarOrMidMap,
                    RegexToken = r.RegexToken
                };
            }
        }

        // Ignore harmless reward altar stats like "Boss drops +2 Chaos Orb" or "NumberOfEldritchAltarDownsidesApplied"
        if (lower.Contains("todrop") || lower.Contains("downsidesapplied") || lower.Contains("upsidesapplied"))
        {
            return new MapModEntry
            {
                StatKey = statKey,
                Label = $"{(isAltarOrMidMap ? "[АЛТАРЬ-ЛУТ] " : "")}{statKey}: {FormatVal(value)}",
                Value = value,
                Risk = ModRiskLevel.Info,
                IsAltarOrMidMap = isAltarOrMidMap,
                RegexToken = ""
            };
        }

        var clean = statKey.Replace("Map", "").Replace("_", " ");
        return new MapModEntry
        {
            StatKey = statKey,
            Label = $"{(isAltarOrMidMap ? "[АЛТАРЬ] " : "")}{clean}: {FormatVal(value)}",
            Value = value,
            Risk = isAltarOrMidMap ? ModRiskLevel.Medium : ModRiskLevel.Info,
            IsAltarOrMidMap = isAltarOrMidMap,
            RegexToken = ""
        };
    }

    public static (bool IsDebuff, string Label, ModRiskLevel Risk) ClassifyBuff(string buffName, string displayName)
    {
        var low = (buffName ?? "").ToLowerInvariant();
        var dispLow = (displayName ?? "").ToLowerInvariant();

        if (low.StartsWith("flask_bonus_") || low.StartsWith("flask_utility_") ||
            low.Contains("mark_tracker") || low.Contains("nearby_enemies_are_") ||
            low.Contains("consecrated_ground") || dispLow.Contains("освящ") ||
            (low.Contains("immunity") && !low.Contains("brine_king_stun_immunity")))
            return (false, displayName ?? buffName ?? "", ModRiskLevel.Info);

        if (low.Contains("brine_king_stun_immunity"))
            return (true, "Тебя ОГЛУШИЛО ударом (сработал Brine King)", ModRiskLevel.High);

        foreach (var r in DebuffRules)
        {
            if (low.Contains(r.Match) || dispLow.Contains(r.Match))
                return (true, r.Label, r.Risk);
        }

        if (low.Contains("curse_") || low.Contains("debuff") || low.Contains("degen") ||
            low.Contains("ailment") || low.Contains("ground_") || low.Contains("exposure") ||
            low.Contains("hex_") || low.Contains("mark_"))
        {
            var title = string.IsNullOrWhiteSpace(displayName) ? buffName : displayName;
            return (true, title, ModRiskLevel.Medium);
        }

        return (false, displayName ?? buffName ?? "", ModRiskLevel.Info);
    }

    public static bool IsDangerousEffect(string metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata)) return false;
        if (!metadata.Contains("Effects", StringComparison.OrdinalIgnoreCase) &&
            !metadata.Contains("Projectiles", StringComparison.OrdinalIgnoreCase) &&
            !metadata.Contains("Hazards", StringComparison.OrdinalIgnoreCase) &&
            !metadata.Contains("Ground", StringComparison.OrdinalIgnoreCase) &&
            !metadata.Contains("Daemon", StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var t in DangerousEffectTokens)
        {
            if (metadata.Contains(t, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static string DetectLeagueMechanic(DeathRecord rec)
    {
        var corpus = new List<string>();
        foreach (var t in rec.NearbyThreats)
        {
            corpus.Add(t.Metadata ?? "");
            corpus.Add(t.Name ?? "");
            corpus.AddRange(t.Mods);
        }
        foreach (var e in rec.NearbyEffects)
        {
            corpus.Add(e.Metadata ?? "");
            corpus.Add(e.Name ?? "");
        }
        foreach (var a in rec.CaughtAttackers)
        {
            corpus.Add(a.MonsterName ?? "");
            corpus.Add(a.SkillName ?? "");
        }

        foreach (var (token, mech) in MechanicRules)
        {
            if (corpus.Any(s => s.Contains(token, StringComparison.OrdinalIgnoreCase)))
                return mech;
        }

        if (rec.AltarMods.Any(a => a.Risk >= ModRiskLevel.Medium))
            return "Карта + Алтарь";
        if (rec.NearbyThreats.Any(t => t.Rarity == "Unique"))
            return "Босс карты / Уник";
        return "Обычная карта";
    }

    public static string BuildMapRerollRegex(IEnumerable<MapModEntry> rankedDeadlyMods, int maxLen = 250)
    {
        var tokens = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in rankedDeadlyMods)
        {
            if (string.IsNullOrWhiteSpace(m.RegexToken)) continue;
            if (seen.Add(m.RegexToken))
                tokens.Add(m.RegexToken);
        }

        if (tokens.Count == 0) return "";

        var sb = new StringBuilder("!\"");
        bool first = true;
        foreach (var tok in tokens)
        {
            var add = (first ? "" : "|") + tok;
            if (sb.Length + add.Length + 1 > maxLen) break;
            sb.Append(add);
            first = false;
        }
        sb.Append('"');
        return sb.ToString();
    }

    public static void BuildVerdict(DeathRecord rec)
    {
        rec.VerdictLines.Clear();
        rec.MissingDefenses.Clear();
        rec.Recommendations.Clear();
        rec.LeagueMechanic = DetectLeagueMechanic(rec);

        int rareCount = rec.NearbyThreats.Count(t => t.Rarity == "Rare" || t.Rarity == "Unique");
        int totalBurstDmg = rec.Spikes.Where(s => s.SecondsBefore <= 1.5f).Sum(s => s.TotalLost);
        if (totalBurstDmg < rec.LargestSingleHit) totalBurstDmg = rec.LargestSingleHit;
        int pool = Math.Max(1, rec.MaxHp + rec.MaxEs);

        // 1. Simple human explanation of WHAT HAPPENED
        switch (rec.Category)
        {
            case DeathCategory.ChaosBypassEs:
                rec.CategoryLabel = "ХАОС СКВОЗЬ ЭЩ";
                rec.VerdictLines.Add($"Тебя убил ХАОС в обход энергощита: ХП упало в 0, пока оставалось {rec.RemainingEsAtDeath} ЭЩ ({rec.LeagueMechanic}).");
                rec.Recommendations.Add("Проверь Chaos Resist (нужен кап 75%+) и избегай модов +Extra Chaos / Poison / Осквернённая земля.");
                break;
            case DeathCategory.OneShot:
                rec.CategoryLabel = "ВАНШОТ";
                rec.VerdictLines.Add($"Мгновенный ваншот (-{rec.LargestSingleHit} урона за {rec.TimeToDieSec:F2}с) в механике «{rec.LeagueMechanic}» — удар прошёл мимо блока и пробил весь пул ({pool}).");
                rec.Recommendations.Add("От ваншотов спасают только Max Hit (+ХП/ЭЩ, +Max Res, Endurance Charges) и отказ от комбо модов (-Max Res + Crit + Extra Ele).");
                break;
            case DeathCategory.BurstHits:
                rec.CategoryLabel = "СЕРИЯ УДАРОВ";
                var hitsCnt = Math.Max(2, rec.Spikes.Count(s => s.SecondsBefore <= 1.5f && s.PoolPctLost >= 15f));
                rec.VerdictLines.Add($"Тебя убили {hitsCnt} тяжёлых удара за {rec.TimeToDieSec:F2}с (самый сильный -{rec.LargestSingleHit}, {rec.LargestHitPct:F0}% пула) в «{rec.LeagueMechanic}»{(rareCount >= 2 ? $" — вокруг было {rareCount} элитных врагов" : "")}.");
                break;
            case DeathCategory.DegenDot:
                rec.CategoryLabel = "ДЕГЕН / DoT";
                rec.VerdictLines.Add($"Убил периодический урон (лужа / кровоток / яд / Mana Siphoner) за {rec.TimeToDieSec:F2}с — блок и броня против него не работают.");
                rec.Recommendations.Add("Не стой в лужах, проверь защиту от кровотока/шока/яда и реролли No Regen / Less Recovery.");
                break;
            case DeathCategory.NearDeath:
                rec.CategoryLabel = "ЧУТЬ НЕ УМЕР";
                rec.VerdictLines.Add($"Сильная просадка за {rec.TimeToDieSec:F2}с (макс. удар -{rec.LargestSingleHit}, {rec.LargestHitPct:F0}% пула) в «{rec.LeagueMechanic}».");
                break;
        }

        // 2. Concrete math-backed WHY YOU DIED
        var def = rec.DefensesAtDeath;

        // Sentinel of Radiance check with survival math!
        if (!def.HasSentinelOfRadiance)
        {
            int savedDmg = (int)(totalBurstDmg * 0.20);
            int reducedTotal = totalBurstDmg - savedDmg;
            bool wouldSurvive = !rec.IsNearDeath && reducedTotal < pool;
            rec.VerdictLines.Add(wouldSurvive
                ? $"ГЛАВНАЯ ПРИЧИНА: не был призван Sentinel of Radiance (-20% урона)! С ним ты бы получил на ~{savedDmg} меньше урона и ВЫЖИЛ БЫ!"
                : $"Не был призван Sentinel of Radiance (-20% урона) — ты получил на ~{savedDmg} лишнего урона.");
            rec.MissingDefenses.Add("Sentinel of Radiance был выключен / далеко (-20% защиты от ударов)");
            rec.Recommendations.Add("Перепризывай Sentinel of Radiance перед открытием Брича / пачек (он живёт 20 сек)!");
        }

        // Resists check
        if (def.ResistsAvailable)
        {
            if (def.FireRes < 75) rec.VerdictLines.Add($"ПРОСЕЛ РЕЗИСТ К ОГНЮ: {def.FireRes}% (< 75%) — входящий огонь был сильно завышен!");
            if (def.ColdRes < 75) rec.VerdictLines.Add($"ПРОСЕЛ РЕЗИСТ К ХОЛОДУ: {def.ColdRes}% (< 75%)!");
            if (def.LightRes < 75) rec.VerdictLines.Add($"ПРОСЕЛ РЕЗИСТ К МОЛНИИ: {def.LightRes}% (< 75%)!");
            if (def.ChaosRes < 50) rec.VerdictLines.Add($"Низкий Chaos Resist: {def.ChaosRes}%.");
        }

        // Stun / Brine King check
        if (rec.DebuffsAtDeath.Any(d => d.Name.Contains("brine_king_stun_immunity", StringComparison.OrdinalIgnoreCase) || d.Name.Contains("stun", StringComparison.OrdinalIgnoreCase)))
        {
            rec.VerdictLines.Add("Тебя ОГЛУШИЛО ударом (сработал Brine King) — ты на долю секунды перестал бить и личить ХП.");
        }

        // Overwhelm PDR / dangerous monster mods nearby
        var allDangerMods = rec.NearbyThreats.SelectMany(t => t.DangerousMods).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (allDangerMods.Count > 0)
        {
            var humanMods = allDangerMods.Select(TranslateMonsterMod).Distinct().Take(3).ToList();
            rec.VerdictLines.Add($"У врагов рядом были опасные моды: {string.Join(", ", humanMods)}.");
            if (allDangerMods.Any(m => m.Contains("Overwhelm", StringComparison.OrdinalIgnoreCase)))
                rec.Recommendations.Add("Враги с «Игнор брони (Overwhelm)» пробивают броню — против них спасают только ХП/ЭЩ, Sentinel, Endurance и Guard-скилл.");
        }

        // Shock / Curses
        var critDebuffs = rec.DebuffsAtDeath.Where(d => d.Risk == ModRiskLevel.Critical).ToList();
        if (critDebuffs.Count > 0)
        {
            rec.VerdictLines.Add("На тебе висели критичные дебаффы: " + string.Join(", ", critDebuffs.Take(3).Select(d => d.DisplayName)) + ".");
        }

        // Missing defenses list
        if (def.ActiveFlaskCount == 0)
            rec.MissingDefenses.Add("Не работала ни одна фласка (кончились заряды или не прожались)");
        if (def.EnduranceCharges == 0)
        {
            rec.MissingDefenses.Add("Было 0 зарядов выносливости (Endurance) — потеряно ~16% защиты от физы и стихий");
            rec.Recommendations.Add("Не врывайся в элитную пачку с 0 Endurance Charges — сначала набей заряды на обычных мобах.");
        }
        if (!def.HasAnimateGuardianNearby)
        {
            rec.MissingDefenses.Add("Animate Guardian был далеко или умер — враги могли КРИТОВАТЬ по тебе!");
            rec.Recommendations.Add("Держи Animate Guardian рядом (Convocation), чтобы работала защита от критов.");
        }
        if (!def.HasGuardSkill)
        {
            rec.MissingDefenses.Add("Не активен Guard-скилл (Molten Shell / Steelskin / Immortal Call)");
            rec.Recommendations.Add("Если есть свободный сокет — связка Automation + Molten Shell поглотит 2500–3500 урона при 23k+ брони.");
        }

        // Dangerous map & altar mods (ignore loot-only altar mods!)
        var badMapMods = rec.MapMods.Where(m => m.Risk >= ModRiskLevel.High).ToList();
        var badAltarMods = rec.AltarMods.Where(m => m.Risk >= ModRiskLevel.High).ToList();
        if (badMapMods.Count > 0)
            rec.VerdictLines.Add($"Опасные моды карты ({badMapMods.Count}): " + string.Join("; ", badMapMods.Take(3).Select(m => m.Label)));
        if (badAltarMods.Count > 0)
            rec.VerdictLines.Add($"Опасные моды алтаря ({badAltarMods.Count}): " + string.Join("; ", badAltarMods.Take(2).Select(m => m.Label)));
    }

    public static string BuildClipboardReport(DeathRecord rec)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== DeathRecap [{rec.CategoryLabel}] {rec.Timestamp:yyyy-MM-dd HH:mm:ss} ===");
        sb.AppendLine($"Зона: {rec.AreaName} (ур. {rec.AreaLevel}) | Механика: {rec.LeagueMechanic} | Пул: {rec.MaxHp} HP + {rec.MaxEs} ES");
        sb.AppendLine($"Макс. удар: -{rec.LargestSingleHit} ({rec.LargestHitPct:F0}%) | Время падения: {rec.TimeToDieSec:F2}с | Остаток ЭЩ: {rec.RemainingEsAtDeath}");
        if (rec.DefensesAtDeath.ResistsAvailable)
            sb.AppendLine($"Резисты: F={rec.DefensesAtDeath.FireRes}% C={rec.DefensesAtDeath.ColdRes}% L={rec.DefensesAtDeath.LightRes}% Ch={rec.DefensesAtDeath.ChaosRes}%");
        sb.AppendLine($"Защиты: Фласки={rec.DefensesAtDeath.ActiveFlaskCount}, End={rec.DefensesAtDeath.EnduranceCharges}, Rage={rec.DefensesAtDeath.Rage}, Sentinel={rec.DefensesAtDeath.HasSentinelOfRadiance}, AG рядом={rec.DefensesAtDeath.HasAnimateGuardianNearby}");

        if (rec.VerdictLines.Count > 0)
        {
            sb.AppendLine("\n--- ПРОСТОЙ РАЗБОР ---");
            foreach (var v in rec.VerdictLines) sb.AppendLine("- " + v);
        }
        if (rec.Recommendations.Count > 0)
        {
            sb.AppendLine("\n--- ЧТО СДЕЛАТЬ ---");
            foreach (var r in rec.Recommendations) sb.AppendLine("- " + r);
        }
        if (rec.MissingDefenses.Count > 0)
        {
            sb.AppendLine("\n--- НЕ РАБОТАЛО ИЗ ЗАЩИТ ---");
            foreach (var m in rec.MissingDefenses) sb.AppendLine("- " + m);
        }
        if (rec.DebuffsAtDeath.Count > 0)
        {
            sb.AppendLine("\n--- Дебаффы ---");
            foreach (var d in rec.DebuffsAtDeath)
                sb.AppendLine($"- {d.DisplayName} x{d.Charges} ({d.Timer:F1}с)");
        }
        var badMods = rec.MapMods.Where(m => m.Risk >= ModRiskLevel.Medium).ToList();
        if (badMods.Count > 0)
        {
            sb.AppendLine("\n--- Опасные моды карты ---");
            foreach (var m in badMods) sb.AppendLine($"- {m.Label}");
        }
        if (rec.Spikes.Count > 0)
        {
            sb.AppendLine("\n--- Таймлайн урона ---");
            foreach (var s in rec.Spikes.TakeLast(10))
                sb.AppendLine($"- -{s.SecondsBefore:F2}с: -{s.HpLost} HP / -{s.EsLost} ES (итого -{s.TotalLost}, {s.PoolPctLost:F0}%) -> осталось {s.PoolAfter} {s.Note}");
        }
        return sb.ToString();
    }

    public static (ModRiskLevel Risk, List<string> Reasons) EvaluateAltarText(string text)
    {
        var reasons = new List<string>();
        var maxRisk = ModRiskLevel.Info;
        if (string.IsNullOrWhiteSpace(text)) return (maxRisk, reasons);

        var low = text.ToLowerInvariant();
        (string[] tokens, string label, ModRiskLevel risk)[] rules =
        {
            (new[] { "meteor", "flask" }, "Метеор при нажатии фласки!", ModRiskLevel.Critical),
            (new[] { "метеор", "флакон" }, "Метеор при нажатии фласки!", ModRiskLevel.Critical),
            (new[] { "chaos damage per second", "flask" }, "Хаос-деген при нажатии фласки!", ModRiskLevel.Critical),
            (new[] { "урона хаосом в секунду", "флакон" }, "Хаос-деген при нажатии фласки!", ModRiskLevel.Critical),
            (new[] { "reduced defences per frenzy" }, "Срез защит за заряды!", ModRiskLevel.High),
            (new[] { "reduced armour", "per endurance" }, "Срез брони за Endurance Charges!", ModRiskLevel.Critical),
            (new[] { "снижение брони", "выносливост" }, "Срез брони за Endurance Charges!", ModRiskLevel.Critical),
            (new[] { "reduced recovery rate" }, "Снижено восстановление ХП/ЭЩ!", ModRiskLevel.Critical),
            (new[] { "меньше скорости восстановления" }, "Снижено восстановление ХП/ЭЩ!", ModRiskLevel.Critical),
            (new[] { "cannot regenerate" }, "Нет регенерации!", ModRiskLevel.Critical),
            (new[] { "не могут восстанавливать" }, "Нет регенерации!", ModRiskLevel.Critical),
            (new[] { "cold and lightning resistance" }, "Минус резы Холода и Молнии!", ModRiskLevel.Critical),
            (new[] { "fire and chaos resistance" }, "Минус резы Огня и Хаоса!", ModRiskLevel.Critical),
            (new[] { "сопротивлению холоду и молнии" }, "Минус резы Холода и Молнии!", ModRiskLevel.Critical),
            (new[] { "сопротивлению огню и хаосу" }, "Минус резы Огня и Хаоса!", ModRiskLevel.Critical),
            (new[] { "physical damage as extra" }, "Враги бьют доп. стихией/хаосом!", ModRiskLevel.High),
            (new[] { "дополнительный урон" }, "Враги бьют доп. стихией/хаосом!", ModRiskLevel.High),
            (new[] { "critical strike multiplier" }, "Сильные криты врагов!", ModRiskLevel.High),
            (new[] { "множитель критического удара" }, "Сильные криты врагов!", ModRiskLevel.High),
            (new[] { "overwhelm" }, "Игнор брони (Overwhelm)!", ModRiskLevel.High),
            (new[] { "reduced block" }, "Срез блока!", ModRiskLevel.Critical),
            (new[] { "шанс блока" }, "Срез блока!", ModRiskLevel.Critical),
            (new[] { "burning ground" }, "Горящая земля!", ModRiskLevel.Medium),
            (new[] { "consecrated ground" }, "Враги на Освящённой земле", ModRiskLevel.Info),
            (new[] { "projectiles" }, "Доп. снаряды врагов", ModRiskLevel.High),
        };

        foreach (var (tokens, label, risk) in rules)
        {
            if (tokens.All(t => low.Contains(t)))
            {
                if (!reasons.Contains(label)) reasons.Add(label);
                if (risk > maxRisk) maxRisk = risk;
            }
        }
        return (maxRisk, reasons);
    }

    public static string BuildSessionSummaryReport(string charName, IReadOnlyList<DeathRecord> history, XpTracker xp)
    {
        var deaths = history.Where(x => !x.IsNearDeath && !x.IsTestRecord).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"=== DeathRecap СВОДКА ЗА СЕССИЮ ({charName}) {DateTime.Now:yyyy-MM-dd HH:mm} ===");
        sb.AppendLine($"Уровень: {xp.CurrentLevel} ({xp.CurrentLevelPct:F2}%) | Net XP/ч: {xp.GetSessionNetPctPerHour():+0.0;-0.0;0.0}%/ч | Потеряно XP на смертях: -{xp.XpToLevelPct(xp.SessionLostXp):F1}%");
        sb.AppendLine($"Всего смертей: {deaths.Count} (и Near-Death: {history.Count(x => x.IsNearDeath)})");

        if (deaths.Count == 0)
        {
            sb.AppendLine("Реальных смертей пока не записано.");
            return sb.ToString();
        }

        sb.AppendLine("\n--- Типы смертей ---");
        foreach (var g in deaths.GroupBy(d => d.CategoryLabel).OrderByDescending(g => g.Count()))
            sb.AppendLine($"- {g.Key}: {g.Count()} ({(float)g.Count() / deaths.Count * 100f:F0}%)");

        sb.AppendLine("\n--- Топ механик ---");
        foreach (var g in deaths.GroupBy(d => d.LeagueMechanic).OrderByDescending(g => g.Count()).Take(6))
            sb.AppendLine($"- {g.Key}: {g.Count()}");

        sb.AppendLine("\n--- Топ опасных модов карт ---");
        foreach (var g in deaths.SelectMany(d => d.MapMods.Where(m => m.Risk >= ModRiskLevel.Medium))
                     .GroupBy(m => m.Label.Split(':')[0]).OrderByDescending(g => g.Count()).Take(8))
            sb.AppendLine($"- {g.Key}: {g.Count()} смертей ({(float)g.Count() / deaths.Count * 100f:F0}%)");

        sb.AppendLine("\n--- Топ дебаффов при смерти ---");
        foreach (var g in deaths.SelectMany(d => d.DebuffsAtDeath.Where(b => b.Risk >= ModRiskLevel.Medium))
                     .GroupBy(b => b.DisplayName).OrderByDescending(g => g.Count()).Take(6))
            sb.AppendLine($"- {g.Key}: {g.Count()} раз");

        sb.AppendLine("\n--- Что чаще всего не работало из защит ---");
        foreach (var g in deaths.SelectMany(d => d.MissingDefenses)
                     .GroupBy(m => m).OrderByDescending(g => g.Count()).Take(5))
            sb.AppendLine($"- {g.Key}: {g.Count()} раз");

        return sb.ToString();
    }

    private static string FormatVal(int v) => v > 0 ? $"+{v}" : v.ToString();
}
