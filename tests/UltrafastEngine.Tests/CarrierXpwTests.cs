// CarrierXpwTests.cs -- cross-polarised wave generation (XPW, cubic m3m chi(3) anisotropy) in the carrier-resolved (real-field)
// model, WP X2. The vector field problem must reduce to the 1-D vector envelope problem: (1) its nonlinear operator, mapped back to
// the envelope band, equals the envelope operator for a narrow-band pulse; (2) a long pulse through a dispersive cubic crystal
// comes out as in the envelope model (the third harmonic, which only the field model has, is phase mismatched); (3) the
// low-conversion XPW law (B sigma sin 4beta / 4)^2 / sqrt 3 holds in the field model; (4) the scalar field path is unchanged.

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
    [TestArea("Carrier-resolved XPW: the vector real-field model with cubic chi(3) anisotropy against the envelope model")]
    public class CarrierXpwTests
    {
        private const double C = 299792458.0;

        private static NonlinearMedium Medium(bool raman, double sigma, bool steepening)
        {
            var silica = MaterialLibrary.BuiltIn("FusedSilica");
            return new NonlinearMedium
            {
                N2 = 2e-20, RamanFraction = raman ? silica.RamanFraction : 0, Raman = raman ? silica.Raman : null, EnableRaman = raman,
                EnableSelfSteepening = steepening, KerrAnisotropy = sigma,
                CubicAxes = UltrafastEngine.Engine.Compiler.CubicAxesInLab(new double[] { 0, 1, 1 }, 17, "t")
            };
        }

        /// <summary>The nonlinear operators side by side. A 150 fs Gaussian at 800 nm (elliptical, 30 deg, a 0.4 rad phase between x and y),
        /// on 1024 points of 4 fs with the carrier on the lattice, so its spectrum is ~1e-30 at the band edges and 3 omega0 lies far
        /// above the band. Both fields are the same band-limited signal, so the fundamental of the real-field polarisation
        /// (e_x^2 + e_y^2) e_i and sum_a u_a (u_a.e)^3 (times 2/3), mapped back with ToEnvelope, must equal the envelope rate
        /// (I_x + 2/3 I_y) A_x + A_y^2 A_x* / 3 and sum_a u_a |u_a.A|^2 (u_a.A) to rounding (observed 7e-16 of the peak rate). With
        /// fused-silica Raman (Hellwarth tensor, anisotropic share h_b) the kernel is sampled on two grids (dt and dt / 32): the existing
        /// scalar field and envelope operators differ by 1.5e-6 for that reason alone, the vector ones by 1e-6, so the tolerance is
        /// 1e-5 there; and the vector field operator with y = 0 and sigma = 0 equals the scalar field operator (same kernel) to 1e-12.</summary>
        [Test(Category = "physics", Reference = "identity: the fundamental of the m3m real-field chi(3) polarisation is the envelope vector Kerr operator (cubic term, coherent coupling, Hellwarth Raman)", Tolerance = "1e-10 of the peak rate (Kerr); 1e-5 (Raman: kernels sampled on two grids); 1e-12 (vector = scalar field form)")]
        public void FieldXpw_NonlinearOperator_EqualsTheEnvelopeOperator()
        {
            int n = 1024; double dt = 4e-15;
            double dw = 2 * Math.PI / (n * dt), w0 = Math.Round(W(800e-9) / dw) * dw;
            var env = FrequencyGrid.Create(n, dt, w0);
            var map = new FieldGridMapping(env);
            double k0 = w0 / C, i0 = 1.0 / (k0 * 2e-20 * 1e-3), sig = 150e-15 / (2 * Math.Sqrt(2 * Math.Log(2))), th = 30 * Math.PI / 180;
            var tx = new Complex[n]; var ty = new Complex[n];
            for (int i = 0; i < n; i++)
            {
                double a = Math.Sqrt(i0) * Math.Exp(-env.Time[i] * env.Time[i] / (4 * sig * sig));
                tx[i] = a * Math.Cos(th); ty[i] = a * Math.Sin(th) * Complex.FromPolarCoordinates(1, 0.4);
            }
            var fx = SpectralTransform.TimeToFreq(tx); var fy = SpectralTransform.TimeToFreq(ty);
            var ph = new double[n]; var amp = Enumerable.Repeat(1.0, n).ToArray();
            var pos = map.PositiveAxis(); var phP = new double[pos.N]; var ampP = Enumerable.Repeat(1.0, pos.N).ToArray();
            var beam = new ConstantBeam { Wx = 1, Wy = 1, Area = 1 };
            foreach (bool raman in new[] { false, true })
                foreach (bool ss in new[] { false, true })
                {
                    var envProb = new EnvelopeProblem(env, Medium(raman, -1.2, ss), beam, 1e-3, ph, amp, null, null, false, 0, 0, "t");
                    var rEnv = new Complex[2 * n];
                    envProb.Nonlinear(fx.Concat(fy).ToArray(), 0, rEnv);
                    var fp = new FieldProblem(map, Medium(raman, -1.2, ss), beam, 1e-3, phP, ampP, 0, 0, "t", null, null, true);
                    int nf = map.Field.N;
                    var rF = new Complex[2 * nf];
                    fp.Nonlinear(map.ToField(fx).Concat(map.ToField(fy)).ToArray(), 0, rF);
                    var rx = map.ToEnvelope(rF.Take(nf).ToArray()); var ry = map.ToEnvelope(rF.Skip(nf).ToArray());
                    double mx = 0, dev = 0;
                    for (int i = 0; i < n; i++)
                    {
                        mx = Math.Max(mx, Math.Max(rEnv[i].Magnitude, rEnv[n + i].Magnitude));
                        dev = Math.Max(dev, Math.Max((rx[i] - rEnv[i]).Magnitude, (ry[i] - rEnv[n + i]).Magnitude));
                    }
                    Assert.Less(dev / mx, raman ? 1e-5 : 1e-10, "field operator = envelope operator (Raman " + raman + ", self-steepening " + ss + ")");
                }
            {
                int nf = map.Field.N;
                var ex = map.ToField(fx);
                var rS = new Complex[nf];
                new FieldProblem(map, Medium(true, 0, true), beam, 1e-3, phP, ampP, 0, 0, "t").Nonlinear(ex, 0, rS);
                var rV = new Complex[2 * nf];
                new FieldProblem(map, Medium(true, 0, true), beam, 1e-3, phP, ampP, 0, 0, "t", null, null, true).Nonlinear(ex.Concat(new Complex[nf]).ToArray(), 0, rV);
                double mx = rS.Max(c => c.Magnitude), dev = 0, yMax = 0;
                for (int j = 0; j < nf; j++) { dev = Math.Max(dev, (rV[j] - rS[j]).Magnitude); yMax = Math.Max(yMax, rV[nf + j].Magnitude); }
                Assert.Less(dev / mx, 1e-12, "vector field form, y = 0, sigma = 0: the scalar field operator");
                Assert.Equal(0.0, yMax, "no y drive from x alone in an isotropic medium");
            }
        }


        // ---------------------------------------------------------------------------------------------- through the engine

        private static RunResult Plate(string material, double lengthM, double sigma, double betaDeg, double energyJ, string fieldMode, bool raman,
            double durationS = 1e-12, int n = 1024, double windowS = 12e-12, int steps = 400, double[] cut = null, JsonValue polarization = null, int zSnaps = 0)
        {
            JsonObject mat;
            if (material == "flat") { mat = FlatMaterial(2e-20); mat.Set("kerrAnisotropy", sigma); }
            else mat = O("base", material, "n2", 2e-20, "kerrAnisotropy", sigma);
            var el = O("id", "cell", "type", "bulk", "material", "X", "lengthM", lengthM, "kerrAzimuthDeg", betaDeg, "beam", O("kind", "constant", "radiusM", 100e-6));
            if (cut != null) el.Set("kerrCutAxis", JsonValue.FromArray(cut));
            var j = O("format", "ultrafast-system", "version", 2, "name", "xpw");
            j.Set("materials", O("X", mat)); j.Set("elements", A(el));
            var pulse = O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", durationS, "energyJ", energyJ);
            pulse.Set("polarization", polarization ?? (JsonValue)"x");
            var stepper = steps > 0 ? O("method", "rk4ip", "steps", steps) : O("tolerance", 1e-10);
            var extra = O("physics", O("selfSteepening", true, "raman", raman, "fieldMode", fieldMode),
                "grid", O("auto", false, "n", n, "windowS", windowS, "snapCarrier", true), "stepper", stepper);
            if (zSnaps > 0) extra.Set("outputs", O("zSnapshots", zSnaps));
            return Go(SystemDescription.FromJson(j), Spec(pulse, extra));
        }

        /// <summary>Energy that gives the peak B-integral b (k0 n2 I0 L, light along [100]) for a Gaussian of the given FWHM and a 100 um beam radius (constant beam: A_eff = pi r^2 / 2).</summary>
        private static double EnergyForB(double b, double lengthM, double durationS)
        {
            double k0 = 2 * Math.PI / 800e-9, i0 = b / (k0 * 2e-20 * lengthM);
            return i0 * Math.PI * 100e-6 * 100e-6 / 2 * durationS * Math.Sqrt(Math.PI / (4 * Math.Log(2)));
        }

        private static (double dev, double yPeak) Compare(PulseField a, PulseField b)
        {
            var ax = a.TemporalAx(); var ay = a.TemporalAy(); var bx = b.TemporalAx(); var by = b.TemporalAy();
            double mx = 0, dev = 0, my = 0;
            for (int i = 0; i < ax.Length; i++)
            {
                mx = Math.Max(mx, Math.Sqrt(ax[i].Magnitude * ax[i].Magnitude + ay[i].Magnitude * ay[i].Magnitude));
                my = Math.Max(my, ay[i].Magnitude);
                dev = Math.Max(dev, Math.Max((ax[i] - bx[i]).Magnitude, (ay[i] - by[i]).Magnitude));
            }
            return (dev / mx, my / mx);
        }

        private static double PerpFraction(PulseField p, double angleDeg)
        {
            double a = angleDeg * Math.PI / 180, par = 0, perp = 0;
            var ax = p.TemporalAx(); var ay = p.TemporalAy();
            for (int i = 0; i < ax.Length; i++)
            {
                var u = Math.Cos(a) * ax[i] + Math.Sin(a) * ay[i]; var v = -Math.Sin(a) * ax[i] + Math.Cos(a) * ay[i];
                par += u.Magnitude * u.Magnitude; perp += v.Magnitude * v.Magnitude;
            }
            return perp / (par + perp);
        }

        /// <summary>The WP X2 acceptance. A 200 fs Gaussian at 800 nm (75 optical cycles at FWHM), polarised along x, through 1 cm of
        /// BaF2 (Sellmeier dispersion, sigma = -1.2, [001] cut with [100] at 22.5 deg from x, the angle of largest XPW), B ~ 0.05
        /// (0.04 along [100]), self-steepening on, Raman off, 3200 fixed RK4IP steps in both models on the same 256-point grid
        /// (the field model on 8192 points). The field model also makes the third harmonic, which the envelope model has not: in
        /// BaF2 it is mismatched by dk = 3 k0 (n(267 nm) - n(800 nm)) ~ 1e6 /m, so its cascaded back-action on the fundamental is
        /// ~ B^2 / (dk L) ~ 2e-7 of the field, and the steps must resolve the coherence length pi / dk ~ 3 um (fewer steps alias the
        /// third-harmonic drive: 400 steps over 5 mm gave 5e-6, 1600 and 6400 steps 1.1e-6 at B = 0.065 there, the cascaded floor).
        /// Every sample of A_x and A_y agrees within 1e-6 of the peak field (observed 3.6e-7; the XPW peak is 1.2e-2 of it), the XPW
        /// energy (8.3e-5 of the output) within 1e-4 relative (observed 1.5e-5), the B-integral within 3e-3 (observed 1.8e-3: the field
        /// form takes the cycle-averaged index from the instantaneous one and peaks on the beat with the third harmonic).</summary>
        [Test(Category = "physics", Reference = "cross-model: the 1-D vector envelope model with the cubic chi(3) term", Tolerance = "1e-6 of the peak field; XPW energy 1e-4 relative; B 3e-3")]
        public void FieldXpw_LongPulse_EqualsTheEnvelopeResult()
        {
            double L = 0.01, e = EnergyForB(0.04, L, 200e-15);
            var env = Plate("BaF2", L, -1.2, 22.5, e, "envelope", false, 200e-15, 256, 2e-12, 3200);
            var fld = Plate("BaF2", L, -1.2, 22.5, e, "carrier", false, 200e-15, 256, 2e-12, 3200);
            Assert.True(fld.Records[0].Steps.Representation.StartsWith("carrier-resolved field") && fld.Records[0].Steps.Representation.Contains("x and y"), "vector field mode used");
            Assert.True(fld.Records[0].Notes.Any(s => s.StartsWith("vector (x, y) carrier-resolved")), "the record says so");
            Assert.False(fld.Warnings.Any(w => w.Contains("propagated linearly only")), "no scalar-field warning");
            var (dev, yPeak) = Compare(env.Output, fld.Output);
            Assert.Greater(yPeak, 1e-2, "the case makes a cross-polarised wave");
            Assert.Less(dev, 1e-6, "field = envelope, every sample of A_x and A_y, relative to the peak field");
            Assert.Close(PerpFraction(env.Output, 0), PerpFraction(fld.Output, 0), 1e-4, 0, "XPW energy fraction");
            Assert.Close(env.Records[0].BIntegralRad, fld.Records[0].BIntegralRad, 3e-3, 0, "B-integral (the field form peaks on the beat of the fundamental with its third harmonic, whose phase now follows the medium's carrier-envelope slip: 1.8e-3 here)");
        }

        /// <summary>The low-conversion law of WP G1 in the field model: input along x, [001] cut turned by beta, a 300 fs pulse through
        /// 2 cm at B = 0.01 (along [100]), adaptive steps at tolerance 1e-10. Expected XPW energy fraction (B sigma_e sin 4beta / 4)^2 / sqrt 3
        /// within 1 % (O(B) corrections; observed -4e-4 for all four cases),
        /// zero at beta = 0 and 45 deg. Twice: BaF2 (no Raman), sigma_e = sigma; and a fused-silica host with the same sigma and its
        /// Raman response (fR = 0.18, anisotropic share h_b), where only the electronic share is cubic: sigma_e = (1 - fR) sigma.</summary>
        [Test(Category = "physics", Reference = "cubic chi(3) tensor (Boyd, Nonlinear Optics, sec. 4.2; Minkovski et al., Opt. Lett. 29, 2237 (2004)): XPW fraction (B sigma_e sin 4beta / 4)^2 / sqrt(3), sigma_e = (1 - fR) sigma", Tolerance = "1 %")]
        public void FieldXpw_LowConversion_FollowsSin4BetaSquared()
        {
            double L = 0.02, b = 0.01, sigma = -1.2;
            double e = EnergyForB(b, L, 300e-15);
            foreach (var host in new[] { "BaF2", "FusedSilica" })
            {
                double fR = host == "FusedSilica" ? MaterialLibrary.BuiltIn("FusedSilica").RamanFraction : 0.0;
                foreach (double beta in host == "BaF2" ? new[] { 10.0, 22.5 } : new[] { 22.5 })
                {
                    double amp = b * (1 - fR) * sigma * Math.Sin(4 * beta * Math.PI / 180) / 4;
                    var r = Plate(host, L, sigma, beta, e, "carrier", true, 300e-15, 256, 3e-12, 0);
                    Assert.Close(amp * amp / Math.Sqrt(3), PerpFraction(r.Output, 0), 0.01, 1e-14, host + ": XPW fraction at beta = " + beta);
                }
                if (host == "BaF2")
                    foreach (double beta in new[] { 0.0, 45.0 })
                        Assert.Less(PerpFraction(Plate(host, L, sigma, beta, e, "carrier", true, 300e-15, 256, 3e-12, 0).Output, 0), 1e-12, host + ": no XPW at beta = " + beta);
            }
        }

        /// <summary>Elliptical input (30 deg major axis, ellipticity 0.4) through 1 cm of BaF2 with the [100] axis at 22.5 deg, B ~ 0.04, 3200
        /// fixed steps: the carrier-resolved vector model equals the envelope model sample by sample (1e-6 of the peak field; both
        /// polarisation components carry a drive from the start, so the coherent-coupling term is exercised, not only the x-seeded XPW),
        /// and the field model conserves the pulse energy (lossless medium; the third harmonic it also makes is mismatched by ~1e6 /m
        /// and holds ~B^2 / (dk L)^2 of the energy) to 1e-6.</summary>
        [Test(Category = "physics", Reference = "cross-model: elliptical input in the vector envelope model with the cubic chi(3) term; energy conservation of the lossless Kerr operator", Tolerance = "1e-6 of the peak field; 1e-6 relative energy")]
        public void FieldXpw_EllipticalInput_EqualsTheEnvelopeAndConservesEnergy()
        {
            double L = 0.01, e = EnergyForB(0.04, L, 200e-15);
            var pol = O("angleDeg", 30.0, "ellipticity", 0.4);
            var env = Plate("BaF2", L, -1.2, 22.5, e, "envelope", false, 200e-15, 256, 2e-12, 3200, null, pol);
            var fld = Plate("BaF2", L, -1.2, 22.5, e, "carrier", false, 200e-15, 256, 2e-12, 3200, null, pol);
            Assert.True(fld.Records[0].Steps.Representation.Contains("x and y"), "vector field mode used");
            Assert.Greater(fld.Output.Ay.Max(c => c.Magnitude) / fld.Output.Ax.Max(c => c.Magnitude), 0.3, "the input is elliptical");
            var (dev, _) = Compare(env.Output, fld.Output);
            Assert.Less(dev, 1e-6, "field = envelope, elliptical input");
            Assert.Close(fld.Input.TotalEnergyJ(), fld.Output.TotalEnergyJ(), 1e-6, 0, "field model energy");
            Assert.Close(env.Input.TotalEnergyJ(), env.Output.TotalEnergyJ(), 1e-9, 0, "envelope model energy");
        }

        /// <summary>The vector z snapshots of the field model. Input along x, 2 cm of BaF2 at beta = 22.5 deg, B ~ 0.01 (low conversion), 8
        /// snapshots: (1) the last one is the element output (field and envelope bookkeeping agree); (2) the cross-polarised amplitude grows
        /// linearly with z, |A_y(z_k)| / |A_y(L)| = k / 8 within 1 % (the first-order XPW law; the second-order correction is O(B));
        /// (3) each snapshot's total spectral energy equals the input energy within 1e-6; (4) the snapshots equal the envelope model's.</summary>
        [Test(Category = "physics", Reference = "first-order XPW: A_y grows linearly with z for a weak drive (Minkovski et al., Opt. Lett. 29, 2237 (2004)); energy conservation; cross-model", Tolerance = "1 % in the z law; 1e-6 energy; 1e-6 of the peak vs the envelope model")]
        public void FieldXpw_VectorZSnapshots_FollowTheLinearGrowthAndMatchTheEnvelope()
        {
            double L = 0.02, e = EnergyForB(0.01, L, 300e-15); int ns = 8;
            var fld = Plate("BaF2", L, -1.2, 22.5, e, "carrier", false, 300e-15, 256, 3e-12, 3200, null, null, ns);
            var env = Plate("BaF2", L, -1.2, 22.5, e, "envelope", false, 300e-15, 256, 3e-12, 3200, null, null, ns);
            double[] Arr(RunResult r, string name) => r.Records[0].Arrays.First(a => a.Name == "el_cell_zsnap_" + name).Data;
            int n = fld.Output.Grid.N;
            Assert.True(fld.Records[0].Arrays.Any(a => a.Name == "el_cell_zsnap_ay_re"), "the field model writes the y snapshots");
            double Norm(RunResult r, string c, int k, bool ey)
            {
                var re = Arr(r, c + "_re"); var im = Arr(r, c + "_im"); double s = 0;
                for (int i = 0; i < n; i++) s += re[k * n + i] * re[k * n + i] + im[k * n + i] * im[k * n + i];
                return Math.Sqrt(s);
            }
            double yL = Norm(fld, "ay", ns - 1, true);
            double e0 = Math.Pow(Norm(fld, "ax", 0, false), 2) + Math.Pow(Norm(fld, "ay", 0, true), 2);
            for (int k = 0; k < ns; k++)
            {
                Assert.Close((k + 1.0) / ns, Norm(fld, "ay", k, true) / yL, 0.01, 0, "A_y grows linearly, snapshot " + k);
                double et = Math.Pow(Norm(fld, "ax", k, false), 2) + Math.Pow(Norm(fld, "ay", k, true), 2);
                Assert.Close(e0, et, 1e-6, 0, "spectral energy, snapshot " + k);
            }
            double mx = 0, dev = 0;
            foreach (var c in new[] { "ax", "ay" })
                foreach (var part in new[] { "_re", "_im" })
                {
                    var a = Arr(fld, c + part); var b = Arr(env, c + part);
                    for (int i = 0; i < a.Length; i++) { mx = Math.Max(mx, Math.Abs(b[i])); dev = Math.Max(dev, Math.Abs(a[i] - b[i])); }
                }
            Assert.Less(dev / mx, 1e-6, "field snapshots = envelope snapshots");
            var lre = Arr(fld, "ax_re"); var lim = Arr(fld, "ax_im"); double last = 0;
            for (int i = 0; i < n; i++) last = Math.Max(last, Math.Abs(lre[(ns - 1) * n + i] - fld.Output.Ax[i].Real) + Math.Abs(lim[(ns - 1) * n + i] - fld.Output.Ax[i].Imaginary));
            Assert.Less(last / mx, 1e-9, "last snapshot = output");
        }

        /// <summary>sigma = 0: the medium is isotropic, the field model stays scalar and x-only input gives no y (the WP X2 path is not taken).</summary>
        [Test(Reference = "isotropic Kerr tensor: no XPW, scalar path", Tolerance = "exact")]
        public void FieldXpw_IsotropicMedium_StaysScalar()
        {
            var r = Plate("BaF2", 0.01, 0, 22.5, EnergyForB(0.1, 0.01, 300e-15), "carrier", false, 300e-15, 1024, 6e-12, 50);
            Assert.False(r.Records[0].Steps.Representation.Contains("x and y"), "scalar field mode");
            Assert.Equal(0.0, r.Output.Ay.Sum(c => c.Magnitude), "no y component");
        }

        /// <summary>The vector field form takes Kerr and Raman only: a cubic crystal with an extra response in carrier mode is a compile error
        /// that names the response (not a silent scalar run).</summary>
        [Test(Reference = "refusal: vector carrier-resolved propagation does not take extra responses", Tolerance = "exact")]
        public void FieldXpw_WithAnExtraResponse_IsRejected()
        {
            var mat = FlatMaterial(2e-20); mat.Set("kerrAnisotropy", -1.2);
            var el = O("id", "cell", "type", "bulk", "material", "X", "lengthM", 1e-3, "beam", O("kind", "constant", "radiusM", 100e-6),
                "timeResponse", O("kind", "expression", "expr", "1e-25*I"));
            var j = O("format", "ultrafast-system", "version", 2, "name", "t");
            j.Set("materials", O("X", mat)); j.Set("elements", A(el));
            var pulse = O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 300e-15, "energyJ", 1e-6, "polarization", "x");
            string msg = null;
            try { Go(SystemDescription.FromJson(j), Spec(pulse, O("physics", O("fieldMode", "carrier"), "grid", O("snapCarrier", true)))); }
            catch (Exception ex) { msg = ex.Message; }
            Assert.True(msg != null && msg.Contains("Kerr and Raman responses only"), "message: " + msg);
        }
    }
}
