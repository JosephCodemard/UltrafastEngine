// CompilerCoatingNonlinear.cs -- compiles `coating.nonlinear` on a mirror or an interface in reflection, and on an element's face in transmission:
// the core nonlinear coating segment (Physics/CoatingNonlinearSegment.cs) runs on the field before the surface's linear reflection r(omega) or
// transmission t(omega) (Engine/CoatingFaceSegment.cs; Executor.RunElement splits Pre or Post there).
//
//   partial class Compiler
//     CoatingFaceSegment AddCoatingNonlinear(Ctx c, SystemElement e, CompiledElement ce, JsonObject coatingJson, StackCoating stack, Material incident,
//          Material substrate, double aoiRad, double[] basis, LinearTerm surfaceTerm, string keyPath = "coating", bool transmission = false,
//          bool reversed = false, bool inPost = false, bool atBackVertex = false)
//                       reads {n2M2PerW, carriers, selfSteepening, areaM2 | beamRadiusM}, checks them at compile time (layers, carrier order,
//                       carrier model), builds the s and p segments on the stack between the incident medium (before) and the substrate (after;
//                       a substrate model's material), the beam area (areaM2 / beamRadiusM > the element's beam > a carried profile at run time >
//                       the tracked beam (at the back vertex for a back face, atBackVertex: set after tracking) > inputBeam), and adds a FaceSegmentSlot before surfaceTerm (none when it is null: an amplifier runs
//                       the segment itself). n2 = 0 everywhere and no carriers: no segment (the linear surface bit for bit), with a warning naming
//                       the layers without n2. The cache key holds the index of every layer and medium at three frequencies (IndexFingerprint);
//                       a back face (reversed) mirrors the layer indices of n2M2PerW and carriers.material (MirrorLayerIndices).
//
//                       A coating without "nonlinear" whose layers have a time-varying index (layer rules that read time) gets a segment that
//                       holds only that part (TimeOnly: n2 0, no carriers, a nominal area; the grid planner does not count it as nonlinear).
//
// Docs: docs/reference/components.md (mirror, interface), docs/plugins/coatings.md#level-1-nonlinear-coating, docs/reference/coatings.md#time-dependent-layers.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    public static partial class Compiler
    {
        private static CoatingFaceSegment AddCoatingNonlinear(Ctx c, SystemElement e, CompiledElement ce, JsonObject coatingJson, StackCoating stack, Material incident,
            Material substrate, double aoiRad, double[] basis, LinearTerm surfaceTerm, string keyPath = "coating", bool transmission = false, bool reversed = false, bool inPost = false,
            bool atBackVertex = false)
        {
            string keyNl = keyPath + ".nonlinear";
            string where = "element '" + e.Id + "' " + keyNl;
            string what = transmission ? "face" : "mirror";
            // a coating without "nonlinear" whose layers have a time-varying index (layer override rules that read time): a segment with only that part
            // (no Kerr: n2 0; no carriers; a nominal area, the change needs no intensity)
            bool timeOnly = !coatingJson.Has("nonlinear");
            var nl = timeOnly ? new JsonObject().Set("n2M2PerW", 0.0).Set("areaM2", 1.0) : coatingJson["nonlinear"];
            if (nl.Kind != JsonKind.Object) throw new JsonException(where + " must be an object {n2M2PerW, carriers, selfSteepening, areaM2 | beamRadiusM}.");
            var o = nl.AsObject();
            if (stack == null) throw new JsonException(where + ": needs a coating of kind \"stack\" or \"quarterWave\".");
            bool tvLayers = CoatingLayerModulation.TimeVaryingLayers(stack.Layers) != null;
            if (tvLayers && transmission)
                throw new JsonException(where + ": a time-varying layer index acts in reflection only (a mirror, or an interface with mode \"reflect\").");
            // the stack as the core thin-film code sees it: layers from the incident medium, with names (a layer's "name", else its material)
            var names = new List<string>();
            var lj = coatingJson.GetArray("layers");
            for (int l = 0; l < stack.Layers.Count; l++)
            {
                string nm = null;
                int lj0 = reversed ? stack.Layers.Count - 1 - l : l;   // a face seen from inside: its layers (and their names) in reverse order
                if (lj != null && lj0 < lj.Count && lj[lj0].Kind == JsonKind.Object) nm = lj[lj0].AsObject().GetString("name", null);
                names.Add(nm ?? stack.Layers[l].Material.Name);
            }
            // a face seen from inside: its layers run in reverse, so a key that addresses a layer by its index (counted from the outside) is mirrored;
            // a key that is a layer or material name (even one of digits only) is not
            if (reversed) o = MirrorLayerIndices(o, stack.Layers.Count, names, stack.Layers.Select(x => x.Material.Name).ToList(), where);
            var fs = new FilmStack { Incident = incident, Substrate = substrate, Layers = stack.Layers.ToList(), LayerNames = names };
            if (fs.Layers.Count == 0) throw new JsonException(where + ": the coating has no layers.");
            var n2Spec = o.Has("n2M2PerW") ? o["n2M2PerW"] : null;
            if (n2Spec != null && n2Spec.Kind != JsonKind.Number && n2Spec.Kind != JsonKind.Object)
                throw new JsonException(where + ".n2M2PerW must be a number (m^2/W, every layer) or an object by layer or material name.");
            var matNames = fs.Layers.Select(x => x.Material.Name).ToList();
            if (n2Spec != null && n2Spec.Kind == JsonKind.Object && !n2Spec.AsObject().Has("value"))
                foreach (var k in n2Spec.AsObject().Keys)
                    if (FilmLayerSelector.SelectKey(fs.LayerNames, matNames, k) == null)
                        throw new JsonException(where + ".n2M2PerW: \"" + k + "\" names no layer of the coating. " + FilmLayerSelector.Describe(fs.LayerNames, matNames) + "; also valid: a catalogue alias of a material or a layer index.");
            var n2 = CoatingNonlinearSegment.LayerN2(fs, n2Spec, out var unset);
            var carriers = o.GetObject("carriers");
            if (o.Has("carriers") && carriers == null) throw new JsonException(where + ".carriers must be an object {material, order, sigmaK, ...}.");
            if (n2.All(v => v == 0) && carriers == null && !tvLayers)
            {
                // a "nonlinear" that does nothing is most likely a missing n2: say so as a warning, naming the layers whose catalogue n2 is 0
                string msg = "Element '" + e.Id + "' " + keyNl + ": n2 is 0 in every layer and there are no carriers, so the " + what + " is linear"
                    + (unset.Count > 0 ? "; no n2 for " + string.Join(", ", unset) + " (their catalogue n2 is 0): give n2M2PerW (a number, or per layer or material name)" : " (n2M2PerW is 0)")
                    + ", or remove \"nonlinear\".";
                if (!c.Out.Warnings.Contains(msg)) c.Out.Warnings.Add(msg);
                ce.Notes.Add(keyNl + ": n2 is 0 in every layer and there are no carriers: the " + what + " is linear");
                return null;
            }
            double areaSpec = double.NaN; string areaSource = null;
            if (timeOnly) { areaSpec = 1.0; areaSource = "a nominal 1 m^2 (the time-varying layer index needs no intensity)"; }
            else if (o.Has("areaM2")) { areaSpec = o.GetDouble("areaM2", double.NaN); areaSource = keyNl + ".areaM2"; }
            else if (o.Has("beamRadiusM")) { double w = o.GetDouble("beamRadiusM", double.NaN); areaSpec = Math.PI * w * w / 2; areaSource = keyNl + ".beamRadiusM"; }
            if (areaSource != null && !(areaSpec > 0)) throw new JsonException(where + ": areaM2 / beamRadiusM must be > 0.");
            // the area when nothing is given on the coating: the element's beam, else (at run time) a carried profile, else the tracked beam or inputBeam
            double elementArea = double.NaN, fallbackArea = double.NaN; string fallbackSource = null;
            if (areaSource == null)
            {
                var bspec = Model(c, e, "beam", out _);
                if (bspec != null) elementArea = c.Reg.Create<IBeamModel>("beam", ModelSpec.WithGaussianBeamDefaults(bspec, c.Omega0)).EffectiveArea(0);
                var tracked = TrackedBeam(c, 1.0);
                if (tracked != null) { fallbackArea = tracked.EffectiveArea(0); fallbackSource = "the tracked Gaussian beam"; }
                else
                {
                    var ib = c.Run?.InputBeam ?? c.Sys?.InputBeam;
                    if (ib != null)
                    {
                        var spec = ModelSpec.WithGaussianBeamDefaults(ModelSpec.FromJson(ib, ModelSource.SystemData, "inputBeam"), c.Omega0);
                        fallbackArea = c.Reg.Create<IBeamModel>("beam", spec).EffectiveArea(0); fallbackSource = "inputBeam";
                    }
                }
                if (!(elementArea > 0) && !(fallbackArea > 0))
                {
                    ce.Notes.Add(keyNl + ": no beam size at compile time (no areaM2 / beamRadiusM, element beam, tracked beam or inputBeam): the run needs a carried transverse profile");
                    string msg = "Element '" + e.Id + "' " + keyNl + ": the beam size is known only at run time (no areaM2 / beamRadiusM, element beam, tracked beam or inputBeam), so the grid planner leaves this coating's B-integral out of its estimate; give \"areaM2\" or \"beamRadiusM\" in " + keyNl + " (or a fixed grid) if the coating broadens the spectrum.";
                    if (!c.Out.Warnings.Contains(msg)) c.Out.Warnings.Add(msg);
                }
            }
            string id = e.Id;
            Tuple<double, string> Area(Pulses.PulseField p)
            {
                if (areaSource != null) return Tuple.Create(areaSpec, areaSource);
                if (elementArea > 0) return Tuple.Create(elementArea, "the element's beam");
                var pr = p?.Profile;
                double ap = pr != null && pr.Basis != null && pr.Data != null ? pr.PeakIntensityAreaM2() : 0;
                if (ap > 0) return Tuple.Create(ap, Physics.PointwiseScreen.ProfileAreaSource);
                if (fallbackArea > 0) return Tuple.Create(fallbackArea, fallbackSource);
                throw new ModelException("Element '" + id + "' " + keyNl + " needs the beam size to turn power into intensity: give \"areaM2\" or \"beamRadiusM\" in " + keyNl + ", a \"beam\" on the element, an inputBeam, or switch on beam tracking");
            }
            // the cache identity: the nonlinear spec, the layers, the media and the angle (a named coating on two mirrors with different media must not collide),
            // with the complex index of every layer and medium at the carrier and at 0.8 and 1.25 of it: a changed index model under the same material
            // name gives another key
            string key = o.ToString() + "|" + stack.Description + "|" + string.Join(";", fs.Layers.Select((x, l) => fs.LayerNames[l] + ":" + x.Material.Name + ":" + x.ThicknessM.ToString("R", CultureInfo.InvariantCulture) + IndexFingerprint(x.Material, c.Omega0)))
                + "|" + incident.Name + IndexFingerprint(incident, c.Omega0) + "|" + substrate.Name + IndexFingerprint(substrate, c.Omega0) + (transmission ? "|T" : "");
            // and the perturbation of the materials (override rules with their numbers): the index samples above miss a change elsewhere in the band
            string perturbation = CoatingNonlinearSegment.PerturbationFingerprint(fs);
            CoatingNonlinearSegment Make(bool p) => new CoatingNonlinearSegment
            {
                Stack = () => fs, N2 = n2Spec, Carriers = carriers, SelfSteepening = o.GetBool("selfSteepening", true), AoiDeg = aoiRad * 180 / Math.PI, IsP = p,
                Key = key, Perturbation = perturbation, Area = Area, Transmission = transmission, TimeOnly = timeOnly,
                SinglePolarisationAdvice = transmission ? "a polariser before the element, or a pulse that is s or p polarised at this face" : "a polariser before the mirror, or a pulse that is s or p polarised at this surface",
            };
            var seg = new CoatingFaceSegment { ElementId = e.Id, S = Make(false), P = Make(true), Basis = basis, CompileKey = (object)c.Run ?? c.Sys, HasCarriers = carriers != null, KeyPath = timeOnly ? keyPath : keyNl, Transmission = transmission };
            // compile-time checks of what the run would refuse
            if (carriers != null)
            {
                if (!carriers.Has("material")) throw new JsonException(where + ": \"carriers\" needs \"material\" (the layers where the carriers are made: a layer name, a material name or catalogue alias, or a layer index). " + FilmLayerSelector.Describe(fs.LayerNames, matNames) + ".");
                FilmLayerSelector.Select(fs.LayerNames, matNames, carriers["material"], where, "carriers.material");
                CoatingNonlinearSegment.CarrierOrder(carriers, where);
                string model = seg.S.CarrierModel(where);
                if (model == "level1" && carriers.Has("collisionTimeS") && carriers["collisionTimeS"].Kind == JsonKind.Object)
                    throw new JsonException(where + ": carriers.collisionTimeS per layer or material (an object) needs carriers.model \"level1.5\"; Level 1 has one collision time: give a number");
                if (!carriers.Has("sigmaK")) throw new JsonException(where + ".carriers: needs \"sigmaK\" (K-photon cross-section per neutral, (m^2/W)^K / s)");
            }
            double n2Leff = CoatingNonlinearSegment.N2LeffAtCarrier(fs, n2, aoiRad, false, c.Omega0, transmission);
            double n2LeffP = aoiRad != 0 ? CoatingNonlinearSegment.N2LeffAtCarrier(fs, n2, aoiRad, true, c.Omega0, transmission) : n2Leff;
            double aC = areaSource != null ? areaSpec : elementArea > 0 ? elementArea : fallbackArea;
            if (aC > 0) { double k0 = c.Omega0 / PhysicalConstants.SpeedOfLightMPerS; seg.BPerWAtCarrier = k0 * n2Leff / aC; seg.BPerWAtCarrierP = k0 * n2LeffP / aC; }
            string tvNames = tvLayers ? string.Join(", ", Enumerable.Range(0, stack.Layers.Count).Where(l => CoatingLayerModulation.UsesTime(stack.Layers[l].Material)).Select(l => fs.LayerNames[l]).Distinct()) : null;
            seg.Description = timeOnly
                ? "time-varying index of coating layer(s) " + tvNames + " (first-order term on the reflected pulse, before the reflection)"
                : string.Format(CultureInfo.InvariantCulture, "nonlinear coating (Level 1 Kerr{0}{1}), n2 Leff(carrier, s) = {2:G4} m^3/W, {3}{4}",
                carriers != null ? ", free carriers " + seg.S.CarrierModel(where) + " in " + carriers["material"].ToJson(false) : "", o.GetBool("selfSteepening", true) ? ", self-steepening" : "", n2Leff,
                transmission ? (keyPath.Contains("back") ? "back face" : "front face") + " in transmission, before t(omega)" : "before the reflection",
                tvLayers ? "; time-varying index of layer(s) " + tvNames : "");
            if (timeOnly) ce.Notes.Add(keyPath + ": " + seg.Description + "; the static part (t = 0, t_lab = 0) is in the reflection r(omega), a change already present when the pulse arrives is taken exactly through the transfer matrix of that moment, and the change acts whatever physics.nonlinear says (it is not an intensity effect)");
            else ce.Notes.Add(keyNl + ": " + seg.Description + (unset.Count > 0 ? "; no n2 for " + string.Join(", ", unset) + " (catalogue n2 is 0: give n2M2PerW)" : "")
                + (Math.Abs(aoiRad) > 0 ? string.Format(CultureInfo.InvariantCulture, "; at the carrier's angle of incidence {0:G4} deg", aoiRad * 180 / Math.PI) : ""));
            if (atBackVertex && areaSource == null && !(elementArea > 0))
            {
                // a back face sees the beam that crossed the element (focused by a curved front face, magnified by a tilted one), known only
                // once the tracker has passed the element: the fallback area and the planner's B per watt are replaced then
                ce.AfterTracking.Add(() =>
                {
                    if (ce.BeamAtBackVertex == null) return;
                    fallbackArea = ce.BeamAtBackVertex.ToModel(1.0).EffectiveArea(0); fallbackSource = "the tracked Gaussian beam at the back vertex";
                    if (fallbackArea > 0) { double k0 = c.Omega0 / PhysicalConstants.SpeedOfLightMPerS; seg.BPerWAtCarrier = k0 * n2Leff / fallbackArea; seg.BPerWAtCarrierP = k0 * n2LeffP / fallbackArea; }
                });
            }
            if (surfaceTerm != null) ce.FaceSegments.Add(new FaceSegmentSlot { Anchor = surfaceTerm, Segment = seg, InPost = inPost });
            return seg;
        }

        /// <summary>A copy of a nonlinear spec with every layer index (keys of n2M2PerW, carriers.material) counted from the other end of a stack of
        /// <paramref name="count"/> layers: a back face lists its layers from the outside, the light meets them from inside. Only keys that address a layer
        /// by its index are mirrored (<see cref="FilmLayerSelector.IsIndexOnly"/>): a layer or material name made of digits keeps naming its layer.</summary>
        private static JsonObject MirrorLayerIndices(JsonObject o, int count, IList<string> layerNames, IList<string> materialNames, string where)
        {
            string Range(string k) => where + ": layer index " + k + " is outside the stack's " + count + " layers (indices 0 to " + (count - 1) + ", counted from the incident side as the coating lists them). "
                + FilmLayerSelector.Describe(layerNames, materialNames) + ". Use an index from 0 to " + (count - 1) + " or a layer or material name.";
            bool IsIndex(string k, out int i)
            {
                i = -1;
                if (!(FilmLayerSelector.IsIndexOnly(layerNames, materialNames, k) && int.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out i))) return false;
                if (i >= count) throw new JsonException(Range(k));
                return true;
            }
            JsonValue Sel(JsonValue v)
            {
                if (v == null) return null;
                if (v.Kind == JsonKind.Number)
                {
                    long k = (long)Math.Round(v.AsDouble());
                    if (k < 0) throw new JsonException(Range(k.ToString(CultureInfo.InvariantCulture)));
                    return IsIndex(k.ToString(CultureInfo.InvariantCulture), out _) ? (JsonValue)(double)(count - 1 - k) : v;
                }
                if (v.Kind == JsonKind.String && IsIndex(v.AsString(), out int i)) return (count - 1 - i).ToString(CultureInfo.InvariantCulture);
                if (v.Kind == JsonKind.Array) return new JsonArray(v.AsArray().Select(Sel).ToArray());
                return v;
            }
            var r = new JsonObject();
            foreach (var kv in o)
            {
                if (kv.Key == "n2M2PerW" && kv.Value.Kind == JsonKind.Object)
                {
                    var m = new JsonObject();
                    foreach (var k in kv.Value.AsObject()) m.Set(IsIndex(k.Key, out int i) ? (count - 1 - i).ToString(CultureInfo.InvariantCulture) : k.Key, k.Value);
                    r.Set(kv.Key, m);
                }
                else if (kv.Key == "carriers" && kv.Value.Kind == JsonKind.Object)
                {
                    var m = new JsonObject();
                    foreach (var k in kv.Value.AsObject()) m.Set(k.Key, k.Key == "material" ? Sel(k.Value) : k.Value);
                    r.Set(kv.Key, m);
                }
                else r.Set(kv.Key, kv.Value);
            }
            return r;
        }

        /// <summary>The complex index of a material at 0.8, 1 and 1.25 times the carrier, for cache keys (a changed index model under the same name).</summary>
        private static string IndexFingerprint(Material m, double omega0)
        {
            var sb = new System.Text.StringBuilder("[");
            foreach (var f in new[] { 0.8, 1.0, 1.25 })
            {
                double w = f * omega0; System.Numerics.Complex n;
                try { n = ThinFilm.ComplexIndex(m, w); } catch (ArithmeticException) { n = double.NaN; } catch (ModelException) { n = double.NaN; }
                sb.Append(n.Real.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(n.Imaginary.ToString("R", CultureInfo.InvariantCulture)).Append(';');
            }
            return sb.Append(']').ToString();
        }
    }
}
