// OverrideModeExtendedTests.cs -- override modes beyond the real index and the attenuation (Models/Modifiers.cs,
// docs/reference/models.md#modes): the complex index (exprIm, k_engine; Beer-Lambert), scalar n2 in add / transform mode (B-integral
// ratio), position-dependent fields in add / transform mode (identity, 1-D absorption), the Raman response in add mode (unit-integral
// kernel) and the errors of unsupported mode / model combinations.

using System;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: complex index, n2, field profiles and Raman in add / transform mode")]
    public class OverrideModeExtendedTests
    {
        private const double Cl = 299792458.0;

        private static SystemDescription Bulk(JsonObject materials, string material, double lengthM, JsonObject extraElementKeys = null)
        {
            var el = O("id", "b", "type", "bulk", "material", material, "lengthM", lengthM);
            if (extraElementKeys != null) foreach (var kv in extraElementKeys) el.Set(kv.Key, kv.Value);
            return SystemDescription.FromJson(O("format", "ultrafast-system", "materials", materials ?? O(), "elements", A(el)));
        }

        private static RunSpec Linear(JsonArray overrides = null)
        {
            var extra = O("physics", O("nonlinear", false));
            if (overrides != null) extra.Set("overrides", overrides);
            return Spec(Gauss(800e-9, 30e-15, 1e-9), extra);
        }

        private static JsonObject Rule(string target, string property, string mode, JsonValue model) => O("target", target, "property", property, "mode", mode, "model", model);

        /// <summary>Largest relative deviation of |A_out|^2 / |A_in|^2 from exp(-4 pi k(lambda) L / lambda) over the samples above 1e-6 of the
        /// spectral peak.</summary>
        private static double BeerLambertDeviation(Results.RunResult r, Func<double, double> k, double L)
        {
            var w = r.Input.Grid.OmegaAbsolute; double peak = r.Input.Ax.Max(a => a.Magnitude * a.Magnitude), worst = 0; int used = 0;
            for (int i = 0; i < w.Length; i++)
            {
                double pin = r.Input.Ax[i].Magnitude * r.Input.Ax[i].Magnitude;
                if (pin < 1e-6 * peak) continue;
                double lam = 2 * Math.PI * Cl / w[i];
                double expect = Math.Exp(-4 * Math.PI * k(lam) * L / lam), got = r.Output.Ax[i].Magnitude * r.Output.Ax[i].Magnitude / pin;
                worst = Math.Max(worst, Math.Abs(got / expect - 1)); used++;
            }
            Assert.True(used > 20, "enough spectral samples: " + used);
            return worst;
        }

        [Test(Reference = "Beer-Lambert for a complex index n + i k: |t(omega)|^2 = exp(-4 pi k L / lambda), alpha = 2 omega k / c", Tolerance = "1e-12 per spectral sample")]
        public void ComplexIndex_ExprIm_GivesBeerLambert_InReplaceAddAndTransform()
        {
            const double k0 = 1e-6, L = 5e-3;
            // replace: the material's index is the complex expression; it becomes the material's absorption as well
            var mats = O("c", O("index", O("kind", "expression", "expr", "1.45", "exprIm", "1e-6")), "clear", O("index", 1.45), "lossy", O("index", 1.45, "attenuation", 3.0));
            var rep = Go(Bulk(mats, "c", L), Linear());
            Assert.True(rep.Compiled.Materials["c"].Index is ComplexExpressionIndex && rep.Compiled.Materials["c"].Attenuation is ComplexExpressionIndex, "the complex index is the material's attenuation too");
            Assert.Close(0, BeerLambertDeviation(rep, _ => k0, L), 0, 1e-12, "replace: exprIm = k0");
            // add: exprIm adds k0 to the material's k (0 here); expr absent leaves n unchanged
            var add = Go(Bulk(mats, "clear", L), Linear(A(Rule("material:clear", "index", "add", O("kind", "expression", "exprIm", "1e-6")))));
            Assert.Close(0, BeerLambertDeviation(add, _ => k0, L), 0, 1e-12, "add: k = 0 + k0");
            Assert.True(add.Compiled.Materials["clear"].Attenuation is ModifiedIndex, "the modified complex index is the material's attenuation");
            // transform: k = k_engine + k0 on a material that already absorbs 3 /m (k_engine = 3 c / (2 omega) = 3 lambda / (4 pi))
            var tr = Go(Bulk(mats, "lossy", L), Linear(A(Rule("material:lossy", "index", "transform", O("kind", "expression", "expr", "n_engine", "exprIm", "k_engine + 1e-6")))));
            Assert.Close(0, BeerLambertDeviation(tr, lam => k0 + 3 * lam / (4 * Math.PI), L), 0, 1e-12, "transform: k = k_engine + k0");
            // a real return leaves k unchanged: transform of n only on the complex material keeps exp(-4 pi k0 L / lambda)
            var real = Go(Bulk(mats, "c", L), Linear(A(Rule("material:c", "index", "transform", "base"))));
            Assert.Close(0, BeerLambertDeviation(real, _ => k0, L), 0, 1e-12, "transform of n only keeps k");
            // provenance of the attenuation names the rule
            var p = add.Compiled.Provenance.Entries.First(e => e.Target == "material:clear" && e.Property == "attenuation");
            Assert.True(p.Source == ModelSource.RunOverride && p.Value.Contains("i \"1e-6\""), "attenuation provenance: " + p.Value);
        }

        // Fixed RK4IP steps (B / step below 0.01 rad): the amplitude error of RK4 on pure SPM is of order (phase per step)^6 per step, far
        // below 1e-12. The adaptive ERK4(3) stepper (tolerance 1e-6) takes different steps for different n2, and its amplitude error moves
        // the ratio by about 3e-8 here: a solver tolerance, not the override. The grid is fixed too: the automatic grid widens with the
        // spectral broadening, so it differs between n2 values (1.6e-12 in the ratio). B is kept near 0.1 rad: at B = 0.9 rad (energy
        // 5e-7 J) the ratio is off by about 2e-12 even with fixed steps and grid, the same for the override and for a material written with
        // n2 + dn2: the reported B of fixed RK4IP steps on pure SPM is high by phi^4 / 48 (phi = B / steps, the Simpson mid-step rate of
        // BIntegralStep), which is not the same for the two n2 (N2_AddAtLargerB_RatioMissIsTheClosedFormBiasOfTheStepper pins it).
        private static Results.RunResult Spm(JsonArray overrides, double n2 = 2.5e-20, double energyJ = 5e-8)
        {
            var sys = Bulk(O("flat", FlatMaterial(n2)), "flat", 0.01, O("beam", O("kind", "constant", "areaM2", 1e-8)));
            return Go(sys, Spec(Gauss(800e-9, 100e-15, energyJ), O("physics", O("raman", false, "selfSteepening", false), "stepper", O("method", "rk4ip", "steps", 400), "grid", O("auto", false, "n", 4096, "windowS", 4e-12), "overrides", overrides ?? A())));
        }

        [Test(Reference = "B = (omega0 / c) n2 I L for pure SPM without dispersion: linear in n2, so B(n2 + dn2) / B(n2) = (n2 + dn2) / n2", Tolerance = "1e-12")]
        public void N2_AddAndTransform_ScaleTheBIntegral()
        {
            const double n2 = 2.5e-20, dn2 = 1e-20;
            double b0 = Spm(null).Records[0].BIntegralRad;
            Assert.True(b0 > 0.05 && b0 < 5, "a B-integral of order 0.1: " + b0);
            var mat = Spm(A(O("target", "material:flat", "property", "n2", "mode", "add", "value", dn2)));
            Assert.Equal(Spm(null, n2 + dn2).Records[0].BIntegralRad, mat.Records[0].BIntegralRad, "material n2 add = a material written with n2 + dn2, bit for bit");
            Assert.Close((n2 + dn2) / n2, mat.Records[0].BIntegralRad / b0, 1e-12, 0, "material n2 add: B ratio");
            var el = Spm(A(Rule("element:b", "n2", "add", O("kind", "expression", "expr", "1e-20"))));
            Assert.Close((n2 + dn2) / n2, el.Records[0].BIntegralRad / b0, 1e-12, 0, "element n2 add (expression): B ratio");
            // transform with the carrier: lambda0 = 800 nm here, so base*lambda0/800e-9 is the identity and base*2*omega0/omega0 doubles
            var id = Spm(A(Rule("element:b", "n2", "transform", "base*lambda0/800e-9")));
            Assert.Close(1, id.Records[0].BIntegralRad / b0, 1e-12, 0, "transform base*lambda0/800e-9 at 800 nm");
            var two = Spm(A(Rule("material:flat", "n2", "transform", "base*2*omega0/omega0"), Rule("element:b", "n2", "add", 1e-20)));
            Assert.Close((2 * n2 + dn2) / n2, two.Records[0].BIntegralRad / b0, 1e-12, 0, "material transform, then element add");
            var pe = two.Compiled.Provenance.Entries.First(e => e.Target == "element:b" && e.Property == "n2");
            Assert.True(pe.Source == ModelSource.RunOverride && pe.Value.Contains("add 1E-20"), "element n2 provenance: " + pe.Value);
            Assert.Equal(2, two.Compiled.Warnings.Count(w => w.StartsWith("User override active:") && w.Contains("/ n2 (")), "one warning per n2 rule");
        }

        [Test(Reference = "B linear in n2 for pure SPM, and the closed-form bias of the fixed RK4IP stepper's reported B (BIntegralQuadratureTests.FixedRk4ipSpmBias, phi^4 / 48 to leading order): B_add / B = ((n2 + dn2) / n2) (1 + bias(B_add)) / (1 + bias(B))", Tolerance = "2e-13 absolute on the ratio (the miss from (n2 + dn2) / n2 is about 2e-12 at B = 0.9 rad in 400 steps)")]
        public void N2_AddAtLargerB_RatioMissIsTheClosedFormBiasOfTheStepper()
        {
            const double n2 = 2.5e-20, dn2 = 1e-20;
            double b = Spm(null, n2, 5e-7).Records[0].BIntegralRad, bAdd = Spm(A(O("target", "material:flat", "property", "n2", "mode", "add", "value", dn2)), n2, 5e-7).Records[0].BIntegralRad;
            double plain = (n2 + dn2) / n2, ratio = bAdd / b;
            // the true B of each run: the reported value without its bias (the bias of B depends on B only, so solve b_true (1 + bias(b_true)) = b by iteration)
            double True(double rep) { double x = rep; for (int i = 0; i < 4; i++) x = rep / (1 + BIntegralQuadratureTests.FixedRk4ipSpmBias(x, 400)); return x; }
            double expected = plain * (1 + BIntegralQuadratureTests.FixedRk4ipSpmBias(True(bAdd), 400)) / (1 + BIntegralQuadratureTests.FixedRk4ipSpmBias(True(b), 400));
            Console.WriteLine("  B = " + b.ToString("G6") + " and " + bAdd.ToString("G6") + " rad: ratio - (n2 + dn2) / n2 = " + (ratio - plain).ToString("G3") + ", closed-form bias " + (expected - plain).ToString("G3"));
            Assert.True(b > 0.5 && b < 1.5, "B near 0.9 rad: " + b);
            Assert.Close(expected, ratio, 0, 2e-13, "B ratio with the stepper's closed-form bias");
        }

        private static JsonObject Rod(bool withProfiles)
        {
            var el = O("id", "rod", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "beam", O("kind", "gaussian", "w0M", 0.5e-3, "wavelengthM", 800e-9),
                "transverse", O("model", "radial", "points", 48, "radiusM", 2.5e-3));
            if (withProfiles)
            {
                el.Set("indexProfile", "-1e-5*(r/1e-3)^2");
                el.Set("absorptionProfile", O("kind", "gaussian", "amplitude", 10.0, "radiusM", 1e-3));
                el.Set("n2Scale", "1 + 0.5*exp(-(r/1e-3)^2)");
            }
            return el;
        }

        [Test(Category = "spatial", Reference = "identity: transform \"base\" on indexProfile, absorptionProfile and n2Scale returns the element's own profiles", Tolerance = "1e-15 of the peak field")]
        public void FieldTransform_WithBaseIdentity_EqualsNoOverride_InASpatialRun()
        {
            var sys = Sys(Rod(true));
            var spec = new Func<JsonArray, RunSpec>(ov => Spec(Gauss(800e-9, 100e-15, 2e-5), O("overrides", ov)));
            var none = Go(sys, spec(A()));
            var ident = Go(sys, spec(A(Rule("element:rod", "indexProfile", "transform", "base"), Rule("element:rod", "absorptionProfile", "transform", "base"), Rule("element:rod", "n2Scale", "transform", "base"))));
            double peak = none.Output.Ax.Max(z => z.Magnitude), d = 0;
            for (int i = 0; i < none.Output.Ax.Length; i++) d = Math.Max(d, (none.Output.Ax[i] - ident.Output.Ax[i]).Magnitude);
            Assert.Close(0, d, 0, 1e-15 * peak, "transform base = no override");
            Assert.True(none.Records[0].BIntegralRad > 0.1, "the run is nonlinear: B = " + none.Records[0].BIntegralRad);
            Assert.Equal(3, ident.Compiled.Warnings.Count(w => w.StartsWith("User override active: element:rod")), "one warning per field rule");
        }

        [Test(Reference = "Beer-Lambert exp(-alpha L) for a uniform added absorption (base 0)", Tolerance = "1e-12")]
        public void FieldAdd_OnAnElementWithoutProfile_StartsFromTheNeutralValue()
        {
            const double L = 0.01;
            var sys = Sys(O("id", "w", "type", "bulk", "material", "FusedSilica", "lengthM", L, "nonlinear", false));
            var r = Go(sys, Linear(A(Rule("element:w", "absorptionProfile", "add", 3.0), Rule("element:w", "absorptionProfile", "transform", "base*2"))));
            Assert.Close(Math.Exp(-6 * L), r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ(), 1e-12, 0, "alpha = (0 + 3) * 2 = 6 /m");
            var p = r.Compiled.Provenance.Entries.First(e => e.Target == "element:w" && e.Property == "absorptionProfile");
            Assert.True(p.Value.StartsWith("constant 0 + add constant 3 + transform expression \"base*2\""), "provenance: " + p.Value);
        }

        [Test(Reference = "kernel normalisation: every Raman kernel has unit integral on the grid; add gives the sum of the parts weighted by their integrals (see RamanAdd_WeightsTheKernelsByTheirIntegral)", Tolerance = "1e-12")]
        public void RamanAdd_GivesAUnitIntegralKernel()
        {
            var add = O("kind", "dampedOscillator", "tau1S", 30e-15, "tau2S", 100e-15);
            var c = Compiler.Compile(Sys(O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-8))),
                Spec(Gauss(800e-9, 100e-15, 1e-7), O("overrides", A(Rule("material:FusedSilica", "raman", "add", add)))));
            var mod = c.Materials["FusedSilica"].Raman as ModifiedDelayedResponse;
            Assert.True(mod != null, "the material's Raman response is a ModifiedDelayedResponse");
            var baseResp = MaterialLibrary.BuiltIn("FusedSilica").Raman;
            var extra = new DampedOscillatorResponse(30e-15, 100e-15);
            var grid = UltrafastEngine.Pulses.FrequencyGrid.Create(4096, 1e-15, W(800e-9));
            var k = EnvelopeProblem.ResponseKernel(mod, grid);
            var kb = EnvelopeProblem.ResponseKernel(baseResp, grid);
            var ka = EnvelopeProblem.ResponseKernel(extra, grid);
            Assert.Close(1.0, k.Sum() * grid.DTime, 1e-12, 0, "unit integral");
            Assert.Close(MaterialLibrary.BuiltIn("FusedSilica").RamanFraction, c.Elements[0].Nonlinear.Medium.RamanFraction, 1e-15, 0, "fR stays the material's");
            Assert.True(c.Warnings.Any(w => w.StartsWith("User override active: material:FusedSilica / raman (add")), "warning");
            // the element form, and a run through the planner (logarithmic time axis) and the propagation
            var r = Go(Sys(O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-8))),
                Spec(Gauss(800e-9, 100e-15, 1e-7), O("overrides", A(Rule("element:p", "raman", "add", add)))));
            Assert.True(r.Compiled.Elements[0].Nonlinear.Medium.Raman is ModifiedDelayedResponse && r.Records[0].BIntegralRad > 0 && !double.IsNaN(r.Output.TotalEnergyJ()), "element raman add runs");
        }

        private sealed class FixedResponse : IDelayedResponse
        {
            private readonly Func<double, double> _h;
            public FixedResponse(string name, Func<double, double> h) { Description = name; _h = h; }
            public string Description { get; }
            public double[] Evaluate(double[] t) => t.Select(x => x < 0 ? 0 : _h(x)).ToArray();
        }

        [Test(Reference = "Adding kernels adds their integrals: h = (S_a h_a/S_a + S_b h_b/S_b) / (S_a + S_b); a part with a tenth of the integral enters with a tenth of the weight; an explicit weight replaces the part's own integral", Tolerance = "1e-12 per sample, 1e-15 on the anisotropic fraction")]
        public void RamanAdd_WeightsTheKernelsByTheirIntegral()
        {
            var t = Enumerable.Range(0, 2048).Select(i => i * 1e-15).ToArray();
            double dt = 1e-15;
            var big = new FixedResponse("big", x => 9.0 * Math.Exp(-x / 50e-15));      // integral 9 * 50 fs
            var small = new FixedResponse("small", x => 1.0 * Math.Exp(-x / 200e-15)); // integral 200 fs
            double sb = big.Evaluate(t).Sum() * dt, ss = small.Evaluate(t).Sum() * dt;
            Assert.True(Math.Abs(sb / ss - 1) > 0.5, "unequal integrals: " + sb / ss);
            var mod = new ModifiedDelayedResponse(big, new IDelayedResponse[] { small });
            var h = mod.Evaluate(t); var hb = big.Evaluate(t); var hs = small.Evaluate(t);
            Assert.Close(1.0, h.Sum() * dt, 1e-12, 0, "unit integral");
            for (int i = 0; i < t.Length; i++)
                Assert.Close((hb[i] + hs[i]) / (sb + ss), h[i] / 1.0, 0, 1e-12 * hb[0] / (sb + ss), "integral weights at sample " + i);
            // the sum of the raw kernels is the unit-integral mean weighted by S: h = (h_b + h_s) / (S_b + S_s) up to the common scale
            // an explicit weight is the part's share relative to the integrals of the others
            double w = 3 * sb;
            var weighted = new ModifiedDelayedResponse(big, new IDelayedResponse[] { small }, new[] { w });
            var hw = weighted.Evaluate(t);
            for (int i = 0; i < t.Length; i++)
                Assert.Close((sb * hb[i] / sb + w * hs[i] / ss) / (sb + w), hw[i], 0, 1e-12 * hb[0] / sb, "explicit weight at sample " + i);
            Assert.Close(1.0, hw.Sum() * dt, 1e-12, 0, "unit integral with a weight");
            // anisotropic fraction: the weighted mean of the parts' own
            var v = new ModifiedDelayedResponse(MaterialLibrary.BuiltIn("FusedSilica").Raman, new IDelayedResponse[] { new DampedOscillatorResponse(30e-15, 100e-15) }, new[] { 1.0 });
            double fb = (MaterialLibrary.BuiltIn("FusedSilica").Raman as IVectorDelayedResponse)?.AnisotropicFraction ?? 0;
            Assert.True(v.AnisotropicFraction > 0 && v.AnisotropicFraction < fb, "anisotropic fraction lies between 0 and the base's: " + v.AnisotropicFraction);
            // an integral that is not positive is an error that names the part
            var neg = new FixedResponse("negative", x => -Math.Exp(-x / 50e-15));
            string msg = null;
            try { new ModifiedDelayedResponse(big, new IDelayedResponse[] { neg }).Evaluate(t); } catch (ModelException ex) { msg = ex.Message; }
            Assert.True(msg != null && msg.Contains("negative") && msg.Contains("not positive"), "integral <= 0 is an error: " + msg);
            // the rule key: only for raman add, positive
            Assert.Throws<JsonException>(() => OverrideRule.FromJson(O("target", "material:x", "property", "n2", "mode", "add", "value", 1.0, "weight", 2.0), ModelSource.RunOverride, "test"), "weight only on raman add");
        }

        [Test]
        public void UnsupportedModeOrModel_IsAnErrorThatSaysWhatWorks()
        {
            string Message(JsonObject rule, string material = "FusedSilica")
            {
                try { Compiler.Compile(Bulk(O("lossy", O("index", 1.45, "attenuation", 1.0)), material, 1e-3, O("beam", O("kind", "constant", "areaM2", 1e-8))), Spec(Gauss(800e-9, 100e-15, 1e-9), O("overrides", A(rule)))); }
                catch (ModelException ex) { return ex.Message; }
                catch (JsonException ex) { return ex.Message; }
                return null;
            }
            var m = Message(Rule("material:FusedSilica", "raman", "transform", "base"));
            Assert.True(m != null && m.Contains("not supported for raman") && m.Contains("Supported modes: replace, add."), "raman transform: " + m);
            m = Message(O("target", "element:b", "property", "enabled", "mode", "add", "value", true));
            Assert.True(m != null && m.Contains("Properties with add / transform:"), "enabled add: " + m);
            m = Message(O("target", "material:FusedSilica", "property", "n2", "mode", "transform", "value", 1e-20));
            Assert.True(m != null && m.Contains("mode transform on n2 needs an expression of base, omega0 and lambda0"), "n2 transform with a number: " + m);
            m = Message(Rule("element:b", "n2", "add", O("kind", "table", "wavelengthsM", new[] { 7e-7, 9e-7 }, "n", new[] { 1e-20, 1e-20 })));
            Assert.True(m != null && m.Contains("mode add on n2 takes a number or an expression"), "n2 add with a table: " + m);
            m = Message(Rule("element:b", "n2", "transform", "base*lambda"));
            Assert.True(m != null && m.Contains("lambda0") && m.Contains("omega0"), "n2 expression with an unknown name lists the variables: " + m);
            m = Message(Rule("element:b", "indexProfile", "transform", O("kind", "constant", "value", 1e-5)));
            Assert.True(m != null && m.Contains("needs an expression of base, x, y, z, r and theta"), "field transform with a constant: " + m);
            m = Message(Rule("element:b", "n2Scale", "transform", "base*k_engine"));
            Assert.True(m != null && m.Contains("theta"), "field expression with an unknown name lists the variables: " + m);
            m = Message(Rule("material:lossy", "attenuation", "add", O("kind", "expression", "expr", "1", "exprIm", "1")), "lossy");
            Assert.True(m != null && m.Contains("\"exprIm\" belongs to an index override"), "exprIm on an attenuation: " + m);
            m = Message(Rule("material:FusedSilica", "raman", "add", O("kind", "none")));
            Assert.True(m != null && m.Contains("mode add on raman needs a delayed-response model"), "raman add none: " + m);
            m = Message(Rule("material:FusedSilica", "index", "transform", O("kind", "expression", "exprIm", "k_engine + n_engine + oops")));
            Assert.True(m != null && m.Contains("k_engine"), "index expression with an unknown name lists k_engine: " + m);
        }
    }
}
