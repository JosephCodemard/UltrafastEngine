// Paraxial.cs -- paraxial ray data of an OpticStudio system and the reduced ABCD matrices built from it (WP Z3).
// No ZOS-API: everything is read through IOpticStudio.Operand and GetIndex, so the fake, record and replay all carry it.
//   ParaxialData  per axis (x = sagittal operands PARX / PARA, y = PARY / PARB) a marginal and a chief paraxial ray per surface:
//                 height (lens units) and REDUCED slope n * dy/ds just after the surface.
//   ParaxialReader.Read(os, wave, field)            -> ParaxialData (operands PARX, PARY, PARA, PARB, PARC; GetIndex)
//   ParaxialData.Matrix(axis, first, last)          -> Abcd: reduced matrix from just BEFORE surface 'first' to just AFTER surface 'last'
//   Abcd.EffectiveFocalLengthM, BackFocalDistanceM  derived numbers (index of the last medium taken into account)
// Why two rays: a paraxial ray is a point (y, u) of the two-dimensional ray space; the marginal ray (field 0, pupil edge) and the
// chief ray (field edge, pupil centre) are two independent points at every surface, so R_s = [[y_m, y_c], [u_m, u_c]] maps the ray
// space at surface s and M = R_last R_first^-1 is the matrix between two planes. This needs a nonzero field point.
using System;
using System.Collections.Generic;
using System.Globalization;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Zemax
{
    /// <summary>A reduced ray-transfer matrix [[A, B], [C, D]] in SI units: A and D dimensionless, B in metres, C in 1/m, determinant 1
    /// when the media before and after are equal (reduced slope n u, so a gap of length L in index n has B = L / n).</summary>
    public readonly struct Abcd
    {
        public readonly double A, B, C, D;
        public Abcd(double a, double b, double c, double d) { A = a; B = b; C = c; D = d; }
        public double Determinant => A * D - B * C;
        /// <summary>Effective focal length -1 / C (reduced: multiply by the index of the last medium for the physical value in a medium).</summary>
        public double EffectiveFocalLengthM => -1.0 / C;
        /// <summary>Distance from the last surface to the rear focal point, -A / C, measured in reduced length (multiply by the last medium's index for the geometric distance).</summary>
        public double BackFocalDistanceM => -A / C;
        public Abcd Then(Abcd next) => new Abcd(next.A * A + next.B * C, next.A * B + next.B * D, next.C * A + next.D * C, next.C * B + next.D * D);
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "A={0:G6} B={1:G6} m C={2:G6} /m D={3:G6}", A, B, C, D);
    }

    /// <summary>Marginal and chief paraxial ray of one axis at surfaces 1..last: index 0 of every array is surface 1.</summary>
    public sealed class ParaxialAxis
    {
        /// <summary>Marginal ray (field 0, pupil edge): height (lens units) and reduced slope n u after the surface.</summary>
        public double[] YMarginal { get; set; }
        public double[] UMarginal { get; set; }
        /// <summary>Chief ray (field edge <see cref="ParaxialData.Field"/>, pupil centre).</summary>
        public double[] YChief { get; set; }
        public double[] UChief { get; set; }
    }

    public sealed class ParaxialData
    {
        public double WavelengthUm { get; set; }
        /// <summary>Normalised field coordinate of the chief ray (Hx or Hy).</summary>
        public double Field { get; set; } = 1;
        public double LensUnitToMeters { get; set; } = 1e-3;
        public ParaxialAxis X { get; set; }
        public ParaxialAxis Y { get; set; }
        public int LastSurface { get; set; }

        public ParaxialAxis Axis(string axis)
        {
            if (string.Equals(axis, "x", StringComparison.OrdinalIgnoreCase)) return X;
            if (string.Equals(axis, "y", StringComparison.OrdinalIgnoreCase)) return Y;
            throw new ArgumentException("paraxial axis must be \"x\" or \"y\", not \"" + axis + "\".");
        }

        /// <summary>
        /// Reduced ABCD matrix from just before surface <paramref name="first"/> (rays as they arrive) to just after surface
        /// <paramref name="last"/> (rays as they leave): it contains the refraction at both end surfaces and every gap between.
        /// <paramref name="first"/> must be at least 2 (the ray before surface 1 is not read: the object may be at infinity).
        /// </summary>
        public Abcd Matrix(string axis, int first, int last)
        {
            var a = Axis(axis);
            if (first < 2 || last < first || last > LastSurface) throw new ArgumentException("paraxial matrix needs 2 <= first <= last <= " + LastSurface + " (got " + first + ", " + last + ").");
            // R_in: ray space just before 'first' = height at 'first', slope as it left surface first - 1
            double y1m = a.YMarginal[first - 1], u1m = a.UMarginal[first - 2], y1c = a.YChief[first - 1], u1c = a.UChief[first - 2];
            double y2m = a.YMarginal[last - 1], u2m = a.UMarginal[last - 1], y2c = a.YChief[last - 1], u2c = a.UChief[last - 1];
            double det = y1m * u1c - y1c * u1m;
            double scale = Math.Abs(y1m * u1c) + Math.Abs(y1c * u1m);
            if (!(scale > 0) || Math.Abs(det) < 1e-9 * scale)
                throw new InvalidOperationException("the marginal and chief paraxial rays are not independent at surface " + first + " (field " + Field + "): set a nonzero field point in OpticStudio.");
            // M = R_out R_in^-1 with R = [[y_m, y_c], [u_m, u_c]]; R_in^-1 = 1/det [[u1c, -y1c], [-u1m, y1m]]
            double a11 = (y2m * u1c - y2c * u1m) / det, a12 = (-y2m * y1c + y2c * y1m) / det;
            double a21 = (u2m * u1c - u2c * u1m) / det, a22 = (-u2m * y1c + u2c * y1m) / det;
            double lu = LensUnitToMeters;
            return new Abcd(a11, a12 * lu, a21 / lu, a22);
        }

        public JsonObject ToJson() => new JsonObject().Set("wavelengthUm", WavelengthUm).Set("field", Field).Set("lensUnitToMeters", LensUnitToMeters).Set("lastSurface", LastSurface)
            .Set("x", AxisToJson(X)).Set("y", AxisToJson(Y));

        public static ParaxialData FromJson(JsonObject o) => new ParaxialData
        {
            WavelengthUm = o.GetDouble("wavelengthUm", double.NaN), Field = o.GetDouble("field", 1), LensUnitToMeters = o.GetDouble("lensUnitToMeters", 1e-3),
            LastSurface = o.GetInt("lastSurface", 0), X = AxisFromJson(o.GetObject("x")), Y = AxisFromJson(o.GetObject("y"))
        };

        private static JsonObject AxisToJson(ParaxialAxis a) => new JsonObject().Set("yMarginal", JsonValue.FromArray(a.YMarginal)).Set("uMarginal", JsonValue.FromArray(a.UMarginal))
            .Set("yChief", JsonValue.FromArray(a.YChief)).Set("uChief", JsonValue.FromArray(a.UChief));

        private static ParaxialAxis AxisFromJson(JsonObject o) => new ParaxialAxis
        {
            YMarginal = o.GetDoubleArray("yMarginal"), UMarginal = o.GetDoubleArray("uMarginal"), YChief = o.GetDoubleArray("yChief"), UChief = o.GetDoubleArray("uChief")
        };
    }

    /// <summary>The export's "paraxial" block: <c>"paraxial": true</c> or <c>{ "field": 1 }</c> (normalised field of the chief ray).</summary>
    public sealed class ParaxialExport
    {
        public double Field { get; set; } = 1;
        public static ParaxialExport FromJson(JsonObject o)
        {
            var p = new ParaxialExport { Field = o.GetDouble("field", 1) };
            if (!(Math.Abs(p.Field) > 0) || Math.Abs(p.Field) > 1) throw new JsonException("export paraxial.field must be nonzero and within -1..1 (normalised field).");
            return p;
        }
    }

    public static class ParaxialReader
    {
        /// <summary>
        /// Reads the paraxial marginal and chief rays of both axes at surfaces 1..last for wavelength number <paramref name="wave"/>
        /// (1-based). Operands (HARDWARE-CHECKLIST.md step 4c): PARX / PARY heights, PARA / PARB / PARC direction cosines; the geometric
        /// slope is cosine / |PARC| and the reduced slope n times that, n the index after the surface (|n|: mirrors give a negative index).
        /// </summary>
        public static ParaxialData Read(IOpticStudio os, int wave, double field)
        {
            int last = os.NumberOfSurfaces - 1;
            var d = new ParaxialData { Field = field, LensUnitToMeters = os.LensUnitToMeters, LastSurface = last, WavelengthUm = os.GetWavelengths(out _)[wave - 1].Um };
            d.X = new ParaxialAxis { YMarginal = new double[last], UMarginal = new double[last], YChief = new double[last], UChief = new double[last] };
            d.Y = new ParaxialAxis { YMarginal = new double[last], UMarginal = new double[last], YChief = new double[last], UChief = new double[last] };
            var n = new double[wave];
            for (int s = 1; s <= last; s++)
            {
                os.GetIndex(s, wave, n);
                double idx = Math.Abs(n[wave - 1]);
                // x: pupil px and field hx; y: py and hy. Marginal: pupil edge, field 0. Chief: field edge, pupil 0.
                Fill(d.X, s, idx, os, wave, true, 0, 1, field, 0);
                Fill(d.Y, s, idx, os, wave, false, 0, 1, field, 0);
            }
            return d;
        }

        private static void Fill(ParaxialAxis a, int s, double idx, IOpticStudio os, int wave, bool isX, double hM, double pM, double hC, double pC)
        {
            (a.YMarginal[s - 1], a.UMarginal[s - 1]) = Ray(os, s, wave, isX, hM, pM, idx);
            (a.YChief[s - 1], a.UChief[s - 1]) = Ray(os, s, wave, isX, hC, pC, idx);
        }

        private static (double Y, double U) Ray(IOpticStudio os, int s, int wave, bool isX, double h, double p, double idx)
        {
            // the other axis' field and pupil are zero, so the ray stays in its own plane (a rotationally symmetric system)
            double hx = isX ? h : 0, hy = isX ? 0 : h, px = isX ? p : 0, py = isX ? 0 : p;
            double y = os.Operand(isX ? "PARX" : "PARY", s, wave, hx, hy, px, py);
            double cosine = os.Operand(isX ? "PARA" : "PARB", s, wave, hx, hy, px, py), c = Math.Abs(os.Operand("PARC", s, wave, hx, hy, px, py));
            if (!(c > 0) || double.IsNaN(y) || double.IsNaN(cosine)) throw new InvalidOperationException("paraxial ray operands returned no ray at surface " + s + ".");
            return (y, idx * cosine / c);
        }

        /// <summary>One line per axis for the export notes: the matrix over surfaces 2..last-1 and the numbers derived from it.</summary>
        public static string Describe(ParaxialData d)
        {
            int a = 2, b = d.LastSurface - 1;
            var sb = new System.Text.StringBuilder();
            sb.Append(string.Format(CultureInfo.InvariantCulture, "paraxial ABCD (reduced, surfaces {0}..{1}, field {2:G3}, {3:F2} nm):", a, b, d.Field, d.WavelengthUm * 1e3));
            foreach (var ax in new[] { "x", "y" })
            {
                var m = d.Matrix(ax, a, b);
                sb.Append(string.Format(CultureInfo.InvariantCulture, " {0}: {1}, f = {2:G6} mm;", ax, m, m.EffectiveFocalLengthM * 1e3));
            }
            return sb.ToString().TrimEnd(';');
        }
    }
}
