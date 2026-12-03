using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// One line chart of a daily-history series (Reports window, History tab), drawn with <see cref="Painter2D"/>. One y-axis only, named with its unit.
    /// With more than one layer the layers are stacked into one area (still one axis). The geometry (slice, ticks, scale) is rebuilt in
    /// <see cref="Show"/> only, which the panel calls when the series, the range or the day count changes; hovering repaints only a light overlay.
    /// </summary>
    public sealed class HistoryChart : VisualElement
    {
        public sealed class Layer
        {
            public string Name;
            public Color Color;
            public double[] Values;   // already in the display unit, one per day, oldest first
        }

        const float PadLeft = 62f, PadRight = 14f, PadTop = 24f, PadBottom = 24f;
        static readonly Color GridColor = new Color(1f, 1f, 1f, 0.08f);
        static readonly Color ZeroColor = new Color(1f, 1f, 1f, 0.28f);

        // geometry, rebuilt by Show only
        Layer[] layers = Array.Empty<Layer>();
        double[][] tops = Array.Empty<double[]>();   // cumulative top of each layer (stacked) or the values (single)
        bool stacked;
        int n, firstDay;
        double yMin, yMax;
        double[] ticks = Array.Empty<double>();
        double tickStep = 1.0;
        string unit = "";

        readonly Label unitLabel, message, tip;
        readonly List<Label> yLabels = new List<Label>(), xLabels = new List<Label>();
        readonly VisualElement overlay;
        int hover = -1;

        public HistoryChart()
        {
            style.height = 260f;
            style.marginTop = 6f;
            generateVisualContent += Draw;
            unitLabel = Make("axis-label");
            message = Make("axis-label");
            message.text = "Not enough days yet";
            message.AddToClassList(UiType.Body);
            message.style.color = UiPalette.Muted;
            overlay = new VisualElement { pickingMode = PickingMode.Ignore };
            overlay.style.position = Position.Absolute;
            overlay.style.left = 0f; overlay.style.top = 0f; overlay.style.right = 0f; overlay.style.bottom = 0f;
            overlay.generateVisualContent += DrawHover;
            Add(overlay);
            tip = new Label { pickingMode = PickingMode.Ignore };
            tip.AddToClassList(UiType.Secondary);
            tip.style.position = Position.Absolute;
            tip.style.backgroundColor = UiPalette.PanelSolid;
            tip.style.color = UiPalette.Text;
            tip.style.paddingLeft = 6f; tip.style.paddingRight = 6f; tip.style.paddingTop = 2f; tip.style.paddingBottom = 2f;
            tip.style.borderTopWidth = 1f; tip.style.borderBottomWidth = 1f; tip.style.borderLeftWidth = 1f; tip.style.borderRightWidth = 1f;
            tip.style.borderTopColor = UiPalette.Border; tip.style.borderBottomColor = UiPalette.Border;
            tip.style.borderLeftColor = UiPalette.Border; tip.style.borderRightColor = UiPalette.Border;
            tip.style.display = DisplayStyle.None;
            Add(tip);
            RegisterCallback<GeometryChangedEvent>(_ => { PlaceLabels(); MarkDirtyRepaint(); });
            RegisterCallback<PointerMoveEvent>(OnMove);
            RegisterCallback<PointerLeaveEvent>(_ => SetHover(-1, Vector2.zero));
        }

        Label Make(string cls)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            l.AddToClassList(UiType.Secondary);
            Add(l);
            return l;
        }

        /// <summary>Layers share the same length; <paramref name="stack"/> sums them into one area. Fewer than two days shows "Not enough days yet".</summary>
        public void Show(string unitName, int firstDayNumber, IList<Layer> data, bool stack)
        {
            unit = unitName;
            stacked = stack && data.Count > 1;
            layers = new Layer[data.Count];
            data.CopyTo(layers, 0);
            n = layers.Length == 0 ? 0 : layers[0].Values.Length;
            if (layers.Length == 0) n = 0;
            firstDay = firstDayNumber;
            hover = -1;
            tip.style.display = DisplayStyle.None;
            tops = new double[layers.Length][];
            double lo = 0.0, hi = 0.0;
            for (int k = 0; k < layers.Length; k++)
            {
                var t = new double[n];
                for (int i = 0; i < n; i++)
                {
                    double v = layers[k].Values[i];
                    t[i] = stacked && k > 0 ? tops[k - 1][i] + Math.Max(0.0, v) : stacked ? Math.Max(0.0, v) : v;
                    lo = Math.Min(lo, t[i]); hi = Math.Max(hi, t[i]);
                }
                tops[k] = t;
            }
            if (hi <= lo) hi = lo + 1.0;
            tickStep = NiceStep((hi - lo) / 4.0);
            double a = Math.Floor(lo / tickStep + 1e-9) * tickStep, b = Math.Ceiling(hi / tickStep - 1e-9) * tickStep;
            int count = (int)Math.Round((b - a) / tickStep) + 1;
            ticks = new double[count];
            for (int i = 0; i < count; i++) ticks[i] = a + i * tickStep;
            yMin = a; yMax = b;
            unitLabel.text = unit;
            message.style.display = n < 2 ? DisplayStyle.Flex : DisplayStyle.None;
            SetLabels();
            PlaceLabels();
            MarkDirtyRepaint();
            overlay.MarkDirtyRepaint();
        }

        /// <summary>1, 2 or 5 times a power of ten, at or above <paramref name="raw"/>.</summary>
        public static double NiceStep(double raw)
        {
            if (raw <= 0.0) return 1.0;
            double scale = Math.Pow(10.0, Math.Floor(Math.Log10(raw)));
            foreach (double m in new[] { 1.0, 2.0, 5.0, 10.0 })
                if (m * scale >= raw - 1e-12) return m * scale;
            return 10.0 * scale;
        }

        public static string Number(double v, double step = 0.0)
        {
            double a = Math.Abs(v);
            if (step >= 1.0 || (step == 0.0 && a >= 100.0)) return v.ToString("#,0", CultureInfo.InvariantCulture);
            if (step >= 0.1 || (step == 0.0 && a >= 10.0)) return v.ToString("0.#", CultureInfo.InvariantCulture);
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }

        // ---- labels ----

        void SetLabels()
        {
            Fit(yLabels, n < 2 ? 0 : ticks.Length);
            for (int i = 0; i < yLabels.Count; i++) yLabels[i].text = Number(ticks[i], tickStep);
            Fit(xLabels, n < 2 ? 0 : Math.Min(5, n));
            for (int i = 0; i < xLabels.Count; i++) xLabels[i].text = (firstDay + XIndex(i)).ToString(CultureInfo.InvariantCulture);
        }

        int XIndex(int i) => xLabels.Count <= 1 ? 0 : (int)Math.Round(i * (n - 1) / (double)(xLabels.Count - 1));

        void Fit(List<Label> list, int count)
        {
            while (list.Count < count) list.Add(Make("axis-label"));
            while (list.Count > count) { Remove(list[list.Count - 1]); list.RemoveAt(list.Count - 1); }
        }

        Rect Plot()
        {
            Rect r = contentRect;
            return new Rect(PadLeft, PadTop, Mathf.Max(1f, r.width - PadLeft - PadRight), Mathf.Max(1f, r.height - PadTop - PadBottom));
        }

        float X(int i, Rect p) => p.xMin + (n <= 1 ? 0f : i / (float)(n - 1) * p.width);
        float Y(double v, Rect p) => p.yMax - (float)((v - yMin) / (yMax - yMin)) * p.height;

        void PlaceLabels()
        {
            Rect p = Plot();
            unitLabel.style.left = 2f; unitLabel.style.top = 0f;
            message.style.left = p.xMin + p.width * 0.5f - 70f; message.style.top = p.yMin + p.height * 0.5f - 10f;
            for (int i = 0; i < yLabels.Count; i++)
            {
                yLabels[i].style.left = 2f;
                yLabels[i].style.width = PadLeft - 8f;
                yLabels[i].style.unityTextAlign = TextAnchor.MiddleRight;
                yLabels[i].style.top = Y(ticks[i], p) - 10f;
            }
            for (int i = 0; i < xLabels.Count; i++)
            {
                xLabels[i].style.width = 60f;
                xLabels[i].style.unityTextAlign = TextAnchor.UpperCenter;
                xLabels[i].style.left = X(XIndex(i), p) - 30f;
                xLabels[i].style.top = p.yMax + 4f;
            }
        }

        // ---- drawing ----

        void Draw(MeshGenerationContext ctx)
        {
            if (n < 2) return;
            Painter2D p = ctx.painter2D;
            Rect r = Plot();
            p.lineWidth = 1f;
            p.strokeColor = GridColor;
            foreach (double t in ticks) Line(p, new Vector2(r.xMin, Y(t, r)), new Vector2(r.xMax, Y(t, r)));
            if (yMin < 0.0 && yMax > 0.0)
            {
                p.strokeColor = ZeroColor;
                Line(p, new Vector2(r.xMin, Y(0.0, r)), new Vector2(r.xMax, Y(0.0, r)));
            }
            if (stacked)
            {
                for (int k = layers.Length - 1; k >= 0; k--)
                {
                    Color c = layers[k].Color;
                    p.fillColor = new Color(c.r, c.g, c.b, 0.85f);
                    p.BeginPath();
                    for (int i = 0; i < n; i++) Vertex(p, i, new Vector2(X(i, r), Y(tops[k][i], r)));
                    for (int i = n - 1; i >= 0; i--) p.LineTo(new Vector2(X(i, r), Y(k > 0 ? tops[k - 1][i] : 0.0, r)));
                    p.ClosePath();
                    p.Fill();
                }
            }
            else
            {
                p.strokeColor = layers[0].Color;
                p.lineWidth = 2f;
                p.lineJoin = LineJoin.Round;
                p.BeginPath();
                for (int i = 0; i < n; i++) Vertex(p, i, new Vector2(X(i, r), Y(tops[0][i], r)));
                p.Stroke();
            }
        }

        static void Vertex(Painter2D p, int i, Vector2 v)
        {
            if (i == 0) p.MoveTo(v); else p.LineTo(v);
        }

        static void Line(Painter2D p, Vector2 a, Vector2 b)
        {
            p.BeginPath(); p.MoveTo(a); p.LineTo(b); p.Stroke();
        }

        void DrawHover(MeshGenerationContext ctx)
        {
            if (hover < 0 || hover >= n || n < 2) return;
            Painter2D p = ctx.painter2D;
            Rect r = Plot();
            float x = X(hover, r);
            p.strokeColor = new Color(1f, 1f, 1f, 0.45f);
            p.lineWidth = 1f;
            Line(p, new Vector2(x, r.yMin), new Vector2(x, r.yMax));
            p.fillColor = UiPalette.Accent;
            p.BeginPath();
            p.Arc(new Vector2(x, Y(tops[layers.Length - 1][hover], r)), 4f, 0f, 360f);
            p.Fill();
        }

        // ---- hover ----

        void OnMove(PointerMoveEvent e)
        {
            if (n < 2) return;
            Rect r = Plot();
            Vector2 pos = e.localPosition;
            if (pos.x < r.xMin - 6f || pos.x > r.xMax + 6f || pos.y < r.yMin - 6f || pos.y > r.yMax + 6f) { SetHover(-1, pos); return; }
            int i = Mathf.Clamp(Mathf.RoundToInt((pos.x - r.xMin) / r.width * (n - 1)), 0, n - 1);
            SetHover(i, pos);
        }

        void SetHover(int i, Vector2 pos)
        {
            if (i < 0)
            {
                if (hover < 0) return;
                hover = -1;
                tip.style.display = DisplayStyle.None;
                overlay.MarkDirtyRepaint();
                return;
            }
            if (i != hover)
            {
                hover = i;
                tip.text = TipText(i);
                tip.style.display = DisplayStyle.Flex;
                overlay.MarkDirtyRepaint();
            }
            float w = tip.resolvedStyle.width, left = pos.x + 14f;
            if (!float.IsNaN(w) && left + w > contentRect.width) left = pos.x - 14f - w;
            tip.style.left = Mathf.Max(0f, left);
            tip.style.top = Mathf.Max(0f, pos.y - 30f);
        }

        /// <summary>"Day N: value unit"; a stacked chart adds one line for each source.</summary>
        public string TipText(int i)
        {
            int day = firstDay + i;
            if (!stacked) return $"Day {day}: {Number(layers[0].Values[i])} {unit}";
            var sb = new StringBuilder();
            sb.Append("Day ").Append(day).Append(": ").Append(Number(tops[layers.Length - 1][i])).Append(' ').Append(unit);
            for (int k = layers.Length - 1; k >= 0; k--)
                if (layers[k].Values[i] > 0.0) sb.Append('\n').Append(layers[k].Name).Append(": ").Append(Number(layers[k].Values[i]));
            return sb.ToString();
        }
    }
}
