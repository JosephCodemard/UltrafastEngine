// GasVirial.cs -- real-gas density of the built-in gases from the second virial coefficient (the selectable "densityModel": "virial").
//
// What it does: solves  p = n k T (1 + B2(T) n)  for the number density n (the physical root, which tends to the ideal-gas
// n = p / (k T) when B2 -> 0) and returns the ratio n / n_ideal. MaterialLibrary.Gas then evaluates every density-scaled quantity
// (refractivity, electronic n2, rotational Raman, ionisation density) at the equivalent ideal pressure p n / n_ideal.
// "ideal" is the default and changes no number. B2(T) comes from the catalogue quantity "secondVirial" of the gas
// (docs/reference/materials-catalogue.md): a table of values interpolated with a natural cubic spline ("table"), or the
// Hellmann-Garberoglio-Harvey correlation B = sum a_i (T/100 K)^b_i ("hellmannCorrelation"), each with its valid temperature range.
//
// Classes:
//   GasVirial   static: Species (gases with data), Has(species), B2Cm3PerMol(species, T), DensityRatio(species, pBar, T, out warning),
//               ParseModel(text, origin) -> true for "virial", false for "ideal" (anything else is an error that lists the choices).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Materials
{
    public static class GasVirial
    {
        private const double Avogadro = 6.02214076e23, Kb = 1.380649e-23;
        /// <summary>The first-order virial equation is trusted while |B2 n| stays below this; above it the run warns.</summary>
        public const double WarnAbove = 0.05;

        private sealed class Curve
        {
            public double Lo, Hi; public Func<double, double> B2;
        }

        private static Dictionary<string, Curve> Curves => Catalogue.Cached("gasvirial.curves", () =>
        {
            var d = new Dictionary<string, Curve>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Catalogue.Entries("gas"))
            {
                var q = e.TryQ("secondVirial");
                if (q == null) continue;
                var range = q.Array("validRangeK");
                var c = new Curve { Lo = range[0], Hi = range[1] };
                string model = q.Text("model");
                if (model == "table")
                {
                    var spline = new NaturalCubicSpline(q.Array("temperatureK"), q.Array("b2Cm3PerMol"));
                    c.B2 = T => spline.Evaluate(T);
                }
                else if (model == "hellmannCorrelation")
                {
                    var a = q.Array("aCm3PerMol"); var b = q.Array("exponents");
                    c.B2 = T => { double ts = T / 100.0, s = 0; for (int i = 0; i < a.Length; i++) s += a[i] * Math.Pow(ts, b[i]); return s; };
                }
                else throw new ModelException("catalogue " + e.Id + ".secondVirial: unknown model '" + model + "' (table, hellmannCorrelation).");
                d[e.Id] = c;
            }
            return d;
        });

        /// <summary>The gases with second virial data (the catalogue ids).</summary>
        public static IEnumerable<string> Species => Curves.Keys;

        public static bool Has(string species) => species != null && Curves.ContainsKey(species);

        /// <summary>True for "virial", false for "ideal" (also null or empty); anything else is an error naming the choices.</summary>
        public static bool ParseModel(string text, string origin)
        {
            if (string.IsNullOrEmpty(text) || string.Equals(text, "ideal", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(text, "virial", StringComparison.OrdinalIgnoreCase)) return true;
            throw new ModelException(origin + ": unknown densityModel '" + text + "'. Use \"ideal\" (the default) or \"virial\" (second virial coefficient; gases with data: " + string.Join(", ", Species) + ").");
        }

        /// <summary>B2(T) in cm^3/mol. Throws a <see cref="ModelException"/> for a gas without data or a temperature outside the range of the data.</summary>
        public static double B2Cm3PerMol(string species, double temperatureK)
        {
            if (!Curves.TryGetValue(species ?? "", out var c))
                throw new ModelException("densityModel \"virial\" has no second virial coefficient for '" + species + "' (gases with data: " + string.Join(", ", Species) + "). Use \"densityModel\": \"ideal\" for this gas, or add a secondVirial quantity to its catalogue file (docs/reference/materials-catalogue.md).");
            if (temperatureK < c.Lo || temperatureK > c.Hi)
                throw new ModelException("densityModel \"virial\": the second virial coefficient of " + species + " is tabulated for " + c.Lo.ToString("G5", CultureInfo.InvariantCulture) + " to " + c.Hi.ToString("G5", CultureInfo.InvariantCulture)
                    + " K, not " + temperatureK.ToString("G5", CultureInfo.InvariantCulture) + " K. Use \"densityModel\": \"ideal\" at this temperature.");
            return c.B2(temperatureK);
        }

        /// <summary>Real-gas number density divided by the ideal-gas one, n / (p / k T), from p = n k T (1 + B2 n).
        /// <paramref name="warning"/> is set (otherwise null) when |B2 n| exceeds <see cref="WarnAbove"/>.</summary>
        public static double DensityRatio(string species, double pressureBar, double temperatureK, out string warning)
        {
            warning = null;
            double b2 = B2Cm3PerMol(species, temperatureK) * 1e-6 / Avogadro;      // m^3 per molecule
            double nIdeal = pressureBar * 1e5 / (Kb * temperatureK);
            double x = b2 * nIdeal;                                                // B2 n_ideal
            if (1 + 4 * x < 0) throw new ModelException("densityModel \"virial\": " + species + " at " + pressureBar.ToString("G5", CultureInfo.InvariantCulture) + " bar and " + temperatureK.ToString("G5", CultureInfo.InvariantCulture)
                + " K has no real density from the first-order virial equation (B2 n_ideal = " + x.ToString("G3", CultureInfo.InvariantCulture) + " < -1/4); the gas is condensing or far beyond the range of the equation. Use a lower pressure or an equation of state.");
            double ratio = 2.0 / (1.0 + Math.Sqrt(1.0 + 4.0 * x));                  // n / n_ideal, the root that tends to 1 as B2 -> 0
            double xr = b2 * nIdeal * ratio;                                       // B2 n (real density)
            if (Math.Abs(xr) > WarnAbove)
                warning = string.Format(CultureInfo.InvariantCulture,
                    "gas {0} at {1:G4} bar and {2:G4} K: |B2 n| = {3:G3} is above {4:G2}, so the first-order virial density (B2 = {5:G4} cm^3/mol) is no longer accurate to better than a few per cent. Lower the pressure or take the density from an equation of state and give it as neutralDensityM3 / an explicit index.",
                    species, pressureBar, temperatureK, Math.Abs(xr), WarnAbove, B2Cm3PerMol(species, temperatureK));
            return ratio;
        }
    }
}
