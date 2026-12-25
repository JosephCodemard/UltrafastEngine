// HigherOrderKerrTests.cs -- the built-in n4, n6 and saturating Kerr terms (docs/reference/nonlinear.md#higher-order-and-saturating-kerr):
// closed-form phases of flat-top and CW light in the envelope, carrier-resolved and spatial models, the circular-light factors 2/5 and 8/35,
// the agreement of the real-field and envelope operators, the B-integral, the keys and overrides and the device refusal.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear propagation")]
    public class HigherOrderKerrTests
    {
        private const double N2v = 3e-20, N4v = -2e-37, N6v = 6e-54, Area = 1e-8, L = 1e-5, Lam = 800e-9;
        private static double K0 => 2 * Math.PI / Lam;
        private static double Wrap(double x) => Math.Atan2(Math.Sin(x), Math.Cos(x));

        /// <summary>An 8th-order super-Gaussian flat-top pulse through a dispersion-free plate (constant index), no self-steepening or Raman.</summary>
        private static RunResult Plate(JsonObject elementKeys, double energyJ, JsonObject materialKeys = null, string polarization = null,
            string fieldMode = null, double fieldHarmonic = 0, JsonArray overrides = null, JsonObject transverse = null, double n2 = N2v, double lengthM = L)
        {
            var mat = FlatMaterial(n2, 1.45);
            if (materialKeys != null) foreach (var kv in materialKeys) mat.Set(kv.Key, kv.Value);
            var el = O("id", "plate", "type", "bulk", "material", "m", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", Area));
            if (elementKeys != null) foreach (var kv in elementKeys) el.Set(kv.Key, kv.Value);
            if (transverse != null) el.Set("transverse", transverse);
            var o = O("format", "ultrafast-system", "version", 2, "name", "higherkerr", "materials", O("m", mat));
            o.Set("elements", A(el));
            var pulse = O("shape", "superGaussian", "order", 8, "centerWavelengthM", Lam, "durationFwhmS", 200e-15, "energyJ", energyJ);
            if (polarization != null) pulse.Set("polarization", polarization);
            var physics = O("selfSteepening", false, "raman", false);
            if (fieldMode != null) physics.Set("fieldMode", fieldMode);
            if (fieldHarmonic > 0) physics.Set("fieldHarmonic", fieldHarmonic);
            var extra = O("physics", physics, "compute", O("backend", "cpu"));
            if (overrides != null) extra.Set("overrides", overrides);
            return Go(SystemDescription.FromJson(o), Spec(pulse, extra));
        }

        private static int Centre(RunResult r)
        {
            var t = r.Output.Grid.Time;
            return Enumerable.Range(0, t.Length).OrderBy(i => Math.Abs(t[i])).First();
        }

        /// <summary>Peak input intensity (W/m^2, both components) at the centre of the flat top.</summary>
        private static double InputIntensity(RunResult r)
        {
            var ax = r.Input.TemporalAx(); var ay = r.Input.TemporalAy(); var t = r.Input.Grid.Time;
            int k = Enumerable.Range(0, t.Length).OrderBy(i => Math.Abs(t[i])).First();
            return (ax[k].Magnitude * ax[k].Magnitude + ay[k].Magnitude * ay[k].Magnitude) / Area;
        }

        private const double Low = 1e-14, High = 1e-4;

        private static double PhaseX(JsonObject keys, double energyJ, JsonObject matKeys = null, string fieldMode = null, double fieldHarmonic = 0,
            JsonArray overrides = null, string polarization = null, double lengthM = L)
        {
            var r = Plate(keys, energyJ, matKeys, polarization, fieldMode, fieldHarmonic, overrides, lengthM: lengthM);
            return r.Output.TemporalAx()[Centre(r)].Phase;
        }

        /// <summary>Kerr phase at the centre: the phase at the pulse energy minus the (linear) phase at a negligible energy.</summary>
        private static double KerrPhase(JsonObject keys, out double intensity, JsonObject matKeys = null, double energyJ = High, string fieldMode = null,
            double fieldHarmonic = 0, JsonArray overrides = null, double lengthM = L)
        {
            var r = Plate(keys, energyJ, matKeys, null, fieldMode, fieldHarmonic, overrides, lengthM: lengthM);
            intensity = InputIntensity(r);
            return Wrap(r.Output.TemporalAx()[Centre(r)].Phase - PhaseX(keys, Low, matKeys, fieldMode, fieldHarmonic, overrides, lengthM: lengthM));
        }

        private static JsonObject Keys46() => O("n4M4PerW2", N4v, "n6M6PerW3", N6v);

        [Test(Reference = "dispersion-free flat top: phi = k0 L (n2 I + n4 I^2 + n6 I^3); the same law written as a user time response gives the same field", Tolerance = "1e-5 relative to the phase (step control, tolerance 1e-6); 1e-10 between the two code paths (rounding)")]
        public void HigherOrderKerr_BuiltIn_GivesTheClosedFormPhaseOfAFlatTopPulse()
        {
            double p = KerrPhase(Keys46(), out double i0);
            Assert.Close(K0 * L * (N2v * i0 + N4v * i0 * i0 + N6v * i0 * i0 * i0), p, 1e-5, 0, "n2 + n4 + n6");
            var recipe = A(O("target", "global", "property", "timeResponse", "mode", "add",
                "model", O("kind", "expression", "expr", "n4*I^2 + n6*I^3", "params", O("n4", N4v, "n6", N6v))));
            var a = Plate(Keys46(), High); var b = Plate(null, High, overrides: recipe);
            var x = a.Output.TemporalAx(); var y = b.Output.TemporalAx();
            double m = x.Max(c => c.Magnitude), d = 0;
            for (int i = 0; i < x.Length; i++) d = Math.Max(d, (x[i] - y[i]).Magnitude);
            Assert.Less(d / m, 1e-10, "built-in = user time response");
        }

        [Test(Reference = "dispersion-free flat top: phi = k0 L n2 I / (1 + I / I_sat)", Tolerance = "1e-5 relative (step control)")]
        public void SaturatingKerr_GivesTheClosedFormPhase()
        {
            double i0 = InputIntensity(Plate(null, High));
            foreach (double ratio in new[] { 1.0, 3.0 })
            {
                double isat = i0 / ratio;
                double p = KerrPhase(O("kerrSaturationIntensityWPerM2", isat), out double i);
                Assert.Close(K0 * L * N2v * i / (1 + i / isat), p, 1e-5, 0, "I = " + ratio + " I_sat");
            }
        }

        [Test(Reference = "Kleinman-symmetric cycle average: circular light sees (2/3) n2 I + (2/5) n4 I^2 + (8/35) n6 I^3; linear light at 45 degrees equals linear light along x", Tolerance = "1e-5 (step control); 1e-12 (rotation invariance, rounding)")]
        public void HigherOrderKerr_CircularLight_TwoFifthsAndEightThirtyFifths()
        {
            var keys = Keys46();
            var hi = Plate(keys, High, polarization: "lcp"); var lo = Plate(keys, Low, polarization: "lcp");
            double i0 = InputIntensity(hi);
            double expected = K0 * L * (2.0 / 3.0 * N2v * i0 + 2.0 / 5.0 * N4v * i0 * i0 + 8.0 / 35.0 * N6v * i0 * i0 * i0);
            int k = Centre(hi);
            Assert.Close(expected, Wrap(hi.Output.TemporalAx()[k].Phase - lo.Output.TemporalAx()[k].Phase), 1e-5, 0, "x component");
            Assert.Close(expected, Wrap(hi.Output.TemporalAy()[k].Phase - lo.Output.TemporalAy()[k].Phase), 1e-5, 0, "y component");

            var lin = Plate(keys, High, polarization: "x"); var diag = Plate(keys, High, polarization: "45");
            var x = lin.Output.TemporalAx(); var dx = diag.Output.TemporalAx(); var dy = diag.Output.TemporalAy();
            double m = x.Max(c => c.Magnitude), d = 0;
            for (int i = 0; i < x.Length; i++) d = Math.Max(d, Math.Max((dx[i] * Math.Sqrt(2) - x[i]).Magnitude, (dy[i] * Math.Sqrt(2) - x[i]).Magnitude));
            Assert.Less(d / m, 1e-12, "rotation invariance");
        }

        private static NonlinearMedium Medium(double n4, double n6, double isat) => new NonlinearMedium
        { N2 = N2v, N4 = n4, N6 = n6, KerrSaturationIntensityWPerM2 = isat, EnableRaman = false, EnableSelfSteepening = false };

        private static FrequencyGrid ToneGrid()
        {
            int n = 256; double dt = 4e-15, dw = 2 * Math.PI / (n * dt), w0 = Math.Round(W(Lam) / dw) * dw;
            return FrequencyGrid.Create(n, dt, w0);
        }

        /// <summary>Spectrum of a CW tone on the carrier bin with time-domain amplitude a (sqrt W).</summary>
        private static Complex[] Tone(int n, Complex a) => SpectralTransform.TimeToFreq(Enumerable.Repeat(a, n).ToArray());

        [Test(Reference = "identity: the fundamental of the real-field (e.e)^k e and saturating operators is the envelope rate i k0 Delta n A; cos^5 = (10 cos + 5 cos 3 + cos 5) / 16", Tolerance = "1e-12 (rounding)")]
        public void HigherOrderKerr_FieldOperator_MatchesTheEnvelope()
        {
            var env = ToneGrid(); int n = env.N;
            var map = new FieldGridMapping(env, 7.0);
            var pos = map.PositiveAxis();
            var beam = new ConstantBeam { Wx = 1, Wy = 1, Area = 1 };
            var ph = new double[n]; var amp = Enumerable.Repeat(1.0, n).ToArray();
            var phP = new double[pos.N]; var ampP = Enumerable.Repeat(1.0, pos.N).ToArray();
            double i0 = 1e17;
            var media = new[] { ("n4", Medium(N4v, 0, double.NaN)), ("n6", Medium(0, N6v, double.NaN)), ("saturating", Medium(0, 0, i0 / 2)), ("n4 + n6", Medium(N4v, N6v, double.NaN)) };
            foreach (var (name, med) in media)
            {
                // linear light
                var a = Tone(n, Math.Sqrt(i0));
                var rEnv = new Complex[n];
                new EnvelopeProblem(env, med, beam, L, ph, amp, null, null, true, 0, 0, "t").Nonlinear(a, 0, rEnv);
                var rF = new Complex[map.Field.N];
                new FieldProblem(map, med, beam, L, phP, ampP, 0, 0, "t").Nonlinear(map.ToField(a), 0, rF);
                var r = map.ToEnvelope(rF);
                double mx = rEnv.Max(c => c.Magnitude), d = 0;
                for (int i = 0; i < n; i++) d = Math.Max(d, (r[i] - rEnv[i]).Magnitude);
                Assert.Less(d / mx, 1e-12, name + ": scalar field operator");
                // the closed form of the envelope rate
                double dn = med.KerrIndexChange(i0);
                int c0 = Enumerable.Range(0, n).OrderByDescending(i => a[i].Magnitude).First();
                Assert.Close((env.OmegaCenter / C * dn * a[c0].Magnitude), rEnv[c0].Magnitude, 1e-12, 0, name + ": envelope rate");

                // elliptical light, the vector operators
                Complex ex = Math.Sqrt(i0) * Math.Cos(0.5), ey = Math.Sqrt(i0) * Math.Sin(0.5) * Complex.FromPolarCoordinates(1, 1.1);
                var ax = Tone(n, ex); var ay = Tone(n, ey);
                var rv = new Complex[2 * n];
                new EnvelopeProblem(env, med, beam, L, ph, amp, null, null, false, 0, 0, "t").Nonlinear(ax.Concat(ay).ToArray(), 0, rv);
                var fv = new Complex[2 * map.Field.N];
                new FieldProblem(map, med, beam, L, phP, ampP, 0, 0, "t", null, null, true).Nonlinear(map.ToField(ax).Concat(map.ToField(ay)).ToArray(), 0, fv);
                var rx = map.ToEnvelope(fv.Take(map.Field.N).ToArray()); var ry = map.ToEnvelope(fv.Skip(map.Field.N).ToArray());
                double vm = rv.Max(c => c.Magnitude), vd = 0;
                for (int i = 0; i < n; i++) vd = Math.Max(vd, Math.Max((rx[i] - rv[i]).Magnitude, (ry[i] - rv[n + i]).Magnitude));
                Assert.Less(vd / vm, 1e-12, name + ": vector field operator");
            }
            // harmonics of the n4 term alone
            var only4 = Medium(N4v, 0, double.NaN); only4.N2 = 0;
            var f = map.ToField(Tone(n, Math.Sqrt(i0)));
            var rate = new Complex[map.Field.N];
            new FieldProblem(map, only4, beam, L, phP, ampP, 0, 0, "t").Nonlinear(f, 0, rate);
            int nf = map.Field.N, fund = nf / 2 + map.CarrierBin, fifth = nf / 2 + 5 * map.CarrierBin;
            Assert.Close(0.1, rate[fifth].Magnitude / rate[fund].Magnitude, 1e-12, 0, "5th harmonic / fundamental");
        }

        /// <summary>The plate is 1 um long (a tenth of the envelope tests'): with a constant index the third and fifth harmonics are phase matched, and
        /// their back-action on the fundamental phase grows as L^2 relative to the Kerr phase (measured: 1.2e-3 at 10 um, 4.8e-5 at 2 um, 1.2e-5 at 1 um).</summary>
        [Test(Reference = "carrier-resolved flat top: the fundamental sees phi = k0 L (n2 I + n4 I^2 + n6 I^3)", Tolerance = "1e-4 closed form (harmonic back-action about 1e-5 at this length); 1e-5 between two field samplings")]
        public void HigherOrderKerr_CarrierResolved_FlatTopPhase()
        {
            const double Lc = 1e-6;
            double p7 = KerrPhase(Keys46(), out double i0, fieldMode: "carrier", fieldHarmonic: 7, lengthM: Lc);
            double p14 = KerrPhase(Keys46(), out _, fieldMode: "carrier", fieldHarmonic: 14, lengthM: Lc);
            Assert.Close(p14, p7, 1e-5, 0, "self-convergence in dt");
            Assert.Close(K0 * Lc * (N2v * i0 + N4v * i0 * i0 + N6v * i0 * i0 * i0), p14, 1e-4, 0, "closed form");
        }

        [Test(Reference = "every transverse point of a CW Gaussian beam sees its own i k0 (n2 I + n4 I^2 + n6 I^3); the 1-D rate with area 1 m^2", Tolerance = "1e-10 of the peak rate (Hankel round trip); B-integral of the on-axis intensity 1e-4")]
        public void HigherOrderKerr_Spatial_OnAxisPhase()
        {
            var grid = ToneGrid(); int n = grid.N;
            double w = 2e-3, i0 = 1e17;
            var basis = new RadialBasis(64, 6 * w);
            var med = Medium(N4v, N6v, double.NaN);
            var one = Tone(n, 1.0);
            var state = new Complex[basis.M * n];
            for (int m = 0; m < basis.M; m++)
                for (int i = 0; i < n; i++) state[m * n + i] = one[i] * Math.Sqrt(i0) * Math.Exp(-basis.Radius[m] * basis.Radius[m] / (w * w));
            basis.ToK(state, n);
            var prob = new SpatialEnvelopeProblem(grid, basis, med, L, new double[n], Enumerable.Repeat(1.0, n).ToArray(), _ => 1.45, true, 0, 0, "t");
            var rate = new Complex[state.Length];
            prob.Nonlinear(state, 0, rate);
            basis.ToSpace(rate, n); basis.ToSpace(state, n);
            int c0 = Enumerable.Range(0, n).OrderByDescending(i => one[i].Magnitude).First();
            double peak = grid.OmegaCenter / C * med.KerrIndexChange(i0) * Math.Sqrt(i0) * one[c0].Magnitude;
            for (int m = 0; m < basis.M; m++)
            {
                double i = i0 * Math.Exp(-2 * basis.Radius[m] * basis.Radius[m] / (w * w));
                var expected = Complex.ImaginaryOne * grid.OmegaCenter / C * med.KerrIndexChange(i) * state[m * n + c0];
                Assert.Less((rate[m * n + c0] - expected).Magnitude / Math.Abs(peak), 1e-10, "point " + m);
            }
            var r = Plate(O("n4M4PerW2", N4v, "n6M6PerW3", N6v, "beam", O("kind", "constant", "radiusM", w)), High, transverse: O("model", "radial", "points", 64, "radiusM", 6 * w));
            // the B-integral is read at the grid points: the innermost one, not r = 0
            double r0 = new RadialBasis(64, 6 * w).Radius.Min();
            double onAxis = 2 * r.Input.TemporalAx().Max(c => c.Magnitude * c.Magnitude) / (Math.PI * w * w) * Math.Exp(-2 * r0 * r0 / (w * w));
            Assert.Close(K0 * L * (N2v * onAxis + N4v * onAxis * onAxis + N6v * onAxis * onAxis * onAxis), r.Records[0].BIntegralRad, 1e-4, 0, "on-axis B-integral");
        }

        [Test(Reference = "B = k0 L (n2 I + n4 I^2 + n6 I^3) at the peak intensity (saturating: n2 I / (1 + I / I_sat))", Tolerance = "1e-5 (constant intensity along a dispersion-free plate)")]
        public void HigherOrderKerr_BIntegral_IncludesTheTerms()
        {
            var r = Plate(Keys46(), High);
            double i = r.Input.TemporalAx().Max(c => c.Magnitude * c.Magnitude) / Area;
            Assert.Close(K0 * L * (N2v * i + N4v * i * i + N6v * i * i * i), r.Records[0].BIntegralRad, 1e-5, 0, "B with n4 and n6");
            var s = Plate(O("kerrSaturationIntensityWPerM2", i), High);
            Assert.Close(K0 * L * N2v * i / 2, s.Records[0].BIntegralRad, 1e-5, 0, "B saturating");
        }

        [Test(Reference = "identity: element key, material key and override give the same medium", Tolerance = "1e-15 (same arithmetic)")]
        public void HigherOrderKerr_Override_EqualsTheMaterialKey()
        {
            var a = Plate(null, High, Keys46()).Output.TemporalAx();
            var replaced = A(O("target", "element:plate", "property", "n4M4PerW2", "value", N4v), O("target", "element:plate", "property", "n6M6PerW3", "value", N6v));
            var b = Plate(null, High, overrides: replaced).Output.TemporalAx();
            var c = Plate(Keys46(), High).Output.TemporalAx();
            var mat = A(O("target", "material:m", "property", "n4M4PerW2", "value", N4v), O("target", "material:m", "property", "n6M6PerW3", "value", N6v));
            var d = Plate(null, High, overrides: mat).Output.TemporalAx();
            var added = A(O("target", "element:plate", "property", "n4M4PerW2", "mode", "add", "value", N4v));
            var e = Plate(O("n4M4PerW2", N4v), High, overrides: added).Output.TemporalAx();
            var f = Plate(O("n4M4PerW2", 2 * N4v), High).Output.TemporalAx();
            double m = a.Max(v => v.Magnitude);
            for (int i = 0; i < a.Length; i++)
            {
                Assert.Less((a[i] - b[i]).Magnitude / m, 1e-15, "element override");
                Assert.Less((a[i] - c[i]).Magnitude / m, 1e-15, "element key");
                Assert.Less((a[i] - d[i]).Magnitude / m, 1e-15, "material override");
                Assert.Less((e[i] - f[i]).Magnitude / m, 1e-15, "add mode");
            }
        }

        [Test(Category = "validation", Reference = "input checks and the device refusal")]
        public void HigherOrderKerr_Errors_AndTheDeviceRefusal()
        {
            Assert.Throws<Exception>(() => Plate(O("kerrSaturationIntensityWPerM2", 1e17, "n4M4PerW2", N4v), High));
            Assert.Throws<Exception>(() => Plate(O("kerrSaturationIntensityWPerM2", 0.0), High));
            Assert.Throws<Exception>(() => Plate(O("kerrSaturationIntensityWPerM2", -1e17), High));
            // replaceKerr switches all of them off with n2
            var off = Plate(O("n4M4PerW2", N4v, "replaceKerr", true), High);
            var lin = Plate(O("nonlinear", false), High);
            var a = off.Output.TemporalAx(); var b = lin.Output.TemporalAx();
            double m = b.Max(v => v.Magnitude);
            for (int i = 0; i < a.Length; i++) Assert.Less((a[i] - b[i]).Magnitude / m, 1e-12, "replaceKerr");

            var grid = ToneGrid(); int n = grid.N;
            var ph = new double[n]; var amp = Enumerable.Repeat(1.0, n).ToArray();
            var env = new EnvelopeProblem(grid, Medium(N4v, 0, double.NaN), new ConstantBeam { Wx = 1, Wy = 1, Area = 1 }, L, ph, amp, null, null, true, 0, 0, "t");
            var sp = new SpatialEnvelopeProblem(grid, new RadialBasis(16, 1e-3), Medium(0, 0, 1e17), L, ph, amp, _ => 1.45, true, 0, 0, "t");
            // a device back-end carries n4 and the saturating law (GpuTests.HigherOrderKerr_OnTheDevice_MatchesTheCpu)
            Assert.True(env.DeviceSpec()?.N4 == N4v && env.DeviceUnsupportedReason == null, "1-D: " + env.DeviceUnsupportedReason);
            Assert.True(sp.DeviceSpec()?.KerrSaturationIntensityWPerM2 == 1e17 && sp.DeviceUnsupportedReason == null, "spatial: " + sp.DeviceUnsupportedReason);
        }
    }
}
