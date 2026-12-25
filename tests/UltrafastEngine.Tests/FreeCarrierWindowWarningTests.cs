// FreeCarrierWindowWarningTests.cs -- the warning of the frequency-resolved Drude term without a collision time on a long time window
// (fitting plugin, plugins/fitting/src/NonlinearOperators.cs, ThinLayer.RunFreeCarriers; docs/plugins/fitting.md#nonlinear-operators).
// With frequencyResolved on and no collisionTimeS the explicit stepper needs steps in proportion to the window and can end with a NaN density.
// The warning changes no number: runs with and without it are compared bit for bit.
using System;
using System.Linq;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Fitting plugin: free-carrier long-window warning")]
    public class FreeCarrierWindowWarningTests
    {
        private const double Lam = 1030e-9, Area = 1e-8;

        private static JsonObject Tr(params JsonObject[] ops) { var o = O("id", "cell", "type", "transform"); o.Set("operators", new JsonArray(ops)); return o; }
        private static JsonObject Op(bool resolved, double tau, double sigma = 1e-37)
        {
            var o = O("kind", "freeCarriers", "order", 3, "sigmaK", sigma, "leffM", 1e-6, "neutralDensityM3", 2e28, "areaM2", Area, "frequencyResolved", resolved);
            if (tau > 0) o.Set("collisionTimeS", tau);
            return o;
        }
        private static RunSpec Spc(int n, double windowS) =>
            Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", 1e7),
                 O("grid", O("auto", false, "n", n, "windowS", windowS), "physics", O("selfSteepening", false, "raman", false)));
        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        private static bool Warned(RunResult r) => r.Warnings.Any(w => w.Contains("frequencyResolved is on, no collisionTimeS"));

        [Test(Category = "transform", Reference = "behaviour: the warning is issued for frequencyResolved on, no collisionTimeS and a window above 10 ps, and for no other combination")]
        public void LongWindowWarning_FiresOnlyForResolvedDrudeWithoutCollisionTimeOnALongWindow()
        {
            var on12 = Go(Sys(Tr(Op(true, 0))), Spc(8192, 12e-12));
            Assert.True(Warned(on12), "on, no collision time, 12 ps: " + string.Join(" | ", on12.Warnings));
            var w = on12.Warnings.First(x => x.Contains("collisionTimeS"));
            Assert.True(w.Contains("'cell'") && w.Contains("freeCarriers") && w.Contains("1e-15 s") && w.Contains("tolerance not met") && w.Contains("frequencyResolved to false"), "names the element, the cause and the fixes: " + w);
            Assert.Equal(1, on12.Warnings.Count(x => x.Contains("frequencyResolved is on, no collisionTimeS")), "once per compile");
            Assert.True(!Warned(Go(Sys(Tr(Op(true, 1e-15))), Spc(8192, 12e-12))), "collision time 1e-15 s: no warning");
            Assert.True(!Warned(Go(Sys(Tr(Op(false, 0))), Spc(8192, 12e-12))), "key off: no warning");
            Assert.True(!Warned(Go(Sys(Tr(Op(true, 0))), Spc(4096, 6e-12))), "6 ps: no warning");
        }

        [Test(Category = "transform", Reference = "behaviour: two identical operators in one run give one warning", Tolerance = "count")]
        public void LongWindowWarning_IsStatedOnceForIdenticalCopies()
        {
            var r = Go(Sys(Tr(Op(true, 0)), Tr(Op(true, 0))), Spc(8192, 12e-12));
            Assert.Equal(1, r.Warnings.Count(x => x.Contains("frequencyResolved is on, no collisionTimeS")), "one warning for two copies");
        }

        [Test(Category = "transform", Reference = "identity: the warning path changes no number", Tolerance = "bit for bit")]
        public void LongWindowWarning_ChangesNoNumber()
        {
            RunResult Once(bool skip)
            {
                ThinLayer.SkipLongWindowWarning = skip;
                try { return Go(Sys(Tr(Op(true, 0))), Spc(8192, 12e-12)); } finally { ThinLayer.SkipLongWindowWarning = false; }
            }
            var with = Once(false); var without = Once(true);
            Assert.True(Warned(with) && !Warned(without), "the hook switches the warning only");
            Assert.Equal(without.Output.TotalEnergyJ(), with.Output.TotalEnergyJ(), "output energy");
            Assert.Equal(without.Records[0].Values["peakCarrierDensityM3"], with.Records[0].Values["peakCarrierDensityM3"], "peak density");
            for (int i = 0; i < with.Output.Ax.Length; i++) Assert.True(with.Output.Ax[i] == without.Output.Ax[i], "field sample " + i);
        }

        [Test(Category = "transform", Reference = "behaviour: a run that ends with a non-finite density from this path names the key and the fix; the same run with a collision time is finite and warns of nothing")]
        public void NonFiniteDensity_NamesTheKeyAndTheFix()
        {
            var r = Go(Sys(Tr(Op(true, 0, 3e-34))), Spc(65536, 96e-12));
            Assert.True(!IsFinite(r.Records[0].Values["peakCarrierDensityM3"]), "the case ends in a non-finite density");
            Assert.True(r.Warnings.Any(w => w.Contains("not finite") && w.Contains("collisionTimeS") && w.Contains("frequencyResolved") && w.Contains("1e-15 s")), "warning: " + string.Join(" | ", r.Warnings));
            var ok = Go(Sys(Tr(Op(true, 1e-15, 3e-34))), Spc(65536, 96e-12));
            Assert.True(IsFinite(ok.Records[0].Values["peakCarrierDensityM3"]), "with collisionTimeS the density is finite");
            Assert.True(!ok.Warnings.Any(w => w.Contains("not finite") || w.Contains("frequencyResolved is on, no collisionTimeS")), "no warning with a collision time");
        }
    }
}
