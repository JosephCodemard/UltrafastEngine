// CompilerFiberTaper: the "taper" block of the fiber element (WP W2): core radius and gas pressure that change along z, for a
// hollow-capillary compressor with a tapered bore or a gradient fill (docs/reference/fibers.md#tapers-and-gradient-fill).
// Classes: Compiler (partial). Key members: TaperPlan(c, e) (resolved start / end values, profile, segment count; null when the
//   taper is uniform), TaperSegments(c, e) (the fibre cut into N uniform fibres, each with the bore radius and gas of its mid-point;
//   null when there is no non-uniform taper). The main compile loop compiles the segments one after another; the last carries the id.
// Method: piecewise-uniform (midpoint rule). Each segment is exactly the uniform W1 fibre at its mid-point values, so a uniform taper is the
//   W1 fibre itself, and the Kerr phase of a linear pressure ramp is exact (midpoint rule on a linear function).
using System;
using System.Collections.Generic;
using System.Globalization;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    public static partial class Compiler
    {
        private sealed class TaperSpec
        {
            public double L, A0, A1, P0, P1; public int N; public bool Differential; public string MaterialName; public Material Base; public JsonObject Cap;
            public double RadiusAt(double f) => A0 + (A1 - A0) * f;
            /// <summary>Pressure at the fraction f of the length: linear, or differential pumping p^2 linear in z (a leak into a pumped end).</summary>
            public double PressureAt(double f) => Differential ? Math.Sqrt(P0 * P0 + (P1 * P1 - P0 * P0) * f) : P0 + (P1 - P0) * f;
        }

        /// <summary>The resolved taper of a fibre, or null when it has none or it is uniform (end values equal the start values).</summary>
        private static TaperSpec TaperPlan(Ctx c, SystemElement e)
        {
            var t = e.Json.GetObject("taper");
            if (e.Json.Has("taper") && t == null) throw new JsonException("fiber '" + e.Id + "': \"taper\" is an object {coreRadiusEndM, pressureEndBar, pressureProfile, segments}.");
            if (t == null) return null;
            string pre = "fiber '" + e.Id + "' taper: ";
            var s = new TaperSpec { L = Num(c, e, "lengthM", double.NaN) };
            if (!(s.L > 0)) throw new JsonException(pre + "needs a positive \"lengthM\" on the fibre.");
            var capJ = e.Json.GetObject("capillary");
            var rA = Find(c, e, "taper.coreRadiusEndM");
            double a1 = rA != null ? rA.RawValue.AsDouble() : t.GetDouble("coreRadiusEndM", double.NaN);
            if (capJ == null)
            {
                if (!double.IsNaN(a1)) throw new JsonException(pre + "\"coreRadiusEndM\" needs a \"capillary\" (the bore radius is the capillary's coreRadiusM).");
                s.A0 = s.A1 = double.NaN;
            }
            else
            {
                var ov = Find(c, e, "capillary.coreRadiusM");
                s.A0 = ov != null ? ov.RawValue.AsDouble() : capJ.GetDouble("coreRadiusM", double.NaN);
                if (!(s.A0 > 0) || double.IsInfinity(s.A0)) throw new JsonException(pre + "the start radius \"capillary.coreRadiusM\" must be positive.");
                s.A1 = double.IsNaN(a1) ? s.A0 : a1;
                if (!(s.A1 > 0) || double.IsInfinity(s.A1)) throw new JsonException(pre + "\"coreRadiusEndM\" must be a positive radius in m.");
                s.Cap = capJ;
            }
            var pE = Find(c, e, "taper.pressureEndBar");
            double p1 = pE != null ? pE.RawValue.AsDouble() : t.GetDouble("pressureEndBar", double.NaN);
            if (e.Json.Has("material"))
            {
                s.MaterialName = Str(c, e, "material", null);
                s.Base = GetMaterial(c, s.MaterialName);
            }
            if (!double.IsNaN(p1))
            {
                if (s.Base == null || !s.Base.IsGas || double.IsNaN(s.Base.GasPressureBar))
                    throw new JsonException(pre + "\"pressureEndBar\" needs the fibre's \"material\" to be a gas (a gas block or a built-in gas such as \"Ar\").");
                if (!(p1 > 0) || double.IsInfinity(p1)) throw new JsonException(pre + "\"pressureEndBar\" must be a positive pressure in bar.");
                if (e.Json.Has("n2") || e.Json.Has("gamma"))
                    throw new JsonException(pre + "\"pressureEndBar\" varies the gas's own n2 along z; remove the fibre's \"n2\" / \"gamma\" (they would hold one value at every pressure).");
                s.P0 = s.Base.GasPressureBar; s.P1 = p1;
            }
            else s.P0 = s.P1 = double.NaN;
            string prof = t.GetString("pressureProfile", "linear").ToLowerInvariant();
            if (prof != "linear" && prof != "differential") throw new JsonException(pre + "\"pressureProfile\" '" + prof + "' is not known: give \"linear\" (default) or \"differential\" (p^2 linear in z).");
            s.Differential = prof == "differential";
            s.N = t.GetInt("segments", 20);
            if (s.N < 1 || s.N > 2000) throw new JsonException(pre + "\"segments\" must be between 1 and 2000 (default 20).");
            bool uniform = (double.IsNaN(s.A1) || s.A1 == s.A0) && (double.IsNaN(s.P1) || s.P1 == s.P0);
            if (uniform) return null;
            return s;
        }

        /// <summary>A non-uniform taper cut into <c>segments</c> uniform fibres (ids <c>id~1</c> ... <c>id~N</c>; the compile loop gives the last one the
        /// fibre's own id), or null for a fibre without a taper or with a uniform one.</summary>
        private static List<SystemElement> TaperSegments(Ctx c, SystemElement e)
        {
            if (!e.Json.Has("taper")) return null;
            var s = TaperPlan(c, e);
            if (s == null) return null;
            var list = new List<SystemElement>(s.N);
            for (int i = 0; i < s.N; i++)
            {
                double f = (i + 0.5) / s.N;
                var j = new JsonObject();
                foreach (var kv in e.Json) if (kv.Key != "taper" && kv.Key != "lengthM") j.Set(kv.Key, kv.Value);
                j.Set("lengthM", s.L / s.N);
                if (s.Cap != null)
                {
                    var cj = new JsonObject();
                    foreach (var kv in s.Cap) cj.Set(kv.Key, kv.Value);
                    cj.Set("coreRadiusM", s.RadiusAt(f));
                    j.Set("capillary", cj);
                }
                if (!double.IsNaN(s.P1)) j.Set("material", GasAtPressure(c, s, e, s.PressureAt(f), e.Id + "~gas" + (i + 1)));
                list.Add(new SystemElement { Id = e.Id + "~" + (i + 1), Type = e.Type, Label = e.Label, Json = j, Surfaces = e.Surfaces });
            }
            c.Out.Notes.Add(string.Format(CultureInfo.InvariantCulture, "fiber '{0}': taper over {1:G4} m in {2} uniform segments (mid-point values){3}{4}", e.Id, s.L, s.N,
                double.IsNaN(s.A1) || s.A1 == s.A0 ? "" : string.Format(CultureInfo.InvariantCulture, "; core radius {0:G4} -> {1:G4} um (linear)", s.A0 * 1e6, s.A1 * 1e6),
                double.IsNaN(s.P1) || s.P1 == s.P0 ? "" : string.Format(CultureInfo.InvariantCulture, "; pressure {0:G4} -> {1:G4} bar ({2})", s.P0, s.P1, s.Differential ? "differential: p^2 linear in z" : "linear")));
            return list;
        }

        /// <summary>The fibre's gas material at another pressure (same species, temperature and system-file settings), registered under <paramref name="key"/>.</summary>
        private static string GasAtPressure(Ctx c, TaperSpec s, SystemElement e, double pBar, string key)
        {
            JsonObject def = null;
            foreach (var kv in c.Sys.Materials) if (string.Equals(kv.Key, s.MaterialName, StringComparison.OrdinalIgnoreCase)) { def = kv.Value.AsObject(); break; }
            Material m;
            if (def != null)
            {
                var gas = def.GetObject("gas") ?? throw new JsonException("fiber '" + e.Id + "' taper: the material '" + s.MaterialName + "' has no \"gas\" block, so its pressure cannot be varied; define it as {\"gas\": {\"species\": ..., \"pressureBar\": ...}}.");
                var g2 = new JsonObject(); foreach (var kv in gas) g2.Set(kv.Key, kv.Value);
                g2.Set("pressureBar", pBar);
                var d2 = new JsonObject(); foreach (var kv in def) d2.Set(kv.Key, kv.Value);
                d2.Set("gas", g2);
                m = MaterialLibrary.FromJson(key, d2, c.Reg, n => GetMaterial(c, n), ModelSource.SystemData, "system materials." + s.MaterialName + " (taper)");
            }
            else m = string.Equals(MaterialLibrary.Canonical(s.MaterialName), "Air", StringComparison.OrdinalIgnoreCase) ? MaterialLibrary.Gas("Air", pBar, double.IsNaN(s.Base.GasTemperatureK) ? 293.15 : s.Base.GasTemperatureK) : MaterialLibrary.BuiltIn(s.MaterialName, pBar, double.IsNaN(s.Base.GasTemperatureK) ? 293.15 : s.Base.GasTemperatureK);
            foreach (var w in m.Warnings) if (!c.Out.Warnings.Contains(w)) c.Out.Warnings.Add(w);
            m.Name = key;
            ApplyMaterialOverrides(c, m, s.MaterialName);
            c.Out.Materials[key] = m;
            return key;
        }
    }
}
