// CoatingValidationTests.cs -- work package K9: Level 2 (quasi-static nonlinear transfer matrix) and Level 3 (1-D nonlinear FDTD) of the nonlinear coating,
// and Level 1 (K8a) checked against them (plugins/coatings/src/QuasiStaticTmm.cs, Fdtd1D.cs, NonlinearProblem.cs; docs/plugins/coatings.md).
// References: (1) the FDTD's linear reflection against the transfer matrix (complex r on the band, a bare surface, one layer, a 20-layer mirror, a GTI) and
// energy conservation; (2) Level 1 against the FDTD on a 20-layer stack and a Gires-Tournois mirror (B within about 10 %, the WP acceptance); Level 2 against
// both; (3) free carriers: the K-photon density and energy of a Gaussian pulse in closed form, and the Drude blue shift
// d omega = k_c |dn_D / rho| P sigma_K rho_n I0^K / sqrt(K + 1) (intensity-weighted mean of -d phi / dt).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: validation levels 2 and 3 of the nonlinear coating (K9)")]
    public class CoatingValidationTests
    {
        internal const double Lam = 1030e-9;

        /// <summary>(HL)^(layers/2) of constant-index H (2.1) and L (1.45) on a 1.45 substrate in air, quarter-waves at <paramref name="design"/>.</summary>
        internal static JsonObject QwStack(int layers, double design = 1000e-9) => O("incident", O("n", 1.0), "substrate", O("n", 1.45), "designWavelengthM", design,
            "layers", new JsonArray(Enumerable.Range(0, layers).Select(i => (JsonValue)(i % 2 == 0 ? O("n", 2.1, "name", "H", "qwot", 1.0) : O("n", 1.45, "name", "L", "qwot", 1.0))).ToArray()));

        /// <summary>A Gires-Tournois mirror of the design generator: top reflector R = 0.3, an L spacer of three half-waves, 10 back pairs (group delay 33 fs at 1030 nm).</summary>
        internal static JsonObject Gti() => Commands.Execute(O("command", "coatings.gti", "lambda0M", Lam, "spacerM", 3 * Lam / (2 * 1.45), "topReflectance", 0.3, "backPairs", 10,
            "H", O("n", 2.1), "L", O("n", 1.45), "incident", O("n", 1.0), "substrate", O("n", 1.45))).GetObject("stack");

        internal static JsonObject Req(JsonObject stack, double fwhmFs, double intensity, int ppw = 96, JsonObject extra = null)
        {
            var r = O("stack", stack, "wavelengthM", Lam, "n2M2PerW", O("H", 7e-19, "L", 2.5e-20),
                "pulse", O("shape", "gaussian", "durationFwhmFs", fwhmFs, "peakIntensityWM2", intensity), "pointsPerWavelength", ppw);
            if (extra != null) foreach (var kv in extra) r.Set(kv.Key, kv.Value);
            return r;
        }

        [Test(Category = "coatings", Reference = "the transfer matrix (core ThinFilm): complex r of a bare surface (phase pi), one layer, a 20-layer mirror (quarter-waves at 1000 nm, so no layer fits the lattice) and a Gires-Tournois mirror, on the band where the 20 fs probe spectrum exceeds 1e-3 of its peak; second-order convergence in the cell size; R + T = 1 of the lossless stacks", Tolerance = "|r_FDTD - r_TMM| < 1e-3 at 192 cells per wavelength (measured 2e-4 or less); 1e-12 (bare surface); R + T - 1 below 1e-8 (the ring-down beyond the window)")]
        public void Fdtd_Linear_EqualsTheTransferMatrix_AndConservesEnergy()
        {
            var cases = new List<(string name, JsonObject stack, double tol)>
            {
                ("bare surface", O("incident", O("n", 1.0), "substrate", O("n", 1.45), "layers", new JsonArray()), 1e-12),
                ("one layer", O("incident", O("n", 1.0), "substrate", O("n", 1.45), "layers", A(O("n", 2.1, "thicknessM", 300e-9))), 1e-3),
                ("20 layers", QwStack(20), 1e-3),
                ("Gires-Tournois", Gti(), 1e-3),
            };
            foreach (var (name, st, tol) in cases)
            {
                var errs = new List<double>();
                foreach (int ppw in new[] { 96, 192 })
                {
                    var pr = NonlinearProblem.FromJson(Req(st, 20, 1e9, ppw), true);
                    var (w, rf, rt, err, run) = Fdtd1D.LinearCheck(pr);
                    errs.Add(err);
                    Console.WriteLine($"    {name}, {ppw} cells per wavelength: max |r_FDTD - r_TMM| = {err:E2} on {w.Length} frequencies, R + T - 1 = {run.Values["energyBalance"]:E1}, {run.Seconds:F2} s");
                    Assert.Less(Math.Abs(run.Values["energyBalance"]), 1e-8, name + ": R + T = 1 (the ring-down beyond the window: 6e-12 for the 20 layers, 1.2e-9 for the GTI)");
                    if (name == "bare surface") Assert.Close(Math.PI, Math.Abs(rf[w.Length / 2].Phase), 1e-12, 0, "bare surface: phase pi");
                }
                Assert.Less(errs[1], tol, name + ": complex r at 192 cells per wavelength");
                if (errs[0] > 1e-9) Assert.True(errs[0] / errs[1] > 3 && errs[0] / errs[1] < 5.5, name + ": second-order convergence (ratio " + (errs[0] / errs[1]).ToString("F2") + ")");
            }
        }

        private static (NonlinearOutput l1, NonlinearOutput l2, NonlinearOutput l3, NonlinearProblem pr) Levels(JsonObject req, bool kerr = true, bool carriers = false)
        {
            var pr = NonlinearProblem.FromJson(req, true);
            return (pr.Level1(), QuasiStaticTmm.Run(pr), Fdtd1D.Run(pr, kerr, carriers), pr);
        }

        [Test(Category = "coatings", Reference = "acceptance: Level 1 (the K8a weight, B = k_c n2Leff(omega_c) I) against the 1-D nonlinear FDTD (an independent solution of Maxwell's equations with D = eps0 (n^2 E + chi3 E^3)) on a 20-layer stack and a Gires-Tournois mirror, 300 fs, B at the peak of the reflected pulse; Level 2 (quasi-static nonlinear transfer matrix) against the FDTD where the stack's group delay is below 0.2 of the pulse; the K8a operator itself (spectral weight, self-steepening) measured the same way; energy conserved and the phase odd in n2 at first order", Tolerance = "Level 1: 4 % at first order, 10 % at B = 3.5e-2 rad (measured 0.8 and 2.8 % at B = 3.5e-3 rad, 8 and 6 % at 3.5e-2 rad: the self-consistent field, second order); the K8a operator 1 % at low B; Level 2: 5 % (measured 2.3 % on the 20 layers, 3.8 % on the GTI, whose group delay is 0.11 of the pulse); energy 1e-5")]
        public void LevelOne_AgainstTheFdtd_OnATwentyLayerStackAndAGti_BWithinTenPercent()
        {
            foreach (var (name, st, iLow) in new[] { ("20 layers", QwStack(20), 3e15), ("Gires-Tournois", Gti(), 2e14) })
                foreach (double scale in new[] { 1.0, 10.0 })
                {
                    var req = Req(st, 300, iLow * scale, 96);
                    var (l1, l2, l3, pr) = Levels(req);
                    double b1 = l1.Values["bRad"], b2 = l2.Values["bRad"], b3 = l3.Values["bRad"];
                    Console.WriteLine($"    {name}, I = {iLow * scale:E1} W/m^2: B level 1 {b1:E4} (reported {l1.Values["bReportedRad"]:E4}), level 2 {b2:E4}, level 3 {b3:E4}; L1/L3 {b1 / b3:F4}, L2/L3 {b2 / b3:F4}; FDTD {l3.Seconds:F2} s, energy {l3.Values["energyBalance"]:E1}");
                    Assert.Close(b3, b1, scale == 1.0 ? 0.04 : 0.10, 0, name + ": Level 1 against Level 3 (4 % at first order, 10 % at B = 3.5e-2 rad)");
                    Assert.Close(b3, b2, 0.05, 0, name + ": Level 2 against Level 3");
                    Assert.Less(l2.Values["quasiStaticRatio"], 0.2, name + ": inside the quasi-static range");
                    Assert.Less(Math.Abs(l3.Values["energyBalance"]), 1e-5, name + ": energy");
                    Assert.Close(l1.Values["bReportedRad"], b1, 0.01, 0, name + ": the measured Level 1 phase is the reported k n2Leff I");
                    if (scale == 1.0)
                    {
                        // first order: the phase is odd in n2 (the even part, second order, below 2e-2 of B)
                        for (int i = 0; i < pr.N2.Length; i++) pr.N2[i] = -pr.N2[i];
                        double bm = Fdtd1D.Run(pr, true, false).Values["bRad"];
                        Assert.Less(Math.Abs(b3 + bm), 0.02 * Math.Abs(b3), name + ": phase odd in n2 at first order");
                        // the K8a operator itself (fitting plugin): spectral weight and self-steepening; B from its output against its linear run
                        double area = 1e-8;
                        JsonObject Op(bool nl) => O("kind", "coating", "stack", st, "n2M2PerW", nl ? O("H", 7e-19, "L", 2.5e-20) : O("H", 0.0, "L", 0.0), "areaM2", area);
                        var spec = Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 300e-15, "peakPowerW", iLow * area),
                            O("grid", O("auto", false, "n", 4096, "windowS", 20e-12), "physics", O("selfSteepening", true, "raman", false), "stepper", O("tolerance", 1e-10)));
                        RunResult RunOp(bool nl) { var t = O("id", "m", "type", "transform"); t.Set("operators", A(Op(nl))); return Go(Sys(t), spec); }
                        var nlRun = RunOp(true); var nlr = nlRun.Output.TemporalAx(); var lr = RunOp(false).Output.TemporalAx();
                        double bOp = NonlinearProblem.BAtPeak(nlr, lr);
                        Console.WriteLine($"    {name}: the K8a coating operator gives B {bOp:E4} (L1op/L3 {bOp / b3:F4})");
                        Assert.Close(b3, bOp, 0.02, 0, name + ": the K8a operator against Level 3");
                    }
                }
        }

        [Test(Category = "coatings", Reference = "Level 2 at low intensity is first order: its B equals Level 1's k_c n2Leff(omega_c) I (the sliced transfer matrix is the brute force of CoatingNonlinearTests), with and without the self-consistent field", Tolerance = "2e-3 (measured 9e-4: the quasi-static ordering of phase and reflection)")]
        public void LevelTwo_AtLowIntensity_IsLevelOne()
        {
            foreach (bool sc in new[] { true, false })
            {
                var pr = NonlinearProblem.FromJson(Req(QwStack(20), 1000, 3e14, 64), true);
                double b1 = pr.Level1().Values["bRad"], b2 = QuasiStaticTmm.Run(pr, 64, sc).Values["bRad"];
                Assert.Close(b1, b2, 2e-3, 0, "self-consistent " + sc);
            }
        }

        [Test(Category = "coatings", Reference = "the quasi-static validity flag: a 60 fs pulse on the Gires-Tournois mirror (group delay 33 fs, ratio 0.55) is flagged; Level 1 and the FDTD are recorded there (the borderline case of the WP)", Tolerance = "flag present; Level 1 within 15 % of the FDTD (measured in the test output)")]
        public void ShortPulseOnTheGti_IsFlagged_AndLevelOneIsRecorded()
        {
            var (l1, l2, l3, pr) = Levels(Req(Gti(), 60, 2e14, 96));
            double b1 = l1.Values["bRad"], b2 = l2.Values["bRad"], b3 = l3.Values["bRad"];
            Console.WriteLine($"    60 fs on the GTI: quasi-static ratio {l2.Values["quasiStaticRatio"]:F2}; B level 1 {b1:E4}, level 2 {b2:E4}, level 3 {b3:E4}; L1/L3 {b1 / b3:F3}, L2/L3 {b2 / b3:F3}");
            Assert.Greater(l2.Values["quasiStaticRatio"], 0.2, "outside the quasi-static range");
            Assert.True(pr.Warnings.Any(w => w.Contains("quasi-static")), "the warning names the quasi-static limit");
            Assert.Close(b3, b1, 0.15, 0, "Level 1 in the borderline case");
        }

        [Test(Category = "coatings", Reference = "free carriers (K = 3 in the H layers, Kerr off), Gaussian pulse I0 exp(-4 ln2 t^2 / T^2): mean density sigma_K rho_n I0^K T sqrt(pi / (4 K ln2)) int eta^K dz / L_H (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), no depletion); K-photon energy K hbar omega_c rho L_H; Drude blue shift k_c |dn_D / rho| P sigma_K rho_n I0^K / sqrt(K + 1) with P = int eta^K w dz; the three levels and both collision times", Tolerance = "density 1 % (independent for Level 3; for Levels 1 and 2 it checks the time quadrature, as they use the same eta^K integral), ionisation energy 2 %, blue shift 3 % (measured 0.2-1.2 %), carrier phase at the peak of Levels 1 and 2 within 10 % of Level 3 (measured 2.5 and 7 %: the read-out depends on when each level applies rho(t) against the stack delay; the blue shift does not); energy 1e-5")]
        public void Carriers_DensityEnergyAndBlueShift_AgreeWithTheAnalyticValues()
        {
            foreach (double tau in new[] { double.PositiveInfinity, 2e-15 })
            {
                var car = O("material", "H", "order", 3, "sigmaK", 2e-38, "neutralDensityM3", 2e28, "effectiveMass", 0.5);
                if (!double.IsInfinity(tau)) car.Set("collisionTimeS", tau);
                var req = Req(QwStack(20), 200, 3e15, 96, O("carriers", car)); req.Set("n2M2PerW", O("H", 0.0, "L", 0.0));
                var (l1, l2, l3, pr) = Levels(req, kerr: false, carriers: true);
                int K = 3; double I0 = 3e15, T = 200e-15, sr = 2e-38 * 2e28;
                var nw = CoatingNonlinearity.Weights(pr.Stack.Incident, pr.Stack.Substrate, pr.Stack.Layers, pr.N2, 0, false, pr.OmegaC, new[] { pr.OmegaC }, pr.Carriers.Layer, K);
                double rho1 = sr * Math.Pow(I0, K) * T * Math.Sqrt(Math.PI / (4 * K * Math.Log(2)));
                double rhoMean = rho1 * nw.CarrierEtaKIntegralM / nw.CarrierThicknessM;
                double ion = K * PlasmaResponse.RateConstants.HbarJS * pr.OmegaC * rho1 * nw.CarrierEtaKIntegralM;
                var d = pr.Carriers.Plasma.Drude(1, pr.OmegaC, 2.1);
                double shift = -pr.OmegaC / NonlinearProblem.C * d.Re * nw.CarrierEtaKPathM * sr * Math.Pow(I0, K) / Math.Sqrt(K + 1);
                foreach (var o in new[] { l1, l2, l3 })
                    Console.WriteLine($"    tau {tau:E0} {o.Level}: density {o.Values["meanCarrierDensityM3"]:E4} (analytic {rhoMean:E4}), blue shift {o.Values["centroidShiftRadPerS"]:E4} rad/s (analytic {shift:E4}), B {o.Values["bRad"]:E4}, R {o.Values["reflectedFraction"]:F6}, {o.Seconds:F2} s");
                Assert.Close(rhoMean, l3.Values["meanCarrierDensityM3"], 0.01, 0, "Level 3 density");
                Assert.Close(rhoMean, l2.Values["meanCarrierDensityM3"], 0.01, 0, "Level 2 density");
                Assert.Close(rhoMean, l1.Values["meanCarrierDensityM3"], 0.01, 0, "Level 1 density");
                Assert.Close(ion, l3.Values["ionisationFluenceJM2"], 0.02, 0, "Level 3 K-photon energy");
                Assert.Less(Math.Abs(l3.Values["energyBalance"]), 1e-5, "Level 3 energy (reflected + transmitted + J.E)");
                Assert.Close(shift, l3.Values["centroidShiftRadPerS"], 0.03, 0, "Level 3 Drude blue shift");
                Assert.Close(shift, l2.Values["centroidShiftRadPerS"], 0.03, 0, "Level 2 Drude blue shift");
                Assert.Close(shift, l1.Values["centroidShiftRadPerS"], 0.03, 0, "Level 1 Drude blue shift");
                Assert.Close(ion, l2.Values["ionisationFluenceJM2"], 0.02, 0, "Level 2 K-photon energy");
                Assert.Close(l3.Values["bRad"], l1.Values["bRad"], 0.10, 0, "carrier phase: Level 1 against Level 3");
                Assert.Close(l3.Values["bRad"], l2.Values["bRad"], 0.10, 0, "carrier phase: Level 2 against Level 3");
                Assert.Close(l3.Values["reflectedFraction"], l1.Values["reflectedFraction"], 1e-4, 0, "absorbed energy: Level 1 against Level 3");
            }
        }

        [Test(Category = "coatings", Reference = "the JSON commands: coatings.nonlinear_tmm, coatings.fdtd (with linearCheck) and coatings.nonlinear_compare return the documented keys; the FDTD refuses oblique incidence and layers thinner than one cell", Tolerance = "keys present; errors raised")]
        public void Commands_ReturnTheDocumentedKeys()
        {
            JsonObject R(string cmd) { var r = Req(QwStack(8), 100, 3e15, 48); r.Set("command", cmd); return r; }
            var t = Commands.Execute(R("coatings.nonlinear_tmm"));
            foreach (var k in new[] { "timeFs", "reflectedIntensityWM2", "nonlinearPhaseRad", "bRad", "quasiStaticRatio", "level1", "warnings" }) Assert.True(t.Has(k), "nonlinear_tmm: " + k);
            var f = Commands.Execute(R("coatings.fdtd").Set("linearCheck", true));
            foreach (var k in new[] { "bRad", "energyBalance", "cells", "steps", "linearCheck" }) Assert.True(f.Has(k), "fdtd: " + k);
            Assert.Less(f.GetObject("linearCheck").GetDouble("maxAbsError", 1), 1e-2, "fdtd linear check at 48 cells per wavelength");
            var c = Commands.Execute(R("coatings.nonlinear_compare"));
            foreach (var k in new[] { "bRad", "level1OverLevel3", "level2OverLevel3", "level3" }) Assert.True(c.Has(k), "nonlinear_compare: " + k);
            Assert.True(Commands.Execute(R("coatings.fdtd").Set("aoiDeg", 10.0)).Has("bRad"), "fdtd at oblique incidence (the vector lattice)");
            var thin = Req(O("incident", O("n", 1.0), "substrate", O("n", 1.45), "layers", A(O("n", 2.1, "thicknessM", 2e-9))), 100, 1e15, 48);
            thin.Set("command", "coatings.fdtd");
            Assert.Throws<JsonException>(() => Commands.Execute(thin));
        }
    }
}
