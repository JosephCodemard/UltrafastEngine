// BIntegralQuadratureTests.cs -- the reported B-integral of a nonlinear element against k0 n2 I0 L_eff.
//
// The steppers integrate B = int k0 dn_peak(z) dz alongside the field. With a trapezoid rule (adaptive) or a left rectangle (fixed) the
// reported B of a focused Gaussian beam was 0.05 % low at the default tolerance (the field was right): the area-limited step is longest at the
// waist, where 1/A_eff(z) is most curved. Simpson's rule with the mid-step rate taken as the mean of the second and third RK stages (each alone
// is biased by -/+ phi^2/4 for a step of nonlinear phase phi) removes it. Also pinned: the Rayleigh range inside a medium of index n
// (z_R = pi n w0^2 / (M^2 lambda)), the gas n2 density convention (catalogue value at 1 bar and 273.0 K, scaled by p 273.0 / T) and, in a
// focused argon cell, the first-order lowering of the peak power by the gas dispersion acting on the SPM chirp (it grows as p^2). The bias that
// Simpson's rule leaves on pure SPM with fixed RK4IP steps is pinned exactly: the mean of the two mid-step stages reads |A|^2 (1 + phi^4 / 32 + ...),
// so the reported B is high by about phi^4 / 48 (phi = B / steps), 2e-12 at B 1.26 rad in 400 steps.

using System;
using System.Numerics;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear envelope propagation")]
    public class BIntegralQuadratureTests
    {
        private const double W0 = 150e-6, ZWaist = 0.275, Cell = 0.55, M2 = 1.1, Tau = 220e-15, Energy = 200e-6, N2 = 1e-23;

        /// <summary>Peak power of a sech^2 pulse: E / (2 T0), T0 = tau / (2 acosh sqrt 2).</summary>
        private static double SechPeakPowerW(double energyJ, double fwhmS) => energyJ * Math.Log(1 + Math.Sqrt(2)) / fwhmS;

        /// <summary>k0 n2 I0 L_eff of a Gaussian beam (waist w0 at zWaist inside the cell, index n0): I0 = 2 P / (pi w0^2),
        /// L_eff = z_R [atan((L - zw) / z_R) + atan(zw / z_R)], z_R = pi n0 w0^2 / (M^2 lambda).</summary>
        internal static double AnalyticB(double lambda, double n2, double peakPowerW, double n0, bool focused, double lengthM = Cell)
        {
            double i0 = 2 * peakPowerW / (Math.PI * W0 * W0);
            double leff = lengthM;
            if (focused)
            {
                double zr = Math.PI * n0 * W0 * W0 / (M2 * lambda);
                leff = zr * (Math.Atan((lengthM - ZWaist) / zr) + Math.Atan(ZWaist / zr));
            }
            return 2 * Math.PI / lambda * n2 * i0 * leff;
        }

        private static double RunB(double lambda, double n0, bool focused, JsonObject stepper = null, double tau = Tau, double energy = Energy, bool ss = false)
        {
            var beam = focused ? O("kind", "gaussian", "w0M", W0, "zWaistM", ZWaist, "m2", M2) : O("kind", "constant", "radiusM", W0);
            var s = O("format", "ultrafast-system", "name", "cell", "materials", O("flat", FlatMaterial(N2, n0)));
            s.Set("elements", A(O("id", "cell", "type", "bulk", "material", "flat", "lengthM", Cell, "beam", beam)));
            var extra = O("physics", O("selfSteepening", ss));
            if (stepper != null) extra.Set("stepper", stepper);
            var pulse = O("shape", "sech2", "centerWavelengthM", lambda, "durationFwhmS", tau, "energyJ", energy);
            var r = Go(UltrafastEngine.Systems.SystemDescription.FromJson(s), Spec(pulse, extra));
            return r.Records[0].BIntegralRad;
        }

        [Test(Reference = "k0 n2 I0 L_eff, L_eff = z_R [atan((L - z_w)/z_R) + atan(z_w/z_R)] (Gaussian-beam on-axis intensity, e.g. Siegman, Lasers, ch. 17)", Tolerance = "3e-5")]
        public void FocusedBeam_DefaultTolerance_BIntegralMatchesLeffFormula_At515_1030_2000nm()
        {
            // Dispersionless (constant index 1), no self-steepening: the peak power is constant and B is exactly k0 n2 I0 L_eff. The adaptive
            // stepper at its default tolerance takes ~100-250 area-limited steps. Before: -3.0e-4 (515 nm), -5.3e-4 (1030 nm) with the trapezoid rule.
            foreach (double lam in new[] { 515e-9, 1030e-9, 2000e-9 })
            {
                double expected = AnalyticB(lam, N2, SechPeakPowerW(Energy, Tau), 1.0, true);
                Assert.Close(expected, RunB(lam, 1.0, true), 3e-5, 0, "B at " + lam * 1e9 + " nm");
            }
        }

        [Test(Reference = "k0 n2 I0 L_eff with z_R = pi n w0^2 / (M^2 lambda) in a medium of index n", Tolerance = "1e-6")]
        public void FocusedBeam_FixedSteps_BIntegralMatchesLeffFormula_WithTheIndexInTheRayleighRange()
        {
            // The fixed RK4IP took B as a left-rectangle sum (-5e-5 at 50 steps); Simpson's rule converges as h^4. n0 = 1.01 changes L_eff by
            // 0.84 %: the Rayleigh range inside the medium is n times the vacuum one for the same waist.
            foreach (double n0 in new[] { 1.0, 1.01 })
            {
                double expected = AnalyticB(1030e-9, N2, SechPeakPowerW(Energy, Tau), n0, true);
                Assert.Close(expected, RunB(1030e-9, n0, true, O("method", "rk4ip", "steps", 200)), 1e-6, 0, "B with n0 = " + n0);
            }
        }

        [Test(Reference = "k0 n2 I0 L (constant area, constant peak power)", Tolerance = "2e-6")]
        public void ConstantArea_LargePhasePerStep_BIntegralIsUnbiased()
        {
            // B = 2.8 rad over 39 adaptive steps (0.07 rad per step). The mid-step rate from the third RK stage alone reads |A|^2 (1 - phi^2/4) and
            // gave B 9.6e-4 low; the second stage alone (1 + phi^2/4) is as far high; their mean is right to O(phi^4).
            double lam = 515e-9;
            double expected = AnalyticB(lam, N2, SechPeakPowerW(Energy, Tau), 1.0, false);
            Assert.Close(expected, RunB(lam, 1.0, false), 2e-6, 0, "adaptive");
            Assert.Close(expected, RunB(lam, 1.0, false, O("method", "rk4ip", "steps", 30)), 2e-6, 0, "fixed, 30 steps");
        }

        [Test(Reference = "the engine's catalogue convention (273.0 K): gas n2 given per bar at 273.0 K, scaled with the density p 273.0 / T", Tolerance = "2e-5")]
        public void ArgonCell_N2ScalesAsPressureTimes273OverT_NotOver273_15()
        {
            // A 1 ps pulse at B = 0.47 rad (the reduction of the peak by argon dispersion acting on the SPM chirp is 7.4e-6, proportional to B), constant area, no self-steepening: B = k0 n2(1 bar, 273 K) p 273.0 / T I0 L.
            // With 273.15 K in the scaling the formula would read 5.5e-4 higher: the offset that tutorial 4 first saw.
            double p = 2.0, T = 293.15, lam = 1030e-9, tau = 1e-12, e = 0.3e-3;
            var s = O("format", "ultrafast-system", "name", "ar", "materials", O("Ar2", O("gas", O("species", "Ar", "pressureBar", p, "temperatureK", T))));
            s.Set("elements", A(O("id", "cell", "type", "bulk", "material", "Ar2", "lengthM", Cell, "beam", O("kind", "constant", "radiusM", W0))));
            var spec = Spec(O("shape", "sech2", "centerWavelengthM", lam, "durationFwhmS", tau, "energyJ", e),
                            O("physics", O("selfSteepening", false), "stepper", O("method", "rk4ip", "steps", 100)));
            double b = Go(UltrafastEngine.Systems.SystemDescription.FromJson(s), spec).Records[0].BIntegralRad;
            double n2 = UltrafastEngine.Materials.GasData.N2PerBar["Ar"] * p * 273.0 / T;
            Assert.Close(AnalyticB(lam, n2, SechPeakPowerW(e, tau), 1.0, false), b, 2e-5, 0, "argon B");
        }

        /// <summary>
        /// First-order relative change of B from group-velocity dispersion acting on the SPM chirp (no self-steepening). From
        /// A_z = -i (beta2/2) A_tt + i gamma |A|^2 A, at the peak of a sech^2 pulse dP/dz = beta2 P0 phi_tt = -2 beta2 B(z) P0 / T0^2, so
        /// dB/B = -(2 beta2 / T0^2) (1/B) int_0^L b(z) [int_0^z B(z') dz'] dz, with b(z) = k0 n2 I0 / (1 + ((z - zw)/z_R)^2) and B(z) = int_0^z b.
        /// For a constant area this is -beta2 B L / (3 T0^2).
        /// </summary>
        internal static double DispersionOnChirpRelative(double lambda, double n2, double peakPowerW, double n0, double beta2, double fwhmS)
        {
            double t0 = fwhmS / (2 * Math.Log(1 + Math.Sqrt(2)));   // sech^2: T0 = tau / (2 acosh sqrt 2)
            double zr = Math.PI * n0 * W0 * W0 / (M2 * lambda), b0 = 2 * Math.PI / lambda * n2 * 2 * peakPowerW / (Math.PI * W0 * W0);
            int m = 200000; double dz = Cell / m, bCum = 0, ib = 0, acc = 0;
            double Rate(double z) => b0 / (1 + (z - ZWaist) * (z - ZWaist) / (zr * zr));
            for (int i = 0; i < m; i++)
            {
                double z = (i + 0.5) * dz, r = Rate(z);
                double bMid = bCum + 0.5 * r * dz, ibMid = ib + 0.5 * dz * 0.5 * (bCum + bMid);   // B and int B at the cell middle
                acc += r * ibMid * dz;
                ib += 0.5 * dz * (bCum + bCum + r * dz); bCum += r * dz;
            }
            return -2 * beta2 / (t0 * t0) * acc / bCum;
        }

        [Test(Reference = "k0 n2 I0 L_eff with z_R = pi n w0^2 / (M^2 lambda) in the gas, times 1 - (2 beta2 / T0^2) (1/B) int b(z) int_0^z B dz' dz (first-order GVD acting on the SPM chirp, from the NLSE at the pulse peak)", Tolerance = "4e-6")]
        public void ArgonFocusedCell_4Bar_BIntegralMatchesLeffWithIndexAndFirstOrderDispersion()
        {
            // Tutorial 4's cell: 0.55 m of argon at 293.15 K, waist 150 um (M^2 1.1) in the middle, 220 fs sech^2, 200 uJ. Against k0 n2 I0 L_eff with
            // n in z_R the engine reads -0.5e-5, -2.2e-5, -9.0e-5, -3.6e-4 at 0.5, 1, 2, 4 bar: the argon GVD (beta2 = 13.9 fs^2/m per bar) acting on
            // the SPM chirp lowers the peak power along the cell, -8.0e-5 at 2 bar and -3.19e-4 at 4 bar (beta2 and B both grow with p), and self-
            // steepening adds -1.1e-5 and -4.3e-5 (second order in B). Without self-steepening the engine agrees with the first-order formula to 1e-6.
            const double T = 293.15, lam = 1030e-9;
            double w0 = 2 * Math.PI * 299792458.0 / lam, h = w0 * 1e-3;
            foreach (double p in new[] { 2.0, 4.0 })
            {
                var gas = new UltrafastEngine.Materials.GasIndex("Ar", p, T);
                var om = new[] { w0 - h, w0, w0 + h }; var nn = new double[3]; gas.Evaluate(om, nn);
                double k(int i) => nn[i] * om[i] / 299792458.0;
                double beta2 = (k(0) - 2 * k(1) + k(2)) / (h * h), n0 = nn[1];
                double n2 = UltrafastEngine.Materials.GasData.N2PerBar["Ar"] * p * 273.0 / T, pk = SechPeakPowerW(Energy, Tau);
                double expected = AnalyticB(lam, n2, pk, n0, true) * (1 + DispersionOnChirpRelative(lam, n2, pk, n0, beta2, Tau));
                var s = O("format", "ultrafast-system", "name", "ar", "materials", O("Ar", O("gas", O("species", "Ar", "pressureBar", p, "temperatureK", T))));
                s.Set("elements", A(O("id", "cell", "type", "bulk", "material", "Ar", "lengthM", Cell, "beam", O("kind", "gaussian", "w0M", W0, "zWaistM", ZWaist, "m2", M2))));
                var spec = Spec(O("shape", "sech2", "centerWavelengthM", lam, "durationFwhmS", Tau, "energyJ", Energy), O("physics", O("selfSteepening", false)));
                double b = Go(UltrafastEngine.Systems.SystemDescription.FromJson(s), spec).Records[0].BIntegralRad;
                Assert.Close(expected, b, 4e-6, 0, "argon B at " + p + " bar (first-order dispersion term " + DispersionOnChirpRelative(lam, n2, pk, n0, beta2, Tau).ToString("E2") + ")");
            }
        }

        /// <summary>
        /// B_reported / B - 1 of the fixed RK4IP stepper on pure SPM (no dispersion, constant area) with <paramref name="steps"/> steps for a total B
        /// of <paramref name="b"/>, from the RK4IP stages in closed form: with phi = h gamma |A|^2 of a step, stage 2 is A (1 + i phi / 2), stage 3
        /// A (1 - phi^2 s / 4 + i phi s / 2) (s = 1 + phi^2 / 4), stage 4 A (1 + i phi s3 (stage 3 / A)); the step's B is Simpson's
        /// h / 6 (r0 + 4 (r2 + r3) / 2 + r1) over the peak rates, which scale with |A|^2. To leading order (r2 + r3) / 2 = r0 (1 + phi^4 / 32), so the
        /// bias is phi^4 / 48; |A| itself changes by O(phi^6) per step.
        /// </summary>
        internal static double FixedRk4ipSpmBias(double b, int steps)
        {
            double phi0 = b / steps, g = 1, sum = 0;
            for (int k = 0; k < steps; k++)
            {
                double phi = phi0 * g;
                Complex a2 = new Complex(1, phi / 2); double s2 = a2.Real * a2.Real + a2.Imaginary * a2.Imaginary;
                Complex a3 = 1 + Complex.ImaginaryOne * phi * s2 / 2 * a2; double s3 = a3.Real * a3.Real + a3.Imaginary * a3.Imaginary;
                Complex a4 = 1 + Complex.ImaginaryOne * phi * s3 * a3; double s4 = a4.Real * a4.Real + a4.Imaginary * a4.Imaginary;
                Complex next = 1 + Complex.ImaginaryOne * phi / 6 * (1 + 2 * s2 * a2 + 2 * s3 * a3 + s4 * a4);
                double g1 = g * (next.Real * next.Real + next.Imaginary * next.Imaginary);
                sum += (g + 4 * g * (s2 + s3) / 2 + g1) / 6;
                g = g1;
            }
            return sum / steps - 1;
        }

        [Test(Reference = "the fixed RK4IP stages on pure SPM in closed form (FixedRk4ipSpmBias): Simpson's rule over the stage rates reads B high by phi^4 / 48 to leading order (phi = B / steps per step)", Tolerance = "1e-12 absolute on B(30 steps) / B(1000 steps) (measured 2e-14; the bias is 1.4e-7 at 30 steps; the peak sample and the grid cancel in the ratio)")]
        public void FixedSteps_PureSpm_BIntegralBiasIsTheClosedFormSimpsonTerm()
        {
            // B = 1.6 rad, constant area, no dispersion (index 1) and no self-steepening: the peak of |A| is a pure SPM phase rotation
            double lam = 515e-9, bFine = RunB(lam, 1.0, false, O("method", "rk4ip", "steps", 1000));
            foreach (int steps in new[] { 30, 60 })
            {
                double ratio = RunB(lam, 1.0, false, O("method", "rk4ip", "steps", steps)) / bFine;
                double expected = (1 + FixedRk4ipSpmBias(bFine, steps)) / (1 + FixedRk4ipSpmBias(bFine, 1000));
                double lead = Math.Pow(bFine / steps, 4) / 48;
                Console.WriteLine("  " + steps + " steps: B / B(1000) - 1 = " + (ratio - 1).ToString("G6") + ", closed form " + (expected - 1).ToString("G6") + ", phi^4 / 48 = " + lead.ToString("G6"));
                Assert.Close(expected, ratio, 0, 1e-12, "B(" + steps + " steps) / B(1000 steps)");
            }
        }
    }
}
