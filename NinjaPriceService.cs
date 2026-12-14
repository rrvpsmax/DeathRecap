using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ExileCore;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DeathRecap;

public class NinjaPriceItem
{
    public string Name { get; set; } = "";
    public string BaseType { get; set; } = "";
    public string Category { get; set; } = "";
    public string IconKey { get; set; } = "";
    public double ChaosValue { get; set; }
    public int Links { get; set; }
    public int MapTier { get; set; }
    public int GemLevel { get; set; }
    public int GemQuality { get; set; }
    public bool Corrupted { get; set; }
    public string Variant { get; set; } = "";
}

public readonly struct ItemPriceResult
{
    public bool Found { get; init; }
    public double UnitChaos { get; init; }
    public double TotalChaos { get; init; }
    public double TotalDivines { get; init; }
    public int StackSize { get; init; }
    public string MatchedName { get; init; }
    public string Category { get; init; }
}

internal class NinjaDiskCache
{
    public string League { get; set; } = "";
    public DateTime UpdatedUtc { get; set; }
    public double DivineChaos { get; set; } = 150.0;
    public List<NinjaPriceItem> Items { get; set; } = new();
}

/// <summary>
/// Poe.Ninja PoE 1 (2026) price service using the current /poe1/api/economy/ endpoints.
/// Supports both English and Russian PoE clients via icon-art path matching (RenderItem.ResourcePath)
/// plus exact name/base/tier/links/gem matching.
/// </summary>
public sealed class NinjaPriceService : IDisposable
{
    private static readonly string[] ExchangeTypes =
    {
        "Currency", "Fragment", "Scarab", "DivinationCard", "Essence",
        "Fossil", "Resonator", "Oil", "DeliriumOrb", "Tattoo",
        "Omen", "Runegraft", "AllflameEmber", "Artifact",
        "Thread", "Astrolabe"
    };

    private static readonly string[] StashTypes =
    {
        "UniqueWeapon", "UniqueArmour", "UniqueAccessory", "UniqueFlask",
        "UniqueJewel", "UniqueTincture", "UniqueRelic", "UniqueMap",
        "Map", "BlightedMap", "BlightRavagedMap", "SkillGem",
        "Invitation", "Beast", "Wombgift", "IncursionTemple",
        "Viscera", "Corpse"
    };

    private static readonly Regex IconPathRegex = new(@"/image/([^/]+)/", RegexOptions.Compiled);
    private static readonly Regex ArtFieldRegex = new("\"f\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

    private readonly HttpClient _http;
    private readonly object _indexLock = new();
    private string _cacheDir = "";
    private volatile bool _isUpdating;
    private volatile bool _disposed;

    // Indexed lookup tables (swapped atomically under _indexLock)
    private Dictionary<string, List<NinjaPriceItem>> _byIconKey = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, List<NinjaPriceItem>> _byName = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, List<NinjaPriceItem>> _byBaseType = new(StringComparer.OrdinalIgnoreCase);
    private List<NinjaPriceItem> _allItems = new();

    // Per-entity short cache to avoid re-scanning components every frame (cleared on price update)
    private readonly ConcurrentDictionary<long, (double CacheSec, ItemPriceResult Result)> _entityCache = new();

    public List<string> AvailableLeagues { get; private set; } = new() { "Auto", "Standard", "Hardcore" };
    public string ActiveLeague { get; private set; } = "Standard";
    public double DivineOrbChaos { get; private set; } = 150.0;
    public DateTime LastUpdatedUtc { get; private set; } = DateTime.MinValue;
    public string LastStatus { get; private set; } = "Idle";
    public int IndexedItemCount => _allItems.Count;
    public bool IsUpdating => _isUpdating;

    public NinjaPriceService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "DeathRecap-ExileApi/2.0");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
    }

    public void Initialize(string configDir)
    {
        _cacheDir = Path.Combine(configDir, "ninja_cache");
        try { Directory.CreateDirectory(_cacheDir); } catch { /* ignore */ }
    }

    public void TickAutoRefresh(GameController gc, DeathRecapSettings settings)
    {
        if (_disposed || _isUpdating) return;

        var targetLeague = ResolveTargetLeague(gc, settings.NinjaLeague.Value);
        if (string.IsNullOrWhiteSpace(targetLeague)) return;

        // First load disk cache if league changed or empty
        if (!string.Equals(targetLeague, ActiveLeague, StringComparison.OrdinalIgnoreCase) || _allItems.Count == 0)
        {
            ActiveLeague = targetLeague;
            TryLoadDiskCache(targetLeague);
        }

        int intervalMin = Math.Clamp(settings.NinjaRefreshMinutes.Value, 2, 120);
        if ((DateTime.UtcNow - LastUpdatedUtc).TotalMinutes >= intervalMin)
        {
            TriggerRefreshAsync(targetLeague, settings);
        }
    }

    public void ForceRefresh(GameController gc, DeathRecapSettings settings)
    {
        if (_disposed || _isUpdating) return;
        var targetLeague = ResolveTargetLeague(gc, settings.NinjaLeague.Value);
        if (string.IsNullOrWhiteSpace(targetLeague)) targetLeague = "Standard";
        ActiveLeague = targetLeague;
        TriggerRefreshAsync(targetLeague, settings);
    }

    public string ResolveTargetLeague(GameController gc, string configuredLeague)
    {
        if (!string.IsNullOrWhiteSpace(configuredLeague) &&
            !configuredLeague.Equals("Auto", StringComparison.OrdinalIgnoreCase))
            return configuredLeague;

        var raw = SafeExileApi.GetLeagueName(gc);
        if (string.IsNullOrWhiteSpace(raw))
        {
            // Fall back to first known economy league if available
            var first = AvailableLeagues.FirstOrDefault(l => !l.Equals("Auto", StringComparison.OrdinalIgnoreCase));
            return string.IsNullOrWhiteSpace(first) ? "Standard" : first;
        }

        // Map SSF / Ruthless variants to trade economy league so prices still work
        var cleaned = raw.Trim();
        if (cleaned.StartsWith("SSF ", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[4..].Trim();
        if (cleaned.StartsWith("HC SSF ", StringComparison.OrdinalIgnoreCase))
            cleaned = "Hardcore " + cleaned[7..].Trim();
        if (cleaned.StartsWith("Ruthless ", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[9..].Trim();
        if (cleaned.Equals("SSF Standard", StringComparison.OrdinalIgnoreCase))
            cleaned = "Standard";
        if (cleaned.Equals("SSF Hardcore", StringComparison.OrdinalIgnoreCase))
            cleaned = "Hardcore";

        return cleaned;
    }

    private void TriggerRefreshAsync(string league, DeathRecapSettings settings)
    {
        if (_isUpdating || _disposed) return;
        _isUpdating = true;
        LastStatus = Loc.T($"Updating {league}...", $"Обновляю цены ({league})...");

        Task.Run(async () =>
        {
            try
            {
                await RefreshLeagueListAsync(settings);

                // If Auto and game league wasn't available yet, pick first active economy league
                var effectiveLeague = league;
                if (settings.NinjaLeague.Value.Equals("Auto", StringComparison.OrdinalIgnoreCase) &&
                    effectiveLeague.Equals("Standard", StringComparison.OrdinalIgnoreCase) &&
                    AvailableLeagues.Count > 1)
                {
                    var liveFirst = AvailableLeagues.FirstOrDefault(l =>
                        !l.Equals("Auto", StringComparison.OrdinalIgnoreCase) &&
                        !l.Equals("Standard", StringComparison.OrdinalIgnoreCase) &&
                        !l.Equals("Hardcore", StringComparison.OrdinalIgnoreCase));
                    // Keep Standard if player is actually on Standard; switch only if game league was unknown
                    if (!string.IsNullOrEmpty(liveFirst) && _allItems.Count == 0)
                        effectiveLeague = liveFirst;
                }

                var items = new List<NinjaPriceItem>(4000);
                double divineChaos = DivineOrbChaos > 1 ? DivineOrbChaos : 150.0;
                var encodedLeague = Uri.EscapeDataString(effectiveLeague);

                // 1. Exchange overview endpoints (Currency, Fragment, Scarab, DivinationCard, Essence, Fossil, Oil, etc.)
                foreach (var exType in ExchangeTypes)
                {
                    if (_disposed) return;
                    var url = $"https://poe.ninja/poe1/api/economy/exchange/current/overview?league={encodedLeague}&type={exType}";
                    var json = await FetchStringSafeAsync(url);
                    if (string.IsNullOrEmpty(json)) continue;

                    ParseExchangeOverview(json, exType, items, ref divineChaos);
                }

                // 2. Stash item overview endpoints (Uniques, Maps, SkillGems, Invitations, Beasts)
                foreach (var stType in StashTypes)
                {
                    if (_disposed) return;
                    var url = $"https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={encodedLeague}&type={stType}";
                    var json = await FetchStringSafeAsync(url);
                    if (string.IsNullOrEmpty(json)) continue;

                    ParseStashOverview(json, stType, items);
                }

                // Always make sure Chaos Orb itself is indexed as 1c
                if (!items.Any(i => i.Name.Equals("Chaos Orb", StringComparison.OrdinalIgnoreCase)))
                {
                    items.Add(new NinjaPriceItem
                    {
                        Name = "Chaos Orb",
                        Category = "Currency",
                        IconKey = "2ditems/currency/currencyrerollrare",
                        ChaosValue = 1.0
                    });
                }

                if (items.Count > 20)
                {
                    ActiveLeague = effectiveLeague;
                    DivineOrbChaos = divineChaos > 1 ? divineChaos : 150.0;
                    LastUpdatedUtc = DateTime.UtcNow;
                    RebuildIndices(items);
                    SaveDiskCache(effectiveLeague, items, DivineOrbChaos);
                    LastStatus = Loc.T(
                        $"OK ({effectiveLeague}: {items.Count} items, 1 div = {DivineOrbChaos:F0}c)",
                        $"ОК ({effectiveLeague}: {items.Count} поз., 1 див = {DivineOrbChaos:F0}c)");
                }
                else
                {
                    LastStatus = Loc.T(
                        $"No data for '{effectiveLeague}' (check league/network)",
                        $"Нет данных для «{effectiveLeague}» (проверь лигу/сеть)");
                    // Still bump LastUpdatedUtc slightly back so we retry in 2 min instead of spamming every tick
                    LastUpdatedUtc = DateTime.UtcNow.AddMinutes(-Math.Max(0, settings.NinjaRefreshMinutes.Value - 2));
                }
            }
            catch (Exception ex)
            {
                LastStatus = Loc.T($"Error: {ex.Message}", $"Ошибка: {ex.Message}");
                LastUpdatedUtc = DateTime.UtcNow.AddMinutes(-Math.Max(0, settings.NinjaRefreshMinutes.Value - 2));
            }
            finally
            {
                _isUpdating = false;
            }
        });
    }

    private async Task RefreshLeagueListAsync(DeathRecapSettings settings)
    {
        var json = await FetchStringSafeAsync("https://poe.ninja/poe1/api/data/index-state");
        if (string.IsNullOrEmpty(json)) return;

        try
        {
            var root = JObject.Parse(json);
            var arr = root["economyLeagues"] as JArray;
            if (arr == null || arr.Count == 0) return;

            var list = new List<string> { "Auto" };
            foreach (var l in arr)
            {
                var name = l?["name"]?.ToString();
                if (!string.IsNullOrWhiteSpace(name) && !list.Contains(name, StringComparer.OrdinalIgnoreCase))
                    list.Add(name);
            }
            AvailableLeagues = list;
            settings.NinjaLeague.Values = list;
        }
        catch { /* ignore */ }
    }

    private async Task<string> FetchStringSafeAsync(string url)
    {
        try
        {
            using var resp = await _http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsStringAsync();
        }
        catch
        {
            return null;
        }
    }

    private static void ParseExchangeOverview(string json, string category, List<NinjaPriceItem> target, ref double divineChaos)
    {
        try
        {
            var root = JObject.Parse(json);

            // Check divine rate in core.rates.divine (divines per 1 chaos -> invert)
            var rateDiv = root["core"]?["rates"]?["divine"]?.Value<double>() ?? 0;
            if (rateDiv > 0.0001 && rateDiv < 1.0)
                divineChaos = 1.0 / rateDiv;

            var itemMeta = new Dictionary<string, (string Name, string IconKey, string Cat)>(StringComparer.OrdinalIgnoreCase);
            if (root["items"] is JArray itemsArr)
            {
                foreach (var it in itemsArr)
                {
                    var id = it?["id"]?.ToString();
                    var name = it?["name"]?.ToString();
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)) continue;
                    var img = it?["image"]?.ToString();
                    var cat = it?["category"]?.ToString();
                    itemMeta[id] = (name, DecodeNinjaIconToKey(img), string.IsNullOrWhiteSpace(cat) ? category : cat);
                }
            }

            if (root["lines"] is JArray linesArr)
            {
                foreach (var ln in linesArr)
                {
                    var id = ln?["id"]?.ToString();
                    var val = ln?["primaryValue"]?.Value<double>() ?? 0;
                    if (string.IsNullOrWhiteSpace(id) || val <= 0) continue;

                    if (id.Equals("divine", StringComparison.OrdinalIgnoreCase) && val > 5)
                        divineChaos = val;

                    if (itemMeta.TryGetValue(id, out var meta))
                    {
                        target.Add(new NinjaPriceItem
                        {
                            Name = meta.Name,
                            Category = meta.Cat,
                            IconKey = meta.IconKey,
                            ChaosValue = val
                        });
                    }
                }
            }
        }
        catch { /* ignore malformed category */ }
    }

    private static void ParseStashOverview(string json, string category, List<NinjaPriceItem> target)
    {
        try
        {
            var root = JObject.Parse(json);
            if (root["lines"] is not JArray linesArr) return;

            foreach (var ln in linesArr)
            {
                var name = ln?["name"]?.ToString() ?? "";
                var chaosVal = ln?["chaosValue"]?.Value<double>() ?? 0;
                if (string.IsNullOrWhiteSpace(name) || chaosVal <= 0) continue;

                // Skip relic/foil duplicates if normal exists, or keep variant
                var item = new NinjaPriceItem
                {
                    Name = name,
                    BaseType = ln?["baseType"]?.ToString() ?? "",
                    Category = category,
                    IconKey = DecodeNinjaIconToKey(ln?["icon"]?.ToString()),
                    ChaosValue = chaosVal,
                    Links = ln?["links"]?.Value<int>() ?? 0,
                    MapTier = ln?["mapTier"]?.Value<int>() ?? 0,
                    GemLevel = ln?["gemLevel"]?.Value<int>() ?? 0,
                    GemQuality = ln?["gemQuality"]?.Value<int>() ?? 0,
                    Corrupted = ln?["corrupted"]?.Value<bool>() ?? false,
                    Variant = ln?["variant"]?.ToString() ?? ""
                };
                target.Add(item);
            }
        }
        catch { /* ignore malformed category */ }
    }

    private void RebuildIndices(List<NinjaPriceItem> items)
    {
        var byIcon = new Dictionary<string, List<NinjaPriceItem>>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, List<NinjaPriceItem>>(StringComparer.OrdinalIgnoreCase);
        var byBase = new Dictionary<string, List<NinjaPriceItem>>(StringComparer.OrdinalIgnoreCase);

        foreach (var it in items)
        {
            if (!string.IsNullOrEmpty(it.IconKey))
            {
                if (!byIcon.TryGetValue(it.IconKey, out var lst)) byIcon[it.IconKey] = lst = new List<NinjaPriceItem>();
                lst.Add(it);
            }
            if (!string.IsNullOrEmpty(it.Name))
            {
                if (!byName.TryGetValue(it.Name, out var lst)) byName[it.Name] = lst = new List<NinjaPriceItem>();
                lst.Add(it);
            }
            if (!string.IsNullOrEmpty(it.BaseType))
            {
                if (!byBase.TryGetValue(it.BaseType, out var lst)) byBase[it.BaseType] = lst = new List<NinjaPriceItem>();
                lst.Add(it);
            }
        }

        lock (_indexLock)
        {
            _allItems = items;
            _byIconKey = byIcon;
            _byName = byName;
            _byBaseType = byBase;
        }
        _entityCache.Clear();
    }

    /// <summary>
    /// Evaluates a PoE inventory/stash Entity against the loaded poe.ninja index.
    /// Cached per entity address for 1.5 seconds for near-zero Render() CPU impact.
    /// </summary>
    public ItemPriceResult GetItemPrice(GameController gc, Entity entity, double nowSec)
    {
        if (entity == null || !entity.IsValid || _allItems.Count == 0)
            return default;

        var addr = entity.Address;
        if (addr != 0 && _entityCache.TryGetValue(addr, out var cached) && nowSec - cached.CacheSec < 1.5)
            return cached.Result;

        var res = EvaluateEntityPriceUncached(gc, entity);
        if (addr != 0)
        {
            if (_entityCache.Count > 1500) _entityCache.Clear();
            _entityCache[addr] = (nowSec, res);
        }
        return res;
    }

    private ItemPriceResult EvaluateEntityPriceUncached(GameController gc, Entity entity)
    {
        try
        {
            int stackSize = SafeExileApi.GetStackSize(entity);
            var baseComp = entity.GetComponent<Base>();
            var modsComp = entity.GetComponent<Mods>();
            var rarity = modsComp?.ItemRarity ?? ItemRarity.Normal;
            var baseName = baseComp?.Name ?? "";
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = SafeExileApi.GetBaseItemTypeName(gc, entity);

            var uniqueName = rarity == ItemRarity.Unique ? SafeExileApi.GetUniqueName(modsComp) : "";
            var rawIcon = SafeExileApi.GetItemResourcePath(entity);
            var iconKey = NormalizeGameResourcePath(rawIcon);
            int links = SafeExileApi.GetLargestLinkSize(entity);
            int mapTier = SafeExileApi.GetMapTier(entity);
            var (isGem, gemLvl, gemQual, gemCorr) = SafeExileApi.GetGemInfo(entity);
            var path = entity.Path ?? entity.Metadata ?? "";

            // Skip plain rare/magic gear (we only price currency, scarabs, fragments, cards, uniques, gems, maps, viscera, corpses, stackables)
            bool isSpecialCommodity = path.Contains("/Currency/", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/MapFragments/", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/DivinationCards/", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/Maps/", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/Gems/", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/AtlasInvitations/", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/Viscera/", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/Corpse", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/Wombgift", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/Incursion/", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/Thread", StringComparison.OrdinalIgnoreCase) ||
                                      path.Contains("/Astrolabe", StringComparison.OrdinalIgnoreCase) ||
                                      iconKey.Contains("/viscera/", StringComparison.OrdinalIgnoreCase) ||
                                      stackSize > 1;

            if (!isSpecialCommodity && rarity != ItemRarity.Unique && !isGem && mapTier == 0)
                return default;

            NinjaPriceItem best = null;
            lock (_indexLock)
            {
                // 1. Skill Gems (match by name/icon + level/quality/corrupted)
                if (isGem)
                {
                    best = FindBestGem(baseName, iconKey, gemLvl, gemQual, gemCorr);
                }
                // 2. Maps (match by name/icon + tier)
                else if (mapTier > 0 || path.Contains("/Maps/", StringComparison.OrdinalIgnoreCase))
                {
                    best = FindBestMap(rarity == ItemRarity.Unique ? uniqueName : baseName, baseName, iconKey, mapTier, rarity == ItemRarity.Unique);
                }
                // 3. Unique items (match by unique name first, then unique art iconKey + links)
                else if (rarity == ItemRarity.Unique)
                {
                    best = FindBestUnique(uniqueName, baseName, iconKey, links);
                }
                // 4. Commodities (Currency, Scarabs, Fragments, Essences, Fossils, Oils, Divination Cards, Tattoos, Omens)
                else
                {
                    best = FindBestCommodity(baseName, iconKey, path);
                }
            }

            if (best == null || best.ChaosValue <= 0)
                return default;

            double totalChaos = best.ChaosValue * stackSize;
            double divRate = DivineOrbChaos > 1 ? DivineOrbChaos : 150.0;
            return new ItemPriceResult
            {
                Found = true,
                UnitChaos = best.ChaosValue,
                TotalChaos = totalChaos,
                TotalDivines = totalChaos / divRate,
                StackSize = stackSize,
                MatchedName = best.Name,
                Category = best.Category
            };
        }
        catch
        {
            return default;
        }
    }

    private NinjaPriceItem FindBestCommodity(string name, string iconKey, string entityPath)
    {
        // First exact English name match (handles Divination Cards which all share one generic icon!)
        if (!string.IsNullOrEmpty(name) && _byName.TryGetValue(name, out var byN) && byN.Count > 0)
            return byN.OrderByDescending(x => x.ChaosValue).First();

        // For Divination Cards, generic icon "2ditems/divination/inventoryicon" is shared by ALL cards -> don't match by icon!
        bool isGenericDivIcon = iconKey.Contains("divination/inventoryicon", StringComparison.OrdinalIgnoreCase) ||
                                entityPath.Contains("DivinationCards", StringComparison.OrdinalIgnoreCase);

        if (!isGenericDivIcon && !string.IsNullOrEmpty(iconKey) && _byIconKey.TryGetValue(iconKey, out var byI) && byI.Count > 0)
        {
            // Prefer non-unique commodity categories
            var nonUnique = byI.Where(x => !x.Category.StartsWith("Unique", StringComparison.OrdinalIgnoreCase)).ToList();
            if (nonUnique.Count == 1) return nonUnique[0];
            if (nonUnique.Count > 1) return nonUnique.OrderBy(x => x.ChaosValue).First();
        }
        return null;
    }

    private NinjaPriceItem FindBestUnique(string uniqueName, string baseName, string iconKey, int links)
    {
        List<NinjaPriceItem> candidates = null;
        if (!string.IsNullOrEmpty(uniqueName) && _byName.TryGetValue(uniqueName, out var byN))
            candidates = byN.Where(x => x.Category.StartsWith("Unique", StringComparison.OrdinalIgnoreCase)).ToList();

        if ((candidates == null || candidates.Count == 0) && !string.IsNullOrEmpty(iconKey) && _byIconKey.TryGetValue(iconKey, out var byI))
        {
            candidates = byI.Where(x => x.Category.StartsWith("Unique", StringComparison.OrdinalIgnoreCase)).ToList();
            // Avoid wrong guess if multiple completely different uniques share the exact same icon (e.g. generic ring/jewel art)
            var distinctNames = candidates.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).Count();
            if (distinctNames > 1 && string.IsNullOrEmpty(uniqueName))
                return null;
        }

        if (candidates == null || candidates.Count == 0) return null;

        int targetLinks = links >= 6 ? 6 : (links == 5 ? 5 : 0);
        var linkMatch = candidates.Where(c => c.Links == targetLinks).ToList();
        if (linkMatch.Count > 0) candidates = linkMatch;
        else
        {
            var zeroLinks = candidates.Where(c => c.Links == 0).ToList();
            if (zeroLinks.Count > 0) candidates = zeroLinks;
        }

        // Prefer non-mutated / standard variant (lowest reliable price to avoid 500-div foil/alt-art false positives)
        return candidates
            .OrderBy(c => string.IsNullOrEmpty(c.Variant) ? 0 : 1)
            .ThenBy(c => c.ChaosValue)
            .First();
    }

    private NinjaPriceItem FindBestMap(string name, string baseName, string iconKey, int mapTier, bool isUnique)
    {
        List<NinjaPriceItem> candidates = null;
        if (!string.IsNullOrEmpty(name) && _byName.TryGetValue(name, out var byN))
            candidates = byN.Where(x => x.Category.Contains("Map", StringComparison.OrdinalIgnoreCase)).ToList();

        if ((candidates == null || candidates.Count == 0) && !string.IsNullOrEmpty(baseName) && _byBaseType.TryGetValue(baseName, out var byB))
            candidates = byB.Where(x => x.Category.Contains("Map", StringComparison.OrdinalIgnoreCase)).ToList();

        if ((candidates == null || candidates.Count == 0) && !string.IsNullOrEmpty(iconKey) && _byIconKey.TryGetValue(iconKey, out var byI))
            candidates = byI.Where(x => x.Category.Contains("Map", StringComparison.OrdinalIgnoreCase)).ToList();

        if (candidates == null || candidates.Count == 0) return null;

        if (isUnique)
        {
            var u = candidates.Where(c => c.Category.Equals("UniqueMap", StringComparison.OrdinalIgnoreCase)).ToList();
            if (u.Count > 0) candidates = u;
        }

        if (mapTier > 0)
        {
            var exactTier = candidates.Where(c => c.MapTier == mapTier).ToList();
            if (exactTier.Count > 0) candidates = exactTier;
        }

        return candidates.OrderBy(c => c.ChaosValue).First();
    }

    private NinjaPriceItem FindBestGem(string name, string iconKey, int level, int quality, bool corrupted)
    {
        List<NinjaPriceItem> candidates = null;
        if (!string.IsNullOrEmpty(name) && _byName.TryGetValue(name, out var byN))
            candidates = byN.Where(x => x.Category == "SkillGem").ToList();

        if ((candidates == null || candidates.Count == 0) && !string.IsNullOrEmpty(iconKey) && _byIconKey.TryGetValue(iconKey, out var byI))
            candidates = byI.Where(x => x.Category == "SkillGem").ToList();

        if (candidates == null || candidates.Count == 0) return null;

        // Match closest gem level, quality and corrupted flag
        return candidates
            .OrderBy(c => Math.Abs(c.GemLevel - level) * 10 + (c.Corrupted == corrupted ? 0 : 5) + Math.Abs(c.GemQuality - quality) / 5)
            .ThenBy(c => c.ChaosValue)
            .First();
    }

    public double GetCurrencyChaosPrice(string englishName, double fallbackChaos = 1.0)
    {
        if (string.IsNullOrWhiteSpace(englishName)) return fallbackChaos;
        if (englishName.Equals("Chaos Orb", StringComparison.OrdinalIgnoreCase)) return 1.0;
        if (englishName.Equals("Divine Orb", StringComparison.OrdinalIgnoreCase)) return DivineOrbChaos;
        lock (_indexLock)
        {
            if (_byName.TryGetValue(englishName, out var list) && list.Count > 0)
                return list[0].ChaosValue;
        }
        return fallbackChaos;
    }

    public List<NinjaPriceItem> SearchItems(string query, int limit = 30)
    {
        lock (_indexLock)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return _allItems
                    .Where(x => x.Category == "Currency" || x.Category == "Scarab" || x.Category == "Fragments")
                    .OrderByDescending(x => x.ChaosValue)
                    .Take(limit)
                    .ToList();
            }
            var q = query.Trim();
            return _allItems
                .Where(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            x.BaseType.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            x.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.ChaosValue)
                .Take(limit)
                .ToList();
        }
    }

    public string FormatCompactPrice(double chaosValue)
    {
        double divRate = DivineOrbChaos > 1 ? DivineOrbChaos : 150.0;
        if (chaosValue >= divRate * 0.95)
            return $"{chaosValue / divRate:F1}d";
        if (chaosValue >= 100)
            return $"{chaosValue:F0}c";
        if (chaosValue >= 10)
            return $"{chaosValue:F0}c";
        if (chaosValue >= 1)
            return $"{chaosValue:F1}c";
        return $"{chaosValue:F2}c";
    }

    public static string DecodeNinjaIconToKey(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        try
        {
            var m = IconPathRegex.Match(url);
            if (!m.Success) return "";
            var b64 = m.Groups[1].Value.Replace('-', '+').Replace('_', '/');
            int pad = (4 - b64.Length % 4) % 4;
            if (pad > 0) b64 += new string('=', pad);
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
            var fm = ArtFieldRegex.Match(decoded);
            if (!fm.Success) return "";
            return NormalizeGameResourcePath(fm.Groups[1].Value);
        }
        catch
        {
            return "";
        }
    }

    public static string NormalizeGameResourcePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var p = path.Replace('\\', '/').Trim().ToLowerInvariant();
        if (p.StartsWith("art/")) p = p[4..];
        if (p.EndsWith(".dds")) p = p[..^4];
        if (p.EndsWith(".png")) p = p[..^4];
        return p;
    }

    private string GetCacheFilePath(string league)
    {
        var safe = string.Concat(league.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return Path.Combine(_cacheDir, $"ninja_{safe}.json");
    }

    private void TryLoadDiskCache(string league)
    {
        try
        {
            var path = GetCacheFilePath(league);
            if (!File.Exists(path)) return;
            var cache = JsonConvert.DeserializeObject<NinjaDiskCache>(File.ReadAllText(path));
            if (cache?.Items != null && cache.Items.Count > 0)
            {
                DivineOrbChaos = cache.DivineChaos > 1 ? cache.DivineChaos : 150.0;
                LastUpdatedUtc = cache.UpdatedUtc;
                RebuildIndices(cache.Items);
                LastStatus = Loc.T(
                    $"Cached ({league}: {cache.Items.Count} items, 1 div = {DivineOrbChaos:F0}c)",
                    $"Из кэша ({league}: {cache.Items.Count} поз., 1 див = {DivineOrbChaos:F0}c)");
            }
        }
        catch { /* ignore corrupt cache */ }
    }

    private void SaveDiskCache(string league, List<NinjaPriceItem> items, double divineChaos)
    {
        try
        {
            Directory.CreateDirectory(_cacheDir);
            var cache = new NinjaDiskCache
            {
                League = league,
                UpdatedUtc = DateTime.UtcNow,
                DivineChaos = divineChaos,
                Items = items
            };
            File.WriteAllText(GetCacheFilePath(league), JsonConvert.SerializeObject(cache));
        }
        catch { /* ignore */ }
    }

    public void Dispose()
    {
        _disposed = true;
        try { _http.Dispose(); } catch { /* ignore */ }
    }
}
