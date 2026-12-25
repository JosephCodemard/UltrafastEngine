// PlasmaIntegratorTests.cs -- the exponential integrator of the electron-density rate equation (ionization.integrator "exponential")
// against closed forms (avalanche exp(a t), first-order and two-body recombination) at steps where forward Euler is far off, and against
// the inverse bremsstrahlung of a 30 fs pulse at 2 um on its default 2.5 fs grid (the limitation of forward Euler's half-step lag).
// PlasmaResponse.History is driven directly.
using System;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Plasma integrators")]
    public class PlasmaIntegratorTests
    {
        private const double C = 2.99792458e8;

        private static ResponseContext Ctx(double[] I, double dt, double lambdaM = 800e-9)
        {
            var t = new double[I.Length];
            for (int i = 0; i < t.Length; i++) t[i] = i * dt;
            return new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = I, InstantIntensity = I, Omega0 = 2 * Math.PI * C / lambdaM, N0 = double.NaN };
        }

        private static ResponseContext Flat(double intensity, int n, double dt)
        {
            var I = new double[n]; for (int i = 0; i < n; i++) I[i] = intensity;
            return Ctx(I, dt);
        }

        private static PlasmaResponse Seeded(double rho0, bool avalanche, RateIntegrator integrator)
        {
            var p = new PlasmaResponse { Avalanche = avalanche, N0 = 1.45, InitialDensityM3 = rho0, Integrator = integrator, SkipNegligible = false };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "m", Rate = new MpiRate(0, 3, 6), DensityM3 = 1e28 });   // never ionises: sigma_K = 0
            return p;
        }

        private static double[] Run(PlasmaResponse p, ResponseContext ctx) { var rho = new double[ctx.N]; p.History(ctx, rho, new double[ctx.N]); return rho; }

        [Test(Reference = "avalanche d rho / dt = a rho at a flat intensity (a = sigma I / U): rho(t) = rho0 exp(a t), at a x step = 0.34", Tolerance = "1e-9 exponential; forward Euler reaches (1 + a dt)^n / exp(a t), measured 0.62 at 10 steps")]
        public void Exponential_Avalanche_IsExactAtALargeRateTimesStep()
        {
            double rho0 = 1e20, w0 = 2 * Math.PI * C / 800e-9, dt = 15e-15; int n = 11;
            var probe = Seeded(rho0, true, RateIntegrator.Exponential);
            double sigma = probe.AvalancheCrossSection(w0, 1.45), u = probe.Channels[0].Rate.EnergyJ;
            double I = 0.34 * u / (sigma * dt);               // a dt = 0.34
            double exact = rho0 * Math.Exp(0.34 * (n - 1));
            var ctx = Flat(I, n, dt);
            Assert.Close(exact, Run(probe, ctx)[n - 1], 1e-9, 0, "exponential density after 10 steps");
            double euler = Run(Seeded(rho0, true, RateIntegrator.Euler), ctx)[n - 1] / exact;
            Assert.Close(Math.Pow(1.34, 10) / Math.Exp(3.4), euler, 1e-9, 0, "forward Euler follows (1 + a dt)^n");
            Assert.Less(euler, 0.65, "forward Euler is far low: " + euler);
            Assert.Greater(euler, 0.58, "forward Euler: " + euler);
        }

        [Test(Reference = "first-order recombination rho0 exp(-t / tau); two-body rho0 / (1 + beta rho0 t)", Tolerance = "1e-6 at steps of tau (first order) and t1 / 4 (two-body)")]
        public void Exponential_Recombination_FollowsTheClosedFormsAtACoarseStep()
        {
            double tau = 100e-15, rho0 = 1e24;
            var p = Seeded(rho0, false, RateIntegrator.Exponential); p.RecombinationTimeS = tau;
            var rho = Run(p, Flat(0, 9, tau));
            for (int i = 1; i < 9; i++) Assert.Close(rho0 * Math.Exp(-i), rho[i], 1e-6, 0, "first order, t = " + i + " tau");
            double t1 = 100e-15, beta = 1 / (rho0 * t1), dt = t1 / 4;
            var q = Seeded(rho0, false, RateIntegrator.Exponential); q.RecombinationBetaM3PerS = beta;
            var rq = Run(q, Flat(0, 41, dt));
            foreach (int i in new[] { 4, 20, 40 }) Assert.Close(rho0 / (1 + beta * rho0 * i * dt), rq[i], 1e-6, 0, "two-body, t = " + i * dt / t1 + " t1");
        }

        /// <summary>Inverse bremsstrahlung per electron, sigma int rho I dt / rho_final, of a 30 fs Gaussian at 2 um in argon (Ip 15.76 eV, tau_c = 10 fs).</summary>
        private static double IbPerElectronEv(RateIntegrator integ, double dt, out double euler01)
        {
            euler01 = 0;
            double w0 = 2 * Math.PI * C / 2e-6, fw = 30e-15, i0 = 1e18; int n = (int)Math.Round(6 * fw / dt) + 1;
            var I = new double[n];
            for (int i = 0; i < n; i++) { double t = -3 * fw + i * dt; I[i] = i0 * Math.Exp(-4 * Math.Log(2) * t * t / (fw * fw)); }
            var p = new PlasmaResponse { Avalanche = false, N0 = 1.0, CollisionTimeS = 10e-15, Integrator = integ, SkipNegligible = false };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "Ar", Rate = new AdkRate(15.76, 1, 1), DensityM3 = 2.5e25 });
            var rho = Run(p, Ctx(I, dt, 2e-6));
            double sigma = p.AvalancheCrossSection(w0, 1.0), ib = 0;
            for (int i = 0; i < n; i++) ib += rho[i] * I[i] * dt;
            return sigma * ib / rho[n - 1] / 1.602176634e-19;
        }

        [Test(Reference = "inverse bremsstrahlung sigma int rho I dt per electron (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 15), integrated on a 0.01 fs Euler step", Tolerance = "exponential 2 % on the default 2.5 fs grid; forward Euler 8 % low")]
        public void Exponential_InverseBremsstrahlung_HasNoHalfStepLagOnTheDefaultGrid()
        {
            double d;
            double reference = IbPerElectronEv(RateIntegrator.Euler, 0.01e-15, out d);
            double euler = IbPerElectronEv(RateIntegrator.Euler, 2.5e-15, out d), expo = IbPerElectronEv(RateIntegrator.Exponential, 2.5e-15, out d);
            Console.WriteLine("IB per electron: reference " + reference + " eV, Euler 2.5 fs " + euler + " (" + (euler / reference - 1) + "), exponential " + expo + " (" + (expo / reference - 1) + ")");
            Assert.Close(reference, expo, 0.02, 0, "exponential inverse bremsstrahlung per electron (eV)");
            Assert.Close(reference, euler, 0.12, 0, "forward Euler (documented: 8 % low)");
            Assert.Less(euler, reference * 0.95, "forward Euler lags");
        }

        [Test(Reference = "the exponential step is in the device plasma kernels (the euler step too); rk4 stays on the CPU", Tolerance = "exact")]
        public void Exponential_Parse_NamesTheIntegrator()
        {
            Assert.True(RateSystem.Parse("Exponential") == RateIntegrator.Exponential, "parsed");
            Assert.True(Seeded(0, true, RateIntegrator.Exponential).DeviceReason == null, "the device kernels take the exponential step");
            Assert.True(Seeded(0, true, RateIntegrator.Rk4).DeviceReason != null, "rk4 falls back to the CPU");
            Assert.True(Seeded(0, true, RateIntegrator.Rk4).SpatialDeviceReason == null, "the spatial device kernels have rk4");
        }
    }
}
