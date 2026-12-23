// Gates of the THz groundwork: the low-frequency record, the two-colour input, the Lorentz and split index kinds
// (docs/reference/thz.md). The dispersion, plasma and tilted-pulse-front gates are in their own classes.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear propagation")]
    public sealed class ThzInfrastructureTests
    {
        /// <summary>Optical rectification in a constant-index chi(2) plate (carrier-resolved), with optional extra run keys.</summary>
        internal static RunResult Rectify(double splitHz, double n2 = 0)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "or", "materials", O("m", FlatMaterial(n2, 2.0)));
            o.Set("elements", A(O("id", "x", "type", "bulk", "material", "m", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-10),
                "timeResponse", O("kind", "chi2", "deffPmPerV", 2.0))));
            var physics = O("fieldMode", "carrier", "raman", false, "selfSteepening", true);
            if (splitHz >= 0) physics.Set("thzSplitHz", splitHz);
            return Go(SystemDescription.FromJson(o), Spec(Gauss(1.03e-6, 1e-12, 2e-6), O("physics", physics, "grid", O("n", 4096, "windowS", 20e-12), "compute", O("backend", "cpu"))));
        }

        [Test(Reference = "Parseval: the energy of the recorded low-frequency spectrum is the energy booked as \"low frequencies (out of band)\"", Tolerance = "1e-12")]
        public void LowFrequencyRecord_EnergyEqualsTheBookedLoss()
        {
            var r = Rectify(-1);
            var rec = r.Records[0];
            double booked = rec.LossJ["low frequencies (out of band)"];
            var f = rec.Arrays.First(a => a.Name.EndsWith("lowFrequencyFrequencyHz", StringComparison.Ordinal)).Data;
            var s = rec.Arrays.First(a => a.Name.EndsWith("lowFrequencySpectrum", StringComparison.Ordinal)).Data;
            double e = 0;
            for (int k = 0; k < f.Length; k++) e += (k == 0 ? 1 : 2) * (s[2 * k] * s[2 * k] + s[2 * k + 1] * s[2 * k + 1]);
            e *= f[1] - f[0];
            Assert.Close(booked, e, 1e-12, 0, "record energy");
            Assert.Close(booked, rec.Values["lowFrequencyEnergyJ"], 1e-15, 0, "summary value");
            Assert.Greater(rec.Values["lowFrequencyPeakFieldVPerM"], 0.0, "peak field");
        }

        [Test(Reference = "e(t) = E1 cos(w0 t) + E2 cos(2 w0 t + phi) with Gaussian envelopes, E_i from the energy share of each colour", Tolerance = "1e-12 of the peak field")]
        public void SecondColour_FieldAtThePeakAndEnergySplit()
        {
            double lam = 800e-9, w0 = 2 * Math.PI * C / lam, tau = 40e-15, E = 1e-6, f = 0.1, phi = 0.7;
            var spec = PulseSpec.FromJson(O("centerWavelengthM", lam, "durationFwhmS", tau, "energyJ", E,
                "secondColour", O("energyFraction", f, "relativePhaseRad", phi)), null);
            var grid = Engine.GridPlanner.Create(4096, 1e-12, w0, false, out _);
            var p = spec.Build(grid);
            var a = SpectralTransform.FreqToTime(p.Ax);
            double s1 = tau / (2 * Math.Sqrt(2 * Math.Log(2))), s2 = tau / Math.Sqrt(2) / (2 * Math.Sqrt(2 * Math.Log(2)));
            double a1 = Math.Sqrt((1 - f) * E / (s1 * Math.Sqrt(2 * Math.PI))), a2 = Math.Sqrt(f * E / (s2 * Math.Sqrt(2 * Math.PI)));
            int mid = Enumerable.Range(0, grid.N).OrderBy(i => Math.Abs(grid.Time[i])).First();
            double peak = Math.Sqrt(2) * (a1 + a2);
            for (int i = mid - 4; i <= mid + 4; i++)
            {
                double t = grid.Time[i];
                double expected = Math.Sqrt(2) * (a1 * Math.Exp(-t * t / (4 * s1 * s1)) * Math.Cos(w0 * t) + a2 * Math.Exp(-t * t / (4 * s2 * s2)) * Math.Cos(2 * w0 * t + phi));
                double got = Math.Sqrt(2) * (a[i] * Complex.FromPolarCoordinates(1, -grid.OmegaCenter * t)).Real;
                Assert.Close(expected, got, 0, 1e-12 * peak, "field at sample " + i);
            }
            var sp = p.SpectralIntensity(); double high = 0, all = 0;
            for (int i = 0; i < grid.N; i++) { all += sp[i]; if (grid.OmegaAbsolute[i] > 1.5 * w0) high += sp[i]; }
            Assert.Close(f, high / all, 1e-12, 0, "energy share of the second colour");
            Assert.Close(E, p.TotalEnergyJ(), 1e-12, 0, "total energy");
        }

        [Test(Reference = "eps(w) = eps_inf + sum S w_j^2 / (w_j^2 - w^2 - i g w); static limit eps_inf + sum S", Tolerance = "1e-14 (1e-15 static)")]
        public void LorentzOscillators_ClosedFormAndStaticLimit()
        {
            var m = new LorentzOscillatorIndex(7.0, new[] { new LorentzOscillatorIndex.Oscillator(5e12, 2.5, 0.1e12), new LorentzOscillatorIndex.Oscillator(12e12, 0.4, 0.3e12) });
            foreach (double nu in new[] { 0.3e12, 1e12, 4.9e12, 8e12, 30e12 })
            {
                double w = 2 * Math.PI * nu;
                Complex e = 7.0;
                foreach (var (fr, s, g) in new[] { (5e12, 2.5, 0.1e12), (12e12, 0.4, 0.3e12) })
                {
                    double wj = 2 * Math.PI * fr;
                    e += s * wj * wj / new Complex(wj * wj - w * w, -2 * Math.PI * g * w);
                }
                var got = m.Permittivity(w);
                Assert.Close(0, (got - e).Magnitude / e.Magnitude, 0, 1e-14, "eps at " + nu);
                var n = new double[1]; m.Evaluate(new[] { w }, n);
                Assert.Close(Complex.Sqrt(e).Real, n[0], 1e-14, 0, "n");
                var alpha = new double[1]; ((IAttenuation)m).Evaluate(new[] { w }, alpha);
                Assert.Close(2 * w * Complex.Sqrt(e).Imaginary / C, alpha[0], 1e-14, 0, "alpha");
            }
            Assert.Close(7.0 + 2.5 + 0.4, m.Permittivity(0).Real, 1e-15, 0, "static limit");
        }

        [Test(Reference = "split index: the below model for |omega| / 2 pi under the crossover, the above model from it on; JSON kind \"split\"", Tolerance = "exact")]
        public void SplitIndex_EachModelOnItsSide()
        {
            var spec = ModelSpec.FromJson(O("kind", "split", "crossoverHz", 20e12, "below", O("kind", "constant", "value", 5.0), "above", 1.5), ModelSource.SystemData, "test");
            var ix = ModelRegistry.CreateDefault().Create<IRefractiveIndex>("index", spec);
            var w = new[] { 0.0, 2 * Math.PI * 1e12, 2 * Math.PI * 19.999e12, 2 * Math.PI * 20e12, 2 * Math.PI * 300e12 };
            var n = new double[w.Length];
            ix.Evaluate(w, n);
            for (int i = 0; i < 3; i++) Assert.Equal(5.0, n[i], "below");
            for (int i = 3; i < 5; i++) Assert.Equal(1.5, n[i], "above");
        }

        [Test(Reference = "no THz split: a split below the envelope band leaves a constant-index run bit for bit as it was; a zero split is the default", Tolerance = "bit identical")]
        public void ThzSplitOff_IsBitIdentical()
        {
            var plain = Rectify(-1, 3e-20);
            foreach (double hz in new[] { 0.0, 10e12 })
            {
                var r = Rectify(hz, 3e-20);
                Assert.True(plain.Output.Ax.SequenceEqual(r.Output.Ax), "output with thzSplitHz = " + hz);
            }
        }
    }
}
