// Design.cs -- design generators of the coatings plugin (WP K6): Bragg mirror, chirped and double-chirped mirrors (with a complementary pair),
// Gires-Tournois mirror. Each returns an ordinary stack description (the JSON that Stack.FromJson reads) plus an "info" object whose numbers
// come from the core transfer-matrix code, so a generated stack is always evaluated by the same code that analyses it later.
//
// Main classes
//   Design                   static: Bragg(req), Chirped(req, doubleChirped), Gti(req) -> {stack, info[, partner]}.
//   DesignContext            the shared inputs: H / L materials (JSON value and resolved), incident, substrate, design angle.
//
// Geometry. A layer of material m at design wavelength lambda_B and incidence angle theta has phase thickness
//   delta = k0 d sqrt(n^2 - xi^2),  xi = n0 sin(theta),  so  d = delta lambda_B / (2 pi sqrt(n^2 - xi^2)).
// A Bragg period at lambda_B has delta_H + delta_L = pi (a half wave of phase); delta_H = pi f, delta_L = pi (1 - f), with f = 0.5 the quarter-wave
// pair. The index n is the catalogue index at the layer's own Bragg wavelength (dispersion included). Layers run from the incident side.
// Not here: needle or gradient optimisation of a merit function (the generators give starting designs with known analytic structure).
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    internal sealed class Seg
    {
        public string Name; public JsonValue Spec; public Material Mat; public double D;
    }

    internal sealed class DesignContext
    {
        public JsonValue HSpec, LSpec, IncSpec, SubSpec;
        public Material H, L, Incident, Substrate;
        public double AoiRad; public bool PolP;
        public double DesignWavelengthM;

        public static DesignContext From(JsonObject req)
        {
            var c = new DesignContext
            {
                HSpec = req.Has("H") ? req["H"] : (JsonValue)"Ta2O5_film",
                LSpec = req.Has("L") ? req["L"] : (JsonValue)"SiO2_film",
                IncSpec = req.Has("incident") ? req["incident"] : (JsonValue)"Air",
                SubSpec = req.Has("substrate") ? req["substrate"] : (JsonValue)"FusedSilica",
                AoiRad = req.GetDouble("aoiDeg", 0) * Math.PI / 180
            };
            c.H = Stack.ResolveMaterial(c.HSpec, "H"); c.L = Stack.ResolveMaterial(c.LSpec, "L");
            c.Incident = Stack.ResolveMaterial(c.IncSpec, "incident"); c.Substrate = Stack.ResolveMaterial(c.SubSpec, "substrate");
            string pol = req.GetString("pol", "s").ToLowerInvariant();
            if (pol != "s" && pol != "p") throw new JsonException("pol must be \"s\" or \"p\".");
            c.PolP = pol == "p";
            return c;
        }

        /// <summary>Thickness (m) of a layer with phase thickness <paramref name="delta"/> (rad) at <paramref name="lambdaM"/>.</summary>
        public double Thickness(Material m, double lambdaM, double delta)
        {
            double w = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / lambdaM;
            double xi = Incident.IndexAt(w) * Math.Sin(AoiRad), n = m.IndexAt(w);
            double q = n * n - xi * xi;
            if (!(q > 0)) throw new JsonException("A design layer is beyond total internal reflection at aoiDeg = " + (AoiRad * 180 / Math.PI).ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + ": lower aoiDeg or use a higher-index material.");
            return delta * lambdaM / (2 * Math.PI * Math.Sqrt(q));
        }

        public Seg High(double lambdaM, double delta) => new Seg { Name = "H", Spec = HSpec, Mat = H, D = Thickness(H, lambdaM, delta) };
        public Seg Low(double lambdaM, double delta) => new Seg { Name = "L", Spec = LSpec, Mat = L, D = Thickness(L, lambdaM, delta) };

        public Stack ToStack(List<Seg> segs)
        {
            var s = new Stack { Incident = Incident, Substrate = Substrate };
            foreach (var g in segs) { s.Layers.Add(new Physics.FilmLayer { Material = g.Mat, ThicknessM = g.D }); s.LayerNames.Add(g.Name); }
            return s;
        }

        public JsonObject ToJson(List<Seg> segs, double designM)
        {
            var layers = new JsonArray();
            foreach (var g in segs) layers.Add(new JsonObject().Set("material", g.Spec).Set("thicknessM", g.D).Set("name", g.Name));
            return new JsonObject().Set("incident", IncSpec).Set("substrate", SubSpec).Set("designWavelengthM", designM).Set("layers", layers);
        }

        /// <summary>Joins neighbouring layers of the same kind (one layer of the summed thickness).</summary>
        public static List<Seg> Merge(List<Seg> segs)
        {
            var o = new List<Seg>();
            foreach (var g in segs)
            {
                if (o.Count > 0 && o[o.Count - 1].Name == g.Name && g.Name != "S") o[o.Count - 1].D += g.D;
                else o.Add(new Seg { Name = g.Name, Spec = g.Spec, Mat = g.Mat, D = g.D });
            }
            return o;
        }
    }

    public static class Design
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        // ---------------------------------------------------------------------------------------------------------------- Bragg
        /// <summary>coatings.bragg: (HL)^pairs [H], every layer a quarter wave at lambda0M (at the design angle).</summary>
        public static JsonObject Bragg(JsonObject req)
        {
            var c = DesignContext.From(req);
            double l0 = req.GetRequiredDouble("lambda0M", "coatings.bragg"); int pairs = req.GetInt("pairs", 0);
            if (pairs < 1) throw new JsonException("coatings.bragg needs pairs >= 1.");
            bool endH = req.GetBool("endWithH", true);
            var segs = new List<Seg>();
            for (int i = 0; i < pairs; i++) { segs.Add(c.High(l0, Math.PI / 2)); segs.Add(c.Low(l0, Math.PI / 2)); }
            if (endH) segs.Add(c.High(l0, Math.PI / 2));
            var st = c.ToStack(segs);
            var info = BandInfo(c, st, l0 * 0.97, l0 * 1.03, 31);
            double w0 = 2 * Math.PI * C / l0;
            var pk = StackAnalysis.Response(st, l0, c.AoiRad, c.PolP);
            info.Set("peakReflectance", pk.Reflectance);
            if (c.AoiRad == 0)
            {
                // Macleod: Y = (nH/nL)^(2N) nH^2 / ns for (HL)^N H, (nH/nL)^(2N) ns for (HL)^N; R = ((n0 - Y)/(n0 + Y))^2
                double nH = c.H.IndexAt(w0), nL = c.L.IndexAt(w0), ns = c.Substrate.IndexAt(w0), n0 = c.Incident.IndexAt(w0);
                double Y = Math.Pow(nH / nL, 2 * pairs) * (endH ? nH * nH / ns : ns);
                info.Set("peakReflectanceMacleod", Math.Pow((n0 - Y) / (n0 + Y), 2));
                double dg = 2 / Math.PI * Math.Asin((nH - nL) / (nH + nL));
                info.Set("stopBandLowerM", l0 / (1 + dg)).Set("stopBandUpperM", l0 / (1 - dg));
            }
            return new JsonObject().Set("stack", c.ToJson(segs, l0)).Set("info", info);
        }

        // ---------------------------------------------------------------------------------------------------------------- chirped
        internal sealed class ChirpSpec
        {
            public double LStart, LEnd; public int Layers; public string Law; public double QuadFraction; public int Matching;
            public int ArLayers; public double[] ArQwot; public double CouplingStart = 0.5, CouplingEnd = 0.5, CouplingRampFraction = 1; public string CouplingProfile = "linear";
            public double Scale = 1;
        }

        internal static ChirpSpec ReadChirp(JsonObject req, bool dbl)
        {
            var s = new ChirpSpec
            {
                LStart = req.GetRequiredDouble("lambdaStartM", "coatings.chirped"), LEnd = req.GetRequiredDouble("lambdaEndM", "coatings.chirped"),
                Layers = req.GetInt("layers", 0), Law = req.GetString("law", "linear").ToLowerInvariant(),
                QuadFraction = req.GetDouble("chirpQuadraticFraction", 0.5), Matching = req.GetInt("matchingPairs", 0), ArLayers = req.GetInt("arLayers", 0)
            };
            if (s.Layers < 2) throw new JsonException("The chirped design needs layers >= 2 (the number of H and L layers; an odd count ends with one extra H).");
            if (s.Law != "linear" && s.Law != "quadratic") throw new JsonException("law must be \"linear\" or \"quadratic\" (in Bragg wavelength against pair index).");
            if (s.ArLayers < 0 || s.ArLayers > 4) throw new JsonException("arLayers must be 0 to 4.");
            if (s.Matching < 0) throw new JsonException("matchingPairs must be >= 0.");
            s.ArQwot = req.GetDoubleArray("arQwot");
            if (s.ArQwot == null) s.ArQwot = new double[] { 1.0, 0.5, 1.0, 0.5 };
            if (s.ArQwot.Length < s.ArLayers) throw new JsonException("arQwot needs one value per AR layer (" + s.ArLayers + ").");
            if (dbl)
            {
                s.CouplingStart = req.GetDouble("couplingStart", 0.15); s.CouplingEnd = req.GetDouble("couplingEnd", 0.5);
                s.CouplingProfile = req.GetString("couplingProfile", "linear").ToLowerInvariant(); s.CouplingRampFraction = req.GetDouble("couplingRampFraction", 1.0);
                if (!(s.CouplingRampFraction > 0 && s.CouplingRampFraction <= 1)) throw new JsonException("couplingRampFraction must be in (0, 1]: the share of the pairs over which the coupling goes from couplingStart to couplingEnd.");
                foreach (var f in new[] { s.CouplingStart, s.CouplingEnd }) if (!(f > 0 && f < 1)) throw new JsonException("couplingStart and couplingEnd are the share of the period's phase carried by the H layer, in (0, 1); 0.5 = quarter-wave pair.");
                if (s.CouplingProfile != "linear" && s.CouplingProfile != "sin2") throw new JsonException("couplingProfile must be \"linear\" or \"sin2\".");
            }
            return s;
        }

        internal static List<Seg> ChirpedSegments(DesignContext c, ChirpSpec s)
        {
            int pairs = s.Layers / 2; bool odd = (s.Layers % 2) == 1;
            var segs = new List<Seg>();
            double lamAr = 0.5 * (s.LStart + s.LEnd);
            for (int i = 0; i < s.ArLayers; i++)
            {
                bool low = (i % 2) == 0;                                      // outermost layer is L
                var g = low ? c.Low(lamAr, Math.PI / 2 * s.ArQwot[i]) : c.High(lamAr, Math.PI / 2 * s.ArQwot[i]);
                segs.Add(g);
            }
            for (int i = 0; i < pairs; i++)
            {
                double u = pairs > 1 ? (double)i / (pairs - 1) : 0.5;
                double g = s.Law == "linear" ? u : (1 - s.QuadFraction) * u + s.QuadFraction * u * u;
                double lb = (s.LStart + (s.LEnd - s.LStart) * g) * s.Scale;
                double uc = Math.Min(1.0, u / s.CouplingRampFraction);
                double ramp = s.CouplingProfile == "sin2" ? Math.Pow(Math.Sin(Math.PI / 2 * uc), 2) : uc;
                double f = s.CouplingStart + (s.CouplingEnd - s.CouplingStart) * ramp;
                if (i < s.Matching) f *= Math.Pow(Math.Sin(Math.PI / 2 * (i + 1.0) / (s.Matching + 1.0)), 2);
                segs.Add(c.High(lb, Math.PI * f)); segs.Add(c.Low(lb, Math.PI * (1 - f)));
            }
            if (odd) segs.Add(c.High(s.LEnd * s.Scale, Math.PI / 2));
            return DesignContext.Merge(segs);
        }

        /// <summary>coatings.chirped and coatings.double_chirped (<paramref name="doubleChirped"/>: the H share of the period also runs from couplingStart to couplingEnd; "pair": true adds a complementary partner).</summary>
        public static JsonObject Chirped(JsonObject req, bool doubleChirped)
        {
            var c = DesignContext.From(req); var sp = ReadChirp(req, doubleChirped);
            double lo = Math.Min(sp.LStart, sp.LEnd), hi = Math.Max(sp.LStart, sp.LEnd);
            var segs = ChirpedSegments(c, sp); var st = c.ToStack(segs);
            var info = BandInfo(c, st, lo, hi, 61);
            info.Set("layerCount", segs.Count).Set("totalThicknessM", segs.Sum(g => g.D));
            var o = new JsonObject().Set("stack", c.ToJson(segs, 0.5 * (sp.LStart + sp.LEnd)));
            if (doubleChirped && req.GetBool("pair", false))
            {
                // complementary partner: the same design with every thickness scaled by (1 + shift) and an extra thickness on the outermost layer; the pair that puts the GDD
                // oscillations of the two mirrors closest to antiphase is searched on a grid (coarse, then refined) with the criterion "rms of the pair's GDD about its linear trend"
                double range = req.GetDouble("pairSearchRel", 0.03);
                if (!(range > 0 && range < 0.2)) throw new JsonException("pairSearchRel must be in (0, 0.2).");
                int nw = Math.Max(120, 3 * segs.Count);
                double a = lo + 0.1 * (hi - lo), b = hi - 0.1 * (hi - lo);          // inner 80 % of the band
                var wl = Enumerable.Range(0, nw).Select(i => a + (b - a) * i / (nw - 1)).ToArray();
                var gddA = wl.Select(l => StackAnalysis.Response(st, l, c.AoiRad, c.PolP).GddS2).ToArray();
                double nTop = segs[0].Mat.IndexAt(2 * Math.PI * C / (0.5 * (lo + hi)));
                double frontMax = 0.5 * (lo + hi) / (2 * nTop);                     // a half wave of optical path: the full 2 pi of ripple phase at the band centre
                Func<double, double, List<Seg>> build = (shift, front) =>
                {
                    var l = segs.Select(g => new Seg { Name = g.Name, Spec = g.Spec, Mat = g.Mat, D = g.D * (1 + shift) }).ToList();
                    l[0].D += front; return l;
                };
                Func<double, double, double> ripple = (shift, front) =>
                {
                    var sb = c.ToStack(build(shift, front));
                    var sum = wl.Select((l, i) => gddA[i] + StackAnalysis.Response(sb, l, c.AoiRad, c.PolP).GddS2).ToArray();
                    return TrendResidualRms(wl, sum);
                };
                double best = 0, bestFront = 0, bestV = ripple(0, 0);
                // coordinate search: two sweeps of (scale shift, added thickness of the outermost layer), each coarse then refined
                for (int sweep = 0; sweep < 2; sweep++)
                {
                    double c0 = best; int coarse = 40;
                    for (int i = 0; i <= coarse; i++) { double sh = (sweep == 0 ? -range : c0 - range / 4) + (sweep == 0 ? 2 * range : range / 2) * i / coarse; double v = ripple(sh, bestFront); if (v < bestV) { bestV = v; best = sh; } }
                    double f0 = bestFront;
                    for (int i = 0; i <= coarse; i++) { double f = sweep == 0 ? frontMax * i / coarse : Math.Max(0, f0 - frontMax / 8) + frontMax / 4 * i / coarse; double v = ripple(best, f); if (v < bestV) { bestV = v; bestFront = f; } }
                }
                var partner = build(best, bestFront);
                double single = TrendResidualRms(wl, gddA);
                double twice = 2 * single;
                o.Set("partner", c.ToJson(partner, 0.5 * (sp.LStart + sp.LEnd) * (1 + best)));
                info.Set("pair", new JsonObject().Set("thicknessScaleShift", best).Set("frontLayerExtraM", bestFront).Set("pairGddRippleRmsFs2", bestV * 1e30)
                    .Set("singleGddRippleRmsFs2", single * 1e30).Set("identicalPairGddRippleRmsFs2", twice * 1e30)
                    .Set("note", "Partner = the same layer sequence with all thicknesses scaled by (1 + thicknessScaleShift) and frontLayerExtraM added to the outermost layer. Ripple = rms of the summed GDD about its straight-line trend in the inner 80 % of the band. The search includes shift 0 (identical mirrors, twice the single-mirror ripple), so the pair is never worse."));
            }
            return o.Set("info", info);
        }

        // ---------------------------------------------------------------------------------------------------------------- GTI
        /// <summary>coatings.gti: top partial reflector (tuned to topReflectance at lambda0M) | spacer | back Bragg mirror, on the substrate.</summary>
        public static JsonObject Gti(JsonObject req)
        {
            var c = DesignContext.From(req);
            double l0 = req.GetRequiredDouble("lambda0M", "coatings.gti"); double spacer = req.GetRequiredDouble("spacerM", "coatings.gti");
            double target = req.GetRequiredDouble("topReflectance", "coatings.gti");
            int backPairs = req.GetInt("backPairs", 16);
            string spacerKind = req.GetString("spacer", "L").ToUpperInvariant();
            if (!(spacer >= 0)) throw new JsonException("spacerM must be >= 0 (m).");
            if (!(target > 0 && target < 1)) throw new JsonException("topReflectance must be in (0, 1).");
            if (backPairs < 1) throw new JsonException("backPairs must be >= 1.");
            if (spacerKind != "L" && spacerKind != "H") throw new JsonException("spacer must be \"L\" or \"H\" (the material of the spacer layer).");
            bool spL = spacerKind == "L"; Material sm = spL ? c.L : c.H;
            Func<double, Seg> spacerSeg = d => spL ? new Seg { Name = "S", Spec = c.LSpec, Mat = c.L, D = d } : new Seg { Name = "S", Spec = c.HSpec, Mat = c.H, D = d };
            Func<bool, Seg> opposite = _ => spL ? c.High(l0, Math.PI / 2) : c.Low(l0, Math.PI / 2);
            Func<bool, Seg> same = _ => spL ? c.Low(l0, Math.PI / 2) : c.High(l0, Math.PI / 2);

            // the top reflector alone, in front of an infinite spacer medium: R = reflectance seen from the incident side
            Func<List<Seg>, double> topR = layersTop =>
            {
                var s = new Stack { Incident = c.Incident, Substrate = sm };
                foreach (var g in layersTop) { s.Layers.Add(new Physics.FilmLayer { Material = g.Mat, ThicknessM = g.D }); s.LayerNames.Add(g.Name); }
                return StackAnalysis.Response(s, l0, c.AoiRad, c.PolP).Reflectance;
            };
            // layers of the top reflector from the incident side; kinds alternate and the layer next to the spacer is the "opposite" kind; the outermost layer is tuned
            Func<int, double, List<Seg>> top = (m, dTuned) =>
            {
                var fromSpacer = new List<Seg>();
                for (int k = 0; k < m; k++) fromSpacer.Add((k % 2) == 0 ? opposite(true) : same(true));
                fromSpacer[m - 1].D = dTuned;
                fromSpacer.Reverse(); return fromSpacer;
            };
            List<Seg> chosen = null; int mUsed = 0; double achieved = double.NaN;
            for (int m = 1; m <= 41 && chosen == null; m += 2)
            {
                double qw = opposite(true).D;                                  // the outermost layer is of the opposite kind for odd m
                int steps = 400; double prevD = 0, prevV = topR(top(m, 0)) - target;
                for (int i = 1; i <= steps && chosen == null; i++)
                {
                    double d = qw * i / steps; double v = topR(top(m, d)) - target;
                    if (v == 0 || (v > 0) != (prevV > 0))
                    {
                        double lo = prevD, hi = d; bool upward = v >= 0;      // R may rise or fall with the tuned thickness (spacer H: it falls)
                        for (int it = 0; it < 80; it++) { double mid = 0.5 * (lo + hi); bool above = topR(top(m, mid)) - target >= 0; if (above == upward) hi = mid; else lo = mid; }
                        chosen = top(m, 0.5 * (lo + hi)); mUsed = m; achieved = topR(chosen);
                    }
                    prevD = d; prevV = v;
                }
            }
            if (chosen == null) throw new JsonException("topReflectance cannot be reached with at most 41 layers of this H / L pair by thinning the outermost layer (the contrast is too small, or the value lies outside the range the pair spans); try another value or spacer.");
            var segs = new List<Seg>(chosen); segs.Add(spacerSeg(spacer));
            for (int i = 0; i < backPairs; i++) { segs.Add(opposite(true)); segs.Add(same(true)); }
            segs.Add(opposite(true));                                       // the back mirror starts and ends with the high-contrast kind
            var st = c.ToStack(segs);
            double w0 = 2 * Math.PI * C / l0; double nS = sm.IndexAt(w0), xi = c.Incident.IndexAt(w0) * Math.Sin(c.AoiRad);
            double cosS = Math.Sqrt(Math.Max(0, 1 - xi * xi / (nS * nS)));
            double T = 2 * nS * spacer * cosS / C; double rho = Math.Sqrt(achieved);
            var resp = StackAnalysis.Response(st, l0, c.AoiRad, c.PolP);
            var info = new JsonObject().Set("topReflectanceTarget", target).Set("topReflectanceAchieved", achieved).Set("topLayers", mUsed)
                .Set("backPairs", backPairs).Set("layerCount", segs.Count).Set("reflectanceAtLambda0", resp.Reflectance)
                .Set("roundTripFs", T * 1e15).Set("freeSpectralRangeM", spacer > 0 ? l0 * l0 / (2 * nS * spacer * cosS) : 0.0)
                .Set("airyGroupDelayMinFs", T * (1 - rho) / (1 + rho) * 1e15).Set("airyGroupDelayMaxFs", T * (1 + rho) / (1 - rho) * 1e15)
                .Set("note", "topReflectance is the intensity reflectance of the top reflector alone in front of an infinite spacer medium, at lambda0M and the design angle (exact, by the core). The Airy numbers use the spacer round trip only and neglect the dispersion of the two reflectors; the stack in `stack` is what to analyse.");
            info.Set("band", BandInfo(c, st, l0 * 0.97, l0 * 1.03, 31));
            return new JsonObject().Set("stack", c.ToJson(segs.Select(g => g.Name == "S" ? new Seg { Name = spacerKind, Spec = g.Spec, Mat = g.Mat, D = g.D } : g).ToList(), l0)).Set("info", info);
        }

        // ---------------------------------------------------------------------------------------------------------------- shared
        /// <summary>Band statistics of a stack from the core: mean / min reflectance, mean group delay and GDD, rms GDD ripple about the straight-line trend (inner 80 %).</summary>
        private static JsonObject BandInfo(DesignContext c, Stack st, double lo, double hi, int n)
        {
            var wl = Enumerable.Range(0, n).Select(i => lo + (hi - lo) * i / (n - 1)).ToArray();
            var r = wl.Select(l => StackAnalysis.Response(st, l, c.AoiRad, c.PolP)).ToArray();
            int a = (int)(0.1 * n), b = n - a;
            var inner = r.Skip(a).Take(b - a).ToArray(); var innerL = wl.Skip(a).Take(b - a).ToArray();
            return new JsonObject().Set("bandStartM", lo).Set("bandEndM", hi)
                .Set("meanReflectance", r.Average(x => x.Reflectance)).Set("minReflectance", r.Min(x => x.Reflectance))
                .Set("meanGroupDelayFs", inner.Average(x => x.GroupDelayS) * 1e15).Set("meanGddFs2", inner.Average(x => x.GddS2) * 1e30)
                .Set("gddRippleRmsFs2", TrendResidualRms(innerL, inner.Select(x => x.GddS2).ToArray()) * 1e30)
                .Set("polarisation", c.PolP ? "p" : "s").Set("aoiDeg", c.AoiRad * 180 / Math.PI);
        }

        /// <summary>Rms of the residual of y about its least-squares straight line in x.</summary>
        internal static double TrendResidualRms(double[] x, double[] y)
        {
            int n = x.Length; double mx = x.Average(), my = y.Average(), sxx = 0, sxy = 0;
            for (int i = 0; i < n; i++) { sxx += (x[i] - mx) * (x[i] - mx); sxy += (x[i] - mx) * (y[i] - my); }
            double slope = sxx > 0 ? sxy / sxx : 0, ss = 0;
            for (int i = 0; i < n; i++) { double e = y[i] - my - slope * (x[i] - mx); ss += e * e; }
            return Math.Sqrt(ss / n);
        }
    }
}
