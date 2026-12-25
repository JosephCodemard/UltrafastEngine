// LabModulationStepTests.cs -- the adaptive step of an element whose time response depends on lab time (Physics/LabModulationStepCap.cs):
// the Simpson error of the ERK4 stages on a turning drive, the cap built from it, and the sidebands of a weak index modulation against the
// first-order (phase-mismatched) solution in the carrier-resolved and the envelope models.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Grid, carrier and solver accuracy")]
    public class LabModulationStepTests
    {
        private const double C = 299792458.0;

        [Test(Reference = "analytic: Simpson's rule on e^(i x s), s in [0, 1], against the exact mean (e^(i x) - 1) / (i x); error x^4 / 2880 for small x", Tolerance = "1e-12")]
        public void SimpsonError_MatchesTheRuleAgainstTheExactMean()
        {
            // x = pi: the rule gives (1 + 4i - 1) / 6 = 2i/3, the mean 2i/pi
            Assert.Close(2.0 / 3 - 2 / Math.PI, LabModulation.SimpsonError(Math.PI).Imaginary, 1e-12, 0, "x = pi");
            Assert.Close(0, LabModulation.SimpsonError(Math.PI).Real, 0, 1e-15, "x = pi (real part)");
            // x = 4 pi: every stage sees the same phase (the rule gives 1) while the drive averages to 0
            Assert.Close(1, LabModulation.SimpsonError(4 * Math.PI).Magnitude, 1e-12, 0, "x = 4 pi: the stages see a constant drive");
            // small x: the leading term of the rule's error, h^4 f''''/2880 with f'''' = x^4
            Assert.Close(Math.Pow(0.05, 4) / 2880, LabModulation.SimpsonError(0.05).Magnitude, 2e-3, 0, "x = 0.05");
            Assert.Close(Math.Pow(0.005, 4) / 2880, LabModulation.SimpsonError(0.005).Magnitude, 1e-12, 0, "x = 0.005 (series branch)");
            Assert.True(Enumerable.Range(1, 400).All(k => LabModulation.SimpsonError(0.1 * k).Magnitude <= LabModulation.UnsampledError + 1e-12), "bounded by 1 + 2 / pi");
        }

        // A modulation d cos(Omega t) on a Gaussian pulse far from the window edges, with a flat drive weight k: the drive F[dn A] has norm
        // d / sqrt(2) ||A|| (many periods under the pulse), and both lines (+- Omega) err by |eps(Omega g h)|, so the error of a step h is
        // h |eps(Omega g h)| k d / sqrt(2). The cap is a step whose error is within the tolerance and at least 0.8 of it (the search stops
        // there), so it lies within (0.8)^(1/5) = 0.956 of the exact solution.
        [Test(Reference = "analytic: h |eps(Omega g h)| k d / sqrt(2) = tolerance for dn = d cos(Omega t) on a Gaussian pulse", Tolerance = "the cap's error between 0.8 and 1 x tolerance")]
        public void StepCap_OfAPureModulation_MeetsTheToleranceOnItsSimpsonError()
        {
            const int n = 4096; double dt = 1e-15, g = 4.9e-9, k = 8e6, d = 1e-3, tol = 1e-6;
            double omega = 2 * Math.PI / (n * dt) * 300;   // on a frequency bin (73 THz)
            var dn = new Complex[n]; var a = new Complex[n]; var w = Enumerable.Repeat(k, n).ToArray();
            for (int i = 0; i < n; i++) { double t = (i - n / 2) * dt; dn[i] = d * Math.Cos(omega * t); a[i] = Math.Exp(-t * t / (2 * 200e-15 * 200e-15)); }
            double cap = LabModulation.StepCap(dn, new[] { a }, w, dt, g, tol, 1.0);
            double Err(double h) => h * LabModulation.SimpsonError(omega * g * h).Magnitude * k * d / Math.Sqrt(2);
            Console.WriteLine($"    cap {cap:E4} m, error {Err(cap) / tol:F3} x tolerance, Omega g h = {omega * g * cap:F3} rad");
            Assert.Less(Err(cap), 1.0001 * tol, "the cap's Simpson error is within the tolerance");
            Assert.Greater(Err(cap), 0.79 * tol, "and not far below it");
            // nothing turns: no cap; a weaker modulation allows a longer step (h^5 law while sampled)
            Assert.True(double.IsPositiveInfinity(LabModulation.StepCap(new Complex[n], new[] { a }, w, dt, g, tol, 1.0)), "no modulation: no cap");
            for (int i = 0; i < n; i++) dn[i] *= 1e-5;
            Assert.Greater(LabModulation.StepCap(dn, new[] { a }, w, dt, g, tol, 1.0), 5 * cap, "a weaker modulation allows a longer step");
        }

        /// <summary>A plate of fused silica (no Kerr) whose index is modulated as dn cos(2 pi fm t_lab), a Gaussian pulse at 800 nm.</summary>
        private static RunResult Modulated(string fieldMode, double fmHz, double fwhmS, double lengthM, double dn, JsonObject stepper)
        {
            var el = O("id", "m", "type", "bulk", "material", "mod", "lengthM", lengthM, "beam", O("kind", "constant", "radiusM", 200e-6),
                "timeResponse", O("kind", "expression", "expr", "dn * cos(2*pi*fm*t_lab)", "params", O("dn", dn, "fm", fmHz), "carrierResolved", fieldMode == "carrier"));
            var sys = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "mod",
                "materials", O("mod", O("base", "FusedSilica", "n2", 0.0)), "elements", A(el)));
            var run = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", fwhmS, "energyJ", 1e-7),
                "grid", O("minSpanFraction", 0.5), "physics", O("fieldMode", fieldMode, "selfSteepening", true), "compute", O("backend", "cpu"), "stepper", stepper);
            return Simulation.Run(sys, Specs.RunSpec.FromJson(run));
        }

        /// <summary>Sideband energy over input energy, measured (output spectrum within Omega / 2 of omega0 +- Omega) and predicted to first
        /// order in dn: a uniform time modulation keeps k, so the wave at omega + Omega is driven with a mismatch dk = k(omega + Omega) - k(omega),
        /// |A_sb(omega + Omega)| = ((omega + Omega) dn / (2 c)) |2 sin(dk L / 2) / dk| |A(omega)|, summed over the input spectrum.</summary>
        private static (double measured, double predicted) Sideband(RunResult r, double sign, double fmHz, double lengthM, double dn)
        {
            var silica = MaterialLibrary.BuiltIn("FusedSilica");
            double om = 2 * Math.PI * fmHz * sign, w0 = 2 * Math.PI * C / 800e-9;
            var wIn = r.Input.Grid.OmegaAbsolute; var wOut = r.Output.Grid.OmegaAbsolute;
            double eIn = r.Input.Ax.Sum(v => v.Magnitude * v.Magnitude), pred = 0, meas = 0;
            for (int i = 0; i < wIn.Length; i++)
            {
                double p = r.Input.Ax[i].Magnitude * r.Input.Ax[i].Magnitude;
                double w = wIn[i], ws = w + om;
                if (p == 0 || w <= 0 || ws <= 0) continue;
                double dk = (silica.IndexAt(ws) * ws - silica.IndexAt(w) * w) / C;
                if (double.IsNaN(dk)) { Assert.Less(p, 1e-12 * eIn, "the Sellmeier range holds the pulse"); continue; }
                double amp = ws * dn / (2 * C) * 2 * Math.Abs(Math.Sin(dk * lengthM / 2) / dk);
                pred += amp * amp * p;
            }
            for (int i = 0; i < wOut.Length; i++)
                if (Math.Abs(wOut[i] - (w0 + om)) < Math.Abs(om) / 2) meas += r.Output.Ax[i].Magnitude * r.Output.Ax[i].Magnitude;
            return (meas / eIn, pred / eIn);
        }

        // 0.1 mm of silica modulated at 60 THz (2e-4), carrier-resolved: the modulation turns along the plate at 2 pi fm n_g / c = 1.8e6 rad/m.
        // Without the cap the default tolerance takes 12 steps (about 15 turns each) and the blue sideband holds 4.5e-3 of the energy instead
        // of 9.06e-7 (37 dB too strong); steps that only sampled the turning (pi / 1.8e6 m) still left an error that did not follow the
        // tolerance, because the error estimate is blind to a drive that turns in z. With the cap: 143 steps, both sidebands within 0.2 % of
        // the first-order solution, which is exact to O(dn^2) here (the sidebands hold 1e-6 of the energy).
        [Test(Reference = "first-order solution of a uniform index modulation dn cos(2 pi fm t_lab): sideband energy ((omega + Omega) dn / 2c)^2 (2 sin(dk L/2) / dk)^2 with dk = k(omega + Omega) - k(omega) (fused silica Sellmeier)", Tolerance = "0.5 % (sideband energy)")]
        public void CarrierResolved_LabModulation_SidebandsMatchTheFirstOrderSolution()
        {
            const double fm = 60e12, L = 1e-4, dn = 2e-4;
            var r = Modulated("carrier", fm, 60e-15, L, dn, O("tolerance", 1e-6));
            var st = r.Records[0].Steps;
            var blue = Sideband(r, +1, fm, L, dn); var red = Sideband(r, -1, fm, L, dn);
            Console.WriteLine($"    {st.Accepted} steps (+{st.Rejected}), largest {st.MaxStepM:E3} m; blue {blue.measured:E4} / {blue.predicted:E4}, red {red.measured:E4} / {red.predicted:E4}");
            Assert.True(string.Join(" ", r.Records[0].Notes).Contains("lab time"), "the lab-time step limit is noted");
            Assert.Less(st.MaxStepM, Math.PI / (2 * Math.PI * fm * 1.467 / C), "the steps sample the turning of the modulation");
            Assert.Close(blue.predicted, blue.measured, 5e-3, 0, "blue sideband energy");
            Assert.Close(red.predicted, red.measured, 5e-3, 0, "red sideband energy");
            var off = WithoutCap(() => Modulated("carrier", fm, 60e-15, L, dn, O("tolerance", 1e-6)));
            var blueOff = Sideband(off, +1, fm, L, dn);
            Console.WriteLine($"    without the cap: {off.Records[0].Steps.Accepted} steps, blue {blueOff.measured:E4}");
            Assert.Greater(Math.Abs(blueOff.measured / blueOff.predicted - 1), 0.1, "without the cap the sidebands are wrong (the finding this guards)");
        }

        private static RunResult WithoutCap(Func<RunResult> run)
        {
            try { LabModulation.Enabled = false; return run(); } finally { LabModulation.Enabled = true; }
        }

        // The envelope model has the same hole: a 200 fs pulse in 2 mm of silica modulated at 20 THz (2e-5, turning at 6.1e5 rad/m along the
        // plate). Without the cap a tolerance of 1e-8 takes 411 steps and the blue sideband is 11 % too strong; with it, 1859 steps and 0.02 %
        // (at the default tolerance 1e-6, 1.1 %: the sideband is 8e-5 of the field in amplitude, and the tolerance is relative to the field).
        [Test(Reference = "first-order solution of a uniform index modulation dn cos(2 pi fm t_lab), envelope model (as the carrier-resolved test)", Tolerance = "0.5 % (sideband energy) at tolerance 1e-8")]
        public void Envelope_LabModulation_SidebandsMatchTheFirstOrderSolution()
        {
            const double fm = 20e12, L = 2e-3, dn = 2e-5;
            var r = Modulated("envelope", fm, 200e-15, L, dn, O("tolerance", 1e-8));
            var st = r.Records[0].Steps;
            var blue = Sideband(r, +1, fm, L, dn); var red = Sideband(r, -1, fm, L, dn);
            Console.WriteLine($"    {st.Accepted} steps (+{st.Rejected}), largest {st.MaxStepM:E3} m; blue {blue.measured:E4} / {blue.predicted:E4}, red {red.measured:E4} / {red.predicted:E4}");
            Assert.True(string.Join(" ", r.Records[0].Notes).Contains("lab time"), "the lab-time step limit is noted");
            Assert.Close(blue.predicted, blue.measured, 5e-3, 0, "blue sideband energy");
            Assert.Close(red.predicted, red.measured, 5e-3, 0, "red sideband energy");
            var off = WithoutCap(() => Modulated("envelope", fm, 200e-15, L, dn, O("tolerance", 1e-8)));
            var blueOff = Sideband(off, +1, fm, L, dn);
            Console.WriteLine($"    without the cap: {off.Records[0].Steps.Accepted} steps, blue {blueOff.measured:E4}");
            Assert.Greater(Math.Abs(blueOff.measured / blueOff.predicted - 1), 0.1, "without the cap the sidebands are wrong (the finding this guards)");
        }
    }
}
