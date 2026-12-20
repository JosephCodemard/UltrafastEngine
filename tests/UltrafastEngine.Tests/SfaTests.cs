// SfaTests.cs -- the strong-field-approximation (Lewenstein) single-atom dipole kernel, Physics/Sfa.cs.
//
// Field: 800 nm, a 10-cycle flat top with 2-cycle sin^2 ramps and 2 cycles of zeros on each side, dt = T / 1100 (0.1 a.u.;
// the cut-off moves by < 0.01 order at dt = 0.05 a.u. and with 6 cycles of padding). Argon-like Ip = 15.76 eV, hydrogen-like
// dipole, default gate (open for 0.5 cycle of excursion, sin^2 to 0 at 0.75 cycle), no depletion.
//
// Cut-off definition (fixed before the runs, SfaDipole.CutoffHarmonic): the peak of |x(w)|^2 w^4 in [q - 1, q + 1] for each odd
// order q; the plateau level is the geometric mean of those peaks for 13 <= q <= 0.8 (Ip + 3.17 Up) / hbar w; the cut-off is the
// highest order where the peak envelope falls below 1 % of that level, interpolated linearly in log between odd orders.
// Up [eV] = 9.337e-14 I [W/cm^2] lambda[um]^2.
//
// Measured (dt = 0.1 a.u.): 1e14 W/cm^2: Up = 5.976 eV, (Ip + 3.17 Up) / hbar w = 22.39, cut-off 30.10; 2e14 W/cm^2:
// Up = 11.952 eV, 34.62, cut-off 42.60. The SHIFT between the two intensities, 12.50 orders, agrees with 3.17 dUp / hbar w =
// 12.22 (the gate below). The ABSOLUTE position lies 7.7 and 8.0 orders above Ip + 3.17 Up: this is an open finding (not gated).
// Part of it is the SFA's own quantum correction, Ip + 3.17 Up -> 3.17 Up + F(Ip / Up) Ip with F(0) = 1.32 (Lewenstein et al. 1994,
// as quoted by Pisanty, Ciappina and Lewenstein, J. Phys. Photonics 2, 034013 (2020), Eqs. (50)-(51)): 25.65 and 37.87 orders; the
// rest is the 1 % definition, which sits about 2 decades down the fall (0.5-0.6 decade per order). The knee (plateau level meets the
// fitted exponential fall) is at 26.9 and 38.5.
using System;
using System.Linq;
using UltrafastEngine.Physics;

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
                double classical = SfaDipole.ClassicalCutoffEv(Ip, up[k]) / hw;
                cut[k] = SfaDipole.CutoffHarmonic(Run(FlatTop(FieldOf(i))), 0.01, 13, 0.8 * classical);
                // the cut-off lies above the semi-classical law (the SFA's quantum correction is positive); see the header finding
                Assert.Greater(cut[k], classical, $"cut-off at {i:E0} W/cm^2 against Ip + 3.17 Up");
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
    }
}
