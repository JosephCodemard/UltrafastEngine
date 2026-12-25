// CompilerCoatedFace.cs -- the end faces of an element ("faces": a coating or bare Fresnel on the front and back face),
// flat and linear, at normal incidence or tilted (tiltDeg, "brewster"; wedgeDeg between them); and the ghost round trip
// between the two faces, shared by plates and by the other elements with end faces.
//
// An element without "faces" compiles exactly as before (ReadFaces returns null). With "faces" the front face becomes an
// InterfaceTerm at the start of the element's Pre terms (outside -> inside), the back face one at the end of its Post
// terms (inside -> outside), so their reflection and absorption are booked in the loss budget ("fresnel" / "coating").
// Tilted faces: the front face sees the fixed external angle, the back face theta_int(w) + wedge (Optics/Face.cs); a tilted
// pair of parallel faces adds the tilted-plate path phase (AddTiltedPath); the tracked beam refracts at both faces
// (TrackFace); a wedge deviates the beam (FaceSet.DeviationRad, added to the beam's x tilt; summary value faceDeviationRad).
// An amplifier crosses its faces on every pass (Gain/GainElements.cs, AmplifierElement.Faces); their group delay goes to the
// grid planner (CompiledElement.ActiveGroupDelay). Plates map their old keys (coating, coatingFront, coatingBack) onto the
// same FaceSet with the old evaluation of the back face; prisms map aoiDeg / apexDeg / fresnel onto a tilted FaceSet.
//
//   partial class Compiler
//     FaceSet ReadFaces(Ctx c, SystemElement e, bool plateKeys)                 null: no faces and no old plate keys
//     FaceSet ReadPrismFaces(Ctx c, SystemElement e)                            faces or the old "fresnel" key of a prism
//     void ResolveTilts(Ctx c, SystemElement e, CompiledElement ce, FaceSet fs, string type, Func<double,double> nOut, Func<double,double> nIn)
//     void AddFaceTerms(Ctx c, SystemElement e, CompiledElement ce, string type) after the element's own compile
//     void TrackFace(Ctx c, CompiledElement ce, bool front)                     the tracked beam through one tilted face
//     CoatingFaceSegment FaceNonlinear(Ctx c, SystemElement e, CompiledElement ce, FaceSpec face, bool backFace, bool fromInside, Material incident,
//          Material substrate, double aoiRad, double[] basis, LinearTerm anchor, bool inPost)   a face coating's "nonlinear" in transmission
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
                    if (o.Has("coating") || o.Has("fresnel") || o.Has("tiltDeg"))
                    {
                        common = new JsonObject();
                        if (o.Has("coating")) common.Set("coating", o["coating"]);
                        if (o.Has("fresnel")) common.Set("fresnel", o["fresnel"]);
                        if (o.Has("tiltDeg")) common.Set("tiltDeg", o["tiltDeg"]);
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
            if (plateKeys && (front.TiltGiven || back.TiltGiven))
                throw new JsonException(where + ": \"tiltDeg\" on the faces of a " + e.Type + " -- its faces are parallel and tilted by \"aoiDeg\" (\"wedgeDeg\" of a plate tilts its ghosts only); give aoiDeg.");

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
                var sc = CoatingFromValue(c, e, v, key, rule, true, out var sj);
                return new FaceSpec { Coating = sc, CoatingJson = sj, Origin = key };
            }
            if (v.Kind != JsonKind.Object) throw new JsonException(where + " must be \"fresnel\", a coating name, or an object {coating, fresnel}.");
            var o = v.AsObject();
            bool fresnel = o.GetBool("fresnel", true);
            var cv = o["coating"];
            bool coated = cv != null && !cv.IsNull;
            if (coated && !fresnel) throw new JsonException(where + ": \"coating\" and \"fresnel\": false contradict each other -- a coated face has the coating's reflection; \"fresnel\": false alone is an ideal face that does not reflect.");
            var f = new FaceSpec { Fresnel = fresnel, Origin = key };
            double rr = FaceRadius(o, "radiusOfCurvatureM", where, double.PositiveInfinity);
            f.RadiusXM = FaceRadius(o, "radiusOfCurvatureXM", where, rr);
            f.RadiusYM = FaceRadius(o, "radiusOfCurvatureYM", where, rr);
            RejectAsphere(o, where);
            if (o.Has("conicConstant") && !o["conicConstant"].IsNull)
            {
                double kappa = o.GetDouble("conicConstant", double.NaN);
                if (o["conicConstant"].Kind != JsonKind.Number || double.IsNaN(kappa) || double.IsInfinity(kappa))
                    throw new JsonException(where + ".conicConstant must be a number (dimensionless; 0 = sphere, -1 = paraboloid).");
                if (kappa != 0)
                {
                    if (!f.Curved) throw new JsonException(where + ".conicConstant is given on a flat face: a conic constant changes a curved surface, so give radiusOfCurvatureM too (or leave conicConstant out).");
                    if (!(f.RadiusXM == f.RadiusYM))
                        throw new JsonException(where + ".conicConstant needs the same radius in both planes (radiusOfCurvatureM alone, or radiusOfCurvatureXM = radiusOfCurvatureYM): the conic sag formula is only used for round faces (toric and biconic conics come in 1.1).");
                    f.ConicConstant = kappa;
                }
            }
            if (coated) { f.Coating = CoatingFromValue(c, e, cv, key + ".coating", rule, true, out var fj); f.CoatingJson = fj; }
            var tv = o["tiltDeg"];
            if (tv != null && !tv.IsNull)
            {
                f.TiltGiven = true;
                if (tv.Kind == JsonKind.String && tv.AsString().Equals("brewster", StringComparison.OrdinalIgnoreCase)) f.Brewster = true;
                else if (tv.Kind == JsonKind.Number) f.TiltRad = tv.AsDouble() * Math.PI / 180;
                else throw new JsonException(where + ".tiltDeg must be a number (degrees) or \"brewster\".");
                if (Math.Abs(f.TiltRad) >= Math.PI / 2) throw new JsonException(where + ".tiltDeg must lie between -90 and 90 degrees.");
            }
            return f;
        }

        /// <summary>Aspheric coefficients are not in 1.0.0: any key "asphere" or "aspheric..." is an error that says so.</summary>
        internal static void RejectAsphere(JsonObject o, string where)
        {
            foreach (var k in o.Keys)
                if (k.Equals("asphere", StringComparison.OrdinalIgnoreCase) || k.StartsWith("aspheric", StringComparison.OrdinalIgnoreCase))
                    throw new JsonException(where + "." + k + ": aspheric coefficients arrive in 1.1; in 1.0.0 a face is a sphere or, with conicConstant, a conic (conicConstant -1 is a paraboloid).");
        }

        /// <summary>A face radius of curvature (m); absent = <paramref name="fallback"/>; 0, NaN or infinity given explicitly is an error (flat = leave the key out).</summary>
        private static double FaceRadius(JsonObject o, string key, string where, double fallback)
        {
            if (!o.Has(key) || o[key].IsNull) return fallback;
            double r = o.GetDouble(key, double.NaN);
            if (double.IsNaN(r) || double.IsInfinity(r) || r == 0)
                throw new JsonException(where + "." + key + " must be a non-zero number of metres (positive = centre of curvature downstream); leave the key out for a flat face.");
            return r;
        }

        /// <summary>
        /// The tilts of the two faces (tiltDeg, "brewster") and the element's wedgeDeg, resolved at the carrier: front tilt tF (0 when
        /// not given, or back tilt - wedgeDeg), back tilt tB (tF + wedgeDeg when not given; "brewster" puts the back face at Brewster's
        /// angle from inside). wedgeDeg and the two tilts together must agree (tB - tF = wedge) or it is an error naming both.
        /// </summary>
        private static void ResolveTilts(Ctx c, SystemElement e, CompiledElement ce, FaceSet fs, string type, Func<double, double> nOut, Func<double, double> nIn)
        {
            string where = "element '" + e.Id + "'";
            bool wedgeGiven = HasKey(c, e, "wedgeDeg");
            double wedgeKey = wedgeGiven ? Num(c, e, "wedgeDeg", 0) * Math.PI / 180 : 0;
            var f = fs.Front; var b = fs.Back;
            fs.OutsideIndex = nOut; fs.InsideIndex = nIn; fs.Omega0 = c.Omega0;
            if (!f.TiltGiven && !b.TiltGiven && !wedgeGiven) return;
            if (type == "lens") throw new JsonException(where + ": a lens's faces are not tilted or wedged (\"tiltDeg\" / \"wedgeDeg\"); tilt a bulk piece or a plate instead.");
            double no = nOut(c.Omega0), ni = nIn(c.Omega0);
            double tF;
            if (f.Brewster) tF = Math.Atan(ni / no);
            else if (f.TiltGiven) tF = f.TiltRad;
            else tF = b.TiltGiven && !b.Brewster && wedgeGiven ? b.TiltRad - wedgeKey : 0;
            fs.FrontTiltRad = tF;
            double ti0 = fs.InternalAngle(c.Omega0);
            double tB;
            if (b.Brewster)
            {
                if (f.Brewster) tB = tF;   // parallel faces at Brewster's angle: the internal angle is Brewster's angle from inside
                else { double sgn = ti0 < 0 ? -1 : 1; tB = tF - ti0 + sgn * Math.Atan(no / ni); }
            }
            else if (b.TiltGiven) tB = b.TiltRad;
            else tB = tF + wedgeKey;
            if (Math.Abs(tB - tF) < 1e-12) tB = tF;
            fs.BackTiltRad = tB;
            if (wedgeGiven && Math.Abs(fs.WedgeRad - wedgeKey) > 1e-9)
                throw new JsonException(string.Format(CultureInfo.InvariantCulture,
                    "{0}: \"wedgeDeg\" ({1:G6} deg) and the faces' tilts (faces.back.tiltDeg - faces.front.tiltDeg = {2:G6} deg) disagree -- give one of them, or make them agree (the wedge is the back tilt minus the front tilt).",
                    where, wedgeKey * 180 / Math.PI, fs.WedgeRad * 180 / Math.PI));
            if (double.IsNaN(fs.ExitAngle(c.Omega0)))
                throw new JsonException(string.Format(CultureInfo.InvariantCulture, "{0}: total internal reflection at the back face (incidence {1:G5} deg from inside) -- reduce the wedge or the tilts.",
                    where, fs.BackIncidence(c.Omega0) * 180 / Math.PI));
            if (type == "amplifier" && fs.WedgeRad != 0)
                throw new JsonException(where + ": the faces of an amplifier crystal must be parallel (a wedge deviates every pass differently) -- give the same tiltDeg to both faces.");
        }

        /// <summary>
        /// The faces of a bulk piece, crystal, gain medium, amplifier, lens, waveplate, Faraday rotator or polariser (normal
        /// incidence or tilted): the front face first among the Pre terms, the back face last among the Post terms; an amplifier
        /// crosses both on every pass. The inside index is the element's material (<see cref="CompiledElement.InsideMaterial"/>).
        /// </summary>
        private static void AddFaceTerms(Ctx c, SystemElement e, CompiledElement ce, string type)
        {
            var fs = ce.FacesRead ?? ReadFaces(c, e, false);
            if (fs == null)
            {
                if (HasKey(c, e, "wedgeDeg")) throw new JsonException("element '" + e.Id + "': \"wedgeDeg\" is the angle between the element's faces and needs \"faces\" (\"faces\": \"fresnel\" for bare faces).");
                return;
            }
            var inside = ce.InsideMaterial;
            if (inside == null)
                throw new JsonException("element '" + e.Id + "': faces on a " + e.Type + " need its material" +
                    (type == "waveplate" ? " (a thick waveplate: give \"material\", or indexOrdinary and indexExtraordinary)" : " (give \"material\")") + ".");
            var outside = GetMaterial(c, type == "lens" ? Str(c, e, "medium", "Air") : "Air");
            fs.Inside = inside; fs.Outside = outside;
            if (fs.Curved && type == "amplifier")
                throw new JsonException("element '" + e.Id + "': a radius of curvature on the face of an amplifier crystal -- the faces of an amplifier are flat (the beam crosses them on every pass).");
            ResolveTilts(c, e, ce, fs, type, outside.IndexAt, inside.IndexAt);
            var basis = BasisTracker.FromPsi(Math.PI / 2);   // s along y, p along x: the faces tilt in the x-z plane
            // angles of incidence: the front face sees the fixed external angle; the back face theta_int(w) + wedge from inside. A crystal's waves
            // all travel along the carrier's internal direction (one internal angle for every wave and frequency).
            Func<double, double> frontAoi = _ => 0.0, backAoi = _ => 0.0, backAoiRev = _ => 0.0, frontAoiRev = _ => 0.0;
            if (fs.Tilted)
            {
                double tF = fs.FrontTiltRad, ti0 = fs.InternalAngle(c.Omega0), wedge = fs.WedgeRad, tOut0 = fs.ExitAngle(c.Omega0);
                frontAoi = _ => tF;
                backAoi = type == "crystal" ? (Func<double, double>)(_ => ti0 + wedge) : fs.BackIncidence;
                backAoiRev = _ => tOut0;                // an amplifier's reverse pass (parallel faces: tOut0 = tF) enters through the back face
                frontAoiRev = fs.InternalAngle;
            }
            InterfaceTerm Term(string side, Material a, Material b, ICoating coat, Func<double, double> aoi) => new InterfaceTerm(ce.Label + " " + side + " face", a, b, coat, "refract", aoi, basis) { AngleResolved = c.Run.Physics.AngleResolvedCoatings };
            if (ce.Active is Gain.AmplifierElement amp)
            {
                var fp = new FacePasses(
                    fs.Front.Acts ? Term("front", outside, inside, fs.Front.FromOutside, frontAoi) : null,
                    fs.Back.Acts ? Term("back", inside, outside, fs.Back.FromInside, backAoi) : null,
                    fs.Back.Acts ? Term("back", outside, inside, fs.Back.FromOutside, backAoiRev) : null,
                    fs.Front.Acts ? Term("front", inside, outside, fs.Front.FromInside, frontAoiRev) : null);
                amp.Faces = fp;
                ce.Notes.Add("faces: crossed on every pass (" + fs.Describe() + ")");
                // the grid planner: the faces' group delay over every pass (an amplifier's linear terms do not show it)
                int passes = amp.Geometry == "regenerative" ? (amp.RoundTrips > 0 ? amp.RoundTrips * amp.PassesPerRoundTrip : 0) : amp.Passes;
                if (passes > 0)
                {
                    int fwd = (passes + 1) / 2, rev = passes / 2;
                    ce.ActiveGroupDelay = w => fwd * fp.GroupDelayAt(w, false) + rev * fp.GroupDelayAt(w, true);
                }
                else ce.Notes.Add("faces: the time window does not include the faces' group delay (the number of round trips is found at run time; give roundTrips or grid.windowS if the faces are dispersive)");
                // nonlinear face coatings: one segment per crossing, a reverse pass meeting each face from the other side
                if (fs.Front.Nonlinear || fs.Back.Nonlinear)
                {
                    int fwdN = passes > 0 ? (passes + 1) / 2 : 0, revN = passes > 0 ? passes / 2 : 0;
                    if (fs.Front.Nonlinear)
                    {
                        fp.FrontInSegment = FaceNonlinear(c, e, ce, fs.Front, false, false, outside, inside, frontAoi(c.Omega0), basis, null, false);
                        fp.FrontOutSegment = FaceNonlinear(c, e, ce, fs.Front, false, true, inside, outside, frontAoiRev(c.Omega0), basis, null, false);
                        if (fp.FrontInSegment != null) ce.PassSegments.Add((fp.FrontInSegment, fwdN));
                        if (fp.FrontOutSegment != null && revN > 0) ce.PassSegments.Add((fp.FrontOutSegment, revN));
                    }
                    if (fs.Back.Nonlinear)
                    {
                        fp.BackOutSegment = FaceNonlinear(c, e, ce, fs.Back, true, true, inside, outside, backAoi(c.Omega0), basis, null, false);
                        fp.BackInSegment = FaceNonlinear(c, e, ce, fs.Back, true, false, outside, inside, backAoiRev(c.Omega0), basis, null, false);
                        if (fp.BackOutSegment != null) ce.PassSegments.Add((fp.BackOutSegment, fwdN));
                        if (fp.BackInSegment != null && revN > 0) ce.PassSegments.Add((fp.BackInSegment, revN));
                    }
                    if (fp.HasSegments) ce.Notes.Add("faces: the nonlinear coatings act on every crossing (forward passes enter through the front face, reverse passes through the back face, each seen from its own side); the energy model of a pulse train uses their linear transmission only");
                }
            }
            else
            {
                InterfaceTerm front = null, back = null;
                if (fs.Front.Acts) ce.Pre.Insert(0, front = Term("front", outside, inside, fs.Front.FromOutside, frontAoi));
                if (fs.Back.Acts) ce.Post.Add(back = Term("back", inside, outside, fs.Back.FromInside, backAoi));
                if (fs.Front.Nonlinear) FaceNonlinear(c, e, ce, fs.Front, false, false, outside, inside, frontAoi(c.Omega0), basis, front, false);
                if (fs.Back.Nonlinear) FaceNonlinear(c, e, ce, fs.Back, true, true, inside, outside, backAoi(c.Omega0), basis, back, true);
                // the colours refracted at a tilted front face cross the element at their own angles (as in a tilted plate)
                if (fs.Tilted && fs.WedgeRad == 0 && type != "crystal")
                {
                    double L = ce.LengthM > 0 ? ce.LengthM : Num(c, e, "thicknessM", 0);
                    AddTiltedPath(c, ce, outside, inside, L * Math.Cos(fs.InternalAngle(c.Omega0)), fs.FrontTiltRad);
                }
            }
            ce.Faces = fs;
            AttachCurvedFaces(c, e, ce, fs);
            if (!fs.Tilted) ce.Notes.Add("faces at normal incidence, " + outside.Name + " | " + inside.Name + ": " + fs.Describe());
            else
            {
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                    "faces tilted, {0} | {1}: {2}; external angle {3:F4} deg, internal {4:F4} deg, back-face incidence {5:F4} deg, the beam leaves {6:F4} deg from the back normal{7}",
                    outside.Name, inside.Name, fs.Describe(), fs.FrontTiltRad * 180 / Math.PI, fs.InternalAngle(c.Omega0) * 180 / Math.PI, fs.BackIncidence(c.Omega0) * 180 / Math.PI,
                    fs.ExitAngle(c.Omega0) * 180 / Math.PI, fs.WedgeRad != 0 ? string.Format(CultureInfo.InvariantCulture, ", deviated by {0:G6} deg", fs.DeviationRad * 180 / Math.PI) : ""));
                ce.Notes.Add("faces: lengthM is the carrier's path inside; the element's own model (dispersion, gain, nonlinearity) runs along it");
                if (type == "crystal") ce.Notes.Add("faces: the phase matching uses the crystal's own cut and angles, not the direction refracted at the tilted front face");
                if (type == "amplifier") ce.Notes.Add("faces: the colour-dependent internal angle of the tilted faces is applied at the faces only (no tilted-path phase per pass)");
            }
            if (type == "crystal")
                ce.Notes.Add("faces: one isotropic index for every wave (the crystal's x / ordinary index); generated waves leave through the back face at their own frequency");
            if (type == "waveplate")
                ce.Notes.Add("faces: one isotropic index (the ordinary index) for both axes");
        }

        /// <summary>
        /// The nonlinear coating of a face in transmission (its coating's "nonlinear"): the core segment on the stack as the light meets it, from outside
        /// (<paramref name="fromInside"/> false: the layers as listed) or from inside (reversed), between <paramref name="incident"/> and
        /// <paramref name="substrate"/>, at the carrier's angle of incidence <paramref name="aoiRad"/> on the face; run before <paramref name="anchor"/>
        /// (in Post when <paramref name="inPost"/>), or by the element itself when the anchor is null (an amplifier's passes). Returns the segment, null
        /// when it is linear (n2 0 everywhere and no carriers).
        /// </summary>
        private static CoatingFaceSegment FaceNonlinear(Ctx c, SystemElement e, CompiledElement ce, FaceSpec face, bool backFace, bool fromInside, Material incident, Material substrate,
            double aoiRad, double[] basis, LinearTerm anchor, bool inPost)
        {
            // the key path in messages: faces.front / faces.back (also for the short form "faces": {"coating": ...}, which sets both faces)
            string key = (face.Origin == null || face.Origin == "faces" ? "faces." + (backFace ? "back" : "front") : face.Origin) + ".coating";
            var stack = (fromInside ? face.FromInside : face.FromOutside) as StackCoating;
            if (double.IsNaN(aoiRad)) throw new JsonException("element '" + e.Id + "' " + key + ".nonlinear: the light does not reach this face at the carrier (total internal reflection)");
            var seg = AddCoatingNonlinear(c, e, ce, face.CoatingJson, stack, incident, substrate, aoiRad, basis, anchor, key, true, fromInside && face.LayersFromOutside, inPost,
                atBackVertex: backFace && anchor != null);
            if (seg != null && fromInside && aoiRad != 0)
                ce.Notes.Add(key + ".nonlinear: from inside, the weights use the carrier's angle of incidence on the face for every frequency");
            return seg;
        }

        /// <summary>
        /// The faces of a prism: "faces" (coatings, layers from the outside inward) or the old key "fresnel" (false: ideal faces); bare
        /// Fresnel faces by default. Their tilts are set by aoiDeg and apexDeg, so tiltDeg is an error, and so is "fresnel" with "faces".
        /// </summary>
        private static FaceSet ReadPrismFaces(Ctx c, SystemElement e)
        {
            string where = "element '" + e.Id + "'";
            var fs = ReadFaces(c, e, false);
            if (fs == null)
            {
                bool fresnel = Bool(c, e, "fresnel", true);
                return new FaceSet { Front = new FaceSpec { Fresnel = fresnel, Origin = "fresnel" }, Back = new FaceSpec { Fresnel = fresnel, Origin = "fresnel" }, Legacy = true };
            }
            if (fs.Curved) throw new JsonException(where + ": a radius of curvature on a prism's face -- a prism's faces are flat.");
            if (HasKey(c, e, "fresnel"))
                throw new JsonException(where + ": \"fresnel\" and \"faces\" both describe the prism's faces -- give one (\"faces\": {\"fresnel\": false} for ideal faces).");
            if (fs.Front.TiltGiven || fs.Back.TiltGiven)
                throw new JsonException(where + ": \"tiltDeg\" on a prism's faces -- the prism's faces are tilted by \"aoiDeg\" and \"apexDeg\".");
            return fs;
        }

        /// <summary>
        /// The tracked beam crosses one tilted face (<see cref="Optics.BeamState.TiltedInterface"/>): the front face from outside at the
        /// external angle, or the back face from inside at theta_int + wedge. The tangential axis (x) is magnified by cos(theta_2) /
        /// cos(theta_1) and the face disperses the beam in the x-z plane (Snell's law per frequency).
        /// </summary>
        private static void TrackFace(Ctx c, CompiledElement ce, bool front)
        {
            var fs = ce.Faces; var t = c.Track;
            double no = fs.OutsideIndex(c.Omega0), ni = fs.InsideIndex(c.Omega0);
            Func<double, double> nOut = fs.Outside.IndexAt, nIn = fs.Inside.IndexAt;
            double th1 = front ? fs.FrontTiltRad : fs.BackIncidence(c.Omega0);
            double n1 = front ? no : ni, n2 = front ? ni : no;
            if (front) t.TiltedInterface(no, ni, th1, true, nOut, nIn);
            else t.TiltedInterface(ni, no, th1, true, nIn, nOut);
            var face = front ? fs.Front : fs.Back;
            if (face.Curved && !(Math.Abs(n1 * Math.Sin(th1) / n2) < 1))
            {
                // total internal reflection at the carrier: the beam does not refract through this face, so it has no refracting power to give
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "faces: the carrier meets the curved {0} face beyond the critical angle ({1:G5} deg, total internal reflection): the tracked beam gets neither its refraction nor its power", front ? "front" : "back", th1 * 180 / Math.PI));
                string msg = "Element '" + ce.Id + "': the carrier is totally internally reflected at the curved " + (front ? "front" : "back") + " face, so the tracked beam beyond it is not meaningful -- reduce the tilt or the wedge (faces.tiltDeg, wedgeDeg).";
                if (!c.Out.Warnings.Contains(msg)) c.Out.Warnings.Add(msg);
            }
            else if (face.Curved)
            {
                // Coddington: Delta = n2 cos th2 - n1 cos th1; sagittal power Delta / Ry, tangential Delta / (Rx cos th2^2) after the magnification
                // diag(cos th2 / cos th1, cos th1 / cos th2) that TiltedInterface applied (Optics/FaceCurvature.cs)
                var (px, py) = Optics.FaceCurvature.SurfacePowers(n1, n2, th1, face.RadiusXM, face.RadiusYM);
                t.LensInMedium(px == 0 ? double.PositiveInfinity : n2 / px, py == 0 ? double.PositiveInfinity : n2 / py, n2);
            }
            if (front && c.StcProfile) ce.Notes.Add("physics.spatioTemporal = profile: the angular dispersion of tilted faces is tracked only, not put on the carried profile");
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
