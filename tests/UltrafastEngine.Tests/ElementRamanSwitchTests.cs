// ElementRamanSwitchTests.cs -- the element key "raman": false (or "none") on bulk-type elements (Engine/Compiler.cs, the nonlinear medium):
// the element takes all of n2 as instantaneous, with no delayed response (the material's Raman kernel and the rotational Raman of a gas),
// exactly as the run-level switch physics.raman false does for every element.
using System;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear propagation")]
    public sealed class ElementRamanSwitchTests
    {
        /// <summary>One bulk element of <paramref name="material"/>: a built-in name, or "m" defined by <paramref name="definition"/>.</summary>
        private static RunResult Run(string material, JsonObject definition, double lengthM, JsonValue elementRaman, bool physicsRaman)
        {
            var el = O("id", "x", "type", "bulk", "material", material, "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", 1e-8));
            if (elementRaman != null) el.Set("raman", elementRaman);
            var sys = O("format", "ultrafast-system", "version", 2, "name", "raman");
            if (definition != null) sys.Set("materials", O("m", definition));
            sys.Set("elements", A(el));
            return Go(SystemDescription.FromJson(sys), Spec(Gauss(800e-9, 50e-15, 2e-6), O("physics", O("raman", physicsRaman, "selfSteepening", true), "grid", O("n", 2048, "windowS", 2e-12), "compute", O("backend", "cpu"))));
        }

        private static void Same(RunResult want, RunResult got, string what)
        {
            for (int i = 0; i < want.Output.Grid.N; i++) Assert.True(want.Output.Ax[i] == got.Output.Ax[i], what + ": field at bin " + i);
        }

        [Test(Reference = "definition: the element's raman false (or \"none\") equals the run's physics.raman false for that element, a material Raman kernel (fused silica) and a gas's rotational Raman (nitrogen) alike", Tolerance = "bit identical")]
        public void ElementRamanFalse_IsTheRunLevelSwitch()
        {
            var nitrogen = O("gas", O("species", "N2", "pressureBar", 1.0));
            foreach (var (material, definition, length, name) in new[] { ("FusedSilica", (JsonObject)null, 5e-3, "fused silica"), ("m", nitrogen, 0.5, "nitrogen") })
            {
                var off = Run(material, definition, length, null, false);
                var on = Run(material, definition, length, null, true);
                double diff = 0;
                for (int i = 0; i < on.Output.Grid.N; i++) diff = Math.Max(diff, (on.Output.Ax[i] - off.Output.Ax[i]).Magnitude);
                Assert.Greater(diff, 0.0, name + ": the Raman response changes this case");
                Same(off, Run(material, definition, length, false, true), name + ", raman false");
                Same(off, Run(material, definition, length, "none", true), name + ", raman \"none\"");
            }
        }
    }
}
