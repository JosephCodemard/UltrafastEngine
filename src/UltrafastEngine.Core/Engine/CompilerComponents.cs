using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Optics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    /// <summary>
    /// Compilation of the optical components of Stage 1.2 (docs/reference/components.md): plates and windows with ghost
    /// replicas, neutral-density filters, thin-film polarisers, Faraday rotators, thick waveplates, aberrated surfaces
    /// and the GDD ripple of chirped mirrors. Each is built from the same parts as the rest of the engine (interface
    /// terms, a bulk element that can be nonlinear and spatial, Jones terms), so overrides, provenance, the loss
    /// budget and the transverse models all apply.
    /// </summary>
    public static partial class Compiler
    {
        private const double Cl = PhysicalConstants.SpeedOfLightMPerS;

        /// <summary>Keys a plate passes on to its internal bulk element.</summary>
        private static readonly string[] BulkPassKeys = { "beam", "transverse", "nonlinear", "n2", "timeResponse", "replaceKerr", "raman", "fR", "selfSteepening", "n4M4PerW2", "n6M6PerW3", "kerrSaturationIntensityWPerM2", "n2Spectrum",
            "indexProfile", "absorptionProfile", "n2Scale", "wavelengthsM", "dispersionSource", "kerrAnisotropy", "kerrCutAxis", "kerrAzimuthDeg",
            "ionization", "kerrLens", "kerrLensModel" };   // ionization and kerrLens were silently dropped before 2026-11-17

        /// <summary>A bulk element standing for the inside of a component (same id, so element overrides apply).</summary>
        private static SystemElement InnerBulk(SystemElement e, string material, double lengthM, JsonValue transmission = null)
        {
            var j = new JsonObject().Set("id", e.Id).Set("type", "bulk").Set("material", material).Set("lengthM", lengthM);
            foreach (var k in BulkPassKeys) if (e.Json.Has(k)) j.Set(k, e.Json[k]);
            if (transmission != null) j.Set("transmission", transmission);
            // plates are linear unless they have a beam (or a tracked one) -- the bulk compiler decides
            return new SystemElement { Id = e.Id, Type = "bulk", Label = e.Label, Json = j, Surfaces = e.Surfaces };
        }

        /// <summary>The inside of a component is nonlinear only when the user asks or when a beam is available
        /// (its own, the tracked beam or a transverse model); otherwise it is linear without a warning.</summary>
        private static SystemElement Inner(Ctx c, SystemElement e, string material, double lengthM, JsonValue transmission = null)
        {
            var se = InnerBulk(e, material, lengthM, transmission);
            bool beam = e.Json.Has("beam") || c.Track != null || e.Json.Has("transverse") || (c.Run.Physics.Transverse != null && !c.Run.Physics.Transverse.IsNull);
            if (!e.Json.Has("nonlinear") && !beam) se.Json.Set("nonlinear", false);
            return se;
        }

        /// <summary>A coating from a key (name defined in the file's coatings, or an inline object), or null.</summary>
        private static ICoating CoatingFrom(Ctx c, SystemElement e, string key)
        {
            var cr = Find(c, e, key);
            JsonValue cv = cr != null ? cr.RawValue : e.Json[key];
            return CoatingFromValue(c, e, cv, key, cr);
        }

        /// <summary>A coating from a value (a name in the file's coatings, "none" / "bare", or an inline object), or null; <paramref name="key"/>
        /// names it in messages and provenance, <paramref name="cr"/> is the override that supplied it (or null).</summary>
        private static ICoating CoatingFromValue(Ctx c, SystemElement e, JsonValue cv, string key, OverrideRule cr) => CoatingFromValue(c, e, cv, key, cr, false, out _);

        /// <summary>As above; <paramref name="face"/>: the coating of a face ("nonlinear" allowed), <paramref name="json"/> its JSON object.</summary>
        private static ICoating CoatingFromValue(Ctx c, SystemElement e, JsonValue cv, string key, OverrideRule cr, bool face, out JsonObject json)
        {
            json = null;
            if (cv == null || cv.IsNull) return null;
            JsonObject co;
            if (cv.Kind == JsonKind.String)
            {
                string name = cv.AsString();
                co = null;
                foreach (var kv in c.Sys.Coatings) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) co = kv.Value.AsObject();
                if (co == null && (name.Equals("none", StringComparison.OrdinalIgnoreCase) || name.Equals("bare", StringComparison.OrdinalIgnoreCase) || name.Length == 0)) co = new JsonObject().Set("kind", "none");
                if (co == null) throw new JsonException("coating \"" + name + "\" is not defined in the system's \"coatings\" section.");
                if (!co.Has("name")) { var named = new JsonObject(); foreach (var kn in co) named.Set(kn.Key, kn.Value); co = named.Set("name", name); }   // a copy: the system's "coatings" stay as written
            }
            else co = cv.AsObject();
            if (!face && co.Has("nonlinear") && (key == "coating" || key == "coatingFront" || key == "coatingBack"))
                throw new JsonException("element '" + e.Id + "'." + key + ": a coating with \"nonlinear\" on the old plate key \"" + key + "\" -- give it as a face instead, \"faces\": {\"" + (key == "coatingBack" ? "back" : "front")
                    + "\": {\"coating\": ...}} (faces list the layers from the outside medium inward; the old keys stay linear).");
            json = co;
            var coating = CoatingFactory.Create(co, n => GetMaterial(c, n), c.Omega0, "element " + e.Id + "." + key, allowNonlinear: face, perturb: LayerRules(c, e, co, key));
            c.Out.Provenance.Record("element:" + e.Id, key, coating.Description, cr?.Source ?? ModelSource.SystemData, cr?.Origin ?? "system file");
            return coating;
        }

        /// <summary>The layer rules (overrides with "layer") for the coating <paramref name="co"/> at <paramref name="key"/> of element <paramref name="e"/>:
        /// rules on the element, its type or the coating's name; a rule with "face" only on that face (a key with "front" / "back"). Null when none.
        /// Each rule that changes a layer is marked used, warns once ("User override active") and records provenance under the element.</summary>
        /// <paramref name="allowTime"/>: the coating's reflection runs a time-varying part (a mirror or an interface in reflection); elsewhere a
        /// rule that depends on time is an error.
        private static LayerPerturbation LayerRules(Ctx c, SystemElement e, JsonObject co, string key, bool allowTime = false)
        {
            string k = (key ?? "").ToLowerInvariant();
            string face = k.Contains("front") ? "front" : k.Contains("back") ? "back" : null;
            var rules = c.Ov.FindLayerRules("element", e.Id, e.Type, face);
            string name = co?.GetString("name", null);
            if (name != null) rules.AddRange(c.Ov.FindLayerRules("coating", name, null, face).Where(r => !rules.Contains(r)));
            if (rules.Count == 0) return null;
            var p = new LayerPerturbation(rules, c.Reg, c.Omega0, e.Id, allowTime);
            p.Applied += (r, layer, desc) =>
            {
                c.Used.Add(r);
                c.Out.Provenance.Record("element:" + e.Id, key + ".layers[" + layer + "]." + r.Property, desc, r.Source, r.Origin);
                if (c.ModifierWarned.Add(r))
                    c.Out.Warnings.Add("User override active: " + r.Target + " / " + r.Property + " (" + OverrideRule.ModeName(r.Mode) + ", " + r.Origin + ") on element " + e.Id + " " + key + " " + desc + ".");
            };
            return p;
        }

        private static double AoiOf(Ctx c, SystemElement e, double fallbackRad = 0)
        {
            if (Find(c, e, "aoiDeg") != null || e.Json.Has("aoiDeg")) return Num(c, e, "aoiDeg", 0) * Math.PI / 180;
            return Num(c, e, "aoiRad", fallbackRad);
        }

        /// <summary>Internal angle in a plate of material m entered from medium m0 at angle theta (per omega).</summary>
        private static Func<double, double> InternalAngle(Material m0, Material m, double theta)
            => w => { double s = m0.IndexAt(w) * Math.Sin(theta) / m.IndexAt(w); return Math.Abs(s) < 1 ? Math.Asin(s) : double.NaN; };

        /// <summary>Without a tracked beam, replaces the carrier-path bulk phase of a tilted plate by the plane-wave phase of the refracted colours
        /// (each at its own internal angle). With a tracked beam the ray bundle adds this phase itself.</summary>
        private static void AddTiltedPath(Ctx c, CompiledElement ce, Material medium, Material mat, double d, double aoi)
        {
            if (Math.Abs(aoi) < 1e-9 || d <= 0 || c.StcPhase) return;
            ce.Pre.Add(new TiltedPathTerm(mat.IndexAt, medium.IndexAt, d, aoi, c.Omega0));
        }

        // ================================================================================== plate / window / ND filter

        /// <summary>
        /// A plane-parallel plate (window, substrate, ND filter): front surface, bulk (dispersion, absorption, optional
        /// nonlinearity and spatial model over the internal path d / cos θ_t), back surface, optional ghost replicas.
        /// </summary>
        private static void CompilePlate(Ctx c, SystemElement e, CompiledElement ce, string type)
        {
            bool nd = type == "ndfilter";
            string ndKind = nd ? Str(c, e, "kind", "absorptive").ToLowerInvariant() : null;
            if (nd && ndKind != "absorptive" && ndKind != "reflective") throw new JsonException("ndFilter kind must be \"absorptive\" or \"reflective\".");
            string matName = Find(c, e, "material")?.RawValue?.AsString() ?? e.Json.GetString("material", nd ? (ndKind == "reflective" ? "FusedSilica" : "N-BK7") : null);
            if (string.IsNullOrEmpty(matName)) throw new JsonException(type + " needs a \"material\".");
            var mat = GetMaterial(c, matName);
            var medium = GetMaterial(c, Str(c, e, "medium", "Air"));
            double d = Num(c, e, "thicknessM", nd ? (ndKind == "reflective" ? 1e-3 : 2e-3) : double.NaN);
            if (double.IsNaN(d) || d < 0) throw new JsonException(type + " needs a non-negative \"thicknessM\".");
            if (nd && !e.Json.Has("material")) ce.Notes.Add("ndFilter substrate: " + matName + " (default" + (ndKind == "absorptive" ? "; a stand-in for the dispersion of absorbing ND glass -- give \"material\" for yours" : "") + ")");
            double aoi = AoiOf(c, e);
            var thetaT = InternalAngle(medium, mat, aoi);
            double tt0 = thetaT(c.Omega0);
            double L = d / Math.Cos(tt0);
            var basis = BasisTracker.FromPsi(Angle(c, e, "planeOfIncidence", Math.PI / 2));
            // the two faces: "faces" (layers from the outside inward) or the old keys coating / coatingFront / coatingBack
            var faces = ReadFaces(c, e, true);
            if (faces.Curved) throw new JsonException("element '" + e.Id + "': a radius of curvature on the face of a plate -- curved faces are on bulk, crystal, gain, waveplate, Faraday and polariser elements and (with a thickness) on a lens; a plate's faces are flat.");
            faces.Inside = mat; faces.Outside = medium;
            ce.Faces = faces;
            ce.InsideMaterial = mat;
            ce.Surface = new SurfaceInfo { AoiRad = aoi, Coating = faces.Front.Coating?.Description ?? "bare" };
            AddClip(c, e, ce);
            InterfaceTerm frontTerm = null;
            if (faces.Front.Acts) ce.Pre.Add(frontTerm = new InterfaceTerm(ce.Label + " front", medium, mat, faces.Front.FromOutside, "refract", _ => aoi, basis) { AngleResolved = c.Run.Physics.AngleResolvedCoatings });
            if (faces.Front.Nonlinear) FaceNonlinear(c, e, ce, faces.Front, false, false, medium, mat, aoi, basis, frontTerm, false);

            // OD: absorptive = distributed in the bulk; reflective = at the front coating (reflected light leaves the beam)
            JsonValue bulkT = null; double odAt0 = 0; double[] denseWl = null;
            Func<double, double> odFn = null;
            if (nd)
            {
                var od = c.Sys.PerWavelength(e, "od");
                var ovr = Find(c, e, "od");
                if (ovr != null) od = (new[] { 1.0 }, new[] { ovr.RawValue.AsDouble() });
                if (od == null) throw new JsonException("ndFilter needs \"od\" (optical density: a number, or one value per wavelength with \"wavelengthsM\").");
                var (ow, ov) = od.Value;
                if (ow.Length == 1) { double v = ov[0]; odFn = _ => v; }
                else
                {
                    var o = Enumerable.Range(0, ow.Length).OrderBy(i => ow[i]).ToArray();
                    var wsrt = o.Select(i => ow[i]).ToArray(); var vsrt = o.Select(i => ov[i]).ToArray();
                    var li = new LinearInterpolator(wsrt, vsrt);
                    odFn = w => w <= wsrt[0] ? vsrt[0] : w >= wsrt[wsrt.Length - 1] ? vsrt[vsrt.Length - 1] : li.Evaluate(w);
                }
                odAt0 = odFn(c.Omega0);
                if (ndKind == "absorptive")
                {
                    if (ow.Length == 1) bulkT = Math.Pow(10, -ov[0]);
                    else
                    {
                        // dense sampling so the OD (absorbance), not the transmission, is interpolated
                        var dense = Enumerable.Range(0, 256).Select(k => c.Omega0 * (0.5 + k / 255.0)).ToArray();
                        bulkT = JsonValue.FromArray(dense.Select(w => Math.Pow(10, -odFn(w))).ToArray());
                        denseWl = dense.Select(w => 2 * Math.PI * Cl / w).ToArray();
                    }
                }
                else
                {
                    var wsamp = Enumerable.Range(0, 64).Select(k => c.Omega0 * (0.6 + 0.8 * k / 63.0)).ToArray();
                    var odf = odFn;
                    ce.Pre.Add(ow.Length == 1 ? (LinearTerm)new FlatLossTerm(Math.Pow(10, -ov[0]), "ndFilter (reflected)", "reflective ND coating OD " + ov[0].ToString("G4", CultureInfo.InvariantCulture))
                                              : new SampledLossTerm(wsamp, wsamp.Select(w => Math.Pow(10, -odf(w))).ToArray(), "ndFilter (reflected)", "reflective ND coating (OD per wavelength)"));
                }
                c.Out.Provenance.Record("element:" + e.Id, "od", odAt0.ToString("G4", CultureInfo.InvariantCulture) + " at the carrier (" + ndKind + ")", ovr?.Source ?? ModelSource.SystemData, ovr?.Origin ?? "system file");
            }

            // the inside: a bulk element over the internal path (nonlinear / spatial when it has a beam)
            int preCount = ce.Pre.Count;
            var inner = Inner(c, e, matName, L, bulkT);
            if (denseWl != null) inner.Json.Set("wavelengthsM", JsonValue.FromArray(denseWl));
            CompileBulk(c, inner, ce, false);
            AddTiltedPath(c, ce, medium, mat, d, aoi);
            ce.LengthM = L;
            if (nd && ndKind == "absorptive" && ce.Nonlinear == null && ce.Active == null)
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "absorptive ND: OD {0:G4} distributed over the {1:G4} mm path", odAt0, L * 1e3));
            if (faces.Back.Acts)
            {
                var backTerm = new InterfaceTerm(ce.Label + " back", mat, medium, faces.Back.FromInside, "refract", thetaT, basis) { AngleResolved = c.Run.Physics.AngleResolvedCoatings };
                ce.Post.Add(backTerm);
                if (faces.Back.Nonlinear) FaceNonlinear(c, e, ce, faces.Back, true, true, mat, medium, tt0, basis, backTerm, true);
            }
            ce.TrackingIndex = mat.IndexAt(c.Omega0);

            AddDelayedScatter(c, e, ce, 2 * mat.GroupIndexAt(c.Omega0) * d * Math.Cos(tt0) / Cl, ce.Post,
                new SurfaceGeometry { Before = medium, After = mat, Aoi = _ => aoi, Mode = "refract", Surfaces = 2 });

            // ghosts
            var gj = e.Json["ghosts"];
            bool ghosts = gj != null && (gj.Kind == JsonKind.Object || (gj.Kind == JsonKind.Bool && gj.AsBool()));
            var gr = Find(c, e, "ghosts"); if (gr != null) ghosts = gr.RawValue.Kind == JsonKind.Object || gr.RawValue.AsBool();
            if (ghosts)
            {
                var go = gj?.Kind == JsonKind.Object ? gj.AsObject() : new JsonObject();
                int orders = Math.Max(1, go.GetInt("orders", 1));
                double rFrontOverride = nd && ndKind == "reflective" ? go.GetDouble("frontReflectance", 0.5) : go.GetDouble("frontReflectance", double.NaN);
                double rBackOverride = go.GetDouble("backReflectance", double.NaN);
                if (!faces.Front.Acts) rFrontOverride = 0;   // an ideal face ("fresnel": false) does not reflect
                if (!faces.Back.Acts) rBackOverride = 0;
                // extra absorption of each round trip (material attenuation and the absorptive OD): GhostRoundTrip
                var rt = GhostRoundTrip(mat, medium, faces.Front.FromInside, faces.Back.FromInside, thetaT, d, rFrontOverride, rBackOverride,
                    nd && ndKind == "absorptive" ? odFn : null);
                // delay and overlap
                double ngd = mat.GroupIndexAt(c.Omega0);
                double delay = 2 * ngd * d * Math.Cos(tt0) / Cl;
                double lam0 = 2 * Math.PI * Cl / c.Omega0;
                double wedge = Num(c, e, "wedgeDeg", 0) * Math.PI / 180;
                double wBeam = go.GetDouble("beamRadiusM", Num(c, e, "beamRadiusM", double.NaN));
                bool tx = BeamState.TangentialIsX(Angle(c, e, "planeOfIncidence", Math.PI / 2), out _);
                if (double.IsNaN(wBeam) && c.Track != null) wBeam = tx ? c.Track.RadiusX : c.Track.RadiusY;
                var ov = new double[orders];
                for (int k = 1; k <= orders; k++)
                {
                    double shift = 2 * k * d * Math.Tan(tt0) * Math.Cos(aoi);
                    double tilt = 2 * k * mat.IndexAt(c.Omega0) * wedge;
                    ov[k - 1] = go.Has("overlap") ? go.GetDouble("overlap", 1.0) : GhostTerm.Overlap(shift, tilt, wBeam, lam0);
                    if (!go.Has("overlap") && double.IsNaN(wBeam) && (shift > 0 || tilt > 0) && k == 1)
                        ce.Notes.Add("ghosts: the replicas are displaced/tilted but no beam radius is known -- full overlap assumed (give ghosts.beamRadiusM, beamRadiusM or an inputBeam)");
                }
                var g = new GhostTerm(rt, ov, basis, delay);
                ce.Post.Add(g);
                ce.SatelliteDelayS = Math.Max(ce.SatelliteDelayS, orders * delay);
                var (g0s, g0p) = rt(c.Omega0);
                void Finish()
                {
                    double lv = Math.Max(g0s.Magnitude * g0s.Magnitude, g0p.Magnitude * g0p.Magnitude);
                    for (int k = 1; k <= orders; k++) ce.Satellites.Add((k * delay, Math.Pow(lv, k) * ov[k - 1] * ov[k - 1]));
                    ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "ghost: +{0:G4} ps per round trip, relative intensity {1:G3} (s) / {2:G3} (p) x overlap {3:G3}",
                        delay * 1e12, g0s.Magnitude * g0s.Magnitude, g0p.Magnitude * g0p.Magnitude, ov[0] * ov[0]));
                    c.Out.Provenance.Record("element:" + e.Id, "ghosts", g.Description, gr?.Source ?? ModelSource.SystemData, gr?.Origin ?? "system file");
                }
                // flat faces reflect without power: the ghost is the beam after an extra path inside, so its overlap also has the defocus
                if (!FlatGhostDefocusApplies(c, ce, go, Math.Abs(aoi) >= 1e-12 && wedge != 0)) Finish();
                else
                {
                    double nIn = mat.IndexAt(c.Omega0);
                    double wUser = go.GetDouble("beamRadiusM", Num(c, e, "beamRadiusM", double.NaN));
                    // the shift is part of the flat-ghost overlap (with the defocus); the wedge tilt stays a separate factor
                    var tiltOnly = new Func<int, double, double>((k, w) => GhostTerm.Overlap(0, 2 * k * nIn * wedge, w, lam0));
                    Func<BeamState, int, double> flat = (at, k) => FlatGhostOverlap(at, nIn, d, aoi, tt0, k, tx, 2 * k * d * Math.Tan(tt0) * Math.Cos(aoi), wUser, lam0);
                    ce.AfterTracking.Add(() =>
                    {
                        // the defocus formula is that of the exit space (BeamOut)
                        for (int k = 1; k <= orders; k++) ov[k - 1] = tiltOnly(k, wBeam) * flat(ce.BeamOut, k);
                        g.OverlapFor = carried =>
                        {
                            var at = CarriedBeam.To(ce, carried, ce.BeamOut);
                            if (at == null) return null;
                            var front = CarriedBeam.Inside(ce, carried);
                            double w = double.IsNaN(wUser) ? (tx ? front.RadiusX : front.RadiusY) : wUser;
                            return Enumerable.Range(1, orders).Select(k => tiltOnly(k, w) * flat(at, k)).ToArray();
                        };
                        Finish();
                    });
                }
            }
        }

        /// <summary>Whether a flat-face ghost's overlap takes the defocus of its extra path: beam tracking on, no user "overlap", not a wedge at
        /// oblique incidence (the parallel-face formula does not cover it: shift and tilt only) and M^2 = 1 (the overlap of embedded Gaussians
        /// with M^2 > 1 is not this formula). Notes why when it does not.</summary>
        private static bool FlatGhostDefocusApplies(Ctx c, CompiledElement ce, JsonObject go, bool obliqueWedge)
        {
            if (c.Track == null || go.Has("overlap")) return false;
            if (obliqueWedge) { ce.Notes.Add("ghosts: wedged faces at oblique incidence have the ghost's shift and tilt only, not its defocus; give ghosts.overlap if it matters"); return false; }
            if (c.Track.M2x > 1 || c.Track.M2y > 1) { ce.Notes.Add("ghosts: the beam has M^2 > 1, so the overlap of the flat faces' ghost leaves out its defocus (shift and tilt only); give ghosts.overlap if it matters"); return false; }
            return true;
        }

        /// <summary>Field overlap of the order-k ghost of two parallel flat faces with the main beam, evaluated on the exit beam
        /// <paramref name="exit"/>: the exact overlap of the main Gaussian beam (q^) with the ghost (q^ + B per axis, displaced by
        /// <paramref name="shiftM"/> in the plane of incidence): (eta_x eta_y)^(1/4), eta the Gaussian coupling of q^ and q^ + B, times
        /// <see cref="Optics.FaceCurvature.ShiftFactor"/>. The ghost is the main
        /// beam times exp(2 i k d kz), kz = sqrt(n^2 k0^2 - kx^2 - ky^2) in the plate's frame; its second derivative in the beam's own transverse
        /// wavenumbers gives, for a plate of thickness d, incidence theta and refraction angle theta_t, the extra reduced lengths
        /// B_sagittal = 2 k d cos^2 theta / (n cos theta_t) and
        /// B_tangential = 2 k d cos^2 theta / (n cos^3 theta_t) - 2 k d sin^2 theta / (n cos theta_t) (both 2 k d / n at normal incidence).
        /// <paramref name="tangentialIsX"/> says which axis lies in the plane of incidence; <paramref name="userRadiusM"/> (NaN: the beam's own
        /// waist) replaces the waist radius that the shift is compared with.</summary>
        private static double FlatGhostOverlap(BeamState exit, double n, double d, double theta, double thetaT, int k, bool tangentialIsX,
            double shiftM, double userRadiusM, double lambdaM)
        {
            double c1 = Math.Cos(theta), c2 = Math.Cos(thetaT), s1 = Math.Sin(theta), b = 2 * k * d / (n * c2);
            double tangential = b * (c1 * c1 / (c2 * c2) - s1 * s1), sagittal = b * c1 * c1;
            double bx = tangentialIsX ? tangential : sagittal, by = tangentialIsX ? sagittal : tangential;
            double defocus = Math.Pow(Optics.FaceCurvature.GaussianOverlap(exit.Qx, exit.Qx + bx) * Optics.FaceCurvature.GaussianOverlap(exit.Qy, exit.Qy + by), 0.25);
            Complex q = tangentialIsX ? exit.Qx : exit.Qy;
            return defocus * Optics.FaceCurvature.ShiftFactor(q, q + tangential, shiftM, userRadiusM, lambdaM);
        }

        /// <summary>
        /// Ghost replicas of the two end faces of a bulk element, crystal, gain medium or thick lens (normal incidence):
        /// the double reflection (back face, then front face) follows the main pulse by 2 n_g L / c with relative field
        /// r_back r_front exp(i 2 n(w) w L / c). Reflectances default to Fresnel against air; give the coatings' values
        /// as ghosts.frontReflectance / backReflectance (an AR coating of 0.2 % gives 4e-6 = -54 dB per round trip). With "faces"
        /// the ghost takes the faces' reflection coefficients seen from inside and the material's attenuation (GhostRoundTrip).
        /// </summary>
        private static void AddElementGhosts(Ctx c, SystemElement e, CompiledElement ce, string type)
        {
            var gj = e.Json["ghosts"];
            bool on = gj.Kind == JsonKind.Object || (gj.Kind == JsonKind.Bool && gj.AsBool());
            var gr = Find(c, e, "ghosts"); if (gr != null) on = gr.RawValue.Kind == JsonKind.Object || gr.RawValue.AsBool();
            if (!on) return;
            var go = gj.Kind == JsonKind.Object ? gj.AsObject() : new JsonObject();
            int orders = Math.Max(1, go.GetInt("orders", 1));
            // the index of the inside
            Func<double, double> n;
            string what;
            Func<double, (Complex, Complex)> rt;
            double L;
            double cos2 = 1, shift = 0, faceWedge = 0;   // tilted faces: the ghost runs at the internal angle (delay x cos^2) and is displaced sideways
            double[] ghostBasis = null;
            if (ce.Faces != null && ce.Faces.Inside != null)
            {
                // the element has faces: the ghost reflects from them (seen from inside), with the material's attenuation
                var fs = ce.Faces;
                var m = go.Has("material") ? GetMaterial(c, go.GetString("material")) : fs.Inside;
                n = m.IndexAt; what = m.Name + ", faces";
                L = type == "lens" ? Num(c, e, "thicknessM", 0) : ce.LengthM > 0 ? ce.LengthM : Num(c, e, "lengthM", 0);
                if (!(L > 0)) throw new JsonException("ghosts on a " + type + " need its length (thicknessM for a lens)");
                double rfo = fs.Front.Acts ? go.GetDouble("frontReflectance", double.NaN) : 0, rbo = fs.Back.Acts ? go.GetDouble("backReflectance", double.NaN) : 0;
                if (fs.Tilted)
                {
                    // as a tilted plate of thickness d = L cos(theta_int): both reflections at the internal angle (a wedge is taken as small here)
                    double ti0 = fs.InternalAngle(c.Omega0), d = L * Math.Cos(ti0);
                    cos2 = Math.Cos(ti0) * Math.Cos(ti0);
                    shift = 2 * d * Math.Tan(Math.Abs(ti0)) * Math.Cos(fs.FrontTiltRad);
                    faceWedge = Math.Abs(fs.WedgeRad);
                    rt = GhostRoundTrip(m, fs.Outside, fs.Front.FromInside, fs.Back.FromInside, fs.InternalAngle, d, rfo, rbo, null);
                    if (fs.WedgeRad != 0) ce.Notes.Add("ghosts: the wedged faces' ghost is evaluated at the internal angle of the front face (small-wedge approximation); its tilt sets the overlap");
                }
                else rt = GhostRoundTrip(m, fs.Outside, fs.Front.FromInside, fs.Back.FromInside, _ => 0.0, L, rfo, rbo, null);
                ghostBasis = BasisTracker.FromPsi(Math.PI / 2);   // the basis of the faces' interface terms
            }
            else
            {
                if (go.Has("material")) { var m = GetMaterial(c, go.GetString("material")); n = m.IndexAt; what = m.Name; }
                else if (type == "bulk" || type == "lens")
                {
                    string mn = Str(c, e, "material", null) ?? throw new JsonException("ghosts on a " + type + " need its material (or ghosts.material)");
                    var m = GetMaterial(c, mn); n = m.IndexAt; what = m.Name;
                }
                else if (type == "crystal")
                {
                    var cv = e.Json["crystal"];
                    if (cv == null || cv.Kind != JsonKind.String) throw new JsonException("ghosts on a crystal defined inline need ghosts.material");
                    var cm = Crystals.CrystalLibrary.Get(cv.AsString(), e.Json.GetDouble("temperatureC", double.NaN));
                    n = w => { var o = new double[1]; cm.Nx.Evaluate(new[] { w }, o); return o[0]; }; what = cm.Name + " (x / ordinary index)";
                }
                else
                {
                    string host = e.Json.GetString("host");
                    if (host == null && e.Json.Has("medium")) { var gm = Gain.GainMedium.FromJson(e.Json["medium"], c.Reg, "element " + e.Id + ".medium"); host = gm.Host; }
                    var m = GetMaterial(c, host ?? throw new JsonException("ghosts on a gain element need its host (or ghosts.material)")); n = m.IndexAt; what = m.Name;
                }
                L = type == "lens" ? Num(c, e, "thicknessM", 0) : ce.LengthM > 0 ? ce.LengthM : Num(c, e, "lengthM", 0);
                if (!(L > 0)) throw new JsonException("ghosts on a " + type + " need its length (thicknessM for a lens)");
                double Rf(double nn) => Math.Pow((nn - 1) / (nn + 1), 2);
                double rFront = go.GetDouble("frontReflectance", double.NaN), rBack = go.GetDouble("backReflectance", double.NaN);
                var nIn = n; double LIn = L;
                rt = w =>
                {
                    double nw = nIn(w);
                    if (double.IsNaN(nw)) return (Complex.Zero, Complex.Zero);
                    double rf = Math.Sqrt(double.IsNaN(rFront) ? Rf(nw) : rFront), rb = Math.Sqrt(double.IsNaN(rBack) ? Rf(nw) : rBack);
                    var g = Complex.FromPolarCoordinates(rf * rb, 2 * nw * w * LIn / Cl);
                    return (g, g);
                };
            }
            double n0 = n(c.Omega0);
            double h = c.Omega0 * 1e-4;
            double ng = n0 + c.Omega0 * (n(c.Omega0 + h) - n(c.Omega0 - h)) / (2 * h);
            double delay = 2 * ng * L * cos2 / Cl;
            double wedge = go.Has("wedgeDeg") ? go.GetDouble("wedgeDeg", 0) * Math.PI / 180 : faceWedge, lam0 = 2 * Math.PI * Cl / c.Omega0;
            double wBeam = go.GetDouble("beamRadiusM", c.Track != null ? Math.Max(c.Track.RadiusX, c.Track.RadiusY) : double.NaN);
            var ov = new double[orders];
            for (int k = 1; k <= orders; k++) ov[k - 1] = go.Has("overlap") ? go.GetDouble("overlap", 1) : GhostTerm.Overlap(k * shift, 2 * k * n0 * wedge, wBeam, lam0);
            var gt = new GhostTerm(rt, ov, ghostBasis ?? new double[] { 1, 0, 0, 1 }, delay);
            ce.Post.Add(gt);
            ce.SatelliteDelayS = Math.Max(ce.SatelliteDelayS, orders * delay);
            var (g0, _) = rt(c.Omega0);
            void Finish()
            {
                for (int k = 1; k <= orders; k++) ce.Satellites.Add((k * delay, Math.Pow(g0.Magnitude * g0.Magnitude, k) * ov[k - 1] * ov[k - 1]));
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "ghost of the end faces ({0}): +{1:G4} ps per round trip, relative intensity {2:G3} x overlap {3:G3}",
                    what, delay * 1e12, g0.Magnitude * g0.Magnitude, ov[0] * ov[0]));
                c.Out.Provenance.Record("element:" + e.Id, "ghosts", gt.Description, gr?.Source ?? ModelSource.SystemData, gr?.Origin ?? "system file");
            }
            // curved faces: the ghost's round trip focuses or defocuses it (the faces act as mirrors from inside), so its q no longer matches
            // the main beam's; the q-mismatch overlap is found once the tracker knows the beam at the back vertex (flat faces: the formula above)
            bool curved = ce.Faces != null && ce.Faces.Inside != null && ce.Faces.Curved && !go.Has("overlap") && c.Track != null;
            if (curved && (c.Track.M2x > 1 || c.Track.M2y > 1))
            {
                ce.Notes.Add("ghosts: the beam has M^2 > 1, so the overlap of the curved faces' ghost leaves out its focusing (shift and tilt only); give ghosts.overlap if it matters");
                curved = false;
            }
            if (!curved)
            {
                // flat faces reflect without power: the overlap also has the defocus of the extra path (a lens's surfaces are curved: not this)
                bool tilted = ce.Faces?.Inside != null && ce.Faces.Tilted;
                double theta = tilted ? ce.Faces.FrontTiltRad : 0, thetaT = tilted ? ce.Faces.InternalAngle(c.Omega0) : 0;
                if (type == "lens" || ce.Faces?.Curved == true || !FlatGhostDefocusApplies(c, ce, go, tilted && (ce.Faces.WedgeRad != 0 || wedge != 0))) { Finish(); return; }
                double df = L * Math.Cos(thetaT);   // the plate thickness of an element of carrier path L
                double wUser = go.GetDouble("beamRadiusM", double.NaN);
                Func<BeamState, int, double> flat = (at, k) => FlatGhostOverlap(at, n0, df, theta, thetaT, k, true, k * shift, wUser, lam0);
                ce.AfterTracking.Add(() =>
                {
                    // the plane of incidence of an element's faces is x-z (TrackFace)
                    for (int k = 1; k <= orders; k++) ov[k - 1] = GhostTerm.Overlap(0, 2 * k * n0 * wedge, wBeam, lam0) * flat(ce.BeamOut, k);
                    gt.OverlapFor = carried =>
                    {
                        var at = CarriedBeam.To(ce, carried, ce.BeamOut);
                        if (at == null) return null;
                        var front = CarriedBeam.Inside(ce, carried);
                        double w = go.GetDouble("beamRadiusM", Math.Max(front.RadiusX, front.RadiusY));
                        return Enumerable.Range(1, orders).Select(k => GhostTerm.Overlap(0, 2 * k * n0 * wedge, w, lam0) * flat(at, k)).ToArray();
                    };
                    Finish();
                });
                return;
            }
            var fsC = ce.Faces; double Lc = L;
            ce.AfterTracking.Add(() =>
            {
                var b = ce.BeamAtBackVertex;
                if (b != null)
                {
                    double wB = go.GetDouble("beamRadiusM", Math.Max(b.RadiusX, b.RadiusY));
                    double wUser = go.GetDouble("beamRadiusM", double.NaN);
                    for (int k = 1; k <= orders; k++)
                        ov[k - 1] = CurvedGhostOverlap(fsC, b, n0, Lc, c.Omega0, k, k * shift, wUser) * GhostTerm.Overlap(0, 2 * k * n0 * wedge, wB, lam0);
                    ce.Notes.Add("ghosts: curved faces -- the overlap includes the q mismatch of the ghost, focused by the faces as mirrors from inside (Gaussian overlap at the back vertex)");
                    gt.OverlapFor = carried =>
                    {
                        var at = CarriedBeam.To(ce, carried, ce.BeamAtBackVertex);
                        if (at == null) return null;
                        double w = go.GetDouble("beamRadiusM", Math.Max(at.RadiusX, at.RadiusY));
                        return Enumerable.Range(1, orders).Select(k =>
                            CurvedGhostOverlap(fsC, at, n0, Lc, c.Omega0, k, k * shift, wUser) * GhostTerm.Overlap(0, 2 * k * n0 * wedge, w, lam0)).ToArray();
                    };
                }
                Finish();
            });
        }

        /// <summary>
        /// Field overlap of the ghost of order k with the main beam (x tangential, y sagittal), both at the back vertex inside the element:
        /// the ghost is the main beam (reduced q at the back vertex) after k round trips: reflection at the back face from inside (reduced C = +2 n / R2,
        /// Smith sign), the length L back (B = L / n), reflection at the front face from inside (C = -2 n / R1), the length L forward. A tilted face
        /// reflects with the tangential power 2 n / (R cos th) and the sagittal 2 n cos th / R at the angle th inside. Parallel tilted faces also
        /// take off the shorter air path of the displaced exit point, so that with no curvature this is <see cref="FlatGhostDefocus"/> (wedged
        /// faces: the plain path, approximate). The overlap is (eta_x eta_y)^(1/4), eta from
        /// <see cref="Optics.FaceCurvature.GaussianOverlap"/>, times <see cref="Optics.FaceCurvature.ShiftFactor"/> in the tangential axis; <paramref name="shiftM"/> is
        /// the displacement outside the element (its tangential size inside is that times cos theta_t / cos theta, as is a user radius).
        /// </summary>
        private static double CurvedGhostOverlap(Optics.FaceSet fs, Optics.BeamState atBack, double n, double L, double omega0, int k,
            double shiftM, double userRadiusM)
        {
            double thB = fs.Tilted ? fs.BackIncidence(omega0) : 0, thF = fs.Tilted ? fs.InternalAngle(omega0) : 0;
            double P(double r, double cosFactor) => double.IsInfinity(r) ? 0 : 2 * n * cosFactor / r;
            double cbX = P(fs.Back.RadiusXM, 1 / Math.Cos(thB)), cbY = P(fs.Back.RadiusYM, Math.Cos(thB));
            double cfX = -P(fs.Front.RadiusXM, 1 / Math.Cos(thF)), cfY = -P(fs.Front.RadiusYM, Math.Cos(thF));
            Complex Trip(Complex q, double cb, double cf)
            {
                q = q / (cb * q + 1); q += L / n;            // back face as a mirror, then L back
                q = q / (cf * q + 1); q += L / n;            // front face as a mirror, then L forward
                return q;
            }
            Complex gx = atBack.Qx, gy = atBack.Qy;
            for (int j = 0; j < k; j++) { gx = Trip(gx, cbX, cfX); gy = Trip(gy, cbY, cfY); }
            if (fs.Tilted && fs.WedgeRad == 0)
            {
                // the ghost leaves the back face displaced along it, so its air path to a common plane is shorter by 2 L sin^2(theta) / n per round
                // trip (reduced, outside); inside the glass the tangential axis is that times (cos theta_t / cos theta)^2
                double s = Math.Sin(fs.FrontTiltRad), a = Math.Cos(thF) / Math.Cos(fs.FrontTiltRad), air = 2 * k * L * s * s / n;
                gx -= air * a * a; gy -= air;
            }
            double mag = fs.Tilted ? Math.Cos(thF) / Math.Cos(fs.FrontTiltRad) : 1, lambda = 2 * Math.PI * Cl / omega0;
            return Math.Pow(Optics.FaceCurvature.GaussianOverlap(atBack.Qx, gx) * Optics.FaceCurvature.GaussianOverlap(atBack.Qy, gy), 0.25)
                 * Optics.FaceCurvature.ShiftFactor(atBack.Qx, gx, mag * shiftM, mag * userRadiusM, lambda);
        }

        // ================================================================================== thin-film polariser

        /// <summary>
        /// Thin-film polariser at its design angle: a physical quarter-wave stack (angle-corrected thicknesses) evaluated
        /// with the transfer-matrix method at the actual angle and wavelength -- s is reflected, p transmitted -- on a
        /// substrate of finite thickness; or an "ideal" model with given Tp / Ts. "output": "transmitted" (p port,
        /// through the substrate) or "reflected" (s port).
        /// </summary>
        private static void CompileTfp(Ctx c, SystemElement e, CompiledElement ce)
        {
            string model = Str(c, e, "model", "stack").ToLowerInvariant();
            string output = Str(c, e, "output", "transmitted").ToLowerInvariant();
            if (output != "transmitted" && output != "reflected") throw new JsonException("thinFilmPolarizer output must be \"transmitted\" or \"reflected\".");
            double aoi = e.Json.Has("aoiDeg") || e.Json.Has("aoiRad") || Find(c, e, "aoiDeg") != null ? AoiOf(c, e) : 56.0 * Math.PI / 180;
            double axis = Angle(c, e, "axis", 0);          // p (transmission) axis in the lab
            var basis = BasisTracker.FromPsi(axis + Math.PI / 2); // s along axis + 90 deg -> p along axis
            var medium = GetMaterial(c, Str(c, e, "medium", "Air"));
            string subName = Str(c, e, "substrate", "FusedSilica");
            var sub = GetMaterial(c, subName);
            ce.Surface = new SurfaceInfo { AoiRad = aoi };
            AddClip(c, e, ce);
            if (model == "ideal")
            {
                double tp = Num(c, e, "transmissionP", 0.98), ts = Num(c, e, "transmissionS", 1e-3);
                double rs = Num(c, e, "reflectanceS", 0.998), rp = Num(c, e, "reflectanceP", Math.Max(0, 1 - tp));
                if (output == "transmitted") ce.Pre.Add(new PolarizerTerm(axis, tp / Math.Max(ts, 1e-300), tp));
                else ce.Pre.Add(new PolarizerTerm(axis + Math.PI / 2, rs / Math.Max(rp, 1e-300), rs));
                ce.Surface.Coating = string.Format(CultureInfo.InvariantCulture, "ideal TFP Tp {0:G4} Ts {1:G3}", tp, ts);
            }
            else if (model == "stack")
            {
                double lamD = Num(c, e, "designWavelengthM", 2 * Math.PI * Cl / c.Omega0);
                int pairs = (int)Num(c, e, "pairs", 12);
                var H = GetMaterial(c, Str(c, e, "high", "HfO2")); var Lo = GetMaterial(c, Str(c, e, "low", "SiO2_film"));
                double wd = 2 * Math.PI * Cl / lamD, n0 = medium.IndexAt(wd) * Math.Sin(aoi);
                // a quarter-wave stack reflects s over a wide band and p over a narrower one (tilted admittances
                // eta_s = n cos(t), eta_p = n / cos(t)); the operating wavelength is put between the two band edges
                // (short-wavelength side), where s is reflected and p transmitted
                double Cos(Material m) => Math.Sqrt(1 - Math.Pow(n0 / m.IndexAt(wd), 2));
                double hS = H.IndexAt(wd) * Cos(H), lS = Lo.IndexAt(wd) * Cos(Lo), hP = H.IndexAt(wd) / Cos(H), lP = Lo.IndexAt(wd) / Cos(Lo);
                double dgS = 2 / Math.PI * Math.Asin(Math.Abs(hS - lS) / (hS + lS)), dgP = 2 / Math.PI * Math.Asin(Math.Abs(hP - lP) / (hP + lP));
                double g0 = Num(c, e, "bandPosition", 0.5);
                double lamC = lamD * (1 + dgP + g0 * (dgS - dgP));      // stack centre wavelength
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "TFP stack centred at {0:G5} nm so that {1:G5} nm lies between the p band edge and the s band edge (relative half-widths {2:G3} / {3:G3})", lamC * 1e9, lamD * 1e9, dgP, dgS));
                double QW(Material m) { double n = m.IndexAt(2 * Math.PI * Cl / lamC); double cs = Math.Sqrt(1 - Math.Pow(n0 / n, 2)); return lamC / (4 * n * cs); }
                var layers = new List<FilmLayer>();
                for (int k = 0; k < pairs; k++) { layers.Add(new FilmLayer { Material = H, ThicknessM = QW(H) }); layers.Add(new FilmLayer { Material = Lo, ThicknessM = QW(Lo) }); }
                layers.Add(new FilmLayer { Material = H, ThicknessM = QW(H) });
                var stack = new StackCoating(layers, string.Format(CultureInfo.InvariantCulture, "TFP stack (HL)^{0}H at {1:G4} deg, {2:G4} nm", pairs, aoi * 180 / Math.PI, lamD * 1e9));
                ce.Surface.Coating = stack.Description;
                if (output == "reflected")
                    ce.Pre.Add(new InterfaceTerm(ce.Label, medium, sub, stack, "reflect", _ => aoi, basis) { AngleResolved = c.Run.Physics.AngleResolvedCoatings });
                else
                {
                    ce.Pre.Add(new InterfaceTerm(ce.Label + " coating", medium, sub, stack, "refract", _ => aoi, basis) { AngleResolved = c.Run.Physics.AngleResolvedCoatings });
                    double d = Num(c, e, "thicknessM", 3e-3);
                    var thetaT = InternalAngle(medium, sub, aoi);
                    double L = d / Math.Cos(thetaT(c.Omega0));
                    CompileBulk(c, Inner(c, e, subName, L), ce, false);
                    AddTiltedPath(c, ce, medium, sub, d, aoi);
                    ce.LengthM = L;
                    ce.Post.Add(new InterfaceTerm(ce.Label + " back", sub, medium, CoatingFrom(c, e, "coatingBack"), "refract", thetaT, basis) { AngleResolved = c.Run.Physics.AngleResolvedCoatings });
                    ce.TrackingIndex = sub.IndexAt(c.Omega0);
                }
                // design check at the carrier
                var cc = stack.Evaluate(c.Omega0, aoi, ThinFilm.ComplexIndex(medium, c.Omega0), ThinFilm.ComplexIndex(sub, c.Omega0));
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "TFP coating at the carrier: Tp = {0:G4}, Ts = {1:G3}, Rs = {2:G5} (extinction Tp/Ts = {3:G3})",
                    cc.Tp.Magnitude * cc.Tp.Magnitude, cc.Ts.Magnitude * cc.Ts.Magnitude, cc.Rs.Magnitude * cc.Rs.Magnitude, cc.Tp.Magnitude * cc.Tp.Magnitude / Math.Max(1e-300, cc.Ts.Magnitude * cc.Ts.Magnitude)));
            }
            else throw new JsonException("thinFilmPolarizer model must be \"stack\" or \"ideal\".");
            c.Out.Provenance.Record("element:" + e.Id, "polarizer", ce.Surface.Coating + ", " + output + " port, p axis " + (axis * 180 / Math.PI).ToString("G4", CultureInfo.InvariantCulture) + " deg", ModelSource.SystemData, "system file");
        }

        // ================================================================================== Faraday rotator

        private static void CompileFaraday(Ctx c, SystemElement e, CompiledElement ce)
        {
            double lamD = Num(c, e, "designWavelengthM", 2 * Math.PI * Cl / c.Omega0);
            double L = Num(c, e, "lengthM", 0);
            double angle;
            if (e.Json.Has("rotationDeg") || Find(c, e, "rotationDeg") != null) angle = Num(c, e, "rotationDeg", 45) * Math.PI / 180;
            else if (e.Json.Has("verdetRadPerTM") || Find(c, e, "verdetRadPerTM") != null)
            {
                double V = Num(c, e, "verdetRadPerTM", double.NaN), B = Num(c, e, "fieldTesla", double.NaN);
                if (double.IsNaN(B)) B = Num(c, e, "fieldT", double.NaN);   // the old name
                if (double.IsNaN(B) || !(L > 0)) throw new JsonException("faradayRotator with verdetRadPerTM needs fieldTesla and lengthM (rotation = V B L).");
                angle = V * B * L;
            }
            else angle = 45 * Math.PI / 180;
            double dir = Num(c, e, "direction", 1);
            angle *= Math.Sign(dir == 0 ? 1 : dir);
            string disp = Str(c, e, "verdetDispersion", "inverseSquare").ToLowerInvariant();
            if (disp != "inversesquare" && disp != "none") throw new JsonException("verdetDispersion must be \"inverseSquare\" or \"none\".");
            double pole = Num(c, e, "verdetPoleWavelengthM", 0.258e-6);
            if (e.Json.Has("material") || Find(c, e, "material") != null)
            {
                string matName = Find(c, e, "material")?.RawValue?.AsString() ?? e.Json.GetString("material");
                if (!(L > 0)) throw new JsonException("faradayRotator with a material needs lengthM (the crystal length).");
                CompileBulk(c, Inner(c, e, matName, L), ce, false);
                ce.LengthM = L;
                ce.TrackingIndex = GetMaterial(c, matName).IndexAt(c.Omega0);
            }
            var t = new FaradayTerm(angle, 2 * Math.PI * Cl / lamD, pole, disp == "inversesquare");
            ce.Post.Add(t);
            double tr = Num(c, e, "transmission", 1.0);
            if (tr < 1) ce.Post.Add(new FlatLossTerm(tr, "absorption", "Faraday rotator transmission"));
            c.Out.Provenance.Record("element:" + e.Id, "faraday", t.Description, ModelSource.SystemData, "system file");
        }

        // ================================================================================== thick waveplates

        /// <summary>Waveplate with a birefringent material: multi-order, true zero-order or compound zero-order, with
        /// full dispersion. Returns false when the waveplate has no material (the dispersionless design model is used).</summary>
        private static bool CompileThickWaveplate(Ctx c, SystemElement e, CompiledElement ce)
        {
            bool custom = e.Json.Has("indexOrdinary") && e.Json.Has("indexExtraordinary");
            string matName = Find(c, e, "material")?.RawValue?.AsString() ?? e.Json.GetString("material");
            if (matName == null && !custom) return false;
            Material mo, me;
            if (custom)
            {
                mo = new Material { Name = (matName ?? "user") + "-o", Index = c.Reg.Create<IRefractiveIndex>("index", ModelSpec.FromJson(e.Json["indexOrdinary"], ModelSource.SystemData, "element " + e.Id + ".indexOrdinary")) };
                me = new Material { Name = (matName ?? "user") + "-e", Index = c.Reg.Create<IRefractiveIndex>("index", ModelSpec.FromJson(e.Json["indexExtraordinary"], ModelSource.SystemData, "element " + e.Id + ".indexExtraordinary")) };
            }
            else
            {
                var pair = BirefringentMaterials.Get(matName) ?? throw new JsonException("waveplate material \"" + matName + "\" is not a known birefringent crystal (" + string.Join(", ", BirefringentMaterials.Names) + "); or give indexOrdinary and indexExtraordinary.");
                mo = GetMaterial(c, pair.O); me = GetMaterial(c, pair.E);
            }
            double lamD = Num(c, e, "designWavelengthM", 2 * Math.PI * Cl / c.Omega0);
            double wd = 2 * Math.PI * Cl / lamD;
            double dn = Math.Abs(me.IndexAt(wd) - mo.IndexAt(wd));
            double waves = e.Json.Has("retardanceWaves") || Find(c, e, "retardanceWaves") != null ? Num(c, e, "retardanceWaves", 0.5) :
                (e.Json.GetString("plate", "half").ToLowerInvariant().StartsWith("q") ? 0.25 : 0.5);
            string construction = Str(c, e, "construction", "single").ToLowerInvariant();
            double d1, d2 = 0;
            if (construction == "compound")
            {
                double dret = waves * lamD / dn;
                d1 = Num(c, e, "plateThicknessM", 1e-3);
                if (d1 <= dret) throw new JsonException("compound waveplate: plateThicknessM must exceed the retardation thickness " + (dret * 1e6).ToString("G4", CultureInfo.InvariantCulture) + " um.");
                d2 = d1 - dret;
            }
            else if (construction == "single")
            {
                if (e.Json.Has("thicknessM") || Find(c, e, "thicknessM") != null) d1 = Num(c, e, "thicknessM", 0);
                else { int order = (int)Num(c, e, "order", 0); d1 = (order + waves) * lamD / dn; }
            }
            else throw new JsonException("waveplate construction must be \"single\" or \"compound\".");
            double axis = Angle(c, e, "axis", 0);
            var t = new BirefringentPlateTerm(ce.Label, mo, me, d1, d2, axis);
            ce.Pre.Add(t);
            ce.InsideMaterial = mo;   // faces: one isotropic index (the ordinary one)
            ce.LengthM = d1 + d2;
            ce.TrackingIndex = 0.5 * (mo.IndexAt(c.Omega0) + me.IndexAt(c.Omega0));
            double g0 = t.RetardanceRad(c.Omega0) / (2 * Math.PI);
            double dtau = Math.Abs(me.GroupIndexAt(c.Omega0) - mo.GroupIndexAt(c.Omega0)) * (d1 - d2) / Cl;
            ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "retardance at the carrier {0:G6} waves ({1:G4} waves mod 1); group delay difference of the axes {2:G4} fs; d = {3:G5} um{4}",
                g0, g0 - Math.Floor(g0), dtau * 1e15, d1 * 1e6, d2 > 0 ? " - " + (d2 * 1e6).ToString("G5", CultureInfo.InvariantCulture) + " um" : ""));
            c.Out.Provenance.Record("element:" + e.Id, "waveplate", t.Description, ModelSource.SystemData, "system file");
            return true;
        }

        // ================================================================================== aberrations

        /// <summary>An aberration object: {"zernikeNollWaves": [...], "radiusM", "referenceWavelengthM", "surface": false,
        /// "randomRmsM", "correlationLengthM", "seed"}. surfaceFactor converts surface numbers to wavefront.</summary>
        private static Aberration AberrationFrom(Ctx c, SystemElement e, double surfaceFactor)
        {
            var r = Find(c, e, "aberration");
            var v = r != null ? r.RawValue : e.Json["aberration"];
            if (v == null || v.IsNull) return null;
            var o = v.AsObject();
            var a = new Aberration
            {
                RadiusM = o.GetDouble("radiusM", double.NaN),
                ReferenceWavelengthM = o.GetDouble("referenceWavelengthM", 2 * Math.PI * Cl / c.Omega0),
                RandomRmsM = o.GetDouble("randomRmsM", 0),
                CorrelationLengthM = o.GetDouble("correlationLengthM", double.NaN),
                Seed = o.GetInt("seed", 1),
                SurfaceFactor = o.GetBool("surface", false) ? surfaceFactor : 1.0
            };
            var z = o.GetDoubleArray("zernikeNollWaves");
            if (z != null) for (int i = 0; i < z.Length; i++) a.Terms.Add((i + 1, z[i]));
            var terms = o.GetObject("terms");
            if (terms != null) foreach (var kv in terms) a.Terms.Add((int.Parse(kv.Key.TrimStart('Z', 'z'), CultureInfo.InvariantCulture), kv.Value.AsDouble()));
            if (a.Terms.Count > 0 && double.IsNaN(a.RadiusM)) throw new JsonException("aberration with Zernike terms needs radiusM (the normalisation radius).");
            c.Out.Provenance.Record("element:" + e.Id, "aberration", a.Describe(), r?.Source ?? ModelSource.SystemData, r?.Origin ?? "system file");
            return a.Any ? a : null;
        }

        /// <summary>The "wavefront" element: a pure wavefront error (and optionally focal power) at one plane.</summary>
        private static void CompileWavefront(Ctx c, SystemElement e, CompiledElement ce)
        {
            var ab = AberrationFrom(c, e, 1.0);
            if (ab == null && e.Json.Has("zernikeNollWaves"))
            {
                // flat form: the aberration keys on the element itself
                var j = new JsonObject();
                foreach (var k in new[] { "zernikeNollWaves", "radiusM", "referenceWavelengthM", "randomRmsM", "correlationLengthM", "seed", "terms" }) if (e.Json.Has(k)) j.Set(k, e.Json[k]);
                var se = new SystemElement { Id = e.Id, Type = e.Type, Json = new JsonObject().Set("aberration", j) };
                ab = AberrationFrom(c, se, 1.0);
            }
            else if (ab == null && e.Json.Has("randomRmsM"))
            {
                var j = new JsonObject();
                foreach (var k in new[] { "randomRmsM", "correlationLengthM", "seed" }) if (e.Json.Has(k)) j.Set(k, e.Json[k]);
                ab = AberrationFrom(c, new SystemElement { Id = e.Id, Type = e.Type, Json = new JsonObject().Set("aberration", j) }, 1.0);
            }
            double f = Num(c, e, "focalLengthM", double.PositiveInfinity);
            double fx = Num(c, e, "focalLengthXM", f), fy = Num(c, e, "focalLengthYM", f);
            ce.Active = new SurfaceOpticsElement("wavefront", fx, fy, null, GetMaterial(c, "Air"), c.Omega0, ab) { BeamRadiusForStrehlM = Num(c, e, "beamRadiusM", double.NaN) };
        }

        // ================================================================================== tracking

        /// <summary>Beam tracking through the Stage 1.2 components; false for other types.</summary>
        private static bool TrackComponent(Ctx c, SystemElement e, CompiledElement ce, BeamState t, string type)
        {
            switch (type)
            {
                case "plate": case "window": case "ndfilter":
                {
                    double aoi = AoiOf(c, e);
                    var medium = GetMaterial(c, Str(c, e, "medium", "Air"));
                    double n1 = medium.IndexAt(c.Omega0), n2 = ce.TrackingIndex > 0 ? ce.TrackingIndex : 1.5;
                    bool tx = BeamState.TangentialIsX(Angle(c, e, "planeOfIncidence", Math.PI / 2), out _);
                    // a tilted plate disperses inside and recombines at the exit face: spatial chirp ~ L sin / n, and a small GDD
                    string mat = Str(c, e, "material", e.Json.GetString("material", null)), med = Str(c, e, "medium", "Air");
                    var n1Of = IndexOf(c, med); var n2Of = IndexOf(c, mat);
                    t.TiltedInterface(n1, n2, aoi, tx, n1Of, n2Of);
                    t.Propagate(ce.LengthM, n2, n2Of);
                    double th2 = Math.Asin(n1 * Math.Sin(aoi) / n2);
                    if (c.StcProfile) c.Out.Warnings.Add("Element '" + e.Id + "': physics.spatioTemporal = profile does not put a tilted plate's spatial chirp on the carried profile.");
                    t.TiltedInterface(n2, n1, th2, tx, n2Of, n1Of);
                    return true;
                }
                case "prism":
                {
                    double aoi = Num(c, e, "aoiDeg", 0) * Math.PI / 180, apex = Num(c, e, "apexDeg", 0) * Math.PI / 180;
                    string med = Str(c, e, "medium", "Air"), mat = Str(c, e, "material", null);
                    double n1 = IndexOrOne(c, med), n2 = IndexOrOne(c, mat), th2 = Math.Asin(n1 * Math.Sin(aoi) / n2);
                    bool tx = BeamState.TangentialIsX(Angle(c, e, "planeOfIncidence", Math.PI / 2), out _);
                    t.TiltedInterface(n1, n2, aoi, tx, IndexOf(c, med), IndexOf(c, mat));
                    t.Propagate(ce.LengthM, n2, IndexOf(c, mat));
                    double thIn = th2 - Math.Sign(aoi == 0 ? 1 : aoi) * apex;
                    t.TiltedInterface(n2, n1, thIn, tx, IndexOf(c, mat), IndexOf(c, med));
                    var nOut = IndexOf(c, med); var nGlass = IndexOf(c, mat);
                    if (c.StcProfile && nOut != null && nGlass != null)
                    {
                        // both faces at one plane: the glass between them is short against the distances that follow
                        double th3 = Math.Asin(n2 * Math.Sin(thIn) / n1), si = Math.Sin(aoi), sgn = Math.Sign(aoi == 0 ? 1 : aoi);
                        Func<double, double> exit = w => { double a2 = Math.Asin(nOut(w) * si / nGlass(w)) - sgn * apex; return Math.Asin(nGlass(w) * Math.Sin(a2) / nOut(w)); };
                        AddProfileDispersion(ce, tx, Math.Cos(th2) / Math.Cos(aoi) * Math.Cos(th3) / Math.Cos(thIn), w => w / PhysicalConstants.SpeedOfLightMPerS * nOut(w) * Math.Sin(exit(w) - th3));
                    }
                    return true;
                }
                case "thinfilmpolarizer": case "tfp":
                {
                    if (Str(c, e, "output", "transmitted").ToLowerInvariant() == "reflected") return true; // flat mirror
                    double aoi = e.Json.Has("aoiDeg") || e.Json.Has("aoiRad") ? AoiOf(c, e) : 56.0 * Math.PI / 180;
                    double n2 = ce.TrackingIndex > 0 ? ce.TrackingIndex : 1.45;
                    bool tx = BeamState.TangentialIsX(Angle(c, e, "axis", 0), out _);   // plane of incidence contains the p axis
                    t.TiltedInterface(1.0, n2, aoi, tx);
                    t.Propagate(ce.LengthM, n2);
                    t.TiltedInterface(n2, 1.0, Math.Asin(Math.Sin(aoi) / n2), tx);
                    return true;
                }
                case "faradayrotator": case "faraday": case "waveplate":
                    if (ce.LengthM > 0) t.Propagate(ce.LengthM, ce.TrackingIndex > 0 ? ce.TrackingIndex : 1.0);
                    return true;
                case "wavefront": case "aberration":
                {
                    double f = Num(c, e, "focalLengthM", double.PositiveInfinity);
                    t.Lens(Num(c, e, "focalLengthXM", f), Num(c, e, "focalLengthYM", f));
                    return true;
                }
            }
            return false;
        }
    }
}
