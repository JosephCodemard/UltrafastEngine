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
using System.Text.RegularExpressions;
using UltrafastEngine.Engine;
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

        [Test(Category = "transform", Reference = "regression: a single-polarisation run (12-pair stack at 2 deg, Kerr + 4-photon carriers + linear r, self-steepening, two bounces) gives the numbers the code gave before two polarisations were supported (stored values; Level 1 carriers, the model of that code)", Tolerance = "1e-10 relative")]
        public void OnePolarisation_IsUnchangedByTheTwoPolarisationPath()
        {
            JsonObject Op() => O("kind", "coating", "stack", QwStack(), "n2M2PerW", QwN2(), "aoiDeg", 2.0, "areaM2", Area,
                "carriers", O("material", "H", "order", 4, "sigmaK", 1e-62, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15, "model", "level1"));
            var r = Go(Sys(Tr("m", new[] { Op(), Op() })), Run(Pulse(60e-15, 3e9), true, 2048, 4e-12));
            var a = r.Output.Ax; int n = a.Length;
            // stored values updated on 2026-12-14 when the plasma response moved to the pulse carrier (energy +4.0e-10, B +2.0e-10, field +1.1e-10 of the peak);
            // the single-polarisation path itself did not change
            Assert.Close(0.00019150457763095625, r.Output.TotalEnergyJ(), 1e-10, 0, "output energy");
            Assert.Close(0.5664001656756286, r.Records[0].BIntegralRad, 1e-10, 0, "B");
            Assert.Close(1.505325669333034E+22, r.Records[0].Values["peakCarrierDensityM3"], 1e-10, 0, "carrier density");
            var pinned = new[] { (n / 2, 2352801.865743438, 800579.9638894506), (n / 2 + 7, 2180926.9825436943, 776412.8712154448),
                (n / 2 - 13, 1735403.8343975649, 736076.981696134), (n / 2 + 40, 104295.42551039995, 329472.8627075748) };
            foreach (var (i, re, im) in pinned)
                Assert.Less((a[i] - new Complex(re, im)).Magnitude / 2352801.8654546756, 1e-10, "Ax at bin " + i);
            Assert.True(r.Output.Ay.All(z => z == Complex.Zero), "y stays empty");
        }

        // ------------------------------------------------------------------ (1) equivalence with a core bulk element

        [Test(Category = "transform", Reference = "a core bulk element (constant index, constant beam, Raman off) with n2 L = N n2 Leff is N bounces of a flat n2 Leff: the same isotropic vector Kerr term (XPM 2/3, coherent 1/3) and B, in both components; linear light at 45 deg and an ellipse (chi = 0.25) at 45 deg, with and without self-steepening", Tolerance = "1e-8 of the peak field (measured 1.5e-12), B 1e-9 (1e-5 with self-steepening: the core integrates the B of the changing pulse)")]
        public void FlatCoating_TwoPolarisations_EqualsACoreBulkElement()
        {
            const int N = 3; const double n2Leff = 2e-19, L = 10e-6, fwhm = 200e-15;
            // a short plate (n2 = N n2Leff / L): a 12 m or 24 m plate carries a linear phase n omega L / c of 1e8 to 2e8 rad whose arithmetic costs 7e-7 to 1.4e-6 of the field, independent of the stepper tolerance (LongBulkPlate_DifferenceDoesNotFollowTheStepperTolerance)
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
            // SIGNED rotation. Convention of the engine: E = Re{A exp(-i w t)}, A = Ax x + Ay y, and the Kerr term dA/dz = +i k0 M A (SPM +i gamma |A|^2 A).
            // Circular basis e+ = (x + i y) / sqrt 2 (Ay = +i Ax: Ex = cos wt, Ey = sin wt, the field turns from x to y), a+- = (Ax -+ i Ay) / sqrt 2. M is diagonal there,
            // M a+- = (2/3)(|a+-|^2 + 2 |a-+|^2) a+- / A_eff (Boyd, Nonlinear Optics, 4.2), so a+- gain phases phi+- = B (2/3)(p+- + 2 p-+), p+- = |a+-|^2 / P, and
            // phi+ - phi- = -(2/3) B (p+ - p-). The ellipse azimuth psi (major axis from x towards y) is (arg a- - arg a+) / 2 (for a+ = a-: Ay / Ax = -tan((alpha+ - alpha-) / 2)
            // = tan psi), hence  d psi = (phi- - phi+) / 2 = (B / 3)(p+ - p-) = (B / 3) S3 / P,  S3 = 2 Im(Ax* Ay)  (|a+|^2 - |a-|^2 = S3 once expanded).
            // So the ellipse turns from x towards y when Im(Ax* Ay) > 0 (the sense of the field's own turning), by B S3 / (3 P): the sign is that of the input's S3 at the peak
            // (computed below from the input samples, not from the pulse's ellipticity convention). With sin 2chi = S3 / P of docs/reference/nonlinear.md this is B sin(2chi) / 3.
            foreach (double chi in new[] { 0.1, 0.25, -0.25 })
            {
                var r = Go1(Pulse(fwhm, p0, 45, chi));
                var ix = r.Input.TemporalAx(); var iy = r.Input.TemporalAy(); var ox = r.Output.TemporalAx(); var oy = r.Output.TemporalAy();
                int k = PeakIndex(ix, iy);
                double rot = Azimuth(ox[k], oy[k]) - Azimuth(ix[k], iy[k]);
                double s3 = 2 * (Complex.Conjugate(ix[k]) * iy[k]).Imaginary / (ix[k].Magnitude * ix[k].Magnitude + iy[k].Magnitude * iy[k].Magnitude);
                Console.WriteLine("    chi " + chi + ": rotation " + rot.ToString("F5") + " rad, analytic (signed, from S3 of the input) " + (bl * s3 / 3).ToString("F5") + ", B " + B(r).ToString("F4"));
                Assert.Greater(Math.Abs(s3), 0.09, "an elliptical input (chi = " + chi + ")");
                Assert.Close(bl * s3 / 3, rot, 0.01, 0, "signed theta = B S3 / (3 P) at chi = " + chi);
                Assert.Close(Math.Abs(bl * Math.Sin(2 * chi) / 3), Math.Abs(rot), 0.01, 0, "|theta| = B |sin(2 chi)| / 3 at chi = " + chi);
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

        // ------------------------------------------------------------------ (1b) which circular component gets 2/3 and which 4/3, not using the core

        [Test(Category = "ner", Reference = "Boyd, Nonlinear Optics, 3rd ed., sec. 4.2: in the circular basis A+- sees (2/3)(|A+-|^2 + 2 |A-+|^2): for unequal amplitudes the weaker component gets the larger phase; the circular components are computed here from the output samples (a+- = (Ax -+ i Ay) / sqrt 2, e+ = (x + i y) / sqrt 2, E = Re{A exp(-i w t)}), not through the engine's sigma_y term", Tolerance = "1e-6 rad on phases of 0.5 to 1.5 rad (flat n2 Leff, SPM exact, measured 1e-9)")]
        public void CircularComponents_WithUnequalAmplitudes_GetTwoThirdsAndFourThirds()
        {
            const int N = 3; const double n2Leff = 2e-19, fwhm = 200e-15;
            double p0 = 1.5 * Area / (W(Lam) / C * N * n2Leff);
            var mats = O("glass", FlatMaterial(0.0));
            foreach (double chi in new[] { 0.3, -0.3 })
            {
                var ops = Enumerable.Range(0, N).Select(_ => O("kind", "coating", "gammaTable", O("wavelengthsNm", new[] { 1030.0 }, "n2LeffM3PerW", new[] { n2Leff }), "areaM2", Area, "selfSteepening", false));
                var r = Go(SysM(mats, Tr("m", ops)), Run(Pulse(fwhm, p0, 45, chi), false, 4096, 6e-12));
                var ix = r.Input.TemporalAx(); var iy = r.Input.TemporalAy(); var ox = r.Output.TemporalAx(); var oy = r.Output.TemporalAy();
                double pkp = Enumerable.Range(0, ix.Length).Max(i => ix[i].Magnitude * ix[i].Magnitude + iy[i].Magnitude * iy[i].Magnitude);
                int checkedSamples = 0;
                for (int i = 0; i < ix.Length; i++)
                {
                    double pw = ix[i].Magnitude * ix[i].Magnitude + iy[i].Magnitude * iy[i].Magnitude;
                    if (pw < 0.1 * pkp || i % 17 != 0) continue;
                    var ap = (ix[i] - Complex.ImaginaryOne * iy[i]) / Math.Sqrt(2); var am = (ix[i] + Complex.ImaginaryOne * iy[i]) / Math.Sqrt(2);
                    var op = (ox[i] - Complex.ImaginaryOne * oy[i]) / Math.Sqrt(2); var om = (ox[i] + Complex.ImaginaryOne * oy[i]) / Math.Sqrt(2);
                    double pp = ap.Magnitude * ap.Magnitude / pw, pm = am.Magnitude * am.Magnitude / pw;
                    double unit = W(Lam) / C * N * n2Leff * pw / Area;   // the phase of linear light of this power
                    Assert.Close(unit * 2.0 / 3.0 * (pp + 2 * pm), (op / ap).Phase, 0, 1e-6, "phase of a+ (chi " + chi + ")");
                    Assert.Close(unit * 2.0 / 3.0 * (pm + 2 * pp), (om / am).Phase, 0, 1e-6, "phase of a- (chi " + chi + ")");
                    if (checkedSamples++ == 0) Assert.Greater(Math.Abs(pp - pm), 0.4, "unequal circular amplitudes (p+ " + pp.ToString("F3") + ", p- " + pm.ToString("F3") + ")");
                }
                Assert.Greater(checkedSamples, 5, "samples checked");
            }
        }

        // ------------------------------------------------------------------ (2b) the long bulk plate

        [Test(Category = "transform", Reference = "Checked: the 1e-6 difference to a LONG core bulk plate (12 m, 24 m of n = 1.45) is the arithmetic of the plate's huge linear phase, not the Kerr term or the stepper: at 24 m the field differs by 1.52e-6 (tolerance 1e-6), 1.39e-6 (1e-8), 1.40e-6 (1e-10); at 12 m 8.8e-7, 7.0e-7, 7.0e-7; the floor follows n L (n = 1 at 24 m: 7.4e-7; 10 um: 1.2e-12) and is a phase ramp in time of 9.2e-6 rad/ps at 24 m (4.6e-6 at 12 m, linear in L; a common phase of 1e-7 rad only): a delay of the output of about 1e-18 s in a 116 ns frame, i.e. rounding of the carrier / group-delay terms (2e8 rad) of the bulk element's frame. No core change", Tolerance = "3e-6 at 12 m (floor 7e-7, equal for tolerance 1e-8 and 1e-10 to 1 %)")]
        public void LongBulkPlate_DifferenceDoesNotFollowTheStepperTolerance()
        {
            const int N = 3; const double n2Leff = 2e-19, L = 12.0, fwhm = 200e-15;
            double n2 = N * n2Leff / L, p0 = 1.5 * Area / (W(Lam) / C * N * n2Leff);
            var mats = O("glass", FlatMaterial(n2));
            var diff = new List<double>();
            foreach (double tol in new[] { 1e-8, 1e-10 })
            {
                var ops = Enumerable.Range(0, N).Select(_ => O("kind", "coating", "gammaTable", O("wavelengthsNm", new[] { 1030.0 }, "n2LeffM3PerW", new[] { n2Leff }), "areaM2", Area, "selfSteepening", false));
                RunSpec Rs() => Spec(Pulse(fwhm, p0, 45, 0.25), O("grid", O("auto", false, "n", 4096, "windowS", 6e-12), "physics", O("selfSteepening", false, "raman", false), "stepper", O("tolerance", tol)));
                var rc = Go(SysM(mats, Tr("m", ops)), Rs());
                var rb = Go(SysM(mats, O("id", "plate", "type", "bulk", "material", "glass", "lengthM", L, "beam", O("kind", "constant", "areaM2", Area))), Rs());
                diff.Add(MaxRelDiff(rc.Output.Ax, rb.Output.Ax, PeakMag(rb.Output)));
                Console.WriteLine("    12 m, tolerance " + tol.ToString("E0") + ": field difference " + diff.Last().ToString("E2"));
            }
            Assert.Less(diff[1], 3e-6, "difference at 12 m");
            Assert.Greater(diff[1], 1e-7, "the floor of the long plate is there (this test documents it)");
            Assert.Close(diff[1], diff[0], 0.05, 0, "the same difference at stepper tolerance 1e-8 and 1e-10: it is not the stepper");
        }

        // ------------------------------------------------------------------ (3) limits
        private static JsonObject Cmd(string cmd, params object[] kv) { var req = O(kv); req.Set("command", cmd); return Commands.Execute(req); }
        private static double Parse(string text, string pattern) => double.Parse(Regex.Match(text, pattern).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

        [Test(Category = "transform", Reference = "thin-film theory (r_s, r_p of the stack, and n2 Leff s and p) from the coatings plugin commands coatings.response and coatings.n2leff, independent of the operator's own call: at aoiDeg 1, 3 and 5 the operator's linear part diag(r_s, r_p) has |r_p - r_s| / |r_s| = the plugin's value = the number the warning prints; n2 Leff s, p of the warning = coatings.n2leff", Tolerance = "1e-9 (r), 5e-4 (n2 Leff, 4 printed digits), 5e-3 (the warning's 3-digit |r_p - r_s| / |r_s|)")]
        public void NearNormalIncidence_SpDifferenceIsSmall_AndTheWarningPrintsTheStackNumbers()
        {
            foreach (double aoi in new[] { 1.0, 3.0, 5.0 })
            {
                var op = O("kind", "coating", "stack", QwStack(), "n2M2PerW", QwN2(), "aoiDeg", aoi, "areaM2", Area);
                var c = (CoatingOperator)TransformOperators.Create(op, 0, new TransformContext { ElementId = "m", Omega0 = W(Lam) });
                var h = new CoatingStackOperator(c).Transfer(new OmegaAxis(new[] { 0.99 * W(Lam), W(Lam), 1.01 * W(Lam) }, 1));
                Assert.True(!h.IsScalar, "an angle: diag(r_x, r_y)");
                double dr = (h.Yy[1] - h.Xx[1]).Magnitude / h.Xx[1].Magnitude;
                // independent: the coatings plugin's reflectance and phase of s and p
                var rs = Cmd("coatings.response", "stack", QwStack(), "wavelengthsM", new[] { Lam }, "aoiDeg", aoi, "pol", "both");
                Complex Rr(string pol) { var o = rs.GetObject(pol); return Complex.FromPolarCoordinates(Math.Sqrt(o.GetDoubleArray("reflectance")[0]), o.GetDoubleArray("phaseRad")[0]); }
                double drPlugin = (Rr("p") - Rr("s")).Magnitude / Rr("s").Magnitude;
                var ns = Cmd("coatings.n2leff", "stack", QwStack(), "wavelengthM", Lam, "aoiDeg", aoi, "pol", "s", "n2M2PerW", QwN2()).GetDouble("n2LeffAtCarrierM3PerW", 0);
                var np = Cmd("coatings.n2leff", "stack", QwStack(), "wavelengthM", Lam, "aoiDeg", aoi, "pol", "p", "n2M2PerW", QwN2()).GetDouble("n2LeffAtCarrierM3PerW", 0);
                var r = Go(Sys(Tr("m", new[] { op })), Run(Pulse(100e-15, 1e8, 45, 0), false, 1024, 3e-12));
                var w = r.Warnings.First(x => x.Contains("two polarisations at aoiDeg"));
                double wdr = Parse(w, @"\|r_p - r_s\| / \|r_s\| = ([0-9.eE+-]+) at"), wns = Parse(w, @"n2 Leff s = ([0-9.eE+-]+),"), wnp = Parse(w, @"p = ([0-9.eE+-]+) m\^3/W\)");
                Console.WriteLine("    aoi " + aoi + ": |r_p - r_s| / |r_s| " + dr.ToString("E3") + " (plugin " + drPlugin.ToString("E3") + ", warning " + wdr.ToString("G3") + "); n2 Leff s " + ns.ToString("G5") + " p " + np.ToString("G5") + " (warning " + wns.ToString("G4") + ", " + wnp.ToString("G4") + ")");
                Assert.Close(drPlugin, dr, 1e-9, 1e-12, "operator's linear part vs coatings.response at " + aoi + " deg");
                Assert.Close(dr, wdr, 5e-3, 0, "the warning's r difference at " + aoi + " deg");
                Assert.Close(ns, wns, 5e-4, 0, "the warning's n2 Leff s at " + aoi + " deg");
                Assert.Close(np, wnp, 5e-4, 0, "the warning's n2 Leff p at " + aoi + " deg");
                Assert.Greater(dr, 0, "s and p differ off normal");
                Assert.Less(dr, 2e-4, "small at <= 5 deg (this stack: 6.3e-5 at 5 deg)");
            }
        }

        [Test(Category = "transform", Reference = "free carriers follow the total intensity |Ax|^2 + |Ay|^2 (no polarisation dependence of the ionisation): a 45-degree linear pulse through the 4-photon coating gives the carrier density, energy and field of the x-polarised run with the same total peak power (Kerr phase and Drude phase are the same functions of the total power for linear light)", Tolerance = "1e-9 (carrier density, energy)")]
        public void FreeCarriers_TwoPolarisations_FollowTheTotalIntensity()
        {
            JsonObject Op() => O("kind", "coating", "stack", QwStack(), "n2M2PerW", QwN2(), "areaM2", Area,
                "carriers", O("material", "H", "order", 4, "sigmaK", 1e-62, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15));
            foreach (bool ss in new[] { false, true })
            {
                var one = Go(Sys(Tr("m", new[] { Op(), Op() })), Run(Pulse(60e-15, 3e9), ss, 2048, 4e-12));
                var two = Go(Sys(Tr("m", new[] { Op(), Op() })), Run(Pulse(60e-15, 3e9, 45, 0), ss, 2048, 4e-12));
                double rho1 = one.Records[0].Values["peakCarrierDensityM3"], rho2 = two.Records[0].Values["peakCarrierDensityM3"];
                double fd = MaxRelDiff(two.Output.Ax.Select(z => z * Math.Sqrt(2)).ToArray(), one.Output.Ax, PeakMag(one.Output));
                Console.WriteLine("    ss " + ss + ": carrier density " + rho1.ToString("E6") + " / " + rho2.ToString("E6") + ", energy " + one.Output.TotalEnergyJ().ToString("E9") + " / " + two.Output.TotalEnergyJ().ToString("E9") + ", field difference " + fd.ToString("E2"));
                Assert.Greater(rho1, 1e20, "carriers are made");
                Assert.Close(rho1, rho2, 1e-9, 0, "peak carrier density, ss " + ss);
                Assert.Close(one.Output.TotalEnergyJ(), two.Output.TotalEnergyJ(), 1e-9, 0, "output energy, ss " + ss);
                Assert.Less(fd, 1e-8, "45 deg x = one-polarisation run / sqrt 2, ss " + ss);
            }
        }

        [Test(Category = "transform", Reference = "self-steepening with a non-flat n2 Leff(omega) and two polarisations: the Hermitian weighted term with the steepening factor w / w0 conserves the photon number sum |A|^2 / w (the core's invariant with self-steepening), while the energy changes by the first order in the bandwidth over w0; without self-steepening the energy is conserved", Tolerance = "photon number 1e-9; energy drift reported (about the fractional bandwidth times B)")]
        public void SelfSteepening_NonFlatWeight_TwoPolarisations_ConservesThePhotonNumber()
        {
            double drift(bool ss, out double photon, out double bRad)
            {
                var op = O("kind", "coating", "stack", GpuTests.ChirpedStack(), "n2M2PerW", O("H", 7e-19, "L", 2.5e-20), "linear", false, "areaM2", Area, "selfSteepening", ss);
                var r = Go(Sys(Tr("m", new[] { op })), Run(Pulse(30e-15, 1.5e9, 30, 0.3), ss, 4096, 2e-12));
                double N(PulseField f) { double n = 0; var om = f.Grid.OmegaAbsolute; for (int i = 0; i < om.Length; i++) if (om[i] > 0) n += (f.Ax[i].Magnitude * f.Ax[i].Magnitude + f.Ay[i].Magnitude * f.Ay[i].Magnitude) / om[i]; return n; }
                photon = Math.Abs(N(r.Output) / N(r.Input) - 1); bRad = r.Records[0].BIntegralRad;
                return Math.Abs(r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ() - 1);
            }
            double eOff = drift(false, out double pOff, out _), eOn = drift(true, out double pOn, out double b);
            Console.WriteLine("    without self-steepening: energy drift " + eOff.ToString("E2") + ", photon-number drift " + pOff.ToString("E2") + "; with: energy " + eOn.ToString("E2") + ", photon number " + pOn.ToString("E2") + ", B " + b.ToString("F3"));
            Assert.Greater(b, 0.15, "a real Kerr phase");
            Assert.Less(eOff, 1e-9, "energy conserved without self-steepening");
            Assert.Less(pOn, 1e-9, "photon number conserved with self-steepening");
            Assert.Greater(eOn, 1e-5, "with self-steepening the energy is not the invariant (the test distinguishes the two)");
        }

        [Test(Category = "transform", Reference = "engine behaviour: the s-p check of a mirror's two-polarisation operator is solved once per compile and warns once, however many identical copies there are (a 20-bounce multipass mirror at 2 deg)", Tolerance = "exact counts")]
        public void TwentyCopies_AtTwoDegrees_SolveTheSpCheckOnceAndWarnOnce()
        {
            JsonObject Op() => O("kind", "coating", "stack", QwStack(), "n2M2PerW", QwN2(), "aoiDeg", 2.0, "areaM2", Area);
            long before = CoatingOperator.AoiSolveCount;
            var r = Go(Sys(Enumerable.Range(0, 20).Select(i => Tr("m" + i, new[] { Op() })).ToArray()), Run(Pulse(100e-15, 1e8, 45, 0), false, 1024, 3e-12));
            int n = r.Warnings.Count(x => x.Contains("two polarisations at aoiDeg = 2"));
            Console.WriteLine("    warnings " + n + ", s-p solves " + (CoatingOperator.AoiSolveCount - before));
            Assert.Equal(1, n);
            Assert.Equal(1L, CoatingOperator.AoiSolveCount - before);
            Assert.Greater(r.Output.Ay.Max(z => z.Magnitude), 0, "y passed through all 20 copies");
        }
    }
}
