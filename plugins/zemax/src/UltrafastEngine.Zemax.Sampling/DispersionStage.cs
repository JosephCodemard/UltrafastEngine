// DispersionStage.cs -- GDD, TOD and FOD of a stretch of an OpticStudio system, from the ray-traced group delay (WP Z4).
// No ZOS-API: everything comes from the ZemaxSample (chief ray of every sampled wavelength), so the fake, record and replay carry it.
//   StageExport             one entry of the export's "stages" list: { "id", "fromSurface", "toSurface", "fitDegree" }
//   DispersionStageResult   group delay, GDD, TOD, FOD at the carrier (SI), the fit residual and the band; ToJson()
//   DispersionStages.Analyse(sample, stage)   the group delay tau(omega) = sum over the gaps of the stage of n_g L / c
//                           (the same group-path model as the export, exact through gratings and prisms), fitted with a polynomial of
//                           degree fitDegree in the scaled frequency about the carrier; the derivatives at the carrier are the coefficients.
//   DispersionStages.Apply  replaces the stage's gap ("dispersion") elements by ONE Taylor element (gddS2, todS3, fodS4, groupDelayAtCarrierS),
//                           keeping the interface elements (losses, coatings, polarisation) of the surfaces in between.
// Why a polynomial: a prism pair or a stretcher is smooth in frequency, so a few coefficients carry it; they are the numbers an
// experimenter quotes, and the element has no sampling-range limit (the table form is zero outside the sampled band).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Numerics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Zemax
{
    /// <summary>One entry of the export's <c>stages</c> list: the surfaces <see cref="FromSurface"/>..<see cref="ToSurface"/> are summarised as one dispersive element.</summary>
    public sealed class StageExport
    {
        public string Id { get; set; }
        /// <summary>First surface of the stage (the gaps after it are included); at least 1.</summary>
        public int FromSurface { get; set; }
        /// <summary>Last surface of the stage (the gap ending on it is included).</summary>
        public int ToSurface { get; set; }
        /// <summary>Degree of the polynomial fitted to the group delay (3 = GDD, TOD and FOD exactly; more terms absorb the curvature of a wide band). Default 5.</summary>
        public int FitDegree { get; set; } = 5;
        /// <summary>Replace the stage's gap elements by the Taylor element (default true). With false the stage is only analysed (notes and <c>source.stages</c>).</summary>
        public bool Replace { get; set; } = true;

        public static StageExport FromJson(JsonObject o, int index)
        {
            var s = new StageExport
            {
                Id = o.GetString("id", "stage" + (index + 1)), FromSurface = o.GetInt("fromSurface", 0), ToSurface = o.GetInt("toSurface", 0),
                FitDegree = o.GetInt("fitDegree", 5), Replace = o.GetBool("replace", true)
            };
            if (s.FromSurface < 1 || s.ToSurface <= s.FromSurface) throw new JsonException("export stages[" + index + "] needs 1 <= fromSurface < toSurface (surface numbers of the Lens Data Editor).");
            if (s.FitDegree < 3 || s.FitDegree > 7) throw new JsonException("export stages[" + index + "].fitDegree must be 3..7.");
            return s;
        }
    }

    /// <summary>Linear dispersion of a stage at the carrier (SI): group delay s, GDD s^2, TOD s^3, FOD s^4.</summary>
    public sealed class DispersionStageResult
    {
        public string Id { get; set; }
        public int FromSurface { get; set; }
        public int ToSurface { get; set; }
        public double CarrierWavelengthM { get; set; }
        public double GroupDelayS { get; set; }
        public double GddS2 { get; set; }
        public double TodS3 { get; set; }
        public double FodS4 { get; set; }
        /// <summary>Root-mean-square residual of the fit (s) and the number of samples; a residual above 1e-3 of the delay spread means the band is too wide for the degree.</summary>
        public double FitRmsS { get; set; }
        public double DelaySpreadS { get; set; }
        public int Samples { get; set; }
        public int FitDegree { get; set; }
        public double BandMinM { get; set; }
        public double BandMaxM { get; set; }
        /// <summary>Geometric length (m) of the gaps and the part of it in air (data are relative to air).</summary>
        public double LengthM { get; set; }
        public double AirPathM { get; set; }
        /// <summary>Gap-element ids that were folded into the stage element.</summary>
        public List<string> Replaced { get; } = new List<string>();

        public JsonObject ToJson() => new JsonObject().Set("id", Id).Set("fromSurface", FromSurface).Set("toSurface", ToSurface)
            .Set("carrierWavelengthM", CarrierWavelengthM).Set("groupDelayS", GroupDelayS).Set("gddS2", GddS2).Set("todS3", TodS3).Set("fodS4", FodS4)
            .Set("fitRmsS", FitRmsS).Set("delaySpreadS", DelaySpreadS).Set("samples", Samples).Set("fitDegree", FitDegree)
            .Set("bandMinM", BandMinM).Set("bandMaxM", BandMaxM).Set("replaced", JsonValue.FromArray(Replaced));

        public override string ToString() => string.Format(CultureInfo.InvariantCulture,
            "stage '{0}' (surfaces {1}-{2}): group delay {3:G6} ns, GDD {4:G6} fs^2, TOD {5:G5} fs^3, FOD {6:G4} fs^4 at {7:F2} nm (fit degree {8}, rms {9:G2} fs over {10} wavelengths)",
            Id, FromSurface, ToSurface, GroupDelayS * 1e9, GddS2 * 1e30, TodS3 * 1e45, FodS4 * 1e60, CarrierWavelengthM * 1e9, FitDegree, FitRmsS * 1e15, Samples);
    }

    public static class DispersionStages
    {
        /// <summary>Group delay of the gaps FromSurface+1..ToSurface at every sample, then the polynomial fit and its Taylor coefficients at the carrier.</summary>
        public static DispersionStageResult Analyse(ZemaxSample d, StageExport st)
        {
            if (st.ToSurface > d.LastSurface) throw new ArgumentException("stage '" + st.Id + "': toSurface " + st.ToSurface + " is beyond the last surface " + d.LastSurface + ".");
            int m = d.SampleCount;
            if (m < st.FitDegree + 2) throw new ArgumentException("stage '" + st.Id + "': " + m + " sampled wavelengths are too few for a fit of degree " + st.FitDegree + " (need " + (st.FitDegree + 2) + ").");
            var tau = new double[m]; var cache = new Dictionary<int, double[]>();
            double len = 0;
            for (int s = st.FromSurface + 1; s <= st.ToSurface; s++)
            {
                var t = SystemBuilder.GapGroupDelay(d, s, cache);
                for (int j = 0; j < m; j++) tau[j] += t[j];
            }
            double carrierUm = !double.IsNaN(d.CarrierUm) && d.CarrierUm > 0 ? d.CarrierUm : d.WavelengthsUm[m / 2];
            int jc = d.NearestSample(carrierUm);
            for (int s = st.FromSurface + 1; s <= st.ToSurface; s++) len += Math.Abs(d.GapLength(jc, s)) * d.LensUnitToMeters;
            double wc = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (carrierUm * 1e-6);
            var w = d.Omega;
            double half = w.Max(v => Math.Abs(v - wc));
            var x = w.Select(v => (v - wc) / half).ToArray();
            double mean = tau.Average(), scale = Math.Max(tau.Max(v => Math.Abs(v - mean)), 1e-300);
            var y = tau.Select(v => (v - mean) / scale).ToArray();
            var a = SystemBuilder.PolyFit(x, y, st.FitDegree);
            double rss = 0;
            for (int j = 0; j < m; j++)
            {
                double p = 0; for (int k = a.Length - 1; k >= 0; k--) p = p * x[j] + a[k];
                rss += (p - y[j]) * (p - y[j]);
            }
            var r = new DispersionStageResult
            {
                Id = st.Id, FromSurface = st.FromSurface, ToSurface = st.ToSurface, CarrierWavelengthM = carrierUm * 1e-6, Samples = m, FitDegree = st.FitDegree,
                GroupDelayS = mean + scale * a[0], GddS2 = scale * a[1] / half, TodS3 = scale * 2 * a[2] / (half * half), FodS4 = scale * 6 * a[3] / (half * half * half),
                FitRmsS = scale * Math.Sqrt(rss / m), DelaySpreadS = scale, BandMinM = d.WavelengthsUm.Min() * 1e-6, BandMaxM = d.WavelengthsUm.Max() * 1e-6, LengthM = len
            };
            return r;
        }

        /// <summary>
        /// Analyses every stage and (unless <c>Replace</c> is false) replaces its gap elements by one Taylor element at the place of the first of them.
        /// Interface and vignetting elements stay. A bulk (nonlinear) element inside a stage is an error: its nonlinearity would be lost.
        /// </summary>
        public static void Apply(SystemDescription sys, ZemaxSample d, ExportConfig cfg, List<string> notes)
        {
            var results = new JsonArray();
            foreach (var st in cfg.Stages)
            {
                var res = Analyse(d, st);
                var inside = new List<int>();
                for (int i = 0; i < sys.Elements.Count; i++)
                {
                    var e = sys.Elements[i];
                    var sf = e.Json.GetDoubleArray("surfaces");
                    if (sf == null || sf.Length != 2) continue;
                    int lo = (int)sf[0], hi = (int)sf[1];
                    bool gap = e.Type == "dispersion" || e.Type == "bulk" || e.Type == "crystal";
                    if (!gap || e.Id.StartsWith("vignette", StringComparison.Ordinal)) continue;
                    if (lo >= st.FromSurface && hi <= st.ToSurface && hi > lo)
                    {
                        if (e.Type == "bulk" || e.Type == "crystal") throw new JsonException("export stages: stage '" + st.Id + "' contains the nonlinear element '" + e.Id + "' (surfaces " + lo + "-" + hi + "); end the stage before it or after it.");
                        inside.Add(i);
                    }
                }
                if (inside.Count == 0) { notes.Add("stage '" + st.Id + "': no dispersion element between surfaces " + st.FromSurface + " and " + st.ToSurface + " (nothing replaced)"); continue; }
                double air = 0;
                foreach (int i in inside) { res.Replaced.Add(sys.Elements[i].Id); air += sys.Elements[i].Json.GetDouble("airPathM", 0); }
                res.AirPathM = air;
                if (st.Replace)
                {
                    var e = new JsonObject().Set("id", "stage_" + st.Id).Set("type", "dispersion")
                        .Set("label", "stage " + st.Id + " (surfaces " + st.FromSurface + "-" + st.ToSurface + "): GDD " + (res.GddS2 * 1e30).ToString("G5", CultureInfo.InvariantCulture) + " fs^2")
                        .Set("surfaces", JsonValue.FromArray(new double[] { st.FromSurface, st.ToSurface }))
                        .Set("referenceWavelengthM", res.CarrierWavelengthM).Set("groupDelayAtCarrierS", res.GroupDelayS)
                        .Set("gddS2", res.GddS2).Set("todS3", res.TodS3).Set("fodS4", res.FodS4).Set("lengthM", res.LengthM);
                    if (air > 0) e.Set("airPathM", air);
                    int first = inside[0];
                    for (int k = inside.Count - 1; k >= 0; k--) sys.Elements.RemoveAt(inside[k]);
                    sys.Elements.Insert(first, new SystemElement { Id = e.GetString("id"), Type = "dispersion", Label = e.GetString("label"), Json = e });
                }
                notes.Add(res.ToString() + (st.Replace ? "; " + inside.Count + " gap element(s) replaced" : "; analysed only"));
                if (res.DelaySpreadS > 0 && res.FitRmsS > 1e-3 * res.DelaySpreadS)
                    notes.Add("stage '" + st.Id + "': the fit residual is " + (res.FitRmsS / res.DelaySpreadS * 100).ToString("G2", CultureInfo.InvariantCulture) + " % of the delay spread -- narrow the sampled band or raise fitDegree.");
                results.Add(res.ToJson());
            }
            if (results.Count > 0) sys.Source.Set("stages", results);
        }
    }
}
