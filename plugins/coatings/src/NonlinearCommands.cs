// NonlinearCommands.cs -- the Level 1 nonlinear numbers of a coating as a JSON command (work package K8b).
//
//   coatings.n2leff   {stack, wavelengthM, wavelengthsM = [], aoiDeg = 0, pol = "s" | "p", n2M2PerW = {layer or material name: n2},
//                      carriers = {material, order}}
//                     -> n2LeffAtCarrierM3PerW, n2LeffM3PerW[] on wavelengthsM, layers[]: name, n2M2PerW, n2LeffM3PerW, peakLocalEnhancement, peakFieldEnhancement,
//                        kerrPathM; reflectance, invalid; with carriers: the effective enhancement, path and Drude index of the `coating` transform operator.
//
// It is the same closed-form solution (core CoatingNonlinearity) that the `coating` operator of the fitting plugin runs, so a number read here is the number the
// operator uses. n2 Leff(omega) = sum_l n2_l int eta w dz (m^3/W): eta = (n / n0)|E|^2 the local intensity over the incident intensity at the carrier, w the
// first-order weight of the reflected wave (see CoatingNonlinearity). B of one bounce = (omega / c) n2 Leff I0 with I0 the incident peak intensity.
// A layer with no n2 given and none in the catalogue counts as 0 and is named in `unsetN2`. An exactly matched stack (r = 0) has no reflected phase: the
// weight is undefined and the command says so (error) instead of returning NaN.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    public static class NonlinearCommands
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        /// <summary>n2 per layer: <c>n2M2PerW</c> by layer name or material name, else the catalogue value (0 if none; the name is added to <paramref name="unset"/>).</summary>
        public static double[] LayerN2(Stack s, JsonObject map, List<string> unset)
        {
            var n2 = new double[s.Layers.Count];
            for (int l = 0; l < n2.Length; l++)
            {
                string name = s.LayerNames[l], mat = s.Layers[l].Material.Name;
                if (map != null && map.Has(name)) n2[l] = map.GetDouble(name, 0);
                else if (map != null && mat != null && map.Has(mat)) n2[l] = map.GetDouble(mat, 0);
                else { n2[l] = s.Layers[l].Material.N2; if (n2[l] == 0 && !unset.Contains(mat ?? name)) unset.Add(mat ?? name); }
            }
            return n2;
        }

        public static JsonObject N2Leff(JsonObject req)
        {
            var stack = Stack.FromJson(req.GetObject("stack"));
            double lam = req.GetRequiredDouble("wavelengthM", "request");
            double th = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            string pol = req.GetString("pol", "s").ToLowerInvariant();
            if (pol != "s" && pol != "p") throw new JsonException("coatings.n2leff: pol must be \"s\" or \"p\".");
            double wc = 2 * Math.PI * C / lam;
            var unset = new List<string>();
            var n2 = LayerN2(stack, req.GetObject("n2M2PerW"), unset);
            var axis = req.GetDoubleArray("wavelengthsM") ?? new double[0];
            var omegas = axis.Select(l => 2 * Math.PI * C / l).ToArray();
            bool[] cl = null; int order = 1; string cmat = null;
            var car = req.GetObject("carriers");
            if (car != null)
            {
                cmat = car.GetString("material", null) ?? throw new JsonException("coatings.n2leff: carriers needs \"material\" (a layer or material name).");
                order = car.GetInt("order", 0);
                if (order < 1) throw new JsonException("coatings.n2leff: carriers.order must be a whole number >= 1 (photons per carrier).");
                cl = Enumerable.Range(0, stack.Layers.Count).Select(l => string.Equals(stack.Layers[l].Material.Name, cmat, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stack.LayerNames[l], cmat, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (!cl.Any(x => x)) throw new JsonException("coatings.n2leff: no layer is made of \"" + cmat + "\"; layers: " + string.Join(", ", stack.LayerNames.Distinct()));
            }
            var sc = ThinFilmFields.Solve(stack.Incident, stack.Substrate, stack.Layers, wc, stack.Incident.IndexAt(wc) * Math.Sin(th), pol == "p");
            if (sc.Reflectance < 1e-9)
                throw new JsonException("coatings.n2leff: the stack reflects (almost) nothing at this wavelength (R = " + sc.Reflectance.ToString("G3", System.Globalization.CultureInfo.InvariantCulture)
                    + "): the Level 1 weight is the phase of the reflected wave and is undefined for a matched stack. Level 1 describes the reflection from a mirror; for a transmitting coating use a bulk element.");
            var w = CoatingNonlinearity.Weights(stack.Incident, stack.Substrate, stack.Layers, n2, th, pol == "p", wc, omegas, cl, order);
            var layers = new JsonArray();
            for (int l = 0; l < n2.Length; l++)
            {
                var f = sc.Layers[l]; double s0sq = sc.IncidentScale * sc.IncidentScale;
                layers.Add(new JsonObject().Set("name", stack.LayerNames[l]).Set("material", stack.Layers[l].Material.Name ?? stack.LayerNames[l])
                    .Set("thicknessM", stack.Layers[l].ThicknessM).Set("n2M2PerW", n2[l]).Set("n2LeffM3PerW", w.LayerN2Leff[l])
                    .Set("peakLocalEnhancement", w.LayerPeakEnhancement[l]).Set("peakFieldEnhancement", f.PeakIntensity() * s0sq).Set("kerrPathM", w.LayerPathM[l]));
            }
            var warnings = new JsonArray();
            if (sc.Reflectance < 1e-3) warnings.Add("R = " + sc.Reflectance.ToString("G3", System.Globalization.CultureInfo.InvariantCulture) + " at this wavelength: the Level 1 weight is the phase of the reflected wave and grows like 1/|r|; do not read it as the B of a bounce for an anti-reflection or transmitting coating");
            var o = new JsonObject().Set("warnings", warnings).Set("wavelengthM", lam).Set("pol", pol).Set("aoiDeg", th * 180 / Math.PI).Set("reflectance", sc.Reflectance)
                .Set("n2LeffAtCarrierM3PerW", w.N2LeffAtCarrier).Set("layers", layers).Set("invalid", w.Invalid)
                .Set("unsetN2", JsonValue.FromArray(unset.ToArray()));
            if (axis.Length > 0) o.Set("wavelengthsM", JsonValue.FromArray(axis)).Set("n2LeffM3PerW", JsonValue.FromArray(w.N2LeffM3PerW));
            if (car != null)
            {
                double cos0 = Math.Cos(th), L = w.CarrierThicknessM;
                if (!(L > 0) || !(w.CarrierEtaKIntegralM > 0) || !(w.CarrierEtaKPathM > 0))
                    throw new JsonException("coatings.n2leff: the carrier layers have no field; check the stack and carriers.material.");
                int first = Array.IndexOf(cl, true);
                o.Set("carriers", new JsonObject().Set("material", cmat).Set("order", order).Set("thicknessM", L).Set("pathM", L / cos0)
                    .Set("effectiveEnhancement", Math.Pow(w.CarrierEtaKIntegralM / L, 1.0 / order))
                    .Set("layerIndex", stack.Layers[first].Material.IndexAt(wc) * w.CarrierEtaKIntegralM / (cos0 * w.CarrierEtaKPathM))
                    .Set("peakEnhancement", w.CarrierPeakEnhancement)
                    .Set("note", "the quantities of the coating transform operator: carrier count, K-photon energy and Drude phase are exact at first order with effectiveEnhancement (carrier density), pathM and layerIndex"));
            }
            return o;
        }

        /// <summary>The per-layer first-order Kerr weight (m, per unit n2) and the peak local enhancement for the field map; both are omitted (empty object) for a matched stack.</summary>
        public static (double[] kerrWeightM, double[] peakLocal)? KerrWeights(Stack stack, double lam, double th, bool p)
        {
            double wc = 2 * Math.PI * C / lam;
            var sc = ThinFilmFields.Solve(stack.Incident, stack.Substrate, stack.Layers, wc, stack.Incident.IndexAt(wc) * Math.Sin(th), p);
            if (sc.Reflectance < 1e-9) return null;
            var one = Enumerable.Repeat(1.0, stack.Layers.Count).ToArray();
            var w = CoatingNonlinearity.Weights(stack.Incident, stack.Substrate, stack.Layers, one, th, p, wc, new double[0]);
            if (w.LayerN2Leff.Any(v => double.IsNaN(v) || double.IsInfinity(v))) return null;
            return (w.LayerN2Leff, w.LayerPeakEnhancement);
        }
    }
}
