// CoupledPersistTests.cs -- a plasma that persists between passes together with the populations coupled to it (ionization.persist with
// couplesTo "plasma", Physics/PlasmaPersist.cs): the two-state dark decay of carriers and traps in closed form (also when trapping is a million
// times faster than release), the count of electrons and ions, two windows with a dark gap against one long window, the electron temperature
// with trapping, a system of two plates and the refusals.
using System;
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
    public class CoupledPersistTests
    {
        private const double KB = 1.380649e-23, L = 1e-4;
        private const int Rho = 0, U3 = 3, Depl = 5, Held = 6, Trapped = 7;

        private static PopulationResponse Population(JsonObject model) => new PopulationResponse(
            PopulationModel.Create(OverrideRule.FromJson(O("target", "element:x", "property", "population", "mode", "add", "model", model), ModelSource.RunOverride, "test"), ModelRegistry.CreateDefault(), null), 1.45);

        private static JsonObject Trap(JsonObject prms) => O("preset", "trap", "params", prms);

        private static PlasmaResponse Plasma(double dark, JsonObject trap, double sigma = 0)
        {
            var p = new PlasmaResponse { Persistence = PlasmaPersistence.Parse(O("persist", O("darkTimeS", dark))), Avalanche = false, Integrator = RateIntegrator.Rk4, N0 = 1.45 };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "solid", Rate = new MpiRate(sigma, 1, 9.0), DensityM3 = 1e26 });
            p.Populations.Add(Population(trap));
            return p;
        }

        /// <summary>The state the next pass starts from when the previous one ended with <paramref name="state"/>.</summary>
        private static double[] Gap(PlasmaResponse p, double[] state)
        {
            var store = new PopulationStore();
            p.Persistence.Attach(store, "x", L, p);
            store.Set("plasma-element:x", (0.0, 0.0), new[] { 0.0 }, new[] { state }, new[] { 0.0 });
            p.Persistence.BeginPass(p, null, new[] { 0.0, 1e-12 }, 0, W(800e-9));
            return p.Persistence.Initial(new ResponseContext { ElementLength = L });
        }

        [Test(Reference = "carriers and traps with the light off: d(rho, T)/dt = M (rho, T), M = [[-1/tau_t - 1/tau_rec, 1/tau_r], [1/tau_t, -1/tau_r - 1/tau_s]], solved by its eigenvalues; the electrons held are those in the traps (an electron lost by the slow decay has recombined at the trap), so the ions left are rho + T: recombination and the slow decay return ions to neutrals", Tolerance = "1e-8")]
        public void DarkGap_IsTheClosedFormOfTheTwoStateDecay()
        {
            double a = 1 / 3e-12, b = 1 / 7e-12, c = 1 / 11e-12, d = 1 / 20e-12, t = 5e-12, r0 = 2e24, s0 = 5e23;
            var p = Plasma(t, Trap(O("tauTrapS", 1 / a, "tauReleaseS", 1 / b, "tauSlowS", 1 / d)));
            p.RecombinationTimeS = 1 / c;
            var got = Gap(p, new[] { r0, 0, 0, 0, 0, r0 + s0, s0, s0 });
            double m11 = -(a + c), m12 = b, m21 = a, m22 = -(b + d), tr = m11 + m22, det = m11 * m22 - m12 * m21, root = Math.Sqrt(tr * tr - 4 * det);
            double l1 = (tr + root) / 2, l2 = (tr - root) / 2, e1 = Math.Exp(l1 * t), e2 = Math.Exp(l2 * t);
            // exp(M t) = (e1 (M - l2) - e2 (M - l1)) / (l1 - l2)
            double r = (e1 * ((m11 - l2) * r0 + m12 * s0) - e2 * ((m11 - l1) * r0 + m12 * s0)) / (l1 - l2);
            double s = (e1 * (m21 * r0 + (m22 - l2) * s0) - e2 * (m21 * r0 + (m22 - l1) * s0)) / (l1 - l2);
            double recombined = c * (m22 * (r - r0) - m12 * (s - s0)) / det;   // c integral rho = c [M^-1 (y - y0)]_rho
            double taken = s0 + r0 - r - recombined;   // minus the integral of the rate added to rho: more than the trapped by the slow decay
            Assert.Close(r, got[Rho], 1e-8, 0, "electrons");
            Assert.Close(s, got[Trapped], 1e-8, 0, "trapped");
            Assert.Greater(taken, 1.01 * s, "the slow decay matters in this case");
            Assert.Close(s, got[Held], 1e-8, 0, "held: the trapped electrons; those lost by the slow decay have recombined");
            Assert.Close(r + s, got[Depl], 1e-8, 0, "ions left: free plus trapped electrons");
        }

        [Test(Reference = "trapping in 1 ps and release in 1 us over a 1 us gap: rho + T = N is constant, rho = N b/(a + b) + (rho0 - N b/(a + b)) exp(-(a + b) t); no recombination, so no ion returns to a neutral", Tolerance = "1e-8 (closed form), 1e-12 (electron count)")]
        public void StiffTrapAndRelease_ConservesElectrons()
        {
            double a = 1 / 1e-12, b = 1 / 1e-6, t = 1e-6, r0 = 3e24;
            var got = Gap(Plasma(t, Trap(O("tauTrapS", 1 / a, "tauReleaseS", 1 / b))), new[] { r0, 0, 0, 0, 0, r0, 0, 0 });
            double eq = r0 * b / (a + b), r = eq + (r0 - eq) * Math.Exp(-(a + b) * t);
            Assert.Close(r, got[Rho], 1e-8, 0, "electrons");
            Assert.Close(r0 - r, got[Trapped], 1e-8, 0, "trapped");
            Assert.Close(r0, got[Rho] + got[Trapped], 1e-12, 0, "electron count");
            Assert.Close(r0, got[Depl], 1e-12, 0, "ions");
        }

        [Test(Reference = "identity: a dark gap is the rate equations with the light off, so two windows with a gap of M samples are one window of both pulses with M dark samples between (photo-ionisation with depletion, trap filling to a limit and release; no recombination and no slow decay, which return neutrals only over a gap)", Tolerance = "1e-7 of the peak")]
        public void TwoPasses_AreOneLongWindow()
        {
            const int n = 401, m = 600;
            double dt = 2.5e-15, i0 = 1e16;
            var trap = Trap(O("tauTrapS", 200e-15, "tMaxM3", 3e25, "tauReleaseS", 900e-15));
            double Pulse(int i) => i <= n / 4 || i >= 3 * n / 4 ? 0 : i0 * Math.Pow(Math.Sin(Math.PI * (i - n / 4) / (3 * n / 4 - n / 4)), 2);
            ResponseContext Ctx(int count, Func<int, double> intensity) => new ResponseContext
            {
                T = Enumerable.Range(0, count).Select(i => i * dt).ToArray(), Intensity = Enumerable.Range(0, count).Select(intensity).ToArray(),
                Omega0 = W(800e-9), N0 = 1.45, ElementLength = L, EffectiveAreaM2 = 1e-8,
            };
            var one = Plasma(m * dt, trap, 1.5e-3);
            var whole = new double[2 * n - 1 + m];
            var h = one.HistoryWithPopulations(Ctx(whole.Length, i => i < n ? Pulse(i) : i >= n - 1 + m ? 0.6 * Pulse(i - (n - 1 + m)) : 0), whole, new double[whole.Length]);

            var two = Plasma(m * dt, trap, 1.5e-3);
            two.Persistence.Attach(new PopulationStore(), "x", L, two);
            for (int pass = 0; pass < 2; pass++)
            {
                var ctx = Ctx(n, i => (pass == 0 ? 1 : 0.6) * Pulse(i));
                two.Persistence.BeginPass(two, null, ctx.T, 0, ctx.Omega0);
                var rho = new double[n];
                var got = two.HistoryWithPopulations(ctx, rho, new double[n]);
                two.Persistence.Freeze(null);
                int off = pass == 0 ? 0 : n - 1 + m;
                double peak = whole.Max();
                for (int i = 0; i < n; i++)
                {
                    Assert.Close(whole[off + i], rho[i], 0, 1e-7 * peak, "electrons, pass " + pass + " sample " + i);
                    Assert.Close(h[0].States[0][off + i], got[0].States[0][i], 0, 1e-7 * peak, "trapped, pass " + pass + " sample " + i);
                }
                if (pass == 1) Assert.Greater(got[0].States[0][0], 0.05 * peak, "traps still filled at the second pass");
            }
            Assert.Greater(whole.Max(), 2e25, "the neutrals are depleted noticeably (by a fifth at least)");
        }

        [Test(Reference = "an electron taken by a trap carries its (3/2) kB Te: with trapping the temperature still follows Te = TL + (T0 - TL) exp(-t/tau) over the gap", Tolerance = "1e-8")]
        public void Trapping_LeavesTheTemperature()
        {
            double a = 1 / 2e-12, t = 3e-12, tau = 4e-12, tl = 300, t0 = 20000, r0 = 1e24;
            var p = Plasma(t, Trap(O("tauTrapS", 1 / a)));
            p.ElectronTemperature = new ElectronTemperatureModel(tau, tl, tl);
            var got = Gap(p, new[] { r0, 0, 0, 1.5 * KB * r0 * t0, 0, r0, 0, 0 });
            Assert.Close(r0 * Math.Exp(-a * t), got[Rho], 1e-8, 0, "electrons");
            Assert.Close(tl + (t0 - tl) * Math.Exp(-t / tau), got[U3] / (1.5 * KB * got[Rho]), 1e-8, 0, "Te");
        }

        private static RunResult Plates(JsonValue plasmaPersist, JsonValue popPersist, JsonObject ionMore = null, string rate = null)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0, 1.45)));
            JsonObject Plate(string id) => O("id", id, "type", "bulk", "material", "m", "lengthM", 1e-5, "beam", O("kind", "constant", "areaM2", 1e-8));
            o.Set("elements", A(Plate("a"), Plate("b")));
            var ion = O("model", "mpi", "sigmaK", 2e-3, "photons", 1, "bandGapEv", 9.0, "neutralDensityM3", 1e26, "avalanche", false, "skipNegligible", false);
            if (plasmaPersist != null) ion.Set("persist", plasmaPersist);
            if (ionMore != null) foreach (var kv in ionMore) ion.Set(kv.Key, kv.Value);
            var pop = rate == null ? Trap(O("tauTrapS", 100e-15, "tauReleaseS", 1.0))
                : O("states", O("S", 0.0), "rates", O("S", rate, "rho", "-(" + rate + ")"), "couplesTo", "plasma", "label", "trap");
            if (popPersist != null) pop.Set("persist", popPersist);
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false, "raman", false, "ionization", ion), "compute", O("backend", "cpu"), "grid", O("auto", false, "n", 512, "windowS", 2e-12),
                "overrides", A(O("target", "material:m", "property", "population", "mode", "add", "model", pop)));
            run.Set("pulse", Gauss(800e-9, 30e-15, 1e-8));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        private static JsonValue Group(double dark) => O("scope", "label", "label", "g", "darkTimeS", dark);

        [Test(Reference = "two plates sharing plasma and traps with no dark time: the second starts with the trapped electrons the first ended with (release in 1 s); without persist both are fresh", Tolerance = "1e-6")]
        public void TwoPlates_CarryPlasmaAndTraps()
        {
            var r = Plates(Group(0), O("scope", "label", "darkTimeS", 0.0));
            double end = r.Records[0].Values["populationFinalM3.T"];
            Assert.Greater(end, 0, "traps fill");
            Assert.Close(end, r.Records[1].Values["populationInitialM3.T"], 1e-6, 0, "carried");
            Assert.Greater(r.Records[1].Values["initialElectronDensityM3"], 0, "and the electrons");
            var fresh = Plates(null, null);
            Assert.False(fresh.Records[1].Values.ContainsKey("populationInitialM3.T"), "fresh without persist");
        }

        [Test(Reference = "a plasma and its coupled populations persist together: one without the other, different scopes or dark times, diffusion and two plasma groups for one population are refused", Tolerance = "exact")]
        public void Errors()
        {
            void Refused(Action run, string word)
            {
                try { run(); }
                catch (Exception ex) { Assert.True(ex.Message.Contains(word), "message names " + word + ": " + ex.Message); return; }
                Assert.True(false, "refused: " + word);
            }
            Refused(() => Plates(Group(0), null), "does not persist");
            Refused(() => Plates(null, true), "the plasma does not");
            Refused(() => Plates(Group(0), true), "persist.scope");
            Refused(() => Plates(Group(0), O("scope", "label", "darkTimeS", 1e-9)), "darkTimeS differs");
            Refused(() => Plates(Group(0), O("scope", "label"), O("diffusionM2PerS", 1e-4, "diffusionColumnRadiusM", 1e-4)), "diffusionM2PerS");
        }
    }
}
