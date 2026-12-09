using System;
using System.Collections.Generic;

namespace KardashevAscent.Simulation.Electrical
{
    /// <summary>
    /// A conductor metal (workflow W-12). Data, not code: add a row to add a metal. Values at 20 C.
    /// Copper: the International Annealed Copper Standard, 1.7241e-8 ohm m, alpha 0.00393 /K, 8890 kg/m3 [verified: ASTM B193 table, copper.org].
    /// Aluminium: 61 % IACS, so 1.7241e-8 / 0.61 = 2.8264e-8 ohm m [estimated from the IACS ratio, IEC 60889 text not read], density 2703 kg/m3
    /// [verified: NBS handbook tables], alpha 0.00403 /K [recalled, TBD].
    /// </summary>
    public sealed class ConductorMaterial
    {
        public readonly string Name;
        /// <summary>Resistivity at 20 C, ohm m.</summary>
        public readonly double Rho20;
        /// <summary>Temperature coefficient of resistivity at 20 C, 1/K.</summary>
        public readonly double Alpha20;
        /// <summary>Density, kg/m3.</summary>
        public readonly double Density;

        public ConductorMaterial(string name, double rho20, double alpha20, double density)
        {
            Name = name; Rho20 = rho20; Alpha20 = alpha20; Density = density;
        }

        public static readonly ConductorMaterial Copper = new ConductorMaterial("Copper", 1.7241e-8, 0.00393, 8890.0);
        public static readonly ConductorMaterial Aluminium = new ConductorMaterial("Aluminium", 1.7241e-8 / 0.61, 0.00403, 2703.0);

        /// <summary>Resistivity at a temperature: rho20 (1 + alpha (T - 20)).</summary>
        public double Rho(double celsius) => Rho20 * (1.0 + Alpha20 * (celsius - 20.0));
    }

    /// <summary>
    /// A cable product (W-13): metal, cross-section and how many conductors carry the loop current. The player picks a spec, not a
    /// number. Resistance follows R = rho L / A in SI units; a DC link with a return conductor has two in the loop. Current rating is
    /// data (game rule, TBD) until thermal limits are modelled.
    /// </summary>
    public sealed class CableSpec
    {
        public readonly string Name;
        public readonly ConductorMaterial Material;
        /// <summary>Cross-section of one conductor, m2 (use <see cref="FromSquareMillimetres"/> for mm2).</summary>
        public readonly double AreaM2;
        /// <summary>Conductors in the current loop (2 for DC out and back; the one-way model uses 1).</summary>
        public readonly int ConductorsInLoop;
        /// <summary>Highest continuous current, A.</summary>
        public readonly double RatingA;

        public CableSpec(string name, ConductorMaterial material, double areaM2, int conductorsInLoop, double ratingA)
        {
            Name = name; Material = material; AreaM2 = areaM2; ConductorsInLoop = conductorsInLoop; RatingA = ratingA;
        }

        public static CableSpec FromSquareMillimetres(string name, ConductorMaterial m, double mm2, int conductors, double ratingA) =>
            new CableSpec(name, m, mm2 * 1e-6, conductors, ratingA);

        /// <summary>Loop resistance of a length of this cable, ohm, at a conductor temperature.</summary>
        public double ResistanceOhm(double lengthM, double celsius = 20.0) => Material.Rho(celsius) * lengthM / AreaM2 * ConductorsInLoop;

        /// <summary>Metal in a length of this cable, kg (all conductors): density x length x area x conductors.</summary>
        public double ConductorMassKg(double lengthM) => Material.Density * lengthM * AreaM2 * ConductorsInLoop;
    }

    /// <summary>One cable as the solver sees it.</summary>
    public readonly struct FlowBranch
    {
        public readonly int A, B;
        public readonly double ResistanceOhm;
        public readonly double RatingA;
        public FlowBranch(int a, int b, double resistanceOhm, double ratingA) { A = a; B = b; ResistanceOhm = resistanceOhm; RatingA = ratingA; }
    }

    /// <summary>Result of a DC nodal solve (W-14).</summary>
    public sealed class DcFlowResult
    {
        public bool Converged;
        /// <summary>Why the solve failed or what looks wrong, in plain words; empty when all is well.</summary>
        public readonly List<string> Diagnostics = new List<string>();
        public double[] NodeVoltageV;
        /// <summary>Current in each branch from A to B, A.</summary>
        public double[] BranchCurrentA;
        public bool[] BranchOverloaded;
        public double[] BranchLossW;
        public double TotalLossW;
        /// <summary>Power the slack node supplies (negative when it absorbs), W.</summary>
        public double SlackPowerW;
        public int Iterations;
    }

    /// <summary>
    /// DC nodal power flow for one network (W-14, director decision D-W1: real flow, no dispatch). Generators and loads are fixed
    /// power injections (positive generates); one slack node holds its voltage and balances the rest. Solves G V = I with I = P / V
    /// by fixed-point iteration, each step a dense Cholesky solve (n is a few hundred at most; sparse only if profiled). Nodes are
    /// ordered by index, so results do not depend on hashing. Beyond the line's transfer limit (about V^2 / 4R) it reports a
    /// collapse instead of returning NaN.
    /// </summary>
    public static class DcFlow
    {
        public const double MinResistanceOhm = 1e-9;

        sealed class FactoredNetwork
        {
            public object Branches; public int BranchCount, NodeCount, Slack, M, ZeroCables; public int[] Index; public double[] Gs; public EnvelopeSpd Chol;
            /// <summary>Columns of the inverse already solved (the flow asks for the same generator in every curtailment round).</summary>
            readonly Dictionary<int, double[]> columns = new Dictionary<int, double[]>();
            public double[] Column(int f)
            {
                if (columns.TryGetValue(f, out var col)) return col;
                return columns[f] = Chol.SolveUnit(f);
            }
        }

        /// <summary>The last network factored on this thread (tests run in parallel). Callers never change a branch list after passing it in.</summary>
        [ThreadStatic] static FactoredNetwork lastNetwork;

        /// <summary>
        /// The conductance matrix over non-slack nodes, factored. The grid flow solves the same network many times in one step (each curtailment round and each
        /// generator alone), so the factored matrix is kept for the last network (the same branch list object, node count and slack).
        /// </summary>
        static FactoredNetwork Factored(int nodeCount, IReadOnlyList<FlowBranch> branches, int slack)
        {
            var memo = lastNetwork;
            if (memo != null && ReferenceEquals(memo.Branches, branches) && memo.BranchCount == branches.Count && memo.NodeCount == nodeCount && memo.Slack == slack)
                return memo;
            int[] index; int m; double[] gs; EnvelopeSpd chol; int zeroCables;
            index = new int[nodeCount];
            m = 0;
            for (int i = 0; i < nodeCount; i++) index[i] = i == slack ? -1 : m++;
            var diag = new double[m];
            var off = new Dictionary<(int, int), double>();   // (row, col) with row > col
            gs = new double[m];   // conductance to the slack, per free node
            zeroCables = 0;
            for (int k = 0; k < branches.Count; k++)
            {
                var br = branches[k];
                double res = br.ResistanceOhm;
                if (res < MinResistanceOhm) { res = MinResistanceOhm; zeroCables++; }
                double c = 1.0 / res;
                int a = index[br.A], b = index[br.B];
                if (a >= 0) diag[a] += c;
                if (b >= 0) diag[b] += c;
                if (a >= 0 && b >= 0 && a != b) { var key = a > b ? (a, b) : (b, a); off[key] = (off.TryGetValue(key, out double o) ? o : 0.0) - c; }
                if (a >= 0 && br.B == slack) gs[a] += c;
                if (b >= 0 && br.A == slack) gs[b] += c;
            }
            chol = EnvelopeSpd.Factor(m, diag, off);
            return lastNetwork = new FactoredNetwork { Branches = branches, BranchCount = branches.Count, NodeCount = nodeCount, Slack = slack, Index = index, M = m, Gs = gs, Chol = chol, ZeroCables = zeroCables };
        }

        /// <summary>
        /// One generator alone (only <paramref name="node"/> injects, <paramref name="powerW"/> &gt; 0): the same answer as <see cref="Solve"/>, in closed form.
        /// With one injection the network is its Thevenin resistance R (the node's entry of the inverse conductance matrix) behind the slack voltage, so the
        /// current solves R I² + V I − P = 0 exactly, and every node's voltage is V + z I with z the node's column of the inverse. One triangular solve pair
        /// instead of a fixed-point loop of them (perf 2026-12-09: the flow asks this for every generator, several times a step).
        /// </summary>
        /// <summary>
        /// <see cref="SolveSingle"/>'s current on one branch only, the same arithmetic in the same order, so the same value to the bit (perf, 2026-12-09: the
        /// curtailment loop asked every generator for every branch to read one). Converged as SolveSingle reports it.
        /// </summary>
        public static (bool Converged, double CurrentA) SingleBranchCurrent(int nodeCount, IReadOnlyList<FlowBranch> branches, int node, double powerW, int slack, double slackVoltageV, int branch)
        {
            if (!SingleFast(nodeCount, node, powerW, slack, slackVoltageV))
            {
                var full = SolveSingle(nodeCount, branches, node, powerW, slack, slackVoltageV);
                return (full.Converged, full.BranchCurrentA[branch]);
            }
            var net = Factored(nodeCount, branches, slack);
            if (net.Chol == null) return (false, 0.0);
            var (col, current) = SingleColumn(net, node, powerW, slackVoltageV);
            var br = branches[branch];
            double res = Math.Max(br.ResistanceOhm, MinResistanceOhm);
            return (true, (SingleVoltage(net, col, current, br.A, slackVoltageV) - SingleVoltage(net, col, current, br.B, slackVoltageV)) / res);
        }

        /// <summary><see cref="SolveSingle"/>'s power at the slack only (the branches touching it, in order: the same sum to the bit).</summary>
        public static (bool Converged, double SlackPowerW) SingleSlackPower(int nodeCount, IReadOnlyList<FlowBranch> branches, int node, double powerW, int slack, double slackVoltageV)
        {
            if (!SingleFast(nodeCount, node, powerW, slack, slackVoltageV))
            {
                var full = SolveSingle(nodeCount, branches, node, powerW, slack, slackVoltageV);
                return (full.Converged, full.SlackPowerW);
            }
            var net = Factored(nodeCount, branches, slack);
            if (net.Chol == null) return (false, 0.0);
            var (col, current) = SingleColumn(net, node, powerW, slackVoltageV);
            double slackCurrent = 0.0;
            for (int k = 0; k < branches.Count; k++)
            {
                var br = branches[k];
                if (br.A != slack && br.B != slack) continue;
                double res = Math.Max(br.ResistanceOhm, MinResistanceOhm);
                double cur = (SingleVoltage(net, col, current, br.A, slackVoltageV) - SingleVoltage(net, col, current, br.B, slackVoltageV)) / res;
                if (br.A == slack) slackCurrent += cur;
                if (br.B == slack) slackCurrent -= cur;
            }
            return (true, slackCurrent * slackVoltageV);
        }

        static bool SingleFast(int nodeCount, int node, double powerW, int slack, double slackVoltageV) =>
            !(powerW <= 0.0 || node < 0 || node >= nodeCount || slack < 0 || slack >= nodeCount || slackVoltageV <= 0.0);

        static (double[] Col, double Current) SingleColumn(FactoredNetwork net, int node, double powerW, double slackVoltageV)
        {
            int f = net.Index[node];
            if (f < 0) return (null, powerW / slackVoltageV);   // the slack itself: nothing flows
            double[] col = net.Column(f);
            double rth = col[f];
            return (col, rth > 0.0 ? (-slackVoltageV + Math.Sqrt(slackVoltageV * slackVoltageV + 4.0 * rth * powerW)) / (2.0 * rth) : powerW / slackVoltageV);
        }

        static double SingleVoltage(FactoredNetwork net, double[] col, double current, int i, double slackVoltageV) =>
            net.Index[i] < 0 || col == null ? slackVoltageV : slackVoltageV + col[net.Index[i]] * current;

        public static DcFlowResult SolveSingle(int nodeCount, IReadOnlyList<FlowBranch> branches, int node, double powerW, int slack, double slackVoltageV)
        {
            if (powerW <= 0.0 || node < 0 || node >= nodeCount || slack < 0 || slack >= nodeCount || slackVoltageV <= 0.0)
            {
                var inj = new double[nodeCount];
                if (node >= 0 && node < nodeCount) inj[node] = powerW;
                return Solve(nodeCount, branches, inj, slack, slackVoltageV);
            }
            var net = Factored(nodeCount, branches, slack);
            var r = new DcFlowResult
            {
                NodeVoltageV = new double[nodeCount],
                BranchCurrentA = new double[branches.Count],
                BranchOverloaded = new bool[branches.Count],
                BranchLossW = new double[branches.Count]
            };
            for (int z = 0; z < net.ZeroCables; z++) r.Diagnostics.Add("A cable has about zero resistance.");
            if (net.Chol == null)
            {
                r.Diagnostics.Add("Part of the network is not connected to the slack node, so its voltage is undefined.");
                return r;
            }
            int f = net.Index[node];
            double[] col = null;
            double current;
            if (f < 0) current = powerW / slackVoltageV;   // the slack itself: nothing flows
            else
            {
                col = net.Column(f);
                double rth = col[f];
                current = rth > 0.0 ? (-slackVoltageV + Math.Sqrt(slackVoltageV * slackVoltageV + 4.0 * rth * powerW)) / (2.0 * rth) : powerW / slackVoltageV;
            }
            for (int i = 0; i < nodeCount; i++) r.NodeVoltageV[i] = net.Index[i] < 0 || col == null ? slackVoltageV : slackVoltageV + col[net.Index[i]] * current;
            r.Converged = true;
            r.Iterations = 1;
            double slackCurrent = 0.0;
            for (int k = 0; k < branches.Count; k++)
            {
                var br = branches[k];
                double res = Math.Max(br.ResistanceOhm, MinResistanceOhm);
                double cur = (r.NodeVoltageV[br.A] - r.NodeVoltageV[br.B]) / res;
                r.BranchCurrentA[k] = cur;
                r.BranchLossW[k] = cur * cur * res;
                r.TotalLossW += r.BranchLossW[k];
                if (br.RatingA > 0.0 && Math.Abs(cur) > br.RatingA) r.BranchOverloaded[k] = true;
                if (br.A == slack) slackCurrent += cur;
                if (br.B == slack) slackCurrent -= cur;
            }
            r.SlackPowerW = slackCurrent * slackVoltageV;
            return r;
        }

        /// <param name="startVoltageV">
        /// Optional: node voltages to start the fixed point from (a nearby solution of the same network, e.g. the last curtailment round; perf 2026-12-09).
        /// It converges to the same fixed point within <paramref name="tolerance"/>; flat start (every node at the slack voltage) without it.
        /// </param>
        /// <param name="accelerate">
        /// Anderson acceleration (depth 5) of the fixed point (perf 2026-12-09: near the lines' limits the plain iteration took about 50 steps). The stop test is
        /// unchanged, so the answer meets the same tolerance; a step that would leave the safe region falls back to the plain step and forgets the history.
        /// </param>
        public static DcFlowResult Solve(int nodeCount, IReadOnlyList<FlowBranch> branches, double[] injectionW, int slack, double slackVoltageV,
                                         int maxIterations = 100, double tolerance = 1e-10, double[] startVoltageV = null, bool accelerate = false)
        {
            var r = new DcFlowResult
            {
                NodeVoltageV = new double[nodeCount],
                BranchCurrentA = new double[branches.Count],
                BranchOverloaded = new bool[branches.Count],
                BranchLossW = new double[branches.Count]
            };
            if (slack < 0 || slack >= nodeCount || slackVoltageV <= 0.0)
            {
                r.Diagnostics.Add("No slack node: a network needs one grid-forming node to hold the voltage.");
                return r;
            }
            var net = Factored(nodeCount, branches, slack);
            int[] index = net.Index; int m = net.M; double[] gs = net.Gs; EnvelopeSpd chol = net.Chol; int zeroCables = net.ZeroCables;
            for (int z = 0; z < zeroCables; z++) r.Diagnostics.Add("A cable has about zero resistance.");
            if (chol == null)
            {
                r.Diagnostics.Add("Part of the network is not connected to the slack node, so its voltage is undefined.");
                return r;
            }
            var v = new double[m];
            for (int i = 0; i < m; i++) v[i] = slackVoltageV;
            if (startVoltageV != null && startVoltageV.Length == nodeCount)
                for (int i = 0; i < nodeCount; i++) if (index[i] >= 0 && startVoltageV[i] > 0.0) v[index[i]] = startVoltageV[i];
            var rhs = new double[m];
            Anderson anderson = null;
            for (int it = 1; it <= maxIterations; it++)
            {
                r.Iterations = it;
                for (int i = 0; i < nodeCount; i++)
                {
                    int f = index[i];
                    if (f < 0) continue;
                    if (v[f] <= 0.0) { r.Diagnostics.Add("Voltage collapse: the load is beyond what the line can carry."); return r; }
                    rhs[f] = injectionW[i] / v[f] + gs[f] * slackVoltageV;
                }
                var next = chol.Solve(rhs);
                double change = 0.0;
                for (int i = 0; i < m; i++) change = Math.Max(change, Math.Abs(next[i] - v[i]) / slackVoltageV);
                double[] was = v;
                v = next;
                if (change < tolerance) { r.Converged = true; break; }
                bool bad = false;
                for (int i = 0; i < m; i++) if (double.IsNaN(v[i]) || v[i] <= 0.0 || v[i] > 1e3 * slackVoltageV) bad = true;
                if (bad) { r.Diagnostics.Add("Voltage collapse: the load is beyond what the line can carry (near V^2/4R)."); return r; }
                if (accelerate) v = (anderson ??= new Anderson(m, 5)).Step(was, next, slackVoltageV);
            }
            if (!r.Converged) { r.Diagnostics.Add("The flow did not settle: the load is at or beyond the line's transfer limit."); return r; }

            for (int i = 0; i < nodeCount; i++) r.NodeVoltageV[i] = index[i] < 0 ? slackVoltageV : v[index[i]];
            double slackCurrent = 0.0;
            for (int k = 0; k < branches.Count; k++)
            {
                var br = branches[k];
                double res = Math.Max(br.ResistanceOhm, MinResistanceOhm);
                double cur = (r.NodeVoltageV[br.A] - r.NodeVoltageV[br.B]) / res;
                r.BranchCurrentA[k] = cur;
                r.BranchLossW[k] = cur * cur * res;
                r.TotalLossW += r.BranchLossW[k];
                if (br.RatingA > 0.0 && Math.Abs(cur) > br.RatingA) r.BranchOverloaded[k] = true;
                if (br.A == slack) slackCurrent += cur;
                if (br.B == slack) slackCurrent -= cur;
            }
            r.SlackPowerW = slackCurrent * slackVoltageV;
            return r;
        }
    }

    /// <summary>
    /// Sparse Cholesky for the grid flow's conductance matrix (perf 2026-12-09, P8): the nodes are put in reverse Cuthill-McKee order, which keeps a tile mesh's
    /// nonzeros in a narrow band, and only each row's envelope (from its first nonzero to the diagonal) is stored and factored. Cost about n b² to factor and n b
    /// per solve for band b, against n³/3 and n² dense. Same factor as the dense one up to rounding (Cholesky of a reordered matrix).
    /// </summary>
    /// <summary>
    /// Anderson acceleration of a fixed point x = g(x) (Walker and Ni, SIAM J. Numer. Anal. 49(4), 2011): the next iterate mixes the last few g values so as to
    /// cancel the last few residuals in the least-squares sense. Falls back to the plain step g(x) (and forgets) when the mix is not positive and finite.
    /// </summary>
    sealed class Anderson
    {
        readonly int n, depth;
        readonly List<double[]> dF = new List<double[]>(), dG = new List<double[]>();
        double[] fPrev, gPrev;

        public Anderson(int n, int depth) { this.n = n; this.depth = depth; }

        public double[] Step(double[] x, double[] g, double scale)
        {
            var f = new double[n];
            for (int i = 0; i < n; i++) f[i] = g[i] - x[i];
            if (fPrev != null)
            {
                var df = new double[n]; var dg = new double[n];
                for (int i = 0; i < n; i++) { df[i] = f[i] - fPrev[i]; dg[i] = g[i] - gPrev[i]; }
                dF.Add(df); dG.Add(dg);
                if (dF.Count > depth) { dF.RemoveAt(0); dG.RemoveAt(0); }
            }
            fPrev = f; gPrev = g;
            int k = dF.Count;
            if (k == 0) return g;
            // normal equations (dFᵀdF + λI) γ = dFᵀ f, k ≤ 5, with a whisper of damping against a near-singular history
            var a = new double[k, k + 1];
            double trace = 0.0;
            for (int p = 0; p < k; p++)
            {
                for (int q = 0; q <= p; q++) { double d = 0.0; for (int i = 0; i < n; i++) d += dF[p][i] * dF[q][i]; a[p, q] = a[q, p] = d; }
                double b = 0.0; for (int i = 0; i < n; i++) b += dF[p][i] * f[i]; a[p, k] = b;
                trace += a[p, p];
            }
            if (!(trace > 0.0)) return Forget(g);
            for (int p = 0; p < k; p++) a[p, p] += 1e-12 * trace;
            for (int c = 0; c < k; c++)
            {
                int piv = c; for (int rr = c + 1; rr < k; rr++) if (Math.Abs(a[rr, c]) > Math.Abs(a[piv, c])) piv = rr;
                if (Math.Abs(a[piv, c]) < 1e-300) return Forget(g);
                if (piv != c) for (int q = c; q <= k; q++) { double t = a[c, q]; a[c, q] = a[piv, q]; a[piv, q] = t; }
                for (int rr = c + 1; rr < k; rr++) { double m = a[rr, c] / a[c, c]; for (int q = c; q <= k; q++) a[rr, q] -= m * a[c, q]; }
            }
            var gamma = new double[k];
            for (int c = k - 1; c >= 0; c--) { double t = a[c, k]; for (int q = c + 1; q < k; q++) t -= a[c, q] * gamma[q]; gamma[c] = t / a[c, c]; }
            var next = (double[])g.Clone();
            for (int p = 0; p < k; p++) for (int i = 0; i < n; i++) next[i] -= gamma[p] * dG[p][i];
            for (int i = 0; i < n; i++) if (double.IsNaN(next[i]) || next[i] <= 0.0 || next[i] > 1e3 * scale) return Forget(g);
            return next;
        }

        double[] Forget(double[] g) { dF.Clear(); dG.Clear(); fPrev = null; gPrev = null; return g; }
    }

    public sealed class EnvelopeSpd
    {
        readonly int n;
        readonly int[] perm, first;   // perm[new] = old; first[i] = first stored column of row i
        readonly double[][] rows;     // rows[i][j - first[i]] = L[i, j]

        EnvelopeSpd(int n, int[] perm, int[] first, double[][] rows) { this.n = n; this.perm = perm; this.first = first; this.rows = rows; }

        /// <summary>Factors the matrix with diagonal <paramref name="diag"/> and lower off-diagonal entries <paramref name="off"/> (row &gt; col); null when it is not positive definite.</summary>
        public static EnvelopeSpd Factor(int n, double[] diag, Dictionary<(int, int), double> off)
        {
            var adj = new List<int>[n];
            for (int i = 0; i < n; i++) adj[i] = new List<int>();
            foreach (var kv in off) { adj[kv.Key.Item1].Add(kv.Key.Item2); adj[kv.Key.Item2].Add(kv.Key.Item1); }
            int[] perm = ReverseCuthillMcKee(n, adj);
            var inv = new int[n];
            for (int i = 0; i < n; i++) inv[perm[i]] = i;
            var first = new int[n];
            for (int i = 0; i < n; i++)
            {
                int f = i;
                foreach (int j in adj[perm[i]]) f = Math.Min(f, inv[j]);
                first[i] = f;
            }
            var rows = new double[n][];
            for (int i = 0; i < n; i++) { rows[i] = new double[i - first[i] + 1]; rows[i][i - first[i]] = diag[perm[i]]; }
            foreach (var kv in off)
            {
                int a = inv[kv.Key.Item1], b = inv[kv.Key.Item2];
                if (a < b) { int t = a; a = b; b = t; }
                rows[a][b - first[a]] += kv.Value;
            }
            for (int i = 0; i < n; i++)
            {
                double[] ri = rows[i]; int fi = first[i];
                for (int j = fi; j <= i; j++)
                {
                    double sum = ri[j - fi];
                    double[] rj = rows[j]; int fj = first[j];
                    for (int k = Math.Max(fi, fj); k < j; k++) sum -= ri[k - fi] * rj[k - fj];
                    if (j == i)
                    {
                        if (sum <= 1e-30) return null;
                        ri[i - fi] = Math.Sqrt(sum);
                    }
                    else ri[j - fi] = sum / rj[j - fj];
                }
            }
            return new EnvelopeSpd(n, perm, first, rows);
        }

        /// <summary>Solves L Lᵀ x = b, in the caller's node order.</summary>
        /// <summary>
        /// The column of the inverse for one node: <see cref="Solve"/> of the unit vector at <paramref name="node"/>, skipping the forward rows before it, where
        /// every value is zero (perf 2026-12-09: the flow asks for one column per generator). The same products in the same order; only zero terms are left out.
        /// </summary>
        public double[] SolveUnit(int node)
        {
            int p = Array.IndexOf(perm, node);
            var y = new double[n];
            for (int i = p; i < n; i++)
            {
                double[] ri = rows[i]; int fi = first[i];
                double sum = i == p ? 1.0 : 0.0;
                for (int k = Math.Max(fi, p); k < i; k++) sum -= ri[k - fi] * y[k];
                y[i] = sum / ri[i - fi];
            }
            for (int i = n - 1; i >= 0; i--)
            {
                double[] ri = rows[i]; int fi = first[i];
                double xi = y[i] / ri[i - fi];
                y[i] = xi;
                for (int k = fi; k < i; k++) y[k] -= ri[k - fi] * xi;
            }
            var x = new double[n];
            for (int i = 0; i < n; i++) x[perm[i]] = y[i];
            return x;
        }

        public double[] Solve(double[] b)
        {
            var y = new double[n];
            for (int i = 0; i < n; i++)
            {
                double[] ri = rows[i]; int fi = first[i];
                double sum = b[perm[i]];
                for (int k = fi; k < i; k++) sum -= ri[k - fi] * y[k];
                y[i] = sum / ri[i - fi];
            }
            for (int i = n - 1; i >= 0; i--)
            {
                double[] ri = rows[i]; int fi = first[i];
                double xi = y[i] / ri[i - fi];
                y[i] = xi;
                for (int k = fi; k < i; k++) y[k] -= ri[k - fi] * xi;
            }
            var x = new double[n];
            for (int i = 0; i < n; i++) x[perm[i]] = y[i];
            return x;
        }

        /// <summary>Reverse Cuthill-McKee: breadth first from a low-degree node, neighbours by rising degree, then reversed; each connected part in turn.</summary>
        static int[] ReverseCuthillMcKee(int n, List<int>[] adj)
        {
            var order = new List<int>(n);
            var seen = new bool[n];
            var byDegree = new int[n];
            for (int i = 0; i < n; i++) byDegree[i] = i;
            Array.Sort(byDegree, (x, y) => adj[x].Count != adj[y].Count ? adj[x].Count.CompareTo(adj[y].Count) : x.CompareTo(y));
            foreach (int start in byDegree)
            {
                if (seen[start]) continue;
                int head = order.Count;
                order.Add(start); seen[start] = true;
                while (head < order.Count)
                {
                    int u = order[head++];
                    var next = new List<int>();
                    foreach (int w in adj[u]) if (!seen[w]) { seen[w] = true; next.Add(w); }
                    next.Sort((x, y) => adj[x].Count != adj[y].Count ? adj[x].Count.CompareTo(adj[y].Count) : x.CompareTo(y));
                    order.AddRange(next);
                }
            }
            order.Reverse();
            return order.ToArray();
        }
    }

    /// <summary>Dense Cholesky solver for symmetric positive-definite systems (the conductance matrices of nodal analysis). Used by the grid flow and the circuit solver.</summary>
    public static class DenseSpd
    {
        public static double[,] Factor(double[,] a, int n)
        {
            var l = new double[n, n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j <= i; j++)
                {
                    double s = a[i, j];
                    for (int k = 0; k < j; k++) s -= l[i, k] * l[j, k];
                    if (i == j)
                    {
                        if (s <= 1e-30) return null;
                        l[i, i] = Math.Sqrt(s);
                    }
                    else l[i, j] = s / l[j, j];
                }
            return l;
        }

        public static double[] Solve(double[,] l, double[] b, int n)
        {
            var y = new double[n];
            for (int i = 0; i < n; i++)
            {
                double s = b[i];
                for (int k = 0; k < i; k++) s -= l[i, k] * y[k];
                y[i] = s / l[i, i];
            }
            var x = new double[n];
            for (int i = n - 1; i >= 0; i--)
            {
                double s = y[i];
                for (int k = i + 1; k < n; k++) s -= l[k, i] * x[k];
                x[i] = s / l[i, i];
            }
            return x;
        }
    }
}
