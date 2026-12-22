// CoatingFilmLaws.cs -- the optional film laws of a nonlinear coating (coating.nonlinear and the `coating` operator): Kerr saturation n4, delayed Raman,
// standalone K-photon absorption and the Keldysh rate of the carriers. All are per layer, addressed like n2M2PerW, and off unless given.
//
// n4 (m^4/W^2): dn = n2 I + n4 I^2. For an isotropic film under Kleinman symmetry, from P = eps0 chi5 (E.E)^2 E of the real field, the envelope
// permittivity change is d eps_ij = (c5 / 10) [(4 |E|^4 + 2 |E.E|^2) d_ij + 4 |E|^2 E_i* E_j], c5 set so that linear light gets 2 n n4 I^2
// (circular light: 0.4 of it). Kleinman symmetry is assumed.
// Raman: the fraction fR of n2 is delayed: d eps = (1 - fR) Kerr + fR [h_a * (E.E*) d_ij + h_b * (E_i E_j* + E_i* E_j) / 2], h_a + h_b = h, the same
// coefficients as the core vector Raman term (Hellwarth; Lin and Agrawal).
//
// Main types
//   static CoatingFilmLaws
//     double[] LayerValues(FilmStack, JsonValue, where)              n4 per layer (a number, or an object by layer / material / index); 0 where not given
//     (double[], IDelayedResponse[]) Raman(FilmStack, JsonObject, model, where)
//     CoatingMultiphoton Multiphoton(FilmStack, JsonObject, where)   {material, order K >= 2, betaK, model}
//     (double ev, string note) BandGapEv(Material)                   the band gap of a layer's material and where it came from
//     PolarisationLaw KerrSaturation, RamanIsotropic, RamanAnisotropic   for CoatingTensorExpansion
// The weights and the run: Physics/CoatingJonesKerr.cs. Docs: docs/plugins/coatings.md#film-laws.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    /// <summary>Standalone K-photon absorption of the layers of a coating: beta I^K per volume.</summary>
    public sealed class CoatingMultiphoton
    {
        public bool[] Layers;
        public int Order;
        /// <summary>beta_K (m^(2K-3) / W^(K-1); K = 2: m/W) per layer, 0 outside <see cref="Layers"/>.</summary>
        public double[] Beta;
    }

    public static class CoatingFilmLaws
    {
        private static List<string> Materials(FilmStack s) => s.Layers.Select(x => x.Material.Name).ToList();

        private static void CheckKeys(FilmStack s, JsonObject map, string where)
        {
            foreach (var k in map.Keys)
                if (FilmLayerSelector.SelectKey(s.LayerNames, Materials(s), k) == null)
                    throw new JsonException(where + ": \"" + k + "\" names no layer of the coating. " + FilmLayerSelector.Describe(s.LayerNames, Materials(s)) + ".");
        }

        /// <summary>One value per layer from a number (every layer) or an object by layer name, material name or layer index; 0 where nothing is given.</summary>
        public static double[] LayerValues(FilmStack s, JsonValue spec, string where)
        {
            var v = new double[s.Layers.Count];
            if (spec == null || spec.IsNull) return v;
            if (spec.Kind == JsonKind.Number || (spec.Kind == JsonKind.Object && spec.AsObject().Has("value")))
            {
                double x = spec.Kind == JsonKind.Number ? spec.AsDouble() : spec.AsObject().GetDouble("value", 0);
                for (int l = 0; l < v.Length; l++) v[l] = x;
                return v;
            }
            if (spec.Kind != JsonKind.Object) throw new JsonException(where + " must be a number (every layer) or an object by layer or material name");
            var map = spec.AsObject();
            CheckKeys(s, map, where);
            for (int l = 0; l < v.Length; l++)
            {
                string key = FilmLayerSelector.FindKey(s.LayerNames, Materials(s), l, map.Keys);
                if (key != null) v[l] = ThinLayerSegment.Num(map, key, 0);
            }
            return v;
        }

        /// <summary>The Raman fraction and response of each layer from {layer: {kind, fraction, ...}}; fraction defaults to the model kind's own.</summary>
        public static (double[] fraction, IDelayedResponse[] response) Raman(FilmStack s, JsonObject spec, Func<JsonObject, IDelayedResponse> model, string where)
        {
            var fr = new double[s.Layers.Count]; var h = new IDelayedResponse[s.Layers.Count];
            if (spec == null) return (fr, h);
            CheckKeys(s, spec, where);
            var made = new Dictionary<string, (double, IDelayedResponse)>();
            for (int l = 0; l < fr.Length; l++)
            {
                string key = FilmLayerSelector.FindKey(s.LayerNames, Materials(s), l, spec.Keys);
                if (key == null) continue;
                if (!made.TryGetValue(key, out var m))
                {
                    var o = spec.GetObject(key);
                    if (o == null || !o.Has("kind")) throw new JsonException(where + "." + key + " must be a delayed-response model {kind, fraction, ...}");
                    string kind = o.GetString("kind", "");
                    double f = o.Has("fraction") ? ThinLayerSegment.Num(o, "fraction", double.NaN) : MaterialLibrary.DefaultRamanFraction(kind);
                    if (!(f >= 0 && f <= 1)) throw new JsonException(where + "." + key + ": needs \"fraction\" (the delayed share fR of n2, 0 to 1); the model kind \"" + kind + "\" implies none");
                    var spec2 = new JsonObject();
                    foreach (var kv in o) if (kv.Key != "fraction") spec2.Set(kv.Key, kv.Value);
                    var r = model(spec2);
                    m = (r == null ? 0 : f, r);
                    made[key] = m;
                }
                fr[l] = m.Item1; h[l] = m.Item2;
            }
            return (fr, h);
        }

        /// <summary>{material, order K >= 2, betaK} (null without the key).</summary>
        public static CoatingMultiphoton Multiphoton(FilmStack s, JsonObject o, string where)
        {
            if (o == null) return null;
            foreach (var key in new[] { "material", "order", "betaK" })
                if (!o.Has(key)) throw new JsonException(where + ": needs \"" + key + "\"");
            double k = ThinLayerSegment.Num(o, "order", 0); int K = (int)Math.Round(k);
            if (K < 2 || Math.Abs(k - K) > 1e-9) throw new JsonException(where + ".order must be a whole number >= 2 (one-photon absorption belongs in the layer's extinction)");
            double beta = ThinLayerSegment.Num(o, "betaK", double.NaN);
            if (!(beta >= 0)) throw new JsonException(where + ".betaK must be >= 0 (m^(2K-3)/W^(K-1); two-photon: m/W)");
            var layers = FilmLayerSelector.Select(s.LayerNames, Materials(s), o["material"], where, "multiphotonAbsorption.material");
            return new CoatingMultiphoton { Layers = layers, Order = K, Beta = layers.Select(x => x ? beta : 0.0).ToArray() };
        }

        /// <summary>The band gap (eV) of a material: its (possibly overridden) plasma data, else the catalogue "bandgapEv", else the catalogue plasma entry;
        /// NaN when there is none. With a note on where it came from.</summary>
        public static (double ev, string note) BandGapEv(Material m)
        {
            if (m.Ionization != null && m.Ionization.BandGapEv > 0) return (m.Ionization.BandGapEv, "the plasma data of " + m.Name);
            var q = Catalogue.Find(m.Name)?.TryQ("bandgapEv");
            if (q != null && q.Has("valueEv"))
                return (q.Number("valueEv"), q.Status.ToString().ToLowerInvariant() + " catalogue band gap of " + m.Name);
            var d = SolidIonizationData.For(m.Name);
            if (d != null && d.BandGapEv > 0) return (d.BandGapEv, "catalogue plasma data of " + m.Name);
            return (double.NaN, "no band gap for " + m.Name);
        }

        // ------------------------------------------------------------------ polarisation laws (CoatingTensorExpansion)

        private static (FieldPolynomial[] conj, FieldPolynomial norm) Norm(FieldPolynomial[] e)
        {
            var c = new[] { e[0].Conjugate(), e[1].Conjugate(), e[2].Conjugate() };
            return (c, e[0] * c[0] + e[1] * c[1] + e[2] * c[2]);
        }

        /// <summary>(1 / 10) [(4 |E|^4 + 2 |E.E|^2) d_ij + 4 |E|^2 E_i* E_j]: n4 of an isotropic film.</summary>
        public static FieldPolynomial[,] KerrSaturation(FieldPolynomial[] e)
        {
            var (c, norm) = Norm(e);
            var sq = e[0] * e[0] + e[1] * e[1] + e[2] * e[2];
            var diag = 0.4 * (norm * norm) + 0.2 * (sq * sq.Conjugate());
            var r = new FieldPolynomial[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    var t = 0.4 * (norm * (c[i] * e[j]));
                    r[i, j] = i == j ? t + diag : t;
                }
            return r;
        }

        /// <summary>(E.E*) d_ij: the part of the delayed response that takes h_a.</summary>
        public static FieldPolynomial[,] RamanIsotropic(FieldPolynomial[] e)
        {
            var (_, norm) = Norm(e);
            var r = new FieldPolynomial[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) r[i, j] = i == j ? norm : new FieldPolynomial();
            return r;
        }

        /// <summary>(E_i E_j* + E_i* E_j) / 2: the part that takes h_b.</summary>
        public static FieldPolynomial[,] RamanAnisotropic(FieldPolynomial[] e)
        {
            var (c, _) = Norm(e);
            var r = new FieldPolynomial[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) r[i, j] = 0.5 * (e[i] * c[j] + c[i] * e[j]);
            return r;
        }
    }
}
