// NonlinearAuditTests.cs -- analytic checks of advertised nonlinear features that had none: two-photon absorption in the envelope model
// (I(L) = I0 / (1 + beta I0 L), compared through the transmitted energy of a Gaussian pulse), recombination of a prepared plasma (the
// exponential exp(-t / tau) and the two-body law rho0 / (1 + beta rho0 t)) and avalanche growth (rho0 exp(sigma I t / U) at a flat intensity,
// with the convergence of the forward-Euler integrator under step halving). The plasma tests drive PlasmaResponse.History directly.
using System;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear audit (analytic checks)")]
    public class NonlinearAuditTests
    {
        private const double C = 2.99792458e8;

        // ------------------------------------------------------------------------------------- T1 two-photon absorption

        private static double TpaTransmission(double beta, double lengthM)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "tpa", "materials", O("m", FlatMaterial(0.0, 1.45)));
            o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", 1e-8))));
            var extra = O("physics", O("selfSteepening", false), "compute", O("backend", "cpu"),
                "overrides", A(O("target", "global", "property", "timeResponse", "mode", "add", "model", O("kind", "twoPhotonAbsorption", "beta", beta))));
            var r = Go(SystemDescription.FromJson(o), Spec(Gauss(800e-9, 50e-15, 1e-6), extra));
            return r.Output.TotalEnergyJ() / 1e-6;
        }

        /// <summary>Energy transmission of a Gaussian pulse of peak intensity i0 when every instant follows I0 / (1 + beta I0 L) (midpoint rule).</summary>
        private static double AnalyticTpaTransmission(double beta, double lengthM, double i0, double fwhm)
        {
            double s = fwhm / (2 * Math.Sqrt(2 * Math.Log(2))), dt = s / 200, num = 0, den = 0;
            for (double t = -12 * s; t <= 12 * s; t += dt)
            {
                double I = i0 * Math.Exp(-t * t / (2 * s * s));
                den += I; num += I / (1 + beta * I * lengthM);
            }
            return num / den;
        }

        [Test(Reference = "plane-wave two-photon absorption dI/dz = -beta I^2: I(L) = I0 / (1 + beta I0 L), integrated over the Gaussian pulse (dispersionless, n2 = 0)", Tolerance = "2e-3 (transmitted energy)")]
        public void TwoPhotonAbsorption_GaussianPulse_MatchesTheAnalyticTransmission()
        {
            double fwhm = 50e-15, i0 = 2 * Math.Sqrt(Math.Log(2) / Math.PI) * 1e-6 / fwhm / 1e-8;   // peak intensity of 1 uJ on 1e-8 m^2
            foreach (double bl in new[] { 0.3, 1.0, 3.0 })
            {
                double beta = bl / (i0 * 1e-5);
                double t = TpaTransmission(beta, 1e-5);
                Assert.Less(t, 0.95, "beta I0 L = " + bl + " absorbs");
                Assert.Close(AnalyticTpaTransmission(beta, 1e-5, i0, fwhm), t, 2e-3, 0, "transmission at beta I0 L = " + bl);
            }
        }

        // ------------------------------------------------------------------------------------- T5 / T6 plasma without light, with avalanche

        private static ResponseContext Flat(double intensity, int n, double dt) 
        {
            var t = new double[n]; var I = new double[n];
            for (int i = 0; i < n; i++) { t[i] = i * dt; I[i] = intensity; }
            return new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = I, InstantIntensity = I, Omega0 = 2 * Math.PI * C / 800e-9, N0 = double.NaN };
        }

        private static PlasmaResponse Seeded(double rho0, bool avalanche, RateIntegrator integrator)
        {
            var p = new PlasmaResponse { Avalanche = avalanche, N0 = 1.45, InitialDensityM3 = rho0, Integrator = integrator, SkipNegligible = false };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "m", Rate = new MpiRate(0, 3, 6), DensityM3 = 1e28 });   // never ionises: sigma_K = 0
            return p;
        }

        private static double[] Run(PlasmaResponse p, ResponseContext ctx) { var rho = new double[ctx.N]; p.History(ctx, rho, new double[ctx.N]); return rho; }

        [Test(Reference = "exponential recombination d rho / dt = -rho / tau: rho(t) = rho0 exp(-t / tau)", Tolerance = "5e-8 (RK4 global error (h/tau)^4 t/(120 tau) = 2e-8 at 5 tau, checked to 10 tau)")]
        public void Recombination_FirstOrder_DecaysAsAnExponential()
        {
            double tau = 100e-15, rho0 = 1e24; int n = 801; double dt = tau / 40;
            var p = Seeded(rho0, false, RateIntegrator.Rk4); p.RecombinationTimeS = tau;
            var rho = Run(p, Flat(0, n, dt));
            foreach (int i in new[] { 40, 100, 200, 400 })
                Assert.Close(rho0 * Math.Exp(-i * dt / tau), rho[i], 5e-8, 0, "rho at t = " + (i * dt / tau) + " tau");
        }

        [Test(Reference = "two-body recombination d rho / dt = -beta rho^2: rho(t) = rho0 / (1 + beta rho0 t)", Tolerance = "1e-8 (RK4, 40 samples per decay time)")]
        public void Recombination_TwoBody_FollowsTheHyperbolicLaw()
        {
            double rho0 = 1e24, t1 = 100e-15, beta = 1 / (rho0 * t1); int n = 801; double dt = t1 / 40;
            var p = Seeded(rho0, false, RateIntegrator.Rk4); p.RecombinationBetaM3PerS = beta;
            var rho = Run(p, Flat(0, n, dt));
            foreach (int i in new[] { 40, 200, 400, 800 })
                Assert.Close(rho0 / (1 + beta * rho0 * i * dt), rho[i], 1e-8, 0, "rho at t = " + (i * dt / t1) + " / (beta rho0)");
        }

        [Test(Reference = "avalanche d rho / dt = sigma I rho / U (sigma = PlasmaResponse.AvalancheCrossSection): rho(t) = rho0 exp(sigma I t / U) at a flat intensity", Tolerance = "1e-8 (RK4); Euler error halves with the step")]
        public void Avalanche_FlatIntensity_GrowsExponentiallyAndConvergesWithTheStep()
        {
            double rho0 = 1e20, w0 = 2 * Math.PI * C / 800e-9, T = 100e-15;
            var probe = Seeded(rho0, true, RateIntegrator.Rk4);
            double sigma = probe.AvalancheCrossSection(w0, 1.45), u = probe.Channels[0].Rate.EnergyJ;
            double I = 2.0 * u / (sigma * T);                       // sigma I T / U = 2: the density grows by e^2
            double exact = rho0 * Math.Exp(2);
            // RK4
            int n = 201; double dt = T / (n - 1);
            Assert.Close(exact, Run(probe, Flat(I, n, dt))[n - 1], 1e-8, 0, "RK4 final density");
            // Euler: first order, so halving the step halves the error
            double[] err = new double[3]; int[] ns = { 201, 401, 801 };
            for (int k = 0; k < 3; k++)
            {
                var p = Seeded(rho0, true, RateIntegrator.Euler);
                double h = T / (ns[k] - 1);
                err[k] = Math.Abs(Run(p, Flat(I, ns[k], h))[ns[k] - 1] - exact) / exact;
            }
            Assert.Less(err[1], 0.55 * err[0], "error at dt/2 against dt: " + err[0] + " -> " + err[1]);
            Assert.Less(err[2], 0.55 * err[1], "error at dt/4 against dt/2: " + err[1] + " -> " + err[2]);
            Assert.Less(err[2], 5e-3, "Euler error at 800 steps");
        }
    }
}
