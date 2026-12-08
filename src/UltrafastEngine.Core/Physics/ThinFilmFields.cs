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
//   CoatingTimeScale     where the levels hold: chi = max |GD| over the band / tau_TL, x = bandwidth / omega_c; KerrChiLimit, LevelOneChiLimit,
//                        LevelOneBandwidthLimit, the measured range of Level 1.5; Warning(where, chi, gd, tauTL, x, kerr, carrierModel)
//                        (fitted from tests/CoatingStackTimeExperiment.cs; docs/plugins/coatings.md#where-level-1-holds).
//   CoatingDepthFields   Level 1.5: E(z_j, omega) of the carrier layers at Gauss-Legendre depths for every bin of a grid; Solve(...), InstantaneousLimit().
//   CoatingCarrierResponse  Level 1.5 free carriers of one reflection: Run(fields, spectrum, omegaAbs, time, area, plasmaForIndex, frequencyResolved, K, spectrumY)
//                        -> CoatingCarrierResult (the envelope before r, densities, Q, size of the change).
//
// Conventions (as ThinFilm in Interfaces.cs): exp(-i omega t); r = (eta0 B - C)/(eta0 B + C); r_s = r_p at normal incidence; fields relative to an
// incident field of unit vector amplitude, so |E|^2 is the field enhancement. xi = n0 sin(theta0) is the invariant.
// Level 1 weights: the reflected phase of a lossless stack moves by d phi = (k0 / (n0 cos theta0)) int n dn |E|^2 dz for an index change dn(z)
// (first-order perturbation, d r = i k0^2 / (2 beta0) int d eps E^2 dz with E^2 / r = |E|^2 when |r| = 1); a Kerr layer has dn = n2 I eta(z) with
// eta = (n / n0) |E(z, omega_c)|^2 the local intensity over the incident intensity.
using System;
using System.Collections.Generic;
using System.Linq;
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
    /// Where the levels of a nonlinear coating hold, against the 1-D FDTD (tests CoatingStackTimeTests, CoatingLevelOneAndAHalfTests; the experiment
    /// tests/CoatingStackTimeExperiment.cs). Two numbers of the pulse on the stack:
    /// chi = max |GD(omega)| over the intensity FWHM band of the pulse / tau_TL (the stack's group delay against the pulse; the maximum over the band, so a
    /// carrier at a group-delay minimum does not hide a slow stack), and x = Delta omega_FWHM / omega_c (the bandwidth against the carrier frequency),
    /// with Delta omega and tau_TL the Gaussian-equivalent values of the rms spectral width sigma (Delta omega = 2 sqrt(2 ln 2) sigma, tau_TL = 4 ln 2 / Delta omega:
    /// the FWHM of a Gaussian, and a conservative duration for a spectrum with several peaks).
    /// Measured d = |model / FDTD - 1| on a quarter-wave mirror, a double-chirped mirror and a Gires-Tournois mirror, 20-600 fs, K = 1-4:
    /// * Kerr B (Level 1 in both carrier models): d below 10 % up to chi = <see cref="KerrChiLimit"/> (double-chirped mirror at 80 fs, chi 0.50: 8 %);
    /// * Level 1 carriers (carrier standing wave): d below 10 % up to chi = <see cref="LevelOneChiLimit"/> (Gires-Tournois mirror at 300 fs, chi 0.12:
    ///   blue shift 10 %) and x = <see cref="LevelOneBandwidthLimit"/> (quarter-wave mirror, group delay 2.7 fs: blue shift 6.5 % at x = 0.030 (50 fs),
    ///   16 % (K = 3) and 21 % (K = 1) at x = 0.050; d grows like 68 x^2);
    /// * Level 1.5 carriers (time-resolved internal field): d below 7 % on all three stacks over the whole measured range, chi up to
    ///   <see cref="LevelOneAndAHalfChiRange"/> and x up to <see cref="LevelOneAndAHalfBandwidthRange"/> (20 fs); beyond it not measured.
    /// </summary>
    public static class CoatingTimeScale
    {
        /// <summary>chi above which the Level 1 Kerr B is expected to deviate from the FDTD by more than 10 %.</summary>
        public const double KerrChiLimit = 0.5;
        /// <summary>chi above which the Level 1 free carriers (density, blue shift, absorption) are expected to deviate by more than 10 %.</summary>
        public const double LevelOneChiLimit = 0.1;
        /// <summary>x = Delta omega_FWHM / omega_c above which the Level 1 free carriers are expected to deviate by more than 10 % (a short-pulse effect of
        /// the bandwidth: it holds on a mirror with almost no delay).</summary>
        public const double LevelOneBandwidthLimit = 0.033;
        /// <summary>The range of chi and x over which Level 1.5 was measured (within 7 % of the FDTD).</summary>
        public const double LevelOneAndAHalfChiRange = 3.0, LevelOneAndAHalfBandwidthRange = 0.076;

        /// <summary>chi = |group delay| / transform-limited duration.</summary>
        public static double Chi(double groupDelayS, double transformLimitedFwhmS) => transformLimitedFwhmS > 0 ? Math.Abs(groupDelayS) / transformLimitedFwhmS : double.NaN;

        /// <summary>The Gaussian-equivalent intensity FWHM of a spectrum, 2 sqrt(2 ln 2) sigma, sigma the rms width of the spectral intensity
        /// <paramref name="spectralIntensity"/> on <paramref name="omega"/> (rad/s).</summary>
        public static double EquivalentBandwidth(double[] omega, double[] spectralIntensity)
        {
            double s0 = 0, s1 = 0, s2 = 0;
            for (int i = 0; i < omega.Length; i++) { double v = spectralIntensity[i]; s0 += v; s1 += v * omega[i]; }
            if (!(s0 > 0)) return double.NaN;
            double m = s1 / s0;
            for (int i = 0; i < omega.Length; i++) { double d = omega[i] - m; s2 += spectralIntensity[i] * d * d; }
            return 2 * Math.Sqrt(2 * Math.Log(2)) * Math.Sqrt(s2 / s0);
        }

        /// <summary>tau_TL = 4 ln 2 / Delta omega (the transform-limited FWHM of a Gaussian of intensity bandwidth Delta omega).</summary>
        public static double TransformLimitedDuration(double bandwidthFwhm) => bandwidthFwhm > 0 ? 4 * Math.Log(2) / bandwidthFwhm : double.NaN;

        /// <summary>max |GD(omega)| over |omega - omega_c| &lt;= Delta omega / 2 (81 points), GD from <paramref name="groupDelay"/> (s at absolute rad/s).</summary>
        public static double BandMaxGroupDelay(Func<double, double> groupDelay, double omegaC, double bandwidthFwhm)
        {
            double m = Math.Abs(groupDelay(omegaC));
            if (!(bandwidthFwhm > 0)) return m;
            for (int i = -40; i <= 40; i++) { double g = groupDelay(omegaC + 0.5 * bandwidthFwhm * i / 40.0); if (!double.IsNaN(g)) m = Math.Max(m, Math.Abs(g)); }
            return m;
        }

        /// <summary>The warning for a pulse on a stack (null when every part runs inside its measured range). <paramref name="carrierModel"/>: "level1",
        /// "level1.5" or null (no carriers); <paramref name="kerr"/>: the Kerr part is on.</summary>
        public static string Warning(string where, double chi, double bandMaxGdS, double tauTlS, double x, bool kerr, string carrierModel)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var parts = new List<string>();
            if (kerr && chi > KerrChiLimit)
                parts.Add(string.Format(ci, "the Kerr B (Level 1: carrier standing wave, the phase built before the stack's dispersion) by more than 10 % (chi above {0:G2}; 1.85 times the FDTD's on a double-chirped mirror at 30 fs, chi 1.4)", KerrChiLimit));
            if (carrierModel == "level1" && (chi > LevelOneChiLimit || x > LevelOneBandwidthLimit))
            {
                var why = new List<string>();
                if (chi > LevelOneChiLimit) why.Add(string.Format(ci, "chi above {0:G2}", LevelOneChiLimit));
                if (x > LevelOneBandwidthLimit) why.Add(string.Format(ci, "bandwidth / carrier frequency above {0:G2}: a short-pulse effect that holds on a mirror with almost no delay too", LevelOneBandwidthLimit));
                parts.Add(string.Format(ci, "the Level 1 free carriers (density, blue shift, absorption) by more than 10 % ({0}; the density is about 1 / Q times the FDTD's: 3 times on a double-chirped mirror at 30 fs); carriers.model \"level1.5\" follows the FDTD there", string.Join("; ", why)));
            }
            if (carrierModel == "level1.5" && (chi > LevelOneAndAHalfChiRange || x > LevelOneAndAHalfBandwidthRange))
                parts.Add(string.Format(ci, "the Level 1.5 free carriers by an unknown amount: chi and the bandwidth are outside the range where they were measured (chi up to {0:G2}, bandwidth / carrier frequency up to {1:G2})", LevelOneAndAHalfChiRange, LevelOneAndAHalfBandwidthRange));
            if (parts.Count == 0) return null;
            return string.Format(ci,
                "{0}: the stack's largest group delay over the pulse's band ({1:G3} fs) is chi = {2:G2} of the pulse's transform-limited duration ({3:G3} fs); bandwidth / carrier frequency {4:G2}. Expected to deviate from the 1-D FDTD: {5}. Check the mirror with coatings.nonlinear_compare (Level 3) at this pulse duration",
                where, bandMaxGdS * 1e15, chi, tauTlS * 1e15, x, string.Join("; ", parts));
        }
    }

    /// <summary>
    /// Level 1.5 of a nonlinear coating: the linear field of the carrier layers at sample depths z_j for every frequency of a grid, from which the
    /// time-resolved internal field e_j(t) = F^-1[S(omega) E(z_j, omega)] of a pulse with spectrum S follows by one inverse FFT per depth, and the read-out
    /// of an index change d eps_j(t) at frequency omega: d r(omega) = (i omega / (2 c n0 cos theta0)) sum_j W_j E(z_j, omega) . E_rev(z_j, omega) P_j(omega) /
    /// (E . E_rev at unit polarisation), P_j = F_t[d eps_j(t) e_j(t)] (the first-order reflection of a time-varying index, as Level 1's weight but with the
    /// field of each frequency instead of the carrier's standing wave). Depths: Gauss-Legendre (6 points) on panels no wider than
    /// <c>halfPeriod / panelsPerHalfPeriod</c>, the half period of the standing wave at the top frequency of the band in the layer.
    /// Components (fields relative to an incident field of unit vector amplitude): x = s0 B (the tangential E), z = s0 (xi / N^2) C (p light only); the read-out
    /// pairs x with +x and z with -z (E_rev = (Ex, -Ez)). <see cref="Carrier"/>: the same at omega_c (the carrier standing wave of Level 1).
    /// </summary>
    public sealed class CoatingDepthFields
    {
        public int Samples => Layer.Length;
        /// <summary>Per sample: layer index, depth from the layer bottom (m), quadrature weight (m), the layer's index at the carrier.</summary>
        public int[] Layer; public double[] DepthM, WeightM, LayerIndex;
        /// <summary>Per sample, per frequency bin: the x and z components (z null for s light).</summary>
        public Complex[][] Ex, Ez;
        /// <summary>The fields that read the index change out (null: <see cref="Ex"/>, <see cref="Ez"/>; set by <see cref="InstantaneousLimit"/>).</summary>
        public Complex[][] ReadX, ReadZ;
        /// <summary>Per sample: the components at the carrier.</summary>
        public Complex[] CarrierX, CarrierZ;
        /// <summary>r per bin (0 where not solved: omega &lt;= 0.2 omega_c) and at the carrier.</summary>
        public Complex[] R; public Complex RCarrier;
        public double N0, Cos0, OmegaC;
        public bool IsP;
        /// <summary>Total thickness of the carrier layers (m).</summary>
        public double ThicknessM;
        public double SolveS;

        /// <summary>The fields of the layers marked in <paramref name="sampled"/> on <paramref name="omegas"/> (absolute, rad/s; bins at or below 0.2 omega_c
        /// get no field).</summary>
        public static CoatingDepthFields Solve(Material incident, Material substrate, IReadOnlyList<FilmLayer> layers, double thetaRad, bool p, double omegaC,
            double[] omegas, bool[] sampled, int panelsPerHalfPeriod = 2)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            double cos0 = Math.Cos(thetaRad), s0 = p ? cos0 : 1.0;
            double xiOf(double w) => incident.IndexAt(w) * Math.Sin(thetaRad);
            double wMax = omegaC; foreach (var w in omegas) if (w > wMax) wMax = w;
            var lay = new List<int>(); var dep = new List<double>(); var wgt = new List<double>(); var idx = new List<double>();
            double thick = 0;
            for (int l = 0; l < layers.Count; l++)
            {
                if (sampled == null || !sampled[l]) continue;
                double n = layers[l].Material.IndexAt(omegaC), d = layers[l].ThicknessM;
                thick += d;
                if (!(d > 0)) continue;
                double xi = xiOf(omegaC), kz = Math.Sqrt(Math.Max(1e-12, n * n - xi * xi));
                double half = Math.PI / (kz * wMax / PhysicalConstants.SpeedOfLightMPerS);
                int panels = Math.Max(1, (int)Math.Ceiling(d / (half / Math.Max(1, panelsPerHalfPeriod))));
                double h = d / panels;
                for (int q = 0; q < panels; q++)
                    for (int j = 0; j < GaussX.Length; j++) { lay.Add(l); dep.Add(q * h + 0.5 * h * (1 + GaussX[j])); wgt.Add(0.5 * h * GaussW[j]); idx.Add(n); }
            }
            int ns = lay.Count, nb = omegas.Length;
            var res = new CoatingDepthFields
            {
                Layer = lay.ToArray(), DepthM = dep.ToArray(), WeightM = wgt.ToArray(), LayerIndex = idx.ToArray(), ThicknessM = thick,
                Ex = new Complex[ns][], Ez = p ? new Complex[ns][] : null, CarrierX = new Complex[ns], CarrierZ = new Complex[ns], R = new Complex[nb],
                N0 = incident.IndexAt(omegaC), Cos0 = cos0, OmegaC = omegaC, IsP = p
            };
            for (int j = 0; j < ns; j++) { res.Ex[j] = new Complex[nb]; if (p) res.Ez[j] = new Complex[nb]; }
            void Fill(PolSolution s, double xi, Action<int, Complex, Complex> put)
            {
                for (int j = 0; j < ns; j++)
                {
                    var f = s.Layers[res.Layer[j]]; var (b, c) = f.At(res.DepthM[j]);
                    put(j, s0 * b, p ? s0 * xi / (f.Nc * f.Nc) * c : Complex.Zero);
                }
            }
            var sc = ThinFilmFields.Solve(incident, substrate, layers, omegaC, xiOf(omegaC), p);
            res.RCarrier = sc.R;
            Fill(sc, xiOf(omegaC), (j, x, z) => { res.CarrierX[j] = x; res.CarrierZ[j] = z; });
            Parallel.For(0, nb, k =>
            {
                double w = omegas[k];
                if (!(w > 0.2 * omegaC)) return;
                PolSolution s;
                try { s = ThinFilmFields.Solve(incident, substrate, layers, w, xiOf(w), p); }
                catch (ArithmeticException) { return; }
                if (double.IsNaN(s.R.Real) || double.IsInfinity(s.R.Real)) return;
                res.R[k] = s.R;
                Fill(s, xiOf(w), (j, x, z) => { res.Ex[j][k] = x; if (p) res.Ez[j][k] = z; });
            });
            res.SolveS = sw.Elapsed.TotalSeconds;
            return res;
        }

        /// <summary>Replace every bin's field by the carrier standing wave scaled by r(omega) / r(omega_c) (Level 1's assumption: a stack that answers at
        /// once). With it, Level 1.5 reduces to Level 1 at first order (tests).</summary>
        public CoatingDepthFields InstantaneousLimit()
        {
            var c = (CoatingDepthFields)MemberwiseClone();
            c.Ex = new Complex[Samples][]; c.Ez = IsP ? new Complex[Samples][] : null;
            c.ReadX = new Complex[Samples][]; c.ReadZ = IsP ? new Complex[Samples][] : null;
            for (int j = 0; j < Samples; j++)
            {
                c.Ex[j] = new Complex[R.Length]; c.ReadX[j] = new Complex[R.Length];
                if (IsP) { c.Ez[j] = new Complex[R.Length]; c.ReadZ[j] = new Complex[R.Length]; }
                for (int k = 0; k < R.Length; k++)
                {
                    if (R[k] == Complex.Zero) continue;
                    // generation: the carrier standing wave times A(t); read-out: the same pattern carried by r(omega) / r(omega_c)
                    var f = RCarrier == Complex.Zero ? Complex.Zero : R[k] / RCarrier;
                    c.Ex[j][k] = CarrierX[j]; c.ReadX[j][k] = CarrierX[j] * f;
                    if (IsP) { c.Ez[j][k] = CarrierZ[j]; c.ReadZ[j][k] = CarrierZ[j] * f; }
                }
            }
            return c;
        }

        private static readonly double[] GaussX = { -0.9324695142031521, -0.6612093864662645, -0.2386191860831969, 0.2386191860831969, 0.6612093864662645, 0.9324695142031521 };
        private static readonly double[] GaussW = { 0.1713244923791704, 0.3607615730481386, 0.4679139345726910, 0.4679139345726910, 0.3607615730481386, 0.1713244923791704 };
    }

    /// <summary>What <see cref="CoatingCarrierResponse.Run"/> gives for one reflection.</summary>
    public sealed class CoatingCarrierResult
    {
        /// <summary>The envelope after the carrier part, before the stack's linear reflection (time domain, sqrt(W)); y: the second polarisation component
        /// (null for a pulse with x only).</summary>
        public Complex[] Temporal, TemporalY;
        /// <summary>Largest density in time of the mean over the carrier layers (m^-3), and the largest local density of any sample depth.</summary>
        public double PeakMeanDensityM3, PeakLocalDensityM3;
        /// <summary>The time-resolved standing-wave weight Q = sum int I_loc^K dz dt / (int eta(z, omega_c)^K dz int I^K dt) (NaN without a K-photon channel).</summary>
        public double Q = double.NaN;
        /// <summary>Largest |first-order change| / largest |A| over the pulse: the size of the carrier term (the model is first order in it).</summary>
        public double FirstOrderSize;
        /// <summary>Frequency bins where the reflection is too weak (|r|^2 &lt; 1e-6) to divide by: the change there is dropped.</summary>
        public int WeakBins;
        public double Seconds;
    }

    /// <summary>
    /// Level 1.5 free carriers of a coating (one reflection). For each sample depth z_j of the carrier layers (<see cref="CoatingDepthFields"/>) the linear
    /// time-resolved internal field e_j(t) = F^-1[S(omega) E(z_j, omega)] gives the local intensity I_j(t) = (n_j / n0) |e_j|^2 / A; the core rate equations
    /// (<see cref="PlasmaResponse.History"/>: K-photon generation with depletion, avalanche at the local intensity and the layer index, recombination) give
    /// rho_j(t) and the ionisation power; the index change is the Drude index (core <see cref="PlasmaResponse.Drude"/>, inverse bremsstrahlung included) and
    /// the ionisation loss. Read-out at every frequency with the field of that frequency:
    /// dA(omega) = (i / (2 c n0 cos theta0)) sum_j W_j sum_c s_c E_c(z_j, omega) [omega R_D(omega) F[d eps_D,j e_c,j] + omega_c F[d eps_ion,j e_c,j]],
    /// with R_D = <see cref="PlasmaResponse.Spectral"/> (electrons born at rest, d J / dt = eps0 omega_p^2 E - nu J) or 1 / omega x omega_c (Drude at the
    /// carrier, <c>frequencyResolved</c> false), the ionisation loss a real current J = alpha E (P = J / (-i omega), so a flat weight omega_c), s_x = +1, s_z = -1.
    /// The pulse leaves as A = a + delta + w a (e^z - 1 - z), delta = F^-1[dA / r], z = delta / a, w = 1 / (1 + |z|^8): first order in the time-resolved
    /// part, with the exponential of Level 1 where the change is a local phase and loss (exactly Level 1 for a stack that answers at once).
    /// </summary>
    public static class CoatingCarrierResponse
    {
        /// <summary><paramref name="spectrum"/>: the pulse's spectrum on the bins of <paramref name="f"/> (engine order and convention, sqrt(W));
        /// <paramref name="time"/> the grid's time axis (s); <paramref name="plasmaForIndex"/> a fresh core plasma response of the carrier layers for a layer
        /// index n (its N0, channels, collisions, recombination). <paramref name="spectrumY"/>: a second polarisation component (normal incidence: the same
        /// stack fields; the carriers see the sum of the two intensities), or null.</summary>
        public static CoatingCarrierResult Run(CoatingDepthFields f, Complex[] spectrum, double[] omegaAbs, double[] time, double areaM2,
            Func<double, PlasmaResponse> plasmaForIndex, bool frequencyResolved, int order, Complex[] spectrumY = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int N = spectrum.Length, ns = f.Samples; double wc = f.OmegaC, c = PhysicalConstants.SpeedOfLightMPerS, k0 = wc / c;
            var plasmas = new Dictionary<double, PlasmaResponse>();
            foreach (var n in f.LayerIndex) if (!plasmas.ContainsKey(n)) plasmas[n] = plasmaForIndex(n);
            var spD = new Complex[N];
            var resp = plasmas.Values.First();
            for (int k = 0; k < N; k++) spD[k] = frequencyResolved ? omegaAbs[k] * resp.Spectral(omegaAbs[k], wc) : (omegaAbs[k] > 0 ? (Complex)wc : Complex.Zero);
            var a = SpectralTransform.FreqToTime(spectrum);
            var ay = spectrumY != null ? SpectralTransform.FreqToTime(spectrumY) : null;
            double ik = 0, dt = N > 1 ? time[1] - time[0] : 0;
            for (int t = 0; t < N; t++) ik += Math.Pow((a[t].Real * a[t].Real + a[t].Imaginary * a[t].Imaginary + (ay == null ? 0 : ay[t].Real * ay[t].Real + ay[t].Imaginary * ay[t].Imaginary)) / areaM2, order);
            ik *= dt;
            // fixed chunks of depths, summed in chunk order afterwards: the result does not depend on the number of cores or the scheduling
            const int chunk = 8;
            int nc = (ns + chunk - 1) / chunk;
            var cA = new Complex[nc][]; var cAy = new Complex[nc][]; var cRho = new double[nc][]; var cPk = new double[nc]; var cQn = new double[nc]; var cQd = new double[nc];
            Parallel.For(0, nc, ci =>
            {
                var range = Tuple.Create(ci * chunk, Math.Min(ns, (ci + 1) * chunk));
                var local = new Complex[N]; var localY = ay != null ? new Complex[N] : null; var lrho = new double[N]; double lpk = 0, lq = 0, ld = 0;
                var x = new Complex[N]; var I = new double[N]; var rho = new double[N]; var loss = new double[N];
                var eD = new Complex[N]; var eI = new Complex[N];
                for (int j = range.Item1; j < range.Item2; j++)
                {
                    double n = f.LayerIndex[j], ratio = n / f.N0, W = f.WeightM[j];
                    var plasma = plasmas[n];
                    var ex = Field(f.Ex[j], spectrum, x);
                    var ez = f.IsP ? Field(f.Ez[j], spectrum, new Complex[N]) : null;
                    var yx = ay != null ? Field(f.Ex[j], spectrumY, new Complex[N]) : null;
                    var yz = ay != null && f.IsP ? Field(f.Ez[j], spectrumY, new Complex[N]) : null;
                    for (int t = 0; t < N; t++)
                    {
                        double v = ex[t].Real * ex[t].Real + ex[t].Imaginary * ex[t].Imaginary;
                        if (ez != null) v += ez[t].Real * ez[t].Real + ez[t].Imaginary * ez[t].Imaginary;
                        if (yx != null) v += yx[t].Real * yx[t].Real + yx[t].Imaginary * yx[t].Imaginary;
                        if (yz != null) v += yz[t].Real * yz[t].Real + yz[t].Imaginary * yz[t].Imaginary;
                        I[t] = ratio * v / areaM2;
                    }
                    if (!double.IsNaN(ik))
                    {
                        double s = 0; for (int t = 0; t < N; t++) s += Math.Pow(I[t], order);
                        lq += W * s * dt;
                        double ec = f.CarrierX[j].Magnitude * f.CarrierX[j].Magnitude + (f.IsP ? f.CarrierZ[j].Magnitude * f.CarrierZ[j].Magnitude : 0);
                        ld += W * Math.Pow(ratio * ec, order);
                    }
                    Array.Clear(rho, 0, N); Array.Clear(loss, 0, N);
                    History(plasma, time, I, wc, n, rho, loss);
                    for (int t = 0; t < N; t++)
                    {
                        var d = plasma.Drude(rho[t], wc, n);
                        eD[t] = 2 * n * new Complex(d.Re, d.Im);
                        eI[t] = I[t] > 0 && plasma.Absorption ? 2 * n * Complex.ImaginaryOne * loss[t] / I[t] / (2 * k0) : Complex.Zero;
                        lrho[t] += W * rho[t]; if (rho[t] > lpk) lpk = rho[t];
                    }
                    var rx = (f.ReadX ?? f.Ex)[j]; var rz = f.IsP ? (f.ReadZ ?? f.Ez)[j] : null;
                    Accumulate(local, rx, ex, eD, eI, spD, wc, W, +1, x);
                    if (ez != null) Accumulate(local, rz, ez, eD, eI, spD, wc, W, -1, x);
                    if (yx != null) Accumulate(localY, rx, yx, eD, eI, spD, wc, W, +1, x);
                    if (yz != null) Accumulate(localY, rz, yz, eD, eI, spD, wc, W, -1, x);
                }
                cA[ci] = local; cAy[ci] = localY; cRho[ci] = lrho; cPk[ci] = lpk; cQn[ci] = lq; cQd[ci] = ld;
            });
            var dA = new Complex[N]; var dAy = ay != null ? new Complex[N] : null; var meanRho = new double[N]; double peakLocal = 0, qNum = 0, qDen = 0;
            for (int ci = 0; ci < nc; ci++)
            {
                for (int k = 0; k < N; k++) { dA[k] += cA[ci][k]; meanRho[k] += cRho[ci][k]; if (dAy != null) dAy[k] += cAy[ci][k]; }
                peakLocal = Math.Max(peakLocal, cPk[ci]); qNum += cQn[ci]; qDen += cQd[ci];
            }
            var res = new CoatingCarrierResult { PeakLocalDensityM3 = peakLocal };
            double L = f.ThicknessM;
            for (int t = 0; t < N; t++) res.PeakMeanDensityM3 = Math.Max(res.PeakMeanDensityM3, L > 0 ? meanRho[t] / L : 0);
            if (qDen > 0 && ik > 0) res.Q = qNum / (qDen * ik);
            // dA / r: the change of the field before the stack's linear reflection
            int weak = 0;
            res.Temporal = Apply(f, a, dA, ref weak, out double size);
            res.FirstOrderSize = size;
            if (ay != null) { res.TemporalY = Apply(f, ay, dAy, ref weak, out double sy); res.FirstOrderSize = Math.Max(size, sy); }
            res.WeakBins = weak;
            res.Seconds = sw.Elapsed.TotalSeconds;
            return res;
        }

        /// <summary>A = a + delta + w a (e^z - 1 - z), delta = F^-1[i dA / (2 c n0 cos theta0 r)], z = delta / a, w = 1 / (1 + |z|^8).</summary>
        private static Complex[] Apply(CoatingDepthFields f, Complex[] a, Complex[] dA, ref int weak, out double size)
        {
            int N = a.Length;
            double pref = 1 / (2 * PhysicalConstants.SpeedOfLightMPerS * f.N0 * f.Cos0);
            var d1 = new Complex[N];
            for (int k = 0; k < N; k++)
            {
                var r = f.R[k];
                if (r.Real * r.Real + r.Imaginary * r.Imaginary < 1e-6) { if (dA[k] != Complex.Zero) weak++; continue; }
                d1[k] = Complex.ImaginaryOne * pref * dA[k] / r;
            }
            var delta = SpectralTransform.FreqToTime(d1);
            double amax = 0, dmax = 0; foreach (var z in a) amax = Math.Max(amax, z.Magnitude); foreach (var z in delta) dmax = Math.Max(dmax, z.Magnitude);
            size = amax > 0 ? dmax / amax : 0;
            var outT = new Complex[N];
            for (int t = 0; t < N; t++)
            {
                outT[t] = a[t] + delta[t];
                if (a[t] == Complex.Zero) continue;
                var z = delta[t] / a[t]; double m = z.Magnitude;
                if (m < 1e-12 || m > 10) continue;   // w < 1e-8 above |z| = 10 (and e^z may overflow)
                double w = 1 / (1 + Math.Pow(m, 8));
                // e^z - 1 - z, with its series for small |z| (no cancellation)
                Complex h = m < 1e-3 ? z * z / 2 + z * z * z / 6 : Complex.Exp(z) - 1 - z;
                outT[t] += w * a[t] * h;
            }
            return outT;
        }

        /// <summary>Largest (avalanche + recombination) rate times the time step of the core rate equation before it is sub-stepped.</summary>
        public const double MaxRateStep = 0.004;

        /// <summary>The core rate equation (<see cref="PlasmaResponse.History"/>, forward Euler) on the grid, or, when the avalanche or recombination rate
        /// times the step exceeds <see cref="MaxRateStep"/>, on a grid m times finer (the intensity interpolated linearly), read back at the grid's samples:
        /// the exponential growth of a strong avalanche is then integrated to about MaxRateStep / 2 per e-fold.</summary>
        private static void History(PlasmaResponse plasma, double[] time, double[] I, double wc, double n, double[] rho, double[] loss)
        {
            int N = I.Length; double dt = N > 1 ? time[1] - time[0] : 0, imax = 0;
            foreach (var v in I) imax = Math.Max(imax, v);
            double lam = (plasma.Avalanche ? plasma.AvalancheCrossSection(wc, n) * imax / plasma.MeanEnergyJ : 0) + (double.IsInfinity(plasma.RecombinationTimeS) ? 0 : 1 / plasma.RecombinationTimeS);
            int m = Math.Min(256, Math.Max(1, (int)Math.Ceiling(lam * dt / MaxRateStep)));
            if (m == 1) { plasma.History(new Models.ResponseContext { T = time, Intensity = I, Omega0 = wc, N0 = n }, rho, loss); return; }
            int M = N * m; var tf = new double[M]; var If = new double[M]; var rf = new double[M]; var lf = new double[M];
            for (int i = 0; i < M; i++)
            {
                int a = i / m; double u = (double)(i % m) / m;
                tf[i] = time[0] + i * dt / m;
                If[i] = a + 1 < N ? (1 - u) * I[a] + u * I[a + 1] : I[N - 1];
            }
            plasma.History(new Models.ResponseContext { T = tf, Intensity = If, Omega0 = wc, N0 = n }, rf, lf);
            for (int i = 0; i < N; i++) { rho[i] = rf[i * m]; loss[i] = lf[i * m]; }
        }

        private static Complex[] Field(Complex[] e, Complex[] s, Complex[] buf)
        {
            for (int k = 0; k < s.Length; k++) buf[k] = s[k] * e[k];
            return SpectralTransform.FreqToTime(buf);
        }

        /// <summary>local(omega) += W sign E_c(omega) [spD(omega) F[eD e_c] + omega_c F[eI e_c]] (the i / (2 c n0 cos) is applied once at the end).</summary>
        private static void Accumulate(Complex[] local, Complex[] E, Complex[] e, Complex[] eD, Complex[] eI, Complex[] spD, double wc, double W, double sign, Complex[] buf)
        {
            int N = e.Length;
            for (int t = 0; t < N; t++) buf[t] = eD[t] * e[t];
            var pD = SpectralTransform.TimeToFreq(buf);
            for (int t = 0; t < N; t++) buf[t] = eI[t] * e[t];
            var pI = SpectralTransform.TimeToFreq(buf);
            for (int k = 0; k < N; k++)
                if (E[k] != Complex.Zero) local[k] += W * sign * E[k] * (spD[k] * pD[k] + wc * pI[k]);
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
