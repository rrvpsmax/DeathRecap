using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace DeathRecap;

public class MapRunRecord
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string CharacterName { get; set; } = "";
    public string AreaName { get; set; } = "";
    public int AreaLevel { get; set; }
    public uint AreaHash { get; set; }
    public double DurationSec { get; set; }
    public int StartLevel { get; set; }
    public int EndLevel { get; set; }
    public long GrossXpGained { get; set; }
    public long XpLostToDeaths { get; set; }
    public long NetXp => GrossXpGained - XpLostToDeaths;
    public double GrossLevelPct { get; set; }
    public double NetLevelPct { get; set; }
    public int Deaths { get; set; }

    public double NetPctPerHour => DurationSec >= 5 ? NetLevelPct / (DurationSec / 3600.0) : 0;
    public double GrossPctPerHour => DurationSec >= 5 ? GrossLevelPct / (DurationSec / 3600.0) : 0;
    public double NetMillionsPerHour => DurationSec >= 5 ? (NetXp / 1_000_000.0) / (DurationSec / 3600.0) : 0;
}

public class XpTracker
{
    // Official Path of Exile cumulative XP table for levels 1..100
    private static readonly long[] LevelXp =
    {
        0,
        0, 525, 1760, 3781, 7184, 12186, 19324, 29377, 43181, 61693,
        85990, 117506, 157384, 207736, 269997, 346462, 439268, 551295, 685171, 843709,
        1030734, 1249629, 1504995, 1800847, 2142652, 2535122, 2984677, 3496798, 4080655, 4742836,
        5490247, 6334393, 7283446, 8384398, 9541110, 10874351, 12361842, 14018289, 15859432, 17905634,
        20171471, 22679999, 25456123, 28517857, 31897771, 35621447, 39721017, 44225461, 49176560, 54607467,
        60565335, 67094245, 74247659, 82075627, 90631041, 99984974, 110197515, 121340161, 133497202, 146749362,
        161191120, 176922628, 194049893, 212684946, 232956711, 255001620, 278952403, 304972236, 333233648, 363906163,
        397194041, 433312945, 472476370, 514937180, 560961898, 610815862, 664824416, 723298169, 786612664, 855129128,
        929261318, 1009443795, 1096169525, 1189918242, 1291270350, 1400795257, 1519130326, 1646943474, 1784977296, 1934009687,
        2094900291, 2268549086, 2455921256, 2658074992, 2876116901, 3111280300, 3364828162, 3638186694, 3932818530, 4250334444
    };

    private string _storagePath = "";
    private readonly List<MapRunRecord> _runs = new();

    // Session tracking
    public double SessionStartSec { get; private set; }
    public double SessionActiveSec { get; private set; }
    public long SessionGrossXp { get; private set; }
    public long SessionLostXp { get; private set; }
    public int SessionDeaths { get; private set; }
    public int CurrentLevel { get; private set; } = 1;
    public long CurrentXp { get; private set; }
    public double CurrentLevelPct { get; private set; }

    // Current map run
    public MapRunRecord ActiveRun { get; private set; }
    private bool _inCombatMap;
    private double _lastTickSec;
    private long _lastXp = -1;
    private int _lastLevel = -1;
    private double _lastMeaningfulXpSec;
    private long _xpAtStallCheck;
    public bool LowXpAlert { get; private set; }

    public IReadOnlyList<MapRunRecord> Runs => _runs;

    public void Initialize(string configDir)
    {
        _storagePath = Path.Combine(configDir, "xp_runs.json");
        Load();
    }

    public void ResetSession(double nowSec)
    {
        SessionStartSec = nowSec;
        SessionActiveSec = 0;
        SessionGrossXp = 0;
        SessionLostXp = 0;
        SessionDeaths = 0;
        LowXpAlert = false;
    }

    public void ClearHistory()
    {
        _runs.Clear();
        Save();
    }

    public void OnAreaChange(string charName, string areaName, int areaLevel, uint areaHash, bool isCombatMap, double nowSec)
    {
        LowXpAlert = false;
        _inCombatMap = isCombatMap;
        _lastTickSec = nowSec;

        if (!isCombatMap)
            return;

        // Re-entering the SAME map via portal -> continue active run!
        if (ActiveRun != null && ActiveRun.AreaHash == areaHash && areaHash != 0)
        {
            _lastMeaningfulXpSec = nowSec;
            return;
        }

        // Entering a DIFFERENT combat map -> finalize previous run first
        FinalizeActiveRun();

        ActiveRun = new MapRunRecord
        {
            Timestamp = DateTime.Now,
            CharacterName = charName,
            AreaName = areaName,
            AreaLevel = areaLevel,
            AreaHash = areaHash,
            StartLevel = CurrentLevel,
            EndLevel = CurrentLevel,
        };
        _lastMeaningfulXpSec = nowSec;
        _xpAtStallCheck = CurrentXp;
    }

    public void Update(int level, uint rawXp, bool isCombatMap, double nowSec, int stallSeconds)
    {
        if (level < 1 || level > 100) return;

        long xp = rawXp;
        CurrentLevel = level;
        CurrentXp = xp;
        CurrentLevelPct = CalcLevelPct(level, xp);

        if (SessionStartSec <= 0)
            SessionStartSec = nowSec;

        double dt = _lastTickSec > 0 ? Math.Clamp(nowSec - _lastTickSec, 0, 2.0) : 0;
        _lastTickSec = nowSec;

        if (isCombatMap)
            SessionActiveSec += dt;

        if (_lastXp < 0 || _lastLevel < 0)
        {
            _lastXp = xp;
            _lastLevel = level;
            _lastMeaningfulXpSec = nowSec;
            _xpAtStallCheck = xp;
            return;
        }

        long delta = xp - _lastXp;
        // Guard against character switch (huge jump)
        if (Math.Abs(level - _lastLevel) > 1)
        {
            _lastXp = xp;
            _lastLevel = level;
            return;
        }

        if (delta > 0)
        {
            SessionGrossXp += delta;
            if (isCombatMap && ActiveRun != null)
            {
                ActiveRun.GrossXpGained += delta;
                ActiveRun.EndLevel = level;
                UpdateRunPercentages(ActiveRun, level);
            }
        }
        else if (delta < 0)
        {
            long lost = -delta;
            SessionLostXp += lost;
            SessionDeaths++;
            if (ActiveRun != null)
            {
                ActiveRun.XpLostToDeaths += lost;
                ActiveRun.Deaths++;
                UpdateRunPercentages(ActiveRun, level);
            }
        }

        if (isCombatMap && ActiveRun != null)
        {
            ActiveRun.DurationSec += dt;
            UpdateRunPercentages(ActiveRun, level);

            // Detect "map is mostly cleared / low XP stall"
            long xpPerLvl = XpNeededForLevel(level);
            long minGain = Math.Max(1000, xpPerLvl / 2000); // 0.05% of level
            if (xp - _xpAtStallCheck >= minGain)
            {
                _xpAtStallCheck = xp;
                _lastMeaningfulXpSec = nowSec;
                LowXpAlert = false;
            }
            else if (ActiveRun.DurationSec >= 45 && nowSec - _lastMeaningfulXpSec >= Math.Max(15, stallSeconds))
            {
                LowXpAlert = true;
            }
        }
        else
        {
            LowXpAlert = false;
        }

        _lastXp = xp;
        _lastLevel = level;
    }

    public void FinalizeActiveRun()
    {
        if (ActiveRun == null) return;
        if (ActiveRun.DurationSec >= 15 && (ActiveRun.GrossXpGained > 0 || ActiveRun.Deaths > 0))
        {
            _runs.Insert(0, ActiveRun);
            while (_runs.Count > 150)
                _runs.RemoveAt(_runs.Count - 1);
            Save();
        }
        ActiveRun = null;
    }

    public double GetSessionNetPctPerHour()
    {
        if (SessionActiveSec < 15 || CurrentLevel >= 100) return 0;
        long needed = XpNeededForLevel(CurrentLevel);
        double netPct = (double)(SessionGrossXp - SessionLostXp) / needed * 100.0;
        return netPct / (SessionActiveSec / 3600.0);
    }

    public double GetSessionGrossPctPerHour()
    {
        if (SessionActiveSec < 15 || CurrentLevel >= 100) return 0;
        long needed = XpNeededForLevel(CurrentLevel);
        double grossPct = (double)SessionGrossXp / needed * 100.0;
        return grossPct / (SessionActiveSec / 3600.0);
    }

    public double GetSessionNetMillionsPerHour()
    {
        if (SessionActiveSec < 15) return 0;
        return ((SessionGrossXp - SessionLostXp) / 1_000_000.0) / (SessionActiveSec / 3600.0);
    }

    public string GetEtaToNextLevel()
    {
        if (CurrentLevel >= 100) return Loc.T("MAX", "МАКС");
        double pctPerHour = GetSessionNetPctPerHour();
        if (pctPerHour <= 0.05) return "--";
        double remPct = Math.Max(0, 100.0 - CurrentLevelPct);
        double hours = remPct / pctPerHour;
        if (hours > 99) return Loc.T(">99h", ">99ч");
        var ts = TimeSpan.FromHours(hours);
        return ts.TotalHours >= 1
            ? Loc.T($"{(int)ts.TotalHours}h {ts.Minutes:D2}m", $"{(int)ts.TotalHours}ч {ts.Minutes:D2}м")
            : Loc.T($"{ts.Minutes}m {ts.Seconds:D2}s", $"{ts.Minutes}м {ts.Seconds:D2}с");
    }

    public double XpToLevelPct(long xpAmount)
    {
        if (CurrentLevel >= 100) return 0;
        return (double)xpAmount / XpNeededForLevel(CurrentLevel) * 100.0;
    }

    public static long XpNeededForLevel(int level)
    {
        if (level < 1) level = 1;
        if (level >= 100) return 1;
        return Math.Max(1, LevelXp[level + 1] - LevelXp[level]);
    }

    public static double CalcLevelPct(int level, long totalXp)
    {
        if (level >= 100) return 100.0;
        if (level < 1) return 0.0;
        long curFloor = LevelXp[level];
        long needed = XpNeededForLevel(level);
        return Math.Clamp((double)(totalXp - curFloor) / needed * 100.0, 0.0, 100.0);
    }

    private static void UpdateRunPercentages(MapRunRecord run, int refLevel)
    {
        long needed = XpNeededForLevel(refLevel);
        run.GrossLevelPct = (double)run.GrossXpGained / needed * 100.0;
        run.NetLevelPct = (double)run.NetXp / needed * 100.0;
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_storagePath))
            {
                var list = JsonConvert.DeserializeObject<List<MapRunRecord>>(File.ReadAllText(_storagePath));
                if (list != null) _runs.AddRange(list);
            }
        }
        catch { /* ignore */ }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_storagePath)!);
            File.WriteAllText(_storagePath, JsonConvert.SerializeObject(_runs, Formatting.Indented));
        }
        catch { /* ignore */ }
    }
}
