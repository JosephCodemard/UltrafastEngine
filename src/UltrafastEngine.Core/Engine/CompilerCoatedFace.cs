// CompilerCoatedFace.cs -- the end faces of an element ("faces": a coating or bare Fresnel on the front and back face),
// flat, at normal incidence and linear; and the ghost round trip between the two faces, shared by plates and by the
// other elements with end faces.
//
// An element without "faces" compiles exactly as before (ReadFaces returns null). With "faces" the front face becomes an
// InterfaceTerm at the start of the element's Pre terms (outside -> inside), the back face one at the end of its Post
// terms (inside -> outside), so their reflection and absorption are booked in the loss budget ("fresnel" / "coating").
// An amplifier crosses its faces on every pass (Gain/GainElements.cs, AmplifierElement.Faces). Plates map their old keys
// (coating, coatingFront, coatingBack) onto the same FaceSet with the old evaluation of the back face.
//
//   partial class Compiler
//     FaceSet ReadFaces(Ctx c, SystemElement e, bool plateKeys)                 null: no faces and no old plate keys
//     void AddFaceTerms(Ctx c, SystemElement e, CompiledElement ce, string type) after the element's own compile
//     Func<double,(Complex,Complex)> GhostRoundTrip(Material inside, Material outside, ICoating frontIn, ICoating backIn,
//          Func<double,double> thetaT, double d, double rFrontOverride, double rBackOverride, Func<double,double> od)
//                                                                               one round trip back face -> front face (s, p)
//
// Reference: docs/reference/components.md#faces; the plate: CompilerComponents.cs (CompilePlate).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Optics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    public static partial class Compiler
    {
        /// <summary>Element types (lower case, aliases included) that take "faces" besides the plates.</summary>
        private static readonly HashSet<string> FaceElementTypes = new HashSet<string>
            { "bulk", "medium", "crystal", "gain", "amplifier", "lens", "waveplate", "faradayrotator", "faraday", "polarizer" };

        private static bool HasKey(Ctx c, SystemElement e, string key) => e.Json.Has(key) || c.Ov.FindReplace("element", e.Id, e.Type, key) != null;

        /// <summary>
        /// The faces of an element: from "faces" (layers listed from the outside medium inward) and, for plates
        /// (<paramref name="plateKeys"/>), from the old keys coating / coatingFront / coatingBack (old evaluation). A face set by
        /// an old key and by "faces" is an error naming both. Returns null when the element has neither (it then compiles as
        /// before); for a plate it always returns a set (bare Fresnel faces by default).
        /// </summary>
        private static FaceSet ReadFaces(Ctx c, SystemElement e, bool plateKeys)
        {
            var fr = Find(c, e, "faces");
            JsonValue fv = fr != null ? fr.RawValue : e.Json["faces"];
            bool hasFaces = fv != null && !fv.IsNull;
            string where = "element '" + e.Id + "'";
            FaceSpec front = null, back = null;
            bool frontSet = false, backSet = false;
            string frontKey = "faces", backKey = "faces";
            if (hasFaces)
            {
                if (fv.Kind == JsonKind.String) { front = ParseFace(c, e, fv, "faces", fr); back = ParseFace(c, e, fv, "faces", fr); frontSet = backSet = true; }
                else if (fv.Kind == JsonKind.Object)
                {
                    var o = fv.AsObject();
                    JsonObject common = null;
                    if (o.Has("coating") || o.Has("fresnel"))
                    {
                        common = new JsonObject();
                        if (o.Has("coating")) common.Set("coating", o["coating"]);
                        if (o.Has("fresnel")) common.Set("fresnel", o["fresnel"]);
                    }
                    if (o.Has("front")) { front = ParseFace(c, e, o["front"], "faces.front", fr); frontSet = true; frontKey = "faces.front"; }
                    else if (common != null) { front = ParseFace(c, e, common, "faces", fr); frontSet = true; }
                    if (o.Has("back")) { back = ParseFace(c, e, o["back"], "faces.back", fr); backSet = true; backKey = "faces.back"; }
                    else if (common != null) { back = ParseFace(c, e, common, "faces", fr); backSet = true; }
                }
                else throw new JsonException(where + ": \"faces\" must be \"fresnel\", a coating name, or an object {front, back} (or {coating} for both faces).");
            }

            bool legacyFront = false, legacyBack = false;
            if (plateKeys)
            {
                string lfKey = HasKey(c, e, "coatingFront") ? "coatingFront" : HasKey(c, e, "coating") ? "coating" : null;
                string lbKey = HasKey(c, e, "coatingBack") ? "coatingBack" : HasKey(c, e, "coating") ? "coating" : null;
                if (frontSet && lfKey != null) throw new JsonException(where + ": \"" + lfKey + "\" and \"" + frontKey + "\" both set the front face -- give one (\"" + frontKey + "\" lists the layers from the outside medium inward).");
                if (backSet && lbKey != null) throw new JsonException(where + ": \"" + lbKey + "\" and \"" + backKey + "\" both set the back face -- give one (\"" + backKey + "\" lists the layers from the outside medium inward).");
                // the old keys, in the order the plate has always read them (front, then back)
                if (!frontSet)
                {
                    var fc = CoatingFrom(c, e, "coatingFront") ?? CoatingFrom(c, e, "coating");
                    front = new FaceSpec { Coating = fc, LayersFromOutside = false, Origin = lfKey ?? "bare" };
                    legacyFront = lfKey != null;
                }
                if (!backSet)
                {
                    var bc = CoatingFrom(c, e, "coatingBack") ?? CoatingFrom(c, e, "coating");
                    back = new FaceSpec { Coating = bc, LayersFromOutside = false, Origin = lbKey ?? "bare" };
                    legacyBack = lbKey != null;
                }
            }
            else if (!hasFaces) return null;

            front = front ?? new FaceSpec { Origin = "bare" };
            back = back ?? new FaceSpec { Origin = "bare" };

            // the ghost reflectance keys describe a face too: with "faces" on the same face they would say it twice
            var go = e.Json["ghosts"]?.Kind == JsonKind.Object ? e.Json.GetObject("ghosts") : null;
            if (go != null && frontSet && go.Has("frontReflectance"))
                throw new JsonException(where + ": \"ghosts.frontReflectance\" and \"" + frontKey + "\" both set the front face -- give one (the ghost then takes the reflectance of the face's coating).");
            if (go != null && backSet && go.Has("backReflectance"))
                throw new JsonException(where + ": \"ghosts.backReflectance\" and \"" + backKey + "\" both set the back face -- give one (the ghost then takes the reflectance of the face's coating).");

            var set = new FaceSet { Front = front, Back = back, Legacy = !hasFaces };
            if (hasFaces || legacyFront || legacyBack)
                c.Out.Provenance.Record("element:" + e.Id, "faces", set.Describe(), fr?.Source ?? ModelSource.SystemData, fr?.Origin ?? "system file");
            return set;
        }

        /// <summary>One face: "fresnel" / "bare" / "none" (bare Fresnel), a coating name, or {coating, fresnel}.</summary>
        private static FaceSpec ParseFace(Ctx c, SystemElement e, JsonValue v, string key, OverrideRule rule)
        {
            string where = "element '" + e.Id + "'." + key;
            if (v.Kind == JsonKind.String)
            {
                string s = v.AsString();
                if (s.Equals("fresnel", StringComparison.OrdinalIgnoreCase) || s.Equals("bare", StringComparison.OrdinalIgnoreCase) || s.Equals("none", StringComparison.OrdinalIgnoreCase))
                    return new FaceSpec { Origin = key };
                return new FaceSpec { Coating = CoatingFromValue(c, e, v, key, rule), Origin = key };
            }
            if (v.Kind != JsonKind.Object) throw new JsonException(where + " must be \"fresnel\", a coating name, or an object {coating, fresnel}.");
            var o = v.AsObject();
            bool fresnel = o.GetBool("fresnel", true);
            var cv = o["coating"];
            bool coated = cv != null && !cv.IsNull;
            if (coated && !fresnel) throw new JsonException(where + ": \"coating\" and \"fresnel\": false contradict each other -- a coated face has the coating's reflection; \"fresnel\": false alone is an ideal face that does not reflect.");
            var f = new FaceSpec { Fresnel = fresnel, Origin = key };
            if (coated) f.Coating = CoatingFromValue(c, e, cv, key + ".coating", rule);
            return f;
        }

        /// <summary>
        /// The faces of a bulk piece, crystal, gain medium, amplifier, lens, waveplate, Faraday rotator or polariser (normal
        /// incidence): the front face first among the Pre terms, the back face last among the Post terms; an amplifier
        /// crosses both on every pass. The inside index is the element's material (<see cref="CompiledElement.InsideMaterial"/>).
        /// </summary>
        private static void AddFaceTerms(Ctx c, SystemElement e, CompiledElement ce, string type)
        {
            var fs = ReadFaces(c, e, false);
            if (fs == null) return;
            var inside = ce.InsideMaterial;
            if (inside == null)
                throw new JsonException("element '" + e.Id + "': faces on a " + e.Type + " need its material" +
                    (type == "waveplate" ? " (a thick waveplate: give \"material\", or indexOrdinary and indexExtraordinary)" : " (give \"material\")") + ".");
            var outside = GetMaterial(c, type == "lens" ? Str(c, e, "medium", "Air") : "Air");
            fs.Inside = inside; fs.Outside = outside;
            var basis = BasisTracker.FromPsi(Math.PI / 2);
            InterfaceTerm Term(string side, Material a, Material b, ICoating coat) => new InterfaceTerm(ce.Label + " " + side + " face", a, b, coat, "refract", _ => 0.0, basis);
            if (ce.Active is Gain.AmplifierElement amp)
            {
                amp.Faces = new FacePasses(
                    fs.Front.Acts ? Term("front", outside, inside, fs.Front.FromOutside) : null,
                    fs.Back.Acts ? Term("back", inside, outside, fs.Back.FromInside) : null,
                    fs.Back.Acts ? Term("back", outside, inside, fs.Back.FromOutside) : null,
                    fs.Front.Acts ? Term("front", inside, outside, fs.Front.FromInside) : null);
                ce.Notes.Add("faces: crossed on every pass (" + fs.Describe() + ")");
            }
            else
            {
                if (fs.Front.Acts) ce.Pre.Insert(0, Term("front", outside, inside, fs.Front.FromOutside));
                if (fs.Back.Acts) ce.Post.Add(Term("back", inside, outside, fs.Back.FromInside));
            }
            ce.Faces = fs;
            ce.Notes.Add("faces at normal incidence, " + outside.Name + " | " + inside.Name + ": " + fs.Describe());
            if (type == "crystal")
                ce.Notes.Add("faces: one isotropic index for every wave (the crystal's x / ordinary index); generated waves leave through the back face at their own frequency");
            if (type == "waveplate")
                ce.Notes.Add("faces: one isotropic index (the ordinary index) for both axes");
        }

        /// <summary>
        /// One ghost round trip inside a plate-like element, per polarisation: the light reflects from the back face and then
        /// from the front face (both seen from inside), r_b r_f exp(i 2 n(w) w d cos(theta_t) / c), times the amplitude
        /// attenuation of the material over the two passes and the absorptive OD (<paramref name="od"/>, may be null). A
        /// reflectance override (power, NaN = none) replaces the face's coefficient by its square root.
        /// </summary>
        private static Func<double, (Complex, Complex)> GhostRoundTrip(Material mat, Material medium, ICoating frontIn, ICoating backIn, Func<double, double> thetaT,
            double d, double rFrontOverride, double rBackOverride, Func<double, double> od)
        {
            var att = mat.Attenuation;
            return w =>
            {
                double th = thetaT(w);
                if (double.IsNaN(th)) return (Complex.Zero, Complex.Zero);
                var n0 = ThinFilm.ComplexIndex(mat, w); var ns = ThinFilm.ComplexIndex(medium, w);
                var cb = backIn.Evaluate(w, th, n0, ns); var cf = frontIn.Evaluate(w, th, n0, ns);
                Complex rbs = double.IsNaN(rBackOverride) ? cb.Rs : Math.Sqrt(rBackOverride), rbp = double.IsNaN(rBackOverride) ? cb.Rp : Math.Sqrt(rBackOverride);
                Complex rfs = double.IsNaN(rFrontOverride) ? cf.Rs : Math.Sqrt(rFrontOverride), rfp = double.IsNaN(rFrontOverride) ? cf.Rp : Math.Sqrt(rFrontOverride);
                double psi = 2 * mat.IndexAt(w) * w * d * Math.Cos(th) / Cl;
                double a = 1;
                if (att != null) { var al = new double[1]; att.Evaluate(new[] { w }, al); a *= Math.Exp(-al[0] * d / Math.Cos(th)); }   // amplitude over 2 passes = exp(-alpha L)
                if (od != null) a *= Math.Pow(10, -od(w));
                var ph = Complex.FromPolarCoordinates(a, psi);
                return (rbs * rfs * ph, rbp * rfp * ph);
            };
        }
    }
}
