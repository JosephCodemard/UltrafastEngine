// FilmCatalogueTests.cs -- the thin-film materials catalogue (WP K4): Ta2O5, Nb2O5, HfO2, TiO2, Al2O3_film, SiO2_film.
//
// Every film carries a sourced n, k table (`indexDatabase`, verified against the refractiveindex.info page it was written from), a band gap, a
// multiphoton order, and, where a source was read, n2 and a damage threshold. These tests check that each number has a source and an honest status
// (verified only with a recorded check), that the tables are physical (n above 1, k not negative, wavelengths increasing, the tabulated index
// reproduced at its nodes), that the default Cauchy index stays within the stated distance of the table, and that the multiphoton order follows from the gap.
using System;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Thin-film materials catalogue (K4)")]
    public class FilmCatalogueTests
    {
        private static readonly string[] Films = { "Ta2O5", "Nb2O5", "HfO2", "TiO2", "Al2O3_film", "SiO2_film" };
        private const double HcEvNm = 1239.84198;

        [Test(Category = "materials")]
        public void EveryFilm_HasATableAGapAndAMultiphotonOrder_WithSourceAndStatus()
        {
            foreach (var id in Films)
            {
                var e = Catalogue.Get(id, "solid");
                foreach (var name in new[] { "index", "indexDatabase", "n2", "bandgapEv", "multiphotonOrder" })
                {
                    var q = e.Q(name);
                    Assert.True(q.Source.Length > 40, id + "." + name + " has a real citation");
                    if (q.Status == CatalogueStatus.Verified) Assert.True(q.Text("verification", "").Length > 0, id + "." + name + " is verified and records the check");
                    else Assert.True(q.Uncertainty.Length > 0 || !double.IsNaN(q.RelativeUncertainty), id + "." + name + " states its uncertainty");
                }
                Assert.True(e.Q("indexDatabase").Status == CatalogueStatus.Verified, id + ": the table is read from the page");
                Assert.True(e.Q("bandgapEv").Status != CatalogueStatus.Verified, id + ": no gap was fetched from a source, so none may claim to be verified");
            }
            // both spellings of the name work (the plan calls them Ta2O5_film ... HfO2_film; the catalogue keeps the existing names)
            foreach (var (alias, id) in new[] { ("Ta2O5_film", "Ta2O5"), ("Nb2O5_film", "Nb2O5"), ("HfO2_film", "HfO2"), ("TiO2_film", "TiO2") })
                Assert.Equal(id, MaterialLibrary.Canonical(alias), alias);
        }

        [Test(Category = "materials", Reference = "refractiveindex.info database pages (see each indexDatabase source): n >= 1, k >= 0, increasing wavelength; the model reproduces its table nodes", Tolerance = "1e-12")]
        public void IndexDatabase_Tables_ArePhysical_AndReproducedAtTheirNodes()
        {
            foreach (var id in Films)
            {
                var q = Catalogue.Get(id, "solid").Q("indexDatabase");
                var wl = q.Array("wavelengthsUm"); var n = q.Array("n"); var k = q.Array("k");
                Assert.True(wl.Length == n.Length && n.Length == k.Length && wl.Length >= 50, id + ": table lengths");
                Assert.True(wl[0] <= 0.41 && wl[wl.Length - 1] >= 1.79, id + ": covers 0.41 to 1.79 um");
                for (int i = 0; i < wl.Length; i++)
                {
                    Assert.True(n[i] > 1.0 && n[i] < 3.0, id + ": n at " + wl[i]);
                    Assert.True(k[i] >= 0 && k[i] < 0.05, id + ": k at " + wl[i] + " = " + k[i]);
                    if (i > 0) Assert.True(wl[i] > wl[i - 1], id + ": wavelengths increase");
                }
                var ix = CatalogueModels.Index(q);
                var omega = wl.Select(w => 2 * Math.PI * 2.99792458e8 / (w * 1e-6)).ToArray();
                var got = new double[omega.Length];
                ix.Evaluate(omega, got);
                for (int i = 0; i < wl.Length; i += 7) Assert.Close(n[i], got[i], 1e-12, 0, id + " node " + wl[i]);
            }
        }

        [Test(Category = "materials", Reference = "ordering of the films' indices at 1.03 um (Ta2O5, Nb2O5, TiO2 high; HfO2 middle; Al2O3, SiO2 low), Macleod 'Thin-film optical filters'; and the stated distance of the generic Cauchy fit from the sourced tables", Tolerance = "0.12 in n")]
        public void DefaultCauchyIndex_StaysWithinTheStatedDistanceOfTheSourcedTable()
        {
            double[] om = { 2 * Math.PI * 2.99792458e8 / 1.03e-6 };
            double N(string id, string quantity) { var n = new double[1]; CatalogueModels.Index(Catalogue.Get(id, "solid").Q(quantity)).Evaluate(om, n); return n[0]; }
            foreach (var id in Films)
                Assert.Close(N(id, "indexDatabase"), N(id, "index"), 0.12, 0, id + ": default Cauchy fit against the sourced table at 1.03 um");
            // film families
            double hi = Math.Min(N("Ta2O5", "indexDatabase"), Math.Min(N("Nb2O5", "indexDatabase"), N("TiO2", "indexDatabase")));
            Assert.True(hi > N("HfO2", "indexDatabase") && N("HfO2", "indexDatabase") > N("Al2O3_film", "indexDatabase") && N("Al2O3_film", "indexDatabase") > N("SiO2_film", "indexDatabase"), "index ordering of the film families");
        }

        [Test(Category = "materials", Reference = "K = ceil(Eg / hv) with hv = 1239.842 eV nm / 1030 nm = 1.2037 eV", Tolerance = "exact")]
        public void MultiphotonOrder_FollowsFromTheGap()
        {
            foreach (var id in Films)
            {
                var e = Catalogue.Get(id, "solid");
                double eg = e.Q("bandgapEv").Number("valueEv");
                int expect = (int)Math.Ceiling(eg / (HcEvNm / 1030.0));
                Assert.Equal(expect.ToString(), ((int)e.Q("multiphotonOrder").Number("order")).ToString(), id + ": order from the gap");
                Assert.True(eg > 3.0 && eg < 9.5, id + ": gap in the range of oxides");
            }
            // the gap ordering of the oxides: TiO2 < Nb2O5 < Ta2O5 < HfO2 < Al2O3 < SiO2
            double G(string id) => Catalogue.Get(id, "solid").Q("bandgapEv").Number("valueEv");
            Assert.True(G("TiO2") < G("Nb2O5") && G("Nb2O5") < G("Ta2O5") && G("Ta2O5") < G("HfO2") && G("HfO2") < G("Al2O3_film") && G("Al2O3_film") < G("SiO2_film"), "gap ordering");
        }

        [Test(Category = "materials", Reference = "Jung et al., Optica 8, 811 (2021): n2 = 6.2(23)e-19 m^2/W of IBS tantala at 1550 nm; Mero et al., Opt. Eng. 44(5) (2005): Ta2O5 threshold 0.60 J/cm^2 (30 fs) to 1.8 J/cm^2 (1.3 ps) at 800 nm", Tolerance = "exact")]
        public void PublishedFilmValues_ArePinned_WithTheirStatus()
        {
            var ta = Catalogue.Get("Ta2O5", "solid");
            Assert.Close(6.2e-19, ta.Q("n2").Number("valueM2PerW"), 0, 1e-30, "Ta2O5 n2");
            Assert.Close(0.37, ta.Q("n2").RelativeUncertainty, 0.01, 0, "2.3 of 6.2");
            Assert.True(ta.Q("n2").Status == CatalogueStatus.Verified, "read in the paper");
            Assert.True(MaterialLibrary.BuiltIn("Ta2O5").N2 == 6.2e-19, "the material carries it");
            Assert.True(Catalogue.Get("Nb2O5", "solid").Q("n2").Status == CatalogueStatus.Approximate, "a crude estimate is approximate");
            Assert.Close(1e-18, MaterialLibrary.BuiltIn("Nb2O5").N2, 0, 1e-30, "Nb2O5 n2");
            var d = ta.Q("damage");
            Assert.Close(0.60, d.Array("fluenceJPerCm2")[0], 0, 1e-12, "damage at 30 fs");
            Assert.Close(1.8, d.Array("fluenceJPerCm2")[1], 0, 1e-12, "damage at 1.3 ps");
            Assert.True(d.Status == CatalogueStatus.Unverified, "from a search summary: not verified");
            // the films without a read source keep n2 = 0 (not set)
            foreach (var id in new[] { "HfO2", "TiO2", "Al2O3_film", "SiO2_film" })
                Assert.True(MaterialLibrary.BuiltIn(id).N2 == 0.0, id + " n2 stays unset");
        }

        [Test(Category = "materials", Reference = "Corning HPFS 7980 product brochure (2025-11) for fused silica (used in bulk value for the SiO2 film); Farsi et al., J. Appl. Phys. 111, 043101 (2012) for the Ta2O5 film", Tolerance = "exact")]
        public void ThermalValues_ArePinned_WithSourceAndUnverifiedStatus()
        {
            var silica = new[] { ("thermalConductivityWPerMK", "valueWPerMK", 1.38), ("thermalExpansionPerK", "valuePerK", 0.52e-6), ("poissonRatio", "value", 0.16), ("dnDTPerK", "valuePerK", 9.6e-6), ("heatCapacityJPerM3K", "valueJPerM3K", 1.694e6) };
            var tantala = new[] { ("thermalConductivityWPerMK", "valueWPerMK", 0.4), ("thermalExpansionPerK", "valuePerK", 4.8e-6), ("dnDTPerK", "valuePerK", 17e-6), ("heatCapacityJPerM3K", "valueJPerM3K", 1.4e6) };
            foreach (var (id, values) in new[] { ("FusedSilica", silica), ("SiO2_film", silica), ("Ta2O5", tantala) })
                foreach (var (name, key, value) in values)
                {
                    var q = Catalogue.Get(id, "solid").Q(name);
                    Assert.Close(value, q.Number(key), 0, 0, id + "." + name);
                    Assert.True(q.Source.Contains(id == "Ta2O5" ? "111, 043101" : "HPFS"), id + "." + name + " names its source");
                    Assert.True(q.Status == CatalogueStatus.Unverified && q.Uncertainty.Length > 0, id + "." + name + " is unverified and states its uncertainty");
                }
            // no value was read for these: none is given
            Assert.True(!Catalogue.Get("Ta2O5", "solid").Quantities.ContainsKey("poissonRatio"), "no Poisson ratio of tantala");
            foreach (var id in new[] { "HfO2", "Nb2O5", "TiO2", "Al2O3_film" })
                Assert.True(!Catalogue.Get(id, "solid").Quantities.ContainsKey("thermalConductivityWPerMK"), id + ": no thermal values");
        }
    }
}
