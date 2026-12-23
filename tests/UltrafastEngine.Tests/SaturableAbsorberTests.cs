// SaturableAbsorberTests.cs -- the population preset "saturableAbsorber" (Physics/PopulationPresets.cs, docs/reference/ionization.md#saturable-and-
// reverse-saturable-absorbers), resolved along z: fast (steady-state) and slow (Frantz-Nodvik) closed forms in thick samples, saturable and
// reverse-saturable, over a beam in the radial model and in carrier-resolved mode; the energy ledger, the preset against its written-out rates
// and the error messages.
using System;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class SaturableAbsorberTests
    {
        private const double C = 2.99792458e8, Hbar = 1.054571817e-34, Lambda = 800e-9, Area = 1e-8, L = 1e-3, Sigma = 4e-20;
        private static double Hw => Hbar * 2 * Math.PI * C / Lambda;

        private static JsonObject Preset(JsonObject pars, string label = "sa") => O("preset", "saturableAbsorber", "params", pars, "label", label);

        private static JsonObject Rule(JsonValue model) => O("target", "element:plate", "property", "population", "mode", "add", "model", model);

        /// <summary>A bulk element (constant index 1.45, n2 = 0, beam area 1e-8 m^2, length L) with the population <paramref name="model"/>.</summary>
        private static RunResult Plate(JsonObject model, double energyJ, double fwhmS, double windowS, int n, double? tolerance = null, bool carrier = false)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0, 1.45)));
            o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "constant", "areaM2", Area))));
            var physics = O("selfSteepening", false, "raman", false);
            if (carrier) physics.Set("fieldMode", "carrier");
            var extra = O("physics", physics, "compute", O("backend", "cpu"), "grid", O("auto", false, "n", n, "windowS", windowS), "overrides", A(Rule(model)));
            if (tolerance.HasValue) extra.Set("stepper", O("tolerance", tolerance.Value));
            return Go(SystemDescription.FromJson(o), Spec(Gauss(Lambda, fwhmS, energyJ), extra));
        }

        private static double Transmission(RunResult r) => r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ();

        /// <summary>The expected energy transmission of a fast absorber: at every time sample the implicit steady-state propagation law
        /// g(x) = 0 is solved for the output intensity x by Newton (g and its derivative from <paramref name="g"/>).</summary>
        private static double FastExpected(RunResult r, double a0L, Func<double, double, (double G, double D)> g)
        {
            var ax = r.Input.TemporalAx();
            double inSum = 0, outSum = 0;
            foreach (var a in ax)
            {
                double iin = a.Magnitude * a.Magnitude / Area;
                inSum += iin;
                if (!(iin > 0)) continue;
                double x = iin * Math.Exp(-a0L);
                for (int k = 0; k < 100; k++)
                {
                    var (v, d) = g(x, iin);
                    double nx = x - v / d;
                    if (!(nx > 0)) nx = 0.5 * x;
                    bool done = Math.Abs(nx - x) <= 1e-15 * x;
                    x = nx;
                    if (done) break;
                }
                outSum += x;
            }
            return outSum / inSum;
        }

        private static RunResult Fast(double sigmaEs, out double iSat, out double a0L)
        {
            double tau = 10e-15, fwhm = 10e-12;
            a0L = 2; iSat = Hw / (Sigma * tau);
            double energy = iSat * Area * fwhm * 1.0645;   // peak intensity about I_sat
            var pars = O("alpha0PerM", a0L / L, "sigmaGsM2", Sigma, "tauS", tau);
            if (sigmaEs > 0) pars.Set("sigmaEsM2", sigmaEs);
            return Plate(Preset(pars), energy, fwhm, 60e-12, 1024);
        }

        [Test(Reference = "fast saturable absorber, steady state (Siegman, Lasers, ch. 7), integrated through the sample: ln(s_out/s_in) + (s_out - s_in) = -alpha0 L, s = I/I_s, I_s = hbar omega0 / (sigma tau), at every time sample (10 ps pulse, tau 10 fs, alpha0 L = 2)", Tolerance = "1e-4 (transmitted energy)")]
        public void FastAbsorber_ThickSample_MatchesTheImplicitClosedForm()
        {
            var r = Fast(0, out double iSat, out double a0L);
            double expected = FastExpected(r, a0L, (x, iin) => (Math.Log(x / iin) + (x - iin) / iSat + a0L, 1 / x + 1 / iSat));
            Assert.Greater(expected, Math.Exp(-a0L) + 1e-2, "saturation is visible");
            Assert.Close(expected, Transmission(r), 1e-4, 0, "transmitted energy fraction");
        }

        [Test(Reference = "fast reverse-saturable absorber (sigma_es = 5 sigma_gs): alpha = alpha0 (1 + b s)/(1 + s), so ln(s_out/s_in) + ((1-b)/b) ln((1 + b s_out)/(1 + b s_in)) = -alpha0 L", Tolerance = "1e-4 (transmitted energy)")]
        public void FastReverseSaturableAbsorber_MatchesTheImplicitClosedForm()
        {
            double b = 5;
            var r = Fast(b * Sigma, out double iSat, out double a0L);
            double expected = FastExpected(r, a0L, (x, iin) => (
                Math.Log(x / iin) + (1 - b) / b * Math.Log((1 + b * x / iSat) / (1 + b * iin / iSat)) + a0L,
                1 / x + (1 - b) / b * (b / iSat) / (1 + b * x / iSat)));
            Assert.Less(expected, Math.Exp(-a0L) - 1e-3, "reverse saturation lowers the transmission");
            Assert.Close(expected, Transmission(r), 1e-4, 0, "transmitted energy fraction");
        }

        private const double SlowFwhm = 100e-15, SlowWindow = 2e-12;
        // The states are integrated from the intensity interpolated linearly between the samples (docs/reference/ionization.md#limits), so the slow
        // absorber converges to Frantz-Nodvik at second order in the sample spacing dt: rel. error 1.9e-4 at dt = 3.9 fs (n = 512, 100 fs pulse),
        // 4.9e-5 at 1024, 1.3e-5 at 2048; n = 8192 (dt = 0.24 fs) gives 1.4e-6 and a heat / absorbed of 8e-7.
        private const int SlowN = 8192;

        private static double Fs => Hw / Sigma;

        private static double Frantz(double t0, double ratio) => Math.Log(1 + t0 * (Math.Exp(ratio) - 1)) / ratio;

        private static RunResult Slow(double t0, double ratio, double b = 0, double? tolerance = null, bool carrier = false, int? n = null)
        {
            var pars = O("alpha0PerM", -Math.Log(t0) / L, "sigmaGsM2", Sigma);
            if (b > 0) pars.Set("sigmaEsM2", b * Sigma);
            return Plate(Preset(pars), ratio * Fs * Area, SlowFwhm, SlowWindow, n ?? (carrier ? 1024 : SlowN), tolerance, carrier);
        }

        [Test(Reference = "slow saturable absorber (no recovery), Frantz-Nodvik (J. Appl. Phys. 34, 2346, 1963) with absorption: T = (F_s/F_in) ln[1 + T0 (exp(F_in/F_s) - 1)], F_s = hbar omega0 / sigma_gs, T0 = exp(-alpha0 L)", Tolerance = "1e-5 (transmission); 2e-6 between stepper tolerances 1e-6 and 1e-8")]
        public void SlowAbsorber_MatchesFrantzNodvik()
        {
            foreach (double ratio in new[] { 0.3, 3.0 })
            {
                double t0 = 0.1;
                Assert.Close(Frantz(t0, ratio), Transmission(Slow(t0, ratio)), 1e-5, 0, "F_in/F_s = " + ratio);
                // the stepper's own error does not depend on the sample spacing: checked on 1024 samples
                Assert.Close(Transmission(Slow(t0, ratio, 0, 1e-8, false, 1024)), Transmission(Slow(t0, ratio, 0, null, false, 1024)), 2e-6, 0, "self-convergence at F_in/F_s = " + ratio);
            }
        }

        [Test(Reference = "slow reverse-saturable absorber (sigma_es = 5 sigma_gs): exact reduction of the rate and propagation equations to dPhi/dz = -N_t [sigma_es Phi + (1 - sigma_es/sigma_gs)(1 - exp(-sigma_gs Phi))] for the photon fluence Phi, integrated by RK4 in 1e4 steps", Tolerance = "1e-5 (transmission)")]
        public void SlowReverseSaturableAbsorber_MatchesTheFluenceOde()
        {
            double t0 = 0.7, ratio = 3, b = 5;
            double nt = -Math.Log(t0) / L / Sigma, ses = b * Sigma, phiIn = ratio / Sigma, phi = phiIn, h = L / 10000;
            double F(double p) => -nt * (ses * p + (1 - b) * (1 - Math.Exp(-Sigma * p)));
            for (int i = 0; i < 10000; i++)
            {
                double k1 = F(phi), k2 = F(phi + 0.5 * h * k1), k3 = F(phi + 0.5 * h * k2), k4 = F(phi + h * k3);
                phi += h * (k1 + 2 * k2 + 2 * k3 + k4) / 6;
            }
            double expected = phi / phiIn, got = Transmission(Slow(t0, ratio, b));
            Assert.Less(expected, t0, "reverse saturation lowers the transmission");
            Assert.Close(expected, got, 1e-5, 0, "transmitted energy fraction");
        }

        [Test(Reference = "slow absorber over a Gaussian beam (w = 1 mm, z_R/L > 1e4): E_out = integral 2 pi r F_out(F_in(r)) dr with the Frantz-Nodvik law at every radius", Tolerance = "1e-4 (transmission)", Slow = true)]
        public void SlowAbsorber_Radial_MatchesFrantzNodvikOverTheBeam()
        {
            double w = 1e-3, len = 1e-4, t0 = 0.1, peak = 3 * Fs;
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0, 1.45)));
            o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", len, "beam", O("kind", "gaussian", "w0M", w),
                "transverse", O("model", "radial", "points", 48, "radiusM", 4e-3))));
            var extra = O("physics", O("selfSteepening", false, "raman", false), "compute", O("backend", "cpu"), "grid", O("auto", false, "n", 1024, "windowS", SlowWindow),
                "overrides", A(Rule(Preset(O("alpha0PerM", -Math.Log(t0) / len, "sigmaGsM2", Sigma)))));
            var r = Go(SystemDescription.FromJson(o), Spec(Gauss(Lambda, SlowFwhm, peak * Math.PI * w * w / 2), extra));
            double inSum = 0, outSum = 0, dr = 4e-3 / 4000;
            for (int i = 0; i < 4000; i++)
            {
                double rr = (i + 0.5) * dr, fin = peak * Math.Exp(-2 * rr * rr / (w * w));
                double ratio = fin / Fs;
                inSum += rr * fin;
                outSum += rr * (ratio > 1e-12 ? Fs * Math.Log(1 + t0 * (Math.Exp(ratio) - 1)) : t0 * fin);
            }
            Assert.Close(outSum / inSum, Transmission(r), 1e-4, 0, "transmitted energy fraction over the beam");
        }

        [Test(Reference = "slow saturable absorber, carrier-resolved model: the same Frantz-Nodvik transmission", Tolerance = "1e-4 (transmission)")]
        public void CarrierResolved_SlowAbsorber_MatchesFrantzNodvik()
        {
            var r = Slow(0.1, 3, 0, null, true);
            Assert.Close(Frantz(0.1, 3), Transmission(r), 1e-4, 0, "transmitted energy fraction");
        }

        [Test(Reference = "energy ledger of a slow absorber (sigma_es = sigma_se = 0, no recovery): every absorbed photon is stored", Tolerance = "1e-11 of the input (ledger), 1e-6 of the absorbed energy (heat)")]
        public void Ledger_SlowAbsorber_StoresEveryAbsorbedPhoton()
        {
            var r = Slow(0.1, 3);
            double ein = r.Input.TotalEnergyJ(), booked = r.Records.Sum(x => x.LossJ.Values.Sum());
            Assert.Close(ein - r.Output.TotalEnergyJ(), booked, 0, 1e-11 * ein, "input - output = booked losses");
            var v = r.Records[0].Values;
            double a = v["populationAbsorbedJ.sa"];
            Assert.Greater(a, 0.1 * ein, "the sample absorbs");
            Assert.Less(Math.Abs(v["populationHeatJ.sa"]), 1e-6 * a, "no heat");
        }

        [Test(Reference = "the preset against its rate equations written out by hand (two-level absorber with excited-state absorption and stimulated emission)", Tolerance = "1e-15 (field)")]
        public void Preset_EqualsTheWrittenOutRates()
        {
            double nt = 2e22, ses = 8e-20, sse = 1e-20, tau = 300e-15;
            var preset = Preset(O("densityM3", nt, "sigmaGsM2", Sigma, "sigmaEsM2", ses, "sigmaSeM2", sse, "tauS", tau));
            var written = O("label", "sa", "states", O("X", O("initialM3", 0.0, "energyJ", "hbar*omega0")),
                "rates", O("X", "(sg*(Nt - X) - ss*X)*I/(hbar*omega0) - X/tau"), "absorbedPower", "(sg*(Nt - X) - ss*X + se*X)*I",
                "params", O("sg", Sigma, "se", ses, "ss", sse, "Nt", nt, "tau", tau));
            double e = 2 * Fs * Area;
            var a = Plate(preset, e, SlowFwhm, SlowWindow, SlowN).Output.TemporalAx();
            var b = Plate(written, e, SlowFwhm, SlowWindow, SlowN).Output.TemporalAx();
            double max = a.Max(x => x.Magnitude), diff = 0;
            for (int i = 0; i < a.Length; i++) diff = Math.Max(diff, (a[i] - b[i]).Magnitude);
            Assert.Less(diff, 1e-15 * max, "largest field difference " + diff / max);
        }

        [Test]
        public void Preset_Errors()
        {
            void Fails(JsonObject pars, string expect)
            {
                try { PopulationModel.Create(OverrideRule.FromJson(Rule(Preset(pars)), ModelSource.RunOverride, "test"), ModelRegistry.CreateDefault(), null); }
                catch (ModelException ex) { Assert.True(ex.Message.Contains(expect), "message names " + expect + ": " + ex.Message); return; }
                throw new Exception("no error: " + expect);
            }
            Fails(O("densityM3", 1e22), "sigmaGsM2");
            Fails(O("densityM3", 1e22, "alpha0PerM", 100.0, "sigmaGsM2", Sigma), "alpha0PerM");
            Fails(O("sigmaGsM2", Sigma), "densityM3");
            Fails(O("densityM3", 1e22, "sigmaGsM2", -1e-20), "sigmaGsM2");
            Fails(O("densityM3", 1e22, "sigmaGsM2", Sigma, "sigmaEsM2", -1e-20), "sigmaEsM2");
            Fails(O("densityM3", 1e22, "sigmaGsM2", Sigma, "tauS", 0.0), "tauS");
            Fails(O("densityM3", 1e22, "sigmaGsM2", Sigma, "recoveryS", 1e-12), "recoveryS");
        }
    }
}
