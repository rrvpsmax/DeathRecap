using System;
using System.Collections.Generic;
using System.Numerics;
using ExileCore.PoEMemory.Elements;
using ExileCore.PoEMemory.Elements.InventoryElements;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using ImGuiNET;

namespace DeathRecap;

public partial class DeathRecapPlugin
{
    private void RenderStashAndInventoryMapHighlights()
    {
        _visibleJuicyMaps = 0;
        _visibleSafeMaps = 0;
        _visiblePrepMaps = 0;
        _visibleLowQpMaps = 0;
        _visibleCautionMaps = 0;
        _visibleRerollMaps = 0;
        _visibleBrickedMaps = 0;

        try
        {
            var ui = GameController.IngameState?.IngameUi;
            if (ui == null) return;

            var dl = ImGui.GetBackgroundDrawList();

            var invPanel = ui.InventoryPanel;
            if (invPanel != null && invPanel.IsVisible)
            {
                var playerInv = invPanel[InventoryIndex.PlayerInventory];
                DrawMapHighlightsForInventory(playerInv, dl);
            }

            var stash = ui.StashElement;
            if (stash != null && stash.IsVisible)
            {
                var vis = stash.VisibleStash;
                if (vis != null && vis.IsVisible)
                {
                    DrawMapHighlightsForInventory(vis, dl);
                    if (vis.SubInventories != null)
                    {
                        foreach (var sub in vis.SubInventories)
                        {
                            if (sub != null && sub.IsVisible)
                                DrawMapHighlightsForInventory(sub, dl);
                        }
                    }
                }
            }
        }
        catch { /* safe ignore */ }
    }

    private void DrawMapHighlightsForInventory(Inventory inv, ImDrawListPtr dl)
    {
        if (inv == null) return;
        IList<NormalInventoryItem> items;
        try { items = inv.VisibleInventoryItems; } catch { return; }
        if (items == null || items.Count == 0) return;

        foreach (var slot in items)
        {
            if (slot == null || slot.Item == null || !MapCrafter.IsMapEntity(slot.Item)) continue;

            var rect = slot.GetClientRect();
            if (rect.Width < 10 || rect.Height < 10) continue;

            var eval = MapCrafter.EvaluateMapItem(slot.Item, _mapProfile, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value);
            Vector4 col;
            switch (eval.Verdict)
            {
                case MapCraftVerdict.Juicy:
                    col = ColGold;
                    _visibleJuicyMaps++;
                    _visibleSafeMaps++;
                    break;
                case MapCraftVerdict.Safe:
                    col = ColGreen;
                    _visibleSafeMaps++;
                    break;
                case MapCraftVerdict.NeedsPrep:
                    col = ColWhite;
                    _visiblePrepMaps++;
                    break;
                case MapCraftVerdict.LowQuantOrPack:
                    col = ColCyan;
                    _visibleLowQpMaps++;
                    break;
                case MapCraftVerdict.Caution:
                    col = ColOrange;
                    _visibleCautionMaps++;
                    break;
                case MapCraftVerdict.BrickedCorrupted:
                    col = ColPurple;
                    _visibleBrickedMaps++;
                    break;
                default:
                    col = ColRed;
                    _visibleRerollMaps++;
                    break;
            }

            var p1 = new Vector2(rect.Left + 2, rect.Top + 2);
            var p2 = new Vector2(rect.Right - 2, rect.Bottom - 2);
            bool isBad = eval.Verdict == MapCraftVerdict.DangerReroll || eval.Verdict == MapCraftVerdict.BrickedCorrupted;
            bool isJuicy = eval.Verdict == MapCraftVerdict.Juicy;
            uint uCol = ImGui.ColorConvertFloat4ToU32(col);
            uint uFill = ImGui.ColorConvertFloat4ToU32(new Vector4(col.X, col.Y, col.Z, isBad ? 0.24f : isJuicy ? 0.18f : 0.10f));

            dl.AddRectFilled(p1, p2, uFill, 2f);
            dl.AddRect(p1, p2, uCol, 2f);
            if (isBad || isJuicy)
                dl.AddRect(p1 + new Vector2(1, 1), p2 - new Vector2(1, 1), uCol, 2f);

            if (isBad)
            {
                dl.AddLine(p1 + new Vector2(4, 4), p2 - new Vector2(4, 4), uCol, 1.8f);
                dl.AddLine(new Vector2(p2.X - 4, p1.Y + 4), new Vector2(p1.X + 4, p2.Y - 4), uCol, 1.8f);
            }

            dl.AddText(p1 + new Vector2(3, 1), uCol, eval.ShortBadge);
        }
    }

    private void RenderCraftBatchBar(bool editMode)
    {
        int total = _visibleSafeMaps + _visiblePrepMaps + _visibleLowQpMaps + _visibleCautionMaps + _visibleRerollMaps + _visibleBrickedMaps;
        if (!editMode && total == 0) return;

        if (BeginDraggableHud("##DeathRecapCraftBatchBar", Settings.CraftBatchPosX, Settings.CraftBatchPosY, editMode, bgAlpha: 0.84f))
        {
            if (editMode && total == 0)
            {
                ImGui.TextColored(ColGray, Loc.T("MAPS (preview):", "КАРТЫ (превью):"));
                ImGui.SameLine();
                ImGui.TextColored(ColGreen, Loc.T("READY: 12", "ГОТОВО: 12"));
                ImGui.SameLine();
                ImGui.TextColored(ColGold, Loc.T("(JUICY: 4)", "(ЖИРНЫХ: 4)"));
                ImGui.SameLine();
                ImGui.TextColored(ColRed, Loc.T("| REROLL: 3", "| РЕРОЛЛ: 3"));
            }
            else
            {
                ImGui.TextColored(ColGray, Loc.T($"MAPS ({total}):", $"КАРТЫ ({total}):"));
                ImGui.SameLine();
                ImGui.TextColored(ColGreen, Loc.T($"READY: {_visibleSafeMaps}", $"ГОТОВО: {_visibleSafeMaps}"));
                if (_visibleJuicyMaps > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(ColGold, Loc.T($"(JUICY: {_visibleJuicyMaps})", $"(ЖИРНЫХ: {_visibleJuicyMaps})"));
                }
                if (_visiblePrepMaps > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(ColWhite, Loc.T($"| PREP: {_visiblePrepMaps}", $"| ПОДГОТ: {_visiblePrepMaps}"));
                }
                if (_visibleLowQpMaps > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(ColCyan, Loc.T($"| LOW Q/P: {_visibleLowQpMaps}", $"| МАЛО Q/P: {_visibleLowQpMaps}"));
                }
                if (_visibleCautionMaps > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(ColOrange, Loc.T($"| CAUTION: {_visibleCautionMaps}", $"| ОСТОРОЖНО: {_visibleCautionMaps}"));
                }
                if (_visibleRerollMaps > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(ColRed, Loc.T($"| REROLL: {_visibleRerollMaps}", $"| РЕРОЛЛ: {_visibleRerollMaps}"));
                }
                if (_visibleBrickedMaps > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(ColPurple, Loc.T($"| BRICKED: {_visibleBrickedMaps}", $"| СЛОМАНО: {_visibleBrickedMaps}"));
                }
            }
        }
        ImGui.End();
    }

    private void RenderCraftStopBanner(bool editMode)
    {
        if (BeginDraggableHud("##DeathRecapCraftStop", Settings.CraftStopPosX, Settings.CraftStopPosY, editMode, bgAlpha: 0.92f))
        {
            var txt = string.IsNullOrEmpty(_craftStopBannerText)
                ? Loc.T("STOP - JUICY SAFE MAP! (preview)", "СТОП — ЖИРНАЯ КАРТА ГОТОВА! (превью)")
                : _craftStopBannerText;
            ImGui.TextColored(ColGreen, ">>> " + Esc(txt) + " <<<");
        }
        ImGui.End();
    }

    private bool RenderHoveredMapVerdict()
    {
        try
        {
            var uiHover = GameController.IngameState?.UIHover;
            if (uiHover == null || !uiHover.IsVisible)
            {
                _lastHoverMapAddr = 0;
                return false;
            }

            var hoverIcon = uiHover.AsObject<HoverItemIcon>();
            var item = hoverIcon?.Item;
            if (item == null || !MapCrafter.IsMapEntity(item))
            {
                _lastHoverMapAddr = 0;
                return false;
            }

            var eval = MapCrafter.EvaluateMapItem(item, _mapProfile, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value);
            var nowSec = GameController.ElapsedMs / 1000.0;

            bool nowGood = eval.Verdict == MapCraftVerdict.Safe || eval.Verdict == MapCraftVerdict.Juicy;
            bool wasNotGood = _lastHoverMapVerdict != MapCraftVerdict.Safe && _lastHoverMapVerdict != MapCraftVerdict.Juicy;
            if (item.Address == _lastHoverMapAddr && wasNotGood && nowGood)
            {
                _craftStopBannerText = eval.Verdict == MapCraftVerdict.Juicy
                    ? Loc.T($"STOP - JUICY SAFE MAP! (Q:{eval.Quantity}% P:{eval.PackSize}%)", $"СТОП — ЖИРНАЯ БЕЗОПАСНАЯ КАРТА! (Q:{eval.Quantity}% P:{eval.PackSize}%)")
                    : Loc.T($"STOP - SAFE MAP! (Q:{eval.Quantity}% P:{eval.PackSize}%)", $"СТОП — КАРТА БЕЗОПАСНА! (Q:{eval.Quantity}% P:{eval.PackSize}%)");
                _craftStopBannerUntil = nowSec + 2.6;
                if (Settings.CraftStopSound.Value)
                {
                    _audio.Trigger(AudioAlertKind.CraftSafe, Settings.AudioAlertMode.Value, Settings.AudioVolume.Value, Settings.TtsSpeechRate.Value, nowSec, 1.5);
                }
            }
            _lastHoverMapAddr = item.Address;
            _lastHoverMapVerdict = eval.Verdict;

            var mouseX = GameController.IngameState.MousePosX;
            var mouseY = GameController.IngameState.MousePosY;

            var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                        ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
                        ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoInputs;
            ImGui.SetNextWindowPos(new Vector2(mouseX + 22, Math.Max(10, mouseY - 10)), ImGuiCond.Always);
            ImGui.SetNextWindowBgAlpha(0.92f);

            if (ImGui.Begin("##DeathRecapHoveredMap", flags))
            {
                var (title, col) = eval.Verdict switch
                {
                    MapCraftVerdict.Juicy => (Loc.T("JUICY & SAFE!", "ЖИРНАЯ И БЕЗОПАСНАЯ!"), ColGold),
                    MapCraftVerdict.Safe => (Loc.T("SAFE TO RUN", "БЕЗОПАСНО БЕЖАТЬ"), ColGreen),
                    MapCraftVerdict.NeedsPrep => (Loc.T("NEEDS PREP", "НУЖНА ПОДГОТОВКА"), ColWhite),
                    MapCraftVerdict.LowQuantOrPack => (Loc.T("SAFE, LOW Q/P", "БЕЗОПАСНА, МАЛО Q/P"), ColCyan),
                    MapCraftVerdict.Caution => (Loc.T("CAUTION", "ОСТОРОЖНО"), ColOrange),
                    MapCraftVerdict.BrickedCorrupted => (Loc.T("BRICKED (CORRUPTED)", "СЛОМАНА (ОСКВЕРН.)"), ColPurple),
                    _ => (Loc.T("DANGER - REROLL!", "ОПАСНО — РЕРОЛЛ!"), ColRed)
                };

                var t17Tag = eval.IsT17Map ? "[T17] " : "";
                ImGui.TextColored(col, $"[{title}] {t17Tag}{eval.MapName}");
                ImGui.TextColored(ColYellow, Loc.T($"NEXT ORB: {eval.NextOrbHint}", $"СЛЕД. СФЕРА: {eval.NextOrbHint}"));

                if (eval.Quantity > 0 || eval.PackSize > 0 || eval.Quality > 0)
                    ImGui.TextColored(ColGray, Esc(Loc.T(
                        $"Quant: +{eval.Quantity}% | Pack: +{eval.PackSize}% | Qual: {eval.Quality}% | Risk: {eval.HighRiskModCount}/{_mapProfile.MaxHighRiskCombo}",
                        $"Quant: +{eval.Quantity}% | Pack: +{eval.PackSize}% | Кач-во: {eval.Quality}% | Риск: {eval.HighRiskModCount}/{_mapProfile.MaxHighRiskCombo}")));

                if (eval.MoreScarabs > 0 || eval.MoreCurrency > 0 || eval.MoreMaps > 0)
                {
                    var moreParts = new List<string>();
                    if (eval.MoreScarabs > 0) moreParts.Add(Loc.T($"Scarabs +{eval.MoreScarabs}%", $"Скарабеи +{eval.MoreScarabs}%"));
                    if (eval.MoreCurrency > 0) moreParts.Add(Loc.T($"Currency +{eval.MoreCurrency}%", $"Валюта +{eval.MoreCurrency}%"));
                    if (eval.MoreMaps > 0) moreParts.Add(Loc.T($"Maps +{eval.MoreMaps}%", $"Карты +{eval.MoreMaps}%"));
                    ImGui.TextColored(ColGold, Esc("T17 Juice: " + string.Join(" | ", moreParts)));
                }

                // Optional inline poe.ninja map value
                if (Settings.EnableNinjaPriceModule.Value && Settings.ShowPriceOnHover.Value)
                {
                    var pr = _ninja.GetItemPrice(GameController, item, nowSec);
                    if (pr.Found)
                        ImGui.TextColored(ColCyan, Loc.T($"poe.ninja: ~{pr.TotalChaos:F1}c ({pr.TotalDivines:F2} div)", $"poe.ninja: ~{pr.TotalChaos:F1}c ({pr.TotalDivines:F2} див)"));
                }

                foreach (var b in eval.BannedReasons)
                    ImGui.TextColored(ColRed, Esc(" X " + b));
                foreach (var w in eval.WarningReasons)
                    ImGui.TextColored(ColOrange, Esc(" ! " + w));
            }
            ImGui.End();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void RenderMapCrafterTab()
    {
        ImGui.TextColored(ColCyan, Loc.T($"Map Safety Profile: {_activeCharName}", $"Профиль безопасности карт: {_activeCharName}"));
        if (_visibleSafeMaps + _visibleRerollMaps + _visibleCautionMaps > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(ColGreen, Loc.T($"  | Visible: {_visibleSafeMaps} SAFE", $"  | Видно: {_visibleSafeMaps} ГОТОВО"));
            ImGui.SameLine();
            ImGui.TextColored(ColOrange, Loc.T($"{_visibleCautionMaps} CAUTION", $"{_visibleCautionMaps} ОСТОРОЖНО"));
            ImGui.SameLine();
            ImGui.TextColored(ColRed, Loc.T($"{_visibleRerollMaps} REROLL", $"{_visibleRerollMaps} РЕРОЛЛ"));
        }

        // Auto-Detect My Build buttons
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.52f, 0.28f, 1f));
        if (ImGui.Button(Loc.T("Auto-Detect Build (Farm)", "Определить билд (Фарм)")))
        {
            _lastBuildScan = BuildAnalyzer.AnalyzeAndConfigure(GameController, _mapProfile, strictXpMode: false);
            MapCrafter.ApplyDefaultT17Bans(_mapProfile);
            SaveCharacterMapProfile();
            ShowToast(Loc.T($"Configured {_mapProfile.BannedRuleIds.Count} T16 + {_mapProfile.BannedT17RuleIds.Count} T17 mods!", $"Настроено {_mapProfile.BannedRuleIds.Count} T16 + {_mapProfile.BannedT17RuleIds.Count} T17 модов!"));
        }
        ImGui.PopStyleColor();
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.18f, 0.40f, 0.68f, 1f));
        if (ImGui.Button(Loc.T("Auto-Detect (Strict XP)", "Определить (Строгий XP)")))
        {
            _lastBuildScan = BuildAnalyzer.AnalyzeAndConfigure(GameController, _mapProfile, strictXpMode: true);
            MapCrafter.ApplyDefaultT17Bans(_mapProfile);
            SaveCharacterMapProfile();
            ShowToast(Loc.T($"Strict XP configured!", $"Строгий XP настроен!"));
        }
        ImGui.PopStyleColor();
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Sync from Deaths", "Подтянуть из смертей")))
        {
            int added = MapCrafter.SyncBannedFromDeaths(_mapProfile, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value);
            SaveCharacterMapProfile();
            ShowToast(Loc.T($"Added {added} mods from deaths!", $"Добавлено {added} модов из смертей!"));
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("Clear Current Pool", "Очистить текущий список")))
        {
            if (_crafterT17Tab) _mapProfile.BannedT17RuleIds.Clear();
            else _mapProfile.BannedRuleIds.Clear();
            SaveCharacterMapProfile();
            ShowToast(Loc.T("Cleared.", "Очищено."));
        }

        if (_lastBuildScan != null && !string.IsNullOrEmpty(_lastBuildScan.SummaryLine))
        {
            ImGui.TextColored(ColYellow, Loc.T("Scan: ", "Скан: ") + Esc(_lastBuildScan.SummaryLine));
            if (ImGui.CollapsingHeader(Loc.T($"Why {_lastBuildScan.BannedExplanations.Count} mods were banned", $"Почему забанены эти {_lastBuildScan.BannedExplanations.Count} модов")))
            {
                foreach (var ex in _lastBuildScan.BannedExplanations)
                    ImGui.TextColored(ColOrange, Esc(" - " + ex));
                foreach (var sf in _lastBuildScan.SafeNotes)
                    ImGui.TextColored(ColGreen, Esc(" + " + sf));
            }
        }

        // ==================== JUICE CALCULATOR & FARM STRATEGY ====================
        ImGui.Separator();
        ImGui.TextColored(ColGold, Loc.T("JUICE STRATEGY & REROLL CALCULATOR:", "СТРАТЕГИЯ ФАРМА И КАЛЬКУЛЯТОР РЕРОЛЛА:"));

        ImGui.SetNextItemWidth(250);
        if (ImGui.BeginCombo(Loc.T("Farm Strategy##strat", "Стратегия фарма##strat"), MapCrafter.GetStrategyLabel(_mapProfile.FarmStrategy)))
        {
            foreach (JuiceStrategy st in Enum.GetValues(typeof(JuiceStrategy)))
            {
                bool sel = _mapProfile.FarmStrategy == st;
                if (ImGui.Selectable(MapCrafter.GetStrategyLabel(st), sel))
                {
                    MapCrafter.ApplyJuiceStrategyPreset(_mapProfile, st);
                    if (st == JuiceStrategy.T17MoreScarabs || st == JuiceStrategy.T17MoreCurrency || st == JuiceStrategy.T17MoreMaps)
                        _crafterT17Tab = true;
                    SaveCharacterMapProfile();
                }
            }
            ImGui.EndCombo();
        }

        // Live statistical reroll cost estimate (+ poe.ninja Chaos/Divine conversion!)
        var est = MapCrafter.EstimateRerollCost(_mapProfile, _crafterT17Tab, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value);
        double divPrice = _ninja.DivineOrbChaos > 1 ? _ninja.DivineOrbChaos : 150.0;
        double alchScourChaos = _ninja.GetCurrencyChaosPrice("Orb of Alchemy", 0.25) + _ninja.GetCurrencyChaosPrice("Orb of Scouring", 0.35);

        ImGui.SameLine();
        ImGui.TextColored(est.CleanChancePct >= 25 ? ColGreen : (est.CleanChancePct >= 10 ? ColOrange : ColRed), Esc(Loc.T(
            $"  Clean: {est.CleanChancePct:F0}% (~{est.AvgChaosClean:F1}c) | Juicy: {est.JuicyChancePct:F1}% (~{est.AvgChaosJuicy:F1}c / {est.AvgChaosJuicy / divPrice:F2} div)",
            $"  Чистая: {est.CleanChancePct:F0}% (~{est.AvgChaosClean:F1}c) | Жирная: {est.JuicyChancePct:F1}% (~{est.AvgChaosJuicy:F1}c / {est.AvgChaosJuicy / divPrice:F2} див)")));

        if (!_crafterT17Tab && alchScourChaos < 0.95)
        {
            ImGui.TextColored(ColGray, Esc(Loc.T(
                $"Tip: Scour+Alch costs ~{alchScourChaos:F2}c vs 1c Chaos Orb (saves ~{(1.0 - alchScourChaos) * est.AvgChaosClean:F1}c per map).",
                $"Совет: Очищение+Алхимия стоят ~{alchScourChaos:F2}c против 1c Хаоса (экономия ~{(1.0 - alchScourChaos) * est.AvgChaosClean:F1}c на карте).")));
        }

        // Sliders depending on strategy / tier
        int maxCombo = _mapProfile.MaxHighRiskCombo;
        ImGui.SetNextItemWidth(115);
        if (ImGui.SliderInt(Loc.T("Max Combo", "Макс. комбо"), ref maxCombo, 0, 5))
        {
            _mapProfile.MaxHighRiskCombo = maxCombo;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        int minQ = _mapProfile.MinItemQuantity;
        ImGui.SetNextItemWidth(115);
        if (ImGui.SliderInt(Loc.T("Min Quant%", "Мин Quant%"), ref minQ, 0, 120))
        {
            _mapProfile.MinItemQuantity = minQ;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        int minP = _mapProfile.MinPackSize;
        ImGui.SetNextItemWidth(115);
        if (ImGui.SliderInt(Loc.T("Min Pack%", "Мин Pack%"), ref minP, 0, 50))
        {
            _mapProfile.MinPackSize = minP;
            SaveCharacterMapProfile();
        }

        if (!_crafterT17Tab)
        {
            int jQ = _mapProfile.JuicyMinQuantity;
            ImGui.SetNextItemWidth(115);
            if (ImGui.SliderInt(Loc.T("BIG Quant%", "BIG Quant%"), ref jQ, 0, 150))
            {
                _mapProfile.JuicyMinQuantity = jQ;
                SaveCharacterMapProfile();
            }
            ImGui.SameLine();
            int jP = _mapProfile.JuicyMinPackSize;
            ImGui.SetNextItemWidth(115);
            if (ImGui.SliderInt(Loc.T("BIG Pack%", "BIG Pack%"), ref jP, 0, 60))
            {
                _mapProfile.JuicyMinPackSize = jP;
                SaveCharacterMapProfile();
            }
        }
        else
        {
            int jScr = _mapProfile.JuicyMinMoreScarabs;
            ImGui.SetNextItemWidth(115);
            if (ImGui.SliderInt(Loc.T("T17 Scarabs%", "T17 Скараб%"), ref jScr, 0, 250))
            {
                _mapProfile.JuicyMinMoreScarabs = jScr;
                SaveCharacterMapProfile();
            }
            ImGui.SameLine();
            int jCur = _mapProfile.JuicyMinMoreCurrency;
            ImGui.SetNextItemWidth(115);
            if (ImGui.SliderInt(Loc.T("T17 Currency%", "T17 Валюта%"), ref jCur, 0, 250))
            {
                _mapProfile.JuicyMinMoreCurrency = jCur;
                SaveCharacterMapProfile();
            }
            ImGui.SameLine();
            int jMap = _mapProfile.JuicyMinMoreMaps;
            ImGui.SetNextItemWidth(115);
            if (ImGui.SliderInt(Loc.T("T17 Maps%", "T17 Карты%"), ref jMap, 0, 250))
            {
                _mapProfile.JuicyMinMoreMaps = jMap;
                SaveCharacterMapProfile();
            }
        }

        bool autoBan = _mapProfile.AutoBanFromDeaths;
        if (ImGui.Checkbox(Loc.T($"Auto-ban ({Settings.MapRiskMinDeaths.Value}+ deaths)", $"Авто-бан ({Settings.MapRiskMinDeaths.Value}+ смертей)"), ref autoBan))
        {
            _mapProfile.AutoBanFromDeaths = autoBan;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        int minDeathRate = _mapProfile.AutoBanMinDeathRatePct;
        ImGui.SetNextItemWidth(105);
        if (ImGui.SliderInt(Loc.T("Min Death%", "Смертн.%"), ref minDeathRate, 0, 100))
        {
            _mapProfile.AutoBanMinDeathRatePct = minDeathRate;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        bool reqQual = _mapProfile.Require20Quality;
        if (ImGui.Checkbox(Loc.T("Chisel 20%", "Резцы 20%"), ref reqQual))
        {
            _mapProfile.Require20Quality = reqQual;
            SaveCharacterMapProfile();
        }
        ImGui.SameLine();
        bool vaalHint = _mapProfile.SuggestVaalOnSafe;
        if (ImGui.Checkbox(Loc.T("Vaal hint", "Ваал"), ref vaalHint))
        {
            _mapProfile.SuggestVaalOnSafe = vaalHint;
            SaveCharacterMapProfile();
        }

        // ==================== T1-T16 vs T17 vs HARVEST (SACRED FLORA) SWITCHER ====================
        ImGui.Separator();
        ImGui.PushStyleColor(ImGuiCol.Button, (!_crafterT17Tab && !_crafterFloraTab) ? new Vector4(0.18f, 0.45f, 0.72f, 1f) : new Vector4(0.20f, 0.22f, 0.26f, 1f));
        if (ImGui.Button(Loc.T($"T1–T16 Mods ({MapCrafter.StandardRules.Length})", $"Моды T1–T16 ({MapCrafter.StandardRules.Length})")))
        {
            _crafterT17Tab = false;
            _crafterFloraTab = false;
        }
        ImGui.PopStyleColor();
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, (_crafterT17Tab && !_crafterFloraTab) ? new Vector4(0.58f, 0.22f, 0.68f, 1f) : new Vector4(0.20f, 0.22f, 0.26f, 1f));
        if (ImGui.Button(Loc.T($"T17 Nightmare Mods ({MapCrafter.T17Rules.Length})", $"Моды T17 ({MapCrafter.T17Rules.Length})")))
        {
            _crafterT17Tab = true;
            _crafterFloraTab = false;
        }
        ImGui.PopStyleColor();
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, _crafterFloraTab ? new Vector4(0.75f, 0.52f, 0.12f, 1f) : new Vector4(0.20f, 0.22f, 0.26f, 1f));
        if (ImGui.Button(Loc.T($"Harvest Bushes ({SacredFloraHelper.Rules.Length})", $"Роща / Кусты ({SacredFloraHelper.Rules.Length})")))
        {
            _crafterFloraTab = true;
        }
        ImGui.PopStyleColor();

        if (_crafterFloraTab)
        {
            _mapProfile.SacredFloraJackpotIds ??= SacredFloraHelper.GetDefaultJackpotIds();
            ImGui.SameLine();
            if (ImGui.Button(Loc.T("Reset Harvest Defaults", "Сброс Рощи по умолч.")))
            {
                _mapProfile.SacredFloraJackpotIds = SacredFloraHelper.GetDefaultJackpotIds();
                _mapProfile.SacredFloraRequireT3Combo = true;
                _mapProfile.SacredFloraProfileVersion = SacredFloraHelper.CurrentProfileVersion;
                SaveCharacterMapProfile();
                ShowToast(Loc.T("Harvest combo table reset to 3.30 defaults!", "Таблица комбо Рощи 3.30 сброшена по умолчанию!"));
            }

            bool floraOn = Settings.ShowSacredFloraScanner.Value;
            if (ImGui.Checkbox(Loc.T("Highlight Harvest bushes on map", "Подсвечивать кусты Рощи на карте"), ref floraOn))
                Settings.ShowSacredFloraScanner.Value = floraOn;
            ImGui.SameLine();
            bool floraSnd = Settings.SacredFloraJackpotSound.Value;
            if (ImGui.Checkbox(Loc.T("STOP-SAFE chime on Jackpot", "Звук колокольчика при комбо"), ref floraSnd))
                Settings.SacredFloraJackpotSound.Value = floraSnd;

            bool reqCombo = _mapProfile.SacredFloraRequireT3Combo;
            if (ImGui.Checkbox(Loc.T("GOLD only on Rare T3 + Synergy Combo (#1..#6, recommended)", "ЗОЛОТО только при комбо Редкие T3 + парный мод (#1–#6, рекоменд.)"), ref reqCombo))
            {
                _mapProfile.SacredFloraRequireT3Combo = reqCombo;
                SaveCharacterMapProfile();
            }

            ImGui.TextColored(ColGold, reqCombo
                ? Loc.T(
                    "GOLD [STOP! #1..#6] triggers ONLY when 'Additional Rare Tier 3 Fauna' rolls TOGETHER with any checked partner below:",
                    "ЗОЛОТО [СТОП! #1..#6] срабатывает ТОЛЬКО когда «Доп. редкие T3» выпали ВМЕСТЕ с любым отмеченным модом ниже (от лучшего к худшему):")
                : Loc.T(
                    "Single-mod mode: any checked mod highlights as GOLD [STOP! JACKPOT]:",
                    "Режим одиночных модов: любой отмеченный мод подсветится ЗОЛОТОМ [СТОП! ДОРОГОЙ]:"));
            ImGui.Separator();

            ImGui.BeginChild("##SacredFloraRulesScroll", new Vector2(0, 0));
            ImGui.Columns(2, "##FloraCols", false);
            foreach (var rule in SacredFloraHelper.Rules)
            {
                if (reqCombo && rule.Id == SacredFloraHelper.ExtraT3Id)
                {
                    ImGui.TextColored(ColCyan, Esc(rule.DisplayName));
                    ImGui.NextColumn();
                    continue;
                }
                bool isTarget = _mapProfile.SacredFloraJackpotIds.Contains(rule.Id);
                ImGui.PushStyleColor(ImGuiCol.Text, isTarget ? ColGold : ColGray);
                if (ImGui.Checkbox($"{rule.DisplayName}##flora_{rule.Id}", ref isTarget))
                {
                    if (isTarget) _mapProfile.SacredFloraJackpotIds.Add(rule.Id);
                    else _mapProfile.SacredFloraJackpotIds.Remove(rule.Id);
                    SaveCharacterMapProfile();
                }
                ImGui.PopStyleColor();
                ImGui.NextColumn();
            }
            ImGui.Columns(1);
            ImGui.EndChild();
            return;
        }

        var craftRegex = MapCrafter.BuildCraftRegex(_mapProfile, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value, t17Mode: _crafterT17Tab);
        ImGui.SameLine();
        if (ImGui.Button(Loc.T($"Copy {(_crafterT17Tab ? "T17" : "T16")} Regex ({craftRegex.Length}/250)", $"Копировать {(_crafterT17Tab ? "T17" : "T16")} Regex ({craftRegex.Length}/250)")))
        {
            CopyToClipboardSafe(craftRegex);
            ShowToast(Loc.T("Craft Regex copied!", "Regex скопирован в буфер!"));
        }

        if (!string.IsNullOrEmpty(craftRegex))
            ImGui.TextWrapped(craftRegex);
        else
            ImGui.TextColored(ColGray, Loc.T("Select banned mods below to build stash search regex.", "Отметь опасные моды ниже, чтобы собрать regex для тайника."));

        ImGui.Separator();

        var displayRules = _crafterT17Tab ? MapCrafter.T17Rules : MapCrafter.StandardRules;
        ImGui.BeginChild("##MapRulesScroll", new Vector2(0, 0));
        ImGui.Columns(2, "##MapRulesCols", false);
        for (int i = 0; i < displayRules.Length; i++)
        {
            var rule = displayRules[i];
            bool banned = MapCrafter.IsRuleBanned(_mapProfile, rule);
            var mortality = MapCrafter.EvaluateRuleMortality(rule, _mapProfile, _mapModDeathCounts, Settings.MapRiskMinDeaths.Value);
            var statTag = MapCrafter.FormatMortalityTag(mortality);
            var autoTag = (!banned && mortality.IsAutoBanned) ? Loc.T(" [AUTO]", " [АВТО]") : "";
            var label = $"{rule.DisplayName}{statTag}{autoTag}##{rule.Id}";

            ImGui.PushStyleColor(ImGuiCol.Text, (banned || mortality.IsAutoBanned) ? ColRed : RiskColor(rule.Risk));
            if (ImGui.Checkbox(label, ref banned))
            {
                MapCrafter.SetRuleBanned(_mapProfile, rule, banned);
                SaveCharacterMapProfile();
            }
            ImGui.PopStyleColor();
            ImGui.NextColumn();
        }
        ImGui.Columns(1);
        ImGui.EndChild();
    }
}
