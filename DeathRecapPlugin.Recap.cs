using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using System.Windows.Forms;
using ExileCore.PoEMemory.Components;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using ImGuiNET;

namespace DeathRecap;

public partial class DeathRecapPlugin
{
    private void TickBlackBoxAndCombat(Entity player, Life life, double nowSec, bool isDead, bool modRecap, bool modAlerts)
    {
        var prevSnap = _ringBuffer.Count > 0 ? _ringBuffer[^1] : null;
        var snap = CaptureTickSnapshot(player, life, nowSec, prevSnap);

        // Track friendly defensive minions continuously while alive (not only after death or every 7th tick!)
        if (!isDead)
        {
            if (snap.Defenses.HasSentinelOfRadiance)
            {
                _cachedHasSentinel = true;
                _everSawSentinel = true;
            }
            if (snap.Defenses.HasAnimateGuardianNearby)
            {
                _cachedHasAg = true;
                _everSawAg = true;
            }

            if (nowSec - _lastMinionScanTime >= 0.25)
            {
                _lastMinionScanTime = nowSec;
                var probe = new DefenseSnapshot();
                ScanFriendlyMinions(probe);
                _cachedHasAg = probe.HasAnimateGuardianNearby || snap.Defenses.HasAnimateGuardianNearby;
                _cachedHasSentinel = probe.HasSentinelOfRadiance || snap.Defenses.HasSentinelOfRadiance;
                if (_cachedHasAg) _everSawAg = true;
                if (_cachedHasSentinel) _everSawSentinel = true;
            }

            if (_cachedHasAg) snap.Defenses.HasAnimateGuardianNearby = true;
            if (_cachedHasSentinel) snap.Defenses.HasSentinelOfRadiance = true;
        }
        snap.Defenses.CharacterUsesAnimateGuardian = _everSawAg;
        snap.Defenses.CharacterUsesSentinel = _everSawSentinel;

        _ringBuffer.Add(snap);

        var cutoff = nowSec - Math.Max(3, Settings.HistoryWindowSec.Value);
        while (_ringBuffer.Count > 0 && _ringBuffer[0].TimeSec < cutoff)
            _ringBuffer.RemoveAt(0);
        while (_hitAttackerBuffer.Count > 0 && _hitAttackerBuffer[0].TimeSec < cutoff)
            _hitAttackerBuffer.RemoveAt(0);

        if (modRecap && prevSnap != null && nowSec - _lastHitScanTime >= 0.12)
        {
            var lost = Math.Max(0, prevSnap.Pool - snap.Pool);
            var pctLost = (float)lost / snap.MaxPool * 100f;
            if (pctLost >= 12f || isDead)
            {
                _lastHitScanTime = nowSec;
                CaptureSpikeAttackers(nowSec);
            }
        }

        if (modAlerts && !isDead && Settings.ShowLiveSafetyAlerts.Value && nowSec - _lastSafetyCheckTime >= 0.35)
        {
            _lastSafetyCheckTime = nowSec;
            UpdateLiveSafetyAlerts(snap, nowSec);
        }

        if (modAlerts && !isDead && Settings.ShowLiveDegenAlert.Value)
            UpdateLiveDegenDetector(nowSec, snap);

        if (!modRecap) return;

        if (!isDead)
        {
            _wasAlive = true;
            _recordedCurrentDeath = false;

            if (Settings.RecordNearDeaths.Value &&
                nowSec - _lastNearDeathTime >= Settings.NearDeathCooldownSec.Value &&
                snap.PoolPct <= Settings.NearDeathThresholdPct.Value)
            {
                var hadHealthyPool = _ringBuffer.Any(s => nowSec - s.TimeSec <= 2.5 && s.PoolPct >= 60f);
                if (hadHealthyPool)
                {
                    _lastNearDeathTime = nowSec;
                    PollMapAndAltarMods();
                    var ndRec = BuildDeathRecord(player, life, isNearDeath: true);
                    SaveRecord(ndRec);
                }
            }
        }
        else if (_wasAlive && !_recordedCurrentDeath)
        {
            _recordedCurrentDeath = true;
            _wasAlive = false;
            _liveSafetyWarnings.Clear();
            _activeBombs.Clear();

            PollMapAndAltarMods();
            var deathRec = BuildDeathRecord(player, life, isNearDeath: false);

            // Save Death Spot & Killer Entity IDs for portal re-entry highlight
            _lastDeathAreaHash = GameController.IngameState?.Data?.CurrentAreaHash ?? 0;
            _lastDeathWorldPos = player.PosNum;
            _hasDeathSpot = _lastDeathAreaHash != 0;
            _lastDeathKillerIds.Clear();
            foreach (var a in deathRec.CaughtAttackers)
                if (a.EntityId != 0) _lastDeathKillerIds.Add(a.EntityId);
            foreach (var t in deathRec.NearbyThreats.Take(3))
                if (t.EntityId != 0 && (t.Rarity == "Unique" || t.Rarity == "Rare"))
                    _lastDeathKillerIds.Add(t.EntityId);

            if (Settings.AutoScreenshotOnDeath.Value)
                deathRec.ScreenshotPath = CaptureDeathScreenshotAsync();

            SaveRecord(deathRec);
            _selectedIndex = 0;

            var popupMode = Settings.AutoOpenMode.Value ?? "Mini Overlay";
            if (Settings.AutoOpenOnDeath.Value)
            {
                if (popupMode.Equals("Full Window", StringComparison.OrdinalIgnoreCase))
                {
                    _showWindow = true;
                    _showMiniRecap = false;
                }
                else if (popupMode.Equals("Mini Overlay", StringComparison.OrdinalIgnoreCase))
                {
                    _showMiniRecap = true;
                    _miniRecapShownAtSec = nowSec;
                }
            }
        }
    }

    private TickSnapshot CaptureTickSnapshot(Entity player, Life life, double nowSec, TickSnapshot prevSnap)
    {
        int latency = SafeExileApi.GetLatencyMs(GameController);
        float overlayFps = 0f;
        try { overlayFps = ImGui.GetIO().Framerate; } catch { /* ignore */ }

        float gameTimeGapMs = 0f;
        double gameTimeSec = SafeExileApi.GetTimeInGameSec(GameController);
        if (gameTimeSec > 0 && _lastGameTimeSec > 0)
        {
            double wallDt = prevSnap != null ? (nowSec - prevSnap.TimeSec) : 0.05;
            double gameDt = gameTimeSec - _lastGameTimeSec;
            // If wall time advanced significantly faster than game time (client freeze), or a huge tick gap happened
            if (wallDt > 0.25 && gameDt < wallDt * 0.35)
                gameTimeGapMs = (float)(wallDt * 1000.0);
            else if (wallDt > 0.35)
                gameTimeGapMs = (float)(wallDt * 1000.0);
        }
        else if (prevSnap != null && (nowSec - prevSnap.TimeSec) > 0.35)
        {
            gameTimeGapMs = (float)((nowSec - prevSnap.TimeSec) * 1000.0);
        }
        if (gameTimeSec > 0) _lastGameTimeSec = gameTimeSec;

        var snap = new TickSnapshot
        {
            TimeSec = nowSec,
            CurHp = Math.Max(0, life.CurHP),
            MaxHp = Math.Max(1, life.MaxHP),
            CurEs = Math.Max(0, life.CurES),
            MaxEs = Math.Max(0, life.MaxES),
            CurMana = Math.Max(0, life.CurMana),
            MaxMana = Math.Max(0, life.MaxMana),
            LatencyMs = latency,
            OverlayFps = overlayFps,
            GameTimeGapMs = gameTimeGapMs
        };

        try
        {
            var buffs = player.Buffs;
            if (buffs != null)
            {
                var seenFlaskSlots = new HashSet<int>();
                foreach (var b in buffs)
                {
                    if (b == null || string.IsNullOrEmpty(b.Name)) continue;
                    var low = b.Name.ToLowerInvariant();

                    if (b.FlaskSlot >= 0 && b.FlaskSlot <= 4 && seenFlaskSlots.Add(b.FlaskSlot))
                    {
                        snap.Defenses.ActiveFlaskCount++;
                        var fn = FormatFlaskShortName(b.Name, b.DisplayName, b.FlaskSlot);
                        if (!snap.Defenses.ActiveFlaskNames.Contains(fn))
                            snap.Defenses.ActiveFlaskNames.Add(fn);
                    }

                    if (low == "endurance_charge") snap.Defenses.EnduranceCharges = (int)b.BuffCharges;
                    else if (low == "power_charge") snap.Defenses.PowerCharges = (int)b.BuffCharges;
                    else if (low == "frenzy_charge") snap.Defenses.FrenzyCharges = (int)b.BuffCharges;
                    else if (low == "rage") snap.Defenses.Rage = (int)b.BuffCharges;
                    else if (low.Contains("fortif"))
                    {
                        snap.Defenses.HasFortify = true;
                        snap.Defenses.FortifyStacks = Math.Max(1, Math.Max((int)b.BuffCharges, (int)b.BuffStacks));
                    }
                    else if (low.Contains("elusive"))
                    {
                        snap.Defenses.HasElusive = true;
                        snap.Defenses.ElusiveEffect = Math.Max(1, (int)b.BuffCharges);
                    }
                    else if (low.Contains("molten_shell") || low.Contains("steelskin") || low.Contains("immortal_call") || low.Contains("arcane_cloak") || low.Contains("bone_armour"))
                    {
                        snap.Defenses.HasGuardSkill = true;
                        snap.Defenses.GuardSkillName = string.IsNullOrWhiteSpace(b.DisplayName) ? b.Name : b.DisplayName;
                    }
                    else if (low.Contains("mana_infused") || low.Contains("staff_buff"))
                    {
                        snap.Defenses.HasManaInfusedStaff = true;
                    }
                    else if (low.Contains("sentinel_of_radiance") || low.Contains("radiant_crusade") ||
                             low.Contains("radiance_sentinel") || low.Contains("radiant_sentinel") ||
                             low.Contains("crusade_sentinel") || low.Contains("templar_sentinel") ||
                             (b.DisplayName != null && (
                                 b.DisplayName.Contains("Sentinel of Radiance", StringComparison.OrdinalIgnoreCase) ||
                                 b.DisplayName.Contains("Дозорный сияния", StringComparison.OrdinalIgnoreCase) ||
                                 b.DisplayName.Contains("Страж сияния", StringComparison.OrdinalIgnoreCase) ||
                                 b.DisplayName.Contains("Страж света", StringComparison.OrdinalIgnoreCase))))
                    {
                        snap.Defenses.HasSentinelOfRadiance = true;
                    }
                    else if (low.Contains("animate_guardian") || low.Contains("animated_armour") ||
                             (b.DisplayName != null && (
                                 b.DisplayName.Contains("Animate Guardian", StringComparison.OrdinalIgnoreCase) ||
                                 b.DisplayName.Contains("Аниматрон", StringComparison.OrdinalIgnoreCase))))
                    {
                        snap.Defenses.HasAnimateGuardianNearby = true;
                    }

                    var (isDebuff, label, risk) = MapModCatalog.ClassifyBuff(b.Name, b.DisplayName);
                    if (isDebuff)
                    {
                        var srcName = "";
                        var srcSkill = "";
                        try
                        {
                            srcName = b.SourceEntity?.RenderName ?? "";
                            srcSkill = b.SourceSkill?.Name ?? "";
                        }
                        catch { /* safe ignore */ }

                        snap.Debuffs.Add(new BuffSnapshot
                        {
                            Name = b.Name,
                            DisplayName = label,
                            Charges = Math.Max(1, Math.Max((int)b.BuffCharges, (int)b.BuffStacks)),
                            Timer = b.Timer,
                            SourceName = srcName,
                            SourceSkill = srcSkill,
                            Risk = risk
                        });
                    }
                }
            }
        }
        catch { /* safe ignore */ }

        try
        {
            var stats = player.Stats;
            if (stats != null && stats.Count > 0)
            {
                if (stats.TryGetValue(GameStat.FireDamageResistancePct, out var fr)) { snap.Defenses.FireRes = fr; snap.Defenses.ResistsAvailable = true; }
                if (stats.TryGetValue(GameStat.ColdDamageResistancePct, out var cr)) snap.Defenses.ColdRes = cr;
                if (stats.TryGetValue(GameStat.LightningDamageResistancePct, out var lr)) snap.Defenses.LightRes = lr;
                if (stats.TryGetValue(GameStat.ChaosDamageResistancePct, out var chr)) snap.Defenses.ChaosRes = chr;
            }
        }
        catch { /* safe ignore */ }

        return snap;
    }

    private static string FormatFlaskShortName(string rawName, string displayName, int slot)
    {
        var low = (rawName ?? "").ToLowerInvariant();
        if (low.Contains("granite") || low.Contains("armour")) return Loc.T("Granite Flask", "Гранитная фласка");
        if (low.Contains("jade") || low.Contains("evasion")) return Loc.T("Jade Flask", "Нефритовая фласка");
        if (low.Contains("basalt")) return Loc.T("Basalt Flask", "Базальтовая фласка");
        if (low.Contains("ruby") || low.Contains("fire_res")) return Loc.T("Ruby Flask", "Рубиновая фласка");
        if (low.Contains("sapphire") || low.Contains("cold_res")) return Loc.T("Sapphire Flask", "Сапфировая фласка");
        if (low.Contains("topaz") || low.Contains("lightning_res")) return Loc.T("Topaz Flask", "Топазовая фласка");
        if (low.Contains("amethyst") || low.Contains("chaos_res")) return Loc.T("Amethyst Flask", "Аметистовая фласка");
        if (low.Contains("quartz") || low.Contains("phasing")) return Loc.T("Quartz Flask", "Кварцевая фласка");
        if (low.Contains("quicksilver") || low.Contains("speed")) return Loc.T("Quicksilver", "Ртутная фласка");
        if (low.Contains("diamond") || low.Contains("crit")) return Loc.T("Diamond Flask", "Алмазная фласка");
        if (low.Contains("silver") || low.Contains("onslaught")) return Loc.T("Silver Flask", "Серебряная фласка");
        if (low.Contains("sulphur") || low.Contains("consecrated")) return Loc.T("Sulphur Flask", "Серная фласка");
        if (low.Contains("progenesis")) return "Progenesis";
        if (low.Contains("life")) return Loc.T("Life Flask", "Фласка ХП");
        if (low.Contains("mana")) return Loc.T("Mana Flask", "Фласка маны");
        if (!string.IsNullOrWhiteSpace(displayName)) return displayName;
        return Loc.T($"Flask #{slot + 1}", $"Фласка #{slot + 1}");
    }

    private void CaptureSpikeAttackers(double nowSec)
    {
        try
        {
            var byType = GameController.EntityListWrapper?.ValidEntitiesByType;
            if (byType == null || !byType.TryGetValue(EntityType.Monster, out var monsters)) return;

            var maxDist = Settings.EnemyScanRadius.Value;
            foreach (var e in monsters)
            {
                if (e == null || !e.IsValid || !e.IsAlive || !e.IsHostile) continue;
                if (e.DistancePlayer > maxDist || e.Rarity < MonsterRarity.Rare) continue;

                var actor = e.GetComponent<Actor>();
                var skillName = actor?.CurrentAction?.Skill?.Name;
                if (string.IsNullOrWhiteSpace(skillName)) continue;

                var allMods = new List<string>();
                var dangerMods = new List<string>();
                try
                {
                    var omp = e.GetComponent<ObjectMagicProperties>();
                    if (omp?.Mods != null)
                    {
                        foreach (var m in omp.Mods)
                        {
                            if (string.IsNullOrWhiteSpace(m) || MapModCatalog.IsIgnoredInternalMonsterMod(m)) continue;
                            allMods.Add(m);
                            if (MapModCatalog.IsDangerousMonsterMod(m)) dangerMods.Add(m);
                        }
                    }
                }
                catch { /* safe ignore */ }

                _hitAttackerBuffer.Add(new HitAttackerSample
                {
                    TimeSec = nowSec,
                    EntityId = e.Id,
                    MonsterName = string.IsNullOrWhiteSpace(e.RenderName) ? ShortMetadata(e.Metadata) : e.RenderName,
                    Rarity = e.Rarity.ToString(),
                    SkillName = skillName,
                    Distance = e.DistancePlayer,
                    AllMods = allMods,
                    DangerousMods = dangerMods
                });
            }

            while (_hitAttackerBuffer.Count > 45)
                _hitAttackerBuffer.RemoveAt(0);
        }
        catch { /* safe ignore */ }
    }

    private DeathRecord BuildDeathRecord(Entity player, Life life, bool isNearDeath)
    {
        var area = GameController.Area?.CurrentArea;
        var rec = new DeathRecord
        {
            Timestamp = DateTime.Now,
            CharacterName = _activeCharName,
            IsNearDeath = isNearDeath,
            AreaName = MapModCatalog.CleanPoeName(area?.DisplayName ?? area?.Name ?? "Unknown Area"),
            AreaLevel = area?.RealLevel ?? GameController.IngameState?.Data?.CurrentAreaLevel ?? 0,
            MaxHp = Math.Max(1, life.MaxHP),
            MaxEs = Math.Max(0, life.MaxES),
            RemainingEsAtDeath = Math.Max(0, life.CurES),
            MapMods = _currentMapMods.ToList(),
            AltarMods = _currentAltarMods.ToList(),
        };

        var snaps = _ringBuffer.ToList();
        if (snaps.Count > 0)
        {
            var first = snaps[0];
            var last = snaps[^1];
            rec.WindowDurationSec = (float)Math.Max(0.5, last.TimeSec - first.TimeSec);
            rec.HpGraph = snaps.Select(s => (float)s.CurHp).ToArray();
            rec.EsGraph = snaps.Select(s => (float)s.CurEs).ToArray();

            // Lag & Freeze analysis across last 3.5 seconds
            EvaluateLagAndFreeze(rec, snaps);

            // Build Flask & Defensive Buff timeline events across the 6s window
            rec.TimelineEvents = BuildTimelineEvents(snaps);

            var recentCutoff = last.TimeSec - 2.0;
            var debuffMap = new Dictionary<string, BuffSnapshot>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in snaps.Where(x => x.TimeSec >= recentCutoff))
            {
                foreach (var d in s.Debuffs)
                {
                    if (!debuffMap.TryGetValue(d.Name, out var existing) || d.Charges > existing.Charges)
                        debuffMap[d.Name] = d;
                }
            }
            rec.DebuffsAtDeath = debuffMap.Values.OrderByDescending(d => d.Risk).ThenByDescending(d => d.Charges).ToList();

            var lastAlive = snaps.LastOrDefault(s => s.CurHp > 0) ?? last;
            rec.DefensesAtDeath = lastAlive.Defenses;
            // Preserve minions that were alive right before fatal hit (in PoE minions despawn immediately on player death)
            foreach (var s in snaps)
            {
                if (s.CurHp <= 0 || last.TimeSec - s.TimeSec > 0.5) continue;
                if (s.Defenses.HasSentinelOfRadiance) rec.DefensesAtDeath.HasSentinelOfRadiance = true;
                if (s.Defenses.HasAnimateGuardianNearby) rec.DefensesAtDeath.HasAnimateGuardianNearby = true;
            }
            ScanFriendlyMinions(rec.DefensesAtDeath);
            if (rec.DefensesAtDeath.HasSentinelOfRadiance) _everSawSentinel = true;
            if (rec.DefensesAtDeath.HasAnimateGuardianNearby) _everSawAg = true;
            rec.DefensesAtDeath.CharacterUsesSentinel = _everSawSentinel || rec.DefensesAtDeath.HasSentinelOfRadiance;
            rec.DefensesAtDeath.CharacterUsesAnimateGuardian = _everSawAg || rec.DefensesAtDeath.HasAnimateGuardianNearby;

            rec.CaughtAttackers = _hitAttackerBuffer
                .Where(a => last.TimeSec - a.TimeSec <= 2.2)
                .GroupBy(a => $"{a.MonsterName}|{a.SkillName}")
                .Select(g => g.OrderBy(x => x.Distance).First())
                .OrderByDescending(a => a.DangerousMods.Count > 0 ? 1 : 0)
                .ThenBy(a => a.Distance)
                .Take(6)
                .ToList();

            int largestHit = 0;
            int maxPool = Math.Max(1, rec.MaxHp + rec.MaxEs);
            double firstDropTime = last.TimeSec;

            for (int i = 1; i < snaps.Count; i++)
            {
                var prev = snaps[i - 1];
                var cur = snaps[i];
                var hpLoss = Math.Max(0, prev.CurHp - cur.CurHp);
                var esLoss = Math.Max(0, prev.CurEs - cur.CurEs);
                var totLoss = hpLoss + esLoss;
                if (totLoss <= 0) continue;

                var pct = (float)totLoss / maxPool * 100f;
                if (totLoss > largestHit) largestHit = totLoss;

                if (pct >= 4f || cur.CurHp == 0)
                {
                    if (last.TimeSec - cur.TimeSec <= 3.5 && cur.TimeSec < firstDropTime)
                        firstDropTime = cur.TimeSec;

                    var matchedAttacker = _hitAttackerBuffer
                        .Where(a => Math.Abs(a.TimeSec - cur.TimeSec) <= 0.28)
                        .OrderBy(a => a.Distance)
                        .FirstOrDefault();

                    rec.Spikes.Add(new DamageSpike
                    {
                        SecondsBefore = (float)Math.Max(0, last.TimeSec - cur.TimeSec),
                        HpLost = hpLoss,
                        EsLost = esLoss,
                        PoolPctLost = pct,
                        PoolAfter = cur.Pool,
                        Note = cur.CurHp == 0 ? "FATAL HIT" : (pct >= 45f ? "BIG HIT" : ""),
                        SuspectedAttacker = matchedAttacker != null ? $"{matchedAttacker.MonsterName}: {matchedAttacker.SkillName}" : "",
                        AttackerMods = matchedAttacker != null
                            ? MapModCatalog.FormatMonsterMods(matchedAttacker.AllMods.Count > 0 ? matchedAttacker.AllMods : matchedAttacker.DangerousMods, 5)
                            : new List<string>()
                    });
                }
            }

            var lastHigh = snaps.LastOrDefault(s => s.PoolPct >= 75f && last.TimeSec - s.TimeSec <= 5.0);
            rec.TimeToDieSec = lastHigh != null
                ? (float)Math.Max(0.05, last.TimeSec - lastHigh.TimeSec)
                : (float)Math.Max(0.05, last.TimeSec - firstDropTime);

            rec.LargestSingleHit = largestHit;
            rec.LargestHitPct = (float)largestHit / maxPool * 100f;

            if (isNearDeath)
                rec.Category = DeathCategory.NearDeath;
            else if (rec.MaxEs >= 400 && rec.RemainingEsAtDeath >= rec.MaxEs * 0.20f)
                rec.Category = DeathCategory.ChaosBypassEs;
            else if (rec.TimeToDieSec <= 0.30f || rec.LargestHitPct >= 65f)
                rec.Category = DeathCategory.OneShot;
            else if (rec.TimeToDieSec >= 1.20f && rec.LargestHitPct < 22f)
                rec.Category = DeathCategory.DegenDot;
            else
                rec.Category = DeathCategory.BurstHits;
        }
        else
        {
            rec.Category = isNearDeath ? DeathCategory.NearDeath : DeathCategory.OneShot;
        }

        ScanNearbyThreats(rec);
        MapModCatalog.BuildVerdict(rec);
        return rec;
    }

    private void EvaluateLagAndFreeze(DeathRecord rec, List<TickSnapshot> snaps)
    {
        if (snaps.Count == 0) return;
        var lastTime = snaps[^1].TimeSec;
        var recent = snaps.Where(s => lastTime - s.TimeSec <= 3.5).ToList();
        if (recent.Count == 0) recent = snaps;

        var validLat = recent.Where(s => s.LatencyMs > 0).Select(s => s.LatencyMs).ToList();
        var validFps = recent.Where(s => s.OverlayFps > 0.5f).Select(s => s.OverlayFps).ToList();

        rec.PeakLatencyMs = validLat.Count > 0 ? validLat.Max() : 0;
        rec.AvgLatencyMs = validLat.Count > 0 ? (int)validLat.Average() : 0;
        rec.MinFps = validFps.Count > 0 ? validFps.Min() : 0f;
        rec.MaxFrameGapMs = recent.Max(s => s.GameTimeGapMs);

        // Also inspect raw wall-clock tick gaps between consecutive snapshots
        for (int i = 1; i < recent.Count; i++)
        {
            float gapMs = (float)((recent[i].TimeSec - recent[i - 1].TimeSec) * 1000.0);
            if (gapMs > rec.MaxFrameGapMs) rec.MaxFrameGapMs = gapMs;
        }

        var reasons = new List<string>();
        int latThresh = Settings.LagLatencyThresholdMs.Value;
        int fpsThresh = Settings.LagFpsThreshold.Value;

        if (rec.PeakLatencyMs >= latThresh || (rec.AvgLatencyMs > 0 && rec.PeakLatencyMs - rec.AvgLatencyMs >= 160 && rec.PeakLatencyMs >= 180))
            reasons.Add(Loc.T($"Ping spike {rec.PeakLatencyMs}ms (avg {rec.AvgLatencyMs}ms)", $"Скачок пинга {rec.PeakLatencyMs} мс (норма {rec.AvgLatencyMs} мс)"));

        if (rec.MinFps > 0.5f && rec.MinFps <= fpsThresh)
            reasons.Add(Loc.T($"FPS dropped to {rec.MinFps:F0}", $"FPS упал до {rec.MinFps:F0}"));

        if (rec.MaxFrameGapMs >= 600f)
            reasons.Add(Loc.T($"Client freeze / stall {rec.MaxFrameGapMs / 1000f:F2}s", $"Фриз клиента / пауза {rec.MaxFrameGapMs / 1000f:F2} с"));

        if (reasons.Count > 0)
        {
            rec.IsLagSuspected = true;
            rec.LagReason = string.Join(" + ", reasons);
        }
    }

    private List<TimelineEvent> BuildTimelineEvents(List<TickSnapshot> snaps)
    {
        var events = new List<TimelineEvent>();
        if (snaps.Count < 2) return events;

        double tStart = snaps[0].TimeSec;
        double tEnd = snaps[^1].TimeSec;
        double span = Math.Max(0.1, tEnd - tStart);
        int latThresh = Settings.LagLatencyThresholdMs.Value;
        bool lagMarked = false;

        for (int i = 1; i < snaps.Count; i++)
        {
            var prev = snaps[i - 1];
            var cur = snaps[i];
            if (cur.CurHp <= 0) break; // don't treat post-death buff clear as pre-death drop

            float secBefore = (float)Math.Max(0, tEnd - cur.TimeSec);
            float normX = (float)Math.Clamp((cur.TimeSec - tStart) / span, 0.0, 1.0);

            // 1. Flask transitions
            var prevFlasks = new HashSet<string>(prev.Defenses.ActiveFlaskNames, StringComparer.OrdinalIgnoreCase);
            var curFlasks = new HashSet<string>(cur.Defenses.ActiveFlaskNames, StringComparer.OrdinalIgnoreCase);

            foreach (var f in curFlasks)
            {
                if (!prevFlasks.Contains(f))
                {
                    events.Add(new TimelineEvent
                    {
                        SecondsBefore = secBefore,
                        NormalizedX = normX,
                        Kind = TimelineEventKind.FlaskUsed,
                        ShortTag = "F+",
                        Description = Loc.T($"Pressed {f}", $"Прожата: {f}")
                    });
                }
            }
            foreach (var f in prevFlasks)
            {
                if (!curFlasks.Contains(f))
                {
                    events.Add(new TimelineEvent
                    {
                        SecondsBefore = secBefore,
                        NormalizedX = normX,
                        Kind = TimelineEventKind.FlaskEnded,
                        ShortTag = "F-",
                        Description = Loc.T($"{f} ended", $"Закончилась: {f}")
                    });
                }
            }

            // 2. Guard skill transitions
            if (prev.Defenses.HasGuardSkill && !cur.Defenses.HasGuardSkill)
            {
                var gName = string.IsNullOrWhiteSpace(prev.Defenses.GuardSkillName) ? "Guard" : prev.Defenses.GuardSkillName;
                events.Add(new TimelineEvent
                {
                    SecondsBefore = secBefore,
                    NormalizedX = normX,
                    Kind = TimelineEventKind.DefenseLost,
                    ShortTag = "G-",
                    Description = Loc.T($"{gName} expired/broke", $"Спал {gName}")
                });
            }
            else if (!prev.Defenses.HasGuardSkill && cur.Defenses.HasGuardSkill)
            {
                var gName = string.IsNullOrWhiteSpace(cur.Defenses.GuardSkillName) ? "Guard" : cur.Defenses.GuardSkillName;
                events.Add(new TimelineEvent
                {
                    SecondsBefore = secBefore,
                    NormalizedX = normX,
                    Kind = TimelineEventKind.DefenseGained,
                    ShortTag = "G+",
                    Description = Loc.T($"{gName} activated", $"Включён {gName}")
                });
            }

            // 3. Fortify & Elusive transitions
            if (prev.Defenses.HasFortify && !cur.Defenses.HasFortify)
            {
                events.Add(new TimelineEvent
                {
                    SecondsBefore = secBefore,
                    NormalizedX = normX,
                    Kind = TimelineEventKind.DefenseLost,
                    ShortTag = "Ft-",
                    Description = Loc.T("Fortify dropped", "Спал Fortify")
                });
            }
            if (prev.Defenses.HasElusive && !cur.Defenses.HasElusive)
            {
                events.Add(new TimelineEvent
                {
                    SecondsBefore = secBefore,
                    NormalizedX = normX,
                    Kind = TimelineEventKind.DefenseLost,
                    ShortTag = "El-",
                    Description = Loc.T("Elusive dropped", "Спал Elusive")
                });
            }

            // 4. Endurance Charges dropped sharply
            if (prev.Defenses.EnduranceCharges > 0 && cur.Defenses.EnduranceCharges == 0)
            {
                events.Add(new TimelineEvent
                {
                    SecondsBefore = secBefore,
                    NormalizedX = normX,
                    Kind = TimelineEventKind.ChargesDropped,
                    ShortTag = "E0",
                    Description = Loc.T($"Endurance Charges {prev.Defenses.EnduranceCharges} -> 0", $"Заряды выносливости {prev.Defenses.EnduranceCharges} -> 0")
                });
            }

            // 5. Lag / Freeze spike marker
            if (!lagMarked && (cur.LatencyMs >= latThresh || cur.GameTimeGapMs >= 600f))
            {
                lagMarked = true;
                events.Add(new TimelineEvent
                {
                    SecondsBefore = secBefore,
                    NormalizedX = normX,
                    Kind = TimelineEventKind.LagSpike,
                    ShortTag = "LAG",
                    Description = cur.LatencyMs >= latThresh
                        ? Loc.T($"Ping spike {cur.LatencyMs}ms", $"Скачок пинга {cur.LatencyMs} мс")
                        : Loc.T($"Freeze {cur.GameTimeGapMs / 1000f:F2}s", $"Фриз {cur.GameTimeGapMs / 1000f:F2} с")
                });
            }
        }

        // Keep most recent 18 distinct events to keep graph readable
        return events.OrderBy(e => e.NormalizedX).TakeLast(18).ToList();
    }

    private void RenderMiniDeathRecapOverlay(bool editMode)
    {
        if (!editMode)
        {
            if (_history.Count == 0) { _showMiniRecap = false; return; }
            int autoHide = Settings.MiniOverlayDurationSec.Value;
            if (autoHide > 0 && (GameController.ElapsedMs / 1000.0 - _miniRecapShownAtSec) > autoHide)
            {
                _showMiniRecap = false;
                return;
            }
        }

        if (BeginDraggableHud("##DeathRecapMiniOverlay", Settings.MiniRecapPosX, Settings.MiniRecapPosY, editMode, bgAlpha: 0.88f, allowClicksInNormalMode: true))
        {
            if (editMode && _history.Count == 0)
            {
                ImGui.TextColored(ColRed, Loc.T("[MINI RECAP PREVIEW] ONE-SHOT (-7200)", "[МИНИ-РАЗБОР] ВАНШОТ (-7200)"));
                ImGui.TextColored(ColOrange, Loc.T("Defenses: No Guard | -0.5s Granite Flask", "Защиты: Нет Molten Shell | -0.5с Гранит"));
                ImGui.TextColored(ColYellow, Loc.T("Map: -12% Max Res | Rare: Soul Eater", "Карта: -12% макс. резов | Рарник: Soul Eater"));
            }
            else if (_history.Count > 0)
            {
                var rec = _history[0];
                var compactLines = MapModCatalog.BuildCompactSummaryLines(rec);
                var headerCol = rec.IsLagSuspected ? ColCyan : (rec.Category == DeathCategory.OneShot ? ColRed : ColOrange);

                ImGui.TextColored(headerCol, Esc(compactLines.Count > 0 ? compactLines[0] : rec.CategoryLabel));
                for (int i = 1; i < compactLines.Count; i++)
                    ImGui.TextColored(i == 1 ? ColYellow : ColGray, Esc(compactLines[i]));

                var hk = Settings.ToggleWindowHotkey.Value.Key.ToString();
                if (ImGui.SmallButton(Loc.T($"Details ({hk})", $"Подробнее ({hk})")))
                {
                    _selectedIndex = 0;
                    _showWindow = true;
                    _showMiniRecap = false;
                }
                ImGui.SameLine();
                if (ImGui.SmallButton(Loc.T("Hide", "Скрыть")))
                {
                    _showMiniRecap = false;
                }
            }
        }
        ImGui.End();
    }

    private void RenderCustomTimelineGraph(DeathRecord rec)
    {
        if (rec.HpGraph == null || rec.HpGraph.Length < 2) return;

        float width = Math.Max(300f, ImGui.GetContentRegionAvail().X);
        float height = 128f;
        var origin = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, height);
        ImGui.InvisibleButton("##DeathTimelineCanvas", size);
        bool hovered = ImGui.IsItemHovered();

        var dl = ImGui.GetWindowDrawList();
        var pMin = origin;
        var pMax = origin + size;
        float padL = 8f, padR = 8f, padT = 22f, padB = 18f;
        float plotW = Math.Max(10f, width - padL - padR);
        float plotH = Math.Max(10f, height - padT - padB);

        // Background & subtle grid
        dl.AddRectFilled(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.09f, 0.12f, 0.95f)), 4f);
        dl.AddRect(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.28f, 0.32f, 0.40f, 0.9f)), 4f);

        uint gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.08f));
        for (int g = 1; g <= 3; g++)
        {
            float gy = pMin.Y + padT + plotH * (g / 4f);
            dl.AddLine(new Vector2(pMin.X + padL, gy), new Vector2(pMax.X - padR, gy), gridCol);
        }

        // Top legend
        float winSec = rec.WindowDurationSec > 0.2f ? rec.WindowDurationSec : 6f;
        var legendTxt = Loc.T(
            $"HP ({rec.MaxHp}) / ES ({rec.MaxEs}) — last {winSec:F1}s | Markers: [F+] Flask On, [F-] Flask Off, [G-/Ft-/El-/E0] Buff Lost, [LAG] Ping/Freeze",
            $"ХП ({rec.MaxHp}) / ЭЩ ({rec.MaxEs}) — посл. {winSec:F1}с | Метки: [F+] Фласка, [F-] Спала, [G-/Ft-/El-/E0] Защита, [LAG] Лаг");
        dl.AddText(new Vector2(pMin.X + 8f, pMin.Y + 4f), ImGui.ColorConvertFloat4ToU32(ColGray), legendTxt);

        // Plot ES (cyan) & HP (red)
        int n = rec.HpGraph.Length;
        float maxVal = Math.Max(1f, Math.Max(rec.MaxHp, rec.MaxEs));
        uint colHp = ImGui.ColorConvertFloat4ToU32(ColRed);
        uint colEs = ImGui.ColorConvertFloat4ToU32(ColCyan);

        if (rec.MaxEs > 0 && rec.EsGraph != null && rec.EsGraph.Length == n)
        {
            for (int i = 1; i < n; i++)
            {
                float x1 = pMin.X + padL + plotW * ((i - 1) / (float)(n - 1));
                float x2 = pMin.X + padL + plotW * (i / (float)(n - 1));
                float y1 = pMin.Y + padT + plotH * (1f - Math.Clamp(rec.EsGraph[i - 1] / maxVal, 0f, 1f));
                float y2 = pMin.Y + padT + plotH * (1f - Math.Clamp(rec.EsGraph[i] / maxVal, 0f, 1f));
                dl.AddLine(new Vector2(x1, y1), new Vector2(x2, y2), colEs, 1.8f);
            }
        }

        for (int i = 1; i < n; i++)
        {
            float x1 = pMin.X + padL + plotW * ((i - 1) / (float)(n - 1));
            float x2 = pMin.X + padL + plotW * (i / (float)(n - 1));
            float y1 = pMin.Y + padT + plotH * (1f - Math.Clamp(rec.HpGraph[i - 1] / maxVal, 0f, 1f));
            float y2 = pMin.Y + padT + plotH * (1f - Math.Clamp(rec.HpGraph[i] / maxVal, 0f, 1f));
            dl.AddLine(new Vector2(x1, y1), new Vector2(x2, y2), colHp, 2.2f);
        }

        // Overlay Timeline Event markers (Flasks / Guard / Fortify / Elusive / Charges / Lag)
        if (rec.TimelineEvents != null && rec.TimelineEvents.Count > 0)
        {
            float lastTagX = -999f;
            int rowToggle = 0;
            foreach (var ev in rec.TimelineEvents)
            {
                float ex = pMin.X + padL + plotW * Math.Clamp(ev.NormalizedX, 0f, 1f);
                Vector4 evColVec = ev.Kind switch
                {
                    TimelineEventKind.FlaskUsed => ColGreen,
                    TimelineEventKind.DefenseGained => ColGreen,
                    TimelineEventKind.FlaskEnded => ColOrange,
                    TimelineEventKind.DefenseLost => ColPurple,
                    TimelineEventKind.ChargesDropped => ColRed,
                    TimelineEventKind.LagSpike => ColYellow,
                    _ => ColWhite
                };
                uint evCol = ImGui.ColorConvertFloat4ToU32(evColVec);
                uint evLineCol = ImGui.ColorConvertFloat4ToU32(new Vector4(evColVec.X, evColVec.Y, evColVec.Z, 0.55f));

                dl.AddLine(new Vector2(ex, pMin.Y + padT), new Vector2(ex, pMax.Y - padB), evLineCol, 1.5f);

                if (ex - lastTagX < 26f) rowToggle = (rowToggle + 1) % 2;
                else rowToggle = 0;
                lastTagX = ex;

                var tag = string.IsNullOrEmpty(ev.ShortTag) ? "*" : ev.ShortTag;
                var ts = ImGui.CalcTextSize(tag);
                float ty = pMin.Y + padT + 2f + rowToggle * 15f;
                var tp = new Vector2(Math.Clamp(ex - ts.X / 2f, pMin.X + 4f, pMax.X - ts.X - 4f), ty);
                dl.AddRectFilled(tp - new Vector2(2, 1), tp + ts + new Vector2(2, 1), ImGui.ColorConvertFloat4ToU32(new Vector4(0.05f, 0.05f, 0.08f, 0.85f)), 2f);
                dl.AddText(tp, evCol, tag);
            }
        }

        // Time axis labels
        dl.AddText(new Vector2(pMin.X + padL, pMax.Y - 15f), ImGui.ColorConvertFloat4ToU32(ColGray), $"-{winSec:F1}{Loc.T("s", "с")}");
        dl.AddText(new Vector2(pMin.X + padL + plotW * 0.5f - 14f, pMax.Y - 15f), ImGui.ColorConvertFloat4ToU32(ColGray), $"-{winSec * 0.5f:F1}{Loc.T("s", "с")}");
        dl.AddText(new Vector2(pMax.X - 42f, pMax.Y - 15f), ImGui.ColorConvertFloat4ToU32(ColRed), Loc.T("DEATH", "СМЕРТЬ"));

        // Interactive hover crosshair & tooltip
        if (hovered)
        {
            var mouse = ImGui.GetMousePos();
            float tNorm = Math.Clamp((mouse.X - (pMin.X + padL)) / plotW, 0f, 1f);
            int idx = Math.Clamp((int)MathF.Round(tNorm * (n - 1)), 0, n - 1);
            float secBefore = (1f - tNorm) * winSec;
            float cx = pMin.X + padL + plotW * tNorm;
            dl.AddLine(new Vector2(cx, pMin.Y + padT), new Vector2(cx, pMax.Y - padB), ImGui.ColorConvertFloat4ToU32(ColWhite), 1f);

            ImGui.BeginTooltip();
            ImGui.TextColored(ColYellow, Loc.T($"Time: -{secBefore:F2}s before death", $"Время: -{secBefore:F2}с до смерти"));
            ImGui.TextColored(ColRed, $"HP: {rec.HpGraph[idx]:F0} / {rec.MaxHp}");
            if (rec.MaxEs > 0 && rec.EsGraph != null && idx < rec.EsGraph.Length)
                ImGui.TextColored(ColCyan, $"ES: {rec.EsGraph[idx]:F0} / {rec.MaxEs}");

            if (rec.TimelineEvents != null)
            {
                var nearbyEvs = rec.TimelineEvents.Where(e => MathF.Abs(e.NormalizedX - tNorm) <= 0.08f).ToList();
                if (nearbyEvs.Count > 0)
                {
                    ImGui.Separator();
                    foreach (var ev in nearbyEvs)
                        ImGui.TextColored(ColOrange, $"[{ev.ShortTag}] -{ev.SecondsBefore:F2}{Loc.T("s", "с")}: {ev.Description}");
                }
            }
            ImGui.EndTooltip();
        }
    }

    private void RenderDeathDetailTab()
    {
        if (_history.Count == 0)
        {
            ImGui.TextColored(ColGray, Loc.T("No deaths or near-deaths recorded yet.", "Смертей и просадок пока не записано."));
            ImGui.TextColored(ColGray, Loc.T("Mini overlay or full window will appear right after death.", "Мини-плашка или окно откроется сразу после смерти."));
            ImGui.Spacing();
            if (ImGui.Button(Loc.T("Add Test Death (preview UI)", "Добавить тест-смерть (проверить окно)")))
                AddTestDeathRecord();
            return;
        }

        if (_selectedIndex < 0 || _selectedIndex >= _history.Count)
            _selectedIndex = 0;

        var rec = _history[_selectedIndex];
        var catColor = rec.IsLagSuspected ? ColCyan : rec.Category switch
        {
            DeathCategory.ChaosBypassEs => ColPurple,
            DeathCategory.OneShot => ColRed,
            DeathCategory.BurstHits => ColOrange,
            DeathCategory.DegenDot => ColYellow,
            _ => ColCyan
        };

        ImGui.TextColored(catColor, $"[{rec.CategoryLabel}]");
        var cleanArea = MapModCatalog.CleanPoeName(rec.AreaName);
        ImGui.SameLine();
        ImGui.Text(Loc.T(
            $"{cleanArea} (lvl {rec.AreaLevel}) | {rec.LeagueMechanic} - {rec.Timestamp:HH:mm:ss dd.MM}",
            $"{cleanArea} (ур. {rec.AreaLevel}) | {rec.LeagueMechanic} - {rec.Timestamp:HH:mm:ss dd.MM}"));

        if (ImGui.SmallButton(Loc.T("Copy Report", "Скопировать отчёт")))
        {
            CopyToClipboardSafe(MapModCatalog.BuildClipboardReport(rec));
            ShowToast(Loc.T("Report copied to clipboard!", "Отчёт скопирован в буфер!"));
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Screenshots", "Скриншоты")))
        {
            try
            {
                Directory.CreateDirectory(_screenshotsDir);
                Process.Start(new ProcessStartInfo { FileName = _screenshotsDir, UseShellExecute = true });
            }
            catch { /* ignore */ }
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Show Mini", "Показать мини")))
        {
            _showMiniRecap = true;
            _miniRecapShownAtSec = GameController.ElapsedMs / 1000.0;
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Test", "Тест")))
            AddTestDeathRecord();
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Reset Settings", "Сброс настроек")))
        {
            Settings.ApplyDefaults();
            Loc.Refresh(Settings.Language.Value, GameController?.Area?.CurrentArea?.DisplayName);
            ShowToast(Loc.T("Settings reset!", "Настройки сброшены!"));
        }

        var perfTxt = (rec.PeakLatencyMs > 0 || rec.MinFps > 0)
            ? Loc.T($" | Ping: {rec.PeakLatencyMs}ms | MinFPS: {rec.MinFps:F0}", $" | Пинг: {rec.PeakLatencyMs}мс | МинFPS: {rec.MinFps:F0}")
            : "";
        ImGui.Text(Esc(Loc.T(
            $"Pool: {rec.MaxHp} HP + {rec.MaxEs} ES | Max Hit: -{rec.LargestSingleHit} ({rec.LargestHitPct:F0}%) | Time: {rec.TimeToDieSec:F2}s{perfTxt}",
            $"Пул: {rec.MaxHp} ХП + {rec.MaxEs} ЭЩ | Макс. удар: -{rec.LargestSingleHit} ({rec.LargestHitPct:F0}%) | Падение: {rec.TimeToDieSec:F2}с{perfTxt}")));
        ImGui.Separator();

        ImGui.BeginChild("##DeathDetailScroll", new Vector2(0, 0));

        ImGui.TextColored(rec.IsLagSuspected ? ColCyan : ColYellow, Loc.T("WHY YOU DIED (SUMMARY):", "ПОЧЕМУ ТЫ УМЕР (ПРОСТОЙ РАЗБОР):"));
        foreach (var line in rec.VerdictLines)
            ImGui.TextWrapped(Esc(" • " + line));

        if (rec.Recommendations.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(ColGreen, Loc.T("WHAT TO DO:", "ЧТО СДЕЛАТЬ:"));
            foreach (var r in rec.Recommendations)
                ImGui.TextWrapped(Esc(" -> " + r));
        }

        if (rec.MissingDefenses.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(ColOrange, Loc.T("MISSING DEFENSES:", "НЕ РАБОТАЛО ИЗ ЗАЩИТ:"));
            foreach (var m in rec.MissingDefenses)
                ImGui.TextWrapped(Esc(" ! " + m));
        }

        ImGui.Separator();
        RenderCustomTimelineGraph(rec);

        if (rec.TimelineEvents != null && rec.TimelineEvents.Count > 0 &&
            ImGui.CollapsingHeader(Loc.T($"Details: Flask & Buff Timeline ({rec.TimelineEvents.Count})##tl", $"Подробности: Таймлайн фласок и баффов ({rec.TimelineEvents.Count})##tl")))
        {
            foreach (var ev in rec.TimelineEvents.OrderBy(e => e.SecondsBefore))
            {
                var c = ev.Kind switch
                {
                    TimelineEventKind.FlaskUsed => ColGreen,
                    TimelineEventKind.DefenseGained => ColGreen,
                    TimelineEventKind.FlaskEnded => ColOrange,
                    TimelineEventKind.DefenseLost => ColPurple,
                    TimelineEventKind.ChargesDropped => ColRed,
                    TimelineEventKind.LagSpike => ColYellow,
                    _ => ColGray
                };
                ImGui.TextColored(c, Esc($" -{ev.SecondsBefore:F2}{Loc.T("s", "с")} [{ev.ShortTag}] {ev.Description}"));
            }
        }

        if (rec.CaughtAttackers != null && rec.CaughtAttackers.Count > 0 &&
            ImGui.CollapsingHeader(Loc.T($"Details: Attacking Rare/Unique Mobs & Archnemesis Mods ({rec.CaughtAttackers.Count})##atk", $"Подробности: Атакующие рарники и их моды ({rec.CaughtAttackers.Count})##atk"), ImGuiTreeNodeFlags.DefaultOpen))
        {
            foreach (var a in rec.CaughtAttackers)
            {
                var mods = MapModCatalog.FormatMonsterMods(a.AllMods.Count > 0 ? a.AllMods : a.DangerousMods, 8);
                var col = a.Rarity == "Unique" ? ColOrange : ColYellow;
                ImGui.TextColored(col, Esc(Loc.T(
                    $" • [{a.Rarity}] {a.MonsterName} — Skill: {a.SkillName} (dist {a.Distance:F0})",
                    $" • [{a.Rarity}] {a.MonsterName} — Скилл: {a.SkillName} (дист. {a.Distance:F0})")));
                if (mods.Count > 0)
                    ImGui.TextColored(ColRed, Esc("     " + Loc.T("Mods: ", "Свойства: ") + string.Join(" | ", mods)));
            }
        }

        if (ImGui.CollapsingHeader(Loc.T($"Details: Debuffs ({rec.DebuffsAtDeath.Count})##deb", $"Подробности: Дебаффы ({rec.DebuffsAtDeath.Count})##deb")))
        {
            if (rec.DebuffsAtDeath.Count == 0)
                ImGui.TextColored(ColGray, Loc.T("  No dangerous debuffs recorded.", "  Опасных дебаффов не зафиксировано."));
            else
            {
                foreach (var d in rec.DebuffsAtDeath)
                    ImGui.TextColored(RiskColor(d.Risk), Esc($" • {d.DisplayName} x{d.Charges} ({d.Timer:F1}{Loc.T("s", "с")})"));
            }
        }

        var badMods = rec.MapMods.Where(m => m.Risk >= ModRiskLevel.Medium && !m.IsAltarOrMidMap).ToList();
        var badAltars = rec.AltarMods.Where(a => a.Risk >= ModRiskLevel.Medium).ToList();
        if (ImGui.CollapsingHeader(Loc.T($"Details: Dangerous Map & Altar Mods ({badMods.Count + badAltars.Count})##mods", $"Подробности: Опасные моды карты и алтарей ({badMods.Count + badAltars.Count})##mods")))
        {
            foreach (var a in badAltars)
                ImGui.TextColored(ColPurple, Esc($" • {a.Label}"));
            foreach (var m in badMods)
                ImGui.TextColored(RiskColor(m.Risk), Esc($" • {m.Label}"));
            if (badMods.Count == 0 && badAltars.Count == 0)
                ImGui.TextColored(ColGray, Loc.T("  No dangerous map mods found.", "  Опасных модов карты не найдено."));
        }

        if (ImGui.CollapsingHeader(Loc.T($"Details: Nearby Enemies ({rec.NearbyThreats.Count}) & Damage Spikes ({rec.Spikes.Count})##en", $"Подробности: Враги рядом ({rec.NearbyThreats.Count}) и удары ({rec.Spikes.Count})##en")))
        {
            foreach (var t in rec.NearbyThreats.Take(8))
            {
                var col = t.Rarity == "Unique" ? ColOrange : t.Rarity == "Rare" ? ColYellow : ColGray;
                var mods = MapModCatalog.FormatMonsterMods(t.Mods.Count > 0 ? t.Mods : t.DangerousMods, 6);
                var modsTxt = mods.Count > 0 ? Loc.T(" | Mods: ", " | Свойства: ") + string.Join(", ", mods) : "";
                ImGui.TextColored(col, Esc(Loc.T(
                    $" • [{t.Rarity}] {t.Name} (dist {t.Distance:F0}){modsTxt}",
                    $" • [{t.Rarity}] {t.Name} (дист. {t.Distance:F0}){modsTxt}")));
            }
            ImGui.Separator();
            foreach (var s in rec.Spikes.TakeLast(10))
            {
                var c = s.PoolPctLost >= 40f || s.PoolAfter == 0 ? ColRed : ColOrange;
                var atkTxt = !string.IsNullOrEmpty(s.SuspectedAttacker) ? $" [{s.SuspectedAttacker}]" : "";
                ImGui.TextColored(c, Esc(Loc.T(
                    $" -{s.SecondsBefore:F2}s: -{s.HpLost} HP / -{s.EsLost} ES (total -{s.TotalLost}, {s.PoolPctLost:F0}%) -> left {s.PoolAfter} {s.Note}{atkTxt}",
                    $" -{s.SecondsBefore:F2}с: -{s.HpLost} ХП / -{s.EsLost} ЭЩ (итого -{s.TotalLost}, {s.PoolPctLost:F0}%) -> осталось {s.PoolAfter} {s.Note}{atkTxt}")));
            }
        }

        ImGui.EndChild();
    }

    private void RenderHistoryTab()
    {
        ImGui.Checkbox(Loc.T("Deaths only (hide Near-Death)", "Только смерти (скрыть просадки)"), ref _filterDeathsOnly);
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Add Test Death", "Добавить тест")))
            AddTestDeathRecord();
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Clear History", "Очистить историю")))
        {
            _history.Clear();
            _selectedIndex = -1;
            RebuildModDeathStats();
            PersistHistory();
        }
        ImGui.Separator();

        ImGui.BeginChild("##HistoryScroll", new Vector2(0, 0));
        for (int i = 0; i < _history.Count; i++)
        {
            var r = _history[i];
            if (_filterDeathsOnly && r.IsNearDeath) continue;
            var lagTag = r.IsLagSuspected ? Loc.T(" [LAG]", " [ЛАГ]") : "";
            var label = $"{r.Timestamp:dd.MM HH:mm} | [{r.CategoryLabel}]{lagTag} | {r.LeagueMechanic} | {r.AreaName} ({Loc.T("lvl", "ур.")} {r.AreaLevel}) | -{r.LargestSingleHit} ({r.LargestHitPct:F0}%)##row{i}";
            if (ImGui.Selectable(label, i == _selectedIndex))
                _selectedIndex = i;
        }
        ImGui.EndChild();
    }

    private void RenderStatsTab()
    {
        ImGui.Checkbox(Loc.T($"Only {_activeCharName}", $"Только {_activeCharName}"), ref _statsActiveCharOnly);
        ImGui.SameLine();

        var scopedHistory = _statsActiveCharOnly
            ? _history.Where(x => MatchesActiveCharacter(x.CharacterName)).ToList()
            : _history;

        bool skipLag = Settings.ExcludeLagDeathsFromAutoBan.Value;
        var deaths = scopedHistory.Where(x => !x.IsNearDeath && !x.IsTestRecord && (!skipLag || !x.IsLagSuspected)).ToList();
        int lagSkipped = scopedHistory.Count(x => !x.IsNearDeath && !x.IsTestRecord && x.IsLagSuspected);
        var includeTests = deaths.Count == 0;
        if (includeTests) deaths = scopedHistory.Where(x => !x.IsNearDeath).ToList();

        ImGui.Text(Loc.T(
            $"| Fair Deaths: {deaths.Count} (Lag: {lagSkipped}, Near-Death: {scopedHistory.Count(x => x.IsNearDeath)})",
            $"| Честных смертей: {deaths.Count} (Лаг: {lagSkipped}, Просадок: {scopedHistory.Count(x => x.IsNearDeath)})"));
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Copy Session Summary", "Скопировать сводку за сессию")))
        {
            CopyToClipboardSafe(MapModCatalog.BuildSessionSummaryReport(_activeCharName, scopedHistory, _xpTracker));
            ShowToast(Loc.T("Session summary copied!", "Сводка за сессию скопирована!"));
        }
        if (deaths.Count == 0)
        {
            ImGui.TextColored(ColGray, Loc.T("Record 2-3 deaths to see which map mods & mechanics kill you most often.", "Запиши 2–3 смерти, чтобы увидеть, какие моды карт и механики убивают тебя чаще всего."));
            return;
        }

        var modGroups = deaths
            .SelectMany(d => d.MapMods.Where(m => m.Risk >= ModRiskLevel.Medium).GroupBy(m => m.StatKey, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
            .GroupBy(m => m.StatKey, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var key = g.Key;
                var cnt = g.Count();
                int runs = 0;
                if (_statsActiveCharOnly && _mapProfile.ModMapRuns != null)
                    _mapProfile.ModMapRuns.TryGetValue(key, out runs);
                int effRuns = Math.Max(runs, cnt);
                float rate = effRuns > 0 ? (float)cnt / effRuns * 100f : 0f;
                return new { Key = key, Sample = g.First(), Label = g.First().Label.Split(':')[0], Count = cnt, Runs = runs, EffRuns = effRuns, Rate = rate, Risk = g.First().Risk };
            })
            .OrderByDescending(x => x.Runs > 0 ? x.Rate : 0f)
            .ThenByDescending(x => x.Count)
            .ThenByDescending(x => x.Risk)
            .ToList();

        var minDeaths = Settings.MapRiskMinDeaths.Value;
        var minRate = _mapProfile.AutoBanMinDeathRatePct;
        var deadlyForRegex = modGroups
            .Where(x => x.Count >= minDeaths && (minRate <= 0 || x.Runs == 0 || x.Rate >= minRate))
            .Select(x => x.Sample)
            .ToList();
        if (deadlyForRegex.Count == 0)
            deadlyForRegex = modGroups.Select(x => x.Sample).ToList();

        var regex = MapModCatalog.BuildMapRerollRegex(deadlyForRegex);
        if (!string.IsNullOrEmpty(regex))
        {
            ImGui.Separator();
            ImGui.TextColored(ColGreen, Loc.T($"AUTO DEATH-HISTORY REGEX ({regex.Length}/250 chars):", $"АВТО-REGEX ПО ИСТОРИИ СМЕРТЕЙ ({regex.Length}/250 симв.):"));
            ImGui.SameLine();
            if (ImGui.SmallButton(Loc.T("Copy Death Regex", "Копировать Death Regex")))
            {
                CopyToClipboardSafe(regex);
                ShowToast(Loc.T("Death regex copied!", "Death Regex скопирован!"));
            }
            ImGui.TextWrapped(regex);
        }

        ImGui.Separator();
        ImGui.BeginChild("##StatsScroll", new Vector2(0, 0));
        ImGui.TextColored(ColRed, Loc.T("TOP MAP MODS YOU DIE TO MOST OFTEN:", "ТОП МОДОВ КАРТ ПО СМЕРТНОСТИ:"));
        foreach (var mg in modGroups.Take(12))
        {
            var pctOfDeaths = (float)mg.Count / deaths.Count * 100f;
            var runInfo = mg.Runs > 0
                ? Loc.T($" | {mg.Count}/{mg.EffRuns} maps = {mg.Rate:F0}% lethal", $" | {mg.Count}/{mg.EffRuns} карт = {mg.Rate:F0}% смертн.")
                : "";
            ImGui.TextColored(RiskColor(mg.Risk), Esc(Loc.T(
                $" - {mg.Label}: {mg.Count} deaths ({pctOfDeaths:F0}% of deaths){runInfo}",
                $" - {mg.Label}: {mg.Count} смертей ({pctOfDeaths:F0}% всех смертей){runInfo}")));
        }

        ImGui.Spacing();
        ImGui.TextColored(ColPurple, Loc.T("DEADLIEST MECHANICS:", "САМЫЕ ОПАСНЫЕ МЕХАНИКИ:"));
        foreach (var grp in deaths.GroupBy(d => d.LeagueMechanic).OrderByDescending(g => g.Count()))
        {
            var cnt = grp.Count();
            ImGui.Text(Esc(Loc.T(
                $" - {grp.Key}: {cnt} deaths ({(float)cnt / deaths.Count * 100f:F0}%)",
                $" - {grp.Key}: {cnt} смертей ({(float)cnt / deaths.Count * 100f:F0}%)")));
        }

        ImGui.Spacing();
        ImGui.TextColored(ColOrange, Loc.T("TOP DEBUFFS AT DEATH:", "ТОП ДЕБАФФОВ ПРИ СМЕРТИ:"));
        var debGroups = deaths
            .SelectMany(d => d.DebuffsAtDeath.Where(b => b.Risk >= ModRiskLevel.Medium))
            .GroupBy(b => b.DisplayName)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(10)
            .ToList();
        foreach (var dg in debGroups)
            ImGui.Text(Esc($" - {dg.Name}: {dg.Count} ({(float)dg.Count / deaths.Count * 100f:F0}%)"));

        ImGui.Spacing();
        ImGui.TextColored(ColCyan, Loc.T("DEATH TYPES:", "ТИПЫ СМЕРТЕЙ:"));
        foreach (var grp in deaths.GroupBy(d => d.CategoryLabel).OrderByDescending(g => g.Count()))
        {
            var cnt = grp.Count();
            ImGui.Text(Esc($" - {grp.Key}: {cnt} ({(float)cnt / deaths.Count * 100f:F0}%)"));
        }
        ImGui.EndChild();
    }

    private void RenderCurrentMapTab()
    {
        var area = GameController.Area?.CurrentArea;
        ImGui.Text(Loc.T(
            $"Current area: {area?.DisplayName ?? area?.Name ?? "-"} (lvl {area?.RealLevel ?? 0})",
            $"Текущая зона: {area?.DisplayName ?? area?.Name ?? "-"} (ур. {area?.RealLevel ?? 0})"));
        ImGui.Separator();

        if (_currentAltarMods.Count > 0)
        {
            ImGui.TextColored(ColPurple, Loc.T($"ALTAR / MID-MAP MODS ADDED AFTER ENTRY ({_currentAltarMods.Count}):", $"МОДЫ АЛТАРЕЙ, ДОБАВЛЕННЫЕ НА КАРТЕ ({_currentAltarMods.Count}):"));
            foreach (var a in _currentAltarMods)
                ImGui.TextColored(RiskColor(a.Risk), $" - {a.Label}");
            ImGui.Separator();
        }

        if (_currentMapMods.Count == 0)
        {
            ImGui.TextColored(ColGray, Loc.T("No map mods (Town/Hideout or non-map area).", "Модов карты нет (город, убежище или обычная локация)."));
            return;
        }

        ImGui.TextColored(ColCyan, Loc.T($"ALL MAP MODS ({_currentMapMods.Count}):", $"ВСЕ МОДЫ КАРТЫ ({_currentMapMods.Count}):"));
        ImGui.BeginChild("##CurrentMapModsScroll", new Vector2(0, 0));
        foreach (var m in _currentMapMods)
        {
            _mapModDeathCounts.TryGetValue(m.StatKey, out var pastDeaths);
            int runs = 0;
            _mapProfile.ModMapRuns?.TryGetValue(m.StatKey, out runs);
            int effRuns = Math.Max(runs, pastDeaths);
            float rate = effRuns > 0 ? (float)pastDeaths / effRuns * 100f : 0f;
            var suffix = pastDeaths > 0
                ? (runs > 0
                    ? Loc.T($"  [!] {pastDeaths}/{effRuns} maps = {rate:F0}% lethal", $"  [!] {pastDeaths}/{effRuns} карт = {rate:F0}% смертн.")
                    : Loc.T($"  [!] died on this mod: {pastDeaths}x", $"  [!] смертей на этом моде: {pastDeaths}"))
                : "";
            bool highRisk = pastDeaths >= Settings.MapRiskMinDeaths.Value &&
                            (_mapProfile.AutoBanMinDeathRatePct <= 0 || runs == 0 || rate >= _mapProfile.AutoBanMinDeathRatePct);
            ImGui.TextColored(highRisk ? ColRed : RiskColor(m.Risk), $" - {m.Label}{suffix}");
        }
        ImGui.EndChild();
    }

    private void PollMapAndAltarMods()
    {
        try
        {
            var stats = GameController.IngameState?.Data?.MapStats;
            if (stats == null || stats.Count == 0) return;

            var cleanStats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in stats)
            {
                if (kv.Value == 0) continue;
                var keyStr = kv.Key.ToString();
                if (keyStr.Contains("ItemQuantity", StringComparison.OrdinalIgnoreCase) ||
                    keyStr.Contains("ItemRarity", StringComparison.OrdinalIgnoreCase) ||
                    keyStr.Contains("PackSize", StringComparison.OrdinalIgnoreCase))
                    continue;
                cleanStats[keyStr] = kv.Value;
            }

            bool justCapturedBaseline = false;
            if (!_baselineCaptured && cleanStats.Count > 0)
            {
                _baselineMapStats = new Dictionary<string, int>(cleanStats, StringComparer.OrdinalIgnoreCase);
                _baselineCaptured = true;
                justCapturedBaseline = true;
            }

            var mapMods = new List<MapModEntry>();
            var altarMods = new List<MapModEntry>();

            foreach (var kv in cleanStats)
            {
                bool isNewOrIncreased = false;
                int displayVal = kv.Value;

                if (_baselineCaptured)
                {
                    if (!_baselineMapStats.TryGetValue(kv.Key, out var baseVal))
                        isNewOrIncreased = true;
                    else if (kv.Value != baseVal)
                    {
                        isNewOrIncreased = true;
                        displayVal = kv.Value - baseVal;
                    }
                }

                if (isNewOrIncreased)
                    altarMods.Add(MapModCatalog.ClassifyMapStat(kv.Key, displayVal, isAltarOrMidMap: true));

                mapMods.Add(MapModCatalog.ClassifyMapStat(kv.Key, kv.Value, isAltarOrMidMap: isNewOrIncreased && !_baselineMapStats.ContainsKey(kv.Key)));
            }

            _currentMapMods = mapMods.OrderByDescending(m => m.Risk).ThenBy(m => m.Label).ToList();
            _currentAltarMods = altarMods.OrderByDescending(m => m.Risk).ThenBy(m => m.Label).ToList();

            if (justCapturedBaseline)
                RecordMapModRuns(_currentMapMods);
        }
        catch { /* safe ignore */ }
    }

    private void RecordMapModRuns(List<MapModEntry> mapMods)
    {
        try
        {
            var area = GameController.Area?.CurrentArea;
            if (area == null || area.IsTown || area.IsHideout || area.IsPeaceful) return;

            var areaHash = GameController.IngameState?.Data?.CurrentAreaHash ?? 0;
            if (areaHash == 0 || areaHash == _lastRecordedRunsAreaHash) return;

            var keys = mapMods
                .Where(m => !m.IsAltarOrMidMap && m.Risk >= ModRiskLevel.Medium && !string.IsNullOrWhiteSpace(m.StatKey))
                .Select(m => m.StatKey)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            _lastRecordedRunsAreaHash = areaHash;
            if (keys.Count == 0) return;

            _mapProfile.ModMapRuns ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in keys)
            {
                _mapProfile.ModMapRuns.TryGetValue(key, out var runs);
                _mapProfile.ModMapRuns[key] = runs + 1;
            }
            SaveCharacterMapProfile();
        }
        catch { /* safe ignore */ }
    }

    private void ScanFriendlyMinions(DefenseSnapshot def)
    {
        try
        {
            var monsters = GameController.EntityListWrapper?.ValidEntitiesByType;
            if (monsters == null || !monsters.TryGetValue(EntityType.Monster, out var list)) return;

            foreach (var e in list)
            {
                if (e == null || !e.IsValid || !e.IsAlive || e.IsHostile) continue;
                var meta = e.Metadata ?? "";
                var path = e.Path ?? "";
                var rname = e.RenderName ?? "";
                if (meta.Contains("AnimatedArmour", StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains("AnimateGuardian", StringComparison.OrdinalIgnoreCase) ||
                    path.Contains("AnimatedArmour", StringComparison.OrdinalIgnoreCase) ||
                    path.Contains("AnimateGuardian", StringComparison.OrdinalIgnoreCase) ||
                    rname.Contains("Animate Guardian", StringComparison.OrdinalIgnoreCase) ||
                    rname.Contains("Аниматрон", StringComparison.OrdinalIgnoreCase))
                {
                    if (e.DistancePlayer <= 95f)
                        def.HasAnimateGuardianNearby = true;
                }
                else if (meta.Contains("Radiance", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("Radiant", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("CrusadeSentinel", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("TemplarSentinel", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("GuardianSentinel", StringComparison.OrdinalIgnoreCase) ||
                         meta.Contains("SentinelOfRadiance", StringComparison.OrdinalIgnoreCase) ||
                         (meta.Contains("Templar", StringComparison.OrdinalIgnoreCase) && meta.Contains("Sentinel", StringComparison.OrdinalIgnoreCase)) ||
                         path.Contains("Radiance", StringComparison.OrdinalIgnoreCase) ||
                         path.Contains("Radiant", StringComparison.OrdinalIgnoreCase) ||
                         path.Contains("CrusadeSentinel", StringComparison.OrdinalIgnoreCase) ||
                         path.Contains("SentinelOfRadiance", StringComparison.OrdinalIgnoreCase) ||
                         rname.Contains("Sentinel of Radiance", StringComparison.OrdinalIgnoreCase) ||
                         rname.Contains("Дозорный сияния", StringComparison.OrdinalIgnoreCase) ||
                         rname.Contains("Страж сияния", StringComparison.OrdinalIgnoreCase) ||
                         rname.Contains("Страж света", StringComparison.OrdinalIgnoreCase) ||
                         rname.Contains("сияния", StringComparison.OrdinalIgnoreCase))
                {
                    if (e.DistancePlayer <= 120f)
                        def.HasSentinelOfRadiance = true;
                }
            }
        }
        catch { /* safe ignore */ }
    }

    private void ScanNearbyThreats(DeathRecord rec)
    {
        var maxDist = Settings.EnemyScanRadius.Value;
        try
        {
            var byType = GameController.EntityListWrapper?.ValidEntitiesByType;
            if (byType == null) return;

            if (byType.TryGetValue(EntityType.Monster, out var monsters))
            {
                var threats = new List<NearbyThreat>();
                foreach (var e in monsters)
                {
                    if (e == null || !e.IsValid || !e.IsHostile) continue;
                    if (e.DistancePlayer > maxDist) continue;
                    if (e.Rarity < MonsterRarity.Magic) continue;

                    var mods = new List<string>();
                    var dangerMods = new List<string>();
                    try
                    {
                        var omp = e.GetComponent<ObjectMagicProperties>();
                        if (omp?.Mods != null)
                        {
                            foreach (var m in omp.Mods)
                            {
                                if (string.IsNullOrWhiteSpace(m) || MapModCatalog.IsIgnoredInternalMonsterMod(m)) continue;
                                mods.Add(m);
                                if (MapModCatalog.IsDangerousMonsterMod(m))
                                    dangerMods.Add(m);
                            }
                        }
                    }
                    catch { /* safe ignore */ }

                    var curSkill = "";
                    try
                    {
                        var actor = e.GetComponent<Actor>();
                        curSkill = actor?.CurrentAction?.Skill?.Name ?? "";
                    }
                    catch { /* safe ignore */ }

                    threats.Add(new NearbyThreat
                    {
                        EntityId = e.Id,
                        Name = string.IsNullOrWhiteSpace(e.RenderName) ? ShortMetadata(e.Metadata) : e.RenderName,
                        Rarity = e.Rarity.ToString(),
                        Metadata = e.Metadata ?? "",
                        Distance = e.DistancePlayer,
                        CurrentSkill = curSkill,
                        Mods = mods,
                        DangerousMods = dangerMods
                    });
                }

                rec.NearbyThreats = threats
                    .OrderByDescending(t => t.Rarity == "Unique" ? 3 : t.Rarity == "Rare" ? 2 : 1)
                    .ThenBy(t => t.Distance)
                    .Take(10)
                    .ToList();
            }

            if (byType.TryGetValue(EntityType.Effect, out var effects))
            {
                var effList = new List<NearbyEffect>();
                foreach (var e in effects)
                {
                    if (e == null || !e.IsValid || e.DistancePlayer > 45f) continue;
                    if (!MapModCatalog.IsDangerousEffect(e.Metadata)) continue;
                    effList.Add(new NearbyEffect
                    {
                        Name = ShortMetadata(e.Metadata),
                        Metadata = e.Metadata ?? "",
                        Distance = e.DistancePlayer
                    });
                }
                rec.NearbyEffects = effList
                    .GroupBy(x => x.Name)
                    .Select(g => g.OrderBy(x => x.Distance).First())
                    .OrderBy(x => x.Distance)
                    .Take(10)
                    .ToList();
            }
        }
        catch { /* safe ignore */ }
    }

    private string CaptureDeathScreenshotAsync()
    {
        try
        {
            Directory.CreateDirectory(_screenshotsDir);
            var fileName = $"death_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            var fullPath = Path.Combine(_screenshotsDir, fileName);

            var rect = GameController.Window.GetWindowRectangleTimeCache;
            int x = Math.Max(0, (int)rect.Left);
            int y = Math.Max(0, (int)rect.Top);
            int w = (int)rect.Width;
            int h = (int)rect.Height;
            if (w <= 100 || h <= 100)
            {
                var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
                x = bounds.X; y = bounds.Y; w = bounds.Width; h = bounds.Height;
            }

            Task.Run(() =>
            {
                try
                {
                    using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(x, y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                    }
                    bmp.Save(fullPath, ImageFormat.Png);
                    CleanupOldScreenshots();
                }
                catch { /* ignore screenshot failures */ }
            });

            return fullPath;
        }
        catch { return ""; }
    }

    private void CleanupOldScreenshots()
    {
        try
        {
            var files = new DirectoryInfo(_screenshotsDir)
                .GetFiles("death_*.png")
                .OrderByDescending(f => f.CreationTimeUtc)
                .Skip(Settings.MaxScreenshots.Value)
                .ToList();
            foreach (var f in files) f.Delete();
        }
        catch { /* ignore */ }
    }

    private void AddTestDeathRecord()
    {
        var rec = new DeathRecord
        {
            Timestamp = DateTime.Now,
            CharacterName = _activeCharName,
            IsNearDeath = false,
            IsTestRecord = true,
            AreaName = "T17 Fortress (TEST)",
            AreaLevel = 84,
            Category = DeathCategory.OneShot,
            MaxHp = 4201,
            MaxEs = 2701,
            LargestSingleHit = 6902,
            LargestHitPct = 100f,
            TimeToDieSec = 0.15f,
            WindowDurationSec = 6.0f,
            RemainingEsAtDeath = 0,
            PeakLatencyMs = 42,
            AvgLatencyMs = 34,
            MinFps = 112f,
            HpGraph = new float[] { 4201, 4201, 4201, 4201, 3900, 3900, 4150, 4201, 4201, 0 },
            EsGraph = new float[] { 2701, 2701, 2701, 2701, 1400, 1900, 2500, 2701, 2701, 0 },
            TimelineEvents = new List<TimelineEvent>
            {
                new() { SecondsBefore = 3.8f, NormalizedX = 0.36f, Kind = TimelineEventKind.FlaskUsed, ShortTag = "F+", Description = Loc.T("Pressed Granite Flask", "Прожата: Гранитная фласка") },
                new() { SecondsBefore = 0.65f, NormalizedX = 0.89f, Kind = TimelineEventKind.FlaskEnded, ShortTag = "F-", Description = Loc.T("Granite Flask ended", "Закончилась: Гранитная фласка") },
                new() { SecondsBefore = 0.45f, NormalizedX = 0.92f, Kind = TimelineEventKind.DefenseLost, ShortTag = "G-", Description = Loc.T("Molten Shell expired", "Спал Molten Shell") },
                new() { SecondsBefore = 0.30f, NormalizedX = 0.95f, Kind = TimelineEventKind.ChargesDropped, ShortTag = "E0", Description = Loc.T("Endurance Charges 5 -> 0", "Заряды выносливости 5 -> 0") }
            },
            DefensesAtDeath = new DefenseSnapshot
            {
                ActiveFlaskCount = 1,
                EnduranceCharges = 0,
                Rage = 40,
                HasSentinelOfRadiance = true,
                HasAnimateGuardianNearby = false,
                CharacterUsesSentinel = true,
                CharacterUsesAnimateGuardian = true,
                FireRes = 77,
                ColdRes = 76,
                LightRes = 62,
                ChaosRes = 75,
                ResistsAvailable = true
            },
            DebuffsAtDeath = new List<BuffSnapshot>
            {
                new() { Name = "shocked", DisplayName = "Shocked (increased damage taken!)", Charges = 28, Timer = 2.0f, SourceName = "Storm Strider Rare", SourceSkill = "LightningMirage", Risk = ModRiskLevel.Critical },
                new() { Name = "curse_elemental_weakness", DisplayName = "Curse: Elemental Weakness", Charges = 1, Timer = 9.0f, Risk = ModRiskLevel.Critical }
            },
            MapMods = new List<MapModEntry>
            {
                MapModCatalog.ClassifyMapStat("MapPlayerMaximumAllElementalResistances", -12),
                MapModCatalog.ClassifyMapStat("MapMonstersCriticalStrikeMultiplier", 45),
                MapModCatalog.ClassifyMapStat("MapUberModShaperTouched", 1),
            },
            AltarMods = new List<MapModEntry>
            {
                MapModCatalog.ClassifyMapStat("MapMonstersAdditionalElementalResistancePenetration", 15, isAltarOrMidMap: true)
            },
            CaughtAttackers = new List<HitAttackerSample>
            {
                new()
                {
                    MonsterName = "Soul Eater Essence Mob", Rarity = "Rare", SkillName = "LightningSlam", Distance = 18f,
                    AllMods = new() { "MonsterArchnemesisSoulEater", "MonsterArchnemesisHasted", "MonsterModOverwhelmPDR", "MonsterArchnemesisCritAura" },
                    DangerousMods = new() { "SoulEater", "Hasted", "OverwhelmPDR", "CritAura" }
                }
            },
            NearbyThreats = new List<NearbyThreat>
            {
                new()
                {
                    Name = "Soul Eater Essence Mob", Rarity = "Rare", Metadata = "Metadata/Monsters/Essence/EssenceMonster", Distance = 18f, CurrentSkill = "LightningSlam",
                    Mods = new() { "SoulEater", "Hasted", "OverwhelmPDR", "CritAura" },
                    DangerousMods = new() { "SoulEater", "Hasted", "OverwhelmPDR", "CritAura" }
                }
            },
            Spikes = new List<DamageSpike>
            {
                new() { SecondsBefore = 0.85f, HpLost = 301, EsLost = 1301, PoolPctLost = 23f, PoolAfter = 5300, Note = "" },
                new() { SecondsBefore = 0.00f, HpLost = 4201, EsLost = 2701, PoolPctLost = 100f, PoolAfter = 0, Note = "FATAL HIT", SuspectedAttacker = "Soul Eater Essence Mob: LightningSlam" }
            }
        };
        MapModCatalog.BuildVerdict(rec);
        SaveRecord(rec);
        _selectedIndex = 0;
        ShowToast(Loc.T("Test death added!", "Тестовая смерть добавлена!"));
    }
}
