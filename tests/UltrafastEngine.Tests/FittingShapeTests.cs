using System;
using System.Linq;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Shape metrics as cost terms and constraints of a fit (docs/plugins/fitting.md#shape-metrics-terms-and-constraints).
    /// The known constrained problem: a transform-limited Gaussian pulse of intensity FWHM T is chirped by a GDD g (fitted); its FWHM is
    /// T sqrt(1 + (4 ln2 g / T^2)^2). The cost asks for a pulse of 50 fs (below what is reachable, so the unconstrained optimum is g = 0, 100 fs);
    /// the constraint FWHM &gt;= 150 fs is active and puts the optimum at |g| = T^2 sqrt(1.25) / (4 ln2) and the multiplier at
    /// 2 (150 - 50) / 10^2 x scale = 20 chi^2 per scale (10 fs).</summary>
    [TestArea("Fitting plugin: shape metrics")]
    public class FittingShapeTests
    {
        private const double Lam = 800e-9, T = 100e-15, E0 = 1e-6;
        private static readonly JsonObject Grid = O("auto", false, "n", 16384, "windowS", 8e-12);
        private static readonly double GStar = T * T * Math.Sqrt(1.25) / (4 * Math.Log(2)) * 1e30;   // fs^2

        private static FitReport Fit(JsonObject fit, double gdd0 = 1500)
        {
            var op = O("kind", "spectralPhase", "gddFs2", O("value", gdd0, "fit", true, "min", -9000.0, "max", 9000.0, "scale", 1000.0));
            var sys = Sys(O("id", "t", "type", "transform", "operators", A(op)));
            var run = RunSpec.FromJson(O("format", "ultrafast-run", "pulse", Gauss(Lam, T, E0), "grid", Grid, "fit", fit.Set("freezeGrid", false)), null);
            return Go(sys, run).Fit();
        }

        private static JsonObject Term() => O("metric", "fwhmS", "target", 50e-15, "sigma", 10e-15);
        private static JsonObject Limit() => O("metric", "fwhmS", "relation", "atLeast", "value", 150e-15, "scale", 10e-15, "name", "pulse not shorter than 150 fs");

        [Test(Category = "fitting", Reference = "Gaussian pulse: FWHM(g) = T sqrt(1 + (4 ln2 g / T^2)^2); unconstrained optimum g = 0", Tolerance = "1e-2 fs^2 relative 1e-3")]
        public void ShapeTerm_WithoutConstraint_FindsTheTransformLimit()
        {
            var f = Fit(O("terms", A(Term())), 1500);
            Assert.True(Math.Abs(f.Parameters.Single().Value) < 5, "GDD at the transform limit, got " + f.Parameters.Single().Value);
            Assert.Close(100e-15, f.Shape.GetArray("terms")[0].AsObject().GetDouble("value", 0), 2e-3, 0, "fwhm");
        }

        [Test(Category = "fitting", Reference = "analytic optimum of the constrained chirp problem: |g| = T^2 sqrt(1.25) / (4 ln2); multiplier 20", Tolerance = "5e-3 relative")]
        public void Constraint_AugmentedLagrangian_SolvesTheKnownProblem()
        {
            var f = Fit(O("terms", A(Term()), "constraints", A(Limit()), "constraintMethod", "augmentedLagrangian"));
            var c = f.Shape.GetArray("constraints")[0].AsObject();
            Assert.Close(GStar, f.Parameters.Single().Value, 5e-3, 0, "GDD at the constraint");
            Assert.Close(150e-15, c.GetDouble("value", 0), 2e-3, 0, "constrained fwhm");
            Assert.Close(20, c.GetDouble("multiplier", 0), 2e-2, 0, "multiplier");
            Assert.True(f.Shape.GetBool("satisfied", false), "constraint satisfied");
        }

        [Test(Category = "fitting", Reference = "penalty and augmented Lagrangian reach the same optimum of the same constrained problem", Tolerance = "5e-3 relative")]
        public void Constraint_PenaltyAndAugmentedLagrangian_Agree()
        {
            var al = Fit(O("terms", A(Term()), "constraints", A(Limit()), "constraintMethod", "augmentedLagrangian"));
            var pen = Fit(O("terms", A(Term()), "constraints", A(Limit()), "constraintMethod", "penalty"));
            Assert.Close(al.Parameters.Single().Value, pen.Parameters.Single().Value, 5e-3, 0, "GDD, penalty vs augmented Lagrangian");
            Assert.Close(GStar, pen.Parameters.Single().Value, 5e-3, 0, "GDD, penalty vs analytic");
            Assert.True(pen.Shape.GetBool("satisfied", false), "penalty constraint satisfied");
            Assert.Close(150e-15, pen.Shape.GetArray("constraints")[0].AsObject().GetDouble("value", 0), 2e-3, 0, "penalty: constrained fwhm");
            Assert.Close(al.Shape.GetArray("constraints")[0].AsObject().GetDouble("value", 0), pen.Shape.GetArray("constraints")[0].AsObject().GetDouble("value", 0), 2e-3, 0, "fwhm, penalty vs augmented Lagrangian");
        }

        [Test(Category = "fitting", Reference = "the same constraint from the other side: starting at negative GDD the optimum is -g*", Tolerance = "5e-3 relative")]
        public void Constraint_AtMostAndEquality_HoldTheLimit()
        {
            var eq = O("metric", "fwhmS", "relation", "equals", "value", 150e-15, "scale", 10e-15);
            var f = Fit(O("terms", A(Term()), "constraints", A(eq)), -1500);
            Assert.Close(-GStar, f.Parameters.Single().Value, 5e-3, 0, "GDD, equality from negative start");
            var most = O("metric", "fwhmS", "relation", "atMost", "value", 150e-15, "scale", 10e-15);
            var g = Fit(O("terms", A(O("metric", "fwhmS", "target", 300e-15, "sigma", 10e-15)), "constraints", A(most)), 1500);
            Assert.Close(GStar, g.Parameters.Single().Value, 5e-3, 0, "GDD, upper limit pushes back from a long-pulse target");
        }

        [Test(Category = "fitting", Reference = "constraint that already holds: no multiplier, the unconstrained optimum is kept", Tolerance = "1e-2 fs^2")]
        public void Constraint_Inactive_LeavesTheOptimum()
        {
            var easy = O("metric", "fwhmS", "relation", "atLeast", "value", 60e-15, "scale", 10e-15);
            var f = Fit(O("terms", A(Term()), "constraints", A(easy)), 1500);
            Assert.True(Math.Abs(f.Parameters.Single().Value) < 5, "GDD at the transform limit");
            Assert.Close(0, f.Shape.GetArray("constraints")[0].AsObject().GetDouble("multiplier", 1), 0, 1e-9, "no multiplier");
        }

        [Test(Category = "fitting", Reference = "Gaussian intensity: main lobe above level L holds erf(sqrt(ln(1/L))) of the energy; FWHM T", Tolerance = "1e-3 relative")]
        public void LobeMetrics_Gaussian_MatchesTheAnalyticFractions()
        {
            int n = 4001; double dt = 1e-15, fwhm = 100e-15, s = fwhm / (2 * Math.Sqrt(2 * Math.Log(2)));
            var I = Enumerable.Range(0, n).Select(i => Math.Exp(-0.5 * Math.Pow((i - n / 2) * dt / s, 2))).ToArray();
            // intensity of a Gaussian field: exp(-t^2 / 2 s^2) is the intensity here with sigma s
            var l = LobeMetrics.Of(I, dt, 0.1);
            Assert.Close(fwhm, l.FwhmS, 1e-3, 0, "fwhm");
            Assert.Close(Erf(Math.Sqrt(Math.Log(10))), l.MainLobeFraction, 1e-3, 0, "main lobe fraction");
            Assert.True(l.SatelliteCount == 0, "no satellites");
        }

        [Test(Category = "fitting", Reference = "two Gaussians 2 ps apart, the second at 30 % and a third at 5 %: satellites above the 10 % level are counted", Tolerance = "exact count")]
        public void LobeMetrics_CountsSatellitesAboveTheLevel()
        {
            int n = 8000; double dt = 1e-15, s = 40e-15;
            double G(double t, double c, double a) => a * Math.Exp(-0.5 * Math.Pow((t - c) / s, 2));
            var I = Enumerable.Range(0, n).Select(i => { double t = (i - n / 2) * dt; return G(t, 0, 1) + G(t, 2e-12, 0.3) + G(t, -1.5e-12, 0.05); }).ToArray();
            var l = LobeMetrics.Of(I, dt, 0.1);
            Assert.True(l.SatelliteCount == 1, "one satellite above 10 %, got " + l.SatelliteCount);
            var l2 = LobeMetrics.Of(I, dt, 0.02);
            Assert.True(l2.SatelliteCount == 2, "two satellites above 2 %, got " + l2.SatelliteCount);
            Assert.True(Math.Abs(l.MainLobeFraction - 0.9687 / 1.35) < 2e-3, "main lobe holds erf(sqrt(ln 10)) / 1.35 of the energy: " + l.MainLobeFraction);
        }

        [Test(Category = "fitting", Reference = "Gaussian spectrum exp(-(x - c)^2 / 2 s^2): the 10 % edges are c +- s sqrt(2 ln 10); centroid c, rms width s, band fraction erf", Tolerance = "1e-3 relative")]
        public void SpectrumMetrics_Gaussian_MatchesTheAnalyticEdgesAndBands()
        {
            double c = 800e-9, s = 10e-9; int n = 4001;
            var x = Enumerable.Range(0, n).Select(i => c + (i - n / 2) * 0.02e-9).ToArray();
            var y = x.Select(v => Math.Exp(-0.5 * Math.Pow((v - c) / s, 2))).ToArray();
            var (lo, hi) = SpectrumMetrics.Edges(x, y, 0.1);
            double half = s * Math.Sqrt(2 * Math.Log(10));
            Assert.Close(c - half, lo, 1e-5, 0, "low edge"); Assert.Close(c + half, hi, 1e-5, 0, "high edge");
            var rev = SpectrumMetrics.Edges(x.Reverse().ToArray(), y.Reverse().ToArray(), 0.1);
            Assert.Close(lo, rev.Low, 1e-12, 0, "descending axis");
            var j = SpectralMetrics.Of(x, y, new[] { new SpectralBand { Name = "b", FromNm = 800, ToNm = double.PositiveInfinity } });
            Assert.Close(800, j.GetDouble("centroidNm", 0), 1e-6, 0, "centroid");
            Assert.Close(10, j.GetDouble("rmsWidthNm", 0), 1e-3, 0, "rms width");
            Assert.Close(0.5, j.GetObject("energyFraction").GetDouble("b", 0), 1e-3, 0, "upper half");
        }

        [Test(Category = "fitting", Reference = "a transform with a constant GDD of 3000 fs^2 on a transform-limited pulse: the output GDD is 3000 fs^2 at the carrier, at a wavelength and as a band mean", Tolerance = "1e-3 relative")]
        public void GddMetric_ReadsTheLinearSystemGdd()
        {
            var r = Go(Sys(O("id", "t", "type", "transform", "operators", A(O("kind", "spectralPhase", "gddFs2", 3000.0)))), Spec(Gauss(Lam, T, E0), O("grid", Grid)));
            foreach (var extra in new[] { O(), O("atNm", 800.0), O("fromNm", 790.0, "toNm", 810.0) })
                Assert.Close(3000, ShapeMetric.FromJson(extra.Set("metric", "gddFs2"), "test").Evaluate(r), 1e-3, 0, "GDD " + extra.ToJson(false));
            // a pre-chirped input: the output GDD adds the input's, the system GDD does not
            var pulse = Gauss(Lam, T, E0); pulse.Set("chirp", O("gddFs2", 1000.0));
            var c = Go(Sys(O("id", "t", "type", "transform", "operators", A(O("kind", "spectralPhase", "gddFs2", 3000.0)))), Spec(pulse, O("grid", Grid)));
            Assert.Close(4000, ShapeMetric.FromJson(O("metric", "gddFs2"), "test").Evaluate(c), 1e-3, 0, "output GDD");
            foreach (var extra in new[] { O(), O("atNm", 800.0), O("fromNm", 790.0, "toNm", 810.0) })
                Assert.Close(3000, ShapeMetric.FromJson(extra.Set("metric", "systemGddFs2"), "test").Evaluate(c), 1e-3, 0, "system GDD " + extra.ToJson(false));
        }

        [Test(Category = "fitting", Reference = "transform-limited Gaussian pulse: spectral rms width in frequency sigma_nu = 0.4413 / (2 sqrt(2 ln2) T) -> sigma_lambda = lambda^2 sigma_nu / c; centroid at the carrier", Tolerance = "1e-2 relative (width), 1e-3 (centroid)")]
        public void SpectrumMetrics_OfARun_MatchTheGaussianPulse()
        {
            var ins = O("kind", "spectrometer", "name", "spec", "resolutionM", 0.05e-9, "normalize", "none");
            var r = Go(Sys(O("id", "t", "type", "transform", "operators", A(O("kind", "spectralPhase", "gddFs2", 0.0)))), Spec(Gauss(Lam, T, E0), O("grid", Grid, "instruments", A(ins))));
            double sigNu = 0.4413 / T / 2.3548;   // FWHM_nu = 0.4413 / T, sigma = FWHM / 2.3548
            Assert.Close(Lam * 1e9, ShapeMetric.FromJson(O("metric", "centroidNm"), "t").Evaluate(r), 1e-3, 0, "centroid");
            Assert.Close(Lam * Lam * sigNu / 299792458.0 * 1e9, ShapeMetric.FromJson(O("metric", "rmsWidthNm"), "t").Evaluate(r), 1e-2, 0, "rms width");
            Assert.Close(0.5, ShapeMetric.FromJson(O("metric", "bandFraction", "fromNm", 800.0), "t").Evaluate(r), 1e-2, 0, "upper half");
        }

        [Test(Category = "fitting", Reference = "errors name the key and the fix", Tolerance = "message")]
        public void Constraint_BadInput_IsExplained()
        {
            Assert.True(Message(() => Fit(O("constraints", A(O("metric", "fwhmS", "relation", "below", "value", 1.0))))).Contains("relation"), "relation named");
            Assert.True(Message(() => Fit(O("terms", A(O("metric", "nonsense", "target", 1.0, "sigma", 1.0))))).Contains("unknown metric"), "metric named");
        }

        private static string Message(Action a) { try { a(); } catch (Exception e) { return e.Message; } return ""; }

        private static double Erf(double x)
        {
            // series / continued fraction: Abramowitz-Stegun 7.1.26 is too coarse for 1e-3; use the Taylor series (x < 3)
            double sum = x, term = x; for (int k = 1; k < 80; k++) { term *= -x * x / k; sum += term / (2 * k + 1); }
            return 2 / Math.Sqrt(Math.PI) * sum;
        }
    }
}
