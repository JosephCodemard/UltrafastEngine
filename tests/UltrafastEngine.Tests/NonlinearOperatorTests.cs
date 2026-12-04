// NonlinearOperatorTests.cs -- work package K3: the nonlinear transform operators kerr and freeCarriers (fitting plugin,
// plugins/fitting/src/NonlinearOperators.cs; docs/plugins/fitting.md#nonlinear-operators). Analytic references: thin-plate SPM of the core
// (Agrawal's NLSE without dispersion), B = k0 n2 L P / A, the Drude blue shift of a K-photon density with a Gaussian pulse in closed form,
// and the K-photon energy balance (K hbar omega0 per carrier).
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Fitting plugin: nonlinear operators (kerr, freeCarriers)")]
    public class NonlinearOperatorTests
    {
        private const double Lam = 1030e-9, N2 = 2.5e-20, Area = 1e-8;
        private const double Me = 9.1093837015e-31;

        private static JsonObject Tr(string id, params JsonObject[] ops) { var o = O("id", id, "type", "transform"); o.Set("operators", new JsonArray(ops)); return o; }
        private static RunSpec Run(JsonObject pulse, bool ss = false, JsonObject extra = null)
        {
            var e = O("grid", O("auto", false, "n", 4096, "windowS", 10e-12), "physics", O("selfSteepening", ss, "raman", false));
            if (extra != null) foreach (var kv in extra) e.Set(kv.Key, kv.Value);
            return Spec(pulse, e);
        }
        private static JsonObject Peak(double p) => O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", p);
        private static double MaxRelDiff(Complex[] a, Complex[] b)
        {
            double m = a.Max(z => z.Magnitude), d = 0;
            for (int i = 0; i < a.Length; i++) d = Math.Max(d, (a[i] - b[i]).Magnitude);
            return d / m;
        }
        private static SystemDescription Plate(double lengthM)
        {
            var s = O("format", "ultrafast-system", "name", "thin plate", "materials", O("flat", FlatMaterial(N2)));
            s.Set("elements", A(O("id", "plate", "type", "bulk", "material", "flat", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", Area))));
            return SystemDescription.FromJson(s);
        }

        [Test(Category = "transform", Reference = "WP K3 acceptance: kerr with a flat n2 Leff table (CPU stepper) and with a number (core segment) equals the core SPM of a thin plate of the same n2 L (envelope NLSE without dispersion, Agrawal), with and without self-steepening", Tolerance = "1e-8 (core segment; measured 1e-10), 2e-5 (CPU table stepper against the adaptive plate, tolerance 1e-6; measured 2e-6) of the peak field")]
        public void Kerr_FlatTableAndNumber_EqualTheCoreThinPlate()
        {
            double L = 1e-3, n2L = N2 * L, b = 2.0, p0 = b * Area / (W(Lam) / C * n2L);
            foreach (bool ss in new[] { false, true })
            {
                var plate = Go(Plate(L), Run(Peak(p0), ss));
                var num = Go(Sys(Tr("m", O("kind", "kerr", "n2LeffM3PerW", n2L, "areaM2", Area, "selfSteepening", ss))), Run(Peak(p0), ss));
                var tab = Go(Sys(Tr("m", O("kind", "kerr", "gammaTable", O("wavelengthsNm", new[] { 900.0, 1030.0, 1200.0 }, "n2LeffM3PerW", new[] { n2L, n2L, n2L }), "areaM2", Area, "selfSteepening", ss))), Run(Peak(p0), ss));
                Assert.Greater(RmsSpectralWidth(plate.Output) / RmsSpectralWidth(plate.Input), 2.0, "B = 2 broadens the spectrum (the comparison is not trivial)");
                Assert.Less(MaxRelDiff(num.Output.Ax, plate.Output.Ax), 1e-8, "number (core segment) = thin plate, selfSteepening " + ss);
                Assert.Less(MaxRelDiff(tab.Output.Ax, plate.Output.Ax), 2e-5, "flat table (CPU stepper) = thin plate, selfSteepening " + ss);
                Assert.Close(plate.Records[0].BIntegralRad, num.Records[0].BIntegralRad, 1e-3, 0, "same B-integral in the record");
            }
        }

        [Test(Category = "transform", Reference = "B = k0 n2Leff P_peak / A with the physical intensity: linear in the pulse energy; the phase at the peak equals B (no self-steepening)", Tolerance = "1e-9 (ratio), 1e-6 (phase)")]
        public void Kerr_BIntegral_IsLinearInPulseEnergy()
        {
            double n2L = 7e-19 * 3e-6;   // a Ta2O5 estimate: n2 7e-19 m^2/W over a few um (a Ta2O5 estimate in the coatings requirement note, carried as unverified in the catalogue)
            var sys = Sys(Tr("m", O("kind", "kerr", "n2LeffM3PerW", n2L, "selfSteepening", false)).Set("beam", O("kind", "constant", "radiusM", 0.68e-3)));
            double area = Math.PI * 0.68e-3 * 0.68e-3 / 2;
            double[] bs = new double[2];
            for (int k = 0; k < 2; k++)
            {
                double e = (k + 1) * 40e-6;
                var r = Go(sys, Run(Gauss(Lam, 175e-15, e)));
                double pk = PulseMetrics.TemporalPower(r.Input).Max();
                bs[k] = r.Records[0].BIntegralRad;
                Assert.Close(W(Lam) / C * n2L * pk / area, bs[k], 1e-9, 0, "B = k0 n2Leff P / A at " + e + " J");
                Assert.Close(bs[k], r.Records[0].Values["kerrBRad"], 1e-12, 0, "kerrBRad reading");
                var ti = r.Input.TemporalAx(); var to = r.Output.TemporalAx();
                int ip = Enumerable.Range(0, ti.Length).OrderByDescending(i => ti[i].Magnitude).First();
                Assert.Close(bs[k], (to[ip] / ti[ip]).Phase, 1e-6, 0, "nonlinear phase at the peak = B");
                Assert.True(r.Records[0].Notes.Any(n => n.Contains("the element's beam")), "the intensity comes from the element's beam" + ": " + string.Join(" | ", r.Records[0].Notes));
            }
            Assert.Close(2.0, bs[1] / bs[0], 1e-9, 0, "B doubles with the energy");
        }

        /// <summary>Closed form for a Gaussian I0 exp(-t^2/tau^2) and the K-photon density rho(t) = s rho_n eta^K integral I^K (no depletion, no recombination):
        /// rho(inf) = s rho_n (eta I0)^K tau sqrt(pi / K); a phase-only modulation moves the spectral centroid by the power-weighted mean of -d phi / dt, with
        /// phi = -k0 Leff rho / (2 n0 rho_c): delta omega = k0 Leff s rho_n (eta I0)^K / (2 n0 rho_c sqrt(K + 1)).</summary>
        [Test(Category = "transform", Reference = "Drude blue shift of a K-photon density (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6 and 15, first order in rho) for a Gaussian, in closed form; the shift is blue", Tolerance = "2e-3 (measured 3.5e-4: the density is sampled before each time step, a second-order offset in dt / tau)")]
        public void FreeCarriers_DrudeShift_EqualsTheAnalyticBlueShift()
        {
            int K = 4; double sigma = 1e-51, rhoN = 2e28, eta = 1.5, leff = 1e-5, n0 = 2.1, mass = 0.5, p0 = 1e7, fwhm = 100e-15;
            JsonObject Op(double s, double en) => O("kind", "freeCarriers", "order", K, "sigmaK", s, "enhancement", en, "leffM", leff, "neutralDensityM3", rhoN,
                "layerIndex", n0, "effectiveMass", mass, "absorption", false, "frequencyResolved", false, "areaM2", Area);
            var r = Go(Sys(Tr("m", Op(sigma, eta))), Run(Peak(p0)));
            double i0 = p0 / Area, tau = fwhm / (2 * Math.Sqrt(Math.Log(2)));
            var (e, hbar, eps0) = UltrafastEngine.Physics.PlasmaResponse.RateConstants;
            double rhoInf = sigma * rhoN * Math.Pow(eta * i0, K) * tau * Math.Sqrt(Math.PI / K);
            double rhoC = eps0 * mass * Me * Math.Pow(r.Output.Grid.OmegaCenter, 2) / (e * e), k0 = r.Output.Grid.ReportOmega / C;
            double dw = k0 * leff * sigma * rhoN * Math.Pow(eta * i0, K) / (2 * n0 * rhoC * Math.Sqrt(K + 1));
            double shift = SpectralCentroid(r.Output) - SpectralCentroid(r.Input);
            Assert.Greater(shift, 0, "free carriers blue-shift the pulse");
            Assert.Close(dw, shift, 2e-3, 0, "centroid shift = the closed form");
            Assert.Close(rhoInf, r.Records[0].Values["peakCarrierDensityM3"], 2e-3, 0, "peak density = s rho_n (eta I0)^K tau sqrt(pi/K)");
            Assert.Close(r.Input.TotalEnergyJ(), r.Output.TotalEnergyJ(), 1e-9, 0, "absorption off: phase only");
            // the enhancement enters as eta^K: sigma eta^K with eta = 1 gives the same field
            var r1 = Go(Sys(Tr("m", Op(sigma * Math.Pow(eta, K), 1))), Run(Peak(p0)));
            Assert.Less(MaxRelDiff(r1.Output.Ax, r.Output.Ax), 1e-12, "enhancement = sigmaK x enhancement^K");
        }

        [Test(Category = "transform", Reference = "energy balance of K-photon absorption: each carrier takes K hbar omega0, so the absorbed energy is K hbar omega0 rho A Leff (small depletion)", Tolerance = "5e-3 (the density falls by about 1e-3 x K along Leff)")]
        public void FreeCarriers_AbsorbedEnergy_IsKPhotonsPerCarrier_AndKerrAddsItsB()
        {
            int K = 3; double sigma = 1e-37, rhoN = 2e28, leff = 2e-6, p0 = 1e7;   // absorbs about 1e-3: the density barely falls along Leff
            var op = O("kind", "freeCarriers", "order", K, "sigmaK", sigma, "leffM", leff, "neutralDensityM3", rhoN, "areaM2", Area);
            var kerr = O("kind", "kerr", "n2LeffM3PerW", 7e-19 * leff, "areaM2", Area);
            var r = Go(Sys(Tr("m", kerr, op)), Run(Peak(p0)));
            var rec = r.Records[0];
            double rho = rec.Values["peakCarrierDensityM3"], absorbed = r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ();
            var (e, hbar, _) = UltrafastEngine.Physics.PlasmaResponse.RateConstants;
            Assert.Greater(absorbed / r.Input.TotalEnergyJ(), 1e-4, "the test absorbs a measurable share");
            Assert.Less(absorbed / r.Input.TotalEnergyJ(), 1e-2, "small depletion: the first-order balance holds");
            Assert.Close(K * hbar * r.Output.Grid.ReportOmega * rho * Area * leff, absorbed, 5e-3, 0, "absorbed = K hbar omega0 rho A Leff");
            Assert.Close(absorbed, rec.Values["freeCarrierAbsorbedJ"], 1e-9, 0, "reading");
            Assert.Close(absorbed, rec.LossJ["absorption"], 1e-6, 0, "booked as absorption in the loss budget");
            Assert.Close(W(Lam) / C * 7e-19 * leff * PulseMetrics.TemporalPower(r.Input).Max() / Area, rec.BIntegralRad, 1e-9, 0, "the kerr in the same segment reports its B");
            Assert.True(rec.Notes.Any(n => n.Contains("kerr + freeCarriers")), "kerr and freeCarriers share one segment" + ": " + string.Join(" | ", rec.Notes));
        }

        [Test(Category = "transform", Reference = "dielectric coatings damage at 1e26-1e27 m^-3 with femtosecond pulses: the operator warns from 1e26 m^-3")]
        public void FreeCarriers_WarnsNearTheDamageDensity()
        {
            var op = O("kind", "freeCarriers", "order", 3, "sigmaK", 1e-33, "leffM", 1e-6, "neutralDensityM3", 2e28, "areaM2", Area);
            var r = Go(Sys(Tr("m", op)), Run(Peak(1e7)));
            Assert.Greater(r.Records[0].Values["peakCarrierDensityM3"], 1e26, "the density reaches the warning level");
            Assert.True(r.Warnings.Any(w => w.Contains("free-carrier density") && w.Contains("'m'")), "warning: " + string.Join(" | ", r.Warnings));
            Assert.Greater(r.Records[0].Values["criticalDensityFraction"], 0.05, "fraction of the critical density reported");
        }

        [Test(Category = "transform")]
        public void Kerr_NeedsABeam_AndUsesTheInputBeam_AndInvertsExactly()
        {
            var op = O("kind", "kerr", "n2LeffM3PerW", 1e-24);
            Assert.Throws<UltrafastEngine.Models.ModelException>(() => Go(Sys(Tr("m", op)), Run(Peak(1e7))), "no beam anywhere: a clear error");
            var s = O("format", "ultrafast-system", "name", "t", "inputBeam", O("kind", "constant", "areaM2", Area));
            s.Set("elements", A(Tr("m", op)));
            var r = Go(SystemDescription.FromJson(s), Run(Peak(1e7)));
            Assert.True(r.Records[0].Notes.Any(n => n.Contains("inputBeam")), "the area comes from inputBeam" + ": " + string.Join(" | ", r.Records[0].Notes));
            Assert.Close(W(Lam) / C * 1e-24 * 1e7 / Area, r.Records[0].BIntegralRad, 1e-3, 0, "B from the input beam's area");
            foreach (var spec in new[] { O("kind", "kerr", "n2LeffM3PerW", 3e-23, "areaM2", Area), O("kind", "kerr", "gammaTable", O("wavelengthsNm", new[] { 1000.0, 1060.0 }, "n2LeffM3PerW", new[] { 2e-23, 4e-23 }), "areaM2", Area) })
            {
                var k = TransformOperators.Create(spec, 0, new TransformContext { Omega0 = W(Lam), ElementId = "t" });
                var p = Go(Sys(), Run(Peak(1e8))).Output;
                var back = k.Invert(k.Apply(p), 0);
                Assert.Less(MaxRelDiff(back.Ax, p.Ax), 1e-5, "kerr then its inverse returns the pulse (" + k.Description + ")");
                Assert.Greater(MaxRelDiff(k.Apply(p).Ax, p.Ax), 1e-2, "the operator does change the pulse");
            }
        }
    }
}
