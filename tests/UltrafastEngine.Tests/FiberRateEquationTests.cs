// FiberRateEquationTests.cs -- WP W3: the saturated rate-equation gain of a doped fibre with forward and backward ASE
// (Gain/FiberRateEquations.cs, docs/reference/fibers.md#rate-equation-gain), against closed forms of the two-level model.
using System;
using System.Linq;
using UltrafastEngine.Gain;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Fibre rate-equation gain with forward and backward ASE")]
    public class FiberRateEquationTests
    {
        const double H = GainMedium.H, C = GainMedium.C;
        // a Yb-like two-level fibre: 6 um doped core, 6e25 m^-3, 0.84 ms (numbers of the test, not of a particular fibre)
        const double Core = 6e-6, Nt = 6e25, Tau = 0.84e-3;
        static double Ad => Math.PI * Core * Core / 4;

        static FiberChannel Ch(string kind, double lambda, int dir, double gamma, double sa, double se, double powerW)
            => new FiberChannel { Kind = kind, NuHz = C / lambda, Direction = dir, Overlap = gamma, SigmaA = sa, SigmaE = se, InputPhotonsPerS = powerW * lambda / (H * C) };

        /// <summary>The closed form of the two-level model without ASE and background loss: every output is
        /// Q_k,out = Q_k,in exp(-alpha_k L + X / Q_k,IS), X = Q_in,tot - Q_out,tot, solved for X by bisection.</summary>
        static double[] ClosedForm(FiberRateEquations re)
        {
            int K = re.Channels.Count; double L = re.LengthM;
            double qin = re.Channels.Sum(c => c.InputPhotonsPerS);
            Func<double, double[]> outs = X => re.Channels.Select(c =>
            {
                double alpha = c.Overlap * c.SigmaA * Nt, qis = re.DopedAreaM2 / (re.TauS * c.Overlap * (c.SigmaA + c.SigmaE));
                return c.InputPhotonsPerS * Math.Exp(-alpha * L + X / qis);
            }).ToArray();
            double lo = 0, hi = qin;   // F(X) = X - (qin - sum out(X)) is increasing... bracket by bisection on its sign
            Func<double, double> F = X => X - (qin - outs(X).Sum());
            for (int it = 0; it < 300; it++) { double m = 0.5 * (lo + hi); if (F(m) < 0) lo = m; else hi = m; }
            return outs(0.5 * (lo + hi));
        }

        /// <summary>Small-signal gain of a weak signal in a fibre pumped at 976 nm, no ASE: the pump obeys
        /// Q_p,out = Q_p,in exp(-alpha_p L + (Q_p,in - Q_p,out) / Q_p,IS) and the signal gain is then
        /// G = exp(-alpha_s L + (Q_p,in - Q_p,out) / Q_s,IS) -- the integrated two-level rate equations (derived in fibers.md; the same
        /// relation as Saleh et al., IEEE Photon. Technol. Lett. 2, 714 (1990), not re-read).</summary>
        [Test(Category = "gain", Reference = "analytic: integrated two-level rate equations, G = exp(-alpha_s L + dQ_p / Q_s,IS) (the saturated-gain relation of Saleh et al. 1990)", Tolerance = "1e-9")]
        public void SmallSignalGain_MatchesTheIntegratedTwoLevelModel()
        {
            double L = 3.0, gs = 0.8, gp = 0.8;
            double saP = 2.6e-24, seP = 2.6e-24, saS = 0.04e-24, seS = 0.6e-24;
            var re = new FiberRateEquations(L, Ad, Nt, Tau, 200);
            re.Channels.Add(Ch("pump", 976e-9, 1, gp, saP, seP, 0.3));
            re.Channels.Add(Ch("signal", 1030e-9, 1, gs, saS, seS, 1e-9));
            Assert.True(re.Solve(1e-13, 2000), "converged");
            var cf = ClosedForm(re);
            double gNum = re.OutputPhotons(1) / re.Channels[1].InputPhotonsPerS, gCf = cf[1] / re.Channels[1].InputPhotonsPerS;
            Assert.Close(gCf, gNum, 1e-9, 0, "small-signal gain");
            Assert.Close(cf[0], re.OutputPhotons(0), 1e-9, 0, "residual pump");
            Assert.Greater(10 * Math.Log10(gNum), 20, "a real amplifier (> 20 dB)");
            // the reported gain integral agrees with the output (no background loss)
            Assert.Close(Math.Log(gNum), re.GainIntegral(saS, seS, gs), 1e-9, 0, "gain integral");
        }

        /// <summary>Saturated amplifier: forward and backward pumps and two strong signals, no ASE. All four outputs follow the
        /// closed form, for any slice count (the slice step is exact and N2 uses the slice-averaged fluxes).</summary>
        [Test(Category = "gain", Reference = "analytic: Q_k,out = Q_k,in exp(-alpha_k L + (Q_in,tot - Q_out,tot) / Q_k,IS) for every beam, both directions (Saleh et al. 1990)", Tolerance = "1e-9, at 7 and at 200 slices")]
        public void SaturatedOutputs_BothDirections_MatchTheClosedForm_AtAnySliceCount()
        {
            foreach (int slices in new[] { 7, 200 })
            {
                var re = new FiberRateEquations(2.0, Ad, Nt, Tau, slices);
                re.Channels.Add(Ch("pump", 976e-9, 1, 0.75, 2.6e-24, 2.6e-24, 0.5));
                re.Channels.Add(Ch("pump", 915e-9, -1, 0.75, 0.7e-24, 0.02e-24, 0.8));
                re.Channels.Add(Ch("signal", 1030e-9, 1, 0.8, 0.04e-24, 0.6e-24, 0.05));
                re.Channels.Add(Ch("signal", 1064e-9, 1, 0.8, 0.005e-24, 0.25e-24, 0.02));
                Assert.True(re.Solve(1e-14, 4000), "converged at " + slices + " slices");
                var cf = ClosedForm(re);
                for (int k = 0; k < 4; k++) Assert.Close(cf[k], re.OutputPhotons(k), 1e-9, 0, "output " + k + " at " + slices + " slices");
                double sat = re.OutputPowerW(2) / re.InputPowerW(2);
                Assert.Less(sat, 30, "the 1030 nm signal is saturated");
            }
        }

        /// <summary>Counter-pumped at 976 nm (sigma_e = sigma_a at the pump): the plain forward / backward sweeps oscillate with period 2 here
        /// (more pump -> more signal -> a more absorbing core -> less pump) and Newton's method finishes. Without ASE the outputs follow the
        /// closed form, which depends only on the totals: the counter-pumped signal equals the co-pumped one.</summary>
        [Test(Category = "gain", Reference = "analytic: the closed form Q_k,out = Q_k,in exp(-alpha_k L + (Q_in,tot - Q_out,tot) / Q_k,IS), counter-pumped (Saleh et al. 1990)", Tolerance = "1e-9; co- and counter-pumped signal equal to 1e-9")]
        public void CounterPumped_976nm_ConvergesToTheClosedForm_AndEqualsCoPumping()
        {
            foreach (double L in new[] { 1.0, 4.0 })
                foreach (double pw in new[] { 0.1, 1.5 })
                    foreach (int slices in new[] { 30, 200 })
                    {
                        double sig = 0;
                        foreach (int dir in new[] { 1, -1 })
                        {
                            var re = new FiberRateEquations(L, Ad, Nt, Tau, slices);
                            re.Channels.Add(Ch("pump", 976e-9, dir, 0.75, 2.6e-24, 2.6e-24, pw));
                            re.Channels.Add(Ch("signal", 1035e-9, 1, 0.8, 0.03e-24, 0.55e-24, 1e-3));
                            string what = string.Format("L {0} m, {1} W, {2} slices, pump {3}", L, pw, slices, dir > 0 ? "forward" : "backward");
                            Assert.True(re.Solve(1e-13, 400), "converged: " + what);
                            var cf = ClosedForm(re);
                            Assert.Close(cf[1], re.OutputPhotons(1), 1e-9, 0, "signal, " + what);
                            Assert.Close(cf[0], re.OutputPhotons(0), 1e-9, 1e-9 * re.Channels[0].InputPhotonsPerS, "pump, " + what);
                            if (dir > 0) sig = re.OutputPowerW(1); else Assert.Close(sig, re.OutputPowerW(1), 1e-9, 0, "co = counter, " + what);
                        }
                    }
        }

        /// <summary>The photon balance closes with ASE in both directions and background loss: absorbed photons = spontaneous decays
        /// (int A_d N2 / tau dz) + background loss - spontaneous emission captured into the guided ASE bins.</summary>
        [Test(Category = "gain", Reference = "photon-number conservation of the two-level rate equations", Tolerance = "1e-9 (acceptance 1e-6)")]
        public void PhotonBalance_WithForwardAndBackwardAse_ClosesTo1e9()
        {
            var re = new FiberRateEquations(4.0, Ad, Nt, Tau, 120);
            re.Channels.Add(Ch("pump", 976e-9, -1, 0.75, 2.6e-24, 2.6e-24, 1.5));
            re.Channels.Add(Ch("signal", 1035e-9, 1, 0.8, 0.03e-24, 0.55e-24, 1e-3));
            var med = GainMedium.Get("Yb:silica");
            double nuLo = C / 1120e-9, nuHi = C / 990e-9; int m = 40; double dnu = (nuHi - nuLo) / m;
            foreach (int dir in new[] { 1, -1 })
                for (int i = 0; i < m; i++)
                {
                    double nu = nuLo + (i + 0.5) * dnu, w = 2 * Math.PI * nu;
                    re.Channels.Add(new FiberChannel { Kind = dir > 0 ? "aseForward" : "aseBackward", NuHz = nu, Direction = dir, Overlap = 0.8, SigmaA = med.SigmaA(w), SigmaE = med.SigmaE(w), LossPerM = 0.01, SourceBandwidthHz = dnu });
                }
            Assert.True(re.Solve(1e-13, 400), "converged (sweeps " + re.Sweeps + ", last change " + re.LastChange + ")");
            var b = re.PhotonBalance();
            Assert.Less(Math.Abs(b.Residual), 1e-9, "photon balance residual");
            double aseF = Enumerable.Range(0, re.Channels.Count).Where(k => re.Channels[k].Kind == "aseForward").Sum(k => re.OutputPowerW(k));
            double aseB = Enumerable.Range(0, re.Channels.Count).Where(k => re.Channels[k].Kind == "aseBackward").Sum(k => re.OutputPowerW(k));
            Assert.Greater(aseF, 1e-4, "forward ASE"); Assert.Greater(aseB, 1e-4, "backward ASE");
            Assert.Greater(aseF, 0, "forward ASE");
        }

        /// <summary>Uniform inversion (a pump that is not depleted): each ASE bin leaves with p n_sp h nu dnu (G - 1) at both ends,
        /// n_sp = sigma_e N2 / (sigma_e N2 - sigma_a N1) (Desurvire 1994), with N2 from the steady state sigma_ap Phi / ((sigma_ap + sigma_ep) Phi + 1/tau).</summary>
        [Test(Category = "gain", Reference = "single-mode ASE p n_sp h nu dnu (G - 1) (Desurvire, Erbium-doped fiber amplifiers, 1994)", Tolerance = "1e-6")]
        public void Ase_UniformInversion_IsNspHnuDnuGMinusOne_AtBothEnds()
        {
            double L = 0.5, gam = 0.8, sa = 0.04e-24, se = 0.6e-24, nu = C / 1030e-9, dnu = 1e6;
            // the pump: a cross section 1e-10 of a real one with the flux that gives a pump rate of 1/tau per ion (N2 = N_t / 2);
            // its absorption over the fibre is ~ 1e-10, so the inversion is uniform
            double sap = 2.6e-34, sep = 0.0, qp = Ad / (Tau * 2.6e-34);
            foreach (int pol in new[] { 1, 2 })
            {
                var re = new FiberRateEquations(L, Ad, Nt, Tau, 50);
                re.Channels.Add(new FiberChannel { Kind = "pump", NuHz = C / 976e-9, Direction = 1, Overlap = 1, SigmaA = sap, SigmaE = sep, InputPhotonsPerS = qp });
                re.Channels.Add(new FiberChannel { Kind = "aseForward", NuHz = nu, Direction = 1, Overlap = gam, SigmaA = sa, SigmaE = se, SourceBandwidthHz = dnu, Polarizations = pol });
                re.Channels.Add(new FiberChannel { Kind = "aseBackward", NuHz = nu, Direction = -1, Overlap = gam, SigmaA = sa, SigmaE = se, SourceBandwidthHz = dnu, Polarizations = pol });
                Assert.True(re.Solve(1e-14, 200), "converged");
                double phi = sap * qp / Ad, n2 = Nt * phi / (phi + 1 / Tau);   // pump rate per ion (sigma_ep = 0); ASE too weak to deplete
                double g = gam * (se * n2 - sa * (Nt - n2)), G = Math.Exp(g * L), nsp = gam * se * n2 / g;
                double expected = pol * nsp * H * nu * dnu * (G - 1);
                Assert.Close(n2, re.N2.Average(), 1e-6, 0, "uniform inversion");
                Assert.Close(expected, re.OutputPowerW(1), 1e-6, 0, "forward ASE, " + pol + " polarisation(s)");
                Assert.Close(expected, re.OutputPowerW(2), 1e-6, 0, "backward ASE, " + pol + " polarisation(s)");
            }
        }

        // ------------------------------------------------------------------ the fibre element

        static SystemDescription FiberSys(JsonObject rate, bool nonlinear)
        {
            var f = O("id", "amp", "type", "fiber", "lengthM", 2.5, "betasPsKm", new JsonArray(new JsonValue[] { 0.023 }), "modeFieldDiameterM", 7e-6,
                "n2", 2.6e-20, "lossDbPerKm", 20.0, "raman", nonlinear ? (JsonValue)"silica" : false, "nonlinear", nonlinear, "rateEquations", rate);
            return Sys(f);
        }

        static JsonObject Rate(double pumpW, string dir = "forward", bool ase = true)
            => O("medium", "Yb:silica", "dopedCoreDiameterM", 6e-6, "slices", 160, "pulseSlices", 8, "tolerance", 1e-13,
                 "pumps", new JsonArray(new JsonValue[] { O("powerW", pumpW, "wavelengthM", 976e-9, "direction", dir) }), "ase", ase);

        static JsonObject Seed(double energyJ) => O("shape", "sech2", "centerWavelengthM", 1035e-9, "durationFwhmS", 300e-15, "energyJ", energyJ, "repRateHz", 40e6);

        /// <summary>The pulse leaving the fibre carries exactly the signal power of the rate equations (linear fibre: the gain of every bin
        /// is exp of its gain integral), and the element's ledger closes: input - output = the booked gain, absorption and numerical terms.</summary>
        [Test(Category = "gain", Reference = "consistency: pulse output energy = rate-equation signal output / repetition rate; ledger closes", Tolerance = "1e-9")]
        public void FiberElement_Linear_PulseEnergyEqualsTheRateEquationSignal_AndTheLedgerCloses()
        {
            var r = Go(FiberSys(Rate(0.4), false), Spec(Seed(25e-12), O("physics", O("nonlinear", false))));
            var rec = r.Records[0]; var v = rec.Values;
            Assert.Close(v["signalOutputPowerW"] / v["repRateHz"], r.Output.TotalEnergyJ(), 1e-9, 0, "pulse energy = signal output / rep rate");
            Assert.Close(r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ(), rec.LossJ.Values.Sum(), 1e-9, 1e-24, "ledger closes");
            Assert.True(rec.LossJ.ContainsKey("gain (from inversion)") && rec.LossJ["gain (from inversion)"] < 0, "gain booked");
            Assert.Less(Math.Abs(v["photonBalanceResidual"]), 1e-6, "photon balance");
            Assert.Greater(v["rateGainDb"], 10, "gain");
            Assert.Greater(v["aseForwardPowerW"], 0, "forward ASE reported");
            Assert.Greater(v["aseBackwardPowerW"], 0, "backward ASE reported");
            Assert.True(r.Notes.Concat(rec.Notes).Any(n => n.Contains("Yb:silica")), "the catalogue medium is named");
        }

        /// <summary>Saturation: more seed power lowers the gain; more pump raises the output; a backward pump gives the same small-signal
        /// regime (the closed form) and the nonlinear fibre keeps the ledger and the linear energy to the Raman / numerical share.</summary>
        [Test(Category = "gain")]
        public void FiberElement_Saturates_AndTheNonlinearRunKeepsTheLedger()
        {
            double gWeak = Go(FiberSys(Rate(0.4, ase: false), false), Spec(Seed(1e-13), O("physics", O("nonlinear", false)))).Records[0].Values["rateGainDb"];
            double gStrong = Go(FiberSys(Rate(0.4, ase: false), false), Spec(Seed(5e-9), O("physics", O("nonlinear", false)))).Records[0].Values["rateGainDb"];
            Assert.Greater(gWeak, gStrong + 3, "a 200 mW seed saturates the gain");
            var r = Go(FiberSys(Rate(0.2, "backward"), true), Spec(Seed(2.5e-12), O("stepper", O("tolerance", 1e-8))));
            var rec = r.Records[0];
            Assert.False(r.Warnings.Any(w => w.Contains("wrap") || w.Contains("edge")), "no grid-edge warning: " + string.Join(" | ", r.Warnings));
            Assert.Close(r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ(), rec.LossJ.Values.Sum(), 1e-9, 1e-24, "ledger closes (nonlinear)");
            // SPM and Raman move energy between bins of different gain, which the inversion (set by the linear signal) does not see: the
            // pulse energy differs from the linear rate-equation signal by the reshaping, here below 2 %
            Assert.Close(rec.Values["signalOutputPowerW"] / rec.Values["repRateHz"], r.Output.TotalEnergyJ(), 2e-2, 0, "energy = rate-equation signal (reshaping < 2 %)");
            Assert.Greater(rec.BIntegralRad, 0.1, "the pulse sees SPM (B = " + rec.BIntegralRad + ")");
        }

        /// <summary>The validity warnings fire: a pulse near the saturation energy, and a repetition rate that is not much faster than the
        /// inversion's relaxation rate R + W + 1/tau.</summary>
        [Test(Category = "gain")]
        public void FiberElement_WarnsAtTheSaturationEnergy_AndAtALowRepetitionRate()
        {
            var ok = Go(FiberSys(Rate(0.4, ase: false), false), Spec(Seed(25e-12), O("physics", O("nonlinear", false))));
            Assert.False(ok.Warnings.Any(w => w.Contains("saturation energy") || w.Contains("inversion recovers")), "no warning at 40 MHz, 25 pJ: " + string.Join(" | ", ok.Warnings));
            var slow = O("shape", "sech2", "centerWavelengthM", 1035e-9, "durationFwhmS", 300e-15, "energyJ", 2e-8, "repRateHz", 50e3);
            var r = Go(FiberSys(Rate(0.4, ase: false), false), Spec(slow, O("physics", O("nonlinear", false))));
            Assert.True(r.Warnings.Any(w => w.Contains("inversion recovers")), "recovery-rate warning at 50 kHz (f tau = 42 > 10, but R + W >> 1/tau)");
            Assert.Less(r.Records[0].Values["inversionRecoveryTimeS"], 0.2e-3, "the pumped inversion relaxes much faster than tau");
            Assert.True(r.Warnings.Any(w => w.Contains("saturation energy")), "saturation-energy warning (microjoule pulses at 50 kHz): " + r.Output.TotalEnergyJ() + " J");
        }

        /// <summary>A medium on the Yb:silica base with both cross sections as tables takes them as they are: the base's McCumber zero line
        /// would otherwise add each band to the other a second time.</summary>
        [Test(Category = "gain")]
        public void Medium_WithBothTables_DoesNotAddTheMcCumberImage()
        {
            var tab = O("kind", "table", "wavelengthsM", new JsonArray(new JsonValue[] { 900e-9, 975e-9, 1030e-9, 1100e-9 }), "values", new JsonArray(new JsonValue[] { 1e-25, 2.5e-24, 0.6e-24, 1e-26 }));
            var tabA = O("kind", "table", "wavelengthsM", new JsonArray(new JsonValue[] { 900e-9, 975e-9, 1030e-9, 1100e-9 }), "values", new JsonArray(new JsonValue[] { 5e-25, 2.6e-24, 0.05e-24, 1e-27 }));
            var rate = O("medium", O("base", "Yb:silica", "emission", tab, "absorption", tabA), "dopedCoreDiameterM", 6e-6);
            var spec = FiberRateSpec.FromJson(rate, UltrafastEngine.Models.ModelRegistry.CreateDefault(), "f");
            double w975 = 2 * Math.PI * C / 975e-9, w1030 = 2 * Math.PI * C / 1030e-9;
            Assert.Close(2.5e-24, spec.Medium.SigmaE(w975), 1e-9, 0, "sigma_e(975) = the table");
            Assert.Close(0.05e-24, spec.Medium.SigmaA(w1030), 1e-9, 0, "sigma_a(1030) = the table");
        }

        [Test(Category = "gain")]
        public void FiberElement_RefusesMixedGainKeys_AndMissingRepRate()
        {
            var bad = FiberSys(Rate(0.4), false);
            bad.Elements[0].Json.Set("gainDbPerM", 3.0);
            Assert.Throws<Exception>(() => Go(bad, Spec(Seed(1e-12), O("physics", O("nonlinear", false)))), "gainDbPerM with rateEquations");
            var noRep = O("shape", "sech2", "centerWavelengthM", 1035e-9, "durationFwhmS", 300e-15, "energyJ", 1e-12);
            Assert.Throws<Exception>(() => Go(FiberSys(Rate(0.4), false), Spec(noRep, O("physics", O("nonlinear", false)))), "no repetition rate");
        }
    }
}
