// ElectronHoleDrudeTests.cs -- separate electron and hole densities (ionization.holes), each with its own Drude term. Reference: the Drude
// index of two species of free carriers, dn(w) = -(e^2 / (2 n0 eps0 w)) sum_s rho_s / (m_s (w + i nu_s)) (K. Sokolowski-Tinten and
// D. von der Linde, Phys. Rev. B 61, 2643 (2000), for the electron-hole plasma in silicon: two carrier species, one optical mass).
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class ElectronHoleDrudeTests
    {
        private const double E0 = 1.602176634e-19, Me = 9.1093837015e-31, Eps0 = 8.8541878128e-12, Cc = 2.99792458e8;

        private static RunResult Plasma(JsonObject extra, string field = "envelope", bool radial = false, double rho = 1e25, double lenM = 1e-4, double tauC = 1e-15)
        {
            var ion = O("model", "mpi", "sigmaK", 0.0, "photons", 6, "bandGapEv", 9.0, "neutralDensityM3", 2e28, "electronDensityM3", rho, "collisionTimeS", tauC, "recombinationTimeS", 1e30, "avalanche", false, "skipNegligible", false);
            if (extra != null) foreach (var kv in extra) ion.Set(kv.Key, kv.Value);
            var el = O("id", "cell", "type", "bulk", "material", "m", "lengthM", lenM, "beam", radial ? O("kind", "gaussian", "w0M", 1.5e-3) : O("kind", "constant", "areaM2", 1e-7), "ionization", ion);
            if (radial) el.Set("transverse", O("model", "radial", "points", 16, "radiusM", 5e-3));
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, 1.45)));
            o.Set("elements", A(el));
            var run = O("format", "ultrafast-run", "version", 2, "physics", field == "carrier" ? O("selfSteepening", false, "fieldMode", "carrier") : O("selfSteepening", false), "stepper", O("tolerance", 1e-11));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 10e-15, "energyJ", 1e-9));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        private static double Difference(RunResult a, RunResult b)
        {
            double max = a.Output.Ax.Max(z => z.Magnitude), worst = 0;
            for (int i = 0; i < a.Output.Grid.N; i++) worst = Math.Max(worst, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude / max);
            return worst;
        }

        [Test(Reference = "equal collision times: 1/m_e + 1/m_h = 1/m_reduced, so the two species equal one Drude term with mass m_e m_h / (m_e + m_h) = 0.375 m_e", Tolerance = "1e-12 of the peak")]
        public void EqualCollisionTimes_EqualTheReducedMassDrude()
        {
            var two = Plasma(O("holes", true, "electronMassRatio", 0.5, "holeMassRatio", 1.5));
            var one = Plasma(O("drudeMassRatio", 0.375));
            Assert.Less(Difference(one, two), 1e-12, "field");
            Assert.Close(1e25, two.Records[0].Values["peakHoleDensityM3"], 1e-12, 0, "holes prepared with the electrons");
        }

        [Test(Reference = "two-species Drude filter exp(i (w/c) dn(w) L) on prepared densities, with its own collision time each", Tolerance = "1e-8 (solver tolerance 1e-11)")]
        public void PreparedDensities_FollowTheTwoSpeciesDrudeFilter()
        {
            double re = 2e25, rh = 3e25, me = 0.5, mh = 1.5, L = 1e-4, n0 = 1.45, te = 1e-15, th = 3e-15;
            Complex Filter(double w)
            {
                var dn = -(E0 * E0 / (2 * n0 * Eps0 * w)) * (re / (me * Me * new Complex(w, 1 / te)) + rh / (mh * Me * new Complex(w, 1 / th)));
                return Complex.Exp(Complex.ImaginaryOne * (w / Cc) * dn * L);
            }
            var keys = O("holes", true, "electronMassRatio", me, "holeMassRatio", mh, "holeDensityM3", rh, "holeCollisionTimeS", th);
            foreach (var mode in new[] { "envelope", "carrier" })
            {
                var with = Plasma(keys, mode, rho: re, lenM: L, tauC: te); var without = Plasma(null, mode, rho: 0, lenM: L, tauC: te);
                var w = with.Output.Grid.OmegaAbsolute; double amax = without.Output.Ax.Max(z => z.Magnitude), worst = 0, phase = 0; int used = 0;
                for (int j = 0; j < w.Length; j++)
                {
                    if (w[j] <= 0 || without.Output.Ax[j].Magnitude < 0.01 * amax) continue;
                    var f = Filter(w[j]);
                    worst = Math.Max(worst, (with.Output.Ax[j] / without.Output.Ax[j] - f).Magnitude);
                    phase = Math.Max(phase, (f - 1).Magnitude); used++;
                }
                Assert.Greater(used, 30, "bins");
                Assert.Greater(phase, 0.3, "the filter does something");
                Assert.Less(worst, 1e-8, mode);
            }
            // radial: a uniform plasma commutes with diffraction, so the energy transmission is that of the filter
            var r = Plasma(keys, radial: true, rho: re, lenM: L, tauC: te); var r0 = Plasma(null, radial: true, rho: 0, lenM: L, tauC: te);
            double num = 0, den = 0; var om = r.Input.Grid.OmegaAbsolute;
            for (int j = 0; j < om.Length; j++)
            {
                if (!(om[j] > 0)) continue;
                double p = r.Input.Ax[j].Magnitude * r.Input.Ax[j].Magnitude, m = Filter(om[j]).Magnitude;
                num += p * m * m; den += p;
            }
            Assert.Close(num / den, r.Output.TotalEnergyJ() / r0.Output.TotalEnergyJ(), 1e-7, 0, "radial energy transmission");
        }

        [Test(Reference = "electron trapping alone: rho_e = rho0 e^-t/tau while the holes stay", Tolerance = "1e-8")]
        public void ElectronTrapping_LeavesTheHoles()
        {
            int n = 2001; double window = 500e-15, rho0 = 1e25, tau = 100e-15;
            var p = new PlasmaResponse { InitialDensityM3 = rho0, Holes = true, ElectronTrappingTimeS = tau, Avalanche = false, Integrator = RateIntegrator.Rk4 };
            var t = new double[n]; for (int i = 0; i < n; i++) t[i] = i * window / (n - 1);
            var rho = new double[n]; var extras = new PlasmaExtras { RhoHole = new double[n] };
            p.HistoryWithPopulations(new ResponseContext { T = t, Intensity = new double[n], Omega0 = W(800e-9), N0 = 1 }, rho, new double[n], null, null, null, extras);
            Assert.Close(rho0 * Math.Exp(-window / tau), rho[n - 1], 1e-8, 0, "electrons");
            Assert.Close(rho0, extras.RhoHole[n - 1], 1e-8, 0, "holes");
        }

        [Test(Reference = "regression: without holes the new keys' defaults are the model before them; a zero added plasma index changes nothing with holes", Tolerance = "bit identical; 1e-12")]
        public void Off_IsBitIdentical()
        {
            var a = Plasma(null); var b = Plasma(O("holes", false, "drudeMassRatio", 1.0, "electronTemperature", false));
            for (int i = 0; i < a.Output.Grid.N; i++) Assert.True(a.Output.Ax[i] == b.Output.Ax[i], "field at " + i);
            Assert.True(!b.Records[0].Values.ContainsKey("peakHoleDensityM3"), "no hole value");
            var keys = O("holes", true, "holeMassRatio", 1.0, "holeCollisionTimeS", 3e-15);
            var ruled = O(); foreach (var kv in keys) ruled.Set(kv.Key, kv.Value);
            var plain = Plasma(keys);
            var withRule = Ruled(ruled, "plasmaIndex", "0 * rho_h", "add");
            Assert.Less(Difference(plain, withRule), 1e-12, "zero rule");
        }

        private static RunResult Ruled(JsonObject keys, string property, string expr, string mode)
        {
            var ion = O("model", "mpi", "sigmaK", 0.0, "photons", 6, "bandGapEv", 9.0, "neutralDensityM3", 2e28, "electronDensityM3", 1e25, "collisionTimeS", 1e-15, "recombinationTimeS", 1e30, "avalanche", false, "skipNegligible", false);
            foreach (var kv in keys) ion.Set(kv.Key, kv.Value);
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, 1.45)),
                "overrides", A(O("target", "element:cell", "property", property, "mode", mode, "model", expr)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "m", "lengthM", 1e-4, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", ion)));
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false), "stepper", O("tolerance", 1e-11));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 10e-15, "energyJ", 1e-9));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        [Test]
        public void Errors_HoleMassMissing_ReducedMassWithHoles_CrystalAndDevice()
        {
            void Refused(Action run, string word)
            {
                try { run(); }
                catch (Exception ex) { Assert.True(ex.Message.Contains(word), "message names " + word + ": " + ex.Message); return; }
                Assert.True(false, "refused: " + word);
            }
            Refused(() => Plasma(O("holes", true)), "holeMassRatio");
            Refused(() => Plasma(O("holes", true, "holeMassRatio", 1.0, "drudeMassRatio", 0.5)), "drudeMassRatio");
            Refused(() => Plasma(O("holeMassRatio", 1.0)), "needs ionization.holes");
            Refused(() => Plasma(O("holes", true, "holeMassRatio", 1.0, "integrator", "exponential")), "rk4");
            Refused(() => Plasma(O("holes", true, "holeMassRatio", 1.0, "attachmentRatePerS", 1e7)), "attachment");
            var crystal = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-4, "cut", O("thetaDeg", 29.2, "phiDeg", 0), "interaction", O("process", "shg", "type", "I"),
                "overlap", O("model", "planeWave", "radiusM", 1e-4), "ionization", O("holes", true, "holeMassRatio", 1.0), "output", "sh");
            Refused(() => Go(Sys(crystal), Spec(Gauss(800e-9, 50e-15, 1e-9))), "bulk elements");
            Assert.True(new PlasmaResponse { Holes = true }.DeviceReason.Contains("holes"), "device");
            Assert.True(new PlasmaResponse { Holes = true }.SpatialDeviceReason == null, "the spatial device kernels have the holes");
        }
    }
}
