using System;
using System.IO;
using System.Linq;

namespace DeathRecap;

public static class Loc
{
    public static bool IsRu { get; private set; }
    public static bool IsGameClientRu { get; private set; }
    public static string DetectedSource { get; private set; } = "default";

    private static DateTime _lastConfigReadUtc = DateTime.MinValue;
    private static bool? _cachedConfigIsRu;

    public static string T(string en, string ru) => IsRu ? ru : en;

    public static void Refresh(string mode, string currentAreaDisplayName = null)
    {
        bool? cfgRu = ReadGameConfigIsRu();
        if (cfgRu.HasValue)
        {
            IsGameClientRu = cfgRu.Value;
            DetectedSource = "production_Config.ini";
        }
        else if (!string.IsNullOrWhiteSpace(currentAreaDisplayName))
        {
            bool hasCyrillic = currentAreaDisplayName.Any(c => (c >= '\u0400' && c <= '\u04FF'));
            IsGameClientRu = hasCyrillic;
            DetectedSource = "area_name";
        }

        if (string.Equals(mode, "Russian", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "RU", StringComparison.OrdinalIgnoreCase))
        {
            IsRu = true;
        }
        else if (string.Equals(mode, "English", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(mode, "EN", StringComparison.OrdinalIgnoreCase))
        {
            IsRu = false;
        }
        else
        {
            IsRu = IsGameClientRu;
        }
    }

    private static bool? ReadGameConfigIsRu()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastConfigReadUtc).TotalSeconds < 10)
            return _cachedConfigIsRu;

        _lastConfigReadUtc = now;
        try
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(docs)) return _cachedConfigIsRu;

            string[] candidates =
            {
                Path.Combine(docs, "My Games", "Path of Exile", "production_Config.ini"),
                Path.Combine(docs, "My Games", "Path of Exile 2", "production_Config.ini"),
            };

            foreach (var path in candidates)
            {
                if (!File.Exists(path)) continue;
                bool inLangSection = false;
                foreach (var rawLine in File.ReadLines(path))
                {
                    var line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                        continue;

                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        inLangSection = string.Equals(line, "[LANGUAGE]", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }

                    if (inLangSection && line.StartsWith("language=", StringComparison.OrdinalIgnoreCase))
                    {
                        var val = line["language=".Length..].Trim().ToLowerInvariant();
                        _cachedConfigIsRu = val.StartsWith("ru");
                        return _cachedConfigIsRu;
                    }
                }
            }
        }
        catch { /* safe ignore */ }

        _cachedConfigIsRu = null;
        return null;
    }
}
