// CompilerSplitterCoating.cs -- a coating stack on a splitter (beamSplitter, polarizingSplitter, dichroic, leakMirror) and on a chirpedMirror: the
// stack's complex reflection and transmission replace the parametric splitting ratio (reflectivity, transmissionP / reflectivityS, edgeWavelengthM,
// transmission) or the chirped mirror's polynomial phase (gddFs2, ...); giving both is an error that names both keys.
//
//   partial class Compiler
//     Func<double, SplitterCoefficients> ReadSplitterCoating(Ctx c, SystemElement e, CompiledElement ce, string type)
//                       null without "coating" (the parametric splitter, unchanged). With it: the coating (a name or inline, any kind) between the
//                       incident medium ("medium", default Air) and the substrate ("substrate": a material, a substrate name or {material}, default
//                       the splitter's "material", else FusedSilica) at "aoiDeg" (default 45); r, t for light arriving on port a (from the medium),
//                       r', t' on port b (from the substrate: a stack is evaluated reversed at the refracted angle; another kind takes the Stokes
//                       relations t' = t, r' = -r* t / t*); s and p onto x and y by "planeOfIncidenceDeg" (90, the default: s along y, p along x; or 0).
//                       A stack with n_medium sin(aoi) >= n_substrate has no substrate-side angle: FromSubstrateError (an error when that side is lit,
//                       SubstrateSideTirMessage); another kind carries StokesDefect = |1 - |r|^2 - |t|^2| (a warning when lit from the substrate).
//     bool CompileChirpedMirrorCoating(Ctx c, SystemElement e, CompiledElement ce)
//                       false without "coating"; with it one InterfaceTerm in reflection whose coefficients are r(omega)^bounces (BounceCoating)
//                       between Air and "substrate" (default FusedSilica) at "aoiDeg" (default 0).
//
// Docs: docs/reference/branches.md#beam-splitters (splitters with a coating), docs/reference/components.md (chirped mirror), docs/plugins/coatings.md.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    public static partial class Compiler
    {
        /// <summary>The keys of the parametric splitting ratio of each splitter type (lower case): a coating replaces them.</summary>
        private static readonly Dictionary<string, string[]> SplitterRatioKeys = new Dictionary<string, string[]>
        {
            { "beamsplitter", new[] { "reflectivity" } },
            { "polarizingsplitter", new[] { "transmissionP", "reflectivityS" } },
            { "leakmirror", new[] { "transmission", "transmissionSpectrum", "wavelengthsM", "gddFs2", "leakGddFs2" } },
            { "dichroic", new[] { "edgeWavelengthM", "edgeWidthM", "reflectLong" } },
        };

        /// <summary>The coefficients of a splitter's coating (see the file header), or null when it has no "coating".</summary>
        private static Func<double, SplitterCoefficients> ReadSplitterCoating(Ctx c, SystemElement e, CompiledElement ce, string type)
        {
            string where = "element '" + e.Id + "'";
            if (!HasKey(c, e, "coating"))
            {
                foreach (var k in new[] { "substrate", "medium", "aoiDeg", "aoiRad", "planeOfIncidenceDeg", "planeOfIncidenceRad" })
                    if (HasKey(c, e, k)) throw new JsonException(where + ": \"" + k + "\" describes the splitter's coating and needs \"coating\" (a stack or a coating name); without a coating the splitter is parametric (" + string.Join(", ", SplitterRatioKeys[type]) + ").");
                return null;
            }
            foreach (var k in SplitterRatioKeys[type])
                if (HasKey(c, e, k))
                    throw new JsonException(where + ": \"coating\" and \"" + k + "\" both set how the " + e.Type + " splits the light -- give one (the coating's stack gives r and t at every wavelength and angle; \"" + k + "\" is the parametric " + e.Type + ").");
            var coat = CoatingFrom(c, e, "coating");
            var medium = GetMaterial(c, Str(c, e, "medium", "Air"));
            var substrate = SplitterSubstrate(c, e, ce, where);
            double aoi = AoiOf(c, e, Math.PI / 4);
            if (!(Math.Abs(aoi) < Math.PI / 2)) throw new JsonException(where + ": aoiDeg must lie between -90 and 90 degrees.");
            double psi = Angle(c, e, "planeOfIncidence", Math.PI / 2), m = ((psi % Math.PI) + Math.PI) % Math.PI;
            bool sAlongY = Math.Abs(m - Math.PI / 2) < 1e-9, sAlongX = m < 1e-9 || Math.PI - m < 1e-9;
            if (!sAlongY && !sAlongX)
                throw new JsonException(string.Format(CultureInfo.InvariantCulture, "{0}: planeOfIncidenceDeg = {1:G6} -- a splitter with a coating takes s along y (90, the default) or along x (0); turn the polarisation with a rotator or a waveplate before the splitter instead.", where, psi * 180 / Math.PI));
            var stack = coat as StackCoating;
            var rev = stack != null ? stack.Layers.Reverse().ToList() : null;
            var sinA = Math.Sin(aoi);
            ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "coating: {0} between {1} (port a's side) and {2} (port b's side) at {3:G6} deg; s along {4}, p along {5}; {6}",
                coat.Description, medium.Name, substrate.Name, aoi * 180 / Math.PI, sAlongY ? "y" : "x", sAlongY ? "x" : "y",
                stack != null ? "port b sees the stack from the substrate (layers reversed)" : "port b by the Stokes relations (t' = t, r' = -r* t / t*: a lossless coating)"));
            if (stack != null && c.Omega0 > 0)
            {
                double n0c = ThinFilm.ComplexIndex(medium, c.Omega0).Real, nsc = ThinFilm.ComplexIndex(substrate, c.Omega0).Real;
                if (Math.Abs(n0c * sinA) >= nsc)
                    ce.Notes.Add("coating: total internal reflection at the carrier (n_medium sin(aoi) >= n_substrate): port a reflects totally; light on the substrate side is an error ("
                        + SubstrateSideTirMessage(where, medium.Name, substrate.Name, aoi, n0c, nsc, c.Omega0) + ")");
            }
            ce.Notes.Add("coating: the substrate is semi-infinite (its back face is not modelled: give it its own element, a plate or faces, if it matters)");
            return w =>
            {
                var n0 = ThinFilm.ComplexIndex(medium, w); var ns = ThinFilm.ComplexIndex(substrate, w);
                var f = coat.Evaluate(w, aoi, n0, ns);
                SurfaceCoefficients g;
                string tir = null; double defect = double.NaN;
                if (stack != null)
                {
                    double st = n0.Real * sinA / ns.Real;
                    if (Math.Abs(st) < 1) g = ThinFilm.Evaluate(w, Math.Asin(st), ns, n0, rev);
                    else { g = new SurfaceCoefficients(); tir = SubstrateSideTirMessage(where, medium.Name, substrate.Name, aoi, n0.Real, ns.Real, w); }
                }
                else
                {
                    Complex R2(Complex r, Complex t) => t == Complex.Zero ? -Complex.Conjugate(r) : -Complex.Conjugate(r) * t / Complex.Conjugate(t);
                    g = new SurfaceCoefficients { Rs = R2(f.Rs, f.Ts), Rp = R2(f.Rp, f.Tp), Ts = f.Ts, Tp = f.Tp };
                    double Sq(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;
                    defect = Math.Max(Math.Abs(1 - Sq(f.Rs) - Sq(f.Ts)), Math.Abs(1 - Sq(f.Rp) - Sq(f.Tp)));
                }
                return sAlongY
                    ? new SplitterCoefficients { Rx = f.Rp, Ry = f.Rs, Tx = f.Tp, Ty = f.Ts, R2x = g.Rp, R2y = g.Rs, T2x = g.Tp, T2y = g.Ts, FromSubstrateError = tir, StokesDefect = defect }
                    : new SplitterCoefficients { Rx = f.Rs, Ry = f.Rp, Tx = f.Ts, Ty = f.Tp, R2x = g.Rs, R2y = g.Rp, T2x = g.Ts, T2y = g.Tp, FromSubstrateError = tir, StokesDefect = defect };
            };
        }

        /// <summary>The error for light on a stack splitter's substrate side when n_medium sin(aoi) &gt;= n_substrate at <paramref name="w"/>: no angle in the
        /// substrate sends light into the medium at aoi (total internal reflection), so r' and t' do not exist for that geometry.</summary>
        internal static string SubstrateSideTirMessage(string where, string medium, string substrate, double aoi, double n0, double ns, double w)
        {
            double crit = n0 > ns ? Math.Asin(ns / n0) * 180 / Math.PI : 90;
            return string.Format(CultureInfo.InvariantCulture,
                "{0}: light arrives from the substrate ({1}, n = {2:G6}) but cannot leave into the medium ({3}, n = {4:G6}) at aoiDeg = {5:G6}: n_medium sin(aoi) = {6:G6} >= n_substrate at {7:G6} nm (total internal reflection: no propagating angle in the substrate). "
                + "Use aoiDeg below {8:G4} deg, a substrate of higher index than {6:G4}, or a medium of lower index (\"medium\", default Air).",
                where, substrate, ns, medium, n0, aoi * 180 / Math.PI, n0 * Math.Abs(Math.Sin(aoi)), 2e9 * Math.PI * Numerics.PhysicalConstants.SpeedOfLightMPerS / w, crit);
        }

        /// <summary>The material behind a splitter's or chirped mirror's coating: "substrate" (a material name, a name of the file's substrates or the
        /// catalogue, or {material, ...}); else the splitter's glass "material"; else FusedSilica. A substrate thickness is not used (a note says so).</summary>
        private static Material SplitterSubstrate(Ctx c, SystemElement e, CompiledElement ce, string where)
        {
            var r = Find(c, e, "substrate");
            JsonValue v = r != null ? r.RawValue : e.Json["substrate"];
            string name = null; JsonObject o = null;
            if (v != null && !v.IsNull)
            {
                if (v.Kind == JsonKind.Object) o = v.AsObject();
                else if (v.Kind == JsonKind.String)
                {
                    string s = v.AsString();
                    foreach (var kv in c.Sys.Substrates) if (string.Equals(kv.Key, s, StringComparison.OrdinalIgnoreCase)) o = kv.Value.AsObject();
                    if (o == null) foreach (var b in Optics.SubstrateCatalog.BuiltIn) if (string.Equals(b.Name, s, StringComparison.OrdinalIgnoreCase)) o = new JsonObject().Set("material", b.Material).Set("thicknessM", b.ThicknessM);
                    if (o == null) name = s;
                }
                else throw new JsonException(where + ": \"substrate\" is a material name, a substrate name or an object {material}.");
                if (o != null)
                {
                    name = o.GetString("material", null) ?? throw new JsonException(where + ": the substrate object needs \"material\".");
                    if (o.Has("thicknessM")) ce.Notes.Add("coating: the substrate's thickness is not used (the substrate is semi-infinite behind the coating)");
                }
            }
            name = name ?? Str(c, e, "material", null) ?? "FusedSilica";
            return GetMaterial(c, name);
        }

        /// <summary>A chirped mirror with a "coating": the stack's reflection per bounce, r(omega)^bounces, in place of gddFs2 / todFs3 / fodFs4 / reflectance
        /// and the ripple (together they are an error naming both). False when the element has no coating.</summary>
        private static bool CompileChirpedMirrorCoating(Ctx c, SystemElement e, CompiledElement ce)
        {
            string where = "element '" + e.Id + "'";
            if (!HasKey(c, e, "coating"))
            {
                foreach (var k in new[] { "substrate", "aoiDeg", "aoiRad", "planeOfIncidenceDeg", "planeOfIncidenceRad" })
                    if (HasKey(c, e, k)) throw new JsonException(where + ": \"" + k + "\" describes the chirped mirror's coating and needs \"coating\"; without a coating the mirror is the polynomial phase (gddFs2, todFs3, fodFs4).");
                return false;
            }
            foreach (var k in new[] { "gddFs2", "gddS2", "todFs3", "todS3", "fodFs4", "fodS4", "reflectance", "rippleGddFs2", "rippleGddS2", "referenceWavelengthM" })
                if (HasKey(c, e, k))
                    throw new JsonException(where + ": \"coating\" and \"" + k + "\" both describe the chirped mirror's reflection -- give one (the coating's stack gives r(omega), its phase and its reflectance; \"" + k + "\" is the polynomial model).");
            int bounces = (int)Num(c, e, "bounces", 1);
            if (bounces < 1) throw new JsonException(where + ": bounces must be 1 or more.");
            var coat = CoatingFrom(c, e, "coating");
            var substrate = SplitterSubstrate(c, e, ce, where);
            double aoi = AoiOf(c, e, 0);
            if (!(Math.Abs(aoi) < Math.PI / 2)) throw new JsonException(where + ": aoiDeg must lie between -90 and 90 degrees.");
            var basis = BasisTracker.FromPsi(Angle(c, e, "planeOfIncidence", Math.PI / 2));
            var air = GetMaterial(c, "Air");
            ce.Pre.Add(new InterfaceTerm(ce.Label + " (" + bounces + " bounces)", air, substrate, new BounceCoating(coat, bounces), "reflect", _ => aoi, basis) { AngleResolved = c.Run.Physics.AngleResolvedCoatings });
            ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "coating: {0} on {1} at {2:G6} deg, {3} bounce(s): r(omega)^{3} (its phase, group delay and reflectance)", coat.Description, substrate.Name, aoi * 180 / Math.PI, bounces));
            return true;
        }
    }
}
