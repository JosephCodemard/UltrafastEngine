// CoatingCarrierReferenceTests.cs -- the Level 1.5 free carriers of the `coating` operator (core CoatingDepthFields and CoatingCarrierResponse) against
// references that do not share its code: the carrier-resolved first-order reference (CarrierResolvedFirstOrder, CoatingStackTimeExperiment.cs) without the
// FDTD's trailing period average (and with a half-period lag, which the gate must see); a uniform thin layer (Airy field, core bulk PlasmaResponse,
// closed-form Drude change, photon + drift-energy budget); a sliced transfer matrix (p light with Ez, an absorbing layer, two carrier materials with their own
// collision times); Poynting's theorem and the loss budget; the guards (time-window wrap-around, weak bins, sub-step cap, memory, solved band); the robust
// bandwidth; the higher orders against the FDTD at a carrier change of 0.05 and 0.1.
// Main helpers: Op / Ref / Aligned / Change (operator against the reference on one grid), Apply (the operator on a pulse), Bulk / BulkHistory (the core bulk
// plasma at a local intensity), SlicedChange (r' / r - 1 from the transfer matrices).
// Docs: docs/plugins/coatings.md#level-1-nonlinear-coating.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Pulses;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: Level 1.5 free carriers against independent references")]
    public class CoatingCarrierReferenceTests
    {
        /// <summary>The operator (Level 1.5, Kerr off) on the problem's pulse and grid: mean density, centroid shift, reflected-energy loss, the field change (<see cref="Aligned"/>).</summary>
        internal static (double density, double shift, double loss, double[] change) Op(Item3Stack s, JsonObject frozen, NonlinearProblem pr, double tauFs, JsonObject carriers)
        {
            double area = 1e-8;
            RunResult Go1(bool nl)
            {
                var op = O("kind", "coating", "stack", frozen, "n2M2PerW", O("H", 0.0, "L", 0.0), "areaM2", area);
                if (nl) op.Set("carriers", carriers);
                var t = O("id", "m", "type", "transform"); t.Set("operators", A(op));
                var pulse = O("shape", "gaussian", "centerWavelengthM", s.LambdaM, "durationFwhmS", tauFs * 1e-15, "peakPowerW", pr.PeakIntensityWM2 * area);
                return Go(Sys(t), Spec(pulse, O("grid", O("auto", false, "n", pr.Grid.N, "windowS", pr.Grid.N * pr.Grid.Dt), "physics", O("selfSteepening", true, "raman", false), "stepper", O("tolerance", 1e-10))));
            }
            var rn = Go1(true); var rl = Go1(false);
            double en = rn.Output.SpectralIntensity().Sum(), el = rl.Output.SpectralIntensity().Sum();
            return (rn.Records[0].Values["peakCarrierDensityM3"], SpectralCentroid(rn.Output) - SpectralCentroid(rl.Output), 1 - en / el,
                Aligned(pr, rn.Output.TemporalAx(), rl.Output.TemporalAx()));
        }

        internal static (double density, double shift, double loss, double[] change) Ref(NonlinearProblem pr, bool periodAverage, double lagS)
        {
            var r = CarrierResolvedFirstOrder.Run(pr, false, true, 16, false, periodAverage, lagS);
            var o = r.Output.Values;
            return (r.MeanDensityM3, o["centroidShiftRadPerS"], 1 - o["reflectedFraction"] / o["linearReflectedFraction"], Change(r.Output.Reflected, r.Output.Reference));
        }

        private static double D(double a, double b) => Math.Abs(a / b - 1);

        /// <summary>The engine reports the reflected pulse in its propagation frame (the stack's group delay at the carrier taken out); the reference keeps
        /// the delay. Both outputs are moved by the difference of the temporal centroids of the linear pulses (the reference's spectral convention:
        /// a delay tau multiplies the spectrum by e^{+i Omega tau}), then compared by <see cref="Change"/>.</summary>
        internal static double[] Aligned(NonlinearProblem pr, Complex[] nl, Complex[] lin)
        {
            double Tc(Complex[] a) { double s0 = 0, s1 = 0; for (int i = 0; i < a.Length; i++) { double v = a[i].Magnitude * a[i].Magnitude; s0 += v; s1 += v * pr.Grid.T[i]; } return s1 / s0; }
            double tau = Tc(pr.LinearOutput) - Tc(lin);
            Complex[] Move(Complex[] a) { var sp = pr.Grid.Spectrum(a); for (int k = 0; k < sp.Length; k++) sp[k] *= Complex.Exp(Complex.ImaginaryOne * pr.Grid.Omega[k] * tau); return pr.Grid.Time(sp); }
            return Change(Move(nl), Move(lin));
        }

        /// <summary>The change of the reflected field in the frame of the local linear field, (nl - lin) e^{-i arg lin} / max |lin|, as re, im pairs (the
        /// two codes give the linear field different absolute phases).</summary>
        internal static double[] Change(Complex[] nl, Complex[] lin)
        {
            double m = lin.Max(z => z.Magnitude); var r = new double[2 * nl.Length];
            for (int i = 0; i < nl.Length; i++) { var d = lin[i].Magnitude > 0 ? (nl[i] - lin[i]) * Complex.Conjugate(lin[i]) / (lin[i].Magnitude * m) : Complex.Zero; r[2 * i] = d.Real; r[2 * i + 1] = d.Imaginary; }
            return r;
        }

        /// <summary>Largest |difference| of two change curves (<see cref="Change"/>) over the largest |change| of the second.</summary>
        internal static double D(double[] a, double[] b)
        {
            double m = 0, d = 0;
            for (int i = 0; i < a.Length; i += 2)
            {
                m = Math.Max(m, Math.Sqrt(b[i] * b[i] + b[i + 1] * b[i + 1]));
                double x = a[i] - b[i], y = a[i + 1] - b[i + 1]; d = Math.Max(d, Math.Sqrt(x * x + y * y));
            }
            return m > 0 ? d / m : double.NaN;
        }

        [Test(Category = "coatings", Reference = "the carrier-resolved first-order reflection (real field on a grid 16 times finer than the envelope grid, electrons born at rest, the K-photon loss as a real current, read-out with the field of each frequency) with the generation from the cycle-averaged intensity of the envelope at the same instant: the physics of Level 1.5 in an independent implementation; quarter-wave, double-chirped and Gires-Tournois mirrors at 30 and 120 fs, K = 3. The same reference with the generation delayed by half an optical period is more than twice the gate away, so a half-period offset in Level 1.5 would fail it", Tolerance = "d = |Level 1.5 / reference - 1| <= 0.5 % for the density, the blue shift, the reflected-energy loss and the complex change of the reflected field over the pulse (largest |difference| over the largest |change|); measured 1.5e-5, 0.37 %, 0.033 %, 0.24 %. The half-period lag moves the field change by 2.2-10.6 % (> 1 % required)")]
        public void FollowsTheCarrierResolvedReference_AndCatchesAHalfPeriodOffset()
        {
            var worst = new double[4]; var worstLag = new double[4]; double minLagField = double.MaxValue;
            foreach (var st in Item3Stack.All())
                foreach (double tau in new[] { 30.0, 120.0 })
                {
                    var fr = st.Frozen(); double sigma = Item3Experiment.CalibratedSigma(st, 3);
                    var pr = NonlinearProblem.FromJson(st.Request(tau, st.CarrierIntensityWM2, null, Item3Experiment.Carriers(sigma, 3), 96, 0, fr), true);
                    var op = Op(st, fr, pr, tau, Item3Experiment.Carriers(sigma, 3, true, "level1.5"));
                    var rf = Ref(pr, false, 0);
                    var lag = Ref(pr, false, Math.PI / pr.OmegaC);
                    var d = new[] { D(op.density, rf.density), D(op.shift, rf.shift), D(op.loss, rf.loss), D(op.change, rf.change) };
                    var dl = new[] { D(lag.density, rf.density), D(lag.shift, rf.shift), D(lag.loss, rf.loss), D(lag.change, rf.change) };
                    Console.WriteLine($"    {st.Key} {tau} fs (dt {pr.Grid.Dt * 1e15:F2} fs): Level 1.5 / reference - 1: density {d[0]:E2}, shift {d[1]:E2}, loss {d[2]:E2}, field change {d[3]:E2}; half-period lag: {dl[0]:E2}, {dl[1]:E2}, {dl[2]:E2}, {dl[3]:E2}");
                    for (int i = 0; i < 4; i++) { worst[i] = Math.Max(worst[i], d[i]); worstLag[i] = Math.Max(worstLag[i], dl[i]); }
                    minLagField = Math.Min(minLagField, dl[3]);
                }
            Console.WriteLine($"    worst: {string.Join(", ", worst.Select(x => x.ToString("E2")))}; half-period lag: largest {string.Join(", ", worstLag.Select(x => x.ToString("E2")))}, smallest field change {minLagField:E2}");
            var names = new[] { "density", "blue shift", "reflected-energy loss", "field change" };
            for (int i = 0; i < 4; i++) Assert.Less(worst[i], 0.005, "Level 1.5 against the reference: " + names[i]);
            Assert.Greater(minLagField, 0.01, "a half-period lag moves the field change by more than twice the gate at every point");
        }

        // ------------------------------------------------------------------ helpers for the closed-form and sliced-TMM references

        private const double C0 = 2.99792458e8, Area = 1e-8;

        internal static PulseField Gauss(double lam, double fwhm, double intensity, int n, double window)
        {
            var g = FrequencyGrid.Create(n, window / n, 2 * Math.PI * C0 / lam);
            var at = g.Time.Select(t => (Complex)(Math.Sqrt(intensity * Area) * Math.Exp(-2 * Math.Log(2) * t * t / (fwhm * fwhm)))).ToArray();
            return new PulseField(g, SpectralTransform.TimeToFreq(at), new Complex[n]);
        }

        /// <summary>The coating operator applied directly to <paramref name="p"/> (the field before the stack's reflection).</summary>
        internal static (PulseField output, TransformContext tc, CoatingOperator op) Apply(JsonObject stack, PulseField p, JsonObject carriers, double aoiDeg = 0, string pol = "s", Action<CoatingOperator> configure = null)
        {
            var spec = O("kind", "coating", "stack", stack, "n2M2PerW", O("H", 0.0), "areaM2", Area, "aoiDeg", aoiDeg, "polarization", pol);
            if (carriers != null) spec.Set("carriers", carriers);
            var tc = new TransformContext { ElementId = "m", Omega0 = p.Grid.ReportOmega };
            var op = (CoatingOperator)TransformOperators.Create(spec, 0, tc);
            configure?.Invoke(op);
            return (op.Apply(p), tc, op);
        }

        /// <summary>3-photon carriers; <paramref name="instantaneous"/>: the Drude index at the carrier for every frequency (frequencyResolved false: the
        /// change at time t is the index change at t, as in the transfer-matrix references; the born-at-rest form adds corrections of order 1 / (omega_c tau)).</summary>
        private static JsonObject Mpi(object material, double sigma, bool absorption = true, bool instantaneous = false)
        {
            var c = O("order", 3, "sigmaK", sigma, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "absorption", absorption);
            if (instantaneous) c.Set("frequencyResolved", false);
            if (material is string s) c.Set("material", s); else c.Set("material", (JsonValue)material);
            return c;
        }

        /// <summary>The core bulk plasma (no coating code) of the carriers of <see cref="Mpi"/> in a medium of index n.</summary>
        private static PlasmaResponse Bulk(double n, double sigma, double wc, double tauC = double.PositiveInfinity)
        {
            var r = new PlasmaResponse { N0 = n, DrudeMassRatio = 0.5, CollisionTimeS = tauC, Avalanche = false, Absorption = true, SkipNegligible = false };
            r.Channels.Add(new PlasmaResponse.Channel { Name = "bulk", Rate = new MpiRate(sigma, 3, 3 * PlasmaResponse.RateConstants.HbarJS * wc / PlasmaResponse.RateConstants.ChargeC), DensityM3 = 2e28 });
            return r;
        }

        /// <summary>The bulk rate equation at local intensity eta I(t) on a grid 64 times finer than <paramref name="t"/>: the density at each sample of t
        /// (linear interpolation of the fine history; the forward-Euler lag of the fine grid is 1 / 128 of a sample), the ionisation energy (J/m^3) and the
        /// drift energy of electrons born at rest, int (d rho / dt) U_p dt with U_p = I_loc / (2 n c rho_c) (J/m^3).</summary>
        private static (double[] rho, double ionJ, double driftJ) BulkHistory(PlasmaResponse pl, double[] t, double tau, double i0, double eta, double n, double wc)
        {
            int m = 64, N = t.Length * m; double dt = (t[1] - t[0]) / m;
            var tf = new double[N]; var I = new double[N];
            for (int i = 0; i < N; i++) { tf[i] = t[0] + i * dt; I[i] = eta * i0 * Math.Exp(-4 * Math.Log(2) * tf[i] * tf[i] / (tau * tau)); }
            var rho = new double[N]; var loss = new double[N];
            pl.History(new UltrafastEngine.Models.ResponseContext { T = tf, Intensity = I, Omega0 = wc, N0 = n }, rho, loss);
            double ion = 0, drift = 0, rc = pl.CriticalDensityM3(wc), u = pl.MeanEnergyJ;
            for (int i = 0; i < N; i++) { ion += loss[i] * dt; drift += loss[i] / u * I[i] / (2 * n * C0 * rc) * dt; }
            var at = new double[t.Length];
            for (int j = 0; j < t.Length; j++) at[j] = j * m + 1 < N ? rho[j * m] + 0.5 * (rho[j * m + 1] - rho[j * m]) : rho[N - 1];
            return (at, ion, drift);
        }

        private static int Index(double[] t, double x) { int b = 0; for (int i = 0; i < t.Length; i++) if (Math.Abs(t[i] - x) < Math.Abs(t[b] - x)) b = i; return b; }

        [Test(Category = "coatings", Reference = "closed form of a single layer (n = 2, 5 nm, on n = 1.45, s, normal incidence): the standing wave E(y) = D (e^{-i beta y} + r12 e^{i beta y}) with D and r from the Airy conditions at the top; the density of each depth from the core bulk PlasmaResponse (3-photon ionisation, a grid 64 times finer) at the local intensity (n / n0) |E(y)|^2 I(t); the Drude change of the reflection z = (i k0 / (2 n0 r)) int d eps(y) E(y)^2 dy, d eps = -rho / rho_c (first-order perturbation; for a uniform layer -omega_p^2 L E^2 / (2 c n0 r omega_c)); the absorbed energy = K hbar omega per carrier (photon budget) + the drift energy U_p = I_loc / (2 n c rho_c) of each electron born at rest", Tolerance = "mean density 1e-4; z at 1.2 FWHM after the peak (the density complete) 0.5 %; absorbed energy 0.5 % (the drift part is 3 % of it)")]
        public void UniformThinLayer_DensityDrudeChangeAndPhotonBudget_MatchTheClosedForm()
        {
            double lam = 1030e-9, wc = 2 * Math.PI * C0 / lam, n0 = 1.0, n1 = 2.0, ns = 1.45, d = 5e-9, tau = 300e-15, i0 = 1e16, sigma = 3e-40;
            var stack = O("incident", O("n", n0), "substrate", O("n", ns), "layers", A(O("n", n1, "thicknessM", d, "name", "H")));
            var p = Gauss(lam, tau, i0, 2048, 12 * tau);
            // the Airy field (y from the layer bottom)
            double beta = wc / C0 * n1, r12 = (n1 - ns) / (n1 + ns);
            Complex em = Complex.Exp(-Complex.ImaginaryOne * beta * d), ep = Complex.Exp(Complex.ImaginaryOne * beta * d);
            Complex u = em + r12 * ep, v = n1 * (em - r12 * ep), D = 2 / (u + v / n0), r = D * u - 1;
            Complex E(double y) => D * (Complex.Exp(-Complex.ImaginaryOne * beta * y) + r12 * Complex.Exp(Complex.ImaginaryOne * beta * y));
            var pl = Bulk(n1, sigma, wc); double rc = pl.CriticalDensityM3(wc);
            var t = p.Grid.Time; int i1 = Index(t, 1.2 * tau);
            // Gauss-Legendre over the layer (16 points: the integrand is smooth over 0.06 rad of standing wave)
            var gl = GaussLegendre(16);
            double mean = 0, ion = 0, drift = 0; Complex zInt = 0;
            for (int q = 0; q < gl.x.Length; q++)
            {
                double y = 0.5 * d * (1 + gl.x[q]), w = 0.5 * d * gl.w[q];
                var e = E(y); double eta = n1 / n0 * (e.Real * e.Real + e.Imaginary * e.Imaginary);
                var (rho, ionJ, driftJ) = BulkHistory(pl, t, tau, i0, eta, n1, wc);
                mean += w * rho[t.Length - 1] / d; ion += w * ionJ; drift += w * driftJ;
                zInt += w * (-rho[i1] / rc) * e * e;
            }
            var zRef = Complex.ImaginaryOne * (wc / C0) / (2 * n0 * r) * zInt;
            var (o1, tc1, _) = Apply(stack, p, Mpi("H", sigma, false, true));
            var a = p.TemporalAx(); var b = o1.TemporalAx();
            var zOp = b[i1] / a[i1] - 1;
            var (_, tc2, _) = Apply(stack, p, Mpi("H", sigma, true));
            double absRef = Area * (ion + drift), absOp = tc2.Values["freeCarrierAbsorbedJ"];
            Console.WriteLine($"    r = {r:G5}; mean density {tc1.Values["peakCarrierDensityM3"]:E5} (closed form {mean:E5}); z at +1.2 FWHM: operator {zOp:E5}, closed form {zRef:E5} (|diff| / |z| {(zOp - zRef).Magnitude / zRef.Magnitude:E2}); absorbed {absOp:E5} J, closed form {absRef:E5} J (photons {Area * ion:E4}, drift {Area * drift:E4})");
            Assert.Close(mean, tc1.Values["peakCarrierDensityM3"], 1e-4, 0, "mean density");
            Assert.Less((zOp - zRef).Magnitude / zRef.Magnitude, 0.005, "Drude change of the reflection");
            Assert.Close(absRef, absOp, 0.005, 0, "absorbed energy: photons + drift energy");
        }

        private static (double[] x, double[] w) GaussLegendre(int n)
        {
            var x = new double[n]; var w = new double[n];
            for (int i = 0; i < n; i++)
            {
                double z = Math.Cos(Math.PI * (i + 0.75) / (n + 0.5)), pp = 0;
                for (int it = 0; it < 100; it++)
                {
                    double p1 = 1, p2 = 0;
                    for (int j = 1; j <= n; j++) { double p3 = p2; p2 = p1; p1 = ((2 * j - 1) * z * p2 - (j - 1) * p3) / j; }
                    pp = n * (z * p1 - p2) / (z * z - 1);
                    double z1 = z; z = z1 - p1 / pp; if (Math.Abs(z - z1) < 1e-15) break;
                }
                x[i] = z; w[i] = 2 / ((1 - z * z) * pp * pp);
            }
            return (x, w);
        }

        /// <summary>The sliced-TMM reference: every carrier layer cut into <paramref name="slices"/> sublayers with index sqrt(N^2 + 2 n dn(y)), dn the core
        /// Drude index of the density at depth y (bulk rate equation at the local intensity eta(y) I(t), eta = (n / n0) (|Ex|^2 + |Ez|^2) of the carrier's field),
        /// at sample <paramref name="it"/> of the pulse; the change of the reflection r' / r - 1 from the transfer matrices (ThinFilm.Evaluate), no first-order formula.</summary>
        private static Complex SlicedChange(FilmStack fs, bool[] carrier, Func<int, PlasmaResponse> plasma, double thetaRad, bool p, double wc, PulseField pulse, double tau, double i0, int it, int slices = 400)
        {
            double n0 = fs.Incident.IndexAt(wc), xi = n0 * Math.Sin(thetaRad), s0 = p ? Math.Cos(thetaRad) : 1;
            var sol = ThinFilmFields.Solve(fs.Incident, fs.Substrate, fs.Layers, wc, xi, p);
            var cut = new List<FilmLayer>();
            for (int l = 0; l < fs.Layers.Count; l++)
            {
                var L = fs.Layers[l];
                if (!carrier[l]) { cut.Add(L); continue; }
                var N = ThinFilm.ComplexIndex(L.Material, wc); double n = N.Real; var pl = plasma(l);
                double h = L.ThicknessM / slices;
                for (int k = 0; k < slices; k++)
                {
                    double y = L.ThicknessM - (k + 0.5) * h;   // from the top of the layer down
                    var f = sol.Layers[l]; var (bb, cc) = f.At(y);
                    Complex ex = s0 * bb, ez = p ? s0 * xi / (f.Nc * f.Nc) * cc : Complex.Zero;
                    double eta = n / n0 * (ex.Magnitude * ex.Magnitude + ez.Magnitude * ez.Magnitude);
                    var (rho, _, _) = BulkHistory(pl, pulse.Grid.Time, tau, i0, eta, n, wc);
                    var dn = pl.Drude(rho[it], wc, n);
                    var Ni = Complex.Sqrt(N * N + 2 * n * new Complex(dn.Re, dn.Im));
                    cut.Add(new FilmLayer { Material = FilmStack.Constant(Ni.Real, Ni.Imaginary), ThicknessM = h });
                }
            }
            Complex R(IReadOnlyList<FilmLayer> ls) { var e = ThinFilm.Evaluate(wc, thetaRad, ThinFilm.ComplexIndex(fs.Incident, wc), ThinFilm.ComplexIndex(fs.Substrate, wc), ls); return p ? e.Rp : e.Rs; }
            return R(cut) / R(fs.Layers) - 1;
        }

        private static (Complex op, Complex sliced) SlicedCase(JsonObject stack, JsonObject carriers, double aoiDeg, bool p, Func<int, PlasmaResponse> plasma, double sigma, double i0 = 1e16, double tau = 1e-12)
        {
            double lam = 1030e-9, wc = 2 * Math.PI * C0 / lam;
            var pulse = Gauss(lam, tau, i0, 2048, 12 * tau);
            var (o, _, _) = Apply(stack, pulse, carriers, aoiDeg, p ? "p" : "s");
            int it = Index(pulse.Grid.Time, 1.2 * tau);
            var zOp = o.TemporalAx()[it] / pulse.TemporalAx()[it] - 1;
            var fs = FilmStack.FromJson(stack, nm => throw new Exception(nm), "test");
            var cl = FilmLayerSelector.Select(fs.LayerNames, fs.Layers.Select(x => x.Material.Name).ToList(), carriers["material"], "test", "material");
            return (zOp, SlicedChange(fs, cl, plasma, aoiDeg * Math.PI / 180, p, wc, pulse, tau, i0, it));
        }

        [Test(Category = "coatings", Reference = "sliced transfer matrix: a quarter-wave-like layer (n = 2, 130 nm, on n = 1.45) at 45 deg, p light (|Ez|^2 is 12 % of |E|^2 in the layer), cut into 400 sublayers with the Drude index of the density at each depth (core bulk rate equation at the local intensity (n / n0)(|Ex|^2 + |Ez|^2)); r' / r - 1 from the transfer matrices against the operator's change of the field 1.2 FWHM after the peak of a 1 ps pulse (Drude at the carrier, frequencyResolved false; the layer's delay of about 2 fs against the instantaneous reference gives 1 % at 300 fs and 0.25 % at 1 ps, falling as 1 / duration). The read-out pairs Ex with +Ex and Ez with -Ez (reciprocity)", Tolerance = "|z_op - z_sliced| / |z_sliced| 1 % (measured 0.25 %)")]
        public void PLightWithEz_MatchesTheSlicedTransferMatrix()
        {
            double sigma = 3e-40, wc = 2 * Math.PI * C0 / 1030e-9;
            var stack = O("incident", O("n", 1.0), "substrate", O("n", 1.45), "layers", A(O("n", 2.0, "thicknessM", 130e-9, "name", "H")));
            var (op, sl) = SlicedCase(stack, Mpi("H", sigma, false, true), 45, true, l => Bulk(2.0, sigma, wc), sigma);
            var fs = FilmStack.FromJson(stack, nm => throw new Exception(nm), "p");
            double xi = Math.Sin(Math.PI / 4), s0 = Math.Cos(Math.PI / 4), sx = 0, sz = 0;
            var lf = ThinFilmFields.Solve(fs.Incident, fs.Substrate, fs.Layers, wc, xi, true).Layers[0];
            for (int i = 0; i < 200; i++) { var (bb, cc) = lf.At(130e-9 * (i + 0.5) / 200); sx += Math.Pow((s0 * bb).Magnitude, 2); sz += Math.Pow((s0 * xi / (lf.Nc * lf.Nc) * cc).Magnitude, 2); }
            Console.WriteLine($"    p, 45 deg: operator {op:E5}, sliced TMM {sl:E5}; |diff| / |z| {(op - sl).Magnitude / sl.Magnitude:E2}; |Ez|^2 is {sz / (sx + sz):P1} of |E|^2 in the layer");
            Assert.Greater(sz / (sx + sz), 0.03, "the layer has an Ez component");
            Assert.Less((op - sl).Magnitude / sl.Magnitude, 0.01, "p light with Ez against the sliced transfer matrix");
        }

        [Test(Category = "coatings", Reference = "sliced transfer matrix (as the p-light test) for an absorbing carrier layer, N = 2 + 0.05 i (130 nm on n = 1.45), s at normal incidence and p at 45 deg: the reciprocity read-out with the complex index (E . E_rev, Ez = s0 xi C / N^2) against the transfer matrices with N_i = sqrt(N^2 + 2 n dn), 1 ps pulse", Tolerance = "1 % (measured 0.26 % s, 0.28 % p)")]
        public void ComplexIndexCarrierLayer_MatchesTheSlicedTransferMatrix()
        {
            double sigma = 3e-40, wc = 2 * Math.PI * C0 / 1030e-9;
            var stack = O("incident", O("n", 1.0), "substrate", O("n", 1.45), "layers", A(O("n", 2.0, "k", 0.05, "thicknessM", 130e-9, "name", "H")));
            foreach (var (aoi, p) in new[] { (0.0, false), (45.0, true) })
            {
                var (op, sl) = SlicedCase(stack, Mpi("H", sigma, false, true), aoi, p, l => Bulk(2.0, sigma, wc), sigma);
                Console.WriteLine($"    N = 2 + 0.05i, {(p ? "p" : "s")}, {aoi} deg: operator {op:E5}, sliced TMM {sl:E5}; |diff| / |z| {(op - sl).Magnitude / sl.Magnitude:E2}");
                Assert.Less((op - sl).Magnitude / sl.Magnitude, 0.01, "complex-index layer, " + (p ? "p" : "s"));
            }
        }

        [Test(Category = "coatings", Reference = "sliced transfer matrix (as the p-light test) for two carrier materials (H: n = 2, 120 nm; M: n = 1.7, 150 nm) with different collision times (2 fs and 10 fs: different Drude absorption, Im dn = -Re dn / (omega tau_c)), carriers.collisionTimeS given per material; a 10 ps pulse (the two contributions have opposite signs and partly cancel, so the layers' delay against the instantaneous reference counts double: 2 % at 1 ps, 0.2 % at 10 ps, 0.06 % at 30 ps); a collision-time object with Level 1, or one that misses a carrier layer, is an error", Tolerance = "0.5 % (measured 0.2 %); one collision time for both moves the reference by more than 5 %; errors")]
        public void TwoCarrierMaterials_WithTheirOwnCollisionTimes_MatchTheSlicedTransferMatrix()
        {
            double sigma = 3e-40, wc = 2 * Math.PI * C0 / 1030e-9;
            var stack = O("incident", O("n", 1.0), "substrate", O("n", 1.45), "layers", A(O("n", 2.0, "thicknessM", 120e-9, "name", "H"), O("n", 1.7, "thicknessM", 150e-9, "name", "M")));
            var c = Mpi(new JsonArray(new JsonValue[] { "H", "M" }), sigma, true, true); c.Set("collisionTimeS", O("H", 2e-15, "M", 10e-15));
            var (op, sl) = SlicedCase(stack, c, 0, false, l => Bulk(l == 0 ? 2.0 : 1.7, sigma, wc, l == 0 ? 2e-15 : 10e-15), sigma, 2.15e15, 1e-11);
            // the same with one collision time for both: the reference must tell them apart
            var (_, slSame) = SlicedCase(stack, c, 0, false, l => Bulk(l == 0 ? 2.0 : 1.7, sigma, wc, 2e-15), sigma, 2.15e15, 1e-11);
            Console.WriteLine($"    two materials: operator {op:E5}, sliced TMM {sl:E5} (|diff| / |z| {(op - sl).Magnitude / sl.Magnitude:E2}); one collision time (2 fs) for both would give {slSame:E5}");
            Assert.Less((op - sl).Magnitude / sl.Magnitude, 0.005, "two materials, own collision times");
            Assert.Greater((slSame - sl).Magnitude / sl.Magnitude, 0.05, "the collision times matter here");
            var p = Gauss(1030e-9, 300e-15, 1e16, 512, 3.6e-12);
            var c1 = Mpi(new JsonArray(new JsonValue[] { "H", "M" }), sigma, true); c1.Set("collisionTimeS", O("H", 2e-15, "M", 10e-15)); c1.Set("model", "level1");
            Assert.Throws<Exception>(() => Apply(stack, p, c1), "a collision-time object with Level 1");
            var c2 = Mpi(new JsonArray(new JsonValue[] { "H", "M" }), sigma, true); c2.Set("collisionTimeS", O("H", 2e-15));
            Assert.Throws<Exception>(() => Apply(stack, p, c2), "no collision time for M");
        }

        // ------------------------------------------------------------------ energy bookkeeping

        [Test(Category = "coatings", Reference = "Poynting's theorem at first order: on a 40-layer quarter-wave mirror (transmittance about 1e-6) the energy the carriers take from the field (the work of the induced current, J . E: K photons per carrier plus the drift energy of electrons born at rest) equals the drop of the reflected energy (engine output with and without carriers); on the 20-layer mirror the difference is the first-order change of the transmitted energy (coatingTransmittedChangeJ). The loss budget books the absorbed energy as absorption and the rest of the operator's change as transmitted (free carriers), and closes", Tolerance = "40 layers: reflected drop / absorbed 0.2 %; coatingReflectedLossJ against the engine's reflected drop 1e-3; budget 1e-9 of the input energy")]
        public void ReflectedDrop_EqualsTheAbsorbedEnergy_OnAMirrorThatTransmitsNothing_AndTheBudgetBooksBoth()
        {
            foreach (int pairs in new[] { 40, 20 })
            {
                var st = Item3Stack.A(); st.Stack = CoatingValidationTests.QwStack(pairs);
                double sigma = Item3Experiment.CalibratedSigma(Item3Stack.A(), 3);
                var run = CoatingLevelOneAndAHalfTests.OperatorRun(st, 120, Item3Experiment.Carriers(sigma, 3, true, "level1.5"));
                var lin = CoatingLevelOneAndAHalfTests.OperatorRun(st, 120, null);
                var rec = run.Records[0];
                double drop = lin.Output.TotalEnergyJ() - run.Output.TotalEnergyJ();
                double abs = rec.Values["freeCarrierAbsorbedJ"], rl = rec.Values["coatingReflectedLossJ"], tr = rec.Values["coatingTransmittedChangeJ"];
                double booked = rec.LossJ.Values.Sum(), budget = rec.EnergyInJ - rec.EnergyOutJ;
                rec.LossJ.TryGetValue("absorption", out double bA); rec.LossJ.TryGetValue("transmitted (free carriers)", out double bT);
                Console.WriteLine($"    {pairs} layers: reflected drop {drop:E5} J, coatingReflectedLossJ {rl:E5}, absorbed (J.E) {abs:E5} (drop / absorbed {drop / abs:F5}), transmitted change {tr:E4} ({tr / abs:P2} of the absorbed); booked absorption {bA:E5}, transmitted {bT:E3}; budget {budget:E5} booked {booked:E5}");
                Assert.Close(drop, rl, 1e-3, 0, pairs + " layers: coatingReflectedLossJ is the drop of the reflected energy");
                Assert.Close(abs, bA, 1e-9, 0, pairs + " layers: the budget books the absorbed energy as absorption");
                Assert.Close(budget, booked, 0, 1e-9 * rec.EnergyInJ, pairs + " layers: the budget closes");
                if (pairs == 40) Assert.Close(abs, drop, 2e-3, 0, "40 layers: the reflected drop is the absorbed energy");
            }
        }

        // ------------------------------------------------------------------ the time window

        [Test(Category = "coatings", Reference = "a Gires-Tournois mirror (top R = 0.9, spacer of 30 half-waves; group delay 4.2 ps at its resonance) stores light for picoseconds; a 50 fs pulse on the resonance in a 2 ps window: the stored light reaches the window's end and wraps to its start, so the internal field fills the window's end strips (4.7e-2 of its energy) and the operator warns (coatingWindowEdgeFraction), and the density is 7 % low; in a 32 ps window the share is 4e-7, no warning, and the density agrees with a 64 ps window", Tolerance = "warning present / absent; edge share above 1e-4 (2 ps); density 32 ps against 64 ps 1e-3")]
        public void StoredLightThatWrapsAroundTheWindow_IsDetected()
        {
            const double lam0 = 1030e-9;
            var stack = Commands.Execute(O("command", "coatings.gti", "lambda0M", lam0, "spacerM", 30 * lam0 / (2 * 1.45), "topReflectance", 0.9, "backPairs", 12,
                "H", O("n", 2.1), "L", O("n", 1.45), "incident", O("n", 1.0), "substrate", O("n", 1.45))).GetObject("stack");
            var fs = FilmStack.FromJson(stack, n => throw new Exception(n), "gti");
            double Gd(double w) { double h = 1e-5 * w; var a = ThinFilm.Evaluate(w + h, 0, 1.0, 1.45, fs.Layers).Rs; var b = ThinFilm.Evaluate(w - h, 0, 1.0, 1.45, fs.Layers).Rs; return (a / b).Phase / (2 * h); }
            double best = lam0, bestGd = 0;
            for (int i = -600; i <= 600; i++) { double lam = lam0 * (1 + 0.03 * i / 600.0), g = Gd(2 * Math.PI * C0 / lam); if (g > bestGd) { bestGd = g; best = lam; } }
            var c = Mpi("H", 3e-40);
            var res = new Dictionary<double, (double rho, double edge, int warn)>();
            foreach (double win in new[] { 2e-12, 32e-12, 64e-12 })
            {
                int n = 1; while (n * 2e-15 < win) n *= 2;
                var (_, tc, _) = Apply(stack, Gauss(best, 50e-15, 1e14, n, win), c);
                int w = tc.Warnings.Count(x => x.Contains("wraps to the window's start"));
                res[win] = (tc.Values["peakCarrierDensityM3"], tc.Values["coatingWindowEdgeFraction"], w);
                Console.WriteLine($"    resonance {best * 1e9:F2} nm (GD {bestGd * 1e15:F0} fs); window {win * 1e12} ps ({n} points): density {res[win].rho:E5}, edge share {res[win].edge:E2}, wrap warnings {w}");
            }
            Assert.Greater(bestGd, 1e-12, "the stack stores light for picoseconds");
            Assert.Equal(1, res[2e-12].warn, "2 ps: the wrap-around is detected");
            Assert.Greater(res[2e-12].edge, 1e-4, "2 ps: the edge share");
            Assert.Equal(0, res[32e-12].warn, "32 ps: no warning");
            Assert.Close(res[64e-12].rho, res[32e-12].rho, 1e-3, 0, "32 ps is converged");
            Console.WriteLine($"    2 ps against 64 ps: density {res[2e-12].rho / res[64e-12].rho:F4}");
        }

        // ------------------------------------------------------------------ the validity numbers

        [Test(Category = "coatings", Reference = "definition of the Gaussian-equivalent bandwidth (rms width): a 120 fs Gaussian on a 16384-point grid with a white noise floor at 3e-5 of the spectral peak and a pedestal 50 times wider at 1e-5: the full-grid rms is several times the pulse's and makes the Level 1 carriers warn on the bandwidth (x > 0.033); the robust width (threshold, floor subtracted, window around the main band) gives the Gaussian's 4 ln 2 / tau, and no warning", Tolerance = "robust x against 4 ln 2 / (tau omega_c): 1 %; the full-grid x above 0.033; no Level 1 warning")]
        public void BandwidthOfANoisySpectrum_IsTheRobustWidth_NoFalseWarning()
        {
            var st = Item3Stack.A(); double tau = 120e-15, wc = 2 * Math.PI * C0 / st.LambdaM;
            var p = Gauss(st.LambdaM, tau, st.CarrierIntensityWM2, 16384, 40e-12);
            var s = (Complex[])p.Ax.Clone(); double pk = s.Max(z => z.Magnitude * z.Magnitude);
            var rnd = new Random(7); var g = p.Grid;
            double sig = 4 * Math.Log(2) / tau / (2 * Math.Sqrt(2 * Math.Log(2)));
            for (int k = 0; k < s.Length; k++)
            {
                double ph = 2 * Math.PI * rnd.NextDouble(), amp = Math.Sqrt(3e-5 * pk * -Math.Log(1 - rnd.NextDouble()));
                double om = g.OmegaAbsolute[k] - g.ReportOmega;
                s[k] += Complex.FromPolarCoordinates(amp, ph) + Math.Sqrt(1e-5 * pk) * Math.Exp(-om * om / (4 * 2500 * sig * sig));
            }
            var noisy = new PulseField(g, s, new Complex[s.Length]);
            var si = noisy.SpectralIntensity(); var w = g.OmegaAbsolute;
            double s0 = si.Sum(), m = si.Select((v, i) => v * w[i]).Sum() / s0, full = 2 * Math.Sqrt(2 * Math.Log(2)) * Math.Sqrt(si.Select((v, i) => v * (w[i] - m) * (w[i] - m)).Sum() / s0);
            double robust = CoatingTimeScale.EquivalentBandwidth(w, si), expect = 4 * Math.Log(2) / tau;
            var (_, tc, _) = Apply(st.Frozen(), noisy, Item3Experiment.Carriers(Item3Experiment.CalibratedSigma(st, 3), 3, true, "level1"));
            Console.WriteLine($"    x = bandwidth / omega_c: Gaussian {expect / wc:F5}, robust {robust / wc:F5}, operator {tc.Values["coatingBandwidthRatio"]:F5}, full-grid rms {full / wc:F5}; stack warnings {tc.Warnings.Count(x => x.Contains("Expected to deviate"))}");
            Assert.Close(expect, robust, 0.01, 0, "robust bandwidth of the noisy Gaussian");
            Assert.Greater(full / wc, CoatingTimeScale.LevelOneBandwidthLimit, "the full-grid rms would warn");
            Assert.Equal(0, tc.Warnings.Count(x => x.Contains("Expected to deviate")), "no false warning");
        }

        // ------------------------------------------------------------------ numerics guards

        [Test(Category = "coatings", Reference = "the guards of Level 1.5: the rate equation is sub-stepped when (avalanche + recombination + depletion) x step exceeds 0.004, and a warning names the depths where the 256-step cap is reached (a recombination time of 1e-17 s); depth fields above the memory limit stop the run with an error that says how large they are, above the cache limit they are solved again with a note; the solved band is the pulse's band (1e-10 of the peak) widened by its width, in steps of N / 64, and the density and blue shift on it equal those on the whole grid", Tolerance = "warning / error / note present; band edges; density and centroid shift band against whole grid 1e-4")]
        public void Guards_SubstepCap_Memory_AndTheSolvedBand()
        {
            var st = Item3Stack.A(); var fr = st.Frozen(); double sigma = Item3Experiment.CalibratedSigma(st, 3);
            var pr = NonlinearProblem.FromJson(st.Request(120, st.CarrierIntensityWM2, null, null, 96, 0, fr), true);
            var p = Gauss(st.LambdaM, 120e-15, st.CarrierIntensityWM2, pr.Grid.N, pr.Grid.N * pr.Grid.Dt);
            var c = Item3Experiment.Carriers(sigma, 3, true, "level1.5"); c.Set("recombinationS", 1e-17);
            var (_, tcCap, _) = Apply(fr, p, c);
            Assert.True(tcCap.Warnings.Any(x => x.Contains("sub-steps per grid step")), "the sub-step cap warns");
            var c0 = Item3Experiment.Carriers(sigma, 3, true, "level1.5");
            Assert.Throws<Exception>(() => Apply(fr, p, c0, configure: op => op.DepthFieldLimitBytes = 1000), "above the memory limit: an error");
            var (_, tcNote, _) = Apply(fr, p, c0, configure: op => op.DepthCacheBytes = 1000);
            Assert.True(tcNote.Notes.Any(x => x.Contains("exceed the cache limit")), "above the cache limit: a note");
            // the band
            var si = p.SpectralIntensity(); var (b0, b1) = CoatingOperator.Band(si);
            double pk = si.Max(); int i0 = Array.FindIndex(si, v => v >= 1e-10 * pk), i1 = Array.FindLastIndex(si, v => v >= 1e-10 * pk);
            Console.WriteLine($"    grid {si.Length} bins; pulse band {i0}..{i1}; solved band {b0}..{b1}");
            Assert.True(b0 <= i0 - (i1 - i0) && b1 >= i1 + (i1 - i0) || b0 == 0 || b1 == si.Length - 1, "the solved band holds the pulse's band widened by its width");
            Assert.Less(b1 - b0 + 1, si.Length, "and is narrower than the grid");
            // band against the whole grid, through the core (same depths: the panels sized for the whole grid's top in both)
            var fs = FilmStack.FromJson(fr, n => throw new Exception(n), "A");
            var cl = fs.LayerNames.Select(x => x == "H").ToArray(); double wc = p.Grid.ReportOmega;
            var whole = CoatingDepthFields.Solve(fs.Incident, fs.Substrate, fs.Layers, 0, false, wc, p.Grid.OmegaAbsolute, cl, 2);
            var band = CoatingDepthFields.Solve(fs.Incident, fs.Substrate, fs.Layers, 0, false, wc, p.Grid.OmegaAbsolute, cl, 2, b0, b1);
            Func<int, PlasmaResponse> pl = l => Bulk(fs.Layers[l].Material.IndexAt(wc), sigma, wc);
            var rw = CoatingCarrierResponse.Run(whole, p.Ax, p.Grid.OmegaAbsolute, p.Grid.Time, Area, pl, true, 3);
            var rb = CoatingCarrierResponse.Run(band, p.Ax, p.Grid.OmegaAbsolute, p.Grid.Time, Area, pl, true, 3);
            double Cen(Complex[] tt) { var sp = SpectralTransform.TimeToFreq(tt); double a = 0, b = 0; for (int k = 0; k < sp.Length; k++) { double v = sp[k].Magnitude * sp[k].Magnitude; a += v * p.Grid.OmegaAbsolute[k]; b += v; } return a / b; }
            double c0w = Cen(p.TemporalAx());
            Console.WriteLine($"    depths: whole grid {whole.Samples} on {whole.BandCount} bins ({whole.Bytes / 1e6:F1} MB), band {band.Samples} on {band.BandCount} bins ({band.Bytes / 1e6:F1} MB); density {rb.PeakMeanDensityM3 / rw.PeakMeanDensityM3:F6}, shift {(Cen(rb.Temporal) - c0w) / (Cen(rw.Temporal) - c0w):F6}");
            Assert.Close(rw.PeakMeanDensityM3, rb.PeakMeanDensityM3, 1e-4, 0, "density on the band");
            Assert.Close(Cen(rw.Temporal) - c0w, Cen(rb.Temporal) - c0w, 1e-4, 0, "blue shift on the band");
        }

        [Test(Category = "coatings", Reference = "bookkeeping of the bins where the stack does not reflect: with |r|^2 set to 1e-4 (below the 1e-3 threshold) on 16 bins inside the pulse's band (6 % of the first-order change), those bins are counted, their first-order change is dropped (the output there is the input) and the rest of the spectrum is unchanged", Tolerance = "count exact; dropped bins: change 0; other bins: 1e-12 of the baseline change")]
        public void WeakReflectionBins_AreCountedAndDropped()
        {
            var st = Item3Stack.A(); var fr = st.Frozen(); double sigma = Item3Experiment.CalibratedSigma(st, 3) * 100;
            var p = Gauss(st.LambdaM, 50e-15, st.CarrierIntensityWM2, 1024, 1e-12);
            var fs = FilmStack.FromJson(fr, n => throw new Exception(n), "A");
            var cl = fs.LayerNames.Select(x => x == "H").ToArray(); double wc = p.Grid.ReportOmega;
            var f = CoatingDepthFields.Solve(fs.Incident, fs.Substrate, fs.Layers, 0, false, wc, p.Grid.OmegaAbsolute, cl, 2, 256, 767);
            Func<int, PlasmaResponse> pl = l => Bulk(fs.Layers[l].Material.IndexAt(wc), sigma, wc);
            var r0 = CoatingCarrierResponse.Run(f, p.Ax, p.Grid.OmegaAbsolute, p.Grid.Time, Area, pl, true, 3, higherOrder: false);
            int weak = 0;
            for (int k = 516; k < 532; k++) { f.R[k] = f.R[k] / f.R[k].Magnitude * 1e-2; weak++; }
            var r1 = CoatingCarrierResponse.Run(f, p.Ax, p.Grid.OmegaAbsolute, p.Grid.Time, Area, pl, true, 3, higherOrder: false);
            var s0 = SpectralTransform.TimeToFreq(r0.Temporal); var s1 = SpectralTransform.TimeToFreq(r1.Temporal);
            double maxCh = Enumerable.Range(0, 1024).Max(k => (s0[k] - p.Ax[k]).Magnitude), dropped = 0, other = 0;
            for (int k = 0; k < 1024; k++) { if (k >= 516 && k < 532) dropped = Math.Max(dropped, (s1[k] - p.Ax[k]).Magnitude); else other = Math.Max(other, (s1[k] - s0[k]).Magnitude); }
            Console.WriteLine($"    weak bins {r1.WeakBins} (set {weak}; baseline {r0.WeakBins}), dropped share {r1.WeakFraction:E3}; change in the dropped bins {dropped / maxCh:E2}, elsewhere {other / maxCh:E2} of the largest change");
            Assert.Equal(weak + r0.WeakBins, r1.WeakBins, "count");
            Assert.Less(dropped / maxCh, 1e-12, "dropped bins: no change");
            Assert.Less(other / maxCh, 1e-12, "other bins: unchanged");
        }

        // ------------------------------------------------------------------ the higher orders against the FDTD

        [Test(Category = "coatings", Reference = "the 1-D FDTD (Maxwell with the Drude and K-photon currents: all orders, the field depleted by the carriers it makes) on the quarter-wave mirror at 120 fs, K = 3, sigma_K raised until the carrier change is 0.05 and 0.1 of the field; Level 1.5 with and without the higher orders (Level 1's local exponential of the carrier standing wave): density, blue shift, reflected-energy loss, and the absorbed energy (J . E) against the FDTD's", Tolerance = "a finding, not a tuned model: the FDTD density grows faster than sigma_K (2.11 times for twice sigma_K) and Level 1.5 generates from the linear field, so it is low by about the change. Measured at 0.05 / 0.1: density 0.949 / 0.896, blue shift 0.926 / 0.853, loss 0.933 / 0.867 (first order only: 0.875 / 0.757), absorbed 0.950 / 0.897. Gates: density 7 % / 13 %, shift and loss 10 % / 20 % and 18 %; the higher orders must bring the loss closer")]
        public void HigherOrders_AtACarrierChangeOf5And10Percent_AgainstTheFdtd()
        {
            var st = Item3Stack.A(); var fr = st.Frozen(); double sigma = Item3Experiment.CalibratedSigma(st, 3), tau = 120;
            var pr0 = NonlinearProblem.FromJson(st.Request(tau, st.CarrierIntensityWM2, null, null, 96, 0, fr), true);
            var p = Gauss(st.LambdaM, tau * 1e-15, st.CarrierIntensityWM2, pr0.Grid.N, pr0.Grid.N * pr0.Grid.Dt);
            var fs = FilmStack.FromJson(fr, n => throw new Exception(n), "A");
            var r = p.Grid.OmegaAbsolute.Select(w => w > 0 ? ThinFilm.Evaluate(w, 0, ThinFilm.ComplexIndex(fs.Incident, w), ThinFilm.ComplexIndex(fs.Substrate, w), fs.Layers).Rs : Complex.Zero).ToArray();
            (double rho, double shift, double loss, double absFrac, double change) OpRun(double f, bool ho)
            {
                var (o, tc, _) = Apply(fr, p, Item3Experiment.Carriers(sigma * f, 3, true, "level1.5"), configure: op => op.HigherOrder = ho);
                var so = o.Ax.Select((z, k) => z * r[k]).ToArray(); var sl = p.Ax.Select((z, k) => z * r[k]).ToArray();
                double E(Complex[] x) => x.Sum(z => z.Magnitude * z.Magnitude);
                double Cen(Complex[] x) { double a = 0, b = 0; for (int k = 0; k < x.Length; k++) { double v = x[k].Magnitude * x[k].Magnitude; a += v * p.Grid.OmegaAbsolute[k]; b += v; } return a / b; }
                return (tc.Values["peakCarrierDensityM3"], Cen(so) - Cen(sl), 1 - E(so) / E(sl), tc.Values["freeCarrierAbsorbedJ"] / p.TotalEnergyJ(), tc.Values["coatingCarrierChange"]);
            }
            double c1 = OpRun(1, true).change;
            foreach (double target in new[] { 0.05, 0.1 })
            {
                double f = target / c1;
                var pr = NonlinearProblem.FromJson(st.Request(tau, st.CarrierIntensityWM2, null, Item3Experiment.Carriers(sigma * f, 3), 96, 0, fr), true);
                var l3 = Fdtd1D.Run(pr, false, true);
                double d3 = l3.Values["meanCarrierDensityM3"], s3 = l3.Values["centroidShiftRadPerS"], a3 = 1 - l3.Values["reflectedFraction"] / l3.Values["linearReflectedFraction"], j3 = l3.AbsorbedFraction;
                var ho = OpRun(f, true); var fo = OpRun(f, false);
                Console.WriteLine($"    change {ho.change:F3} (sigma x {f:F0}): FDTD density {d3:E3}, shift {s3:E3}, loss {a3:E3}, absorbed {j3:E3}");
                Console.WriteLine($"      Level 1.5 / FDTD with higher orders: density {ho.rho / d3:F4}, shift {ho.shift / s3:F4}, loss {ho.loss / a3:F4}, absorbed {ho.absFrac / j3:F4}; first order only: shift {fo.shift / s3:F4}, loss {fo.loss / a3:F4}");
                bool small = target < 0.07;
                Assert.Close(1, ho.rho / d3, small ? 0.07 : 0.13, 0, "density at change " + target);
                Assert.Close(1, ho.shift / s3, small ? 0.10 : 0.20, 0, "blue shift at change " + target);
                Assert.Close(1, ho.loss / a3, small ? 0.10 : 0.18, 0, "reflected loss at change " + target);
                Assert.Less(Math.Abs(ho.loss / a3 - 1), Math.Abs(fo.loss / a3 - 1), "the higher orders bring the loss closer to the FDTD");
            }
        }
    }
}
