using KardashevAscent.Simulation.Game;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// A selected hydrogen store's facts (W1, 2026-12-09): hydrogen held, hours its fuel cell could run at full output, and the power it
    /// takes or gives now. Created on first use, never in a MonoBehaviour field initializer.
    /// </summary>
    public sealed class HydrogenPanel
    {
        public VisualElement Root { get; } = new VisualElement();
        readonly Label heldLabel, nowLabel, warnLabel, noteLabel;

        public HydrogenPanel()
        {
            Root.style.marginTop = 4;
            heldLabel = Line(); nowLabel = Line(); warnLabel = Line();
            warnLabel.style.color = UiPalette.Warning;
            noteLabel = Line();
            noteLabel.style.color = UiPalette.Muted;
            noteLabel.text = "Charges after the batteries are full; gives power after they run dry. About 30 % of the power comes back.";
            Root.Add(heldLabel); Root.Add(nowLabel); Root.Add(warnLabel); Root.Add(noteLabel);
        }

        static Label Line()
        {
            var l = new Label();
            l.AddToClassList(UiType.Body);
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.color = UiPalette.Text;
            return l;
        }

        public void Refresh(IPlanetSimulation sim, int t, int s)
        {
            if (sim == null) return;
            var d = sim.HydrogenStoreInfo(t, s);
            heldLabel.text = $"Holds {d.Kg / 1000.0:#,0.##} t of hydrogen · {d.HoursAtFullOutput:#,0.#} h at full output";
            nowLabel.text = d.ChargeW > 0.0 ? $"Charging: takes {Format.Power(d.ChargeW)}"
                : d.DischargeW > 0.0 ? $"Giving {Format.Power(d.DischargeW)}"
                : "Idle";
            string warn = sim.HydrogenStoreWarning(t);
            warnLabel.text = warn ?? "";
            warnLabel.style.display = warn == null ? DisplayStyle.None : DisplayStyle.Flex;
        }
    }
}
