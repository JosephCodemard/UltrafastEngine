// OneCycleTests.cs -- WP P11: pulses near one optical cycle whose spectrum reaches zero frequency.
// The envelope solver projects the nonlinear drive onto positive frequencies (EnvelopeProblem.NonPositiveBins), which makes it
// the positive-frequency (analytic-signal) equation: energy and photon number are conserved, nothing is dropped at omega <= 0, and
// the result equals an independent RK4 integration of dA/dz = i gamma P+[|A|^2 A] written out here. The carrier-resolved path is
// checked against the exact simple-wave solution of the real-field Kerr equation at 1.5 cycles, and its energy bookings (input
// at omega <= 0, light below the band, the third-harmonic note) are checked.
// Main tests: PositiveFrequencyEquation_*, CarrierResolved_OneCyclePulse_FollowsTheSimpleWaveSolution, CarrierResolved_Books*.

using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Grid, carrier and solver accuracy")]
    public class OneCycleTests
    {
        private const double C = 2.99792458e8;

        // 1.5 cycles (10 fs at 2 um), dispersionless fibre: B = gamma P0 L
        private static RunResult Fibre(double b, bool steep, double fwhm = 10e-15)
        {
            var sys = Sys(O("id", "f", "type", "fiber", "lengthM", 1.0, "betas", A(0.0), "gamma", b * 1e-3, "raman", "none"));
            return Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", 2e-6, "durationFwhmS", fwhm, "peakPowerW", 1e3), O("physics", O("selfSteepening", steep))));
        }

        private static double Abs2(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;

        /// <summary>The positive-frequency equation conserves sum |A|^2 with a constant coupling (d/dz sum |A|^2 = 2 Re i gamma sum |A|^4 = 0,
        /// because the state has no light at omega &lt;= 0, so &lt;A, P+ X&gt; = &lt;A, X&gt;) and the photon number sum |A|^2 / omega with
        /// the coupling omega / omega0 (self-steepening, the default shock time; a user shockTimeS gives 1 + tau (omega - omega0), which
        /// conserves neither). The delayed Raman share keeps the photon number too. Before WP P11 the drive below zero frequency was lost
        /// (and booked).</summary>
        [Test(Reference = "conservation laws of dA/dz = i gamma P+[|A|^2 A] f(omega): energy (f = 1), photon number (f = omega / omega0)", Tolerance = "1e-6, 1e-5")]
        public void PositiveFrequencyEquation_OneCyclePulse_KeepsEnergyAndPhotonNumber()
        {
            var r = Fibre(3.0, false);
            var rec = r.Records.First(x => x.Id == "f");
            var g = r.Output.Grid;
            Assert.True(g.OmegaAbsolute.Any(w => w <= 0), "the envelope grid reaches zero frequency");
            Assert.Close(r.Input.TotalEnergyJ(), r.Output.TotalEnergyJ(), 1e-6, 0, "energy kept (self-steepening off)");
            Assert.False(rec.LossJ.ContainsKey("spectrum at non-positive frequency"), "nothing dropped at omega <= 0");
            double atNonPositive = 0, all = 0;
            for (int i = 0; i < g.N; i++) { all += Abs2(r.Output.Ax[i]); if (g.OmegaAbsolute[i] <= 0) atNonPositive += Abs2(r.Output.Ax[i]); }
            Assert.Less(atNonPositive, 1e-20 * all, "no light at omega <= 0");
            Assert.True(r.Warnings.Any(w => w.Contains("zero frequency") && w.Contains("positive-frequency")), "the warning names the model used at the edge");
            Assert.True(r.Validity.Any(v => v.Code == "zeroFrequency"), "the zeroFrequency validity entry stays");

            var s = Fibre(1.0, true);
            double Photons(UltrafastEngine.Pulses.PulseField p) { double n = 0; for (int i = 0; i < p.Grid.N; i++) if (p.Grid.OmegaAbsolute[i] > 0) n += Abs2(p.Ax[i]) / p.Grid.OmegaAbsolute[i]; return n; }
            Assert.Close(Photons(s.Input), Photons(s.Output), 1e-5, 0, "photon number kept (self-steepening on)");
            var sysR = Sys(O("id", "f", "type", "fiber", "lengthM", 1.0, "betas", A(0.0), "gamma", 1e-3, "raman", "silica"));
            var sr = Go(sysR, Spec(O("shape", "gaussian", "centerWavelengthM", 2e-6, "durationFwhmS", 10e-15, "peakPowerW", 1e3), O("physics", O("selfSteepening", true))));
            Assert.Close(Photons(sr.Input), Photons(sr.Output), 1e-5, 0, "photon number kept with the delayed Raman response (fR = 0.18)");

            // a many-cycle pulse on a grid without bins at omega <= 0 is untouched: no projection, no warning
            var l = Fibre(3.0, false, 100e-15);
            Assert.False(l.Warnings.Any(w => w.Contains("zero frequency")), "no warning for 15 cycles");
        }

        /// <summary>WP fix-8a (open item of WP P11): the spatial model drove omega &lt;= 0 too, where its linear term has no index and damps
        /// the light, so a one-cycle pulse lost energy there without a flag (booked as 'numerical'). Its drive is now kept off omega &lt;= 0
        /// as in the 1-D model: with a constant coupling and unitary diffraction the energy is kept, and the zeroFrequency flag is raised.</summary>
        [Test(Reference = "conservation of energy by the positive-frequency equation dA/dz = L A + i k0 n2 P+[|A|^2 A] with unitary L (diffraction)", Tolerance = "1e-7")]
        public void Spatial_OneCyclePulse_KeepsTheEnergyAndFlagsZeroFrequency()
        {
            // 1.5 cycles at 2 um, w = 1 mm (zR = 1.6 m >> L), dispersionless bulk; B = k0 n2 I0 L = 3 on axis
            double w = 1e-3, L = 1e-3, n2 = 1e-19, k0 = 2 * Math.PI / 2e-6, i0 = 3 / (k0 * n2 * L), p0 = i0 * Math.PI * w * w / 2;
            var j = O("format", "ultrafast-system", "version", 2, "name", "one-cycle-spatial");
            j.Set("materials", O("X", FlatMaterial(n2)));
            j.Set("elements", A(O("id", "b", "type", "bulk", "material", "X", "lengthM", L, "beam", O("kind", "gaussian", "w0M", w),
                "transverse", O("model", "radial", "points", 24, "radiusM", 3e-3))));
            var r = Go(SystemDescription.FromJson(j), Spec(O("shape", "gaussian", "centerWavelengthM", 2e-6, "durationFwhmS", 10e-15, "peakPowerW", p0), O("physics", O("selfSteepening", false))));
            var g = r.Output.Grid;
            Assert.True(g.OmegaAbsolute.Any(x => x <= 0), "the envelope grid reaches zero frequency");
            Assert.Greater(r.Records[0].BIntegralRad, 2.5, "B near 3 on axis");
            Assert.Close(r.Input.TotalEnergyJ(), r.Output.TotalEnergyJ(), 1e-7, 0, "energy kept (stepper tolerance; observed 1.7e-8); the flag below is what tells the old code from the new");
            Assert.True(r.Validity.Any(v => v.Code == "zeroFrequency"), "zeroFrequency flagged");
            Assert.True(r.Warnings.Any(x => x.Contains("zero frequency") && x.Contains("transverse grid")), "the warning names the spatial model");
        }

        /// <summary>The engine's output against dA/dz = i gamma P+[|A|^2 A] integrated here with classical RK4 (800 steps over B = 3)
        /// on the engine's grid (the same discrete transform pair; P+ zeroes the drive at absolute omega &lt;= 0). The envelope formula
        /// a0 exp(i B a0^2) is not the reference: 0.19 % of its energy lies at omega &lt;= 0, and removing it moves |A|^2 by 6 % of
        /// the peak (tests/components/media.py, ONE_CYCLE).</summary>
        [Test(Reference = "independent RK4 integration of the positive-frequency equation dA/dz = i gamma P+[|A|^2 A]", Tolerance = "1e-4 of the peak amplitude")]
        public void PositiveFrequencyEquation_EqualsAnIndependentIntegration()
        {
            double gamma = 3e-3, L = 1.0;
            var r = Fibre(3.0, false);
            var g = r.Input.Grid; int n = g.N;
            var keep = g.OmegaAbsolute.Select(w => w > 0).ToArray();
            var s = r.Input.Ax.Select((z, i) => keep[i] ? z : Complex.Zero).ToArray();
            Complex[] Rate(Complex[] sp)
            {
                var x = SpectralTransform.FreqToTime(sp);
                for (int i = 0; i < n; i++) x[i] = Complex.ImaginaryOne * gamma * Abs2(x[i]) * x[i];
                var q = SpectralTransform.TimeToFreq(x);
                for (int i = 0; i < n; i++) if (!keep[i]) q[i] = Complex.Zero;
                return q;
            }
            int steps = 800; double h = L / steps;
            Complex[] Add(Complex[] a, Complex[] b, double c) { var o = new Complex[n]; for (int i = 0; i < n; i++) o[i] = a[i] + c * b[i]; return o; }
            for (int k = 0; k < steps; k++)
            {
                var k1 = Rate(s); var k2 = Rate(Add(s, k1, h / 2)); var k3 = Rate(Add(s, k2, h / 2)); var k4 = Rate(Add(s, k3, h));
                for (int i = 0; i < n; i++) s[i] += h / 6 * (k1[i] + 2 * k2[i] + 2 * k3[i] + k4[i]);
            }
            var aRef = SpectralTransform.FreqToTime(s); var aEng = r.Output.TemporalAx(); var aIn = r.Input.TemporalAx();
            double peak = aIn.Max(z => z.Magnitude), d = 0, dFormula = 0;
            for (int i = 0; i < n; i++)
            {
                d = Math.Max(d, (aEng[i] - aRef[i]).Magnitude);
                dFormula = Math.Max(dFormula, (aEng[i] - aIn[i] * Complex.FromPolarCoordinates(1, gamma * L * Abs2(aIn[i]))).Magnitude);
            }
            Assert.Less(d, 1e-4 * peak, "engine = positive-frequency equation");
            Assert.Greater(dFormula, 0.01 * peak, "the envelope formula is a different answer here (the test can tell them apart)");
            double dProfile = 0; for (int i = 0; i < n; i++) dProfile = Math.Max(dProfile, Math.Abs(Abs2(aEng[i]) - Abs2(aIn[i])));
            Assert.Close(0.061, dProfile / (peak * peak), 0.05, 0, "|A|^2 moves by 6 % of the peak (the formula keeps it): the size of the zero-frequency effect quoted in the warning");
        }

        /// <summary>The real-field Kerr equation of the carrier-resolved solver with self-steepening (prefactor omega / c), no
        /// dispersion and no Raman: de/dz = -(1/c) d/dt (dn e), dn = (2/3) n2 e^2 / A, i.e. de/dz + kappa e^2 de/dt = 0 with
        /// kappa = 2 n2 / (c A). Its exact solution before wave breaking is the simple wave e(z, t) = e0(t - kappa e^2 z), found here by
        /// characteristics on a grid 32 x finer than the envelope's. The carrier steepens per optical cycle and breaks at
        /// B = k0 n2 I0 z of about 1/4; B = 0.1 is used. The pulse is 10 fs at 2 um (1.5 cycles), so the third harmonic (|A3/A1| about B at the peak) and the
        /// carrier-envelope phase matter: the envelope solver misses the harmonic and fails this check.</summary>
        [Test(Reference = "exact simple-wave solution e = e0(t - kappa e^2 z) of de/dz + kappa e^2 de/dt = 0 (real-field Kerr, no dispersion)", Tolerance = "2 % of the nonlinear change")]
        public void CarrierResolved_OneCyclePulse_FollowsTheSimpleWaveSolution()
        {
            double lam = 2e-6, T = 10e-15, L = 1e-3, n2 = 2.6e-20, ae = 1e-10, B = 0.1, k0 = W(lam) / C;
            double i0 = B / (k0 * n2 * L), energy = i0 * ae * T * Math.Sqrt(Math.PI / (4 * Math.Log(2)));
            var so = O("format", "ultrafast-system", "name", "one-cycle", "materials", O("flat", FlatMaterial(n2, 1.4)));
            so.Set("elements", A(O("id", "x", "type", "bulk", "material", "flat", "lengthM", L, "beam", O("kind", "constant", "areaM2", ae))));
            var sys = SystemDescription.FromJson(so);
            RunResult Run(string mode) => Go(sys, Spec(Gauss(lam, T, energy), O("physics", O("fieldMode", mode, "raman", false, "selfSteepening", true, "fieldHarmonic", 6.0))));
            var r = Run("carrier");
            var g = r.Input.Grid; int n = g.N, p = 32, m = n * p;
            double dtf = g.DTime / p, t0 = g.Time[0];
            var w = g.OmegaAbsolute;
            // real field e(t) = sqrt2 Re[a(t) e^{-i wc t}], a(t) = (1/N) sum_i A_i e^{-i W_i t}: e(t) = sqrt2 Re (1/N) sum_i A_i e^{-i w_i t}
            double[] Field(Complex[] spec)
            {
                var e = new double[m];
                for (int i = 0; i < n; i++)
                {
                    if (w[i] <= 0 || spec[i] == Complex.Zero) continue;
                    Complex ph = Complex.FromPolarCoordinates(1, -w[i] * t0), step = Complex.FromPolarCoordinates(1, -w[i] * dtf), a = spec[i] * Math.Sqrt(2) / n;
                    for (int k = 0; k < m; k++) { e[k] += (a * ph).Real; ph *= step; }
                }
                return e;
            }
            // A_i = (N / M) sqrt2 sum_k e(t_k) e^{+i w_i t_k} (w_i > 0)
            Complex[] Spectrum(double[] e)
            {
                var s = new Complex[n];
                for (int i = 0; i < n; i++)
                {
                    if (w[i] <= 0) continue;
                    Complex ph = Complex.FromPolarCoordinates(1, w[i] * t0), step = Complex.FromPolarCoordinates(1, w[i] * dtf), acc = Complex.Zero;
                    for (int k = 0; k < m; k++) { acc += e[k] * ph; ph *= step; }
                    s[i] = acc * Math.Sqrt(2) * n / m;
                }
                return s;
            }
            var e0 = Field(r.Input.Ax);
            var back = Spectrum(e0);
            double inNorm = Math.Sqrt(r.Input.Ax.Sum(Abs2)), rt = 0;
            for (int i = 0; i < n; i++) if (w[i] > 0) rt += Abs2(back[i] - r.Input.Ax[i]);
            Assert.Less(Math.Sqrt(rt), 1e-6 * inNorm, "the field synthesis and analysis are inverse (conventions of the test)");
            // characteristics: t = t_k + kappa e0(t_k)^2 L carries e0(t_k); interpolate back onto the grid
            double kappa = 2 * n2 / (C * ae);
            var tc = new double[m]; for (int k = 0; k < m; k++) tc[k] = t0 + k * dtf + kappa * e0[k] * e0[k] * L;
            for (int k = 1; k < m; k++) Assert.True(tc[k] > tc[k - 1], "no wave breaking (characteristics do not cross)");
            var ez = new double[m]; int j = 0;
            for (int k = 0; k < m; k++)
            {
                double t = t0 + k * dtf;
                while (j < m - 2 && tc[j + 1] < t) j++;
                double f = (t - tc[j]) / (tc[j + 1] - tc[j]);
                ez[k] = t < tc[0] ? e0[0] : e0[j] + Math.Max(0, Math.Min(1, f)) * (e0[j + 1] - e0[j]);
            }
            var aEx = Spectrum(ez);
            double Rel(Complex[] got)
            {
                double num = 0, den = 0;
                for (int i = 0; i < n; i++) if (w[i] > 0) { num += Abs2(got[i] - aEx[i]); den += Abs2(aEx[i] - r.Input.Ax[i]); }
                return Math.Sqrt(num / den);
            }
            double errCarrier = Rel(r.Output.Ax), errEnvelope = Rel(Run("envelope").Output.Ax);
            // observed 5e-4 (carrier) and 0.70 (envelope)
            var lj = r.Records[0].LossJ;
            Assert.True(lj.TryGetValue("harmonics (out of band)", out double hb) && hb > 0, "the 5th and higher harmonics leave the band and are booked");
            Assert.True(!lj.TryGetValue("numerical", out double nb) || Math.Abs(nb) < 1e-3 * hb, "booked once, not again as numerical (it was booked twice before the drive was projected onto positive frequencies)");
            Assert.Less(errCarrier, 0.02, "carrier-resolved field = simple wave (relative to the nonlinear change)");
            Assert.Greater(errEnvelope, 0.2, "the envelope model (no third harmonic) fails the same check");
        }

        /// <summary>Energy bookings of the carrier-resolved path (WP fix-3 findings, closed in P11): input light at omega &lt;= 0 (a 3 fs
        /// pulse at 2 um is under one cycle) has no place in the real field and is booked as `spectrum at non-positive frequency`
        /// (it was dropped without an entry); light generated below the envelope band (optical rectification by chi(2)) is booked as
        /// `low frequencies (out of band)`, not as harmonics; the third-harmonic note tests the harmonic's band, not only 3 omega0.</summary>
        [Test(Reference = "energy closure: input = output + booked losses; sum |a|^2 of the bins at omega <= 0", Tolerance = "1e-9, 1e-3")]
        public void CarrierResolved_BooksInputAtNonPositiveFrequencyAndLightBelowTheBand()
        {
            // (1) under one cycle: the input bins at omega <= 0
            var so = O("format", "ultrafast-system", "name", "sub-cycle", "materials", O("flat", FlatMaterial(1e-30, 1.4)));   // a (negligible) n2 makes it a nonlinear segment
            so.Set("elements", A(O("id", "x", "type", "bulk", "material", "flat", "lengthM", 1e-6, "beam", O("kind", "constant", "areaM2", 1e-8))));
            var r = Go(SystemDescription.FromJson(so), Spec(Gauss(2e-6, 3e-15, 1e-9), O("physics", O("fieldMode", "carrier"))));
            var g = r.Input.Grid; double tot = 0, neg = 0;
            for (int i = 0; i < g.N; i++) { tot += Abs2(r.Input.Ax[i]); if (g.OmegaAbsolute[i] <= 0) neg += Abs2(r.Input.Ax[i]); }
            Assert.Greater(neg / tot, 1e-6, "the sub-cycle input has light at omega <= 0 on its envelope grid");
            var rec = r.Records[0];
            Assert.True(rec.LossJ.TryGetValue("spectrum at non-positive frequency", out double booked), "the input at omega <= 0 is booked");
            Assert.Close(neg / tot * r.Input.TotalEnergyJ(), booked, 1e-9, 0, "booked = the share of sum |a|^2 at omega <= 0");
            Assert.True(!rec.LossJ.TryGetValue("numerical", out double num1) || Math.Abs(num1) < 1e-6 * booked, "and not again as numerical");
            // the envelope solver: a medium without an index at omega <= 0 (a Taylor fibre) blocks that input light and books it; a
            // constant-index medium keeps it (no drive there); either way the energy closes without a numerical residual
            var sf = Sys(O("id", "f", "type", "fiber", "lengthM", 1e-6, "betas", A(0.0), "gamma", 1e-12, "raman", "none"));
            var rf = Go(sf, Spec(Gauss(2e-6, 3e-15, 1e-9), O("physics", O("fieldMode", "envelope"))));
            Assert.True(rf.Records[0].LossJ.TryGetValue("spectrum at non-positive frequency", out double bookedEnv), "envelope, Taylor fibre: the blocked input at omega <= 0 is booked");
            Assert.Close(booked, bookedEnv, 1e-6, 0, "the same share of the input as in the field path");
            foreach (var x in new[] { rf, Go(SystemDescription.FromJson(so), Spec(Gauss(2e-6, 3e-15, 1e-9), O("physics", O("fieldMode", "envelope")))) })
                Assert.True(!x.Records[0].LossJ.TryGetValue("numerical", out double num2) || Math.Abs(num2) < 1e-6 * x.Input.TotalEnergyJ(), "envelope: no numerical residual");

            // (2) chi(2) optical rectification on a band that does not reach zero frequency: below-band light has its own entry
            double lam = 1.03e-6, T = 1e-12, Ae = Math.PI * 50e-6 * 50e-6 / 2;
            var sc = O("format", "ultrafast-system", "name", "rect", "materials", O("flat", FlatMaterial(0, 2.0)));
            sc.Set("elements", A(O("id", "x", "type", "bulk", "material", "flat", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", Ae),
                                   "timeResponse", O("kind", "chi2", "deffPmPerV", 2.0))));
            var r2 = Go(SystemDescription.FromJson(sc), Spec(Gauss(lam, T, 1e-6), O("physics", O("fieldMode", "carrier", "raman", false), "grid", O("n", 2048, "windowS", 20e-12))));
            var g2 = r2.Output.Grid;
            Assert.Greater(g2.OmegaCenter - g2.N / 2 * g2.DOmega, 0.0, "the band does not reach zero frequency");
            var l2 = r2.Records[0].LossJ;
            Assert.True(l2.TryGetValue("low frequencies (out of band)", out double low) && low > 0, "rectified light below the band is booked as low frequencies");
            l2.TryGetValue("harmonics (out of band)", out double harm);
            Assert.Close(r2.Input.TotalEnergyJ() - r2.Output.TotalEnergyJ(), low + harm, 1e-3, 1e-18, "energy closes with both entries");

            // (3) the third-harmonic note: 3 w0 above the band but the harmonic's lower edge (3 x the lowest input frequency) inside it
            var s3 = Sys(O("id", "f", "type", "fiber", "lengthM", 1e-3, "betas", A(0.0), "gamma", 1e-3, "raman", "none"));
            var r3 = Go(s3, Spec(Gauss(2e-6, 10e-15, 1e-12), O("physics", O("fieldMode", "carrier"), "grid", O("n", 512, "windowS", 1e-12, "minPointsPerFwhm", 5, "spectralMargin", 1.0))));
            var g3 = r3.Input.Grid; double top = g3.OmegaCenter + g3.N / 2 * g3.DOmega;
            Assert.Greater(3 * g3.OmegaCenter, top, "3 w0 lies above the band");
            Assert.True(r3.Records[0].Notes.Any(x => x.StartsWith("the third harmonic") && x.Contains("carrier is above the band")), "the note sees the harmonic's band");
        }
    }
}
