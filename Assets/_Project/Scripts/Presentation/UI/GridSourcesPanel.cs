using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Energy;
using KardashevAscent.Simulation.Game;
using UnityEngine;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// "Sources and loads" of the Power window: every energy source (per tile where it stands) and every named load, grouped, each group with its subtotal and sorted by W,
    /// largest first. Reads PlanetSimulation.EnergySources and GridEntries (the interface does not carry them yet); on any other simulation it shows nothing.
    /// Refreshed at most once a second. Elements are created on demand, never in field initializers.
    /// </summary>
    public sealed class GridSourcesPanel
    {
        const int MaxRows = 12;
        const float RefreshSeconds = 1f;

        sealed class Item
        {
            public string Key, Text, Group;
            public bool Header, Warn, More;
            public int Tile = -1;
        }

        public VisualElement Root { get; private set; }

        readonly List<Item> items = new List<Item>();
        readonly List<Label> labels = new List<Label>();
        readonly HashSet<string> expanded = new HashSet<string>();
        string shape = "";
        float nextAt = -1f;
        KardashevAscent.Presentation.Planet.TilePicker picker;

        /// <summary>Create the container (call from BuildBody, not from a field initializer).</summary>
        public VisualElement Build()
        {
            Root = new VisualElement();
            return Root;
        }

        public void Refresh(IPlanetSimulation sim)
        {
            if (Root == null) return;
            float now = Time.unscaledTime;
            if (now < nextAt && nextAt - now < 10f) return;
            nextAt = now + RefreshSeconds;
            Collect(sim as PlanetSimulation);
            string newShape = ShapeOf();
            if (newShape != shape) { shape = newShape; Rebuild(); }
            for (int i = 0; i < items.Count && i < labels.Count; i++)
            {
                if (labels[i] == null) continue;
                labels[i].text = items[i].Text;
                if (items[i].Warn) labels[i].style.color = UiPalette.Warning; else labels[i].style.color = StyleKeyword.Null;
            }
        }

        string ShapeOf()
        {
            var sb = new System.Text.StringBuilder();
            foreach (Item it in items) sb.Append(it.Key).Append('|').Append(it.Tile).Append(';');
            return sb.ToString();
        }

        void Collect(PlanetSimulation sim)
        {
            items.Clear();
            if (sim == null) return;
            // sources: one group per kind, rows per tile where it stands
            var groups = new List<(string Name, double Total, string Head, List<Item> Rows)>();
            foreach (IEnergySource s in sim.EnergySources)
            {
                EnergySourceState st = s.State;
                var rows = new List<(double W, Item Item)>();
                string stored = st.CapacityWh > 0.0 ? $" · stored {Format.Energy(st.StoredWh)} of {Format.Energy(st.CapacityWh)}" : "";
                if (s.Kind == EnergySourceKind.Rtg || s.Kind == EnergySourceKind.Battery)
                {
                    rows.Add((st.OutputW, new Item { Key = "r:" + s.Id, Text = $"at the lander · {Format.Power(st.OutputW)}{stored}", Tile = sim.BaseTileId }));
                }
                else
                {
                    for (int t = 0; t < sim.TileCount; t++)
                    {
                        double w = s.OutputW(t);
                        if (w > 0.0) rows.Add((w, new Item { Key = "r:" + s.Id + ":" + t, Text = $"tile {t} · {Format.Power(w)}", Tile = t }));
                    }
                }
                rows.Sort((a, b) => b.W.CompareTo(a.W));
                string head = $"{s.Kind} · {st.Units} unit{(st.Units == 1 ? "" : "s")} · {Format.Power(st.OutputW)}{stored}";
                var list = new List<Item>();
                foreach (var r in rows) list.Add(r.Item);
                groups.Add(("src:" + s.Id, st.OutputW, head, list));
            }
            groups.Sort((a, b) => b.Total.CompareTo(a.Total));
            foreach (var g in groups) AddGroup(g.Name, g.Head, g.Rows);
            // loads: one group
            var loads = new List<(double W, Item Item)>();
            double total = 0.0;
            foreach (GridEntry e in sim.GridEntries())
            {
                if (e.Kind != GridEntryKind.Load) continue;
                bool isShort = e.RequestedW - e.W > 1e-6 * Math.Max(1.0, e.RequestedW);
                total += e.W;
                string text = e.Id + " · " + (isShort ? $"{Format.Power(e.W)} of {Format.Power(e.RequestedW)}" : Format.Power(e.W));
                loads.Add((e.W, new Item { Key = "l:" + e.Id, Text = text, Warn = isShort }));
            }
            loads.Sort((a, b) => b.W.CompareTo(a.W));
            var loadItems = new List<Item>();
            foreach (var l in loads) loadItems.Add(l.Item);
            AddGroup("loads", $"Loads · {loadItems.Count} · {Format.Power(total)}", loadItems);
            // waste heat: conversion (reactors, RTGs) and lines are kept by the simulation; what remains is the heat of the power used (LedgerUse), as the code defines it
            double heat = sim.TotalWasteHeatW, conversion = sim.ConversionHeatW, lines = sim.LineHeatW;
            double use = Math.Max(0.0, heat - conversion - lines);
            items.Add(new Item { Key = "heat", Text = $"Waste heat · {Format.Power(heat)} · conversion {Format.Power(conversion)} · lines {Format.Power(lines)} · use {Format.Power(use)}", Header = true, Group = "heat" });
        }

        void AddGroup(string group, string head, List<Item> rows)
        {
            items.Add(new Item { Key = "h:" + group, Text = head, Header = true, Group = group });
            bool open = expanded.Contains(group);
            int shown = open ? rows.Count : Math.Min(rows.Count, MaxRows);
            for (int i = 0; i < shown; i++) { rows[i].Group = group; items.Add(rows[i]); }
            if (rows.Count > MaxRows)
                items.Add(new Item { Key = "m:" + group + open, Text = open ? "show fewer" : $"+{rows.Count - MaxRows} more", More = true, Group = group });
        }

        void Rebuild()
        {
            Root.Clear();
            labels.Clear();
            foreach (Item it in items)
            {
                Item item = it;
                if (item.More)
                {
                    var b = new Button(() => { if (!expanded.Add(item.Group)) expanded.Remove(item.Group); nextAt = -1f; shape = ""; }) { text = item.Text };
                    b.AddToClassList("small-button");
                    Root.Add(b);
                    labels.Add(null);
                    continue;
                }
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
                var l = new Label(item.Text);
                l.AddToClassList(item.Header ? "heading" : "caption");
                l.AddToClassList("wrap");
                l.style.flexGrow = 1; l.style.flexShrink = 1;
                row.Add(l);
                if (item.Tile >= 0)
                {
                    var go = new Button(() => GoTo(item.Tile)) { text = "Go" };
                    go.AddToClassList("small-button");
                    row.Add(go);
                }
                Root.Add(row);
                labels.Add(l);
            }
        }

        void GoTo(int tile)
        {
            if (picker == null) picker = UnityEngine.Object.FindFirstObjectByType<KardashevAscent.Presentation.Planet.TilePicker>();
            if (picker != null) picker.Select(tile);
        }
    }
}
