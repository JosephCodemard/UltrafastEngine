// Gates of two-colour plasma THz (docs/reference/thz.md#two-colour-plasma-thz): the frequency-resolved Drude term of
// the carrier-resolved model is the plasma current, down to THz frequencies; the THz field of a thin argon slab; its
// symmetries in the relative phase.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public sealed class PlasmaThzTests
    {
        private const double Eps0 = 8.8541878128e-12, E0 = 1.602176634e-19, Me = 9.1093837015e-31;
        private const double Lam = 800e-9, Area = 1e-8, Split = 100e12;

        [Test(Reference = "plasma current of prepared electrons: output = input x exp(i (w/c) dn(w) L), dn(w) = -w_p^2 / (2 n0 w (w + i nu)), for every frequency of a single-cycle pulse from a few THz to 100 THz", Tolerance = "1e-8 of the spectrum's peak (solver tolerance 1e-11)")]
        public void PreparedPlasma_CurrentEqualsTheDrudeFilterDownToTerahertz()
        {
            double rho = 1e23, tau = 100e-15, L = 1e-4, nu0 = 40e12;
            JsonObject Ion(double r) => O("model", "mpi", "sigmaK", 0.0, "photons", 6, "bandGapEv", 9.0, "neutralDensityM3", 2e28, "electronDensityM3", r, "collisionTimeS", tau,
                "recombinationTimeS", 1e30, "avalanche", false, "skipNegligible", false);
            RunResult Run(double r)
            {
                var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, 1.0)));
                o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "constant", "areaM2", 1e-6), "ionization", Ion(r))));
                return Go(SystemDescription.FromJson(o), Spec(Gauss(C / nu0, 14e-15, 1e-12), O("physics", O("fieldMode", "carrier", "selfSteepening", true),
                    "grid", O("n", 4096, "windowS", 4e-12), "stepper", O("tolerance", 1e-11))));
            }
            var with = Run(rho); var without = Run(0);
            var g = with.Input.Grid; var w = g.OmegaAbsolute;
            double peak = without.Output.Ax.Max(z => z.Magnitude), worst = 0, lowest = double.MaxValue, highest = 0, change = 0;
            for (int i = 0; i < g.N; i++)
            {
                if (w[i] <= 0 || without.Output.Ax[i].Magnitude < 1e-6 * peak) continue;
                var dn = -(E0 * E0 * rho / (Eps0 * Me)) / (2 * w[i] * new Complex(w[i], 1 / tau));
                var f = Complex.Exp(Complex.ImaginaryOne * (w[i] / C) * dn * L);
                worst = Math.Max(worst, (with.Output.Ax[i] - f * without.Output.Ax[i]).Magnitude / peak);
                change = Math.Max(change, (f - 1).Magnitude);
                lowest = Math.Min(lowest, w[i] / (2 * Math.PI)); highest = Math.Max(highest, w[i] / (2 * Math.PI));
            }
            Assert.Less(lowest, 5e12, "the spectrum reaches a few THz");
            Assert.Greater(highest, 90e12, "and about 100 THz");
            Assert.Greater(change, 0.1, "the plasma acts");
            Assert.Less(worst, 1e-8, "Drude filter");
        }

        private static JsonObject TwoColour(double energyJ, double phi) =>
            O("centerWavelengthM", Lam, "durationFwhmS", 40e-15, "energyJ", energyJ, "secondColour", O("energyFraction", 0.1, "relativePhaseRad", phi));

        // about 1.5e14 W/cm^2 in the fundamental's beam of 1e-8 m^2
        private const double Energy = 6.4e-4;

        private static (SystemDescription sys, RunSpec run) Slab(double phi, double lengthM, bool frequencyResolved)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "slab", "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "argon", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", Area),
                "ionization", O("model", "adk", "collisionTimeS", 200e-15, "avalanche", false, "skipNegligible", false, "frequencyResolved", frequencyResolved))));
            var run = Spec(TwoColour(Energy, phi), O("physics", O("fieldMode", "carrier", "selfSteepening", true, "raman", false, "thzSplitHz", Split),
                "grid", O("n", 4096, "windowS", 5e-12), "compute", O("backend", "cpu"), "stepper", O("tolerance", 1e-9)));
            return (SystemDescription.FromJson(o), run);
        }

        private static Complex[] Record(ElementRecord rec, out double[] freqHz)
        {
            freqHz = rec.Arrays.First(a => a.Name.EndsWith("lowFrequencyFrequencyHz", StringComparison.Ordinal)).Data;
            var s = rec.Arrays.First(a => a.Name.EndsWith("lowFrequencySpectrum", StringComparison.Ordinal)).Data;
            return Enumerable.Range(0, freqHz.Length).Select(k => new Complex(s[2 * k], s[2 * k + 1])).ToArray();
        }

        [Test(Reference = "thin slab: e_low(w) = i (w/c) F[dn(t) e(t)] L of the input field, the Drude part with its spectral factor w0 (w0 + i nu) / (w (w + i nu)) (the plasma current -J / (2 eps0 c n)) and the ionisation-loss current as an absorption at the carrier", Tolerance = "1e-3 of the energy and of the field at the low-frequency peak (second order in L: the plasma acts on the THz field it radiates, so L is kept at 0.1 nm)")]
        public void ThinSlab_LowFrequencyFieldIsTheCurrentSource()
        {
            double L = 1e-10, tau = 200e-15;
            var (sys, run) = Slab(Math.PI / 2, L, true);
            var r = Go(sys, run);
            var rec = r.Records[0];
            var got = Record(rec, out var f);

            // the same source from the input field alone
            var compiled = Compiler.Compile(sys, run);
            var seg = compiled.Elements[0].Nonlinear;
            var plasma = (PlasmaResponse)seg.Medium.ExtraResponses.Single(x => x is PlasmaResponse);
            var map = new FieldGridMapping(compiled.Input.Grid, run.Physics.FieldHarmonic);
            var spectrum = map.ToField(compiled.Input.Ax);
            int nf = map.Field.N;
            var analytic = new Complex[nf];
            for (int j = nf / 2 + 1; j < nf; j++) analytic[j] = 2.0 * spectrum[j];
            analytic[nf / 2] = spectrum[nf / 2];
            var a = SpectralTransform.FreqToTime(analytic);
            var e = a.Select(z => z.Real).ToArray();
            double w0 = compiled.Input.Grid.ReportOmega, n0 = seg.Material.IndexAt(w0);
            var ctx = new ResponseContext
            {
                T = map.Field.Time, TLab = map.Field.Time, ElementLength = L, Intensity = a.Select(z => (z.Real * z.Real + z.Imaginary * z.Imaginary) / (2 * Area)).ToArray(),
                InstantIntensity = e.Select(v => v * v / Area).ToArray(), Field = e, Omega0 = w0, CarrierResolved = true, EffectiveAreaM2 = Area, ElementId = "cell", N0 = n0
            };
            var rho = new double[nf]; var loss = new double[nf]; var lossStatic = new double[nf];
            plasma.History(ctx, rho, loss, null, lossStatic);
            Assert.Greater(rho.Max(), 1e22, "the slab is ionised");
            double nu = 1 / tau, rhoC = Eps0 * Me * w0 * w0 / (E0 * E0), x = w0 * tau, d = 1 / (2 * n0 * rhoC) / (1 + 1 / (x * x));
            var drude = new Complex[nf]; var absorbed = new Complex[nf];
            for (int i = 0; i < nf; i++)
            {
                drude[i] = new Complex(-d * rho[i], d * rho[i] / x) * e[i];
                double inst = e[i] * e[i] / Area;
                if (inst > 0) absorbed[i] = lossStatic[i] / inst / (2 * w0 / C) * e[i];
            }
            var fd = SpectralTransform.TimeToFreq(drude);
            var fl = SpectralTransform.TimeToFreq(absorbed);
            var expected = new Complex[f.Length];
            var index = new double[f.Length];
            seg.Material.Index.Evaluate(f.Select(v => 2 * Math.PI * Math.Max(v, 1.0)).ToArray(), index);
            for (int k = 1; k < f.Length; k++)
            {
                double w = 2 * Math.PI * f[k];
                var spectral = w0 * new Complex(w0, nu) / (w * new Complex(w, nu));
                var rate = Complex.ImaginaryOne * (w / C) * (spectral * fd[nf / 2 + k] + Complex.ImaginaryOne * fl[nf / 2 + k]);
                // the drive of the field referred to n0 takes n0 / n; the record is power in the medium, a further sqrt(n / n0)
                expected[k] = rate * Math.Sqrt(n0 / index[k]) * L * map.Field.DTime;
            }
            double eg = 0, ee = 0; int top = 1;
            for (int k = 1; k < f.Length; k++)
            {
                eg += got[k].Magnitude * got[k].Magnitude; ee += expected[k].Magnitude * expected[k].Magnitude;
                if (got[k].Magnitude > got[top].Magnitude) top = k;
            }
            Assert.Close(ee, eg, 1e-3, 0, "low-frequency energy");
            Assert.Less((got[top] - expected[top]).Magnitude / expected[top].Magnitude, 1e-3, "field at the low-frequency peak (" + (f[top] * 1e-12).ToString("G3") + " THz)");
            Assert.Greater(rec.Values["lowFrequencyPeakFieldVPerM"], 0.0, "peak field reported");
        }

        // A case with exact symmetries: a vacuum index, a cycle-averaged multiphoton rate without depletion, no collisions and no absorption,
        // over a slab thin enough that the plasma changes neither the optical field nor the THz field it radiates. rho is then 1e20 1/m^3 and L 0.1 pm.
        private static Complex[] Ideal(double phi, double sigmaK)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "ideal", "materials", O("m", FlatMaterial(0.0, 1.0)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "m", "lengthM", 1e-13, "beam", O("kind", "constant", "areaM2", Area),
                "ionization", O("model", "mpi", "sigmaK", sigmaK, "photons", 6, "bandGapEv", 9.0, "neutralDensityM3", 1e35, "collisionTimeS", 1e3,
                    "recombinationTimeS", 1e30, "avalanche", false, "absorption", false, "skipNegligible", false, "integrator", "rk4"))));
            var r = Go(SystemDescription.FromJson(o), Spec(TwoColour(Energy, phi), O("physics", O("fieldMode", "carrier", "selfSteepening", true, "raman", false, "thzSplitHz", Split),
                "grid", O("n", 4096, "windowS", 5e-12), "compute", O("backend", "cpu"))));
            return Record(r.Records[0], out _);
        }

        [Test(Reference = "time reversal of the two-colour field, e(t; -phi) = e(-t; phi): without collisions the low-frequency field reverses in time with phi, so E(w; -phi) = conj E(w; phi), and at phi = 0 it is even in time (E(w) real) and vanishes as w goes to 0", Tolerance = "1e-9 of the peak of the low-frequency spectrum")]
        public void TwoColour_PhaseSymmetries()
        {
            const double sigmaK = 4.4e-111;
            // less the same run without plasma: the input's own rounding at low frequencies
            Complex[] Source(double phi) => Ideal(phi, sigmaK).Zip(Ideal(phi, 0.0), (x, y) => x - y).ToArray();
            var plus = Source(Math.PI / 3); var minus = Source(-Math.PI / 3); var zero = Source(0); var quad = Source(Math.PI / 2);
            double peak = plus.Skip(1).Max(z => z.Magnitude), mirror = 0, even = 0;
            Assert.Greater(peak, 0.0, "a low-frequency source");
            for (int k = 1; k < plus.Length; k++)
            {
                mirror = Math.Max(mirror, (minus[k] - Complex.Conjugate(plus[k])).Magnitude / peak);
                even = Math.Max(even, Math.Abs(zero[k].Imaginary) / peak);
            }
            Assert.Less(mirror, 1e-9, "E(w; -phi) = conj E(w; phi)");
            Assert.Less(even, 1e-9, "phi = 0 is even in time");
            // phi = 0 has no net current: its spectrum at the lowest frequency is small against that of phi = pi / 2 (it grows with w)
            Assert.Less(zero[1].Magnitude, 0.05 * quad[1].Magnitude, "no net current at phi = 0");
        }

        [Test(Reference = "the carrier-value Drude term (frequencyResolved false) is not the plasma current: far less low-frequency light, and the run says so", Tolerance = "a factor 10 at least")]
        public void CarrierValueDrudeTerm_IsNotTheCurrent_AndSaysSo()
        {
            var (s1, r1) = Slab(Math.PI / 2, 1e-7, true);
            var (s2, r2) = Slab(Math.PI / 2, 1e-7, false);
            var full = Go(s1, r1); var carrier = Go(s2, r2);
            double eFull = full.Records[0].Values["lowFrequencyEnergyJ"], eCarrier = carrier.Records[0].Values["lowFrequencyEnergyJ"];
            Assert.Less(eCarrier, 0.1 * eFull, "carrier-value term: " + (eCarrier / eFull).ToString("G3") + " of the current's energy");
            Assert.True(carrier.Records[0].Notes.Any(n => n.Contains("frequencyResolved true")), "note");
            Assert.True(!full.Records[0].Notes.Any(n => n.Contains("frequencyResolved true")), "no note with the current");
        }
    }
}
