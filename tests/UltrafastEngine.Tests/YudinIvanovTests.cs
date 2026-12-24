// YudinIvanovTests.cs -- the Yudin-Ivanov sub-cycle birth shape of a PPT channel (ionization.subCycle; Physics/TunnelRates.cs).
// Reference: Yudin and Ivanov, Phys. Rev. A 64, 013409 (2001), eq. 1-2 as quoted in arXiv:2103.03091; only the exponents are used.
using System;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class YudinIvanovTests
    {
        private const double IpAr = 15.760, AuField = 5.14220674763e11, AuTime = 2.4188843265857e-17;
        private static readonly double IpAu = IpAr * 1.602176634e-19 / 4.3597447222071e-18;

        [Test(Reference = "sigma0 F^2 / omega^3 = (2 kappa^3 / 3F) g(gamma) (the PPT exponent) and sigma1 = the PPT alpha", Tolerance = "1e-12")]
        public void Exponents_EqualThePptExponentAndAlpha()
        {
            double w = W(800e-9) * AuTime, kappa = Math.Sqrt(2 * IpAu);
            foreach (double g in new[] { 0.1, 1.0, 5.0 })
            {
                double F = w * kappa / g, sq = Math.Sqrt(1 + g * g);
                double lnC = Math.Log(1 + 2 * g * sq + 2 * g * g);
                double sigma0 = 0.5 * (g * g + 0.5) * lnC - 0.5 * g * sq, sigma1 = lnC - 2 * g / sq;
                double asg = Math.Log(g + sq), gg = 3 / (2 * g) * ((1 + 1 / (2 * g * g)) * asg - sq / (2 * g));
                Assert.Close(2 * kappa * kappa * kappa / (3 * F) * gg, sigma0 * F * F / (w * w * w), 1e-12, 0, "crest exponent at gamma " + g);
                Assert.Close(2 * (asg - g / sq), sigma1, 1e-12, 0, "sigma1 = alpha at gamma " + g);
                Assert.Close(sigma1, YudinIvanovRate.SigmaOne(g), 1e-12, 0, "engine sigma1 at gamma " + g);
            }
        }

        [Test(Reference = "f = <2 sin^2 phi> with weight exp(-b sin^2 phi) = 1 - I1(b/2) / I0(b/2) (quadrature)", Tolerance = "1e-10")]
        public void DriftFraction_ClosedFormEqualsQuadrature()
        {
            foreach (double b in new[] { 0.01, 1.0, 10.0, 100.0, 1e4 })
            {
                // the weight is symmetric about 0 and pi/2 and negligible beyond sin^2 phi = 60 / b
                double hi = b > 60 ? Math.Asin(Math.Sqrt(60 / b)) : Math.PI / 2;
                int m = 2000; double h = hi / m, num = 0, den = 0;
                for (int j = 0; j <= m; j++)
                {
                    double phi = j * h, s = Math.Sin(phi), w = Math.Exp(-b * s * s), c = j == 0 || j == m ? 1 : (j % 2 == 1 ? 4 : 2);
                    num += c * 2 * s * s * w; den += c * w;
                }
                Assert.Close(num / den, YudinIvanovRate.DriftFraction(b), 1e-10, 0, "b = " + b);
            }
        }

        [Test(Reference = "asymptotic I1/I0 = 1 - 1/(2x) - 1/(8x^2): b f -> 1; series: 1 - f -> b/4 ... b/2", Tolerance = "within 1/b and b^2")]
        public void DriftFraction_Limits()
        {
            foreach (double b in new[] { 1e3, 1e4 })
                Assert.Close(1, b * YudinIvanovRate.DriftFraction(b), 0, 1.0 / b, "b f at b = " + b);
            double small = 1e-3;
            // 1 - f = I1(b/2)/I0(b/2) = b/4 - b^3/128 + ...
            Assert.Close(small / 4, 1 - YudinIvanovRate.DriftFraction(small), 0, small * small, "1 - f at b = 1e-3");
        }

        [Test(Reference = "derived: with x = 3F/kappa^3, f_YI = x + x^2/2 (the Bessel asymptotics at b = 1/x) and, from the Gaussian integral of the ADK rate W(F cos phi), "
            + "f_qs = x + (p - 7/2) x^2 / 2 with p = 2n* - 1, so (f_YI - f_qs) / x^2 -> (9/2 - p) / 2", Tolerance = "1 % after removing the O(x) term (x = 0.01 and 0.005, gamma = 0.001)")]
        public void TunnelLimit_AgreesWithTheQuasiStaticDriftFraction()
        {
            double kappa = Math.Sqrt(2 * IpAu), p = 2 / kappa - 1;
            double Diff(double x)
            {
                double F = x * kappa * kappa * kappa / 3, w = 0.001 * F / kappa;   // gamma = w kappa / F = 0.001
                double lambda = 2 * Math.PI * C * AuTime / w, e0 = F * AuField;
                var ppt = new PptRate(IpAr, W(lambda), 1, 1, 1);
                double yi = BirthPhase.DriftFraction(new YudinIvanovRate(ppt), e0), qs = BirthPhase.DriftFraction(ppt, e0);
                Console.WriteLine($"    x = {x}: f_YI / x = {yi / x:G7}, f_qs / x = {qs / x:G7}");
                Assert.Close(1, yi / x, 2 * x, 0, "f_YI -> 3F/kappa^3"); Assert.Close(1, qs / x, 2 * x, 0, "f_qs -> 3F/kappa^3");
                return (yi - qs) / (x * x);
            }
            double d = 2 * Diff(0.005) - Diff(0.01);
            Assert.Close((4.5 - p) / 2, d, 0.01, 0, "next-order difference (f_YI - f_qs) / x^2");
        }

        private static RunResult Cell(bool carrier, string subCycle, double cep = 0, JsonObject ionMore = null, JsonValue polarization = null, JsonObject secondColour = null)
        {
            var (sys, run) = CellSpec(carrier, subCycle, cep, ionMore, polarization, secondColour);
            return Simulation.Run(sys, run);
        }

        private static (SystemDescription, Specs.RunSpec) CellSpec(bool carrier, string subCycle, double cep = 0, JsonObject ionMore = null, JsonValue polarization = null, JsonObject secondColour = null, JsonArray overrides = null)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("gas", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            var ion = O("model", "ppt", "avalanche", false, "recombinationTimeS", 1e30, "skipNegligible", false, "collisionTimeS", 1e-3);
            if (subCycle != null) ion.Set("subCycle", subCycle);
            if (ionMore != null) foreach (var kv in ionMore) ion.Set(kv.Key, kv.Value);
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "gas", "lengthM", 2e-8, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", ion)));
            var run = O("format", "ultrafast-run", "version", 2, "physics", carrier ? O("selfSteepening", false, "fieldMode", "carrier", "fieldHarmonic", 24) : O("selfSteepening", false), "stepper", O("tolerance", 1e-10));
            // 1e14 W/cm^2 peak in 1e-7 m^2
            var pulse = Gauss(800e-9, 30e-15, 1e18 * 1e-7 * 30e-15 / Math.Sqrt(4 * Math.Log(2) / Math.PI));
            pulse.Set("cepRad", cep);
            if (polarization != null) pulse.Set("polarization", polarization);
            if (secondColour != null) pulse.Set("secondColour", secondColour);
            run.Set("pulse", pulse);
            if (overrides != null) run.Set("overrides", overrides);
            return (SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        // Inside one optical cycle: the density the plasma integrates from a prescribed linearly polarised field (256 samples per cycle,
        // rk4) against a fine quadrature of W_PPT(I) S(b(I), sin^2(w t)), where the field is sqrt(2 I) cos(w t). The births then peak at the
        // field crests and dip at the zero crossings by exp(-b); a phase-blind rate (S = 1) or the shape a quarter cycle off (cos^2 for sin^2)
        // gives increments that differ from these by tens of per cent.
        [Test(Reference = "direct quadrature of d rho/dt = W_PPT(I) S(b(I), sin^2 phi) (N - rho), E = sqrt(2 I) cos phi, phi = w t, over each sample interval of the central cycles (Simpson, 32 points)", Tolerance = "1e-3 of the largest increment")]
        public void CarrierResolved_BirthsWithinACycleFollowThePhaseShape()
        {
            var (sys, run) = CellSpec(true, "yudinIvanov", 0, O("integrator", "rk4"));
            var compiled = Compiler.Compile(sys, run);
            var seg = compiled.Elements[0].Nonlinear;
            var plasma = (PlasmaResponse)seg.Medium.ExtraResponses.Single(x => x is PlasmaResponse);
            var yi = (YudinIvanovRate)plasma.Channels.Single().Rate;
            double w0 = W(800e-9), tau = 30e-15, i0 = 1e18, area = 1e-7, nN = plasma.Channels[0].DensityM3, dt = 2 * Math.PI / w0 / 256;
            int n = 2 * (int)Math.Round(40e-15 / dt) + 1;
            var t = Enumerable.Range(0, n).Select(i => (i - n / 2) * dt).ToArray();
            double Env(double x) => i0 * Math.Exp(-4 * Math.Log(2) * x * x / (tau * tau));
            var I = t.Select(Env).ToArray();
            var inst = t.Select(x => 2 * Env(x) * Math.Cos(w0 * x) * Math.Cos(w0 * x)).ToArray();
            var ctx = new ResponseContext
            {
                T = t, TLab = t, ElementLength = 2e-8, Intensity = I, InstantIntensity = inst, Field = t.Select((x, i) => Math.Sign(Math.Cos(w0 * x)) * Math.Sqrt(inst[i] * area)).ToArray(),
                Omega0 = w0, CarrierResolved = true, EffectiveAreaM2 = area, ElementId = "cell", N0 = seg.Material.IndexAt(w0)
            };
            var rho = new double[n];
            plasma.History(ctx, rho, new double[n], null, new double[n]);
            double Rate(double x, Func<double, double> sin2) => yi.Rate(Env(x)) * YudinIvanovRate.Shape(yi.B(Env(x)), sin2(x));
            double Integral(double a, double b, Func<double, double> sin2)
            {
                const int m = 32; double h = (b - a) / m, sum = Rate(a, sin2) + Rate(b, sin2);
                for (int j = 1; j < m; j++) sum += (j % 2 == 1 ? 4 : 2) * Rate(a + j * h, sin2);
                return sum * h / 3;
            }
            Func<double, double> sinSq = x => Math.Sin(w0 * x) * Math.Sin(w0 * x), cosSq = x => Math.Cos(w0 * x) * Math.Cos(w0 * x);
            // the cumulative integral from the start, so that the depletion N - rho is exact
            double cum = 0, cumCos = 0, worst = 0, peak = 0, low = double.MaxValue, worstCos = 0, worstFlat = 0;
            int from = n / 2 - 256, to = n / 2 + 256;
            for (int i = 0; i + 1 < n && i < to; i++)
            {
                double c0 = cum, cc0 = cumCos;
                cum += Integral(t[i], t[i + 1], sinSq); cumCos += Integral(t[i], t[i + 1], cosSq);
                if (i < from) continue;
                double want = nN * (Math.Exp(-c0) - Math.Exp(-cum)), got = rho[i + 1] - rho[i];
                double cosAlt = nN * (Math.Exp(-cc0) - Math.Exp(-cumCos));
                double plainAlt = nN * Math.Exp(-c0) * yi.Rate(Env(t[i] + 0.5 * dt)) * dt;   // S = 1
                peak = Math.Max(peak, want); low = Math.Min(low, want);
                worst = Math.Max(worst, Math.Abs(got - want));
                worstCos = Math.Max(worstCos, Math.Abs(cosAlt - want)); worstFlat = Math.Max(worstFlat, Math.Abs(plainAlt - want));
            }
            Console.WriteLine($"    b at the peak {yi.B(i0):G4}; increments vary by {peak / low:G4} within a cycle; engine {worst / peak:E2}, S = 1 {worstFlat / peak:E2}, cos^2 {worstCos / peak:E2} of the largest");
            Assert.Greater(peak / low, 3.0, "the births depend on the phase");
            Assert.Greater(worstFlat / peak, 0.1, "a phase-blind rate would fail this gate");
            Assert.Greater(worstCos / peak, 0.1, "the shape a quarter cycle off would fail this gate");
            Assert.Less(worst / peak, 1e-3, "increments of the density within the central cycles");
        }

        [Test(Reference = "the Yudin-Ivanov phase is read from E^2 = 2 <E^2> cos^2 phi, which holds for a linearly polarised field of one colour only: circular light and a second colour are refused with the cause and the fix", Tolerance = "exact")]
        public void EllipticalOrTwoColourPulse_IsRefused()
        {
            string Message(Action a) { try { a(); } catch (ModelException e) { return e.Message; } return ""; }
            var circ = Message(() => Cell(true, "yudinIvanov", 0, null, "rcp"));
            Assert.True(circ.Contains("elliptical") && circ.Contains("quasiStatic"), "circular: " + circ);
            var two = Message(() => Cell(true, "yudinIvanov", 0, null, null, O("energyFraction", 0.1)));
            Assert.True(two.Contains("one colour") && two.Contains("quasiStatic"), "two colours: " + two);
            Assert.Greater(Cell(true, "yudinIvanov", 0, null, "45").Records[0].Values["peakElectronDensityM3"], 0.0, "linear at 45 degrees runs");
            Assert.Greater(Cell(true, "quasiStatic", 0, null, "rcp").Records[0].Values["peakElectronDensityM3"], 0.0, "quasi-static with circular light runs");
        }

        [Test(Reference = "direct quadrature of W(t) = W_PPT(I(t)) S(b(I(t)), sin^2(w t + CEP)) over the analytic Gaussian pulse, n (1 - exp(-int W dt)); S averages to 1 over a cycle", Tolerance = "1e-3")]
        public void CarrierResolved_DensityIsTheShapedPptRateOfTheFieldPhase()
        {
            var yi = new YudinIvanovRate(new PptRate(IpAr, W(800e-9), 1, 1, 1));
            double rhoN = 1e5 / (1.380649e-23 * 293.15), tau = 30e-15, w0 = W(800e-9);
            foreach (double cep in new[] { 0.0, Math.PI / 2 })
            {
                int m = 200000; double dt = 200e-15 / m, s = 0, plain = 0;
                for (int i = 0; i < m; i++)
                {
                    double t = -100e-15 + (i + 0.5) * dt, I = 1e18 * Math.Exp(-4 * Math.Log(2) * t * t / (tau * tau)), sn = Math.Sin(w0 * t + cep);
                    s += yi.Rate(I) * YudinIvanovRate.Shape(yi.B(I), sn * sn) * dt; plain += yi.Rate(I) * dt;
                }
                double want = rhoN * (1 - Math.Exp(-s)), got = Cell(true, "yudinIvanov", cep).Records[0].Values["peakElectronDensityM3"];
                Console.WriteLine($"    CEP {cep:F3}: carrier-resolved {got:G7}, quadrature {want:G7}, against the cycle-averaged PPT density {got / (rhoN * (1 - Math.Exp(-plain))) - 1:E2}");
                Assert.Close(want, got, 1e-3, 0, "carrier-resolved density, CEP " + cep);
            }
        }

        [Test(Reference = "the envelope model takes the cycle-averaged PPT rate: the shape changes only the drift energy", Tolerance = "bit identical density")]
        public void Envelope_DensityDoesNotDependOnTheShape()
        {
            Assert.True(Cell(false, null).Records[0].Values["peakElectronDensityM3"] == Cell(false, "yudinIvanov").Records[0].Values["peakElectronDensityM3"], "density");
        }

        /// <summary>2 mm of argon at 1 bar, 800 nm, 20 fs on 1e-8 m^2 (fixed rk4ip steps, carrier-resolved with self-steepening), PPT with the
        /// Yudin-Ivanov shape.</summary>
        private static RunResult StrongArgon(double energyJ, JsonObject ionMore = null)
        {
            var ion = O("model", "ppt", "skipNegligible", false, "subCycle", "yudinIvanov");
            if (ionMore != null) foreach (var kv in ionMore) ion.Set(kv.Key, kv.Value);
            var el = O("id", "p", "type", "bulk", "material", "argon", "lengthM", 2e-3, "beam", O("kind", "constant", "areaM2", 1e-8), "ionization", ion);
            var s = O("format", "ultrafast-system", "version", 2, "name", "argon", "elements", A(el), "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0))));
            var run = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 20e-15, "energyJ", energyJ),
                "grid", O("auto", false, "n", 2048, "windowS", 1e-12), "physics", O("fieldMode", "carrier", "selfSteepening", true, "raman", false),
                "stepper", O("method", "rk4ip"), "compute", O("backend", "cpu"));
            return Simulation.Run(SystemDescription.FromJson(s), Specs.RunSpec.FromJson(run));
        }

        // The ionisation power of Yudin-Ivanov births is paid by the field in proportion to E^2 within each cycle (P = g Ip (I_inst / I) / (2 - f)):
        // births at a zero crossing (exp(-b) of the crest rate) cannot be paid by the instantaneous field there. Dividing g Ip by I_inst instead was
        // singular at every zero crossing, and the 1e-6 floor that cut it switched single samples on and off: a 1e-13 change of the input energy then
        // moved the output spectrum by 5e-3 (L2, mostly near the third harmonic) and the field by 1.4 % of its peak at one sample.
        [Test(Reference = "perturbation stability: a smooth solver answers a 1e-13 relative change of the input energy with a field change of the same order (the PPT and ADK carrier-resolved runs of this cell move by 3e-13; the singular booking moved 5e-3)", Tolerance = "1e-10 (spectral L2)")]
        public void CarrierResolved_StrongArgon_IsStableUnderATinyChangeOfTheInput()
        {
            var a = StrongArgon(3e-4); var b = StrongArgon(3e-4 * (1 + 1e-13));
            double num = 0, den = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) { num += (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude * (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude; den += a.Output.Ax[i].Magnitude * a.Output.Ax[i].Magnitude; }
            double rel = Math.Sqrt(num / den);
            Console.WriteLine($"    density {a.Records[0].Values["peakElectronDensityM3"]:E4} /m^3, spectral change {rel:E2} for a 1e-13 change of the energy");
            Assert.Greater(a.Records[0].Values["peakElectronDensityM3"], 1e23, "the cell ionises strongly");
            Assert.Less(rel, 1e-10, "output spectrum, relative L2");
        }

        [Test(Reference = "energy conservation: with the plasma index set to 0 (no Drude drift energy) the field pays Ip per electron, rho_final Ip A L (as the quasi-static crest booking of ADK does: IonizationRateOverrideTests); measured 4e-7, and 1.0e-3 low without the scale of the E^2 weights", Tolerance = "1e-5")]
        public void CarrierResolved_FieldPaysIpPerElectron()
        {
            var (sys, run) = CellSpec(true, "yudinIvanov", overrides: A(O("target", "element:cell", "property", "plasmaIndex", "mode", "replace", "model", "0*rho")));
            var r = Simulation.Run(sys, run);
            double rho = r.Records[0].Values["peakElectronDensityM3"], perElectronEv = (r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ()) / (rho * 1e-7 * 2e-8) / 1.602176634e-19;
            Console.WriteLine($"    density {rho:E4} /m^3, {perElectronEv:F6} eV per electron (Ip {IpAr} eV)");
            Assert.Close(IpAr, perElectronEv, 1e-5, 0, "energy per electron (eV)");
        }

        [Test(Reference = "regression: ionization.subCycle quasiStatic is the default", Tolerance = "bit identical")]
        public void QuasiStaticDefault_IsBitIdentical()
        {
            foreach (bool carrier in new[] { false, true })
            {
                var a = Cell(carrier, null); var b = Cell(carrier, "quasiStatic");
                for (int i = 0; i < a.Output.Grid.N; i++) Assert.True(a.Output.Ax[i] == b.Output.Ax[i], "field at " + i);
                Assert.True(a.Records[0].Values["peakElectronDensityM3"] == b.Records[0].Values["peakElectronDensityM3"], "density");
            }
        }
    
        [Test(Reference = "energy conservation: per optical period the shaped Yudin-Ivanov power sums to the period's g Ip; a period whose shape is zero books its power cycle-averaged instead of dropping it", Tolerance = "1e-14")]
        public void ShapedPower_IsBookedPerPeriodAndNeverDropped()
        {
            // two periods of four samples: the first shaped (1, 3, 0, 0) for targets summing to 2; the second has no shape (zero instantaneous
            // intensity) for a target of 0.5
            var shaped = new[] { 1.0, 3.0, 0, 0, 0, 0, 0, 0 };
            var targets = new[] { 0.5, 0.5, 0.5, 0.5, 0, 0.25, 0.25, 0 };
            var qs = new double[8]; var cyc = new double[8];
            PlasmaRates.DistributeShaped(shaped, targets, 4, qs, cyc);
            Assert.Close(0.5, qs[0], 1e-14, 0, "first period: scale 2 / 4"); Assert.Close(1.5, qs[1], 1e-14, 0, "first period, crest");
            Assert.Close(0.25, cyc[5], 1e-14, 0, "second period: booked cycle-averaged at its own samples");
            Assert.Close(targets.Sum(), qs.Sum() + cyc.Sum(), 1e-14, 0, "nothing dropped");
            // without a cycle-averaged array the unshaped period still books its power
            var qs2 = new double[8];
            PlasmaRates.DistributeShaped(shaped, targets, 4, qs2, null);
            Assert.Close(targets.Sum(), qs2.Sum(), 1e-14, 0, "nothing dropped (no cycle-averaged array)");
        }
    }
}
