// CoatingChi2Tests.cs -- second harmonic of films and interfaces at Level 1 (Physics/CoatingChi2.cs, `coating.nonlinear.chi2`).
// References: C-infinity-v selection rules; undepleted phase-matched second-harmonic generation (Boyd, Nonlinear Optics, sec. 2.2); a source transfer
// matrix solved here from Maxwell's equations with sheet jump conditions (the multilayer method of Bethune, J. Opt. Soc. Am. B 6, 910 (1989)),
// independent of the engine's reciprocity integral; the thin-layer limit of an interface susceptibility; the 1-D FDTD (Level 3).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: second harmonic of films and interfaces (chi2)")]
    public class CoatingChi2Tests
    {
        private const double Lam = 1030e-9, Na = 1.45, L = 3e-6, Area = 1e-8;
        private const double Cl = PhysicalConstants.SpeedOfLightMPerS;
        private static readonly double Wc = 2 * Math.PI * Cl / Lam;
        private static readonly Complex I = Complex.ImaginaryOne;

        private static FilmStack Film(double n0, double ns, params (double n, double d)[] layers) => new FilmStack
        {
            Incident = FilmStack.Constant(n0), Substrate = FilmStack.Constant(ns),
            Layers = layers.Select(x => new FilmLayer { Material = FilmStack.Constant(x.n), ThicknessM = x.d }).ToList(),
            LayerNames = layers.Select((x, i) => "l" + i).ToList()
        };

        private static CoatingChi2Spec Spec0(int n) => new CoatingChi2Spec { LayerZzz = new double[n], LayerZxx = new double[n], LayerXzx = new double[n] };
        private static CoatingChi2Spec Bulk(int n, double zzz, double zxx, double xzx, params int[] at)
        {
            var s = Spec0(n);
            foreach (int l in at) { s.LayerZzz[l] = zzz; s.LayerZxx[l] = zxx; s.LayerXzx[l] = xzx; }
            return s;
        }

        private static double Largest(Complex[,] k) => k.Cast<Complex>().Max(z => z.Magnitude);

        [Test(Category = "coatings", Reference = "C-infinity-v about the normal: no second harmonic at normal incidence, and s light in gives no s light out", Tolerance = "exactly 0")]
        public void SelectionRules_GiveExactZeros()
        {
            var stack = Film(1.0, 1.5, (2.1, 120e-9), (1.45, 180e-9));
            var spec = Bulk(2, 2e-12, 1e-12, 0.7e-12, 0, 1);
            spec.Sheets.Add(new CoatingChi2Sheet { Index = 0, Zzz = 1e-20, Zxx = 2e-20, Xzx = 3e-20 });
            foreach (bool sub in new[] { false, true })
            {
                var k0 = CoatingChi2.Kernel(stack, spec, 0, CoatingChi2.Pump(stack, Wc, 0), 2 * Wc, sub);
                Assert.True(Largest(k0) == 0, "normal incidence: exactly no second harmonic");
                double th = Math.PI / 4;
                var k = CoatingChi2.Kernel(stack, spec, th, CoatingChi2.Pump(stack, Wc, th), 2 * Wc, sub);
                Assert.True(k[0, 0] == Complex.Zero, "s in, s out: exactly zero");
                Assert.True(k[1, 0] != Complex.Zero, "s in, p out");
                Assert.True(k[0, 1] != Complex.Zero, "s out needs s and p in");
            }
        }

        [Test(Category = "coatings", Reference = "undepleted, phase-matched second-harmonic generation in an index-matched layer at 45 deg (Boyd, Nonlinear Optics, sec. 2.2): |a_2| = omega_2 chi_eff |a|^2 L / (4 n c cos theta) in real field amplitudes, chi_eff = sin theta chi_zxx (s in) or sin theta (2 chi_xzx cos^2 + chi_zxx cos^2 + chi_zzz sin^2) (p in)", Tolerance = "1e-6 relative")]
        public void IndexMatchedLayer_HasTheUndepletedAmplitude()
        {
            const double zzz = 0.7e-12, zxx = 1.3e-12, xzx = 0.9e-12;
            double th = Math.PI / 4, s = Math.Sin(th), c = Math.Cos(th);
            var stack = Film(Na, Na, (Na, L));
            var spec = Bulk(1, zzz, zxx, xzx, 0);
            var k = CoatingChi2.Kernel(stack, spec, th, CoatingChi2.Pump(stack, Wc, th), 2 * Wc, true);
            double unit = 2 * Wc * L / (4 * Na * Cl * c);
            Assert.Close(unit * s * zxx, k[1, 0].Magnitude, 1e-6, 0, "s in");
            Assert.Close(unit * s * (2 * xzx * c * c + zxx * c * c + zzz * s * s), k[1, 2].Magnitude, 1e-6, 0, "p in");
            // backwards the two waves are out of step by 4 k_z: |int e^{4 i k_z z} dz| = |sin(2 k_z L) / (2 k_z)| instead of L
            double kz = Na * Wc / Cl * c;
            var back = CoatingChi2.Kernel(stack, spec, th, CoatingChi2.Pump(stack, Wc, th), 2 * Wc, false);
            Assert.Close(unit / L * s * zxx * Math.Abs(Math.Sin(2 * kz * L) / (2 * kz)), back[1, 0].Magnitude, 1e-6, 0, "s in, reflected");
        }

        // ------------------------------------------------------------------ an independent source transfer matrix

        private static readonly double[] GaussX = { -0.9324695142031521, -0.6612093864662645, -0.2386191860831969, 0.2386191860831969, 0.6612093864662645, 0.9324695142031521 };
        private static readonly double[] GaussW = { 0.1713244923791704, 0.3607615730481386, 0.4679139345726910, 0.4679139345726910, 0.3607615730481386, 0.1713244923791704 };

        // the tangential state (E_t, Z0 H_t) along z (into the substrate): (E_y, H_x) for s, (E_x, H_y) for p, with the in-plane wave number k0 xi
        private static (Complex E, Complex H) Step(bool p, double n, double xi, double k0, double d, (Complex E, Complex H) v)
        {
            Complex cos = Complex.Sqrt(1 - xi * xi / (n * n)), beta = k0 * n * cos;
            Complex a12 = p ? I * k0 * cos * cos : -I * k0, a21 = p ? I * k0 * n * n : -I * k0 * n * n * cos * cos;
            Complex cd = Complex.Cos(beta * d), sd = Complex.Sin(beta * d) / beta;
            return (cd * v.E + sd * a12 * v.H, sd * a21 * v.E + cd * v.H);
        }

        /// <summary>H / E of a wave travelling towards +z (into the substrate).</summary>
        private static Complex Down(bool p, double n, double xi)
        {
            var cos = Complex.Sqrt(1 - xi * xi / (n * n));
            return p ? n / cos : -n * cos;
        }

        /// <summary>The outgoing tangential fields above and below for an incident wave (E_t = <paramref name="incident"/>) and jumps of the state at the
        /// given depths (sorted by depth within the walk).</summary>
        private static (Complex up, Complex down, Func<double, int, (Complex E, Complex H)> at) Solve(bool p, double[] n, double[] d, double n0, double ns, double xi, double k0,
            Complex incident, List<(double z, int layer, Complex dE, Complex dH)> jumps)
        {
            var jumpsAt = jumps.OrderBy(j => j.layer).ThenBy(j => j.z).ToList();
            (Complex E, Complex H) Walk((Complex E, Complex H) v, bool sources)
            {
                int q = 0;
                for (int l = 0; l <= n.Length; l++)
                {
                    double z = 0;
                    // layer index n.Length: sheets in the substrate just below the last interface
                    while (sources && q < jumpsAt.Count && jumpsAt[q].layer == l)
                    {
                        var j = jumpsAt[q++];
                        if (l < n.Length) v = Step(p, n[l], xi, k0, j.z - z, v);
                        z = j.z; v = (v.E + j.dE, v.H + j.dH);
                    }
                    if (l < n.Length) v = Step(p, n[l], xi, k0, d[l] - z, v);
                }
                return v;
            }
            Complex y0 = Down(p, n0, xi), ys = Down(p, ns, xi);
            // top state = incident (1, y0) + r (1, -y0); bottom state = t (1, ys): two equations for r and t
            var src = Walk((incident, incident * y0), true);
            var r1 = Walk((Complex.One, -y0), false);
            var det = r1.E * (-ys) - (-Complex.One) * r1.H;
            Complex r = (-src.E * (-ys) - (-Complex.One) * (-src.H)) / det, t = (r1.E * (-src.H) - (-src.E) * r1.H) / det;
            var top = (E: incident + r, H: (incident - r) * y0);
            (Complex, Complex) At(double z, int layer)
            {
                var v = top;
                for (int l = 0; l < layer; l++) v = Step(p, n[l], xi, k0, d[l], v);
                return layer < n.Length ? Step(p, n[layer], xi, k0, z, v) : v;
            }
            return (r, t, At);
        }

        [Test(Category = "coatings", Reference = "a source transfer matrix from Maxwell's equations (sheet polarisations as jumps of the tangential fields; the multilayer method of Bethune, J. Opt. Soc. Am. B 6, 910 (1989)) on a 13-layer stack at 45 deg with bulk and interface chi2: the reflected and transmitted second harmonic for every product of the s and p pump", Tolerance = "1e-8 of the largest amplitude")]
        public void ReciprocityKernel_EqualsASourceTransferMatrix_OnAThirteenLayerStack()
        {
            double n0 = 1.0, ns = 1.5, th = Math.PI / 4;
            var n = Enumerable.Range(0, 13).Select(i => i % 2 == 0 ? 2.1 : 1.45).ToArray();
            var d = n.Select((x, i) => Lam / (4 * x) * (0.7 + 0.06 * i)).ToArray();
            var stack = Film(n0, ns, n.Select((x, i) => (x, d[i])).ToArray());
            var spec = Bulk(13, 2e-12, 1.1e-12, 0.6e-12, 0, 4, 7);
            var sheets = new[] { (0, false), (5, false), (5, true), (13, true) };
            foreach (var (i, sub) in sheets) spec.Sheets.Add(new CoatingChi2Sheet { Index = i, Zzz = 3e-20, Zxx = 1e-20, Xzx = 2e-20, SubstrateSide = sub });
            double w = 2.06 * Wc, k0 = w / Cl, k0c = Wc / Cl, xi = n0 * Math.Sin(th), cos0 = Math.Cos(th), coss = Math.Sqrt(1 - xi * xi / (ns * ns));

            // the pump of unit vector amplitude at the carrier: (E_x, E_y, E_z) at a depth
            var none = new List<(double, int, Complex, Complex)>();
            var pumpS = Solve(false, n, d, n0, ns, xi, k0c, 1, none).at;
            var pumpP = Solve(true, n, d, n0, ns, xi, k0c, cos0, none).at;
            (Complex x, Complex y, Complex z) Us(double z, int l) => (0, pumpS(z, l).E, 0);
            // E_z = -xi H_y / n^2
            (Complex x, Complex y, Complex z) Up(double z, int l, double nMed) { var v = pumpP(z, l); return (v.E, 0, -xi * v.H / (nMed * nMed)); }

            var pump = CoatingChi2.Pump(stack, Wc, th);
            foreach (bool intoSub in new[] { false, true })
            {
                var k = CoatingChi2.Kernel(stack, spec, th, pump, w, intoSub);
                var want = new Complex[2, 3];
                for (int product = 0; product < 3; product++)
                {
                    var jumpS = new List<(double, int, Complex, Complex)>(); var jumpP = new List<(double, int, Complex, Complex)>();
                    // p: the sheet polarisation over eps0 (times length); nMed: the medium it sits in
                    void Source(double z, int l, double nMed, double zzz, double zxx, double xzx, double weight)
                    {
                        var u = product == 2 ? Up(z, l, nMed) : Us(z, l);
                        var v = product == 0 ? Us(z, l) : Up(z, l, nMed);
                        double mult = (product == 1 ? 2 : 1) * weight / 2;   // cross term twice; P at 2 omega of real fields a cos(omega t)
                        Complex px = mult * xzx * (u.x * v.z + u.z * v.x), py = mult * xzx * (u.y * v.z + u.z * v.y), pz = mult * (zxx * (u.x * v.x + u.y * v.y) + zzz * u.z * v.z);
                        jumpS.Add((z, l, 0, -I * k0 * py));
                        jumpP.Add((z, l, -I * k0 * xi * pz / (nMed * nMed), I * k0 * px));
                    }
                    foreach (int l in new[] { 0, 4, 7 })
                    {
                        const int panels = 40;
                        double h = d[l] / panels;
                        for (int q = 0; q < panels; q++)
                            for (int j = 0; j < 6; j++) Source(h * (q + 0.5 * (1 + GaussX[j])), l, n[l], spec.LayerZzz[l], spec.LayerZxx[l], spec.LayerXzx[l], 0.5 * h * GaussW[j]);
                    }
                    foreach (var sh in spec.Sheets)
                    {
                        double nMed = sh.SubstrateSide ? (sh.Index == n.Length ? ns : n[sh.Index]) : (sh.Index == 0 ? n0 : n[sh.Index - 1]);
                        Source(0, sh.Index, nMed, sh.Zzz, sh.Zxx, sh.Xzx, 1);
                    }
                    var os = Solve(false, n, d, n0, ns, xi, k0, 0, jumpS); var op = Solve(true, n, d, n0, ns, xi, k0, 0, jumpP);
                    want[0, product] = intoSub ? os.down : os.up;
                    want[1, product] = (intoSub ? op.down : op.up) / (intoSub ? coss : cos0);
                }
                double top = Largest(want), worst = 0;
                for (int o = 0; o < 2; o++)
                    for (int i = 0; i < 3; i++) worst = Math.Max(worst, (k[o, i] - want[o, i]).Magnitude / top);
                Console.WriteLine($"    {(intoSub ? "into the substrate" : "reflected")}: largest {top:E3} m/V, worst difference {worst:E2}");
                Assert.Less(worst, 1e-8, intoSub ? "into the substrate" : "reflected");
            }
        }

        [Test(Category = "coatings", Reference = "a layer of thickness delta and susceptibility chi becomes the interface susceptibility chi delta on the side whose index it has, with an error of first order in delta", Tolerance = "below 4 pi delta n / lambda, and 10 times smaller for delta / 10 (8 to 12)")]
        public void ThinLayer_EqualsAnInterfaceSheet_ToFirstOrder()
        {
            double th = Math.PI / 4;
            var bare = Film(1.0, 1.5, (2.1, 150e-9), (1.45, 200e-9));
            var sheet = Spec0(2);
            double Error(double delta)
            {
                var thin = Film(1.0, 1.5, (2.1, 150e-9), (1.45, delta), (1.45, 200e-9));
                sheet.Sheets = new List<CoatingChi2Sheet> { new CoatingChi2Sheet { Index = 1, Zzz = 2e-12 * delta, Zxx = 1e-12 * delta, Xzx = 0.5e-12 * delta, SubstrateSide = true } };
                var a = CoatingChi2.Kernel(thin, Bulk(3, 2e-12, 1e-12, 0.5e-12, 1), th, CoatingChi2.Pump(thin, Wc, th), 2 * Wc, false);
                var b = CoatingChi2.Kernel(bare, sheet, th, CoatingChi2.Pump(bare, Wc, th), 2 * Wc, false);
                double worst = 0, top = Largest(b);
                for (int o = 0; o < 2; o++)
                    for (int i = 0; i < 3; i++) worst = Math.Max(worst, (a[o, i] - b[o, i]).Magnitude / top);
                return worst;
            }
            double e1 = Error(1e-10), e2 = Error(1e-11);
            Console.WriteLine($"    error {e1:E3} at 0.1 nm, {e2:E3} at 0.01 nm");
            Assert.Less(e1, 4 * Math.PI * 1e-10 * 1.45 / Lam * 4, "first order");
            Assert.Close(10, e1 / e2, 0.2, 0, "ratio");
        }

        private static PulseField GaussPulse(double peakW, double fwhmS, int n = 2048, double dt = 0.5e-15, double angle = 0)
        {
            var g = FrequencyGrid.Create(n, dt, Wc);
            var t = g.Time.Select(x => new Complex(Math.Sqrt(peakW) * Math.Exp(-2 * Math.Log(2) * x * x / (fwhmS * fwhmS)), 0)).ToArray();
            var a = SpectralTransform.TimeToFreq(t);
            return new PulseField(g, a.Select(z => z * Math.Cos(angle)).ToArray(), a.Select(z => z * Math.Sin(angle)).ToArray());
        }

        [Test(Category = "coatings", Reference = "the 1-D FDTD with chi2 (Level 3) on a three-layer stack at 45 deg, s and p: the second-harmonic energy fractions of a plane wave", Tolerance = "2e-2 relative")]
        public void Level1_AgreesWithTheFdtd_At45Degrees()
        {
            const double intensity = 1e15, fwhm = 100e-15;
            double th = Math.PI / 4, n0 = 1.0, ns = 1.45, dH = Lam / (4 * 2.1), dL = Lam / (4 * 1.45);
            var stack = Film(n0, ns, (2.1, dH), (1.45, dL), (2.1, dH));
            var spec = Bulk(3, 0.7e-12, 1.3e-12, 0.9e-12, 0, 2);
            foreach (var pol in new[] { "s", "p" })
            {
                var chi = O("symmetry", "cinfv", "zzzMPerV", 0.7e-12, "zxxMPerV", 1.3e-12, "xzxMPerV", 0.9e-12);
                var req = O("stack", O("incident", O("n", n0), "substrate", O("n", ns), "layers", A(O("n", 2.1, "name", "H", "thicknessM", dH), O("n", 1.45, "name", "L", "thicknessM", dL), O("n", 2.1, "name", "J", "thicknessM", dH))),
                    "wavelengthM", Lam, "n2M2PerW", O("H", 0.0), "pulse", O("shape", "gaussian", "durationFwhmFs", fwhm * 1e15, "peakIntensityWM2", intensity), "pointsPerWavelength", 96,
                    "aoiDeg", 45.0, "pol", pol, "chi2", O("layers", O("H", chi, "J", O("symmetry", "cinfv", "zzzMPerV", 0.7e-12, "zxxMPerV", 1.3e-12, "xzxMPerV", 0.9e-12))));
                var o = Fdtd1DVector.Run(NonlinearProblem.FromJson(req, true), kerr: false);
                var p = GaussPulse(intensity * Area, fwhm, angle: pol == "p" ? Math.PI / 2 : 0);
                var r = CoatingChi2.Reflect(stack, spec, th, p, Area);
                // a plane wave: the second harmonic fills the same area as the pump (the Gaussian beam's harmonic fills half of it)
                double refl = 2 * r.ForwardJ / p.TotalEnergyJ(), trans = 2 * r.BackJ / p.TotalEnergyJ();
                Console.WriteLine($"    {pol}: reflected {refl:E4} (FDTD {o.Values["shReflectedFraction"]:E4}), into the substrate {trans:E4} (FDTD {o.Values["shTransmittedFraction"]:E4})");
                Assert.Close(o.Values["shReflectedFraction"], refl, 2e-2, 0, pol + " reflected");
                Assert.Close(o.Values["shTransmittedFraction"], trans, 2e-2, 0, pol + " transmitted");
            }
        }

        // ------------------------------------------------------------------ on a mirror of a system

        private static JsonArray Stack3() => A(O("n", 2.1, "name", "H", "qwot", 1.0), O("n", 1.45, "name", "L", "qwot", 1.0), O("n", 2.1, "name", "H", "qwot", 1.0));
        private static JsonObject Chi2Spec(string mode = null)
        {
            var c = O("layers", O("H", O("symmetry", "cinfv", "zzzMPerV", 2e-12, "zxxMPerV", 1e-12, "xzxMPerV", 1e-12)),
                "interfaces", A(O("index", 0, "zzzM2PerV", 2e-20)));
            if (mode != null) c.Set("secondHarmonic", mode);
            return c;
        }
        private static JsonObject Mirror(JsonObject nonlinear)
        {
            var coating = O("kind", "stack", "designWavelengthM", Lam, "layers", Stack3());
            if (nonlinear != null) coating.Set("nonlinear", nonlinear);
            return O("id", "m", "type", "mirror", "aoiDeg", 45.0, "planeOfIncidenceDeg", 90.0, "coating", coating);
        }
        private static SystemDescription System1(bool branched, params JsonObject[] elements)
        {
            var s = O("format", "ultrafast-system", "version", 2, "name", "chi2");
            if (branched) s.Set("topology", "branched");
            s.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(s);
        }
        private static Specs.RunSpec Run1(string polarisation = null)
        {
            var extra = O("grid", O("auto", false, "n", 1024, "windowS", 1e-12));
            if (polarisation != null) extra.Set("physics", O("polarization", polarisation));
            return Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", 1e15 * Area), extra);
        }

        [Test(Category = "coatings", Reference = "undepleted first order with the fundamental scaled by sqrt(1 - SH share): the output is the linear mirror's times that factor, the by-products carry the harmonic at 2 omega, and the loss budget closes; a Branched system routes the port \"sh\"", Tolerance = "1e-9 relative")]
        public void Mirror_GivesByProducts_ClosesTheBudget_AndRoutesThePort()
        {
            var nl = O("areaM2", Area, "chi2", Chi2Spec());
            var lin = Go(System1(false, Mirror(null)), Run1());
            var res = Go(System1(false, Mirror(nl)), Run1());
            var rec = res.Records[0];
            double fwd = res.At["m#sh"].TotalEnergyJ(), back = res.At["m#shBack"].TotalEnergyJ(), eta = (fwd + back) / rec.EnergyInJ;
            Console.WriteLine($"    in {rec.EnergyInJ:E3} J, SH {fwd:E3} J forward, {back:E3} J back, share {eta:E3}");
            Assert.Greater(fwd, 0, "forward"); Assert.Greater(back, 0, "back");
            Assert.Close(fwd, rec.Values["coatingSecondHarmonicJ"], 1e-9, 0, "value");
            Assert.Close(eta, rec.Values["coatingSecondHarmonicEfficiency"], 1e-9, 0, "efficiency");
            Assert.Close(lin.Output.TotalEnergyJ() * (1 - eta), res.Output.TotalEnergyJ(), 1e-9, 0, "fundamental");
            Assert.Close(rec.EnergyInJ - res.Output.TotalEnergyJ(), rec.LossJ.Values.Sum(), 1e-9, 0, "budget");
            Assert.Close(2 * res.Output.Grid.OmegaCenter, res.At["m#sh"].Grid.OmegaCenter, 1e-12, 0, "carrier of the harmonic");

            var plate = O("id", "w", "type", "mirror", "reflectance", 1.0);
            var graph = Go(System1(true, Mirror(nl).Set("next", O("out", "end", "sh", "w")), plate.Set("next", "virtual")), Run1());
            Assert.Close(fwd, graph.At["w"].TotalEnergyJ(), 1e-9, 0, "the harmonic reaches the element on port sh");
        }

        [Test(Category = "coatings", Reference = "the refusals: scalar polarisation, a film without a stated symmetry, the mode that is not modelled", Tolerance = "messages")]
        public void Mirror_Refusals()
        {
            string Message(JsonObject chi2, string polarisation = null)
            {
                try { Go(System1(false, Mirror(O("areaM2", Area, "chi2", chi2))), Run1(polarisation)); }
                catch (Exception ex) { return ex.Message; }
                throw new AssertionException("no refusal");
            }
            Assert.True(Message(Chi2Spec(), "scalar").Contains("physics.polarization \"jones\""), "scalar");
            Assert.True(Message(Chi2Spec("mainField")).Contains("\"byproduct\""), "mainField");
            Assert.True(Message(O("layers", O("H", O("zzzMPerV", 1e-12)))).Contains("no bulk chi2"), "amorphous");
        }
    }
}
