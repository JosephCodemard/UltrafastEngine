using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The "bidirectional" element (docs/reference/bidirectional.md) against the exact solutions of its own equations.</summary>
    [TestArea("Nonlinear propagation")]
    public class BidirectionalTests
    {
        private const double N = 1.45, Lambda = 1030e-9, N2 = 3e-20, Area = 1e-10;
        private const double V = C / N;

        private static JsonObject Element(double length, params object[] kv)
        {
            var e = O("id", "x", "type", "bidirectional", "material", "flat", "lengthM", length);
            foreach (var p in O(kv)) e.Set(p.Key, p.Value);
            return e;
        }

        private static JsonObject Kerr() => O("kind", "constant", "areaM2", Area);

        private static RunResult Run(JsonObject element, JsonObject pulse, int n, double window, double n2 = 0, JsonObject physics = null, double tolerance = 0)
        {
            var sys = O("format", "ultrafast-system", "version", 2, "name", "t", "materials",
                O("flat", FlatMaterial(n2, N), "vac", FlatMaterial(0, 1.0)));
            sys.Set("elements", A(element));
            var grid = O("n", n, "windowS", window, "auto", false);
            var extra = O("grid", grid);
            if (tolerance > 0) extra.Set("stepper", O("tolerance", tolerance));
            if (physics != null) extra.Set("physics", physics);
            return Go(SystemDescription.FromJson(sys), Spec(pulse, extra));
        }

        private static double Sq(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;

        [Test(Reference = "Airy function of a lossless Fabry-Perot, T = (1-R)^2 / ((1-R)^2 + 4 R sin^2(k L))", Tolerance = "1e-9")]
        public void FabryPerot_LongPulse_IsTheAiryTransmission()
        {
            const double L = 3e-3, R = 0.3;
            var r = Run(Element(L, "frontReflectance", R, "backReflectance", R), Gauss(Lambda, 10e-12, 1e-9), 16384, 30 * 2 * L / V);
            var g = r.Output.Grid;
            double peak = r.Input.Ax.Max(z => Sq(z));
            int checkedBins = 0; double worst = 0;
            for (int i = 0; i < g.N; i++)
            {
                if (Sq(r.Input.Ax[i]) < 1e-6 * peak) continue;
                double s = Math.Sin(N * g.OmegaAbsolute[i] * L / C);
                double airy = (1 - R) * (1 - R) / ((1 - R) * (1 - R) + 4 * R * s * s);
                worst = Math.Max(worst, Math.Abs(Sq(r.Output.Ax[i]) / Sq(r.Input.Ax[i]) / airy - 1));
                checkedBins++;
            }
            Assert.Greater(checkedBins, 100, "bins checked");
            Assert.Less(worst, 1e-9, "relative difference from the Airy function");
        }

        [Test(Reference = "Fresnel echo train of a slab: energy of echo k = (1-R)^2 R^(2k), delay 2 k L n / c", Tolerance = "1e-9")]
        public void ShortPulse_EchoTrain_HasTheFresnelAmplitudes()
        {
            const double L = 3e-3;
            var r = Run(Element(L, "medium", "vac"), Gauss(Lambda, 100e-15, 1e-9), 32768, 400e-12);
            double R = Math.Pow((N - 1) / (N + 1), 2);
            var g = r.Output.Grid; var t = r.Output.TemporalAx();
            double ein = r.Input.TotalEnergyJ();
            for (int k = 0; k < 4; k++)
            {
                double at = 2 * k * L / V, e = 0, first = 0;
                for (int i = 0; i < g.N; i++)
                    if (Math.Abs(g.Time[i] - at) < 5e-12) { double p = Sq(t[i]) * g.DTime; e += p; first += p * g.Time[i]; }
                Assert.Close((1 - R) * (1 - R) * Math.Pow(R, 2 * k) * ein, e, 1e-9, 0, "energy of echo " + k);
                Assert.Close(at, first / e, 0, 1e-15, "delay of echo " + k);
            }
            Assert.Equal(0, r.Warnings.Count(w => w.Contains("bidirectional")), "no wrap or stored-energy warning");
        }

        [Test(Reference = "Coupled-mode theory of a uniform Bragg grating (Kogelnik and Shank 1972): R = sinh^2(sL) / (cosh^2(sL) - delta^2/kappa^2)", Tolerance = "1e-5 absolute")]
        public void BraggGrating_ReflectedSpectrumIsTheCoupledModeResult()
        {
            const double L = 1e-2, kappaL = 1;
            double kappa = kappaL / L, dn = kappa * Lambda / Math.PI;
            var r = Run(Element(L, "frontReflectance", 0.0, "backReflectance", 0.0, "output", "reflected", "grating", O("braggWavelengthM", Lambda, "indexModulation", dn)),
                Gauss(Lambda, 20e-12, 1e-9), 16384, 390e-12);
            Assert.Greater(r.Records[0].Values["cells"], 1999, "cells");
            var g = r.Output.Grid;
            // kappa of the element is taken at the carrier of the grid
            double k = dn * g.ReportOmega / (2 * C), period = Lambda / (2 * N);
            double peak = r.Input.Ax.Max(z => Sq(z)), worst = 0;
            int outside = 0;
            for (int i = 0; i < g.N; i++)
            {
                if (Sq(r.Input.Ax[i]) < 1e-6 * peak) continue;
                double delta = N * g.OmegaAbsolute[i] / C - Math.PI / period;
                Complex s = Complex.Sqrt(k * k - delta * delta), sh = Complex.Sinh(s * L), ch = Complex.Cosh(s * L);
                double expected = ((sh * sh) / (ch * ch - delta * delta / (k * k))).Real;
                worst = Math.Max(worst, Math.Abs(Sq(r.Output.Ax[i]) / Sq(r.Input.Ax[i]) - expected));
                if (Math.Abs(delta) > 2.5 * k) outside++;
            }
            Assert.Greater(outside, 10, "the spectrum reaches well outside the stop band");
            Assert.Less(worst, 1e-5, "difference from coupled-mode reflectance");
        }

        [Test(Reference = "Counter-propagating cross-phase modulation, exact for group velocity only: phase = 2 gamma (v/2) E_counter = gamma v E_counter", Tolerance = "1e-6")]
        public void CounterPropagatingPulses_XpmPhaseIsGammaVTimesTheEnergy()
        {
            const double L = 2e-3;
            JsonObject El(double energy) => Element(L, "frontReflectance", 0.0, "backReflectance", 0.0, "beam", Kerr(),
                "counterPulse", O("shape", "gaussian", "durationFwhmS", 100e-15, "energyJ", energy));
            var with = Run(El(1e-6), Gauss(Lambda, 100e-15, 1e-9), 8192, 20e-12, N2);
            var without = Run(El(1e-30), Gauss(Lambda, 100e-15, 1e-9), 8192, 20e-12, N2);
            var g = with.Output.Grid;
            Assert.Greater(100e-15 / g.DTime, 24, "points per FWHM");
            double gamma = g.ReportOmega * N2 / (C * Area), expected = gamma * V * with.Records[0].Values["counterEnergyJ"];
            Assert.Greater(expected, 0.1, "a phase worth measuring (rad)");
            var a = with.Output.TemporalAx(); var b = without.Output.TemporalAx();
            double peak = b.Max(z => Sq(z)), phaseErr = 0, modulusErr = 0;
            for (int i = 0; i < g.N; i++)
            {
                if (Sq(b[i]) < 1e-3 * peak) continue;
                phaseErr = Math.Max(phaseErr, Math.Abs((a[i] * Complex.Conjugate(b[i])).Phase / expected - 1));
                modulusErr = Math.Max(modulusErr, Math.Abs(a[i].Magnitude / b[i].Magnitude - 1));
            }
            Assert.Less(phaseErr, 1e-6, "relative XPM phase error");
            Assert.Less(modulusErr, 1e-6, "modulus unchanged");
        }

        [Test(Reference = "Without reflections, grating or counter pulse the equations are the dispersionless nonlinear Schroedinger equation of a bulk element", Tolerance = "1e-6 of the peak field")]
        public void ForwardOnlyLimit_EqualsTheBulkElement()
        {
            const double L = 1e-3;
            var pulse = Gauss(Lambda, 100e-15, 2e-7);
            var bi = Run(Element(L, "frontReflectance", 0.0, "backReflectance", 0.0, "beam", Kerr()), pulse, 4096, 8e-12, N2);
            var bulk = Run(O("id", "x", "type", "bulk", "material", "flat", "lengthM", L, "beam", Kerr(), "selfSteepening", false), Gauss(Lambda, 100e-15, 2e-7), 4096, 8e-12, N2, null, 1e-9);
            var a = bi.Output.TemporalAx(); var b = bulk.Output.TemporalAx();
            double peak = b.Max(z => z.Magnitude);
            Assert.Greater(bulk.Records[0].BIntegralRad, 2, "the Kerr effect is large");
            Assert.Less(a.Zip(b, (x, y) => (x - y).Magnitude).Max() / peak, 1e-6, "field difference / peak field");
            Assert.Close(bulk.Records[0].BIntegralRad, bi.Records[0].BIntegralRad, 1e-3, 0, "B-integral");
        }

        [Test(Reference = "Group delay: a pulse entering the back face at t = delayS leaves the front face at delayS + L n / c", Tolerance = "1 fs")]
        public void CounterPulse_LeavesTheFrontFaceAfterItsDelayAndTheTransit()
        {
            const double L = 2e-3, delay = 3e-12;
            var r = Run(Element(L, "frontReflectance", 0.0, "backReflectance", 0.0, "output", "reflected",
                "counterPulse", O("shape", "gaussian", "durationFwhmS", 100e-15, "energyJ", 1e-9, "delayS", delay)), Gauss(Lambda, 100e-15, 1e-24), 4096, 40e-12);
            Assert.Close(1e-9, r.Output.TotalEnergyJ(), 1e-9, 0, "the counter pulse leaves through the reflected port");
            Assert.Close(delay + L / V, TemporalCentroid(r.Output), 0, 1e-15, "arrival at the front face");
        }

        [Test(Reference = "group delay: a counter pulse entering the back face at delayS is reflected there with power R_b and leaves the transmitted port at delayS - L n / c in its frame (the frame takes out one transit); the planned window holds it", Tolerance = "1 fs; 1e-9")]
        public void CounterPulse_EchoInTheTransmittedPort_FitsTheWindow()
        {
            const double L = 1e-3, delay = -5e-12, rb = 0.5;
            var sys = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("flat", FlatMaterial(0, N)));
            sys.Set("elements", A(Element(L, "frontReflectance", 0.0, "backReflectance", rb,
                "counterPulse", O("shape", "gaussian", "durationFwhmS", 100e-15, "energyJ", 1e-9, "delayS", delay))));
            var r = Go(SystemDescription.FromJson(sys), Spec(Gauss(Lambda, 100e-15, 1e-24), null));
            double half = 0.5 * r.Output.Grid.N * r.Output.Grid.DTime;
            Assert.Greater(half, Math.Abs(delay - L / V), "the window holds the echo at " + (delay - L / V) * 1e12 + " ps");
            Assert.Close(rb * 1e-9, r.Output.TotalEnergyJ(), 1e-9, 0, "the echo off the back face");
            Assert.Close(delay - L / V, TemporalCentroid(r.Output), 0, 1e-15, "leaves at delayS - the transit");
        }

        [Test(Reference = "memory guard of the time-domain solver: a counter pulse 0.2 us late on a 1 um medium (one cell) needs about 4e7 time steps and output samples, over 2 GiB; refused before it allocates, with the cause and the fix", Tolerance = "exact")]
        public void TimeDomainSolver_AboveTwoGibibytes_IsRefused()
        {
            string message = "";
            try
            {
                Run(Element(1e-6, "frontReflectance", 0.0, "backReflectance", 0.0,
                    "counterPulse", O("shape", "gaussian", "durationFwhmS", 100e-15, "energyJ", 1e-12, "delayS", 2e-7)), Gauss(Lambda, 100e-15, 1e-12), 4096, 4096e-14);
            }
            catch (Exception ex) { message = ex.Message; }
            Assert.True(message.Contains("GiB") && message.Contains("time-domain") && message.Contains("delayS"), "refused: " + message);
        }

        private static JsonObject Everything(string output) => Element(1e-3, "medium", "vac", "beam", Kerr(), "output", output,
            "grating", O("braggWavelengthM", 1030.5e-9, "indexModulation", 1000 * Lambda / Math.PI),
            "counterPulse", O("shape", "gaussian", "durationFwhmS", 300e-15, "energyJ", 3e-8, "delayS", 1e-12));

        [Test(Reference = "Energy conservation of the lossless coupled-mode equations; the loss budget closes", Tolerance = "1e-9; ledger 1e-12")]
        public void Energy_InputPlusCounterEqualsTransmittedPlusReflected()
        {
            foreach (var output in new[] { "transmitted", "reflected" })
            {
                var r = Run(Everything(output), Gauss(Lambda, 300e-15, 8e-8), 16384, 400e-12, N2);
                var rec = r.Records[0];
                double ein = r.Input.TotalEnergyJ(), ec = rec.Values["counterEnergyJ"], et = rec.Values["transmittedEnergyJ"], er = rec.Values["reflectedEnergyJ"];
                Assert.Greater(rec.BIntegralRad, 0.3, "Kerr acts");
                Assert.Greater(er, 0.1 * ein, "the grating reflects");
                Assert.Close(ein + ec, et + er, 1e-9, 0, "energy");
                Assert.Close(output == "transmitted" ? et : er, r.Output.TotalEnergyJ(), 1e-12, 0, "the selected port continues");
                Assert.Close(rec.EnergyInJ - rec.EnergyOutJ, rec.LossJ.Values.Sum(), 0, 1e-12 * ein, "ledger");
                var spectrum = rec.Arrays.Single(x => x.Name.EndsWith(output == "transmitted" ? "transmittedSpectrum" : "reflectedSpectrum"));
                Assert.True(spectrum != null, "port spectrum recorded");
            }
        }

        private static string Refusal(JsonObject element, JsonObject pulse = null, JsonObject physics = null, JsonObject material = null)
        {
            var sys = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("flat", material ?? FlatMaterial(N2, N)));
            sys.Set("elements", A(element));
            var extra = O("grid", O("n", 1024, "windowS", 4e-12, "auto", false));
            if (physics != null) extra.Set("physics", physics);
            try { Go(SystemDescription.FromJson(sys), Spec(pulse ?? Gauss(Lambda, 100e-15, 1e-9), extra)); }
            catch (Exception ex) { return ex.Message; }
            return "";
        }

        [Test]
        public void Errors_UnsupportedPhysicsIsRefusedByName()
        {
            void Has(string message, string part) => Assert.True(message.Contains(part), "expected \"" + part + "\" in: " + message);
            JsonObject El(params object[] kv) { var e = Element(1e-4, kv); if (!e.Has("beam")) e.Set("beam", Kerr()); return e; }
            Has(Refusal(Element(1e-4, "material", "FusedSilica", "beam", Kerr())), "Raman");
            Has(Refusal(El("ionization", O("model", "mpi", "bandGapEv", 9.0))), "lasma");
            Has(Refusal(El("timeResponse", O("kind", "chi2", "deffPmPerV", 2.0))), "chi(2)");
            Has(Refusal(El("transverse", O("model", "radial"))), "1-D");
            Has(Refusal(El(), null, O("fieldMode", "carrier")), "envelope model");
            var y = Gauss(Lambda, 100e-15, 1e-9); y.Set("polarization", "y");
            Has(Refusal(El(), y), "scalar only");
            Has(Refusal(El("n4M4PerW2", -1e-36)), "n2");
            Has(Refusal(El("frontReflectance", 1.0)), "between 0 and 1");
            Has(Refusal(El("grating", O("indexModulation", 1e-4))), "periodM");
            Has(Refusal(El("counterPulse", O("durationFwhmS", 1e-13, "energyJ", 1e-9, "centerWavelengthM", 800e-9))), "one carrier");
        }

        [Test]
        public void DispersiveMaterial_ShortPulse_WarnsThatDispersionIsNeglected()
        {
            JsonObject El(double length) => O("id", "x", "type", "bidirectional", "material", "FusedSilica", "lengthM", length, "raman", false);
            var shortPulse = Run(El(1e-3), Gauss(Lambda, 10e-15, 1e-9), 1024, 2e-12);
            Assert.True(shortPulse.Warnings.Any(w => w.Contains("neglects group-velocity dispersion")), "warned: " + string.Join(" | ", shortPulse.Warnings));
            var longPulse = Run(El(1e-3), Gauss(Lambda, 1e-12, 1e-9), 4096, 60e-12);
            Assert.False(longPulse.Warnings.Any(w => w.Contains("neglects group-velocity dispersion")), "no warning where dispersion does not matter");
        }
    }
}
