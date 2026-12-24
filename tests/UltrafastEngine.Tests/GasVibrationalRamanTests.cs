using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Vibrational (Q-branch) Raman of gases: the line, its gain, the density-dependent dephasing law and the grid guard.</summary>
    [TestArea("Gases: vibrational Raman (H2, N2), density-dependent dephasing")]
    public class GasVibrationalRamanTests
    {
        private const double Kb = 1.380649e-23;

        private static RotationalRamanResponse H2Vib(double pBar, double tK = 293.15, double t2 = double.NaN)
            => RotationalRamanResponse.Vibrational(new[] { ("H2", 1.0) }, pBar, tK, 1.0, t2);

        /// <summary>R~(delta) = integral of R(tau) exp(-i delta tau) dtau of the lines (closed form).</summary>
        private static Complex Transform(RotationalRamanResponse r, double delta)
        {
            Complex s = 0;
            foreach (var (om, w, g) in r.Lines)
                s += w / (2 * Complex.ImaginaryOne) * (1 / new Complex(g, delta - om) - 1 / new Complex(g, delta + om));
            return s;
        }

        [Test(Reference = "a damped oscillator R(t) = W sin(Omega t) exp(-t/T2): Lorentzian line at Omega of FWHM 1/(pi T2) (Hz)", Tolerance = "1e-3 relative (peak position and FWHM); transform against numerical integration of the kernel 1e-3")]
        public void VibrationalLine_PeaksAtTheVibrationFrequency_WithFwhmOneOverPiT2()
        {
            var r = H2Vib(10.0);
            int q1 = Q1(r);
            double om = 2 * Math.PI * 124.5669e12, t2 = 1 / r.Lines[q1].Gamma;
            Assert.Close(om, r.Lines[q1].Omega, 1e-12, 0, "Q(1) line frequency = catalogue frequency");
            double fwhmExpected = 1 / (Math.PI * t2);   // Hz
            // scan Im R~(delta) near the line on a fine grid in Hz
            double df = fwhmExpected / 2000; int half = 8000;
            var f = new double[2 * half + 1]; var y = new double[2 * half + 1];
            for (int i = 0; i < f.Length; i++) { f[i] = om / (2 * Math.PI) + (i - half) * df; y[i] = -Transform(r, 2 * Math.PI * f[i]).Imaginary; }
            int ip = 0; for (int i = 1; i < y.Length; i++) if (y[i] > y[ip]) ip = i;
            Assert.Close(om / (2 * Math.PI), f[ip], 1e-3, 0, "peak at Omega_v (Hz)");
            double hm = 0.5 * y[ip]; int lo = ip, hi = ip;
            while (y[lo] > hm) lo--; while (y[hi] > hm) hi++;
            double fl = f[lo] + (hm - y[lo]) / (y[lo + 1] - y[lo]) * df, fh = f[hi - 1] + (y[hi - 1] - hm) / (y[hi - 1] - y[hi]) * df;
            Assert.Close(fwhmExpected, fh - fl, 1e-3, 0, "FWHM = 1/(pi T2)");
            // the closed-form transform equals the numerical integral of the kernel (moderate line so a quadrature is cheap)
            var q = RotationalRamanResponse.FromVibration(1e25, 2 * Math.PI * 10e12, 1.3e-20, 0.5 * 1.66053906660e-27, 1e-12);
            double d = 2 * Math.PI * 9.7e12; Complex num = 0; double h = 2e-16;
            for (double t = 0; t < 20e-12; t += h) num += q.KernelAt(t + 0.5 * h) * Complex.Exp(-Complex.ImaginaryOne * d * (t + 0.5 * h)) * h;
            Complex ana = Transform(q, d);
            Assert.Close(ana.Real, num.Real, 1e-3, 1e-3 * ana.Magnitude, "Re R~"); Assert.Close(ana.Imaginary, num.Imaginary, 1e-3, 1e-3 * ana.Magnitude, "Im R~");
        }

        [Test(Reference = "static limit of the damped oscillator: integral R = W Omega / (Gamma^2 + Omega^2) > 0 (the adiabatic vibrational n2); Stokes gain positive")]
        public void VibrationalResponse_IsPositiveAndNormalised()
        {
            var r = H2Vib(10.0);
            double s = 0, h = 1e-16; double t2 = 1 / r.Lines[0].Gamma;   // every Q(J) line has the same width
            // integrate over the period grid of the 125 THz line: 1 / 125 THz = 8 fs; 40 samples per period, 30 T2
            h = 2e-16; for (double t = 0; t < 30 * t2 && t < 3e-9; t += h) s += r.KernelAt(t + 0.5 * h) * h;
            // 30 T2 = 30 x 0.57 ns would be 3e6 steps at this h per ns: fine, but cap at 3 ns (5 T2: e^-5 = 0.7 %, so compare with the same cut-off analytically)
            double T = Math.Min(30 * t2, 3e-9), analytic = 0;
            foreach (var (om, w, g) in r.Lines) analytic += w * (om - Math.Exp(-g * T) * (g * Math.Sin(om * T) + om * Math.Cos(om * T))) / (g * g + om * om);
            Assert.Close(analytic, s, 2e-3, 0, "integral of the kernel");
            Assert.Greater(r.AdiabaticN2, 0, "adiabatic n2 > 0");
            double ls = 2 * Math.PI * 2.99792458e8 / 1064e-9;
            Assert.Greater(r.VibrationalGainMPerW(r.Lines[Q1(r)].Omega, ls - r.Lines[Q1(r)].Omega), 0, "Stokes intensity gain > 0");
            // N2 (a different gas, constant T2 of the catalogue): line there and positive
            var n = RotationalRamanResponse.Vibrational(new[] { ("N2", 1.0) }, 1.0, 293.15);
            Assert.Close(1 / 6e-12, n.Lines[0].Gamma, 1e-12, 0, "N2 T2 = 6 ps");
        }

        /// <summary>Index of the Q(1) line (the most populated J of normal H2 at room temperature).</summary>
        private static int Q1(RotationalRamanResponse r)
        {
            int best = r.Lines.Count - r.VibrationalLineCount;
            for (int i = best; i < r.Lines.Count; i++) if (r.Lines[i].Weight > r.Lines[best].Weight) best = i;
            return best;
        }

        [Test(Reference = "H2 Q branch: thermal populations of J with nuclear-spin weights 1 (even J) and 3 (odd J), E_J = hc (B J(J+1) - D J^2 (J+1)^2), B = 59.322, D = 0.0471 /cm; line positions from B1 - B0 = -2.97167, D1 - D0 = -0.00194 /cm (Huber and Herzberg Bv, Dv formulas, NIST WebBook)", Tolerance = "1e-6 (populations from the closed form; J with less than 1e-6 of the molecules are left out); 0.1 /cm (positions against Q(0) - Q(1) = 5.94, Q(2) - Q(1) = -11.83, Q(3) - Q(1) = -29.45 /cm from the same formulas)")]
        public void H2QBranch_LinesHoldTheThermalPopulationsOfJ()
        {
            var r = H2Vib(10.0, 298.0); int v0 = r.Lines.Count - r.VibrationalLineCount;
            const double B = 59.322, D = 0.0471, Hc = 6.62607015e-34 * 2.99792458e10;
            double E(int J) => Hc * (B * J * (J + 1) - D * J * J * (J + 1.0) * (J + 1.0)) / (Kb * 298.0);
            double z = 0; for (int J = 0; J < 12; J++) z += (J % 2 == 0 ? 1 : 3) * (2 * J + 1) * Math.Exp(-E(J));
            double total = r.Lines.Skip(v0).Sum(l => l.Weight * l.Omega);   // weight x Omega is proportional to N_J
            double nu1 = 124.5669e12, c = 2.99792458e10;
            foreach (var (J, shift) in new[] { (0, 5.94), (1, 0.0), (2, -11.83), (3, -29.45) })
            {
                double pj = (J % 2 == 0 ? 1 : 3) * (2 * J + 1) * Math.Exp(-E(J)) / z;
                var line = r.Lines[v0 + J];
                Console.WriteLine($"    Q({J}): population {pj:P2}, line at {(line.Omega / (2 * Math.PI) - nu1) / c:F3} /cm from Q(1)");
                Assert.Close(pj, line.Weight * line.Omega / total, 1e-6, 0, "population of J = " + J + " (lines below 1e-6 of the molecules are left out)");
                Assert.Close(shift, (line.Omega / (2 * Math.PI) - nu1) / c, 0, 0.1, "position of Q(" + J + ")");
            }
            Assert.Close(0.658, r.Lines[v0 + 1].Weight * r.Lines[v0 + 1].Omega / total, 0, 0.001, "Q(1) holds 65.8 % at 298 K");
        }

        /// <summary>Narrowband H2 Q(1) Stokes gain at high density against the published value. At high density the linewidth is B rho and the gain no longer
        /// depends on the pressure: g = (w_s / c) p_1 N a'^2 / (4 c eps0^2 mu Omega Gamma). A narrowband pump and Stokes wave see the Q(1) line alone (Q(0) is
        /// 178 GHz away, the width a few GHz), so only the J = 1 molecules (65.8 % at 298 K) count; with all molecules in one line (before the Q branch was
        /// split) the gain was 1 / 0.658 = 1.52 times higher, 5.16 cm/GW. FINDING (not tuned): the engine is 15.5 % above Bischel and Dyer (3.40 against
        /// 2.94 cm/GW). Two inputs can carry it: d alpha / dQ = 1.3e-20 m^2 (a secondary value; the same strength gives the H2 / N2 Q-branch cross-section
        /// ratio 17 % above Fenner et al. 1973), or the collisional width (51.8 MHz/amagat from Phys. Rev. A 33, 3113, while the gain paper's own fit uses
        /// 56.98 MHz per bar of pressure). Neither primary paper could be read. The gate checks the population factor exactly and records the ratio.</summary>
        [Test(Category = "gases", Reference = "Bischel and Dyer, J. Opt. Soc. Am. B 3, 677 (1986), as quoted by Hosseini et al., arXiv:1612.04264: narrowband H2 Q(1) steady-state Stokes gain at 298 K saturates above about 10 bar at 2.94 cm/GW for a 532 nm pump; the Q(1) share 0.658 of the branch from the Boltzmann populations", Tolerance = "population factor 1e-9; the published gain: recorded finding, ratio 1.155 (asserted in [1.10, 1.20], not a tolerance)")]
        public void H2Gain_HighDensity_532nm_AgainstBischelAndDyer()
        {
            double ws(double om) => 2 * Math.PI * 2.99792458e8 / 532e-9 - om;
            foreach (double p in new[] { 50.0, 100.0 })
            {
                var r = H2Vib(p, 298.0); int q1 = Q1(r); double om = r.Lines[q1].Omega;
                double g = r.VibrationalGainMPerW(om, ws(om)) * 100 * 1e9;   // m/W -> cm/GW
                // the A / rho term is still 0.3 % (50 bar) / 0.07 % (100 bar) of the width: remove it to compare with the saturated value
                double rho = p * 1e5 / (Kb * 298.0) / RotationalRamanResponse.AmagatPerM3, gamma = r.Lines[q1].Gamma / Math.PI, bTerm = 51.8e6 * rho;
                double sat = g * gamma / bTerm;
                // one line holding every molecule, same width: the gain the unsplit model had
                var one = RotationalRamanResponse.FromVibration(p * 1e5 / (Kb * 298.0), om, 1.3e-20, 0.50392 * 1.66053906660e-27, 1 / r.Lines[q1].Gamma);
                double share = r.Lines[q1].Weight * r.Lines[q1].Omega / r.Lines.Skip(r.Lines.Count - r.VibrationalLineCount).Sum(l => l.Weight * l.Omega);
                Console.WriteLine($"  [H2 Q(1) gain] {p} bar, 298 K, 532 nm: {g:G4} cm/GW, saturated {sat:G4} cm/GW against 2.94 (ratio {sat / 2.94:F3}); one-line model {one.SteadyStateGainMPerW(0, ws(om)) * 1e11:G4} cm/GW");
                Assert.Close(share, r.VibrationalGainMPerW(om, ws(om)) / one.SteadyStateGainMPerW(0, ws(om)), 1e-4, 0, "narrowband gain = Q(1) share x one-line gain (the other lines add < 1e-4)");
                Assert.True(sat / 2.94 > 1.10 && sat / 2.94 < 1.20, "the finding: 15.5 % above Bischel and Dyer, got " + (sat / 2.94).ToString("F3"));
            }
            var atm = H2Vib(1.01325, 298.0); double o1 = atm.Lines[Q1(atm)].Omega;
            Console.WriteLine($"  [H2 Q(1) gain] 1 atm, 298 K, 532 nm: {atm.VibrationalGainMPerW(o1, ws(o1)) * 1e11:G4} cm/GW (Bischel and Dyer's own fit with its linewidth 280 / p + 56.98 p MHz gives 0.51; the linewidth law of Phys. Rev. A 33, 3113 is wider at 1 atm)");
        }

        [Test(Reference = "steady-state Raman gain g = 2 (omega_s / c) |Im R~(Omega)| in m/W for a pump and a weak Stokes wave (Boyd, Nonlinear Optics, 10.2; here from the same kernel the engine convolves)", Tolerance = "2 %")]
        public void SteadyStateGain_FromTheEngineNonlinearTerm_EqualsTheAnalyticGain()
        {
            int n = 1 << 13; double dt = 5e-15;
            double w0 = 2 * Math.PI * 2.99792458e8 / 1064e-9;
            var g = FrequencyGrid.Create(n, dt, w0);
            double dw = g.DOmega; int k = 819; double om = k * dw;     // the Stokes wave on a bin of its own, exactly Omega below the pump
            double t2 = n * dt / 500;
            double N = 2.6867774e25 * 10;
            var resp = RotationalRamanResponse.FromVibration(N, om, 1.3e-20, 0.50392 * 1.66053906660e-27, t2);
            var m = new NonlinearMedium { N2 = 0, Rotational = resp };
            double aeff = 1e-10;
            double wb = Math.Sqrt(2 * aeff / Math.PI);
            var beam = new ConstantBeam { Wx = wb, Wy = wb, Area = aeff };
            var ph = new double[n]; var amp = Enumerable.Repeat(1.0, n).ToArray();
            var p = new EnvelopeProblem(g, m, beam, 1.0, ph, amp, null, null, true, 0, 0, "cell");
            int ic = g.CarrierIndex, isx = ic - k;
            Assert.True(g.OmegaOffset[ic] == 0 && Math.Abs(g.OmegaOffset[isx] + om) < 1e-3 * dw, "Stokes bin sits Omega below the pump");
            var st = new Complex[n]; st[ic] = 1.0; st[isx] = 1e-4;
            // the pump alone fixes the intensity scale: peak power of the time-domain field
            var pumpOnly = new Complex[n]; pumpOnly[ic] = 1.0;
            var at = SpectralTransform.FreqToTime(pumpOnly);
            aeff = beam.EffectiveArea(0);
            double ipump = at.Select(a => a.Real * a.Real + a.Imaginary * a.Imaginary).Average() / aeff;   // constant: one tone
            var rate = new Complex[n]; var rate0 = new Complex[n];
            p.Nonlinear(st, 0, rate); p.Nonlinear(pumpOnly, 0, rate0);   // the pump alone switches the line on at the window start: a seed-independent background
            double growth = ((rate[isx] - rate0[isx]) / st[isx]).Real;          // amplitude growth per metre
            double ws = w0 - om;
            double gainExpected = resp.SteadyStateGainMPerW(0, ws);
            double fromEngine = 2 * growth / ipump;
            Assert.Greater(growth, 0, "the Stokes wave grows");
            Assert.Close(gainExpected, fromEngine, 0.02, 0, "gain from the engine's nonlinear term vs the analytic g");
        }

        [Test(Reference = "Bischel and Dyer, Phys. Rev. A 33, 3113 (1986) (as quoted in arXiv:2110.12360, Table 6): H2 Q(1) FWHM [MHz] = (309 / rho)(T / 298)^0.92 + [51.8 + 0.152 (T - 298) + 4.85e-4 (T - 298)^2] rho; dephasing time 1 / (pi FWHM)", Tolerance = "1e-9 (the law)")]
        public void Dephasing_FollowsTheDensityAndTemperatureLaw()
        {
            foreach (double tK in new[] { 298.0, 293.15, 400.0, 81.0 })
                foreach (double p in new[] { 0.05, 0.5, 1.0, 5.0, 30.0 })
                {
                    var r = H2Vib(p, tK); double rho = p * 1e5 / (Kb * tK) / RotationalRamanResponse.AmagatPerM3, dT = tK - 298;
                    // Bischel and Dyer (Phys. Rev. A 33, 3113 (1986)) for the Q(1) line of normal H2, MHz, rho in amagat (quoted in arXiv:2110.12360, Table 6)
                    double fwhm = 1e6 * (309 / rho * Math.Pow(tK / 298, 0.92) + (51.8 + 0.152 * dT + 4.85e-4 * dT * dT) * rho);
                    Assert.Close(fwhm, r.Lines[Q1(r)].Gamma / Math.PI, 1e-9, 0, "FWHM at " + p + " bar, " + tK + " K");
                }
            // minimum width at rho = sqrt(A / B): between a 1 bar and a 100 bar fill the width goes down then up
            double Fw(double p) => H2Vib(p).Lines[0].Gamma / Math.PI;
            Assert.Less(Fw(2.4), Fw(0.2), "Doppler / diffusion narrowing"); Assert.Less(Fw(2.4), Fw(40), "collisional broadening");

            // an explicit T2 overrides; the number density follows the pressure
            Assert.Close(1 / 2e-9, H2Vib(1.0, 293.15, 2e-9).Lines[0].Gamma, 1e-12, 0, "dephasingTimeS override");
            Assert.Close(10.0, H2Vib(10.0).Lines[0].Weight / H2Vib(1.0).Lines[0].Weight, 1e-12, 0, "weight proportional to the density");
            // the rotational dephasing law is opt-in and gives a different (density-dependent) width than the scaled T2
            var rot = RotationalRamanResponse.For(new[] { ("H2", 1.0) }, 1.0, 293.15, 1.0, double.NaN, true);
            Assert.True(rot.Lines.Count > 0 && rot.Lines.All(l => l.Gamma > 0), "linewidth-law rotational lines");
            Assert.Throws<ArgumentException>(() => RotationalRamanResponse.For(new[] { ("CO2", 1.0) }, 1.0, 293.15, 1.0, double.NaN, true), "a gas without a law is refused");
        }

        private static SystemDescription Cell(bool vib, bool rot = true, string species = "H2", double pBar = 5.0)
        {
            var gas = O("gas", O("species", species, "pressureBar", pBar));
            if (vib) gas.Set("vibrationalRaman", true);
            if (!rot) gas.Set("rotationalRaman", false);
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("gas", gas));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "gas", "lengthM", 0.01, "beam", O("kind", "constant", "areaM2", 1e-8))));
            return SystemDescription.FromJson(o);
        }

        private static Specs.RunSpec Run(int n, double windowS, string polarization = "x")
            => Specs.RunSpec.FromJson(O("format", "ultrafast-run", "version", 2,
                "pulse", O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 100e-15, "peakPowerW", 1e7, "polarization", polarization),
                "grid", O("n", n, "windowS", windowS, "auto", false)));

        [Test(Reference = "Nyquist limit of the time grid: the grid must hold the largest Stokes shift (H2: Q(0) at 124.7 THz) around the carrier", Tolerance = "message names the shift, the span and the fix")]
        public void GridGuard_WarnsWhenTheGridCannotHoldTheShift_AndStaysQuietOtherwise()
        {
            var coarse = Simulation.Run(Cell(true), Run(1024, 5e-12));   // dt = 4.9 fs: +-102 THz
            var w = coarse.Warnings.FirstOrDefault(x => x.Contains("vibrational Raman"));
            Assert.True(w != null, "a warning about the vibrational line");
            Assert.True(w.Contains("124.7") && w.Contains("THz") && w.Contains("grid.n"), "the warning names the shift and the fix: " + w);
            var fine = Simulation.Run(Cell(true), Run(8192, 5e-12));      // dt = 0.6 fs
            Assert.False(fine.Warnings.Any(x => x.Contains("vibrational Raman")), "no warning on a grid that holds the shift");
            var off = Simulation.Run(Cell(false), Run(1024, 5e-12));
            Assert.False(off.Warnings.Any(x => x.Contains("vibrational Raman")), "no warning without the line");
        }

        [Test(Reference = "vibrational Raman is scalar: a two-polarisation run is refused with the fix in the message")]
        public void VectorRun_WithAVibrationalLine_IsRefused()
        {
            var o = O("format", "ultrafast-run", "version", 2, "fidelity", "full",
                "pulse", O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 100e-15, "peakPowerW", 1e7, "polarization", "rcp"),
                "grid", O("n", 8192, "windowS", 5e-12, "auto", false));
            string msg = "nothing thrown";
            try { Simulation.Run(Cell(true), Specs.RunSpec.FromJson(o)); } catch (Exception ex) { msg = ex.Message; }
            Assert.True(msg.Contains("scalar") && msg.Contains("vibrationalRaman"), msg);
        }

        [Test(Reference = "regression: the default gas (rotational Raman only) is unchanged by the vibrational option being off; the option adds lines only when asked")]
        public void RotationalRaman_IsUnchanged_WhenTheVibrationalOptionIsOff()
        {
            var a = MaterialLibrary.BuiltIn("N2").Rotational as RotationalRamanResponse;
            Assert.Equal(0, a.VibrationalLineCount, "no vibrational line by default");
            var b = RotationalRamanResponse.For(new[] { ("N2", 1.0) }, 1.0, 293.15);
            Assert.Equal(a.Lines.Count, b.Lines.Count, "same rotational lines");
            for (int i = 0; i < a.Lines.Count; i++) Assert.True(a.Lines[i].Equals(b.Lines[i]), "line " + i + " identical");
            var r1 = Simulation.Run(Cell(false, true, "N2", 1.0), Run(2048, 3e-12));
            var r2 = Simulation.Run(Cell(false, true, "N2", 1.0), Run(2048, 3e-12));
            var o1 = r1.Output.TemporalAx(); var o2 = r2.Output.TemporalAx();
            for (int i = 0; i < o1.Length; i++) Assert.True(o1[i] == o2[i], "deterministic");
            // switching the line on adds a vibrational line and leaves the rotational ones as they were
            var c = RotationalRamanResponse.Combine(a, RotationalRamanResponse.Vibrational(new[] { ("N2", 1.0) }, 1.0, 293.15));
            Assert.Equal(1, c.VibrationalLineCount, "one vibrational line added");
            for (int i = 0; i < a.Lines.Count; i++) Assert.True(a.Lines[i].Equals(c.Lines[i]), "rotational line " + i + " kept");
        }
    }
}
