// Tests of the rate-equation core (Physics/RateSystem.cs) and the scalar expression evaluator (Models/ScalarProgram.cs):
// the Euler path of the plasma density history is the loop it replaced, bit for bit; RK4 against closed forms (linear and
// two-body recombination, exponential decay, the discrete RK4 amplification factor with sub-steps); the key ionization.integrator;
// scalar program = vectorised evaluator, log1p / expm1.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class RateSystemTests
    {
        private const double C = 2.99792458e8;
        private static double W(double lam) => 2 * Math.PI * C / lam;

        // ------------------------------------------------------------------------------------- Euler path = the loop it replaced

        /// <summary>The forward-Euler loop of PlasmaResponse.History as it was before the rate system (kept here as the regression reference).</summary>
        private static double ReferenceHistory(PlasmaResponse p, ResponseContext ctx, double[] rho, double[] lossWPerM3, double[] driftDeficit, double[] lossQuasiStaticWPerM3)
        {
            int n = ctx.N; double w0 = ctx.Omega0, c = Numerics.PhysicalConstants.SpeedOfLightMPerS;
            double n0 = double.IsNaN(ctx.N0) ? p.N0 : ctx.N0;
            double sigma = p.AvalancheCrossSection(w0, n0);
            int K = p.Channels.Count;
            var ionised = new double[K];
            double r = p.InitialDensityM3, dt = n > 1 ? ctx.T[1] - ctx.T[0] : 0, peak = r;
            double uMean = p.MeanEnergyJ;
            for (int i = 0; i < n; i++)
            {
                double I = ctx.Intensity[i];
                double gen = 0, loss = 0;
                for (int k = 0; k < K; k++)
                {
                    var ch = p.Channels[k];
                    bool quasiStatic = ctx.CarrierResolved && ctx.InstantIntensity != null && !double.IsNaN(ch.Rate.StaticRate(1));
                    double Wr = quasiStatic ? ch.Rate.StaticRate(Math.Sqrt(Math.Max(0, ctx.InstantIntensity[i]) / (n0 * c * PlasmaResponse.RateConstants.Eps0FPerM))) : ch.Rate.Rate(I);
                    double avail = Math.Max(0, ch.DensityM3 - ionised[k]);
                    double g = Wr * avail;
                    gen += g;
                    if (quasiStatic && lossQuasiStaticWPerM3 != null) lossQuasiStaticWPerM3[i] += g * ch.Rate.EnergyJ; else loss += g * ch.Rate.EnergyJ;
                    if (driftDeficit != null && !quasiStatic && g > 0 && p.DriftTable(k) is double[] tab) driftDeficit[i] += g * (1 - BirthPhase.FromTable(tab, I));
                    ionised[k] = Math.Min(ch.DensityM3, ionised[k] + g * dt);
                }
                double aval = p.Avalanche ? sigma * I / uMean * r : 0;
                rho[i] = r; lossWPerM3[i] = loss;
                double drho = gen + aval - (double.IsInfinity(p.RecombinationTimeS) ? 0 : r / p.RecombinationTimeS) - p.RecombinationBetaM3PerS * r * r;
                r = Math.Max(0, r + drho * dt);
                if (r > peak) peak = r;
            }
            return peak;
        }

        private static ResponseContext Pulse(double i0, double fwhm, double lam, int n, double span, bool carrier)
        {
            var t = new double[n]; var I = new double[n]; var inst = new double[n];
            double w0 = W(lam);
            for (int i = 0; i < n; i++)
            {
                t[i] = -span / 2 + span * i / (n - 1);
                I[i] = i0 * Math.Exp(-4 * Math.Log(2) * t[i] * t[i] / (fwhm * fwhm));
                inst[i] = 2 * I[i] * Math.Cos(w0 * t[i]) * Math.Cos(w0 * t[i]);
            }
            return new ResponseContext { T = t, Intensity = I, InstantIntensity = carrier ? inst : I, Omega0 = w0, CarrierResolved = carrier, N0 = double.NaN };
        }

        private static void SameBits(double[] a, double[] b, string what)
        {
            for (int i = 0; i < a.Length; i++)
                if (BitConverter.DoubleToInt64Bits(a[i]) != BitConverter.DoubleToInt64Bits(b[i]))
                    throw new Exception(what + "[" + i + "]: " + a[i].ToString("R") + " != " + b[i].ToString("R"));
        }

        [Test(Reference = "the forward-Euler density loop before the rate system (copied into the test)", Tolerance = "bit for bit")]
        public void EulerPath_EqualsTheLoopItReplaced_BitForBit()
        {
            double w800 = W(800e-9);
            // a solid: Keldysh + avalanche + linear and two-body recombination + prepared density (envelope)
            var solid = new PlasmaResponse { N0 = 1.45, CollisionTimeS = 2e-15, RecombinationTimeS = 150e-15, RecombinationBetaM3PerS = 1e-15, InitialDensityM3 = 1e20 };
            solid.Channels.Add(new PlasmaResponse.Channel { Name = "silica", Rate = new KeldyshRate(9, 0.64, w800, 2.1e28, 1.45), DensityM3 = 2.1e28 });
            // a gas: two PPT channels with the drift deficit (envelope), and the same in carrier-resolved mode (quasi-static ADK rates)
            var gas = new PlasmaResponse { N0 = 1.0003, Avalanche = false };
            gas.Channels.Add(new PlasmaResponse.Channel { Name = "N2", Rate = new PptRate(15.58, w800, 0.9, 0, 1.0003), DensityM3 = 2e25 });
            gas.Channels.Add(new PlasmaResponse.Channel { Name = "O2", Rate = new PptRate(12.07, w800, 0.53, 0, 1.0003), DensityM3 = 5e24 });
            var adk = new PlasmaResponse { N0 = 1, Avalanche = true, CollisionTimeS = 350e-15 };
            adk.Channels.Add(new PlasmaResponse.Channel { Name = "Ar", Rate = new AdkRate(15.76, 1, 1), DensityM3 = 2.5e25 });
            var cases = new (PlasmaResponse P, ResponseContext Ctx, bool Drift, bool Static)[]
            {
                (solid, Pulse(2e17, 50e-15, 800e-9, 2048, 400e-15, false), false, false),
                (gas, Pulse(3e18, 30e-15, 800e-9, 2048, 300e-15, false), true, false),
                (adk, Pulse(5e18, 20e-15, 800e-9, 4096, 200e-15, true), false, true),
            };
            foreach (var (p, ctx, drift, st) in cases)
            {
                int n = ctx.N;
                double[] r1 = new double[n], l1 = new double[n], d1 = drift ? new double[n] : null, s1 = st ? new double[n] : null;
                double[] r2 = new double[n], l2 = new double[n], d2 = drift ? new double[n] : null, s2 = st ? new double[n] : null;
                ReferenceHistory(p, ctx, r1, l1, d1, s1);
                p.History(ctx, r2, l2, d2, s2);
                Assert.Greater(r1.Max(), 0.0, p.Channels[0].Name + " ionises");
                SameBits(r1, r2, p.Channels[0].Name + " rho");
                SameBits(l1, l2, p.Channels[0].Name + " loss");
                if (drift) SameBits(d1, d2, "drift deficit");
                if (st) SameBits(s1, s2, "quasi-static loss");
            }
        }

        // ------------------------------------------------------------------------------------- recombination: Euler and RK4

        /// <summary>A prepared density with only recombination (no channel, no avalanche, no light).</summary>
        private static double[] Decay(double rho0, double tau, double beta, double dt, int n, RateIntegrator integ)
        {
            var p = new PlasmaResponse { InitialDensityM3 = rho0, RecombinationTimeS = tau, RecombinationBetaM3PerS = beta, Avalanche = false, Integrator = integ };
            var t = new double[n]; for (int i = 0; i < n; i++) t[i] = i * dt;
            var ctx = new ResponseContext { T = t, Intensity = new double[n], Omega0 = W(800e-9), N0 = double.NaN };
            var rho = new double[n]; p.History(ctx, rho, new double[n]);
            return rho;
        }

        [Test(Reference = "forward Euler of d rho/dt = -rho/tau: rho_n = rho0 (1 - dt/tau)^n exactly; error against rho0 exp(-t/tau) first order in dt", Tolerance = "1e-12; error ratio 2 +- 2 %")]
        public void Recombination_Euler_IsTheDiscreteClosedFormAndFirstOrder()
        {
            double rho0 = 1e24, tau = 100e-15, dt = 1e-15;
            var rho = Decay(rho0, tau, 0, dt, 501, RateIntegrator.Euler);
            for (int i = 0; i < rho.Length; i += 50) Assert.Close(rho0 * Math.Pow(1 - dt / tau, i), rho[i], 1e-12, 0, "rho at step " + i);
            // first order: halving dt halves the error at t = 5 tau
            double e1 = Math.Abs(Decay(rho0, tau, 0, 2 * dt, 251, RateIntegrator.Euler)[250] / rho0 - Math.Exp(-5));
            double e2 = Math.Abs(rho[500] / rho0 - Math.Exp(-5));
            Assert.Close(2.0, e1 / e2, 0.02, 0, "error ratio dt / (dt/2)");
        }

        [Test(Reference = "d rho/dt = -rho/tau: rho0 exp(-t/tau); RK4 local error (h/tau)^5 / 120, fourth order", Tolerance = "1e-8; error ratio 16 +- 3 %")]
        public void Recombination_Rk4_MatchesTheExponential()
        {
            double rho0 = 1e24, tau = 100e-15, dt = 1e-15;   // h / tau = 0.01: global error 5 x 0.01^4 / 120 = 4e-10
            var rho = Decay(rho0, tau, 0, dt, 501, RateIntegrator.Rk4);
            for (int i = 0; i < rho.Length; i += 25) Assert.Close(rho0 * Math.Exp(-i * dt / tau), rho[i], 1e-8, 0, "rho at " + i + " fs");
            // fourth order (h/tau = 0.04 and 0.02, one sub-step each)
            double e1 = Math.Abs(Decay(rho0, tau, 0, 4e-15, 126, RateIntegrator.Rk4)[125] / rho0 - Math.Exp(-5));
            double e2 = Math.Abs(Decay(rho0, tau, 0, 2e-15, 251, RateIntegrator.Rk4)[250] / rho0 - Math.Exp(-5));
            Assert.Close(16.0, e1 / e2, 0.03, 0, "error ratio h / (h/2)");
        }

        [Test(Reference = "two-body recombination d rho/dt = -beta rho^2: rho0 / (1 + beta rho0 t)", Tolerance = "1e-8")]
        public void TwoBodyRecombination_Rk4_MatchesTheClosedForm()
        {
            double rho0 = 1e25, beta = 1e-12, dt = 1e-15;     // beta rho0 = 1e13 /s: beta rho0 dt = 0.01
            var rho = Decay(rho0, double.PositiveInfinity, beta, dt, 501, RateIntegrator.Rk4);
            for (int i = 0; i < rho.Length; i += 25) Assert.Close(rho0 / (1 + beta * rho0 * i * dt), rho[i], 1e-8, 0, "rho at " + i + " fs");
        }

        [Test(Reference = "RK4 on dN/dt = -N/tau with n sub-steps of h per sample: N0 R(h/tau)^(n i), R(z) = 1 - z + z^2/2 - z^3/6 + z^4/24", Tolerance = "1e-12")]
        public void Rk4SubSteps_FollowTheRateBound()
        {
            // dt = tau: rate x dt = 1, so 20 sub-steps of h = 0.05 tau
            double rho0 = 1e24, tau = 100e-15;
            Assert.Equal(20, RateSystem.SubSteps(1 / tau, tau), "sub-steps at rate x dt = 1");
            Assert.Equal(1, RateSystem.SubSteps(0, tau), "no rate: one step");
            var rho = Decay(rho0, tau, 0, tau, 6, RateIntegrator.Rk4);
            double z = 0.05, R = 1 - z + z * z / 2 - z * z * z / 6 + z * z * z * z / 24;
            for (int i = 0; i < rho.Length; i++) Assert.Close(rho0 * Math.Pow(R, 20 * i), rho[i], 1e-12, 0, "rho at " + i + " tau");
        }

        /// <summary>dN/dt = -N / tau, a population-type state on its own (the generic interface).</summary>
        private sealed class ExpDecay : IRateModel
        {
            public double Tau;
            public int StateCount => 1;
            public void Derivative(int i, double s, double[] y, double[] dy) => dy[0] = -y[0] / Tau;
            public double MaxRate(int i, double[] y) => 1 / Tau;
            public void Clamp(double[] y) { }
        }

        [Test(Reference = "N(t) = N0 exp(-t/tau)", Tolerance = "1e-8")]
        public void PopulationDecay_Rk4_MatchesTheExponential()
        {
            var m = new ExpDecay { Tau = 2e-12 };
            double dt = 20e-15, n0 = 3e23;    // h / tau = 0.01
            var y = new[] { n0 }; var w = new RateScratch(1);
            for (int i = 1; i <= 1000; i++)
            {
                RateSystem.Rk4Interval(m, i - 1, dt, y, w);
                if (i % 100 == 0) Assert.Close(n0 * Math.Exp(-i * dt / m.Tau), y[0], 1e-8, 0, "N at " + i * dt * 1e12 + " ps");
            }
        }

        // ------------------------------------------------------------------------------------- the key ionization.integrator

        [Test(Reference = "key parsing and the CPU note", Tolerance = "exact")]
        public void IntegratorKey_ParsesAndNotes()
        {
            double w800 = W(800e-9);
            Assert.True(PlasmaResponse.ForSolid("glass", null, w800, 1.45, O("bandGapEv", 9.0, "effectiveMass", 0.64, "neutralDensityM3", 2e28)).Integrator == RateIntegrator.Euler, "default euler");
            var r = PlasmaResponse.ForSolid("glass", null, w800, 1.45, O("bandGapEv", 9.0, "effectiveMass", 0.64, "neutralDensityM3", 2e28, "integrator", "rk4"));
            Assert.True(r.Integrator == RateIntegrator.Rk4 && r.Description.Contains("rk4"), "rk4 parsed and described");
            Assert.Throws<JsonException>(() => PlasmaResponse.ForSolid("glass", null, w800, 1.45, O("bandGapEv", 9.0, "integrator", "rk45")), "unknown integrator");

            // a run: MPI in a short n2 = 0 plate
            RunResult Run(string integ)
            {
                var ion = O("model", "mpi", "sigmaK", 1e-55, "photons", 4, "skipNegligible", false, "bandGapEv", 6.0, "neutralDensityM3", 2e28, "avalanche", false, "recombinationTimeS", 1e30, "integrator", integ);
                var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, 1.45)));
                o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", 1e-5, "beam", O("kind", "constant", "areaM2", 1e-8), "ionization", ion)));
                return Go(SystemDescription.FromJson(o), Spec(Gauss(800e-9, 50e-15, 1e-6), O("physics", O("selfSteepening", false))));
            }
            var re = Run("euler").Records[0]; var rr = Run("rk4").Records[0];
            Assert.True(rr.Notes.Any(x => x.StartsWith("ionization.integrator rk4")), "rk4 note: " + string.Join(" | ", rr.Notes));
            Assert.True(!re.Notes.Any(x => x.StartsWith("ionization.integrator")), "no note for euler");
            Assert.Greater(rr.Values["peakElectronDensityM3"], 0.0, "the plate ionises with rk4");
        }

        [Test(Reference = "MPI generation without depletion by a Gaussian I0 exp(-4 ln2 t^2/tau^2): rho = sigma_K rho_n I0^K tau sqrt(pi / (4 ln2 K)); rectangle rule (Euler) spectrally accurate, RK4 with a linearly interpolated drive second order in dt", Tolerance = "Euler 1e-10; RK4 error ratio 4 +- 5 %")]
        public void GaussianMpiGeneration_EulerIsExact_Rk4IsSecondOrderInTheDriveSampling()
        {
            double tau = 30e-15, i0 = 1e17, sigma = 1e-60, rhoN = 2e28; int K = 3;
            double exact = sigma * rhoN * Math.Pow(i0, K) * tau * Math.Sqrt(Math.PI / (4 * Math.Log(2) * K));
            double Final(int n, RateIntegrator integ)
            {
                var p = new PlasmaResponse { Avalanche = false, Integrator = integ };
                p.Channels.Add(new PlasmaResponse.Channel { Name = "m", Rate = new MpiRate(sigma, K, 6), DensityM3 = rhoN });
                var ctx = Pulse(i0, tau, 800e-9, n, 10 * tau, false);
                var rho = new double[n]; p.History(ctx, rho, new double[n]);
                return rho[n - 1];
            }
            Assert.Close(exact, Final(401, RateIntegrator.Euler), 1e-10, 0, "Euler (rectangle rule), dt = tau / 40");
            double e1 = Math.Abs(Final(201, RateIntegrator.Rk4) / exact - 1), e2 = Math.Abs(Final(401, RateIntegrator.Rk4) / exact - 1);
            Assert.Close(4.0, e1 / e2, 0.05, 0, "RK4 error ratio dt / (dt/2) (" + e1.ToString("G3") + ", " + e2.ToString("G3") + ")");
        }

        // ------------------------------------------------------------------------------------- scalar program

        [Test(Reference = "the vectorised expression evaluator", Tolerance = "1e-15")]
        public void ScalarProgram_EqualsTheVectorEvaluator()
        {
            var vars = new[] { "x", "y", "rho" };
            var pars = new Dictionary<string, double> { { "a", 2.5 }, { "tau", 1e-13 } };
            var texts = new[]
            {
                "x + y * a - rho / tau", "x^3 - 2*x**2 + y", "-x + (+y)", "sin(x) * cos(y) + tan(x/3) + atan2(y, x)", "exp(-x*x) + log(abs(y) + 1) + log10(rho)",
                "sqrt(abs(x)) + hypot(x, y) + sech(y) + gauss(x, 0.7)", "min(x, y, a) + max(x, y) + clamp(x, -0.5, 0.5)", "if(x > y, x, y) + step(x) + sign(y)",
                "(x <= y) + (x >= y) + (x == y) + (x != y) + (x < 0 && y > 0) + (x < 0 || y > 0) + !x", "floor(x) + ceil(y) + round(x * 10)",
                "log1p(x * 1e-9) + expm1(y * 1e-9) + log1p(abs(x)) + expm1(y)", "rho/tau + 1e-15*rho^2", "pi*e*c*hbar*qe/kB/eps0/mu0/h", "pow(abs(x), y) + sinh(x) + cosh(y) + tanh(x) + asin(x/10) + acos(y/10)",
            };
            var rnd = new Random(7);
            int n = 64;
            var b = new Dictionary<string, double[]> { { "x", new double[n] }, { "y", new double[n] }, { "rho", new double[n] } };
            for (int i = 0; i < n; i++) { b["x"][i] = 4 * rnd.NextDouble() - 2; b["y"][i] = 4 * rnd.NextDouble() - 2; b["rho"][i] = 1e24 * rnd.NextDouble(); }
            b["x"][0] = 0; b["y"][1] = b["x"][1];
            foreach (var text in texts)
            {
                var e = CompiledExpression.Compile(text, vars, pars);
                var v = e.Evaluate(b, n);
                var prog = e.ToScalarProgram(); var s = prog.NewScratch(); var vals = new double[3];
                for (int i = 0; i < n; i++)
                {
                    vals[0] = b["x"][i]; vals[1] = b["y"][i]; vals[2] = b["rho"][i];
                    double sc = prog.Evaluate(vals, s);
                    if (double.IsNaN(v[i])) Assert.True(double.IsNaN(sc), text + ": NaN at " + i);
                    else Assert.Close(v[i], sc, 1e-15, 1e-300, text + " at sample " + i);
                }
            }
            // a signal of time (table) read by the scalar program
            var sig = Signal.Compile(SignalSpec.FromJson("V", O("kind", "table", "timesS", new[] { 0.0, 1e-12 }, "values", new[] { 0.0, 2.0 }), ModelSource.SystemData, "test"), null);
            var se = CompiledExpression.Compile("3*V + V(t_lab/2)", new[] { "t_lab" }, null, SignalSet.Of(sig));
            var tl = new[] { 0.0, 2e-13, 5e-13, 9e-13 };
            var sv = se.Evaluate(new Dictionary<string, double[]> { { "t_lab", tl } }, 4);
            var sp = se.ToScalarProgram(); var ss = sp.NewScratch();
            for (int i = 0; i < 4; i++) Assert.Close(sv[i], sp.Evaluate(new[] { tl[i] }, ss), 1e-15, 0, "signal at " + tl[i]);
        }

        [Test(Reference = "log1p(x) = x - x^2/2 + x^3/3, expm1(x) = x + x^2/2 + x^3/6 for small x; ln 2, e - 1", Tolerance = "1e-15")]
        public void Log1pAndExpm1_AreAccurateAndHaveCForms()
        {
            var e = CompiledExpression.Compile("log1p(x)", new[] { "x" });
            var m = CompiledExpression.Compile("expm1(x)", new[] { "x" });
            double x = 1e-10;
            Assert.Close(x - x * x / 2 + x * x * x / 3, e.EvaluateScalar(new Dictionary<string, double> { { "x", x } }), 1e-15, 0, "log1p(1e-10)");
            Assert.Close(x + x * x / 2 + x * x * x / 6, m.EvaluateScalar(new Dictionary<string, double> { { "x", x } }), 1e-15, 0, "expm1(1e-10)");
            Assert.Close(Math.Log(2), e.EvaluateScalar(new Dictionary<string, double> { { "x", 1.0 } }), 1e-15, 0, "log1p(1)");
            Assert.Close(Math.E - 1, m.EvaluateScalar(new Dictionary<string, double> { { "x", 1.0 } }), 1e-15, 0, "expm1(1)");
            Assert.Equal("log1p(v_x)", e.ToC(v => "v_" + v), "C form of log1p");
            Assert.Equal("expm1(v_x)", m.ToC(v => "v_" + v), "C form of expm1");
        }
    }
}
