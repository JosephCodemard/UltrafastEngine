// CoatingLevelOneAndAHalfTests.cs -- Level 1.5 free carriers of the fitting plugin's `coating` operator (carriers.model "level1.5", the default with a stack:
// the carriers of each sample depth from the linear time-resolved internal field, read out at every frequency; core CoatingDepthFields and
// CoatingCarrierResponse) against the 1-D FDTD (Level 3) on the three stacks of the item-3 experiment, the instantaneous-stack limit (= Level 1), the
// depth convergence, the order K, the 1 / Q identity of Level 1, avalanche per depth, and the validity warning (core CoatingTimeScale): the bandwidth
// term, a carrier at a group-delay minimum, the warning dedupe, the multi-peaked spectrum, the group delay of a single layer (negative) and a gammaTable.
// Stacks, FDTD runs and the first-order references: CoatingStackTimeExperiment.cs. Docs: docs/plugins/coatings.md#where-level-1-holds; analysis
// docs/design/notes/b3b.internal.md (internal).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: Level 1.5 free carriers (time-resolved internal field) and where the levels hold")]
    public class CoatingLevelOneAndAHalfTests
    {
        // ------------------------------------------------------------------ against the FDTD

        /// <summary>Level 1.5 operator and FDTD (96 cells per wavelength) on one stack and duration, K-photon carriers in H, Kerr off:
        /// (density, blue shift, absorbed) of the operator over the FDTD's.</summary>
        internal static (double d, double s, double a, double q) AgainstFdtd(Item3Stack st, double tau, int K = 3, string model = "level1.5")
        {
            var fr = st.Frozen(); double sigma = Item3Experiment.CalibratedSigma(st, K);
            var pr = NonlinearProblem.FromJson(st.Request(tau, st.CarrierIntensityWM2, null, Item3Experiment.Carriers(sigma, K), 96, 0, fr), true);
            var l3 = Fdtd1D.Run(pr, false, true);
            var o = Item3Experiment.Operator(st, fr, pr, tau, 0, null, Item3Experiment.Carriers(sigma, K, true, model));
            double q = TimeResolvedFirstOrder.Run(pr, new BornOptions { Carriers = true }).Q;
            // the reflected energy lost (the operator's output is the reflected pulse): 1 - R_nl / R_lin of the FDTD
            double a3 = 1 - l3.Values["reflectedFraction"] / l3.Values["linearReflectedFraction"];
            return (o.density / l3.Values["meanCarrierDensityM3"], o.shift / l3.Values["centroidShiftRadPerS"], o.absorbed / a3, q);
        }

        private static void Scan(double[] taus)
        {
            foreach (var st in Item3Stack.All())
                foreach (double tau in taus)
                {
                    var (d, s, a, q) = AgainstFdtd(st, tau);
                    Console.WriteLine($"    {st.Key} {tau} fs (Q {q:F3}): Level 1.5 / FDTD density {d:F4}, blue shift {s:F4}, absorbed {a:F4}");
                    Assert.Close(1, d, 0.02, 0, $"{st.Key} {tau} fs: density");
                    Assert.Close(1, a, 0.03, 0, $"{st.Key} {tau} fs: absorbed energy");
                    Assert.Close(1, s, tau < 30 ? 0.08 : 0.06, 0, $"{st.Key} {tau} fs: blue shift");
                }
        }

        [Test(Category = "coatings", Reference = "the 1-D FDTD (Level 3: Maxwell's equations with the Drude current and the K-photon current, an independent solution) on the quarter-wave, double-chirped and Gires-Tournois mirrors at 30 and 120 fs, K = 3, first order in the density; Level 1 of the same operator is 3.0 times the FDTD's density on the double-chirped mirror at 30 fs", Tolerance = "d = |Level 1.5 / FDTD - 1|: density 2 %, absorbed 3 %, blue shift 6 % (measured at most 0.6 %, 1.5 %, 4.9 %; the FDTD moves by < 0.8 % from 96 to 384 cells per wavelength; the rest of the blue-shift difference is the FDTD's trailing one-period average of E^2, b3b.internal.md (a))")]
        public void FollowsTheFdtd_OnThreeStacks_At30And120fs()
        {
            Scan(new[] { 30.0, 120.0 });
            var (d1, s1, _, _) = AgainstFdtd(Item3Stack.B(), 30, 3, "level1");
            Console.WriteLine($"    Level 1 on the double-chirped mirror at 30 fs: density {d1:F3}, blue shift {s1:F3} times the FDTD's");
            Assert.Greater(d1, 2.5, "Level 1 is far off there (the reason for Level 1.5)");
        }

        [Test(Category = "coatings", Slow = true, Reference = "the 1-D FDTD on the three stacks at 20, 30, 50, 120 and 300 fs (K = 3), as the fast test", Tolerance = "density 2 %, absorbed 3 %, blue shift 6 % (8 % at 20 fs); measured at most 1.4 %, 2.6 %, 4.9 % (6.6 % at 20 fs, the Gires-Tournois mirror)")]
        public void FollowsTheFdtd_DurationScan20To300fs()
        {
            Scan(new[] { 20.0, 30.0, 50.0, 120.0, 300.0 });
        }

        [Test(Category = "coatings", Reference = "the 1-D FDTD on the double-chirped mirror at 30 fs for K = 1, 2, 4 (the multiphoton order sets how strongly the stretched internal pulse matters); Level 1's density over the FDTD's = 1 / Q, Q = int int I_loc^K dz dt / (int eta^K dz int I^K dt) of the linear time-resolved field, for each K", Tolerance = "Level 1.5: density 2 %, blue shift 6 %; Level 1 against 1 / Q: 3 % (measured below 1 %)")]
        public void OrderK_Level15FollowsTheFdtd_LevelOneIsOffByOneOverQ()
        {
            var st = Item3Stack.B(); var fr = st.Frozen();
            double prev = 0;
            foreach (int K in new[] { 1, 2, 4 })
            {
                var (d, s, _, q) = AgainstFdtd(st, 30, K);
                double sigma = Item3Experiment.CalibratedSigma(st, K);
                var pr = NonlinearProblem.FromJson(st.Request(30, st.CarrierIntensityWM2, null, Item3Experiment.Carriers(sigma, K), 96, 0, fr), true);
                double l1 = pr.Level1().Values["meanCarrierDensityM3"] / Fdtd1D.Run(pr, false, true).Values["meanCarrierDensityM3"];
                Console.WriteLine($"    K = {K}: Q {q:F4}; Level 1.5 / FDTD density {d:F4}, blue shift {s:F4}; Level 1 / FDTD density {l1:F3} (1 / Q {1 / q:F3})");
                Assert.Close(1, d, 0.02, 0, "Level 1.5 density, K = " + K);
                Assert.Close(1, s, 0.06, 0, "Level 1.5 blue shift, K = " + K);
                Assert.Close(1 / q, l1, 0.03, 0, "Level 1 density = 1 / Q, K = " + K);
                Assert.Greater(l1, prev, "Level 1's error grows with K");
                prev = l1;
            }
        }

        [Test(Category = "coatings", Reference = "the 1-D FDTD on the Gires-Tournois mirror at 30 fs (K = 3): Level 1's density over the FDTD's equals 1 / Q of the linear time-resolved internal field (Q = 0.50: the stored light stretches the internal pulse); the operator reports the same Q (coatingQ) as the first-order reference", Tolerance = "1 / Q: 3 % (measured 0.4 %); coatingQ against the reference's Q: 1e-3")]
        public void GiresTournoisAt30fs_LevelOneDensityIsOneOverQ()
        {
            var st = Item3Stack.C(); var fr = st.Frozen(); double sigma = Item3Experiment.CalibratedSigma(st, 3);
            var pr = NonlinearProblem.FromJson(st.Request(30, st.CarrierIntensityWM2, null, Item3Experiment.Carriers(sigma, 3), 96, 0, fr), true);
            double q = TimeResolvedFirstOrder.Run(pr, new BornOptions { Carriers = true }).Q;
            double ratio = pr.Level1().Values["meanCarrierDensityM3"] / Fdtd1D.Run(pr, false, true).Values["meanCarrierDensityM3"];
            var run = OperatorRun(st, 30, Item3Experiment.Carriers(sigma, 3, true, "level1.5"));
            double qOp = run.Records[0].Values["coatingQ"];
            Console.WriteLine($"    Q {q:F4} (operator {qOp:F4}); Level 1 / FDTD density {ratio:F4}, 1 / Q {1 / q:F4}");
            Assert.Close(1 / q, ratio, 0.03, 0, "Level 1 density over the FDTD's = 1 / Q");
            Assert.Close(q, qOp, 1e-3, 0, "the operator's coatingQ");
        }

        // ------------------------------------------------------------------ limits and numerics

        /// <summary>One operator run (the transform with a coating, K-photon carriers, Kerr off unless n2 is given) on the stack's pulse and grid.</summary>
        internal static RunResult OperatorRun(Item3Stack st, double tau, JsonObject carriers, JsonObject n2 = null, double intensityFactor = 1, int copies = 1)
        {
            var fr = st.Frozen();
            var pr = NonlinearProblem.FromJson(st.Request(tau, st.CarrierIntensityWM2, null, null, 96, 0, fr), true);
            var op = O("kind", "coating", "stack", fr, "n2M2PerW", n2 ?? O("H", 0.0, "L", 0.0), "areaM2", 1e-8);
            if (carriers != null) op.Set("carriers", carriers);
            var els = new List<JsonObject>();
            var t = O("id", "m0", "type", "transform"); t.Set("operators", A(op)); els.Add(t);
            for (int i = 1; i < copies; i++) els.Add(O("id", "m" + i, "sameAs", "m0"));
            var spec = Spec(O("shape", "gaussian", "centerWavelengthM", st.LambdaM, "durationFwhmS", tau * 1e-15, "peakPowerW", intensityFactor * st.CarrierIntensityWM2 * 1e-8),
                O("grid", O("auto", false, "n", pr.Grid.N, "windowS", pr.Grid.N * pr.Grid.Dt), "physics", O("selfSteepening", true, "raman", false), "stepper", O("tolerance", 1e-10)));
            return Go(Sys(els.ToArray()), spec);
        }

        private static double MaxDiff(Complex[] a, Complex[] b) => a.Zip(b, (x, y) => (x - y).Magnitude).Max();

        /// <summary>The coating operator applied directly (no engine run: the field before the stack's linear reflection) to the stack's Gaussian on the
        /// stack's grid; <paramref name="configure"/> sets per-instance switches (instantaneous fields, depth panels).</summary>
        internal static (PulseField output, TransformContext tc) DirectRun(Item3Stack st, double tau, JsonObject carriers, Action<CoatingOperator> configure = null, JsonObject n2 = null, int refine = 1)
        {
            var fr = st.Frozen();
            var pr = NonlinearProblem.FromJson(st.Request(tau, st.CarrierIntensityWM2, null, null, 96, 0, fr), true);
            var spec = O("kind", "coating", "stack", fr, "n2M2PerW", n2 ?? O("H", 0.0, "L", 0.0), "areaM2", 1e-8);
            if (carriers != null) spec.Set("carriers", carriers);
            var tc = new TransformContext { ElementId = "m0", Omega0 = 2 * Math.PI * 2.99792458e8 / st.LambdaM };
            var op = (CoatingOperator)TransformOperators.Create(spec, 0, tc);
            configure?.Invoke(op);
            var p = GaussPulse(st.LambdaM, tau * 1e-15, st.CarrierIntensityWM2 * 1e-8, pr.Grid.N * refine, pr.Grid.N * pr.Grid.Dt);
            return (op.Apply(p), tc);
        }

        private static (double change, double phys, double lim) LimitDifferences(Item3Stack st, double sigma, double tau, int refine = 1)
        {
            var l0 = DirectRun(st, tau, null, refine: refine).output.TemporalAx();
            var l1 = DirectRun(st, tau, Item3Experiment.Carriers(sigma, 3, true, "level1"), refine: refine).output.TemporalAx();
            var l15 = DirectRun(st, tau, Item3Experiment.Carriers(sigma, 3, true, "level1.5"), refine: refine).output.TemporalAx();
            var l15i = DirectRun(st, tau, Item3Experiment.Carriers(sigma, 3, true, "level1.5"), op => op.InstantaneousFields = true, refine: refine).output.TemporalAx();
            double amax = l1.Max(z => z.Magnitude);
            return (MaxDiff(l1, l0) / amax, MaxDiff(l15, l1) / amax, MaxDiff(l15i, l1) / amax);
        }

        [Test(Category = "coatings", Reference = "identity: with the generating field replaced by the carrier standing wave E(z, omega_c) A(t) and the read-out by E(z, omega_c) r(omega) / r(omega_c) (a stack that answers at once) Level 1.5 is Level 1 (the K3 carrier segment with the effective enhancement, path and Drude index) at first order in the carrier change and in the limit of a small time step: Level 1's core rate equation (forward Euler) gives at each sample the density before the step, Level 1.5 the mean of before and after, so the two differ by a lag of half a step, first order in dt (halving dt halves the difference; Richardson's extrapolation removes it). 40-layer quarter-wave mirror (|r| = 1 - 1e-7: Level 1 takes the weight Re(E^2 / r), exact for |r| = 1); the 20-layer mirror (R = 0.998: Level 1 drops Im(E^2 / r), 9e-4 of the change); the physical 20-layer mirror at 200 fs (group delay 2.7 fs) differs from Level 1 by 1 % of the change", Tolerance = "difference ratio between time steps dt and dt / 2: 2 to 5 % (measured 2.00-2.02); extrapolated difference, 40 layers: 1e-4 of the change (measured 3.7e-6); 20 layers: 2e-3 (the complex weight; measured 1e-4); 20 layers at 200 fs and dt / 16: 2 % of the change (measured 1.06 %); carrier change about 1e-5 of the field (first order)")]
        public void InTheInstantaneousLimit_LevelOneAndAHalfIsLevelOne()
        {
            var a40 = Item3Stack.A(); a40.Stack = CoatingValidationTests.QwStack(40);
            var a20 = Item3Stack.A();
            double s40 = Item3Experiment.CalibratedSigma(a40, 3) * 0.03, s20 = Item3Experiment.CalibratedSigma(a20, 3) * 0.03;
            var d40 = new Dictionary<int, (double c, double p, double l)>(); var d20 = new Dictionary<int, (double c, double p, double l)>();
            foreach (int m in new[] { 4, 8, 16 }) { d40[m] = LimitDifferences(a40, s40, 200, m); d20[m] = LimitDifferences(a20, s20, 200, m); }
            double Rel(Dictionary<int, (double c, double p, double l)> d, int m) => d[m].l / d[m].c;
            double x40 = Math.Abs(2 * Rel(d40, 16) - Rel(d40, 8)), x20 = Math.Abs(2 * Rel(d20, 16) - Rel(d20, 8));
            Console.WriteLine($"    40 layers: carrier change {d40[16].c:E3} of the field; exact limit - Level 1 at dt/4, dt/8, dt/16: {Rel(d40, 4):E3}, {Rel(d40, 8):E3}, {Rel(d40, 16):E3} of the change (ratios {Rel(d40, 4) / Rel(d40, 8):F3}, {Rel(d40, 8) / Rel(d40, 16):F3}); extrapolated {x40:E2}");
            Console.WriteLine($"    20 layers: extrapolated exact limit - Level 1 {x20:E2} of the change; the physical stack at 200 fs (dt/16) {d20[16].p / d20[16].c:E3} of the change ({d20[16].p:E3} of the field)");
            Assert.Greater(d40[16].c, 3e-6, "a measurable carrier change");
            Assert.Close(2, Rel(d40, 4) / Rel(d40, 8), 0.05, 0, "40 layers: the difference is first order in dt (4 -> 8)");
            Assert.Close(2, Rel(d40, 8) / Rel(d40, 16), 0.05, 0, "40 layers: the difference is first order in dt (8 -> 16)");
            Assert.Less(x40, 1e-4, "40 layers, exact limit, extrapolated to dt -> 0: the change");
            Assert.Less(x20, 2e-3, "20 layers, exact limit, extrapolated: the change (the complex weight E^2 / r)");
            Assert.Less(d20[16].p / d20[16].c, 0.02, "20 layers at 200 fs: the change");
        }

        [Test(Category = "coatings", Reference = "numerical convergence of the depth quadrature: 6 Gauss-Legendre points on 1, 2, 4 and 8 panels per standing-wave half period at the top of the band; the default (2) against 8 on the double-chirped mirror and the quarter-wave mirror at 30 fs, K = 3 (I^3 standing-wave structure)", Tolerance = "density and blue shift 1e-3 between 2 and 8 panels (measured below 1e-5)")]
        public void DepthQuadrature_TwoPanelsPerHalfPeriodIsConverged()
        {
            foreach (var st in new[] { Item3Stack.B(), Item3Stack.A() })
            {
                double sigma = Item3Experiment.CalibratedSigma(st, 3);
                var res = new Dictionary<int, (double d, double s, int n)>();
                foreach (int p in new[] { 1, 2, 4, 8 })
                {
                    var (o, tc) = DirectRun(st, 30, Item3Experiment.Carriers(sigma, 3, true, "level1.5"), op => op.DepthPanelsPerHalfPeriod = p);
                    var lin = DirectRun(st, 30, null).output;
                    res[p] = (tc.Values["peakCarrierDensityM3"], SpectralCentroid(o) - SpectralCentroid(lin), 0);
                    Console.WriteLine($"    {st.Key}, {p} panel(s) per half period: density {res[p].d:E6}, blue shift {res[p].s:E6}");
                }
                Assert.Close(res[8].d, res[2].d, 1e-3, 0, st.Key + ": density, 2 against 8 panels");
                Assert.Close(res[8].s, res[2].s, 1e-3, 0, st.Key + ": blue shift, 2 against 8 panels");
            }
        }

        [Test(Category = "coatings", Reference = "the linear rate equation of each depth, d rho / dt = sigma_K rho_n I_loc^K + (sigma_av / U) I_loc rho - rho / tau_r (I_loc = eta(z) I(t) on a quarter-wave mirror at 300 fs, eta from the transfer matrix; sigma_av = k0 omega tau_c / (n rho_c (1 + omega^2 tau_c^2)) at the layer's own index), integrated by RK4 on a grid 16 times finer and averaged over the H layers by Gauss-Legendre: avalanche at the local intensity of each depth, not the incident intensity times n / n_eff of Level 1", Tolerance = "mean density 1.5 % (measured 0.9 %: the forward-Euler step of the core rate equation, sub-stepped by Level 1.5 to an avalanche growth of 0.004 per step; on the envelope grid alone it gave 0.61 here, and Level 1 gives 0.48)")]
        public void Avalanche_FollowsTheLocalIntensityOfEachDepth()
        {
            var st = Item3Stack.A(); double sigma = Item3Experiment.CalibratedSigma(st, 3) * 10;
            const double tauC = 1e-15, tauR = 400e-15;
            var c = Item3Experiment.Carriers(sigma, 3, true, "level1.5"); c.Set("collisionTimeS", tauC); c.Set("avalanche", true); c.Set("recombinationS", tauR);
            var run = OperatorRun(st, 300, c);
            double rhoOp = run.Records[0].Values["peakCarrierDensityM3"];
            var c1 = Item3Experiment.Carriers(sigma, 3, true, "level1"); c1.Set("collisionTimeS", tauC); c1.Set("avalanche", true); c1.Set("recombinationS", tauR);
            double rhoL1 = OperatorRun(st, 300, c1).Records[0].Values["peakCarrierDensityM3"];
            // reference: the linear ODE at each depth with I_loc = eta(z) I(t)
            var fr = st.Frozen();
            var pr = NonlinearProblem.FromJson(st.Request(300, st.CarrierIntensityWM2, null, null, 96, 0, fr), true);
            var stack = pr.Stack; double wc = pr.OmegaC, n0 = stack.Incident.IndexAt(wc);
            var sol = ThinFilmFields.Solve(stack.Incident, stack.Substrate, stack.Layers, wc, 0, false);
            var plasma = new PlasmaResponse { CollisionTimeS = tauC, DrudeMassRatio = 0.5 };
            double hbar = PlasmaResponse.RateConstants.HbarJS, U = 3 * hbar * wc, I0 = st.CarrierIntensityWM2, T = 300e-15;
            int M = 16 * pr.Grid.N; double t0 = pr.Grid.T[0], h = pr.Grid.Dt / 16;
            double Inc(double t) => I0 * Math.Exp(-4 * Math.Log(2) * t * t / (T * T));
            double num = 0, len = 0, peakMean = 0;
            var gx = new[] { -0.9061798459386640, -0.5384693101056831, 0.0, 0.5384693101056831, 0.9061798459386640 };
            var gw = new[] { 0.2369268850561891, 0.4786286704993665, 0.5688888888888889, 0.4786286704993665, 0.2369268850561891 };
            var meanCurve = new double[M + 1];
            for (int l = 0; l < stack.Layers.Count; l++)
            {
                if (pr.Stack.LayerNames[l] != "H") continue;
                double n = stack.Layers[l].Material.IndexAt(wc), d = stack.Layers[l].ThicknessM;
                double av = plasma.AvalancheCrossSection(wc, n) / U;
                int panels = 8; double ph = d / panels;
                for (int p = 0; p < panels; p++)
                    for (int j = 0; j < 5; j++)
                    {
                        double y = p * ph + 0.5 * ph * (1 + gx[j]), w = 0.5 * ph * gw[j];
                        double eta = n / n0 * sol.Layers[l].IntensityAt(y);
                        double F(double t, double r) { double I = eta * Inc(t); return sigma * 2e28 * Math.Pow(I, 3) + av * I * r - r / tauR; }
                        double rho = 0;
                        for (int m = 0; m < M; m++)
                        {
                            double t = t0 + m * h;
                            double k1 = F(t, rho), k2 = F(t + h / 2, rho + h / 2 * k1), k3 = F(t + h / 2, rho + h / 2 * k2), k4 = F(t + h, rho + h * k3);
                            rho += h / 6 * (k1 + 2 * k2 + 2 * k3 + k4);
                            meanCurve[m + 1] += w * rho;
                        }
                        len += w;
                    }
            }
            for (int m = 0; m <= M; m++) peakMean = Math.Max(peakMean, meanCurve[m] / len);
            Console.WriteLine($"    peak mean density: Level 1.5 {rhoOp:E4}, reference {peakMean:E4} (ratio {rhoOp / peakMean:F4}); Level 1 (n / n_eff avalanche) {rhoL1:E4} ({rhoL1 / peakMean:F4})");
            Assert.Close(peakMean, rhoOp, 0.015, 0, "Level 1.5 mean density with avalanche and recombination");
        }

        // ------------------------------------------------------------------ the validity criterion

        private static int StackWarnings(IEnumerable<string> w) => w.Count(x => x.Contains("Expected to deviate from the 1-D FDTD"));

        [Test(Category = "coatings", Reference = "the measured validity ranges (core CoatingTimeScale): on the quarter-wave mirror (group delay 2.7 fs) at 20 fs the Level 1 carriers are 34 % off the FDTD in the blue shift although chi is small, so the bandwidth term (Delta omega / omega_c = 0.076 > 0.033) warns for carriers.model \"level1\"; Level 1.5 is within 7 % there and in its measured range, so no warning; the double-chirped mirror at 30 fs warns for the Kerr B (chi 1.37 > 0.5, Kerr B 1.85 times the FDTD's)", Tolerance = "warnings present or absent; coatingBandwidthRatio against 4 ln 2 / (tau omega_c): 1e-3")]
        public void FlatMirrorAt20fs_LevelOneWarnsOnTheBandwidth_LevelOneAndAHalfDoesNot()
        {
            var st = Item3Stack.A(); double sigma = Item3Experiment.CalibratedSigma(st, 3);
            var r1 = OperatorRun(st, 20, Item3Experiment.Carriers(sigma, 3, true, "level1"));
            var r15 = OperatorRun(st, 20, Item3Experiment.Carriers(sigma, 3, true, "level1.5"));
            double x = r15.Records[0].Values["coatingBandwidthRatio"], chi = r15.Records[0].Values["coatingChi"];
            Console.WriteLine($"    quarter-wave mirror at 20 fs: chi {chi:F3}, bandwidth ratio {x:F4}; warnings Level 1: {StackWarnings(r1.Warnings)}, Level 1.5: {StackWarnings(r15.Warnings)}");
            Assert.Close(4 * Math.Log(2) / (20e-15 * 2 * Math.PI * 2.99792458e8 / st.LambdaM), x, 1e-3, 0, "bandwidth ratio of a 20 fs Gaussian");
            Assert.Less(chi, CoatingTimeScale.KerrChiLimit, "chi is small (the mirror answers at once)");
            Assert.Equal(1, StackWarnings(r1.Warnings), "Level 1 warns (the bandwidth term)");
            Assert.True(r1.Warnings.Any(w => w.Contains("bandwidth / carrier frequency above")), "and says it is the bandwidth");
            Assert.Equal(0, StackWarnings(r15.Warnings), "Level 1.5 does not");
            var b = Item3Stack.B();
            var rb = OperatorRun(b, 30, null, b.N2, 0.1);
            Assert.Equal(1, StackWarnings(rb.Warnings), "double-chirped mirror at 30 fs: the Kerr B warns");
            Assert.True(rb.Warnings.Any(w => w.Contains("the Kerr B")), "the Kerr part");
            // the bandwidth term alone (chi below its limit) warns for Level 1
            Assert.True(CoatingTimeScale.Warning("t", 0.05, 1e-15, 30e-15, 0.05, false, "level1") != null, "bandwidth alone: Level 1 warns");
            Assert.True(CoatingTimeScale.Warning("t", 0.05, 1e-15, 30e-15, 0.05, false, "level1.5") == null, "and Level 1.5 does not");
        }

        /// <summary>A Gires-Tournois mirror with a long spacer (free spectral range about 34 nm at 1030 nm) and the carrier on its group-delay minimum.</summary>
        private static (JsonObject stack, double lambda) GtiAtMinimum()
        {
            const double lam0 = 1030e-9;
            var stack = Commands.Execute(O("command", "coatings.gti", "lambda0M", lam0, "spacerM", 30 * lam0 / (2 * 1.45), "topReflectance", 0.7, "backPairs", 12,
                "H", O("n", 2.1), "L", O("n", 1.45), "incident", O("n", 1.0), "substrate", O("n", 1.45))).GetObject("stack");
            var fs = FilmStack.FromJson(stack, n => throw new Exception(n), "gti");
            double Gd(double w) { double h = 1e-5 * w; var a = ThinFilm.Evaluate(w + h, 0, 1.0, 1.45, fs.Layers).Rs; var b = ThinFilm.Evaluate(w - h, 0, 1.0, 1.45, fs.Layers).Rs; return (a / b).Phase / (2 * h); }
            double best = lam0, bestGd = double.MaxValue;
            for (int i = -400; i <= 400; i++) { double lam = lam0 * (1 + 0.03 * i / 400.0), g = Gd(2 * Math.PI * 2.99792458e8 / lam); if (g < bestGd) { bestGd = g; best = lam; } }
            return (stack, best);
        }

        [Test(Category = "coatings", Reference = "thin-film theory: a Gires-Tournois mirror (top R = 0.7, a spacer of 30 half-waves: free spectral range about 34 nm) with the carrier at its group-delay minimum: |GD(omega_c)| / tau is small but the group delay rises to its resonance within the band of a 30 fs pulse; chi takes the largest |GD| over the band, so the Kerr B (Level 1) warns", Tolerance = "chi at the carrier below the Kerr limit, chi over the band above it (measured); one warning")]
        public void CarrierAtAGroupDelayMinimum_ChiTakesTheBandMaximumAndWarns()
        {
            var (stack, lam) = GtiAtMinimum();
            var st = new Item3Stack { Key = "G", Name = "GTI at its group-delay minimum", Stack = stack, LambdaM = lam, N2 = O("H", 7e-19, "L", 2.5e-20), CarrierIntensityWM2 = 1e13 };
            var r = OperatorRun(st, 30, null, st.N2);
            var pr = NonlinearProblem.FromJson(st.Request(30, 1e13, null, null, 96, 0, st.Frozen()), true);
            double chiC = Math.Abs(pr.GroupDelayS(pr.OmegaC)) / 30e-15, chi = r.Records[0].Values["coatingChi"];
            Console.WriteLine($"    carrier {lam * 1e9:F2} nm: GD there {pr.GroupDelayS(pr.OmegaC) * 1e15:F2} fs (chi at the carrier {chiC:F3}); chi over the band {chi:F3}; {StackWarnings(r.Warnings)} warning(s)");
            Assert.Less(chiC, CoatingTimeScale.KerrChiLimit, "chi at the carrier alone would not warn");
            Assert.Greater(chi, CoatingTimeScale.KerrChiLimit, "chi over the band does");
            Assert.Equal(1, StackWarnings(r.Warnings), "the warning");
        }

        private static PulseField GaussPulse(double lam, double fwhm, double peakW, int n, double window, double secondPeakOffset = 0)
        {
            var g = FrequencyGrid.Create(n, window / n, 2 * Math.PI * 2.99792458e8 / lam);
            var at = g.Time.Select(t => (Complex)(Math.Sqrt(peakW) * Math.Exp(-2 * Math.Log(2) * t * t / (fwhm * fwhm)))).ToArray();
            var s = SpectralTransform.TimeToFreq(at);
            if (secondPeakOffset != 0)
            {
                // the same spectrum moved by +secondPeakOffset rad/s added: a two-peaked spectrum (its transform limit beats)
                int sh = (int)Math.Round(secondPeakOffset / g.DOmega); var s2 = new Complex[n];
                for (int i = 0; i < n; i++) { int j = i - sh; if (j >= 0 && j < n) s2[i] = s[j]; }
                for (int i = 0; i < n; i++) s[i] += s2[i];
            }
            return new PulseField(g, s, new Complex[n]);
        }

        [Test(Category = "coatings", Reference = "the warning is stated once per run for the identical copies of an operator and the same pulse duration (to 10 %): 46 copies applied directly (no compile key: the shared model registry is the key) warn once; a pulse of half the duration warns again; with neither key each copy warns (nothing is shared); the backward pass (Invert) does not warn", Tolerance = "warning counts")]
        public void Warning_IsDedupedWithoutACompileKey_PerPulseDuration_AndNotOnTheBackwardPass()
        {
            var b = Item3Stack.B(); var fr = b.Frozen();
            var spec = O("kind", "coating", "stack", fr, "n2M2PerW", b.N2, "areaM2", 1e-8);
            var reg = new ModelRegistry();
            int Count(double fwhm, ModelRegistry r, int copies, bool backward = false)
            {
                int n = 0;
                for (int i = 0; i < copies; i++)
                {
                    var tc = new TransformContext { ElementId = "m" + i, Omega0 = 2 * Math.PI * 2.99792458e8 / b.LambdaM, Registry = r };
                    var c = (CoatingOperator)TransformOperators.Create(spec, 0, tc);
                    var p = GaussPulse(b.LambdaM, fwhm, 1e5, 1024, 3e-12);
                    if (backward) c.Invert(p, 0); else c.Apply(p);
                    n += StackWarnings(tc.Warnings);
                }
                return n;
            }
            int a46 = Count(30e-15, reg, 46), again = Count(30e-15, reg, 3), shorter = Count(15e-15, reg, 3), none = Count(30e-15, null, 3), back = Count(30e-15, new ModelRegistry(), 3, true);
            Console.WriteLine($"    46 copies: {a46}; 3 more, same pulse: {again}; half the duration: {shorter}; no key: {none}; backward: {back}");
            Assert.Equal(1, a46, "46 copies, one warning");
            Assert.Equal(0, again, "the same pulse again: none");
            Assert.Equal(1, shorter, "a pulse of half the duration: one more");
            Assert.Equal(3, none, "no shared key: each copy");
            Assert.Equal(0, back, "the backward pass does not warn");
        }

        [Test(Category = "coatings", Reference = "definition: tau_TL = 4 ln 2 / (2 sqrt(2 ln 2) sigma), sigma the rms width of the spectral intensity: for a Gaussian the FWHM; for a two-peaked spectrum (two 60 fs Gaussians 1.5e14 rad/s apart) the transform limit beats into sub-peaks of about 20 fs and the half-maximum crossings of the beat pattern give a duration that hides the bandwidth; the rms-equivalent duration follows the full band (conservative)", Tolerance = "Gaussian: 1e-3; two peaks: the rms value to 1e-3 and below the half-maximum span")]
        public void TransformLimitedDuration_OfATwoPeakedSpectrum_IsTheRmsEquivalent()
        {
            var g1 = GaussPulse(1030e-9, 60e-15, 1, 4096, 4e-12);
            double bw1 = CoatingTimeScale.EquivalentBandwidth(g1.Grid.OmegaAbsolute, g1.SpectralIntensity());
            Assert.Close(60e-15, CoatingTimeScale.TransformLimitedDuration(bw1), 1e-3, 0, "Gaussian: the FWHM");
            var g2 = GaussPulse(1030e-9, 60e-15, 1, 4096, 4e-12, 1.5e14);
            double bw2 = CoatingTimeScale.EquivalentBandwidth(g2.Grid.OmegaAbsolute, g2.SpectralIntensity()), tau2 = CoatingTimeScale.TransformLimitedDuration(bw2);
            // rms of two equal Gaussians of rms s a distance D apart (D: the shift rounded to a bin): sqrt(s^2 + D^2 / 4)
            double D = Math.Round(1.5e14 / g2.Grid.DOmega) * g2.Grid.DOmega;
            double s1 = bw1 / (2 * Math.Sqrt(2 * Math.Log(2))), expect = 4 * Math.Log(2) / (2 * Math.Sqrt(2 * Math.Log(2)) * Math.Sqrt(s1 * s1 + D * D / 4));
            double span = PulseMetrics.Fwhm(g2.Grid.Time, PulseMetrics.TransformLimitedPower(g2));
            Console.WriteLine($"    two peaks: rms-equivalent tau_TL {tau2 * 1e15:F2} fs (expected {expect * 1e15:F2}); half-maximum span of the transform limit {span * 1e15:F2} fs");
            Assert.Close(expect, tau2, 1e-3, 0, "two peaks: the rms-equivalent duration");
            Assert.Less(tau2, 60e-15, "shorter than each peak's own 60 fs");
        }

        [Test(Category = "coatings", Reference = "Airy formula of a single layer on a substrate: r = (r01 + r12 e^{2 i beta}) / (1 + r01 r12 e^{2 i beta}), beta = k0 n d, GD = Im(r' / r) with r' differentiated in closed form; a half-wave layer of n = 3.5 on n = 1.45 at 1000 nm (|r01| > |r12|, the absentee point), where the group delay is negative; the operator's coatingChi uses |GD|", Tolerance = "GD of the operator's stack function against the closed form: 1e-6 relative; chi = |GD| / tau to 1e-3")]
        public void GroupDelay_OfASingleLayer_MatchesTheAiryFormula_AndANegativeDelayGivesPositiveChi()
        {
            double n1 = 3.5, ns = 1.45, d = 1000e-9 / (2 * n1), c = 2.99792458e8;
            double r01 = (1 - n1) / (1 + n1), r12 = (n1 - ns) / (n1 + ns);
            double GdAiry(double w)
            {
                double beta = w / c * n1 * d, db = n1 * d / c;
                var e = Complex.Exp(2 * Complex.ImaginaryOne * beta);
                var num = r01 + r12 * e; var den = 1 + r01 * r12 * e;
                var dnum = r12 * 2 * Complex.ImaginaryOne * db * e; var dden = r01 * r12 * 2 * Complex.ImaginaryOne * db * e;
                var rp = (dnum * den - num * dden) / (den * den);
                return (rp / (num / den)).Imaginary;
            }
            double wc = 2 * Math.PI * c / 1000e-9;
            var stack = O("incident", O("n", 1.0), "substrate", O("n", ns), "layers", A(O("n", n1, "thicknessM", d, "name", "H")));
            var op = (CoatingOperator)TransformOperators.Create(O("kind", "coating", "stack", stack, "n2M2PerW", O("H", 1e-20), "areaM2", 1e-8), 0, new TransformContext { ElementId = "s", Omega0 = wc });
            var p = GaussPulse(1000e-9, 100e-15, 1e3, 1024, 4e-12);
            var sol = op.Solve(p);
            foreach (double f in new[] { 0.98, 1.0, 1.02 })
                Assert.Close(GdAiry(f * wc), sol.GroupDelay(f * wc), 1e-6, 1e-22, "GD at " + f + " omega_c");
            Assert.Less(GdAiry(wc), 0, "the group delay is negative at the absentee point");
            var tc = new TransformContext { ElementId = "s", Omega0 = wc };
            var op2 = (CoatingOperator)TransformOperators.Create(O("kind", "coating", "stack", stack, "n2M2PerW", O("H", 1e-20), "areaM2", 1e-8), 0, tc);
            op2.Apply(p);
            double gdBand = CoatingTimeScale.BandMaxGroupDelay(GdAiry, p.Grid.ReportOmega, CoatingTimeScale.EquivalentBandwidth(p.Grid.OmegaAbsolute, p.SpectralIntensity()));
            Console.WriteLine($"    GD at the carrier {GdAiry(wc) * 1e15:F4} fs (operator {sol.GroupDelayCarrierS * 1e15:F4} fs); coatingChi {tc.Values["coatingChi"]:E4}, |GD|max / tau {gdBand / 100e-15:E4}");
            Assert.Close(gdBand / 100e-15, tc.Values["coatingChi"], 1e-3, 0, "chi = largest |GD| over the band / tau");
        }

        [Test(Category = "coatings", Reference = "a gammaTable coating has no stack and no internal field: its carriers run Level 1 (carriers.model unset), carriers.model \"level1.5\" is an error, and no chi is reported (no group delay)", Tolerance = "exact")]
        public void GammaTable_RunsLevelOneCarriers_AndHasNoChi()
        {
            var tbl = O("wavelengthsNm", new[] { 1000.0, 1060.0 }, "n2LeffM3PerW", new[] { 2e-24, 2.2e-24 });
            JsonObject Op(string model)
            {
                var c = O("order", 3, "sigmaK", 1e-38, "neutralDensityM3", 2e28, "leffM", 1e-6, "layerIndex", 2.0, "enhancement", 1.5);
                if (model != null) c.Set("model", model);
                return O("kind", "coating", "gammaTable", tbl, "carriers", c, "areaM2", 1e-8);
            }
            RunResult Go1(JsonObject op)
            {
                var t = O("id", "m", "type", "transform"); t.Set("operators", A(op));
                return Go(Sys(t), Spec(O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 50e-15, "peakPowerW", 3e6), O("grid", O("auto", false, "n", 1024, "windowS", 2e-12), "physics", O("raman", false))));
            }
            var r0 = Go1(Op(null)); var r1 = Go1(Op("level1"));
            Assert.Close(r1.Records[0].Values["peakCarrierDensityM3"], r0.Records[0].Values["peakCarrierDensityM3"], 1e-12, 0, "unset = Level 1 with a table");
            Assert.True(!r0.Records[0].Values.ContainsKey("coatingChi"), "no chi without a stack");
            Assert.Throws<Exception>(() => Go1(Op("level1.5")), "level1.5 with a gammaTable is an error");
        }
    }
}
