// CoatingTwoPolarisationTests.cs -- work package B1: the Level 1 nonlinear coating (fitting plugin `coating` operator, plugins/fitting/src/CoatingNonlinear.cs)
// with both transverse components (Ex, Ey) at (near-)normal incidence: the core vector Kerr term weighted by n2 Leff(omega) in the Hermitian form
// (G M + M G) / 2 (core Physics/Nonlinear.cs WeightedHalfVector), the linear part diag(r_x, r_y). Docs: docs/plugins/coatings.md#two-polarisations-ner-with-a-coating.
// References: (1) a core bulk element with n2 L = sum of n2 Leff (same B, Kerr only, no dispersion) built through the engine; (2) isotropic-Kerr nonlinear
// ellipse rotation theta = B sin(2 chi) / 3 at the pulse peak (Maker, Terhune & Savage, PRL 12, 507 (1964)); circular light sees 2/3 of the linear index
// and keeps its state (Boyd, Nonlinear Optics, 3rd ed., sec. 4.2); (3) energy conservation of the Hermitian form; (4) a core mirror (InterfaceTerm) at
// normal incidence has the Jones matrix r 1, as the operator's linear part; (5) a single-polarisation run pinned to the numbers of the code before B1.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: Level 1 nonlinear coating with two polarisations (B1)")]
    public class CoatingTwoPolarisationTests
    {
        private const double Lam = 1030e-9, Area = 1e-8;

        /// <summary>A 12-pair quarter-wave mirror at 1030 nm (H 2.1, n2 7e-19; L 1.45, n2 2.5e-20) on a 1.45 substrate in air.</summary>
        internal static JsonObject QwStack() => O("incident", O("n", 1.0), "substrate", O("n", 1.45), "designWavelengthM", Lam,
            "layers", new JsonArray(Enumerable.Range(0, 25).Select(i => (JsonValue)(i % 2 == 0 ? O("n", 2.1, "name", "H", "qwot", 1.0) : O("n", 1.45, "name", "L", "qwot", 1.0))).ToArray()));
        private static JsonObject QwN2() => O("H", 7e-19, "L", 2.5e-20);
        private static JsonObject Tr(string id, IEnumerable<JsonObject> ops) { var o = O("id", id, "type", "transform"); o.Set("operators", new JsonArray(ops.Select(x => (JsonValue)x).ToArray())); return o; }
        private static SystemDescription SysM(JsonObject materials, params JsonObject[] elements)
        {
            var s = O("format", "ultrafast-system", "name", "coating2pol", "materials", materials);
            s.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(s);
        }
        private static RunSpec Run(JsonObject pulse, bool ss, int n, double window)
            => Spec(pulse, O("grid", O("auto", false, "n", n, "windowS", window), "physics", O("selfSteepening", ss, "raman", false), "stepper", O("tolerance", 1e-10)));
        /// <summary>Gaussian pulse, polarisation ellipse at azimuth <paramref name="angleDeg"/> with tan chi = ellipticity (null: x only).</summary>
        private static JsonObject Pulse(double fwhm, double p, double? angleDeg = null, double chi = 0)
        {
            var o = O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", fwhm, "peakPowerW", p);
            if (angleDeg != null) o.Set("polarization", O("angleDeg", angleDeg.Value, "ellipticity", Math.Tan(chi)));
            return o;
        }
        private static double MaxRelDiff(Complex[] a, Complex[] b, double scale)
        {
            double d = 0;
            for (int i = 0; i < a.Length; i++) d = Math.Max(d, (a[i] - b[i]).Magnitude);
            return d / scale;
        }
        private static double PeakMag(PulseField p) => Math.Max(p.Ax.Max(z => z.Magnitude), p.Ay.Max(z => z.Magnitude));
        private static int PeakIndex(Complex[] ax, Complex[] ay)
        {
            int k = 0; double m = -1;
            for (int i = 0; i < ax.Length; i++) { double v = ax[i].Magnitude * ax[i].Magnitude + ay[i].Magnitude * ay[i].Magnitude; if (v > m) { m = v; k = i; } }
            return k;
        }
        private static double Azimuth(Complex ex, Complex ey) => 0.5 * Math.Atan2(2 * (ex * Complex.Conjugate(ey)).Real, ex.Magnitude * ex.Magnitude - ey.Magnitude * ey.Magnitude);
        private static double B(RunResult r) => r.Records.Sum(x => x.BIntegralRad);

        // ------------------------------------------------------------------ (5) regression: one polarisation is unchanged

        [Test(Category = "transform", Reference = "regression: a single-polarisation run (12-pair stack at 2 deg, Kerr + 4-photon carriers + linear r, self-steepening, two bounces) gives the numbers the code gave before WP B1 (stored 2026-12-07)", Tolerance = "1e-10 relative")]
        public void OnePolarisation_IsUnchangedByTheTwoPolarisationPath()
        {
            JsonObject Op() => O("kind", "coating", "stack", QwStack(), "n2M2PerW", QwN2(), "aoiDeg", 2.0, "areaM2", Area,
                "carriers", O("material", "H", "order", 4, "sigmaK", 1e-62, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15));
            var r = Go(Sys(Tr("m", new[] { Op(), Op() })), Run(Pulse(60e-15, 3e9), true, 2048, 4e-12));
            var a = r.Output.Ax; int n = a.Length;
            Assert.Close(0.00019150457755398714, r.Output.TotalEnergyJ(), 1e-10, 0, "output energy");
            Assert.Close(0.5664001655618458, r.Records[0].BIntegralRad, 1e-10, 0, "B");
            Assert.Close(1.505325669333034E+22, r.Records[0].Values["peakCarrierDensityM3"], 1e-10, 0, "carrier density");
            var pinned = new[] { (n / 2, 2352801.8654546756, 800579.9636213358), (n / 2 + 7, 2180926.9822557084, 776412.8709521486),
                (n / 2 - 13, 1735403.834126424, 736076.9814315955), (n / 2 + 40, 104295.42530895969, 329472.8625161486) };
            foreach (var (i, re, im) in pinned)
                Assert.Less((a[i] - new Complex(re, im)).Magnitude / 2352801.8654546756, 1e-10, "Ax at bin " + i);
            Assert.True(r.Output.Ay.All(z => z == Complex.Zero), "y stays empty");
        }

        // ------------------------------------------------------------------ (1) equivalence with a core bulk element

        [Test(Category = "transform", Reference = "a core bulk element (constant index, constant beam, Raman off) with n2 L = N n2 Leff is N bounces of a flat n2 Leff: the same isotropic vector Kerr term (XPM 2/3, coherent 1/3) and B, in both components; linear light at 45 deg and an ellipse (chi = 0.25) at 45 deg, with and without self-steepening", Tolerance = "1e-8 of the peak field (measured 1.5e-12), B 1e-9 (1e-5 with self-steepening: the core integrates the B of the changing pulse)")]
        public void FlatCoating_TwoPolarisations_EqualsACoreBulkElement()
        {
            const int N = 3; const double n2Leff = 2e-19, L = 10e-6, fwhm = 200e-15;
            // a short plate (n2 = N n2Leff / L): a long one carries a linear phase n omega L / c of 1e8 rad whose rounding costs about 2e-6 of the field
            double n2 = N * n2Leff / L, p0 = 1.5 * Area / (W(Lam) / C * N * n2Leff);   // B = 1.5 rad in all
            var mats = O("glass", FlatMaterial(n2));
            foreach (bool ss in new[] { false, true })
                foreach (double chi in new[] { 0.0, 0.25 })
                {
                    var ops = Enumerable.Range(0, N).Select(_ => O("kind", "coating", "gammaTable", O("wavelengthsNm", new[] { 1030.0 }, "n2LeffM3PerW", new[] { n2Leff }), "areaM2", Area, "selfSteepening", ss));
                    var rc = Go(SysM(mats, Tr("m", ops)), Run(Pulse(fwhm, p0, 45, chi), ss, 4096, 6e-12));
                    var rb = Go(SysM(mats, O("id", "plate", "type", "bulk", "material", "glass", "lengthM", L, "beam", O("kind", "constant", "areaM2", Area))), Run(Pulse(fwhm, p0, 45, chi), ss, 4096, 6e-12));
                    string what = "chi " + chi + ", selfSteepening " + ss;
                    double scale = PeakMag(rb.Output), dx = MaxRelDiff(rc.Output.Ax, rb.Output.Ax, scale), dy = MaxRelDiff(rc.Output.Ay, rb.Output.Ay, scale);
                    Console.WriteLine("    " + what + ": B " + B(rc).ToString("F4") + " / " + B(rb).ToString("F4") + ", field difference x " + dx.ToString("E2") + ", y " + dy.ToString("E2"));
                    if (!ss && chi == 0)
                    {
                        // linear light without self-steepening: both components take the phase k0 N n2 Leff P(t) / A exactly (SPM of the total power)
                        var ti = rc.Input.TemporalAx(); var tiy = rc.Input.TemporalAy(); var to = rc.Output.TemporalAx(); double d = 0, mm = ti.Max(z => z.Magnitude);
                        for (int i = 0; i < ti.Length; i++)
                            d = Math.Max(d, (ti[i] * Complex.FromPolarCoordinates(1, W(Lam) / C * N * n2Leff * (ti[i].Magnitude * ti[i].Magnitude + tiy[i].Magnitude * tiy[i].Magnitude) / Area) - to[i]).Magnitude);
                        Assert.Less(d / mm, 1e-8, "linear light: A(t) exp(i k0 N n2 Leff P(t) / A)");
                    }
                    Assert.Greater(RmsSpectralWidth(rb.Output) / RmsSpectralWidth(rb.Input), 1.3, "a real Kerr broadening (" + what + ")");
                    Assert.Less(dx, 1e-8, "x component = core bulk element (" + what + ")");
                    Assert.Less(dy, 1e-8, "y component = core bulk element (" + what + ")");
                    // the core integrates max_t dn over z, the operator takes it on the input pulse: equal without self-steepening, 3e-6 apart with it (the peak moves)
                    Assert.Close(B(rb), B(rc), ss ? 1e-5 : 1e-9, 0, "B = the core bulk element's (" + what + ")");
                }
        }

        // ------------------------------------------------------------------ (2) NER

        [Test(Category = "ner", Reference = "nonlinear ellipse rotation for an isotropic instantaneous chi(3) at the pulse peak: theta = B_lin sin(2 chi) / 3 (Maker, Terhune & Savage, PRL 12, 507 (1964)); four bounces off a 12-pair quarter-wave stack with its linear r at normal incidence (r_s = r_p: a common factor that does not turn the ellipse); circular light keeps its state and at 1.5 times the power has the spectrum of linear light (2/3 of the linear index; Boyd, Nonlinear Optics, sec. 4.2)", Tolerance = "1 % (rotation, as NerTests: the weight varies by 1e-4 over the band); 1e-9 (circular state); 1e-6 (circular / linear spectrum)")]
        public void CoatingNer_RotationIsBsin2chiOverThree_CircularIsTwoThirds()
        {
            const int N = 4; const double fwhm = 1e-12;
            JsonObject Op() => O("kind", "coating", "stack", QwStack(), "n2M2PerW", QwN2(), "areaM2", Area, "selfSteepening", false);
            RunResult Go1(JsonObject pulse) => Go(Sys(Tr("m", Enumerable.Range(0, N).Select(_ => Op()))), Run(pulse, false, 4096, 12e-12));
            // the peak power for B_lin = 0.5 rad per bounce, from the stack's n2 Leff at the carrier
            double g = Go1(Pulse(fwhm, 1e6)).Records[0].Values["coatingN2LeffM3PerW"];
            double p0 = 0.5 * Area / (W(Lam) / C * g);
            Console.WriteLine("    n2 Leff(carrier) " + g.ToString("G4") + " m^3/W, peak power " + p0.ToString("G4") + " W");
            var lin = Go1(Pulse(fwhm, p0, 45, 0));
            double bl = B(lin);
            Assert.Close(N * 0.5, bl, 1e-3, 0, "B of linear light");
            // linear light at 45 deg stays linear: each component is the one-polarisation (scalar) run with the same total power over sqrt 2, with the
            // frequency-dependent weight of the stack (the vector and scalar weighted forms agree)
            var xo = Go1(Pulse(fwhm, p0));
            Assert.Less(MaxRelDiff(lin.Output.Ax.Select(z => z * Math.Sqrt(2)).ToArray(), xo.Output.Ax, xo.Output.Ax.Max(z => z.Magnitude)), 1e-9, "45 deg x = one-polarisation run / sqrt 2");
            Assert.Less(MaxRelDiff(lin.Output.Ay, lin.Output.Ax, xo.Output.Ax.Max(z => z.Magnitude)), 1e-9, "45 deg: y = x");
            foreach (double chi in new[] { 0.1, 0.25 })
            {
                var r = Go1(Pulse(fwhm, p0, 45, chi));
                var ix = r.Input.TemporalAx(); var iy = r.Input.TemporalAy(); var ox = r.Output.TemporalAx(); var oy = r.Output.TemporalAy();
                int k = PeakIndex(ix, iy);
                double rot = Azimuth(ox[k], oy[k]) - Azimuth(ix[k], iy[k]);
                Console.WriteLine("    chi " + chi + ": rotation " + rot.ToString("F5") + " rad, analytic " + (bl * Math.Sin(2 * chi) / 3).ToString("F5") + ", B " + B(r).ToString("F4"));
                Assert.Close(bl * Math.Sin(2 * chi) / 3, Math.Abs(rot), 0.01, 0, "theta = B sin(2 chi) / 3 at chi = " + chi);
                Assert.Close(1 - Math.Pow(Math.Sin(2 * chi), 2) / 3, B(r) / bl, 1e-3, 0, "B of the ellipse = 1 - sin^2(2 chi) / 3 of linear light (chi = " + chi + ")");
            }
            // circular light: the state is kept (|Ax| = |Ay|, phase difference pi / 2 at every sample above 1e-3 of the peak)
            var cir = Go1(Pulse(fwhm, 1.5 * p0, 0, Math.PI / 4));
            var cx = cir.Output.TemporalAx(); var cy = cir.Output.TemporalAy(); double pk = cx.Max(z => z.Magnitude);
            double dev = 0;
            for (int i = 0; i < cx.Length; i++) if (cx[i].Magnitude > 1e-3 * pk) dev = Math.Max(dev, (cy[i] / cx[i] - (cir.Input.TemporalAy()[i] / cir.Input.TemporalAx()[i])).Magnitude);
            Assert.Less(dev, 1e-9, "circular light stays circular");
            Assert.Close(bl, B(cir), 1e-3, 0, "circular at 1.5 x the power has the B of linear light (2/3 of the index)");
            var sl = lin.Output.SpectralIntensity(); var sc = cir.Output.SpectralIntensity();
            double ml = sl.Max(), mc = sc.Max(), sdev = 0;
            for (int i = 0; i < sl.Length; i++) sdev = Math.Max(sdev, Math.Abs(sl[i] / ml - sc[i] / mc));
            Assert.Less(sdev, 1e-6, "circular at 1.5 x the power has the spectrum of linear light");
            Assert.Greater(RmsSpectralWidth(lin.Output) / RmsSpectralWidth(lin.Input), 1.3, "a real Kerr broadening");
        }

        // ------------------------------------------------------------------ (3) energy

        [Test(Category = "transform", Reference = "energy: the Hermitian weighted vector Kerr term (G M + M G) / 2, M the Hermitian 2x2 isotropic-Kerr matrix, conserves the energy of both components for any n2 Leff(omega): a 30 fs ellipse at the edges of a chirped stack", Tolerance = "1e-9")]
        public void KerrWeight_TwoPolarisations_ConservesTheEnergy()
        {
            var op = O("kind", "coating", "stack", GpuTests.ChirpedStack(), "n2M2PerW", O("H", 7e-19, "L", 2.5e-20), "linear", false, "areaM2", Area, "selfSteepening", false);
            var r = Go(Sys(Tr("m", new[] { op })), Run(Pulse(30e-15, 1.5e9, 30, 0.3), false, 4096, 2e-12));
            double drift = Math.Abs(r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ() - 1);
            Console.WriteLine("    B " + r.Records[0].BIntegralRad.ToString("F3") + " rad, energy drift " + drift.ToString("E2"));
            Assert.Greater(r.Records[0].BIntegralRad, 0.15, "a real Kerr phase");
            Assert.Greater(r.Output.Ay.Max(z => z.Magnitude), 0.1 * r.Output.Ax.Max(z => z.Magnitude), "both components carry light");
            Assert.Less(drift, 1e-9, "energy drift per bounce");
        }

        // ------------------------------------------------------------------ (4) angle limits

        [Test(Category = "transform", Reference = "contract: a pulse with x and y at aoiDeg = 30 is an error that says what is unsupported and the fix; at 3 deg it runs and warns with the s-p difference of n2 Leff and r at the carrier from the stack", Tolerance = "message text")]
        public void TwoPolarisations_ObliqueIsAnError_NearNormalWarns()
        {
            JsonObject Op(double aoi) => O("kind", "coating", "stack", QwStack(), "n2M2PerW", QwN2(), "aoiDeg", aoi, "areaM2", Area);
            try
            {
                Go(Sys(Tr("m", new[] { Op(30) })), Run(Pulse(100e-15, 1e8, 45, 0), false, 1024, 3e-12));
                Assert.True(false, "aoiDeg = 30 with a y component must be an error");
            }
            catch (Exception ex) when (!(ex is AssertionException))
            {
                Assert.True(ex.Message.Contains("both polarisation components") && ex.Message.Contains("aoiDeg = 30") && ex.Message.Contains("single polarisation")
                    && ex.Message.Contains("reduce the angle") && ex.Message.Contains("planned"), "error text: " + ex.Message);
            }
            var r = Go(Sys(Tr("m", new[] { Op(3) })), Run(Pulse(100e-15, 1e8, 45, 0), false, 1024, 3e-12));
            var w = r.Warnings.FirstOrDefault(x => x.Contains("two polarisations at aoiDeg = 3"));
            Assert.True(w != null, "a warning at 3 deg; warnings: " + string.Join(" | ", r.Warnings));
            Assert.True(w.Contains("n2 Leff s =") && w.Contains("|r_p - r_s| / |r_s|"), "the warning states the s-p differences: " + w);
            Assert.Greater(r.Output.Ay.Max(z => z.Magnitude), 0, "y passed");
            // at 0 deg: no warning
            var r0 = Go(Sys(Tr("m", new[] { Op(0) })), Run(Pulse(100e-15, 1e8, 45, 0), false, 1024, 3e-12));
            Assert.True(!r0.Warnings.Any(x => x.Contains("two polarisations at aoiDeg")), "no warning at normal incidence");
        }

        [Test(Category = "transform", Reference = "thin-film theory: at normal incidence eta_p = n / cos 0 = eta_s, so r_s = r_p exactly; a core mirror (InterfaceTerm, J = B^T diag(r_s, r_p) B in the transported basis) then has J = r 1 for any basis rotation, the operator's linear part", Tolerance = "1e-12")]
        public void LinearPart_AtNormalIncidence_IsTheCoreMirrorJonesMatrix()
        {
            var spec = O("kind", "coating", "stack", QwStack(), "n2M2PerW", QwN2());
            var c = (CoatingOperator)TransformOperators.Create(spec, 0, new TransformContext { ElementId = "m", Omega0 = W(Lam) });
            var lin = new CoatingStackOperator(c);
            var fs = FilmStack.FromJson(QwStack(), n => throw new Exception(n), "test");
            var om = Enumerable.Range(0, 64).Select(i => W(Lam) * (0.8 + 0.4 * i / 63.0)).ToArray();
            var axis = new OmegaAxis(om, 32);
            var h = lin.Transfer(axis);
            Assert.True(h.IsScalar, "normal incidence: one coefficient for both components");
            foreach (double rotDeg in new[] { 0.0, 30.0, 90.0 })
            {
                double a = rotDeg * Math.PI / 180;
                var term = new InterfaceTerm("mirror", fs.Incident, fs.Substrate, new StackCoating(fs.Layers, null), "reflect", _ => 0.0, new[] { Math.Cos(a), Math.Sin(a), -Math.Sin(a), Math.Cos(a) });
                var j = term.Evaluate(axis);
                // the core term removes a common carrier phase and group delay (its frame): compare after dividing by that common factor
                for (int i = 0; i < om.Length; i++)
                {
                    var f = j.Xx[i] / h.Xx[i];
                    Assert.Close(1.0, f.Magnitude, 1e-12, 0, "|J_xx| = |r| at " + rotDeg + " deg");
                    Assert.Less((j.Yy[i] / h.Xx[i] - f).Magnitude, 1e-12, "J_yy = J_xx at " + rotDeg + " deg");
                    Assert.Less(j.Xy == null ? 0 : j.Xy[i].Magnitude, 1e-12, "no x-y coupling at " + rotDeg + " deg");
                }
            }
        }
    }
}
