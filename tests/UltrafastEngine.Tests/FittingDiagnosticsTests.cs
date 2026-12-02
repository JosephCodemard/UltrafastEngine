using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Fit diagnostics (docs/plugins/fitting.md#fit-diagnostics): profile-likelihood intervals against the analytic interval of a
    /// linear least-squares problem, the bound flag, and per-condition spectral metrics in fit.json.</summary>
    [TestArea("Fitting plugin: diagnostics")]
    public class FittingDiagnosticsTests
    {
        private const double Lam = 1030e-9;
        private static readonly JsonObject Grid = O("auto", false, "n", 4096, "windowS", 20e-12);

        /// <summary>y = a + b t with fixed pseudo-noise; residual (a + b t - y) / sigma. Returns the problem, the least-squares solution and the covariance.</summary>
        private static (FitProblem P, double[] X, double[,] C) Line(double sigma, double aMin = double.NegativeInfinity)
        {
            int m = 25; var t = new double[m]; var y = new double[m]; var rnd = new Random(7);
            for (int i = 0; i < m; i++) { t[i] = i / (m - 1.0); y[i] = 2 + 3 * t[i] + 0.05 * (rnd.NextDouble() - 0.5); }
            // normal equations
            double s0 = m, s1 = t.Sum(), s2 = t.Sum(v => v * v), r0 = y.Sum(), r1 = t.Zip(y, (a, b) => a * b).Sum();
            double det = s0 * s2 - s1 * s1;
            var x = new[] { (s2 * r0 - s1 * r1) / det, (s0 * r1 - s1 * r0) / det };
            var C = new[,] { { sigma * sigma * s2 / det, -sigma * sigma * s1 / det }, { -sigma * sigma * s1 / det, sigma * sigma * s0 / det } };
            var p = new FitProblem
            {
                N = 2, X0 = x, Names = new[] { "a", "b" }, Min = new[] { aMin, double.NegativeInfinity }, Max = new[] { double.PositiveInfinity, double.PositiveInfinity },
                Scale = new[] { 1.0, 1.0 }, Step = new[] { 1e-3, 1e-3 },
                Residuals = q => Enumerable.Range(0, m).Select(i => (q[0] + q[1] * t[i] - y[i]) / sigma).ToArray()
            };
            return (p, x, C);
        }

        [Test(Category = "fitting", Reference = "linear least squares: the profile interval at delta chi^2 = 1 (3.84) is x +- sqrt(delta) sigma_x, sigma_x^2 = C_xx from (J^T J)^-1", Tolerance = "1e-3 relative on the half-width")]
        public void Profile_LinearProblem_EqualsTheAnalyticInterval()
        {
            var (p, x, C) = Line(0.02);
            double cost0 = p.Cost(x);
            for (int a = 0; a < 2; a++)
            {
                double sd = Math.Sqrt(C[a, a]);
                var r = ProfileLikelihood.Run(p, x, a, cost0, new[] { 1.0, 3.841458820694124 }, sd);
                for (int k = 0; k < 2; k++)
                {
                    double half = Math.Sqrt(r.Deltas[k]) * sd;
                    Assert.Close(half, x[a] - r.Lo[k], 1e-3, 0, "lower half-width of parameter " + a + " level " + k);
                    Assert.Close(half, r.Hi[k] - x[a], 1e-3, 0, "upper half-width of parameter " + a + " level " + k);
                    Assert.True(!r.LoAtBound[k] && !r.HiAtBound[k], "no bound is involved");
                }
            }
        }

        [Test(Category = "fitting", Reference = "a bound inside the interval cuts it: the side stops at the bound and is flagged", Tolerance = "exact")]
        public void Profile_BoundInsideTheInterval_StopsAtTheBound()
        {
            var (p0, x, C) = Line(0.02);
            double sd = Math.Sqrt(C[0, 0]);
            var (p, _, _) = Line(0.02, x[0] - 0.4 * sd);   // the lower bound is closer than 1 sigma
            double cost0 = p.Cost(x);
            var r = ProfileLikelihood.Run(p, x, 0, cost0, new[] { 1.0 }, sd);
            Assert.True(r.LoAtBound[0], "lower side flagged");
            Assert.Close(x[0] - 0.4 * sd, r.Lo[0], 1e-12, 0, "lower side at the bound");
            Assert.Close(sd, r.Hi[0] - x[0], 1e-3, 0, "the free side is unchanged");
        }

        [Test(Category = "fitting", Reference = "profile of a non-quadratic cost: chi^2 = (exp(u) - 1)^2 / s^2 has the exact 1-sigma ends ln(1 +- s)", Tolerance = "1e-3 absolute in u")]
        public void Profile_NonLinearCost_FindsTheExactCrossings()
        {
            double s = 0.2;
            var p = new FitProblem
            {
                N = 1, X0 = new[] { 0.0 }, Names = new[] { "u" }, Min = new[] { double.NegativeInfinity }, Max = new[] { double.PositiveInfinity }, Scale = new[] { 1.0 }, Step = new[] { 1e-4 },
                Residuals = q => new[] { (Math.Exp(q[0]) - 1) / s }
            };
            var r = ProfileLikelihood.Run(p, new[] { 0.0 }, 0, 0, new[] { 1.0 }, s);
            Assert.Close(Math.Log(1 - s), r.Lo[0], 0, 1e-3, "lower end");
            Assert.Close(Math.Log(1 + s), r.Hi[0], 0, 1e-3, "upper end");
        }

        // ------------------------------------------------------------------ engine runs

        private static string TempDir() { var d = Path.Combine(Path.GetTempPath(), "uf-diag-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(d); return d; }
        private static JsonObject Filter(JsonValue fwhm, JsonValue centre) { var o = O("id", "filter", "type", "transform"); o.Set("operators", A(O("kind", "spectralAmplitude", "shape", "gaussian", "fwhmNm", fwhm, "centerWavelengthNm", centre))); return o; }
        private static JsonObject Spec1() => O("kind", "spectrometer", "name", "spec", "resolutionM", 0.2e-9);

        private static void WriteSpectrum(string dir, RunResult r, string file, double noise, int seed)
        {
            var ins = r.Instruments.First(i => i.Name == "spec");
            var x = ins.Arrays.First(a => a.Name.EndsWith("_wavelength_m")).Data; var y = ins.Arrays.First(a => a.Name.EndsWith("_spectrum")).Data;
            double max = y.Max(); var rnd = new Random(seed);
            using (var w = new StreamWriter(Path.Combine(dir, file)))
            {
                w.WriteLine("wavelength_nm,intensity");
                for (int i = 0; i < x.Length; i += 4)
                {
                    double g = Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
                    w.WriteLine((x[i] * 1e9).ToString("R", CultureInfo.InvariantCulture) + "," + (y[i] + noise * max * g).ToString("R", CultureInfo.InvariantCulture));
                }
            }
        }

        private static FitReport Fit(string dir, JsonObject truthFilter, JsonObject fitFilter, JsonObject fit)
        {
            var pulse = Gauss(Lam, 100e-15, 1e-6);
            WriteSpectrum(dir, Go(Sys(truthFilter), Spec(pulse, O("grid", Grid, "instruments", A(Spec1())))), "a.csv", 0.01, 1);
            var m = Spec1(); m.Set("measured", O("file", "a.csv", "sigma", 0.01));
            var run = RunSpec.FromJson(O("format", "ultrafast-run", "pulse", pulse, "grid", Grid, "fit", fit, "instruments", A(m)), dir);
            return Go(Sys(fitFilter), run).Fit();
        }

        [Test(Category = "fitting", Reference = "a well-determined near-linear fit: the profile 68 % interval matches the covariance sigma", Tolerance = "15 % of sigma")]
        public void Fit_Profile_AgreesWithTheCovarianceWhereTheProblemIsNearlyLinear()
        {
            var f = Fit(TempDir(), Filter(8.0, 1034.0), Filter(O("value", 10.0, "fit", true, "min", 2.0, "max", 30.0), O("value", 1031.0, "fit", true, "min", 1020.0, "max", 1040.0)), O("freezeGrid", false, "profile", true));
            foreach (var p in f.Parameters)
            {
                Assert.True(p.Profile != null, p.Name + " has a profile");
                double half = 0.5 * (p.Profile.Hi[0] - p.Profile.Lo[0]);
                Assert.Close(p.Sigma, half, 0.15, 0, "profile half-width of " + p.Name);
                Assert.True(p.Profile.Lo[0] < p.Value && p.Value < p.Profile.Hi[0] && p.Profile.Lo[1] < p.Profile.Lo[0], "intervals nest around the optimum for " + p.Name);
            }
            var j = f.ToJson();
            Assert.True(j.GetArray("parameters")[0].AsObject().GetObject("profile").Has("interval68"), "profile is in fit.json");
            Assert.True(j.GetObject("diagnostics").GetBool("covarianceIntervalsValid", false), "no bound: the covariance intervals are valid");
        }

        [Test(Category = "fitting", Reference = "synthetic: the true FWHM (8 nm) lies above the allowed maximum (6 nm)", Tolerance = "exact flag")]
        public void Fit_OptimumOnABound_IsFlagged()
        {
            var f = Fit(TempDir(), Filter(8.0, 1034.0), Filter(O("value", 5.0, "fit", true, "min", 2.0, "max", 6.0), 1034.0), O("freezeGrid", false, "profile", true));
            var p = f.Parameters.First(q => q.Name.EndsWith("fwhmNm"));
            Assert.True(p.HitBound, "atBound"); Assert.Equal("max", p.BoundSide, "bound side");
            Assert.True(f.Warnings.Any(w => w.Contains("max bound") && w.Contains("covariance sigma is not valid")), "warning names the bound and the covariance");
            var d = f.ToJson().GetObject("diagnostics");
            Assert.True(d.GetBool("optimumOnBound", false) && !d.GetBool("covarianceIntervalsValid", true), "diagnostics flag");
            Assert.True(p.Profile.HiAtBound[0], "the profile interval is cut by the bound");
            Assert.Close(6.0, p.Profile.Hi[0], 1e-9, 0, "upper end at the bound");
        }

        [Test(Category = "fitting", Reference = "a Gaussian spectrum: centroid = centre, complementary bands add to 1", Tolerance = "2e-3 relative")]
        public void Fit_SpectralMetrics_PerConditionAndBands()
        {
            var bands = A(O("name", "low", "toNm", 1033.0), O("name", "high", "fromNm", 1033.0), O("name", "above1040", "fromNm", 1040.0));
            var f = Fit(TempDir(), Filter(8.0, 1034.0), Filter(O("value", 10.0, "fit", true, "min", 2.0, "max", 30.0), 1034.0), O("freezeGrid", false, "spectralBands", bands));
            var sim = f.Spectral.GetObject("spec").GetObject("simulated"); var meas = f.Spectral.GetObject("spec").GetObject("measured");
            foreach (var s in new[] { sim, meas })
            {
                Assert.Close(1034.0, s.GetDouble("centroidNm", 0), 2e-3, 0, "centroid (the pulse spectrum tilts the filter line by under 1 nm)");
                Assert.Close(1.0, s.GetObject("energyFraction").GetDouble("low", 0) + s.GetObject("energyFraction").GetDouble("high", 0), 1e-9, 0, "two complementary bands hold all the energy");
                Assert.Close(0.5, s.GetObject("energyFraction").GetDouble("low", 0), 0.15, 0, "a symmetric line centred near 1033 nm");
                Assert.Less(s.GetObject("energyFraction").GetDouble("above1040", 1), 0.03, "little above 1040 nm");
            }
            Assert.Close(meas.GetDouble("centroidNm", 0), sim.GetDouble("centroidNm", 0), 1e-3, 0, "the fit reproduces the measured centroid (the rms width of the noisy data is inflated by its wings)");
            Assert.True(sim.GetDouble("rmsWidthNm", 0) > 2 && sim.GetDouble("rmsWidthNm", 0) < 5, "rms width of an 8 nm (amplitude FWHM) line is a few nm");
        }
    }
}
