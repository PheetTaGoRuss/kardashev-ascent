using System;
using KardashevAscent.Simulation.Resources;
using UnityEngine;
using UnityEngine.UIElements;
using Material = KardashevAscent.Simulation.Resources.Material;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// Materials as icons, like other building games (director 2026-11-15: fewer words): a small coloured square with
    /// the material's symbol, then the amount. An amount the colony is short of is red. Hover a chip for its name.
    /// </summary>
    public static class MaterialChips
    {
        public static Color ColourOf(Material m)
        {
            switch (m)
            {
                case Material.Iron: return new Color(0.62f, 0.66f, 0.72f);
                case Material.Copper: return new Color(0.85f, 0.50f, 0.28f);
                case Material.Lithium: return new Color(0.78f, 0.70f, 0.95f);
                case Material.Water: return new Color(0.45f, 0.72f, 0.95f);
                case Material.Aluminium: return new Color(0.86f, 0.88f, 0.90f);
                case Material.Sodium: return new Color(0.95f, 0.85f, 0.40f);
                case Material.Slag: return new Color(0.55f, 0.30f, 0.30f);     // dull red-brown, apart from grey iron and brown rock
                case Material.RareEarth: return new Color(0.55f, 0.85f, 0.62f);   // pale green, like bastnäsite and neodymium salts
                case Material.Anorthosite: return new Color(0.86f, 0.84f, 0.78f);   // the Moon's pale highlands
                case Material.Salt: return new Color(0.96f, 0.95f, 0.92f);
                case Material.Alumina: return new Color(1.00f, 0.96f, 0.80f);       // cream powder, apart from salt and aluminium
                case Material.PureAluminium: return new Color(0.80f, 0.90f, 1.00f);
                case Material.Oxygen: return new Color(0.55f, 0.85f, 1.00f);          // pale sky blue
                case Material.Chlorine: return new Color(0.70f, 0.90f, 0.20f);        // yellow-green, like the gas
                case Material.ElectronicWaste: return new Color(0.20f, 0.65f, 0.45f); // circuit-board green
                case Material.Rust: return new Color(0.72f, 0.28f, 0.12f);            // orange-red rust
                case Material.SodiumHydroxide: return new Color(0.98f, 0.62f, 0.78f); // pink, apart from sodium yellow
                case Material.LithiumHydroxide: return new Color(0.62f, 0.52f, 0.85f);// deeper violet than lithium
                case Material.Rock: return new Color(0.50f, 0.40f, 0.30f);
                case Material.IronScrap: return new Color(0.42f, 0.44f, 0.50f);       // darker, duller iron
                case Material.CopperScrap: return new Color(0.62f, 0.38f, 0.30f);     // tarnished copper
                case Material.AluminiumScrap: return new Color(0.66f, 0.72f, 0.78f);  // dull blue-grey
                default: return new Color(0.90f, 0.20f, 0.90f);   // a material with no colour yet: loud magenta (MaterialChipTests catches it)
            }
        }

        public static string SymbolOf(Material m)
        {
            switch (m)
            {
                case Material.Iron: return "Fe";
                case Material.Copper: return "Cu";
                case Material.Lithium: return "Li";
                case Material.Water: return "H₂O";
                case Material.Aluminium: return "Al";
                case Material.Sodium: return "Na";
                case Material.Slag: return "Sl";
                case Material.RareEarth: return "Nd";
                case Material.Anorthosite: return "An";
                case Material.Salt: return "NaCl";
                case Material.Alumina: return "Al₂O₃";
                case Material.PureAluminium: return "Al+";
                case Material.Oxygen: return "O₂";
                case Material.Chlorine: return "Cl₂";
                case Material.ElectronicWaste: return "eW";
                case Material.Rust: return "FeOOH";   // goethite, as the Material doc says
                case Material.SodiumHydroxide: return "NaOH";
                case Material.LithiumHydroxide: return "LiOH";
                case Material.Rock: return "Rk";
                case Material.IronScrap: return "sFe";
                case Material.CopperScrap: return "sCu";
                case Material.AluminiumScrap: return "sAl";
                default: return "?";   // a material with no symbol yet (MaterialChipTests catches it)
            }
        }

        /// <summary>What the material is for, in a few words (the HUD tooltip).</summary>
        public static string UseOf(Material m)
        {
            switch (m)
            {
                case Material.Iron: return "structure of buildings and robots";
                case Material.Copper: return "wires, motors and electronics";
                case Material.Lithium: return "batteries";
                case Material.Water: return "drinking, cooling and electrolysis";
                case Material.Aluminium: return "light frames and panels";
                case Material.Sodium: return "a reactive metal from salt";
                case Material.Slag: return "what is left of rock after refining";
                case Material.RareEarth: return "strong magnets (neodymium) for motors";
                case Material.Anorthosite: return "pale rock that is the ore of aluminium";
                case Material.Salt: return "the source of sodium";
                case Material.Alumina: return "aluminium oxide: smelted into aluminium";
                case Material.PureAluminium: return "refined aluminium";
                case Material.Oxygen: return "breathing gas, a by-product of aluminium smelting";
                case Material.Chlorine: return "toxic gas from making sodium: never vent it";
                case Material.ElectronicWaste: return "hazardous boards and cells of a destroyed robot";
                case Material.Rust: return "iron gone to oxide in damp air: smelt it back to iron";
                case Material.SodiumHydroxide: return "hazardous lye: sodium that met moist air";
                case Material.LithiumHydroxide: return "hazardous: lithium that met moist air";
                case Material.IronScrap:
                case Material.CopperScrap:
                case Material.AluminiumScrap: return "left by a take-down or a wreck: melt it at a Recycler";
                default: return "raw rock: refined into metals";
            }
        }

        public static bool IsScrap(Material m) => m == Material.IronScrap || m == Material.CopperScrap || m == Material.AluminiumScrap;

        /// <summary>The keyword line under a tooltip ("◆ Scrap: melt at a Recycler"), or "" for a material with none.</summary>
        public static string KeywordOf(Material m) => IsScrap(m) ? "\n◆ Scrap: melt at a Recycler" : "";

        /// <summary>The icon alone: a square with the symbol in dark text.</summary>
        public static VisualElement Icon(Material m, float size = 18f)
        {
            var icon = new Label(SymbolOf(m));
            icon.style.width = size;
            icon.style.height = size;
            icon.style.minWidth = size;
            icon.style.backgroundColor = ColourOf(m);
            icon.style.color = UiPalette.OnAccent;
            icon.style.unityTextAlign = TextAnchor.MiddleCenter;
            icon.style.unityFontStyleAndWeight = FontStyle.Bold;
            icon.style.fontSize = UiType.Px(size * (SymbolOf(m).Length > 2 ? 0.42f : 0.55f));
            icon.style.paddingLeft = icon.style.paddingRight = icon.style.paddingTop = icon.style.paddingBottom = 0;
            icon.style.marginLeft = icon.style.marginRight = icon.style.marginTop = icon.style.marginBottom = 0;
            icon.tooltip = $"{Materials.Name(m)} ({SymbolOf(m)}): {UseOf(m)}" + KeywordOf(m);
            return icon;
        }

        /// <summary>A chip: icon then the amount (red when <paramref name="isShort"/>).</summary>
        public static VisualElement Chip(Material m, double kg, bool isShort = false, float size = 18f)
        {
            var chip = new VisualElement();
            chip.style.flexDirection = FlexDirection.Row;
            chip.style.alignItems = Align.Center;
            chip.style.marginRight = 10;
            chip.style.marginTop = 2;
            chip.Add(Icon(m, size));
            var amount = new Label(Kg(kg));
            amount.style.marginLeft = 4;
            amount.style.paddingLeft = amount.style.paddingRight = 0;
            amount.style.fontSize = UiType.Px(size * 0.78f);
            amount.style.color = isShort ? UiPalette.Critical : UiPalette.Text;
            if (isShort) amount.style.unityFontStyleAndWeight = FontStyle.Bold;
            chip.Add(amount);
            chip.tooltip = $"{Materials.Name(m)} ({SymbolOf(m)}): {Kg(kg)}" + (isShort ? " (not enough in stock)" : "") + $"\nUsed for: {UseOf(m)}" + KeywordOf(m);
            return chip;
        }

        /// <summary>
        /// A row of chips for a bill. With <paramref name="stock"/>, an item the stock can't cover is red.
        /// Fills <paramref name="row"/> (cleared first) so a panel can keep one row and refresh it.
        /// </summary>
        public static void Fill(VisualElement row, MaterialBill bill, MaterialStock stock = null, float size = 18f)
        {
            row.Clear();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            row.style.alignItems = Align.Center;
            if (bill == null) return;
            foreach (var (m, kg) in bill.Items())
                row.Add(Chip(m, kg, stock != null && stock[m] + 1e-6 < kg, size));
        }

        /// <summary>Stock on hand as chips (the HUD): every listed material, red when there is none.</summary>
        public static void FillStock(VisualElement row, MaterialStock stock, Material[] which, float size = 16f)
        {
            row.Clear();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            row.style.alignItems = Align.Center;
            if (stock == null) return;
            foreach (Material m in which)
                row.Add(Chip(m, stock[m], stock[m] <= 0.0, size));
        }

        /// <summary>"325 kg", "1.5 t", "12 t".</summary>
        public static string Kg(double kg)
        {
            if (kg >= 10_000.0) return $"{kg / 1000.0:0} t";
            if (kg >= 1000.0) return $"{kg / 1000.0:0.#} t";
            return $"{Math.Round(kg):0} kg";
        }
    }
}
