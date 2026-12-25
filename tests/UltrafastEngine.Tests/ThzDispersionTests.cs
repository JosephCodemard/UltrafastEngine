// Gates of THz material dispersion (docs/reference/thz.md): the linear filter of a Lorentz medium, and optical
// rectification with a THz index that differs from the optical one (phase mismatch, and n0 / n(THz) on the drive).
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Results;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear propagation")]
    public sealed class ThzDispersionTests
    {
        private const double Eps0 = 8.8541878128e-12;

        [Test(Reference = "linear Lorentz-oscillator medium: output = input exp(i w n(w) L / c - w k(w) L / c), the frame (a constant and a delay) removed", Tolerance = "1e-10 of the spectrum's peak")]
        public void ThzPulse_ThroughALorentzMedium_IsTheLinearFilter()
        {
            double nu0 = 1e12, L = 0.5e-3, lam = C / nu0;
            var lorentz = O("kind", "lorentzOscillators", "epsInf", 7.0);
            lorentz.Set("oscillators", A(O("frequencyHz", 5e12, "strength", 2.5, "linewidthHz", 0.1e12)));
            var o = O("format", "ultrafast-system", "version", 2, "name", "thz", "materials", O("m", O("index", lorentz, "n2", 0.0)));
            // a chi(2) response of zero strength makes the element run on the real field
            o.Set("elements", A(O("id", "x", "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "constant", "areaM2", 1e-4),
                "timeResponse", O("kind", "chi2", "deffPmPerV", 0.0))));
            var r = Go(SystemDescription.FromJson(o), Spec(Gauss(lam, 0.6e-12, 1e-12), O("physics", O("fieldMode", "carrier", "raman", false),
                "grid", O("n", 4096, "windowS", 100e-12), "compute", O("backend", "cpu"))));
            Assert.True(r.Records[0].Steps.Representation.StartsWith("carrier-resolved", StringComparison.Ordinal), "the element ran on the real field");
            var g = r.Input.Grid; var w = g.OmegaAbsolute;
            double peak = r.Input.Ax.Max(z => z.Magnitude);
            var ix = new LorentzOscillatorIndex(7.0, new[] { new LorentzOscillatorIndex.Oscillator(5e12, 2.5, 0.1e12) });
            var used = Enumerable.Range(0, g.N).Where(i => w[i] > 0 && r.Input.Ax[i].Magnitude > 1e-6 * peak).ToArray();
            Assert.Greater(used.Length, 50, "bins compared");
            // measured over expected: left over are a constant phase and a delay (the co-moving frame), fitted and removed
            var q = used.Select(i =>
            {
                var n = Complex.Sqrt(ix.Permittivity(w[i]));
                return r.Output.Ax[i] / (r.Input.Ax[i] * Complex.Exp(Complex.ImaginaryOne * w[i] * n * L / C));
            }).ToArray();
            var phase = q.Select(z => z.Phase).ToArray();
            for (int k = 1; k < phase.Length; k++) phase[k] -= 2 * Math.PI * Math.Round((phase[k] - phase[k - 1]) / (2 * Math.PI));
            var x = used.Select(i => (w[i] - g.OmegaCenter) / g.OmegaCenter).ToArray();
            double xm = x.Average(), ym = phase.Average();
            double slope = x.Select((v, k) => (v - xm) * (phase[k] - ym)).Sum() / x.Sum(v => (v - xm) * (v - xm));
            double worst = 0;
            for (int k = 0; k < used.Length; k++)
            {
                var back = Complex.FromPolarCoordinates(1, -(ym + slope * (x[k] - xm)));
                worst = Math.Max(worst, (q[k] * back - 1).Magnitude * r.Input.Ax[used[k]].Magnitude / peak);
            }
            Assert.Less(worst, 1e-10, "linear filter");
            Assert.Greater(Math.Abs(slope) + Math.Abs(ym), 0.0, "frame");
        }

        [Test(Reference = "optical rectification with a phase mismatch and dispersion: e_low(W) = e_pm(W) sqrt(n0 / n_T) (exp(i dk L) - 1) / (i dk L), dk = W (n_T - n_o) / c, e_pm = -(kappa L / c) dP/dt; the record is power in the medium: the source i W P / (2 eps0 c n_T) gives the field, |S|^2 = n_T c eps0 A |E|^2 the power", Tolerance = "1e-3 of the peak of the spectrum (the second-order error of the phase-matched gate at this length)")]
        public void OpticalRectification_WithThzDispersion_FollowsTheMismatchFactor()
        {
            double T = 1e-12, E = 2e-6, area = 1e-10, L = 1e-3, d = 2.0, no = 2.0, nT = 2.2, lam = 1.03e-6;
            var index = O("kind", "split", "crossoverHz", 50e12, "below", nT, "above", no);
            var o = O("format", "ultrafast-system", "version", 2, "name", "or", "materials", O("m", O("index", index, "n2", 0.0)));
            o.Set("elements", A(O("id", "x", "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "constant", "areaM2", area),
                "timeResponse", O("kind", "chi2", "deffPmPerV", d))));
            var r = Go(SystemDescription.FromJson(o), Spec(Gauss(lam, T, E), O("physics", O("fieldMode", "carrier", "raman", false, "selfSteepening", true),
                "grid", O("n", 4096, "windowS", 20e-12), "compute", O("backend", "cpu"))));
            var rec = r.Records[0];
            var f = rec.Arrays.First(a => a.Name.EndsWith("lowFrequencyFrequencyHz", StringComparison.Ordinal)).Data;
            var s = rec.Arrays.First(a => a.Name.EndsWith("lowFrequencySpectrum", StringComparison.Ordinal)).Data;
            // P(W) = integral P(t) exp(+i W t) dt of the Gaussian input power
            double energy = r.Input.TotalEnergyJ(), sigma = T / (2 * Math.Sqrt(2 * Math.Log(2)));
            double kappa = d * 1e-12 / no / Math.Sqrt(no * C * Eps0 * area);
            var expected = new Complex[f.Length]; double peak = 0;
            for (int k = 0; k < f.Length; k++)
            {
                double w = 2 * Math.PI * f[k], dk = w * (nT - no) / C;
                Complex pm = Complex.ImaginaryOne * w * kappa * L / C * energy * Math.Exp(-0.5 * w * w * sigma * sigma);
                Complex mismatch = k == 0 ? 1 : (Complex.Exp(Complex.ImaginaryOne * dk * L) - 1) / (Complex.ImaginaryOne * dk * L);
                // E_T = i W P_NL / (2 eps0 c n_T) per length with P_NL = 2 d I / (n0 c); S = E_T sqrt(n_T c eps0 A) = pm sqrt(n0 / n_T)
                expected[k] = pm * Math.Sqrt(no / nT) * mismatch;
                peak = Math.Max(peak, expected[k].Magnitude);
            }
            double worst = 0;
            for (int k = 1; k < f.Length && f[k] < 3e12; k++) worst = Math.Max(worst, (new Complex(s[2 * k], s[2 * k + 1]) - expected[k]).Magnitude / peak);
            Assert.Less(worst, 1e-3, "rectified spectrum");
        }
    }
}
