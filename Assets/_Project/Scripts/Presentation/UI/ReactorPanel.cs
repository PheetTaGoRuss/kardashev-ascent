using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using UnityEngine;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The fission reactor's facts under a selected reactor (EN-11): power now, core years left, and the simulation's own
    /// radiator line (warning colour when the reactor is derated by warm air or shut down). Created on first use,
    /// never in a MonoBehaviour field initializer.
    /// </summary>
    public sealed class ReactorPanel
    {
        public VisualElement Root { get; } = new VisualElement();
        readonly Label powerLabel, coreLabel, statusLabel;

        public ReactorPanel()
        {
            Root.style.marginTop = 4;
            powerLabel = Line();
            coreLabel = Line();
            statusLabel = Line();
            Root.Add(powerLabel);
            Root.Add(coreLabel);
            Root.Add(statusLabel);
        }

        static Label Line()
        {
            var l = new Label();
            l.AddToClassList(UiType.Body);
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.color = UiPalette.Text;
            return l;
        }

        /// <summary>Power one reactor makes now, W: what the radiator lets it shed here, nothing once the core is spent.</summary>
        public static double PowerW(IPlanetSimulation sim, int tile, int slot) =>
            sim.ReactorCoreYearsLeft(tile, slot) <= 0.0 ? 0.0 : sim.FissionReactorPowerAtW(tile);

        /// <summary>True when the reactor makes less than its rating (warm air) or has shut down.</summary>
        public static bool Derated(IPlanetSimulation sim, int tile, int slot) => PowerW(sim, tile, slot) < Reactor.RatedW - 0.5;

        public static string PowerText(IPlanetSimulation sim, int tile, int slot) =>
            $"Power now: {PowerW(sim, tile, slot) / 1000.0:0.0} kWe of {Reactor.RatedW / 1000.0:0}";

        public static string CoreText(IPlanetSimulation sim, int tile, int slot) =>
            $"Core: {sim.ReactorCoreYearsLeft(tile, slot):0.0} of {Reactor.CoreLifeYears:0} full-power years left";

        public void Refresh(IPlanetSimulation sim, int tile, int slot)
        {
            if (sim == null) return;
            bool derated = Derated(sim, tile, slot);
            powerLabel.text = PowerText(sim, tile, slot);
            powerLabel.style.color = derated ? UiPalette.Warning : UiPalette.Text;
            coreLabel.text = CoreText(sim, tile, slot);
            statusLabel.text = sim.FissionReactorStatus(tile, sim.AnchorOf(tile, slot));
            statusLabel.style.color = derated ? UiPalette.Warning : UiPalette.Muted;
        }
    }
}
