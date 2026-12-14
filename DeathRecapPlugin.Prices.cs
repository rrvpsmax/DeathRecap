using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ExileCore.PoEMemory.Elements;
using ExileCore.PoEMemory.Elements.InventoryElements;
using ExileCore.PoEMemory.MemoryObjects;
using ExileCore.Shared.Enums;
using ImGuiNET;

namespace DeathRecap;

public partial class DeathRecapPlugin
{
    private void RenderInventoryAndStashPrices(bool editMode, bool hoveredIsMap)
    {
        var nowSec = GameController.ElapsedMs / 1000.0;
        bool invOpen = false;

        try
        {
            var ui = GameController.IngameState?.IngameUi;
            if (ui != null && _ninja.IndexedItemCount > 0)
            {
                var dl = ImGui.GetBackgroundDrawList();

                // 1. Player Inventory prices + total sum
                var invPanel = ui.InventoryPanel;
                if (invPanel != null && invPanel.IsVisible)
                {
                    invOpen = true;
                    var playerInv = invPanel[InventoryIndex.PlayerInventory];
                    if (Settings.ShowPricesInInventory.Value || Settings.ShowInventoryTotalBar.Value)
                    {
                        DrawPricesForInventory(playerInv, dl, nowSec, drawLabels: Settings.ShowPricesInInventory.Value, collectSummary: true);
                    }
                }

                // 2. Optional Stash tab prices
                if (Settings.ShowPricesInStash.Value)
                {
                    var stash = ui.StashElement;
                    if (stash != null && stash.IsVisible)
                    {
                        var vis = stash.VisibleStash;
                        if (vis != null && vis.IsVisible)
                        {
                            DrawPricesForInventory(vis, dl, nowSec, drawLabels: true, collectSummary: false);
                            if (vis.SubInventories != null)
                            {
                                foreach (var sub in vis.SubInventories)
                                {
                                    if (sub != null && sub.IsVisible)
                                        DrawPricesForInventory(sub, dl, nowSec, drawLabels: true, collectSummary: false);
                                }
                            }
                        }
                    }
                }

                // 3. Hover item price tooltip (skipped if Map Crafter already drew map tooltip with price inside)
                if (Settings.ShowPriceOnHover.Value && !hoveredIsMap)
                {
                    RenderHoveredItemPriceTooltip(nowSec);
                }
            }
        }
        catch { /* safe ignore */ }

        // 4. Draggable Inventory Total Bar
        if ((Settings.ShowInventoryTotalBar.Value && invOpen && _ninja.IndexedItemCount > 0) || editMode)
        {
            RenderInventoryTotalPriceBar(editMode);
        }
    }

    private void DrawPricesForInventory(Inventory inv, ImDrawListPtr dl, double nowSec, bool drawLabels, bool collectSummary)
    {
        if (collectSummary)
        {
            _lastInvTotalChaos = 0;
            _lastInvPricedCount = 0;
            _lastInvTopItems.Clear();
        }

        if (inv == null) return;
        IList<NormalInventoryItem> items;
        try { items = inv.VisibleInventoryItems; } catch { return; }
        if (items == null || items.Count == 0) return;

        int minDisp = Settings.MinDisplayChaosValue.Value;
        int highVal = Settings.HighValueChaosThreshold.Value;
        double divPrice = _ninja.DivineOrbChaos > 1 ? _ninja.DivineOrbChaos : 150.0;
        uint uBg = ImGui.ColorConvertFloat4ToU32(new Vector4(0.05f, 0.05f, 0.08f, 0.84f));

        foreach (var slot in items)
        {
            if (slot == null || slot.Item == null || !slot.Item.IsValid) continue;

            var pr = _ninja.GetItemPrice(GameController, slot.Item, nowSec);
            if (!pr.Found || pr.TotalChaos <= 0) continue;

            if (collectSummary)
            {
                _lastInvTotalChaos += pr.TotalChaos;
                _lastInvPricedCount++;
                if (pr.TotalChaos >= Math.Max(1, minDisp))
                    _lastInvTopItems.Add((pr.MatchedName, pr.StackSize, pr.TotalChaos));
            }

            if (!drawLabels || pr.TotalChaos < minDisp) continue;

            var rect = slot.GetClientRect();
            if (rect.Width < 12 || rect.Height < 12) continue;

            Vector4 col = pr.TotalChaos >= divPrice * 0.95 ? ColPurple
                        : pr.TotalChaos >= highVal ? ColGold
                        : pr.TotalChaos >= 5 ? ColWhite
                        : ColGray;
            uint uCol = ImGui.ColorConvertFloat4ToU32(col);

            // Subtle border highlight on high-value items (non-maps so we don't clash with Map Crafter borders)
            if (pr.TotalChaos >= highVal && !MapCrafter.IsMapEntity(slot.Item))
            {
                var p1 = new Vector2(rect.Left + 2, rect.Top + 2);
                var p2 = new Vector2(rect.Right - 2, rect.Bottom - 2);
                dl.AddRect(p1, p2, uCol, 2f);
            }

            var tag = _ninja.FormatCompactPrice(pr.TotalChaos);
            var ts = ImGui.CalcTextSize(tag);
            // Bottom-right corner of the item slot (top-left is used by Map Crafter badges & stack count)
            var tp = new Vector2(Math.Max(rect.Left + 2, rect.Right - ts.X - 3), Math.Max(rect.Top + 2, rect.Bottom - ts.Y - 2));
            dl.AddRectFilled(tp - new Vector2(2, 1), tp + ts + new Vector2(2, 1), uBg, 2f);
            dl.AddText(tp, uCol, tag);
        }
    }

    private void RenderHoveredItemPriceTooltip(double nowSec)
    {
        var uiHover = GameController.IngameState?.UIHover;
        if (uiHover == null || !uiHover.IsVisible) return;

        var hoverIcon = uiHover.AsObject<HoverItemIcon>();
        var item = hoverIcon?.Item;
        if (item == null || !item.IsValid) return;

        var pr = _ninja.GetItemPrice(GameController, item, nowSec);
        if (!pr.Found) return;

        var mouseX = GameController.IngameState.MousePosX;
        var mouseY = GameController.IngameState.MousePosY;
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
                    ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoInputs;
        ImGui.SetNextWindowPos(new Vector2(mouseX + 20, Math.Max(10, mouseY + 24)), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.92f);

        if (ImGui.Begin("##DeathRecapHoverPrice", flags))
        {
            double divPrice = _ninja.DivineOrbChaos > 1 ? _ninja.DivineOrbChaos : 150.0;
            var col = pr.TotalChaos >= divPrice * 0.95 ? ColPurple : (pr.TotalChaos >= Settings.HighValueChaosThreshold.Value ? ColGold : ColCyan);
            ImGui.TextColored(col, $"{pr.MatchedName} ({pr.Category})");
            if (pr.StackSize > 1)
            {
                ImGui.TextColored(ColWhite, Loc.T(
                    $"Stack x{pr.StackSize}: {pr.TotalChaos:F1}c ({pr.TotalDivines:F2} div)  |  1x = {pr.UnitChaos:F2}c",
                    $"Стак x{pr.StackSize}: {pr.TotalChaos:F1}c ({pr.TotalDivines:F2} див)  |  1 шт = {pr.UnitChaos:F2}c"));
            }
            else
            {
                ImGui.TextColored(ColWhite, Loc.T(
                    $"Price: {pr.UnitChaos:F1}c ({pr.TotalDivines:F2} div)",
                    $"Цена: {pr.UnitChaos:F1}c ({pr.TotalDivines:F2} див)"));
            }
        }
        ImGui.End();
    }

    private void RenderInventoryTotalPriceBar(bool editMode)
    {
        if (BeginDraggableHud("##DeathRecapInvPriceBar", Settings.InvPriceBarPosX, Settings.InvPriceBarPosY, editMode, bgAlpha: 0.86f))
        {
            double divPrice = _ninja.DivineOrbChaos > 1 ? _ninja.DivineOrbChaos : 150.0;
            if (editMode && _lastInvPricedCount == 0)
            {
                ImGui.TextColored(ColGold, Loc.T("INVENTORY VALUE: 340c (2.1 div) [drag]", "ИНВЕНТАРЬ: 340c (2.1 див) [перетащи]"));
            }
            else
            {
                double totalDiv = _lastInvTotalChaos / divPrice;
                ImGui.TextColored(ColCyan, Loc.T("INV:", "ИНВ:"));
                ImGui.SameLine();
                ImGui.TextColored(_lastInvTotalChaos >= divPrice ? ColGold : ColGreen,
                    Loc.T($"{_lastInvTotalChaos:F0}c ({totalDiv:F2} div)", $"{_lastInvTotalChaos:F0}c ({totalDiv:F2} див)"));
                ImGui.SameLine();
                ImGui.TextColored(ColGray, Loc.T($"| 1d={divPrice:F0}c", $"| 1д={divPrice:F0}c"));
            }
        }
        ImGui.End();
    }

    private void RenderNinjaPricesTab()
    {
        double divPrice = _ninja.DivineOrbChaos > 1 ? _ninja.DivineOrbChaos : 150.0;
        var updatedAgo = _ninja.LastUpdatedUtc > DateTime.MinValue
            ? $"{(int)(DateTime.UtcNow - _ninja.LastUpdatedUtc).TotalMinutes} {Loc.T("min ago", "мин назад")}"
            : Loc.T("never", "ещё не обновлялось");

        ImGui.TextColored(ColGold, Loc.T(
            $"poe.ninja ({_ninja.ActiveLeague}) | 1 Divine = {divPrice:F0}c | Items: {_ninja.IndexedItemCount} | Updated: {updatedAgo}",
            $"poe.ninja ({_ninja.ActiveLeague}) | 1 Divine = {divPrice:F0}c | Позиций: {_ninja.IndexedItemCount} | Обновлено: {updatedAgo}"));

        ImGui.TextColored(_ninja.IsUpdating ? ColYellow : ColGray, Loc.T("Status: ", "Статус: ") + Esc(_ninja.LastStatus));

        // Controls: Refresh now, League selector, Refresh interval slider
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.50f, 0.30f, 1f));
        if (ImGui.Button(_ninja.IsUpdating ? Loc.T("Updating...", "Обновляю...") : Loc.T("Update Prices Now", "Обновить цены сейчас")) && !_ninja.IsUpdating)
        {
            _ninja.ForceRefresh(GameController, Settings);
            ShowToast(Loc.T("Refreshing poe.ninja prices...", "Обновляю цены с poe.ninja..."));
        }
        ImGui.PopStyleColor();

        ImGui.SameLine();
        ImGui.SetNextItemWidth(160);
        if (ImGui.BeginCombo(Loc.T("League##nl", "Лига##nl"), Settings.NinjaLeague.Value))
        {
            foreach (var lg in _ninja.AvailableLeagues)
            {
                bool sel = string.Equals(Settings.NinjaLeague.Value, lg, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(lg, sel))
                {
                    Settings.NinjaLeague.Value = lg;
                    _ninja.ForceRefresh(GameController, Settings);
                }
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        int refMin = Settings.NinjaRefreshMinutes.Value;
        ImGui.SetNextItemWidth(115);
        if (ImGui.SliderInt(Loc.T("Refresh (min)", "Обновл. (мин)"), ref refMin, 2, 120))
            Settings.NinjaRefreshMinutes.Value = refMin;

        // Display toggles
        bool showInv = Settings.ShowPricesInInventory.Value;
        if (ImGui.Checkbox(Loc.T("Inventory Slots", "В инвентаре"), ref showInv)) Settings.ShowPricesInInventory.Value = showInv;
        ImGui.SameLine();
        bool showStash = Settings.ShowPricesInStash.Value;
        if (ImGui.Checkbox(Loc.T("Stash Slots", "В тайнике"), ref showStash)) Settings.ShowPricesInStash.Value = showStash;
        ImGui.SameLine();
        bool showHover = Settings.ShowPriceOnHover.Value;
        if (ImGui.Checkbox(Loc.T("Hover Tooltip", "При наведении"), ref showHover)) Settings.ShowPriceOnHover.Value = showHover;
        ImGui.SameLine();
        bool showTotal = Settings.ShowInventoryTotalBar.Value;
        if (ImGui.Checkbox(Loc.T("Inv Total Bar", "Итого инвентаря"), ref showTotal)) Settings.ShowInventoryTotalBar.Value = showTotal;

        int minDisp = Settings.MinDisplayChaosValue.Value;
        ImGui.SetNextItemWidth(120);
        if (ImGui.SliderInt(Loc.T("Min Chaos##md", "Мин. Хаос##md"), ref minDisp, 0, 50))
            Settings.MinDisplayChaosValue.Value = minDisp;
        ImGui.SameLine();
        int hiVal = Settings.HighValueChaosThreshold.Value;
        ImGui.SetNextItemWidth(130);
        if (ImGui.SliderInt(Loc.T("Gold Highlight (c)##hv", "Золотая рамка (c)##hv"), ref hiVal, 5, 300))
            Settings.HighValueChaosThreshold.Value = hiVal;

        ImGui.Separator();

        // Top items currently in inventory
        if (_lastInvTopItems.Count > 0)
        {
            ImGui.TextColored(ColGreen, Loc.T(
                $"CURRENT INVENTORY TOTAL: {_lastInvTotalChaos:F0}c ({_lastInvTotalChaos / divPrice:F2} div) — Top items:",
                $"СЕЙЧАС В ИНВЕНТАРЕ: {_lastInvTotalChaos:F0}c ({_lastInvTotalChaos / divPrice:F2} див) — Топ предметов:"));
            foreach (var it in _lastInvTopItems.OrderByDescending(x => x.TotalChaos).Take(6))
            {
                var c = it.TotalChaos >= divPrice ? ColPurple : (it.TotalChaos >= hiVal ? ColGold : ColWhite);
                ImGui.TextColored(c, $" • {it.Name} x{it.Stack}: {it.TotalChaos:F1}c ({it.TotalChaos / divPrice:F2} div)");
            }
            ImGui.Separator();
        }

        // Price Search box
        ImGui.SetNextItemWidth(280);
        ImGui.InputTextWithHint("##NinjaSearch", Loc.T("Search poe.ninja item (e.g. Divine, Scarab, Mageblood)...", "Поиск цены (например: Divine, Scarab, Mageblood)..."), ref _ninjaSearchQuery, 80);

        var matches = _ninja.SearchItems(_ninjaSearchQuery, 40);
        ImGui.BeginChild("##NinjaSearchScroll", new Vector2(0, 0));
        foreach (var m in matches)
        {
            var col = m.ChaosValue >= divPrice ? ColPurple : (m.ChaosValue >= hiVal ? ColGold : ColWhite);
            var extra = m.Links >= 5 ? $" [{m.Links}L]" : (m.MapTier > 0 ? $" [T{m.MapTier}]" : (m.GemLevel > 0 ? $" [L{m.GemLevel}/Q{m.GemQuality}{(m.Corrupted ? "/C" : "")}]" : ""));
            ImGui.TextColored(col, $" {m.ChaosValue,8:F1}c ({m.ChaosValue / divPrice,5:F2}d)  |  [{m.Category}] {m.Name}{extra}");
        }
        ImGui.EndChild();
    }
}
