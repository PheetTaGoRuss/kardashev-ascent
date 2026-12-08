using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// A selected Mass Driver's facts (M8, 2026-12-09): the power it uses, the launch rate, the energy per kg, what has gone up so far, and
    /// toggles for what it launches. Created on first use, never in a MonoBehaviour field initializer.
    /// </summary>
    public sealed class MassDriverPanel
    {
        static readonly Material[] Choices = { Material.Aluminium, Material.Iron, Material.Copper, Material.Rock };

        public VisualElement Root { get; } = new VisualElement();
        readonly Label rateLabel, energyLabel, launchedLabel, noteLabel;
        readonly Toggle[] toggles = new Toggle[Choices.Length];
        IPlanetSimulation sim;
        int tile = -1, slot = -1;
        bool refreshing;

        public MassDriverPanel()
        {
            Root.style.marginTop = 4;
            rateLabel = Line(); energyLabel = Line(); launchedLabel = Line();
            Root.Add(rateLabel); Root.Add(energyLabel); Root.Add(launchedLabel);
            for (int i = 0; i < Choices.Length; i++)
            {
                Material m = Choices[i];
                var t = new Toggle($"Launch {m.ToString().ToLowerInvariant()}");
                t.RegisterValueChangedCallback(e => { if (!refreshing && sim != null) sim.SetMassDriverCargo(tile, slot, m, e.newValue); });
                toggles[i] = t;
                Root.Add(t);
            }
            noteLabel = Line();
            noteLabel.style.color = UiPalette.Muted;
            noteLabel.text = "Runs only on spare power. What goes up starts the stellar stage: aluminium as collector film, the rest as factories.";
            Root.Add(noteLabel);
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
            var d = sim.MassDriverInfo(t, s);
            rateLabel.text = d.UsedW > 0.0 ? $"Uses {Format.Power(d.UsedW)} · launches {d.KgPerDay / 1000.0:#,0.#} t a day" : "Idle: no spare power, or nothing picked is in stock";
            energyLabel.text = $"{sim.MassDriverEnergyPerKgJ / 3.6e6:#,0.#} kWh to throw one kg to escape";
            var up = sim.LaunchedMass();
            launchedLabel.text = $"Launched: {up.AluminiumKg / 1000.0:#,0.#} t aluminium, {up.OtherKg / 1000.0:#,0.#} t other";
            refreshing = true;
            for (int i = 0; i < Choices.Length; i++)
            {
                bool on = false;
                foreach (Material m in d.Cargo) if (m == Choices[i]) on = true;
                toggles[i].SetValueWithoutNotify(on);
            }
            refreshing = false;
        }
    }
}
