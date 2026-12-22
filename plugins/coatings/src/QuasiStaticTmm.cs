// QuasiStaticTmm.cs -- Level 2 of the nonlinear coating (work package K9): the quasi-static nonlinear transfer matrix.
// Populations (override rule `population`): an outer fixed point over the whole time loop, one state vector per sublayer driven by its intensity,
// dn + i dk added to the sublayer index; at most MaxPopulationPasses passes, stops when dn changes by less than 1e-6.
//
// At every time sample t of the incident pulse each layer is cut into sublayers whose index is
//   N(z, t, omega) = N_layer(omega) + n2 I(t) eta(z, t) + (rho(z, t) / n) D(omega) + i U W(eta I) (rho_n - rho) / (2 k_c eta I),
// plus the film laws (LevelTwoFilm: n4, delayed Raman, K-photon absorption), U the ionisation energy and W the field-ionisation rate per neutral,
// eta = (n / n0) |E(z, omega_c)|^2 the local intensity over the incident intensity (self-consistent: recomputed from the nonlinear stack until it settles),
// rho(z, t) the carrier density per sublayer (CarrierSpec.Step: ionisation with depletion, avalanche, recombination), D(omega) the core Drude index per unit density (frequency-resolved), plus
// Delta n_j(t) + i Delta k_j(t) of a time-dependent layer j (override rules with "layer" that read time: the change at the carrier from the reference
// t = 0, t_lab = 0 that N_layer holds; NonlinearProblem.LayerIndexChange; a depth profile comes as sublayers of the stack), and the
// reflection r(omega; t) is recomputed at every frequency of the pulse band. The reflected envelope is
//   a_out(t) = (1 / (N dt)) sum_k r(omega_k; t) S_k e^{-i Omega_k t},   S = Spectrum(a_in),
// a time-varying transfer function: exact for a static stack, quasi-static otherwise. It holds while the stack responds much faster than the pulse changes:
// the group delay of the stack (the storage time of a lossless mirror, Wigner) small against the pulse duration; `quasiStaticRatio` = |GD(omega_c)| / FWHM is
// reported and a warning is given above 0.2.
// Two polarisations, or p light at an angle with a Kerr term: the Kerr change of each sublayer is a tensor of the local vector field (LevelTwoFilm) and the
// fields and r_ab(omega; t) come from the Berreman 4x4 matrix (Berreman4x4.cs).
//
// Main classes
//   SlicedTmm        static Solve(n0, ns, xi, p, k0, N[], d[], fieldMid[]) -> r (and |E|^2 at the sublayer centres, unit tangential incident amplitude).
//   QuasiStaticTmm   static Run(NonlinearProblem, slicesPerWavelength = 64, selfConsistent = true) -> NonlinearOutput (level2).
// Docs: docs/plugins/coatings.md#level-2-quasi-static-nonlinear-transfer-matrix.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;

namespace UltrafastEngine.Plugins.Coatings
{
    /// <summary>Characteristic-matrix solution of a stack of homogeneous sublayers with complex indices (the matrices of the core ThinFilm).</summary>
    public static class SlicedTmm
    {
        private static readonly Complex I = Complex.ImaginaryOne;

        /// <summary>r of the stack; when <paramref name="fieldMid"/> is given, |E|^2 at the centre of every sublayer for a unit tangential incident amplitude
        /// (s: |E_y|^2; p: |H-derived Ex|^2 + |Ez|^2 as the core FillWeights).</summary>
        public static Complex Solve(Complex n0, Complex ns, double xi, bool p, double k0, Complex[] N, double[] d, double[] fieldMid = null)
        {
            int n = N.Length;
            var c0 = ThinFilm.CosTheta(n0, xi); var cs = ThinFilm.CosTheta(ns, xi);
            Complex eta0 = p ? n0 / c0 : n0 * c0, etaS = p ? ns / cs : ns * cs;
            var delta = new Complex[n]; var eta = new Complex[n];
            Complex m11 = 1, m12 = 0, m21 = 0, m22 = 1;
            for (int j = 0; j < n; j++)
            {
                var cj = ThinFilm.CosTheta(N[j], xi);
                eta[j] = p ? N[j] / cj : N[j] * cj;
                delta[j] = k0 * N[j] * cj * d[j];
                var cd = Complex.Cos(delta[j]); var sd = Complex.Sin(delta[j]);
                Complex a11 = cd, a12 = -I * sd / eta[j], a21 = -I * eta[j] * sd, a22 = cd;
                var t11 = m11 * a11 + m12 * a21; var t12 = m11 * a12 + m12 * a22;
                var t21 = m21 * a11 + m22 * a21; var t22 = m21 * a12 + m22 * a22;
                m11 = t11; m12 = t12; m21 = t21; m22 = t22;
            }
            var B = m11 + m12 * etaS; var Cc = m21 + m22 * etaS;
            var r = (eta0 * B - Cc) / (eta0 * B + Cc);
            if (fieldMid == null) return r;
            var ts = (1 + r) / B;
            Complex fB = ts, fC = ts * etaS;
            double xi2 = xi * xi;
            for (int j = n - 1; j >= 0; j--)
            {
                var hc = Complex.Cos(delta[j] / 2); var hs = Complex.Sin(delta[j] / 2);
                var mb = hc * fB - I * hs / eta[j] * fC; var mc = -I * eta[j] * hs * fB + hc * fC;
                double e2 = mb.Real * mb.Real + mb.Imaginary * mb.Imaginary;
                if (p) { double a = Complex.Abs(N[j]); e2 += xi2 / (a * a * a * a) * (mc.Real * mc.Real + mc.Imaginary * mc.Imaginary); }
                fieldMid[j] = e2;
                var cd = Complex.Cos(delta[j]); var sd = Complex.Sin(delta[j]);
                var nb = cd * fB - I * sd / eta[j] * fC; var nc = -I * eta[j] * sd * fB + cd * fC;
                fB = nb; fC = nc;
            }
            return r;
        }
    }

    public static class QuasiStaticTmm
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        /// <summary>Most passes of the population fixed point (histories from the drive of the last pass, then the field again).</summary>
        public const int MaxPopulationPasses = 8;

        private static Complex[] Scaled(Complex[] a, Complex f) => a.Select(z => z * f).ToArray();

        /// <summary>dn + i dk of every sublayer from its populations, driven by eta I(t) (W/m^2): one evaluation of each population per sublayer of its layers,
        /// in the order of the populations and sublayers (user code: serial, on the calling thread). Null for a sublayer outside every population's layers.
        /// <paramref name="absorbed"/> receives the energy each population took per area of beam cross-section (J/m^2).</summary>
        private static Complex[][] PopulationHistories(NonlinearProblem pr, IList<CoatingPopulation> pops, List<int> owner, List<double> yS, double[] dArr, double[] nLin,
            double[][] etaRec, double[] incident, Dictionary<string, double> absorbed)
        {
            var g = pr.Grid; int ns = owner.Count, N = g.N; double cosT = Math.Cos(pr.ThetaRad);
            var tl = new double[N]; for (int i = 0; i < N; i++) tl[i] = g.T[i] + pr.ArrivalS;
            var starts = CoatingPopulationResponse.LayerStartsM(pr.Stack.Layers);
            double total = pr.Stack.Layers.Sum(l => l.ThicknessM);
            foreach (var pop in pops) { pop.Response.ResetTally(); absorbed[pop.Label] = 0; }
            var res = new Complex[ns][];
            for (int s = 0; s < ns; s++)
            {
                int l = owner[s]; Complex[] de = null;
                double depth = pr.Stack.Layers[l].ThicknessM - yS[s];
                var I = new double[N]; for (int i = 0; i < N; i++) I[i] = etaRec[s][i] * incident[i];
                foreach (var pop in pops)
                {
                    if (!pop.Layers[l]) continue;
                    var ctx = new UltrafastEngine.Models.ResponseContext
                    {
                        T = g.T, TLab = tl, TArrival = pr.ArrivalS, Intensity = I, InstantIntensity = I, Omega0 = pr.OmegaC, N0 = nLin[s], Z = starts[l] + depth,
                        ElementLength = total, EffectiveAreaM2 = dArr[s] / cosT, ElementId = "stack", Signals = pop.Response.Signals
                    };
                    var h = pop.Response.Histories(ctx);
                    absorbed[pop.Label] += h.AbsorbedJPerM3 * dArr[s] / cosT;
                    de = de ?? new Complex[N];
                    for (int i = 0; i < N; i++) de[i] += new Complex(h.Dn[i], h.Dk[i]);
                }
                res[s] = de;
            }
            return res;
        }

        public static NonlinearOutput Run(NonlinearProblem pr, int slicesPerWavelength = 64, bool selfConsistent = true)
        {
            var sw = Stopwatch.StartNew();
            var st = pr.Stack; double wc = pr.OmegaC, kc = wc / C, sinT = Math.Sin(pr.ThetaRad), s0sq = pr.IsP ? Math.Cos(pr.ThetaRad) * Math.Cos(pr.ThetaRad) : 1;
            int nl = st.Layers.Count;
            // sublayers: top first in every layer; y = height above the layer bottom of the centre
            var owner = new List<int>(); var dS = new List<double>(); var yS = new List<double>();
            for (int l = 0; l < nl; l++)
            {
                double d = st.Layers[l].ThicknessM, n = st.Layers[l].Material.IndexAt(wc);
                int m = Math.Max(4, (int)Math.Ceiling(slicesPerWavelength * n * d / pr.LambdaC));
                for (int j = 0; j < m; j++) { owner.Add(l); dS.Add(d / m); yS.Add(d * (m - j - 0.5) / m); }
            }
            int ns = owner.Count; var dArr = dS.ToArray();
            double n0c = st.Incident.IndexAt(wc);
            Complex n0cC = n0c; var nsC = ThinFilm.ComplexIndex(st.Substrate, wc); double xiC = n0c * sinT;
            var nLin = Enumerable.Range(0, ns).Select(s => st.Layers[owner[s]].Material.IndexAt(wc)).ToArray();
            var n2S = Enumerable.Range(0, ns).Select(s => pr.N2[owner[s]]).ToArray();
            var car = pr.Carriers;
            // time-dependent layers: Delta n + i Delta k per stack layer on the envelope grid (user code: here, on the calling thread, before any parallel loop)
            var dnT = pr.LayerIndexChange(pr.Grid.T);
            var isCar = Enumerable.Range(0, ns).Select(s => car != null && car.Layer[owner[s]]).ToArray();
            // linear eta from the exact field of the core
            var sc = ThinFilmFields.Solve(st.Incident, st.Substrate, st.Layers, wc, n0c * sinT, pr.IsP);
            var etaLin = Enumerable.Range(0, ns).Select(s => nLin[s] / n0c * s0sq * sc.Layers[owner[s]].IntensityAt(yS[s])).ToArray();
            // two polarisations, or pure p light at oblique incidence with a Kerr term: the index change is a tensor (LevelTwoTensor) and the stack is
            // solved by the Berreman 4x4 matrix
            bool kerr = n2S.Any(x => x != 0) || (pr.N4 != null && pr.N4.Any(x => x != 0)) || (pr.RamanFraction != null && pr.RamanFraction.Any(x => x != 0));
            bool vector = pr.TwoPolarisations || (pr.IsP && Math.Abs(sinT) > 1e-12 && kerr);

            // the band: frequencies where the incident spectrum exceeds 1e-8 of its peak
            var g = pr.Grid; var S = g.Spectrum(pr.Incident);
            double sMax = S.Max(z => z.Magnitude * z.Magnitude);
            var act = Enumerable.Range(0, g.N).Where(k => S[k].Magnitude * S[k].Magnitude > 1e-8 * sMax && wc + g.Omega[k] > 0).ToArray();
            int na = act.Length;
            var wA = act.Select(k => wc + g.Omega[k]).ToArray();
            var n0A = wA.Select(w => ThinFilm.ComplexIndex(st.Incident, w)).ToArray();
            var nsA = wA.Select(w => ThinFilm.ComplexIndex(st.Substrate, w)).ToArray();
            var xiA = wA.Select(w => st.Incident.IndexAt(w) * sinT).ToArray();
            var layerN = new Complex[nl, na];
            for (int l = 0; l < nl; l++) for (int q = 0; q < na; q++) layerN[l, q] = ThinFilm.ComplexIndex(st.Layers[l].Material, wA[q]);
            var drude = new Complex[na];
            if (car != null) for (int q = 0; q < na; q++) { var dd = car.Plasma.Drude(1, wA[q], 1); drude[q] = new Complex(dd.Re, dd.Im); }
            var rLin = new Complex[na]; var rLinJ = vector ? new JonesRT[na] : null;
            Complex[][,] Eps(Complex[] N, Complex[][,] tensor)
            {
                var e = new Complex[ns][,];
                for (int s = 0; s < ns; s++)
                {
                    var m = new Complex[3, 3]; var iso = N[s] * N[s];
                    for (int i = 0; i < 3; i++)
                        for (int k = 0; k < 3; k++) m[i, k] = (i == k ? iso : Complex.Zero) + (tensor != null && tensor[s] != null ? tensor[s][i, k] : Complex.Zero);
                    e[s] = m;
                }
                return e;
            }
            Parallel.For(0, na, q =>
            {
                var N = new Complex[ns]; for (int s = 0; s < ns; s++) N[s] = layerN[owner[s], q];
                if (vector) rLinJ[q] = Berreman4x4.Solve(n0A[q], nsA[q], xiA[q], wA[q] / C, Eps(N, null), dArr);
                else rLin[q] = SlicedTmm.Solve(n0A[q], nsA[q], xiA[q], pr.IsP, wA[q] / C, N, dArr);
            });

            // the linear output: the s and p components with two polarisations, else the one component
            var lin = vector ? Scaled(pr.Linear(pr.Incident, false), pr.PolS) : pr.LinearOutput;
            var linP = vector ? Scaled(pr.Linear(pr.Incident, true), pr.PolP) : null;
            var outA = (Complex[])lin.Clone(); var outP = (Complex[])linP?.Clone();
            // the local field V = sqrt(n / n0) sum_b pol_b E_b of every sublayer (unit-vector incident fields E_b), so that |V|^2 = eta
            Complex[][] vField = vector ? new Complex[ns][] : null;
            var tensor = vector ? new Complex[ns][,] : null;
            void LocalFields(Complex[] N, Complex[][,] t, double[] e)
            {
                var f = new Complex[ns][];
                Berreman4x4.Solve(n0cC, nsC, xiC, kc, Eps(N, t), dArr, f);
                for (int s = 0; s < ns; s++)
                {
                    double amp = Math.Sqrt(nLin[s] / n0c); var v = vField[s] ?? (vField[s] = new Complex[3]);
                    double sum = 0;
                    for (int i = 0; i < 3; i++) { v[i] = amp * (pr.PolS * f[s][i] + pr.PolP * f[s][3 + i]); sum += v[i].Real * v[i].Real + v[i].Imaginary * v[i].Imaginary; }
                    e[s] = sum;
                }
            }
            double ipk = pr.PeakIntensityWM2;
            if (vector)
            {
                var N = new Complex[ns]; for (int s = 0; s < ns; s++) N[s] = nLin[s];
                LocalFields(N, null, etaLin);
            }
            var vLin = vField?.Select(v => (Complex[])v.Clone()).ToArray();
            var film = new LevelTwoFilm(pr, owner, nLin, g.Dt, g.N, vector);
            var wPrev = new double[ns]; var aPrev = new double[ns]; var wNow = new double[ns]; var aNow = new double[ns]; var made = new double[ns];
            var rho = new double[ns]; var rhoNew = new double[ns];
            var eta = (double[])etaLin.Clone(); var field = new double[ns];
            var dn = new Complex[ns];
            int iterMax = 0; double etaChangeMax = 0, rhoPeak = 0;
            double ionE = 0;   // K-photon energy per area (J/m^2)
            // populations of the layers: states per sublayer, driven by the sublayer's intensity eta I. The drive depends on the field, which depends on the
            // population: the histories are computed from the drive of the last pass (the linear one first) and the time loop repeated until they settle.
            var pops = pr.Populations; Complex[][] popDn = null; var etaRec = pops != null ? new double[ns][] : null;
            var popAbs = new Dictionary<string, double>(); int passes = 0; double popChange = 0; bool popSettled = true;
            double[] popIn = null;
            if (pops != null)
            {
                popIn = new double[g.N]; for (int j = 0; j < g.N; j++) popIn[j] = pr.Incident[j].Magnitude * pr.Incident[j].Magnitude;
                for (int q = 0; q < ns; q++) { etaRec[q] = new double[g.N]; for (int j = 0; j < g.N; j++) etaRec[q][j] = etaLin[q]; }
                popDn = PopulationHistories(pr, pops, owner, yS, dArr, nLin, etaRec, popIn, popAbs);
            }
        for (;;)
        {
            if (pops != null)
            {
                Array.Copy(lin, outA, outA.Length); if (vector) Array.Copy(linP, outP, outP.Length);
                Array.Clear(rho, 0, ns); Array.Clear(rhoNew, 0, ns); Array.Clear(wPrev, 0, ns); Array.Clear(aPrev, 0, ns); film.Reset();
                Array.Copy(etaLin, eta, ns); Array.Clear(dn, 0, ns); iterMax = 0; etaChangeMax = 0; rhoPeak = 0; ionE = 0;
            }
            for (int j = 0; j < g.N; j++)
            {
                double I = pr.Incident[j].Magnitude * pr.Incident[j].Magnitude;
                bool active = I > 1e-10 * ipk;
                film.Begin(j);
                // index at the carrier for given eta, local field and rho(t_j)
                void Index(double[] e)
                {
                    for (int s = 0; s < ns; s++)
                    {
                        double ii = e[s] * I;
                        Complex v = Complex.Zero;
                        if (vector) tensor[s] = film.Tensor(s, I, vField[s]);
                        else v = film.Scalar(s, ii);
                        if (isCar[s])
                        {
                            int l = owner[s];
                            wNow[s] = car.LayerRate[l].Rate(ii); aNow[s] = car.AvalanchePerJ[l] * ii;
                            if (j > 0) (rhoNew[s], made[s]) = car.Step(rho[s], 0.5 * (wPrev[s] + wNow[s]), 0.5 * (aPrev[s] + aNow[s]), g.Dt);
                            else { rhoNew[s] = rho[s]; made[s] = 0; }
                            double left = car.Depletion ? Math.Max(0, car.NeutralDensityM3 - rhoNew[s]) : car.NeutralDensityM3;
                            if (ii > 0) v += new Complex(0, car.LayerRate[l].EnergyJ * wNow[s] * left / (2 * kc * ii));
                        }
                        v += new Complex(0, film.MultiphotonIm(s, ii, kc));
                        if (dnT != null && dnT[owner[s]] != null) v += dnT[owner[s]][j];
                        if (popDn != null && popDn[s] != null) v += popDn[s][j];
                        dn[s] = v;
                    }
                }
                Index(eta);
                if (active && selfConsistent)
                {
                    int it = 0;
                    for (; it < 30; it++)
                    {
                        var N = new Complex[ns];
                        for (int s = 0; s < ns; s++)
                        {
                            N[s] = nLin[s] + dn[s];
                            if (isCar[s]) { var dd = car.Plasma.Drude(rhoNew[s], wc, nLin[s]); N[s] += new Complex(dd.Re, dd.Im); }
                        }
                        var before = (double[])eta.Clone();
                        if (vector) LocalFields(N, tensor, eta);
                        else
                        {
                            SlicedTmm.Solve(n0cC, nsC, xiC, pr.IsP, kc, N, dArr, field);
                            for (int s = 0; s < ns; s++) eta[s] = nLin[s] / n0c * s0sq * field[s];
                        }
                        double ch = 0, mx = 0;
                        for (int s = 0; s < ns; s++) { ch = Math.Max(ch, Math.Abs(eta[s] - before[s])); mx = Math.Max(mx, eta[s]); }
                        Index(eta);
                        if (ch <= 1e-9 * mx) break;
                        if (it == 29) etaChangeMax = Math.Max(etaChangeMax, ch / mx);
                    }
                    iterMax = Math.Max(iterMax, it + 1);
                }
                else if (!active)
                {
                    Array.Copy(etaLin, eta, ns);
                    if (vector) for (int s = 0; s < ns; s++) Array.Copy(vLin[s], vField[s], 3);
                    Index(eta);
                }
                if (active)
                {
                    var rhoNow = (double[])rhoNew.Clone(); var dnNow = (Complex[])dn.Clone(); var tNow = (Complex[][,])tensor?.Clone();
                    var delta = new Complex[na]; var deltaP = vector ? new Complex[na] : null;
                    Parallel.For(0, na, q =>
                    {
                        var N = new Complex[ns];
                        for (int s = 0; s < ns; s++)
                        {
                            N[s] = layerN[owner[s], q] + dnNow[s];
                            if (isCar[s]) N[s] += rhoNow[s] / nLin[s] * drude[q];
                        }
                        if (!vector) { delta[q] = SlicedTmm.Solve(n0A[q], nsA[q], xiA[q], pr.IsP, wA[q] / C, N, dArr) - rLin[q]; return; }
                        var rt = Berreman4x4.Solve(n0A[q], nsA[q], xiA[q], wA[q] / C, Eps(N, tNow), dArr);
                        var r0 = rLinJ[q];
                        delta[q] = (rt.Rss - r0.Rss) * pr.PolS + (rt.Rsp - r0.Rsp) * pr.PolP;
                        deltaP[q] = (rt.Rps - r0.Rps) * pr.PolS + (rt.Rpp - r0.Rpp) * pr.PolP;
                    });
                    Complex sum = 0, sumP = 0;
                    for (int q = 0; q < na; q++)
                    {
                        var x = S[act[q]] * Complex.Exp(-Complex.ImaginaryOne * g.Omega[act[q]] * g.T[j]);
                        sum += delta[q] * x; if (vector) sumP += deltaP[q] * x;
                    }
                    outA[j] += sum / (g.N * g.Dt); if (vector) outP[j] += sumP / (g.N * g.Dt);
                }
                film.Commit(j, I, eta, vField);
                if (car != null)
                {
                    for (int s = 0; s < ns; s++)
                        if (isCar[s])
                        {
                            // the density at the settled intensity of this sample
                            int l = owner[s];
                            double w = car.LayerRate[l].Rate(eta[s] * I), a = car.AvalanchePerJ[l] * eta[s] * I;
                            if (j > 0)
                            {
                                var (after, gen) = car.Step(rho[s], 0.5 * (wPrev[s] + w), 0.5 * (aPrev[s] + a), g.Dt);
                                ionE += car.LayerRate[l].EnergyJ * gen * dArr[s] / Math.Cos(pr.ThetaRad);
                                rho[s] = after;
                            }
                            wPrev[s] = w; aPrev[s] = a; rhoPeak = Math.Max(rhoPeak, rho[s]);
                        }
                }
                if (etaRec != null) for (int s = 0; s < ns; s++) etaRec[s][j] = eta[s];
            }
            if (pops == null) break;
            passes++;
            popAbs.Clear();
            var next = PopulationHistories(pr, pops, owner, yS, dArr, nLin, etaRec, popIn, popAbs);
            double dmax = 0, pmax = 0;
            for (int s = 0; s < ns; s++)
            {
                if (next[s] == null) continue;
                for (int j = 0; j < g.N; j++) { dmax = Math.Max(dmax, (next[s][j] - (popDn[s] != null ? popDn[s][j] : Complex.Zero)).Magnitude); pmax = Math.Max(pmax, next[s][j].Magnitude); }
            }
            popDn = next; popChange = pmax > 0 ? dmax / pmax : 0;
            if (popChange <= 1e-6) break;
            if (passes >= MaxPopulationPasses) { popSettled = false; break; }
        }
            var o = new NonlinearOutput { Level = "level2", Reflected = outA };
            if (vector) { o.Reference = lin; o.ReflectedP = outP; o.ReferenceP = linP; o.Values["berremanTensor"] = 1; }
            // a single polarisation run through the tensor path (pure p at an angle) reports that component alone
            if (vector && !pr.TwoPolarisations) { o.Reflected = outP; o.Reference = linP; o.ReflectedP = o.ReferenceP = null; }
            o.Values["sublayers"] = ns;
            o.Values["bandFrequencies"] = na;
            o.Values["selfConsistentIterationsMax"] = iterMax;
            if (dnT != null) o.Values["timeVaryingLayers"] = dnT.Count(x => x != null);
            if (pops != null)
            {
                o.Values["populationPasses"] = passes;
                foreach (var kv in popAbs) o.Values["populationAbsorbedFluenceJM2." + kv.Key] = kv.Value;
                o.Values["populationAbsorbedFluenceJM2"] = popAbs.Values.Sum();
                foreach (var pop in pops)
                {
                    var vals = new Dictionary<string, double>(); pop.Response.Report(vals);
                    foreach (var kv in vals) o.Values[kv.Key] = kv.Value;
                    foreach (var w in pop.Response.RunWarnings) if (!pr.Warnings.Contains(w)) pr.Warnings.Add(w);
                }
                if (!popSettled) pr.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Level 2: the populations did not settle with the field in {0} passes (last relative change {1:G2}); the populations' drive follows the field only weakly where they converge in 2 to 3 passes. Lower the population's rates or the intensity", passes, popChange));
            }
            if (etaChangeMax > 0) pr.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Level 2: the self-consistent field did not settle in 30 iterations (last relative change {0:G2})", etaChangeMax));
            if (car != null)
            {
                double thick = 0, sum = 0;
                for (int s = 0; s < ns; s++) if (isCar[s]) { thick += dArr[s]; sum += rho[s] * dArr[s]; }
                o.Values["meanCarrierDensityM3"] = sum / thick;
                o.Values["peakCarrierDensityM3"] = rhoPeak;
                o.Values["ionisationFluenceJM2"] = ionE;
                if (rhoPeak > car.NeutralDensityM3 && !car.Depletion) pr.Warnings.Add("Level 2: the carrier density exceeds the neutral density (carriers.depletion is off)");
            }
            double gd = pr.GroupDelayS(wc);
            o.Values["groupDelayFs"] = gd * 1e15;
            o.Values["quasiStaticRatio"] = Math.Abs(gd) / pr.DurationFwhmS;
            if (Math.Abs(gd) / pr.DurationFwhmS > 0.2)
                pr.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Level 2 is quasi-static: the stack's group delay ({0:G3} fs) is {1:G2} of the pulse FWHM (above 0.2); the stack does not follow the pulse, use the FDTD (Level 3)", gd * 1e15, Math.Abs(gd) / pr.DurationFwhmS));
            o.Seconds = sw.Elapsed.TotalSeconds;
            pr.Finish(o);
            return o;
        }
    }
}
