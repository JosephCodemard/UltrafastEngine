// Gates of the built-in far-infrared (THz) data: the catalogue index of GaP against the fit of the source (docs/reference/thz.md#built-in-thz-data).
using System;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Material catalogue: values pinned, provenance, user catalogues")]
    public sealed class ThzCatalogueTests
    {
        private const double CmPerS = 2.99792458e10;
        private const string GaPSource = "Samarasingha and Zollner, arXiv:2105.06662, Table I row (1): eps_inf = 9.02, A = 1.950, w_TO = 364.81 cm^-1, gamma_TO = 1.61 cm^-1";

        private static LorentzOscillatorIndex GaP() => LorentzOscillatorIndex.FromThzCatalogue("GaP");
        private static double StaticEps() => GaP().Permittivity(0).Real;

        [Test(Reference = GaPSource, Tolerance = "bit for bit against the explicit oscillator; 1e-15 for the converted numbers")]
        public void GaP_IsTheLorentzFitOfTheSource()
        {
            var reg = ModelRegistry.CreateDefault();
            var cat = reg.Create<IRefractiveIndex>("index", ModelSpec.FromJson(O("kind", "thzCatalogue", "material", "GaP"), ModelSource.SystemData, "test"));
            var own = new LorentzOscillatorIndex(9.02, new[] { new LorentzOscillatorIndex.Oscillator(364.81 * CmPerS, 1.950, 1.61 * CmPerS) });
            var w = Enumerable.Range(0, 20).Select(i => 2 * Math.PI * (0.1e12 + i * (49.9e12 / 19))).ToArray();
            double[] a = new double[20], b = new double[20], aa = new double[20], ab = new double[20];
            cat.Evaluate(w, a); own.Evaluate(w, b);
            ((IAttenuation)cat).Evaluate(w, aa); ((IAttenuation)own).Evaluate(w, ab);
            for (int i = 0; i < 20; i++) { Assert.Equal(b[i], a[i], "n at point " + i); Assert.Equal(ab[i], aa[i], "alpha at point " + i); }
            var q = Catalogue.Get("GaP-THz", "thz").Q("index");
            Assert.Close(9.02, q.Number("epsInf"), 1e-15, 0, "eps_inf");
            var o = q.Json["oscillators"].AsArray().Single().AsObject();
            Assert.Close(1.950, o.GetDouble("strength", 0), 1e-15, 0, "strength");
            Assert.Close(1.0936728660e13, o.GetDouble("frequencyPerCm", 0) * CmPerS, 1e-10, 0, "TO frequency in Hz (the converted value to its printed digits)");
            Assert.Close(4.8266585738e10, o.GetDouble("linewidthPerCm", 0) * CmPerS, 1e-10, 0, "linewidth gamma / 2 pi in Hz");
        }

        [Test(Reference = "Lyddane-Sachs-Teller: w_LO = w_TO sqrt(eps(0) / eps_inf), against the independent loss-function fit w_LO = 402.3(2) cm^-1 of the same source (Table I row (3))", Tolerance = "eps(0) 1e-12; w_LO within the stated 0.2 cm^-1")]
        public void GaP_StaticLimitAndLyddaneSachsTeller()
        {
            double e0 = StaticEps();
            Assert.Close(10.97, e0, 1e-12, 0, "eps(0) = eps_inf + A");
            Assert.Close(402.3, 364.81 * Math.Sqrt(e0 / 9.02), 0, 0.2, "longitudinal phonon (cm^-1)");
        }

        [Test(Reference = "arXiv:2105.06662: eps_s = 10.97 is 1.6 % below the far-infrared value 11.147", Tolerance = "5e-4 (the rounding of 1.6 %)")]
        public void GaP_StaticValueBelowTheFarInfraredValue() => Assert.Close(0.016, 1 - StaticEps() / 11.147, 0, 5e-4, "shortfall against the far-infrared static value");

        [Test]
        public void UnknownThzMaterial_NamesTheOnesThereAre()
        {
            string msg = "";
            try { ModelRegistry.CreateDefault().Create<IRefractiveIndex>("index", ModelSpec.FromJson(O("kind", "thzCatalogue", "material", "ZnTe"), ModelSource.SystemData, "test")); }
            catch (ModelException ex) { msg = ex.Message; }
            Assert.True(msg.Contains("ZnTe") && msg.Contains("GaP"), "the message names what exists: " + msg);
        }

        [Test]
        public void SplitIndexWithTheCatalogue_IsReportedAsApproximate_AndNotesTheExtrapolation()
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "or",
                "materials", O("m", O("index", O("kind", "split", "crossoverHz", 8e12, "below", O("kind", "thzCatalogue", "material", "GaP"), "above", O("kind", "constant", "value", 3.1)))));
            o.Set("elements", A(O("id", "x", "type", "bulk", "material", "m", "lengthM", 1e-4, "beam", O("kind", "constant", "areaM2", 1e-10), "timeResponse", O("kind", "chi2", "deffPmPerV", 2.0))));
            var r = Go(Systems.SystemDescription.FromJson(o), Spec(Gauss(1.03e-6, 1e-12, 2e-6), O("physics", O("fieldMode", "carrier", "raman", false), "grid", O("n", 4096, "windowS", 20e-12), "compute", O("backend", "cpu"))));
            Assert.True(r.Notes.Any(n => n.Contains("APPROXIMATE") && n.Contains("GaP-THz.index")), "the catalogue value is reported: " + string.Join("\n", r.Notes));
            Assert.True(r.Records[0].Notes.Any(n => n.Contains("extrapolated")), "a note below 7.25 THz: " + string.Join("\n", r.Records[0].Notes));
        }
    }
}
