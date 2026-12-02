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
//   PolSolution, LayerField  in the core (Physics/ThinFilmFields.cs): r, t and the exact field of every layer.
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

    // LayerField and PolSolution moved to the core (src/UltrafastEngine.Core/Physics/ThinFilmFields.cs, WP K8a) so that the fitting plugin's
    // `coating` operator uses the same field solution.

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

        /// <summary>Solves the stack at one frequency; <paramref name="xi"/> = n0 sin(theta0) (real for a lossless incident medium). The core
        /// <see cref="ThinFilmFields.Solve"/>.</summary>
        public static PolSolution Solve(Stack s, double omega, double xi, bool p) => ThinFilmFields.Solve(s.Incident, s.Substrate, s.Layers, omega, xi, p);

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
