// ThinFilmFields.cs -- the field inside a thin-film multilayer (exact forward and backward waves per layer) and the Level 1 weights of a
// nonlinear coating (work packages K5, moved to the core in K8a so that the coatings plugin and the fitting plugin's `coating` operator share it).
//
// Main classes
//   FilmStack            incident, substrate, layers (+ names); FilmStack.FromJson(spec, materials, origin) reads the JSON form of the coatings plugin.
//   ThinFilmFields       static: Solve(incident, substrate, layers, omega, xi, p) -> PolSolution (r, t, the field of every layer).
//   PolSolution         r, t, the tangential fields at every interface, LayerFields, the interface fluxes.
//   LayerField           E(y) = p e^{i beta y} + q e^{-i beta y} for B and C of one layer; Integral(wB, wC, power), ProductIntegral(other, ...), At(y).
//   CoatingNonlinearity  static: Weights(...) -> NonlinearWeights: the Kerr path n2Leff(omega) = sum_l n2_l int eta(z, omega_c) w(z, omega) dz, the
//                        local intensity enhancement eta and the K-photon integrals of the carrier layers (docs/plugins/coatings.md#level-1-nonlinear-coating).
//   CoatingTimeScale     where Level 1 holds: chi = |GD(omega_c)| / tau_TL, LevelOneChiLimit (0.06, fitted from the experiment of tests/CoatingStackTimeExperiment.cs),
//                        LevelOneWarning(where, gd, tauTL) (docs/plugins/coatings.md#where-level-1-holds).
//
// Conventions (as ThinFilm in Interfaces.cs): exp(-i omega t); r = (eta0 B - C)/(eta0 B + C); r_s = r_p at normal incidence; fields relative to an
// incident field of unit vector amplitude, so |E|^2 is the field enhancement. xi = n0 sin(theta0) is the invariant.
// Level 1 weights: the reflected phase of a lossless stack moves by d phi = (k0 / (n0 cos theta0)) int n dn |E|^2 dz for an index change dn(z)
// (first-order perturbation, d r = i k0^2 / (2 beta0) int d eps E^2 dz with E^2 / r = |E|^2 when |r| = 1); a Kerr layer has dn = n2 I eta(z) with
// eta = (n / n0) |E(z, omega_c)|^2 the local intensity over the incident intensity.
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    /// <summary>Attenuation giving a constant extinction coefficient k at every frequency (alpha = 2 omega k / c).</summary>
    public sealed class ConstantExtinction : IAttenuation
    {
        public double K { get; }
        public ConstantExtinction(double k) { K = k; }
        public string Description => "constant k = " + K.ToString("G6", System.Globalization.CultureInfo.InvariantCulture);
        public void Evaluate(double[] omega, double[] a) { for (int i = 0; i < omega.Length; i++) a[i] = 2 * omega[i] * K / PhysicalConstants.SpeedOfLightMPerS; }
    }

    /// <summary>An incident medium, a layer list and a substrate, read from the JSON form of the coatings plugin (also the <c>stack</c> of the fitting
    /// plugin's <c>coating</c> operator).</summary>
    public sealed class FilmStack
    {
        public Material Incident { get; set; }
        public Material Substrate { get; set; }
        public List<FilmLayer> Layers { get; set; } = new List<FilmLayer>();
        public List<string> LayerNames { get; set; } = new List<string>();

        /// <summary>A material of constant index n (and extinction k).</summary>
        public static Material Constant(double n, double k = 0, string name = null) =>
            new Material { Name = name ?? ("n=" + n.ToString("G4", System.Globalization.CultureInfo.InvariantCulture)), Index = new ConstantIndex(n), Attenuation = k > 0 ? new ConstantExtinction(k) : null };

        /// <summary>
        /// Reads {"incident": "Air", "substrate": "FusedSilica", "layers": [{"material": "Ta2O5_film", "thicknessM": 1e-7} | {"material": ..., "qwot": 1} |
        /// {"n": 2.1, "k": 0, "thicknessM": ...}], "designWavelengthM": ...}, or {"kind": "quarterWave", "design": "(HL)^20 H", "H": ..., "L": ...}.
        /// A material is a name (resolved by <paramref name="materials"/>), a number (constant index) or an object {"n": .., "k": ..}.
        /// </summary>
        public static FilmStack FromJson(JsonObject o, Func<string, Material> materials, string origin = "stack")
        {
            if (o == null) throw new JsonException(origin + ": the request needs a \"stack\" object.");
            double designL = o.GetDouble("designWavelengthM", 1e-6);
            var s = new FilmStack
            {
                Incident = ResolveMaterial(o.Has("incident") ? o["incident"] : (JsonValue)"Air", materials, origin + " incident"),
                Substrate = ResolveMaterial(o.Has("substrate") ? o["substrate"] : (JsonValue)"FusedSilica", materials, origin + " substrate")
            };
            string kind = o.GetString("kind", "stack");
            if (kind.Equals("quarterWave", StringComparison.OrdinalIgnoreCase))
            {
                var sym = new Dictionary<char, Material>
                {
                    ['H'] = ResolveMaterial(o.Has("H") ? o["H"] : (JsonValue)"Ta2O5_film", materials, origin + " H"),
                    ['L'] = ResolveMaterial(o.Has("L") ? o["L"] : (JsonValue)"SiO2_film", materials, origin + " L")
                };
                if (o.Has("M")) sym['M'] = ResolveMaterial(o["M"], materials, origin + " M");
                s.Layers = CoatingFactory.ExpandDesign(o.GetRequiredString("design", origin), sym, designL, origin);
                s.LayerNames = s.Layers.ConvertAll(l => l.Material.Name);
                return s;
            }
            if (!kind.Equals("stack", StringComparison.OrdinalIgnoreCase)) throw new JsonException(origin + ": kind must be \"stack\" or \"quarterWave\" (got \"" + kind + "\").");
            var arr = o.GetArray("layers") ?? new JsonArray();
            int i = 0;
            foreach (var lv in arr)
            {
                var lo = lv.AsObject();
                var m = lo.Has("material") ? ResolveMaterial(lo["material"], materials, origin + " layer " + i) : Constant(lo.GetRequiredDouble("n", origin + " layer " + i), lo.GetDouble("k", 0));
                double d;
                if (lo.Has("thicknessM")) d = lo.GetDouble("thicknessM", 0);
                else if (lo.Has("qwot")) d = lo.GetDouble("qwot", 1) * designL / (4 * m.IndexAt(2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / designL));
                else throw new JsonException(origin + " layer " + i + ": give thicknessM (m) or qwot (quarter-waves at designWavelengthM).");
                if (!(d >= 0)) throw new JsonException(origin + " layer " + i + ": thicknessM must be >= 0.");
                s.Layers.Add(new FilmLayer { Material = m, ThicknessM = d });
                s.LayerNames.Add(lo.GetString("name", null) ?? m.Name);
                i++;
            }
            return s;
        }

        /// <summary>A material from a JSON value: a name (through <paramref name="materials"/>), a constant index (number) or {"n": .., "k": ..}.</summary>
        public static Material ResolveMaterial(JsonValue v, Func<string, Material> materials, string origin)
        {
            if (v.Kind == JsonKind.String) return materials(v.AsString());
            if (v.Kind == JsonKind.Number) return Constant(v.AsDouble());
            var o = v.AsObject();
            return Constant(o.GetRequiredDouble("n", origin), o.GetDouble("k", 0), o.GetString("name", null));
        }
    }

    /// <summary>The field of one layer: for the tangential combinations B (electric) and C (magnetic / Y0) at height y above the layer bottom,
    /// X(y) = p e^{i beta y} + q e^{-i beta y}, beta = k0 N cos(theta). The integrals over y use closed forms.</summary>
    public sealed class LayerField
    {
        public Complex Beta { get; set; }
        public double ThicknessM { get; set; }
        public Complex PB, QB, PC, QC;
        /// <summary>Weights turning (|B|^2, |C|^2) into |E|^2 (vector) and |H/Y0|^2 for this layer and polarisation.</summary>
        public double EofB, EofC, HofB, HofC;
        public double N, Ng;
        /// <summary>The complex index of the layer at this frequency.</summary>
        public Complex Nc;
        public bool IsSubstrateTail;

        public (Complex B, Complex C) At(double y)
        {
            var ep = Complex.Exp(Complex.ImaginaryOne * Beta * y); var em = Complex.Exp(-Complex.ImaginaryOne * Beta * y);
            return (PB * ep + QB * em, PC * ep + QC * em);
        }
        /// <summary>|E(y)|^2 relative to the incident field.</summary>
        public double IntensityAt(double y)
        {
            var (b, c) = At(y);
            return EofB * (b.Real * b.Real + b.Imaginary * b.Imaginary) + EofC * (c.Real * c.Real + c.Imaginary * c.Imaginary);
        }
        public double EnergyDensityIntegrand(double y, out double e2)
        {
            var (b, c) = At(y);
            double bb = b.Real * b.Real + b.Imaginary * b.Imaginary, cc = c.Real * c.Real + c.Imaginary * c.Imaginary;
            e2 = EofB * bb + EofC * cc;
            return N * (2 * Ng - N) * e2 + (HofB * bb + HofC * cc);
        }

        /// <summary>(e^x - 1) / x, with its series near 0.</summary>
        internal static Complex Phi(Complex x) => Complex.Abs(x) < 1e-8 ? 1 + x / 2 + x * x / 6 : (Complex.Exp(x) - 1) / x;
        // int_0^d e^{kappa y} y dy
        private static Complex J1(Complex x, double d)
        {
            if (Complex.Abs(x * d) < 1e-3)
            {
                Complex sum = 0, term = d * d / 2; // m = 0: d^2/2
                for (int m = 0; m < 8; m++) { sum += term; term = term * x * d * (m + 2) / ((m + 1) * (m + 3)); }
                return sum;
            }
            var ex = Complex.Exp(x * d);
            return ex * (d / x - 1 / (x * x)) + 1 / (x * x);
        }

        /// <summary>int_0^d y^power (wB |B|^2 + wC |C|^2) dy for power 0 or 1 (a semi-infinite tail uses d = infinity through <see cref="Tail"/>).</summary>
        public double Integral(double wB, double wC, int power)
        {
            double total = 0;
            var cB = new[] { PB, QB }; var cC = new[] { PC, QC };
            for (int a = 0; a < 2; a++)
                for (int b = 0; b < 2; b++)
                {
                    Complex ka = (a == 0 ? 1 : -1) * Beta, kb = (b == 0 ? 1 : -1) * Beta;
                    var kappa = ka - Complex.Conjugate(kb);             // exponent i*kappa y
                    var x = Complex.ImaginaryOne * kappa;
                    Complex I = power == 0 ? ThicknessM * Phi(x * ThicknessM) : J1(x, ThicknessM);
                    total += (wB * (cB[a] * Complex.Conjugate(cB[b])) * I + wC * (cC[a] * Complex.Conjugate(cC[b])) * I).Real;
                }
            return total;
        }

        /// <summary>
        /// Exact int_0^d |E_o(y)|^2 (cB B(y)^2 + cC C(y)^2) dy, with B, C of this layer solution (squared, not modulus squared) and |E_o|^2 = EofB |B_o|^2 +
        /// EofC |C_o|^2 of another solution of the same layer (another frequency or the same one); <paramref name="o"/> = null integrates against 1. A sum
        /// of exponentials, integrated in closed form. With cB = s0^2, cC = -s0^2 xi^2 / N^4 (p) this is the reciprocity integral of E . E^rev.
        /// </summary>
        public Complex SquareProductIntegral(LayerField o, Complex cB, Complex cC)
        {
            if (o != null && Math.Abs(ThicknessM - o.ThicknessM) > 1e-15 * Math.Max(1, ThicknessM)) throw new ArgumentException("the two fields must belong to the same layer");
            double d = ThicknessM;
            // B^2 = PB^2 e^{2 i beta y} + 2 PB QB + QB^2 e^{-2 i beta y}
            var ex = new[] { 2 * Beta, Complex.Zero, -2 * Beta };
            var co = new[] { cB * PB * PB + cC * PC * PC, 2 * (cB * PB * QB + cC * PC * QC), cB * QB * QB + cC * QC * QC };
            Complex total = 0;
            if (o == null)
            {
                for (int m = 0; m < 3; m++) total += co[m] * d * Phi(Complex.ImaginaryOne * ex[m] * d);
                return total;
            }
            var kO = new[] { o.Beta, -o.Beta }; var oB = new[] { o.PB, o.QB }; var oC = new[] { o.PC, o.QC };
            for (int c = 0; c < 2; c++)
                for (int e = 0; e < 2; e++)
                {
                    Complex kc = kO[c] - Complex.Conjugate(kO[e]);
                    Complex s2 = o.EofB * oB[c] * Complex.Conjugate(oB[e]) + o.EofC * oC[c] * Complex.Conjugate(oC[e]);
                    if (s2 == Complex.Zero) continue;
                    for (int m = 0; m < 3; m++) total += co[m] * s2 * d * Phi(Complex.ImaginaryOne * (ex[m] + kc) * d);
                }
            return total;
        }

        /// <summary>cB B(y)^2 + cC C(y)^2 at height y (see <see cref="SquareProductIntegral"/>).</summary>
        public Complex SquareAt(double y, Complex cB, Complex cC) { var (b, c) = At(y); return cB * b * b + cC * c * c; }

        /// <summary>int_0^d f(y) dy by Gauss-Legendre (6 points) on panels no wider than a tenth of the standing-wave half period: the error is below
        /// 1e-12 relative for the smooth integrands used here (powers of |E|^2 times E^2).</summary>
        public double Integrate(Func<double, double> f)
        {
            double d = ThicknessM;
            if (!(d > 0)) return 0;
            double beta = Math.Max(1e-30, Math.Abs(Beta.Real) + Math.Abs(Beta.Imaginary));
            int panels = Math.Max(1, (int)Math.Ceiling(d / (Math.PI / beta / 10)));
            double h = d / panels, sum = 0;
            for (int pnl = 0; pnl < panels; pnl++)
            {
                double y0 = pnl * h;
                for (int j = 0; j < GaussX.Length; j++) sum += GaussW[j] * f(y0 + 0.5 * h * (1 + GaussX[j]));
            }
            return sum * 0.5 * h;
        }

        /// <summary>int_0^d |E(y)|^(2k) dy (<see cref="Integrate"/>).</summary>
        public double PowerIntegral(int k) => Integrate(y => Math.Pow(Math.Max(0, IntensityAt(y)), k));
        private static readonly double[] GaussX = { -0.9324695142031521, -0.6612093864662645, -0.2386191860831969, 0.2386191860831969, 0.6612093864662645, 0.9324695142031521 };
        private static readonly double[] GaussW = { 0.1713244923791704, 0.3607615730481386, 0.4679139345726910, 0.4679139345726910, 0.3607615730481386, 0.1713244923791704 };

        /// <summary>Largest |E|^2 in the layer (sampled at 33 points per standing-wave period, at least 9 per layer).</summary>
        public double PeakIntensity()
        {
            double d = ThicknessM; if (!(d > 0)) return IntensityAt(0);
            double beta = Math.Max(1e-30, Math.Abs(Beta.Real));
            int n = Math.Max(9, (int)Math.Ceiling(33 * d / (Math.PI / beta)));
            double m = 0;
            for (int i = 0; i <= n; i++) m = Math.Max(m, IntensityAt(d * i / n));
            return m;
        }

        /// <summary>Integral of the same quantity over an evanescent half-space (substrate beyond total internal reflection): only e^{i beta y}... decays.</summary>
        public double Tail(double wB, double wC)
        {
            double kap = Beta.Imaginary;   // evanescent: field ~ e^{-kap y}
            return (wB * (PB * Complex.Conjugate(PB)).Real + wC * (PC * Complex.Conjugate(PC)).Real) / (2 * kap);
        }
    }

    /// <summary>The solution for one frequency, angle and polarisation.</summary>
    public sealed class PolSolution
    {
        public Complex R, T;            // R: amplitude reflection; T: power-normalised amplitude transmission (|T|^2 = transmittance)
        public double Reflectance => R.Real * R.Real + R.Imaginary * R.Imaginary;
        public double Transmittance => T.Real * T.Real + T.Imaginary * T.Imaginary;
        public double Absorptance => 1 - Reflectance - Transmittance;
        public Complex Eta0;
        public double IncidentScale;    // tangential amplitude of the unit-vector incident field (1 for s, cos(theta0) for p)
        public List<LayerField> Layers = new List<LayerField>();
        public LayerField Substrate;    // evanescent tail, or null when the substrate wave propagates
        public double Omega, Xi;
        public bool IsP;
        /// <summary>Poynting flux (units of Y0, unit tangential incident amplitude) across interface j (0 = top, n = into the substrate).</summary>
        public double[] FluxAtInterface;
        public double IncidentFlux => 0.5 * Eta0.Real;   // the unit-tangential normalisation of the fields, so a flux ratio is a power fraction
    }

    /// <summary>Transfer-matrix solution with the field of every layer (the same matrices as <see cref="ThinFilm.Evaluate"/>).</summary>
    public static class ThinFilmFields
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private static readonly Complex I = Complex.ImaginaryOne;

        /// <summary>Solves the stack at one frequency; <paramref name="xi"/> = n0 sin(theta0) (real for a lossless incident medium).</summary>
        public static PolSolution Solve(Material incident, Material substrate, IReadOnlyList<FilmLayer> layersIn, double omega, double xi, bool p)
        {
            var n0 = ThinFilm.ComplexIndex(incident, omega);
            var ns = ThinFilm.ComplexIndex(substrate, omega);
            double k0 = omega / C;
            var c0 = ThinFilm.CosTheta(n0, xi); var cs = ThinFilm.CosTheta(ns, xi);
            Complex eta0 = p ? n0 / c0 : n0 * c0, etaS = p ? ns / cs : ns * cs;
            int n = layersIn.Count;
            var Mj = new (Complex a11, Complex a12, Complex a21, Complex a22)[n];
            var Nj = new Complex[n]; var Cj = new Complex[n]; var etaJ = new Complex[n];
            Complex m11 = 1, m12 = 0, m21 = 0, m22 = 1;
            for (int j = 0; j < n; j++)
            {
                var L = layersIn[j];
                var nj = ThinFilm.ComplexIndex(L.Material, omega); var cj = ThinFilm.CosTheta(nj, xi);
                var eta = p ? nj / cj : nj * cj;
                var d = k0 * nj * L.ThicknessM * cj;
                var cd = Complex.Cos(d); var sd = Complex.Sin(d);
                Mj[j] = (cd, -I * sd / eta, -I * eta * sd, cd);
                Nj[j] = nj; Cj[j] = cj; etaJ[j] = eta;
                var (a11, a12, a21, a22) = Mj[j];
                var t11 = m11 * a11 + m12 * a21; var t12 = m11 * a12 + m12 * a22;
                var t21 = m21 * a11 + m22 * a21; var t22 = m21 * a12 + m22 * a22;
                m11 = t11; m12 = t12; m21 = t21; m22 = t22;
            }
            var B = m11 + m12 * etaS; var Cc = m21 + m22 * etaS;
            var den = eta0 * B + Cc;
            var r = (eta0 * B - Cc) / den;
            double norm = Math.Sqrt(Math.Max(0, 4 * eta0.Real * etaS.Real));
            var tphase = 2 * eta0 / den;
            var t = tphase.Magnitude > 0 ? Complex.FromPolarCoordinates(norm / den.Magnitude, tphase.Phase) : Complex.Zero;
            var sol = new PolSolution { R = r, T = t, Eta0 = eta0, Omega = omega, Xi = xi, IsP = p, IncidentScale = p ? c0.Real : 1.0 };

            // fields: unit tangential incident amplitude; field at the substrate side, then upward through the layers
            var ts = (1 + r) / B;
            Complex fB = ts, fC = ts * etaS;
            var layers = new LayerField[n];
            double xi2 = xi * xi;
            for (int j = n - 1; j >= 0; j--)
            {
                var L = layersIn[j];
                var (a11, a12, a21, a22) = Mj[j];
                var beta = k0 * Nj[j] * Cj[j];
                var eta = etaJ[j];
                var lf = new LayerField { Beta = beta, ThicknessM = L.ThicknessM };
                lf.PB = (fB - fC / eta) / 2; lf.QB = (fB + fC / eta) / 2;
                lf.PC = (fC - eta * fB) / 2; lf.QC = (fC + eta * fB) / 2;
                FillWeights(lf, p, xi2, Nj[j], L.Material, omega);
                layers[j] = lf;
                var nB = a11 * fB + a12 * fC; var nC = a21 * fB + a22 * fC;
                fB = nB; fC = nC;
            }
            sol.Layers.AddRange(layers);
            // flux of the Poynting vector across each interface (top of layer j = interface j; last = substrate side): 1/2 Re(B C*)
            var flux = new double[n + 1];
            {
                Complex b = 1 + r, c = eta0 * (1 - r);
                flux[0] = 0.5 * (b * Complex.Conjugate(c)).Real;
                Complex cb = b, cc = c;
                for (int j = 0; j < n; j++)
                {
                    // field at the bottom of layer j from the top: apply M^-1 (det = 1)
                    var (a11, a12, a21, a22) = Mj[j];
                    var nb = a22 * cb - a12 * cc; var nc = -a21 * cb + a11 * cc;
                    cb = nb; cc = nc;
                    flux[j + 1] = 0.5 * (cb * Complex.Conjugate(cc)).Real;
                }
            }
            sol.FluxAtInterface = flux;
            // evanescent substrate (total internal reflection)
            if (Math.Abs((ns * cs).Real) < 1e-9 && (ns * cs).Imaginary > 0)
            {
                var beta = k0 * ns * cs;
                var tail = new LayerField { Beta = beta, ThicknessM = double.PositiveInfinity, PB = ts, QB = 0, PC = ts * etaS, QC = 0, IsSubstrateTail = true };
                FillWeights(tail, p, xi2, ns, substrate, omega);
                sol.Substrate = tail;
            }
            return sol;
        }

        private static void FillWeights(LayerField lf, bool p, double xi2, Complex N, Material m, double omega)
        {
            double n = N.Real;
            lf.N = n; lf.Nc = N; lf.Ng = m.GroupIndexAt(omega);
            double aN4 = Complex.Abs(N); aN4 = aN4 * aN4 * aN4 * aN4;
            if (p) { lf.EofB = 1; lf.EofC = xi2 / aN4; lf.HofB = 0; lf.HofC = 1; }
            else { lf.EofB = 1; lf.EofC = 0; lf.HofB = xi2; lf.HofC = 1; }
        }
    }

    /// <summary>
    /// Where Level 1 of a nonlinear coating holds: chi = |GD(omega_c)| / tau_TL, the stack's group delay at the carrier over the transform-limited FWHM of
    /// the pulse. Level 1 takes the local field as E(z, omega_c) A(t) (the standing wave of the carrier, a stack that answers at once); in a stack whose
    /// group delay is not small against the pulse (chirped mirror, Gires-Tournois) each spectral slice turns at its own depth and is delayed, the internal
    /// pulse is stretched and Level 1 over-estimates the multiphoton generation (by 1 / Q, Q = int int I_loc^K dz dt / (int eta^K dz int I^K dt) of the linear
    /// time-resolved field) and mis-states the Kerr phase and the free-carrier frequency shift. Measured against the 1-D FDTD on a 20-layer quarter-wave
    /// mirror, a 60-layer double-chirped mirror and a Gires-Tournois mirror, 20-600 fs (CoatingStackTimeTests): the density, the Kerr B and the
    /// blue shift of Level 1 are within 10 % of the FDTD when chi is below <see cref="LevelOneChiLimit"/> on all three stacks. Of the candidates
    /// (|GD| / tau, the group-delay spread over the band / tau, |GDD| / tau^2) |GD| / tau brings the three stacks closest together; it does not collapse
    /// them onto one curve (10 % is reached at chi 0.06-0.08 on the quarter-wave mirror, 0.1 on the Gires-Tournois mirror, about 0.3 on the
    /// double-chirped mirror). The experiment and its tables: tests CoatingStackTimeExperiment.cs.
    /// </summary>
    public static class CoatingTimeScale
    {
        /// <summary>chi above which Level 1 is expected to deviate from the FDTD by more than 10 % (density, Kerr B or blue shift) on at least one of the
        /// measured stacks.</summary>
        public const double LevelOneChiLimit = 0.06;

        /// <summary>chi = |group delay at the carrier| / transform-limited FWHM.</summary>
        public static double Chi(double groupDelayS, double transformLimitedFwhmS) => transformLimitedFwhmS > 0 ? Math.Abs(groupDelayS) / transformLimitedFwhmS : double.NaN;

        /// <summary>The warning for chi above the limit (null below it); <paramref name="where"/> names the operator or command.</summary>
        public static string LevelOneWarning(string where, double groupDelayS, double transformLimitedFwhmS)
        {
            double chi = Chi(groupDelayS, transformLimitedFwhmS);
            if (!(chi > LevelOneChiLimit)) return null;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0}: the stack's group delay at the carrier ({1:G3} fs) is {2:G2} of the pulse's transform-limited FWHM ({3:G3} fs), above {4:G2}: the stack does not "
                + "answer at once, and Level 1 (carrier standing wave) is expected to deviate by more than 10 % in the free-carrier density, the blue shift and the Kerr B "
                + "(measured on a double-chirped mirror at 30 fs, chi 1.1: density 3.0 times, blue shift 2.9 times, B 1.9 times the 1-D FDTD's). The limit is set by "
                + "the measured stack that departs first (a quarter-wave mirror at 30 fs); a double-chirped mirror stayed within 10 % up to chi of about 0.3. Check the "
                + "mirror with coatings.nonlinear_compare (Level 3) at this pulse duration",
                where, Math.Abs(groupDelayS) * 1e15, chi, transformLimitedFwhmS * 1e15, LevelOneChiLimit);
        }
    }

    /// <summary>The Level 1 numbers of a nonlinear coating on a frequency axis (see <see cref="CoatingNonlinearity.Weights"/>).</summary>
    public sealed class NonlinearWeights
    {
        /// <summary>n2 Leff(omega) (m^3/W) at each frequency of the axis: sum_l n2_l int eta(z, omega_c) w(z, omega) dz; 0 where the stack could not be solved.</summary>
        public double[] N2LeffM3PerW;
        /// <summary>The same at the carrier omega_c, and per layer.</summary>
        public double N2LeffAtCarrier;
        public double[] LayerN2Leff;
        /// <summary>Largest local intensity enhancement eta = (n / n0) |E|^2 at the carrier, per layer.</summary>
        public double[] LayerPeakEnhancement;
        /// <summary>Phase-weight path int w(z, omega_c) dz per layer (m): the effective path of an index change spread evenly over the layer.</summary>
        public double[] LayerPathM;
        /// <summary>Carrier layers (when asked): their thickness (m), int eta^K dz (m) and the K-photon-weighted phase path int eta^K w dz (m).</summary>
        public double CarrierThicknessM, CarrierEtaKIntegralM, CarrierEtaKPathM;
        /// <summary>Largest eta among the carrier layers.</summary>
        public double CarrierPeakEnhancement;
        /// <summary>|r|^2 at the carrier.</summary>
        public double ReflectanceAtCarrier;
        /// <summary>Frequencies of the axis where the transfer matrix gave no finite weight (the weight is set to 0 there).</summary>
        public int Invalid;
    }

    /// <summary>
    /// Level 1 nonlinear response of a multilayer in reflection. An index change dn(z) moves the reflected phase at omega by
    /// d phi(omega) = (omega / c) int w(z, omega) dn(z) dz, w = n Re[E(z) . E^rev(z) / r] / (n0 cos theta0): the first-order perturbation
    /// d r = (i k0 / (2 n0 cos theta0)) int d eps E . E^rev dz (reciprocity; E^rev = (Ex, -Ez), fields relative to an incident field of unit vector
    /// amplitude), d phi = Im(d r / r). For |r| = 1 and s light w = n |E|^2 / (n0 cos theta0). The Kerr index of layer l is dn = n2_l I eta(z), with
    /// eta = (n / n0) |E(z, omega_c)|^2 the local intensity over the incident intensity at the carrier, so the coating acts as a thin path with
    /// n2 Leff(omega) = sum_l n2_l int eta(z, omega_c) w(z, omega) dz. A layer of thickness L matched to the incident medium in front of a perfect conductor
    /// gives n2 Leff = 6 n2 L: two passes of SPM, each with twice the cross-phase of the counter-propagating wave. The isotropic Kerr index is taken as
    /// n2 |E|^2 also for p light, whose Ex and Ez are out of phase in a standing wave (exact for s light).
    /// </summary>
    public static class CoatingNonlinearity
    {
        private static (Complex cB, Complex cC) Square(LayerField f, PolSolution s, double s0) =>
            (s0 * s0, s.IsP ? -s0 * s0 * s.Xi * s.Xi / (f.Nc * f.Nc * f.Nc * f.Nc) : Complex.Zero);

        /// <summary>
        /// The weights on <paramref name="omegas"/> (absolute rad/s; values &lt;= 0 get weight 0). <paramref name="n2"/>: n2 (m^2/W) per layer.
        /// <paramref name="carrierLayer"/>: true for the layers whose free carriers are modelled (null for none), with multiphoton order <paramref name="order"/>.
        /// </summary>
        public static NonlinearWeights Weights(Material incident, Material substrate, IReadOnlyList<FilmLayer> layers, double[] n2, double thetaRad, bool p,
            double omegaC, double[] omegas, bool[] carrierLayer = null, int order = 1)
        {
            int nl = layers.Count;
            if (n2 == null || n2.Length != nl) throw new ArgumentException("one n2 per layer is needed");
            double xiOf(double w) => incident.IndexAt(w) * Math.Sin(thetaRad);   // fixed angle: what a beam at aoi sees at every frequency
            double cos0 = Math.Cos(thetaRad), s0 = p ? cos0 : 1.0;                 // s0: tangential amplitude of a unit incident field
            double n0c = incident.IndexAt(omegaC);
            var sc = ThinFilmFields.Solve(incident, substrate, layers, omegaC, xiOf(omegaC), p);
            var res = new NonlinearWeights
            {
                LayerN2Leff = new double[nl], LayerPeakEnhancement = new double[nl], LayerPathM = new double[nl], ReflectanceAtCarrier = sc.Reflectance
            };
            // eta(z) = (n / n0) s0^2 |E_t|^2, the fields of the solver being relative to a unit tangential incident amplitude
            for (int l = 0; l < nl; l++)
            {
                var f = sc.Layers[l]; double n = f.N, etaScale = n / n0c * s0 * s0, wScale = n / (n0c * cos0);
                var (cB, cC) = Square(f, sc, s0);
                res.LayerPeakEnhancement[l] = etaScale * f.PeakIntensity();
                res.LayerPathM[l] = wScale * (f.SquareProductIntegral(null, cB, cC) / sc.R).Real;
                res.LayerN2Leff[l] = n2[l] == 0 ? 0 : n2[l] * etaScale * wScale * (f.SquareProductIntegral(f, cB, cC) / sc.R).Real;
                res.N2LeffAtCarrier += res.LayerN2Leff[l];
                if (carrierLayer != null && carrierLayer[l])
                {
                    var r = sc.R; var ff = f;
                    res.CarrierThicknessM += f.ThicknessM;
                    res.CarrierEtaKIntegralM += f.Integrate(y => Math.Pow(Math.Max(0, etaScale * ff.IntensityAt(y)), order));
                    res.CarrierEtaKPathM += wScale * f.Integrate(y => Math.Pow(Math.Max(0, etaScale * ff.IntensityAt(y)), order) * (ff.SquareAt(y, cB, cC) / r).Real);
                    res.CarrierPeakEnhancement = Math.Max(res.CarrierPeakEnhancement, res.LayerPeakEnhancement[l]);
                }
            }
            var outW = new double[omegas.Length];
            int invalid = 0;
            Parallel.For(0, omegas.Length, i =>
            {
                double w = omegas[i];
                if (!(w > 0)) { outW[i] = 0; return; }
                double v;
                try
                {
                    var s = ThinFilmFields.Solve(incident, substrate, layers, w, xiOf(w), p);
                    double n0 = incident.IndexAt(w);
                    v = 0;
                    for (int l = 0; l < nl; l++)
                    {
                        if (n2[l] == 0) continue;
                        var f = s.Layers[l]; var fc = sc.Layers[l];
                        var (cB, cC) = Square(f, s, s0);
                        // eta from the carrier field and n at the carrier; w from n, n0 and r at omega
                        v += n2[l] * (fc.N / n0c * s0 * s0) * (f.N / (n0 * cos0)) * (f.SquareProductIntegral(fc, cB, cC) / s.R).Real;
                    }
                }
                catch (ArithmeticException) { v = double.NaN; }
                if (double.IsNaN(v) || double.IsInfinity(v)) { System.Threading.Interlocked.Increment(ref invalid); v = 0; }
                outW[i] = v;
            });
            res.N2LeffM3PerW = outW;
            res.Invalid = invalid;
            return res;
        }
    }
}
