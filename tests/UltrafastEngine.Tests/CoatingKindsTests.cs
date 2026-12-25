// CoatingKindsTests.cs -- the `ar` and `ideal` coating kinds (single-layer anti-reflection at a design angle, reflectance band with a minimum phase),
// the minimumPhase option of `table`, and the export / import between a plugin stack and a core `coating` of kind `stack`.
//
// Analytic references: a quarter-wave layer of index n1 with eta1^2 = eta0 eta_s has zero s reflectance at its design wavelength and angle; a response
// H = (w0^2 - w^2 - i w ga) / (w0^2 - w^2 - i w gb) is minimum phase with phase atan2(-w ga, w0^2 - w^2) - atan2(-w gb, w0^2 - w^2); the
// Kramers-Kronig integral of a Gaussian band is checked against a symmetric-offset principal-value quadrature written independently in the test.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coating kinds: ar, ideal (minimum phase) and stack export / import")]
    public class CoatingKindsTests
    {
        private const double L0 = 1.0e-6;
        private static JsonObject Req(string json) => JsonValue.Parse(json).AsObject();
        private static ICoating Make(string json) => CoatingFactory.Create(Req(json), n => MaterialLibrary.BuiltIn(n), W(L0), "test");

        private static double ReflectanceS(ICoating c, double aoiRad, double lambdaM = L0)
        {
            double w = W(lambdaM);
            var n0 = new Complex(MaterialLibrary.BuiltIn("Air").IndexAt(w), 0); var ns = new Complex(MaterialLibrary.BuiltIn("FusedSilica").IndexAt(w), 0);
            return Math.Pow(c.Evaluate(w, aoiRad, n0, ns).Rs.Magnitude, 2);
        }

        [Test(Category = "coatings", Reference = "Quarter-wave anti-reflection layer, n1 = sqrt(n0 ns): R = ((n1^2 - n0 ns) / (n1^2 + n0 ns))^2 = 0 (Macleod, Thin-Film Optical Filters, ch. 3)", Tolerance = "1e-12")]
        public void Ar_SingleLayerAtNormalIncidence_HasZeroReflectanceAtTheDesignWavelength()
        {
            var c = Make("{\"kind\": \"ar\", \"layers\": 1, \"designWavelengthM\": 1e-6}");
            Assert.Less(ReflectanceS(c, 0), 1e-12, "R at the design wavelength");
            Assert.True(ReflectanceS(c, 0, 0.7e-6) > 1e-5, "the zero is at the design wavelength only");
            var layer = ((StackCoating)c).Layers[0];
            double n0 = MaterialLibrary.BuiltIn("Air").IndexAt(W(L0)), ns = MaterialLibrary.BuiltIn("FusedSilica").IndexAt(W(L0));
            Assert.Close(Math.Sqrt(n0 * ns), layer.Material.IndexAt(W(L0)), 1e-14, 0, "n1 = sqrt(n0 ns)");
            Assert.Close(L0 / (4 * Math.Sqrt(n0 * ns)), layer.ThicknessM, 1e-14, 0, "d = lambda / 4 n1");
        }

        [Test(Category = "coatings", Reference = "Single quarter-wave layer with admittance matching eta1^2 = eta0 eta_s (s polarisation, eta = n cos theta): R_s = 0 at the design angle", Tolerance = "1e-12")]
        public void Ar_SingleLayerAtADesignAngle_HasZeroSReflectanceThere()
        {
            double th = 55 * Math.PI / 180;
            var c = Make("{\"kind\": \"ar\", \"layers\": 1, \"designAngleRad\": " + th.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "}");
            Assert.Less(ReflectanceS(c, th), 1e-12, "R_s at the design angle");
            Assert.True(ReflectanceS(c, 0) > 1e-6, "off the design angle the reflectance is not zero");
            var plain = Make("{\"kind\": \"ar\", \"R\": 0.0025}");
            Assert.Close(0.0025, ReflectanceS(plain, 0), 1e-14, 0, "the residual-reflectance form is unchanged");
        }

        [Test(Category = "coatings", Reference = "Analytic minimum-phase pair H = (w0^2 - w^2 - i w ga)/(w0^2 - w^2 - i w gb): phase and group delay recovered from |H|^2 given as a `table` with minimumPhase", Tolerance = "1e-3 rad; GD 1 %")]
        public void Table_MinimumPhase_RecoversTheAnalyticPhaseAndGroupDelay()
        {
            double w0 = W(1.0e-6), ga = 0.05 * w0, gb = 0.01 * w0;
            Func<double, Complex> H = x => new Complex(w0 * w0 - x * x, -x * ga) / new Complex(w0 * w0 - x * x, -x * gb);
            int n = 3001; double a = 0.05 * w0, b = 8 * w0;
            var wl = Enumerable.Range(0, n).Select(i => W(a + (b - a) * (n - 1 - i) / (n - 1))).ToArray();   // W maps omega <-> lambda (self-inverse)
            var R = wl.Select(l => Math.Pow(H(W(l)).Magnitude, 2)).ToArray();
            var coat = CoatingFactory.Create(new JsonObject().Set("kind", "table").Set("wavelengthsM", JsonValue.FromArray(wl)).Set("R", JsonValue.FromArray(R)).Set("minimumPhase", true),
                s => MaterialLibrary.BuiltIn(s), W(L0), "test");
            Func<double, double> exact = x => Math.Atan2(-x * ga, w0 * w0 - x * x) - Math.Atan2(-x * gb, w0 * w0 - x * x);
            var one = new Complex(1, 0);
            Func<double, double> phase = x => coat.Evaluate(x, 0, one, one).Rs.Phase;
            double worst = 0;
            foreach (double f in new[] { 0.6, 0.8, 0.95, 1.05, 1.3, 2.0 })
                worst = Math.Max(worst, Math.Abs(phase(f * w0) - exact(f * w0)));
            Assert.Less(worst, 1e-3, "phase error (rad)");
            double h = 1e-4 * w0, w1 = 0.97 * w0;
            double gdExact = (exact(w1 + h) - exact(w1 - h)) / (2 * h), gd = (phase(w1 + h) - phase(w1 - h)) / (2 * h);
            Assert.Close(gdExact, gd, 1e-2, 0, "group delay");
        }

        // Independent principal-value quadrature of phi(w) = -(2 w / pi) PV int_0^inf g(w') / (w'^2 - w^2) dw' with 1/(w'^2 - w^2) = [1/(w'-w) - 1/(w'+w)] / (2 w):
        // PV int g/(w'-w) by symmetric offsets w' = w +- (k + 1/2) h (the singular parts cancel), the other integral by the midpoint rule.
        private static double IndependentPhase(Func<double, double> g, double w, double lo, double hi, double h)
        {
            double pv = 0;
            for (double s = 0.5 * h; w + s <= hi || w - s >= lo; s += h)
            {
                double up = w + s <= hi ? g(w + s) : 0, dn = w - s >= lo ? g(w - s) : 0;
                pv += (up - dn) / s * h;
            }
            double reg = 0;
            for (double x = lo + 0.5 * h; x < hi; x += h) reg += g(x) / (x + w) * h;
            return -(2 * w / Math.PI) * (pv - reg) / (2 * w);
        }

        [Test(Category = "coatings", Reference = "Kramers-Kronig (Hilbert-transform) relation for a minimum-phase reflector: phase and group delay of a Gaussian reflectance band against an independent symmetric-offset principal-value quadrature", Tolerance = "1e-3 rad; GD 1 % of its maximum")]
        public void Ideal_GaussianBand_HasTheKramersKronigPhaseAndGroupDelay()
        {
            double R0 = 0.9, Rout = 0.1, wc = W(L0), fw = 2 * Math.PI * 50e12;
            var c = CoatingFactory.Create(Req("{\"kind\": \"ideal\", \"R\": 0.9, \"RoutOfBand\": 0.1, \"bandwidthThz\": 50, \"bandShape\": \"gaussian\", \"minimumPhase\": true}"),
                s => MaterialLibrary.BuiltIn(s), wc, "test");
            var one = new Complex(1, 0);
            Func<double, double> Rw = x => Rout + (R0 - Rout) * Math.Exp(-4 * Math.Log(2) * Math.Pow((x - wc) / fw, 2));
            for (int i = 0; i < 5; i++)
            {
                double x = wc + (i - 2) * 0.7 * fw;
                var r = c.Evaluate(x, 0, one, one);
                Assert.Close(Rw(x), Math.Pow(r.Rs.Magnitude, 2), 1e-12, 0, "|r|^2 = R(omega)");
                Assert.Close(1 - Rw(x), Math.Pow(r.Ts.Magnitude, 2), 1e-12, 0, "|t|^2 = 1 - R");
            }
            Func<double, double> g = x => 0.5 * Math.Log(Rw(x) / Rout);
            double lo = wc - 12 * fw, hi = wc + 12 * fw, hq = fw / 400, hd = fw / 200, maxGd = 0, worstGd = 0, worstPh = 0;
            for (int i = -4; i <= 4; i++)
            {
                double x = wc + i * 0.6 * fw;
                double ph = IndependentPhase(g, x, lo, hi, hq);
                worstPh = Math.Max(worstPh, Math.Abs(c.Evaluate(x, 0, one, one).Rs.Phase - ph));
                double gdInd = (IndependentPhase(g, x + hd, lo, hi, hq) - IndependentPhase(g, x - hd, lo, hi, hq)) / (2 * hd);
                double gdCoat = (c.Evaluate(x + hd, 0, one, one).Rs.Phase - c.Evaluate(x - hd, 0, one, one).Rs.Phase) / (2 * hd);
                maxGd = Math.Max(maxGd, Math.Abs(gdInd)); worstGd = Math.Max(worstGd, Math.Abs(gdInd - gdCoat));
            }
            Assert.Less(worstPh, 1e-3, "phase difference to the independent quadrature (rad)");
            Assert.Less(worstGd, 1e-2 * maxGd, "group delay difference (s)");
            Assert.True(maxGd > 1e-16, "the band has a non-zero group delay");
            // a reflectance peak delays the light at its centre (causality: a minimum-phase peak has a positive group delay there)
            double gdc = (c.Evaluate(wc + hd, 0, one, one).Rs.Phase - c.Evaluate(wc - hd, 0, one, one).Rs.Phase) / (2 * hd);
            Assert.True(gdc > 0, "positive delay at the centre of a reflectance peak");
        }

        [Test(Category = "coatings")]
        public void Ideal_MinimumPhase_NeedsABandAndAPositiveOutOfBandReflectance()
        {
            Assert.Throws<JsonException>(() => Make("{\"kind\": \"ideal\", \"minimumPhase\": true}"), "constant R");
            Assert.Throws<JsonException>(() => Make("{\"kind\": \"ideal\", \"minimumPhase\": true, \"bandwidthThz\": 30}"), "RoutOfBand = 0");
            var plain = Make("{\"kind\": \"ideal\", \"R\": 0.7, \"phaseRad\": 0.3}");
            var r = plain.Evaluate(W(L0), 0, new Complex(1, 0), new Complex(1, 0));
            Assert.Close(0.7, r.Rs.Magnitude * r.Rs.Magnitude, 1e-14, 0, "constant ideal unchanged");
            Assert.Close(0.3, r.Rs.Phase, 1e-14, 0, "phaseRad unchanged");
        }

        private static JsonObject MixedStack()
        {
            var layers = new JsonArray();
            for (int i = 0; i < 5; i++) { layers.Add(new JsonObject().Set("material", "Ta2O5_film").Set("qwot", 1.0)); layers.Add(new JsonObject().Set("material", "SiO2_film").Set("qwot", 1.0)); }
            layers.Add(new JsonObject().Set("n", 1.7).Set("k", 1e-4).Set("thicknessM", 123.4567e-9));
            return new JsonObject().Set("incident", "Air").Set("substrate", "FusedSilica").Set("designWavelengthM", 1.03e-6).Set("layers", layers);
        }

        private static JsonObject Resp(JsonObject stack, string pol) => CoatingsCommands.Response(O("stack", stack, "wavelengthsM", new[] { 0.98e-6, 1.03e-6, 1.07e-6 }, "aoiDeg", 30.0, "pol", pol)).GetObject(pol);

        [Test(Category = "coatings", Reference = "Round trip stack -> core coating -> stack leaves the layer list unchanged, so R, T and group delay agree", Tolerance = "1e-12")]
        public void ExportThenImport_ReproducesRTAndGroupDelay()
        {
            var stack = MixedStack();
            var exported = CoatingExchange.ToCoating(O("stack", stack));
            var coating = exported.GetObject("coating");
            Assert.Equal("stack", coating.GetString("kind"), "kind");
            var back = CoatingExchange.FromCoating(O("coating", coating, "incident", exported["incident"], "substrate", exported["substrate"])).GetObject("stack");
            foreach (var pol in new[] { "s", "p" })
            {
                var a = Resp(stack, pol); var b = Resp(back, pol);
                foreach (var key in new[] { "reflectance", "transmittance", "groupDelayFs", "gddFs2" })
                    for (int i = 0; i < 3; i++)
                        Assert.Close(a.GetDoubleArray(key)[i], b.GetDoubleArray(key)[i], 1e-12, 1e-12, pol + " " + key);
            }
            // the exported coating also goes through the core factory: its s reflectance at 30 degrees is the plugin's
            var core = CoatingFactory.Create(coating, n => MaterialLibrary.BuiltIn(n), W(1.03e-6), "test");
            double w = W(1.03e-6), th = 30 * Math.PI / 180;
            var rs = core.Evaluate(w, th, new Complex(MaterialLibrary.BuiltIn("Air").IndexAt(w), 0), new Complex(MaterialLibrary.BuiltIn("FusedSilica").IndexAt(w), 0)).Rs;
            Assert.Close(Resp(stack, "s").GetDoubleArray("reflectance")[1], rs.Magnitude * rs.Magnitude, 1e-9, 1e-12, "core coating R against the plugin");
        }

        [Test(Category = "coatings")]
        public void Import_ByName_QuarterWaveAndOtherKinds()
        {
            var coatings = Req("{\"HR\": {\"kind\": \"quarterWave\", \"design\": \"(HL)^4 H\", \"designWavelengthM\": 1.03e-6}, \"CM\": {\"kind\": \"gdd\", \"gddS2\": -1e-27}}");
            var viaName = CoatingExchange.FromCoating(O("coating", "HR", "coatings", coatings)).GetObject("stack");
            Assert.Equal(9, viaName.GetArray("layers").Count, "layers of (HL)^4 H");
            var direct = CoatingsCommands.Response(O("stack", Req("{\"kind\": \"quarterWave\", \"design\": \"(HL)^4 H\", \"designWavelengthM\": 1.03e-6, \"H\": \"Ta2O5\", \"L\": \"SiO2_film\"}"), "wavelengthsM", new[] { 1.03e-6 })).GetObject("s");
            var imported = CoatingsCommands.Response(O("stack", viaName, "wavelengthsM", new[] { 1.03e-6 })).GetObject("s");
            Assert.Close(direct.GetDoubleArray("reflectance")[0], imported.GetDoubleArray("reflectance")[0], 1e-9, 1e-12, "R of the imported design (H = Ta2O5 in the core, Ta2O5 in the plugin default differs only by name)");
            Assert.Throws<JsonException>(() => CoatingExchange.FromCoating(O("coating", "CM", "coatings", coatings)), "gdd has no layers");
        }
    }
}
