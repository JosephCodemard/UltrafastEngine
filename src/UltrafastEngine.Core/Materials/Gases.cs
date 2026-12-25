using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;

namespace UltrafastEngine.Materials
{
    /// <summary>
    /// Data of the built-in gases (docs/reference/gases.md), read from the catalogue (Data/materials/gases, one file per gas, with the source and
    /// status of each number: docs/reference/materials-catalogue.md). Values are literature values good to ~10-30 %
    /// (electronic n2, polarisability anisotropy, dephasing times); every one can be overridden in a material definition.
    /// </summary>
    public sealed class GasData
    {
        public string Species;
        /// <summary>Ionisation potential (eV).</summary>
        public double IonizationEv;
        /// <summary>Orbital angular momentum l of the ionised electron (PPT/ADK), and an effective charge (molecules).</summary>
        public int L; public double ZEff = 1.0;
        /// <summary>Ionisation potentials (eV) and orbital l of charge stages 2, 3, ... of an atom (catalogue quantity "ionizationStages"; empty for a molecule).</summary>
        public double[] StageIonizationEv = new double[0]; public int[] StageL = new int[0];
        /// <summary>MO-ADK data of a molecule (catalogue quantity "moadk"): vertical ionisation potential (eV) and the coefficient sets (null: none).</summary>
        public double MoAdkIonizationEv; public MoAdkCoefficient[] MoAdkZhao2010, MoAdkTong2002;
        /// <summary>Electronic (instantaneous) n2 at 1 bar, 273 K (m^2/W).</summary>
        public double N2Electronic;
        /// <summary>Rigid-rotor data of a linear molecule: B, D (1/cm), polarisability anisotropy (volume, Angstrom^3),
        /// nuclear-spin weights of even / odd J, and the rotational coherence (dephasing) time at 1 bar, 293 K (s).</summary>
        public double RotB, RotD, AnisotropyA3, GEven, GOdd, T2At1Bar;
        public bool Molecular => RotB > 0;
        /// <summary>Vibrational Q-branch data (catalogue quantity "vibration"): frequency (Hz), derivative of the mean polarisability volume with the
        /// normal coordinate (m^2), reduced mass (u), the density-dependent linewidth FWHM = A / rho + B rho + C (A in Hz amagat, B in Hz / amagat, C in Hz;
        /// rho in amagat; A is scaled with sqrt(T / reference) as the diffusion-limited, Dicke-narrowed term) or a constant dephasing time T2 (s, NaN when
        /// the linewidth law is given).</summary>
        public double VibFrequencyHz, VibAlphaDerivM2, VibReducedMassU, VibA, VibB, VibC, VibT2S = double.NaN, VibRefTemperatureK = 293.15;
        /// <summary>Temperature law of the linewidth: A scales as (T / Tref)^VibAExponent (0.5 when the catalogue gives none), B as
        /// B + VibBLinear (T - Tref) + VibBQuadratic (T - Tref)^2 (Hz / amagat / K, Hz / amagat / K^2).</summary>
        public double VibAExponent = 0.5, VibBLinear, VibBQuadratic;
        /// <summary>Differences of the rotational constants between the levels v = 1 and v = 0, B1 - B0 and D1 - D0 (1/cm; both 0 when not given).
        /// With them and the ground-state rotation data the Q branch is split into its Q(J) lines, each weighted by the thermal population of J;
        /// <see cref="VibFrequencyHz"/> is then the Q(J = VibReferenceJ) line.</summary>
        public double VibDeltaB, VibDeltaD; public int VibReferenceJ = 1;
        public bool HasQBranchStructure => VibDeltaB != 0 && Molecular;
        public bool HasVibration => VibFrequencyHz > 0;
        /// <summary>Optional density-dependent rotational linewidth law FWHM = A / rho + B rho (catalogue quantity "rotationalLinewidth").</summary>
        public double RotLinewidthA, RotLinewidthB; public bool HasRotationalLinewidthLaw;

        /// <summary>The catalogue entry of the gas (its quantities carry the source and status of each number).</summary>
        public CatalogueEntry Entry;

        /// <summary>The gases with ionisation data, from the catalogue (Data/materials/gases). Air is a mixture and is not in the table.</summary>
        public static Dictionary<string, GasData> Table => Catalogue.Cached("gasdata.table", () =>
        {
            var t = new Dictionary<string, GasData>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Catalogue.Entries("gas"))
            {
                var ion = e.TryQ("ionization");
                if (ion == null) continue;
                var g = new GasData { Species = e.Id, Entry = e, IonizationEv = ion.Number("ionizationEv"), L = (int)Math.Round(ion.Number("orbitalL")), ZEff = ion.Number("zEff"), N2Electronic = e.Q("n2Electronic").Number("valueM2PerWPerBar273K") };
                var rot = e.TryQ("rotation");
                if (rot != null)
                {
                    g.RotB = rot.Number("rotationalConstantBPerCm"); g.RotD = rot.Number("centrifugalDistortionDPerCm"); g.AnisotropyA3 = rot.Number("polarizabilityAnisotropyA3");
                    g.GEven = rot.Number("nuclearSpinWeightEven"); g.GOdd = rot.Number("nuclearSpinWeightOdd");
                    g.T2At1Bar = e.Q("dephasing").Number("t2At1BarS");
                }
                var vib = e.TryQ("vibration");
                if (vib != null)
                {
                    var j = vib.Json;
                    g.VibFrequencyHz = vib.Number("vibrationalFrequencyHz"); g.VibAlphaDerivM2 = vib.Number("polarizabilityDerivativeM2"); g.VibReducedMassU = vib.Number("reducedMassU");
                    g.VibA = j.GetDouble("linewidthAHzAmagat", 0); g.VibB = j.GetDouble("linewidthBHzPerAmagat", 0); g.VibC = j.GetDouble("linewidthCHz", 0);
                    g.VibT2S = j.GetDouble("dephasingTimeS", double.NaN); g.VibRefTemperatureK = j.GetDouble("referenceTemperatureK", 293.15);
                    g.VibAExponent = j.GetDouble("linewidthATemperatureExponent", 0.5); g.VibBLinear = j.GetDouble("linewidthBLinearHzPerAmagatPerK", 0); g.VibBQuadratic = j.GetDouble("linewidthBQuadraticHzPerAmagatPerK2", 0);
                    g.VibDeltaB = j.GetDouble("qBranchDeltaBPerCm", 0); g.VibDeltaD = j.GetDouble("qBranchDeltaDPerCm", 0); g.VibReferenceJ = j.GetInt("frequencyLineRotationalLevel", 1);
                }
                var st = e.TryQ("ionizationStages");
                if (st != null)
                {
                    var list = st.Json.GetArray("stages").Select(x => x.AsObject()).ToList();
                    g.StageIonizationEv = list.Select(x => x.GetRequiredDouble("ionizationEv", st.Path)).ToArray();
                    g.StageL = list.Select(x => x.GetInt("orbitalL", 0)).ToArray();
                }
                var mo = e.TryQ("moadk");
                if (mo != null)
                {
                    MoAdkCoefficient[] Set(string key) => mo.Json.GetArray(key)?.Select(x => x.AsArray()).Select(a => new MoAdkCoefficient((int)a[0].AsDouble(), (int)a[1].AsDouble(), a[2].AsDouble())).ToArray();
                    g.MoAdkIonizationEv = mo.Number("ionizationEv"); g.MoAdkZhao2010 = Set("zhao2010"); g.MoAdkTong2002 = Set("tong2002");
                }
                var rl = e.TryQ("rotationalLinewidth");
                if (rl != null) { g.RotLinewidthA = rl.Json.GetDouble("linewidthAHzAmagat", 0); g.RotLinewidthB = rl.Json.GetDouble("linewidthBHzPerAmagat", 0); g.HasRotationalLinewidthLaw = true; }
                t[e.Id] = g;
            }
            return t;
        });

        /// <summary>Mole fractions of dry air used for its nonlinear and ionisation responses (catalogue entry Air, quantity "composition").</summary>
        public static (string Species, double Fraction)[] AirComposition => Catalogue.Cached("gasdata.air", () =>
        {
            var c = Catalogue.Get("Air", "gas").Q("composition").Json.GetObject("fractions");
            return c.Select(kv => (kv.Key, kv.Value.AsDouble())).ToArray();
        });

        /// <summary>Electronic n2 per bar at 273 K of every gas of the catalogue, including Air (m^2/W).</summary>
        public static Dictionary<string, double> N2PerBar => Catalogue.Cached("gasdata.n2", () =>
            Catalogue.Entries("gas").Where(e => e.Has("n2Electronic")).ToDictionary(e => e.Id, e => e.Q("n2Electronic").Number("valueM2PerWPerBar273K"), StringComparer.OrdinalIgnoreCase));

        public static GasData Get(string species) => species != null && Table.TryGetValue(species, out var g) ? g : null;
    }

    /// <summary>
    /// Rotational Raman (molecular orientation) response of a linear molecule, from the rigid-rotor density matrix in
    /// first order (Kubo): for a pump polarised along e,
    /// <code>Δ⟨cos²θ⟩(t) = ∫ χ(t - t') F(t') dt',  F = Δα I / (2 n0 c ε0),
    /// χ(τ) = (4 / 15ħ) Σ_J (J+1)(J+2)/(2J+3) (p_J - p_{J+2}) sin(ω_J τ) exp(-τ / T2),  ω_J = (E_{J+2} - E_J)/ħ</code>
    /// with p_J the thermal population of one (J, M) state (nuclear-spin weights included), E_J = hc (B J(J+1) - D J²(J+1)²).
    /// The index change along the pump is Δn_∥ = N Δα Δ⟨cos²θ⟩ / (2 n0 ε0), so
    /// <code>R(τ) = N Δα² χ(τ) / (4 n0² c ε0²)</code> and perpendicular light sees -1/2 of it. Its time integral is
    /// the adiabatic orientational n2 (for an isolated molecule 3/4 of the thermal-equilibrium value, approached at room
    /// temperature: ∫χ → 1 / (15 kT)). Mixtures add their kernels.
    /// <para>The same class also hosts the vibrational Q-branch lines of a gas (<see cref="Vibrational"/>): an isotropic damped oscillator
    /// Q'' + 2 Γ Q' + Ω² Q = α' ⟨E²⟩ / (2 μ), index change Δn = N α' Q / (2 n0 ε0), so
    /// <code>R(τ) = N α'² / (4 n0² c ε0² μ Ω) sin(Ω τ) exp(-Γ τ),  α' = 4π ε0 dα/dQ</code>
    /// (dα/dQ in m², the polarisability volume per unit length) and a line of FWHM Γ / π (Hz). Its steady-state Raman gain at the Stokes shift is
    /// g = (ω_s / c) N α'² / (4 n0² c ε0² μ Ω Γ) (intensity, m/W). It adds the same way to every path that already convolves the rotational kernel
    /// (envelope, spatial, device kernels) and is scalar: a two-polarisation run with it is refused.</para>
    /// </summary>
    public sealed class RotationalRamanResponse : IAnisotropicResponse, Physics.IPaddedKernelResponse
    {
        private const double Hbar = 1.054571817e-34, Kb = 1.380649e-23, Eps0 = 8.8541878128e-12, Hc = 6.62607015e-34 * 2.99792458e10; // J cm
        private readonly List<(double Omega, double Weight, double Gamma)> _lines = new List<(double, double, double)>();  // R(t) = sum W sin(w t) exp(-g t)
        private readonly string _d;
        private readonly object _lock = new object();
        private int _cacheN; private double _cacheDt; private Complex[] _cacheK;

        public string Description => _d;
        public double AdiabaticN2 => _lines.Sum(l => l.Weight * l.Omega / (l.Omega * l.Omega + l.Gamma * l.Gamma));
        public IReadOnlyList<(double Omega, double Weight, double Gamma)> Lines => _lines;

        private RotationalRamanResponse(string d) { _d = d; }
        private int _vibCount;
        /// <summary>Number of vibrational Q-branch lines (they follow the rotational lines in <see cref="Lines"/>).</summary>
        public int VibrationalLineCount => _vibCount;
        /// <summary>The largest vibrational angular frequency (rad/s), 0 without vibrational lines: the Stokes shift the grid must span.</summary>
        public double VibrationalOmegaRadPerS => _vibCount == 0 ? 0 : _lines.Skip(_lines.Count - _vibCount).Max(l => l.Omega);

        /// <summary>The Raman response behind a (possibly scaled) anisotropic response, or null.</summary>
        public static RotationalRamanResponse Unwrap(IAnisotropicResponse r)
        {
            while (r is ScaledAnisotropicResponse s) r = s.Inner;
            return r as RotationalRamanResponse;
        }

        /// <summary>Number density of one amagat (m^-3): 101325 Pa at 273.15 K.</summary>
        public const double AmagatPerM3 = 2.6867774e25;

        /// <summary>Linewidth FWHM (Hz) of the density-dependent law A_eff / rho + B rho + C, rho in amagat, A_eff = A sqrt(T / Tref): the first
        /// term is the diffusion-limited (Dicke-narrowed Doppler) width, the second the collisional width. The dephasing time (the decay time
        /// of the oscillation amplitude) is 1 / (pi FWHM).</summary>
        public static double LinewidthHz(double aHzAmagat, double bHzPerAmagat, double cHz, double densityAmagat, double temperatureK, double referenceTemperatureK)
        {
            if (!(densityAmagat > 0)) return double.PositiveInfinity;
            return aHzAmagat * Math.Sqrt(temperatureK / referenceTemperatureK) / densityAmagat + bHzPerAmagat * densityAmagat + cHz;
        }

        /// <summary>Linewidth FWHM (Hz) of the law A (T / Tref)^aExponent / rho + [B + bLinear (T - Tref) + bQuadratic (T - Tref)^2] rho + C (rho in amagat):
        /// the form Bischel and Dyer fitted to the H2 Q(1) line (Phys. Rev. A 33, 3113 (1986)). With aExponent = 0.5 and no B terms it is <see cref="LinewidthHz(double, double, double, double, double, double)"/>.</summary>
        public static double LinewidthHz(double aHzAmagat, double bHzPerAmagat, double cHz, double densityAmagat, double temperatureK, double referenceTemperatureK,
            double aExponent, double bLinearHzPerAmagatPerK, double bQuadraticHzPerAmagatPerK2)
        {
            if (!(densityAmagat > 0)) return double.PositiveInfinity;
            double dT = temperatureK - referenceTemperatureK;
            return aHzAmagat * Math.Pow(temperatureK / referenceTemperatureK, aExponent) / densityAmagat
                + (bHzPerAmagat + bLinearHzPerAmagatPerK * dT + bQuadraticHzPerAmagatPerK2 * dT * dT) * densityAmagat + cHz;
        }

        /// <summary>Thermal populations of the rotational levels J of a linear molecule (nuclear-spin weights and 2J + 1 included, summing to 1), up to
        /// the J where the Boltzmann factor falls below e^-30: E_J = hc (B J(J+1) - D J^2 (J+1)^2).</summary>
        public static double[] RotationalPopulations(GasData g, double temperatureK)
        {
            var w = new List<double>(); double z = 0;
            for (int J = 0; J < 400; J++)
            {
                double e = Hc * (g.RotB * J * (J + 1) - g.RotD * J * J * (J + 1.0) * (J + 1.0)) / (Kb * temperatureK);
                double b = (J % 2 == 0 ? g.GEven : g.GOdd) * (2 * J + 1) * Math.Exp(-e);
                w.Add(b); z += b;
                if (J > 5 && e > 30) break;
            }
            return w.Select(x => x / z).ToArray();
        }

        /// <summary>One damped-oscillator Q-branch line of N molecules per m^3: dAlphaDQM2 in m^2, reducedMassKg in kg, t2S the decay time of the amplitude.</summary>
        public static RotationalRamanResponse FromVibration(double numberDensityPerM3, double omegaRadPerS, double dAlphaDQM2, double reducedMassKg, double t2S, double n0 = 1.0, string label = null)
        {
            if (!(numberDensityPerM3 > 0) || !(omegaRadPerS > 0) || !(reducedMassKg > 0) || !(t2S > 0)) throw new ArgumentException("a vibrational Raman line needs positive number density, frequency, reduced mass and dephasing time");
            double ap = 4 * Math.PI * Eps0 * dAlphaDQM2;
            double w = numberDensityPerM3 * ap * ap / (4 * n0 * n0 * 2.99792458e8 * Eps0 * Eps0 * reducedMassKg * omegaRadPerS);
            var r = new RotationalRamanResponse(string.Format(CultureInfo.InvariantCulture, "vibrational Raman: {0} line at {1:G6} THz, T2 = {2:G3} ps", label ?? "Q-branch", omegaRadPerS / (2 * Math.PI) * 1e-12, t2S * 1e12));
            r._lines.Add((omegaRadPerS, w, 1 / t2S)); r._vibCount = 1;
            return r;
        }

        /// <summary>Steady-state intensity Raman gain (m/W) of a Stokes wave at angular frequency stokesOmega for the pump of this response's line number
        /// <paramref name="line"/> (exact for the single damped oscillator, counter-rotating term included): g = 2 (ω_s / c) |Im R~(Ω)|,
        /// R~(Δ) = ∫ R e^{-iΔτ} dτ.</summary>
        public double SteadyStateGainMPerW(int line, double stokesOmegaRadPerS)
        {
            var (om, w, g) = _lines[line];
            // R~(Δ = Ω) = W / (2i) [1 / Γ - 1 / (Γ + 2 i Ω)]
            var rt = w / (2 * Complex.ImaginaryOne) * (1 / new Complex(g, 0) - 1 / new Complex(g, 2 * om));
            return 2 * stokesOmegaRadPerS / 2.99792458e8 * Math.Abs(rt.Imaginary);
        }

        /// <summary>Steady-state intensity Raman gain (m/W) of a Stokes wave shifted by <paramref name="shiftRadPerS"/> below a monochromatic pump, summed over
        /// all vibrational lines of this response: g = 2 (ω_s / c) |Im R~_vib(shift)|. For a gas with a resolved Q branch (H2) the narrowband gain at the
        /// Q(1) shift is the Q(1) population times the gain the whole branch would have in one line.</summary>
        public double VibrationalGainMPerW(double shiftRadPerS, double stokesOmegaRadPerS)
        {
            Complex rt = 0;
            foreach (var (om, w, g) in _lines.Skip(_lines.Count - _vibCount))
                rt += w / (2 * Complex.ImaginaryOne) * (1 / new Complex(g, shiftRadPerS - om) - 1 / new Complex(g, shiftRadPerS + om));
            return 2 * stokesOmegaRadPerS / 2.99792458e8 * Math.Abs(rt.Imaginary);
        }

        /// <summary>Vibrational Q-branch response of a gas (or mixture) at pressure / temperature: the catalogue's frequency, polarisability derivative
        /// and reduced mass with the density-dependent linewidth law (or its constant T2); <paramref name="t2Override"/> replaces the dephasing time.
        /// Each species uses its own partial density (self-broadening; foreign-gas broadening is not modelled). Null when no species has vibrational data.</summary>
        public static RotationalRamanResponse Vibrational(IEnumerable<(string Species, double Fraction)> mixture, double pressureBar, double temperatureK, double n0 = 1.0, double t2Override = double.NaN)
        {
            const double Mu = 1.66053906660e-27;
            RotationalRamanResponse res = null;
            double ntot = pressureBar * 1e5 / (Kb * temperatureK);
            foreach (var (sp, frac) in mixture)
            {
                var g = GasData.Get(sp);
                if (g == null || !g.HasVibration || frac <= 0) continue;
                double N = ntot * frac, rho = N / AmagatPerM3;
                double t2 = !double.IsNaN(t2Override) ? t2Override
                    : !double.IsNaN(g.VibT2S) ? g.VibT2S
                    : 1 / (Math.PI * LinewidthHz(g.VibA, g.VibB, g.VibC, rho, temperatureK, g.VibRefTemperatureK, g.VibAExponent, g.VibBLinear, g.VibBQuadratic));
                string label = sp + string.Format(CultureInfo.InvariantCulture, " x{0:G3} at {1:G4} bar, {2:G4} K", frac, pressureBar, temperatureK);
                RotationalRamanResponse one;
                if (g.HasQBranchStructure)
                {
                    // the Q branch as its Q(J) lines: population p_J of J (nuclear-spin statistics), frequency
                    // nu_Q(J) = nu_Q(Jref) + c [(B1 - B0)(J(J+1) - Jref(Jref+1)) - (D1 - D0)(J^2(J+1)^2 - Jref^2(Jref+1)^2)]; the isotropic matrix element
                    // and the linewidth law are taken the same for every J (the law is the Q(1) measurement).
                    var pj = RotationalPopulations(g, temperatureK);
                    Func<int, double> term = J => g.VibDeltaB * J * (J + 1) - g.VibDeltaD * (double)J * J * (J + 1) * (J + 1);
                    int jr = g.VibReferenceJ; one = null;
                    for (int J = 0; J < pj.Length; J++)
                    {
                        if (pj[J] < 1e-6) continue;
                        double nu = g.VibFrequencyHz + 2.99792458e10 * (term(J) - term(jr));
                        var line = FromVibration(N * pj[J], 2 * Math.PI * nu, g.VibAlphaDerivM2, g.VibReducedMassU * Mu, t2, n0, "Q(" + J + ")");
                        one = one == null ? line : Combine(one, line);
                    }
                    one = one.Relabelled(string.Format(CultureInfo.InvariantCulture, "vibrational Raman: {0} Q branch, {1} Q(J) lines (Q({2}) at {3:G6} THz holds {4:P1}), T2 = {5:G3} ps", label, one._vibCount, jr, g.VibFrequencyHz * 1e-12, pj[jr], t2 * 1e12));
                }
                else one = FromVibration(N, 2 * Math.PI * g.VibFrequencyHz, g.VibAlphaDerivM2, g.VibReducedMassU * Mu, t2, n0, label);
                res = res == null ? one : Combine(res, one);
            }
            return res;
        }

        private RotationalRamanResponse Relabelled(string d)
        {
            var r = new RotationalRamanResponse(d); r._lines.AddRange(_lines); r._vibCount = _vibCount; return r;
        }

        /// <summary>The sum of two responses (rotational lines of <paramref name="a"/> and <paramref name="b"/> first, vibrational lines last); null counts as empty.</summary>
        public static RotationalRamanResponse Combine(RotationalRamanResponse a, RotationalRamanResponse b)
        {
            if (a == null) return b;
            if (b == null) return a;
            var r = new RotationalRamanResponse(a._d + "; " + b._d);
            var rot = a._lines.Take(a._lines.Count - a._vibCount).Concat(b._lines.Take(b._lines.Count - b._vibCount));
            var vib = a._lines.Skip(a._lines.Count - a._vibCount).Concat(b._lines.Skip(b._lines.Count - b._vibCount));
            r._lines.AddRange(rot); r._lines.AddRange(vib); r._vibCount = a._vibCount + b._vibCount;
            return r;
        }

        /// <summary>Response of a gas (or mixture: species with mole fractions) at pressure / temperature.</summary>
        public static RotationalRamanResponse For(IEnumerable<(string Species, double Fraction)> mixture, double pressureBar, double temperatureK, double n0 = 1.0, double t2Override = double.NaN, bool linewidthLaw = false)
        {
            var parts = new List<string>();
            var r = new RotationalRamanResponse(null);
            double ntot = pressureBar * 1e5 / (Kb * temperatureK);
            foreach (var (sp, frac) in mixture)
            {
                var g = GasData.Get(sp);
                if (g == null || !g.Molecular || frac <= 0) continue;
                double N = ntot * frac;
                double da = 4 * Math.PI * Eps0 * g.AnisotropyA3 * 1e-30;
                double pref = N * da * da / (4 * n0 * n0 * 2.99792458e8 * Eps0 * Eps0) * 4 / (15 * Hbar);
                double t2;
                if (!double.IsNaN(t2Override)) t2 = t2Override;
                else if (linewidthLaw)
                {
                    if (!g.HasRotationalLinewidthLaw) throw new ArgumentException("dephasingModel \"linewidthLaw\": the catalogue has no rotational linewidth law for " + sp + " (it has one for " + string.Join(", ", GasData.Table.Values.Where(x => x.HasRotationalLinewidthLaw).Select(x => x.Species)) + "); give dephasingTimeS instead");
                    t2 = 1 / (Math.PI * LinewidthHz(g.RotLinewidthA, g.RotLinewidthB, 0, N / AmagatPerM3, temperatureK, 293.15));
                }
                else t2 = g.T2At1Bar / Math.Max(pressureBar, 1e-6) * Math.Sqrt(temperatureK / 293.15);
                double gam = 1 / t2;
                // populations
                Func<int, double> E = J => Hc * (g.RotB * J * (J + 1) - g.RotD * J * J * (J + 1) * (J + 1));
                Func<int, double> gw = J => J % 2 == 0 ? g.GEven : g.GOdd;
                int jmax = 0; double z = 0;
                for (int J = 0; J < 400; J++)
                {
                    double b = gw(J) * Math.Exp(-E(J) / (Kb * temperatureK));
                    z += (2 * J + 1) * b;
                    if (J > 5 && E(J) / (Kb * temperatureK) > 30) { jmax = J; break; }
                    jmax = J;
                }
                for (int J = 0; J + 2 <= jmax; J++)
                {
                    double pj = gw(J) * Math.Exp(-E(J) / (Kb * temperatureK)) / z, pj2 = gw(J + 2) * Math.Exp(-E(J + 2) / (Kb * temperatureK)) / z;
                    double w = (pj - pj2) * (J + 1.0) * (J + 2.0) / (2 * J + 3.0);
                    if (w == 0) continue;
                    double om = (E(J + 2) - E(J)) / Hbar;
                    r._lines.Add((om, pref * w, gam));
                }
                parts.Add(string.Format(CultureInfo.InvariantCulture, "{0} x{1:G3} (B = {2:G5} /cm, d_alpha = {3:G3} A^3, T2 = {4:G3} ps)", sp, frac, g.RotB, g.AnisotropyA3, t2 * 1e12));
            }
            if (r._lines.Count == 0) return null;
            var res = new RotationalRamanResponse("rotational Raman: " + string.Join(", ", parts) + string.Format(CultureInfo.InvariantCulture, " at {0:G4} bar, {1:G4} K", pressureBar, temperatureK));
            res._lines.AddRange(r._lines);
            return res;
        }

        /// <summary>R(t) (m^2/W/s).</summary>
        public double KernelAt(double t) => t < 0 ? 0 : _lines.Sum(l => l.Weight * Math.Sin(l.Omega * t) * Math.Exp(-l.Gamma * t));

        /// <summary>Exact integral of R over [a, b] (bin-integrated kernel: no aliasing of fast lines on coarse grids).</summary>
        private double Integral(double a, double b)
        {
            double s = 0;
            foreach (var (w, W, g) in _lines)
            {
                // ∫ e^{-g t} sin(w t) dt = -e^{-g t} (g sin(w t) + w cos(w t)) / (g^2 + w^2)
                double d = g * g + w * w;
                double Fa = -Math.Exp(-g * a) * (g * Math.Sin(w * a) + w * Math.Cos(w * a)) / d;
                double Fb = -Math.Exp(-g * b) * (g * Math.Sin(w * b) + w * Math.Cos(w * b)) / d;
                s += W * (Fb - Fa);
            }
            return s;
        }

        /// <summary>The padded kernel spectrum used by <see cref="Convolve"/> for n samples of step dt (shared, cached; do not modify).</summary>
        public Complex[] PaddedKernelSpectrum(int n, double dt)
        {
            int m = Physics.AnisotropicKernels.PaddedLength(n);
            lock (_lock)
            {
                if (_cacheK == null || _cacheN != n || _cacheDt != dt)
                {
                    var k = new Complex[m];
                    // sample j holds the response to an impulse in bin 0 (trapezoid-consistent: half bin at t = 0)
                    k[0] = Integral(0, 0.5 * dt);
                    for (int j = 1; j < n; j++) k[j] = Integral((j - 0.5) * dt, (j + 0.5) * dt);
                    ComplexFft.TransformInPlace(k, -1, false);
                    _cacheK = k; _cacheN = n; _cacheDt = dt;
                }
                return _cacheK;
            }
        }

        public double[] Convolve(double[] x, double dt)
        {
            int n = x.Length;
            Complex[] K = PaddedKernelSpectrum(n, dt);
            int m = K.Length;
            var a = new Complex[m];
            for (int i = 0; i < n; i++) a[i] = x[i];
            ComplexFft.TransformInPlace(a, -1, false);
            for (int i = 0; i < m; i++) a[i] *= K[i];
            ComplexFft.TransformInPlace(a, +1, true);
            var y = new double[n];
            for (int i = 0; i < n; i++) y[i] = a[i].Real;
            return y;
        }
    }

    /// <summary>
    /// Refractive index of the gases without a Borzsonyi fit (dispersion formulas in n - 1 = Σ B_i / (C_i - σ²), σ in
    /// 1/um, at reference conditions), scaled with density p T_ref / (p_ref T).
    /// O2: Zhang et al., Appl. Opt. 47, 3143 (2008), 293.15 K; CO2: Bideau-Mehu et al., Opt. Commun. 9, 432 (1973),
    /// 273.15 K; H2: Peck &amp; Huang, JOSA 67, 1550 (1977), 273.15 K; all at 101325 Pa.
    /// </summary>
    public sealed class GasFormulaIndex : Models.IRefractiveIndex
    {
        private static Dictionary<string, (double C0, double[] B, double[] C, double Tref)> Forms => Catalogue.Cached("gasformula.forms", () =>
        {
            var d = new Dictionary<string, (double, double[], double[], double)>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Catalogue.Entries("gas"))
            {
                var q = e.TryQ("index");
                if (q != null && q.Text("model") == "dispersionFormula") d[e.Id] = (q.Number("c0"), q.Array("b"), q.Array("cPerUm2"), q.Number("referenceTemperatureK"));
            }
            return d;
        });
        public static bool Knows(string species) => Forms.ContainsKey(species);
        public static IEnumerable<string> Species => Forms.Keys;

        public string Name { get; }
        private readonly (double C0, double[] B, double[] C, double Tref) _f;
        private readonly double _scale;
        public double DensityFactor { get; }

        public GasFormulaIndex(string species, double pressureBar, double temperatureK)
        {
            if (!Forms.TryGetValue(species, out _f)) throw new ArgumentException("no dispersion formula for gas '" + species + "'");
            Name = species;
            _scale = pressureBar / 1.01325 * _f.Tref / temperatureK;
            DensityFactor = pressureBar * 273.0 / temperatureK;
        }

        public string Description => "gas " + Name + " (dispersion formula, density-scaled)";

        public void Evaluate(double[] omega, double[] nOut)
        {
            for (int i = 0; i < omega.Length; i++)
            {
                double l = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / omega[i] * 1e6, s2 = 1 / (l * l);
                double v = _f.C0;
                for (int k = 0; k < _f.B.Length; k++) v += _f.B[k] / (_f.C[k] - s2);
                nOut[i] = 1 + _scale * v;
            }
        }
    }
}
