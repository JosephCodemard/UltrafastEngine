// CompilerCoatingNonlinear.cs -- compiles `coating.nonlinear` on a mirror or an interface in reflection: the core nonlinear coating segment
// (Physics/CoatingNonlinearSegment.cs) runs on the field before the surface's linear reflection r(omega), so the order is nonlinear segment, then
// r(omega) (Engine/CoatingFaceSegment.cs; Executor.RunElement splits Pre there).
//
//   partial class Compiler
//     void AddCoatingNonlinear(Ctx c, SystemElement e, CompiledElement ce, JsonObject coatingJson, StackCoating stack, Material incident,
//          Material substrate, double aoiRad, double[] basis, LinearTerm surfaceTerm)
//                       reads {n2M2PerW, carriers, selfSteepening, areaM2 | beamRadiusM}, checks them at compile time (layers, carrier order,
//                       carrier model), builds the s and p segments on the stack between the incident medium (before) and the substrate (after;
//                       a substrate model's material), the beam area (areaM2 / beamRadiusM > the element's beam > a carried profile at run time >
//                       the tracked beam > inputBeam), and adds a FaceSegmentSlot before surfaceTerm. n2 = 0 everywhere and no carriers: no segment
//                       (the mirror is the linear mirror bit for bit), with a note.
//
// Docs: docs/reference/components.md (mirror, interface), docs/plugins/coatings.md#level-1-nonlinear-coating.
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
        private static void AddCoatingNonlinear(Ctx c, SystemElement e, CompiledElement ce, JsonObject coatingJson, StackCoating stack, Material incident,
            Material substrate, double aoiRad, double[] basis, LinearTerm surfaceTerm)
        {
            string where = "element '" + e.Id + "' coating.nonlinear";
            var nl = coatingJson["nonlinear"];
            if (nl.Kind != JsonKind.Object) throw new JsonException(where + " must be an object {n2M2PerW, carriers, selfSteepening, areaM2 | beamRadiusM}.");
            var o = nl.AsObject();
            if (stack == null) throw new JsonException(where + ": needs a coating of kind \"stack\" or \"quarterWave\".");
            // the stack as the core thin-film code sees it: layers from the incident medium, with names (a layer's "name", else its material)
            var names = new List<string>();
            var lj = coatingJson.GetArray("layers");
            for (int l = 0; l < stack.Layers.Count; l++)
            {
                string nm = null;
                if (lj != null && l < lj.Count && lj[l].Kind == JsonKind.Object) nm = lj[l].AsObject().GetString("name", null);
                names.Add(nm ?? stack.Layers[l].Material.Name);
            }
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
            if (n2.All(v => v == 0) && carriers == null)
            {
                ce.Notes.Add("coating.nonlinear: n2 is 0 in every layer and there are no carriers: the mirror is linear");
                return;
            }
            double areaSpec = double.NaN; string areaSource = null;
            if (o.Has("areaM2")) { areaSpec = o.GetDouble("areaM2", double.NaN); areaSource = "coating.nonlinear.areaM2"; }
            else if (o.Has("beamRadiusM")) { double w = o.GetDouble("beamRadiusM", double.NaN); areaSpec = Math.PI * w * w / 2; areaSource = "coating.nonlinear.beamRadiusM"; }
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
                    ce.Notes.Add("coating.nonlinear: no beam size at compile time (no areaM2 / beamRadiusM, element beam, tracked beam or inputBeam): the run needs a carried transverse profile");
            }
            string id = e.Id;
            Tuple<double, string> Area(Pulses.PulseField p)
            {
                if (areaSource != null) return Tuple.Create(areaSpec, areaSource);
                if (elementArea > 0) return Tuple.Create(elementArea, "the element's beam");
                var pr = p?.Profile;
                double ap = pr != null && pr.Basis != null && pr.Data != null ? pr.PeakIntensityAreaM2() : 0;
                if (ap > 0) return Tuple.Create(ap, "the carried transverse profile (peak-intensity area: integral of I dA over the peak intensity)");
                if (fallbackArea > 0) return Tuple.Create(fallbackArea, fallbackSource);
                throw new ModelException("Element '" + id + "' coating.nonlinear needs the beam size to turn power into intensity: give \"areaM2\" or \"beamRadiusM\" in coating.nonlinear, a \"beam\" on the element, an inputBeam, or switch on beam tracking");
            }
            // the cache identity: the nonlinear spec, the layers, the media and the angle (a named coating on two mirrors with different media must not collide)
            string key = o.ToString() + "|" + stack.Description + "|" + string.Join(";", fs.Layers.Select((x, l) => fs.LayerNames[l] + ":" + x.Material.Name + ":" + x.ThicknessM.ToString("R", CultureInfo.InvariantCulture)))
                + "|" + incident.Name + "|" + substrate.Name;
            CoatingNonlinearSegment Make(bool p) => new CoatingNonlinearSegment
            {
                Stack = () => fs, N2 = n2Spec, Carriers = carriers, SelfSteepening = o.GetBool("selfSteepening", true), AoiDeg = aoiRad * 180 / Math.PI, IsP = p,
                Key = key, Area = Area, SinglePolarisationAdvice = "a polariser before the mirror, or a pulse that is s or p polarised at this surface",
            };
            var seg = new CoatingFaceSegment { ElementId = e.Id, S = Make(false), P = Make(true), Basis = basis, CompileKey = (object)c.Run ?? c.Sys, HasCarriers = carriers != null };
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
            double n2Leff = CoatingNonlinearSegment.N2LeffAtCarrier(fs, n2, aoiRad, false, c.Omega0);
            double aC = areaSource != null ? areaSpec : elementArea > 0 ? elementArea : fallbackArea;
            if (aC > 0) seg.BPerWAtCarrier = c.Omega0 / PhysicalConstants.SpeedOfLightMPerS * n2Leff / aC;
            seg.Description = string.Format(CultureInfo.InvariantCulture, "nonlinear coating (Level 1 Kerr{0}{1}), n2 Leff(carrier, s) = {2:G4} m^3/W, before the reflection",
                carriers != null ? ", free carriers " + seg.S.CarrierModel(where) + " in " + carriers["material"].ToJson(false) : "", o.GetBool("selfSteepening", true) ? ", self-steepening" : "", n2Leff);
            ce.Notes.Add("coating.nonlinear: " + seg.Description + (unset.Count > 0 ? "; no n2 for " + string.Join(", ", unset) + " (catalogue n2 is 0: give n2M2PerW)" : "")
                + (Math.Abs(aoiRad) > 0 ? string.Format(CultureInfo.InvariantCulture, "; at the carrier's angle of incidence {0:G4} deg", aoiRad * 180 / Math.PI) : ""));
            ce.FaceSegments.Add(new FaceSegmentSlot { Anchor = surfaceTerm, Segment = seg });
        }
    }
}
