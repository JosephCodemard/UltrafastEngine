using System;
using System.Collections.Generic;
using System.Linq;

namespace UltrafastEngine.Zemax
{
    /// <summary>
    /// A tiny analytic stand-in for OpticStudio (tests and demos without Zemax): exact straight-line chief-ray
    /// geometry for a few hand-built systems, with Zemax conventions (index of the medium after each surface,
    /// negative after a mirror; OPL without grating phase; 1-based wavelengths; a wavelength-count limit).
    ///   "treacy": grating pair (1200 l/mm, 40 deg) followed by a 10 mm fused-silica slab;
    ///   "mpc":    an argon-filled Herriott-type cell, 8 mirrors, 500 mm passes, focus mid-pass;
    ///   "lens":   a thick biconvex fused-silica lens (R1 = 50 mm, R2 = -60 mm, 8 mm) in air, object at infinity, for the paraxial
///             operands PARX / PARY / PARA / PARB / PARC (the fake traces them surface by surface, independent of the ABCD code);
///   "prisms": a pair of fused-silica Brewster prisms at minimum deviation for 0.8 um (apex 2 atan(1/n)), tip to tip distance
///             GratingSeparationMm, the beam through both apices at 0.8 um; exact refraction of every wavelength (Snell's law);
///   "martinez": a Martinez stretcher: two 1200 l/mm gratings (40 deg) and two facing concave mirrors (R = 2000 mm, 2 f apart),
///             the gratings GratingSeparationMm in front of their mirror (a = b), exact reflection on the spheres;
///   "slab":   a single 5 mm fused-silica plate at 10 deg incidence with an AR-coated front.
    /// </summary>
    public sealed class FakeOpticStudio : IOpticStudio, ISurfaceEditor
    {
        public static int MaxWaves = 24;
        public string Kind { get; }
        public readonly List<SurfaceRow> Rows = new List<SurfaceRow>();
        private readonly List<(double Um, double Weight)> _waves = new List<(double, double)> { (0.78, 0.3), (0.888, 0.3), (0.99, 0.3) };
        private int _primary = 2;
        private Func<int, double, double[]> _pos, _dir, _normal;
        private Func<int, double, double> _idx;
        private Func<int, double> _gbRadius, _gbWaist;
        private Func<int, double, int> _vignette = (s, l) => 0;
        public double GratingSeparationMm { get; }
        public int OperandCalls { get; private set; }
        /// <summary>Gradient 1 surfaces written through <see cref="ISurfaceEditor"/>: surface -> (n0, Nr2, deltaT).</summary>
        public readonly Dictionary<int, (double N0, double Nr2, double DeltaT)> Gradients = new Dictionary<int, (double, double, double)>();
        public void SetGradient1(int surface, double n0, double nr2, double deltaT) { Gradients[surface] = (n0, nr2, deltaT); if (surface < Rows.Count) Rows[surface].TypeName = "Gradient1"; }

        public FakeOpticStudio(string kind = "treacy", double gratingSeparationMm = 100)
        {
            Kind = kind.ToLowerInvariant();
            GratingSeparationMm = gratingSeparationMm;
            switch (Kind)
            {
                case "mpc": BuildMpc(); break;
                case "slab": BuildSlab(); break;
                case "lens": BuildLens(); break;
                case "prisms": BuildPrisms(); break;
                case "martinez": BuildMartinez(); break;
                default: BuildTreacy(); break;
            }
        }

        public static double SilicaIndex(double um)
        {
            double l2 = um * um;
            return Math.Sqrt(1 + 0.6961663 * l2 / (l2 - 0.0684043 * 0.0684043) + 0.4079426 * l2 / (l2 - 0.1162414 * 0.1162414) + 0.8974794 * l2 / (l2 - 9.896161 * 9.896161));
        }

        private void Add(string material = "", string comment = "", string type = "Standard", double thickness = 0, double semiDiameter = double.NaN, string coating = "")
            => Rows.Add(new SurfaceRow { Index = Rows.Count, Material = material, Comment = comment, TypeName = type, Thickness = thickness, SemiDiameter = semiDiameter, Coating = coating });

        private void BuildTreacy()
        {
            double d = 1e-3 / 1200 * 1e3, G = GratingSeparationMm, gam = 40 * Math.PI / 180;
            Add(thickness: 1e10);
            Add(comment: "start");
            Add(type: "DiffractionGrating", comment: "G1", material: "MIRROR");
            Add(type: "DiffractionGrating", comment: "G2", material: "MIRROR", thickness: 150);
            Add(comment: "out plane", thickness: 20);
            Add(material: "F_SILICA", thickness: 10, semiDiameter: 12.5);
            Add(thickness: 20);
            Add(comment: "image");
            var kin = new[] { Math.Sin(gam), 0, Math.Cos(gam) };
            Func<double, double> thd = um => Math.Asin(um * 1e-3 / d - Math.Sin(gam));
            Func<double, double[]> p2 = um => { double t = G / Math.Cos(thd(um)); return new[] { -t * Math.Sin(thd(um)), 0, t * Math.Cos(thd(um)) }; };
            var r0 = new[] { 500 * kin[0], 0, 2 * G + 500 * kin[2] };
            _pos = (s, um) =>
            {
                if (s <= 2) return new[] { 0.0, 0, 0 };
                if (s == 3) return p2(um);
                var p = p2(um); double L2 = (r0[0] - p[0]) * kin[0] + (r0[2] - p[2]) * kin[2];
                double extra = s == 4 ? 0 : s == 5 ? 20 : s == 6 ? 30 : 50;
                return new[] { p[0] + (L2 + extra) * kin[0], 0, p[2] + (L2 + extra) * kin[2] };
            };
            _dir = (s, um) => s == 0 || s == 1 ? new[] { -Math.Sin(gam), 0, -Math.Cos(gam) } : s == 2 ? new[] { -Math.Sin(thd(um)), 0, Math.Cos(thd(um)) } : kin;
            _normal = (s, um) => s == 2 || s == 3 ? new[] { 0.0, 0, 1 } : kin;
            _idx = (s, um) => s == 5 ? SilicaIndex(um) : (s == 2 || s == 3 ? -1.0 : 1.0);
            _gbRadius = s => 2.0; _gbWaist = s => 2.0;
            _vignette = (s, um) => um > 1.15 ? 3 : 0;
        }

        private void BuildMpc()
        {
            const int P = 8; double L = 500, w0 = 0.2, lam = 1.03e-3, zr = Math.PI * w0 * w0 / lam, wm = w0 * Math.Sqrt(1 + Math.Pow(0.5 * L / zr, 2));
            Add(thickness: 1e10);
            Add(material: "ARGON", comment: "entrance", thickness: L);
            for (int k = 0; k < P; k++) Add(material: "MIRROR", comment: "MPC_MIRROR", thickness: (k % 2 == 0) ? -L : L, semiDiameter: 25.4);
            Add(comment: "exit", thickness: 10);
            Add(comment: "image");
            int last = Rows.Count - 1;
            _pos = (s, um) =>
            {
                if (s <= 1) return new[] { 0.0, 0, 0 };
                if (s <= P + 1) { int k = s - 1; return new[] { 0.5 * k, 0, (k % 2 == 1) ? L : 0 }; }
                var pm = new[] { 0.5 * P, 0, (P % 2 == 1) ? L : 0.0 }; double dz = (P % 2 == 1) ? -1 : 1;
                return new[] { pm[0], 0, pm[2] + dz * (s == P + 2 ? L : L + 10) };
            };
            _dir = (s, um) =>
            {
                var a = _pos(Math.Min(s + 1, last), um); var b = _pos(s, um);
                var v = new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] }; double n = Math.Sqrt(v.Sum(x => x * x));
                return n > 0 ? v.Select(x => x / n).ToArray() : new[] { 0.0, 0, 1 };
            };
            _normal = (s, um) => new[] { 0.0, 0, (s % 2 == 0) ? -1.0 : 1.0 };
            _idx = (s, um) => (s >= 2 && s <= P + 1) ? -1.0 : 1.0;
            _gbRadius = s => wm; _gbWaist = s => w0;
        }


        // ---------------------------------------------------------------- prism pair and Martinez stretcher (WP Z4)
        /// <summary>Carrier of the "prisms" fake: the prisms are at Brewster incidence and minimum deviation for it (um).</summary>
        public const double PrismCarrierUm = 0.8;
        /// <summary>The "martinez" fake: groove density (lines/mm), angle of incidence on the first grating (deg), carrier (um) and the focal length (mm)
        /// of each mirror (radius 2 f); both gratings stand <see cref="GratingSeparationMm"/> from their mirror.</summary>
        public const double MartinezLinesPerMm = 1200, MartinezAoiDeg = 40, MartinezCarrierUm = 1.03, MartinezFocalLengthMm = 1000;

        private readonly Dictionary<double, (double[][] Pos, double[][] Dir, double[][] Nrm)> _rays = new Dictionary<double, (double[][], double[][], double[][])>();

        private static double[] V(double x, double z) => new[] { x, 0.0, z };
        private static double Dot2(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1];
        private static double[] Rot2(double[] v, double a) => new[] { Math.Cos(a) * v[0] - Math.Sin(a) * v[1], Math.Sin(a) * v[0] + Math.Cos(a) * v[1] };

        /// <summary>Vector refraction in the (x, z) plane: normal o of the face (either sign), index ni before and nt after.</summary>
        private static double[] Refract2(double[] k, double[] o, double ni, double nt)
        {
            var nn = Dot2(k, o) < 0 ? o : new[] { -o[0], -o[1] };
            double r = ni / nt, ci = -Dot2(k, nn), ct = Math.Sqrt(1 - r * r * (1 - ci * ci));
            return new[] { r * k[0] + (r * ci - ct) * nn[0], r * k[1] + (r * ci - ct) * nn[1] };
        }

        private void BuildPrisms()
        {
            Add(thickness: 1e10);
            Add(comment: "start");
            Add(material: "F_SILICA", comment: "P1 face 1", type: "Standard");
            Add(comment: "P1 face 2");
            Add(material: "F_SILICA", comment: "P2 face 1");
            Add(comment: "P2 face 2", thickness: 100);
            Add(comment: "out plane", thickness: 50);
            Add(comment: "image");
            double nB = SilicaIndex(PrismCarrierUm), apex = 2 * Math.Atan(1 / nB), thB = Math.Atan(nB), L = GratingSeparationMm;
            var z = new[] { 0.0, 1.0 };
            var o1 = new[] { -Math.Sin(thB), -Math.Cos(thB) };
            var o2 = Rot2(o1, -(Math.PI - apex));
            var ex0 = Refract2(Refract2(z, o1, 1, nB), o2, nB, 1);
            var t2 = new[] { L * ex0[0], L * ex0[1] };
            double zref = 2 * L + 200;
            // P1 is entered at its apex (no glass), P2 is the same prism inverted with the faces parallel to those of P1: the
            // phase path is const + L cos(beta), beta the angle of the ray to the apex line (Fork, Martinez, Gordon, Opt. Lett. 9, 150 (1984)).
            Func<double, (double[][], double[][], double[][])> trace = um =>
            {
                double n = SilicaIndex(um);
                var k1 = Refract2(z, o1, 1, n); var k2 = Refract2(k1, o2, n, 1);
                double s = Dot2(t2, o2) / Dot2(k2, o2);
                var h = new[] { s * k2[0], s * k2[1] };
                var k3 = Refract2(k2, o2, 1, n);
                double t = Dot2(new[] { t2[0] - h[0], t2[1] - h[1] }, o1) / Dot2(k3, o1);
                var x = new[] { h[0] + t * k3[0], h[1] + t * k3[1] };
                var k4 = Refract2(k3, o1, n, 1);
                double u = (zref - x[1]) / k4[1];
                var pos = new[] { V(0, 0), V(0, 0), V(0, 0), V(0, 0), V(h[0], h[1]), V(x[0], x[1]), V(x[0] + u * k4[0], zref), V(x[0] + u * k4[0], zref) };
                var dir = new[] { V(z[0], z[1]), V(z[0], z[1]), V(k1[0], k1[1]), V(k2[0], k2[1]), V(k3[0], k3[1]), V(k4[0], k4[1]), V(k4[0], k4[1]), V(k4[0], k4[1]) };
                var nrm = new[] { V(0, 1), V(0, 1), V(o1[0], o1[1]), V(o2[0], o2[1]), V(-o2[0], -o2[1]), V(o1[0], o1[1]), V(k4[0], k4[1]), V(k4[0], k4[1]) };
                return (pos, dir, nrm);
            };
            UseTrace(trace);
            _idx = (s, um) => s == 2 || s == 4 ? SilicaIndex(um) : 1.0;
            _gbRadius = s => 2.0; _gbWaist = s => 2.0;
        }

        private void BuildMartinez()
        {
            Add(thickness: 1e10);
            Add(comment: "start");
            Add(type: "DiffractionGrating", comment: "G1", material: "MIRROR");
            Add(comment: "M1", material: "MIRROR", semiDiameter: 100);
            Add(comment: "M2", material: "MIRROR", semiDiameter: 100);
            Add(type: "DiffractionGrating", comment: "G2", material: "MIRROR", thickness: 100);
            Add(comment: "out plane", thickness: 50);
            Add(comment: "image");
            double d = 1.0 / MartinezLinesPerMm, gam = MartinezAoiDeg * Math.PI / 180, f = MartinezFocalLengthMm, R = 2 * f, a = GratingSeparationMm, b = GratingSeparationMm;
            double th0 = Math.Asin(MartinezCarrierUm * 1e-3 / d - Math.Sin(gam));
            var t1 = new[] { Math.Cos(th0), Math.Sin(th0) }; var n1 = new[] { -Math.Sin(th0), Math.Cos(th0) };
            // G2 is parallel to the image of G1 in the telescope (the image is mirrored across the axis): the stretcher geometry
            var n2 = new[] { -Math.Sin(th0), -Math.Cos(th0) }; var t2 = new[] { Math.Cos(th0), -Math.Sin(th0) };
            var kin = new[] { -Math.Sin(gam) * t1[0] - Math.Cos(gam) * n1[0], -Math.Sin(gam) * t1[1] - Math.Cos(gam) * n1[1] };
            var kout2 = new[] { Math.Sin(gam - th0), -Math.Cos(gam - th0) };
            var q = new[] { 0.0, a - 2 * f + b };
            var pref = new[] { q[0] + 100 * kout2[0], q[1] + 100 * kout2[1] };
            Func<double[], double[], double[], (double T, double[] P, double[] N, double[] K)> mirror = (r0, k, c) =>
            {
                double wx = r0[0] - c[0], wz = r0[1] - c[1], wk = wx * k[0] + wz * k[1], t = -wk + Math.Sqrt(wk * wk - (wx * wx + wz * wz) + R * R);
                var p = new[] { r0[0] + t * k[0], r0[1] + t * k[1] };
                var n = new[] { (p[0] - c[0]) / R, (p[1] - c[1]) / R };
                double kn = Dot2(k, n);
                return (t, p, n, new[] { k[0] - 2 * kn * n[0], k[1] - 2 * kn * n[1] });
            };
            Func<double, (double[][], double[][], double[][])> trace = um =>
            {
                double td = Math.Asin(um * 1e-3 / d - Math.Sin(gam)), dl = td - th0;
                var k = new[] { Math.Sin(dl), Math.Cos(dl) };
                var m1 = mirror(new[] { 0.0, 0.0 }, k, new[] { 0.0, a - R });
                var m2 = mirror(m1.P, m1.K, new[] { 0.0, a });
                double s = Dot2(new[] { q[0] - m2.P[0], q[1] - m2.P[1] }, n2) / Dot2(m2.K, n2);
                var g2 = new[] { m2.P[0] + s * m2.K[0], m2.P[1] + s * m2.K[1] };
                double u = Dot2(new[] { pref[0] - g2[0], pref[1] - g2[1] }, kout2);
                var pout = new[] { g2[0] + u * kout2[0], g2[1] + u * kout2[1] };
                var pos = new[] { V(0, 0), V(0, 0), V(0, 0), V(m1.P[0], m1.P[1]), V(m2.P[0], m2.P[1]), V(g2[0], g2[1]), V(pout[0], pout[1]), V(pout[0], pout[1]) };
                var dir = new[] { V(kin[0], kin[1]), V(kin[0], kin[1]), V(k[0], k[1]), V(m1.K[0], m1.K[1]), V(m2.K[0], m2.K[1]), V(kout2[0], kout2[1]), V(kout2[0], kout2[1]), V(kout2[0], kout2[1]) };
                var nrm = new[] { V(n1[0], n1[1]), V(n1[0], n1[1]), V(n1[0], n1[1]), V(m1.N[0], m1.N[1]), V(-m2.N[0], -m2.N[1]), V(n2[0], n2[1]), V(kout2[0], kout2[1]), V(kout2[0], kout2[1]) };
                return (pos, dir, nrm);
            };
            UseTrace(trace);
            _idx = (s, um) => s == 2 || s == 4 ? -1.0 : 1.0;
            _gbRadius = s => 2.0; _gbWaist = s => 2.0;
        }

        /// <summary>Position, direction and normal functions from a per-wavelength trace (cached).</summary>
        private void UseTrace(Func<double, (double[][] Pos, double[][] Dir, double[][] Nrm)> trace)
        {
            Func<double, (double[][] Pos, double[][] Dir, double[][] Nrm)> get = um =>
            {
                if (!_rays.TryGetValue(um, out var r)) { r = trace(um); _rays[um] = r; }
                return r;
            };
            _pos = (s, um) => get(um).Pos[s];
            _dir = (s, um) => get(um).Dir[s];
            _normal = (s, um) => get(um).Nrm[s];
        }

        /// <summary>Surface radii of curvature (lens units, 0 = plane) for the paraxial operands of the "lens" kind.</summary>
        public readonly Dictionary<int, double> Radii = new Dictionary<int, double>();
        /// <summary>Field angle (rad) of normalised field 1 and semi-diameter of the pupil (lens units, at surface 1) of the fake's paraxial rays.</summary>
        public double FieldAngleRad { get; set; } = 5 * Math.PI / 180;
        public double PupilRadius { get; set; } = 5;

        private void BuildLens()
        {
            Add(thickness: 1e10);
            Add(comment: "start", thickness: 20);
            Add(material: "F_SILICA", comment: "lens front", thickness: 8, semiDiameter: 12.7);
            Add(comment: "lens back", thickness: 40, semiDiameter: 12.7);
            Add(comment: "image");
            Radii[2] = 50; Radii[3] = -60;
            double[] z = { 0, 0, 20, 28, 68 };
            var k0 = new[] { 0.0, 0, 1 };
            _pos = (s, um) => new[] { 0.0, 0, z[s] };
            _dir = (s, um) => k0;
            _normal = (s, um) => k0;
            _idx = (s, um) => s == 2 ? SilicaIndex(um) : 1.0;
            _gbRadius = s => 1.0; _gbWaist = s => 1.0;
        }

        /// <summary>Paraxial ray of one axis after surface s: height and GEOMETRIC slope (normalised field h, pupil p). Spherical surfaces,
        /// n' u' = n u - y (n' - n) / R, transfer y += u t.</summary>
        private (double Y, double U) ParaxialRay(int s, double um, double h, double p)
        {
            double y = p * PupilRadius, u = h * Math.Tan(FieldAngleRad);
            for (int k = 2; k <= s; k++)
            {
                y += u * Rows[k - 1].Thickness;
                double nb = _idx(k - 1, um), na = _idx(k, um);
                double power = Radii.TryGetValue(k, out var r) && r != 0 ? (na - nb) / r : 0;
                u = (nb * u - y * power) / na;
            }
            return (y, u);
        }

        private double ParaxialOperand(string type, int s, int wave, double hx, double hy, double px, double py)
        {
            if (Kind != "lens") throw new NotSupportedException("fake OpticStudio '" + Kind + "' has no paraxial rays");
            double um = _waves[wave - 1].Um;
            var rx = ParaxialRay(s, um, hx, px); var ry = ParaxialRay(s, um, hy, py);
            double c = 1 / Math.Sqrt(1 + rx.U * rx.U + ry.U * ry.U);
            switch (type)
            {
                case "PARX": return rx.Y;
                case "PARY": return ry.Y;
                case "PARA": return rx.U * c;
                case "PARB": return ry.U * c;
                default: return c;
            }
        }

        private void BuildSlab()
        {
            double th = 10 * Math.PI / 180, t = 5;
            Add(thickness: 1e10);
            Add(comment: "start", thickness: 50);
            Add(material: "F_SILICA", comment: "plate front", thickness: t, semiDiameter: 12.7, coating: "AR1030");
            Add(comment: "plate back", thickness: 50, semiDiameter: 12.7);
            Add(comment: "image");
            var k0 = new[] { 0.0, 0, 1 };
            var nrm = new[] { Math.Sin(th), 0, Math.Cos(th) }; // tilted plate
            _pos = (s, um) =>
            {
                double n = SilicaIndex(um), tt = Math.Asin(Math.Sin(th) / n);
                double inside = t / Math.Cos(tt); // geometric path inside the tilted plate
                if (s <= 1) return new[] { 0.0, 0, 0 };
                if (s == 2) return new[] { 0.0, 0, 50 };
                var din = new[] { Math.Sin(th - tt) * -1, 0, Math.Cos(th - tt) }; // refracted direction (approx. in x-z plane)
                var p3 = new[] { inside * din[0], 0, 50 + inside * din[2] };
                if (s == 3) return p3;
                return new[] { p3[0], 0, p3[2] + 50 };
            };
            _dir = (s, um) =>
            {
                double n = SilicaIndex(um), tt = Math.Asin(Math.Sin(th) / n);
                return s == 2 ? new[] { -Math.Sin(th - tt), 0, Math.Cos(th - tt) } : k0;
            };
            _normal = (s, um) => nrm;
            _idx = (s, um) => s == 2 ? SilicaIndex(um) : 1.0;
            _gbRadius = s => 1.0; _gbWaist = s => 1.0;
        }

        // ---------------------------------------------------------------- IOpticStudio
        public string SystemFile => "FAKE_" + Kind + ".zos";
        public double LensUnitToMeters => 1e-3;
        public double TemperatureC => 20;
        public double PressureAtm => 1;
        public int NumberOfSurfaces => Rows.Count;
        public SurfaceRow GetSurface(int index) => Rows[index];

        public IReadOnlyList<(double Um, double Weight)> GetWavelengths(out int primary) { primary = _primary; return _waves.ToList(); }

        public int SetWavelengths(IReadOnlyList<double> um)
        {
            int n = Math.Min(um.Count, MaxWaves);
            _waves.Clear();
            for (int i = 0; i < n; i++) _waves.Add((um[i], 1.0));
            _primary = 1;
            return n;
        }

        public void RestoreWavelengths(IReadOnlyList<(double Um, double Weight)> waves, int primary)
        {
            _waves.Clear(); _waves.AddRange(waves); _primary = primary;
        }

        private double Opl(int s, double um)
        {
            double opl = 0;
            for (int k = 2; k <= s; k++)
            {
                var a = _pos(k - 1, um); var b = _pos(k, um); var dv = _dir(k - 1, um);
                opl += Math.Abs(_idx(k - 1, um)) * ((b[0] - a[0]) * dv[0] + (b[1] - a[1]) * dv[1] + (b[2] - a[2]) * dv[2]);
            }
            return opl;
        }

        public ChiefRayHit[] TraceChief(int toSurface, int numberOfWaves)
        {
            var r = new ChiefRayHit[numberOfWaves];
            for (int w = 0; w < numberOfWaves; w++)
            {
                double um = _waves[w].Um;
                var p = _pos(toSurface, um); var d = _dir(toSurface, um);
                r[w] = new ChiefRayHit { X = p[0], Y = p[1], Z = p[2], L = d[0], M = d[1], N = d[2], Opl = Opl(toSurface, um) };
                int v = _vignette(toSurface, um); if (v != 0 && v <= toSurface) r[w].Vignette = v;
                for (int k = 1; k <= toSurface; k++) if (_pos(k, um).Any(double.IsNaN)) { r[w].Error = 2; break; }
            }
            return r;
        }

        public double[] GlobalMatrix(int surface) => new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };

        public void GetIndex(int surface, int numberOfWaves, double[] dest)
        {
            for (int i = 0; i < numberOfWaves; i++) dest[i] = _idx(surface, _waves[i].Um);
        }

        public double Operand(string type, int surface, int wave, double hx = 0, double hy = 0, double px = 0, double py = 0, double ex = 0, double ey = 0)
        {
            OperandCalls++;
            if (type == "PARX" || type == "PARY" || type == "PARA" || type == "PARB" || type == "PARC") return ParaxialOperand(type, surface, wave, hx, hy, px, py);
            double um = _waves[wave - 1].Um;
            var p = _pos(surface, um); var d = _dir(surface, um);
            switch (type)
            {
                case "RAGX": return p[0];
                case "RAGY": return p[1];
                case "RAGZ": return p[2];
                case "RAGA": return d[0];
                case "RAGB": return d[1];
                case "RAGC": return d[2];
                case "RENA": return _normal(surface, um)[0];
                case "RENB": return _normal(surface, um)[1];
                case "RENC": return _normal(surface, um)[2];
                case "RAID":
                {
                    var kin = _dir(surface - 1, um); var n = _normal(surface, um);
                    double c = Math.Abs(kin[0] * n[0] + kin[1] * n[1] + kin[2] * n[2]);
                    return Math.Acos(Math.Min(1, c)) * 180 / Math.PI;
                }
            }
            throw new NotSupportedException("fake OpticStudio does not implement operand " + type);
        }

        /// <summary>Zernike Standard Coefficients the fake returns (index 0 = Z1, waves); null: the fake has none (the read throws).
        /// Terms above maxTerm are cut, missing ones are zero, as OpticStudio would fit them.</summary>
        public double[] ZernikeNollWaves { get; set; }
        /// <summary>Entrance / exit pupil radius (lens units) returned with the coefficients.</summary>
        public double EntrancePupilRadius { get; set; } = 5.0;
        public double ExitPupilRadius { get; set; } = 5.0;
        public int ZernikeCalls { get; private set; }

        public ZernikeStandardData ReadZernikeStandard(int field, int wave, int maxTerm, int sampling)
        {
            ZernikeCalls++;
            if (ZernikeNollWaves == null) throw new NotSupportedException("fake OpticStudio '" + Kind + "' has no Zernike data");
            if (wave < 1 || wave > _waves.Count) throw new ArgumentOutOfRangeException(nameof(wave));
            var c = new double[maxTerm];
            for (int j = 0; j < maxTerm && j < ZernikeNollWaves.Length; j++) c[j] = ZernikeNollWaves[j];
            return new ZernikeStandardData { NollWaves = c, WavelengthUm = _waves[wave - 1].Um, Field = field, Sampling = sampling, EntrancePupilRadius = EntrancePupilRadius, ExitPupilRadius = ExitPupilRadius };
        }

        public double[] EvaluateRows(IReadOnlyList<OperandRow> rows) =>
            rows.Select(r => r.Type == "GBPS" ? _gbRadius((int)r.Params[0]) : r.Type == "GBPW" ? _gbWaist((int)r.Params[0]) : throw new NotSupportedException(r.Type)).ToArray();
    }
}
