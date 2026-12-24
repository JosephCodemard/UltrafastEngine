// SfaTests.cs -- the strong-field-approximation (Lewenstein) single-atom dipole kernel, Physics/Sfa.cs.
//
// Field: 800 nm, a 10-cycle flat top with 2-cycle sin^2 ramps and 2 cycles of zeros on each side, dt = T / 1100 (0.1 a.u.;
// the cut-off moves by < 0.01 order at dt = 0.05 a.u. and with 6 cycles of padding). Argon-like Ip = 15.76 eV, hydrogen-like
// dipole, default gate (open for 0.5 cycle of excursion, sin^2 to 0 at 0.75 cycle), no depletion.
//
// Cut-off definition (fixed before the runs, SfaDipole.CutoffKnee): the peak of |x(w)|^2 w^4 in [q - 1, q + 1] for each odd order q;
// the plateau level is the geometric mean of those peaks for 13 <= q <= 0.8 (Ip + 3.17 Up) / hbar w; the fall is the straight line
// fitted to log(peak) against q over the odd orders from the first one below 10 % of the plateau down to 1e-5 of it; the cut-off is
// the KNEE, where that line meets the plateau level. Up [eV] = 9.337e-14 I [W/cm^2] lambda[um]^2.
//
// Gate: the knee lies within 2.0 orders of (3.17 Up + 1.32 Ip) / hbar w, the SFA's own quantum-corrected law (Lewenstein et al. 1994
// F(0) = 1.32, as quoted by Pisanty, Ciappina and Lewenstein, J. Phys. Photonics 2, 034013 (2020), Eqs. (50)-(51)), and the shift
// between 1e14 and 2e14 W/cm^2 agrees with 3.17 dUp / hbar w within 1 order.
// Measured (dt = 0.1 a.u.): 1e14 W/cm^2: Up = 5.976 eV, classical (Ip + 3.17 Up) / hbar w = 22.39, quantum law 25.65, knee 26.92
// (+1.3); 2e14: Up = 11.952 eV, classical 34.62, law 37.87, knee 38.49 (+0.6). The knee shift is 11.57 orders (law 12.22). The
// older definition (1 % of the plateau, SfaDipole.CutoffHarmonic) gives 30.10 and 42.59, which sits about 2 decades down the fall
// and is not used as a gate.
//
// Depletion (H3) and the Luna.jl example (H4): argon, 800 nm, 30 fs Gaussian, 3e18 W/m^2 (= 3e14 W/cm^2, Up = 17.93 eV), ADK
// depletion (final ground-state amplitude 0.30). Knee 46.75 undepleted, 46.15 depleted; Luna's dashed line Ip + 3.17 Up = 46.84 (gated).
// The Luna shape test (LunaGaussExample_...) checks shape only (plateau, knee, ordering): Luna's amplitude is the population exp(-int W) (exponent 1
// reproduces it, GroundStateAmplitude_ConstantRate...), ours the amplitude exp(-int W / 2), so absolute levels differ by design.
// The knee of this Gaussian lies 3.3 orders below the SFA quantum law (3.17 Up + 1.32 Ip) / hbar w = 50.09, while flat tops agree with it to
// +1.3 / +0.6. Cause (gated, GaussianPulse_KneeIsTheHalfCycleSumOfFlatTops): the pulse's spectrum is the sum over its half-cycles of flat-top
// spectra at their own crest intensities (1.6 orders, band energies), and the lines of a pulse are broadened, which lowers their peaks (1.7 orders).
// Its closeness to Ip + 3.17 Up (0.1 order) is a coincidence of these two effects.
using System;
using System.Linq;
using UltrafastEngine.Instruments;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("High harmonics (SFA)")]
    public class SfaTests
    {
        const double Lambda = 800e-9, Ip = 15.76;
        static readonly double Dt = Lambda / 2.99792458e8 / 1100;   // T / 1100 = 0.1003 a.u.

        static double FieldOf(double iWPerCm2) => Math.Sqrt(2 * iWPerCm2 * 1e4 / (2.99792458e8 * 8.8541878128e-12));

        /// <summary>E0 cos(w t) under a flat top with sin^2 ramps, zero padding on both sides.</summary>
        static double[] FlatTop(double e0, double rampCycles = 2, double flatCycles = 10, double padCycles = 2)
        {
            double t0 = Lambda / 2.99792458e8, w = 2 * Math.PI / t0, end = 2 * rampCycles + flatCycles;
            int n = (int)Math.Round((2 * padCycles + end) * t0 / Dt);
            var e = new double[n];
            for (int i = 0; i < n; i++)
            {
                double c = i * Dt / t0 - padCycles, env;
                if (c < 0 || c > end) env = 0;
                else if (c < rampCycles) env = Math.Pow(Math.Sin(0.5 * Math.PI * c / rampCycles), 2);
                else if (c > rampCycles + flatCycles) env = Math.Pow(Math.Sin(0.5 * Math.PI * (end - c) / rampCycles), 2);
                else env = 1;
                e[i] = e0 * env * Math.Cos(w * i * Dt);
            }
            return e;
        }

        /// <summary>E = -dA/dt with A = (E0 / w) env(t) sin(w t): the vector potential has no drift (no net momentum kick).</summary>
        static double[] FlatTopFromVectorPotential(double e0, double rampCycles = 2, double flatCycles = 10, double padCycles = 2)
        {
            double t0 = Lambda / 2.99792458e8, w = 2 * Math.PI / t0, end = 2 * rampCycles + flatCycles;
            int n = (int)Math.Round((2 * padCycles + end) * t0 / Dt);
            var e = new double[n];
            for (int i = 0; i < n; i++)
            {
                double c = i * Dt / t0 - padCycles, env, denv;
                if (c < 0 || c > end) { env = 0; denv = 0; }
                else if (c < rampCycles) { double ph = 0.5 * Math.PI * c / rampCycles; env = Math.Pow(Math.Sin(ph), 2); denv = Math.Sin(2 * ph) * 0.5 * Math.PI / rampCycles / t0; }
                else if (c > rampCycles + flatCycles) { double ph = 0.5 * Math.PI * (end - c) / rampCycles; env = Math.Pow(Math.Sin(ph), 2); denv = -Math.Sin(2 * ph) * 0.5 * Math.PI / rampCycles / t0; }
                else { env = 1; denv = 0; }
                double t = i * Dt;
                e[i] = -(e0 / w) * (denv * Math.Sin(w * t) + env * w * Math.Cos(w * t));
            }
            return e;
        }

        static SfaResult Run(double[] e, double[] amplitude = null)
            => SfaDipole.Compute(e, Dt, Ip, new SfaOptions { CentralWavelengthM = Lambda, GroundStateAmplitude = amplitude });

        /// <summary>|x(q w0)|^2 (q w0)^4 by a direct sum at the exact harmonic frequency.</summary>
        static double AtOrder(SfaResult r, double q)
        {
            double w = q * r.CarrierAngularFrequencyRadPerS, re = 0, im = 0;
            for (int n = 0; n < r.TimeS.Length; n++) { double ph = w * r.TimeS[n]; re += r.PositionM[n] * Math.Cos(ph); im += r.PositionM[n] * Math.Sin(ph); }
            return (re * re + im * im) * Dt * Dt * w * w * w * w;
        }

        [Test(Reference = "Up [eV] = 9.337e-14 I [W/cm^2] lambda[um]^2", Tolerance = "1e-3")]
        public void PonderomotiveEnergy_MatchesTheStandardFormula()
        {
            foreach (double i in new[] { 1e14, 2e14 })
                Assert.Close(9.337e-14 * i * 0.64, SfaDipole.PonderomotiveEnergyEv(FieldOf(i), 2 * Math.PI * 2.99792458e8 / Lambda), 1e-3, 0, $"Up at {i:E0} W/cm^2");
        }

        [Test(Reference = "cut-off law Ip + 3.17 Up: Corkum, PRL 71, 1994 (1993); Lewenstein et al., PRA 49, 2117 (1994)", Tolerance = "1 harmonic order")]
        public void Cutoff_Argon800nm_MovesWithIntensityBy317UpOverHbarOmega()
        {
            double hw = SfaDipole.HarmonicEnergyEv(1, Lambda), w0 = 2 * Math.PI * 2.99792458e8 / Lambda;
            var cut = new double[2]; var up = new double[2];
            for (int k = 0; k < 2; k++)
            {
                double i = (k + 1) * 1e14;
                up[k] = SfaDipole.PonderomotiveEnergyEv(FieldOf(i), w0);
                double classical = SfaDipole.ClassicalCutoffEv(Ip, up[k]) / hw, quantum = (3.17 * up[k] + 1.32 * Ip) / hw;
                var r = Run(FlatTop(FieldOf(i)));
                cut[k] = SfaDipole.CutoffKnee(r, 13, 0.8 * classical);
                Assert.Close(quantum, cut[k], 0, 2.0, $"knee at {i:E0} W/cm^2 against (3.17 Up + 1.32 Ip) / hbar w");
            }
            Assert.Close(3.17 * (up[1] - up[0]) / hw, cut[1] - cut[0], 0, 1.0, "cut-off shift from 1e14 to 2e14 W/cm^2 (orders)");
        }

        [Test(Reference = "symmetry of the Lewenstein integral: E -> -E gives x -> -x", Tolerance = "exact")]
        public void Dipole_ReversedField_FlipsSign()
        {
            var e = FlatTop(FieldOf(1e14));
            var x1 = Run(e).PositionM; var x2 = Run(e.Select(v => -v).ToArray()).PositionM;
            double peak = x1.Max(Math.Abs);
            Assert.Greater(peak, 0, "dipole is non-zero");
            for (int i = 0; i < x1.Length; i++) Assert.Close(-x1[i], x2[i], 0, 1e-14 * peak, "x(-E) = -x(E)");
        }

        [Test(Reference = "half-wave symmetry E(t + T/2) = -E(t) gives x(t + T/2) = -x(t) and odd harmonics only", Tolerance = "1e-10; 1e-3")]
        public void FlatTop10Cycles_OddHarmonicsOnly()
        {
            var r = Run(FlatTopFromVectorPotential(FieldOf(1e14)));
            // pointwise: on the flat top, more than one cycle (> gate length) after the ramp, x(t + T/2) = -x(t); measured 1e-13
            int half = 550, from = 5 * 1100, to = (int)(13.5 * 1100) - half; double peak = 0, err = 0;
            for (int k = from; k < to; k++) { peak = Math.Max(peak, Math.Abs(r.PositionM[k])); err = Math.Max(err, Math.Abs(r.PositionM[k] + r.PositionM[k + half])); }
            Assert.Less(err / peak, 1e-10, "half-cycle antisymmetry of x(t) on the flat top");
            // spectrum at the exact harmonic frequencies 3 ... 22 (up to Ip + 3.17 Up); the ramps leave 4.7e-4 (measured)
            double odd = 0, even = 0;
            for (int q = 3; q <= 22; q++) { double s = AtOrder(r, q); if (q % 2 == 1) odd = Math.Max(odd, s); else even = Math.Max(even, s); }
            Assert.Less(even / odd, 1e-3, "largest even harmonic over largest odd harmonic");
        }

        [Test(Reference = "the integrand is multiplied by a(t) a(t - tau): a constant amplitude c scales x by c^2", Tolerance = "1e-12")]
        public void GroundStateAmplitude_ConstantScalesTheDipoleByItsSquare()
        {
            var e = FlatTop(FieldOf(1e14));
            var x1 = Run(e).PositionM; var x2 = Run(e, Enumerable.Repeat(0.6, e.Length).ToArray()).PositionM;
            double peak = x1.Max(Math.Abs);
            for (int i = 0; i < x1.Length; i++) Assert.Close(0.36 * x1[i], x2[i], 0, 1e-12 * peak, "a = 0.6");
            Assert.Throws<ArgumentException>(() => Run(e, new double[3]), "an amplitude array of the wrong length is refused");
        }

        [Test(Reference = "constant rate W: ground-state amplitude a(t) = exp(-W t / 2), population exp(-W t)", Tolerance = "1e-9")]
        public void GroundStateAmplitude_ConstantRate_IsExponentialHalfRate()
        {
            const double w = 3.0e13;   // 1/s
            var e = FlatTop(FieldOf(1e14));
            var a = SfaDipole.GroundStateAmplitudeFromRate(e, Dt, new ConstantRate(w));
            var pop = SfaDipole.GroundStateAmplitudeFromRate(e, Dt, new ConstantRate(w), 1.0);
            for (int i = 0; i < e.Length; i += 97)
            {
                Assert.Close(Math.Exp(-0.5 * w * i * Dt), a[i], 1e-9, 0, "a(t)");
                Assert.Close(Math.Exp(-w * i * Dt), pop[i], 1e-9, 0, "Luna population convention");
            }
        }

        [Test(Reference = "depleted dipole = undepleted dipole x a(t) a(t - tau); for a constant amplitude the factor is a^2", Tolerance = "1e-12")]
        public void Depletion_FromTheEngineRate_LowersTheSpectrumAndConstantRateScalesBySquare()
        {
            var e = FlatTop(FieldOf(1e14));
            var rate = new AdkRate(Ip, 1, 1, 1);
            var amp = SfaDipole.GroundStateAmplitudeFromRate(e, Dt, rate);
            Assert.Less(amp[amp.Length - 1], 1.0, "the argon ground state is depleted at 1e14 W/cm^2");
            Assert.Greater(amp[amp.Length - 1], 0.0, "and not empty");
            for (int i = 1; i < amp.Length; i++) Assert.True(amp[i] <= amp[i - 1] + 1e-15, "a(t) never increases");
            double u = 0, d = 0;
            var x1 = Run(e).PositionM; var x2 = Run(e, amp).PositionM;
            for (int i = 0; i < x1.Length; i++) { u += x1[i] * x1[i]; d += x2[i] * x2[i]; }
            Assert.Less(d, u, "depleted energy in the dipole is below the undepleted one");
            // constant-rate: the field-independent a = exp(-W t / 2) is not constant, but a(t) a(t - tau) = a(t)^2 exp(W tau / 2): check the identity directly
            double w = 2.0e13; var ac = SfaDipole.GroundStateAmplitudeFromRate(e, Dt, new ConstantRate(w));
            Assert.Close(Math.Exp(-0.5 * w * 1000 * Dt) * Math.Exp(-0.5 * w * 900 * Dt), ac[1000] * ac[900], 1e-9, 0, "product a(t) a(t - tau)");
        }

        [Test(Reference = "constant rate W: x_dep(t) = int a(t) a(t - tau) d(t, tau) dtau with a(t) a(t - tau) = exp(-W t) exp(W tau / 2); for W tau_max << 1 the ratio x_dep / x_undep = exp(-W t) (1 + O(W tau_max / 2))", Tolerance = "W tau_max / 2 = 3e-6 relative (first order in the neglected exp(W tau / 2) factor), 1e-5 asserted")]
        public void Depletion_ConstantRate_DipoleRatioIsExpMinusWt()
        {
            const double w = 2.0e8;   // 1/s; tau_max = 3 cycles = 8 fs, so W tau_max / 2 = 8e-7
            var e = FlatTop(FieldOf(1e14));
            var a = SfaDipole.GroundStateAmplitudeFromRate(e, Dt, new ConstantRate(w));
            var xu = Run(e).PositionM; var xd = Run(e, a).PositionM;
            double peak = xu.Max(Math.Abs); int checkedPoints = 0;
            for (int i = 0; i < xu.Length; i++)
            {
                if (Math.Abs(xu[i]) < 0.05 * peak) continue;
                Assert.Close(Math.Exp(-w * i * Dt), xd[i] / xu[i], 1e-5, 0, $"ratio at sample {i}");
                checkedPoints++;
            }
            Assert.Greater(checkedPoints, 100, "enough points compared");
        }

        sealed class ConstantRate : IIonizationRate
        {
            readonly double _w;
            public ConstantRate(double w) { _w = w; }
            public string Description => "constant";
            public double Rate(double i) => _w;
            public double StaticRate(double f) => _w;
            public double EnergyJ => 0;
        }

        [Test(Reference = "Luna.jl examples/low_level_interface/SFA_gauss.jl: argon, 800 nm, 30 fs Gaussian, 3e18 W/m^2 (read 2026-12-21; units not stated by the source), depletion and gate on; harmonic plateau ending at Ip + 3.17 Up", Tolerance = "2 harmonic orders on the knee; shape qualitative")]
        public void LunaGaussExample_PlateauAndCutoff()
        {
            double hw = SfaDipole.HarmonicEnergyEv(1, Lambda), w0 = 2 * Math.PI * 2.99792458e8 / Lambda;
            double e0 = FieldOf(3e14), tau = 30e-15;
            int n = (int)Math.Round(120e-15 / Dt);
            var e = new double[n];
            for (int i = 0; i < n; i++) { double t = (i - n / 2) * Dt; e[i] = e0 * Math.Exp(-2 * Math.Log(2) * t * t / (tau * tau)) * Math.Cos(w0 * t); }
            double up = SfaDipole.PonderomotiveEnergyEv(e0, w0);
            double classical = SfaDipole.ClassicalCutoffEv(Ip, up) / hw, quantum = (3.17 * up + 1.32 * Ip) / hw;
            var undepleted = Run(e);
            var amp = SfaDipole.GroundStateAmplitudeFromRate(e, Dt, new AdkRate(Ip, 1, 1, 1));
            var depleted = Run(e, amp);
            double ku = SfaDipole.CutoffKnee(undepleted, 13, 0.8 * classical), kd = SfaDipole.CutoffKnee(depleted, 13, 0.8 * classical);
            // Luna's example marks Ip + 3.17 Up as the cut-off (dashed line): the knee agrees within 2 orders (measured 46.75 vs 46.84).
            Assert.Close(classical, ku, 0, 2.0, "undepleted knee against (Ip + 3.17 Up) / hbar w");
            Assert.Greater(ku, 13 + 10, "a plateau of at least 10 orders exists");
            Assert.True(!double.IsNaN(kd) && kd <= ku + 0.5, "depletion does not move the cut-off up (measured 46.15 vs 46.75)");
            double eu = undepleted.EmissionSpectrum.Sum(), ed = depleted.EmissionSpectrum.Sum();
            Assert.Less(ed, eu, "depleted emission is below the undepleted emission");
        }

        /// <summary>Why a Gaussian pulse's knee sits below the flat-top law (the session-6b finding: 3.3 orders below 3.17 Up + 1.32 Ip at 3e14 W/cm^2).
        /// A pulse emits harmonic q only in the half-cycles whose intensity reaches it, so its spectrum is, to a good approximation, the
        /// incoherent sum over its half-cycles of flat-top spectra at those half-cycles' intensities. The plateau therefore rolls off before the
        /// peak-intensity cut-off and the fitted fall starts earlier. Measured with band energies (not line peaks): Gaussian knee 26.10 / 26.13 /
        /// 26.14 (15 / 30 / 60 fs, 1e14 W/cm^2) and 48.43 / 48.47 / 48.47 (3e14), against 26.05 and 48.39 for the sum of flat tops at the
        /// crest intensities I0 exp(-4 ln 2 t_j^2 / tau^2), t_j = j T / 2, down to 0.1 I0. The shape does not depend on the duration (the time
        /// a pulse spends above any fraction of I0 scales with tau). The line peaks fall further, by 0.7 / 1.6 / 1.7 orders at 1e14 / 2e14 / 3e14
        /// against 0.04 for the flat top: the intensity-dependent dipole phase broadens the lines of a pulse (measured, not derived). Peak knees of
        /// the Gaussian: 25.40, 36.07, 46.75 against flat tops 26.92, 38.49, 50.35.</summary>
        [Test(Reference = "a pulse's harmonic spectrum is the sum over its half-cycles of the single-intensity (flat-top) spectra at their crest intensities (adiabatic, incoherent approximation): band-energy knee of a 15 fs Gaussian vs the sum of flat tops", Tolerance = "0.3 order (measured 0.05 and 0.04); duration dependence 0.1 order")]
        public void GaussianPulse_KneeIsTheHalfCycleSumOfFlatTops()
        {
            double hw = SfaDipole.HarmonicEnergyEv(1, Lambda), w0 = 2 * Math.PI * 2.99792458e8 / Lambda, T = Lambda / 2.99792458e8;
            foreach (double i0 in new[] { 1e14, 3e14 })
            {
                double tau = 15e-15, classical = SfaDipole.ClassicalCutoffEv(Ip, SfaDipole.PonderomotiveEnergyEv(FieldOf(i0), w0)) / hw;
                int maxOrder = (int)(classical + 25);
                var sum = new double[maxOrder + 2];
                for (int j = 0; ; j++)
                {
                    double t = j * T / 2, i = i0 * Math.Exp(-4 * Math.Log(2) * t * t / (tau * tau));
                    if (i < 0.1 * i0) break;
                    var bands = SfaDipole.OddHarmonicBandEnergies(Run(FlatTop(FieldOf(i))), maxOrder);
                    for (int q = 0; q < sum.Length; q++) sum[q] += (j == 0 ? 1 : 2) * bands[q];
                }
                double model = SfaDipole.CutoffKnee(sum, 13, 0.8 * classical);
                var knees = new[] { 15e-15, 30e-15 }.Select(d => SfaDipole.CutoffKnee(Run(Gaussian(FieldOf(i0), d)), 13, 0.8 * classical, bandEnergies: true)).ToArray();
                double peakKnee = SfaDipole.CutoffKnee(Run(Gaussian(FieldOf(i0), tau)), 13, 0.8 * classical);
                Console.WriteLine($"    {i0:E0} W/cm^2: half-cycle sum of flat tops {model:F2}; Gaussian band-energy knee {knees[0]:F2} (15 fs), {knees[1]:F2} (30 fs); Gaussian peak knee {peakKnee:F2}");
                Assert.Close(model, knees[0], 0, 0.3, "Gaussian band-energy knee against the half-cycle sum of flat tops at " + i0.ToString("E0"));
                Assert.Close(knees[0], knees[1], 0, 0.1, "knee does not depend on the duration at " + i0.ToString("E0"));
                Assert.Less(peakKnee, knees[0], "line peaks fall before the band energies (line broadening)");
            }
        }

        static double[] Gaussian(double e0, double tau)
        {
            double w0 = 2 * Math.PI * 2.99792458e8 / Lambda;
            int n = (int)Math.Round(4 * tau / Dt);
            var e = new double[n];
            for (int i = 0; i < n; i++) { double t = (i - n / 2) * Dt; e[i] = e0 * Math.Exp(-2 * Math.Log(2) * t * t / (tau * tau)) * Math.Cos(w0 * t); }
            return e;
        }

        [Test(Category = "instruments", Reference = "the instrument is the kernel on the instrument's own real field (same field, same options)", Tolerance = "1e-12 relative")]
        public void SfaSpectrumInstrument_EqualsTheDirectKernelOnTheSameField()
        {
            var sys = Sys(O("id", "v", "type", "gap", "material", "Vacuum", "lengthM", 1e-3));
            const double intensity = 1.0e18;   // 1e14 W/cm^2
            var spec = Spec(Gauss(800e-9, 12e-15, 1e-6), O("instruments", A(O("kind", "sfaSpectrum", "at", "end", "gas", "Ar",
                "intensityScaleWPerM2", intensity, "harmonicsMax", 45, "samplesPerCycle", 512))));
            var r = Go(sys, spec);
            var o = r.Instruments.First(i => i.Kind == "sfaSpectrum");
            double[] Arr(string n) => o.Arrays.First(x => x.Name.EndsWith(n)).Data;
            var t = Arr("time_s"); var e = Arr("field_vpm"); var em = Arr("emission_spectrum");
            double e0 = Math.Sqrt(2 * intensity / (2.99792458e8 * 8.8541878128e-12));
            Assert.Close(e0, e.Max(Math.Abs), 5e-3, 0, "peak real field against sqrt(2 I / c eps0)");
            double dt = t[1] - t[0], lambda = 800e-9;   // the carrier asked for in the run spec (independent of the instrument's own axis)
            var direct = SfaDipole.Compute(e, dt, GasData.Get("Ar").IonizationEv, new SfaOptions { CentralWavelengthM = lambda, StartTimeS = t[0] });
            Assert.Greater(em.Length, 100, "harmonic spectrum has points");
            double peak = em.Max();
            for (int i = 0; i < em.Length; i++) Assert.Close(direct.EmissionSpectrum[i], em[i], 1e-12, 1e-12 * peak, "emission spectrum");
            Assert.True(o.Values.GetBool("virtual", false), "flagged virtual");
            var bad = Go(sys, Spec(Gauss(800e-9, 12e-15, 1e-6), O("instruments", A(O("kind", "sfaSpectrum", "at", "end", "gas", "Ar")))));
            Assert.True(bad.Warnings.Any(w => w.Contains("intensityScaleWPerM2")), "a missing intensity is reported as a warning naming the key");
        }

        static (UltrafastEngine.Pulses.PulseField p, double wTrue, double dOmega) OffLatticePulse(double tauS, double cepRad = 0)
        {
            const int n = 4096; const double dt = 0.5e-15;
            double wc = 2 * Math.PI * 2.99792458e8 / 800e-9;
            var g = UltrafastEngine.Pulses.FrequencyGrid.Create(n, dt, wc);
            double wTrue = wc + 0.37 * g.DOmega; g.RequestedOmega = wTrue;   // carrier 0.37 of a frequency step off the lattice centre
            var a = new System.Numerics.Complex[n];
            for (int i = 0; i < n; i++) { double t = g.Time[i]; a[i] = Math.Exp(-t * t / (tauS * tauS)) * System.Numerics.Complex.FromPolarCoordinates(1, cepRad - 0.37 * g.DOmega * t); }
            var spec = UltrafastEngine.Numerics.SpectralTransform.TimeToFreq(a);
            return (new UltrafastEngine.Pulses.PulseField(g, spec, new System.Numerics.Complex[n]), wTrue, g.DOmega);
        }

        [Test(Category = "instruments", Reference = "E(t) = env(t) cos(w t - cep) (A = env e^{i cep}) with the carrier off the lattice centre; even and odd support lengths reproduced against the analytic field", Tolerance = "1e-3 of the peak (support crop 1e-7 of the power, margin 4)")]
        public void RealField_ReproducesTheAnalyticField_ForEveryParityOfTheSupport()
        {
            for (int k = 0; k < 8; k++)
            {
                double tau = (9.0 + 0.77 * k) * 1e-15, cep = 0.6;
                var (p, wTrue, _) = OffLatticePulse(tau, cep);
                var e = SfaInstrument.RealField(p, 1e18, 512, 1 << 22, out double dt, out double t0);
                double e0 = Math.Sqrt(2 * 1e18 / (2.99792458e8 * 8.8541878128e-12));
                Assert.True(e.Length % 2 == 0, "padded length is even");
                double worst = 0;
                for (int i = 0; i < e.Length; i++)
                {
                    double t = t0 + i * dt;
                    worst = Math.Max(worst, Math.Abs(e[i] - e0 * Math.Exp(-t * t / (tau * tau)) * Math.Cos(wTrue * t - cep)));
                }
                Assert.Less(worst / e0, 1e-3, $"tau {tau * 1e15:F2} fs, n {e.Length}");
            }
        }

        [Test(Category = "instruments", Reference = "zero carrier-envelope phase: a cosine pulse peaks at t = 0 with the full field amplitude", Tolerance = "1e-4 of the peak")]
        public void RealField_ZeroCep_IsACosinePeakingAtTimeZero()
        {
            var (p, _, _) = OffLatticePulse(12e-15, 0);
            var e = SfaInstrument.RealField(p, 1e18, 1024, 1 << 22, out double dt, out double t0);
            int i0 = (int)Math.Round(-t0 / dt);
            Assert.Close(0.0, t0 + i0 * dt, 0, 1e-3 * dt, "the sample grid contains t = 0");
            Assert.Close(e.Max(Math.Abs), e[i0], 0, 1e-4 * e.Max(Math.Abs), "E(0) is the field maximum");
        }

        [Test(Category = "instruments", Reference = "harmonic axis = angular frequency / true carrier (not the snapped lattice centre); odd harmonics of a zero-CEP pulse peak at integer orders", Tolerance = "axis 1e-9; peaks within 2 order steps (about 0.1 order)")]
        public void SfaSpectrumInstrument_UsesTheTrueCarrierForTheHarmonicAxis()
        {
            var sys = Sys(O("id", "v", "type", "gap", "material", "Vacuum", "lengthM", 1e-3));
            const double lam = 803.17e-9;   // not on the frequency lattice
            var spec = Spec(Gauss(lam, 120e-15, 1e-6), O("instruments", A(O("kind", "sfaSpectrum", "at", "end", "ionisationPotentialEv", 15.76,
                "intensityScaleWPerM2", 1.0e18, "harmonicsMax", 31, "samplesPerCycle", 512))));
            var o = Go(sys, spec).Instruments.First(i => i.Kind == "sfaSpectrum");
            double[] Arr(string n) => o.Arrays.First(x => x.Name.EndsWith(n)).Data;
            var t = Arr("time_s"); var q = Arr("harmonic_order"); var em = Arr("emission_spectrum");
            double dq = 1.0 / (t.Length * (t[1] - t[0])) / (2.99792458e8 / lam);   // order step from the requested wavelength alone
            Assert.Close(dq, q[1] - q[0], 1e-9, 0, "order step");
            foreach (int h in new[] { 15, 17, 19, 21, 23 })
            {
                int best = 0; for (int i = 0; i < q.Length; i++) if (Math.Abs(q[i] - h) < 1 && (best == 0 || em[i] > em[best])) best = i;
                Assert.Close(h, q[best], 0, Math.Max(2 * dq, 0.1), $"harmonic {h} peak");
            }
        }
    }
}
