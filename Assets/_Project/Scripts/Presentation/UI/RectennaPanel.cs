using KardashevAscent.Simulation.Game;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// A selected rectenna's facts (M9, 2026-12-09): its collectors in orbit, what it gives the grid and its cap, the launched aluminium still free,
    /// and a button that turns the free aluminium into collectors for it. Created on first use, never in a MonoBehaviour field initializer.
    /// </summary>
    public sealed class RectennaPanel
    {
        public VisualElement Root { get; } = new VisualElement();
        readonly Label collectorLabel, outputLabel, freeLabel;
        readonly Button assign;
        IPlanetSimulation sim;
        int tile = -1, slot = -1;

        public RectennaPanel()
        {
            Root.style.marginTop = 4;
            collectorLabel = Line(); outputLabel = Line(); freeLabel = Line();
            Root.Add(collectorLabel); Root.Add(outputLabel); Root.Add(freeLabel);
            assign = new Button(() => { if (sim != null) { sim.AssignCollectors(tile, slot, double.MaxValue); Refresh(sim, tile, slot); } }) { text = "Make collectors from the free aluminium" };
            assign.style.marginTop = 4;
            Root.Add(assign);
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
            var r = sim.RectennaInfo(t, s);
            collectorLabel.text = $"Collectors in orbit: {r.CollectorM2 / 1e6:#,0.###} km² ({Format.Power(sim.CollectorWPerM2)} a m² at the ground)";
            bool capped = r.CollectorM2 * sim.CollectorWPerM2 > r.CapW * 1.0001;
            outputLabel.text = $"Gives the grid {Format.Power(r.OutputW)}, day and night (cap {Format.Power(r.CapW)})";
            outputLabel.style.color = capped ? UiPalette.Warning : UiPalette.Text;
            double free = sim.FreeLaunchedAluminiumKg;
            freeLabel.text = free > 0.0 ? $"Launched aluminium not yet used: {free / 1000.0:#,0.#} t" : "No free launched aluminium: a Mass Driver launches it.";
            assign.SetEnabled(free > 0.0);
            assign.tooltip = capped ? "This rectenna is at its cap: more collectors would add nothing here. Build another rectenna." : "1 kg of aluminium film makes 1 m² of collector.";
        }
    }
}
