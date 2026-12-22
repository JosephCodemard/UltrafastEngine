// CoatingChi2.cs -- the second-order susceptibility of a coating: films and interfaces of C-infinity-v symmetry, the axis along the surface normal
// (z from the incident medium into the substrate): P_z / eps0 = chi_zxx (E_x^2 + E_y^2) + chi_zzz E_z^2, P_x / eps0 = 2 chi_xzx E_x E_z,
// P_y / eps0 = 2 chi_xzx E_y E_z. An amorphous film has no bulk chi2: a layer needs the stated symmetry.
//
// Main classes
//   CoatingChi2Spec  LayerZzz / LayerZxx / LayerXzx (m/V per layer), Sheets (interface Index, m^2/V, side of E_z), ByProduct;
//                    static FromJson(JsonObject, layerNames, materialNames, where); IsZero.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    /// <summary>The surface chi2 of one interface: between layer Index - 1 and layer Index (0: the top surface), E_z taken on the named side.</summary>
    public sealed class CoatingChi2Sheet
    {
        public int Index;
        public double Zzz, Zxx, Xzx;   // m^2/V
        public bool SubstrateSide;
    }

    public sealed class CoatingChi2Spec
    {
        public double[] LayerZzz, LayerZxx, LayerXzx;   // m/V
        public List<CoatingChi2Sheet> Sheets = new List<CoatingChi2Sheet>();
        public bool ByProduct;

        public bool HasLayers => LayerZzz.Concat(LayerZxx).Concat(LayerXzx).Any(x => x != 0);
        public bool IsZero => !HasLayers && Sheets.All(s => s.Zzz == 0 && s.Zxx == 0 && s.Xzx == 0);

        public static CoatingChi2Spec FromJson(JsonObject o, IList<string> layerNames, IList<string> materials, string where)
        {
            int n = layerNames.Count;
            var spec = new CoatingChi2Spec { LayerZzz = new double[n], LayerZxx = new double[n], LayerXzx = new double[n] };
            foreach (var k in o.Keys)
                if (k != "layers" && k != "interfaces" && k != "secondHarmonic") throw new JsonException(where + ": unknown key \"" + k + "\" (layers, interfaces, secondHarmonic)");
            string mode = o.GetString("secondHarmonic", "mainField");
            if (mode != "mainField" && mode != "byproduct") throw new JsonException(where + ".secondHarmonic must be \"mainField\" or \"byproduct\"");
            spec.ByProduct = mode == "byproduct";
            var map = o.GetObject("layers");
            if (map != null)
            {
                foreach (var k in map.Keys)
                    if (FilmLayerSelector.SelectKey(layerNames, materials, k) == null)
                        throw new JsonException(where + ".layers: \"" + k + "\" names no layer of the coating. " + FilmLayerSelector.Describe(layerNames, materials) + ".");
                for (int l = 0; l < n; l++)
                {
                    string key = FilmLayerSelector.FindKey(layerNames, materials, l, map.Keys);
                    if (key == null) continue;
                    var e = map.GetObject(key) ?? throw new JsonException(where + ".layers." + key + " must be {symmetry, zzzMPerV, zxxMPerV, xzxMPerV}");
                    string sym = e.GetString("symmetry", null);
                    if (sym == null)
                        throw new JsonException(where + ": an amorphous film has no bulk chi2 (centrosymmetric); give chi2.layers." + key + ".symmetry \"cinfv\" for a poled or textured film, or chi2.interfaces for the surface term");
                    if (!string.Equals(sym, "cinfv", StringComparison.OrdinalIgnoreCase))
                        throw new JsonException(where + ": chi2 symmetry \"" + sym + "\" is not modelled for a film; give \"cinfv\" (axis along the normal), or model a crystalline layer as a crystal element");
                    spec.LayerZzz[l] = e.GetDouble("zzzMPerV", 0); spec.LayerZxx[l] = e.GetDouble("zxxMPerV", 0); spec.LayerXzx[l] = e.GetDouble("xzxMPerV", 0);
                }
            }
            if (o.Has("interfaces"))
                foreach (var v in o["interfaces"].AsArray())
                {
                    var e = v.AsObject();
                    if (!e.Has("index")) throw new JsonException(where + ".interfaces: each entry needs \"index\" (between layer index - 1 and index; 0 is the top surface)");
                    double i = e.GetDouble("index", -1);
                    if (i != Math.Floor(i) || i < 0 || i > n) throw new JsonException(where + ".interfaces: index must be a whole number from 0 to " + n);
                    string side = e.GetString("side", "incident");
                    if (side != "incident" && side != "substrate") throw new JsonException(where + ".interfaces: side must be \"incident\" or \"substrate\"");
                    spec.Sheets.Add(new CoatingChi2Sheet { Index = (int)i, Zzz = e.GetDouble("zzzM2PerV", 0), Zxx = e.GetDouble("zxxM2PerV", 0), Xzx = e.GetDouble("xzxM2PerV", 0), SubstrateSide = side == "substrate" });
                }
            return spec;
        }
    }
}
