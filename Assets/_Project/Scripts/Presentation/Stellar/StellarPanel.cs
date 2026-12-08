using KardashevAscent.Presentation.UI;
using KardashevAscent.Simulation.Stellar;
using UnityEngine;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.Stellar
{
    /// <summary>The stellar stage's side panel (UI Toolkit, the shared theme): the two choices, the clock, the read-outs and the Dyson card.</summary>
    public sealed class StellarPanel
    {
        readonly StellarRunner runner;
        public readonly VisualElement Root;
        readonly Slider growth, orbit;
        readonly Label orbitNote, readout, dysonLabel, homeLabel, minedOut, cardLead;
        readonly VisualElement dysonFill, card;
        readonly Button[] speedButtons;
        bool cardShown;

        public bool CardOpen => card.style.display == DisplayStyle.Flex;

        static Label Text(string t, string cls)
        {
            var l = new Label(t);
            l.AddToClassList(cls);
            l.style.whiteSpace = WhiteSpace.Normal;
            return l;
        }

        public StellarPanel(VisualElement parent, StellarRunner runner)
        {
            this.runner = runner;
            Root = new VisualElement();
            Root.AddToClassList("panel");
            Root.style.position = Position.Absolute;
            Root.style.left = 20; Root.style.top = 20; Root.style.width = 380;
            Root.style.paddingLeft = Root.style.paddingRight = 18; Root.style.paddingTop = Root.style.paddingBottom = 14;
            parent.Add(Root);

            var title = Text("STELLAR STAGE (PREVIEW)", UiType.Title);
            title.style.unityFontStyleAndWeight = FontStyle.Bold; title.style.color = UiPalette.Accent;
            Root.Add(title);
            Root.Add(Text("Mine a small inner body, build factories or collectors, and catch your star's light.", UiType.Secondary));

            var speeds = new VisualElement(); speeds.style.flexDirection = FlexDirection.Row; speeds.style.marginTop = 10;
            string[] names = { "Pause", "1 yr/s", "5 yr/s", "20 yr/s" };
            speedButtons = new Button[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                var b = new Button(() => runner.SpeedIndex = idx) { text = names[i] };
                b.AddToClassList(UiType.Body);
                b.style.flexGrow = 1;
                speedButtons[i] = b;
                speeds.Add(b);
            }
            Root.Add(speeds);

            growth = new Slider("Growth (to factories)", 0f, 100f);
            growth.AddToClassList(UiType.Body);
            growth.RegisterValueChangedCallback(e => runner.Stage.GrowthShare = StellarControls.ShareFromPercent(e.newValue));
            Root.Add(growth);
            orbit = new Slider("Swarm orbit (AU)", (float)StellarControls.MinOrbitAu, (float)StellarControls.MaxOrbitAu);
            orbit.AddToClassList(UiType.Body);
            orbit.RegisterValueChangedCallback(e => runner.Stage.SwarmOrbitM = StellarControls.OrbitMFromAu(e.newValue));
            Root.Add(orbit);
            orbitNote = Text("", UiType.Secondary);
            Root.Add(orbitNote);

            dysonLabel = Text("", UiType.Body); dysonLabel.style.marginTop = 8;
            Root.Add(dysonLabel);
            var bar = new VisualElement(); bar.style.height = 12; bar.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f);
            dysonFill = new VisualElement(); dysonFill.style.height = 12; dysonFill.style.backgroundColor = UiPalette.Accent;
            bar.Add(dysonFill);
            Root.Add(bar);
            readout = Text("", UiType.Body); readout.style.marginTop = 8;
            Root.Add(readout);
            homeLabel = Text("", UiType.Body);
            homeLabel.tooltip = "A swarm at or inside the home planet's orbit shades it by the captured share.";
            Root.Add(homeLabel);
            minedOut = Text("Source body mined out: mining and factory growth have stopped.", UiType.Body);
            minedOut.style.color = UiPalette.Critical; minedOut.style.marginTop = 6; minedOut.style.display = DisplayStyle.None;
            Root.Add(minedOut);

            card = new VisualElement();
            card.AddToClassList("panel");
            card.style.position = Position.Absolute;
            card.style.right = 30; card.style.top = 60; card.style.width = 460;
            card.style.paddingLeft = card.style.paddingRight = 20; card.style.paddingTop = card.style.paddingBottom = 16;
            card.style.display = DisplayStyle.None;
            var ct = Text("DYSON MILESTONE", UiType.Title); ct.style.color = UiPalette.Accent; ct.style.unityFontStyleAndWeight = FontStyle.Bold;
            card.Add(ct);
            cardLead = Text("", UiType.Body);
            card.Add(cardLead);
            card.Add(Text("• The light is not lost. The collectors give it off again as heat, so from far away the star looks dimmer and redder, with extra infrared. Astronomers search for stars like that; the candidates found so far (Project Hephaistos, 2024) are probably galaxies behind them.", UiType.Body));
            card.Add(Text("• A solid shell around a star would tear itself apart. A swarm of separate collectors, each on its own orbit, does not have that problem.", UiType.Body));
            card.Add(Text("• Around the Sun, at 1 kg per square metre, roughly a fifth of Mercury's mass in collectors is enough to catch this share of the Sun.", UiType.Body));
            var close = new Button(() => card.style.display = DisplayStyle.None) { text = "Close" };
            close.AddToClassList(UiType.Body); close.style.marginTop = 10;
            card.Add(close);
            parent.Add(card);
            Sync();
        }

        /// <summary>Put the sliders where the stage is (after a load or a new stage).</summary>
        public void Sync()
        {
            growth.SetValueWithoutNotify((float)(runner.Stage.GrowthShare * 100.0));
            orbit.SetValueWithoutNotify((float)StellarControls.AuFromOrbitM(runner.Stage.SwarmOrbitM));
            cardShown = runner.Stage.DysonReached;
        }

        public void SetShown(bool shown)
        {
            Root.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            if (!shown) card.style.display = DisplayStyle.None;
        }

        public void CloseCard() => card.style.display = DisplayStyle.None;

        static string Si(double w)
        {
            string[] p = { "", "k", "M", "G", "T", "P", "E", "Z", "Y" };
            int i = 0;
            while (w >= 1000.0 && i < p.Length - 1) { w /= 1000.0; i++; }
            return i == p.Length - 1 && w >= 1000.0 ? $"{w * System.Math.Pow(1000, i):0.00e0} " : $"{w:0.##} {p[i]}";
        }

        public void Refresh()
        {
            StellarStage s = runner.Stage;
            for (int i = 0; i < speedButtons.Length; i++)
            {
                bool on = i == runner.SpeedIndex;
                speedButtons[i].style.backgroundColor = on ? (StyleColor)UiPalette.AccentA(0.85f) : new StyleColor(StyleKeyword.Null);
                speedButtons[i].style.color = on ? (StyleColor)UiPalette.OnAccent : new StyleColor(StyleKeyword.Null);
            }
            growth.label = $"Growth (to factories) {s.GrowthShare * 100.0:0} %";
            orbit.label = $"Swarm orbit {StellarControls.AuFromOrbitM(s.SwarmOrbitM):0.00} AU";
            orbitNote.text = $"Collectors at {s.CollectorTempK:0} K, efficiency {s.CollectorEfficiency * 100.0:0.0} %" + (s.HotWarning ? "  ⚠ over 400 K: too hot" : "");
            orbitNote.style.color = s.HotWarning ? UiPalette.Critical : UiPalette.Muted;
            double p = StellarControls.DysonProgress(s);
            dysonFill.style.width = Length.Percent((float)(p * 100.0));
            dysonLabel.text = s.DysonReached ? "Dyson milestone reached" : $"Dyson milestone {p * 100.0:0.0} %";
            readout.text =
                $"Year {s.Years:0.0}\n" +
                $"Factories {s.Factories:0.###e0}\n" +
                $"Collector mass {s.CollectorMassKg:0.###e0} kg\n" +
                $"Captured share {s.CapturedShare * 100.0:0.####} %\n" +
                $"Captured power {Si(s.CapturedW)}W\n" +
                $"K {s.K:0.000} (absolute)\n" +
                $"Stage milestones {System.Math.Min(10, s.StageMilestones)} / 10\n" +
                $"Electric power {Si(s.ElectricW)}W\n" +
                $"Source left {s.SourceLeftKg / s.System.SourceMassKg * 100.0:0.####} %";
            homeLabel.text = $"Home insolation {s.HomeInsolationFactor * 100.0:0.##} %  (?)";
            minedOut.style.display = StellarControls.SourceMinedOut(s) ? DisplayStyle.Flex : DisplayStyle.None;
            cardLead.text = $"Your swarm passed the Dyson milestone: about a quarter of its star's light (for the Sun, 1e26 W, K 2.0). It now captures {s.CapturedShare * 100.0:0} % ({Si(s.CapturedW)}W, K {s.K:0.00}).";
            if (s.DysonReached && !cardShown) { cardShown = true; card.style.display = DisplayStyle.Flex; }
        }
    }
}
