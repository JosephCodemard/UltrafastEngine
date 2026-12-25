// Gates of the carried THz field (physics.carryThz, Engine/ThzLedger.cs; docs/reference/thz.md#carrying-the-thz-to-later-elements):
// optical rectification in a chi(2) plate, then linear elements whose action on the THz is known in closed form, and a thin second
// chi(2) plate in which the carried THz shifts the phase of the pulse by the electro-optic effect.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear propagation")]
    public sealed class ThzCarryTests
    {
        private const double L1 = 1e-3, Area = 1e-10;

        private static JsonObject Crystal(string id, double lengthM, params object[] extra)
        {
            var o = O("id", id, "type", "bulk", "material", "m", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", Area), "timeResponse", O("kind", "chi2", "deffPmPerV", 2.0));
            for (int i = 0; i < extra.Length; i += 2) o.Set((string)extra[i], extra[i + 1] is double d ? (JsonValue)d : extra[i + 1] is string s ? (JsonValue)s : (JsonValue)extra[i + 1]);
            return o;
        }

        private static readonly JsonObject Slab = O("index", O("kind", "split", "crossoverHz", 30e12, "below", O("kind", "thzCatalogue", "material", "GaP"), "above", O("kind", "constant", "value", 3.0)));

        private static RunResult Run(bool? carry, JsonObject[] elements, double windowS = 20e-12, double splitHz = 10e12, bool steepening = true, params object[] physicsExtra)
        {
            var sys = O("format", "ultrafast-system", "version", 2, "name", "carry", "materials", O("m", FlatMaterial(0, 2.0), "slab", Slab));
            var els = new JsonArray(elements.Cast<JsonValue>().ToArray());
            sys.Set("elements", els);
            var physics = O("fieldMode", "carrier", "raman", false, "selfSteepening", steepening, "thzSplitHz", splitHz);
            if (carry != null) physics.Set("carryThz", carry.Value);
            for (int i = 0; i < physicsExtra.Length; i += 2) physics.Set((string)physicsExtra[i], (JsonValue)physicsExtra[i + 1]);
            return Go(SystemDescription.FromJson(sys), Spec(Gauss(1.03e-6, 1e-12, 2e-6), O("physics", physics, "grid", O("n", 4096, "windowS", windowS), "compute", O("backend", "cpu"))));
        }

        private static double[] Array(ElementRecord r, string name) => r.Arrays.First(a => a.Name.EndsWith("_" + name, StringComparison.Ordinal)).Data;
        private static bool Has(ElementRecord r, string name) => r.Arrays.Any(a => a.Name.EndsWith("_" + name, StringComparison.Ordinal));

        private static Complex[] Spectrum(ElementRecord r, string name = "thzSpectrum")
        {
            var d = Array(r, name);
            return Enumerable.Range(0, d.Length / 2).Select(k => new Complex(d[2 * k], d[2 * k + 1])).ToArray();
        }

        private static double Loss(ElementRecord r, string mechanism) => r.LossJ.TryGetValue(mechanism, out var v) ? v : 0;

        [Test(Reference = "design: physics.carryThz false is the default, and a crystal followed by vacuum gives the same optical field with the THz carried or not", Tolerance = "bit identical")]
        public void CarryOff_IsBitIdentical_AndTheOpticalFieldIsUntouched()
        {
            JsonObject[] E() => new[] { Crystal("x", L1), O("id", "g", "type", "gap", "material", "Vacuum", "lengthM", 0.1) };
            var none = Run(null, E());
            var off = Run(false, E());
            var on = Run(true, E());
            foreach (var r in new[] { off, on })
            {
                Assert.True(none.Output.Ax.SequenceEqual(r.Output.Ax), "output spectrum");
                Assert.Equal(none.Records[0].Values["lowFrequencyEnergyJ"], r.Records[0].Values["lowFrequencyEnergyJ"], "record");
            }
            Assert.True(!off.Records.Any(r => Has(r, "thzSpectrum")) && double.IsNaN(off.ThzEnergyJ), "nothing carried when off");
            Assert.True(Loss(off.Records[0], "low frequencies (out of band)") > 0 && Loss(on.Records[0], "low frequencies (out of band)") < 1e-6 * Loss(on.Records[0], ThzLedger.Output), "the booking is renamed");
        }

        [Test(Reference = "a vacuum gap in the retarded frame: H = exp(i W (L / c - tau_frame)) with tau_frame = L / c", Tolerance = "1e-15 in |H|; the phase of H 1e-12 rad; tau_frame = L / c to 1e-11 (finite-difference frame delay)")]
        public void VacuumGap_LeavesTheThzUnchanged()
        {
            const double L = 0.1;
            var r = Run(true, new[] { Crystal("x", L1), O("id", "g", "type", "gap", "material", "Vacuum", "lengthM", L) });
            var a = Spectrum(r.Records[0]); var b = Spectrum(r.Records[1]);
            var rec = Spectrum(r.Records[0], "lowFrequencySpectrum"); var f = Array(r.Records[0], "thzFrequencyHz");
            for (int k = 1; k < a.Length; k++) Assert.True(a[k] == rec[k], "without faces the carried field is the record, bin " + k);
            double tau = r.Records[1].Own.FrameDelayS;
            Assert.Close(L / C, tau, 1e-11, 0, "frame delay of the gap");
            double peak = a.Max(v => v.Magnitude);
            for (int k = 1; k < a.Length; k++)
            {
                if (a[k].Magnitude < 1e-6 * peak) continue;
                var h = b[k] / a[k];
                Assert.Close(1, h.Magnitude, 1e-15, 0, "magnitude at bin " + k);
                Assert.Close(2 * Math.PI * f[k] * (L / C - tau), h.Phase, 0, 1e-12, "phase at bin " + k);
            }
            Assert.Close(r.Records[1].Values["thzEnergyInJ"], r.Records[1].Values["thzEnergyOutJ"], 1e-14, 0, "energy");
        }

        private static (Complex H, double Alpha, Complex N)[] GaPSlab(double[] f, double lengthM, double tau)
        {
            var gap = LorentzOscillatorIndex.FromThzCatalogue("GaP");
            return f.Select(nu =>
            {
                double w = 2 * Math.PI * nu;
                // from the crossover up the split index takes its "above" model, n = 3
                var n = nu < 30e12 ? Complex.Sqrt(gap.Permittivity(w)) : new Complex(3.0, 0);
                double amp = Math.Exp(-w * n.Imaginary * lengthM / C);
                return (Complex.FromPolarCoordinates(amp, w * (n.Real * lengthM / C - tau)), 2 * w * n.Imaginary / C, n);
            }).ToArray();
        }

        [Test(Reference = "linear propagation through GaP (catalogue Lorentz index) in the frame of the optical group delay: S_out = S_in exp(i W n(W) L / c - i W tau), tau = L n_g / c with n_g = 3 of the optical index", Tolerance = "1e-12")]
        public void Slab_IsTheLinearFilter()
        {
            const double L = 1e-3;
            var r = Run(true, new[] { Crystal("x", L1), O("id", "s", "type", "bulk", "material", "slab", "lengthM", L) });
            var a = Spectrum(r.Records[0]); var b = Spectrum(r.Records[1]);
            double tau = r.Records[1].Own.FrameDelayS;
            Assert.Close(3.0 * L / C, tau, 1e-11, 0, "frame delay = L n_g / c");
            var h = GaPSlab(Array(r.Records[0], "thzFrequencyHz"), L, tau);
            double peak = a.Max(v => v.Magnitude);
            for (int k = 1; k < a.Length; k++) Assert.Close(0, (b[k] - a[k] * h[k].H).Magnitude / peak, 0, 1e-12, "bin " + k);
            Assert.Greater(Loss(r.Records[1], ThzLedger.Absorption), 0.0, "the phonon wing absorbs");
        }

        [Test(Reference = "Fresnel at normal incidence against n = 1, both faces, no multiple reflections: field factor t12 t21 = 4 n / (1 + n)^2 and the slab's exp(-alpha L)", Tolerance = "1e-12")]
        public void FresnelFaces_BookWhatTheyTake()
        {
            const double L = 1e-3;
            var r = Run(true, new[] { Crystal("x", L1), O("id", "s", "type", "bulk", "material", "slab", "lengthM", L, "faces", "fresnel") });
            var a = Spectrum(r.Records[0]); var b = Spectrum(r.Records[1]);
            var h = GaPSlab(Array(r.Records[0], "thzFrequencyHz"), L, r.Records[1].Own.FrameDelayS);
            double peak = a.Max(v => v.Magnitude);
            int tested = 0;
            for (int k = 1; k < a.Length; k++)
            {
                // at the resonance exp(-alpha L) leaves the range of double precision
                if (a[k].Magnitude < 1e-6 * peak || h[k].Alpha * L > 500) continue;
                var n = h[k].N;
                double t = (4 * n / ((1 + n) * (1 + n))).Magnitude;
                Assert.Close(t * t * Math.Exp(-h[k].Alpha * L), Math.Pow(b[k].Magnitude / a[k].Magnitude, 2), 1e-12, 0, "power ratio at bin " + k);
                tested++;
            }
            Assert.Greater(tested, 50, "bins tested");
            var rec = r.Records[1];
            Assert.Close(rec.Values["thzEnergyInJ"] - rec.Values["thzEnergyOutJ"], Loss(rec, ThzLedger.Fresnel) + Loss(rec, ThzLedger.Absorption), 1e-12, 0, "booked losses");
            Assert.Greater(Loss(rec, ThzLedger.Fresnel), 0.4 * rec.Values["thzEnergyInJ"], "GaP faces reflect about half");
        }

        [Test(Reference = "energy bookkeeping: input - output = the sum of the booked losses, element by element and over the run, with the THz carried through air and a slab into a mirror without a THz description", Tolerance = "1e-12 of the input energy")]
        public void Ledger_Closes()
        {
            var r = Run(true, new[]
            {
                Crystal("x", L1), O("id", "g", "type", "gap", "lengthM", 0.02), O("id", "s", "type", "bulk", "material", "slab", "lengthM", 5e-4, "faces", "fresnel"),
                O("id", "p", "type", "mirror", "thz", "pass"), O("id", "half", "type", "mirror", "thz", O("powerTransmission", 0.5)), O("id", "mm", "type", "mirror")
            });
            double all = 0;
            foreach (var rec in r.Records)
            {
                double sum = rec.LossJ.Values.Sum(); all += sum;
                Assert.Close(rec.EnergyInJ - rec.EnergyOutJ, sum, 0, 1e-12 * r.Records[0].EnergyInJ, "element " + rec.Id);
            }
            Assert.Close(r.Records[0].EnergyInJ - r.Records.Last().EnergyOutJ, all, 0, 1e-12 * r.Records[0].EnergyInJ, "run");
            var (p, half, mm) = (r.Records[3], r.Records[4], r.Records[5]);
            Assert.Close(p.Values["thzEnergyInJ"], p.Values["thzEnergyOutJ"], 1e-15, 0, "pass");
            Assert.Close(0.5 * half.Values["thzEnergyInJ"], half.Values["thzEnergyOutJ"], 1e-12, 0, "half");
            Assert.Close(mm.Values["thzEnergyInJ"], Loss(mm, ThzLedger.Blocked), 1e-12, 0, "blocked");
            Assert.Equal(0.0, mm.Values["thzEnergyOutJ"], "nothing behind the mirror");
            Assert.True(double.IsNaN(r.ThzEnergyJ), "no THz at the end");
            Assert.True(mm.Notes.Any(n => n.Contains("powerTransmission")), "the note says what to set");
        }

        [Test(Reference = "electro-optic phase of a velocity-matched THz field in a second chi(2) plate (first order): dphi(t) = 2 (w0 / c) kappa L e_THz(t), kappa = d_eff / (n sqrt(n c eps0 A))", Tolerance = "1e-3 of the peak phase (second order in L)")]
        public void SecondChi2Element_ElectroOpticPhase()
        {
            const double L2 = 2e-6, n = 2.0, d = 2e-12;
            JsonObject[] E() => new[] { Crystal("x", L1), Crystal("y", L2) };
            var with = Run(true, E(), steepening: false);
            var without = Run(false, E(), steepening: false);
            var g = with.Output.Grid;
            var a = SpectralTransform.FreqToTime(with.Output.Ax); var b = SpectralTransform.FreqToTime(without.Output.Ax);
            var t = Array(with.Records[0], "thzTimeS"); var e = Array(with.Records[0], "thzField");
            var field = new LinearInterpolator(t, e);
            double w0 = g.OmegaCenter, kappa = d / (n * Math.Sqrt(n * C * 8.8541878128e-12 * Area));
            double pk = b.Max(v => v.Magnitude), peak = 0, worst = 0;
            for (int i = 0; i < g.N; i++)
            {
                if (b[i].Magnitude < 0.1 * pk) continue;
                double expected = 2 * (w0 / C) * kappa * L2 * field.Evaluate(g.Time[i]);
                peak = Math.Max(peak, Math.Abs(expected));
                worst = Math.Max(worst, Math.Abs((a[i] / b[i]).Phase - expected));
            }
            Assert.Greater(peak, 1e-8, "the THz shifts the phase");
            Assert.Less(peak, 1e-3, "thin plate");
            Assert.Less(worst / peak, 1e-3, "phase against the electro-optic effect");
        }

        private static string Refusal(Action run)
        {
            try { run(); }
            catch (ModelException ex) { return ex.Message; }
            return "";
        }

        [Test]
        public void Errors_NameTheCauseAndTheFix()
        {
            // the THz inside the envelope band of a later element (a short window: the band reaches zero frequency)
            string msg = Refusal(() => Run(true, new[] { Crystal("x", L1, "thzSplitHz", 10e12), Crystal("y", 1e-6) }, windowS: 4e-12, splitHz: 0));
            Assert.True(msg.Contains("inside the envelope band") && msg.Contains("thzSplitHz") && msg.Contains("'y'"), msg);
            msg = Refusal(() => Run(true, new[] { Crystal("x", L1), O("id", "s", "type", "bulk", "material", "m", "lengthM", 1e-3, "transverse", O("model", "radial", "points", 64),
                "beam", O("kind", "constant", "areaM2", Area), "nonlinear", true) }));
            Assert.True(msg.Contains("1-D"), msg);
            msg = Refusal(() => Run(true, new[] { Crystal("x", L1), O("id", "mm", "type", "mirror", "thz", O("filter", O("kind", "table", "wavelengthsM", A(1e-6, 1.1e-6), "transmission", A(1.0, 1.0)))) }));
            Assert.True(msg.Contains("does not cover") && msg.Contains("powerTransmission"), msg);
            msg = Refusal(() => Run(true, new[] { Crystal("x", L1, "thz", "pass") }));
            Assert.True(msg.Contains("propagates the field itself"), msg);
            msg = Refusal(() => Run(true, new[] { Crystal("x", L1), O("id", "mm", "type", "mirror", "thz", O("powerTransmission", 2.0)) }));
            Assert.True(msg.Contains("[0, 1]"), msg);

            // a y component into a scalar element
            var field = Pulses.FrequencyGrid.Create(1024, 20e-15, 0.0);
            var ledger = new ThzLedger();
            var state = new Complex[2 * field.N];
            state[field.N / 2 + 3] = 1; state[field.N + field.N / 2 + 3] = 1;
            var seg = new NonlinearSegment { Beam = new ConstantBeam { Wx = 1e-5, Wy = 1e-5, Area = Area }, LengthM = 1e-3, Material = MaterialLibrary.BuiltIn("Vacuum") };
            ledger.Exit(new ThzAction { Kind = "inject" }, new ElementRecord { Id = "a" }, seg, field, state, true, field.N / 2 + 8);
            msg = Refusal(() => ledger.Enter(new ThzAction { Kind = "inject" }, new ElementRecord { Id = "b" }, field, field.N / 2 + 8, false));
            Assert.True(msg.Contains("y component") && msg.Contains("'b'"), msg);
        }

        [Test]
        public void NothingToCarry_AndTheKeyWithoutTheSwitch_AreNoted()
        {
            var r = Run(true, new[] { Crystal("x", L1) }, splitHz: 0);
            Assert.True(r.Notes.Any(n => n.Contains("nothing to carry")), string.Join("\n", r.Notes));
            r = Run(false, new[] { Crystal("x", L1), O("id", "mm", "type", "mirror", "thz", "pass") });
            Assert.True(r.Notes.Any(n => n.Contains("carryThz true")), string.Join("\n", r.Notes));
        }
    }
}
