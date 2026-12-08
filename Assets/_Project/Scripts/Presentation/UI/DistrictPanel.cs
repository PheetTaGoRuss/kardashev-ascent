using KardashevAscent.Simulation.Game;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// A selected District's or Metropolis's facts (rule A, 2026-12-09): demand and what it gets, what its radius offers, its store, and the Metropolis
    /// upgrade button (milestone 6). Created on first use, never in a MonoBehaviour field initializer.
    /// </summary>
    public sealed class DistrictPanel
    {
        public VisualElement Root { get; } = new VisualElement();
        readonly Label demandLabel, offerLabel, storeLabel, statusLabel;
        readonly Button upgrade;
        IPlanetSimulation sim;
        int tile = -1, slot = -1;

        public DistrictPanel()
        {
            Root.style.marginTop = 4;
            demandLabel = Line(); offerLabel = Line(); storeLabel = Line(); statusLabel = Line();
            Root.Add(demandLabel); Root.Add(offerLabel); Root.Add(storeLabel); Root.Add(statusLabel);
            upgrade = new Button(() => { if (sim != null && sim.UpgradeToMetropolis(tile, slot)) Refresh(sim, tile, slot); }) { text = "Grow into a Metropolis" };
            upgrade.style.marginTop = 4;
            Root.Add(upgrade);
        }

        static Label Line()
        {
            var l = new Label();
            l.AddToClassList(UiType.Body);
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.color = UiPalette.Text;
            return l;
        }

        public void Refresh(IPlanetSimulation simulation, int t, int s)
        {
            sim = simulation; tile = t; slot = s;
            if (sim == null) return;
            var d = sim.DistrictInfo(t, s);
            demandLabel.text = $"Uses {Format.Power(d.ServedW)} of {Format.Power(d.DemandW)} asked (cap {Format.Power(d.CapW)})";
            demandLabel.style.color = d.Brownout ? UiPalette.Warning : UiPalette.Text;
            offerLabel.text = $"Its {d.Radius}-hop radius offers {Format.Power(d.AvailableW)} now";
            storeLabel.text = $"Local store: {Format.Energy(d.StoreWh)} of {Format.Energy(PlanetSimulation.DistrictStoreHours * d.DemandW)}";
            statusLabel.text = d.Brownout ? "Short of power: it stops growing until a full day passes without a brownout. Build generators within its radius."
                             : "Grows toward 85 % of what its radius makes in a day, up to its cap.";
            statusLabel.style.color = d.Brownout ? UiPalette.Warning : UiPalette.Muted;
            string blocker = sim.MetropolisBlocker(t, s);
            upgrade.SetEnabled(blocker == null);
            upgrade.tooltip = blocker ?? "Builds in place: 8-hop radius, five times the cap. The District keeps working meanwhile.";
            upgrade.style.display = sim.GetBuilding(t, s) == BuildingType.Metropolis ? DisplayStyle.None : DisplayStyle.Flex;
        }
    }
}
