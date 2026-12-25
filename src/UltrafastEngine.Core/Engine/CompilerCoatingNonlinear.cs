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
            var popRules = LayerPopulationRules(c, e, coatingJson, keyPath);
            bool hasPops = popRules.Count > 0;
            bool timeOnly = !coatingJson.Has("nonlinear");
            // populations need the intensity, so the beam size (a nominal area is for the time-varying index, which does not)
            var nl = !timeOnly ? coatingJson["nonlinear"] : hasPops ? new JsonObject().Set("n2M2PerW", 0.0) : new JsonObject().Set("n2M2PerW", 0.0).Set("areaM2", 1.0);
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
            var raman = o.GetObject("raman");
            if (o.Has("raman") && raman == null) throw new JsonException(where + ".raman must be an object by layer or material name, each a delayed-response model {kind, fraction}.");
            var mpaSpec = o.GetObject("multiphotonAbsorption");
            if (o.Has("multiphotonAbsorption") && mpaSpec == null) throw new JsonException(where + ".multiphotonAbsorption must be an object {material, order, betaK}.");
            var n4Spec = o.Has("n4M4PerW2") ? o["n4M4PerW2"] : null;
            var n4 = n4Spec == null ? null : CoatingFilmLaws.LayerValues(fs, n4Spec, where + ".n4M4PerW2");
            bool noN4 = n4 == null || n4.All(v => v == 0);
            CoatingChi2Spec chi2 = null;
            if (o.Has("chi2"))
            {
                var co = o.GetObject("chi2") ?? throw new JsonException(where + ".chi2 must be an object {layers, interfaces, secondHarmonic}.");
                chi2 = CoatingChi2Spec.FromJson(co, fs.LayerNames, matNames, where + ".chi2");
                if (chi2.IsZero) chi2 = null;
                else
                {
                    if (transmission) throw new JsonException(where + ": chi2 on a face in transmission is not modelled; put the coating on a mirror or on an interface with mode \"reflect\".");
                    if (surfaceTerm == null) throw new JsonException(where + ": chi2 is modelled on a mirror or an interface in reflection, not on this element's internal passes.");
                    if (string.Equals(c.Run.Physics.Polarization, "scalar", StringComparison.OrdinalIgnoreCase))
                        throw new JsonException(where + ": chi2 of a coating needs physics.polarization \"jones\" (the second harmonic's polarisation follows the C-infinity-v selection rules); use fidelity \"full\"");
                    if (!chi2.ByProduct && e.Json.TryGet("next", out var next) && next.Kind == JsonKind.Object && next.AsObject().Keys.Any(k => string.Equals(k, "sh", StringComparison.OrdinalIgnoreCase)))
                        throw new JsonException(where + ".chi2: the port \"sh\" exists only with secondHarmonic \"byproduct\"; with \"mainField\" (the default) the reflected second harmonic stays in the main beam (port \"out\").");
                }
            }
            var thermalSpec = o.GetObject("thermal");
            if (o.Has("thermal") && thermalSpec == null) throw new JsonException(where + ".thermal must be an object {substrateConductivityWPerMK, dnDTPerK, filmConductivityWPerMK, extraAbsorbedPowerW, bulge, ...}.");
            CoatingThermalSegment thermal = null;
            if (thermalSpec != null)
            {
                if (transmission || surfaceTerm == null) throw new JsonException(where + ".thermal: modelled on a mirror or an interface in reflection, not on a face in transmission.");
                var used = new List<(string Material, CatalogueQuantity Q)>();
                var data = CoatingThermalData.Resolve(fs, thermalSpec, where + ".thermal", (mat, q, v) => used.Add((mat, q)));
                foreach (var u in used) c.Out.Provenance.UseCatalogue("element:" + e.Id, u.Q.Name, u.Q, u.Material, ce.Notes);
                bool bulge = thermalSpec.GetBool("bulge", data.HasBulgeData);
                if (bulge && !data.HasBulgeData)
                    throw new JsonException(where + ".thermal.bulge needs substrateThermalExpansionPerK and substratePoissonRatio (the catalogue has none for \"" + substrate.Name + "\")");
                thermal = new CoatingThermalSegment { Stack = fs, Data = data, ThetaRad = aoiRad, ExtraAbsorbedPowerW = thermalSpec.GetDouble("extraAbsorbedPowerW", 0), Bulge = bulge };
                var noDn = fs.LayerNames.Where((_, l) => double.IsNaN(data.DnDTPerK[l])).Distinct().ToList();
                ce.Notes.Add(keyNl + ".thermal: steady temperature on a half-space substrate, coating absorption only (the nonlinear absorption of the same pulse is not fed back)"
                    + (noDn.Count > 0 ? "; no dn/dT for layer(s) " + string.Join(", ", noDn) + " (0 used)" : "") + (bulge ? "" : "; no thermoelastic bulge"));
            }
            bool noKerr = n2.All(v => v == 0) && noN4 && carriers == null && mpaSpec == null && !tvLayers && !hasPops;
            if (noKerr && chi2 == null && thermal == null)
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
            if (timeOnly && !hasPops) { areaSpec = 1.0; areaSource = "a nominal 1 m^2 (the time-varying layer index needs no intensity)"; }
            else if (o.Has("areaM2")) { areaSpec = o.GetDouble("areaM2", double.NaN); areaSource = keyNl + ".areaM2"; }
            else if (o.Has("beamRadiusM")) { double w = o.GetDouble("beamRadiusM", double.NaN); areaSpec = Math.PI * w * w / 2; areaSource = keyNl + ".beamRadiusM"; }
            if (areaSource != null && !(areaSpec > 0)) throw new JsonException(where + ": areaM2 / beamRadiusM must be > 0.");
            // the area when nothing is given on the coating: the element's beam, else (at run time) a carried profile, else the tracked beam or inputBeam
            double elementArea = double.NaN, fallbackArea = double.NaN; string fallbackSource = null;
            if (areaSource == null)
            {
                var bspec = Model(c, e, "beam", out _);
                if (bspec != null) elementArea = c.Reg.Create<IBeamModel>("beam", ModelSpec.WithGaussianBeamDefaults(bspec, c.Omega0, null, () => c.Out.InputPeakPowerW)).EffectiveArea(0);
                var tracked = TrackedBeam(c, 1.0);
                if (tracked != null) { fallbackArea = tracked.EffectiveArea(0); fallbackSource = "the tracked Gaussian beam"; }
                else
                {
                    var ib = c.Out.InputBeam;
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
            string perturbationExtra = null;
            List<CoatingPopulation> pops = null, coupledPops = null;
            if (hasPops)
            {
                if (transmission) throw new ModelException(where + ": a population in a coating layer acts in reflection only at Level 1.5 (a mirror, or an interface with mode \"reflect\"); this is a face in transmission. Remove the population rule or use a mirror.");
                if (carriers != null && string.Equals(carriers.GetString("model", null), "level1", StringComparison.OrdinalIgnoreCase))
                    throw new ModelException(where + ": a population in a coating layer needs Level 1.5 (the time-resolved field of each depth); Level 1 (carriers.model \"level1\") has the carrier standing wave only. Set carriers.model \"level1.5\", or leave carriers.model out.");
                var allPops = CompileLayerPopulations(c, e, ce, popRules, fs, matNames, keyPath, where, carriers != null);
                pops = allPops.Where(p => !p.Response.Model.CouplesToPlasma).ToList();
                coupledPops = allPops.Where(p => p.Response.Model.CouplesToPlasma).ToList();
                perturbationExtra = string.Join("|", popRules.Select(r => r.Origin + ":" + (r.Model?.Json.ToString() ?? "") + ":" + r.Layer));
            }
            CoatingNonlinearSegment Make(bool p) => new CoatingNonlinearSegment
            {
                Populations = pops, CoupledPopulations = coupledPops,
                Stack = () => fs, N2 = n2Spec, Carriers = carriers, SelfSteepening = o.GetBool("selfSteepening", true), AoiDeg = aoiRad * 180 / Math.PI, IsP = p,
                Key = key, Perturbation = perturbation + perturbationExtra, Area = Area, Transmission = transmission, TimeOnly = timeOnly || (hasPops && n2.All(v => v == 0) && noN4 && carriers == null && mpaSpec == null),
                N4 = n4Spec, Raman = raman, MultiphotonAbsorption = mpaSpec,
                DelayedModel = x => c.Reg.Create<IDelayedResponse>("delayedResponse", ModelSpec.FromJson(x, ModelSource.SystemData, where + ".raman")),
                SinglePolarisationAdvice = transmission ? "a polariser before the element, or a pulse that is s or p polarised at this face" : "a polariser before the mirror, or a pulse that is s or p polarised at this surface",
            };
            var seg = new CoatingFaceSegment { ElementId = e.Id, S = Make(false), P = Make(true), Basis = basis, CompileKey = (object)c.Run ?? c.Sys, HasCarriers = carriers != null || mpaSpec != null, Chi2 = chi2, Chi2Only = chi2 != null && noKerr, Thermal = thermal, ThermalOnly = thermal != null && chi2 == null && noKerr, KeyPath = timeOnly ? keyPath : keyNl, Transmission = transmission };
            // compile-time checks of what the run would refuse
            if (carriers != null)
            {
                if (!carriers.Has("material")) throw new JsonException(where + ": \"carriers\" needs \"material\" (the layers where the carriers are made: a layer name, a material name or catalogue alias, or a layer index). " + FilmLayerSelector.Describe(fs.LayerNames, matNames) + ".");
                FilmLayerSelector.Select(fs.LayerNames, matNames, carriers["material"], where, "carriers.material");
                CoatingNonlinearSegment.CarrierOrder(carriers, where);
                string model = seg.S.CarrierModel(where);
                if (model == "level1" && carriers.Has("collisionTimeS") && carriers["collisionTimeS"].Kind == JsonKind.Object)
                    throw new JsonException(where + ": carriers.collisionTimeS per layer or material (an object) needs carriers.model \"level1.5\"; Level 1 has one collision time: give a number");
                seg.S.CheckRate(where);
                if (!carriers.Has("sigmaK") && !string.Equals(carriers.GetString("rate", null), "keldysh", StringComparison.OrdinalIgnoreCase))
                    throw new JsonException(where + ".carriers: needs \"sigmaK\" (K-photon cross-section per neutral, (m^2/W)^K / s)");
            }
            // the film laws parse at compile time (layer names, orders, fractions)
            if (raman != null || n4Spec != null) seg.S.Laws(where);
            if (mpaSpec != null) { CoatingFilmLaws.Multiphoton(fs, mpaSpec, where + ".multiphotonAbsorption"); seg.S.CarrierModel(where); }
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
            if (chi2 != null)
            {
                string shText = chi2.ByProduct
                    ? "second harmonic of the layers and interfaces (chi2, undepleted first order), as by-products \"sh\" (with the reflected beam) and \"shBack\" (into the substrate)"
                    : "second harmonic of the layers and interfaces (chi2, undepleted first order): the reflected one joins the main beam at 2 omega0, the one into the substrate is the by-product \"shBack\"";
                seg.Description = seg.Chi2Only ? shText : seg.Description + "; " + shText;
                if (chi2.ByProduct && c.Sys != null && c.Out.Graph?.IsBranched != true) ce.Notes.Add(keyNl + ".chi2: the second harmonic is recorded as " + e.Id + "#sh and " + e.Id + "#shBack; later elements of a Sequential system do not act on it (link the ports \"sh\" / \"shBack\" in a Branched system)");
            }
            if (thermal != null)
            {
                const string thermalText = "static heating of the mirror (dn/dT and thermoelastic bulge at the average power)";
                seg.Description = seg.ThermalOnly ? thermalText : seg.Description + "; " + thermalText;
            }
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

        /// <summary>The population rules (override property "population" with "layer") of the coating at <paramref name="key"/> of element <paramref name="e"/>:
        /// rules on the element, its type or the coating's name; a rule with "face" only on that face. In the order of their source and position.</summary>
        private static List<OverrideRule> LayerPopulationRules(Ctx c, SystemElement e, JsonObject co, string key)
        {
            string k = (key ?? "").ToLowerInvariant();
            string face = k.Contains("front") ? "front" : k.Contains("back") ? "back" : null;
            var rules = c.Ov.FindLayerRules("element", e.Id, e.Type, face);
            string name = co?.GetString("name", null);
            if (name != null) rules.AddRange(c.Ov.FindLayerRules("coating", name, null, face).Where(r => !rules.Contains(r)));
            return rules.Where(LayerPerturbation.IsPopulation).ToList();
        }

        /// <summary>The populations of the coating's layers (Physics/CoatingPopulationResponse.cs): layers selected like a layer rule's, one response each;
        /// warns once per rule ("User override active") and records the provenance. State names and labels are unique within the coating.</summary>
        private static List<CoatingPopulation> CompileLayerPopulations(Ctx c, SystemElement e, CompiledElement ce, List<OverrideRule> rules, FilmStack fs, List<string> matNames, string keyPath, string where, bool hasCarriers)
        {
            string Fingerprint(string name)
            {
                var spec = (c.Run.Signals ?? new List<SignalSpec>()).LastOrDefault(x => x.Name == name) ?? c.Sys.Signals.LastOrDefault(x => x.Name == name);
                return spec != null ? spec.Fingerprint() : name;
            }
            var list = new List<CoatingPopulation>();
            var stateNames = new HashSet<string>(StringComparer.Ordinal); var labels = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in rules)
            {
                var model = PopulationModel.Create(r, c.Reg, Fingerprint);
                if (model.Persist) throw new ModelException(model.Origin + ": persist is not available for a population in a coating layer (its states reset at every reflection). Remove persist, or put the population on a bulk element.");
                if (model.CouplesToPlasma && !hasCarriers)
                    throw new ModelException(model.Origin + ": population \"" + model.Label + "\" couples to the plasma (\"couplesTo\": \"plasma\") but " + where + " has no free carriers to couple to. Add \"carriers\" (material, order, sigmaK, ...) to the coating's nonlinear block, or remove couplesTo (the population then runs on the local intensity alone).");
                if (!labels.Add(model.Label)) throw new ModelException(model.Origin + ": " + where + " already has a population labelled \"" + model.Label + "\"; give each population its own \"label\".");
                foreach (var sn in model.StateNames)
                    if (!stateNames.Add(sn)) throw new ModelException(model.Origin + ": state \"" + sn + "\" is already a state of another population of " + where + "; state names must be unique within a coating.");
                var layers = FilmLayerSelector.Select(fs.LayerNames, matNames, r.Layer, where, "population layer");
                if (!layers.Any(b => b)) throw new ModelException(model.Origin + ": the population's layer selects no layer. " + FilmLayerSelector.Describe(fs.LayerNames, matNames));
                int first = Array.IndexOf(layers, true);
                var resp = new PopulationResponse(model, fs.Layers[first].Material.IndexAt(c.Omega0)) { KeyByDepth = true };
                list.Add(new CoatingPopulation { Response = resp, Layers = layers });
                WarnModifier(c, r, "element " + e.Id + " " + keyPath, model.Description);
                c.Out.Provenance.Record("element:" + e.Id, keyPath + ".population", model.Description, r.Source, r.Origin);
                if (model.CouplesToPlasma)
                    ce.Notes.Add(keyPath + ".population " + model.Label + ": coupled to the free carriers of layer(s) " + string.Join(", ", Enumerable.Range(0, layers.Length).Where(l => layers[l]).Select(l => fs.LayerNames[l])) + " (Level 1.5: the carriers' rate equation and the states are integrated together with classical RK4 at every depth sample, driven by that depth's linear intensity; they act at the carrier like the Drude term and reset at every reflection)");
                else
                ce.Notes.Add(keyPath + ".population " + model.Label + ": in layer(s) " + string.Join(", ", Enumerable.Range(0, layers.Length).Where(l => layers[l]).Select(l => fs.LayerNames[l])) + " at Level 1.5 (one state vector per depth sample, driven by that depth's linear intensity; the states are integrated with classical RK4 and reset at every reflection; " + resp.DeviceReason + ")");
            }
            return list;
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
                if ((kv.Key == "n2M2PerW" || kv.Key == "n4M4PerW2" || kv.Key == "raman") && kv.Value.Kind == JsonKind.Object)
                {
                    var m = new JsonObject();
                    foreach (var k in kv.Value.AsObject()) m.Set(IsIndex(k.Key, out int i) ? (count - 1 - i).ToString(CultureInfo.InvariantCulture) : k.Key, k.Value);
                    r.Set(kv.Key, m);
                }
                else if ((kv.Key == "carriers" || kv.Key == "multiphotonAbsorption") && kv.Value.Kind == JsonKind.Object)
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
