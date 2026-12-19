using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using ExileCore.PoEMemory.Components;
using ExileCore.Shared.Enums;
using ImGuiNET;

namespace DeathRecap;

public partial class DeathRecapPlugin
{
    private static readonly (string Token, string Label, AudioAlertKind AudioKind)[] BombRules =
    {
        ("Volatile", "VOLATILE CORE", AudioAlertKind.Volatile),
        ("DetonateDead", "DETONATE DEAD", AudioAlertKind.DetonateDead),
        ("CorpseExplosion", "CORPSE EXPLOSION", AudioAlertKind.DetonateDead),
        ("LightningMirage", "LIGHTNING MIRAGE", AudioAlertKind.ManaSiphoner),
        ("ManaSiphoner", "MANA SIPHONER", AudioAlertKind.ManaSiphoner),
        ("Drowning", "DROWNING ORB", AudioAlertKind.Bomb),
        ("Sawblade", "SAWBLADES", AudioAlertKind.Bomb),
        ("Petrif", "PETRIFICATION", AudioAlertKind.Bomb),
        ("BearTrap", "BEAR TRAP", AudioAlertKind.Bomb),
        ("Meteor", "METEOR", AudioAlertKind.Volatile),
        ("SearingExarch", "EXARCH HAZARD", AudioAlertKind.Bomb),
        ("ShaperBeam", "SHAPER BEAM", AudioAlertKind.Bomb),
        ("StormCall", "STORM CALL", AudioAlertKind.Bomb),
    };

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    private const uint KEYEVENTF_KEYUP = 0x0002;

    private void CheckAutoPanicKey(Life life, double nowSec)
    {
        try
        {
            if (life == null || life.CurHP <= 0 || life.MaxHP <= 100) return;

            // 2.5s grace period after entering a map/portal so loading flickers never trigger logout
            if (nowSec - _areaEnteredAtSec < 2.5) return;

            int cd = Math.Max(1, Settings.AutoPanicCooldownSec.Value);
            if (nowSec - _lastAutoPanicSec < cd) return;

            // Only trigger when the PoE game window is actually active
            if (!GameController.Window.IsForeground()) return;

            int hpThr = Settings.AutoPanicHpPct.Value;
            int poolThr = Settings.AutoPanicPoolPct.Value;
            if (hpThr <= 0 && poolThr <= 0) return;

            float hpPct = life.CurHP * 100f / Math.Max(1, life.MaxHP);
            int maxPool = Math.Max(1, life.MaxHP + Math.Max(0, life.MaxES));
            int curPool = Math.Max(0, life.CurHP) + Math.Max(0, life.CurES);
            float poolPct = curPool * 100f / maxPool;

            bool hitHp = hpThr > 0 && hpPct < hpThr;
            bool hitPool = poolThr > 0 && poolPct < poolThr;
            if (!hitHp && !hitPool) return;

            var key = Settings.AutoPanicHotkey.Value.Key;
            if (key == Keys.None) return;

            _lastAutoPanicSec = nowSec;
            byte vk = (byte)((int)key & 0xFF);
            byte scan = (byte)MapVirtualKey(vk, 0);

            // Send via WinAPI keybd_event on background task so WH_KEYBOARD_LL (Awakened PoE Trade) catches it without blocking render thread
            Task.Run(async () =>
            {
                try
                {
                    keybd_event(vk, scan, 0, UIntPtr.Zero);
                    await Task.Delay(25).ConfigureAwait(false);
                    keybd_event(vk, scan, KEYEVENTF_KEYUP, UIntPtr.Zero);
                }
                catch { /* ignore */ }
            });

            ShowToast(Loc.T(
                $"AUTO-PANIC [{key}] (HP {hpPct:F0}% | Pool {poolPct:F0}%)",
                $"АВТО-СЕЙВ [{key}] (ХП {hpPct:F0}% | Пул {poolPct:F0}%)"));
        }
        catch { /* safe ignore */ }
    }

    private void ScanNearbyBombs(double nowSec)
    {
        _activeBombs.Clear();
        try
        {
            var byType = GameController.EntityListWrapper?.ValidEntitiesByType;
            if (byType == null) return;

            var maxDist = Settings.BombAlertRadius.Value;
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void CheckList(EntityType type)
            {
                if (!byType.TryGetValue(type, out var entities)) return;
                foreach (var e in entities)
                {
                    if (e == null || !e.IsValid || e.DistancePlayer > maxDist) continue;
                    var meta = e.Metadata ?? "";
                    foreach (var (tok, label, audioKind) in BombRules)
                    {
                        if (meta.Contains(tok, StringComparison.OrdinalIgnoreCase))
                        {
                            var msg = $"{label} (dist {e.DistancePlayer:F0})";
                            if (found.Add(label))
                                _activeBombs.Add((msg, audioKind));
                            break;
                        }
                    }
                }
            }

            CheckList(EntityType.Effect);
            CheckList(EntityType.Monster);

            if (_activeBombs.Count > 0 && Settings.BombAlertSound.Value)
            {
                var topKind = _activeBombs[0].AudioKind;
                _audio.Trigger(topKind, Settings.AudioAlertMode.Value, Settings.AudioVolume.Value, Settings.TtsSpeechRate.Value, nowSec, 2.5);
            }
        }
        catch { /* safe ignore */ }
    }

    private void UpdateLiveSafetyAlerts(TickSnapshot snap, double nowSec)
    {
        _liveSafetyWarnings.Clear();
        ScanFriendlyMinions(snap.Defenses);

        if (snap.Defenses.HasAnimateGuardianNearby) { _everSawAg = true; _cachedHasAg = true; }
        if (snap.Defenses.HasSentinelOfRadiance) { _everSawSentinel = true; _cachedHasSentinel = true; }

        if (snap.Defenses.ResistsAvailable)
        {
            if (snap.Defenses.FireRes < 75) _liveSafetyWarnings.Add($"LOW FIRE RES: {snap.Defenses.FireRes}%!");
            if (snap.Defenses.ColdRes < 75) _liveSafetyWarnings.Add($"LOW COLD RES: {snap.Defenses.ColdRes}%!");
            if (snap.Defenses.LightRes < 75) _liveSafetyWarnings.Add($"LOW LIGHTNING RES: {snap.Defenses.LightRes}%!");
        }

        if (_everSawAg && !snap.Defenses.HasAnimateGuardianNearby)
            _liveSafetyWarnings.Add(Loc.T(
                "ANIMATE GUARDIAN OUT OF RANGE / DEAD (no crit immunity!)",
                "АНИМАТРОН (AG) ДАЛЕКО ИЛИ УМЕР (нет защиты от критов!)"));

        if (_everSawSentinel && !snap.Defenses.HasSentinelOfRadiance)
            _liveSafetyWarnings.Add(Loc.T(
                "SENTINEL OF RADIANCE MISSING (-20% hit mitigation!)",
                "ПРОПАЛ ДОЗОРНЫЙ СИЯНИЯ / SENTINEL (-20% защиты от ударов!)"));

        if (_liveSafetyWarnings.Count > 0 && Settings.SafetyAlertSound.Value)
        {
            _audio.Trigger(AudioAlertKind.Safety, Settings.AudioAlertMode.Value, Settings.AudioVolume.Value, Settings.TtsSpeechRate.Value, nowSec, 5.0);
        }
    }

    private void UpdateLiveDegenDetector(double nowSec, TickSnapshot latest)
    {
        try
        {
            var window = _ringBuffer.Where(s => nowSec - s.TimeSec <= 0.75).ToList();
            if (window.Count < 8) return;

            int dropTicks = 0;
            int totalDrop = 0;
            int maxSingleTickDrop = 0;
            for (int i = 1; i < window.Count; i++)
            {
                int d = window[i - 1].Pool - window[i].Pool;
                if (d > 0)
                {
                    dropTicks++;
                    totalDrop += d;
                    if (d > maxSingleTickDrop) maxSingleTickDrop = d;
                }
            }

            double dt = Math.Max(0.25, window[^1].TimeSec - window[0].TimeSec);
            int ratePerSec = (int)(totalDrop / dt);
            bool isSmoothDrain = dropTicks >= 5 && maxSingleTickDrop < latest.MaxPool * 0.30f && ratePerSec >= 150;

            if (!isSmoothDrain) return;

            var causes = new List<string>();
            foreach (var deb in latest.Debuffs)
            {
                var low = deb.Name.ToLowerInvariant();
                if (low.Contains("bleed") || low.Contains("corrupted_blood") || low.Contains("ignite") ||
                    low.Contains("poison") || low.Contains("ground_") || low.Contains("degen") ||
                    low.Contains("siphoner") || low.Contains("burn") || low.Contains("caustic") ||
                    low.Contains("desecrat") || low.Contains("blood") || low.Contains("drowning") || deb.Risk >= ModRiskLevel.High)
                {
                    var label = deb.Charges > 1 ? $"{deb.DisplayName} x{deb.Charges}" : deb.DisplayName;
                    if (!causes.Contains(label)) causes.Add(label);
                }
            }

            if (causes.Count == 0)
            {
                var byType = GameController.EntityListWrapper?.ValidEntitiesByType;
                if (byType != null && byType.TryGetValue(EntityType.Effect, out var effects))
                {
                    foreach (var e in effects)
                    {
                        if (e == null || !e.IsValid || e.DistancePlayer > 18f) continue;
                        if (MapModCatalog.IsDangerousEffect(e.Metadata))
                        {
                            causes.Add(Loc.T("Ground/effect: ", "Лужа/эффект: ") + ShortMetadata(e.Metadata));
                            if (causes.Count >= 2) break;
                        }
                    }
                }
            }

            if (causes.Count == 0 && latest.Debuffs.Count > 0)
                causes.Add(latest.Debuffs[0].DisplayName);

            var reasonStr = causes.Count > 0 ? string.Join(", ", causes.Take(3)) : Loc.T("Unknown degen (ground/aura — move!)", "Неизвестная постепенка (лужа/аура — отойди!)");
            _liveDegenText = Loc.T($"[DEGEN -{ratePerSec}/sec] {reasonStr}", $"[ПОСТЕПЕНКА -{ratePerSec}/сек] {reasonStr}");
            _liveDegenUntil = nowSec + 1.1;

            if (Settings.DegenAlertSound.Value)
            {
                _audio.Trigger(AudioAlertKind.Degen, Settings.AudioAlertMode.Value, Settings.AudioVolume.Value, Settings.TtsSpeechRate.Value, nowSec, 3.5);
            }
        }
        catch { /* safe ignore */ }
    }

    private void RenderEldritchAltarWarnings()
    {
        try
        {
            var labels = GameController.IngameState?.IngameUi?.ItemsOnGroundLabelElement?.LabelsOnGround;
            if (labels == null || labels.Count == 0) return;

            var dl = ImGui.GetBackgroundDrawList();
            foreach (var lbl in labels)
            {
                if (lbl?.ItemOnGround == null || lbl.Label == null || !lbl.Label.IsVisible) continue;
                var meta = lbl.ItemOnGround.Metadata ?? "";
                if (!meta.Contains("TangleAltar", StringComparison.OrdinalIgnoreCase) &&
                    !meta.Contains("CleansingFireAltar", StringComparison.OrdinalIgnoreCase))
                    continue;

                var optionElements = new List<ExileCore.PoEMemory.Element>();
                CollectAltarOptionPanels(lbl.Label, optionElements, 0);

                foreach (var optEl in optionElements)
                {
                    if (!optEl.IsVisible) continue;
                    var rect = optEl.GetClientRect();
                    if (rect.Width < 80 || rect.Height < 25) continue;

                    var txt = CollectAllText(optEl, 0);
                    if (string.IsNullOrWhiteSpace(txt)) continue;

                    var (risk, reasons) = MapModCatalog.EvaluateAltarText(txt);
                    Vector4 col = risk switch
                    {
                        ModRiskLevel.Critical => ColRed,
                        ModRiskLevel.High => ColOrange,
                        ModRiskLevel.Medium => ColYellow,
                        _ => ColGreen
                    };
                    uint uCol = ImGui.ColorConvertFloat4ToU32(col);
                    uint uBg = ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.06f, 0.10f, 0.90f));

                    var p1 = new Vector2(rect.Left, rect.Top);
                    var p2 = new Vector2(rect.Right, rect.Bottom);
                    dl.AddRect(p1, p2, uCol, 3f);
                    if (risk >= ModRiskLevel.High)
                        dl.AddRect(p1 + new Vector2(1, 1), p2 - new Vector2(1, 1), uCol, 3f);

                    string badge = risk >= ModRiskLevel.High
                        ? $"{Loc.T("[DANGER!]", "[ОПАСНО!]")} {string.Join(" | ", reasons.Take(2))}"
                        : (risk == ModRiskLevel.Medium ? $"{Loc.T("[CAUTION]", "[ОСТОРОЖНО]")} {string.Join(" | ", reasons.Take(1))}" : Loc.T("[SAFE]", "[БЕЗОПАСНО]"));
                    var ts = ImGui.CalcTextSize(badge);
                    var tp = new Vector2(rect.Left, Math.Max(4, rect.Top - ts.Y - 4));
                    dl.AddRectFilled(tp - new Vector2(4, 2), tp + ts + new Vector2(4, 2), uBg, 3f);
                    dl.AddText(tp, uCol, badge);
                }
            }
        }
        catch { /* safe ignore */ }
    }

    private void RenderSacredFloraOverlay()
    {
        try
        {
            var labels = GameController.IngameState?.IngameUi?.ItemsOnGroundLabelElement?.LabelsOnGround;
            if (labels == null || labels.Count == 0) return;

            var targets = _mapProfile?.SacredFloraJackpotIds ?? SacredFloraHelper.GetDefaultJackpotIds();
            var dl = ImGui.GetBackgroundDrawList();
            var nowSec = GameController.ElapsedMs / 1000.0;
            uint uBg = ImGui.ColorConvertFloat4ToU32(new Vector4(0.05f, 0.05f, 0.09f, 0.92f));

            foreach (var lbl in labels)
            {
                if (lbl?.ItemOnGround == null || lbl.Label == null || !lbl.Label.IsVisible) continue;
                var ent = lbl.ItemOnGround;
                var meta = ent.Metadata ?? ent.Path ?? "";
                var rect = lbl.Label.GetClientRect();
                if (rect.Width < 30 || rect.Height < 14) continue;

                var txt = CollectAllText(lbl.Label, 0);
                if (!SacredFloraHelper.IsSacredFloraLabel(meta, txt)) continue;

                bool isBoss = SacredFloraHelper.IsBossSpecimen(meta, txt);
                bool isNormal = false;
                List<string> internalMods = null;
                try
                {
                    if (ent.TryGetComponent<ObjectMagicProperties>(out var omp) && omp != null)
                    {
                        isNormal = omp.Rarity == MonsterRarity.White;
                        if (omp.Mods != null && omp.Mods.Count > 0)
                            internalMods = omp.Mods.ToList();
                    }
                }
                catch { /* ignore */ }

                bool requireCombo = _mapProfile?.SacredFloraRequireT3Combo ?? true;
                var eval = SacredFloraHelper.Evaluate(txt, internalMods, targets, isNormal, isBoss, requireCombo);

                Vector4 col = eval.Verdict switch
                {
                    SacredFloraVerdict.BossSpecimen => ColPurple,
                    SacredFloraVerdict.Jackpot => ColGold,
                    SacredFloraVerdict.Good => eval.HasExtraT3 ? ColGreen : ColCyan,
                    SacredFloraVerdict.Normal => ColWhite,
                    _ => ColGray
                };
                uint uCol = ImGui.ColorConvertFloat4ToU32(col);

                var p1 = new Vector2(rect.Left, rect.Top);
                var p2 = new Vector2(rect.Right, rect.Bottom);
                dl.AddRect(p1, p2, uCol, 3f);
                if (eval.Verdict == SacredFloraVerdict.Jackpot || eval.Verdict == SacredFloraVerdict.BossSpecimen)
                {
                    dl.AddRect(p1 - new Vector2(1, 1), p2 + new Vector2(1, 1), uCol, 3f);
                    dl.AddRect(p1 - new Vector2(2, 2), p2 + new Vector2(2, 2), uCol, 3f);
                }

                string jackpotPrefix = eval.BestComboRank switch
                {
                    1 => Loc.T("[STOP! #1 TOP] ", "[СТОП! #1 ТОП] "),
                    >= 2 and <= 6 => Loc.T($"[STOP! #{eval.BestComboRank} COMBO] ", $"[СТОП! #{eval.BestComboRank} КОМБО] "),
                    _ => Loc.T("[STOP! JACKPOT] ", "[СТОП! ДОРОГОЙ] ")
                };

                string goodPrefix = requireCombo
                    ? (eval.HasExtraT3
                        ? Loc.T("[T3 — NO PAIR] ", "[ЕСТЬ T3 — НЕТ ПАРЫ] ")
                        : Loc.T("[NO T3 — REROLL] ", "[БЕЗ T3 — КРУТИ] "))
                    : Loc.T("[GOOD] ", "[ХОРОШИЙ] ");

                string badge = eval.Verdict switch
                {
                    SacredFloraVerdict.BossSpecimen => Loc.T("[HARVEST BOSS!]", "[БОСС РОЩИ!]"),
                    SacredFloraVerdict.Jackpot =>
                        jackpotPrefix +
                        string.Join(" + ", eval.Jackpots.Select(x => x.DisplayShort)) +
                        (eval.Goods.Count > 0 ? " | +" + string.Join(", ", eval.Goods.Take(2).Select(x => x.DisplayShort)) : ""),
                    SacredFloraVerdict.Good =>
                        goodPrefix + string.Join(" + ", eval.Goods.Take(3).Select(x => x.DisplayShort)),
                    SacredFloraVerdict.Normal =>
                        Loc.T("[NORMAL - ALCH / ALT]", "[ОБЫЧНЫЙ — КИНЬ АЛХИМКУ]"),
                    _ =>
                        Loc.T("[REROLL]", "[КРУТИ ДАЛЬШЕ]")
                };

                var ts = ImGui.CalcTextSize(badge);
                var tp = new Vector2(rect.Left, Math.Max(4, rect.Top - ts.Y - 5));
                dl.AddRectFilled(tp - new Vector2(5, 2), tp + ts + new Vector2(5, 2), uBg, 3f);
                dl.AddRect(tp - new Vector2(5, 2), tp + ts + new Vector2(5, 2), uCol, 3f);
                dl.AddText(tp, uCol, badge);

                // Play STOP-SAFE chime once when a bush rolls into a Jackpot
                if (eval.Verdict == SacredFloraVerdict.Jackpot && Settings.SacredFloraJackpotSound.Value)
                {
                    if (!_lastFloraSignatures.TryGetValue(ent.Id, out var prevSig) || prevSig != eval.Signature)
                    {
                        _lastFloraSignatures[ent.Id] = eval.Signature;
                        if (prevSig != null) // trigger on roll change (or first seen jackpot)
                            _audio.Trigger(AudioAlertKind.CraftSafe, Settings.AudioAlertMode.Value, Settings.AudioVolume.Value, Settings.TtsSpeechRate.Value, nowSec, 0.8);
                        else
                            _audio.Trigger(AudioAlertKind.CraftSafe, Settings.AudioAlertMode.Value, Settings.AudioVolume.Value, Settings.TtsSpeechRate.Value, nowSec, 1.5);
                    }
                }
                else
                {
                    _lastFloraSignatures[ent.Id] = eval.Signature;
                }
            }
        }
        catch { /* safe ignore */ }
    }

    private static void CollectAltarOptionPanels(ExileCore.PoEMemory.Element el, List<ExileCore.PoEMemory.Element> results, int depth)
    {
        if (el == null || depth > 4) return;
        var children = el.Children;
        if (children == null || children.Count == 0) return;

        if (children.Count == 2 && depth <= 2)
        {
            var r0 = children[0].GetClientRect();
            var r1 = children[1].GetClientRect();
            if (r0.Width > 120 && r1.Width > 120 && r0.Height > 30 && r1.Height > 30)
            {
                results.Add(children[0]);
                results.Add(children[1]);
                return;
            }
        }
        foreach (var ch in children)
            CollectAltarOptionPanels(ch, results, depth + 1);
    }

    private static string CollectAllText(ExileCore.PoEMemory.Element el, int depth)
    {
        if (el == null || depth > 5) return "";
        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrWhiteSpace(el.Text))
            sb.AppendLine(el.Text);
        if (el.Children != null)
        {
            foreach (var ch in el.Children)
                sb.Append(CollectAllText(ch, depth + 1));
        }
        return sb.ToString();
    }

    private void RenderDeathSpotAndKillerMarkers()
    {
        if (!_hasDeathSpot) return;
        var curHash = GameController.IngameState?.Data?.CurrentAreaHash ?? 0;
        if (curHash == 0 || curHash != _lastDeathAreaHash) return;

        var cam = GameController.IngameState?.Camera;
        if (cam == null) return;

        var dl = ImGui.GetBackgroundDrawList();

        try
        {
            var scr = cam.WorldToScreen(_lastDeathWorldPos);
            if (scr.X > 10 && scr.Y > 10 && scr.X < cam.Width - 10 && scr.Y < cam.Height - 10)
            {
                var p = new Vector2(scr.X, scr.Y);
                uint colRed = ImGui.ColorConvertFloat4ToU32(ColRed);
                uint colBg = ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.08f, 0.12f, 0.85f));
                dl.AddCircle(p, 16f, colRed, 24, 2.5f);
                dl.AddLine(p + new Vector2(-10, -10), p + new Vector2(10, 10), colRed, 2.5f);
                dl.AddLine(p + new Vector2(10, -10), p + new Vector2(-10, 10), colRed, 2.5f);
                var label = "DEATH SPOT";
                var ts = ImGui.CalcTextSize(label);
                var tp = p + new Vector2(-ts.X / 2f, -34f);
                dl.AddRectFilled(tp - new Vector2(4, 2), tp + ts + new Vector2(4, 2), colBg, 3f);
                dl.AddText(tp, colRed, label);
            }
        }
        catch { /* ignore */ }

        if (_lastDeathKillerIds.Count == 0) return;
        try
        {
            var byType = GameController.EntityListWrapper?.ValidEntitiesByType;
            if (byType == null || !byType.TryGetValue(EntityType.Monster, out var monsters)) return;

            uint colOrange = ImGui.ColorConvertFloat4ToU32(ColOrange);
            uint colBg = ImGui.ColorConvertFloat4ToU32(new Vector4(0.15f, 0.04f, 0.04f, 0.88f));

            foreach (var e in monsters)
            {
                if (e == null || !e.IsValid || !e.IsAlive || !e.IsHostile) continue;
                if (!_lastDeathKillerIds.Contains(e.Id)) continue;

                var scr = cam.WorldToScreen(e.PosNum);
                if (scr.X < 10 || scr.Y < 10 || scr.X > cam.Width - 10 || scr.Y > cam.Height - 10) continue;

                var p = new Vector2(scr.X, scr.Y);
                dl.AddCircle(p, 24f, colOrange, 28, 3.0f);
                var tag = $"[!] KILLER: {e.RenderName}";
                var ts = ImGui.CalcTextSize(tag);
                var tp = p + new Vector2(-ts.X / 2f, -44f);
                dl.AddRectFilled(tp - new Vector2(5, 2), tp + ts + new Vector2(5, 2), colBg, 3f);
                dl.AddText(tp, colOrange, tag);
            }
        }
        catch { /* ignore */ }
    }

    private void RenderMapRiskBanner(bool editMode)
    {
        var risky = new List<string>();
        var badAltars = new List<string>();

        if (!editMode)
        {
            var area = GameController.Area?.CurrentArea;
            if (area == null || area.IsTown || area.IsHideout || area.IsPeaceful) return;
            if (_currentMapMods.Count == 0 && _currentAltarMods.Count == 0) return;

            var minDeaths = Settings.MapRiskMinDeaths.Value;
            var minRate = _mapProfile.AutoBanMinDeathRatePct;
            foreach (var m in _currentMapMods.Where(x => x.Risk >= ModRiskLevel.High))
            {
                if (!_mapModDeathCounts.TryGetValue(m.StatKey, out var deaths) || deaths < minDeaths) continue;
                int runs = 0;
                _mapProfile.ModMapRuns?.TryGetValue(m.StatKey, out runs);
                int effRuns = Math.Max(runs, deaths);
                float rate = effRuns > 0 ? (float)deaths / effRuns * 100f : 0f;
                if (minRate > 0 && rate < minRate) continue;
                var detail = runs > 0 ? $"{deaths}/{effRuns} = {rate:F0}%" : Loc.T($"{deaths} deaths", $"смертей: {deaths}");
                risky.Add($"{m.Label} ({detail})");
            }

            badAltars = _currentAltarMods
                .Where(a => a.Risk >= ModRiskLevel.High)
                .Select(a => a.Label)
                .ToList();

            if (risky.Count == 0 && badAltars.Count == 0) return;
        }

        if (BeginDraggableHud("##DeathRecapRiskBanner", Settings.MapRiskPosX, Settings.MapRiskPosY, editMode, bgAlpha: 0.78f))
        {
            if (editMode && risky.Count == 0 && badAltars.Count == 0)
            {
                ImGui.TextColored(ColRed, Loc.T("RISKY MAP BANNER (drag to move)", "БАННЕР РИСКА КАРТЫ (перетащи мышкой)"));
                ImGui.TextColored(ColOrange, " - -12% Max Elemental Resistances");
            }
            else
            {
                if (risky.Count > 0)
                {
                    ImGui.TextColored(ColRed, Loc.T("RISKY MAP (mods from your past deaths):", "ОПАСНАЯ КАРТА (моды из твоих смертей):"));
                    foreach (var line in risky.Take(4))
                        ImGui.TextColored(ColOrange, Esc(" - " + line));
                }
                if (badAltars.Count > 0)
                {
                    ImGui.TextColored(ColPurple, Loc.T("DANGEROUS ALTAR MODS ACTIVE:", "ОПАСНЫЕ МОДЫ АЛТАРЯ:"));
                    foreach (var line in badAltars.Take(3))
                        ImGui.TextColored(ColYellow, Esc(" - " + line));
                }
            }
        }
        ImGui.End();
    }

    private void RenderLiveSafetyBanner(bool editMode)
    {
        if (BeginDraggableHud("##DeathRecapLiveSafety", Settings.LiveSafetyPosX, Settings.LiveSafetyPosY, editMode, bgAlpha: 0.84f))
        {
            if (editMode && _liveSafetyWarnings.Count == 0)
                ImGui.TextColored(ColRed, Loc.T("[!] LIVE SAFETY ALERT (drag to move)", "[!] АЛЕРТ ЗАЩИТ (перетащи мышкой)"));
            else
            {
                foreach (var w in _liveSafetyWarnings)
                    ImGui.TextColored(ColRed, Esc("[!] " + w));
            }
        }
        ImGui.End();
    }

    private void RenderLiveDegenBanner(bool editMode)
    {
        if (BeginDraggableHud("##DeathRecapLiveDegen", Settings.LiveDegenPosX, Settings.LiveDegenPosY, editMode, bgAlpha: 0.88f))
        {
            var txt = string.IsNullOrEmpty(_liveDegenText)
                ? Loc.T("[DEGEN -1200/sec] Ground / DoT Alert (drag)", "[ПОСТЕПЕНКА -1200/сек] Алерт луж/DoT (перетащи)")
                : _liveDegenText;
            ImGui.TextColored(ColOrange, Esc(txt));
        }
        ImGui.End();
    }

    private void RenderBombAlertBanner(bool editMode)
    {
        if (BeginDraggableHud("##DeathRecapBombAlert", Settings.BombAlertPosX, Settings.BombAlertPosY, editMode, bgAlpha: 0.88f))
        {
            if (editMode && _activeBombs.Count == 0)
                ImGui.TextColored(ColYellow, Loc.T("[DODGE!] VOLATILE CORE / BOMB ALERT (drag)", "[ОТХОДИ!] АЛЕРТ БОМБ / VOLATILE (перетащи)"));
            else
            {
                foreach (var (b, _) in _activeBombs.Take(3))
                    ImGui.TextColored(ColYellow, Loc.T("[DODGE!] ", "[ОТХОДИ!] ") + Esc(b));
            }
        }
        ImGui.End();
    }

    // ==================== XP TRACKER HUD & TAB ====================
    private void RenderXpHud(bool editMode)
    {
        if (!editMode && _xpTracker.CurrentLevel <= 0) return;

        if (BeginDraggableHud("##DeathRecapXpHud", Settings.XpHudPosX, Settings.XpHudPosY, editMode, bgAlpha: 0.80f))
        {
            double netPctH = _xpTracker.GetSessionNetPctPerHour();
            double netMH = _xpTracker.GetSessionNetMillionsPerHour();
            var eta = _xpTracker.GetEtaToNextLevel();

            ImGui.TextColored(ColCyan, Loc.T($"Lvl {_xpTracker.CurrentLevel} ({_xpTracker.CurrentLevelPct:F2}%%)", $"Ур. {_xpTracker.CurrentLevel} ({_xpTracker.CurrentLevelPct:F2}%%)"));
            ImGui.SameLine();
            ImGui.TextColored(netPctH >= 0 ? ColGreen : ColRed, Loc.T($"| {netPctH:+0.0;-0.0;0.0}%%/h ({netMH:+0.0;-0.0;0.0}M/h)", $"| {netPctH:+0.0;-0.0;0.0}%%/ч ({netMH:+0.0;-0.0;0.0}M/ч)"));
            ImGui.SameLine();
            ImGui.TextColored(ColGray, Loc.T($"| ETA: {eta}", $"| До апа: {eta}"));

            var run = _xpTracker.ActiveRun;
            if (run != null)
            {
                var dur = TimeSpan.FromSeconds(run.DurationSec);
                ImGui.SameLine();
                ImGui.TextColored(ColWhite, Loc.T($"| Map: {run.NetLevelPct:+0.00;-0.00;0.00}%% ({(int)dur.TotalMinutes}:{dur.Seconds:D2})", $"| Карта: {run.NetLevelPct:+0.00;-0.00;0.00}%% ({(int)dur.TotalMinutes}:{dur.Seconds:D2})"));
            }

            if (_xpTracker.SessionLostXp > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColRed, Loc.T($"| Lost: -{_xpTracker.XpToLevelPct(_xpTracker.SessionLostXp):F1}%%", $"| Потери: -{_xpTracker.XpToLevelPct(_xpTracker.SessionLostXp):F1}%%"));
            }

            if (_xpTracker.LowXpAlert)
            {
                ImGui.SameLine();
                ImGui.TextColored(ColYellow, Loc.T("| [Low XP/min -> Next map!]", "| [Мало XP/мин -> След. карта!]"));
            }
        }
        ImGui.End();
    }

    private void RenderXpTab()
    {
        double earnedPct = _xpTracker.XpToLevelPct(_xpTracker.SessionGrossXp);
        double lostPct = _xpTracker.XpToLevelPct(_xpTracker.SessionLostXp);
        double netPct = earnedPct - lostPct;
        var activeTs = TimeSpan.FromSeconds(_xpTracker.SessionActiveSec);

        ImGui.TextColored(ColCyan, Loc.T(
            $"Level {_xpTracker.CurrentLevel} ({_xpTracker.CurrentLevelPct:F2}%%)  |  ETA to {_xpTracker.CurrentLevel + 1}: {_xpTracker.GetEtaToNextLevel()}",
            $"Уровень {_xpTracker.CurrentLevel} ({_xpTracker.CurrentLevelPct:F2}%%)  |  До {_xpTracker.CurrentLevel + 1} ур.: {_xpTracker.GetEtaToNextLevel()}"));
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Reset Session", "Сбросить сессию")))
        {
            _xpTracker.ResetSession(GameController.ElapsedMs / 1000.0);
            ShowToast(Loc.T("XP session reset.", "Сессия опыта сброшена."));
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Clear Map Log", "Очистить журнал")))
        {
            _xpTracker.ClearHistory();
            ShowToast(Loc.T("Map XP log cleared.", "Журнал карт очищен."));
        }

        ImGui.Text(Loc.T(
            $"Combat time: {(int)activeTs.TotalMinutes}m {activeTs.Seconds:D2}s  |  Gross XP/h: +{_xpTracker.GetSessionGrossPctPerHour():F1}%%/h  |  Net XP/h: {_xpTracker.GetSessionNetPctPerHour():+0.0;-0.0;0.0}%%/h ({_xpTracker.GetSessionNetMillionsPerHour():+0.0;-0.0;0.0}M/h)",
            $"В бою: {(int)activeTs.TotalMinutes}м {activeTs.Seconds:D2}с  |  Грязный XP/ч: +{_xpTracker.GetSessionGrossPctPerHour():F1}%%/ч  |  Чистый XP/ч: {_xpTracker.GetSessionNetPctPerHour():+0.0;-0.0;0.0}%%/ч ({_xpTracker.GetSessionNetMillionsPerHour():+0.0;-0.0;0.0}M/ч)"));
        ImGui.TextColored(ColGreen, Loc.T($"Session Earned: +{earnedPct:F2}%%", $"Набрано за сессию: +{earnedPct:F2}%%"));
        ImGui.SameLine();
        ImGui.TextColored(lostPct > 0 ? ColRed : ColGray, Loc.T($" | Lost on Deaths ({_xpTracker.SessionDeaths}): -{lostPct:F2}%%", $" | Потеряно на смертях ({_xpTracker.SessionDeaths}): -{lostPct:F2}%%"));
        ImGui.SameLine();
        ImGui.TextColored(netPct >= 0 ? ColCyan : ColRed, Loc.T($" | Net: {netPct:+0.00;-0.00;0.00}%%", $" | Итого: {netPct:+0.00;-0.00;0.00}%%"));

        if (_xpTracker.ActiveRun != null)
        {
            var r = _xpTracker.ActiveRun;
            var d = TimeSpan.FromSeconds(r.DurationSec);
            ImGui.TextColored(ColYellow, Loc.T(
                $"Active Map: {r.AreaName} (lvl {r.AreaLevel}) | {(int)d.TotalMinutes}:{d.Seconds:D2} | Net {r.NetLevelPct:+0.00;-0.00;0.00}%% ({r.NetPctPerHour:+0.0;-0.0;0.0}%%/h) | Deaths: {r.Deaths}",
                $"Текущая карта: {r.AreaName} (ур. {r.AreaLevel}) | {(int)d.TotalMinutes}:{d.Seconds:D2} | Чистый {r.NetLevelPct:+0.00;-0.00;0.00}%% ({r.NetPctPerHour:+0.0;-0.0;0.0}%%/ч) | Смертей: {r.Deaths}"));
        }

        ImGui.Separator();

        var runs = _xpTracker.Runs;
        if (runs.Count == 0)
        {
            ImGui.TextColored(ColGray, Loc.T("Finish 1-2 maps to see your Map XP/hour leaderboard here.", "Пройди 1–2 карты, чтобы увидеть рейтинг карт по XP/час."));
            return;
        }

        ImGui.TextColored(ColGreen, Loc.T("BEST MAPS BY NET XP/HOUR:", "ЛУЧШИЕ КАРТЫ ПО ЧИСТОМУ XP/ЧАС:"));
        var byMap = runs
            .GroupBy(r => r.AreaName)
            .Select(g => new
            {
                Area = g.Key,
                Count = g.Count(),
                AvgDur = g.Average(x => x.DurationSec),
                AvgNetPct = g.Average(x => x.NetLevelPct),
                AvgGrossPctH = g.Average(x => x.GrossPctPerHour),
                AvgNetPctH = g.Average(x => x.NetPctPerHour),
                Deaths = g.Sum(x => x.Deaths)
            })
            .OrderByDescending(x => x.AvgNetPctH)
            .Take(10)
            .ToList();

        foreach (var bm in byMap)
        {
            var dur = TimeSpan.FromSeconds(bm.AvgDur);
            var col = bm.Deaths > 0 ? ColOrange : (bm.AvgNetPctH >= 20 ? ColGreen : ColWhite);
            ImGui.TextColored(col, Loc.T(
                $" - {bm.Area} ({bm.Count} runs, avg {(int)dur.TotalMinutes}:{dur.Seconds:D2}): avg {bm.AvgNetPct:+0.00;-0.00;0.00}%%/map | Net {bm.AvgNetPctH:+0.0;-0.0;0.0}%%/h (Gross +{bm.AvgGrossPctH:F1}%%/h) | Deaths: {bm.Deaths}",
                $" - {bm.Area} ({bm.Count} карт, ср. {(int)dur.TotalMinutes}:{dur.Seconds:D2}): ср. {bm.AvgNetPct:+0.00;-0.00;0.00}%%/карта | Чист. {bm.AvgNetPctH:+0.0;-0.0;0.0}%%/ч (Грязн. +{bm.AvgGrossPctH:F1}%%/ч) | Смертей: {bm.Deaths}"));
        }

        ImGui.Separator();
        ImGui.TextColored(ColCyan, Loc.T($"RECENT MAPS ({runs.Count}):", $"ПОСЛЕДНИЕ КАРТЫ ({runs.Count}):"));
        ImGui.BeginChild("##XpRunsScroll", new Vector2(0, 0));
        foreach (var r in runs.Take(40))
        {
            var dur = TimeSpan.FromSeconds(r.DurationSec);
            var col = r.Deaths > 0 ? ColRed : (r.NetLevelPct >= 1.5 ? ColGreen : ColGray);
            ImGui.TextColored(col, Loc.T(
                $" {r.Timestamp:dd.MM HH:mm} | {r.AreaName} (lvl {r.AreaLevel}) | {(int)dur.TotalMinutes}:{dur.Seconds:D2} | {r.NetLevelPct:+0.00;-0.00;0.00}%% ({r.NetPctPerHour:+0.0;-0.0;0.0}%%/h) | +{r.GrossXpGained / 1_000_000.0:F2}M | Deaths: {r.Deaths}",
                $" {r.Timestamp:dd.MM HH:mm} | {r.AreaName} (ур. {r.AreaLevel}) | {(int)dur.TotalMinutes}:{dur.Seconds:D2} | {r.NetLevelPct:+0.00;-0.00;0.00}%% ({r.NetPctPerHour:+0.0;-0.0;0.0}%%/ч) | +{r.GrossXpGained / 1_000_000.0:F2}M | Смертей: {r.Deaths}"));
        }
        ImGui.EndChild();
    }
}
