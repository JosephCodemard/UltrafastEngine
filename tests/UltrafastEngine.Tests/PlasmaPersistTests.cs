// PlasmaPersistTests.cs -- the plasma left between passes (ionization.persist, Physics/PlasmaPersist.cs, docs/reference/ionization.md#
// plasma-between-passes-decay-and-diffusion): a Gaussian column under the heat kernel on the radial and cartesian grids and in 1-D, the decay
// laws over the dark gap (recombination, attachment, ion-ion recombination, electron cooling), the splitting of decay and diffusion against a
// method-of-lines integration, two passes of a system, the reset without persist and the errors.
using System;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class PlasmaPersistTests
    {
        private const double KB = 1.380649e-23;
        private const int Rho = 0, Neg = 1, U3 = 3, W2 = 4, Depl = 5;
        private static readonly double[] T = { 0.0, 1e-12 };

        private static PlasmaResponse Plasma(JsonObject keys, double dark)
        {
            var o = O("persist", O("darkTimeS", dark));
            if (keys != null) foreach (var kv in keys) o.Set(kv.Key, kv.Value);
            var p = new PlasmaResponse { Persistence = PlasmaPersistence.Parse(o) };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "Ar", Rate = new MpiRate(0, 1, 15.76), DensityM3 = 2.5e25 });
            return p;
        }

        /// <summary>One pass over the dark gap of the plasma <paramref name="p"/> from the state <paramref name="at"/> gives each point: the state
        /// the next pass starts from.</summary>
        private static double[][] Gap(PlasmaResponse p, ITransverseBasis basis, Func<int, double[]> at)
        {
            var store = new PopulationStore();
            p.Persistence.Attach(store, "x", 1e-3, p);
            int points = basis?.M ?? 1;
            for (int m = 0; m < points; m++)
                store.Set("plasma-element:x", basis == null ? (0.0, 0.0) : (basis.X[m], basis.Y[m]), new[] { 0.0 }, new[] { at(m) }, new[] { 0.0 });
            p.Persistence.BeginPass(p, basis, T, 0, W(800e-9));
            return Enumerable.Range(0, points).Select(m => p.Persistence.Initial(new ResponseContext { X = basis?.X[m] ?? 0, Y = basis?.Y[m] ?? 0, ElementLength = 1e-3 })).ToArray();
        }

        private static double[] State(double rho, double neg = 0, double u = 0, double w2 = 0, double depleted = double.NaN) =>
            new[] { rho, neg, 0, u, w2, double.IsNaN(depleted) ? rho + neg : depleted };

        [Test(Reference = "heat equation: a Gaussian column rho0 exp(-r^2/w^2) becomes rho0 w^2/(w^2 + 4 D t) exp(-r^2/(w^2 + 4 D t)); radial (Hankel) and cartesian (FFT) grids", Tolerance = "1e-6 of rho0")]
        public void PureDiffusion_GaussianSpreads()
        {
            double rho0 = 1e22, w = 1e-4, d = 1e-2, dt = 1e-6, wide = w * w + 4 * d * dt;
            foreach (var basis in new ITransverseBasis[] { new RadialBasis(128, 2e-3), new CartesianBasis(64, 64, 1.2e-3, 1.2e-3) })
            {
                var p = Plasma(O("diffusionM2PerS", d), dt);
                var got = Gap(p, basis, m => State(rho0 * Math.Exp(-Math.Pow(basis.Radius[m] / w, 2))));
                for (int m = 0; m < basis.M; m++)
                {
                    double want = rho0 * w * w / wide * Math.Exp(-basis.Radius[m] * basis.Radius[m] / wide);
                    Assert.Close(want, got[m][Rho], 0, 1e-6 * rho0, basis.Kind + " electrons at " + basis.Radius[m]);
                    Assert.Close(want, got[m][Depl], 0, 1e-6 * rho0, basis.Kind + " depletion (the ions move too)");
                }
            }
        }

        [Test(Reference = "Gaussian column in 1-D: the on-axis density falls by w^2/(w^2 + 4 D t) and w^2 grows by 4 D t", Tolerance = "1e-14")]
        public void PureDiffusion_OneDimensionalColumn()
        {
            double rho0 = 1e22, w = 1e-4, d = 1e-2, dt = 1e-6, wide = w * w + 4 * d * dt;
            var got = Gap(Plasma(O("diffusionM2PerS", d, "diffusionColumnRadiusM", w), dt), null, m => State(rho0, w2: w * w))[0];
            Assert.Close(rho0 * w * w / wide, got[Rho], 1e-14, 0, "electrons");
            Assert.Close(wide, got[W2], 1e-14, 0, "column radius squared");
        }

        [Test(Reference = "two Gaussian columns (carried rho_c with w_c^2, born rho_b with w_0^2) as the one Gaussian of the same on-axis density and number per length: w^2 = (rho_c w_c^2 + rho_b w_0^2) / (rho_c + rho_b); the next gap then lowers the on-axis density by w^2 / (w^2 + 4 D t)", Tolerance = "1e-13")]
        public void SecondPassColumn_CombinesCarriedAndNewElectronsByNumberPerLength()
        {
            double rho0 = 1e22, w = 1e-4, d = 1e-2, dt = 1e-6, born = 3e22;
            var p = Plasma(O("diffusionM2PerS", d, "diffusionColumnRadiusM", w), dt);
            var store = new PopulationStore();
            p.Persistence.Attach(store, "x", 1e-3, p);
            store.Set("plasma-element:x", (0.0, 0.0), new[] { 0.0 }, new[] { State(rho0, w2: w * w) }, new[] { 0.0 });
            p.Persistence.BeginPass(p, null, T, 0, W(800e-9));
            var ctx = new ResponseContext { T = T, TArrival = 0, ElementLength = 1e-3, Z = 0 };
            var initial = p.Persistence.Initial(ctx);
            double wc2 = w * w + 4 * d * dt, rc = rho0 * w * w / wc2;
            Assert.Close(wc2, initial[W2], 1e-14, 0, "the carried column has widened");
            var end = (double[])initial.Clone(); end[Rho] = rc + born; end[Depl] = end[Rho];
            p.Persistence.Record(ctx, initial, end);
            double want = (rc * wc2 + born * w * w) / (rc + born);
            Assert.Close(want, end[W2], 1e-13, 0, "combined column radius squared");
            Assert.Less(end[W2], wc2, "narrower than the carried column");
            p.Persistence.Freeze(new[] { 0.0 });
            p.Persistence.BeginPass(p, null, T, 0, W(800e-9));
            var next = p.Persistence.Initial(ctx);
            Assert.Close((rc + born) * want / (want + 4 * d * dt), next[Rho], 1e-13, 0, "on-axis density after the next gap");
            Assert.Close(rc * wc2 + born * w * w, next[Rho] * next[W2], 1e-13, 0, "electrons per length conserved");
        }

        [Test(Reference = "dark decay: recombination rho0/(1 + beta rho0 t) (positive ions = electrons), the depletion follows the surviving ions; attachment rho0 e^-eta t with rho + rho_neg constant; ion-ion rho_neg0/(1 + beta rho_neg0 t); electron temperature T_L + (T0 - T_L) e^-t/tau", Tolerance = "1e-8")]
        public void PureDecay_OverTheGap()
        {
            double rho0 = 1e23, beta = 2.2e-13, dt = 1e-6;
            var p = Plasma(null, dt); p.RecombinationBetaM3PerS = beta;
            var a = Gap(p, null, m => State(rho0))[0];
            Assert.Close(rho0 / (1 + beta * rho0 * dt), a[Rho], 1e-8, 0, "Bernoulli");
            Assert.Close(a[Rho], a[Depl], 1e-12, 0, "the recombined ions are neutrals again");

            double eta = 2.5e7, t = 1e-7;
            p = Plasma(null, t); p.AttachmentRatePerS = eta;
            var b = Gap(p, null, m => State(rho0))[0];
            Assert.Close(rho0 * Math.Exp(-eta * t), b[Rho], 1e-8, 0, "attachment");
            Assert.Close(rho0, b[Rho] + b[Neg], 1e-12, 0, "charge");
            Assert.Close(rho0, b[Depl], 1e-12, 0, "attachment leaves the positive ions");

            p = Plasma(null, dt); p.IonIonRecombinationM3PerS = beta;
            var c = Gap(p, null, m => State(0, neg: rho0))[0];
            Assert.Close(rho0 / (1 + beta * rho0 * dt), c[Neg], 1e-8, 0, "ion-ion");

            double tau = 1e-12, tl = 300, t0 = 20000, short_ = 3e-12;
            p = Plasma(null, short_); p.ElectronTemperature = new ElectronTemperatureModel(tau, tl, tl); p.RecombinationTimeS = 5e-12;
            var e = Gap(p, null, m => State(rho0, u: 1.5 * KB * rho0 * t0))[0];
            Assert.Close(rho0 * Math.Exp(-short_ / 5e-12), e[Rho], 1e-8, 0, "linear recombination");
            Assert.Close(tl + (t0 - tl) * Math.Exp(-short_ / tau), e[U3] / (1.5 * KB * e[Rho]), 1e-8, 0, "electron temperature");
        }

        [Test(Reference = "identity: decay and diffusion together (split, the steps doubled until converged) equal a method-of-lines RK4 integration of d rho/dt = D d2rho/dx2 - beta rho^2 with a spectral second derivative", Tolerance = "3e-6 of rho0 (splitting tolerance 1e-6)")]
        public void DecayWithDiffusion_MatchesMethodOfLines()
        {
            double rho0 = 1e23, beta = 2.2e-13, d = 1e-2, dt = 1e-6, w = 1e-4;
            var basis = new CartesianBasis(64, 1, 1e-3, 1e-3);
            var p = Plasma(O("diffusionM2PerS", d), dt); p.RecombinationBetaM3PerS = beta;
            Func<int, double> start = m => rho0 * Math.Exp(-Math.Pow(basis.X[m] / w, 2));
            var got = Gap(p, basis, m => State(start(m)));
            double[] Rate(double[] y)
            {
                var k = y.Select(v => new System.Numerics.Complex(v, 0)).ToArray();
                basis.ToK(k, 1);
                for (int m = 0; m < basis.M; m++) k[m] *= -d * basis.K2[m];
                basis.ToSpace(k, 1);
                return y.Select((v, m) => k[m].Real - beta * v * v).ToArray();
            }
            var r = Enumerable.Range(0, basis.M).Select(start).ToArray();
            int steps = 20000; double h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                var k1 = Rate(r); var k2 = Rate(r.Select((v, m) => v + 0.5 * h * k1[m]).ToArray());
                var k3 = Rate(r.Select((v, m) => v + 0.5 * h * k2[m]).ToArray()); var k4 = Rate(r.Select((v, m) => v + h * k3[m]).ToArray());
                r = r.Select((v, m) => v + h / 6 * (k1[m] + 2 * k2[m] + 2 * k3[m] + k4[m])).ToArray();
            }
            for (int m = 0; m < basis.M; m++) Assert.Close(r[m], got[m][Rho], 0, 3e-6 * rho0, "x = " + basis.X[m]);
        }

        // ---- whole systems -------------------------------------------------------------------------------------------------------------

        private const double L = 1e-4, Window = 1e-12, BetaEp = 2.2e-13;
        private const int N = 512;

        private static JsonObject Plate(string id) => O("id", id, "type", "bulk", "material", "gas", "lengthM", L, "beam", O("kind", "constant", "areaM2", 1e-8));

        private static RunResult Passes(JsonValue persist, JsonObject more = null, params JsonObject[] elements) => Passes(3e-4, persist, more, elements);

        private static RunResult Passes(double energy, JsonValue persist, JsonObject more, params JsonObject[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("gas", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            o.Set("elements", A(elements.Cast<JsonValue>().ToArray()));
            var ion = O("model", "adk", "skipNegligible", false, "avalanche", false, "recombinationBetaM3PerS", BetaEp);
            if (persist != null) ion.Set("persist", persist);
            if (more != null) foreach (var kv in more) ion.Set(kv.Key, kv.Value);
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false, "ionization", ion), "compute", O("backend", "cpu"), "grid", O("auto", false, "n", N, "windowS", Window));
            run.Set("pulse", Gauss(800e-9, 30e-15, energy));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        private static JsonValue Label(double? dark)
        {
            var o = O("scope", "label", "label", "g");
            if (dark.HasValue) o.Set("darkTimeS", dark.Value);
            return o;
        }

        [Test(Reference = "two plates sharing one plasma: the second starts from the first's final density recombined over the gap, rho/(1 + beta rho t); with no darkTimeS the gap is the lab time between the windows", Tolerance = "1e-5 (recombination inside the window changes the carried density by less than that)")]
        public void SecondPass_StartsFromWhatTheFirstLeft()
        {
            // a weak enough pulse that recombination inside the 1 ps window is negligible (beta rho t ~ 1e-4) and a long gap, where it is not
            double dark = 1e-5, energy = 1e-4;
            var r = Passes(energy, Label(dark), null, Plate("a"), Plate("b"));
            double a = r.Records[0].Values["peakElectronDensityM3"], start = r.Records[1].Values["initialElectronDensityM3"];
            Assert.Greater(BetaEp * a * dark, 0.3, "recombination matters over the gap");
            Assert.Less(BetaEp * a * Window, 1e-3, "and not inside the window");
            Assert.Close(0, r.Records[0].Values["initialElectronDensityM3"], 0, 0, "the first pass starts empty");
            Assert.Close(a / (1 + BetaEp * a * dark), start, 1e-5, 0, "start of the second pass");
            Assert.Greater(r.Records[1].Values["peakElectronDensityM3"], start, "and ionises more");

            // 3 km of vacuum between the plates: the gap is the travel time less the window
            var line = O("id", "line", "type", "delay", "delayS", dark);
            var lab = Passes(energy, Label(null), null, Plate("a"), line, Plate("b"));
            double gap = lab.Records[2].ArrivalS - lab.Records[0].ArrivalS - (N - 1) * lab.Compiled.Grid.DTime;
            double first = lab.Records[0].Values["peakElectronDensityM3"];
            Assert.Close(first / (1 + BetaEp * first * gap), lab.Records[2].Values["initialElectronDensityM3"], 1e-5, 0, "lab-time gap");
        }

        [Test(Reference = "regression: without persist every pass starts from the prepared density and persist false is the same run bit for bit", Tolerance = "bit identical")]
        public void Default_ResetsEveryPass()
        {
            var a = Passes(null, null, Plate("a"), Plate("b")); var b = Passes(false, null, Plate("a"), Plate("b"));
            for (int i = 0; i < a.Output.Grid.N; i++) Assert.True(a.Output.Ax[i] == b.Output.Ax[i], "field at " + i);
            Assert.False(a.Records[1].Values.ContainsKey("initialElectronDensityM3"), "no carried value");
            var kept = Passes(Label(1e-9), null, Plate("a"), Plate("b"));
            Assert.True(kept.Records[0].Values["peakElectronDensityM3"] == a.Records[0].Values["peakElectronDensityM3"], "the first pass is unchanged");
            Assert.Greater(kept.Records[1].Values["peakElectronDensityM3"], a.Records[1].Values["peakElectronDensityM3"], "the second keeps the plasma");
        }

        [Test(Reference = "the carry-over on a radial grid and on a 1-D column: diffusion lowers the density the next pass finds", Tolerance = "ordering")]
        public void Diffusion_LowersTheCarriedDensity_RadialAndColumn()
        {
            JsonObject Spatial(string id) => O("id", id, "type", "bulk", "material", "gas", "lengthM", L, "beam", O("kind", "gaussian", "w0M", 5e-5), "transverse", O("model", "radial", "points", 32, "radiusM", 1e-3));
            var still = Passes(Label(1e-8), null, Spatial("a"), Spatial("b"));
            var moved = Passes(Label(1e-8), O("diffusionM2PerS", 1e-1), Spatial("a"), Spatial("b"));
            Assert.Greater(still.Records[1].Values["initialElectronDensityM3"], 0, "carried on the radial grid");
            Assert.Less(moved.Records[1].Values["initialElectronDensityM3"], 0.9 * still.Records[1].Values["initialElectronDensityM3"], "diffusion, radial");
            var flat = Passes(Label(1e-8), null, Plate("a"), Plate("b"));
            var column = Passes(Label(1e-8), O("diffusionM2PerS", 1e-1, "diffusionColumnRadiusM", 5e-5), Plate("a"), Plate("b"));
            Assert.Less(column.Records[1].Values["initialElectronDensityM3"], 0.9 * flat.Records[1].Values["initialElectronDensityM3"], "diffusion, 1-D");
        }

        [Test]
        public void Errors_AndTheDevice()
        {
            void Refused(Action run, string word)
            {
                try { run(); }
                catch (Exception ex) { Assert.True(ex.Message.Contains(word), "message names " + word + ": " + ex.Message); return; }
                Assert.True(false, "refused: " + word);
            }
            Refused(() => Passes(Label(1e-9), O("diffusionM2PerS", 1e-2), Plate("a")), "diffusionColumnRadiusM");
            Refused(() => Passes(null, O("diffusionM2PerS", 1e-2), Plate("a")), "needs ionization.persist");
            Refused(() => Passes(Label(1e-9), O("diffusionColumnRadiusM", 1e-4), Plate("a")), "diffusionM2PerS only");
            Refused(() => Passes(Label(-1.0), null, Plate("a")), "darkTimeS");
            Refused(() => Passes(O("scope", "label"), null, Plate("a")), "needs a label");
            Refused(() => Passes(Label(null), null, Plate("a"), Plate("b")), "overlap in lab time");
            var crystal = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-4, "cut", O("thetaDeg", 29.2, "phiDeg", 0), "interaction", O("process", "shg", "type", "I"),
                "overlap", O("model", "planeWave", "radiusM", 1e-4), "ionization", O("persist", true), "output", "sh");
            Refused(() => Go(Sys(crystal), Spec(Gauss(800e-9, 50e-15, 1e-9))), "bulk elements");
            Assert.True(Plasma(null, 1e-9).DeviceReason.Contains("persist"), "device");
            Assert.True(Plasma(null, 1e-9).SpatialDeviceReason == null, "the spatial device kernels have persistence");
        }
    }
}
