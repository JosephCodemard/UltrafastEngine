// StackAnalysis.cs -- linear analysis of a dielectric multilayer (the coatings plugin, WP K5).
//
// What it does: for a stack (incident medium, layers, substrate) it computes, at one frequency, angle and polarisation, the complex
// reflection and transmission, the electromagnetic field inside every layer (analytically, as forward and backward waves), the
// stored energy and the intensity integrals that later WPs need (gamma_c). Over a frequency band it derives group delay, GDD and TOD.
//
// Main classes
//   Stack                    incident / substrate Material plus FilmLayer list; Stack.FromJson(spec) reads the JSON form.
//   StackAnalysis            static: Solve(stack, omega, xi, pol) -> PolSolution; Response(...) -> ResponsePoint (R, T, A, phase, GD, GDD, TOD);
//                            SpPhaseDifference(...).
//   PolSolution              r, t, the tangential fields at every interface, and Fields(): LayerField integrals (exact, not sampled).
//   LayerField               E(y) = p e^{i beta y} + q e^{-i beta y} for B and C of one layer; Integral(wB, wC, power), Value(y).
//
// Conventions (as the core, Physics/Interfaces.cs ThinFilm): exp(-i omega t); r = (eta0 B - C)/(eta0 B + C); r_s = r_p at normal incidence;
// a positive d(phase)/d(omega) is a delay. Fields are relative to an incident field of unit vector amplitude (|E_inc| = 1), so |E|^2 is the
// intensity enhancement. Stored energy U is divided by the incident power flux P, so U/P is a time in seconds.
// With holdKx the derivative d/d(omega) is taken at fixed transverse wavenumber (the Wigner relation holds there); the default is fixed angle,
// which is what a spectrophotometer sweeping wavelength at a fixed angle reports.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    /// <summary>Attenuation giving a constant extinction coefficient k at every frequency (alpha = 2 omega k / c).</summary>
    public sealed class ConstantExtinction : IAttenuation
    {
        public double K { get; }
        public ConstantExtinction(double k) { K = k; }
        public string Description => "constant k = " + K.ToString("G6", System.Globalization.CultureInfo.InvariantCulture);
        public void Evaluate(double[] omega, double[] a) { for (int i = 0; i < omega.Length; i++) a[i] = 2 * omega[i] * K / PhysicalConstants.SpeedOfLightMPerS; }
    }

    /// <summary>An incident medium, a layer list and a substrate.</summary>
    public sealed class Stack
    {
        public Material Incident { get; set; }
        public Material Substrate { get; set; }
        public List<FilmLayer> Layers { get; set; } = new List<FilmLayer>();
        public List<string> LayerNames { get; set; } = new List<string>();

        /// <summary>A material of constant index n (and extinction k) for tests and quick estimates.</summary>
        public static Material Constant(double n, double k = 0, string name = null) =>
            new Material { Name = name ?? ("n=" + n.ToString("G4", System.Globalization.CultureInfo.InvariantCulture)), Index = new ConstantIndex(n), Attenuation = k > 0 ? new ConstantExtinction(k) : null };

        public static Stack Of(Material incident, Material substrate, params (Material m, double thicknessM)[] layers)
        {
            var s = new Stack { Incident = incident, Substrate = substrate };
            foreach (var l in layers) { s.Layers.Add(new FilmLayer { Material = l.m, ThicknessM = l.thicknessM }); s.LayerNames.Add(l.m.Name); }
            return s;
        }

        /// <summary>
        /// Reads {"incident": "Air", "substrate": "FusedSilica", "layers": [{"material": "Ta2O5_film", "thicknessM": 1e-7} | {"material": ..., "qwot": 1} |
        /// {"n": 2.1, "k": 0, "thicknessM": ...}], "designWavelengthM": ...}, or a core quarterWave coating {"kind": "quarterWave", "design": "(HL)^20 H", "H": ..., "L": ...}.
        /// A material is a catalogue name or an object {"n": .., "k": ..}.
        /// </summary>
        public static Stack FromJson(JsonObject o, string origin = "stack")
        {
            if (o == null) throw new JsonException(origin + ": the request needs a \"stack\" object.");
            double designL = o.GetDouble("designWavelengthM", 1e-6);
            var s = new Stack
            {
                Incident = Resolve(o.Has("incident") ? o["incident"] : (JsonValue)"Air", origin + " incident"),
                Substrate = Resolve(o.Has("substrate") ? o["substrate"] : (JsonValue)"FusedSilica", origin + " substrate")
            };
            string kind = o.GetString("kind", "stack");
            if (kind.Equals("quarterWave", StringComparison.OrdinalIgnoreCase))
            {
                var sym = new Dictionary<char, Material>
                {
                    ['H'] = Resolve(o.Has("H") ? o["H"] : (JsonValue)"Ta2O5_film", origin + " H"),
                    ['L'] = Resolve(o.Has("L") ? o["L"] : (JsonValue)"SiO2_film", origin + " L")
                };
                if (o.Has("M")) sym['M'] = Resolve(o["M"], origin + " M");
                s.Layers = CoatingFactory.ExpandDesign(o.GetRequiredString("design", origin), sym, designL, origin);
                s.LayerNames = s.Layers.Select(l => l.Material.Name).ToList();
                return s;
            }
            var arr = o.GetArray("layers") ?? new JsonArray();
            int i = 0;
            foreach (var lv in arr)
            {
                var lo = lv.AsObject();
                var m = lo.Has("material") ? Resolve(lo["material"], origin + " layer " + i) : Constant(lo.GetRequiredDouble("n", origin + " layer " + i), lo.GetDouble("k", 0));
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

        /// <summary>A material from a JSON value: catalogue name, constant index (number) or {"n": .., "k": ..}.</summary>
        public static Material ResolveMaterial(JsonValue v, string origin) => Resolve(v, origin);

        private static Material Resolve(JsonValue v, string origin)
        {
            if (v.Kind == JsonKind.String) return MaterialLibrary.BuiltIn(v.AsString());
            if (v.Kind == JsonKind.Number) return Constant(v.AsDouble());
            var o = v.AsObject();
            return Constant(o.GetRequiredDouble("n", origin), o.GetDouble("k", 0), o.GetString("name", null));
        }
    }

    /// <summary>The field of one layer: for the tangential combinations B (electric) and C (magnetic / Y0) at height y above the layer bottom,
    /// X(y) = p e^{i beta y} + q e^{-i beta y}, beta = k0 N cos(theta). The integrals over y use closed forms.</summary>
    public sealed class LayerField
    {
        public Complex Beta { get; internal set; }
        public double ThicknessM { get; internal set; }
        public Complex PB, QB, PC, QC;
        /// <summary>Weights turning (|B|^2, |C|^2) into |E|^2 (vector) and |H/Y0|^2 for this layer and polarisation.</summary>
        public double EofB, EofC, HofB, HofC;
        public double N, Ng;
        public bool IsSubstrateTail;

        public (Complex B, Complex C) At(double y)
        {
            var ep = Complex.Exp(Complex.ImaginaryOne * Beta * y); var em = Complex.Exp(-Complex.ImaginaryOne * Beta * y);
            return (PB * ep + QB * em, PC * ep + QC * em);
        }
        public double EnergyDensityIntegrand(double y, out double e2)
        {
            var (b, c) = At(y);
            double bb = b.Real * b.Real + b.Imaginary * b.Imaginary, cc = c.Real * c.Real + c.Imaginary * c.Imaginary;
            e2 = EofB * bb + EofC * cc;
            return N * (2 * Ng - N) * e2 + (HofB * bb + HofC * cc);
        }

        private static Complex Phi(Complex x) => Complex.Abs(x) < 1e-8 ? 1 + x / 2 + x * x / 6 : (Complex.Exp(x) - 1) / x;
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

    public struct ResponsePoint
    {
        public double WavelengthM, Reflectance, Transmittance, Absorptance;
        public Complex R, T;
        public double PhaseRad, GroupDelayS, GddS2, TodS3;
    }

    public static class StackAnalysis
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private static readonly Complex I = Complex.ImaginaryOne;

        /// <summary>The invariant xi = n0 sin(theta0) at <paramref name="omega"/> for an incidence angle.</summary>
        public static double Xi(Stack s, double omega, double thetaRad) => s.Incident.IndexAt(omega) * Math.Sin(thetaRad);

        /// <summary>Solves the stack at one frequency; <paramref name="xi"/> = n0 sin(theta0) (real for a lossless incident medium).</summary>
        public static PolSolution Solve(Stack s, double omega, double xi, bool p)
        {
            var n0 = ThinFilm.ComplexIndex(s.Incident, omega);
            var ns = ThinFilm.ComplexIndex(s.Substrate, omega);
            double k0 = omega / C;
            var c0 = ThinFilm.CosTheta(n0, xi); var cs = ThinFilm.CosTheta(ns, xi);
            Complex eta0 = p ? n0 / c0 : n0 * c0, etaS = p ? ns / cs : ns * cs;
            int n = s.Layers.Count;
            var Mj = new (Complex a11, Complex a12, Complex a21, Complex a22)[n];
            var Nj = new Complex[n]; var Cj = new Complex[n]; var etaJ = new Complex[n];
            Complex m11 = 1, m12 = 0, m21 = 0, m22 = 1;
            for (int j = 0; j < n; j++)
            {
                var L = s.Layers[j];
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
            var tops = new List<(Complex B, Complex C)>();
            var layers = new LayerField[n];
            double xi2 = xi * xi;
            for (int j = n - 1; j >= 0; j--)
            {
                var L = s.Layers[j];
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
                FillWeights(tail, p, xi2, ns, s.Substrate, omega);
                sol.Substrate = tail;
            }
            return sol;
        }

        private static void FillWeights(LayerField lf, bool p, double xi2, Complex N, Material m, double omega)
        {
            double n = N.Real;
            lf.N = n; lf.Ng = m.GroupIndexAt(omega);
            double aN4 = Complex.Abs(N); aN4 = aN4 * aN4 * aN4 * aN4;
            if (p) { lf.EofB = 1; lf.EofC = xi2 / aN4; lf.HofB = 0; lf.HofC = 1; }
            else { lf.EofB = 1; lf.EofC = 0; lf.HofB = xi2; lf.HofC = 1; }
        }

        /// <summary>Stored electromagnetic energy of every layer divided by the incident power flux, in seconds
        /// (U/P = int[ n(2 n_g - n)|E|^2 + |H/Y0|^2 ] dz / (2 c Re(eta0) s0^2), s0 the tangential incident amplitude). Lossless media, any dispersion.</summary>
        public static double StoredEnergyOverPower(PolSolution sol, int layer)
        {
            var f = sol.Layers[layer];
            return EnergyIntegral(f, sol) ;
        }
        private static double EnergyIntegral(LayerField f, PolSolution sol)
        {
            double a = f.N * (2 * f.Ng - f.N);
            double wB = a * f.EofB + f.HofB, wC = a * f.EofC + f.HofC;
            double integral = double.IsInfinity(f.ThicknessM) ? f.Tail(wB, wC) : f.Integral(wB, wC, 0);
            return integral / (2 * C * sol.Eta0.Real);   // the unit-tangential normalisation cancels between U and P
        }
        /// <summary>
        /// The interference part of the energy of the standing wave in the incident medium, regularised (int_0^inf e^{2 i beta h} dh = i/(2 beta)), divided by the power:
        /// the Wigner delay of a coating whose reference plane is its top surface is (layers + this + substrate tail) / P. It is zero for a real r (r = +-1).
        /// </summary>
        public static double IncidentInterferenceEnergyOverPower(Stack s, PolSolution sol)
        {
            double w = sol.Omega; double n0 = s.Incident.IndexAt(w), ng = s.Incident.GroupIndexAt(w);
            double c0 = Math.Sqrt(Math.Max(1e-300, 1 - sol.Xi * sol.Xi / (n0 * n0)));
            double beta = w / C * n0 * c0, xi2 = sol.Xi * sol.Xi;
            double a = n0 * (2 * ng - n0);
            double eB = 1, eC = sol.IsP ? xi2 / Math.Pow(n0, 4) : 0, hB = sol.IsP ? 0 : xi2, hC = 1;
            double wB = a * eB + hB, wC = a * eC + hC;
            double eta2 = sol.Eta0.Real * sol.Eta0.Real;
            double cross = (-wB + wC * eta2) * sol.R.Imaginary / beta;
            return cross / (2 * C * sol.Eta0.Real);
        }

        public static double SubstrateTailEnergyOverPower(PolSolution sol) => sol.Substrate == null ? 0 : EnergyIntegral(sol.Substrate, sol);

        /// <summary>Phase-derivative response of the amplitude reflection, with Taylor step h = relStep * omega (default 1e-4).</summary>
        public static ResponsePoint Response(Stack s, double wavelengthM, double thetaRad, bool p, bool holdKx = false, double relStep = 1e-4)
        {
            double w0 = 2 * Math.PI * C / wavelengthM;
            double xiRef = Xi(s, w0, thetaRad);
            Func<double, double> xiAt = w => holdKx ? xiRef * w0 / w : Xi(s, w, thetaRad);
            Func<double, PolSolution> sol = w => Solve(s, w, xiAt(w), p);
            var c = sol(w0);
            double h = relStep * w0;
            var rm2 = sol(w0 - 2 * h).R; var rm1 = sol(w0 - h).R; var rp1 = sol(w0 + h).R; var rp2 = sol(w0 + 2 * h).R; var r0 = c.R;
            // phase differences by complex ratios (no unwrapping)
            double a2 = Arg(rp2 / rm2), a1 = Arg(rp1 / rm1);     // phi(+-h) and phi(+-2h) differences, no unwrapping
            double d1 = (8 * a1 - a2) / (12 * h);                 // five-point first derivative
            // second derivative: phi(w+h)+phi(w-h)-2phi(w) = arg(r+ r- / r0^2); fourth-order with +-2h terms
            double s1 = Arg(rp1 * rm1 / (r0 * r0)), s2 = Arg(rp2 * rm2 / (r0 * r0));
            double dd = (16 * s1 - s2) / (12 * h * h);
            // third derivative: (phi(2h) - 2 phi(h) + 2 phi(-h) - phi(-2h)) / (2 h^3)
            double ddd = (a2 - 2 * a1) / (2 * h * h * h);
            return new ResponsePoint
            {
                WavelengthM = wavelengthM, R = c.R, T = c.T, Reflectance = c.Reflectance, Transmittance = c.Transmittance, Absorptance = c.Absorptance,
                PhaseRad = Arg(c.R), GroupDelayS = d1, GddS2 = dd, TodS3 = ddd
            };
        }
        private static double Arg(Complex z) => Math.Atan2(z.Imaginary, z.Real);

        /// <summary>Phase of r_s minus phase of r_p (rad, in (-pi, pi]); zero at normal incidence.</summary>
        public static double SpPhaseDifference(Stack s, double wavelengthM, double thetaRad)
        {
            double w = 2 * Math.PI * C / wavelengthM; double xi = Xi(s, w, thetaRad);
            return Arg(Solve(s, w, xi, false).R / Solve(s, w, xi, true).R);
        }
    }
}
