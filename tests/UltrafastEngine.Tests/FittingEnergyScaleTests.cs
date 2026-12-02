using System;
using System.Globalization;
using System.IO;
using System.Linq;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The <c>pulse/energyScale</c> fit parameter and its prior (docs/plugins/fitting.md#pulse-energy-scale). The simulated
    /// reading is linear in the scale, so the fit is a one-parameter linear least-squares problem whose maximum-a-posteriori (MAP) value
    /// is known in closed form: s = (sum a y / sigma^2 + m / tau^2) / (sum a^2 / sigma^2 + 1 / tau^2).</summary>
    [TestArea("Fitting plugin: pulse energy scale")]
    public class FittingEnergyScaleTests
    {
        private const double Lam = 1030e-9, E0 = 1e-6, TrueScale = 0.8, SigmaRel = 0.01;
        private static readonly JsonObject Grid = O("auto", false, "n", 4096, "windowS", 20e-12);
        private static JsonObject Filter() => O("id", "filter", "type", "transform", "operators", A(O("kind", "spectralAmplitude", "shape", "gaussian", "fwhmNm", 8.0, "centerWavelengthNm", 1034.0)));
        private static JsonObject Spectrometer() => O("kind", "spectrometer", "name", "spec", "resolutionM", 0.2e-9, "normalize", "none");   // absolute reading (J/m): it scales with the pulse energy

        /// <summary>Unit-scale spectrometer reading a_i (sampled every 4th bin); writes the data CSV for the true scale and returns a and sigma.</summary>
        private static (double[] A, double Sigma, string Dir) Data()
        {
            var dir = Path.Combine(Path.GetTempPath(), "uf-escale-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(dir);
            var r = Go(Sys(Filter()), Spec(Gauss(Lam, 100e-15, E0), O("grid", Grid, "instruments", A(Spectrometer()))));
            var ins = r.Instruments.First(i => i.Name == "spec");
            var x = ins.Arrays.First(a => a.Name.EndsWith("_wavelength_m")).Data; var y = ins.Arrays.First(a => a.Name.EndsWith("_spectrum")).Data;
            var idx = Enumerable.Range(0, x.Length).Where(i => i % 4 == 0).ToArray();
            var a1 = idx.Select(i => y[i]).ToArray();
            using (var w = new StreamWriter(Path.Combine(dir, "d.csv")))
            {
                w.WriteLine("wavelength_nm,intensity");
                foreach (var i in idx) w.WriteLine((x[i] * 1e9).ToString("R", CultureInfo.InvariantCulture) + "," + (TrueScale * y[i]).ToString("R", CultureInfo.InvariantCulture));
            }
            return (a1, SigmaRel * TrueScale * a1.Max(), dir);
        }

        private static FitReport Fit(string dir, JsonObject energyScale)
        {
            var meas = Spectrometer(); meas.Set("measured", O("file", "d.csv", "sigma", SigmaRel, "normalize", "none", "matchResolution", false));
            var run = RunSpec.FromJson(O("format", "ultrafast-run", "pulse", Gauss(Lam, 100e-15, E0), "grid", Grid, "instruments", A(meas),
                "fit", O("freezeGrid", false, "parameters", A(energyScale))), dir);
            return Go(Sys(Filter()), run).Fit();
        }

        private static JsonObject Param(JsonValue prior = null)
        {
            var p = O("path", "pulse/energyScale", "initial", 1.0, "min", 0.1, "max", 3.0);
            if (prior != null) p.Set("prior", prior);
            return p;
        }

        private static double Map(double[] a, double sigma, double m, double tau) =>
            (a.Sum(v => v * TrueScale * v) / (sigma * sigma) + m / (tau * tau)) / (a.Sum(v => v * v) / (sigma * sigma) + 1 / (tau * tau));

        [Test(Category = "fitting", Reference = "synthetic: data generated at a known energy scale by the same forward model, no prior", Tolerance = "1e-4 relative")]
        public void EnergyScale_NoPrior_RecoversTheKnownScale()
        {
            var (a, sigma, dir) = Data();
            var f = Fit(dir, Param());
            var p = f.Parameters.Single();
            Assert.Close(TrueScale, p.Value, 1e-4, 0, "recovered scale");
            Assert.True(double.IsNaN(p.PriorSigma), "no prior was given");
        }

        [Test(Category = "fitting", Reference = "linear least squares with a Gaussian prior: s = (sum a y / sigma^2 + m / tau^2) / (sum a^2 / sigma^2 + 1 / tau^2)", Tolerance = "1e-4 relative")]
        public void EnergyScale_GaussianPrior_PullsToTheAnalyticMap()
        {
            var (a, sigma, dir) = Data();
            double tau = sigma / Math.Sqrt(a.Sum(v => v * v));    // prior as informative as the data
            foreach (double m in new[] { 1.0, 0.5 })
            {
                var f = Fit(dir, Param(O("mean", m, "sigma", tau, "location", "power meter upstream of the first mirror")));
                double expected = Map(a, sigma, m, tau);
                Assert.Close(expected, f.Parameters.Single().Value, 1e-4, 0, "MAP with prior mean " + m);
                Assert.True(Math.Abs(f.Parameters.Single().Value - TrueScale) > 0.05, "the prior moved the estimate off the data value");
                Assert.True(f.Notes.Any(n => n.Contains("power meter upstream")), "the report names where the prior was measured");
            }
        }

        [Test(Category = "fitting", Reference = "one-sided prior: an upper bound below the data value pulls like a Gaussian; one above it does nothing", Tolerance = "1e-4 relative")]
        public void EnergyScale_UpperBoundPrior_ActsOnlyAboveTheBound()
        {
            var (a, sigma, dir) = Data();
            double tau = sigma / Math.Sqrt(a.Sum(v => v * v));
            var below = Fit(dir, Param(O("mean", 0.6, "sigma", tau, "side", "upper"))).Parameters.Single();
            Assert.Close(Map(a, sigma, 0.6, tau), below.Value, 1e-4, 0, "bound below the data value");
            var above = Fit(dir, Param(O("mean", 1.0, "sigma", tau, "side", "upper"))).Parameters.Single();
            Assert.Close(TrueScale, above.Value, 1e-4, 0, "bound above the data value: the data decide");
        }

        [Test(Category = "fitting")]
        public void EnergyScale_ScalesEnergyOrPowerOfThePulse()
        {
            var run = O("pulse", O("shape", "gaussian", "energyJ", 2e-6, "averagePowerW", 4.0));
            FitValues.Set(new JsonObject(), run, "pulse/energyScale", 0.5);
            Assert.Close(1e-6, run.GetObject("pulse").GetDouble("energyJ", 0), 1e-12, 0, "energyJ");
            Assert.Close(2.0, run.GetObject("pulse").GetDouble("averagePowerW", 0), 1e-12, 0, "averagePowerW");
            Assert.Close(1.0, FitValues.Get(new JsonObject(), run, "pulse/energyScale"), 0, 0, "the scale of the file is 1");
        }
    }
}
