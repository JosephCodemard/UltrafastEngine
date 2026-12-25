// Compiles the "bidirectional" element (Engine/Bidirectional.cs): the medium is resolved exactly as a bulk element's (material,
// overrides, beam), then everything the coupled-mode solver does not model is refused by name.
//
//   static partial class Compiler
//       void CompileBidirectional(Ctx c, SystemElement e, CompiledElement ce)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    public static partial class Compiler
    {
        private static readonly string[] BidirectionalOwnKeys = { "medium", "frontReflectance", "backReflectance", "grating", "counterPulse", "output", "dispersion", "zNodes" };

        private static readonly string[] GratingKeys = { "periodM", "braggWavelengthM", "indexModulation", "chirpMPerM", "apodization", "braggWavelengthProfile" };

        private static BraggGratingSpec ReadGrating(Ctx c, SystemElement e, JsonObject gj, Func<string, ModelException> refuse)
        {
            if (gj == null) throw new JsonException("element '" + e.Id + "': grating must be an object {periodM, braggWavelengthM or braggWavelengthProfile, indexModulation}");
            void Unknown(JsonObject o, string where, string[] known)
            {
                foreach (var kv in o) if (!known.Contains(kv.Key)) c.Out.Warnings.Add("Element '" + e.Id + "': unknown " + where + " key \"" + kv.Key + "\" (" + string.Join(", ", known) + ").");
            }
            double[] Numbers(JsonObject o, string key) => o.Has(key) && o[key].Kind == JsonKind.Array ? o[key].AsArray().Select(x => x.AsDouble()).ToArray() : null;
            Unknown(gj, "grating", GratingKeys);
            var g = new BraggGratingSpec
            {
                PeriodM = gj.GetDouble("periodM", double.NaN),
                BraggWavelengthM = gj.GetDouble("braggWavelengthM", double.NaN),
                IndexModulation = gj.GetDouble("indexModulation", double.NaN),
                ChirpMPerM = gj.GetDouble("chirpMPerM", 0),
            };
            var profile = gj.Has("braggWavelengthProfile") && !gj["braggWavelengthProfile"].IsNull ? gj.GetObject("braggWavelengthProfile") : null;
            if (profile != null)
            {
                Unknown(profile, "grating.braggWavelengthProfile", new[] { "zM", "braggWavelengthM" });
                if (gj.Has("chirpMPerM")) throw refuse("takes grating.chirpMPerM or grating.braggWavelengthProfile, not both.");
                if (!double.IsNaN(g.PeriodM) || !double.IsNaN(g.BraggWavelengthM)) throw refuse("takes grating.braggWavelengthProfile without periodM and braggWavelengthM.");
                g.ProfileZM = Numbers(profile, "zM") ?? new double[0];
                g.ProfileWavelengthM = Numbers(profile, "braggWavelengthM") ?? new double[0];
            }
            else
            {
                if (double.IsNaN(g.PeriodM) == double.IsNaN(g.BraggWavelengthM)) throw refuse("needs one of grating.periodM and grating.braggWavelengthM.");
                if (!(double.IsNaN(g.PeriodM) ? g.BraggWavelengthM > 0 : g.PeriodM > 0)) throw refuse("needs a positive grating period.");
            }
            if (double.IsNaN(g.IndexModulation)) throw refuse("needs grating.indexModulation (the amplitude dn of n(z) = n + dn cos(2 pi z / period)).");
            if (gj.Has("apodization") && !gj["apodization"].IsNull)
            {
                if (gj["apodization"].Kind == JsonKind.String) g.Apodisation = gj["apodization"].AsString();
                else
                {
                    var a = gj.GetObject("apodization");
                    if (a == null) throw refuse("needs grating.apodization as a name or an object {kind, ...}.");
                    Unknown(a, "grating.apodization", new[] { "kind", "fwhmM", "flatFraction", "zM", "values" });
                    g.Apodisation = a.Has("kind") ? a["kind"].AsString() : "";
                    g.FwhmM = a.GetDouble("fwhmM", double.NaN);
                    g.FlatFraction = a.GetDouble("flatFraction", 0);
                    g.TableZM = Numbers(a, "zM");
                    g.TableValues = Numbers(a, "values");
                }
            }
            return g;
        }

        private static void CompileBidirectional(Ctx c, SystemElement e, CompiledElement ce)
        {
            string who = "element '" + e.Id + "': the bidirectional element ";
            ModelException Refuse(string what) => new ModelException(who + what);
            if (c.Run.Pulse.IsCw) throw Refuse("needs a pulsed source (shape cw is a single line).");
            if (string.Equals(c.Run.Physics.FieldMode, "carrier", StringComparison.OrdinalIgnoreCase))
                throw Refuse("is an envelope model; physics.fieldMode \"carrier\" is not supported (use \"envelope\" or \"auto\").");
            foreach (var key in new[] { "transverse", "indexProfile", "absorptionProfile", "n2Scale" })
                if (e.Json.Has(key)) throw Refuse("is a 1-D model; remove \"" + key + "\".");
            foreach (var key in new[] { "faces", "wedgeDeg", "ghosts" })
                if (e.Json.Has(key)) throw Refuse("takes its end faces from frontReflectance / backReflectance and medium; remove \"" + key + "\".");

            // the medium as a bulk element would see it
            var j = new JsonObject();
            foreach (var kv in e.Json) if (!BidirectionalOwnKeys.Contains(kv.Key) && kv.Key != "type") j.Set(kv.Key, kv.Value);
            j.Set("type", "bulk");
            var inner = new SystemElement { Id = e.Id, Type = "bulk", Label = e.Label, Json = j, Surfaces = e.Surfaces };
            var tmp = new CompiledElement { Source = inner, Id = e.Id, Type = "bulk", Label = ce.Label, BeamIn = ce.BeamIn };
            CompileBulk(c, inner, tmp, false);
            ce.Notes.AddRange(tmp.Notes);

            if (tmp.Active != null) throw Refuse("is a 1-D model; a transverse (spatial) model applies to this element (physics.transverse or an override). Set \"transverse\" off for it, or use a bulk element.");
            var seg = tmp.Nonlinear;
            var terms = seg != null ? seg.Background : tmp.Pre;
            var lossy = terms.FirstOrDefault(t => !(t is BulkTerm));
            if (lossy != null) throw Refuse("is lossless and takes the material's index only; this element also has \"" + lossy.Description + "\" (material absorption, traced data or a tilt), which it does not model.");
            var med = seg?.Medium;
            if (med != null)
            {
                bool ramanOff = e.Json.TryGet("raman", out var r) && r.Kind == JsonKind.Bool && !r.AsBool();
                if (!ramanOff && (med.EffectiveRamanFraction > 0 || med.Rotational != null))
                    throw Refuse("has no Raman response (instantaneous Kerr only), but material " + tmp.InsideMaterial.Name + " has one; set \"raman\": false on the element (or physics.raman false) to take all of n2 as instantaneous.");
                if (med.ExtraResponses.Count > 0)
                    throw Refuse("takes the instantaneous Kerr response only; this element also has " + string.Join(", ", med.ExtraResponses.Select(x => x.Description))
                        + ". Photo-ionisation and plasma (ionization), chi(2) and other time responses, populations and time-varying indices are not supported; switch them off for this element, or use a bulk element.");
                if (med.ReplaceKerr) throw Refuse("does not take a replaced Kerr term (replaceKerr).");
                if (med.HasHigherOrderKerr) throw Refuse("takes n2 only; remove n4M4PerW2, n6M6PerW3 and kerrSaturationIntensityWPerM2.");
                if (med.HasKerrSpectrum) throw Refuse("takes a constant n2; remove n2Spectrum.");
                if (med.KerrAnisotropy != 0) throw Refuse("is scalar; set kerrAnisotropy to 0 (a cubic-crystal Kerr response couples the polarisations).");
                if (med.AreaRatio != null) throw Refuse("is a 1-D model with a uniform medium; remove the position-dependent properties.");
                if (seg.KerrLens != null) throw Refuse("has no Kerr lens; set kerrLens \"off\".");
                if (med.EnableSelfSteepening) ce.Notes.Add("self-steepening is not applied in the bidirectional element");
            }

            var m = tmp.InsideMaterial;
            var el = new BidirectionalElement { Index = m.IndexAt, LengthM = tmp.LengthM };
            if (!(el.LengthM > 0)) throw Refuse("needs a positive lengthM.");
            if (med != null) { el.N2 = med.N2; el.EffectiveAreaM2 = seg.Beam.EffectiveArea(0); }
            var outside = GetMaterial(c, Str(c, e, "medium", "Air"));
            el.OutsideIndex = outside.IndexAt(c.Omega0);
            el.FrontReflectance = Num(c, e, "frontReflectance", double.NaN);
            el.BackReflectance = Num(c, e, "backReflectance", double.NaN);
            foreach (var (name, value) in new[] { ("frontReflectance", el.FrontReflectance), ("backReflectance", el.BackReflectance) })
                if (!double.IsNaN(value) && !(value >= 0 && value < 1)) throw Refuse("needs " + name + " between 0 and 1 (1 excluded: no light would enter).");

            if (e.Json.Has("grating") && !e.Json["grating"].IsNull)
            {
                el.Grating = ReadGrating(c, e, e.Json.GetObject("grating"), Refuse);
                try { new BraggProfile(el.Grating, m.IndexAt, c.Omega0, el.LengthM); }
                catch (ArgumentException ex) { throw Refuse("has a grating it cannot build: " + ex.Message + "."); }
            }

            var cp = e.Json.GetObject("counterPulse");
            if (cp != null)
            {
                el.Counter = Pulses.PulseSpec.FromJson(cp, c.Sys.BaseDirectory ?? c.Run.BaseDirectory, "element " + e.Id + ".counterPulse");
                if (double.IsNaN(el.Counter.CenterWavelengthM) && el.Counter.SpectrumWavelengthsM == null)
                    el.Counter.CenterWavelengthM = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / c.Omega0;
                el.CounterDelayS = el.Counter.DelayS; el.Counter.DelayS = 0;   // the solver places the pulse; built undelayed it cannot leave the window
                if (el.Counter.IsCw || el.Counter.SecondColour != null || el.Counter.Noise != null || el.Counter.Pedestal.Count > 0)
                    throw Refuse("takes a plain pulse as counterPulse (no cw, secondColour, noise or pedestal).");
                if (double.IsNaN(el.Counter.EnergyJ) && double.IsNaN(el.Counter.AveragePowerW) && double.IsNaN(el.Counter.PeakPowerW))
                    throw Refuse("needs the energy of counterPulse (energyJ).");
            }

            string output = Str(c, e, "output", "transmitted");
            if (output != "transmitted" && output != "reflected") throw new JsonException("element '" + e.Id + "': output must be \"transmitted\" or \"reflected\".");
            el.ReflectedOutput = output == "reflected";

            string dispersion = Str(c, e, "dispersion", "none");
            if (dispersion != "none" && dispersion != "full") throw new JsonException("element '" + e.Id + "': dispersion must be \"none\" or \"full\".");
            el.Dispersive = dispersion == "full";
            if (e.Json.Has("zNodes"))
            {
                double z = Num(c, e, "zNodes", 0);
                if (!el.Dispersive) throw Refuse("takes zNodes only with dispersion \"full\"; remove \"zNodes\".");
                if (!(z >= 2 && z <= 1e8 && z == Math.Floor(z) && z % 2 == 0)) throw Refuse("needs an even zNodes of 2 or more.");
                el.ZNodes = (int)z;
            }
            if (el.Dispersive)
            {
                el.IndexArray = m.Index.Evaluate;
                if (m.Index is Models.ISmoothIndex si) el.SmoothIndex = w => { var v = new double[1]; si.Smooth.Evaluate(new[] { w }, v); return v[0]; };
                el.OutsideIndexAt = outside.IndexAt;
                // the planner sizes the window for the stretching by the medium's own dispersion
                ce.ProgrammedGddS2 = Math.Abs(BidirectionalElement.Beta2(el.SmoothIndex ?? el.Index, c.Omega0) * el.LengthM);
            }

            ce.LengthM = el.ReflectedOutput ? 0 : el.LengthM;
            ce.InsideMaterial = m;
            ce.TrackingIndex = m.IndexAt(c.Omega0);
            ce.Active = el;
            ce.Notes.Add(BidirectionalElement.CpuNote);

            // room in the time window: echoes between the faces, the grating's ringing, the counter pulse
            double index = m.IndexAt(c.Omega0), transit = el.LengthM / BidirectionalElement.GroupVelocity(el.Index, c.Omega0);
            double fresnel = Math.Pow((index - el.OutsideIndex) / (index + el.OutsideIndex), 2);
            double rr = (double.IsNaN(el.FrontReflectance) ? fresnel : el.FrontReflectance) * (double.IsNaN(el.BackReflectance) ? fresnel : el.BackReflectance);
            double level = rr;
            for (int k = 1; k <= BidirectionalElement.MaxRoundTrips && level > c.Run.Grid.SatelliteLevel; k++, level *= rr) ce.Satellites.Add((2 * k * transit, level));
            if (el.HasGrating) ce.Satellites.Add((2 * transit, 1));
            // the counter pulse: in the reflected port its transmitted part leaves the front at delayS + the transit; in the transmitted port
            // (whose frame takes out one transit) its echo off the back face leaves at delayS - the transit
            if (el.Counter != null) ce.Satellites.Add((el.ReflectedOutput ? Math.Abs(el.CounterDelayS) + transit : Math.Abs(el.CounterDelayS - transit), 1));
            c.Out.Provenance.Record("element:" + e.Id, "bidirectional", el.Description, ModelSource.SystemData, "system file");
        }
    }
}
