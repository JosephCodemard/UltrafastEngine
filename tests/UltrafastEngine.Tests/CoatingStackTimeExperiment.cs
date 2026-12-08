// CoatingStackTimeExperiment.cs -- the re-runnable harness of the Level 1 / Level 3 experiment on slow (chirped, resonant) stacks: does the Level 1
// coating (carrier standing wave, instantaneous stack) give the free-carrier density, absorption and blue shift and the Kerr B of the 1-D FDTD when the
// pulse is not long against the stack's group-delay spread? Three stacks (A: 20-layer quarter-wave mirror, the control; B: the 60-layer double-chirped
// mirror of docs/examples/Components/chirped-mirror-nonlinear; C: the Gires-Tournois mirror of CoatingValidationTests), pulse durations 20-600 fs at a
// fixed peak intensity, Kerr off (carriers only) and on, K = 1-4, frequency-resolved Drude on / off, Level 2 dispersive / nondispersive, input chirp, FDTD
// resolution. Writes the tables as markdown (Item3Experiment.Run).
//
// Main classes
//   Item3Stack                 one stack: name, coatings-plugin stack JSON, carrier wavelength, n2 per layer name, peak intensity of the carrier runs.
//   TimeResolvedFirstOrder     Run(NonlinearProblem, BornOptions) -> BornResult: the first-order (Born) reflection of a time-varying index change inside the stack,
//                              dA(omega) = (i k / (2 n0)) sum_layers int dz E(z, omega) F_t[d eps(z, t) e(z, t)](omega), with the linear internal field
//                              e(z, t) = F^-1[S(Omega) E(z, omega_c + Omega)] (TimeResolved) or the carrier pattern E(z, omega_c) a(t) (Level 1's assumption), and
//                              the read-out E(z, omega) (PerFrequencyReadout) or E(z, omega_c) r(omega) / r(omega_c) (Level 1's). With both switches off and
//                              k = k_c it is Level 1 (NonlinearProblem.Level1) at first order. Also Q = int int I_loc^K dz dt / (int eta_c^K dz int I^K dt).
//   StackTimeScales            group delay at the carrier, the group-delay spread over the pulse's FWHM band, GDD: the candidate abscissae.
//   Item3Experiment            the scans; Run(path) writes every number to a markdown file (docs/design/notes/b3-experiment.internal.md).
// Docs: docs/plugins/coatings.md#where-level-1-holds; the analysis in docs/design/notes/b3-experiment.internal.md (internal).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    internal sealed class Item3Stack
    {
        public string Key, Name;
        public JsonObject Stack;
        public double LambdaM;
        public JsonObject N2;
        /// <summary>Peak incident intensity of the carrier runs (W/m^2); sigma_K is calibrated per K so that the mean density at 300 fs is 1e23 m^-3.</summary>
        public double CarrierIntensityWM2;

        public static Item3Stack A() => new Item3Stack
        {
            Key = "A", Name = "20-layer quarter-wave mirror", Stack = CoatingValidationTests.QwStack(20), LambdaM = 1030e-9,
            N2 = O("H", 7e-19, "L", 2.5e-20), CarrierIntensityWM2 = 3e15
        };

        /// <summary>The double-chirped mirror of the chirped-mirror-nonlinear example: 60 layers Ta2O5_film / SiO2_film, Bragg 800-1040 nm, H share 0.15-0.5,
        /// fused silica, carrier 920 nm.</summary>
        public static Item3Stack B() => new Item3Stack
        {
            Key = "B", Name = "60-layer double-chirped mirror", LambdaM = 920e-9, N2 = O("H", 6.2e-19, "L", 2.2e-20), CarrierIntensityWM2 = 3e14,
            Stack = Commands.Execute(O("command", "coatings.double_chirped", "lambdaStartM", 0.80e-6, "lambdaEndM", 1.04e-6, "layers", 60,
                "couplingStart", 0.15, "couplingEnd", 0.5)).GetObject("stack")
        };

        public static Item3Stack C() => new Item3Stack
        {
            Key = "C", Name = "Gires-Tournois mirror", Stack = CoatingValidationTests.Gti(), LambdaM = 1030e-9, N2 = O("H", 7e-19, "L", 2.5e-20), CarrierIntensityWM2 = 2e14
        };

        public static Item3Stack[] All() => new[] { A(), B(), C() };

        /// <summary>The stack with every material at its carrier index (what the FDTD uses), as plain {"n"} layers: the same stack for every level and the operator.</summary>
        public JsonObject Frozen()
        {
            var pr = NonlinearProblem.FromJson(Request(300, 1e12, null, null), true);
            var st = pr.Stack; double w = pr.OmegaC;
            return O("incident", O("n", st.Incident.IndexAt(w)), "substrate", O("n", st.Substrate.IndexAt(w)),
                "layers", new JsonArray(st.Layers.Select((l, i) => (JsonValue)O("n", l.Material.IndexAt(w), "thicknessM", l.ThicknessM, "name", st.LayerNames[i])).ToArray()));
        }

        public JsonObject Request(double tauFs, double intensity, JsonObject n2, JsonObject carriers, int ppw = 96, double gddFs2 = 0, JsonObject stack = null)
        {
            var r = O("stack", stack ?? Stack, "wavelengthM", LambdaM, "n2M2PerW", n2 ?? O("H", 0.0, "L", 0.0),
                "pulse", O("shape", "gaussian", "durationFwhmFs", tauFs, "peakIntensityWM2", intensity, "gddFs2", gddFs2), "pointsPerWavelength", ppw);
            if (carriers != null) r.Set("carriers", carriers);
            return r;
        }
    }

    /// <summary>Where the Drude 1 / omega^2 of the free-carrier polarisation sits in the first-order reference (review point (a) of B3).</summary>
    internal enum DrudeForm
    {
        /// <summary>The carrier's Drude index at every frequency: P = d eps(omega_c, rho(t)) e(t) (Level 1's).</summary>
        Carrier,
        /// <summary>Electrons born at rest (the FDTD's dJ/dt = eps0 omega_p^2(t) E): P(omega) = F[d eps(omega_c, rho) e](omega) (omega_c / omega)^2, the 1 / omega^2
        /// at the output frequency.</summary>
        BornAtRest,
        /// <summary>J = rho(t) v(t), v = (e / m) int E dt (electrons that share the drift velocity of the others): P(omega) = (omega_c / omega)
        /// F[d eps(omega_c, rho) F^-1[(omega_c / omega') S_e]](omega), one 1 / omega' of the input frequency inside the product, one 1 / omega of the output.</summary>
        Drift
    }

    internal sealed class BornOptions
    {
        public bool TimeResolved = true, PerFrequencyReadout = true, OmegaFactor = true, Kerr, Carriers;
        public DrudeForm Drude = DrudeForm.Carrier;
        /// <summary>The earlier switch: true is <see cref="DrudeForm.BornAtRest"/>.</summary>
        public bool FrequencyResolvedDrude { get => Drude == DrudeForm.BornAtRest; set => Drude = value ? DrudeForm.BornAtRest : DrudeForm.Carrier; }
        /// <summary>The K-photon loss as the FDTD's real current J_ion = alpha(t) E (P = J / (-i omega): weight omega_c / omega at the output frequency) instead of
        /// an imaginary index at the carrier.</summary>
        public bool IonisationCurrent;
        /// <summary>Generation from the trailing one-period average of the local intensity (what the FDTD does: a lag of half a period and a box filter).</summary>
        public bool PeriodAverage;
        /// <summary>Sign of the half-period shift of <see cref="PeriodAverage"/>: +1 the trailing average (a delay of T / 2), -1 the leading one (review point (b)).</summary>
        public double PeriodAverageSign = 1;
        /// <summary>Products in time on an envelope grid this many times finer (spectral zero padding of the field): no aliasing of rho(t) e(t).</summary>
        public int Upsample = 1;
    }

    internal sealed class BornResult
    {
        public NonlinearOutput Output;
        public double MeanDensityM3 = double.NaN, IonisationFluenceJM2 = double.NaN, Q = double.NaN;
    }

    /// <summary>Gauss-Legendre depth samples of the nonlinear layers of a stack (6 points on panels no wider than 1/12 of the shortest standing-wave half
    /// period at the top of the band).</summary>
    internal static class DepthSamples
    {
        public static readonly double[] GaussX = { -0.9324695142031521, -0.6612093864662645, -0.2386191860831969, 0.2386191860831969, 0.6612093864662645, 0.9324695142031521 };
        public static readonly double[] GaussW = { 0.1713244923791704, 0.3607615730481386, 0.4679139345726910, 0.4679139345726910, 0.3607615730481386, 0.1713244923791704 };

        public static List<(int l, double y, double wgt)> For(NonlinearProblem pr, bool kerr, double wMax, int perHalfPeriod = 12)
        {
            var st = pr.Stack; double wc = pr.OmegaC, C = NonlinearProblem.C; var car = pr.Carriers;
            var samples = new List<(int l, double y, double wgt)>();
            for (int l = 0; l < st.Layers.Count; l++)
            {
                bool kerrL = kerr && pr.N2[l] != 0, carL = car != null && car.Layer[l];
                if (!kerrL && !carL) continue;
                double n = st.Layers[l].Material.IndexAt(wc), d = st.Layers[l].ThicknessM;
                if (!(d > 0)) continue;
                double half = Math.PI / (n * wMax / C);
                int panels = Math.Max(1, (int)Math.Ceiling(d / (half / perHalfPeriod)));
                double h = d / panels;
                for (int p = 0; p < panels; p++)
                    for (int j = 0; j < 6; j++) samples.Add((l, p * h + 0.5 * h * (1 + GaussX[j]), 0.5 * h * GaussW[j]));
            }
            return samples;
        }
    }

    /// <summary>First-order (Born) reflection of a time-varying index change inside a lossless stack at normal incidence (s): see the file header.</summary>
    internal static class TimeResolvedFirstOrder
    {
        public static BornResult Run(NonlinearProblem pr, BornOptions opt)
        {
            if (Math.Abs(pr.ThetaRad) > 1e-12 || pr.IsP) throw new ArgumentException("normal incidence, s");
            var g = pr.Grid; int N = g.N; double wc = pr.OmegaC, C = NonlinearProblem.C;
            int U = Math.Max(1, opt.Upsample);
            var G = U == 1 ? g : new EnvelopeGrid(N * U, g.Dt / U); int NG = G.N;
            var map = new int[N]; for (int k = 0; k < N; k++) map[k] = k < N / 2 ? k : NG - N + k;
            Complex[] Embed(Func<int, Complex> f) { var x = new Complex[NG]; for (int k = 0; k < N; k++) x[map[k]] = f(k); return x; }
            var st = pr.Stack; double n0 = st.Incident.IndexAt(wc);
            var S = g.Spectrum(pr.Incident);
            var a = U == 1 ? pr.Incident : G.Time(Embed(k => S[k]));
            var sols = new PolSolution[N]; var r = new Complex[N];
            Parallel.For(0, N, k => { double w = wc + g.Omega[k]; if (w > 0.2 * wc) { sols[k] = ThinFilmFields.Solve(st.Incident, st.Substrate, st.Layers, w, 0, false); r[k] = sols[k].R; } });
            var sc = ThinFilmFields.Solve(st.Incident, st.Substrate, st.Layers, wc, 0, false); var rc = sc.R;
            var car = pr.Carriers; int K = car?.K ?? 1;
            var samples = DepthSamples.For(pr, opt.Kerr, wc + g.Omega.Max());
            double dt = G.Dt, hbar = PlasmaResponse.RateConstants.HbarJS, T = 2 * Math.PI / wc;
            double IK = a.Sum(z => Math.Pow(z.Magnitude * z.Magnitude, K)) * dt;
            // the Drift form's 1 / omega' of the input frequency (absolute frequency wc + Omega of the fine grid)
            var inv = new double[NG]; for (int k = 0; k < NG; k++) { double w = wc + G.Omega[k]; inv[k] = w > 0.2 * wc ? wc / w : 0; }
            var dA = new Complex[N]; double qNum = 0, qDen = 0, rhoSum = 0, lenSum = 0; object gate = new object();
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, samples.Count), range =>
            {
                var local = new Complex[N]; double lq = 0, ld = 0, lr = 0, ll = 0;
                var Ek = new Complex[N]; var x = new Complex[NG]; var eps = new Complex[NG]; var epsD = new Complex[NG]; var epsI = new Complex[NG];
                for (int s = range.Item1; s < range.Item2; s++)
                {
                    var (l, y, wgt) = samples[s];
                    double n = st.Layers[l].Material.IndexAt(wc), ratio = n / n0;
                    var Ec = sc.Layers[l].At(y).B;
                    for (int k = 0; k < N; k++) Ek[k] = sols[k] == null ? Complex.Zero : sols[k].Layers[l].At(y).B;
                    var xs = Embed(k => S[k] * Ek[k]);
                    var eTR = G.Time(xs);
                    var e = opt.TimeResolved ? eTR : a.Select(z => z * Ec).ToArray();
                    bool carL = car != null && car.Layer[l], kerrL = opt.Kerr && pr.N2[l] != 0;
                    if (carL)
                    {
                        double num = 0; foreach (var z in eTR) num += Math.Pow(ratio * (z.Real * z.Real + z.Imaginary * z.Imaginary), K);
                        lq += wgt * num * dt; ld += wgt * Math.Pow(ratio * (Ec.Real * Ec.Real + Ec.Imaginary * Ec.Imaginary), K);
                    }
                    Array.Clear(eps, 0, NG); Array.Clear(epsD, 0, NG); Array.Clear(epsI, 0, NG);
                    bool any = false;
                    if (kerrL) { any = true; for (int t = 0; t < NG; t++) eps[t] += 2 * n * pr.N2[l] * ratio * (e[t].Real * e[t].Real + e[t].Imaginary * e[t].Imaginary); }
                    if (carL && opt.Carriers)
                    {
                        any = true;
                        double rho = 0, iPrev = 0;
                        var il = new double[NG];
                        for (int t = 0; t < NG; t++) il[t] = ratio * (e[t].Real * e[t].Real + e[t].Imaginary * e[t].Imaginary);
                        if (opt.PeriodAverage)
                        {
                            var sp = G.Spectrum(il.Select(v => (Complex)v).ToArray());
                            for (int k = 0; k < NG; k++) { double u = G.Omega[k] * T / 2; sp[k] *= Complex.Exp(Complex.ImaginaryOne * opt.PeriodAverageSign * u) * (Math.Abs(u) < 1e-12 ? 1 : Math.Sin(u) / u); }
                            var back = G.Time(sp); for (int t = 0; t < NG; t++) il[t] = Math.Max(0, back[t].Real);
                        }
                        for (int t = 0; t < NG; t++)
                        {
                            double I = il[t];
                            if (t > 0) rho += 0.5 * (car.Rate(iPrev) + car.Rate(I)) * dt;
                            iPrev = I;
                            var dr = car.Plasma.Drude(rho, wc, n);
                            var dEps = 2 * n * new Complex(dr.Re, dr.Im);
                            if (opt.Drude == DrudeForm.Carrier) eps[t] += dEps; else epsD[t] = dEps;
                            var ion = 2 * n * Complex.ImaginaryOne * car.IonisationIm(I, wc);
                            if (opt.IonisationCurrent) epsI[t] = ion; else eps[t] += ion;
                        }
                        lr += wgt * rho; ll += wgt;
                    }
                    if (!any) continue;
                    for (int t = 0; t < NG; t++) x[t] = eps[t] * e[t];
                    var P = G.Spectrum(x);
                    Complex[] PD = null, PI = null;
                    if (carL && opt.Carriers && opt.Drude == DrudeForm.BornAtRest) { for (int t = 0; t < NG; t++) x[t] = epsD[t] * e[t]; PD = G.Spectrum(x); }
                    if (carL && opt.Carriers && opt.Drude == DrudeForm.Drift)
                    {
                        var se = opt.TimeResolved ? (Complex[])xs.Clone() : Embed(k => S[k] * Ec);
                        for (int k = 0; k < NG; k++) se[k] *= inv[k];
                        var v = G.Time(se);
                        for (int t = 0; t < NG; t++) x[t] = epsD[t] * v[t]; PD = G.Spectrum(x);
                    }
                    if (carL && opt.Carriers && opt.IonisationCurrent) { for (int t = 0; t < NG; t++) x[t] = epsI[t] * e[t]; PI = G.Spectrum(x); }
                    for (int k = 0; k < N; k++)
                    {
                        if (sols[k] == null) continue;
                        int kf = map[k];
                        double w = wc + g.Omega[k], kk = (opt.OmegaFactor ? w : wc) / C;
                        var tot = P[kf];
                        if (PD != null) tot += PD[kf] * (opt.Drude == DrudeForm.BornAtRest ? (wc / w) * (wc / w) : wc / w);
                        if (PI != null) tot += PI[kf] * (wc / w);
                        var read = opt.PerFrequencyReadout ? Ek[k] : Ec * r[k] / rc;
                        local[k] += wgt * Complex.ImaginaryOne * kk / (2 * n0) * read * tot;
                    }
                }
                lock (gate) { for (int k = 0; k < N; k++) dA[k] += local[k]; qNum += lq; qDen += ld; rhoSum += lr; lenSum += ll; }
            });
            var outS = new Complex[N];
            for (int k = 0; k < N; k++) outS[k] = r[k] * S[k] + dA[k];
            var o = new NonlinearOutput { Level = "born", Reflected = g.Time(outS) };
            pr.Finish(o);
            var res = new BornResult { Output = o };
            if (car != null)
            {
                res.Q = qNum / (qDen * IK);
                if (lenSum > 0) { res.MeanDensityM3 = rhoSum / lenSum; res.IonisationFluenceJM2 = K * hbar * wc * rhoSum; }
            }
            return res;
        }
    }

    /// <summary>
    /// The first-order reflection with the FDTD's own carrier-resolved physics on the exact (continuous) linear internal field: the real field
    /// E(z, t) = E0 Re[e(z, t) e^{-i omega_c t}] on a grid of <c>upsample</c> samples per envelope step, the generation from the trailing one-period average
    /// of E^2 (a continuous box filter: the 2 omega_c ripple that survives when the envelope changes within a period is kept; <c>ripple</c> false filters the
    /// envelope intensity instead), electrons born at rest (d^2 P / dt^2 = eps0 omega_p^2(t) E), the K-photon loss as the real current J_ion = alpha(t) E,
    /// the Kerr polarisation chi3 E^3 (chi3 = (4/3) n^2 eps0 c n2); the polarisation is demodulated and read out with E(z, omega). What separates it from the
    /// FDTD: the lattice (cells, Courant number, time step) and the second order.
    /// <c>periodAverage</c> false: the generation follows the cycle-averaged intensity of the envelope at the same instant (no trailing box, no ripple:
    /// the definition Level 1.5 uses), delayed by <c>lagS</c> (0: none; T / 2: the half-period offset of a trailing average without its filter).
    /// </summary>
    internal static class CarrierResolvedFirstOrder
    {
        public static BornResult Run(NonlinearProblem pr, bool kerr, bool carriers, int upsample = 16, bool ripple = true, bool periodAverage = true, double lagS = 0)
        {
            if (Math.Abs(pr.ThetaRad) > 1e-12 || pr.IsP) throw new ArgumentException("normal incidence, s");
            var g = pr.Grid; int N = g.N; double wc = pr.OmegaC, C = NonlinearProblem.C, eps0 = PlasmaResponse.RateConstants.Eps0FPerM;
            var G = new EnvelopeGrid(N * upsample, g.Dt / upsample); int NG = G.N;
            var map = new int[N]; for (int k = 0; k < N; k++) map[k] = k < N / 2 ? k : NG - N + k;
            var st = pr.Stack; double n0 = st.Incident.IndexAt(wc), E0 = Math.Sqrt(2 / (n0 * eps0 * C));
            var S = g.Spectrum(pr.Incident);
            var sols = new PolSolution[N]; var r = new Complex[N];
            Parallel.For(0, N, k => { double w = wc + g.Omega[k]; if (w > 0.2 * wc) { sols[k] = ThinFilmFields.Solve(st.Incident, st.Substrate, st.Layers, w, 0, false); r[k] = sols[k].R; } });
            var car = carriers ? pr.Carriers : null; int K = car?.K ?? 1;
            var samples = DepthSamples.For(pr, kerr, wc + g.Omega.Max());
            if (car == null) samples = samples.Where(sm => pr.N2[sm.l] != 0).ToList();
            double dt = G.Dt, T = 2 * Math.PI / wc, hbar = PlasmaResponse.RateConstants.HbarJS;
            double wp2PerRho = car != null ? wc * wc / car.Plasma.CriticalDensityM3(wc) : 0;
            var ph = new Complex[NG]; for (int t = 0; t < NG; t++) ph[t] = Complex.Exp(-Complex.ImaginaryOne * wc * G.T[t]);
            var box = new Complex[NG];
            for (int k = 0; k < NG; k++)
            {
                double u = G.Omega[k] * T / 2;
                // S = int a e^{+i Omega t} dt: a delay by tau multiplies the spectrum by e^{+i Omega tau}
                box[k] = periodAverage ? Complex.Exp(Complex.ImaginaryOne * u) * (Math.Abs(u) < 1e-12 ? 1 : Math.Sin(u) / u) : Complex.Exp(Complex.ImaginaryOne * G.Omega[k] * lagS);
            }
            if (!periodAverage) ripple = false;
            var dA = new Complex[N]; double rhoSum = 0, lenSum = 0; object gate = new object();
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, samples.Count), range =>
            {
                var local = new Complex[N]; double lr = 0, ll = 0;
                var Ek = new Complex[N]; var pol = new Complex[NG]; var jd = new Complex[NG]; var ji = new Complex[NG]; var er = new double[NG];
                for (int s = range.Item1; s < range.Item2; s++)
                {
                    var (l, y, wgt) = samples[s];
                    double n = st.Layers[l].Material.IndexAt(wc);
                    bool carL = car != null && car.Layer[l], kerrL = kerr && pr.N2[l] != 0;
                    if (!carL && !kerrL) continue;
                    for (int k = 0; k < N; k++) Ek[k] = sols[k] == null ? Complex.Zero : sols[k].Layers[l].At(y).B;
                    var xs = new Complex[NG]; for (int k = 0; k < N; k++) xs[map[k]] = S[k] * Ek[k];
                    var e = G.Time(xs);
                    for (int t = 0; t < NG; t++) er[t] = E0 * (e[t] * ph[t]).Real;
                    Array.Clear(pol, 0, NG); Array.Clear(jd, 0, NG); Array.Clear(ji, 0, NG);
                    if (kerrL) { double chi3 = 4.0 / 3.0 * n * n * eps0 * C * pr.N2[l]; for (int t = 0; t < NG; t++) pol[t] = chi3 * er[t] * er[t] * er[t]; }
                    if (carL)
                    {
                        // I_loc = n eps0 c <E^2>_T (trailing one-period average)
                        var sq = new Complex[NG];
                        if (ripple) for (int t = 0; t < NG; t++) sq[t] = n * eps0 * C * er[t] * er[t];
                        else for (int t = 0; t < NG; t++) sq[t] = n / n0 * (e[t].Real * e[t].Real + e[t].Imaginary * e[t].Imaginary);
                        var sp = G.Spectrum(sq); for (int k = 0; k < NG; k++) sp[k] *= box[k];
                        var il = G.Time(sp);
                        double rho = 0, rPrev = 0;
                        for (int t = 0; t < NG; t++)
                        {
                            double I = Math.Max(0, il[t].Real), rate = car.Rate(I);
                            if (t > 0) rho += 0.5 * (rPrev + rate) * dt;
                            rPrev = rate;
                            jd[t] = wp2PerRho * rho * er[t];
                            if (car.Plasma.Absorption && !double.IsInfinity(car.CollisionTimeS)) throw new NotSupportedException("collisions: not in the reference");
                            ji[t] = car.K * hbar * wc * car.SigmaK * car.NeutralDensityM3 * Math.Pow(I, car.K - 1) * n * C * er[t];
                        }
                        lr += wgt * rho; ll += wgt;
                    }
                    // demodulate (x 2 / E0 e^{+i omega_c t}) and read out
                    Complex[] Dm(Complex[] v) { var y2 = new Complex[NG]; for (int t = 0; t < NG; t++) y2[t] = v[t] * 2 / E0 * Complex.Conjugate(ph[t]); return G.Spectrum(y2); }
                    var Pk = kerrL ? Dm(pol) : null; var Pd = carL ? Dm(jd) : null; var Pi = carL ? Dm(ji) : null;
                    for (int k = 0; k < N; k++)
                    {
                        if (sols[k] == null) continue;
                        int kf = map[k]; double w = wc + g.Omega[k];
                        Complex tot = 0;
                        if (Pk != null) tot += Pk[kf];
                        if (Pd != null) tot += -Pd[kf] / (w * w) + Pi[kf] / (-Complex.ImaginaryOne * w);
                        local[k] += wgt * Complex.ImaginaryOne * w / C / (2 * n0) * Ek[k] * tot;
                    }
                }
                lock (gate) { for (int k = 0; k < N; k++) dA[k] += local[k]; rhoSum += lr; lenSum += ll; }
            });
            var outS = new Complex[N];
            for (int k = 0; k < N; k++) outS[k] = r[k] * S[k] + dA[k];
            var o = new NonlinearOutput { Level = "carrier-resolved first order", Reflected = g.Time(outS) };
            pr.Finish(o);
            var res = new BornResult { Output = o };
            if (car != null && lenSum > 0) res.MeanDensityM3 = rhoSum / lenSum;
            return res;
        }
    }

    /// <summary>The stack's time scales over a pulse's band (absolute frequencies, rad/s; times in s).</summary>
    internal sealed class StackTimeScales
    {
        public double GdCarrierS, GdSpreadFwhmS, GdRmsS, GddCarrierS2, GddBandMeanS2;

        public static StackTimeScales For(NonlinearProblem pr, double tauS)
        {
            double wc = pr.OmegaC, half = 2 * Math.Log(2) / tauS;   // intensity spectrum FWHM 4 ln2 / tau of a TL Gaussian
            var s = new StackTimeScales { GdCarrierS = pr.GroupDelayS(wc) };
            double h = 2e-3 * wc;
            s.GddCarrierS2 = (pr.GroupDelayS(wc + h) - pr.GroupDelayS(wc - h)) / (2 * h);
            s.GddBandMeanS2 = (pr.GroupDelayS(wc + half) - pr.GroupDelayS(wc - half)) / (2 * half);
            double mn = double.MaxValue, mx = double.MinValue;
            for (int i = -40; i <= 40; i++) { double gd = pr.GroupDelayS(wc + half * i / 40.0); mn = Math.Min(mn, gd); mx = Math.Max(mx, gd); }
            s.GdSpreadFwhmS = mx - mn;
            // rms group delay weighted by the TL intensity spectrum exp(-4 ln2 Omega^2 / Dw^2)
            double sw = 0, m1 = 0, m2 = 0, dw = 2 * half;
            for (int i = -200; i <= 200; i++)
            {
                double om = 3 * dw * i / 200.0, wt = Math.Exp(-4 * Math.Log(2) * om * om / (dw * dw)), gd = pr.GroupDelayS(wc + om);
                sw += wt; m1 += wt * gd; m2 += wt * gd * gd;
            }
            m1 /= sw; s.GdRmsS = Math.Sqrt(Math.Max(0, m2 / sw - m1 * m1));
            return s;
        }
    }

    internal static class Item3Experiment
    {
        public static readonly double[] Taus = { 20, 30, 50, 80, 120, 180, 300, 600 };
        private static string F(double v, string f = "G4") => double.IsNaN(v) ? "-" : v.ToString(f, CultureInfo.InvariantCulture);

        /// <summary>sigma_K for which Level 1's mean density over the carrier layers is 1e23 m^-3 at 300 fs (first order: the Gires-Tournois mirror moved by
        /// up to 6 % between 1e23 and 1e24, the other stacks by up to 2 %).</summary>
        public static double CalibratedSigma(Item3Stack s, int K)
        {
            var pr = NonlinearProblem.FromJson(s.Request(300, s.CarrierIntensityWM2, null, Carriers(1e-30, K)), true);
            var nw = CoatingNonlinearity.Weights(pr.Stack.Incident, pr.Stack.Substrate, pr.Stack.Layers, pr.N2, 0, false, pr.OmegaC, new[] { pr.OmegaC }, pr.Carriers.Layer, K);
            double rho1PerSigma = 2e28 * Math.Pow(s.CarrierIntensityWM2, K) * 300e-15 * Math.Sqrt(Math.PI / (4 * K * Math.Log(2)));
            return 1e23 / (rho1PerSigma * nw.CarrierEtaKIntegralM / nw.CarrierThicknessM);
        }

        public static JsonObject Carriers(double sigma, int K, bool? frequencyResolved = null, string model = null)
        {
            var c = O("material", "H", "order", K, "sigmaK", sigma, "neutralDensityM3", 2e28, "effectiveMass", 0.5);
            if (frequencyResolved.HasValue) c.Set("frequencyResolved", frequencyResolved.Value);
            if (model != null) c.Set("model", model);
            return c;
        }

        /// <summary>Peak intensity for a Level 1 Kerr B of 3e-3 rad (first order).</summary>
        public static double KerrIntensity(Item3Stack s)
        {
            var pr = NonlinearProblem.FromJson(s.Request(300, 1e14, s.N2, null), true);
            var nw = CoatingNonlinearity.Weights(pr.Stack.Incident, pr.Stack.Substrate, pr.Stack.Layers, pr.N2, 0, false, pr.OmegaC, new[] { pr.OmegaC });
            return 3e-3 / (pr.OmegaC / NonlinearProblem.C * nw.N2LeffAtCarrier);
        }

        public sealed class CarrierRow
        {
            public double Tau, Ppw, Chi1, Chi2, Chi3, ChiRms, Q;
            public double D1, D3, DB, Sh1, Sh3, ShB, ShB0R0, ShBG1R0, ShBG0R1, Ph1, Ph3, PhB, A1, A3, AB;
            public double OpD, OpSh, OpShFr, OpA;
            public double L3Seconds;
        }

        /// <summary>Absorbed fraction of one output: 1 - (reflected / linear reflected).</summary>
        private static double Absorbed(NonlinearOutput o) => 1 - o.Values["reflectedFraction"] / o.Values["linearReflectedFraction"];

        /// <summary>Carriers only (n2 = 0): Level 1, Level 3, the first-order decompositions and Q at one duration.</summary>
        public static CarrierRow CarrierPoint(Item3Stack s, JsonObject frozen, double tauFs, int K, double sigma, int ppw, double gddFs2 = 0, bool op = true, bool decompose = true)
        {
            var req = s.Request(tauFs, s.CarrierIntensityWM2, null, Carriers(sigma, K), ppw, gddFs2, frozen);
            var pr = NonlinearProblem.FromJson(req, true);
            var l1 = pr.Level1(); var l3 = Fdtd1D.Run(pr, kerr: false, carriers: true);
            var born = TimeResolvedFirstOrder.Run(pr, new BornOptions { Carriers = true });
            var ts = StackTimeScales.For(pr, tauFs * 1e-15);
            var row = new CarrierRow
            {
                Tau = tauFs, Ppw = ppw, Chi1 = Math.Abs(ts.GdCarrierS) / (tauFs * 1e-15), Chi2 = ts.GdSpreadFwhmS / (tauFs * 1e-15), Chi3 = Math.Abs(ts.GddBandMeanS2) / Math.Pow(tauFs * 1e-15, 2),
                ChiRms = ts.GdRmsS / (tauFs * 1e-15), Q = born.Q,
                D1 = l1.Values["meanCarrierDensityM3"], D3 = l3.Values["meanCarrierDensityM3"], DB = born.MeanDensityM3,
                Sh1 = l1.Values["centroidShiftRadPerS"], Sh3 = l3.Values["centroidShiftRadPerS"], ShB = born.Output.Values["centroidShiftRadPerS"],
                Ph1 = l1.Values["bRad"], Ph3 = l3.Values["bRad"], PhB = born.Output.Values["bRad"],
                A1 = Absorbed(l1), A3 = l3.AbsorbedFraction, AB = Absorbed(born.Output), L3Seconds = l3.Seconds
            };
            if (decompose)
            {
                row.ShB0R0 = TimeResolvedFirstOrder.Run(pr, new BornOptions { Carriers = true, TimeResolved = false, PerFrequencyReadout = false, OmegaFactor = false }).Output.Values["centroidShiftRadPerS"];
                row.ShBG1R0 = TimeResolvedFirstOrder.Run(pr, new BornOptions { Carriers = true, TimeResolved = true, PerFrequencyReadout = false }).Output.Values["centroidShiftRadPerS"];
                row.ShBG0R1 = TimeResolvedFirstOrder.Run(pr, new BornOptions { Carriers = true, TimeResolved = false, PerFrequencyReadout = true }).Output.Values["centroidShiftRadPerS"];
            }
            else row.ShB0R0 = row.ShBG1R0 = row.ShBG0R1 = double.NaN;
            if (op)
            {
                var (d, sh, ab) = Operator(s, frozen, pr, tauFs, gddFs2, null, Carriers(sigma, K, false, "level1"));
                var (_, shFr, _) = Operator(s, frozen, pr, tauFs, gddFs2, null, Carriers(sigma, K, true, "level1"));
                row.OpD = d; row.OpSh = sh; row.OpShFr = shFr; row.OpA = ab;
            }
            else row.OpD = row.OpSh = row.OpShFr = row.OpA = double.NaN;
            return row;
        }

        /// <summary>The Level 1 operator of the fitting plugin on the same pulse and grid: mean density, spectral-centroid shift against the linear run, absorbed fraction.</summary>
        public static (double density, double shift, double absorbed) Operator(Item3Stack s, JsonObject frozen, NonlinearProblem pr, double tauFs, double gddFs2, JsonObject n2, JsonObject carriers, List<string> warnings = null)
        {
            double area = 1e-8;
            RunResult Go1(bool nl)
            {
                var op = O("kind", "coating", "stack", frozen, "n2M2PerW", nl && n2 != null ? n2 : O("H", 0.0, "L", 0.0), "areaM2", area);
                if (nl && carriers != null) op.Set("carriers", carriers);
                var t = O("id", "m", "type", "transform"); t.Set("operators", A(op));
                var pulse = O("shape", "gaussian", "centerWavelengthM", s.LambdaM, "durationFwhmS", tauFs * 1e-15, "peakPowerW", pr.PeakIntensityWM2 * area);
                if (gddFs2 != 0) pulse.Set("gddFs2", gddFs2);
                var spec = Spec(pulse, O("grid", O("auto", false, "n", pr.Grid.N, "windowS", pr.Grid.N * pr.Grid.Dt), "physics", O("selfSteepening", true, "raman", false), "stepper", O("tolerance", 1e-10)));
                return Go(Sys(t), spec);
            }
            var rn = Go1(true); var rl = Go1(false);
            warnings?.AddRange(rn.Warnings);
            double d = rn.Records[0].Values.TryGetValue("peakCarrierDensityM3", out var v) ? v : double.NaN;
            double en = rn.Output.SpectralIntensity().Sum(), el = rl.Output.SpectralIntensity().Sum();
            return (d, SpectralCentroid(rn.Output) - SpectralCentroid(rl.Output), 1 - en / el);
        }

        public sealed class KerrRow { public double Tau, Chi2, B1, B3, BB, BOp, Ratio; }

        public static KerrRow KerrPoint(Item3Stack s, JsonObject frozen, double tauFs, double intensity, int ppw)
        {
            var pr = NonlinearProblem.FromJson(s.Request(tauFs, intensity, s.N2, null, ppw, 0, frozen), true);
            var l1 = pr.Level1(); var l3 = Fdtd1D.Run(pr, kerr: true, carriers: false);
            var born = TimeResolvedFirstOrder.Run(pr, new BornOptions { Kerr = true });
            // the operator's B at the peak (its output against its linear run)
            double area = 1e-8;
            RunResult Go1(bool nl)
            {
                var op = O("kind", "coating", "stack", frozen, "n2M2PerW", nl ? s.N2 : O("H", 0.0, "L", 0.0), "areaM2", area);
                var t = O("id", "m", "type", "transform"); t.Set("operators", A(op));
                var spec = Spec(O("shape", "gaussian", "centerWavelengthM", s.LambdaM, "durationFwhmS", tauFs * 1e-15, "peakPowerW", intensity * area),
                    O("grid", O("auto", false, "n", pr.Grid.N, "windowS", pr.Grid.N * pr.Grid.Dt), "physics", O("selfSteepening", true, "raman", false), "stepper", O("tolerance", 1e-10)));
                return Go(Sys(t), spec);
            }
            double bOp = NonlinearProblem.BAtPeak(Go1(true).Output.TemporalAx(), Go1(false).Output.TemporalAx());
            var ts = StackTimeScales.For(pr, tauFs * 1e-15);
            return new KerrRow { Tau = tauFs, Chi2 = ts.GdSpreadFwhmS / (tauFs * 1e-15), B1 = l1.Values["bRad"], B3 = l3.Values["bRad"], BB = born.Output.Values["bRad"], BOp = bOp, Ratio = l1.Values["bRad"] / l3.Values["bRad"] };
        }

        /// <summary>Runs every step and writes the tables to <paramref name="path"/>; <paramref name="log"/> gets progress lines.</summary>
        public static void Run(string path, Action<string> log, string only = null)
        {
            var sb = new StringBuilder();
            void W(string line) { sb.AppendLine(line); File.WriteAllText(path, sb.ToString()); }
            W("# Item-3 experiment: tables (written by CoatingStackTimeExperiment.cs, Item3Experiment.Run)");
            W("");
            W("Ratios are Level 1 / Level 3 (L1/L3) unless named. L1 = NonlinearProblem.Level1 (carrier-weight form); L3 = the FDTD; Born = first-order reflection with the "
              + "linear time-resolved internal field and the per-frequency read-out (TimeResolvedFirstOrder); op = the fitting `coating` operator "
              + "(frequencyResolved false; 'op FR' true). chi_GD = |GD(omega_c)| / tau; chi = Delta GD over the FWHM band / tau; chi_GDD = |GDD band mean| / tau^2; "
              + "chi_rms = rms GD over the TL spectrum / tau. Density = mean over the carrier layers; shift = spectral centroid shift (blue shift > 0); "
              + "abs = absorbed fraction 1 - R_nl / R_lin.");
            foreach (var s in Item3Stack.All())
            {
                if (only != null && !only.Contains(s.Key)) continue;
                var frozen = s.Frozen();
                int K = 3; double sigma = CalibratedSigma(s, K);
                var prc = NonlinearProblem.FromJson(s.Request(300, s.CarrierIntensityWM2, null, null, 96, 0, frozen), true);
                var ts300 = StackTimeScales.For(prc, 300e-15);
                W("");
                W($"## Stack {s.Key}: {s.Name}, carrier {s.LambdaM * 1e9:F0} nm, R(carrier) = {prc.R(prc.OmegaC).Magnitude * prc.R(prc.OmegaC).Magnitude:F6}, GD(carrier) = {ts300.GdCarrierS * 1e15:F2} fs, GDD(carrier) = {ts300.GddCarrierS2 * 1e30:F1} fs^2");
                W("");
                W($"Carriers: H layers, K = {K}, sigma_K = {F(sigma)} (calibrated: L1 mean density 1e23 m^-3 at 300 fs), rho_n 2e28 m^-3, m* = 0.5, I0 = {F(s.CarrierIntensityWM2)} W/m^2, Kerr off.");

                // step 7: FDTD resolution
                W(""); W("### Step 7: FDTD resolution (carriers only; Kerr only)"); W("");
                W("| tau fs | ppw | L3 density | L3 shift rad/s | L3 phase rad | L3 abs | L3 Kerr B rad | s |"); W("|---|---|---|---|---|---|---|---|");
                double kI = KerrIntensity(s);
                var conv = new Dictionary<(double, int), (double d, double sh, double b)>();
                foreach (double tau in new[] { 20.0, 30.0, 300.0 })
                    foreach (int ppw in new[] { 96, 192, 384 })
                    {
                        var pr = NonlinearProblem.FromJson(s.Request(tau, s.CarrierIntensityWM2, null, Carriers(sigma, K), ppw, 0, frozen), true);
                        var l3 = Fdtd1D.Run(pr, false, true);
                        var prk = NonlinearProblem.FromJson(s.Request(tau, kI, s.N2, null, ppw, 0, frozen), true);
                        var l3k = Fdtd1D.Run(prk, true, false);
                        conv[(tau, ppw)] = (l3.Values["meanCarrierDensityM3"], l3.Values["centroidShiftRadPerS"], l3k.Values["bRad"]);
                        W($"| {tau} | {ppw} | {F(l3.Values["meanCarrierDensityM3"])} | {F(l3.Values["centroidShiftRadPerS"])} | {F(l3.Values["bRad"])} | {F(l3.AbsorbedFraction)} | {F(l3k.Values["bRad"])} | {l3.Seconds + l3k.Seconds:F1} |");
                        log($"{s.Key} conv tau {tau} ppw {ppw}");
                    }
                W("");
                foreach (double tau in new[] { 20.0, 30.0, 300.0 })
                {
                    var c96 = conv[(tau, 96)]; var c192 = conv[(tau, 192)]; var c384 = conv[(tau, 384)];
                    W($"* tau {tau} fs: change 192 -> 384: density {F(c384.d / c192.d - 1, "E2")}, shift {F(c384.sh / c192.sh - 1, "E2")}, Kerr B {F(c384.b / c192.b - 1, "E2")}; 96 -> 384: density {F(c384.d / c96.d - 1, "E2")}, shift {F(c384.sh / c96.sh - 1, "E2")}, Kerr B {F(c384.b / c96.b - 1, "E2")}");
                }
                int ppwUse = 192;

                // step 1 + 2 + 4: duration scan, carriers only
                W(""); W($"### Steps 1, 2, 4: duration scan, carriers only (K = {K}, ppw {ppwUse})"); W("");
                W("| tau fs | chi_GD | chi | chi_GDD | chi_rms | Q | density L1/L3 | Born/L3 | shift L1/L3 | Born/L3 | op/L3 | op FR/L3 | phase L1/L3 | Born/L3 | abs L1/L3 | Born/L3 | op/L3 | L3 shift rad/s | L3 density | L3 s |");
                W("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
                var rows = new List<CarrierRow>();
                foreach (double tau in Taus)
                {
                    var r = CarrierPoint(s, frozen, tau, K, sigma, ppwUse);
                    rows.Add(r);
                    W($"| {tau} | {F(r.Chi1, "F3")} | {F(r.Chi2, "F3")} | {F(r.Chi3, "F3")} | {F(r.ChiRms, "F3")} | {F(r.Q, "F4")} | {F(r.D1 / r.D3, "F3")} | {F(r.DB / r.D3, "F3")} | {F(r.Sh1 / r.Sh3, "F3")} | {F(r.ShB / r.Sh3, "F3")} | {F(r.OpSh / r.Sh3, "F3")} | {F(r.OpShFr / r.Sh3, "F3")} | {F(r.Ph1 / r.Ph3, "F3")} | {F(r.PhB / r.Ph3, "F3")} | {F(r.A1 / r.A3, "F3")} | {F(r.AB / r.A3, "F3")} | {F(r.OpA / r.A3, "F3")} | {F(r.Sh3, "E3")} | {F(r.D3, "E3")} | {r.L3Seconds:F1} |");
                    log($"{s.Key} carriers tau {tau}: shift L1/L3 {r.Sh1 / r.Sh3:F3}, Born/L3 {r.ShB / r.Sh3:F3}, density L1/L3 {r.D1 / r.D3:F3}, Q {r.Q:F3}");
                }
                W(""); W("Step 4 decomposition of the blue shift (first order, relative to L3): G0R0 = carrier pattern and carrier read-out at k_c (= Level 1); G1R0 = time-resolved generation, carrier read-out; G0R1 = carrier generation, per-frequency read-out w(z, omega); G1R1 = Born."); W("");
                W("| tau fs | G0R0/L3 | G1R0/L3 | G0R1/L3 | G1R1/L3 | L1/L3 |"); W("|---|---|---|---|---|---|");
                foreach (var r in rows) W($"| {r.Tau} | {F(r.ShB0R0 / r.Sh3, "F3")} | {F(r.ShBG1R0 / r.Sh3, "F3")} | {F(r.ShBG0R1 / r.Sh3, "F3")} | {F(r.ShB / r.Sh3, "F3")} | {F(r.Sh1 / r.Sh3, "F3")} |");

                // Kerr on, carriers off
                W(""); W($"### Step 1, Kerr only (I0 = {F(kI)} W/m^2: Level 1 B = 3e-3 rad)"); W("");
                W("| tau fs | chi | B L1 | B L3 | B Born | B op | L1/L3 | Born/L3 | op/L3 |"); W("|---|---|---|---|---|---|---|---|---|");
                foreach (double tau in Taus)
                {
                    var k = KerrPoint(s, frozen, tau, kI, ppwUse);
                    W($"| {tau} | {F(k.Chi2, "F3")} | {F(k.B1, "E4")} | {F(k.B3, "E4")} | {F(k.BB, "E4")} | {F(k.BOp, "E4")} | {F(k.Ratio, "F3")} | {F(k.BB / k.B3, "F3")} | {F(k.BOp / k.B3, "F3")} |");
                    log($"{s.Key} kerr tau {tau}: L1/L3 {k.Ratio:F3}");
                }

                // Kerr and carriers together: the blue shift
                W(""); W("### Kerr and carriers together (carrier intensity, n2 on): blue shift"); W("");
                W("| tau fs | shift L1 | shift L3 | L1/L3 | Born/L3 |"); W("|---|---|---|---|---|");
                foreach (double tau in new[] { 30.0, 180.0, 300.0 })
                {
                    var pr = NonlinearProblem.FromJson(s.Request(tau, s.CarrierIntensityWM2, s.N2, Carriers(sigma, K), ppwUse, 0, frozen), true);
                    var l1 = pr.Level1(); var l3 = Fdtd1D.Run(pr, true, true); var b = TimeResolvedFirstOrder.Run(pr, new BornOptions { Kerr = true, Carriers = true });
                    W($"| {tau} | {F(l1.Values["centroidShiftRadPerS"], "E3")} | {F(l3.Values["centroidShiftRadPerS"], "E3")} | {F(l1.Values["centroidShiftRadPerS"] / l3.Values["centroidShiftRadPerS"], "F3")} | {F(b.Output.Values["centroidShiftRadPerS"] / l3.Values["centroidShiftRadPerS"], "F3")} |");
                }

                // step 3: K
                W(""); W("### Step 3: order K at 30 fs and 300 fs (carriers only)"); W("");
                W("| K | tau fs | Q | density L1/L3 | shift L1/L3 | shift Born/L3 | Q^-1 | |"); W("|---|---|---|---|---|---|---|---|");
                foreach (int k in new[] { 1, 2, 3, 4 })
                    foreach (double tau in new[] { 30.0, 300.0 })
                    {
                        var r = CarrierPoint(s, frozen, tau, k, CalibratedSigma(s, k), ppwUse, 0, op: false, decompose: false);
                        W($"| {k} | {tau} | {F(r.Q, "F4")} | {F(r.D1 / r.D3, "F3")} | {F(r.Sh1 / r.Sh3, "F3")} | {F(r.ShB / r.Sh3, "F3")} | {F(1 / r.Q, "F3")} | |");
                        log($"{s.Key} K {k} tau {tau}");
                    }

                // linearity check
                W(""); W("Linearity (sigma x 0.1, 1, 10):"); W("");
                W("| tau fs | sigma factor | density L1/L3 | shift L1/L3 | shift Born/L3 | L3 density |"); W("|---|---|---|---|---|---|");
                foreach (double tau in new[] { 30.0, 300.0 })
                    foreach (double f in new[] { 0.1, 1.0, 10.0 })
                    {
                        var r = CarrierPoint(s, frozen, tau, K, f * sigma, ppwUse, 0, false, false);
                        W($"| {tau} | {f} | {F(r.D1 / r.D3, "F4")} | {F(r.Sh1 / r.Sh3, "F4")} | {F(r.ShB / r.Sh3, "F4")} | {F(r.D3, "E3")} |");
                    }

                // the short-pulse residual of the first-order theory against the FDTD: Drude at every frequency (the current of electrons born at rest) and the
                // FDTD's generation from the trailing one-period average of E^2
                W(""); W("Short-pulse residual of Born against L3 (blue shift): carrier Drude; frequency-resolved Drude (FR, the current of electrons born at rest); FR and generation from the trailing one-period average (as the FDTD)"); W("");
                W("| K | tau fs | Born/L3 | Born FR/L3 | Born FR + period average/L3 |"); W("|---|---|---|---|---|");
                foreach (int k in new[] { 1, 3 })
                    foreach (double tau in new[] { 20.0, 30.0 })
                    {
                        var pr = NonlinearProblem.FromJson(s.Request(tau, s.CarrierIntensityWM2, null, Carriers(CalibratedSigma(s, k), k), ppwUse, 0, frozen), true);
                        double sh3 = Fdtd1D.Run(pr, false, true).Values["centroidShiftRadPerS"];
                        double Sh(BornOptions o) => TimeResolvedFirstOrder.Run(pr, o).Output.Values["centroidShiftRadPerS"] / sh3;
                        W($"| {k} | {tau} | {F(Sh(new BornOptions { Carriers = true }), "F4")} | {F(Sh(new BornOptions { Carriers = true, FrequencyResolvedDrude = true }), "F4")} | {F(Sh(new BornOptions { Carriers = true, FrequencyResolvedDrude = true, PeriodAverage = true }), "F4")} |");
                    }

                // step 6: input chirp
                double gddStack = ts300.GddBandMeanS2 * 1e30;
                var ts30 = StackTimeScales.For(prc, 30e-15);
                W(""); W($"### Step 6: input chirp at 30 fs (gddFs2 = +-|GDD of the stack over the 30 fs band| = {Math.Abs(ts30.GddBandMeanS2 * 1e30):F1} fs^2; peak intensity kept)"); W("");
                W("| gddFs2 | density L1/L3 | shift L1/L3 | shift Born/L3 | Q |"); W("|---|---|---|---|---|");
                foreach (double sg in new[] { -1.0, 0.0, 1.0 })
                {
                    double gdd = sg * Math.Abs(ts30.GddBandMeanS2 * 1e30);
                    var r = CarrierPoint(s, frozen, 30, K, sigma, ppwUse, gdd, op: false, decompose: false);
                    W($"| {F(gdd, "F1")} | {F(r.D1 / r.D3, "F3")} | {F(r.Sh1 / r.Sh3, "F3")} | {F(r.ShB / r.Sh3, "F3")} | {F(r.Q, "F4")} |");
                }

                // step 5: Level 2 dispersive / nondispersive
                W(""); W("### Step 5: Level 2 with the materials' dispersion (nondispersive false) and without (true), against L3 (always nondispersive)"); W("");
                W("| tau fs | quantity | L2 nondispersive / L3 | L2 dispersive / L3 | L1 / L3 |"); W("|---|---|---|---|---|");
                foreach (double tau in new[] { 30.0, 300.0 })
                {
                    var reqC = s.Request(tau, s.CarrierIntensityWM2, null, Carriers(sigma, K), ppwUse);
                    var prN = NonlinearProblem.FromJson(reqC, true); var prD = NonlinearProblem.FromJson(reqC, false);
                    var l3 = Fdtd1D.Run(prN, false, true); var l2n = QuasiStaticTmm.Run(prN); var l2d = QuasiStaticTmm.Run(prD); var l1 = prN.Level1();
                    W($"| {tau} | shift | {F(l2n.Values["centroidShiftRadPerS"] / l3.Values["centroidShiftRadPerS"], "F3")} | {F(l2d.Values["centroidShiftRadPerS"] / l3.Values["centroidShiftRadPerS"], "F3")} | {F(l1.Values["centroidShiftRadPerS"] / l3.Values["centroidShiftRadPerS"], "F3")} |");
                    W($"| {tau} | density | {F(l2n.Values["meanCarrierDensityM3"] / l3.Values["meanCarrierDensityM3"], "F3")} | {F(l2d.Values["meanCarrierDensityM3"] / l3.Values["meanCarrierDensityM3"], "F3")} | {F(l1.Values["meanCarrierDensityM3"] / l3.Values["meanCarrierDensityM3"], "F3")} |");
                    var reqK = s.Request(tau, kI, s.N2, null, ppwUse);
                    var pkN = NonlinearProblem.FromJson(reqK, true); var pkD = NonlinearProblem.FromJson(reqK, false);
                    var k3 = Fdtd1D.Run(pkN, true, false);
                    W($"| {tau} | Kerr B | {F(QuasiStaticTmm.Run(pkN).Values["bRad"] / k3.Values["bRad"], "F3")} | {F(QuasiStaticTmm.Run(pkD).Values["bRad"] / k3.Values["bRad"], "F3")} | {F(pkN.Level1().Values["bRad"] / k3.Values["bRad"], "F3")} |");
                    log($"{s.Key} L2 tau {tau}");
                }
            }
            log("written " + path);
        }
    }
    /// <summary>The B3b experiments on the open review points of B3 (docs/design/notes/b3b.internal.md): where the Drude 1 / omega sits, the ionisation
    /// current, the envelope grid, the carrier-resolved first-order reference, the sign of the half-period lag, Kerr and carriers together.</summary>
    internal static class B3bExperiment
    {
        private static string F(double v, string f = "F4") => double.IsNaN(v) ? "-" : v.ToString(f, CultureInfo.InvariantCulture);
        public static int LPpw = 192;
        public static double[] LTaus = { 20, 30, 50, 120, 300 };
        public static string LStacks;

        public static void Run(string path, Action<string> log, string parts)
        {
            var sb = new StringBuilder();
            void W(string line) { sb.AppendLine(line); File.WriteAllText(path, sb.ToString()); }
            bool Part(string p) => string.IsNullOrEmpty(parts) || parts.Contains(p);
            int ppw = 192;
            if (Part("a"))
            {
                W("## (a) Where the Drude 1 / omega sits, the ionisation current, the envelope grid: blue shift of the first-order references / FDTD (K = 1, 3; ppw " + ppw + ")");
                W("");
                W("Columns: Born with the carrier Drude (B3's), born at rest (1 / omega^2 at the output: the FDTD's J), drift (J = rho v: 1 / omega' inside, 1 / omega outside), "
                  + "born at rest + ionisation as a real current (1 / omega), the same + trailing period average, the same on a 4x finer envelope grid; CR = carrier-resolved first order "
                  + "(real field, continuous ring average, the FDTD's physics without its lattice), CR without the 2 omega_c ripple. Then density and carrier phase at the peak of CR / FDTD.");
                W("");
                W("| stack | K | tau fs | L3 shift rad/s | carrier | at rest | drift | rest + Jion | + period avg | + grid x4 | CR | CR no ripple | CR density | CR phase | at rest + Jion + avg phase |");
                W("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
                foreach (var s in Item3Stack.All())
                {
                    var frozen = s.Frozen();
                    foreach (int K in new[] { 1, 3 })
                    {
                        double sigma = Item3Experiment.CalibratedSigma(s, K);
                        foreach (double tau in new[] { 20.0, 30.0, 50.0 })
                        {
                            if (K == 1 && tau == 50) continue;
                            var pr = NonlinearProblem.FromJson(s.Request(tau, s.CarrierIntensityWM2, null, Item3Experiment.Carriers(sigma, K), ppw, 0, frozen), true);
                            var l3 = Fdtd1D.Run(pr, false, true);
                            double sh3 = l3.Values["centroidShiftRadPerS"], ph3 = l3.Values["bRad"], d3 = l3.Values["meanCarrierDensityM3"];
                            double Sh(BornOptions o) => TimeResolvedFirstOrder.Run(pr, o).Output.Values["centroidShiftRadPerS"] / sh3;
                            var full = new BornOptions { Carriers = true, Drude = DrudeForm.BornAtRest, IonisationCurrent = true, PeriodAverage = true };
                            var fullRes = TimeResolvedFirstOrder.Run(pr, full);
                            var cr = CarrierResolvedFirstOrder.Run(pr, false, true);
                            var crn = CarrierResolvedFirstOrder.Run(pr, false, true, ripple: false);
                            W($"| {s.Key} | {K} | {tau} | {F(sh3, "E3")} | {F(Sh(new BornOptions { Carriers = true }))} | {F(Sh(new BornOptions { Carriers = true, Drude = DrudeForm.BornAtRest }))} | {F(Sh(new BornOptions { Carriers = true, Drude = DrudeForm.Drift }))} | {F(Sh(new BornOptions { Carriers = true, Drude = DrudeForm.BornAtRest, IonisationCurrent = true }))} | {F(fullRes.Output.Values["centroidShiftRadPerS"] / sh3)} | {F(Sh(new BornOptions { Carriers = true, Drude = DrudeForm.BornAtRest, IonisationCurrent = true, PeriodAverage = true, Upsample = 4 }))} | {F(cr.Output.Values["centroidShiftRadPerS"] / sh3)} | {F(crn.Output.Values["centroidShiftRadPerS"] / sh3)} | {F(cr.MeanDensityM3 / d3)} | {F(cr.Output.Values["bRad"] / ph3)} | {F(fullRes.Output.Values["bRad"] / ph3)} |");
                            log($"(a) {s.Key} K {K} tau {tau} done");
                        }
                    }
                }
            }
            if (Part("b"))
            {
                W(""); W("## (b) Sign of the half-period lag: carrier phase at the peak / FDTD (born at rest, ionisation current), trailing (+) and leading (-) average, none; "
                  + "the FDTD phase at the peak converges at first order in 1 / ppw, so it is extrapolated: phi_inf = 2 phi_384 - phi_192"); W("");
                W("| stack | tau fs | FDTD 192 | FDTD 384 | FDTD extrapolated | no average | trailing (+T/2) | leading (-T/2) | CR |"); W("|---|---|---|---|---|---|---|---|---|");
                foreach (var s in Item3Stack.All())
                {
                    var frozen = s.Frozen(); double sigma = Item3Experiment.CalibratedSigma(s, 3);
                    foreach (double tau in new[] { 30.0, 120.0 })
                    {
                        var pr = NonlinearProblem.FromJson(s.Request(tau, s.CarrierIntensityWM2, null, Item3Experiment.Carriers(sigma, 3), 192, 0, frozen), true);
                        var pr4 = NonlinearProblem.FromJson(s.Request(tau, s.CarrierIntensityWM2, null, Item3Experiment.Carriers(sigma, 3), 384, 0, frozen), true);
                        double p192 = Fdtd1D.Run(pr, false, true).Values["bRad"], p384 = Fdtd1D.Run(pr4, false, true).Values["bRad"], ph3 = 2 * p384 - p192;
                        double Ph(bool avg, double sg) => TimeResolvedFirstOrder.Run(pr, new BornOptions { Carriers = true, Drude = DrudeForm.BornAtRest, IonisationCurrent = true, PeriodAverage = avg, PeriodAverageSign = sg }).Output.Values["bRad"] / ph3;
                        W($"| {s.Key} | {tau} | {F(p192, "E4")} | {F(p384, "E4")} | {F(ph3, "E4")} | {F(Ph(false, 1))} | {F(Ph(true, 1))} | {F(Ph(true, -1))} | {F(CarrierResolvedFirstOrder.Run(pr, false, true).Output.Values["bRad"] / ph3)} |");
                        log($"(b) {s.Key} {tau}");
                    }
                }
            }
            if (Part("l"))
            {
                W(""); W("## Level 1.5 operator against the FDTD (K = 3, Kerr off; ppw " + LPpw + "): d = |op / L3 - 1|, and op / L3"); W("");
                W("| stack | tau fs | Q | L1 op density | L1.5 op density | L1 op shift | L1.5 op shift | L1 op absorbed | L1.5 op absorbed | L1 op s | L1.5 op s |");
                W("|---|---|---|---|---|---|---|---|---|---|---|");
                foreach (var s in Item3Stack.All())
                {
                    if (LStacks != null && !LStacks.Contains(s.Key)) continue;
                    var frozen = s.Frozen(); double sigma = Item3Experiment.CalibratedSigma(s, 3);
                    foreach (double tau in LTaus)
                    {
                        var pr = NonlinearProblem.FromJson(s.Request(tau, s.CarrierIntensityWM2, null, Item3Experiment.Carriers(sigma, 3), LPpw, 0, frozen), true);
                        var l3 = Fdtd1D.Run(pr, false, true);
                        double d3 = l3.Values["meanCarrierDensityM3"], sh3 = l3.Values["centroidShiftRadPerS"], a3 = l3.AbsorbedFraction;
                        var sw1 = System.Diagnostics.Stopwatch.StartNew();
                        var o1 = Item3Experiment.Operator(s, frozen, pr, tau, 0, null, Item3Experiment.Carriers(sigma, 3, true, "level1")); double t1 = sw1.Elapsed.TotalSeconds;
                        sw1.Restart();
                        var o15 = Item3Experiment.Operator(s, frozen, pr, tau, 0, null, Item3Experiment.Carriers(sigma, 3, true, "level1.5")); double t15 = sw1.Elapsed.TotalSeconds;
                        double q = TimeResolvedFirstOrder.Run(pr, new BornOptions { Carriers = true }).Q;
                        W($"| {s.Key} | {tau} | {F(q)} | {F(o1.density / d3)} | {F(o15.density / d3)} | {F(o1.shift / sh3)} | {F(o15.shift / sh3)} | {F(o1.absorbed / a3)} | {F(o15.absorbed / a3)} | {F(t1, "F2")} | {F(t15, "F2")} |");
                        log($"(l) {s.Key} {tau}: L1.5 density {o15.density / d3:F4} shift {o15.shift / sh3:F4} abs {o15.absorbed / a3:F4}");
                    }
                }
            }
            if (Part("g"))
            {
                W(""); W("## Group delay over the band: chi_c = |GD(omega_c)| / tau, chi_band = max |GD| over the intensity FWHM band / tau, x = Delta omega_FWHM / omega_c"); W("");
                W("| stack | tau fs | chi_c | chi_band | chi_band(1/e^2) | x |"); W("|---|---|---|---|---|---|");
                foreach (var s in Item3Stack.All())
                {
                    var pr0 = NonlinearProblem.FromJson(s.Request(300, s.CarrierIntensityWM2, null, null, 96, 0, s.Frozen()), true);
                    foreach (double tau in Item3Experiment.Taus)
                    {
                        double dw = 4 * Math.Log(2) / (tau * 1e-15), m1 = 0, m2 = 0;
                        for (int i = -100; i <= 100; i++) { double gd = Math.Abs(pr0.GroupDelayS(pr0.OmegaC + dw / 2 * i / 100.0)); m1 = Math.Max(m1, gd); gd = Math.Abs(pr0.GroupDelayS(pr0.OmegaC + dw / 2 * 1.699 * i / 100.0)); m2 = Math.Max(m2, gd); }
                        W($"| {s.Key} | {tau} | {F(Math.Abs(pr0.GroupDelayS(pr0.OmegaC)) / (tau * 1e-15), "F3")} | {F(m1 / (tau * 1e-15), "F3")} | {F(m2 / (tau * 1e-15), "F3")} | {F(dw / pr0.OmegaC, "F4")} |");
                    }
                }
            }
            if (Part("e"))
            {
                W(""); W("## (e) Kerr and carriers together at 30 fs: centroid shifts (rad/s), FDTD and first order (born at rest, ionisation current, period average)"); W("");
                W("| stack | I0 factor | L3 Kerr+car | L3 car | L3 Kerr | L3 sum - both | Born Kerr+car | Born car | Born Kerr | CR Kerr | Born/L3 both | (Born car + L3 Kerr)/L3 both |");
                W("|---|---|---|---|---|---|---|---|---|---|---|---|");
                foreach (var s in Item3Stack.All())
                {
                    var frozen = s.Frozen(); double sigma = Item3Experiment.CalibratedSigma(s, 3);
                    foreach (double f in new[] { 0.5, 1.0 })
                    {
                        var c = Item3Experiment.Carriers(sigma * Math.Pow(1 / f, 3) , 3);
                        var pr = NonlinearProblem.FromJson(s.Request(30, f * s.CarrierIntensityWM2, s.N2, c, ppw, 0, frozen), true);
                        double both = Fdtd1D.Run(pr, true, true).Values["centroidShiftRadPerS"], car = Fdtd1D.Run(pr, false, true).Values["centroidShiftRadPerS"], ker = Fdtd1D.Run(pr, true, false).Values["centroidShiftRadPerS"];
                        var o = new BornOptions { Carriers = true, Drude = DrudeForm.BornAtRest, IonisationCurrent = true, PeriodAverage = true };
                        double bb = TimeResolvedFirstOrder.Run(pr, new BornOptions { Carriers = true, Kerr = true, Drude = DrudeForm.BornAtRest, IonisationCurrent = true, PeriodAverage = true }).Output.Values["centroidShiftRadPerS"];
                        double bc = TimeResolvedFirstOrder.Run(pr, o).Output.Values["centroidShiftRadPerS"];
                        double bk = TimeResolvedFirstOrder.Run(pr, new BornOptions { Kerr = true }).Output.Values["centroidShiftRadPerS"];
                        double ck = CarrierResolvedFirstOrder.Run(pr, true, false).Output.Values["centroidShiftRadPerS"];
                        W($"| {s.Key} | {f} | {F(both, "E3")} | {F(car, "E3")} | {F(ker, "E3")} | {F(car + ker - both, "E3")} | {F(bb, "E3")} | {F(bc, "E3")} | {F(bk, "E3")} | {F(ck, "E3")} | {F(bb / both)} | {F((bc + ker) / both)} |");
                        log($"(e) {s.Key} {f}");
                    }
                }
            }
            log("written " + path);
        }
    }
}

