// CoatingThermal.cs -- the steady heating of a coated mirror at high average power: absorbed power per layer, the surface temperature, the change of
// the coating with temperature (dn/dT) and the thermoelastic bulge of the substrate. Used by the coatings.thermal command and, in a run, by
// coating.nonlinear.thermal (Engine/CoatingFaceSegment.cs).
//   CoatingThermal                static formulae for an absorbed power P of a Gaussian beam of 1/e^2 radius w on a half-space of conductivity kappa:
//     SurfaceRiseK(P, kappa, w)           dT0 = P / (sqrt(2 pi) kappa w) on the axis
//     Shape(x)                            dT(r) / dT0 = e^-x I0(x), x = r^2 / w^2
//     BulgeHeightM(r, w, P, ...)          h(0) - h(r) = ((1 + nu) alpha P / (4 pi kappa)) Ein(2 r^2 / w^2), h the outward surface displacement
//     BulgeRadiusM(w, P, ...)             radius of the convex mirror near the axis, pi kappa w^2 / ((1 + nu) alpha P)
//     HankelSurfaceRiseK / HankelBulgeHeightM   the same two by quadrature of the Hankel integrals
//     LayerAbsorption(stack, omega, xi, p)      fraction of the incident power absorbed in each layer
//     Shifted(stack, dn)                        the stack with dn added to each layer's index
//   CoatingThermalData.FilmRiseK(stack, layerPowerW, extraPowerW, w)   mean series rise of each layer above the substrate surface, on the axis
//   CoatingThermalData.Resolve(stack, spec, where, used)   the material values, from the spec or the catalogue
// References: M. Lax, J. Appl. Phys. 48, 3919 (1977) (steady temperature under a Gaussian beam; bibliographic record read, not the text); the
// half-space thermoelastic displacement is derived in docs/design/notes/s7-coatings-design.internal.md section 7, its prefactor (1 + nu) alpha / kappa
// agreeing with Farsi et al., J. Appl. Phys. 111, 043101 (2012), eq. (2).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    public static class CoatingThermal
    {
        private const double EulerGamma = 0.57721566490153286;

        public static double SurfaceRiseK(double powerW, double kappa, double w) => powerW / (Math.Sqrt(2 * Math.PI) * kappa * w);

        /// <summary>e^-x I0(x) for x &gt;= 0.</summary>
        public static double Shape(double x)
        {
            x = Math.Abs(x);
            if (x <= 50)
            {
                double term = 1, sum = 1, q = x * x / 4;
                for (int k = 1; k < 200 && term > 1e-17 * sum; k++) { term *= q / ((double)k * k); sum += term; }
                return Math.Exp(-x) * sum;
            }
            double t = 1, s = 1;
            for (int k = 1; k <= 8; k++) { t *= (2.0 * k - 1) * (2.0 * k - 1) / (8.0 * k * x); s += t; }
            return s / Math.Sqrt(2 * Math.PI * x);
        }

        /// <summary>Ein(x) = int_0^x (1 - e^-u) / u du = gamma + ln x + E1(x).</summary>
        public static double Ein(double x)
        {
            if (x <= 0) return 0;
            if (x <= 4)
            {
                double term = 1, sum = 0;
                for (int k = 1; k < 100; k++)
                {
                    term *= -x / k;
                    double add = -term / k;
                    sum += add;
                    if (Math.Abs(add) < 1e-17 * Math.Abs(sum)) break;
                }
                return sum;
            }
            // E1 by its continued fraction (Lentz)
            double b = x + 1, c = 1e300, d = 1 / b, h = d;
            for (int i = 1; i < 500; i++)
            {
                double a = -(double)i * i;
                b += 2; d = 1 / (a * d + b); c = b + a / c;
                double del = c * d; h *= del;
                if (Math.Abs(del - 1) < 1e-16) break;
            }
            return EulerGamma + Math.Log(x) + h * Math.Exp(-x);
        }

        public static double BulgeHeightM(double r, double w, double powerW, double kappa, double alphaPerK, double poisson)
            => (1 + poisson) * alphaPerK * powerW / (4 * Math.PI * kappa) * Ein(2 * r * r / (w * w));

        public static double BulgeRadiusM(double w, double powerW, double kappa, double alphaPerK, double poisson)
            => Math.PI * kappa * w * w / ((1 + poisson) * alphaPerK * powerW);

        /// <summary>J0(x) as (1 / pi) int_0^pi cos(x sin t) dt (trapezoidal rule, exponentially convergent).</summary>
        private static double J0Integral(double x)
        {
            int n = 64 + (int)Math.Abs(x);
            double s = 1;   // half of each end point, cos(0) both
            for (int i = 1; i < n; i++) s += Math.Cos(x * Math.Sin(Math.PI * i / n));
            return s / n;
        }

        private static double Simpson(Func<double, double> f, double a, double b, int n)
        {
            double h = (b - a) / n, s = f(a) + f(b);
            for (int i = 1; i < n; i++) s += (i % 2 == 1 ? 4 : 2) * f(a + i * h);
            return s * h / 3;
        }

        /// <summary>dT(r) = (1 / kappa) int_0^inf q~(k) J0(k r) dk, q~(k) = (P / 2 pi) e^(-k^2 w^2 / 8).</summary>
        public static double HankelSurfaceRiseK(double r, double w, double powerW, double kappa)
            => powerW / (2 * Math.PI * kappa * w) * Simpson(t => Math.Exp(-t * t / 8) * J0Integral(t * r / w), 0, 18, 1200);

        /// <summary>h(0) - h(r) = ((1 + nu) alpha / kappa) int_0^inf q~(k) (1 - J0(k r)) / k dk.</summary>
        public static double HankelBulgeHeightM(double r, double w, double powerW, double kappa, double alphaPerK, double poisson)
            => (1 + poisson) * alphaPerK * powerW / (2 * Math.PI * kappa) * Simpson(t => t == 0 ? 0 : Math.Exp(-t * t / 8) * (1 - J0Integral(t * r / w)) / t, 0, 18, 1200);

        /// <summary>The fraction of the incident power absorbed in each layer (the difference of the Poynting flux across it).</summary>
        public static double[] LayerAbsorption(FilmStack s, double omega, double xi, bool p)
        {
            var sol = ThinFilmFields.Solve(s.Incident, s.Substrate, s.Layers, omega, xi, p);
            var a = new double[s.Layers.Count];
            for (int l = 0; l < a.Length; l++) a[l] = (sol.FluxAtInterface[l] - sol.FluxAtInterface[l + 1]) / sol.IncidentFlux;
            return a;
        }

        private sealed class ShiftedIndex : IRefractiveIndex
        {
            private readonly IRefractiveIndex _n; private readonly double _dn;
            public ShiftedIndex(IRefractiveIndex n, double dn) { _n = n; _dn = dn; }
            public string Description => _n.Description + " + " + _dn.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " (thermal)";
            public void Evaluate(double[] omega, double[] nOut) { _n.Evaluate(omega, nOut); for (int i = 0; i < omega.Length; i++) nOut[i] += _dn; }
        }

        /// <summary>The layers of <paramref name="s"/> with <paramref name="dn"/>[l] added to the index of layer l.</summary>
        public static List<FilmLayer> Shifted(FilmStack s, double[] dn)
            => s.Layers.Select((x, l) => dn[l] == 0 ? x : new FilmLayer
            {
                ThicknessM = x.ThicknessM,
                Material = new Material { Name = x.Material.Name, Index = new ShiftedIndex(x.Material.Index, dn[l]), IndexReference = x.Material.IndexReference, Attenuation = x.Material.Attenuation }
            }).ToList();
    }

    /// <summary>The material values of the thermal model of one mirror. A value nothing gives is NaN.</summary>
    public sealed class CoatingThermalData
    {
        public double[] DnDTPerK, FilmConductivityWPerMK, HeatCapacityJPerM3K;
        public double SubstrateConductivityWPerMK = double.NaN, SubstrateExpansionPerK = double.NaN, SubstratePoisson = double.NaN;
        public double SubstrateThicknessM = double.NaN, SubstrateRadiusM = double.NaN;

        /// <summary>Keys of <paramref name="spec"/>: dnDTPerK, filmConductivityWPerMK, heatCapacityJPerM3K (a number for every layer, or by layer or
        /// material name), substrateConductivityWPerMK, substrateThermalExpansionPerK, substratePoissonRatio, substrateThicknessM, substrateRadiusM.
        /// What it does not give comes from the catalogue entry of the material; <paramref name="used"/> is called for every catalogue value taken.</summary>
        public static CoatingThermalData Resolve(FilmStack s, JsonObject spec, string where, Action<string, CatalogueQuantity, double> used)
        {
            double Catalogued(Material m, string quantity, string key)
            {
                var q = Catalogue.Find(m?.Name)?.TryQ(quantity);
                if (q == null || !q.Has(key)) return double.NaN;
                double v = q.Number(key);
                used?.Invoke(m.Name, q, v);
                return v;
            }
            double[] Layers(string specKey, string quantity, string valueKey)
            {
                var v = Enumerable.Repeat(double.NaN, s.Layers.Count).ToArray();
                var j = spec?[specKey];
                if (j != null && !j.IsNull && j.Kind != JsonKind.Number && j.Kind != JsonKind.Object)
                    throw new JsonException(where + "." + specKey + " must be a number (every layer) or an object by layer or material name");
                var names = s.LayerNames; var mats = s.Layers.Select(x => x.Material.Name).ToList();
                var map = j != null && j.Kind == JsonKind.Object ? j.AsObject() : null;
                if (map != null)
                    foreach (var k in map.Keys)
                        if (FilmLayerSelector.SelectKey(names, mats, k) == null)
                            throw new JsonException(where + "." + specKey + ": \"" + k + "\" names no layer of the coating. " + FilmLayerSelector.Describe(names, mats));
                for (int l = 0; l < v.Length; l++)
                {
                    if (j != null && j.Kind == JsonKind.Number) { v[l] = j.AsDouble(); continue; }
                    string key = map == null ? null : FilmLayerSelector.FindKey(names, mats, l, map.Keys);
                    v[l] = key != null ? map.GetDouble(key, double.NaN) : Catalogued(s.Layers[l].Material, quantity, valueKey);
                }
                return v;
            }
            double Substrate(string specKey, string quantity, string valueKey)
                => spec != null && spec.Has(specKey) ? spec.GetDouble(specKey, double.NaN) : Catalogued(s.Substrate, quantity, valueKey);
            var d = new CoatingThermalData
            {
                DnDTPerK = Layers("dnDTPerK", "dnDTPerK", "valuePerK"),
                FilmConductivityWPerMK = Layers("filmConductivityWPerMK", "thermalConductivityWPerMK", "valueWPerMK"),
                HeatCapacityJPerM3K = Layers("heatCapacityJPerM3K", "heatCapacityJPerM3K", "valueJPerM3K"),
                SubstrateConductivityWPerMK = Substrate("substrateConductivityWPerMK", "thermalConductivityWPerMK", "valueWPerMK"),
                SubstrateExpansionPerK = Substrate("substrateThermalExpansionPerK", "thermalExpansionPerK", "valuePerK"),
                SubstratePoisson = Substrate("substratePoissonRatio", "poissonRatio", "value"),
                SubstrateThicknessM = spec?.GetDouble("substrateThicknessM", double.NaN) ?? double.NaN,
                SubstrateRadiusM = spec?.GetDouble("substrateRadiusM", double.NaN) ?? double.NaN
            };
            if (!(d.SubstrateConductivityWPerMK > 0))
                throw new JsonException(where + ": give substrateConductivityWPerMK (the catalogue has none for \"" + s.Substrate.Name + "\")");
            return d;
        }

        public bool HasBulgeData => !double.IsNaN(SubstrateExpansionPerK) && !double.IsNaN(SubstratePoisson);

        /// <summary>Series temperature rise per unit surface flux (m^2 K / W): sum d / kappa over the layers with a conductivity.</summary>
        public double FilmResistance(FilmStack s)
            => s.Layers.Select((x, l) => FilmConductivityWPerMK[l] > 0 ? x.ThicknessM / FilmConductivityWPerMK[l] : 0).Sum();

        /// <summary>Mean temperature rise (K, on the axis) of each layer above the substrate surface: 1-D series conduction of the surface flux
        /// 2 P / (pi w^2) through films much thinner than w (radial shape exp(-2 r^2 / w^2), that of the beam). <paramref name="layerPowerW"/>:
        /// power absorbed in each layer (layer 0 faces the incident medium), spread evenly over its thickness; <paramref name="extraPowerW"/>
        /// enters at the incident surface. All of it leaves through the substrate. A layer without a conductivity adds no resistance.</summary>
        public double[] FilmRiseK(FilmStack s, double[] layerPowerW, double extraPowerW, double w)
        {
            int nl = s.Layers.Count;
            var rise = new double[nl];
            double flux = 2 / (Math.PI * w * w), above = extraPowerW + layerPowerW.Sum(), below = 0;
            for (int l = nl - 1; l >= 0; l--)
            {
                double p = layerPowerW[l], r = FilmConductivityWPerMK[l] > 0 ? s.Layers[l].ThicknessM / FilmConductivityWPerMK[l] : 0;
                above -= p;   // now the power that enters layer l from the incident side
                rise[l] = below + r * (above / 2 + p / 3) * flux;
                below += r * (above + p / 2) * flux;
            }
            return rise;
        }

        /// <summary>The warning when the substrate is too small for the half-space solution; null otherwise.</summary>
        public string HalfSpaceWarning(double w)
        {
            bool thin = SubstrateThicknessM < 3 * w, narrow = SubstrateRadiusM < 3 * w;
            if (!thin && !narrow) return null;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "the half-space bulge needs a substrate thicker and wider than about 3 beam radii; this one is {0:G4} m thick, radius {1:G4} m: the bulge is approximate (finite-mirror solution of Hello and Vinet not modelled)",
                SubstrateThicknessM, SubstrateRadiusM);
        }
    }
}
