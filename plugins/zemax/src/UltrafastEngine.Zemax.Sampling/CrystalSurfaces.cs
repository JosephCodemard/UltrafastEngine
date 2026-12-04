// CrystalSurfaces.cs -- crystal surfaces of an OpticStudio system become engine "crystal" elements (WP Z5).
//
// Main types
//   CrystalRule        export "crystals" entry: which LDE rows are a crystal, which engine crystal, the interaction, the orientation
//   CrystalOrientation optic axis / crystal x axis in the local frame of an LDE row -> the engine's cut (thetaDeg, phiDeg)
//   CrystalNames       static string FromZemax(string material)   -- Zemax material name -> built-in crystal name (or null)
//   CrystalExport      static JsonObject Build(...)               -- the "crystal" element of one pass through the crystal
//
// Conversion (docs/plugins/zemax.md#crystal-surfaces): the engine's cut is the direction of the chief ray INSIDE the crystal (the
// one traced at the carrier after the entry surface) in the crystal's principal frame: thetaDeg from the crystal z axis, phiDeg from
// the crystal x axis towards y. The principal frame is the local frame of an LDE row (OpticStudio's GetGlobalMatrix: local to global,
// row-major, saved in the sample as "frames") with the optic axis (and x axis) given in that frame by the export. Pure: no ZOS-API.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Crystals;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Zemax
{
    /// <summary>
    /// Export entry <c>"crystals": [ {...} ]</c>: LDE rows (matched like a medium rule) that are a chi(2) crystal.
    /// <code>
    /// { "matchMaterial": "BBO_O", "crystal": "BBO",                 // "crystal" optional: mapped from the Zemax material name
    ///   "interaction": { "process": "shg", "type": "I" },           // required: the engine needs the process
    ///   "orientation": { "surface": 2, "axis": [0.4226, 0, 0.9063], "xAxis": [1, 0, 0] },   // optional, else "cut"
    ///   "cut": "auto",  "temperatureC": 20, "deffPmPerV": 2.0, ... }   // every other key goes to the crystal element unchanged
    /// </code>
    /// </summary>
    public sealed class CrystalRule
    {
        public string MatchMaterial, MatchComment, MatchType;
        /// <summary>Engine crystal name; null: mapped from the Zemax material name (<see cref="CrystalNames.FromZemax"/>).</summary>
        public string Crystal;
        public CrystalOrientation Orientation;
        /// <summary>Keys copied to the crystal element (interaction, cut, temperatureC, beam, ...).</summary>
        public JsonObject Element = new JsonObject();

        public bool Matches(SurfaceRow r) =>
            (MatchComment == null || string.Equals((r.Comment ?? "").Trim(), MatchComment, StringComparison.OrdinalIgnoreCase)) &&
            (MatchMaterial == null || string.Equals((r.Material ?? "").Trim(), MatchMaterial, StringComparison.OrdinalIgnoreCase)) &&
            (MatchType == null || (r.TypeName ?? "").IndexOf(MatchType, StringComparison.OrdinalIgnoreCase) >= 0) &&
            (MatchComment != null || MatchMaterial != null || MatchType != null);

        public static CrystalRule FromJson(JsonObject o)
        {
            var r = new CrystalRule { MatchMaterial = o.GetString("matchMaterial"), MatchComment = o.GetString("matchComment"), MatchType = o.GetString("matchType"), Crystal = o.GetString("crystal") };
            if (r.MatchMaterial == null && r.MatchComment == null && r.MatchType == null)
                throw new JsonException("export crystals: give matchMaterial, matchComment or matchType (which surfaces are the crystal).");
            if (!o.Has("interaction")) throw new JsonException("export crystals: the 'interaction' (process, type, ...) is required: OpticStudio does not know what the crystal is used for.");
            if (o.Has("orientation") && o.Has("cut")) throw new JsonException("export crystals: give 'orientation' (from the OpticStudio geometry) or 'cut', not both.");
            if (o.Has("orientation")) r.Orientation = CrystalOrientation.FromJson(o.GetObject("orientation"));
            foreach (var kv in o)
                if (kv.Key != "matchMaterial" && kv.Key != "matchComment" && kv.Key != "matchType" && kv.Key != "crystal" && kv.Key != "orientation")
                    r.Element.Set(kv.Key, kv.Value);
            return r;
        }

        /// <summary>The engine crystal for the Zemax material of <paramref name="row"/>; throws if there is none.</summary>
        public string ResolveCrystal(SurfaceRow row)
        {
            string name = Crystal ?? CrystalNames.FromZemax(row.Material);
            if (name == null)
                throw new JsonException("export crystals: Zemax material '" + row.Material + "' (surface " + row.Index + ") is not a built-in crystal (" +
                    string.Join(", ", CrystalLibrary.Names) + "). Add \"crystal\": \"<name>\" to the entry.");
            return name;
        }
    }

    /// <summary>The crystal frame inside an LDE row's local frame.</summary>
    public sealed class CrystalOrientation
    {
        /// <summary>LDE row whose local frame the vectors refer to; null: the entry surface of the crystal.</summary>
        public int? Surface;
        /// <summary>Crystal z (optic axis of a uniaxial crystal; principal axis Z of a biaxial one) in the row's local frame.</summary>
        public double[] Axis = { 0, 0, 1 };
        /// <summary>Crystal x axis in the row's local frame (made perpendicular to <see cref="Axis"/>).</summary>
        public double[] XAxis = { 1, 0, 0 };

        public static CrystalOrientation FromJson(JsonObject o)
        {
            var c = new CrystalOrientation();
            if (o.Has("surface")) c.Surface = o.GetInt("surface", 0);
            if (o.Has("axis")) c.Axis = Vec(o, "axis");
            if (o.Has("xAxis")) c.XAxis = Vec(o, "xAxis");
            c.Frame(); // validates
            return c;
        }

        private static double[] Vec(JsonObject o, string key)
        {
            var v = o.GetDoubleArray(key);
            if (v == null || v.Length != 3 || v.Any(x => double.IsNaN(x) || double.IsInfinity(x)) || v.Sum(x => x * x) < 1e-24)
                throw new JsonException("export crystals orientation." + key + " must be three numbers, not all zero.");
            return v;
        }

        private static double[] Unit(double[] v) { double n = Math.Sqrt(v.Sum(x => x * x)); return v.Select(x => x / n).ToArray(); }
        private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        private static double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };

        /// <summary>Orthonormal crystal frame (x, y, z) in local coordinates (Gram-Schmidt of the x axis against the optic axis).</summary>
        public (double[] X, double[] Y, double[] Z) Frame()
        {
            var z = Unit(Axis);
            double d = Dot(XAxis, z);
            var x = new[] { XAxis[0] - d * z[0], XAxis[1] - d * z[1], XAxis[2] - d * z[2] };
            if (x.Sum(v => v * v) < 1e-12 * XAxis.Sum(v => v * v))
                throw new JsonException("export crystals orientation: xAxis is parallel to axis; give a crystal x axis that is not along the optic axis.");
            x = Unit(x);
            return (x, Cross(z, x), z);
        }

        /// <summary>The cut: direction of <paramref name="k"/> (global, any length) in the crystal frame. <paramref name="frame"/> is
        /// the row's local-to-global matrix (r11 r12 r13 r21 ... r33, optionally followed by the origin); theta in [0, 180], phi in (-180, 180].</summary>
        public (double ThetaDeg, double PhiDeg) Angles(double[] frame, double[] k)
        {
            if (frame == null || frame.Length < 9) throw new InvalidOperationException("no local-to-global matrix for the crystal surface (GetGlobalMatrix failed when sampling).");
            double[] G(double[] v) => new[] { frame[0] * v[0] + frame[1] * v[1] + frame[2] * v[2], frame[3] * v[0] + frame[4] * v[1] + frame[5] * v[2], frame[6] * v[0] + frame[7] * v[1] + frame[8] * v[2] };
            var (x, y, z) = Frame();
            var kk = Unit(k); var xg = G(x); var yg = G(y); var zg = G(z);
            double cz = Math.Max(-1, Math.Min(1, Dot(kk, zg)));
            double theta = Math.Acos(cz) * 180 / Math.PI;
            double phi = Math.Atan2(Dot(kk, yg), Dot(kk, xg)) * 180 / Math.PI;
            if (theta < 1e-9) phi = 0; // along the axis: phi is undefined
            return (theta, phi);
        }
    }

    /// <summary>Zemax material name to the engine's built-in crystal.</summary>
    public static class CrystalNames
    {
        private static string Norm(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

        /// <summary>
        /// "BBO", "bbo_o", "BBO-E", "LBO (X)", "MgO:LiNbO3" ... The ordinary / extraordinary / axis tag after a separator or in brackets is dropped
        /// (OpticStudio models each polarisation as its own glass; the engine's crystal carries all indices). Null: not a built-in crystal.
        /// </summary>
        public static string FromZemax(string material)
        {
            if (string.IsNullOrWhiteSpace(material)) return null;
            string m = material.Trim();
            var names = CrystalLibrary.Names;
            string Find(string s) { string n = Norm(s); return names.FirstOrDefault(c => Norm(c) == n); }
            var hit = Find(m);
            if (hit != null) return hit;
            // strip a trailing tag: BBO_O, BBO-E, LBO (X), KTP.Z
            int cut = m.LastIndexOfAny(new[] { '_', '-', ' ', '(', '.' });
            if (cut > 0)
            {
                string tag = Norm(m.Substring(cut));
                if (tag == "O" || tag == "E" || tag == "X" || tag == "Y" || tag == "Z" || tag == "OR" || tag == "ER" || tag == "ORD" || tag == "EXT") return Find(m.Substring(0, cut));
            }
            return null;
        }
    }

    internal static class CrystalExport
    {
        /// <summary>
        /// The "crystal" element for one pass through crystal surfaces (<paramref name="gaps"/> = the gaps inside it).
        /// lengthM = the geometric chief-ray length at the carrier; the cut is that ray's direction in the crystal frame.
        /// The refraction at the faces and the Fresnel losses stay with the "interface" elements around it.
        /// </summary>
        public static JsonObject Build(ZemaxSample d, CrystalRule rule, string crystal, string id, string label, List<int> gaps, int jc, double lengthM, List<string> notes)
        {
            var e = new JsonObject().Set("id", id).Set("type", "crystal").Set("label", label)
                .Set("surfaces", JsonValue.FromArray(new double[] { gaps[0] - 1, gaps[gaps.Count - 1] }))
                .Set("crystal", crystal).Set("lengthM", lengthM);
            foreach (var kv in rule.Element) e.Set(kv.Key, kv.Value);
            if (rule.Orientation != null)
            {
                int entry = gaps[0] - 1;
                int fs = rule.Orientation.Surface ?? entry;
                if (d.Frames == null || fs < 0 || fs >= d.Frames.Length || d.Frames[fs] == null)
                {
                    notes.Add(label + ": no local-to-global matrix for surface " + fs + " in the sample (GetGlobalMatrix failed): cut left to the interaction (\"auto\")");
                    e.Set("cut", "auto");
                }
                else
                {
                    var k = new[] { d.Gl[jc][entry], d.Gm[jc][entry], d.Gn[jc][entry] };
                    var (th, ph) = rule.Orientation.Angles(d.Frames[fs], k);
                    e.Set("cut", new JsonObject().Set("thetaDeg", th).Set("phiDeg", ph));
                    notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: chief ray at {1:F2} nm makes theta = {2:F3} deg, phi = {3:F3} deg with the {4} axes (frame of surface {5})",
                        label, d.CarrierUm * 1e3, th, ph, crystal, fs));
                }
            }
            return e;
        }
    }
}
