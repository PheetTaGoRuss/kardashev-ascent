using System;
using KardashevAscent.Simulation.Game;
using UnityEngine;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// Reports (F11, roadmap I4): the colony report book, one page at a time with the arrow buttons. The newest page opens by default and stays the
    /// one shown while a new page arrives; going back to an older one keeps it. Every number has a unit; "(estimate)" marks a figure that is sampled
    /// or derived, the rest are readouts or differences of readouts (see <see cref="ColonyReportBook"/>). It only reads the book.
    /// </summary>
    public sealed class ReportsWindow : SystemWindow
    {
        public override string Id => "reports";
        public override string Title => "Reports";
        public override KeyCode Key => KeyCode.F11;
        public override int Order => 45;
        protected override float Width => 760f;

        /// <summary>The page shown: its day number, or -1 for "the newest".</summary>
        int shownDay = -1;
        string shownKey;
        Button older, newer;
        Label pageLabel, span, empty;
        Label energyHead, energyMade, energyUsed, energyCurtailed, energyStored;
        Label builtHead, built, builtDetail;
        Label materialsHead, materialsNote;
        VisualElement materialsList;
        Label robotsHead, robots, upgrades, lost;
        Label milestoneHead, milestone;
        Label problemsHead;
        VisualElement problemsList;
        VisualElement[] sections;
        bool historyTab;
        Button daysTabButton, historyTabButton;
        HistoryPanel history;
        readonly System.Collections.Generic.List<VisualElement> dayElements = new System.Collections.Generic.List<VisualElement>();

        protected override void BuildBody()
        {
            var tabRow = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 6 } };
            daysTabButton = MakeButton("Days", () => SetTab(false));
            historyTabButton = MakeButton("History", () => SetTab(true));
            tabRow.Add(daysTabButton); tabRow.Add(historyTabButton);
            Body.Add(tabRow);
            var nav = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginBottom = 6 } };
            older = MakeButton("◀", () => Step(-1));
            older.tooltip = "Older report";
            pageLabel = Label("", "value");
            pageLabel.style.marginLeft = pageLabel.style.marginRight = 10;
            newer = MakeButton("▶", () => Step(1));
            newer.tooltip = "Newer report";
            nav.Add(older); nav.Add(pageLabel); nav.Add(newer);
            Body.Add(nav);
            span = Text("caption");
            empty = Text("body");
            empty.text = "No report yet. The first one is written at the next dawn at your base.";

            energyHead = Heading("ENERGY");
            energyMade = Text(); energyUsed = Text(); energyCurtailed = Text(); energyStored = Text();
            builtHead = Heading("BUILT");
            built = Text(); builtDetail = Text("caption");
            materialsHead = Heading("MATERIALS · TOP 5 BY KG");
            materialsNote = Text("caption");
            materialsNote.text = "Mined is read from the ground records. Used or converted is mined minus the net change, so it also holds anything refined, hauled out or made (estimate).";
            materialsList = new VisualElement();
            Body.Add(materialsList);
            robotsHead = Heading("ROBOTS");
            robots = Text(); upgrades = Text(); lost = Text();
            milestoneHead = Heading("MILESTONE");
            milestone = Text();
            problemsHead = Heading("TOP OPEN PROBLEMS");
            problemsList = new VisualElement();
            Body.Add(problemsList);
            sections = new VisualElement[] { energyHead, energyMade, energyUsed, energyCurtailed, energyStored, builtHead, built, builtDetail, materialsHead, materialsNote,
                                             materialsList, robotsHead, robots, upgrades, lost, milestoneHead, milestone, problemsHead, problemsList, span };
            dayElements.Clear();
            for (int i = 1; i < Body.childCount; i++) dayElements.Add(Body[i]);   // everything after the tab row belongs to the Days tab
            history = new HistoryPanel();
            Body.Add(history.Root);
            SetTab(false);
        }

        void SetTab(bool showHistory)
        {
            historyTab = showHistory;
            daysTabButton.EnableInClassList("selected", !showHistory);
            historyTabButton.EnableInClassList("selected", showHistory);
            foreach (VisualElement e in dayElements) e.style.display = showHistory ? DisplayStyle.None : StyleKeyword.Null;
            history.Root.style.display = showHistory ? StyleKeyword.Null : DisplayStyle.None;
        }

        void Step(int by)
        {
            ColonyReportBook book = ColonyReportBook.Instance;
            if (book == null || book.Pages.Count == 0) return;
            int at = IndexOfShown(book);
            int to = Math.Max(0, Math.Min(book.Pages.Count - 1, at + by));
            shownDay = to == book.Pages.Count - 1 ? -1 : book.Pages[to].Day;   // reaching the newest follows it again
            shownKey = null;
        }

        int IndexOfShown(ColonyReportBook book)
        {
            if (shownDay < 0) return book.Pages.Count - 1;
            for (int i = 0; i < book.Pages.Count; i++)
                if (book.Pages[i].Day == shownDay) return i;
            shownDay = -1;   // that page has dropped out of the last 30
            return book.Pages.Count - 1;
        }

        static string Kwh(double wh)
        {
            double k = wh / 1000.0;
            return Math.Abs(k) >= 100.0 ? $"{k:#,0} kWh" : $"{k:0.0} kWh";
        }

        static string Signed(double wh)
        {
            double k = wh / 1000.0;
            return (k >= 0 ? "+" : "−") + (Math.Abs(k) >= 100.0 ? $"{Math.Abs(k):#,0} kWh" : $"{Math.Abs(k):0.0} kWh");
        }

        static string Kg(double kg) => Math.Abs(kg) >= 100.0 ? $"{kg:#,0} kg" : $"{kg:0.#} kg";

        static string SignedKg(double kg) => (kg >= 0 ? "+" : "−") + Kg(Math.Abs(kg));

        protected override void RefreshBody(IPlanetSimulation sim)
        {
            if (historyTab)
            {
                TitleLabel.text = "Reports · History";
                history.Refresh(sim);
                return;
            }
            ColonyReportBook book = ColonyReportBook.Instance;
            bool any = book != null && book.Pages.Count > 0;
            empty.EnableInClassList("hidden", any);
            older.SetEnabled(false); newer.SetEnabled(false);
            foreach (VisualElement e in sections) e.EnableInClassList("hidden", !any);
            if (!any)
            {
                pageLabel.text = "No reports yet";
                TitleLabel.text = "Reports";
                shownKey = null;
                return;
            }
            int at = IndexOfShown(book);
            ColonyReportBook.Page p = book.Pages[at];
            older.SetEnabled(at > 0); newer.SetEnabled(at < book.Pages.Count - 1);
            pageLabel.text = $"Day {p.Day}  ({at + 1} of {book.Pages.Count})";
            TitleLabel.text = $"Reports · Day {p.Day}";
            string key = $"{p.Day}|{p.EndHours}";
            if (key == shownKey) return;   // a page never changes once written
            shownKey = key;

            double hours = p.EndHours - p.StartHours;
            span.text = $"Covers {hours:0.#} h of game time (dawn to dawn at the base tile).";
            energyMade.text = $"Made: {Kwh(p.MadeWh)}";
            energyUsed.text = $"Used: {Kwh(p.UsedWh)} (estimate)";
            energyCurtailed.text = $"Curtailed (thrown away): {Kwh(p.CurtailedWh)}";
            energyStored.text = $"Stored in the battery: {Signed(p.StoredWh)} net";

            built.text = $"Panels: {p.PanelsDelta:+0;−0;+0} · Other buildings: {p.BuildingsDelta:+0;−0;+0}";
            builtDetail.text = p.BuiltBreakdown.Length > 0 ? p.BuiltBreakdown : "Nothing finished or taken down.";

            materialsList.Clear();
            if (p.Materials.Count == 0)
            {
                var none = Label("Nothing mined and no change in stock.", "body");
                materialsList.Add(none);
            }
            foreach (ColonyReportBook.MaterialLine m in p.Materials)
            {
                var l = Label($"{m.Name}: mined {Kg(m.MinedKg)} · used or converted {Kg(m.UsedKg)} (estimate) · net change {SignedKg(m.NetKg)}", "body");
                l.AddToClassList("wrap");
                materialsList.Add(l);
            }

            robots.text = $"Robots: {p.RobotCount} ({p.RobotDelta:+0;−0;+0})";
            upgrades.text = $"Upgrades fitted: {p.UpgradesFitted} (robot modules)";
            lost.text = p.RobotsLost == 0 ? "Robots lost: none" : $"Robots lost: {p.RobotsLost} ({p.LostCauses})";

            string next = p.Milestones >= 10 ? "all ten milestones reached"
                : $"next, milestone {p.Milestones + 1}, needs {Format.Power(p.NextTargetW)}";
            milestone.text = $"Milestones reached: {p.Milestones}" + (p.MilestonesGained > 0 ? $" (+{p.MilestonesGained} this day)" : "")
                             + $" · Day-average power used: {Format.Power(p.DayAverageW)} (last full day) · {next}";

            problemsList.Clear();
            if (p.Problems.Count == 0)
                problemsList.Add(Label("No open problems found when this page was written.", "body"));
            foreach (ColonyReportBook.Problem problem in p.Problems)
            {
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginTop = 3 } };
                var text = Label(problem.Text, "body");
                text.AddToClassList("wrap");
                text.style.flexGrow = 1; text.style.flexShrink = 1;
                row.Add(text);
                if (problem.Go != null)
                {
                    Action go = problem.Go;
                    Button b = MakeButton(problem.ButtonLabel ?? "Go", () => go());
                    b.style.marginLeft = 8;
                    row.Add(b);
                }
                problemsList.Add(row);
            }
        }
    }
}
