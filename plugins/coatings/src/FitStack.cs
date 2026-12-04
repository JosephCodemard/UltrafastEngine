// FitStack.cs -- reverse engineering of a multilayer from its measured reflectance and GDD, as an ensemble of stacks with the spread of the
// Level 1 nonlinear coefficient gamma_c(lambda) = n2 Leff(lambda) (coatings plugin, WP K10).
//
//   coatings.fit_stack  {measured: {wavelengthsM, reflectance?, gddFs2?, groupDelayFs?, reflectanceSigma = 0.005, gddSigmaFs2 = 20, groupDelaySigmaFs = 2},
//                        instrument: {resolutionM, windowFs, smoothingM}, family = "chirped" | "free", H, L, incident, substrate, aoiDeg = 0, pol = "s",
//                        chirped: layers (count or [min, max]), matchingPairs = 0, arLayers = 0, arQwot, bounds {lambdaStartM, lambdaEndM, chirpQuadraticFraction,
//                                 couplingStart, couplingEnd: [lo, hi]};  free: stack (the starting design),
//                        starts = 24, seed = 1, maxIterations = 25, refine = true, refineIterations = 12, thicknessPriorRel = 0.05, rml = true,
//                        minLayerM = 10e-9, minLayerWeight = 10, ensembleDeltaChi2 (default p + 3 sqrt(2 p)), carrierWavelengthM (default band centre),
//                        outputWavelengthsM (default the measured grid), n2M2PerW {layer or material name: n2}, relativeThreshold {material: damage threshold, relative}}
//                       -> members[] (stack, chi2, curves, n2LeffM3PerW, peak enhancement, damage-limiting layer, penetration), ensemble (rule, threshold),
//                          gamma (mean / std / min / max / percentiles of n2 Leff on the output axis), gammaTable {wavelengthsNm, n2LeffM3PerW} (ensemble median).
//
// Method. The objective is chi2 = sum ((R_e - R_d) / sigma_R)^2 + sum ((GDD_e - GDD_d) / sigma_GDD)^2 [+ group delay with its constant offset profiled out],
// with R_e, GDD_e what the instrument would report for the candidate (Measurement.Process: the spectrophotometer slit and the interferometer window of
// emulate_measurement), so ripple the instrument cannot resolve is never fitted. Added to it: a soft penalty on layers thinner than minLayerM and, in the
// free-thickness stage, the manufacturability prior ((d - d_prior) / (thicknessPriorRel d_ref))^2. Stage 1 (family "chirped"): the chirp law of the K6
// generator (Bragg wavelength at the first and last pair, quadratic fraction, H share of the period at both ends) for a layer count drawn from the range,
// by a bounded Levenberg-Marquardt from a random start. Stage 2 (refine): every thickness free, from the stage-1 design. Ensemble: one member per start;
// with rml (after randomised maximum likelihood, Oliver et al. 1996; Bardsley et al., SIAM J. Sci. Comput. 36, A1895, 2014) the stage-2 problem of each member
// has its prior mean and its data perturbed by draws of their own sigmas, so the members spread over the stacks the data allow instead of one optimum. The
// prior mean is each member's own stage-1 design (fitted to the same data), so this is a heuristic spread, not exact posterior samples.
// A member is accepted when chi2 (original data, no prior) <= chi2_min + s^2 Delta, s^2 = max(1, chi2_min / (N - p)) (the usual rescaling when the model
// cannot reach the noise) and Delta = p + 3 sqrt(2 p) (p free parameters: for a linear Gaussian problem posterior samples have chi2 - chi2_min ~ chi2_p).
// The quantity of interest is gamma_c and its spread, not the layers: the inverse problem is not unique.
//
// Main classes
//   FitStack            static: Run(req) -> JSON.
//   FastStack           r(omega) of a fixed layer sequence for changing thicknesses (indices precomputed on the grid; the core's Abeles matrices).
//   BoundedLm           small Levenberg-Marquardt with box bounds and forward-difference Jacobians.
// The fitting plugin's estimators are not used: a plugin does not reference another plugin (the coatings folder must load without fitting).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    /// <summary>The complex reflection of a fixed sequence of layer materials on a fixed omega grid, for any thicknesses (same matrices as <see cref="ThinFilmFields.Solve"/>).</summary>
    internal sealed class FastStack
    {
        private readonly int _nw, _nl; private readonly bool _p;
        private readonly Complex[] _eta0, _etaS; private readonly Complex[][] _eta, _beta;   // per layer, per omega: admittance and k0 N cos(theta)

        public FastStack(Material incident, Material substrate, IReadOnlyList<Material> layers, double[] omega, double thetaRad, bool p)
        {
            _nw = omega.Length; _nl = layers.Count; _p = p;
            _eta0 = new Complex[_nw]; _etaS = new Complex[_nw]; _eta = new Complex[_nl][]; _beta = new Complex[_nl][];
            var cache = new Dictionary<Material, (Complex[] eta, Complex[] beta)>();
            var xi = new double[_nw];
            for (int i = 0; i < _nw; i++)
            {
                double w = omega[i]; xi[i] = incident.IndexAt(w) * Math.Sin(thetaRad);
                var n0 = ThinFilm.ComplexIndex(incident, w); var ns = ThinFilm.ComplexIndex(substrate, w);
                var c0 = ThinFilm.CosTheta(n0, xi[i]); var cs = ThinFilm.CosTheta(ns, xi[i]);
                _eta0[i] = p ? n0 / c0 : n0 * c0; _etaS[i] = p ? ns / cs : ns * cs;
            }
            for (int j = 0; j < _nl; j++)
            {
                var m = layers[j];
                if (!cache.TryGetValue(m, out var v))
                {
                    v = (new Complex[_nw], new Complex[_nw]);
                    for (int i = 0; i < _nw; i++)
                    {
                        double w = omega[i]; var nj = ThinFilm.ComplexIndex(m, w); var cj = ThinFilm.CosTheta(nj, xi[i]);
                        v.eta[i] = p ? nj / cj : nj * cj; v.beta[i] = w / PhysicalConstants.SpeedOfLightMPerS * nj * cj;
                    }
                    cache[m] = v;
                }
                _eta[j] = v.eta; _beta[j] = v.beta;
            }
        }

        public int Layers => _nl;

        /// <summary>r on the grid and R = |r|^2 for thicknesses <paramref name="d"/> (m).</summary>
        public void Reflect(double[] d, Complex[] r, double[] R)
        {
            var I = Complex.ImaginaryOne;
            for (int i = 0; i < _nw; i++)
            {
                Complex m11 = 1, m12 = 0, m21 = 0, m22 = 1;
                for (int j = 0; j < _nl; j++)
                {
                    var del = _beta[j][i] * d[j]; var eta = _eta[j][i];
                    var cd = Complex.Cos(del); var sd = Complex.Sin(del);
                    Complex a12 = -I * sd / eta, a21 = -I * eta * sd;
                    var t11 = m11 * cd + m12 * a21; var t12 = m11 * a12 + m12 * cd;
                    var t21 = m21 * cd + m22 * a21; var t22 = m21 * a12 + m22 * cd;
                    m11 = t11; m12 = t12; m21 = t21; m22 = t22;
                }
                var B = m11 + m12 * _etaS[i]; var Cc = m21 + m22 * _etaS[i];
                r[i] = (_eta0[i] * B - Cc) / (_eta0[i] * B + Cc);
                R[i] = r[i].Real * r[i].Real + r[i].Imaginary * r[i].Imaginary;
            }
        }
    }

    /// <summary>Levenberg-Marquardt on scaled variables inside a box; forward-difference Jacobian. Deterministic.</summary>
    internal static class BoundedLm
    {
        public static (double[] x, double cost, int iterations) Minimise(Func<double[], double[]> res, double[] x0, double[] lo, double[] hi, double[] scale, int maxIt, double tol = 1e-6)
        {
            int n = x0.Length; var x = (double[])x0.Clone();
            for (int a = 0; a < n; a++) x[a] = Math.Max(lo[a], Math.Min(hi[a], x[a]));
            var r = res(x); double cost = Sum2(r); double lambda = 1e-2; int it;
            for (it = 1; it <= maxIt; it++)
            {
                int m = r.Length; var J = new double[m, n];
                for (int a = 0; a < n; a++)
                {
                    double h = 1e-4 * scale[a]; var xp = (double[])x.Clone();
                    if (xp[a] + h > hi[a]) h = -h;
                    xp[a] += h; var rp = res(xp);
                    if (rp.Length != m) continue;                                             // a failed probe: no derivative in this direction
                    for (int k = 0; k < m; k++) J[k, a] = (rp[k] - r[k]) / h * scale[a];    // derivative in scaled units
                }
                var JtJ = new double[n, n]; var g = new double[n];
                for (int a = 0; a < n; a++)
                {
                    double s = 0; for (int k = 0; k < m; k++) s += J[k, a] * r[k]; g[a] = s;
                    for (int b = a; b < n; b++) { double t = 0; for (int k = 0; k < m; k++) t += J[k, a] * J[k, b]; JtJ[a, b] = t; JtJ[b, a] = t; }
                }
                bool improved = false, done = false;
                for (int tries = 0; tries < 10; tries++)
                {
                    var A = (double[,])JtJ.Clone();
                    for (int a = 0; a < n; a++) A[a, a] += lambda * Math.Max(JtJ[a, a], 1e-12);
                    var dlt = Solve(A, g.Select(v => -v).ToArray());
                    if (dlt == null) { lambda *= 10; continue; }
                    var xt = new double[n];
                    for (int a = 0; a < n; a++) xt[a] = Math.Max(lo[a], Math.Min(hi[a], x[a] + dlt[a] * scale[a]));
                    var rt = res(xt); double ct = Sum2(rt);
                    if (ct < cost && (rt.Length == r.Length || cost >= 1e11))     // a candidate of another length is a failed evaluation, unless the start itself failed
                    {
                        double rel = (cost - ct) / Math.Max(1e-300, cost);
                        x = xt; r = rt; cost = ct; lambda = Math.Max(1e-9, lambda / 3); improved = true;
                        if (rel < tol) done = true;
                        break;
                    }
                    lambda *= 4;
                }
                if (!improved || done) break;
            }
            return (x, cost, Math.Min(it, maxIt));
        }

        public static double Sum2(double[] r) { double s = 0; foreach (var v in r) s += v * v; return s; }

        private static double[] Solve(double[,] A, double[] b)
        {
            int n = b.Length; var M = (double[,])A.Clone(); var y = (double[])b.Clone();
            for (int c = 0; c < n; c++)
            {
                int piv = c; for (int k = c + 1; k < n; k++) if (Math.Abs(M[k, c]) > Math.Abs(M[piv, c])) piv = k;
                if (Math.Abs(M[piv, c]) < 1e-300) return null;
                if (piv != c) { for (int k = 0; k < n; k++) { var t = M[c, k]; M[c, k] = M[piv, k]; M[piv, k] = t; } var tb = y[c]; y[c] = y[piv]; y[piv] = tb; }
                for (int k = c + 1; k < n; k++)
                {
                    double f = M[k, c] / M[c, c]; if (f == 0) continue;
                    for (int q = c; q < n; q++) M[k, q] -= f * M[c, q];
                    y[k] -= f * y[c];
                }
            }
            var x = new double[n];
            for (int c = n - 1; c >= 0; c--) { double s = y[c]; for (int k = c + 1; k < n; k++) s -= M[c, k] * x[k]; x[c] = s / M[c, c]; }
            return x.Any(v => double.IsNaN(v) || double.IsInfinity(v)) ? null : x;
        }
    }

    public static class FitStack
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private static readonly string[] ChirpNames = { "lambdaStartM", "lambdaEndM", "chirpQuadraticFraction", "couplingStart", "couplingEnd" };

        private sealed class Data
        {
            public double[] Wl, R, Gdd, Gd; public double SigR, SigGdd, SigGd;
            public int Count => (R?.Length ?? 0) + (Gdd?.Length ?? 0) + (Gd?.Length ?? 0);
        }

        private sealed class Member
        {
            public int Start, LayerCount; public double Chi2, Chi2Stage1; public double[] Chirp; public List<Seg> Segs; public double[] D;
            public double[] RModel, GddModel, GdModel; public bool Accepted; public int Iterations;
        }

        public static JsonObject Run(JsonObject req)
        {
            var meas = req.GetObject("measured") ?? throw new JsonException("coatings.fit_stack needs measured {wavelengthsM, reflectance and / or gddFs2}.");
            var data = new Data
            {
                Wl = meas.GetDoubleArray("wavelengthsM") ?? throw new JsonException("coatings.fit_stack: measured.wavelengthsM (m) is missing."),
                R = meas.GetDoubleArray("reflectance"), Gdd = meas.GetDoubleArray("gddFs2"), Gd = meas.GetDoubleArray("groupDelayFs"),
                SigR = meas.GetDouble("reflectanceSigma", 0.005), SigGdd = meas.GetDouble("gddSigmaFs2", 20), SigGd = meas.GetDouble("groupDelaySigmaFs", 2)
            };
            if (data.Wl.Length < 8) throw new JsonException("coatings.fit_stack: measured.wavelengthsM needs at least 8 points.");
            foreach (var (a, nm) in new[] { (data.R, "reflectance"), (data.Gdd, "gddFs2"), (data.Gd, "groupDelayFs") })
                if (a != null && a.Length != data.Wl.Length) throw new JsonException("coatings.fit_stack: measured." + nm + " must have one value per wavelength (" + data.Wl.Length + ").");
            if (data.R == null && data.Gdd == null && data.Gd == null) throw new JsonException("coatings.fit_stack: give measured.reflectance, measured.gddFs2 or measured.groupDelayFs.");
            if (!(data.SigR > 0 && data.SigGdd > 0 && data.SigGd > 0)) throw new JsonException("coatings.fit_stack: the sigmas (reflectanceSigma, gddSigmaFs2, groupDelaySigmaFs) must be > 0.");

            var ins = req.GetObject("instrument") ?? new JsonObject();
            var spec = new MeasurementSpec { ResolutionM = ins.GetDouble("resolutionM", 0), WindowS = ins.GetDouble("windowFs", 0) * 1e-15, SmoothingM = ins.GetDouble("smoothingM", 0) };
            var grid = Measurement.MakeGrid(data.Wl, spec);
            var ctx = DesignContext.From(req);
            string family = req.GetString("family", "chirped").ToLowerInvariant();
            if (family != "chirped" && family != "free") throw new JsonException("coatings.fit_stack: family must be \"chirped\" or \"free\".");
            int starts = req.GetInt("starts", 24); ulong seed = (ulong)Math.Max(0, req.GetInt("seed", 1));
            int maxIt = req.GetInt("maxIterations", 25), refIt = req.GetInt("refineIterations", 12);
            bool refine = family == "free" || req.GetBool("refine", true), rml = req.GetBool("rml", true);
            double prior = req.GetDouble("thicknessPriorRel", 0.05), dMin = req.GetDouble("minLayerM", 10e-9), wMin = req.GetDouble("minLayerWeight", 10);
            if (starts < 1 || starts > 512) throw new JsonException("coatings.fit_stack: starts must be 1 to 512.");
            if (!(prior > 0)) throw new JsonException("coatings.fit_stack: thicknessPriorRel must be > 0 (relative standard deviation of the manufacturability prior).");
            double lmin = data.Wl.Min(), lmax = data.Wl.Max();
            double carrier = req.GetDouble("carrierWavelengthM", 0.5 * (lmin + lmax));
            var outWl = req.GetDoubleArray("outputWavelengthsM") ?? data.Wl;

            // family set-up
            int lcMin = 0, lcMax = 0; double[] bLo = null, bHi = null; Design.ChirpSpec baseSpec = null; List<Seg> freeSegs = null;
            if (family == "chirped")
            {
                var lv = req.Has("layers") ? req["layers"] : throw new JsonException("coatings.fit_stack (family chirped) needs layers: a count or [min, max].");
                if (lv.Kind == JsonKind.Array) { var a = lv.AsDoubleArray(); if (a.Length != 2) throw new JsonException("layers: give [min, max]."); lcMin = (int)a[0]; lcMax = (int)a[1]; }
                else lcMin = lcMax = lv.AsInt();
                if (lcMin < 2 || lcMax < lcMin) throw new JsonException("coatings.fit_stack: layers must be >= 2 and min <= max.");
                var chirpReq = new JsonObject().Set("lambdaStartM", lmin).Set("lambdaEndM", lmax).Set("layers", lcMin).Set("law", "quadratic")
                    .Set("matchingPairs", req.GetInt("matchingPairs", 0)).Set("arLayers", req.GetInt("arLayers", 0));
                if (req.Has("arQwot")) chirpReq.Set("arQwot", req["arQwot"]);
                baseSpec = Design.ReadChirp(chirpReq, true);
                double span = lmax - lmin;
                var defLo = new[] { 0.85 * lmin, lmax - 0.3 * span, -0.9, 0.15, 0.15 };
                var defHi = new[] { lmin + 0.3 * span, 1.15 * lmax, 0.9, 0.85, 0.85 };
                var bounds = req.GetObject("bounds") ?? new JsonObject();
                bLo = new double[5]; bHi = new double[5];
                for (int k = 0; k < 5; k++)
                {
                    var b = bounds.GetDoubleArray(ChirpNames[k]);
                    if (b != null && b.Length != 2) throw new JsonException("coatings.fit_stack: bounds." + ChirpNames[k] + " must be [lo, hi].");
                    bLo[k] = b != null ? b[0] : defLo[k]; bHi[k] = b != null ? b[1] : defHi[k];
                    if (!(bHi[k] >= bLo[k])) throw new JsonException("coatings.fit_stack: bounds." + ChirpNames[k] + " must be [lo, hi] with lo <= hi.");
                }
                if (bLo[2] < -1 || bHi[2] > 1) throw new JsonException("bounds.chirpQuadraticFraction must lie in [-1, 1] (the chirp law stays monotonic).");
                if (bLo[3] <= 0 || bHi[3] >= 1 || bLo[4] <= 0 || bHi[4] >= 1) throw new JsonException("bounds.couplingStart and couplingEnd must lie in (0, 1) (the H share of the period's phase).");
            }
            else
            {
                var so = req.GetObject("stack") ?? throw new JsonException("coatings.fit_stack (family free) needs stack: the starting design.");
                var st = Stack.FromJson(so);
                var lay = so.GetArray("layers");
                freeSegs = new List<Seg>();
                for (int j = 0; j < st.Layers.Count; j++)
                {
                    var lo = lay != null && j < lay.Count ? lay[j].AsObject() : null;
                    freeSegs.Add(new Seg { Name = st.LayerNames[j], Spec = lo != null && lo.Has("material") ? lo["material"] : (JsonValue)st.LayerNames[j], Mat = st.Layers[j].Material, D = st.Layers[j].ThicknessM });
                }
                ctx.Incident = st.Incident; ctx.Substrate = st.Substrate;
                if (so.Has("incident")) ctx.IncSpec = so["incident"];
                if (so.Has("substrate")) ctx.SubSpec = so["substrate"];
            }

            // one start
            Member RunStart(int k)
            {
                var rng = new NormalSource(seed * 7919UL + (ulong)k + 1);
                double U() { double z = rng.Normal(); return 0.5 * (1 + Erf(z / Math.Sqrt(2))); }   // uniform (0, 1) from a normal draw
                var m = new Member { Start = k };
                List<Seg> segs;
                if (family == "chirped")
                {
                    int lc = lcMin + (int)Math.Min(lcMax - lcMin, Math.Floor(U() * (lcMax - lcMin + 1)));
                    var sp = Clone(baseSpec); sp.Layers = lc;
                    var p0 = Enumerable.Range(0, 5).Select(i => bLo[i] + (bHi[i] - bLo[i]) * U()).ToArray();
                    Func<double[], List<Seg>> build = th => { var s = Clone(sp); s.LStart = th[0]; s.LEnd = th[1]; s.QuadFraction = th[2]; s.CouplingStart = th[3]; s.CouplingEnd = th[4]; return Design.ChirpedSegments(ctx, s); };
                    segs = build(p0);
                    var fs = new FastStack(ctx.Incident, ctx.Substrate, segs.Select(g => g.Mat).ToList(), grid.Omega, ctx.AoiRad, ctx.PolP);
                    Func<double[], double[]> res1 = th =>
                    {
                        List<Seg> sg; try { sg = build(th); } catch (JsonException) { return null; }
                        if (sg.Count != fs.Layers) return null;
                        return Residuals(fs, grid, sg.Select(g => g.D).ToArray(), data, null, null, 0, dMin, wMin, out _);
                    };
                    var sc = Enumerable.Range(0, 5).Select(i => Math.Max(1e-12, bHi[i] - bLo[i])).ToArray();
                    var (th1, c1, it1) = BoundedLm.Minimise(Guard(res1), p0, bLo, bHi, sc, maxIt);
                    m.Chirp = th1; segs = build(th1); m.Chi2Stage1 = c1; m.Iterations = it1;
                }
                else segs = freeSegs.Select(g => new Seg { Name = g.Name, Spec = g.Spec, Mat = g.Mat, D = g.D }).ToList();
                m.LayerCount = segs.Count;
                var dRef = segs.Select(g => g.D).ToArray();
                var d = (double[])dRef.Clone();
                var fsR = new FastStack(ctx.Incident, ctx.Substrate, segs.Select(g => g.Mat).ToList(), grid.Omega, ctx.AoiRad, ctx.PolP);
                if (refine)
                {
                    int nl = d.Length;
                    var dPrior = (double[])dRef.Clone();
                    Data dat = data;
                    if (rml)
                    {
                        for (int j = 0; j < nl; j++) dPrior[j] = dRef[j] * (1 + prior * rng.Normal());
                        dat = new Data
                        {
                            Wl = data.Wl, SigR = data.SigR, SigGdd = data.SigGdd, SigGd = data.SigGd,
                            R = data.R?.Select(v => v + data.SigR * rng.Normal()).ToArray(), Gdd = data.Gdd?.Select(v => v + data.SigGdd * rng.Normal()).ToArray(),
                            Gd = data.Gd?.Select(v => v + data.SigGd * rng.Normal()).ToArray()
                        };
                    }
                    if (family == "free" && k > 0) for (int j = 0; j < nl; j++) d[j] = dRef[j] * (1 + prior * rng.Normal());   // multistart around the design
                    var lo = dRef.Select(v => 1e-9).ToArray(); var hi = dRef.Select(v => Math.Max(3 * v, 50e-9)).ToArray();
                    var sc = dRef.Select(v => Math.Max(prior * v, 1e-9)).ToArray();
                    Func<double[], double[]> res2 = x => Residuals(fsR, grid, x, dat, dPrior, dRef, prior, dMin, wMin, out _);
                    var (x2, _, it2) = BoundedLm.Minimise(Guard(res2), d, lo, hi, sc, refIt);
                    d = x2; m.Iterations += it2;
                }
                for (int j = 0; j < segs.Count; j++) segs[j].D = d[j];
                m.Segs = segs; m.D = d;
                var rr = Residuals(fsR, grid, d, data, null, null, 0, 0, 0, out var curves);
                m.Chi2 = BoundedLm.Sum2(rr); m.RModel = curves.ReflectanceMeasured; m.GddModel = curves.GddMeasuredS2; m.GdModel = curves.GdMeasuredS;
                return m;
            }

            var members = new Member[starts];
            Parallel.For(0, starts, k => members[k] = RunStart(k));

            // acceptance
            var finite = members.Where(m => m.Chi2 < 1e11).ToList();
            if (finite.Count == 0) throw new JsonException("coatings.fit_stack: no start gave a valid stack (every candidate failed); widen bounds or check the materials and aoiDeg.");
            int pFree = (refine ? (int)Math.Round(finite.Average(m => m.LayerCount)) : 5) + (data.Gd != null ? 1 : 0);   // + the profiled group-delay offset
            int N = data.Count;
            double chiMin = members.Min(m => m.Chi2);
            double s2 = Math.Max(1, chiMin / Math.Max(1, N - pFree));
            double delta = req.GetDouble("ensembleDeltaChi2", pFree + 3 * Math.Sqrt(2.0 * pFree));
            double threshold = chiMin + s2 * delta;
            foreach (var m in members) m.Accepted = m.Chi2 <= threshold;
            var acc = members.Where(m => m.Accepted).OrderBy(m => m.Chi2).ToList();

            // per member: gamma_c, field enhancement, damage-limiting layer, penetration
            double wc = 2 * Math.PI * C / carrier;
            var outOm = outWl.Select(l => 2 * Math.PI * C / l).ToArray();
            var n2Map = req.GetObject("n2M2PerW"); var thr = req.GetObject("relativeThreshold");
            var unset = new List<string>();
            var memJson = new JsonArray(); var gammaRows = new List<double[]>(); var atCarrier = new List<double>(); var peaks = new List<double>();
            var limiting = new Dictionary<string, int>();
            var warnings = new JsonArray();
            foreach (var m in members.OrderBy(m => m.Chi2))
            {
                var stJson = ctx.ToJson(m.Segs, carrier);
                var o = new JsonObject().Set("start", m.Start).Set("accepted", m.Accepted).Set("chi2", m.Chi2).Set("reducedChi2", m.Chi2 / Math.Max(1, N - pFree))
                    .Set("layerCount", m.LayerCount).Set("iterations", m.Iterations).Set("stack", stJson);
                if (m.Chirp != null)
                {
                    var cj = new JsonObject(); for (int i = 0; i < 5; i++) cj.Set(ChirpNames[i], m.Chirp[i]);
                    o.Set("chirp", cj.Set("objective", m.Chi2Stage1));          // chi2 plus the thin-layer penalty, after stage 1
                }
                o.Set("model", new JsonObject().Set("reflectance", JsonValue.FromArray(m.RModel)).Set("gddFs2", JsonValue.FromArray(m.GddModel.Select(v => v * 1e30)))
                    .Set("groupDelayFs", JsonValue.FromArray(m.GdModel.Select(v => v * 1e15))));
                if (m.Accepted)
                {
                    var st = ctx.ToStack(m.Segs);
                    var n2 = NonlinearCommands.LayerN2(st, n2Map, unset);
                    var w = CoatingNonlinearity.Weights(st.Incident, st.Substrate, st.Layers, n2, ctx.AoiRad, ctx.PolP, wc, outOm);
                    if (w.ReflectanceAtCarrier < 1e-3) warnings.Add("member " + m.Start + ": R = " + w.ReflectanceAtCarrier.ToString("G3", System.Globalization.CultureInfo.InvariantCulture) + " at the carrier; its Level 1 weight is not a bounce B");
                    int lim = 0; double best = -1, depth = 0, limDepth = 0;
                    for (int j = 0; j < st.Layers.Count; j++)
                    {
                        string mat = st.Layers[j].Material.Name ?? st.LayerNames[j];
                        double t = thr != null && thr.Has(mat) ? thr.GetDouble(mat, 1) : thr != null && thr.Has(st.LayerNames[j]) ? thr.GetDouble(st.LayerNames[j], 1) : 1;
                        double v = w.LayerPeakEnhancement[j] / t;
                        if (v > best) { best = v; lim = j; limDepth = depth; }
                        depth += st.Layers[j].ThicknessM;
                    }
                    double peak = w.LayerPeakEnhancement.Max();
                    var layers = new JsonArray();
                    for (int j = 0; j < st.Layers.Count; j++)
                        layers.Add(new JsonObject().Set("name", st.LayerNames[j]).Set("thicknessM", st.Layers[j].ThicknessM).Set("n2M2PerW", n2[j])
                            .Set("n2LeffM3PerW", w.LayerN2Leff[j]).Set("peakLocalEnhancement", w.LayerPeakEnhancement[j]));
                    string limMat = st.Layers[lim].Material.Name ?? st.LayerNames[lim];
                    o.Set("n2LeffM3PerW", JsonValue.FromArray(w.N2LeffM3PerW)).Set("n2LeffAtCarrierM3PerW", w.N2LeffAtCarrier).Set("reflectanceAtCarrier", w.ReflectanceAtCarrier)
                        .Set("peakFieldEnhancement", peak).Set("layers", layers)
                        .Set("damageLimitingLayer", new JsonObject().Set("index", lim).Set("name", st.LayerNames[lim]).Set("material", limMat).Set("topDepthM", limDepth)
                            .Set("peakLocalEnhancement", w.LayerPeakEnhancement[lim]));
                    var pen = CoatingsCommands.Penetration(new JsonObject().Set("stack", stJson).Set("wavelengthM", carrier).Set("aoiDeg", ctx.AoiRad * 180 / Math.PI).Set("pol", ctx.PolP ? "p" : "s"));
                    o.Set("penetration", new JsonObject().Set("materials", pen["materials"]).Set("groupDelayFs", pen.GetDouble("groupDelayFs", 0)).Set("storedEnergyFs", pen.GetDouble("storedEnergyFs", 0)));
                    gammaRows.Add(w.N2LeffM3PerW); atCarrier.Add(w.N2LeffAtCarrier); peaks.Add(peak);
                    string key = lim + ":" + limMat; limiting[key] = limiting.TryGetValue(key, out var cnt) ? cnt + 1 : 1;
                }
                memJson.Add(o);
            }
            if (!req.Has("carrierWavelengthM")) warnings.Add("carrierWavelengthM not given: gamma_c and gammaTable use the standing-wave pattern of the band centre (" + (carrier * 1e9).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " nm); the `coating` operator reads the table at the run's carrier, so give the laser's carrier");
            if (outWl.Min() < lmin || outWl.Max() > lmax) warnings.Add("outputWavelengthsM extends beyond the measured band (" + (lmin * 1e9).ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + "-" + (lmax * 1e9).ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " nm): gamma_c there is not constrained by the data");
            if (acc.Count < 3) warnings.Add("only " + acc.Count + " member(s) passed the acceptance rule: the spread is not meaningful; raise starts or ensembleDeltaChi2");
            if (chiMin / Math.Max(1, N - pFree) > 4) warnings.Add("the best reduced chi2 is " + (chiMin / Math.Max(1, N - pFree)).ToString("G3", System.Globalization.CultureInfo.InvariantCulture)
                + ": the family does not describe the data to the stated sigmas (the threshold was scaled by s^2); try more layers, matching pairs or the free family");

            // spread of gamma_c on the output axis
            int no = outWl.Length;
            var mean = new double[no]; var sd = new double[no]; var mn = new double[no]; var mx = new double[no]; var p5 = new double[no]; var p50 = new double[no]; var p95 = new double[no];
            for (int i = 0; i < no; i++)
            {
                var col = gammaRows.Select(r => r[i]).OrderBy(v => v).ToArray();
                mean[i] = col.Average(); sd[i] = col.Length > 1 ? Math.Sqrt(col.Sum(v => (v - mean[i]) * (v - mean[i])) / (col.Length - 1)) : 0;
                mn[i] = col[0]; mx[i] = col[col.Length - 1]; p5[i] = Pct(col, 5); p50[i] = Pct(col, 50); p95[i] = Pct(col, 95);
            }
            Func<List<double>, JsonObject> stats = l =>
            {
                double a = l.Average(), s = l.Count > 1 ? Math.Sqrt(l.Sum(v => (v - a) * (v - a)) / (l.Count - 1)) : 0;
                return new JsonObject().Set("mean", a).Set("std", s).Set("min", l.Min()).Set("max", l.Max());
            };
            var lim2 = new JsonArray();
            foreach (var kv in limiting.OrderByDescending(kv => kv.Value)) { var parts = kv.Key.Split(new[] { ':' }, 2); lim2.Add(new JsonObject().Set("index", int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture)).Set("material", parts[1]).Set("members", kv.Value)); }

            return new JsonObject().Set("family", family).Set("carrierWavelengthM", carrier).Set("aoiDeg", ctx.AoiRad * 180 / Math.PI).Set("pol", ctx.PolP ? "p" : "s")
                .Set("warnings", warnings).Set("unsetN2", JsonValue.FromArray(unset.ToArray()))
                .Set("measured", new JsonObject().Set("wavelengthsM", JsonValue.FromArray(data.Wl)).Set("points", N))
                .Set("ensemble", new JsonObject().Set("members", acc.Count).Set("starts", starts).Set("chi2Min", chiMin).Set("freeParameters", pFree).Set("dataPoints", N)
                    .Set("scale2", s2).Set("deltaChi2", delta).Set("threshold", threshold).Set("rml", rml && refine)
                    .Set("rule", "accepted: chi2 (original data, no prior) <= chi2Min + scale2 * deltaChi2; scale2 = max(1, chi2Min / (dataPoints - freeParameters)); deltaChi2 default p + 3 sqrt(2 p)"))
                .Set("gamma", new JsonObject().Set("wavelengthsM", JsonValue.FromArray(outWl)).Set("meanM3PerW", JsonValue.FromArray(mean)).Set("stdM3PerW", JsonValue.FromArray(sd))
                    .Set("minM3PerW", JsonValue.FromArray(mn)).Set("maxM3PerW", JsonValue.FromArray(mx)).Set("p5M3PerW", JsonValue.FromArray(p5)).Set("p50M3PerW", JsonValue.FromArray(p50))
                    .Set("p95M3PerW", JsonValue.FromArray(p95)).Set("atCarrierM3PerW", stats(atCarrier)).Set("peakFieldEnhancement", stats(peaks)).Set("damageLimitingLayers", lim2))
                .Set("gammaTable", new JsonObject().Set("wavelengthsNm", JsonValue.FromArray(outWl.Select(l => l * 1e9))).Set("n2LeffM3PerW", JsonValue.FromArray(p50)))
                .Set("members", memJson)
                .Set("note", "gamma_c = n2 Leff(lambda) of the Level 1 coating operator (the Kerr pattern of the carrier wavelength, read at lambda); gammaTable is the ensemble median, ready for the `coating` transform. The layers of the members are not unique: several stacks reproduce the measurement within its noise and resolution, so read gamma_c and its spread, not the thicknesses.");
        }

        /// <summary>The weighted residuals of a candidate: data (after the instrument), then the prior and the thin-layer penalty when asked.</summary>
        private static double[] Residuals(FastStack fs, Measurement.Grid g, double[] d, Data data, double[] dPrior, double[] dRef, double prior, double dMin, double wMin, out MeasurementResult curves)
        {
            int n = g.Omega.Length; var r = new Complex[n]; var R = new double[n];
            fs.Reflect(d, r, R);
            curves = Measurement.Process(g, r, R, null);
            var o = new List<double>(data.Count + 2 * d.Length);
            if (data.R != null) for (int i = 0; i < data.R.Length; i++) o.Add((curves.ReflectanceMeasured[i] - data.R[i]) / data.SigR);
            if (data.Gdd != null) for (int i = 0; i < data.Gdd.Length; i++) o.Add((curves.GddMeasuredS2[i] * 1e30 - data.Gdd[i]) / data.SigGdd);
            if (data.Gd != null)
            {
                // a white-light interferometer gives the group delay up to a constant: profile the offset out
                double off = 0; for (int i = 0; i < data.Gd.Length; i++) off += curves.GdMeasuredS[i] * 1e15 - data.Gd[i];
                off /= data.Gd.Length;
                for (int i = 0; i < data.Gd.Length; i++) o.Add((curves.GdMeasuredS[i] * 1e15 - data.Gd[i] - off) / data.SigGd);
            }
            if (dPrior != null) for (int j = 0; j < d.Length; j++) o.Add((d[j] - dPrior[j]) / (prior * dRef[j]));
            if (wMin > 0) for (int j = 0; j < d.Length; j++) o.Add(wMin * Math.Max(0, (dMin - d[j]) / dMin));
            return o.ToArray();
        }

        /// <summary>A residual function that never returns null or non-finite values: a failed candidate gets a large constant residual of the same length.</summary>
        private static Func<double[], double[]> Guard(Func<double[], double[]> f)
        {
            int len = -1;
            return x =>
            {
                var r = f(x);
                if (r != null && len < 0) len = r.Length;
                if (r == null || r.Any(v => double.IsNaN(v) || double.IsInfinity(v)))
                    return Enumerable.Repeat(1e6, len > 0 ? len : 1).ToArray();
                return r;
            };
        }

        private static Design.ChirpSpec Clone(Design.ChirpSpec s) => new Design.ChirpSpec
        {
            LStart = s.LStart, LEnd = s.LEnd, Layers = s.Layers, Law = s.Law, QuadFraction = s.QuadFraction, Matching = s.Matching, ArLayers = s.ArLayers, ArQwot = s.ArQwot,
            CouplingStart = s.CouplingStart, CouplingEnd = s.CouplingEnd, CouplingRampFraction = s.CouplingRampFraction, CouplingProfile = s.CouplingProfile, Scale = s.Scale
        };

        private static double Pct(double[] sorted, double p)
        {
            if (sorted.Length == 1) return sorted[0];
            double x = p / 100 * (sorted.Length - 1); int i = (int)Math.Floor(x); if (i >= sorted.Length - 1) return sorted[sorted.Length - 1];
            return sorted[i] + (x - i) * (sorted[i + 1] - sorted[i]);
        }

        private static double Erf(double x)
        {
            // Abramowitz and Stegun 7.1.26 (|error| < 1.5e-7): only used to turn a normal draw into a uniform one
            double t = 1 / (1 + 0.3275911 * Math.Abs(x));
            double y = 1 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
            return x >= 0 ? y : -y;
        }
    }
}
