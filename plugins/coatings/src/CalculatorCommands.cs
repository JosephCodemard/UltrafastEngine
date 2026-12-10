// CalculatorCommands.cs -- the design calculators of the coatings plugin as JSON commands (the same numbers as the Python calculators in
// ultrafast_coatings.analysis, so `ultrafast command coatings.<name> request.json` needs no Python).
//
//   coatings.material       {name, wavelengthsM, epsilon = false} -> n, k (and epsilonRe / epsilonIm) of a catalogue material, its band gap with status
//   coatings.admittance     {stack, wavelengthM, aoiDeg, pol = "s" | "p", pointsPerLayer = 0} -> admittance of every interface, stack admittance, r, R, layers (qwot, deltaRad)
//   coatings.ellipsometry   {stack, wavelengthsM, aoiDeg, timeConvention = "exp(-iwt)" | "exp(+iwt)"} -> psiDeg, deltaDeg (rho = -r_p / r_s of the engine)
//   coatings.map            {stack, wavelengthsM, aoiDegs, quantities = ["R", "GD", "GDD"], pol = "s" | "p" | "avg"} -> one [angle][wavelength] array per quantity
//   coatings.band_average   {stack, wavelengthsM, aoiDeg, pol, quantity = "R", weights?, threshold?, centreM?} -> mean, minimum, maximum (and the band above threshold)
//   coatings.loss_budget    {stack, wavelengthM, aoiDeg, pol} -> absorbed fraction per layer, share, closure against the absorptance
//   coatings.lidt_ranking   {stack, wavelengthM, aoiDeg, pol, pulseS, bandgapEv {}, damageFluenceJPerCm2 {}, ...} -> layers ranked by the incident fluence at the model threshold
// Conventions as the core: exp(-i omega t), N = n + i k, eta = N cos(theta) (s) or N / cos(theta) (p), r = (eta0 - Y) / (eta0 + Y).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    public static class CalculatorCommands
    {
        public static readonly string[] Names = { "coatings.material", "coatings.admittance", "coatings.ellipsometry", "coatings.map", "coatings.band_average",
            "coatings.loss_budget", "coatings.lidt_ranking" };
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private static readonly Complex I = Complex.ImaginaryOne;

        /// <summary>Typical literature band gaps (eV) for film materials the catalogue does not hold; unverified, replaced by any value of the request or of the catalogue.</summary>
        private static readonly Dictionary<string, double> FallbackBandgapEv = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
            { ["ZrO2"] = 5.0, ["Sc2O3"] = 6.0, ["Y2O3"] = 5.6 };

        public static JsonObject Run(string name, JsonObject req)
        {
            switch (name)
            {
                case "coatings.material": return MaterialCommand(req);
                case "coatings.admittance": return Admittance(req);
                case "coatings.ellipsometry": return Ellipsometry(req);
                case "coatings.map": return Map(req);
                case "coatings.band_average": return Band(req);
                case "coatings.loss_budget": return LossBudget(req);
                case "coatings.lidt_ranking": return Lidt(req);
                default: throw new JsonException("unknown coatings command " + name);
            }
        }

        // ------------------------------------------------------------------------------------------------ material

        /// <summary>The band gap of a catalogue material: (value in eV, status, source, uncertainty), or null when the catalogue has none.</summary>
        public static (double ev, string status, string source, string uncertainty)? BandGap(string name)
        {
            CatalogueEntry e;
            try { e = Catalogue.Find(name); } catch (Exception) { return null; }
            var q = e?.TryQ("bandgapEv");
            if (q != null && q.Has("valueEv")) return (q.Number("valueEv"), q.Status.ToString().ToLowerInvariant(), q.Source, q.Uncertainty);
            q = e?.TryQ("ionization");
            if (q != null && q.Has("bandGapEv")) return (q.Number("bandGapEv"), q.Status.ToString().ToLowerInvariant(), q.Source, q.Uncertainty);
            return null;
        }

        public static JsonObject MaterialCommand(JsonObject req)
        {
            string name = req.GetRequiredString("name", "coatings.material");
            var wl = req.GetDoubleArray("wavelengthsM") ?? throw new JsonException("coatings.material needs wavelengthsM (m).");
            bool eps = req.GetBool("epsilon", false);
            var m = MaterialLibrary.BuiltIn(name);
            var n = new double[wl.Length]; var k = new double[wl.Length];
            for (int i = 0; i < wl.Length; i++)
            {
                var nc = ThinFilm.ComplexIndex(m, 2 * Math.PI * C / wl[i]);
                n[i] = nc.Real; k[i] = nc.Imaginary;
            }
            var o = new JsonObject().Set("name", name).Set("wavelengthsM", JsonValue.FromArray(wl)).Set("n", JsonValue.FromArray(n)).Set("k", JsonValue.FromArray(k));
            if (eps)
            {
                o.Set("epsilonRe", JsonValue.FromArray(n.Zip(k, (a, b) => a * a - b * b))).Set("epsilonIm", JsonValue.FromArray(n.Zip(k, (a, b) => 2 * a * b)));
            }
            o.Set("n2M2PerW", m.N2).Set("indexModel", m.Index.Description);
            var bg = BandGap(name);
            o.Set("bandgap", bg == null ? JsonValue.Null : new JsonObject().Set("valueEv", bg.Value.ev).Set("status", bg.Value.status).Set("source", bg.Value.source).Set("uncertainty", bg.Value.uncertainty));
            return o;
        }

        // ------------------------------------------------------------------------------------------------ helpers

        private static bool Pol(JsonObject req, string fallback = "s")
        {
            string pol = req.GetString("pol", fallback).ToLowerInvariant();
            if (pol != "s" && pol != "p") throw new JsonException("pol must be \"s\" or \"p\" for this command.");
            return pol == "p";
        }

        private static Complex Eta(Complex n, Complex cos, bool p) => p ? n / cos : n * cos;

        public static JsonObject Admittance(JsonObject req)
        {
            var stack = Stack.FromJson(req.GetObject("stack"));
            double lam = req.GetRequiredDouble("wavelengthM", "coatings.admittance");
            double th = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            bool p = Pol(req);
            int pts = Math.Max(0, req.GetInt("pointsPerLayer", 0));
            double w = 2 * Math.PI * C / lam, k0 = 2 * Math.PI / lam;
            double xi = StackAnalysis.Xi(stack, w, th);
            var n0 = ThinFilm.ComplexIndex(stack.Incident, w); var ns = ThinFilm.ComplexIndex(stack.Substrate, w);
            var eta0 = Eta(n0, ThinFilm.CosTheta(n0, xi), p); var etaS = Eta(ns, ThinFilm.CosTheta(ns, xi), p);
            int L = stack.Layers.Count;
            var iface = new Complex[L]; var layers = new JsonArray();
            var rows = new JsonObject[L];
            Complex y = etaS;
            for (int j = L - 1; j >= 0; j--)
            {
                var lay = stack.Layers[j];
                var nj = ThinFilm.ComplexIndex(lay.Material, w); var cj = ThinFilm.CosTheta(nj, xi);
                var eta = Eta(nj, cj, p); var delta = k0 * nj * lay.ThicknessM * cj;
                var row = new JsonObject().Set("name", stack.LayerNames[j]).Set("n", nj.Real).Set("k", nj.Imaginary).Set("thicknessM", lay.ThicknessM)
                    .Set("qwot", 4 * (nj * lay.ThicknessM * cj).Real / lam).Set("deltaRad", delta.Real);
                if (pts > 1)
                {
                    var re = new double[pts]; var im = new double[pts];
                    for (int i = 0; i < pts; i++) { var yy = Lift(y, delta * ((double)i / (pts - 1)), eta); re[i] = yy.Real; im[i] = yy.Imaginary; }
                    row.Set("locusRe", JsonValue.FromArray(re)).Set("locusIm", JsonValue.FromArray(im));
                }
                y = Lift(y, delta, eta);
                iface[j] = y; rows[j] = row;
            }
            foreach (var r in rows) layers.Add(r);
            var rr = (eta0 - y) / (eta0 + y);
            return new JsonObject().Set("wavelengthM", lam).Set("aoiDeg", req.GetDouble("aoiDeg", 0)).Set("pol", p ? "p" : "s")
                .Set("incidentAdmittanceRe", eta0.Real).Set("incidentAdmittanceIm", eta0.Imaginary).Set("substrateAdmittanceRe", etaS.Real).Set("substrateAdmittanceIm", etaS.Imaginary)
                .Set("interfaceAdmittanceRe", JsonValue.FromArray(iface.Select(v => v.Real))).Set("interfaceAdmittanceIm", JsonValue.FromArray(iface.Select(v => v.Imaginary)))
                .Set("stackAdmittanceRe", y.Real).Set("stackAdmittanceIm", y.Imaginary).Set("rRe", rr.Real).Set("rIm", rr.Imaginary)
                .Set("reflectance", rr.Real * rr.Real + rr.Imaginary * rr.Imaginary).Set("layers", layers);
        }

        private static Complex Lift(Complex yIn, Complex delta, Complex eta)
        {
            var b = Complex.Cos(delta) - I * Complex.Sin(delta) / eta * yIn;
            var c = -I * eta * Complex.Sin(delta) + Complex.Cos(delta) * yIn;
            return c / b;
        }

        public static JsonObject Ellipsometry(JsonObject req)
        {
            var stack = Stack.FromJson(req.GetObject("stack"));
            var wl = req.GetDoubleArray("wavelengthsM") ?? throw new JsonException("coatings.ellipsometry needs wavelengthsM (m).");
            double th = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            string conv = req.GetString("timeConvention", "exp(-iwt)");
            if (conv != "exp(-iwt)" && conv != "exp(+iwt)") throw new JsonException("timeConvention must be \"exp(-iwt)\" or \"exp(+iwt)\".");
            var psi = new double[wl.Length]; var del = new double[wl.Length];
            for (int i = 0; i < wl.Length; i++)
            {
                double w = 2 * Math.PI * C / wl[i]; double xi = StackAnalysis.Xi(stack, w, th);
                var rs = StackAnalysis.Solve(stack, w, xi, false).R; var rp = StackAnalysis.Solve(stack, w, xi, true).R;
                var rho = -rp / rs;
                if (conv == "exp(+iwt)") rho = Complex.Conjugate(rho);
                psi[i] = Math.Atan(rho.Magnitude) * 180 / Math.PI; del[i] = Math.Atan2(rho.Imaginary, rho.Real) * 180 / Math.PI;
            }
            return new JsonObject().Set("wavelengthsM", JsonValue.FromArray(wl)).Set("aoiDeg", req.GetDouble("aoiDeg", 0)).Set("timeConvention", conv)
                .Set("psiDeg", JsonValue.FromArray(psi)).Set("deltaDeg", JsonValue.FromArray(del));
        }

        private static readonly string[] QuantityNames = { "R", "T", "A", "GD", "GDD", "TOD" };

        private static double Quantity(ResponsePoint r, string q)
        {
            switch (q)
            {
                case "R": return r.Reflectance;
                case "T": return r.Transmittance;
                case "A": return r.Absorptance;
                case "GD": return r.GroupDelayS * 1e15;
                case "GDD": return r.GddS2 * 1e30;
                default: return r.TodS3 * 1e45;
            }
        }

        private static double[] Series(Stack stack, double[] wl, double aoiDeg, string pol, string q, bool hold)
        {
            double th = aoiDeg * Math.PI / 180;
            return wl.Select(l =>
            {
                if (pol == "avg") return 0.5 * (Quantity(StackAnalysis.Response(stack, l, th, false, hold), q) + Quantity(StackAnalysis.Response(stack, l, th, true, hold), q));
                return Quantity(StackAnalysis.Response(stack, l, th, pol == "p", hold), q);
            }).ToArray();
        }

        private static string ReadPol(JsonObject req)
        {
            string pol = req.GetString("pol", "s").ToLowerInvariant();
            if (pol != "s" && pol != "p" && pol != "avg") throw new JsonException("pol must be \"s\", \"p\" or \"avg\".");
            return pol;
        }

        private static string[] ReadQuantities(JsonObject req, string[] fallback)
        {
            var qs = req.GetArray("quantities")?.Select(v => v.AsString()).ToArray() ?? fallback;
            foreach (var q in qs) if (!QuantityNames.Contains(q)) throw new JsonException("unknown quantity \"" + q + "\"; choose from " + string.Join(", ", QuantityNames) + ".");
            return qs;
        }

        public static JsonObject Map(JsonObject req)
        {
            var stack = Stack.FromJson(req.GetObject("stack"));
            var wl = req.GetDoubleArray("wavelengthsM") ?? throw new JsonException("coatings.map needs wavelengthsM (m).");
            var angles = req.GetDoubleArray("aoiDegs") ?? throw new JsonException("coatings.map needs aoiDegs (degrees).");
            string pol = ReadPol(req); var qs = ReadQuantities(req, new[] { "R", "GD", "GDD" });
            bool hold = req.GetBool("holdKx", false);
            var o = new JsonObject().Set("wavelengthsM", JsonValue.FromArray(wl)).Set("aoiDeg", JsonValue.FromArray(angles)).Set("pol", pol);
            foreach (var q in qs) o.Set(q, JsonValue.FromMatrix(angles.Select(a => Series(stack, wl, a, pol, q, hold)).ToArray()));
            return o;
        }

        public static JsonObject Band(JsonObject req)
        {
            var stack = Stack.FromJson(req.GetObject("stack"));
            var wl = req.GetDoubleArray("wavelengthsM") ?? throw new JsonException("coatings.band_average needs wavelengthsM (m, ascending).");
            double aoi = req.GetDouble("aoiDeg", 0); string pol = ReadPol(req); string q = ReadQuantities(new JsonObject().Set("quantities", new JsonArray(new JsonValue[] { req.GetString("quantity", "R") })), null)[0];
            var vals = Series(stack, wl, aoi, pol, q, false);
            var wts = req.GetDoubleArray("weights") ?? wl.Select(_ => 1.0).ToArray();
            if (wts.Length != wl.Length) throw new JsonException("weights must have one value per wavelength.");
            double num = 0, den = 0;
            for (int i = 0; i + 1 < wl.Length; i++) { double h = wl[i + 1] - wl[i]; num += 0.5 * h * (wts[i] * vals[i] + wts[i + 1] * vals[i + 1]); den += 0.5 * h * (wts[i] + wts[i + 1]); }
            var o = new JsonObject().Set("quantity", q).Set("mean", num / den).Set("minimum", vals.Min()).Set("maximum", vals.Max()).Set("values", JsonValue.FromArray(vals));
            if (req.Has("threshold"))
            {
                double thr = req.GetRequiredDouble("threshold", "coatings.band_average");
                int i0 = req.Has("centreM") ? Enumerable.Range(0, wl.Length).OrderBy(i => Math.Abs(wl[i] - req.GetDouble("centreM", 0))).First() : Array.IndexOf(vals, vals.Max());
                double centre = req.Has("centreM") ? req.GetDouble("centreM", 0) : wl[i0];
                var b = new JsonObject().Set("centreM", centre);
                if (vals[i0] <= thr) b.Set("widthM", 0.0).Set("lowerM", double.NaN).Set("upperM", double.NaN);
                else
                {
                    int lo = i0, hi = i0;
                    while (lo > 0 && vals[lo - 1] > thr) lo--;
                    while (hi < wl.Length - 1 && vals[hi + 1] > thr) hi++;
                    double lower = lo == 0 ? double.NaN : wl[lo - 1] + (thr - vals[lo - 1]) * (wl[lo] - wl[lo - 1]) / (vals[lo] - vals[lo - 1]);
                    double upper = hi == wl.Length - 1 ? double.NaN : wl[hi] + (thr - vals[hi]) * (wl[hi + 1] - wl[hi]) / (vals[hi + 1] - vals[hi]);
                    b.Set("widthM", upper - lower).Set("lowerM", lower).Set("upperM", upper);
                }
                o.Set("bandAboveThreshold", b);
            }
            return o.Set("wavelengthsM", JsonValue.FromArray(wl));
        }

        public static JsonObject LossBudget(JsonObject req)
        {
            var stack = Stack.FromJson(req.GetObject("stack"));
            double lam = req.GetRequiredDouble("wavelengthM", "coatings.loss_budget");
            bool p = Pol(req); double th = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            var fm = CoatingsCommands.FieldMap(new JsonObject().Set("stack", req.GetObject("stack")).Set("wavelengthM", lam).Set("aoiDeg", req.GetDouble("aoiDeg", 0)).Set("pol", p ? "p" : "s").Set("pointsPerLayer", 2));
            var resp = StackAnalysis.Response(stack, lam, th, p);
            var rows = fm.GetArray("layers").Select(l => l.AsObject()).ToList();
            double total = rows.Sum(r => r.GetDouble("absorbedFraction", 0));
            var arr = new JsonArray();
            for (int j = 0; j < rows.Count; j++)
            {
                double a = rows[j].GetDouble("absorbedFraction", 0);
                arr.Add(new JsonObject().Set("name", stack.LayerNames[j]).Set("thicknessM", rows[j].GetDouble("thicknessM", 0)).Set("absorbedFraction", a).Set("share", total > 0 ? a / total : 0.0));
            }
            return new JsonObject().Set("layers", arr).Set("totalAbsorbed", total).Set("absorptance", resp.Absorptance).Set("closure", total - resp.Absorptance)
                .Set("reflectance", resp.Reflectance).Set("transmittance", resp.Transmittance);
        }

        public static JsonObject Lidt(JsonObject req)
        {
            var stack = Stack.FromJson(req.GetObject("stack"));
            double lam = req.GetRequiredDouble("wavelengthM", "coatings.lidt_ranking");
            bool p = Pol(req);
            double pulse = req.GetDouble("pulseS", 1e-12), refPulse = req.GetDouble("referencePulseS", 1e-12);
            double q = req.GetDouble("tauExponent", 0.3), pe = req.GetDouble("bandgapExponent", 1.0), scale = req.GetDouble("fluenceScaleJPerCm2PerEv", 1.0);
            var bgUser = req.GetObject("bandgapEv") ?? new JsonObject(); var fUser = req.GetObject("damageFluenceJPerCm2") ?? new JsonObject();
            var fm = CoatingsCommands.FieldMap(new JsonObject().Set("stack", req.GetObject("stack")).Set("wavelengthM", lam).Set("aoiDeg", req.GetDouble("aoiDeg", 0)).Set("pol", p ? "p" : "s").Set("pointsPerLayer", 64));
            var layers = fm.GetArray("layers").Select(l => l.AsObject()).ToList();
            var rows = new List<(JsonObject o, double allowed)>(); var unranked = new JsonArray();
            for (int j = 0; j < layers.Count; j++)
            {
                string name = stack.LayerNames[j]; string mat = stack.Layers[j].Material.Name;
                var keys = new List<string> { name, mat, Regex.Replace(mat, "_film$", "") };
                double peak = layers[j].GetDouble("peakLocalIntensityRel", 0);
                string status = ""; double? eg = null, f = null;
                foreach (var k in keys) if (fUser.Has(k)) { f = fUser.GetDouble(k, 0); status = "user damage fluence"; break; }
                if (f == null)
                {
                    foreach (var k in keys) if (bgUser.Has(k)) { eg = bgUser.GetDouble(k, 0); status = "user"; break; }
                    if (eg == null)
                        foreach (var k in keys)
                        {
                            var b = BandGap(k);
                            if (b != null) { eg = b.Value.ev; status = "catalogue (" + b.Value.status + ")"; break; }
                            if (FallbackBandgapEv.TryGetValue(k, out var v)) { eg = v; status = "table (unverified)"; break; }
                        }
                    if (eg != null) f = scale * Math.Pow(eg.Value, pe) * Math.Pow(pulse / refPulse, q);
                }
                var e = new JsonObject().Set("index", j).Set("name", name).Set("peakLocalIntensityRel", peak)
                    .Set("bandgapEv", eg.HasValue ? (JsonValue)eg.Value : JsonValue.Null).Set("bandgapStatus", status == "" ? "missing" : status);
                if (f == null || peak <= 0) { unranked.Add(e); continue; }
                e.Set("damageFluenceJPerCm2", f.Value).Set("allowedIncidentFluenceJPerCm2", f.Value / peak);
                rows.Add((e, f.Value / peak));
            }
            rows.Sort((a, b) => a.allowed.CompareTo(b.allowed));
            var ranking = new JsonArray();
            foreach (var r in rows) { r.o.Set("relativeToLimit", r.allowed / rows[0].allowed); ranking.Add(r.o); }
            return new JsonObject().Set("ranking", ranking).Set("limiting", rows.Count > 0 ? (JsonValue)rows[0].o : JsonValue.Null).Set("unranked", unranked)
                .Set("modelSource", "F_th = c Eg^p (tau/tau_ref)^q; q = 0.3 and F_th roughly linear in Eg from Mero et al. 2005, PRB 71, 115109; c arbitrary unless calibrated; band gaps from the request, the catalogue or an unverified table")
                .Set("disclaimer", "Ranking tool, not a damage prediction: absolute thresholds depend on the film, process, wavelength, spot size and defects.");
        }
    }
}
