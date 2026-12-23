// CompilerThz.cs -- decides what every element does to a carried THz field (physics.carryThz; Engine/ThzLedger.cs).
//
//   partial class Compiler
//     void CompileThz(Ctx c)   after the field mode of every element is known: sets CompiledElement.Thz; refuses spatial models.
//
// Reference: docs/reference/thz.md#carrying-the-thz-to-later-elements.
using System;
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
        private const string ThzBlockedNote = "the THz stops here: set thz \"pass\" (a metal mirror) or a powerTransmission on this element";

        private static void CompileThz(Ctx c)
        {
            var on = c.Out.Elements.Where(x => x.Enabled).ToList();
            if (!c.Run.Physics.CarryThz)
            {
                foreach (var ce in on.Where(x => x.Source != null && HasKey(c, x.Source, "thz")))
                    c.Out.Notes.Add("element " + ce.Id + ": the thz key acts only with physics.carryThz true");
                return;
            }
            bool spatial = (c.Run.Physics.Transverse != null && Transverse.TransverseSpec.FromJson(c.Run.Physics.Transverse).IsSpatial && on.Any(x => x.Active is Transverse.SpatialBulkElement))
                || on.Any(x => x.Active is Transverse.SpatialBulkElement);
            if (spatial)
                throw new ModelException("physics.carryThz: the carried THz field is 1-D; spatial models are envelope models. Remove \"transverse\", or set carryThz false.");
            bool anySplit = on.Any(x => x.Nonlinear != null && x.Nonlinear.CarrierResolved && x.Nonlinear.ThzSplitRad > 0);
            if (!anySplit) c.Out.Notes.Add("physics.carryThz: nothing to carry (no carrier-resolved element has a THz split)");
            foreach (var ce in on) ce.Thz = ThzActionOf(c, ce);
        }

        private static ThzAction ThzActionOf(Ctx c, CompiledElement ce)
        {
            var e = ce.Source;
            bool carrier = ce.Nonlinear != null && ce.Nonlinear.CarrierResolved;
            var given = e == null ? null : Find(c, e, "thz");
            var key = given != null ? given.RawValue : e?.Json["thz"];
            if (key != null && !key.IsNull)
            {
                if (carrier)
                    throw new ModelException("element '" + ce.Id + "': \"thz\" says how an element that does not propagate the THz treats it; this carrier-resolved element propagates the field itself. Remove \"thz\".");
                return StatedThz(c, ce, key);
            }
            if (ce.Type.Equals("probe", StringComparison.OrdinalIgnoreCase) || ce.Type.Equals("marker", StringComparison.OrdinalIgnoreCase)) return new ThzAction { Kind = "pass" };

            var a = new ThzAction { Kind = carrier ? "inject" : "medium", Material = carrier ? ce.Nonlinear.Material : ce.ThzMaterial, LengthM = ce.LengthM };
            string why = ThzFaces(ce, a);
            if (carrier)
            {
                if (why != null) a.Note = why + "; the THz crosses this element's faces unchanged";
                return a;
            }
            string type = ce.Type.ToLowerInvariant();
            bool bulk = type == "bulk" || type == "medium" || type == "gap" || type == "plate" || type == "window";
            var m = ce.ThzMaterial;
            if (!bulk || ce.Active != null || m == null) return Block("this element has no THz description; " + ThzBlockedNote);
            if (why != null) return Block(why + "; " + ThzBlockedNote);
            if (m.IsGas)
            {
                double um = m.Used.TryGetValue("index", out var q) && q.Has("validRangeUm") ? q.Array("validRangeUm")[1] : 1.69;
                a.GasOmega = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (um * 1e-6);
                a.Note = "THz in " + m.Name + ": the index of the gas model at " + um.ToString("G3", System.Globalization.CultureInfo.InvariantCulture) + " um is used at every THz frequency, without absorption (the THz lines of water vapour and other molecules are not modelled)";
            }
            else if (!(m.Index is ConstantIndex || m.Index is LorentzOscillatorIndex || m.Index is SplitIndex))
                return Block("the index of " + m.Name + " is not stated for the THz (a split, lorentzOscillators, thzCatalogue or constant index is); " + ThzBlockedNote);
            if (ce.Nonlinear != null) a.Note = "the THz does not interact with the pulse in the envelope model: it crosses this element linearly" + (a.Note != null ? "; " + a.Note : "");
            if (m.Attenuation != null && !ReferenceEquals(m.Attenuation, m.Index))
                a.Note = (a.Note != null ? a.Note + "; " : "") + "the material's separate attenuation is for the optical band and is not applied to the THz";
            return a;
        }

        private static ThzAction Block(string note) => new ThzAction { Kind = "block", Note = note };

        /// <summary>Sets the bare Fresnel faces the THz crosses; returns why the faces have no THz description (null: they do).</summary>
        private static string ThzFaces(CompiledElement ce, ThzAction a)
        {
            var f = ce.Faces;
            if (f == null) return null;
            if (f.Tilted || (ce.Surface != null && ce.Surface.AoiRad != 0)) return "tilted faces are not modelled for the THz";
            if (f.Front.Coating != null || f.Back.Coating != null) return "coating layers have no THz data";
            a.FrontFace = f.Front.Acts; a.BackFace = f.Back.Acts;
            return null;
        }

        private static ThzAction StatedThz(Ctx c, CompiledElement ce, JsonValue key)
        {
            const string use = "\"thz\" is \"block\", \"pass\", {\"powerTransmission\": T, \"phaseRad\": phi} or {\"filter\": <filter model>}";
            string where = "element '" + ce.Id + "': ";
            if (key.Kind == JsonKind.String)
            {
                switch (key.AsString())
                {
                    case "block": return new ThzAction { Kind = "block" };
                    case "pass": return new ThzAction { Kind = "pass" };
                }
                throw new ModelException(where + use + " (got \"" + key.AsString() + "\").");
            }
            if (key.Kind != JsonKind.Object) throw new ModelException(where + use + ".");
            var o = key.AsObject();
            foreach (var kv in o)
                if (kv.Key != "powerTransmission" && kv.Key != "phaseRad" && kv.Key != "filter") throw new ModelException(where + use + " (unknown key \"" + kv.Key + "\").");
            if (o.Has("filter"))
            {
                if (o.Has("powerTransmission") || o.Has("phaseRad")) throw new ModelException(where + "\"thz\" takes a filter or powerTransmission / phaseRad, not both.");
                var spec = ModelSpec.FromJson(o["filter"], ModelSource.SystemData, where + "thz.filter");
                var f = c.Reg.Create<ISpectralFilter>("filter", spec);
                if (f is Physics.ExpressionFilter ef) ef.Omega0 = c.Omega0;
                return new ThzAction { Kind = "filter", Filter = f };
            }
            double t = o.GetDouble("powerTransmission", double.NaN);
            if (!(t >= 0 && t <= 1)) throw new ModelException(where + "thz.powerTransmission must be a number in [0, 1].");
            return new ThzAction { Kind = "transmission", PowerTransmission = t, PhaseRad = o.GetDouble("phaseRad", 0) };
        }
    }
}
