// CrystalFwmTests.cs -- chi(3) four-wave mixing between the fields of a crystal (Crystals/Chi2FourWave.cs): the split of one wave into two
// fields, the coherent term of two orthogonal waves, the small-signal sideband, photon conservation, and the runs without such terms.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Crystals;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("χ(2) crystals: SHG, OPA, QPM, cascading, phase matching, aux beams")]
    public class CrystalFwmTests
    {
        internal const double C = 299792458.0, N2 = 4e-19, Radius = 100e-6, Dt = 2e-15;
        internal const int N = 256;
        internal static readonly double Dw = 2 * Math.PI / (N * Dt);
        internal static readonly double W0 = Math.Round(1.8e15 / Dw) * Dw;

        /// <summary>A field with a constant index on its own grid (carrier a whole number of bins).</summary>
        internal static Chi2Field Field(string role, double omega0, double index, double radiusM = Radius)
        {
            var g = FrequencyGrid.Create(N, Dt, omega0);
            var kz = g.OmegaAbsolute.Select(w => index * w / C).ToArray();
            return new Chi2Field { Name = role, Role = role, Omega0 = omega0, Grid = g, Kz = kz, N0 = index, Ng = index, RadiusM = radiusM };
        }

        private static Chi2Problem Problem(Chi2Field[] f, double lengthM = 1e-3, ITransverseBasis basis = null, bool steep = false, double index = 1.7) =>
            new Chi2Problem(f, false, 0, 1, 0, lengthM, basis, null, null, N2, steep, index / C, true, double.PositiveInfinity, true);

        private static Complex[] Rate(Chi2Problem p, Complex[] state, double z = 0)
        {
            var r = new Complex[state.Length]; p.Nonlinear(state, z, r); return r;
        }

        internal static Complex[] Spectrum(Func<int, Complex> time)
        {
            var a = new Complex[N];
            for (int i = 0; i < N; i++) a[i] = time(i);
            SpectralTransform.TimeToFreqInPlace(a);
            return a;
        }

        private static Complex[] TimeOf(Complex[] state, int block)
        {
            var a = new Complex[N]; Array.Copy(state, block * N, a, 0, N);
            SpectralTransform.FreqToTimeInPlace(a);
            return a;
        }

        [Test(Reference = "one wave split into two identical fields is the same wave: the sum of the two chi(3) rates equals the rate of the single field (isotropic chi(3) of the total field)", Tolerance = "1e-13 of the largest rate (rounding)")]
        public void DegenerateSplit_EqualsTheSingleField()
        {
            foreach (var basis in new ITransverseBasis[] { null, new RadialBasis(12, 500e-6) })
            {
                int m = basis?.M ?? 1;
                var rng = new Random(3);
                var a = new Complex[m * N];
                for (int i = 0; i < a.Length; i++) a[i] = new Complex(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5) * 1e3;
                var fields = new[] { Field("slow", W0, 1.7), Field("slow", W0, 1.7), Field("fast", 2 * W0, 1.7) };
                var split = new Complex[3 * m * N]; var one = new Complex[3 * m * N];
                for (int i = 0; i < m * N; i++) { split[i] = split[m * N + i] = a[i] / 2; one[i] = a[i]; }
                var p = Problem(fields, basis: basis);
                Assert.Greater(p.FourWaveTerms, 0, "four-wave terms between the two halves");
                var rs = Rate(p, split); var r1 = Rate(p, one);
                double max = 0, err = 0;
                for (int i = 0; i < m * N; i++)
                {
                    max = Math.Max(max, r1[i].Magnitude);
                    err = Math.Max(err, (rs[i] + rs[m * N + i] - r1[i] - r1[m * N + i]).Magnitude);
                }
                Assert.Greater(max, 0, "a rate to compare");
                Assert.Less(err / max, 1e-13, (basis == null ? "1-D" : "radial") + ": split against single field");
            }
        }

        [Test(Reference = "undepleted two-wave solution of the isotropic Kerr effect for orthogonal waves at one carrier (strong slow wave P, weak fast wave): A_f = B e^{i(gamma P + dk/2) z}, dB/dz = i kappa B + i mu B*, kappa = -gamma P / 3 - dk / 2, mu = gamma P / 3, dk = 2 (K_slow - K_fast)", Tolerance = "1e-6 of the input weak field (neglected: its own Kerr effect, P_f / P = 1e-8)")]
        public void TypeII_CoherentTerm_MatchesTheTwoWaveSolution()
        {
            double L = 1e-3, k = W0 / C, area = Math.PI * Radius * Radius / 2, gammaP = 1000, P = gammaP / (k * N2 / area), pf = 1e-8 * P;
            foreach (double dk in new[] { 1500.0, -1500.0, 0.0, 200.0 })
            {
                double nSlow = 1.7, nFast = nSlow - dk / (2 * k);   // dk = 2 (K_s - K_f)
                var p = Problem(new[] { Field("slow", W0, nSlow), Field("fast", W0, nFast), Field("slow", 2 * W0, nSlow) }, L, index: nSlow);
                var state = new Complex[3 * N];
                Array.Copy(Spectrum(i => Math.Sqrt(P)), 0, state, 0, N);
                Array.Copy(Spectrum(i => Math.Sqrt(pf)), 0, state, N, N);
                var outS = Steppers.Propagate(p, state, new StepperSettings { Method = "rk4ip", FixedSteps = 400 }, new StepStatistics());
                double kappa = -gammaP / 3 - dk / 2, mu = gammaP / 3;
                Complex lambda = Complex.Sqrt(mu * mu - kappa * kappa);
                Complex ch = Complex.Cosh(lambda * L), shl = lambda == Complex.Zero ? L : Complex.Sinh(lambda * L) / lambda;
                double x0 = Math.Sqrt(pf);
                Complex b = x0 * ch + Complex.ImaginaryOne * x0 * (mu + kappa) * shl;
                Complex expected = b * Complex.FromPolarCoordinates(1, (gammaP + dk / 2) * L);
                var got = TimeOf(outS, 1)[N / 2];
                Assert.Less((got - expected).Magnitude / x0, 1e-6, "weak wave at dk = " + dk + ": expected " + expected / x0 + ", got " + got / x0);
            }
        }

        [Test(Reference = "small-signal four-wave mixing of two fields of one polarisation in a constant-index crystal (no mismatch): the sideband at 2 w_s - w_i on the signal grid is |A| = k_s n2 |A_s|^2 |A_i| L / A_eff", Tolerance = "1e-6 (phase differences of order B^2 with B = 1e-3)")]
        public void NearDegenerateOpa_SidebandGrowsAsTheSmallSignalFormula()
        {
            double L = 1e-3, area = Math.PI * Radius * Radius / 2, B = 1e-3, delta = 4 * Dw, ws = W0 + delta, wi = W0 - delta;
            double P = B / (ws / C * N2 / area * L);
            var p = Problem(new[] { Field("slow", ws, 1.7), Field("slow", wi, 1.7), Field("fast", 2 * W0, 1.7) }, L);
            var state = new Complex[3 * N];
            Array.Copy(Spectrum(i => Math.Sqrt(P)), 0, state, 0, N);
            Array.Copy(Spectrum(i => Math.Sqrt(P)), 0, state, N, N);
            var outS = Steppers.Propagate(p, state, new StepperSettings { Method = "rk4ip", FixedSteps = 100 }, new StepStatistics());
            var s = TimeOf(outS, 0); var time = Field("slow", ws, 1.7).Grid.Time;
            Complex side = Complex.Zero;
            for (int i = 0; i < N; i++) side += s[i] * Complex.FromPolarCoordinates(1.0 / N, 2 * delta * time[i]);
            Assert.Close(ws / C * N2 * P * Math.Sqrt(P) * L / area, side.Magnitude, 1e-6, 0, "sideband at w_s + 2 delta");
        }

        [Test(Reference = "conjugate four-wave processes have equal overlap integrals: the total photon number of the fields is conserved (one field per polarisation in each band; three fields with unequal radii)", Tolerance = "1e-13 for the rate; 1e-9 after propagation")]
        public void PhotonNumber_Conserved_WithFwm()
        {
            double delta = 6 * Dw, L = 1e-3;
            var fields = new[] { Field("slow", W0 + delta, 1.7, 100e-6), Field("fast", W0 - delta, 1.69998, 150e-6), Field("slow", 2 * W0, 1.7, 70e-6) };
            var p = Problem(fields, L, steep: true);
            Assert.Greater(p.FourWaveTerms, 0, "coherent terms");
            double area = Math.PI * 100e-6 * 100e-6 / 2, P = 0.5 / (W0 / C * N2 / area * L);   // small enough that no cascade reaches the absorbing edge of the window
            var state = new Complex[3 * N];
            for (int j = 0; j < 3; j++)
            {
                var g = fields[j].Grid; double amp = Math.Sqrt(P * (j == 0 ? 1 : j == 1 ? 0.6 : 0.2));
                Array.Copy(Spectrum(i => amp * Math.Exp(-Math.Pow(g.Time[i] / 60e-15, 2)) * Complex.FromPolarCoordinates(1, 0.7 * j)), 0, state, j * N, N);
            }
            double Photons(Complex[] a) { double s = 0; for (int j = 0; j < 3; j++) for (int i = 0; i < N; i++) s += Math.Pow(a[j * N + i].Magnitude, 2) / fields[j].Grid.OmegaAbsolute[i]; return s; }
            var rate = Rate(p, state, 0.3e-3);
            double flux = 0, scale = 0;
            for (int j = 0; j < 3; j++)
                for (int i = 0; i < N; i++)
                {
                    var t = Complex.Conjugate(state[j * N + i]) * rate[j * N + i] / fields[j].Grid.OmegaAbsolute[i];
                    flux += t.Real; scale += t.Magnitude;
                }
            Assert.Less(Math.Abs(flux) / scale, 1e-13, "photon flux of the rate");
            var outS = Steppers.Propagate(p, state, new StepperSettings { Method = "rk4ip", FixedSteps = 400 }, new StepStatistics());
            double first = 0, moved = 0;
            for (int i = 0; i < N; i++) { first += Math.Pow(state[i].Magnitude, 2); moved += Math.Pow(outS[i].Magnitude, 2); }
            Assert.Greater(Math.Abs(moved / first - 1), 1e-4, "the coherent terms move light between the fields");
            Assert.Close(Photons(state), Photons(outS), 1e-9, 0, "total photon number");
        }

        /// <summary>Two slow fields at one carrier with equal radii (both of the same grid) and a fast field: the fields, the state and the photon number
        /// of the combined fields, sum |A1 + A2|^2 / w + sum |A3|^2 / w (w per bin with self-steepening, else the carrier).</summary>
        internal static (Chi2Problem p, Complex[] state, Func<Complex[], double> photons, Func<Complex[], double> perField) SharedCarrier(ITransverseBasis basis, bool steep)
        {
            const double radius = 100e-6;
            var f = new[] { Field("slow", W0, 1.7, radius), Field("slow", W0, 1.7, radius), Field("fast", W0, 1.69998, radius) };
            var p = Problem(f, 1e-3, basis: basis, steep: steep);
            int m = basis?.M ?? 1;
            double area = Math.PI * radius * radius / 2, power = 0.5 / (W0 / C * N2 / area * 1e-3);
            var state = new Complex[3 * m * N];
            for (int j = 0; j < 3; j++)
            {
                var g = f[j].Grid; double amp = Math.Sqrt(power * (j == 0 ? 1 : j == 1 ? 0.6 : 0.2)) / (basis == null ? 1 : Math.Sqrt(area));
                var row = Spectrum(i => amp * Math.Exp(-Math.Pow((g.Time[i] - (j == 1 ? 20e-15 : 0)) / 60e-15, 2)) * Complex.FromPolarCoordinates(1, 0.7 * j));
                var block = new Complex[m * N];
                for (int q = 0; q < m; q++)
                {
                    double shape = basis == null ? 1 : Math.Exp(-basis.X[q] * basis.X[q] / (150e-6 * 150e-6));
                    for (int i = 0; i < N; i++) block[q * N + i] = row[i] * shape;
                }
                basis?.ToK(block, N);
                Array.Copy(block, 0, state, j * m * N, m * N);
            }
            double Weight(int j, int i) => steep ? f[j].Grid.OmegaAbsolute[i] : W0;
            double Sum(Complex[] state_, bool combined)
            {
                var a = (Complex[])state_.Clone();   // the state is in k space on a transverse basis: back to space, where Weights are the area elements
                if (basis != null)
                    for (int j = 0; j < 3; j++) { var b = new Complex[m * N]; Array.Copy(a, j * m * N, b, 0, m * N); basis.ToSpace(b, N); Array.Copy(b, 0, a, j * m * N, m * N); }
                double s = 0;
                for (int q = 0; q < m; q++)
                    for (int i = 0; i < N; i++)
                    {
                        Complex a1 = a[q * N + i], a2 = a[(m + q) * N + i], a3 = a[(2 * m + q) * N + i];
                        double slow = combined ? Math.Pow((a1 + a2).Magnitude, 2) : Math.Pow(a1.Magnitude, 2) + Math.Pow(a2.Magnitude, 2);
                        s += (basis == null ? 1 : basis.Weights[q]) * (slow / Weight(0, i) + Math.Pow(a3.Magnitude, 2) / Weight(2, i));
                    }
                return s;
            }
            return (p, state, a => Sum(a, true), a => Sum(a, false));
        }

        [Test(Reference = "two fields of one polarisation at one carrier are one wave: the isotropic chi(3) of the total field conserves the photon number of the combined field A1 + A2 and the orthogonal wave", Tolerance = "1e-9 after propagation")]
        public void PhotonNumber_Conserved_ForFieldsSharingACarrier()
        {
            foreach (var basis in new ITransverseBasis[] { null, new RadialBasis(12, 500e-6) })
                foreach (bool steep in new[] { true, false })
                {
                    var (p, state, photons, perField) = SharedCarrier(basis, steep);
                    var outS = Steppers.Propagate(p, state, new StepperSettings { Method = "rk4ip", FixedSteps = 400 }, new StepStatistics());
                    string what = (basis == null ? "1-D" : "radial") + ", steepening " + steep;
                    Console.WriteLine("    " + what + ": combined drift " + (photons(outS) / photons(state) - 1).ToString("E2") + ", per-field drift " + (perField(outS) / perField(state) - 1).ToString("E2"));
                    Assert.Greater(Math.Abs(perField(outS) / perField(state) - 1), 1e-4, what + ": the per-field sum is not an invariant");
                    Assert.Close(photons(state), photons(outS), 1e-9, 0, what + ": photon number of the combined field");
                }
        }

        [Test(Reference = "conservation of the photon number when the fields are far apart (type-II OPA 515 / 859 / 1288 nm, and two pumps with a signal between them): a four-wave process is kept with all its outputs or not at all; without self-steepening the photons counted at the carriers, sum E_j / w_j, are conserved", Tolerance = "1e-13 for the rate; 1e-9 after propagation")]
        public void PhotonNumber_Conserved_WithLargeOffsets()
        {
            double W(double ratio) => Math.Round(1.25 * ratio * W0 / Dw) * Dw;   // every carrier above the half window (positive frequencies only)
            var cases = new (string name, double[] ratio, string[] role, bool terms)[]
            {
                // carriers 2 : 1.2 : 0.8 -- A_s^2 A_i* lands near the pump, its partners near no field: the whole process is left out
                ("type-II OPA", new[] { 1.2, 0.8, 2.0 }, new[] { "fast", "slow", "slow" }, false),
                // 2 w_s = w_p + w_i to a few bins: the whole process is kept
                ("orthogonal pair", new[] { 1.0, 1.2, 0.8 }, new[] { "fast", "slow", "slow" }, true),
            };
            foreach (var (name, ratio, role, terms) in cases)
                foreach (bool steep in new[] { true, false })
                {
                    var fields = new Chi2Field[3];
                    for (int j = 0; j < 3; j++) fields[j] = Field(role[j], W(ratio[j]) + (terms && j == 0 ? 3 * Dw : 0), 1.7, (70 + 40 * j) * 1e-6);
                    var p = Problem(fields, 1e-3, steep: steep);
                    Assert.Equal(terms, p.FourWaveTerms > 0, name + ": " + p.FourWaveTerms + " terms");
                    double area = Math.PI * 100e-6 * 100e-6 / 2, power = 0.5 / (W0 / C * N2 / area * 1e-3);
                    var state = new Complex[3 * N];
                    for (int j = 0; j < 3; j++)
                    {
                        var g = fields[j].Grid; double amp = Math.Sqrt(power / (j + 1));
                        Array.Copy(Spectrum(i => amp * Math.Exp(-Math.Pow(g.Time[i] / 60e-15, 2)) * Complex.FromPolarCoordinates(1, 0.7 * j)), 0, state, j * N, N);
                    }
                    double Weight(int j, int i) => steep ? fields[j].Grid.OmegaAbsolute[i] : fields[j].Omega0;
                    double Photons(Complex[] a) { double s = 0; for (int j = 0; j < 3; j++) for (int i = 0; i < N; i++) s += Math.Pow(a[j * N + i].Magnitude, 2) / Weight(j, i); return s; }
                    var rate = Rate(p, state, 0.3e-3);
                    double flux = 0, scale = 0;
                    for (int j = 0; j < 3; j++)
                        for (int i = 0; i < N; i++)
                        {
                            var t = Complex.Conjugate(state[j * N + i]) * rate[j * N + i] / Weight(j, i);
                            flux += t.Real; scale += t.Magnitude;
                        }
                    Assert.Less(Math.Abs(flux) / scale, 1e-13, name + ", steepening " + steep + ": photon flux of the rate");
                    var outS = Steppers.Propagate(p, state, new StepperSettings { Method = "rk4ip", FixedSteps = 400 }, new StepStatistics());
                    Assert.Close(Photons(state), Photons(outS), 1e-9, 0, name + ", steepening " + steep + ": total photon number");
                }
        }

        private static RunResult Shg(string type, bool? fwm)
        {
            var el = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 5e-4, "interaction", O("process", "shg", "type", type), "beam", O("kind", "gaussian", "w0M", 100e-6), "output", "sh");
            if (fwm != null) el.Set("fourWaveMixing", fwm.Value);
            return Go(Sys(el), Spec(Gauss(1030e-9, 200e-15, 20e-6), O("compute", O("backend", "cpu"))));
        }

        [Test(Reference = "type-I SHG has no phase-sensitive chi(3) monomial inside the modelled bands: the run equals the one with fourWaveMixing false", Tolerance = "bit for bit")]
        public void ShgTypeI_HasNoFwmTerms()
        {
            var on = Shg("I", null); var off = Shg("I", false);
            Assert.Equal(0.0, on.Records[0].Values["fwmTerms"], "no terms");
            var a = on.Output.TemporalAx(); var b = off.Output.TemporalAx();
            for (int i = 0; i < a.Length; i++) { Assert.Equal(b[i], a[i], "Ax"); Assert.Equal(off.Output.TemporalAy()[i], on.Output.TemporalAy()[i], "Ay"); }
        }

        [Test(Reference = "type-II SHG has the coherent term between its two fundamentals; crossing beams leave it out and say so", Tolerance = "counts and notes")]
        public void ShgTypeII_ReportsItsTerms_AndNonCollinearBeamsLeaveThemOut()
        {
            var on = Shg("II", null); var off = Shg("II", false);
            Assert.Greater(on.Records[0].Values["fwmTerms"], 0, "terms");
            Assert.True(!off.Records[0].Values.ContainsKey("fwmTerms"), "no record without four-wave mixing");
            var a = on.Output.TemporalAx(); var b = off.Output.TemporalAx(); var ay = on.Output.TemporalAy(); var by = off.Output.TemporalAy();
            double diff = 0; for (int i = 0; i < a.Length; i++) diff = Math.Max(diff, (a[i] - b[i]).Magnitude + (ay[i] - by[i]).Magnitude);
            Assert.Greater(diff, 0, "the coherent term changes the output");
            var crossed = Go(Sys(O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 5e-4, "interaction", O("process", "opa", "type", "I", "noncollinearDeg", "magic"),
                "beam", O("kind", "gaussian", "w0M", 150e-6), "aux", A(O("role", "pump", "pulse", Gauss(515e-9, 200e-15, 1e-6), "beam", O("kind", "gaussian", "radiusM", 150e-6), "delayS", 0.0)),
                "output", "signal")), Spec(Gauss(800e-9, 200e-15, 1e-9), O("compute", O("backend", "cpu"))));
            Assert.True(!crossed.Records[0].Values.ContainsKey("fwmTerms"), "no record for crossing beams");
            Assert.True(crossed.Records[0].Notes.Any(x => x.Contains("non-collinear")), string.Join(" | ", crossed.Records[0].Notes));
        }
    }
}
