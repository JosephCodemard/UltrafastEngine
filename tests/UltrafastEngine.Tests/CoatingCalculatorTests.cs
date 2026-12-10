// CoatingCalculatorTests.cs -- the thick-substrate (incoherent) option of `coatings.response`, `coatings.material` and the calculator commands
// of the coatings plugin (admittance, ellipsometry, map, band average, loss budget, LIDT ranking).
//
// Analytic references: a bare lossless slab has T = (1 - R)^2 / (1 - R^2), R = ((n - 1) / (n + 1))^2; an absorbing slab T = (1 - R)^2 tau / (1 - R^2 tau^2)
// with tau = exp(-4 pi k d / lambda); a quarter-wave anti-reflection layer on the front removes the front reflection (R_total = R of the bare back face);
// a quarter-wave layer has Y = n^2 / n_s; a bare dielectric has psi = 0 at the Brewster angle.
using System;
using System.Linq;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings plugin: substrate and calculators")]
    public class CoatingCalculatorTests
    {
        private const double L0 = 1.0e-6;
        private static JsonObject Req(string json) => JsonValue.Parse(json).AsObject();

        private static JsonObject Slab(string substrate, string layers, string slab, string pol = "s", double aoi = 0)
            => CoatingsCommands.Response(Req("{\"stack\": {\"incident\": {\"n\": 1.0}, \"substrate\": " + substrate + ", \"layers\": [" + layers + "]}, \"wavelengthsM\": [1e-6, 1.1e-6], \"aoiDeg\": "
                + aoi.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", \"pol\": \"" + pol + "\", \"substrateSlab\": " + slab + "}")).GetObject(pol).GetObject("incoherent");

        [Test(Category = "coatings", Reference = "Bare lossless slab (Born and Wolf 7.6, incoherent sum of the multiple reflections): R_total = 2R/(1+R), T = (1-R)^2/(1-R^2) = (1-R)/(1+R), R = ((n-1)/(n+1))^2", Tolerance = "1e-12")]
        public void BareSlab_Lossless_MatchesTheIncoherentClosedForm()
        {
            double n = 1.5, R = Math.Pow((n - 1) / (n + 1), 2);
            var o = Slab("{\"n\": 1.5}", "", "{\"thicknessM\": 1e-3}");
            for (int i = 0; i < 2; i++)
            {
                Assert.Close((1 - R) * (1 - R) / (1 - R * R), o.GetDoubleArray("transmittance")[i], 0, 1e-12, "T");
                Assert.Close(2 * R / (1 + R), o.GetDoubleArray("reflectance")[i], 0, 1e-12, "R");
                Assert.Close(0, o.GetDoubleArray("absorptance")[i], 0, 1e-12, "A");
            }
        }

        [Test(Category = "coatings", Reference = "Fresnel equations for s polarisation at 40 degrees in the incoherent slab formula: T = (1-R)^2/(1-R^2) with R = rs^2", Tolerance = "1e-12")]
        public void BareSlab_Oblique_UsesTheFresnelCoefficientOfEachFace()
        {
            double n = 1.5, th = 40 * Math.PI / 180, ct = Math.Cos(th), cs = Math.Sqrt(1 - Math.Pow(Math.Sin(th) / n, 2));
            double rs = (ct - n * cs) / (ct + n * cs), R = rs * rs;
            var o = Slab("{\"n\": 1.5}", "", "{\"thicknessM\": 2e-3}", "s", 40);
            Assert.Close((1 - R) * (1 - R) / (1 - R * R), o.GetDoubleArray("transmittance")[0], 0, 1e-12, "T(s, 40 deg)");
            double rp = (n * ct - cs) / (n * ct + cs), Rp = rp * rp;
            var op = Slab("{\"n\": 1.5}", "", "{\"thicknessM\": 2e-3}", "p", 40);
            Assert.Close((1 - Rp) * (1 - Rp) / (1 - Rp * Rp), op.GetDoubleArray("transmittance")[0], 0, 1e-12, "T(p, 40 deg)");
        }

        [Test(Category = "coatings", Reference = "Absorbing slab, incoherent sum: T = (1-R)^2 tau/(1-R^2 tau^2), R_total = R + (1-R)^2 R tau^2/(1-R^2 tau^2), tau = exp(-alpha d), alpha = 4 pi k / lambda (normal incidence, k << n)", Tolerance = "1e-12 (the interface R uses n only)")]
        public void AbsorbingSlab_FollowsBeerLambert_AndClosesEnergy()
        {
            double n = 1.5, k = 1e-5, d = 1e-3, R = Math.Pow((n - 1) / (n + 1), 2);
            var o = Slab("{\"n\": 1.5, \"k\": 1e-5}", "", "{\"thicknessM\": 1e-3}");
            for (int i = 0; i < 2; i++)
            {
                double lam = new[] { 1e-6, 1.1e-6 }[i], tau = Math.Exp(-4 * Math.PI * k / lam * d), den = 1 - R * R * tau * tau;
                Assert.Close(tau, o.GetDoubleArray("singlePassTransmission")[i], 0, 1e-12, "tau");
                Assert.Close((1 - R) * (1 - R) * tau / den, o.GetDoubleArray("transmittance")[i], 0, 1e-12, "T");
                Assert.Close(R + (1 - R) * (1 - R) * R * tau * tau / den, o.GetDoubleArray("reflectance")[i], 0, 1e-12, "R");
                double a = 1 - o.GetDoubleArray("reflectance")[i] - o.GetDoubleArray("transmittance")[i];
                Assert.Close(a, o.GetDoubleArray("absorptance")[i], 0, 1e-12, "A = 1 - R - T");
                Assert.True(a > 0.1, "a slab with alpha d = 0.1 absorbs");
            }
        }

        [Test(Category = "coatings", Reference = "A quarter-wave layer n = sqrt(n_s) on a substrate removes the front reflection at the design wavelength (Macleod ch. 3): R1 = R1' = 0, T1 = T1' = 1, so R_total = R of the bare back face = 0.04 and T = 0.96", Tolerance = "1e-12")]
        public void AntiReflectionFront_LeavesTheBackFaceReflection()
        {
            double ns = 1.5, nl = Math.Sqrt(ns), d = L0 / (4 * nl);
            var o = Slab("{\"n\": 1.5}", "{\"n\": " + nl.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ", \"thicknessM\": " + d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "}", "{\"thicknessM\": 5e-4}");
            double R0 = Math.Pow((ns - 1) / (ns + 1), 2);
            Assert.Close(0, o.GetDoubleArray("frontReflectance")[0], 0, 1e-12, "front R");
            Assert.Close(R0, o.GetDoubleArray("reflectance")[0], 0, 1e-12, "R of the back face only");
            Assert.Close(1 - R0, o.GetDoubleArray("transmittance")[0], 0, 1e-12, "T");
        }

        [Test(Category = "coatings", Reference = "Energy conservation R + T + A = 1 of the incoherent sum for lossless front and back quarter-wave mirrors, and A > 0 when the back stack has an absorbing layer", Tolerance = "1e-12")]
        public void FrontAndBackStacks_ConserveEnergy()
        {
            string mirror = string.Join(",", Enumerable.Range(0, 6).Select(i => i % 2 == 0 ? "{\"n\": 2.3, \"qwot\": 1}" : "{\"n\": 1.45, \"qwot\": 1}"));
            var req = "{\"stack\": {\"incident\": {\"n\": 1.0}, \"substrate\": {\"n\": 1.5}, \"designWavelengthM\": 1e-6, \"layers\": [" + mirror + "]}, \"wavelengthsM\": [0.97e-6, 1e-6, 1.04e-6], \"aoiDeg\": 25, \"pol\": \"both\", \"substrateSlab\": {\"thicknessM\": 1e-3, \"back\": {\"designWavelengthM\": 1e-6, \"layers\": [" + mirror + "]}}}";
            var o = CoatingsCommands.Response(Req(req));
            foreach (var pn in new[] { "s", "p" })
            {
                var inc = o.GetObject(pn).GetObject("incoherent");
                for (int i = 0; i < 3; i++)
                    Assert.Close(1, inc.GetDoubleArray("reflectance")[i] + inc.GetDoubleArray("transmittance")[i], 0, 1e-12, "R + T (" + pn + ")");
            }
            var lossy = req.Replace("\"back\": {\"designWavelengthM\": 1e-6, \"layers\": [", "\"back\": {\"designWavelengthM\": 1e-6, \"layers\": [{\"n\": 2.0, \"k\": 0.001, \"thicknessM\": 2e-7},");
            var a = CoatingsCommands.Response(Req(lossy)).GetObject("s").GetObject("incoherent").GetDoubleArray("absorptance");
            Assert.True(a.All(x => x > 1e-5 && x < 1), "an absorbing back layer absorbs");
        }

        [Test(Category = "coatings", Reference = "Sellmeier fused silica catalogue index through ThinFilm.ComplexIndex; epsilon = (n + ik)^2 = n^2 - k^2 + 2 i n k; the catalogue band gap with its status", Tolerance = "1e-12")]
        public void MaterialCommand_ReturnsIndexEpsilonAndBandGap()
        {
            var o = CalculatorCommands.MaterialCommand(Req("{\"name\": \"Ta2O5_film\", \"wavelengthsM\": [8e-7, 1.03e-6], \"epsilon\": true}"));
            var n = o.GetDoubleArray("n"); var k = o.GetDoubleArray("k");
            for (int i = 0; i < 2; i++)
            {
                Assert.Close(n[i] * n[i] - k[i] * k[i], o.GetDoubleArray("epsilonRe")[i], 0, 1e-12, "Re eps");
                Assert.Close(2 * n[i] * k[i], o.GetDoubleArray("epsilonIm")[i], 0, 1e-12, "Im eps");
                Assert.True(n[i] > 2.0 && n[i] < 2.3, "tantala index");
            }
            var bg = o.GetObject("bandgap");
            Assert.True(bg != null && bg.GetDouble("valueEv", 0) > 3 && bg.GetDouble("valueEv", 0) < 5, "band gap in the catalogue");
            Assert.True(bg.GetString("status") == "unverified", "the film band gap is flagged unverified");
            Assert.True(CalculatorCommands.MaterialCommand(Req("{\"name\": \"Air\", \"wavelengthsM\": [1e-6]}")).GetObject("bandgap") == null, "no band gap for air");
        }

        private const string QwStack = "{\"incident\": {\"n\": 1.0}, \"substrate\": {\"n\": 1.5}, \"designWavelengthM\": 1e-6, \"layers\": [{\"n\": 2.0, \"qwot\": 1}]}";

        [Test(Category = "coatings", Reference = "Macleod admittance diagram: a quarter-wave layer of index n on a substrate of admittance eta_s ends at Y = n^2 / eta_s; r = (eta0 - Y)/(eta0 + Y)", Tolerance = "1e-12")]
        public void Admittance_QuarterWaveLayer_EndsAtNSquaredOverSubstrate()
        {
            var o = CalculatorCommands.Admittance(Req("{\"stack\": " + QwStack + ", \"wavelengthM\": 1e-6, \"pol\": \"s\", \"pointsPerLayer\": 5}"));
            double y = 4.0 / 1.5;
            Assert.Close(y, o.GetDouble("stackAdmittanceRe", 0), 0, 1e-12, "Y");
            Assert.Close(0, o.GetDouble("stackAdmittanceIm", 1), 0, 1e-12, "Im Y");
            Assert.Close(Math.Pow((1 - y) / (1 + y), 2), o.GetDouble("reflectance", 0), 0, 1e-12, "R");
            Assert.Close(1.0, o.GetArray("layers")[0].AsObject().GetDouble("qwot", 0), 0, 1e-12, "qwot");
            Assert.Close(1.5, o.GetArray("layers")[0].AsObject().GetDoubleArray("locusRe")[0], 0, 1e-12, "the locus starts at eta_s");
            var r = CoatingsCommands.Response(Req("{\"stack\": " + QwStack + ", \"wavelengthsM\": [1e-6], \"pol\": \"s\"}")).GetObject("s");
            Assert.Close(r.GetDoubleArray("reflectance")[0], o.GetDouble("reflectance", 0), 0, 1e-9, "R equals coatings.response");
        }

        [Test(Category = "coatings", Reference = "Brewster angle atan(n2/n1): r_p = 0 so psi = 0; the ellipsometry sign has Delta = 180 degrees below and 0 above (Azzam and Bashara)", Tolerance = "1e-9")]
        public void Ellipsometry_BareSubstrate_HasZeroPsiAtBrewster()
        {
            string bare = "{\"incident\": {\"n\": 1.0}, \"substrate\": {\"n\": 1.5}, \"layers\": []}";
            double brew = Math.Atan(1.5) * 180 / Math.PI;
            Func<double, JsonObject> at = a => CalculatorCommands.Ellipsometry(Req("{\"stack\": " + bare + ", \"wavelengthsM\": [1e-6], \"aoiDeg\": " + a.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "}"));
            Assert.Close(0, at(brew).GetDoubleArray("psiDeg")[0], 0, 1e-9, "psi at Brewster");
            Assert.Close(180, Math.Abs(at(brew - 3).GetDoubleArray("deltaDeg")[0]), 0, 1e-9, "Delta below Brewster");
            Assert.Close(0, at(brew + 3).GetDoubleArray("deltaDeg")[0], 0, 1e-9, "Delta above Brewster");
            Assert.Close(0, Math.Abs(at(0).GetDoubleArray("deltaDeg")[0]) - 180, 0, 1e-9, "rho = -1 at normal incidence");
        }

        [Test(Category = "coatings", Reference = "Fresnel reflectance of one interface; R + T = 1; the map of a single interface equals the closed form at every angle; flat band average equals R; closure of the loss budget with a lossy layer", Tolerance = "1e-9")]
        public void MapBandLossBudget_AgreeWithClosedForms()
        {
            string bare = "{\"incident\": {\"n\": 1.0}, \"substrate\": {\"n\": 1.5}, \"layers\": []}";
            var m = CalculatorCommands.Map(Req("{\"stack\": " + bare + ", \"wavelengthsM\": [9e-7, 1e-6], \"aoiDegs\": [0, 30, 60], \"quantities\": [\"R\", \"T\"], \"pol\": \"s\"}"));
            var rows = m.GetArray("R").Select(v => v.AsDoubleArray()).ToArray(); var ts = m.GetArray("T").Select(v => v.AsDoubleArray()).ToArray();
            double[] ang = { 0, 30, 60 };
            for (int a = 0; a < 3; a++)
            {
                double th = ang[a] * Math.PI / 180, ct = Math.Cos(th), cs = Math.Sqrt(1 - Math.Pow(Math.Sin(th) / 1.5, 2));
                double rs = (ct - 1.5 * cs) / (ct + 1.5 * cs);
                Assert.Close(rs * rs, rows[a][1], 0, 1e-9, "R(" + ang[a] + ")");
                Assert.Close(1, rows[a][1] + ts[a][1], 0, 1e-9, "R + T");
            }
            var b = CalculatorCommands.Band(Req("{\"stack\": " + bare + ", \"wavelengthsM\": [9e-7, 1e-6, 1.1e-6], \"aoiDeg\": 0, \"threshold\": 0.05}"));
            Assert.Close(0.04, b.GetDouble("mean", 0), 0, 1e-9, "flat band mean");
            Assert.Close(0, b.GetObject("bandAboveThreshold").GetDouble("widthM", -1), 0, 0, "no band above 0.05 when R = 0.04");
            string lossy = "{\"incident\": {\"n\": 1.0}, \"substrate\": {\"n\": 1.5}, \"layers\": [{\"n\": 2.0, \"k\": 0.002, \"thicknessM\": 1.3e-7}, {\"n\": 1.45, \"thicknessM\": 1.7e-7}]}";
            var lb = CalculatorCommands.LossBudget(Req("{\"stack\": " + lossy + ", \"wavelengthM\": 1e-6, \"aoiDeg\": 40, \"pol\": \"p\"}"));
            Assert.Close(0, lb.GetDouble("closure", 1), 0, 1e-9, "closure");
            Assert.True(lb.GetDouble("totalAbsorbed", 0) > 1e-4, "the lossy layer absorbs");
            Assert.Close(0, lb.GetArray("layers")[1].AsObject().GetDouble("absorbedFraction", 1), 0, 1e-12, "the lossless layer absorbs nothing");
        }

        [Test(Category = "coatings", Reference = "F_th = c Eg^p (tau/tau_ref)^0.3 (Mero et al., PRB 71, 115109, 2005): the ranking sorts layers by F_th over the peak local intensity; band gaps come from the request, else the catalogue (status kept), else an unverified table", Tolerance = "1e-12")]
        public void LidtRanking_ReadsCatalogueBandGaps_AndExplicitOnesWin()
        {
            string st = "{\"kind\": \"quarterWave\", \"design\": \"(HL)^3 H\", \"H\": \"Ta2O5_film\", \"L\": \"SiO2_film\", \"designWavelengthM\": 1.03e-6}";
            var o = CalculatorCommands.Lidt(Req("{\"stack\": " + st + ", \"wavelengthM\": 1.03e-6, \"pulseS\": 1e-13}"));
            var rank = o.GetArray("ranking").Select(v => v.AsObject()).ToList();
            Assert.True(rank.Count == 7, "all layers ranked");
            var tant = rank.First(r => r.GetString("name").StartsWith("Ta2O5"));
            Assert.True(tant.GetString("bandgapStatus").StartsWith("catalogue"), "band gap read from the catalogue: " + tant.GetString("bandgapStatus"));
            Assert.Close(CalculatorCommands.BandGap("Ta2O5").Value.ev * Math.Pow(0.1, 0.3), tant.GetDouble("damageFluenceJPerCm2", 0), 0, 1e-12, "F_th");
            Assert.Close(1.0, rank[0].GetDouble("relativeToLimit", 0), 0, 1e-12, "the limiting layer is 1");
            var u = CalculatorCommands.Lidt(Req("{\"stack\": " + st + ", \"wavelengthM\": 1.03e-6, \"pulseS\": 1e-12, \"bandgapEv\": {\"Ta2O5\": 2.0}}"));
            var tu = u.GetArray("ranking").Select(v => v.AsObject()).First(r => r.GetString("name").StartsWith("Ta2O5"));
            Assert.Close(2.0, tu.GetDouble("bandgapEv", 0), 0, 1e-12, "explicit band gap");
            Assert.True(tu.GetString("bandgapStatus") == "user", "status user");
        }
    }
}
