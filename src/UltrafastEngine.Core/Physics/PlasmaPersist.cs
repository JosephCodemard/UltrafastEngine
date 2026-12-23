// PlasmaPersist.cs -- the plasma left between the passes of one execution (ionization.persist, docs/reference/ionization.md#plasma-between-
// passes-decay-and-diffusion): the state at the end of the time window, kept per transverse point against the depth in the PopulationStore, and
// its evolution with the light off over the dark gap to the next pass: decay (recombination, attachment, ion-ion recombination, trapping,
// electron cooling) and ambipolar diffusion with one coefficient D (ionization.diffusionM2PerS).
//
// Stored state per point and depth: [0] electrons rho, [1] negative ions rho_neg, [2] holes rho_h, [3] electron energy density u, [4] the
// square of the 1/e radius of the 1-D plasma column w^2 (m^2), [5 + k] the density ionised by channel k. All but w^2 are densities and diffuse.
// With persisting populations coupled to the plasma (couplesTo) the channels are followed by [5 + K] the electrons those states hold (net of
// what they gave back; the time integral of minus their rate added to rho) and then their states. The positive ions are then rho + rho_neg +
// held (rho_h with holes), so trapping does not return an ion to the neutrals. Over a dark gap the held electrons are capped by the sum of
// the states: an electron that leaves them without returning to rho (a trap's slow decay) has recombined, and its ion is a neutral again.
// The states do not move, so diffusion is refused with them.
//
// Dark gap: Strang splitting, half a decay step, a diffusion step, half a decay step. Diffusion is the exact heat kernel: the transverse grid's
// own transform times exp(-D k^2 h) (spatial models), or for a Gaussian column n(r) = n0 exp(-r^2 / w^2) the on-axis factor w^2 / (w^2 + 4 D h)
// with w^2 -> w^2 + 4 D h (1-D). With both decay and diffusion the number of splitting steps doubles until the densities change by less than
// SplitTolerance. The decay is classical RK4 with rate x step <= 0.02; the electron temperature relaxes exactly as exp(-t / tau_eph). With
// coupled populations the electrons, ions, held electrons, temperature and states are one system, integrated by an extrapolated linearly
// implicit Euler method (Numerics/ExtrapolatedEuler.cs), because trapping and release differ by many orders of magnitude.
// The ions that recombine become neutrals again: each depletion is scaled by the share of the positive charge that survives.
//
// Main type:
//   sealed class PlasmaPersistence
//     static PlasmaPersistence Parse(JsonObject ionization)                 null without ionization.persist
//     void Attach(PopulationStore store, string elementId, double lengthM, PlasmaResponse p)
//     void BeginPass(PlasmaResponse p, ITransverseBasis basis, double[] t, double arrivalS, double omega0)    relaxes the stored table
//     double[] Initial(ResponseContext ctx)                                 the state at the start of the window (null on the first pass)
//     void Record(ResponseContext ctx, double[] end)                        the state at the window end of one evaluation
//     void Freeze(IReadOnlyList<double> acceptedZ)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Transverse;

namespace UltrafastEngine.Physics
{
    /// <summary>The plasma density that persists between passes, decaying and diffusing in the dark (see the file header).</summary>
    public sealed class PlasmaPersistence
    {
        internal const int Electrons = 0, Negative = 1, Holes = 2, Energy = 3, Column = 4, Depletion = 5;
        /// <summary>Largest change (relative to the largest density) when the splitting steps of decay and diffusion are doubled.</summary>
        public const double SplitTolerance = 1e-6;
        private const int MaxSplits = 1024;
        private const long MaxSteps = 1000000;
        private const double DarkRateStep = 0.02;   // rate x step of the decay (finer than in the window: one gap spans many e-foldings)
        private const double Floor = 1.0;   // densities below one per cubic metre are zero
        private const double KB = 1.380649e-23;

        public bool ByLabel { get; private set; }
        public string Label { get; private set; }
        /// <summary>persist.darkTimeS: a fixed dark gap between passes (s); NaN: from the lab times of the passes.</summary>
        public double DarkTimeS { get; private set; } = double.NaN;
        /// <summary>ionization.diffusionM2PerS (m^2/s).</summary>
        public double DiffusionM2PerS { get; private set; }
        /// <summary>ionization.diffusionColumnRadiusM: the 1/e radius of the plasma column of a 1-D element at its first pass (NaN: not given).</summary>
        public double ColumnRadiusM { get; private set; } = double.NaN;

        private const string Where = "ionization.persist";
        private static readonly string[] Keys = { "diffusionM2PerS", "diffusionColumnRadiusM" };

        public static PlasmaPersistence Parse(JsonObject spec)
        {
            var v = spec.Has("persist") ? spec["persist"] : null;
            bool on = v != null && !v.IsNull && !(v.Kind == JsonKind.Bool && !v.AsBool());
            if (!on)
            {
                foreach (var key in Keys)
                    if (spec.Has(key)) throw new JsonException("ionization." + key + " acts between passes and needs ionization.persist");
                return null;
            }
            var p = new PlasmaPersistence();
            if (v.Kind == JsonKind.Object)
            {
                var o = v.AsObject();
                foreach (var kv in o)
                    if (kv.Key != "scope" && kv.Key != "label" && kv.Key != "darkTimeS") throw new JsonException(Where + " has no key \"" + kv.Key + "\" (keys: scope, label, darkTimeS)");
                string scope = o.GetString("scope", "element");
                if (scope != "element" && scope != "label") throw new JsonException(Where + ".scope takes \"element\" or \"label\"; got \"" + scope + "\"");
                p.ByLabel = scope == "label";
                p.Label = o.GetString("label", null);
                if (p.ByLabel && string.IsNullOrEmpty(p.Label)) throw new JsonException(Where + " with scope \"label\" needs a label, the same on every element that shares the plasma");
                if (!p.ByLabel && p.Label != null) throw new JsonException(Where + ".label needs scope \"label\"");
                if (o.Has("darkTimeS"))
                {
                    double d = o.GetDouble("darkTimeS", 0);
                    if (!(d >= 0) || double.IsInfinity(d)) throw new JsonException(Where + ".darkTimeS must be a finite number >= 0 (s)");
                    p.DarkTimeS = d;
                }
            }
            else if (v.Kind != JsonKind.Bool) throw new JsonException(Where + " takes true, false or {\"scope\": \"element\" | \"label\", \"label\": name, \"darkTimeS\": seconds}");
            p.DiffusionM2PerS = spec.GetDouble("diffusionM2PerS", 0);
            if (!(p.DiffusionM2PerS >= 0) || double.IsInfinity(p.DiffusionM2PerS)) throw new JsonException("ionization.diffusionM2PerS must be a finite number >= 0 (m^2/s)");
            if (spec.Has("diffusionColumnRadiusM"))
            {
                p.ColumnRadiusM = spec.GetDouble("diffusionColumnRadiusM", 0);
                if (!(p.ColumnRadiusM > 0) || double.IsInfinity(p.ColumnRadiusM)) throw new JsonException("ionization.diffusionColumnRadiusM must be a finite positive length (m)");
                if (p.DiffusionM2PerS == 0) throw new JsonException("ionization.diffusionColumnRadiusM acts with ionization.diffusionM2PerS only");
            }
            return p;
        }

        public string Description => "persists between passes (scope " + (ByLabel ? "label " + Label : "element")
            + (double.IsNaN(DarkTimeS) ? "" : ", dark time " + DarkTimeS.ToString("R", CultureInfo.InvariantCulture) + " s")
            + (DiffusionM2PerS > 0 ? ", diffusion " + DiffusionM2PerS.ToString("R", CultureInfo.InvariantCulture) + " m^2/s" : "") + ")";

        private PopulationStore _store;
        private string _key, _elementId;
        private readonly object _lock = new object();
        // the stored table of the previous pass after the dark gap, per point; the states at the window end of this pass
        private readonly Dictionary<(double, double), (double[] Zeta, double[][] Y, double[] TEnd)> _start = new Dictionary<(double, double), (double[], double[][], double[])>();
        private readonly Dictionary<(double, double), Dictionary<double, (long Order, double[] Y, double TEnd)>> _ends = new Dictionary<(double, double), Dictionary<double, (long, double[], double)>>();
        private long _order;
        private double _length;
        private int _channels, _extra;
        private string _warning;
        /// <summary>The length of one stored state.</summary>
        private int Size => Depletion + _channels + _extra;

        /// <summary>The largest electron density carried into the current pass (the prepared density on the first).</summary>
        internal double PeakInitialM3 { get; private set; }
        internal string Warning => _warning;

        /// <summary>Connects the plasma of element <paramref name="elementId"/> to the store of the execution before it runs.</summary>
        internal void Attach(PopulationStore store, string elementId, double lengthM, PlasmaResponse p)
        {
            _store = store; _elementId = elementId; _length = lengthM; _channels = p.Channels.Count;
            _key = ByLabel ? "plasma-label:" + Label : "plasma-element:" + elementId;
            var names = new[] { "rho", "rho_neg", "rho_hole", "u", "w2" }.Concat(p.Channels.Select(c => "ionised " + c.Name));
            _extra = p.Populations.Count == 0 ? 0 : 1 + p.Populations.Sum(q => q.Model.StateNames.Length);
            if (_extra > 0) names = names.Concat(new[] { "held electrons" }).Concat(p.Populations.SelectMany(q => q.Model.StateNames.Select(s => q.Model.Label + ":" + s)));
            if (ByLabel) foreach (var q in p.Populations) store.Tie(q.Model.Label, _key);
            store.Join(_key, lengthM, names.ToArray());
        }

        /// <summary>Before a pass: takes the stored table of this scope over the dark gap. <paramref name="basis"/> is the transverse grid of a
        /// spatial element (null: 1-D), <paramref name="t"/> the time grid, <paramref name="arrivalS"/> the lab time of its zero at the entrance.</summary>
        internal void BeginPass(PlasmaResponse p, ITransverseBasis basis, double[] t, double arrivalS, double omega0)
        {
            _start.Clear(); _ends.Clear(); _warning = null;
            PeakInitialM3 = p.InitialDensityM3;
            if (basis == null && DiffusionM2PerS > 0 && double.IsNaN(ColumnRadiusM))
                throw new ModelException("element " + _elementId + ": ionization.diffusionM2PerS in a 1-D element needs diffusionColumnRadiusM (the 1/e radius of the plasma column, m): a 1-D density has no transverse shape to diffuse. Give it, or use \"transverse\" on the element.");
            if (basis != null && !double.IsNaN(ColumnRadiusM))
                throw new ModelException("element " + _elementId + ": ionization.diffusionColumnRadiusM acts in 1-D elements only; with \"transverse\" the density diffuses on its own grid. Remove it.");
            if (_store == null) return;
            var points = basis == null ? new[] { (0.0, 0.0) } : Enumerable.Range(0, basis.M).Select(m => (basis.X[m], basis.Y[m])).ToArray();
            double[] zeta = null, tEnd = null;
            var y = new double[points.Length][][];
            for (int m = 0; m < points.Length; m++)
            {
                if (!_store.TryTable(_key, points[m], out var z, out var table, out var end)) return;   // the first pass
                if (zeta == null) { zeta = z; tEnd = end; }
                y[m] = new double[zeta.Length][];
                for (int k = 0; k < zeta.Length; k++)
                {
                    y[m][k] = new double[Size];
                    PopulationStore.Interpolate(z, table, end, zeta[k], y[m][k]);
                }
            }
            double gap = DarkTimeS;
            if (double.IsNaN(gap))
            {
                gap = t[0] + arrivalS - tEnd[0];
                double window = t[t.Length - 1] - t[0];
                if (gap < -1e-9 * window)
                    throw new ModelException(string.Format(CultureInfo.InvariantCulture, "ionization.persist: the passes of element {0} overlap in lab time (gap {1:G4} s): the window is longer than the time between passes. Set persist.darkTimeS to the time between the passes, or shorten the window.", _elementId, gap));
                gap = Math.Max(0, gap);
            }
            if (gap > 0) y = Evolve(p, basis, y, zeta, points, tEnd, t[t.Length - 1], gap, omega0);
            var times = tEnd;
            for (int m = 0; m < points.Length; m++)
            {
                _start[points[m]] = (zeta, y[m], times);
                foreach (var s in y[m]) PeakInitialM3 = Math.Max(PeakInitialM3, s[Electrons]);
            }
        }

        /// <summary>The state at the start of the window at the depth of <paramref name="ctx"/>, or null on the first pass.</summary>
        internal double[] Initial(ResponseContext ctx)
        {
            if (!_start.TryGetValue((ctx.X, ctx.Y), out var t)) return null;
            var y = new double[Size];
            double zeta = ctx.ElementLength > 0 ? Math.Max(0, Math.Min(1, ctx.Z / ctx.ElementLength)) : 0;
            PopulationStore.Interpolate(t.Zeta, t.Y, t.TEnd, zeta, y);
            return y;
        }

        /// <summary>Keeps the state at the window end of one evaluation (the last one at a depth wins). <paramref name="initial"/> carries the
        /// column radius of a 1-D element on: see <see cref="CombinedColumn"/>.</summary>
        internal void Record(ResponseContext ctx, double[] initial, double[] end)
        {
            if (_store == null || ctx.N == 0) return;
            end[Column] = CombinedColumn(initial, end, double.IsNaN(ColumnRadiusM) ? 0 : ColumnRadiusM * ColumnRadiusM);
            lock (_lock)
            {
                if (!_ends.TryGetValue((ctx.X, ctx.Y), out var at)) _ends[(ctx.X, ctx.Y)] = at = new Dictionary<double, (long, double[], double)>();
                at[ctx.Z] = (++_order, end, ctx.T[ctx.N - 1] + ctx.TArrival);
            }
        }

        /// <summary>The squared 1/e radius of a 1-D column at the window end. The electrons carried in (on-axis density rho_c, radius w_c^2,
        /// widened by diffusion) and those born in this window (rho_b, the column radius w_0^2 given) are two Gaussian columns; the one Gaussian
        /// with their summed on-axis density and their summed number per length has w^2 = (rho_c w_c^2 + rho_b w_0^2) / (rho_c + rho_b).
        /// rho_c is the carried density that survives (at most the end density), rho_b what the window added.</summary>
        internal static double CombinedColumn(double[] initial, double[] end, double w0Sq)
        {
            if (initial == null) return w0Sq;
            double carried = Math.Max(0, Math.Min(initial[Electrons], end[Electrons])), born = Math.Max(0, end[Electrons] - initial[Electrons]);
            return carried + born > 0 ? (carried * initial[Column] + born * w0Sq) / (carried + born) : initial[Column];
        }

        /// <summary>At the end of a pass: the states at the accepted step positions become the store's table for the next pass of this scope.</summary>
        internal void Freeze(IReadOnlyList<double> acceptedZ)
        {
            if (_store == null) return;
            lock (_lock)
            {
                foreach (var point in _ends) _store.SetFromEnds(_key, point.Key, point.Value, acceptedZ, _length);
                _ends.Clear();
            }
        }

        // ---- the dark gap ------------------------------------------------------------------------------------------------------------

        private double[][][] Evolve(PlasmaResponse p, ITransverseBasis basis, double[][][] start, double[] zeta, (double, double)[] points, double[] tEnd, double windowEnd, double gap, double omega0)
        {
            var dark = new Dark(p, omega0, windowEnd);
            var depth = zeta.Select(z => z * _length).ToArray();
            double d = DiffusionM2PerS;
            if (basis != null && d > 0 && Math.Sqrt(4 * d * gap) > 0.25 * basis.Extent)
                _warning = string.Format(CultureInfo.InvariantCulture, "element {0}: the diffusion length sqrt(4 D t) = {1:G3} m over the dark gap is not small against the transverse grid ({2:G3} m): the density that reaches the edge is lost (radial) or wraps round (cartesian). Enlarge the grid.", _elementId, Math.Sqrt(4 * d * gap), basis.Extent);
            double[][][] Run(int splits)
            {
                var y = start.Select(a => a.Select(s => (double[])s.Clone()).ToArray()).ToArray();
                double h = gap / splits;
                for (int j = 0; j < splits; j++)
                {
                    double from = j * h;
                    if (d == 0) { Decay(y, dark, depth, points, tEnd, from, h); continue; }
                    Decay(y, dark, depth, points, tEnd, from, 0.5 * h);
                    Diffuse(p, basis, y, d, h);
                    Decay(y, dark, depth, points, tEnd, from + 0.5 * h, 0.5 * h);
                }
                return y;
            }
            var result = Run(1);
            if (d == 0) return result;
            for (int splits = 2; ; splits *= 2)
            {
                var finer = Run(splits);
                double change = 0, peak = 0;
                for (int m = 0; m < finer.Length; m++)
                    for (int k = 0; k < finer[m].Length; k++)
                        for (int q = 0; q < finer[m][k].Length; q++)
                        {
                            if (q == Energy || q == Column) continue;
                            peak = Math.Max(peak, finer[m][k][q]);
                            change = Math.Max(change, Math.Abs(finer[m][k][q] - result[m][k][q]));
                        }
                result = finer;
                if (change <= SplitTolerance * peak) return result;
                if (splits >= MaxSplits)
                {
                    _warning = string.Format(CultureInfo.InvariantCulture, "element {0}: decay and diffusion over the dark gap still change by {1:G2} of the largest density at {2} splitting steps.", _elementId, change / peak, splits);
                    return result;
                }
            }
        }

        private static void Decay(double[][][] y, Dark dark, double[] depth, (double, double)[] points, double[] tEnd, double from, double h)
        {
            for (int m = 0; m < y.Length; m++)
                for (int k = 0; k < y[m].Length; k++)
                    if (dark.Coupled) dark.AdvanceCoupled(y[m][k], tEnd[k], from, h, points[m].Item1, points[m].Item2, depth[k]);
                    else dark.Advance(y[m][k], tEnd[k], from, h);
        }

        private void Diffuse(PlasmaResponse p, ITransverseBasis basis, double[][][] y, double d, double h)
        {
            if (basis == null)
            {
                foreach (var s in y[0])
                {
                    double w2 = s[Column] + 4 * d * h, f = s[Column] / w2;
                    for (int q = 0; q < s.Length; q++) if (q != Column) s[q] *= f;
                    s[Column] = w2;
                }
                return;
            }
            int points = basis.M, depths = y[0].Length, states = y[0][0].Length, n = depths * states;
            var data = new Complex[points * n];
            for (int m = 0; m < points; m++)
                for (int k = 0; k < depths; k++)
                    for (int q = 0; q < states; q++) data[m * n + k * states + q] = y[m][k][q];
            basis.ToK(data, n);
            for (int m = 0; m < points; m++)
            {
                double f = Math.Exp(-d * basis.K2[m] * h);
                for (int i = 0; i < n; i++) data[m * n + i] *= f;
            }
            basis.ToSpace(data, n);
            for (int m = 0; m < points; m++)
                for (int k = 0; k < depths; k++)
                    for (int q = 0; q < states; q++)
                    {
                        double v = Math.Max(0, data[m * n + k * states + q].Real);
                        if (q >= Depletion && p.Channels[q - Depletion].Parent < 0) v = Math.Min(v, p.Channels[q - Depletion].DensityM3);
                        y[m][k][q] = v;
                    }
        }

        /// <summary>The rate equations with the light off (no ionisation, no avalanche) for (rho, rho_neg, rho_h), one point and depth at a time.</summary>
        private sealed class Dark
        {
            private readonly PlasmaResponse _p;
            private readonly StateRateEvaluator _hooks;
            private readonly double[] _t = new double[2], _tLab = new double[2];
            private readonly double _windowEnd;
            private readonly bool _readsTime;
            private readonly PopulationRun[] _pops;
            private readonly int _popStates;

            public bool Coupled => _pops != null;

            public Dark(PlasmaResponse p, double omega0, double windowEnd)
            {
                _p = p; _windowEnd = windowEnd;
                if (p.Populations.Count > 0)
                {
                    var dummy = new ResponseContext { T = new double[2], TLab = new double[2], Intensity = new double[2], Omega0 = omega0, N0 = p.N0 };
                    _pops = p.Populations.Select(q => q.NewRun(dummy, 0)).ToArray();
                    _popStates = _pops.Sum(q => q.StateCount);
                    _readsTime = p.Populations.Any(q => q.Model.AllExpressions().Any(e => e != null && (e.UsedVariables.Contains("t") || e.UsedVariables.Contains("t_lab"))));
                }
                if (p.Hooks == null || p.Hooks.IsEmpty) return;
                var ctx = new ResponseContext { T = _t, TLab = _tLab, Intensity = new double[2], Omega0 = omega0, N0 = p.N0 };
                _hooks = p.Hooks.NewEvaluator(p, ctx, p.N0, p.AvalancheCrossSection(omega0, p.N0), p.MeanEnergyJ);
                _readsTime |= p.Hooks.Recombination.Concat(p.Hooks.CollisionRate).Any(r => r.Expr != null && (r.Expr.UsedVariables.Contains("t") || r.Expr.UsedVariables.Contains("t_lab")));
            }

            private static double Loss(double r, double tau) => double.IsInfinity(tau) ? 0 : r / tau;

            private double Pair(double s, double tEnd, double[] y, double nLeft, double te)
            {
                double r = y[0], pos = _p.Holes ? y[2] : r + y[1];
                if (_hooks == null) return Loss(r, _p.RecombinationTimeS) + _p.RecombinationBetaM3PerS * r * pos;
                _t[0] = _t[1] = _windowEnd + s; _tLab[0] = _tLab[1] = tEnd + s;
                _hooks.Electrons(te, _p.CollisionTimeS);
                if (_hooks.HasCollisionRate) _hooks.Electrons(te, 1 / _hooks.CollisionRate(0, 0, r, 0, 1 / _p.CollisionTimeS));
                return _hooks.Recombination(0, 0, r, 0, nLeft, y[1], _p.Holes ? y[2] : double.NaN);
            }

            private void Rates(double s, double tEnd, double[] y, double nLeft, double te, double[] dy)
            {
                double r = y[0], rn = y[1], pair = Pair(s, tEnd, y, nLeft, te);
                dy[0] = -pair - _p.AttachmentRatePerS * r - (_p.Holes ? Loss(r, _p.ElectronTrappingTimeS) : 0);
                dy[1] = _p.AttachmentRatePerS * r - _p.IonIonRecombinationM3PerS * rn * (r + rn);
                dy[2] = _p.Holes ? -pair - Loss(y[2], _p.HoleTrappingTimeS) : 0;
            }

            /// <summary><see cref="Advance"/> with coupled populations: electrons, negative ions, holes, held electrons, the electrons' excess
            /// temperature and the states as one stiff system. A state's rate added to rho moves electrons between the gas and the states; an
            /// electron a state takes carries its (3/2) k_B Te with it, one it gives back arrives at the birth temperature.</summary>
            public void AdvanceCoupled(double[] state, double tEnd, double from, double h, double x, double yPos, double z)
            {
                const int Held = 3;
                var t = _p.ElectronTemperature;
                int theta = t != null ? 4 : -1, first = t != null ? 5 : 4, channels = _p.Channels.Count;
                var v = new double[first + _popStates];
                v[0] = state[Electrons]; v[1] = state[Negative]; v[2] = _p.Holes ? state[Holes] : 0; v[Held] = state[Depletion + channels];
                Array.Copy(state, Depletion + channels + 1, v, first, _popStates);
                double tl = t?.LatticeTemperatureK ?? 0;
                if (theta >= 0) v[theta] = v[0] > 0 ? Math.Max(0, state[Energy] / (1.5 * KB * v[0]) - tl) : 0;
                double pos0 = _p.Holes ? v[2] : v[0] + v[1] + v[Held];
                double nLeft = 0;
                for (int k = 0; k < channels; k++) if (_p.Channels[k].Parent < 0) nLeft += Math.Max(0, _p.Channels[k].DensityM3 - state[Depletion + k]);

                void Rate(double s, double[] a, double[] da)
                {
                    double r = a[0], rn = a[1], te = theta >= 0 ? tl + a[theta] : 0;
                    double pair = Pair(s, tEnd, a, nLeft, te);
                    double add = 0;
                    for (int i = 0, off = first; i < _pops.Length; off += _pops[i].StateCount, i++)
                        add += _pops[i].DarkDerivative(a, off, r, _windowEnd + s, tEnd + s, x, yPos, z, da);
                    da[0] = -pair - _p.AttachmentRatePerS * r - (_p.Holes ? Loss(r, _p.ElectronTrappingTimeS) : 0) + add;
                    da[1] = _p.AttachmentRatePerS * r - _p.IonIonRecombinationM3PerS * rn * (r + rn);
                    da[2] = _p.Holes ? -pair - Loss(a[2], _p.HoleTrappingTimeS) : 0;
                    da[Held] = -add;
                    if (theta >= 0)
                    {
                        double released = Math.Max(0, add);
                        da[theta] = -a[theta] / t.ElectronPhononTimeS - (released > 0 ? released / Math.Max(r, Floor) * (a[theta] - (t.BirthTemperatureK - tl)) : 0);
                    }
                }

                var floor = new double[v.Length];
                double scale = 0;
                for (int q = 0; q < v.Length; q++) if (q != theta) scale = Math.Max(scale, Math.Abs(v[q]));
                for (int q = 0; q < v.Length; q++) floor[q] = Math.Max(Floor, 1e-12 * scale);
                if (theta >= 0) floor[theta] = Math.Max(tl, v[theta]);
                if (!ExtrapolatedEuler.Integrate(Rate, v, from, from + h, _readsTime ? h / 100 : double.PositiveInfinity, floor,
                    a => { for (int q = 0; q < 3; q++) a[q] = Math.Max(0, a[q]); }, (int)MaxSteps))
                    throw new ModelException("ionization.persist: the decay of the plasma and its coupled populations over the dark gap needs more than " + MaxSteps + " steps (rates that oscillate or jump). Shorten persist.darkTimeS or simplify the rates.");
                // An electron that leaves the states without returning to rho (a trap's slow decay) has recombined with its ion: the
                // electrons held cannot exceed what the states hold, and the ions of the rest are neutrals again (with holes the holes count).
                double inStates = 0;
                for (int q = first; q < v.Length; q++) inStates += Math.Max(0, v[q]);
                v[Held] = Math.Max(0, Math.Min(v[Held], inStates));
                double pos1 = _p.Holes ? v[2] : v[0] + v[1] + v[Held];
                // every ion that recombines is a neutral again; an ion whose electron a state holds stays ionised
                if (pos0 > 0 && pos1 < pos0) for (int k = 0; k < channels; k++) state[Depletion + k] *= Math.Max(0, pos1) / pos0;
                state[Electrons] = v[0]; state[Negative] = v[1]; state[Holes] = v[2]; state[Depletion + channels] = v[Held];
                Array.Copy(v, first, state, Depletion + channels + 1, _popStates);
                if (theta >= 0) state[Energy] = 1.5 * KB * v[0] * (tl + v[theta]);
            }

            /// <summary>Advances one stored state over [from, from + h] seconds after the end of the window that left it.</summary>
            public void Advance(double[] state, double tEnd, double from, double h)
            {
                var y = new[] { state[Electrons], state[Negative], _p.Holes ? state[Holes] : 0 };
                double pos0 = _p.Holes ? y[2] : y[0] + y[1];
                var t = _p.ElectronTemperature;
                double tl = t?.LatticeTemperatureK ?? 0, te0 = t != null && y[0] > 0 ? Math.Max(tl, state[Energy] / (1.5 * KB * y[0])) : tl;
                double Te(double s) => t == null ? 0 : tl + (te0 - tl) * Math.Exp(-(s - from) / t.ElectronPhononTimeS);
                double nLeft = 0;
                for (int k = 0; k < _p.Channels.Count; k++) if (_p.Channels[k].Parent < 0) nLeft += Math.Max(0, _p.Channels[k].DensityM3 - state[Depletion + k]);
                var k1 = new double[3]; var k2 = new double[3]; var k3 = new double[3]; var k4 = new double[3]; var tmp = new double[3];
                double s0 = from, to = from + h; long steps = 0;
                while (s0 < to && (y[0] > 0 || y[1] > 0 || y[2] > 0))
                {
                    double r = y[0], rn = y[1], rh = y[2], pos = _p.Holes ? rh : r + rn;
                    Rates(s0, tEnd, y, nLeft, Te(s0), k1);
                    // a bound of the fastest rate of the densities that are present
                    double rate = _p.IonIonRecombinationM3PerS * (r + 2 * rn);
                    if (r > 0)
                    {
                        rate += _p.AttachmentRatePerS + (_p.Holes ? Loss(1, _p.ElectronTrappingTimeS) : 0);
                        if (_hooks == null) rate += Loss(1, _p.RecombinationTimeS) + _p.RecombinationBetaM3PerS * (pos + r);
                        else
                        {
                            double pair = Pair(s0, tEnd, y, nLeft, Te(s0)), dr = r * 1e-6;
                            y[0] = r + dr; double more = Pair(s0, tEnd, y, nLeft, Te(s0)); y[0] = r;
                            rate += Math.Abs(more - pair) / dr + Math.Abs(pair) / r;
                        }
                    }
                    if (_p.Holes && rh > 0) rate += Loss(1, _p.HoleTrappingTimeS) + _p.RecombinationBetaM3PerS * r;
                    double step = to - s0;
                    if (rate * step > DarkRateStep) step = DarkRateStep / rate;
                    if (_readsTime) step = Math.Min(step, h / 100);
                    for (int q = 0; q < 3; q++) tmp[q] = y[q] + 0.5 * step * k1[q];
                    Rates(s0 + 0.5 * step, tEnd, tmp, nLeft, Te(s0 + 0.5 * step), k2);
                    for (int q = 0; q < 3; q++) tmp[q] = y[q] + 0.5 * step * k2[q];
                    Rates(s0 + 0.5 * step, tEnd, tmp, nLeft, Te(s0 + 0.5 * step), k3);
                    for (int q = 0; q < 3; q++) tmp[q] = y[q] + step * k3[q];
                    Rates(s0 + step, tEnd, tmp, nLeft, Te(s0 + step), k4);
                    for (int q = 0; q < 3; q++)
                    {
                        y[q] += step / 6 * (k1[q] + 2 * k2[q] + 2 * k3[q] + k4[q]);
                        if (!(y[q] >= Floor)) y[q] = 0;
                    }
                    s0 = step >= to - s0 ? to : s0 + step;
                    if (++steps > MaxSteps)
                        throw new ModelException("ionization.persist: the decay over the dark gap needs more than " + MaxSteps + " RK4 steps (a recombination rule far faster than the gap). Shorten persist.darkTimeS or slow the rule.");
                }
                double pos1 = _p.Holes ? y[2] : y[0] + y[1];
                // every ion that recombines is a neutral again
                if (pos0 > 0 && pos1 < pos0) for (int k = 0; k < _p.Channels.Count; k++) state[Depletion + k] *= pos1 / pos0;
                state[Electrons] = y[0]; state[Negative] = y[1]; state[Holes] = y[2];
                if (t != null) state[Energy] = 1.5 * KB * y[0] * Te(to);
            }
        }
    }
}
