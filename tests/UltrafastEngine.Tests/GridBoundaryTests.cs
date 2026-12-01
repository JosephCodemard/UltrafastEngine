using System;
using System.Linq;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The radial-grid energy check: the per-element boundary-energy flag (transverse.boundaryEnergyThreshold),
    /// the adaptive widening (transverse.adaptiveGrid) and the worst element in the summary.</summary>
    [TestArea("Transverse grid boundary check and adaptive widening")]
    public class GridBoundaryTests
    {
        private const double Lam = 1030e-9, N0 = 1.45, N2 = 3e-20, Tau = 100e-15;

        /// <summary>A Gaussian beam of radius w = 1 mm at P = pOverPcr x P_cr in a Kerr plate, on a radial grid of the given radius.</summary>
        private static RunResult Plate(double gridRadiusM, double pOverPcr, JsonObject extra = null, double lengthM = 0.5)
        {
            double pcr = 3.77 * Lam * Lam / (8 * Math.PI * N0 * N2), peak = pOverPcr * pcr, energy = peak * Tau * 1.0645;   // Gaussian pulse: E = 1.0645 P_peak tau_FWHM
            var tv = O("model", "radial", "points", 128, "radiusM", gridRadiusM, "spectralSamples", 1, "initialProfile", O("kind", "gaussian", "radiusM", 1e-3));
            if (extra != null) foreach (var k in extra.Keys.ToList()) tv.Set(k, extra[k]);
            var mats = O("kerr", O("index", O("kind", "constant", "value", N0), "n2", N2));
            var el = O("id", "k", "type", "bulk", "material", "kerr", "lengthM", lengthM, "beam", O("kind", "gaussian", "w0M", 1e-3), "transverse", tv);
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "gb", "materials", mats, "elements", new JsonArray(new JsonValue[] { el })));
            var run = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", Tau, "energyJ", energy),
                "physics", O("raman", false, "selfSteepening", false));
            return Simulation.Run(sys, Specs.RunSpec.FromJson(run));
        }

        private static double Fluence(RunResult r) => r.Records[0].Values["onAxisFluenceOutJPerM2"] / r.Input.TotalEnergyJ();
        private static double Edge(RunResult r) => r.Records[0].Values["boundaryEnergyFraction"];
        private static double LostFraction(RunResult r) => 1 - r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ();

        [Test(Reference = "Gaussian beam: energy beyond 0.85 R = exp(-2 (0.85 R / w)^2) = 0.7 % at R = 1.8 w; P = 3 P_cr", Tolerance = "flag at 1e-3; energy to 1e-3")]
        public void SelfFocusingPlate_TooNarrowGrid_TripsTheFlag_AndTheAdaptiveRunConservesEnergy()
        {
            var narrow = Plate(1.8e-3, 3, O("absorbingBoundary", true));
            Assert.Close(3, narrow.Records[0].Values["peakPowerOverCritical"], 0.02, 0, "P / P_cr");
            var linear = Plate(7.2e-3, 0.001, O("points", 256));
            Assert.Greater(Fluence(Plate(7.2e-3, 3, O("points", 256))) / Fluence(linear), 1.05, "the Kerr lens is acting: the on-axis fluence rises (per unit energy)");
            Assert.Greater(Edge(narrow), 1e-3, "edge energy");
            Assert.True(narrow.Validity.Any(v => v.Code == "gridBoundary" && v.ElementId == "k" && v.Value > v.Threshold), "validity flag");
            Assert.True(narrow.Warnings.Any(w => w.Contains("edge of the transverse grid")), "warning");
            Assert.Greater(LostFraction(narrow), 1e-3, "the absorber took more than 0.1 % of the energy");
            Assert.Close(Edge(narrow), LostFraction(narrow), 0.05, 0, "the flag value is the energy taken at the edge");

            var adaptive = Plate(1.8e-3, 3, O("absorbingBoundary", true, "adaptiveGrid", true));
            Assert.Equal(1, adaptive.Records[0].Values["gridWidenings"], "widened once");
            Assert.Less(LostFraction(adaptive), 1e-3, "energy conserved to 1e-3");
            Assert.False(adaptive.Validity.Any(v => v.Code == "gridBoundary"), "no flag after widening");
            Assert.True(adaptive.Records[0].Notes.Any(n => n.StartsWith("adaptive grid")), "note");
            Assert.Close(2 * 1.8e-3, adaptive.Records[0].Values["gridExtentM"], 1e-9, 0, "twice the extent");
            // the wide grid gives the same on-axis fluence as a grid wide enough from the start
            var wide = Plate(7.2e-3, 3, O("points", 256, "absorbingBoundary", true));
            Assert.Close(wide.Records[0].Values["onAxisFluenceOutJPerM2"], adaptive.Records[0].Values["onAxisFluenceOutJPerM2"], 0.01, 0, "on-axis fluence");
            var json = narrow.SummaryJson();
            Assert.Equal("k", json["gridBoundary"].AsObject().GetString("worstElement", ""), "worst element in the summary");
        }

        [Test(Reference = "a grid that holds the beam does not trip the flag or widen", Tolerance = "exact")]
        public void WideGrid_RaisesNoFlag_AndIsNotWidened()
        {
            var r = Plate(6e-3, 3, O("adaptiveGrid", true));
            Assert.Less(Edge(r), 1e-9, "edge energy");
            Assert.Equal(0, r.Records[0].Values["gridWidenings"], "not widened");
            Assert.False(r.Validity.Any(v => v.Code == "gridBoundary"), "no flag");
        }

        [Test(Reference = "threshold option", Tolerance = "exact")]
        public void BoundaryThreshold_IsAnOption_AndWideningStopsAtMaxWidenings()
        {
            Assert.False(Plate(1.8e-3, 3, O("boundaryEnergyThreshold", 0.05)).Validity.Any(v => v.Code == "gridBoundary"), "0.7 % is under a 5 % limit");
            var r = Plate(1.8e-3, 3, O("adaptiveGrid", O("maxWidenings", 2, "factor", 1.05)));
            Assert.Equal(2, r.Records[0].Values["gridWidenings"], "stops at maxWidenings");
            Assert.True(r.Validity.Any(v => v.Code == "gridBoundary"), "still flagged: 1.05^2 is not wide enough");
        }
    }
}
