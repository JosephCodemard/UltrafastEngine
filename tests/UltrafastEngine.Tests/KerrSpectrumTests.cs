// KerrSpectrumTests.cs -- n2 across the spectrum ("n2Spectrum", docs/reference/nonlinear.md#n2-across-the-spectrum): single tones and tone
// pairs at exact bins against the closed form of the weighted operator, photon-number and energy conservation, engine runs, the two-band
// dispersion function, the carrier-resolved and spatial operators against the 1-D one, and the refusals.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear propagation")]
    public class KerrSpectrumTests
    {
        private const double Lam = 800e-9, N2v = 3e-20, L = 1e-5, Area = 1e-8;

        private static FrequencyGrid Grid(int n = 256, double dt = 4e-15)
        {
            double dw = 2 * Math.PI / (n * dt), w0 = Math.Round(W(Lam) / dw) * dw;
            return FrequencyGrid.Create(n, dt, w0);
        }

        /// <summary>n2(omega) falling by a factor of 2 from the lowest to the highest frequency of the grid, as a ratio to the carrier.</summary>
        private static Func<double, double> Ratio(FrequencyGrid g)
        {
            double lo = g.OmegaAbsolute.Min(), hi = g.OmegaAbsolute.Max(), w0 = g.ReportOmega;
            Func<double, double> n2 = w => 2.0 - (Math.Max(lo, Math.Min(hi, w)) - lo) / (hi - lo);
            return w => n2(w) / n2(w0);
        }

        private static NonlinearMedium Medium(Func<double, double> ratio, bool steepening, double n4 = 0) => new NonlinearMedium
        { N2 = N2v, N4 = n4, KerrSpectrum = ratio, EnableRaman = false, EnableSelfSteepening = steepening };

        private static readonly ConstantBeam Unit = new ConstantBeam { Wx = 1, Wy = 1, Area = 1 };

        private static Complex[] Rate(FrequencyGrid g, NonlinearMedium med, Complex[] state)
        {
            int n = g.N;
            var rate = new Complex[n];
            new EnvelopeProblem(g, med, Unit, L, new double[n], Enumerable.Repeat(1.0, n).ToArray(), null, null, true, 0, 0, "t").Nonlinear(state, 0, rate);
            return rate;
        }

        /// <summary>A spectrum holding one bin, with a time-domain amplitude of |a|^2 = <paramref name="intensity"/> (area 1 m^2).</summary>
        private static Complex[] OneBin(int n, int bin, double intensity)
        {
            var s = new Complex[n];
            s[bin] = 1;
            var t = SpectralTransform.FreqToTime(s);
            s[bin] = Math.Sqrt(intensity) / t[0].Magnitude;
            return s;
        }

        [Test(Reference = "one bin at omega_j: rate = i (omega_j / c) n2(omega_j) |A|^2 A (with self-steepening; k0 without), since q^4 = n2(omega_j) / n2(omega0); n4 is not weighted", Tolerance = "1e-12 (one bin: rounding only)")]
        public void Operator_NarrowBandAtAnyBin_GetsN2OfThatFrequency()
        {
            var g = Grid(); int n = g.N;
            var ratio = Ratio(g);
            double i0 = 1e17;
            foreach (int bin in new[] { n / 2, n / 2 + 40, n / 2 - 70, 5, n - 3 })
                foreach (bool steep in new[] { false, true })
                    foreach (double n4 in new[] { 0.0, -2e-37 })
                    {
                        var a = OneBin(n, bin, i0);
                        var r = Rate(g, Medium(ratio, steep, n4), a);
                        double w = g.OmegaAbsolute[bin], k = (steep ? w : g.ReportOmega) / C;
                        var expected = Complex.ImaginaryOne * k * (N2v * ratio(w) * i0 + n4 * i0 * i0) * a[bin];
                        Assert.Less((r[bin] - expected).Magnitude / expected.Magnitude, 1e-12, "bin " + bin + (steep ? " steepening" : "") + ", n4 " + n4);
                    }
        }

        [Test(Reference = "weak probe at omega_p beside a pump at omega_s: rate_p = i k n2(omega0) [q_p^4 |A_p|^2 + 2 q_p^2 q_s^2 |A_s|^2] A_p, cross-phase 2 sqrt(n2_p n2_s) I_s", Tolerance = "1e-12 (exact bins; the mixing tone lands on another bin)")]
        public void Operator_TwoTones_CrossPhaseIsTheGeometricMean()
        {
            var g = Grid(); int n = g.N;
            var ratio = Ratio(g);
            int s = n / 2 - 30, p = n / 2 + 50;
            double iS = 1e17, iP = 1e9;
            var a = OneBin(n, s, iS);
            var probe = OneBin(n, p, iP);
            for (int i = 0; i < n; i++) a[i] += probe[i];
            var r = Rate(g, Medium(ratio, false), a);
            double rs = ratio(g.OmegaAbsolute[s]), rp = ratio(g.OmegaAbsolute[p]);
            var expected = Complex.ImaginaryOne * g.ReportOmega / C * N2v * (rp * iP + 2 * Math.Sqrt(rp * rs) * iS) * a[p];
            Assert.Less((r[p] - expected).Magnitude / expected.Magnitude, 1e-12, "probe rate");
        }

        private static JsonObject Table(params double[] pairs)
        {
            var l = new double[pairs.Length / 2]; var v = new double[pairs.Length / 2];
            for (int i = 0; i < l.Length; i++) { l[i] = pairs[2 * i]; v[i] = pairs[2 * i + 1]; }
            return O("kind", "table", "wavelengthsM", l, "n2M2PerW", v);
        }

        private static RunResult Run(JsonObject spectrum, JsonObject pulse, bool steepening, double lengthM = L, double n2 = N2v, JsonObject grid = null, JsonObject keys = null)
        {
            var mat = FlatMaterial(n2, 1.45);
            var el = O("id", "plate", "type", "bulk", "material", "m", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", Area));
            if (spectrum != null) el.Set("n2Spectrum", spectrum);
            if (keys != null) foreach (var kv in keys) el.Set(kv.Key, kv.Value);
            var o = O("format", "ultrafast-system", "version", 2, "name", "ks", "materials", O("m", mat));
            o.Set("elements", A(el));
            var extra = O("physics", O("selfSteepening", steepening, "raman", false), "compute", O("backend", "cpu"));
            if (grid != null) extra.Set("grid", grid);
            return Go(SystemDescription.FromJson(o), Spec(pulse, extra));
        }

        private static double Sum(PulseField p, bool perPhoton)
        {
            var a = p.Ax; var w = p.Grid.OmegaAbsolute; double s = 0;
            for (int i = 0; i < a.Length; i++)
                if (w[i] > 0) s += (a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary) / (perPhoton ? w[i] : 1);
            return s;
        }

        /// <summary>A 30 fs pulse with a peak B-integral of about 1 rad, n2 varying by a factor of 2 from 650 to 1000 nm.</summary>
        private static RunResult Broad(bool steepening, bool spectrum)
        {
            double i0 = 1.0 / (2 * Math.PI / Lam * N2v * 1e-4), energy = i0 * Area * 30e-15 * Math.Sqrt(Math.PI / (4 * Math.Log(2)));
            return Run(spectrum ? Table(650e-9, 4e-20, 800e-9, N2v, 1000e-9, 2e-20) : null, Gauss(Lam, 30e-15, energy), steepening, 1e-4);
        }

        [Test(Reference = "d/dz sum |A(w)|^2 / w = 2 Re sum i B* F[|B|^2 B] / c = 0 with B = q A and self-steepening", Tolerance = "1e-6 (the stepper tolerance, as for the frequency-dependent effective area)")]
        public void PhotonNumber_IsConserved_WithSteepening()
        {
            var r = Broad(true, true);
            Assert.Greater(r.Records[0].BIntegralRad, 0.5, "B near 1 rad");
            Assert.Close(Sum(r.Input, true), Sum(r.Output, true), 1e-6, 0, "photon number");
            var plain = Broad(true, false);
            var a = r.Output.Ax; var b = plain.Output.Ax;
            double m = b.Max(v => v.Magnitude), d = 0;
            for (int i = 0; i < a.Length; i++) d = Math.Max(d, (a[i] - b[i]).Magnitude);
            Assert.Greater(d / m, 1e-2, "the spectrum changes the output");
        }

        [Test(Reference = "without self-steepening the weighted operator conserves the energy sum |A(w)|^2", Tolerance = "1e-6 (the stepper tolerance)")]
        public void Energy_IsConserved_WithoutSteepening()
        {
            var r = Broad(false, true);
            Assert.Close(Sum(r.Input, false), Sum(r.Output, false), 1e-6, 0, "energy");
        }

        private static int At(RunResult r, double t)
        {
            var tt = r.Output.Grid.Time;
            return Enumerable.Range(0, tt.Length).OrderBy(i => Math.Abs(tt[i] - t)).First();
        }

        private static double Wrap(double x) => Math.Atan2(Math.Sin(x), Math.Cos(x));

        [Test(Reference = "a narrow line at a frequency away from the carrier w0, without self-steepening: phi = (w0 / c) L n2(line) I, n2(line) the table value there (element n2 = table value at the carrier); a table that differs from n2 at the carrier warns", Tolerance = "1e-5 (second-order variation of n2 over a 1 ps pulse's band, about 1e-6)")]
        public void Run_LineAwayFromTheCarrier_GetsTheN2OfItsOwnFrequency()
        {
            var table = new[] { 600e-9, 4.0e-20, 1200e-9, 2.0e-20 };
            var spectrum = new TableKerrSpectrum(new[] { table[0], table[2] }, new[] { table[1], table[3] });
            double n2Carrier = spectrum.Value(W(Lam));
            foreach (double line in new[] { 700e-9, 950e-9 })
            {
                // a Gaussian line of 1 ps transform-limited duration
                double w1 = W(line), fwhm = 4 * Math.Log(2) / 1e-12;
                var lam = new double[401]; var s = new double[401];
                for (int i = 0; i < lam.Length; i++)
                {
                    double w = w1 + (200 - i) * fwhm / 50;
                    lam[i] = 2 * Math.PI * C / w;
                    s[i] = Math.Exp(-4 * Math.Log(2) * Math.Pow((w - w1) / fwhm, 2)) / (lam[i] * lam[i]);   // per unit wavelength
                }
                JsonObject Pulse(double energy) => O("shape", "spectrum", "centerWavelengthM", Lam, "energyJ", energy, "spectrum", O("wavelengthsM", lam, "intensity", s));
                var hi = Run(Table(table), Pulse(5e-4), false, n2: n2Carrier); var lo = Run(Table(table), Pulse(5e-14), false, n2: n2Carrier);
                int k = At(hi, 0);
                double i0 = Math.Pow(hi.Input.TemporalAx()[k].Magnitude, 2) / Area;
                double phi = Wrap(hi.Output.TemporalAx()[k].Phase - lo.Output.TemporalAx()[At(lo, 0)].Phase);
                double expected = W(Lam) / C * L * spectrum.Value(w1) * i0;
                Assert.Close(expected, phi, 1e-5, 0, "phase of the line at " + line);
                Assert.Greater(Math.Abs(spectrum.Value(w1) / n2Carrier - 1), 0.05, "the line sees an n2 unlike the carrier's");
                Assert.True(!hi.Warnings.Any(x => x.Contains("n2Spectrum")), "no warning when n2 matches the table");
            }
            var off = Run(Table(table), Gauss(Lam, 1e-12, 1e-9), false, n2: 5e-20);
            Assert.True(off.Warnings.Any(x => x.Contains("n2Spectrum")), "warning when the table differs from n2 at the carrier");
        }

        [Test(Reference = "linearly chirped pulse in a medium without dispersion: phi(t) = k0 L n2 I(t) (omega(t) / omega0)^4 for n2 proportional to omega^4, omega(t) the instantaneous frequency of the input", Tolerance = "1e-5 (adiabatic limit: corrections of order 1 / (GDD omega0^2) for a chirp of 2e4 fs^2)")]
        public void Run_ChirpedPulse_PhaseFollowsTheInstantaneousFrequency()
        {
            var spectrum = O("kind", "expression", "expr", "(omega / w0)^4", "params", O("w0", W(Lam)));
            var grid = O("auto", false, "n", 16384, "windowS", 40e-12);
            JsonObject Pulse(double energy)
            {
                var p = Gauss(Lam, 10e-15, energy);
                p.Set("chirp", O("gddS2", 2e-26));
                return p;
            }
            var hi = Run(spectrum, Pulse(2e-6), false, grid: grid); var lo = Run(spectrum, Pulse(2e-16), false, grid: grid);
            var input = hi.Input.TemporalAx(); var t = hi.Input.Grid.Time; double dt = hi.Input.Grid.DTime, w0 = hi.Input.Grid.ReportOmega;
            int n = t.Length;
            int k0 = At(hi, 0);
            double peak = input.Max(v => v.Magnitude);
            // the envelope is referenced to the lattice centre of the grid (the requested carrier can lie between two bins)
            double lowest = double.MaxValue, highest = 0, worst = 0;
            foreach (double offset in new[] { -3e-12, -1.5e-12, 0.0, 1.5e-12, 3e-12 })
            {
                int k = At(hi, t[k0] + offset);
                double wInst = hi.Input.Grid.OmegaCenter - Wrap(input[k + 1].Phase - input[k - 1].Phase) / (2 * dt);
                double i = input[k].Magnitude * input[k].Magnitude / Area;
                double expected = w0 / C * L * N2v * i * Math.Pow(wInst / W(Lam), 4);
                double phi = Wrap(hi.Output.TemporalAx()[k].Phase - lo.Output.TemporalAx()[k].Phase);
                worst = Math.Max(worst, Math.Abs(phi / expected - 1));
                lowest = Math.Min(lowest, wInst); highest = Math.Max(highest, wInst);
            }
            Assert.Greater(highest / lowest, 1.05, "the sample times span several per cent in frequency");
            Assert.Less(worst, 1e-5, "phase against the instantaneous frequency");
        }

        [Test(Reference = "identity: a flat spectrum gives q = 1", Tolerance = "1e-15")]
        public void ConstantSpectrum_IsBitForBitTheMaterialN2()
        {
            var pulse = Gauss(Lam, 30e-15, 1e-5);
            var a = Run(Table(500e-9, N2v, 2000e-9, N2v), pulse, true, 1e-4).Output.TemporalAx();
            var b = Run(null, pulse, true, 1e-4).Output.TemporalAx();
            double m = b.Max(v => v.Magnitude);
            for (int i = 0; i < a.Length; i++) Assert.Less((a[i] - b[i]).Magnitude / m, 1e-15, "sample " + i);
        }

        [Test(Reference = "Sheik-Bahae, Hagan and Van Stryland, PRL 65, 96 (1990), eq. 6; the series of 2 (1 - 2x)^(3/2) gives G2 64 = 7/8 + (9/8) x + (99/64) x^2 + ...", Tolerance = "1e-10 (series), 1e-7 (series against the closed form), 1e-14 (the model)")]
        public void TwoBand_G2SeriesAndRatio()
        {
            double x = 1e-4;
            Assert.Close(7.0 / 8 + 9.0 / 8 * x + 99.0 / 64 * x * x, 64 * TwoBandKerrSpectrum.G2(x), 1e-10, 0, "small x");
            Assert.Close(7.0 / 512, TwoBandKerrSpectrum.G2(0), 1e-14, 0, "G2(0)");
            Assert.Close(TwoBandKerrSpectrum.G2(0.2 - 1e-12), TwoBandKerrSpectrum.G2(0.2), 1e-7, 0, "series and closed form");
            double closed = (-2 + 6 * 0.4 - 3 * 0.16 - 0.064 - 0.75 * Math.Pow(0.4, 4) - 0.75 * Math.Pow(0.4, 5) + 2 * Math.Pow(0.2, 1.5)) / (64 * Math.Pow(0.4, 6));
            Assert.Close(closed, TwoBandKerrSpectrum.G2(0.4), 1e-12, 0, "x = 0.4");
            const double hbar = 1.054571817e-34, qe = 1.602176634e-19, eg = 4.0;
            var m = new TwoBandKerrSpectrum(eg);
            foreach (double w in new[] { W(800e-9), W(400e-9), W(1600e-9) })
                Assert.Close(TwoBandKerrSpectrum.G2(hbar * w / (eg * qe)) / TwoBandKerrSpectrum.G2(hbar * W(Lam) / (eg * qe)), m.Value(w) / m.Value(W(Lam)), 1e-14, 0, "ratio");
            // a gap of 2.2 eV: x0 = 0.70 at 800 nm, where G2 changes sign inside a 10 fs spectrum
            Assert.Throws<Exception>(() => Run(O("kind", "twoBand", "bandGapEv", 2.2), Gauss(Lam, 10e-15, 1e-7), false));
        }

        [Test(Reference = "identity: the carrier-resolved fundamental of a tone equals the envelope rate (weighted n2 and unweighted n4)", Tolerance = "1e-12 (rounding)")]
        public void CarrierResolved_Operator_MatchesTheEnvelope()
        {
            var g = Grid(); int n = g.N;
            var map = new FieldGridMapping(g, 7.0);
            var pos = map.PositiveAxis();
            var ratio = Ratio(g);
            foreach (double n4 in new[] { 0.0, -2e-37 })
                foreach (int bin in new[] { n / 2 + 40, n / 2 - 40 })
                {
                    var med = Medium(ratio, false, n4);
                    var a = OneBin(n, bin, 1e17);
                    var rEnv = Rate(g, med, a);
                    var rF = new Complex[map.Field.N];
                    new FieldProblem(map, med, Unit, L, new double[pos.N], Enumerable.Repeat(1.0, pos.N).ToArray(), 0, 0, "t").Nonlinear(map.ToField(a), 0, rF);
                    var r = map.ToEnvelope(rF);
                    Assert.Less((r[bin] - rEnv[bin]).Magnitude / rEnv[bin].Magnitude, 1e-12, "bin " + bin + ", n4 " + n4);
                }
        }

        [Test(Reference = "identity: every transverse point of the spatial operator is the 1-D operator with area 1 m^2", Tolerance = "1e-10 (Hankel round trip)")]
        public void Spatial_Operator_MatchesThe1D()
        {
            var g = Grid(); int n = g.N;
            var ratio = Ratio(g);
            var basis = new RadialBasis(32, 6e-3);
            int bin = n / 2 + 40;
            double i0 = 1e17, w = 2e-3;
            var one = OneBin(n, bin, 1.0);
            foreach (double n4 in new[] { 0.0, -2e-37 })
            {
                var med = Medium(ratio, true, n4);
                var state = new Complex[basis.M * n];
                for (int m = 0; m < basis.M; m++)
                    for (int i = 0; i < n; i++) state[m * n + i] = one[i] * Math.Sqrt(i0) * Math.Exp(-basis.Radius[m] * basis.Radius[m] / (w * w));
                basis.ToK(state, n);
                var rate = new Complex[state.Length];
                new SpatialEnvelopeProblem(g, basis, med, L, new double[n], Enumerable.Repeat(1.0, n).ToArray(), _ => 1.45, true, 0, 0, "t").Nonlinear(state, 0, rate);
                basis.ToSpace(rate, n);
                double scale = 0;
                for (int m = 0; m < basis.M; m++) scale = Math.Max(scale, rate[m * n + bin].Magnitude);
                for (int m = 0; m < basis.M; m++)
                {
                    double amp = Math.Sqrt(i0) * Math.Exp(-basis.Radius[m] * basis.Radius[m] / (w * w));
                    var a = new Complex[n]; a[bin] = one[bin] * amp;
                    var r = Rate(g, med, a);
                    Assert.Less((rate[m * n + bin] - r[bin]).Magnitude / scale, 1e-10, "point " + m + ", n4 " + n4);
                }
            }
        }

        [Test(Category = "validation", Reference = "device spec contract: the weight q reaches the device; with terms it does not act on the element is refused with the reason")]
        public void DeviceSpec_CarriesTheWeight_AndRefusesUnweightedTerms()
        {
            var g = Grid(); int n = g.N;
            var ph = new double[n]; var amp = Enumerable.Repeat(1.0, n).ToArray();
            var env = new EnvelopeProblem(g, Medium(Ratio(g), true), Unit, L, ph, amp, null, null, true, 0, 0, "t");
            var sp = new SpatialEnvelopeProblem(g, new RadialBasis(16, 1e-3), Medium(Ratio(g), true), L, ph, amp, _ => 1.45, true, 0, 0, "t");
            Assert.True(env.DeviceSpec()?.AreaWeight != null && sp.DeviceSpec()?.SpectrumWeight != null, "the weight is in the device form: " + env.DeviceUnsupportedReason + " / " + sp.DeviceUnsupportedReason);
            env = new EnvelopeProblem(g, Medium(Ratio(g), true, -2e-37), Unit, L, ph, amp, null, null, true, 0, 0, "t");
            sp = new SpatialEnvelopeProblem(g, new RadialBasis(16, 1e-3), Medium(Ratio(g), true, -2e-37), L, ph, amp, _ => 1.45, true, 0, 0, "t");
            Assert.True(env.DeviceSpec() == null && env.DeviceUnsupportedReason.Contains("n2Spectrum together with"), "1-D: " + env.DeviceUnsupportedReason);
            Assert.True(sp.DeviceSpec() == null && sp.DeviceUnsupportedReason.Contains("n2Spectrum together with"), "spatial: " + sp.DeviceUnsupportedReason);
        }

        [Test(Category = "validation", Reference = "refusals: a coating weight, uppe, a saturating law, a zero at the carrier, a malformed table")]
        public void Errors_AreRefused()
        {
            var g = Grid(); int n = g.N;
            var ph = new double[n]; var amp = Enumerable.Repeat(1.0, n).ToArray();
            var coating = Medium(Ratio(g), false); coating.SpectralWeight = _ => 1.0;
            Assert.Throws<InvalidOperationException>(() => new EnvelopeProblem(g, coating, Unit, L, ph, amp, null, null, true, 0, 0, "t"));
            Assert.Throws<InvalidOperationException>(() => new SpatialEnvelopeProblem(g, new RadialBasis(16, 1e-3), Medium(Ratio(g), true), L, ph, amp, _ => 1.45, false, 0, 0, "t", null, false, null, null, true));
            var pulse = Gauss(Lam, 30e-15, 1e-7);
            Assert.Throws<Exception>(() => Run(Table(700e-9, N2v, 900e-9, N2v), pulse, false, keys: O("kerrSaturationIntensityWPerM2", 1e18)));
            Assert.Throws<Exception>(() => Run(O("kind", "expression", "expr", "0*omega"), pulse, false));
            Assert.Throws<Exception>(() => Run(O("kind", "table", "wavelengthsM", new[] { 800e-9 }, "n2M2PerW", new[] { N2v }), pulse, false));
        }
    }
}
