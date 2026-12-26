// BeamIntegratedTests.cs -- time-domain readings integrated over the beam (Transverse/BeamIntegrated.cs).
//
// The field is E(r, t) = IFFT_w[A(w) P(r, w)] with sum_m w_m |P_m|^2 = 1. A detector that takes the whole beam reads
// P(t) = sum_m w_m |E_m(t)|^2; an autocorrelator with equal arms reads sum_m w_m int I_m(t) I_m(t - tau) dt. A real measurement collimates
// and steers the beam first, which removes a delay quadratic and linear in position.
//
// Fields built by hand have closed forms: a Gaussian pulse of FWHM tau0 given the GDD phi2 has the FWHM
// tau = tau0 sqrt(1 + (4 ln2 phi2 / tau0^2)^2) and the same energy (Siegman, Lasers, 1986, ch. 9); the autocorrelation of a Gaussian
// intensity of FWHM tau has the FWHM sqrt2 tau (Trebino, Frequency-Resolved Optical Gating, 2000, ch. 4).
// Main class: BeamIntegratedTests.

using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Instruments;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Beam-integrated time-domain readings")]
    public class BeamIntegratedTests
    {
        private const double Lam = 1030e-9, W0 = 2e-3, Tau0 = 100e-15, P0 = 1e6, Phi2AtW = 2000e-30;
        private static readonly double Ln2 = Math.Log(2);

        private static PulseField Pulse(TransverseProfile prof, double tau, int n = 4096, double dt = 2e-15)
        {
            var g = FrequencyGrid.Create(n, dt, W(Lam));
            var a = new Complex[n];
            for (int i = 0; i < n; i++) a[i] = Math.Sqrt(P0) * Math.Exp(-2 * Ln2 * g.Time[i] * g.Time[i] / (tau * tau));
            return new PulseField(g, SpectralTransform.TimeToFreq(a), new Complex[n]) { Profile = prof };
        }

        /// <summary>Gaussian beam of 1/e^2 radius w with the unit norm of a profile.</summary>
        private static double[] Gaussian(ITransverseBasis b, double w)
        {
            var g = Enumerable.Range(0, b.M).Select(m => Math.Exp(-(b.Kind == "radial" ? b.Radius[m] * b.Radius[m] : b.X[m] * b.X[m] + b.Y[m] * b.Y[m]) / (w * w))).ToArray();
            double s = 0; for (int m = 0; m < b.M; m++) s += b.Weights[m] * g[m] * g[m];
            return g.Select(v => v / Math.Sqrt(s)).ToArray();
        }

        private static TransverseProfile Profile(ITransverseBasis b, int nf, double halfRange, Func<int, double, Complex> p)
        {
            double w0 = W(Lam);
            var om = Enumerable.Range(0, nf).Select(f => w0 + halfRange * (2.0 * f / (nf - 1) - 1)).ToArray();
            var data = new Complex[b.M * nf];
            for (int m = 0; m < b.M; m++) for (int f = 0; f < nf; f++) data[m * nf + f] = p(m, om[f]);
            return new TransverseProfile(b, om, data, "test");
        }

        private static double Phi2(ITransverseBasis b, int m) => Phi2AtW * b.Radius[m] * b.Radius[m] / (W0 * W0);
        private static double TauAt(double phi2) => Tau0 * Math.Sqrt(1 + Math.Pow(4 * Ln2 * phi2 / (Tau0 * Tau0), 2));

        /// <summary>A beam whose GDD grows as r^2: each point is a chirped Gaussian pulse.</summary>
        private static PulseField ChirpedAcrossTheBeam(out RadialBasis b, out double[] g)
        {
            var basis = new RadialBasis(64, 4 * W0); var shape = Gaussian(basis, W0); double w0 = W(Lam);
            var prof = Profile(basis, 401, 1e14, (m, w) => Complex.FromPolarCoordinates(shape[m], 0.5 * Phi2(basis, m) * (w - w0) * (w - w0)));
            b = basis; g = shape;
            return Pulse(prof, Tau0);
        }

        private static double[] ClosedPower(PulseField p, RadialBasis b, double[] g)
        {
            var r = new double[p.Grid.N];
            for (int m = 0; m < b.M; m++)
            {
                double tau = TauAt(Phi2(b, m)), amp = P0 * b.Weights[m] * g[m] * g[m] * Tau0 / tau;
                for (int i = 0; i < r.Length; i++) r[i] += amp * Math.Exp(-4 * Ln2 * p.Grid.Time[i] * p.Grid.Time[i] / (tau * tau));
            }
            return r;
        }

        private static double MaxDifference(double[] a, double[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Max();

        private static InstrumentOutput Measure(IInstrument inst, PulseField p, JsonObject spec)
        {
            var o = new InstrumentOutput { Name = "i", Kind = inst.Kind, Location = "end" };
            inst.Measure(new InstrumentContext { Pulse = p, Location = "end", Spec = spec }, o);
            return o;
        }

        private static double[] Array(InstrumentOutput o, string name) => o.Arrays.First(a => a.Name == "i_" + name).Data;

        [Test(Category = "instruments", Reference = "GDD phi2(r) across the beam on a Gaussian pulse: P(t) = sum_m w_m g_m^2 P0 (tau0 / tau_m) exp(-4 ln2 t^2 / tau_m^2)", Tolerance = "1e-3 of the peak (the profile is stored at 401 frequencies; the phase error between them is below 1e-4 rad)")]
        public void BeamPower_GddVaryingAcrossTheBeam_IsTheSumOfTheChirpedPulses()
        {
            var p = ChirpedAcrossTheBeam(out var b, out var g);
            var exact = ClosedPower(p, b, g);
            Assert.Less(MaxDifference(PulseMetrics.BeamPower(p), exact) / exact.Max(), 1e-3, "beam-integrated power against the closed form");
            var s = PulseMetrics.Summarize(p);
            Assert.Close(PulseMetrics.Fwhm(p.Grid.Time, exact), s.FwhmS, 1e-3, 0, "FWHM of the summary");
            Assert.Close(exact.Max(), s.PeakPowerW, 1e-3, 0, "peak power of the summary");
            Assert.Greater(s.FwhmS, 1.04 * PulseMetrics.Fwhm(p.Grid.Time, PulseMetrics.TemporalPower(p)), "the collapsed field reads shorter, so the test can tell");
        }

        [Test(Category = "instruments", Reference = "a beam with 1e-6 of its energy 3 ps late (a floor such as the sampled profile leaves): the resampling window of the traces stays that of the pulse", Tolerance = "exact (the same window and number of points)")]
        public void TraceWindow_WeakFloorFarFromThePulse_IsNotWidened()
        {
            var basis = new RadialBasis(32, 4 * W0); var shape = Gaussian(basis, W0); double w0 = W(Lam);
            var prof = Profile(basis, 801, 1e14, (m, w) => m == 0 ? shape[m] + Complex.FromPolarCoordinates(1e-3 / Math.Sqrt(basis.Weights[m]), -3e-12 * (w - w0)) : (Complex)shape[m]);
            var p = Pulse(prof, Tau0, 8192);
            var plain = Pulse(null, Tau0, 8192);
            var a = Tools.Compact(p, 512, out _); var c = Tools.Compact(plain, 512, out _);
            Assert.Equal(c.Grid.N, a.Grid.N, "points of the window");
            Assert.Close(c.Grid.DTime, a.Grid.DTime, 1e-12, 0, "time step of the window");
        }

        [Test(Category = "instruments", Reference = "one frequency bin: E(r, t) = A exp(-i w t) P(r, w), so sum_m w_m |E_m|^2 = |A|^2 whatever the profile does between frequencies", Tolerance = "exact (the collapsed field is read)")]
        public void ContinuousWave_ReadsTheCollapsedField()
        {
            var chirped = ChirpedAcrossTheBeam(out _, out _);
            var spectrum = new Complex[chirped.Grid.N];
            spectrum[chirped.Grid.N / 2] = 1;
            var cw = new PulseField(chirped.Grid, spectrum, new Complex[chirped.Grid.N]) { Profile = chirped.Profile };
            Assert.True(BeamIntegrated.For(cw, out var note) == null && note == null, "no beam integration for a continuous wave");
            Assert.Less(MaxDifference(PulseMetrics.BeamPower(cw), PulseMetrics.TemporalPower(cw)), 1e-300, "the collapsed power");
        }

        private static double[] ClosedAutocorrelation(double[] tau, RadialBasis b, double[] g)
        {
            var r = new double[tau.Length];
            for (int m = 0; m < b.M; m++)
            {
                double tm = TauAt(Phi2(b, m)), amp = b.Weights[m] * Math.Pow(g[m], 4) / tm;
                for (int i = 0; i < r.Length; i++) r[i] += amp * Math.Exp(-2 * Ln2 * tau[i] * tau[i] / (tm * tm));
            }
            double mx = r.Max();
            return r.Select(v => v / mx).ToArray();
        }

        [Test(Category = "instruments", Reference = "intensity autocorrelation of the same beam: every point a Gaussian of FWHM sqrt2 tau_m, weight w_m g_m^4 / tau_m", Tolerance = "0.5 % of the peak (linear resampling onto the trace grid)")]
        public void Autocorrelator_GddVaryingAcrossTheBeam_IsTheSumOfThePointTraces()
        {
            var p = ChirpedAcrossTheBeam(out var b, out var g);
            var o = Measure(new Autocorrelator(), p, O());
            var tau = Array(o, "delay_s"); var ac = Array(o, "signal");
            var exact = ClosedAutocorrelation(tau, b, g);
            Assert.Less(MaxDifference(ac, exact), 5e-3, "autocorrelation against the closed form");
            Assert.Close(PulseMetrics.Fwhm(tau, exact), o.Values.GetDouble("acFwhmS", 0), 5e-3, 0, "autocorrelation FWHM");
        }

        [Test(Category = "instruments", Reference = "the same beam on every other diagnostic: the SHG-FROG delay marginal and the autocorrelation with a very wide SHG acceptance are the intensity autocorrelation; the fringe-resolved autocorrelation keeps 8:1 (every point has it); the d-scan FWHM at zero GDD is that of the beam-integrated power", Tolerance = "1 % to 2 % (trace grids of 256 to 512 points)")]
        public void OtherDiagnostics_GddVaryingAcrossTheBeam_SumOverTheBeam()
        {
            var p = ChirpedAcrossTheBeam(out var b, out var g);
            var frog = Measure(new Frog(), p, O("points", 512));
            var exact = ClosedAutocorrelation(Array(frog, "delay_s"), b, g);
            var marginal = Array(frog, "delay_marginal"); double mx = marginal.Max();
            Assert.Less(MaxDifference(marginal.Select(v => v / mx).ToArray(), exact), 0.01, "FROG delay marginal");
            var wide = Measure(new Autocorrelator(), p, O("shgAcceptanceFwhmM", 1e-6));
            Assert.Less(MaxDifference(Array(wide, "signal"), ClosedAutocorrelation(Array(wide, "delay_s"), b, g)), 0.01, "finite-acceptance autocorrelation");
            var iac = Measure(new Autocorrelator(), p, O("type", "interferometric", "rangeS", 600e-15, "points", 20001));
            Assert.Close(8, iac.Values.GetDouble("peakToBackground", 0), 0.02, 0, "interferometric peak to background");
            var scan = Measure(new DScan(), p, O("gddRangeS2", new[] { -1000e-30, 1000e-30 }, "steps", 3));
            double fw = PulseMetrics.Fwhm(p.Grid.Time, ClosedPower(p, b, g));
            Assert.Close(fw, Array(scan, "fwhm_s")[1], 0.01, 0, "d-scan FWHM at zero GDD");
        }

        private static double[] UncorrectedPower(PulseField p)
        {
            var prof = p.Profile; int n = p.Grid.N; var P = prof.At(p.Grid.OmegaAbsolute); var r = new double[n];
            for (int m = 0; m < prof.Basis.M; m++)
            {
                var e = new Complex[n];
                for (int i = 0; i < n; i++) e[i] = p.Ax[i] * P[m * n + i];
                SpectralTransform.FreqToTimeInPlace(e);
                for (int i = 0; i < n; i++) r[i] += prof.Basis.Weights[m] * (e[i].Real * e[i].Real + e[i].Imaginary * e[i].Imaginary);
            }
            return r;
        }

        private static void AssertCollimated(PulseField p, string what)
        {
            var collapsed = PulseMetrics.TemporalPower(p);
            double fw = PulseMetrics.Fwhm(p.Grid.Time, collapsed);
            Assert.Greater(PulseMetrics.Fwhm(p.Grid.Time, UncorrectedPower(p)), 1.03 * fw, what + ": without collimating the pulse reads longer");
            Assert.Close(fw, PulseMetrics.Fwhm(p.Grid.Time, PulseMetrics.BeamPower(p)), 1e-9, 0, what + ": collimated, the FWHM is that of the collapsed field");
        }

        [Test(Category = "instruments", Reference = "a spherical wavefront, phase omega r^2 / 2 c R with R = 0.5 m and w = 2 mm, delays the point r by r^2 / 2 c R (13 fs at r = w): collimation removes it", Tolerance = "1e-9 (the removal is exact for this phase)")]
        public void BeamPower_SphericalWavefront_IsRemoved()
        {
            var b = new RadialBasis(96, 2 * W0); var g = Gaussian(b, W0);
            var prof = Profile(b, 48, 2e14, (m, w) => Complex.FromPolarCoordinates(g[m], w * b.Radius[m] * b.Radius[m] / (2 * C * 0.5)));
            AssertCollimated(Pulse(prof, 30e-15), "curvature");
        }

        [Test(Category = "instruments", Reference = "a wavefront tilt of 2 mrad on a w = 1.5 mm beam delays x = w by 10 fs: steering removes it", Tolerance = "1e-9")]
        public void BeamPower_TiltedWavefront_IsRemoved()
        {
            var b = new CartesianBasis(48, 48, 4e-3, 4e-3); var g = Gaussian(b, 1.5e-3);
            var prof = Profile(b, 48, 2e14, (m, w) => Complex.FromPolarCoordinates(g[m], w * b.X[m] * 2e-3 / C));
            AssertCollimated(Pulse(prof, 30e-15), "tilt");
        }

        [Test(Category = "instruments", Reference = "a profile that does not change with frequency is separable: E(r, t) = g(r) A(t)", Tolerance = "bit for bit")]
        public void BeamPower_SeparableProfile_IsTheCollapsedPowerBitForBit()
        {
            var b = new RadialBasis(32, 4 * W0); var g = Gaussian(b, W0);
            var p = Pulse(Profile(b, 48, 1e14, (m, w) => g[m]), Tau0);
            var a = PulseMetrics.BeamPower(p); var c = PulseMetrics.TemporalPower(p);
            for (int i = 0; i < a.Length; i++) Assert.True(a[i] == c[i], "sample " + i);
        }

        [Test(Category = "instruments", Reference = "identities: the temporal Strehl ratio is at most 1 (triangle inequality), int P dt is the pulse energy, and the modes carry the power of the points", Tolerance = "1e-6")]
        public void BeamPower_StrehlEnergyAndModes_AreConsistent()
        {
            var p = ChirpedAcrossTheBeam(out _, out _);
            var s = PulseMetrics.Summarize(p); var power = PulseMetrics.BeamPower(p);
            Assert.Less(s.TemporalStrehl, 1.0, "temporal Strehl ratio");
            Assert.Close(p.TotalEnergyJ(), power.Sum() * p.Grid.DTime, 1e-6, 0, "energy");
            var beam = BeamIntegrated.For(p, out var note);
            Assert.True(beam != null && note == null, "this profile needs the correction");
            var points = beam.Points(p, int.MaxValue);
            var sum = new double[p.Grid.N]; var x = new Complex[p.Grid.N]; var y = new Complex[p.Grid.N];
            for (int k = 0; k < points.Count; k++)
            {
                points.Spectrum(k, 1, x, y);
                var t = SpectralTransform.FreqToTime(x);
                for (int i = 0; i < sum.Length; i++) sum[i] += t[i].Real * t[i].Real + t[i].Imaginary * t[i].Imaginary;
            }
            Assert.Less(MaxDifference(sum, power) / power.Max(), 1e-6, "points against modes");
        }

        [Test(Category = "instruments", Reference = "light at a carrier the profile does not cover (another harmonic): the profile says nothing there, so the reading stays on the collapsed field and says so", Tolerance = "bit for bit")]
        public void BeamPower_SpectrumOutsideTheProfile_UsesTheCollapsedField()
        {
            var p = ChirpedAcrossTheBeam(out _, out _);
            var far = new TransverseProfile(p.Profile.Basis, p.Profile.Omega.Select(w => 2 * w).ToArray(), p.Profile.Data, "test");
            var q = new PulseField(p.Grid, p.Ax, p.Ay) { Profile = far };
            Assert.True(BeamIntegrated.For(q, out var note) == null && note != null, "no correction, with a note");
            Assert.True(PulseMetrics.BeamPower(q).SequenceEqual(PulseMetrics.TemporalPower(q)), "collapsed power");
        }

        private static JsonObject Slab(int samples = 48) => O("id", "slab", "type", "bulk", "material", "FusedSilica", "lengthM", 4e-3, "beam", O("kind", "gaussian", "w0M", 100e-6),
            "transverse", O("model", "radial", "points", 96, "radiusM", 0.45e-3, "spectralSamples", samples));

        private static RunResult SlabRun(JsonObject instrument, params JsonObject[] after)
        {
            var els = new System.Collections.Generic.List<JsonObject> { Slab() }; els.AddRange(after);
            var r = Go(Sys(els.ToArray()), Spec(Gauss(Lam, 180e-15, 12e-6), O("instruments", A(instrument))));
            Assert.Equal(1, r.Instruments.Count, "instruments: " + string.Join("; ", r.Warnings));
            return r;
        }

        [Test(Category = "instruments", Reference = "convergence in the number of stored frequencies: the radial SPM slab at -1000 fs^2 reads the same FWHM with 48 and 192 samples", Tolerance = "1 %")]
        public void BeamPower_AfterRadialSpm_ConvergesWithTheSpectralSamples()
        {
            double Width(int samples)
            {
                var r = Go(Sys(Slab(samples), O("id", "c", "type", "dispersion", "gddFs2", -1000.0)), Spec(Gauss(Lam, 180e-15, 12e-6), O()));
                return r.Records.Last().Out.FwhmS;
            }
            Assert.Close(Width(192), Width(48), 0.01, 0, "FWHM, 48 against 192 samples");
        }

        [Test(Category = "instruments", Reference = "a profile made before an element that reshapes the spectrum independently of it is not used: the collapsed field is read, with a note", Tolerance = "exact")]
        public void StaleProfile_ReadsTheCollapsedFieldAndSaysSo()
        {
            var p = ChirpedAcrossTheBeam(out _, out _);
            var prof = p.Profile.Clone(); prof.Stale = "a test element";
            var q = new PulseField(p.Grid, p.Ax, p.Ay) { Profile = prof };
            Assert.True(BeamIntegrated.For(q, out var note) == null && note.Contains("a test element"), "no correction, with the reason");
        }

        [Test(Category = "instruments", Reference = "1-D elements after a spatial one: weak ones keep the beam reading, more than 1 rad of B-integral does not", Tolerance = "exact")]
        public void StaleProfile_AfterStrongOneDimensionalSpm()
        {
            bool Integrated(double lengthM)
            {
                var r = Go(Sys(Slab(), O("id", "d", "type", "bulk", "material", "FusedSilica", "lengthM", lengthM, "beam", O("kind", "gaussian", "w0M", 100e-6))),
                    Spec(Gauss(Lam, 180e-15, 12e-6), O()));
                return BeamIntegrated.For(r.Output, out _) != null;
            }
            Assert.True(Integrated(1e-5), "a thin 1-D plate keeps the beam reading");
            Assert.True(!Integrated(4e-3), "4 mm of 1-D SPM (more than 1 rad) drops it");
        }

        /// <summary>FWHM of int I(r, t) 2 pi r dr from a spaceTime reading (radius from 0, the axis holding the innermost value).</summary>
        private static double IntegratedSpaceTimeFwhm(InstrumentOutput o)
        {
            var r = Array(o, "position_m"); var t = Array(o, "time_s"); var it = Array(o, "intensity_w_m2");
            int R = r.Length, n = t.Length; var p = new double[n];
            for (int i = 0; i < n; i++)
                for (int m = 0; m + 1 < R; m++) p[i] += Math.PI * (r[m] * it[m * n + i] + r[m + 1] * it[(m + 1) * n + i]) * (r[m + 1] - r[m]);
            return PulseMetrics.Fwhm(t, p);
        }

        [Test(Category = "instruments", Reference = "4 mm of fused silica, 12 uJ, 180 fs, w0 = 100 um (B about 3): the FWHM after a GDD is that of the direct integral of spaceTime's intensity over the beam, not that of the collapsed field", Tolerance = "2 % (the map is not collimated: the exit Kerr lens is about 3 fs)")]
        public void Compressor_AfterRadialSpm_AgreesWithTheIntegralOverTheBeam()
        {
            var comp = SlabRun(O("kind", "compressor", "name", "i", "at", "slab", "optimizeTod", false)).Instruments[0].Values;
            double gddFs2 = comp.GetDouble("compressorGddS2", 0) * 1e30;
            var map = O("kind", "spaceTime", "name", "i", "at", "c", "points", 4096, "maxRadiusM", 1.0);
            var atBest = SlabRun(map, O("id", "c", "type", "dispersion", "gddFs2", gddFs2));
            Assert.Close(IntegratedSpaceTimeFwhm(atBest.Instruments[0]), comp.GetDouble("compressedFwhmS", 0), 0.02, 0, "compressed FWHM against the integral over the beam");
            var fixedGdd = SlabRun(map, O("id", "c", "type", "dispersion", "gddFs2", -1000.0));
            var g = fixedGdd.Output.Grid;
            double beam = PulseMetrics.Fwhm(g.Time, PulseMetrics.BeamPower(fixedGdd.Output)), collapsed = PulseMetrics.Fwhm(g.Time, PulseMetrics.TemporalPower(fixedGdd.Output));
            Assert.Close(IntegratedSpaceTimeFwhm(fixedGdd.Instruments[0]), beam, 0.02, 0, "FWHM at -1000 fs^2 against the integral over the beam");
            Assert.Greater(collapsed, 1.3 * beam, "the collapsed field (" + (collapsed * 1e15).ToString("G4") + " fs) differs from the beam (" + (beam * 1e15).ToString("G4") + " fs)");
            Assert.Close(beam, fixedGdd.Instruments[0].Values.GetDouble("beamIntegratedFwhmS", 0), 0.01, 0, "spaceTime's own beam-integrated FWHM");
            Assert.Close(beam, fixedGdd.Records.Last().Out.FwhmS, 1e-9, 0, "element record");
        }
    }
}
