using System;
using System.Collections.Concurrent;
using System.Reflection;
using ExileCore;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.MemoryObjects;

namespace DeathRecap;

/// <summary>
/// Safe reflection-cached accessors for ExileCore properties whose exact shape can vary slightly
/// across ExileApi forks (e.g. ServerData.Latency, ServerData.League, TimeInGame, RenderItem, Stack, Map, Sockets, SkillGem).
/// Guarantees clean compilation while maintaining near-zero runtime overhead.
/// </summary>
public static class SafeExileApi
{
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo> PropCache = new();
    private static readonly ConcurrentDictionary<string, Type> ComponentTypeCache = new(StringComparer.OrdinalIgnoreCase);

    private static object ReadProp(object obj, params string[] names)
    {
        if (obj == null) return null;
        var type = obj.GetType();
        foreach (var name in names)
        {
            var prop = PropCache.GetOrAdd((type, name), key =>
                key.Item1.GetProperty(key.Item2, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase));
            if (prop != null && prop.GetIndexParameters().Length == 0)
            {
                try { return prop.GetValue(obj); }
                catch { return null; }
            }
        }
        return null;
    }

    private static int ReadInt(object obj, params string[] names)
    {
        var val = ReadProp(obj, names);
        if (val == null) return 0;
        try { return Convert.ToInt32(val); }
        catch { return 0; }
    }

    private static double ReadDouble(object obj, params string[] names)
    {
        var val = ReadProp(obj, names);
        if (val == null) return 0;
        try { return Convert.ToDouble(val); }
        catch { return 0; }
    }

    private static bool ReadBool(object obj, params string[] names)
    {
        var val = ReadProp(obj, names);
        if (val == null) return false;
        try { return Convert.ToBoolean(val); }
        catch { return false; }
    }

    private static string ReadString(object obj, params string[] names)
    {
        var val = ReadProp(obj, names);
        return val?.ToString() ?? "";
    }

    private static object GetComponentDynamic(Entity entity, string componentShortName)
    {
        if (entity == null || !entity.IsValid) return null;
        try
        {
            var compType = ComponentTypeCache.GetOrAdd(componentShortName, name =>
            {
                var asm = typeof(Base).Assembly;
                return asm.GetType($"ExileCore.PoEMemory.Components.{name}", throwOnError: false, ignoreCase: true);
            });
            if (compType == null) return null;

            // Entity.GetComponent<T>() or GetComponent(Type)
            var method = typeof(Entity).GetMethod("GetComponent", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Type) }, null);
            if (method != null)
                return method.Invoke(entity, new object[] { compType });

            var generic = typeof(Entity).GetMethod("GetComponent", 1, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            if (generic != null)
                return generic.MakeGenericMethod(compType).Invoke(entity, null);
        }
        catch { /* safe ignore */ }
        return null;
    }

    private static object GetServerData(GameController gc)
    {
        if (gc?.IngameState == null) return null;
        var sd = ReadProp(gc.IngameState, "ServerData");
        if (sd != null) return sd;
        var data = ReadProp(gc.IngameState, "Data");
        return ReadProp(data, "ServerData");
    }

    public static int GetLatencyMs(GameController gc)
    {
        try
        {
            var sd = GetServerData(gc);
            int lat = ReadInt(sd, "Latency", "CurrentLatency");
            if (lat > 0 && lat < 60000) return lat;
        }
        catch { /* safe ignore */ }
        return 0;
    }

    public static string GetLeagueName(GameController gc)
    {
        try
        {
            var sd = GetServerData(gc);
            var league = ReadString(sd, "League");
            if (!string.IsNullOrWhiteSpace(league)) return league.Trim();
        }
        catch { /* safe ignore */ }
        return "";
    }

    public static double GetTimeInGameSec(GameController gc)
    {
        try
        {
            if (gc?.IngameState == null) return 0;
            double t = ReadDouble(gc.IngameState, "TimeInGame", "TimeInGameF");
            if (t > 0) return t;
        }
        catch { /* safe ignore */ }
        return 0;
    }

    public static string GetItemResourcePath(Entity entity)
    {
        try
        {
            var renderItem = GetComponentDynamic(entity, "RenderItem");
            return ReadString(renderItem, "ResourcePath");
        }
        catch { return ""; }
    }

    public static int GetStackSize(Entity entity)
    {
        try
        {
            var stack = GetComponentDynamic(entity, "Stack");
            int sz = ReadInt(stack, "Size");
            return sz > 0 ? sz : 1;
        }
        catch { return 1; }
    }

    public static int GetLargestLinkSize(Entity entity)
    {
        try
        {
            var sockets = GetComponentDynamic(entity, "Sockets");
            return ReadInt(sockets, "LargestLinkSize");
        }
        catch { return 0; }
    }

    public static int GetMapTier(Entity entity)
    {
        try
        {
            var map = GetComponentDynamic(entity, "Map");
            return ReadInt(map, "Tier");
        }
        catch { return 0; }
    }

    public static string GetUniqueName(Mods mods)
    {
        if (mods == null) return "";
        try
        {
            var u = ReadString(mods, "UniqueName");
            return u?.Trim() ?? "";
        }
        catch { return ""; }
    }

    public static (bool IsGem, int Level, int Quality, bool Corrupted) GetGemInfo(Entity entity)
    {
        try
        {
            var gem = GetComponentDynamic(entity, "SkillGem");
            if (gem == null) return (false, 0, 0, false);
            int level = ReadInt(gem, "Level");
            if (level <= 0) return (false, 0, 0, false);
            var qual = entity.GetComponent<Quality>()?.ItemQuality ?? 0;
            var corr = entity.GetComponent<Base>()?.isCorrupted ?? false;
            return (true, level, qual, corr);
        }
        catch { return (false, 0, 0, false); }
    }

    public static string GetBaseItemTypeName(GameController gc, Entity entity)
    {
        try
        {
            var path = entity?.Path ?? entity?.Metadata;
            if (string.IsNullOrWhiteSpace(path)) return "";
            var files = gc?.Files;
            var bit = ReadProp(files, "BaseItemTypes");
            if (bit == null) return "";
            var m = bit.GetType().GetMethod("Translate", new[] { typeof(string) });
            var translated = m?.Invoke(bit, new object[] { path });
            return ReadString(translated, "BaseName");
        }
        catch { return ""; }
    }
}
