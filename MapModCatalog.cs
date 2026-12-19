using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DeathRecap;

public static class MapModCatalog
{
    private record ModRule(string Match, string LabelEn, string LabelRu, ModRiskLevel Risk, string RegexToken, string RegexTokenRu);

    private static readonly ModRule[] MapRules =
    {
        // Standard T1-T16 map mods (matches both snake_case and ExileCore PascalCase GameStat names)
        new("elemental_reflect", "Elemental Reflect", "Отражение урона от стихий", ModRiskLevel.Critical, "tal d", "урона от стих"),
        new("reflect_elemental", "Elemental Reflect", "Отражение урона от стихий", ModRiskLevel.Critical, "tal d", "урона от стих"),
        new("physical_reflect", "Physical Reflect", "Отражение физического урона", ModRiskLevel.Critical, "f phys", "физического у"),
        new("reflect_physical", "Physical Reflect", "Отражение физического урона", ModRiskLevel.Critical, "f phys", "физического у"),
        new("cannot_leech", "Cannot Leech", "Нельзя похищать ресурсы", ModRiskLevel.Critical, "cannot lee", "похищать рес"),
        new("unable_to_leech", "Cannot Leech", "Нельзя похищать ресурсы", ModRiskLevel.Critical, "cannot lee", "похищать рес"),
        new("no_life_or_mana_regen", "Cannot Regenerate Life/ES/Mana", "Нельзя регенерировать ХП/ману/ЭЩ", ModRiskLevel.Critical, "not reg", "не могут рег"),
        new("cannot_regenerate", "Cannot Regenerate", "Нельзя регенерировать", ModRiskLevel.Critical, "not reg", "не могут рег"),
        new("maximum_all_elemental_resistances", "-Max Elemental Resistances", "Минус к максимуму сопротивлений", ModRiskLevel.Critical, "-\\d+% max", "к максимуму всех"),
        new("max_all_elemental_resistances", "-Max Elemental Resistances", "Минус к максимуму сопротивлений", ModRiskLevel.Critical, "-\\d+% max", "к максимуму всех"),
        new("additional_elemental_resistance_penetration", "Monsters Penetrate Ele Res", "Монстры пробивают сопротивления стихиям", ModRiskLevel.Critical, "penetr", "пробивает"),
        new("reduced_block_chance", "Reduced Block Chance", "Снижен шанс блока", ModRiskLevel.Critical, "block", "шанс блока сниж"),
        new("less_block_chance", "Reduced Block Chance", "Снижен шанс блока", ModRiskLevel.Critical, "block", "шанс блока сниж"),
        new("reduced_recovery_rate", "Less Recovery Rate (Life/ES)", "Меньше скорости восстановления ХП/ЭЩ", ModRiskLevel.High, "less rec", "скорость восст"),
        new("less_recovery_rate", "Less Recovery Rate (Life/ES)", "Меньше скорости восстановления ХП/ЭЩ", ModRiskLevel.High, "less rec", "скорость восст"),
        new("critical_strike_multiplier", "Monster Crit Multiplier", "Множитель критического удара монстров", ModRiskLevel.High, "crit", "множителю крит"),
        new("critical_strike_chance", "Monster Crit Chance", "Шанс критического удара монстров", ModRiskLevel.High, "crit", "множителю крит"),
        new("extra_fire_damage", "Extra Fire Damage", "Доп. урон от огня", ModRiskLevel.High, "as fire", "виде урона от ог"),
        new("as_extra_fire", "Extra Fire Damage", "Доп. урон от огня", ModRiskLevel.High, "as fire", "виде урона от ог"),
        new("to_add_as_fire", "Extra Fire Damage", "Доп. урон от огня", ModRiskLevel.High, "as fire", "виде урона от ог"),
        new("extra_cold_damage", "Extra Cold Damage", "Доп. урон от холода", ModRiskLevel.High, "as cold", "виде урона от хо"),
        new("as_extra_cold", "Extra Cold Damage", "Доп. урон от холода", ModRiskLevel.High, "as cold", "виде урона от хо"),
        new("to_add_as_cold", "Extra Cold Damage", "Доп. урон от холода", ModRiskLevel.High, "as cold", "виде урона от хо"),
        new("extra_lightning_damage", "Extra Lightning Damage", "Доп. урон от молнии", ModRiskLevel.High, "as light", "виде урона от мо"),
        new("as_extra_lightning", "Extra Lightning Damage", "Доп. урон от молнии", ModRiskLevel.High, "as light", "виде урона от мо"),
        new("to_add_as_lightning", "Extra Lightning Damage", "Доп. урон от молнии", ModRiskLevel.High, "as light", "виде урона от мо"),
        new("extra_chaos_damage", "Extra Chaos Damage", "Доп. урон хаосом", ModRiskLevel.High, "extra ch", "урона хаосом"),
        new("as_extra_chaos", "Extra Chaos Damage", "Доп. урон хаосом", ModRiskLevel.High, "extra ch", "урона хаосом"),
        new("to_add_as_chaos", "Extra Chaos Damage", "Доп. урон хаосом", ModRiskLevel.High, "extra ch", "урона хаосом"),
        new("curse_with_elemental_weakness", "Curse: Elemental Weakness", "Проклятие: Уязвимость к стихиям", ModRiskLevel.High, "weakn", "уязвимостью к ст"),
        new("curse_with_vulnerability", "Curse: Vulnerability", "Проклятие: Беззащитность", ModRiskLevel.High, "vulner", "беззащитностью"),
        new("curse_with_enfeeble", "Curse: Enfeeble", "Проклятие: Слабость", ModRiskLevel.Medium, "enfeeb", "слабостью"),
        new("curse_with_temporal_chains", "Curse: Temporal Chains", "Проклятие: Путы времени", ModRiskLevel.Medium, "temporal", "путами врем"),
        new("steal_charges", "Monsters Steal Charges on Hit", "Монстры похищают заряды при ударе", ModRiskLevel.High, "steal", "похищают зар"),
        new("overwhelm_physical", "Overwhelm Physical DR", "Подавление снижения физ. урона", ModRiskLevel.High, "overwh", "подавляют"),
        new("monster_damage", "Increased Monster Damage", "Увеличение урона монстров", ModRiskLevel.High, "ster dam", "урона монстров"),
        new("monsters_damage", "Increased Monster Damage", "Увеличение урона монстров", ModRiskLevel.High, "ster dam", "урона монстров"),
        new("monster_speed", "Turbo Speed (Atk/Cast/Move)", "Скорость атаки/чар/передвижения монстров", ModRiskLevel.High, "er mov", "передвижения м"),
        new("monster_attack_speed", "Increased Monster Attack Speed", "Повышение скорости атаки монстров", ModRiskLevel.Medium, "attack speed", "скорости атаки м"),
        new("monsters_attack_speed", "Increased Monster Attack Speed", "Повышение скорости атаки монстров", ModRiskLevel.Medium, "attack speed", "скорости атаки м"),
        new("additional_projectiles", "Additional Projectiles", "Дополнительные снаряды монстров", ModRiskLevel.High, "projectil", "дополнительных сн"),
        new("area_of_effect", "Increased Monster AoE", "Увеличение области действия монстров", ModRiskLevel.Medium, "area of", "области дейст"),
        new("poison_on_hit", "Monsters Poison on Hit", "Монстры отравляют при ударе", ModRiskLevel.High, "poison on", "отравляют при"),
        new("bleed_on_hit", "Monsters Bleed on Hit", "Монстры накладывают кровотечение", ModRiskLevel.High, "bleed on", "кровотечение при"),
        new("impale", "Monsters Impale on Hit", "Атаки монстров накладывают Прокол", ModRiskLevel.High, "impale", "прокол при нан"),
        new("shocked_ground", "Shocked Ground", "Участки заряженной земли", ModRiskLevel.High, "shocked g", "заряженной з"),
        new("burning_ground", "Burning Ground", "Участки горящей земли", ModRiskLevel.Medium, "burning g", "горящей з"),
        new("desecrated_ground", "Desecrated Ground (Chaos)", "Участки осквернённой земли", ModRiskLevel.High, "desecrat", "осквернённой з"),
        new("chilled_ground", "Chilled Ground", "Участки замёрзшей земли", ModRiskLevel.Medium, "chilled g", "замерзшей з"),
        new("reduced_aura_effect", "Reduced Effect of Non-Curse Auras", "Ослабление эффекта аур не-проклятий", ModRiskLevel.High, "non-curse", "эффекта аур"),
        new("less_aura_effect", "Reduced Effect of Non-Curse Auras", "Ослабление эффекта аур не-проклятий", ModRiskLevel.High, "non-curse", "эффекта аур"),
        new("reduced_flask_charges", "Reduced Flask Charges Gained", "Уменьшение зарядов флакона", ModRiskLevel.Medium, "flask ch", "зарядов флакона"),
        new("reduced_armour", "Reduced Armour", "Меньше брони у игроков", ModRiskLevel.High, "less arm", "меньше брони"),
        new("less_armour", "Reduced Armour", "Меньше брони у игроков", ModRiskLevel.High, "less arm", "меньше брони"),
        new("reduced_chance_to_suppress", "Reduced Spell Suppression", "Меньше подавленного урона от чар", ModRiskLevel.Medium, "suppres", "подавленного ур"),
        new("wither", "Monsters Inflict Wither", "Монстры накладывают Истощение", ModRiskLevel.High, "wither", "накладывают ист"),
        new("exposure", "Monsters Inflict Exposure", "Восприимчивость", ModRiskLevel.High, "expos", "восприимчив"),
        new("avoid_elemental_ailments", "Monsters Avoid Ele Ailments", "Монстры избегают стихийных состояний", ModRiskLevel.Info, "", ""),

        // T17 (Nightmare) specific map mods
        new("shaper_touched", "[T17] Rare Monsters are Shaper-Touched", "[T17] Редкие монстры под касанием Создателя", ModRiskLevel.Critical, "shaper-t", "касания соз"),
        new("sawblade", "[T17] Bloodstained Sawblades", "[T17] Окровавленные пилы", ModRiskLevel.Critical, "sawbl", "окровавл"),
        new("drowning", "[T17] Drowning Orbs", "[T17] Утопляющие сферы", ModRiskLevel.Critical, "drown", "утопля"),
        new("volatile_core", "[T17] Rare Monsters spawn Volatile Cores", "[T17] Редкие монстры создают Volatile Cores", ModRiskLevel.Critical, "volatile", "летучих яд"),
        new("petrif", "[T17] Petrification Statues", "[T17] Статуи окаменения", ModRiskLevel.Critical, "petrif", "окаменен"),
        new("tentacle", "[T17] Unstable Tentacle Fiends", "[T17] Нестабильные щупальца", ModRiskLevel.High, "tentacl", "щупал"),
        new("awakener", "[T17] Awakener's Desolation", "[T17] Запустение Пробудителя (лужи)", ModRiskLevel.Critical, "desolat", "запустени"),
        new("searing_exarch_rune", "[T17] Searing Exarch Runes", "[T17] Руны Пылающего экзарха", ModRiskLevel.High, "exarch", "руны"),
        new("maven_interfere", "[T17] Maven interferes with Players", "[T17] Мейвен вмешивается", ModRiskLevel.High, "maven", "мейвен"),
        new("marked_for_death", "[T17] Marked for Death", "[T17] Метка смерти (нет регена +50% урона)", ModRiskLevel.Critical, "marked for", "меткой смерт"),
        new("action_speed", "[T17] Reduced Action Speed per skill", "[T17] Снижение скорости действий за умение", ModRiskLevel.Critical, "action sp", "скорость дейст"),
        new("player_less_area", "[T17] Less Area of Effect", "[T17] Уменьшение области действия игрока", ModRiskLevel.High, "less area", "меньше област"),
        new("cooldown_recovery", "[T17] Less Cooldown Recovery Rate", "[T17] Снижение перезарядки умений", ModRiskLevel.High, "cooldown", "перезаряд"),
        new("remove_life_and_es", "[T17] Monsters remove 5% Life/ES on hit", "[T17] Монстры снимают 5% ХП/ЭЩ при ударе", ModRiskLevel.Critical, "remove 5%", "удаляют 5%"),
        new("no_damage_3_seconds", "[T17] Deal no damage 3 of every 10s", "[T17] Нет урона 3 сек из каждых 10", ModRiskLevel.Critical, "3 out of", "не наносят урон"),
        new("union_of_souls", "[T17] Union of Souls", "[T17] Союз душ (мобы растут после смертей)", ModRiskLevel.High, "union of", "союз душ"),
        new("less_defences", "[T17] Players have Less Defences", "[T17] Снижены все защиты игрока", ModRiskLevel.Critical, "less defen", "меньше защит"),
        new("monster_suppress", "[T17] Monsters +100% Spell Suppression", "[T17] Монстры подавляют 100% чар", ModRiskLevel.High, "suppress", "подавляют"),
        new("monster_block", "[T17] Monsters Block Attacks", "[T17] Монстры блокируют атаки", ModRiskLevel.Medium, "block att", "блокируют"),
        new("additional_rare_mod", "[T17] Rare Monsters have +2 Modifiers", "[T17] У редких монстров +2 свойства", ModRiskLevel.High, "additional mod", "дополнительных св"),
        new("physical_as_extra_random", "[T17] Monsters gain Extra Random Element", "[T17] Монстры получают доп. стихийный урон", ModRiskLevel.High, "random ele", "случайной стих"),
    };

    private static readonly (string Match, string LabelEn, string LabelRu, ModRiskLevel Risk)[] DebuffRules =
    {
        ("shocked", "Shocked (increased damage taken!)", "Шок (увеличенный входящий урон!)", ModRiskLevel.Critical),
        ("corrupted_blood", "Corrupted Blood", "Осквернённая кровь (Corrupted Blood)", ModRiskLevel.Critical),
        ("bleeding", "Bleeding (Phys DoT)", "Кровотечение (физ DoT)", ModRiskLevel.High),
        ("poison", "Poison (Chaos DoT)", "Яд (хаос DoT)", ModRiskLevel.High),
        ("ignited", "Ignited (Fire DoT)", "Поджог (огонь DoT)", ModRiskLevel.High),
        ("curse_vulnerability", "Curse: Vulnerability (+Phys taken)", "Проклятие: Беззащитность (+физ. урон)", ModRiskLevel.High),
        ("curse_elemental_weakness", "Curse: Elemental Weakness (-Ele Res)", "Проклятие: Уязвимость к стихиям (-стих. резы)", ModRiskLevel.Critical),
        ("curse_conductivity", "Curse: Conductivity (-Light Res)", "Проклятие: Проводимость (-рез молнии)", ModRiskLevel.Critical),
        ("curse_flammability", "Curse: Flammability (-Fire Res)", "Проклятие: Горючесть (-рез огня)", ModRiskLevel.High),
        ("curse_frostbite", "Curse: Frostbite (-Cold Res)", "Проклятие: Обморожение (-рез холода)", ModRiskLevel.High),
        ("curse_despair", "Curse: Despair (-Chaos Res)", "Проклятие: Отчаяние (-рез хаоса)", ModRiskLevel.High),
        ("curse_assassins_mark", "Mark: Assassin's Mark (+Crits taken)", "Метка: Метка убийцы (+криты по тебе)", ModRiskLevel.Critical),
        ("curse_punishment", "Curse: Punishment", "Проклятие: Наказание", ModRiskLevel.High),
        ("curse_temporal_chains", "Curse: Temporal Chains", "Проклятие: Путы времени", ModRiskLevel.Medium),
        ("curse_enfeeble", "Curse: Enfeeble", "Проклятие: Слабость", ModRiskLevel.Medium),
        ("withered", "Withered (up to +90% Chaos taken!)", "Истощение (до +90% урона хаосом!)", ModRiskLevel.Critical),
        ("brittle", "Brittle (enemies crit much more!)", "Хрупкость (враги критуют намного чаще!)", ModRiskLevel.Critical),
        ("scorched", "Scorched (-Ele Res!)", "Опаление (-стих. резы!)", ModRiskLevel.Critical),
        ("sapped", "Sapped", "Ослабление (Sapped)", ModRiskLevel.Medium),
        ("exposure", "Exposure (-Ele Res)", "Восприимчивость (-стих. резы)", ModRiskLevel.High),
        ("impale", "Impale", "Прокол", ModRiskLevel.High),
        ("drowning", "Drowning (instant kill at max stacks!)", "Утопление (мгновенная смерть при заполнении!)", ModRiskLevel.Critical),
        ("petrif", "Petrified (cannot move/act!)", "Окаменение (полный паралич!)", ModRiskLevel.Critical),
        ("marked_for_death", "Marked for Death (+50% dmg taken, no regen!)", "Метка смерти (+50% урона, нет регена!)", ModRiskLevel.Critical),
        ("ground_burning", "Standing on Burning Ground", "Стоял на горящей земле", ModRiskLevel.Medium),
        ("ground_desecrated", "Standing on Desecrated Ground (Chaos)", "Стоял на осквернённой земле (хаос)", ModRiskLevel.High),
        ("ground_caustic", "Standing on Caustic Ground (Chaos)", "Стоял на едкой земле (хаос)", ModRiskLevel.High),
        ("ground_shock", "Standing on Shocked Ground", "Стоял на заряженной земле", ModRiskLevel.High),
        ("mana_siphoner", "Mana Siphoner ring (Lightning DoT!)", "Кольцо Mana Siphoner (молния DoT!)", ModRiskLevel.Critical),
        ("lightning_mirage", "Lightning Mirage", "Lightning Mirage", ModRiskLevel.High),
        ("maim", "Maim", "Увечье (Maim)", ModRiskLevel.Medium),
        ("hinder", "Hinder", "Замедление (Hinder)", ModRiskLevel.Medium),
        ("crushed", "Crushed (-Phys mitigation!)", "Сокрушение (-физ защита!)", ModRiskLevel.High),
        ("covered_in_ash", "Covered in Ash (+20% Fire taken)", "Покрыт пеплом (+20% урона огнём)", ModRiskLevel.High),
        ("intimidated", "Intimidated (+10% Attack dmg taken)", "Устрашён (+10% урона атаками)", ModRiskLevel.Medium),
        ("unnerved", "Unnerved (+10% Spell dmg taken)", "Обескуражен (+10% урона чарами)", ModRiskLevel.Medium),
        ("frozen", "Frozen", "Заморозка (Frozen)", ModRiskLevel.Critical),
        ("stun", "Stunned", "Оглушение (Stun)", ModRiskLevel.High),
        ("chilled", "Chilled", "Охлаждение (Chilled)", ModRiskLevel.Info),
    };

    // Expanded Archnemesis / Rare monster mods & auras catalog (ordered from most specific to generic)
    private static readonly (string Token, string En, string Ru, bool IsDangerous, bool IsAura)[] MonsterModCatalog =
    {
        // High-threat Archnemesis & Auras
        ("OverwhelmPDR", "Overwhelm Phys DR", "Игнор брони (Overwhelm)", true, false),
        ("Overwhelm", "Overwhelm Phys DR", "Игнор брони (Overwhelm)", true, false),
        ("SoulEater", "Soul Eater", "Пожиратель душ (Soul Eater)", true, false),
        ("ManaSiphoner", "Mana Siphoner", "Кольцо молнии (Mana Siphoner)", true, true),
        ("RemoveFlaskCharge", "Drains Flask Charges", "Сжигает заряды фласок", true, false),
        ("FlaskDrain", "Drains Flask Charges", "Сжигает заряды фласок", true, false),
        ("Volatile", "Volatile Core", "Летящая бомба (Volatile)", true, false),
        ("DetonateDead", "Detonate Dead", "Взрыв трупов (Detonate Dead)", true, false),
        ("CorpseDetonator", "Corpse Detonator", "Взрыв трупов (Corpse Detonator)", true, false),
        ("CorpseExplosion", "Corpse Explosion", "Взрыв трупов", true, false),
        ("HasteAura", "Haste Aura", "Аура ускорения (Haste Aura)", true, true),
        ("SpeedAura", "Haste Aura", "Аура ускорения", true, true),
        ("CritAura", "Substantial Extra Crit Aura", "Аура критов (Crit Aura)", true, true),
        ("PhysicalDamageAura", "Substantial Extra Phys Aura", "Аура физ. урона", true, true),
        ("DamageAura", "Extra Damage Aura", "Аура урона", true, true),
        ("AlliesDealExtraPhys", "Allies Deal Extra Phys Aura", "Аура доп. физ. урона", true, true),
        ("AlliesCrit", "Allies Crit Aura", "Аура критов союзников", true, true),
        ("AlliesHaste", "Allies Haste Aura", "Аура ускорения союзников", true, true),
        ("CannotDie", "Allies Cannot Die Aura", "Аура бессмертия союзников", true, true),
        ("ProximityShield", "Proximity Shield", "Щит близости (Proximity Shield)", false, true),
        ("TemporalBubble", "Temporal Bubble", "Купол замедления (Temporal Bubble)", true, true),
        ("StormStrider", "Lightning Mirage", "Молнии-клоны (Storm Strider)", true, false),
        ("LightningMirage", "Lightning Mirage", "Молнии-клоны (Lightning Mirage)", true, false),
        ("StormHerald", "Lightning Storm (Herald)", "Молнии с неба (Storm Herald)", true, false),
        ("HeraldingMinions", "Heralding Minions (Totems)", "Тотемы молний (Heralding Minions)", true, false),
        ("MagmaBarrier", "Magma Barrier", "Огненный щит (Magma Barrier)", true, false),
        ("FlameStrider", "Fire Trail / Balls", "Огненный след (Flame Strider)", true, false),
        ("FrostStrider", "Chilling Trail", "Ледяной след (Frost Strider)", false, false),
        ("IcePrison", "Ice Prison", "Ледяная тюрьма (Ice Prison)", true, false),
        ("CrystalSkin", "Crystal-Skinned (Exploding Crystals)", "Взрыв кристаллов (Crystal-Skinned)", true, false),
        ("Toxic", "Toxic Orbs", "Ядовитые шары (Toxic)", true, false),
        ("Executioner", "Executioner (no heal >50%)", "Запрет хила >50% (Executioner)", true, true),
        ("Penetrat", "Penetrates Resists", "Пробивает резисты", true, false),
        ("IgnoreElementalResistance", "Ignores Ele Resists", "Игнорирует стихийные резисты", true, false),
        ("ExtraChaos", "Extra Chaos Damage", "Доп. урон хаосом", true, false),
        ("Chaosweaver", "Chaos Damage + Wither", "Урон хаосом (Chaosweaver)", true, false),
        ("ExtraFire", "Extra Fire Damage", "Доп. урон огнём", true, false),
        ("ExtraCold", "Extra Cold Damage", "Доп. урон холодом", true, false),
        ("ExtraLightning", "Extra Lightning Damage", "Доп. урон молнией", true, false),
        ("FireDamage", "Extra Fire Damage", "Доп. урон огнём", false, false),
        ("ColdDamage", "Extra Cold Damage", "Доп. урон холодом", false, false),
        ("LightningDamage", "Extra Lightning Damage", "Доп. урон молнией", false, false),
        ("PhysicalDamage", "Extra Physical Damage", "Доп. физ. урон", true, false),
        ("AlwaysCrit", "Always Crits", "Всегда критует", true, false),
        ("ExtraCrit", "Extra Crit Chance & Multi", "Усиленные криты (Extra Crit)", true, false),
        ("Crit", "Heavy Crits", "Сильные криты (Crit)", true, false),
        ("Hasted", "Hasted", "Ускорение (Hasted)", true, false),
        ("Haste", "Hasted", "Ускорение (Haste)", true, false),
        ("Frenzied", "Frenzied (Frenzy Charges)", "Заряды ярости (Frenzied)", true, false),
        ("Berserker", "Berserker (Low-Life Rampage)", "Берсерк (урон при низком ХП)", true, false),
        ("Gargantuan", "Gargantuan (+Life/AoE)", "Гигант (+ХП и AoE)", false, false),
        ("Assassin", "Assassin (Crit + Shroud Walker)", "Ассасин (крит + телепорт)", true, false),
        ("ShroudWalker", "Shroud Walker (Teleport)", "Телепорт за спину (Shroud Walker)", true, false),
        ("Trickster", "Trickster (Flee + Degen)", "Трикстер (убегает)", false, false),
        ("SteelInfused", "Steel-Infused (Phys + Overwhelm)", "Стальной (физ + игнор брони)", true, false),
        ("Bonebreaker", "Bonebreaker (Stun + Phys)", "Костолом (оглушение + физа)", true, false),
        ("Juggernaut", "Juggernaut (Unstoppable)", "Джаггернаут (не замедлить)", false, false),
        ("ArcaneBuffer", "Arcane Buffer (ES + Stun Nova)", "Энергощит + взрыв (Arcane Buffer)", false, false),
        ("Sentinel", "Sentinel (Block + Reckoning)", "Блок + контратака (Sentinel)", false, false),
        ("Rejuvenating", "Rejuvenating (Regen + No-Heal Wave)", "Реген + волна запрета хила", true, false),
        ("Vampiric", "Vampiric (Leech + No-Leech)", "Вампирик (лич + блок лича)", false, false),
        ("Consecrator", "Consecrated Ground", "Освящённая земля", false, false),
        ("Bleed", "Inflicts Bleeding", "Кровотечение (Bleed)", true, false),
        ("CorruptedBlood", "Corrupted Blood", "Осквернённая кровь (CB)", true, false),
        ("Poison", "Inflicts Poison", "Яд (Poison)", true, false),
        ("Impale", "Inflicts Impale", "Прокол (Impale)", true, false),
        ("Wither", "Inflicts Wither", "Истощение (Wither)", true, false),
        ("Ignite", "Always Ignites", "Поджог (Ignite)", false, false),
        ("Freeze", "Always Freezes", "Заморозка (Freeze)", true, false),
        ("Shock", "Always Shocks", "Шок (Shock)", true, false),
        ("MultiProj", "Additional Projectiles", "Доп. снаряды", true, false),
        ("ExtraProjectiles", "Additional Projectiles", "Доп. снаряды", true, false),
        ("ShaperTouched", "Shaper-Touched", "Касание Создателя (Shaper-Touched)", true, false),
        ("KitavaTouched", "Kitava-Touched", "Касание Китавы", true, false),
        ("InnocenceTouched", "Innocence-Touched", "Касание Невинности", true, false),
        ("LunarisTouched", "Lunaris-Touched", "Касание Лунарис", true, false),
        ("SolarisTouched", "Solaris-Touched", "Касание Солярис", true, false),
        ("ArakaaliTouched", "Arakaali-Touched", "Касание Аракаали", true, false),
        ("ShakariTouched", "Shakari-Touched", "Касание Шакари", true, false),
        ("TukohamaTouched", "Tukohama-Touched", "Касание Тукохамы", true, false),
        ("AbberathTouched", "Abberath-Touched", "Касание Абберата", true, false),
        ("BrineKingTouched", "Brine King-Touched", "Касание Морского царя", true, false),
        ("Essence", "Essence Empowered", "Усилен Сущностью (Essence)", true, false),
        ("ExtraLife", "Extra Life", "Повышенное здоровье", false, false),
        ("EnergyShield", "Extra Energy Shield", "Энергощит", false, false),
        ("Resistant", "Elemental Resistant", "Сопротивление стихиям", false, false),
        ("ChaosResistant", "Chaos Resistant", "Сопротивление хаосу", false, false),
        ("Armoured", "Armoured", "Бронированный", false, false),
        ("Hexproof", "Hexproof", "Невосприимчив к проклятиям", false, false),
    };

    private static readonly Regex CamelSplitRegex = new(@"(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.Compiled);
    private static readonly Regex PoeIfElseTagRegex = new(@"<if:[^>]+>\{[^}]*\}<else>\{([^}]*)\}", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex PoeAnyTagRegex = new(@"<[^>]+>", RegexOptions.Compiled);

    public static string NormalizeStatKey(string statKey)
    {
        if (string.IsNullOrEmpty(statKey)) return "";
        var sb = new StringBuilder(statKey.Length);
        foreach (var ch in statKey)
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public static string CleanPoeName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return raw ?? "";
        var cleaned = PoeIfElseTagRegex.Replace(raw, "$1");
        cleaned = PoeAnyTagRegex.Replace(cleaned, "");
        return cleaned.Trim();
    }

    private static readonly string[] AltarLootTokens =
    {
        "todrop", "duplicate", "dropped", "scarab", "currency", "divination",
        "downsidesapplied", "upsidesapplied", "itemquantity", "itemrarity", "packsize",
        "additionalbreach", "additionalabyss", "additionalshrine", "additionalstrongbox",
        "additionalharbinger", "additionalessence", "additionalsyndicate", "additionallegion",
        "chanceforfinalboss", "mapbossdrops", "gemquality", "experiencegain", "vault", "chest"
    };

    private static readonly string[] DangerousEffectTokens =
    {
        "Volatile", "Detonate", "CorpseExplosion", "BearTrap", "Caustic", "Desecrated",
        "BurningGround", "ShockedGround", "LightningMirage", "StormCall", "Meteor", "Slam",
        "Beam", "Laser", "Siphoner", "Degen", "Poison", "Toxic", "Magma", "Fireball", "Nova",
        "Spike", "Barrage", "Mortar", "Searing", "Exarch", "Eater", "Maven", "Shaper", "Elder",
        "Sirus", "Blood", "Tentacle", "Orb", "Ball", "GroundEffect", "Hazard", "Sawblade", "Drowning", "Petrif"
    };

    private static readonly (string Token, string En, string Ru)[] MechanicRules =
    {
        ("Essence", "Essence", "Сущности (Essence)"),
        ("Expedition", "Expedition", "Экспедиция (Expedition)"),
        ("Harvest", "Harvest", "Жатва (Harvest)"),
        ("Affliction", "Delirium", "Делириум (Delirium)"),
        ("Delirium", "Delirium", "Делириум (Delirium)"),
        ("Ritual", "Ritual", "Ритуал (Ritual)"),
        ("Breach", "Breach", "Разлом (Breach)"),
        ("Legion", "Legion", "Легион (Legion)"),
        ("Blight", "Blight", "Скверна (Blight)"),
        ("Betrayal", "Betrayal (Syndicate)", "Синдикат (Betrayal)"),
        ("Syndicate", "Betrayal (Syndicate)", "Синдикат (Betrayal)"),
        ("Abyss", "Abyss", "Бездна (Abyss)"),
        ("Ultimatum", "Ultimatum", "Ультиматум (Ultimatum)"),
        ("Cleansing", "Exarch Altar", "Алтарь Экзарха"),
        ("Tangle", "Eater Altar", "Алтарь Пожирателя"),
        ("Exarch", "Searing Exarch", "Экзарх"),
        ("Eater", "Eater of Worlds", "Пожиратель"),
        ("Maven", "Maven / Boss", "Мейвен / Босс"),
        ("Strongbox", "Strongbox", "Ларец (Strongbox)"),
        ("DetonateDead", "Detonate Dead (DD)", "Взрыв трупов (DD)"),
    };

    public static bool IsIgnoredInternalMonsterMod(string rawMod)
    {
        if (string.IsNullOrWhiteSpace(rawMod)) return true;
        var low = rawMod.ToLowerInvariant();
        return low.Contains("implicit") || low.Contains("monsterdisplay") || low.Contains("monsterlevel") ||
               low.Contains("mapboss") || low.Contains("monster_scale") || low.Contains("rarity") ||
               low.StartsWith("monsterpack") || low.StartsWith("monsterdrop") || low.Contains("grantskill");
    }

    public static string TranslateMonsterMod(string rawMod)
    {
        if (string.IsNullOrWhiteSpace(rawMod)) return "";
        foreach (var (tok, en, ru, _, isAura) in MonsterModCatalog)
        {
            if (rawMod.Contains(tok, StringComparison.OrdinalIgnoreCase))
            {
                var text = Loc.IsRu ? ru : en;
                return isAura && !text.Contains("Aura", StringComparison.OrdinalIgnoreCase) && !text.Contains("Аура", StringComparison.OrdinalIgnoreCase)
                    ? (Loc.IsRu ? $"[Аура] {text}" : $"[Aura] {text}")
                    : text;
            }
        }

        // Clean fallback for any unrecognized Archnemesis / league monster mod
        var cleaned = rawMod
            .Replace("MonsterArchnemesis", "", StringComparison.OrdinalIgnoreCase)
            .Replace("MonsterMod", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Monster", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Rare", "", StringComparison.OrdinalIgnoreCase)
            .Replace("_", " ")
            .Trim();
        cleaned = CamelSplitRegex.Replace(cleaned, " ").Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? rawMod : cleaned;
    }

    public static bool IsDangerousMonsterMod(string mod)
    {
        if (string.IsNullOrWhiteSpace(mod)) return false;
        foreach (var (tok, _, _, isDangerous, _) in MonsterModCatalog)
        {
            if (mod.Contains(tok, StringComparison.OrdinalIgnoreCase))
                return isDangerous;
        }
        return false;
    }

    public static List<string> FormatMonsterMods(IEnumerable<string> rawMods, int maxCount = 6)
    {
        var result = new List<string>();
        if (rawMods == null) return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Dangerous mods first, then remaining human-readable mods
        var ordered = rawMods
            .Where(m => !IsIgnoredInternalMonsterMod(m))
            .OrderByDescending(IsDangerousMonsterMod);

        foreach (var m in ordered)
        {
            var tr = TranslateMonsterMod(m);
            if (string.IsNullOrWhiteSpace(tr)) continue;
            if (seen.Add(tr))
            {
                result.Add(tr);
                if (result.Count >= maxCount) break;
            }
        }
        return result;
    }

    public static MapModEntry ClassifyMapStat(string statKey, int value, bool isAltarOrMidMap = false)
    {
        var norm = NormalizeStatKey(statKey);
        foreach (var r in MapRules)
        {
            var matchNorm = NormalizeStatKey(r.Match);
            if (norm.Contains(matchNorm))
            {
                var risk = r.Risk;
                if ((matchNorm == "maximumallelementalresistances" || matchNorm == "maxallelementalresistances") && value >= 0)
                    risk = ModRiskLevel.Info;
                var prefix = isAltarOrMidMap ? Loc.T("[ALTAR] ", "[АЛТАРЬ] ") : "";
                var lbl = Loc.IsRu ? r.LabelRu : r.LabelEn;
                var regexTok = (Loc.IsGameClientRu && !string.IsNullOrWhiteSpace(r.RegexTokenRu)) ? r.RegexTokenRu : r.RegexToken;
                return new MapModEntry
                {
                    StatKey = statKey,
                    Label = $"{prefix}{lbl}: {FormatVal(value)}",
                    Value = value,
                    Risk = risk,
                    IsAltarOrMidMap = isAltarOrMidMap,
                    RegexToken = regexTok
                };
            }
        }

        // Altar loot / reward upsides should NEVER appear in "Dangerous Map & Altar Mods"
        if (AltarLootTokens.Any(tok => norm.Contains(tok)))
        {
            var pretty = CamelSplitRegex.Replace(statKey.Replace("Map", "").Replace("Pct", "% ").Replace("_", " "), " ").Trim();
            return new MapModEntry
            {
                StatKey = statKey,
                Label = $"{(isAltarOrMidMap ? Loc.T("[ALTAR-LOOT] ", "[АЛТАРЬ-ЛУТ] ") : "")}{pretty}: {FormatVal(value)}",
                Value = value,
                Risk = ModRiskLevel.Info,
                IsAltarOrMidMap = isAltarOrMidMap,
                RegexToken = ""
            };
        }

        var clean = CamelSplitRegex.Replace(statKey.Replace("Map", "").Replace("Pct", "% ").Replace("_", " "), " ").Trim();
        return new MapModEntry
        {
            StatKey = statKey,
            Label = $"{(isAltarOrMidMap ? Loc.T("[ALTAR] ", "[АЛТАРЬ] ") : "")}{clean}: {FormatVal(value)}",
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
            return (true, Loc.T("Stunned by a hit (Brine King triggered)", "Тебя ОГЛУШИЛО ударом (сработал Brine King)"), ModRiskLevel.High);

        foreach (var r in DebuffRules)
        {
            if (low.Contains(r.Match) || dispLow.Contains(r.Match))
                return (true, Loc.IsRu ? r.LabelRu : r.LabelEn, r.Risk);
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

        foreach (var (token, en, ru) in MechanicRules)
        {
            if (corpus.Any(s => s.Contains(token, StringComparison.OrdinalIgnoreCase)))
                return Loc.IsRu ? ru : en;
        }

        if (rec.AltarMods.Any(a => a.Risk >= ModRiskLevel.Medium))
            return Loc.T("Map + Altar", "Карта + Алтарь");
        if (rec.NearbyThreats.Any(t => t.Rarity == "Unique"))
            return Loc.T("Map Boss / Unique", "Босс карты / Уник");
        return Loc.T("Regular Map", "Обычная карта");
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

        // 0. Lag / Freeze warning FIRST so player doesn't blame build or ban safe map mods
        if (rec.IsLagSuspected && !string.IsNullOrWhiteSpace(rec.LagReason))
        {
            rec.VerdictLines.Add(Loc.T(
                $"PROBABLE LAG / FREEZE: {rec.LagReason} — not a fair build death (excluded from auto-ban if enabled).",
                $"ВЕРОЯТНАЯ ПРИЧИНА — ЛАГ / ФРИЗ КЛИЕНТА: {rec.LagReason} — не вини билд и не бань нормальные моды карты."));
        }

        // 1. Simple human explanation of WHAT HAPPENED
        switch (rec.Category)
        {
            case DeathCategory.ChaosBypassEs:
                rec.CategoryLabel = Loc.T("CHAOS BYPASS ES", "ХАОС СКВОЗЬ ЭЩ");
                rec.VerdictLines.Add(Loc.T(
                    $"Killed by CHAOS bypassing ES: HP dropped to 0 with {rec.RemainingEsAtDeath} ES left ({rec.LeagueMechanic}).",
                    $"Тебя убил ХАОС в обход энергощита: ХП упало в 0, пока оставалось {rec.RemainingEsAtDeath} ЭЩ ({rec.LeagueMechanic})."));
                rec.Recommendations.Add(Loc.T(
                    "Cap Chaos Resist (75%+) and avoid +Extra Chaos / Poison / Desecrated Ground mods.",
                    "Проверь Chaos Resist (нужен кап 75%+) и избегай модов +Extra Chaos / Poison / Осквернённая земля."));
                break;
            case DeathCategory.OneShot:
                rec.CategoryLabel = Loc.T("ONE-SHOT", "ВАНШОТ");
                rec.VerdictLines.Add(Loc.T(
                    $"Instant one-shot (-{rec.LargestSingleHit} dmg in {rec.TimeToDieSec:F2}s) in {rec.LeagueMechanic} — hit wiped your pool ({pool}).",
                    $"Мгновенный ваншот (-{rec.LargestSingleHit} урона за {rec.TimeToDieSec:F2}с) в механике «{rec.LeagueMechanic}» — удар пробил весь пул ({pool})."));
                rec.Recommendations.Add(Loc.T(
                    "Only Max Hit (+HP/ES, +Max Res, Endurance Charges) and avoiding lethal combos (-Max Res + Crit + Extra Ele) stop one-shots.",
                    "От ваншотов спасают только Max Hit (+ХП/ЭЩ, +Max Res, Endurance Charges) и отказ от комбо модов (-Max Res + Crit + Extra Ele)."));
                break;
            case DeathCategory.BurstHits:
                rec.CategoryLabel = Loc.T("BURST HITS", "СЕРИЯ УДАРОВ");
                var hitsCnt = Math.Max(2, rec.Spikes.Count(s => s.SecondsBefore <= 1.5f && s.PoolPctLost >= 15f));
                rec.VerdictLines.Add(Loc.T(
                    $"Killed by {hitsCnt} heavy hits in {rec.TimeToDieSec:F2}s (biggest -{rec.LargestSingleHit}, {rec.LargestHitPct:F0}% pool) in {rec.LeagueMechanic}{(rareCount >= 2 ? $" — {rareCount} rare/unique enemies nearby" : "")}.",
                    $"Тебя убили {hitsCnt} тяжёлых удара за {rec.TimeToDieSec:F2}с (самый сильный -{rec.LargestSingleHit}, {rec.LargestHitPct:F0}% пула) в «{rec.LeagueMechanic}»{(rareCount >= 2 ? $" — вокруг было {rareCount} элитных врагов" : "")}."));
                break;
            case DeathCategory.DegenDot:
                rec.CategoryLabel = Loc.T("DEGEN / DoT", "ДЕГЕН / DoT");
                rec.VerdictLines.Add(Loc.T(
                    $"Killed by damage over time (ground / bleed / poison / Mana Siphoner) in {rec.TimeToDieSec:F2}s — block and armour do not mitigate DoT.",
                    $"Убил периодический урон (лужа / кровоток / яд / Mana Siphoner) за {rec.TimeToDieSec:F2}с — блок и броня против него не работают."));
                rec.Recommendations.Add(Loc.T(
                    "Move out of ground effects, check bleed/shock/poison immunity, and reroll No Regen / Less Recovery.",
                    "Не стой в лужах, проверь защиту от кровотока/шока/яда и реролли No Regen / Less Recovery."));
                break;
            case DeathCategory.NearDeath:
                rec.CategoryLabel = Loc.T("NEAR DEATH", "ЧУТЬ НЕ УМЕР");
                rec.VerdictLines.Add(Loc.T(
                    $"Heavy drop in {rec.TimeToDieSec:F2}s (max hit -{rec.LargestSingleHit}, {rec.LargestHitPct:F0}% pool) in {rec.LeagueMechanic}.",
                    $"Сильная просадка за {rec.TimeToDieSec:F2}с (макс. удар -{rec.LargestSingleHit}, {rec.LargestHitPct:F0}% пула) в «{rec.LeagueMechanic}»."));
                break;
        }

        if (rec.IsLagSuspected && !rec.IsNearDeath)
            rec.CategoryLabel = Loc.T($"{rec.CategoryLabel} (LAG)", $"{rec.CategoryLabel} (ЛАГ)");

        // 1b. Specific rare/unique killer with exact Archnemesis mods
        if (rec.CaughtAttackers.Count > 0)
        {
            var topKiller = rec.CaughtAttackers[0];
            var killerMods = FormatMonsterMods(topKiller.AllMods.Count > 0 ? topKiller.AllMods : topKiller.DangerousMods, 5);
            if (killerMods.Count > 0)
            {
                rec.VerdictLines.Add(Loc.T(
                    $"Attacker: [{topKiller.Rarity}] {topKiller.MonsterName} ({topKiller.SkillName}) — Mods: {string.Join(", ", killerMods)}.",
                    $"Атаковал: [{topKiller.Rarity}] {topKiller.MonsterName} ({topKiller.SkillName}) — Свойства: {string.Join(", ", killerMods)}."));
            }
            else
            {
                rec.VerdictLines.Add(Loc.T(
                    $"Attacker: [{topKiller.Rarity}] {topKiller.MonsterName} ({topKiller.SkillName}, dist {topKiller.Distance:F0}).",
                    $"Атаковал: [{topKiller.Rarity}] {topKiller.MonsterName} ({topKiller.SkillName}, дист. {topKiller.Distance:F0})."));
            }
        }

        // 1c. Flasks / defenses that dropped right before death (within 2.0s)
        var recentDrops = rec.TimelineEvents
            .Where(e => e.SecondsBefore <= 2.2f &&
                        (e.Kind == TimelineEventKind.FlaskEnded ||
                         e.Kind == TimelineEventKind.DefenseLost ||
                         e.Kind == TimelineEventKind.ChargesDropped))
            .OrderBy(e => e.SecondsBefore)
            .Take(3)
            .ToList();
        if (recentDrops.Count > 0)
        {
            var dropStr = string.Join("; ", recentDrops.Select(e => $"-{e.SecondsBefore:F2}{Loc.T("s", "с")}: {e.Description}"));
            rec.VerdictLines.Add(Loc.T(
                $"Dropped right before death: {dropStr}.",
                $"Спало прямо перед смертью: {dropStr}."));
        }

        // 2. Concrete math-backed WHY YOU DIED
        var def = rec.DefensesAtDeath;
        bool hasMajorResistHole = false;

        if (def.ResistsAvailable)
        {
            var lowResParts = new List<string>();
            int minEleRes = 75;
            if (def.FireRes < 75) { lowResParts.Add(Loc.T($"Fire {def.FireRes}%", $"Огонь {def.FireRes}%")); minEleRes = Math.Min(minEleRes, def.FireRes); }
            if (def.ColdRes < 75) { lowResParts.Add(Loc.T($"Cold {def.ColdRes}%", $"Холод {def.ColdRes}%")); minEleRes = Math.Min(minEleRes, def.ColdRes); }
            if (def.LightRes < 75) { lowResParts.Add(Loc.T($"Lightning {def.LightRes}%", $"Молния {def.LightRes}%")); minEleRes = Math.Min(minEleRes, def.LightRes); }

            if (lowResParts.Count > 0)
            {
                int extraElePct = Math.Max(4, (int)Math.Round(((100.0 - minEleRes) / 25.0 - 1.0) * 100.0));
                var resCurse = rec.DebuffsAtDeath.FirstOrDefault(d =>
                    d.Name.Contains("weakness", StringComparison.OrdinalIgnoreCase) ||
                    d.Name.Contains("flammability", StringComparison.OrdinalIgnoreCase) ||
                    d.Name.Contains("frostbite", StringComparison.OrdinalIgnoreCase) ||
                    d.Name.Contains("conductivity", StringComparison.OrdinalIgnoreCase) ||
                    d.Name.Contains("exposure", StringComparison.OrdinalIgnoreCase));

                string causeSuffix = resCurse != null
                    ? Loc.T($" (caused by {resCurse.DisplayName})", $" (из-за: {resCurse.DisplayName})")
                    : "";

                if (minEleRes < 70 && !rec.IsLagSuspected)
                {
                    hasMajorResistHole = true;
                    rec.VerdictLines.Add(Loc.T(
                        $"MAIN CAUSE: Elemental resistances dropped ({string.Join(", ", lowResParts)} < 75%) — incoming elemental damage was +{extraElePct}% higher{causeSuffix}!",
                        $"ГЛАВНАЯ ПРИЧИНА: просели стихийные резисты ({string.Join(", ", lowResParts)} < 75%) — стихийный урон вырос на +{extraElePct}%{causeSuffix}!"));
                    rec.MissingDefenses.Add(Loc.T(
                        $"Elemental resists below cap: {string.Join(", ", lowResParts)}",
                        $"Просели резисты ниже 75%: {string.Join(", ", lowResParts)}"));
                    rec.Recommendations.Add(Loc.T(
                        "Overcap elemental resists (+30–40% above 75%) or get Curse Immunity / Reduced Curse Effect (flask / Yugul pantheon).",
                        "Добей оверкап резистов (+30–40% сверх 75% от проклятий) или поставь защиту от проклятий (фласка / пантеон Yugul)."));
                }
                else
                {
                    rec.VerdictLines.Add(Loc.T(
                        $"RESISTS DROPPED: {string.Join(", ", lowResParts)} (< 75%, +{extraElePct}% elemental damage taken{causeSuffix})!",
                        $"ПРОСЕЛИ РЕЗИСТЫ: {string.Join(", ", lowResParts)} (< 75%, +{extraElePct}% стихийного урона{causeSuffix})!"));
                }
            }

            if (def.ChaosRes < 50) rec.VerdictLines.Add(Loc.T($"Low Chaos Resist: {def.ChaosRes}%.", $"Низкий Chaos Resist: {def.ChaosRes}%."));
        }

        if (def.CharacterUsesSentinel && !def.HasSentinelOfRadiance)
        {
            int savedDmg = (int)(totalBurstDmg * 0.20);
            int reducedTotal = totalBurstDmg - savedDmg;
            bool wouldSurvive = !hasMajorResistHole && !rec.IsNearDeath && !rec.IsLagSuspected && reducedTotal < pool;
            rec.VerdictLines.Add(wouldSurvive
                ? Loc.T(
                    $"MAIN CAUSE: Sentinel of Radiance was not active (-20% dmg taken)! With it you would take ~{savedDmg} less damage and SURVIVE!",
                    $"ГЛАВНАЯ ПРИЧИНА: не был призван Дозорный/Страж сияния (Sentinel of Radiance, -20% урона)! С ним ты бы получил на ~{savedDmg} меньше урона и ВЫЖИЛ БЫ!")
                : Loc.T(
                    $"Sentinel of Radiance was not active (-20% dmg taken) — you took ~{savedDmg} extra damage.",
                    $"Не был призван Дозорный/Страж сияния (Sentinel of Radiance, -20% урона) — ты получил на ~{savedDmg} лишнего урона."));
            rec.MissingDefenses.Add(Loc.T("Sentinel of Radiance was inactive / out of range (-20% hit mitigation)", "Дозорный/Страж сияния (Sentinel of Radiance) был выключен / далеко (-20% защиты от ударов)"));
            rec.Recommendations.Add(Loc.T("Resummon Sentinel of Radiance before opening Breaches / packs (lasts 20s)!", "Перепризывай Дозорного сияния перед открытием Брича / пачек (он живёт 20 сек)!"));
        }

        if (rec.DebuffsAtDeath.Any(d => d.Name.Contains("brine_king_stun_immunity", StringComparison.OrdinalIgnoreCase) || d.Name.Contains("stun", StringComparison.OrdinalIgnoreCase)))
        {
            rec.VerdictLines.Add(Loc.T(
                "You were STUNNED by a hit (Brine King triggered) — briefly interrupted attacks & leech.",
                "Тебя ОГЛУШИЛО ударом (сработал Brine King) — ты на долю секунды перестал бить и личить ХП."));
        }

        // Dangerous monster mods nearby (if not already covered by top killer)
        var allDangerMods = rec.NearbyThreats.SelectMany(t => t.DangerousMods).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (allDangerMods.Count > 0)
        {
            var humanMods = allDangerMods.Select(TranslateMonsterMod).Distinct().Take(4).ToList();
            rec.VerdictLines.Add(Loc.T(
                $"Dangerous mods on nearby elites: {string.Join(", ", humanMods)}.",
                $"Опасные моды у элитных врагов рядом: {string.Join(", ", humanMods)}."));
            if (allDangerMods.Any(m => m.Contains("Overwhelm", StringComparison.OrdinalIgnoreCase)))
                rec.Recommendations.Add(Loc.T(
                    "Enemies with Overwhelm bypass Armour — only HP/ES, Sentinel, Endurance Charges and Guard skills help.",
                    "Враги с «Игнор брони (Overwhelm)» пробивают броню — против них спасают только ХП/ЭЩ, Дозорный сияния, Endurance и Guard-скилл."));
        }

        var critDebuffs = rec.DebuffsAtDeath.Where(d => d.Risk == ModRiskLevel.Critical).ToList();
        if (critDebuffs.Count > 0)
        {
            rec.VerdictLines.Add(Loc.T("Critical debuffs on you: ", "На тебе висели критичные дебаффы: ") + string.Join(", ", critDebuffs.Take(3).Select(d => d.DisplayName)) + ".");
        }

        // Missing defenses list
        if (def.ActiveFlaskCount == 0)
            rec.MissingDefenses.Add(Loc.T("No active flasks (out of charges or not pressed)", "Не работала ни одна фласка (кончились заряды или не прожались)"));
        if (def.EnduranceCharges == 0)
        {
            rec.MissingDefenses.Add(Loc.T("0 Endurance Charges — lost ~16% phys & elemental mitigation", "Было 0 зарядов выносливости (Endurance) — потеряно ~16% защиты от физы и стихий"));
            rec.Recommendations.Add(Loc.T("Don't jump into elite packs with 0 Endurance Charges — build charges on normal mobs first.", "Не врывайся в элитную пачку с 0 Endurance Charges — сначала набей заряды на обычных мобах."));
        }
        if (def.CharacterUsesAnimateGuardian && !def.HasAnimateGuardianNearby)
        {
            rec.MissingDefenses.Add(Loc.T("Animate Guardian was far or dead — enemies could CRIT you!", "Аниматрон (Animate Guardian) был далеко или умер — враги могли КРИТОВАТЬ по тебе!"));
            rec.Recommendations.Add(Loc.T("Keep Animate Guardian close (Convocation) to maintain crit immunity.", "Держи Аниматрона рядом (Convocation), чтобы работала защита от критов."));
        }
        if (!def.HasGuardSkill)
        {
            rec.MissingDefenses.Add(Loc.T("No active Guard skill (Molten Shell / Steelskin / Immortal Call)", "Не активен Guard-скилл (Molten Shell / Steelskin / Immortal Call)"));
            rec.Recommendations.Add(Loc.T("If you have a free socket, Automation + Molten Shell absorbs 2500–3500 dmg with 23k+ armour.", "Если есть свободный сокет — связка Automation + Molten Shell поглотит 2500–3500 урона при 23k+ брони."));
        }

        var badMapMods = rec.MapMods.Where(m => m.Risk >= ModRiskLevel.High).ToList();
        var badAltarMods = rec.AltarMods.Where(a => a.Risk >= ModRiskLevel.High).ToList();
        if (badMapMods.Count > 0)
            rec.VerdictLines.Add(Loc.T($"Dangerous map mods ({badMapMods.Count}): ", $"Опасные моды карты ({badMapMods.Count}): ") + string.Join("; ", badMapMods.Take(3).Select(m => m.Label)));
        if (badAltarMods.Count > 0)
            rec.VerdictLines.Add(Loc.T($"Dangerous altar mods ({badAltarMods.Count}): ", $"Опасные моды алтаря ({badAltarMods.Count}): ") + string.Join("; ", badAltarMods.Take(2).Select(m => m.Label)));
    }

    /// <summary>
    /// Builds a 2-3 line compact summary for the corner Mini Overlay after death.
    /// </summary>
    public static List<string> BuildCompactSummaryLines(DeathRecord rec)
    {
        var lines = new List<string>();
        if (rec == null) return lines;

        if (rec.IsLagSuspected && !string.IsNullOrWhiteSpace(rec.LagReason))
        {
            lines.Add(Loc.T($"LAG/FREEZE: {rec.LagReason}", $"ЛАГ/ФРИЗ: {rec.LagReason}"));
        }

        var line1 = Loc.T(
            $"{rec.CategoryLabel} (-{rec.LargestSingleHit}, {rec.LargestHitPct:F0}%) | {rec.TimeToDieSec:F2}s | {rec.LeagueMechanic}",
            $"{rec.CategoryLabel} (-{rec.LargestSingleHit}, {rec.LargestHitPct:F0}%) | {rec.TimeToDieSec:F2}с | {rec.LeagueMechanic}");
        lines.Add(line1);

        var parts = new List<string>();
        if (rec.DefensesAtDeath.ResistsAvailable)
        {
            int minRes = Math.Min(rec.DefensesAtDeath.FireRes, Math.Min(rec.DefensesAtDeath.ColdRes, rec.DefensesAtDeath.LightRes));
            if (minRes < 75)
                parts.Add(Loc.T($"Res {minRes}%!", $"Резы {minRes}%!"));
        }
        if (!rec.DefensesAtDeath.HasGuardSkill)
            parts.Add(Loc.T("No Guard", "Нет Guard"));
        if (rec.DefensesAtDeath.ActiveFlaskCount == 0)
            parts.Add(Loc.T("0 Flasks", "0 фласок"));
        if (rec.DefensesAtDeath.EnduranceCharges == 0)
            parts.Add("0 End");
        if (rec.DefensesAtDeath.CharacterUsesSentinel && !rec.DefensesAtDeath.HasSentinelOfRadiance)
            parts.Add(Loc.T("No Sentinel", "Нет Дозорного"));

        var topDrop = rec.TimelineEvents.FirstOrDefault(e => e.SecondsBefore <= 2.0f &&
            (e.Kind == TimelineEventKind.FlaskEnded || e.Kind == TimelineEventKind.DefenseLost));
        if (topDrop != null)
            parts.Add($"-{topDrop.SecondsBefore:F1}{Loc.T("s", "с")} {topDrop.ShortTag}");

        if (parts.Count > 0)
            lines.Add(Loc.T("Defenses: ", "Защиты: ") + string.Join(" | ", parts.Take(3)));

        var killer = rec.CaughtAttackers.FirstOrDefault();
        var badMod = rec.MapMods.FirstOrDefault(m => m.Risk >= ModRiskLevel.High);
        if (killer != null)
        {
            var km = FormatMonsterMods(killer.AllMods.Count > 0 ? killer.AllMods : killer.DangerousMods, 3);
            var kmStr = km.Count > 0 ? $" ({string.Join(", ", km)})" : "";
            lines.Add(Loc.T("Mob: ", "Враг: ") + killer.MonsterName + kmStr);
        }
        else if (badMod != null)
        {
            lines.Add(Loc.T("Map: ", "Карта: ") + badMod.Label);
        }

        return lines;
    }

    public static string BuildClipboardReport(DeathRecord rec)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== DeathRecap [{rec.CategoryLabel}] {rec.Timestamp:yyyy-MM-dd HH:mm:ss} ===");
        sb.AppendLine(Loc.T(
            $"Area: {rec.AreaName} (lvl {rec.AreaLevel}) | Mechanic: {rec.LeagueMechanic} | Pool: {rec.MaxHp} HP + {rec.MaxEs} ES",
            $"Зона: {rec.AreaName} (ур. {rec.AreaLevel}) | Механика: {rec.LeagueMechanic} | Пул: {rec.MaxHp} HP + {rec.MaxEs} ES"));
        sb.AppendLine(Loc.T(
            $"Max Hit: -{rec.LargestSingleHit} ({rec.LargestHitPct:F0}%) | Time to die: {rec.TimeToDieSec:F2}s | ES left: {rec.RemainingEsAtDeath}",
            $"Макс. удар: -{rec.LargestSingleHit} ({rec.LargestHitPct:F0}%) | Время падения: {rec.TimeToDieSec:F2}с | Остаток ЭЩ: {rec.RemainingEsAtDeath}"));
        if (rec.PeakLatencyMs > 0 || rec.MinFps > 0)
            sb.AppendLine(Loc.T(
                $"Perf: Peak Ping={rec.PeakLatencyMs}ms (Avg {rec.AvgLatencyMs}ms) | Min FPS={rec.MinFps:F0} | Max Gap={rec.MaxFrameGapMs:F0}ms | LagSuspected={rec.IsLagSuspected}",
                $"Сеть/FPS: Пик пинга={rec.PeakLatencyMs}мс (ср. {rec.AvgLatencyMs}мс) | Мин. FPS={rec.MinFps:F0} | Макс. пауза={rec.MaxFrameGapMs:F0}мс | Лаг={rec.IsLagSuspected}"));
        if (rec.DefensesAtDeath.ResistsAvailable)
            sb.AppendLine(Loc.T(
                $"Resists: F={rec.DefensesAtDeath.FireRes}% C={rec.DefensesAtDeath.ColdRes}% L={rec.DefensesAtDeath.LightRes}% Ch={rec.DefensesAtDeath.ChaosRes}%",
                $"Резисты: F={rec.DefensesAtDeath.FireRes}% C={rec.DefensesAtDeath.ColdRes}% L={rec.DefensesAtDeath.LightRes}% Ch={rec.DefensesAtDeath.ChaosRes}%"));
        sb.AppendLine(Loc.T(
            $"Defenses: Flasks={rec.DefensesAtDeath.ActiveFlaskCount}, End={rec.DefensesAtDeath.EnduranceCharges}, Fortify={rec.DefensesAtDeath.HasFortify}, Elusive={rec.DefensesAtDeath.HasElusive}, Guard={rec.DefensesAtDeath.GuardSkillName}",
            $"Защиты: Фласки={rec.DefensesAtDeath.ActiveFlaskCount}, End={rec.DefensesAtDeath.EnduranceCharges}, Fortify={rec.DefensesAtDeath.HasFortify}, Elusive={rec.DefensesAtDeath.HasElusive}, Guard={rec.DefensesAtDeath.GuardSkillName}"));

        if (rec.VerdictLines.Count > 0)
        {
            sb.AppendLine(Loc.T("\n--- SUMMARY ---", "\n--- ПРОСТОЙ РАЗБОР ---"));
            foreach (var v in rec.VerdictLines) sb.AppendLine("- " + v);
        }
        if (rec.TimelineEvents.Count > 0)
        {
            sb.AppendLine(Loc.T("\n--- FLASK & BUFF TIMELINE ---", "\n--- ТАЙМЛАЙН ФЛАСОК И БАФФОВ ---"));
            foreach (var ev in rec.TimelineEvents)
                sb.AppendLine($"- -{ev.SecondsBefore:F2}{Loc.T("s", "с")}: [{ev.ShortTag}] {ev.Description}");
        }
        if (rec.CaughtAttackers.Count > 0)
        {
            sb.AppendLine(Loc.T("\n--- ATTACKERS & RARE MODS ---", "\n--- АТАКУЮЩИЕ И МОДЫ РАРНИКОВ ---"));
            foreach (var a in rec.CaughtAttackers)
            {
                var mods = FormatMonsterMods(a.AllMods.Count > 0 ? a.AllMods : a.DangerousMods, 8);
                sb.AppendLine($"- [{a.Rarity}] {a.MonsterName} ({a.SkillName}, dist {a.Distance:F0}): {string.Join(", ", mods)}");
            }
        }
        if (rec.Recommendations.Count > 0)
        {
            sb.AppendLine(Loc.T("\n--- RECOMMENDATIONS ---", "\n--- ЧТО СДЕЛАТЬ ---"));
            foreach (var r in rec.Recommendations) sb.AppendLine("- " + r);
        }
        if (rec.MissingDefenses.Count > 0)
        {
            sb.AppendLine(Loc.T("\n--- MISSING DEFENSES ---", "\n--- НЕ РАБОТАЛО ИЗ ЗАЩИТ ---"));
            foreach (var m in rec.MissingDefenses) sb.AppendLine("- " + m);
        }
        if (rec.DebuffsAtDeath.Count > 0)
        {
            sb.AppendLine(Loc.T("\n--- Debuffs ---", "\n--- Дебаффы ---"));
            foreach (var d in rec.DebuffsAtDeath)
                sb.AppendLine($"- {d.DisplayName} x{d.Charges} ({d.Timer:F1}{Loc.T("s", "с")})");
        }
        var badMods = rec.MapMods.Where(m => m.Risk >= ModRiskLevel.Medium).ToList();
        if (badMods.Count > 0)
        {
            sb.AppendLine(Loc.T("\n--- Dangerous Map Mods ---", "\n--- Опасные моды карты ---"));
            foreach (var m in badMods) sb.AppendLine($"- {m.Label}");
        }
        if (rec.Spikes.Count > 0)
        {
            sb.AppendLine(Loc.T("\n--- Damage Timeline ---", "\n--- Таймлайн урона ---"));
            foreach (var s in rec.Spikes.TakeLast(10))
                sb.AppendLine(Loc.T(
                    $"- -{s.SecondsBefore:F2}s: -{s.HpLost} HP / -{s.EsLost} ES (total -{s.TotalLost}, {s.PoolPctLost:F0}%) -> left {s.PoolAfter} {s.Note}",
                    $"- -{s.SecondsBefore:F2}с: -{s.HpLost} HP / -{s.EsLost} ES (итого -{s.TotalLost}, {s.PoolPctLost:F0}%) -> осталось {s.PoolAfter} {s.Note}"));
        }
        return sb.ToString();
    }

    public static (ModRiskLevel Risk, List<string> Reasons) EvaluateAltarText(string text)
    {
        var reasons = new List<string>();
        var maxRisk = ModRiskLevel.Info;
        if (string.IsNullOrWhiteSpace(text)) return (maxRisk, reasons);

        var low = text.ToLowerInvariant();
        (string[] tokens, string labelEn, string labelRu, ModRiskLevel risk)[] rules =
        {
            (new[] { "meteor", "flask" }, "Meteor on Flask use!", "Метеор при нажатии фласки!", ModRiskLevel.Critical),
            (new[] { "метеор", "флакон" }, "Meteor on Flask use!", "Метеор при нажатии фласки!", ModRiskLevel.Critical),
            (new[] { "chaos damage per second", "flask" }, "Chaos degen on Flask use!", "Хаос-деген при нажатии фласки!", ModRiskLevel.Critical),
            (new[] { "урона хаосом в секунду", "флакон" }, "Chaos degen on Flask use!", "Хаос-деген при нажатии фласки!", ModRiskLevel.Critical),
            (new[] { "reduced defences per frenzy" }, "Reduced defences per Frenzy!", "Срез защит за заряды!", ModRiskLevel.High),
            (new[] { "reduced armour", "per endurance" }, "Reduced Armour per Endurance!", "Срез брони за Endurance Charges!", ModRiskLevel.Critical),
            (new[] { "снижение брони", "выносливост" }, "Reduced Armour per Endurance!", "Срез брони за Endurance Charges!", ModRiskLevel.Critical),
            (new[] { "reduced recovery rate" }, "Reduced Life/ES recovery!", "Снижено восстановление ХП/ЭЩ!", ModRiskLevel.Critical),
            (new[] { "меньше скорости восстановления" }, "Reduced Life/ES recovery!", "Снижено восстановление ХП/ЭЩ!", ModRiskLevel.Critical),
            (new[] { "cannot regenerate" }, "Cannot regenerate!", "Нет регенерации!", ModRiskLevel.Critical),
            (new[] { "не могут восстанавливать" }, "Cannot regenerate!", "Нет регенерации!", ModRiskLevel.Critical),
            (new[] { "cold and lightning resistance" }, "-Cold & Lightning Resistance!", "Минус резы Холода и Молнии!", ModRiskLevel.Critical),
            (new[] { "fire and chaos resistance" }, "-Fire & Chaos Resistance!", "Минус резы Огня и Хаоса!", ModRiskLevel.Critical),
            (new[] { "сопротивлению холоду и молнии" }, "-Cold & Lightning Resistance!", "Минус резы Холода и Молнии!", ModRiskLevel.Critical),
            (new[] { "сопротивлению огню и хаосу" }, "-Fire & Chaos Resistance!", "Минус резы Огня и Хаоса!", ModRiskLevel.Critical),
            (new[] { "physical damage as extra" }, "Enemies gain extra ele/chaos dmg!", "Враги бьют доп. стихией/хаосом!", ModRiskLevel.High),
            (new[] { "дополнительный урон" }, "Enemies gain extra ele/chaos dmg!", "Враги бьют доп. стихией/хаосом!", ModRiskLevel.High),
            (new[] { "critical strike multiplier" }, "Heavy enemy crits!", "Сильные криты врагов!", ModRiskLevel.High),
            (new[] { "множитель критического удара" }, "Heavy enemy crits!", "Сильные криты врагов!", ModRiskLevel.High),
            (new[] { "overwhelm" }, "Overwhelm Phys DR!", "Игнор брони (Overwhelm)!", ModRiskLevel.High),
            (new[] { "reduced block" }, "Reduced Block chance!", "Срез блока!", ModRiskLevel.Critical),
            (new[] { "шанс блока" }, "Reduced Block chance!", "Срез блока!", ModRiskLevel.Critical),
            (new[] { "burning ground" }, "Burning Ground!", "Горящая земля!", ModRiskLevel.Medium),
            (new[] { "consecrated ground" }, "Enemies on Consecrated Ground", "Враги на Освящённой земле", ModRiskLevel.Info),
            (new[] { "projectiles" }, "Additional enemy projectiles", "Доп. снаряды врагов", ModRiskLevel.High),
        };

        foreach (var (tokens, labelEn, labelRu, risk) in rules)
        {
            if (tokens.All(t => low.Contains(t)))
            {
                var label = Loc.IsRu ? labelRu : labelEn;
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
        sb.AppendLine(Loc.T(
            $"=== DeathRecap SESSION SUMMARY ({charName}) {DateTime.Now:yyyy-MM-dd HH:mm} ===",
            $"=== DeathRecap СВОДКА ЗА СЕССИЮ ({charName}) {DateTime.Now:yyyy-MM-dd HH:mm} ==="));
        sb.AppendLine(Loc.T(
            $"Level: {xp.CurrentLevel} ({xp.CurrentLevelPct:F2}%) | Net XP/h: {xp.GetSessionNetPctPerHour():+0.0;-0.0;0.0}%/h | Lost XP on deaths: -{xp.XpToLevelPct(xp.SessionLostXp):F1}%",
            $"Уровень: {xp.CurrentLevel} ({xp.CurrentLevelPct:F2}%) | Net XP/ч: {xp.GetSessionNetPctPerHour():+0.0;-0.0;0.0}%/ч | Потеряно XP на смертях: -{xp.XpToLevelPct(xp.SessionLostXp):F1}%"));
        sb.AppendLine(Loc.T(
            $"Total deaths: {deaths.Count} (Lag suspected: {deaths.Count(d => d.IsLagSuspected)}, Near-Death: {history.Count(x => x.IsNearDeath)})",
            $"Всего смертей: {deaths.Count} (из них лаг/фриз: {deaths.Count(d => d.IsLagSuspected)}, Near-Death: {history.Count(x => x.IsNearDeath)})"));

        if (deaths.Count == 0)
        {
            sb.AppendLine(Loc.T("No real deaths recorded yet.", "Реальных смертей пока не записано."));
            return sb.ToString();
        }

        sb.AppendLine(Loc.T("\n--- Death Types ---", "\n--- Типы смертей ---"));
        foreach (var g in deaths.GroupBy(d => d.CategoryLabel).OrderByDescending(g => g.Count()))
            sb.AppendLine($"- {g.Key}: {g.Count()} ({(float)g.Count() / deaths.Count * 100f:F0}%)");

        sb.AppendLine(Loc.T("\n--- Top Mechanics ---", "\n--- Топ механик ---"));
        foreach (var g in deaths.GroupBy(d => d.LeagueMechanic).OrderByDescending(g => g.Count()).Take(6))
            sb.AppendLine($"- {g.Key}: {g.Count()}");

        sb.AppendLine(Loc.T("\n--- Top Dangerous Map Mods ---", "\n--- Топ опасных модов карт ---"));
        foreach (var g in deaths.Where(d => !d.IsLagSuspected).SelectMany(d => d.MapMods.Where(m => m.Risk >= ModRiskLevel.Medium))
                     .GroupBy(m => m.Label.Split(':')[0]).OrderByDescending(g => g.Count()).Take(8))
            sb.AppendLine(Loc.T(
                $"- {g.Key}: {g.Count()} deaths ({(float)g.Count() / deaths.Count * 100f:F0}%)",
                $"- {g.Key}: {g.Count()} смертей ({(float)g.Count() / deaths.Count * 100f:F0}%)"));

        sb.AppendLine(Loc.T("\n--- Top Debuffs at Death ---", "\n--- Топ дебаффов при смерти ---"));
        foreach (var g in deaths.SelectMany(d => d.DebuffsAtDeath.Where(b => b.Risk >= ModRiskLevel.Medium))
                     .GroupBy(b => b.DisplayName).OrderByDescending(g => g.Count()).Take(6))
            sb.AppendLine(Loc.T($"- {g.Key}: {g.Count()}x", $"- {g.Key}: {g.Count()} раз"));

        sb.AppendLine(Loc.T("\n--- Most Often Missing Defenses ---", "\n--- Что чаще всего не работало из защит ---"));
        foreach (var g in deaths.SelectMany(d => d.MissingDefenses)
                     .GroupBy(m => m).OrderByDescending(g => g.Count()).Take(5))
            sb.AppendLine(Loc.T($"- {g.Key}: {g.Count()}x", $"- {g.Key}: {g.Count()} раз"));

        return sb.ToString();
    }

    private static string FormatVal(int v) => v > 0 ? $"+{v}" : v.ToString();
}
