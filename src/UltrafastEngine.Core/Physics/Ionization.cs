using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Physics
{
    /// <summary>A photo-ionisation rate: probability per neutral per second at a cycle-averaged intensity (W/m^2), or —
    /// in carrier-resolved mode — at an instantaneous field (V/m).</summary>
    public interface IIonizationRate
    {
        string Description { get; }
        /// <summary>Cycle-averaged rate (1/s per neutral) at intensity I (W/m^2) in a medium of index n0.</summary>
        double Rate(double intensityWPerM2);
        /// <summary>Quasi-static rate at an instantaneous field |E| (V/m); NaN if the model has no static limit.</summary>
        double StaticRate(double fieldVPerM);
        /// <summary>Energy taken from the field per ionisation event (J): the ionisation potential / band gap.</summary>
        double EnergyJ { get; }
    }

    /// <summary>Special functions used by the ionisation models.</summary>
    public static class IonizationMath
    {
        /// <summary>Dawson's integral D(x) = exp(-x^2) ∫0^x exp(t^2) dt (Rybicki's method, Numerical Recipes 6.10).</summary>
        public static double Dawson(double x)
        {
            const double H = 0.4, A1 = 2.0 / 3.0, A2 = 0.4, A3 = 2.0 / 7.0;
            const int NMAX = 6;
            if (double.IsNaN(x)) return x;   // Math.Sign throws on NaN; the caller reports a rate that is not finite
            double xx = Math.Abs(x);
            if (xx < 0.2) { double x2 = x * x; return x * (1 - A1 * x2 * (1 - A2 * x2 * (1 - A3 * x2))); }
            var c = new double[NMAX];
            for (int i = 0; i < NMAX; i++) { double t = (2 * i + 1) * H; c[i] = Math.Exp(-t * t); }
            int n0 = 2 * (int)(0.5 * xx / H + 0.5);
            double xp = xx - n0 * H, e1 = Math.Exp(2 * xp * H), e2 = e1 * e1, d1 = n0 + 1, d2 = d1 - 2, sum = 0;
            for (int i = 0; i < NMAX; i++, d1 += 2, d2 -= 2, e1 *= e2) sum += c[i] * (e1 / d1 + 1 / (d2 * e1));
            return 0.5641895835 * Math.Sign(x) * Math.Exp(-xp * xp) * sum;
        }

        /// <summary>Complete elliptic integrals K(m), E(m) with parameter m = k^2 (arithmetic-geometric mean).</summary>
        public static (double K, double E) Elliptic(double m)
        {
            if (m >= 1) return (double.PositiveInfinity, 1.0);
            double a = 1, b = Math.Sqrt(1 - m), c = Math.Sqrt(m), sum = 0.5 * c * c, pow = 0.5;
            for (int i = 0; i < 60 && Math.Abs(c) > 1e-16; i++)
            {
                double an = 0.5 * (a + b), bn = Math.Sqrt(a * b);
                c = 0.5 * (a - b); pow *= 2; sum += pow * c * c;
                a = an; b = bn;
            }
            double K = Math.PI / (2 * a);
            return (K, K * (1 - sum));
        }

        public static double LogGamma(double x)
        {
            // Lanczos approximation
            double[] g = { 676.5203681218851, -1259.1392167224028, 771.32342877765313, -176.61502916214059, 12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7 };
            if (x < 0.5) return Math.Log(Math.PI / Math.Abs(Math.Sin(Math.PI * x))) - LogGamma(1 - x);
            x -= 1; double a = 0.99999999999980993; double t = x + 7.5;
            for (int i = 0; i < 8; i++) a += g[i] / (x + i + 1);
            return 0.5 * Math.Log(2 * Math.PI) + (x + 0.5) * Math.Log(t) - t + Math.Log(a);
        }
    }

    internal static class Au
    {
        public const double Field = 5.14220674763e11;      // V/m
        public const double Energy = 4.3597447222071e-18;  // J (Hartree)
        public const double Time = 2.4188843265857e-17;    // s
        public const double Ev = 1.602176634e-19;
        public const double Eps0 = 8.8541878128e-12, Me = 9.1093837015e-31, Hbar = 1.054571817e-34, E = 1.602176634e-19;
        public static double FieldFromIntensity(double i, double n0) => Math.Sqrt(2 * Math.Max(i, 0) / (n0 * PhysicalConstants.SpeedOfLightMPerS * Eps0));
    }

    /// <summary>Multiphoton ionisation W = sigma_K I^K (cross section sigma_K in (m^2/W)^K / s).</summary>
    public sealed class MpiRate : IIonizationRate
    {
        public double SigmaK { get; } public int K { get; } public double EnergyJ { get; }
        public MpiRate(double sigmaK, int k, double ionizationEv) { SigmaK = sigmaK; K = k; EnergyJ = ionizationEv * Au.Ev; }
        public string Description => string.Format(CultureInfo.InvariantCulture, "MPI sigma_{0} = {1:G3}", K, SigmaK);
        public double Rate(double i) => SigmaK * Math.Pow(Math.Max(i, 0), K);
        public double StaticRate(double f) => double.NaN;
    }

    /// <summary>
    /// PPT (Perelomov-Popov-Terent'ev) cycle-averaged rate for an atom (or molecule with an effective charge) in a
    /// linearly polarised field, with the Ammosov-Delone-Krainov coefficient C_{n*l*} (m = 0):
    /// W = sqrt(6/π) C² f(l) Ip (2κ³/F)^{2n*-3/2} (1+γ²)^{3/4} A_0(ω, γ) exp(-(2κ³/3F) g(γ)), atomic units, κ = sqrt(2 Ip),
    /// n* = Z/κ, γ = ωκ/F the Keldysh parameter. Covers multiphoton (γ ≫ 1, W ∝ I^K) and tunnel (γ ≪ 1, → ADK) regimes.
    /// The Coulomb factor carries Popov's correction (1 + 2γ/e)^{-2n*}, so the multiphoton limit scales as I^K.
    /// The ADK rate (cycle-averaged and quasi-static) is the γ → 0 limit (<see cref="AdkRate"/>).
    /// </summary>
    public sealed class PptRate : IIonizationRate
    {
        public double IpAu { get; } public double Z { get; } public int L { get; } public double OmegaAu { get; } public double N0 { get; }
        public double EnergyJ => IpAu * Au.Energy;
        private readonly double _kappa, _ns, _c2;
        public PptRate(double ionizationEv, double omega0, double z = 1, int l = 1, double n0 = 1)
        {
            IpAu = ionizationEv * Au.Ev / Au.Energy; Z = z; L = l; OmegaAu = omega0 * Au.Time; N0 = n0;
            _kappa = Math.Sqrt(2 * IpAu); _ns = Z / _kappa;
            double ls = _ns - 1;
            _c2 = Math.Exp(2 * _ns * Math.Log(2) - Math.Log(_ns) - IonizationMath.LogGamma(_ns + ls + 1) - IonizationMath.LogGamma(_ns - ls));
        }
        public string Description => string.Format(CultureInfo.InvariantCulture, "PPT (Ip = {0:G4} eV, Z = {1:G3}, l = {2})", IpAu * Au.Energy / Au.Ev, Z, L);

        /// <summary>The parameters of the closed form for a device kernel (slots of <see cref="PlasmaDeviceSpec.RateParameters"/>).</summary>
        internal void DeviceParameters(double[] p, int o)
        {
            p[o] = PlasmaDeviceSpec.RateKindPpt; p[o + 1] = L; p[o + 2] = N0; p[o + 3] = OmegaAu; p[o + 4] = IpAu; p[o + 5] = _c2; p[o + 6] = _ns;
            p[o + 7] = Au.Field; p[o + 20] = Au.Time;
        }

        public double Rate(double intensity)
        {
            double F = Au.FieldFromIntensity(intensity, N0) / Au.Field;
            if (F <= 0) return 0;
            double k3 = _kappa * _kappa * _kappa, w = OmegaAu, g = w * _kappa / F;
            if (g >= 1e100) return 0;   // a field this weak (I below about 1e-180 W/m^2) has no rate in double; g^2 would overflow to a NaN
            double asg = Math.Log(g + Math.Sqrt(1 + g * g)), sq = Math.Sqrt(1 + g * g);
            double gg = 3 / (2 * g) * ((1 + 1 / (2 * g * g)) * asg - sq / (2 * g));
            double alpha = 2 * (asg - g / sq), beta = 2 * g / sq, nu = IpAu / w * (1 + 1 / (2 * g * g));
            double sum = 0;
            int k0 = (int)Math.Ceiling(nu);
            for (int k = k0; k < k0 + 20000; k++)
            {
                double d = k - nu, term = Math.Exp(-alpha * d) * IonizationMath.Dawson(Math.Sqrt(beta * d));
                sum += term;
                if (k > k0 + 10 && term < 1e-10 * sum) break;
            }
            double A0 = 4 / Math.Sqrt(3 * Math.PI) * g * g / (1 + g * g) * sum;
            double logW = 0.5 * Math.Log(6 / Math.PI) + Math.Log(_c2 * (2 * L + 1) * IpAu) + (2 * _ns - 1.5) * Math.Log(2 * k3 / F) + 0.75 * Math.Log(1 + g * g) + Math.Log(Math.Max(A0, 1e-300)) - 2 * k3 / (3 * F) * gg
                - 2 * _ns * Math.Log(1 + 2 * g / Math.E);   // Popov's Coulomb correction for gamma >~ 1 (Phys. Usp. 47, 855 (2004)): restores W ~ I^K
            return Math.Exp(logW) / Au.Time;
        }

        /// <summary>Quasi-static (instantaneous) ADK tunnel rate at field |E|.</summary>
        public double StaticRate(double field) => AdkRate.Static(field, IpAu, _ns, _c2, L);
    }

    /// <summary>ADK tunnel ionisation: cycle-averaged W = C² f(l) Ip sqrt(3F/(π κ³)) (2κ³/F)^{2n*-1} exp(-2κ³/(3F)) (a.u.),
    /// and the quasi-static rate (without the cycle-averaging factor) for carrier-resolved propagation.</summary>
    public sealed class AdkRate : IIonizationRate
    {
        private readonly double _ip, _ns, _c2, _n0; private readonly int _l;
        public double EnergyJ => _ip * Au.Energy;
        public AdkRate(double ionizationEv, double z = 1, int l = 1, double n0 = 1)
        {
            _ip = ionizationEv * Au.Ev / Au.Energy; _l = l; _n0 = n0;
            double kappa = Math.Sqrt(2 * _ip); _ns = z / kappa;
            double ls = _ns - 1;
            _c2 = Math.Exp(2 * _ns * Math.Log(2) - Math.Log(_ns) - IonizationMath.LogGamma(_ns + ls + 1) - IonizationMath.LogGamma(_ns - ls));
        }
        public string Description => string.Format(CultureInfo.InvariantCulture, "ADK (Ip = {0:G4} eV)", _ip * Au.Energy / Au.Ev);

        /// <summary>The parameters of the closed form for a device kernel (slots of <see cref="PlasmaDeviceSpec.RateParameters"/>).</summary>
        internal void DeviceParameters(double[] p, int o)
        {
            p[o] = PlasmaDeviceSpec.RateKindAdk; p[o + 1] = _l; p[o + 2] = _n0; p[o + 4] = _ip; p[o + 5] = _c2; p[o + 6] = _ns;
            p[o + 7] = Au.Field; p[o + 20] = Au.Time;
        }

        internal static double Static(double field, double ip, double ns, double c2, int l)
        {
            double F = Math.Abs(field) / Au.Field;
            if (F <= 0) return 0;
            double k3 = Math.Pow(2 * ip, 1.5);
            return Math.Exp(Math.Log(c2 * (2 * l + 1) * ip) + (2 * ns - 1) * Math.Log(2 * k3 / F) - 2 * k3 / (3 * F)) / Au.Time;
        }
        public double StaticRate(double field) => Static(field, _ip, _ns, _c2, _l);
        public double Rate(double intensity)
        {
            double E = Au.FieldFromIntensity(intensity, _n0), F = E / Au.Field;
            if (F <= 0) return 0;
            double k3 = Math.Pow(2 * _ip, 1.5);
            return Math.Sqrt(3 * F / (Math.PI * k3)) * StaticRate(E);
        }
    }

    /// <summary>
    /// Keldysh photo-ionisation of a dielectric (band gap Ug, reduced mass m*), cycle averaged (Keldysh 1965; form of
    /// Couairon &amp; Mysyrowicz, Phys. Rep. 441, 47 (2007)), per unit volume, returned per valence electron:
    /// W = (2ω/9π) (m*ω / ħ√Γ)^{3/2} Q(γ, x) exp(-π⟨x+1⟩ (K(Γ) - E(Γ)) / E(Ξ)) / ρ_n, Γ = γ²/(1+γ²), Ξ = 1/(1+γ²),
    /// γ = ω sqrt(m* Ug) / (e E), x = (2/π)(Ug/ħω) E(Ξ)/√Γ.
    /// </summary>
    public sealed class KeldyshRate : IIonizationRate
    {
        public double BandGapJ { get; } public double Mass { get; } public double Omega { get; } public double NeutralDensity { get; } public double N0 { get; }
        public double EnergyJ => BandGapJ;
        public KeldyshRate(double bandGapEv, double effectiveMass, double omega0, double neutralDensityM3, double n0)
        { BandGapJ = bandGapEv * Au.Ev; Mass = effectiveMass * Au.Me; Omega = omega0; NeutralDensity = neutralDensityM3; N0 = n0; }
        public string Description => string.Format(CultureInfo.InvariantCulture, "Keldysh (Ug = {0:G4} eV, m* = {1:G3} me)", BandGapJ / Au.Ev, Mass / Au.Me);
        public double StaticRate(double f) => double.NaN;

        public double Rate(double intensity)
        {
            double E = Au.FieldFromIntensity(intensity, N0);
            if (E <= 0) return 0;
            double w = Omega, g = w * Math.Sqrt(Mass * BandGapJ) / (Au.E * E);
            if (!(g < 1e6)) return 0;   // a field this weak (the far wing of a pulse): G rounds to 1, K(1) is infinite, and the rate is below 1e-100 of any usable one
            double G = g * g / (1 + g * g), X = 1 / (1 + g * g);
            var (kG, eG) = IonizationMath.Elliptic(G);
            var (kX, eX) = IonizationMath.Elliptic(X);
            double x = 2 / Math.PI * BandGapJ / (Au.Hbar * w) * eX / Math.Sqrt(G);
            double nx = Math.Floor(x + 1);
            double dec = Math.PI * (kG - eG) / eX;
            double sum = 0;
            for (int n = 0; n < 20000; n++)
            {
                double t = Math.Exp(-n * dec) * IonizationMath.Dawson(Math.Sqrt(Math.PI * Math.PI * (2 * nx - 2 * x + n) / (4 * kX * eX)));
                sum += t;
                if (n > 10 && t < 1e-12 * sum) break;
            }
            double Q = Math.Sqrt(Math.PI / (2 * kX)) * sum;
            double logW = Math.Log(2 * w / (9 * Math.PI)) + 1.5 * Math.Log(w * Mass / (Au.Hbar * Math.Sqrt(G))) + Math.Log(Math.Max(Q, 1e-300)) - nx * dec;
            return Math.Exp(logW) / NeutralDensity;
        }
    }

    /// <summary>
    /// Birth phase of tunnelling electrons (Corkum, Phys. Rev. Lett. 71, 1994 (1993)): an electron born at rest at phase φ0 of a linearly
    /// polarised field E0 cos(ωt) keeps the drift velocity (e E0 / m ω) sin φ0, a drift energy 2 U_p sin²φ0. A rate that is cycle averaged
    /// (the envelope and spatial models) gives no birth phase; electrons born with the quasi-static rate W(E0 |cos φ0|) of the model have the
    /// mean drift energy f U_p,
    /// <code>f(E0) = ∫ 2 sin²φ W(E0 cos φ) dφ / ∫ W(E0 cos φ) dφ   (φ from 0 to π/2),</code>
    /// f = 1 for a uniform birth phase, f → 3F/κ³ (atomic units, κ = √(2 Ip)) in the tunnel limit (the ADK exponent at the crest is a
    /// Gaussian of variance 3F/(2κ³) in φ). Rates without a static limit (MPI, Keldysh) have f = 1.
    /// <see cref="Table"/> holds ln f on <see cref="TableN"/> nodes of ln I (I = n0 c ε0 E0² / 2, the cycle-averaged intensity), from
    /// <see cref="PlasmaDeviceSpec.LnIMin"/> to <see cref="PlasmaDeviceSpec.LnIMax"/>; <see cref="FromTable"/> interpolates it linearly
    /// (the device kernel does the same arithmetic).
    /// </summary>
    public static class BirthPhase
    {
        public const int TableN = 1024;
        public static double DLnI => (PlasmaDeviceSpec.LnIMax - PlasmaDeviceSpec.LnIMin) / (TableN - 1);
        private static readonly Dictionary<string, double[]> Cache = new Dictionary<string, double[]>();

        /// <summary>True when the rate has a quasi-static limit (its birth phase follows the field).</summary>
        public static bool Applies(IIonizationRate rate) => rate != null && !double.IsNaN(rate.StaticRate(1));

        /// <summary>The mean drift energy of the electrons born in a field of amplitude E0 (V/m), in units of U_p (quadrature of the definition
        /// above; 1 for a rate without a static limit, NaN when the rate at E0 underflows).</summary>
        public static double DriftFraction(IIonizationRate rate, double fieldAmplitudeVPerM)
        {
            if (!Applies(rate)) return 1;
            if (rate is YudinIvanovRate yi) return YudinIvanovRate.DriftFraction(yi.BFromField(fieldAmplitudeVPerM));
            double e0 = fieldAmplitudeVPerM, w0 = rate.StaticRate(e0);
            if (!(w0 > 0) || double.IsInfinity(w0)) return double.NaN;
            double LnW(double phi) { double w = rate.StaticRate(e0 * Math.Cos(phi)); return w > 0 ? Math.Log(w / w0) : double.NegativeInfinity; }
            // the weight falls monotonically from the crest: integrate up to where it is e^-60 of its peak
            double hi = Math.PI / 2;
            if (!(LnW(hi * (1 - 1e-9)) > -60))
            {
                double lo = 0;
                for (int it = 0; it < 80; it++) { double m = 0.5 * (lo + hi); if (LnW(m) > -60) lo = m; else hi = m; }
            }
            const int M = 2000;   // Simpson intervals (even): more than 100 points per standard deviation of the birth phase
            double h = hi / M, num = 0, den = 0;
            for (int j = 0; j <= M; j++)
            {
                double phi = j * h, w = Math.Exp(LnW(phi)), s = Math.Sin(phi), c = j == 0 || j == M ? 1 : (j % 2 == 1 ? 4 : 2);
                num += c * 2 * s * s * w; den += c * w;
            }
            return num / den;
        }

        /// <summary>ln f at the <see cref="TableN"/> nodes for a rate in a medium of index n0 (cached per rate). A node whose rate underflows
        /// takes f ∝ E0 from the next node above (the tunnel limit; such a field ionises nothing).</summary>
        public static double[] Table(IIonizationRate rate, double n0)
        {
            string key = rate.GetType().FullName + "|" + rate.Description + "|" + n0.ToString("R", CultureInfo.InvariantCulture) + "|" +
                string.Join("|", new[] { 1e15, 1e17, 1e18 }.Select(x => rate.Rate(x).ToString("R", CultureInfo.InvariantCulture)));
            lock (Cache) if (Cache.TryGetValue(key, out var hit)) return hit;
            var tab = new double[TableN];
            double d = DLnI; bool applies = Applies(rate);
            for (int i = TableN - 1; i >= 0; i--)
            {
                double f = applies ? DriftFraction(rate, Au.FieldFromIntensity(Math.Exp(PlasmaDeviceSpec.LnIMin + i * d), n0)) : 1;
                tab[i] = f > 0 && !double.IsNaN(f) ? Math.Log(f) : i < TableN - 1 ? tab[i + 1] - 0.5 * d : 0;
            }
            lock (Cache) { if (Cache.Count > 64) Cache.Clear(); Cache[key] = tab; }
            return tab;
        }

        /// <summary>f at intensity I (W/m^2) from a table (linear in ln f between nodes; the end values outside the range).</summary>
        public static double FromTable(double[] lnF, double intensity)
        {
            if (!(intensity > 0)) return Math.Exp(lnF[0]);
            double x = (Math.Log(intensity) - PlasmaDeviceSpec.LnIMin) / DLnI;
            if (x <= 0) return Math.Exp(lnF[0]);
            if (x >= TableN - 1) return Math.Exp(lnF[TableN - 1]);
            int i = (int)x; double t = x - i;
            return Math.Exp(lnF[i] + t * (lnF[i + 1] - lnF[i]));
        }
    }

    /// <summary>A response that reports values after an element (peak electron density, ...).</summary>
    public interface IReportingResponse
    {
        void Report(IDictionary<string, double> values);
    }

    /// <summary>A response that found something during the run the user should know (the executor adds each, prefixed with the element, to the
    /// run's warnings once).</summary>
    public interface IWarningResponse
    {
        IReadOnlyList<string> RunWarnings { get; }
    }

    /// <summary>The hot-electron temperature of a plasma (ionization.electronTemperature): electron-phonon energy relaxation time (s), lattice
    /// temperature (K) and the temperature of photo-ionised electrons at birth (K).</summary>
    public sealed class ElectronTemperatureModel
    {
        public double ElectronPhononTimeS { get; }
        public double LatticeTemperatureK { get; }
        public double BirthTemperatureK { get; }
        /// <summary>The share eta of the built-in avalanche's inverse-bremsstrahlung power that heats the electrons; the rest ionises.</summary>
        public double AvalancheHeatFraction { get; }
        /// <summary>eta = 1 - ln 2: electrons that all gain energy at one rate and, on reaching U, give two at zero energy (the "ladder").</summary>
        public static readonly double LadderHeatFraction = 1 - Math.Log(2);
        public ElectronTemperatureModel(double electronPhononTimeS, double latticeTemperatureK = 293.15, double birthTemperatureK = double.NaN, double avalancheHeatFraction = 0)
        {
            AvalancheHeatFraction = avalancheHeatFraction;
            ElectronPhononTimeS = electronPhononTimeS; LatticeTemperatureK = latticeTemperatureK;
            BirthTemperatureK = double.IsNaN(birthTemperatureK) ? latticeTemperatureK : birthTemperatureK;
        }
    }

    /// <summary>Optional per-sample outputs of the rate equations (arrays left null are not written), and the electron energy of the window.</summary>
    internal sealed class PlasmaExtras
    {
        public double[] RhoHole, Te, Nu;
        public double PeakTe, EnergyEndJPerM3, HeatJPerM3;
    }

    /// <summary>
    /// Photo-ionisation and plasma (docs/reference/ionization.md), a time-domain response evaluated along the co-moving
    /// time at every point (1-D: the on-axis intensity; spatial grids: each point):
    /// <code>dρ/dt = Σ_s W_s(I) (ρ_s - ρ_s,ionised) + (σ I / U) ρ - ρ/τ_rec - β ρ²</code>
    /// Drude: Δn = -(ρ / 2 n0 ρ_c) (1 - i/(ω0 τ_c)) / (1 + 1/(ω0 τ_c)²), ρ_c = ε0 m_e ω0² / e² (the imaginary part is
    /// inverse-bremsstrahlung absorption); the energy of each ionisation is taken from the field
    /// (Im Δn += U W ρ_n / (2 k0 I), multiphoton absorption). σ = k0 ω0 τ_c / (n0 ρ_c (1 + ω0²τ_c²)) is the avalanche
    /// cross section. Several species (air: N2 and O2) ionise independently. In carrier-resolved mode the quasi-static
    /// (ADK) rate at the instantaneous field is used where the model has one.
    /// </summary>
    public sealed class PlasmaResponse : IMultiDispersiveResponse, IReportingResponse, ISignalReader, IWarningResponse
    {
        public sealed class Channel
        {
            public string Name; public IIonizationRate Rate; public double DensityM3; internal double[] DriftLnF;
            /// <summary>For charge stage q >= 2 of an atom (ionization.stages): the index of the channel of stage q - 1, whose ions are what this
            /// channel ionises. -1: the neutral atom or molecule (DensityM3 of a stage channel is the species density, which bounds it).</summary>
            public int Parent = -1;
            /// <summary>Builds a built-in rate model of this channel by kind ("mpi", "ppt", ...) from the channel's data, keys of the given object
            /// first (an ionizationRate rule with a built-in kind); null for a channel built by hand. An unknown kind is an error listing the kinds.</summary>
            public Func<string, Serialization.JsonObject, IIonizationRate> BuiltIn;
        }
        /// <summary>The run's signals when a user ionisation rate reads them (null otherwise): the executor samples callback signals for the element.</summary>
        public SignalSet Signals { get; set; }
        /// <summary>True when a channel has a user ionisation rate (override property ionizationRate).</summary>
        public bool HasUserRate => Channels.Any(ch => ch.Rate is ExpressionIonizationRate);
        /// <summary>The user recombination (trapping) and avalanche rates (override properties recombination, trapping, avalanche; null: none).</summary>
        public PlasmaRateHooks Hooks { get; set; }
        /// <summary>The user plasma-index rules (override property plasmaIndex, Physics/UserPlasmaIndex.cs; null: none).</summary>
        public PlasmaIndexHooks IndexHooks { get; set; }
        internal bool HasIndexHooks => IndexHooks != null && !IndexHooks.IsEmpty;
        /// <summary>Populations coupled to this plasma (override property population with "couplesTo": "plasma", Physics/UserPopulation.cs): their
        /// states are integrated with the density (RK4) and their index acts at the carrier.</summary>
        public List<PopulationResponse> Populations { get; } = new List<PopulationResponse>();
        private double _avalancheExcess, _excessT, _excessRho, _excessI; private bool _excessAfterIndex;
        /// <summary>Why the device plasma kernel cannot run this response (null when it can): the RK4 integrator, or a user ionisation rate that
        /// depends on more than I. The exponential integrator runs on the device (its step is in the three plasma kernels).</summary>
        public string DeviceReason
        {
            get
            {
                if (Persistence != null) return "a plasma that persists between passes (ionization.persist), which the device plasma kernel does not have; the CPU runs the element";
                if (Holes) return "separate electron and hole densities (ionization.holes), which the device plasma kernel does not have; the CPU runs the element";
                if (ElectronTemperature != null) return "a hot-electron temperature (ionization.electronTemperature), which the device plasma kernel does not have; the CPU runs the element";
                if (HasIons) return "plasma attachment / ion-ion recombination, which the device plasma kernel does not have; the CPU runs the element";
                if (HasStages) return "multi-stage ionisation (ionization.stages > 1), which the device plasma kernel does not have; the CPU runs the element";
                if (Channels.Any(ch => ch.Rate is MoAdkRate)) return "the moadk rate, which the device plasma kernel does not tabulate yet; the CPU runs the element";
                if (Channels.Any(ch => ch.Rate is YudinIvanovRate)) return "ionization.subCycle \"yudinIvanov\", which the device plasma kernel does not have; the CPU runs the element";
                if (Populations.Count > 0) return Populations[0].DeviceReason;
                if (Integrator == RateIntegrator.Rk4) return RateSystem.Rk4DeviceReason;
                if (Hooks != null && !Hooks.IsEmpty) return Hooks.DeviceReason;
                if (HasIndexHooks) return IndexHooks.DeviceReason;
                foreach (var ch in Channels) if (ch.Rate is ExpressionIonizationRate u && u.DeviceReason != null) return u.DeviceReason;
                return null;
            }
        }
        /// <summary>Why a spatial (radial or cartesian) element's device plasma kernels cannot run this response (null when they can). Unlike
        /// <see cref="DeviceReason"/> (1-D envelope elements and chi(2) crystals) they have persistence, holes, attachment, charge stages and MO-ADK.</summary>
        public string SpatialDeviceReason
        {
            get
            {
                if (Channels.Any(ch => ch.Rate is YudinIvanovRate)) return "ionization.subCycle \"yudinIvanov\", which the device plasma kernel does not have; the CPU runs the element";
                if (Populations.Count > 0)
                {
                    var why = Populations.Select(p => p.SpatialDeviceReason).FirstOrDefault(x => x != null);
                    if (why != null) return why;
                    if (Persistence != null) return "a plasma with coupled populations that persists between passes; the CPU runs the element";
                    if (1 + Channels.Count + (HasIons || Holes ? 1 : 0) + (ElectronTemperature != null ? 2 : 0) + Populations.Sum(p => p.Model.StateNames.Length) > PopulationDeviceSpec.MaxCoupledStates)
                        return "more than " + PopulationDeviceSpec.MaxCoupledStates + " rate states per point; the CPU runs the element";
                }
                if (Hooks != null && !Hooks.IsEmpty) return Hooks.DeviceReason;
                if (HasIndexHooks) return IndexHooks.DeviceReason;
                if (Integrator == RateIntegrator.Rk4 && 1 + Channels.Count + (HasIons || Holes ? 1 : 0) + (ElectronTemperature != null ? 2 : 0) > PlasmaDeviceSpec.MaxChannels)
                    return "more than " + PlasmaDeviceSpec.MaxChannels + " rate states per point";
                if (Channels.Count > PlasmaDeviceSpec.MaxChannels) return "more than " + PlasmaDeviceSpec.MaxChannels + " ionisation channels";
                foreach (var ch in Channels) if (ch.Rate is ExpressionIonizationRate u && u.DeviceReason != null) return u.DeviceReason;
                return null;
            }
        }

        /// <summary>True when channel k books its ionisation power at the crests of the field in carrier-resolved mode: a built-in model with a
        /// static limit, or a user rate that is quasi-static (<see cref="ExpressionIonizationRate.IsQuasiStatic"/>).</summary>
        internal bool ChannelQuasiStatic(int k) => Channels[k].Rate is ExpressionIonizationRate u ? u.IsQuasiStatic : BirthPhase.Applies(Channels[k].Rate);
        public List<Channel> Channels { get; } = new List<Channel>();
        /// <summary>True when a channel is a charge stage above the first (ionization.stages > 1).</summary>
        public bool HasStages => Channels.Any(ch => ch.Parent >= 0);
        private double[] _peakStage;
        private double _moadkPeakI, _moadkOmega;
        public double CollisionTimeS { get; set; } = 350e-15;
        public double RecombinationTimeS { get; set; } = double.PositiveInfinity;
        public double RecombinationBetaM3PerS { get; set; }
        public bool Avalanche { get; set; } = true;
        /// <summary>The density kept between passes (ionization.persist, Physics/PlasmaPersist.cs; null: every pass starts anew).</summary>
        public PlasmaPersistence Persistence { get; set; }
        /// <summary>Electron attachment rate eta (1/s, key ionization.attachmentRatePerS): d rho / dt -= eta rho, into negative ions.</summary>
        public double AttachmentRatePerS { get; set; }
        /// <summary>Ion-ion recombination coefficient beta_np (m^3/s, key ionization.ionIonRecombinationM3PerS).</summary>
        public double IonIonRecombinationM3PerS { get; set; }
        /// <summary>Negative ions present before the pulse (1/m^3, key ionization.negativeIonDensityM3).</summary>
        public double InitialNegativeIonDensityM3 { get; set; }
        /// <summary>True when the rate equations carry a negative-ion state (any of the three keys above).</summary>
        public bool HasIons => AttachmentRatePerS > 0 || IonIonRecombinationM3PerS > 0 || InitialNegativeIonDensityM3 > 0;
        private double _peakNegative;
        /// <summary>Electrons and holes as separate densities (ionization.holes), each with its own Drude term.</summary>
        public bool Holes { get; set; }
        /// <summary>Hole mass over the free-electron mass (the electron mass ratio is <see cref="DrudeMassRatio"/>).</summary>
        public double HoleMassRatio { get; set; } = 1;
        public double HoleCollisionTimeS { get; set; } = double.NaN;   // NaN: the electrons'
        public double ElectronTrappingTimeS { get; set; } = double.PositiveInfinity;
        public double HoleTrappingTimeS { get; set; } = double.PositiveInfinity;
        private double HoleTau => double.IsNaN(HoleCollisionTimeS) ? CollisionTimeS : HoleCollisionTimeS;
        private double _peakHole, _peakTe;
        /// <summary>Holes present before the pulse (1/m^3, key ionization.holeDensityM3; NaN: as many as the electrons).</summary>
        public double InitialHoleDensityM3 { get; set; } = double.NaN;
        /// <summary>The hot-electron temperature (ionization.electronTemperature; null: none).</summary>
        public ElectronTemperatureModel ElectronTemperature { get; set; }
        // per point (x, y): the lattice heat and end energy of each evaluation (J per metre of beam path) against z, for the integral over z
        private readonly SortedDictionary<(double, double), (List<(double, double)> Heat, List<(double, double)> End, double Length)> _hot = new SortedDictionary<(double, double), (List<(double, double)>, List<(double, double)>, double)>();
        public int TermCount => Holes ? 2 : 1;
        public bool Absorption { get; set; } = true;
        public double N0 { get; set; } = 1.0;
        /// <summary>Mass of the free carriers in the Drude term, relative to the electron mass m_e (default 1, the convention of Couairon &amp;
        /// Mysyrowicz for glasses and gases). It scales the critical density rho_c = eps0 m* omega^2 / e^2 wherever the Drude index, the inverse
        /// bremsstrahlung and the avalanche cross-section use it (host and device); the Keldysh rate has its own reduced mass.</summary>
        public double DrudeMassRatio { get; set; } = 1.0;
        /// <summary>Critical density rho_c = eps0 m* omega^2 / e^2 (1/m^3) at angular frequency omega, with m* = <see cref="DrudeMassRatio"/> m_e.</summary>
        public double CriticalDensityM3(double omega) => Au.Eps0 * Au.Me * DrudeMassRatio * omega * omega / (Au.E * Au.E);
        /// <summary>Free-electron density present before the pulse (a prepared plasma, a discharge), 1/m^3.</summary>
        public double InitialDensityM3 { get; set; }
        /// <summary>True (default): the Drude index is applied at every frequency of the pulse, Δn(ω) ∝ 1/(ω (ω + iν)) (<see cref="Spectral(double, double)"/>);
        /// false: at the carrier frequency only.</summary>
        public bool FrequencyResolved { get; set; } = true;
        /// <summary>True (default, key <c>ionization.skipNegligible</c>): the executor leaves the plasma term out of an element when
        /// <see cref="NegligibleAt"/> bounds its effect below 1e-6 rad of phase and 1e-9 of the energy.</summary>
        public bool SkipNegligible { get; set; } = true;
        /// <summary>Integrator of the density history (key <c>ionization.integrator</c>): forward Euler on the time grid (default), classical RK4
        /// with sub-steps (CPU only) or the exponential integrator (<see cref="RateSystem"/>; CPU and device).</summary>
        public RateIntegrator Integrator { get; set; } = RateIntegrator.Euler;
        /// <summary>Intensity and duration margin of <see cref="NegligibleAt"/>: the bound is evaluated at this many times the entry peak
        /// intensity, over this many times the pulse's effective duration (the pulse may compress or focus inside the element).</summary>
        public const double NegligibleMargin = 4;
        private double _peakRho;
        private readonly object _lock = new object();

        public string Description => "plasma" + (FrequencyResolved ? " (Drude index at every frequency)" : " (Drude index at the carrier)") + (InitialDensityM3 > 0 ? string.Format(CultureInfo.InvariantCulture, ", prepared " + "{0:G3} /m^3", InitialDensityM3) : "") + ": " + string.Join(", ", Channels.Select(c => c.Name + " " + c.Rate.Description + string.Format(CultureInfo.InvariantCulture, " ({0:G3} /m^3)", c.DensityM3))) +
            string.Format(CultureInfo.InvariantCulture, ", tau_c = {0:G3} fs{1}{2}", CollisionTimeS * 1e15, Avalanche ? ", avalanche" : "", double.IsInfinity(RecombinationTimeS) ? "" : ", tau_rec = " + (RecombinationTimeS * 1e15).ToString("G3", CultureInfo.InvariantCulture) + " fs") + (Integrator == RateIntegrator.Rk4 ? ", rk4 integrator" : Integrator == RateIntegrator.Exponential ? ", exponential integrator" : "") + (Hooks != null && !Hooks.IsEmpty ? "; " + Hooks.Description : "") + (HasIndexHooks ? "; " + IndexHooks.Description : "") + string.Concat(Populations.Select(p => "; " + p.Description)) + (Persistence != null ? "; " + Persistence.Description : "");
        public bool NeedsCarrierResolution => false;
        public double PeakElectronDensityM3 { get { lock (_lock) return _peakRho; } }

        /// <summary>The avalanche warning: a user avalanche rate whose energy comes from the Drude heating (energyFrom "drude") made electrons
        /// faster than that heating pays for them, at the worst sample.</summary>
        public IReadOnlyList<string> RunWarnings
        {
            get
            {
                var pw = Populations.SelectMany(p => p.RunWarnings).ToList();
                if (Persistence?.Warning != null) pw.Add(Persistence.Warning);
                lock (_lock)
                {
                    foreach (var mo in Channels.Select(c => c.Rate).OfType<MoAdkRate>().Take(1))
                    {
                        double f = Au.FieldFromIntensity(_moadkPeakI, N0) / Au.Field, g = _moadkOmega * Au.Time * mo.Kappa / f;
                        if (f > 0 && g > 0.5)
                            pw.Add(string.Format(CultureInfo.InvariantCulture, "MO-ADK is a tunnel rate; the Keldysh parameter is {0:G3} at the peak intensity: above 0.5 it is outside the tunnel regime and underestimates the rate (no multiphoton form of MO-ADK is built in)", g));
                    }
                    if (_unpaidShare > 0)
                        pw.Add(string.Format(CultureInfo.InvariantCulture,
                            "ionisation without light: up to {0:P2} of the ionisation energy was made where the intensity is below {1:G1} of the peak (first at t = {2:G4} fs, I = {3:G3} W/m^2), where the field cannot pay for it, so it is not booked as absorption. "
                            + "A user ionisation rate with W(0) > 0 (a constant, a flat table, an expression with a constant term) makes electrons in the dark: multiply it by an intensity factor (for example w*I/(I + I0)) if they should come from the field",
                            _unpaidShare, UnpaidFloor, _unpaidT * 1e15, _unpaidI));
                    if (!(_avalancheExcess > 0)) return pw;
                    if (_excessAfterIndex)
                        return pw.Concat(new[] { string.Format(CultureInfo.InvariantCulture,
                            "avalanche faster than the plasma absorption allows: the avalanche rate times the mean ionisation energy U {0} (worst at t = {1:G4} fs, electron density {2:G3} /m^3, intensity {3:G3} W/m^2), so those electrons take energy the field never gave. "
                            + "The user plasma index (plasmaIndex) decides the absorption: give it an absorption (exprIm, dk) that pays for the avalanche (a replace rule removes the Drude inverse bremsstrahlung), set \"energyFrom\": \"field\" on an avalanche rule, or lower the avalanche rate (ionization.avalanche false for the built-in one)",
                            double.IsInfinity(_avalancheExcess) ? "is positive where the absorbed power 2 k0 dk I of the plasma index is 0"
                                : "is " + _avalancheExcess.ToString("G4", CultureInfo.InvariantCulture) + " times the absorbed power 2 k0 dk I of the plasma index (after the plasmaIndex rules)", _excessT * 1e15, _excessRho, _excessI) }).ToList();
                    return pw.Concat(new[] { string.Format(CultureInfo.InvariantCulture,
                        "avalanche faster than the Drude heating allows: the user avalanche rate times the mean ionisation energy U {0} (worst at t = {1:G4} fs, electron density {2:G3} /m^3, intensity {3:G3} W/m^2), so those electrons take energy the field never gave. "
                        + "Set \"energyFrom\": \"field\" on the avalanche rule (the field then pays U per electron), or lower the rate",
                        double.IsInfinity(_avalancheExcess) ? "is positive where the inverse-bremsstrahlung power 2 k0 Im(dn_Drude) I that pays for it is 0 (ionization.absorption off)"
                            : "is " + _avalancheExcess.ToString("G4", CultureInfo.InvariantCulture) + " times the inverse-bremsstrahlung power 2 k0 Im(dn_Drude) I that pays for it", _excessT * 1e15, _excessRho, _excessI) }).ToList();
                }
            }
        }

        /// <summary>Records the largest avalanche excess of a History call (<see cref="RunWarnings"/>).</summary>
        /// <summary>Intensity (relative to the peak of the pulse) below which the ionisation power is not booked as absorption: the field cannot pay for electrons born where there is no light.</summary>
        internal const double UnpaidFloor = 1e-6;
        /// <summary>The warning appears when more than this share of the ionisation energy was not booked.</summary>
        internal const double UnpaidWarnFraction = 1e-6;
        private double _unpaidShare, _unpaidT, _unpaidI;

        /// <summary>Clears the warning tallies and the peak density before an execution of the element (a study or a fit executes the same compiled run again).</summary>
        internal void ResetTally()
        {
            lock (_lock)
            {
                _unpaidShare = _unpaidT = _unpaidI = 0;
                _avalancheExcess = _excessT = _excessRho = _excessI = 0; _excessAfterIndex = false;
                _peakRho = 0; _peakStage = null; _moadkPeakI = 0; _peakNegative = 0; _peakHole = 0; _peakTe = 0; _hot.Clear();
            }
        }

        internal void NoteUnpaid(double share, double t, double I)
        {
            lock (_lock) if (share > _unpaidShare) { _unpaidShare = share; _unpaidT = t; _unpaidI = I; }
        }

        internal void NoteAvalancheExcess(double ratio, double t, double rho, double I, bool afterIndex = false)
        {
            lock (_lock) if (ratio > _avalancheExcess) { _avalancheExcess = ratio; _excessT = t; _excessRho = rho; _excessI = I; _excessAfterIndex = afterIndex; }
        }

        public void Report(IDictionary<string, double> values)
        {
            values["peakElectronDensityM3"] = PeakElectronDensityM3;
            if (Persistence != null) values["initialElectronDensityM3"] = Persistence.PeakInitialM3;
            double nt = Channels.Where(c => c.Parent < 0).Sum(c => c.DensityM3);
            if (nt > 0) values["peakIonizationFraction"] = PeakElectronDensityM3 / nt;
            if (HasStages)
            {
                if (nt > 0) values["peakMeanChargeState"] = PeakElectronDensityM3 / nt;
                lock (_lock)
                    for (int k = 0; k < Channels.Count; k++)
                        if (_peakStage != null && Channels[k].DensityM3 > 0) values["peakStageFraction." + Channels[k].Name] = _peakStage[k] / Channels[k].DensityM3;
            }
            if (HasIons) lock (_lock) values["peakNegativeIonDensityM3"] = _peakNegative;
            if (Holes) lock (_lock) values["peakHoleDensityM3"] = _peakHole;
            if (ElectronTemperature != null)
                lock (_lock)
                {
                    values["peakElectronTemperatureK"] = _peakTe;
                    values["electronHeatJ"] = _hot.Values.Sum(p => PopulationResponse.IntegrateAlongZ(p.Heat, p.Length));
                    values["electronEnergyEndJ"] = _hot.Values.Sum(p => PopulationResponse.IntegrateAlongZ(p.End, p.Length));
                    if (ElectronTemperature.AvalancheHeatFraction > 0) values["avalancheHeatFraction"] = ElectronTemperature.AvalancheHeatFraction;
                }
            foreach (var p in Populations) p.Report(values);
        }

        /// <summary>Everything at the carrier frequency (the Drude term included).</summary>
        public void Evaluate(ResponseContext ctx, double[] dnRe, double[] dnIm) => Run(ctx, dnRe, dnIm, null, null);

        /// <summary>The Drude term (index change and inverse-bremsstrahlung absorption) goes to the dispersive arrays, the energy taken by
        /// ionisation and avalanche (a loss at the carrier, not a Drude term) stays in dnIm.</summary>
        public void EvaluateSplit(ResponseContext ctx, double[] dnRe, double[] dnIm, double[] dispRe, double[] dispIm) => Run(ctx, dnRe, dnIm, dispRe, dispIm);

        /// <summary>R(ω) = ω_ref (ω_ref + iν) / (ω (ω + iν)), ν = 1/τ_c: the Drude index Δn = -ω_p² / (2 n0 ω (ω + iν)) relative to its value at ω_ref (Couairon &amp; Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6 and 15).</summary>
        public Complex Spectral(double omegaAbs, double omegaRef)
        {
            if (!(omegaAbs > 0)) return Complex.Zero;
            double nu = 1 / CollisionTimeS;
            return omegaRef * new Complex(omegaRef, nu) / (omegaAbs * new Complex(omegaAbs, nu));
        }

        /// <summary>Term 0: the electrons, term 1: the holes (their collision time).</summary>
        public Complex Spectral(int term, double omegaAbs, double omegaRef)
        {
            if (term == 0) return Spectral(omegaAbs, omegaRef);
            if (!(omegaAbs > 0)) return Complex.Zero;
            double nu = 1 / HoleTau;
            return omegaRef * new Complex(omegaRef, nu) / (omegaAbs * new Complex(omegaAbs, nu));
        }

        public void EvaluateSplitTerms(ResponseContext ctx, double[] dnRe, double[] dnIm, double[][] dispRe, double[][] dispIm) =>
            Run(ctx, dnRe, dnIm, dispRe[0], dispIm[0], dispRe.Length > 1 ? dispRe[1] : null, dispIm.Length > 1 ? dispIm[1] : null);

        /// <summary>The electron density and the energy taken by ionisation along the time axis of <paramref name="ctx"/>: rho[i] is the density made before
        /// sample i (what acts on the field there), lossWPerM3[i] the ionisation power density sum_s W_s U_s (ρ_s - ρ_s,ionised) at sample i. The peak density
        /// is recorded for <see cref="Report"/>. Shared by <see cref="Run"/> and the chi(2) crystals. With <paramref name="driftDeficit"/>, its sample i gets
        /// sum_s g_s (1 - f_s(I)): the births of the channels whose cycle-averaged rate stands for a quasi-static one (<see cref="BirthPhase"/>) weighted by
        /// the drift energy a uniform birth phase would give them and the field's crests do not (0 for MPI, Keldysh and in carrier-resolved mode).
        /// With <paramref name="lossQuasiStaticWPerM3"/> (carrier-resolved mode), the ionisation power of the channels on their quasi-static rate goes there
        /// instead of to <paramref name="lossWPerM3"/>: it is made at the crests of the field and must be divided by the instantaneous intensity.</summary>
        public void History(ResponseContext ctx, double[] rho, double[] lossWPerM3, double[] driftDeficit = null, double[] lossQuasiStaticWPerM3 = null)
            => HistoryWithPopulations(ctx, rho, lossWPerM3, driftDeficit, lossQuasiStaticWPerM3);

        /// <summary><see cref="History"/>, returning the histories of the coupled populations (null when there are none).</summary>
        public PopulationHistory[] HistoryWithPopulations(ResponseContext ctx, double[] rho, double[] lossWPerM3, double[] driftDeficit = null, double[] lossQuasiStaticWPerM3 = null)
            => HistoryWithPopulations(ctx, rho, lossWPerM3, driftDeficit, lossQuasiStaticWPerM3, null);

        /// <summary><see cref="HistoryWithPopulations(ResponseContext, double[], double[], double[], double[])"/>; <paramref name="avalancheDrudeWPerM3"/>
        /// (optional) gets the avalanche power density whose energy comes from the Drude heating at every sample.</summary>
        internal PopulationHistory[] HistoryWithPopulations(ResponseContext ctx, double[] rho, double[] lossWPerM3, double[] driftDeficit, double[] lossQuasiStaticWPerM3, double[] avalancheDrudeWPerM3, PlasmaExtras extras = null)
        {
            if (ElectronTemperature != null && extras == null) extras = new PlasmaExtras();
            var carried = Persistence?.Initial(ctx);
            var rates = new PlasmaRates(this, ctx) { AvalancheDrudeWPerM3 = avalancheDrudeWPerM3, Extras = extras, Carried = carried };
            double peak = Integrator == RateIntegrator.Rk4 ? rates.Rk4(rho, lossWPerM3, driftDeficit, lossQuasiStaticWPerM3)
                : Integrator == RateIntegrator.Exponential ? rates.Exponential(rho, lossWPerM3, driftDeficit, lossQuasiStaticWPerM3)
                : rates.Euler(rho, lossWPerM3, driftDeficit, lossQuasiStaticWPerM3);
            rates.AddShapedPower(lossQuasiStaticWPerM3, lossWPerM3);
            Persistence?.Record(ctx, carried, rates.EndState);
            lock (_lock)
            {
                TallyPeaks(peak, rates.PeakNegativeIonM3, rates.PeakHoleM3);
                if (ElectronTemperature != null)
                {
                    _peakTe = Math.Max(_peakTe, extras.PeakTe);
                    double area = ctx.EffectiveAreaM2 > 0 && !double.IsInfinity(ctx.EffectiveAreaM2) ? ctx.EffectiveAreaM2 : 1;
                    if (!_hot.TryGetValue((ctx.X, ctx.Y), out var hot)) _hot[(ctx.X, ctx.Y)] = hot = (new List<(double, double)>(), new List<(double, double)>(), ctx.ElementLength);
                    hot.Heat.Add((ctx.Z, area * extras.HeatJPerM3)); hot.End.Add((ctx.Z, area * extras.EnergyEndJPerM3));
                }
                if (HasStages) TallyStages(rates.FinalIonised, 0);
                if (Channels.Any(c => c.Rate is MoAdkRate))
                {
                    double peakI = 0;
                    for (int i = 0; i < ctx.N; i++) peakI = Math.Max(peakI, ctx.Intensity[i]);
                    TallyMoAdk(peakI, ctx.Omega0);
                }
            }
            return rates.Populations;
        }

        // the report values, fed by the CPU path and by a device (under _lock)
        private void TallyPeaks(double rho, double negative, double hole)
        {
            if (rho > _peakRho) _peakRho = rho;
            if (negative > _peakNegative) _peakNegative = negative;
            if (hole > _peakHole) _peakHole = hole;
        }
        private void TallyStages(double[] ionised, int offset)
        {
            if (_peakStage == null) _peakStage = new double[Channels.Count];
            for (int k = 0; k < Channels.Count; k++) _peakStage[k] = Math.Max(_peakStage[k], ionised[offset + k]);
        }
        /// <summary>The electron energy and lattice heat per volume at the window end of one evaluation at (x, y, z), weighted by the point's area.</summary>
        internal void TallyHot(double x, double y, double z, double length, double area, double heatJPerM3, double endJPerM3)
        {
            lock (_lock)
            {
                if (!_hot.TryGetValue((x, y), out var hot)) _hot[(x, y)] = hot = (new List<(double, double)>(), new List<(double, double)>(), length);
                hot.Heat.Add((z, area * heatJPerM3)); hot.End.Add((z, area * endJPerM3));
            }
        }
        private void TallyMoAdk(double peakIntensity, double omega0) { _moadkOmega = omega0; _moadkPeakI = Math.Max(_moadkPeakI, peakIntensity); }

        /// <summary>The <see cref="BirthPhase"/> table (ln f against ln I) of channel k, null for a rate without a static limit (built once, at this
        /// response's index <see cref="N0"/>).</summary>
        public double[] DriftTable(int k)
        {
            var ch = Channels[k];
            if (!BirthPhase.Applies(ch.Rate)) return null;
            lock (_lock) return ch.DriftLnF ?? (ch.DriftLnF = BirthPhase.Table(ch.Rate, N0));
        }

        /// <summary>The avalanche cross section σ = k0 ω0 τ_c / (n0 ρ_c (1 + ω0²τ_c²)) (m^2) at carrier ω0 and background index n0, as <see cref="History"/> uses it.</summary>
        public double AvalancheCrossSection(double w0, double n0) => AvalancheCrossSection(w0, n0, CollisionTimeS);

        internal double AvalancheCrossSection(double w0, double n0, double tauC)
        {
            double c = PhysicalConstants.SpeedOfLightMPerS, rhoC = CriticalDensityM3(w0);
            return (w0 / c) * w0 * tauC / (n0 * rhoC * (1 + w0 * tauC * w0 * tauC));
        }

        /// <summary>The mean ionisation energy of the first-stage channels (J; 1 with no channel), the energy an avalanche electron costs in <see cref="History"/>.</summary>
        public double MeanEnergyJ => Channels.Count > 0 ? Channels.Where(ch => ch.Parent < 0).Average(ch => ch.Rate.EnergyJ) : 1;

        /// <summary>The physical constants the rate models use (elementary charge C, reduced Planck constant J s, vacuum permittivity F/m),
        /// for a device kernel that evaluates them itself.</summary>
        public static (double ChargeC, double HbarJS, double Eps0FPerM) RateConstants => (Au.E, Au.Hbar, Au.Eps0);

        private void Run(ResponseContext ctx, double[] dnRe, double[] dnIm, double[] dispRe, double[] dispIm, double[] holeDispRe = null, double[] holeDispIm = null)
        {
            int n = ctx.N; double w0 = ctx.Omega0, c = PhysicalConstants.SpeedOfLightMPerS;
            double n0 = double.IsNaN(ctx.N0) ? N0 : ctx.N0;
            double rhoC = CriticalDensityM3(w0);
            double wt = w0 * CollisionTimeS, k0 = w0 / c;
            double drude = 1 / (2 * n0 * rhoC) / (1 + 1 / (wt * wt));
            var rho = new double[n]; var loss = new double[n];
            // Birth phase (docs/reference/ionization.md#plasma): with dJ/dt = (e²/m) ρ E - ν J (the time-domain form of the frequency-resolved
            // operator), an electron born at phase φ0 books U_p [κ (2κ - 1) - κ cos 2φ0] beside the inverse bremsstrahlung, κ = 1 / (1 + 1/(ω0 τ_c)²)
            // (Corkum's 2 U_p sin²φ0 at κ = 1). A smooth density (cycle-averaged rate) averages cos 2φ0 to 0; births from a quasi-static rate have
            // <cos 2φ0> = 1 - f (BirthPhase), so they book κ (1 - f) U_p less (U_p κ = drude I / c). That amount goes back to the field here, at the carrier:
            // Im Δn -= Σ g (1 - f) drude I / c / (2 k0 I). Only on the split (frequency-resolved) path: the carrier-value operator books no drift energy.
            var deficit = dispRe != null && !ctx.CarrierResolved && Channels.Any(ch => BirthPhase.Applies(ch.Rate)) ? new double[n] : null;
            // Carrier-resolved mode: the field loses k0 Im Δn E² per unit length, and E² / A_eff is the instantaneous intensity. The ionisation power of a
            // cycle-averaged rate is smooth and divided by the cycle-averaged intensity (the mean of E² / A_eff); that of a quasi-static rate is made at the
            // crests, where E² / A_eff is twice the mean, so it is divided by the instantaneous intensity (else each electron would cost 2 Ip).
            var lossStatic = ctx.CarrierResolved && ctx.InstantIntensity != null && Enumerable.Range(0, Channels.Count).Any(ChannelQuasiStatic) ? new double[n] : null;
            // with a user plasma index the Drude heating that pays for the avalanche is what the index absorbs: checked after it, below
            var avalW = HasIndexHooks ? new double[n] : null;
            bool nuVaries = Hooks != null && Hooks.CollisionRate.Count > 0;
            var extras = Holes || ElectronTemperature != null ? new PlasmaExtras { RhoHole = Holes ? new double[n] : null, Te = ElectronTemperature != null ? new double[n] : null, Nu = nuVaries ? new double[n] : null } : null;
            var pops = HistoryWithPopulations(ctx, rho, loss, deficit, lossStatic, avalW, extras);
            // the holes' Drude term (their mass and collision time); the electrons' follows the collision rate at every sample when it varies
            double wtH = w0 * HoleTau, drudeH = Holes ? 1 / (2 * n0 * rhoC * (HoleMassRatio / DrudeMassRatio)) / (1 + 1 / (wtH * wtH)) : 0;
            double[] hRe = null, hIm = null;
            if (Holes)
            {
                hRe = new double[n]; hIm = new double[n];
                for (int i = 0; i < n; i++) { hRe[i] = -drudeH * extras.RhoHole[i]; hIm[i] = Absorption ? drudeH * extras.RhoHole[i] / wtH : 0; }
            }
            var drudeAt = new double[n]; var wtAt = new double[n];
            for (int i = 0; i < n; i++)
            {
                wtAt[i] = nuVaries ? w0 / extras.Nu[i] : wt;
                drudeAt[i] = nuVaries ? 1 / (2 * n0 * rhoC) / (1 + 1 / (wtAt[i] * wtAt[i])) : drude;
            }
            var dRe = dispRe ?? dnRe; var dIm = dispIm ?? dnIm;
            // coupled populations (Physics/UserPopulation.cs): their index acts at the carrier
            if (pops != null) foreach (var h in pops) for (int i = 0; i < n; i++) { dnRe[i] += h.Dn[i]; dnIm[i] += h.Dk[i]; }
            if (deficit != null) { double coef = (drude + drudeH) / c / (2 * k0); for (int i = 0; i < n; i++) dnIm[i] -= deficit[i] * coef; }
            // a user plasma index (Physics/UserPlasmaIndex.cs): the built-in Drude part keeps its place (and its spectral factor on the split
            // path; 0 after a replace rule), the user part acts at the carrier (the instantaneous index in carrier-resolved mode)
            double[] bRe = null, bIm = null;
            if (HasIndexHooks)
            {
                bRe = new double[n]; bIm = new double[n]; var uRe = new double[n]; var uIm = new double[n];
                IndexHooks.Apply(ctx, this, n0, drudeAt, wtAt, rho, bRe, bIm, uRe, uIm, pops, extras, hRe, hIm);
                // split the built-in part back into its electron and hole terms (both gone after a replace rule)
                if (Holes)
                {
                    if (IndexHooks.ReplacesBuiltIn) { Array.Clear(hRe, 0, n); Array.Clear(hIm, 0, n); }
                    for (int i = 0; i < n; i++) { bRe[i] -= hRe[i]; bIm[i] -= hIm[i]; }
                }
                for (int i = 0; i < n; i++) { dnRe[i] += uRe[i]; dnIm[i] += uIm[i]; }
                // the avalanche electrons whose energy comes from the Drude heating against the absorption 2 k0 dk I the index applies (a replace rule
                // removes the Drude inverse bremsstrahlung; the user dk is what pays then)
                double worst = 0; int at = -1;
                for (int i = 0; i < n; i++)
                {
                    double need = avalW[i];
                    if (!(need > 0)) continue;
                    double heat = Math.Max(0, 2 * k0 * (bIm[i] + uIm[i]) * ctx.Intensity[i]);   // the electrons' term: the holes do not ionise
                    if (need > heat * (1 + 1e-9)) { double ratio = heat > 0 ? need / heat : double.PositiveInfinity; if (ratio > worst) { worst = ratio; at = i; } }
                }
                if (at >= 0) NoteAvalancheExcess(worst, ctx.T != null && at < ctx.T.Length ? ctx.T[at] : 0, rho[at], ctx.Intensity[at], true);
            }
            // Where the field can pay: a user rate with W(0) > 0 makes electrons where there is no light, and loss / I grows without bound as I -> 0.
            // The ionisation power is booked as absorption only where I >= UnpaidFloor x the peak intensity; below that the electrons are made but the
            // field does not pay for them, and the energy that was not booked is reported (RunWarnings) so it is never silently lost.
            double iPeak = 0, iInstPeak = 0;
            for (int i = 0; i < n; i++) { iPeak = Math.Max(iPeak, ctx.Intensity[i]); if (ctx.InstantIntensity != null) iInstPeak = Math.Max(iInstPeak, ctx.InstantIntensity[i]); }
            if (!double.IsNaN(ctx.ReferenceIntensityWPerM2) && ctx.ReferenceIntensityWPerM2 > 0) { iPeak = Math.Max(iPeak, ctx.ReferenceIntensityWPerM2); iInstPeak = Math.Max(iInstPeak, ctx.ReferenceIntensityWPerM2 * (ctx.CarrierResolved ? 2 : 1)); }
            double floorI = UnpaidFloor * iPeak, floorInst = UnpaidFloor * iInstPeak, dtRun = n > 1 && ctx.T != null ? Math.Abs(ctx.T[1] - ctx.T[0]) : 0;
            double paidJ = 0, unpaidJ = 0, unpaidT = 0, unpaidI = 0;
            for (int i = 0; i < n; i++)
            {
                double I = ctx.Intensity[i];
                // index change at this instant (the plasma made before)
                dRe[i] += bRe != null ? bRe[i] : -drudeAt[i] * rho[i];
                if (bIm != null) dIm[i] += bIm[i];
                if (Holes)
                {
                    (holeDispRe ?? dnRe)[i] += hRe[i];
                    if (bIm != null || Absorption) (holeDispIm ?? dnIm)[i] += hIm[i];
                }
                if (Absorption)
                {
                    if (bIm == null) dIm[i] += drudeAt[i] * rho[i] / wtAt[i];
                    // The avalanche takes its energy from the inverse-bremsstrahlung absorption already booked in the Drude
                    // imaginary part: aval * uMean / (I 2 k0) = sigma rho / (2 k0) = drude rho / wt. Adding it again would count it twice.
                    if (I > 0 && I >= floorI) { dnIm[i] += loss[i] / I / (2 * k0); paidJ += loss[i] * dtRun; }
                    else if (loss[i] > 0) { if (unpaidJ == 0) { unpaidT = ctx.T != null ? ctx.T[i] : 0; unpaidI = I; } unpaidJ += loss[i] * dtRun; }
                    if (lossStatic != null && lossStatic[i] > 0)
                    {
                        double ii = ctx.InstantIntensity[i];
                        if (ii > 0 && ii >= floorInst && I >= floorI) {   // the cycle-averaged I decides: I_inst passes through 0 at every zero crossing
                            dnIm[i] += lossStatic[i] / ii / (2 * k0); paidJ += lossStatic[i] * dtRun; }
                        else { unpaidJ += lossStatic[i] * dtRun; }
                    }
                }
            }
            if (unpaidJ > UnpaidWarnFraction * (paidJ + unpaidJ)) NoteUnpaid(unpaidJ / (paidJ + unpaidJ), unpaidT, unpaidI);
        }

        /// <summary>The Drude index change Δn = dRe + i dIm of a density ρ at carrier ω and background index n: dRe = -ρ / (2 n ρ_c (1 + 1/(ωτ)²)), dIm = -dRe / (ωτ)
        /// (inverse bremsstrahlung, when <see cref="Absorption"/>). The ionisation loss is separate (<see cref="History"/>).</summary>
        public (double Re, double Im) Drude(double rho, double omega, double n)
        {
            double rhoC = CriticalDensityM3(omega), wt = omega * CollisionTimeS;
            double d = 1 / (2 * n * rhoC) / (1 + 1 / (wt * wt));
            return (-d * rho, Absorption ? d * rho / wt : 0);
        }

        /// <summary>The plasma term for a device kernel (<see cref="PlasmaDeviceSpec"/>), at carrier omega0 on a grid with the given absolute
        /// frequencies (centred order). Envelope mode only (the cycle-averaged rate).</summary>
        private static readonly Dictionary<string, double[]> TableCache = new Dictionary<string, double[]>();

        /// <summary>ln W of every rate on the <see cref="PlasmaDeviceSpec.TableN"/> nodes of ln I, rate k at k TableN (the device kernels' table form).</summary>
        internal static double[] LnRateTables(IReadOnlyList<IIonizationRate> rates)
        {
            int nt = PlasmaDeviceSpec.TableN;
            double step = (PlasmaDeviceSpec.LnIMax - PlasmaDeviceSpec.LnIMin) / (nt - 1);
            var all = new double[nt * rates.Count];
            for (int k = 0; k < rates.Count; k++)
            {
                var rate = rates[k];
                // one table per rate model (the passes of a cell share it): key = model, description and the exact rate at four intensities
                // (a fingerprint of every parameter, carrier and index included)
                string key = rate.GetType().FullName + "|" + rate.Description + "|" + string.Join("|", new[] { 1e15, 1e16, 1e17, 1e18 }.Select(x => rate.Rate(x).ToString("R", CultureInfo.InvariantCulture)));
                double[] tab;
                lock (TableCache)
                    if (!TableCache.TryGetValue(key, out tab))
                    {
                        tab = new double[nt];
                        for (int i = 0; i < nt; i++)
                        {
                            double w = rate.Rate(Math.Exp(PlasmaDeviceSpec.LnIMin + i * step));
                            tab[i] = w > 1e-300 && !double.IsNaN(w) ? Math.Log(w) : -690.8;   // ln 1e-300
                        }
                        if (TableCache.Count > 64) TableCache.Clear();
                        TableCache[key] = tab;
                    }
                Array.Copy(tab, 0, all, k * nt, nt);
            }
            return all;
        }

        public PlasmaDeviceSpec DeviceForm(double omega0, double[] omegaAbsolute)
        {
            double c = PhysicalConstants.SpeedOfLightMPerS, rhoC = CriticalDensityM3(omega0), wt = omega0 * CollisionTimeS, k0 = omega0 / c;
            var s = new PlasmaDeviceSpec
            {
                Channels = Channels.Count, DensityM3 = Channels.Select(ch => ch.DensityM3).ToArray(), EnergyJ = Channels.Select(ch => ch.Rate.EnergyJ).ToArray(),
                Drude = 1 / (2 * N0 * rhoC) / (1 + 1 / (wt * wt)), OmegaTauC = wt, K0 = k0, Sigma = k0 * omega0 * CollisionTimeS / (N0 * rhoC * (1 + wt * wt)),
                UMean = MeanEnergyJ,
                RecombinationRatePerS = double.IsInfinity(RecombinationTimeS) ? 0 : 1 / RecombinationTimeS, RecombinationBetaM3PerS = RecombinationBetaM3PerS,
                InitialDensityM3 = InitialDensityM3, Exponential = Integrator == RateIntegrator.Exponential, Avalanche = Avalanche, Absorption = Absorption, FrequencyResolved = FrequencyResolved,
                ReportPeakDensity = rho => { lock (_lock) if (rho > _peakRho) _peakRho = rho; },
                Parent = Channels.Select(ch => ch.Parent).ToArray(), HasStages = HasStages, Persist = Persistence != null,
                TableRate = Channels.Any(ch => ch.Rate is MoAdkRate),
                Ions = HasIons, AttachmentRatePerS = AttachmentRatePerS, IonIonRecombinationM3PerS = IonIonRecombinationM3PerS,
                InitialNegativeIonDensityM3 = HasIons ? InitialNegativeIonDensityM3 : 0,
                Holes = Holes, ElectronTrappingRatePerS = !Holes || double.IsInfinity(ElectronTrappingTimeS) ? 0 : 1 / ElectronTrappingTimeS,
                HoleTrappingRatePerS = !Holes || double.IsInfinity(HoleTrappingTimeS) ? 0 : 1 / HoleTrappingTimeS,
                InitialHoleDensityM3 = !Holes ? 0 : double.IsNaN(InitialHoleDensityM3) ? InitialDensityM3 : InitialHoleDensityM3,
                Rk4 = Integrator == RateIntegrator.Rk4, HotElectrons = ElectronTemperature != null,
                Populations = Populations.Count > 0 ? Populations.Select(p => p.DeviceForm(omega0)).ToArray() : null
            };
            if (ElectronTemperature != null)
            {
                s.LatticeK = ElectronTemperature.LatticeTemperatureK; s.BirthK = ElectronTemperature.BirthTemperatureK;
                s.ElectronPhononTimeS = ElectronTemperature.ElectronPhononTimeS; s.AvalancheShare = 1 - ElectronTemperature.AvalancheHeatFraction;
                if (Absorption)
                {
                    double x = 1 / CollisionTimeS / omega0;   // PlasmaRates.HeatingPerElectron at the constant collision rate
                    s.HeatingPerElectron = 2 * (omega0 / c) * x / (2 * N0 * CriticalDensityM3(omega0) * (1 + x * x));
                }
            }
            if (Holes)
            {
                double wtH = omega0 * HoleTau;
                s.HoleDrude = 1 / (2 * N0 * rhoC * (HoleMassRatio / DrudeMassRatio)) / (1 + 1 / (wtH * wtH));
                s.HoleOmegaTauC = wtH;
            }
            s.ReportTallies = t =>
            {
                lock (_lock)
                    for (int m = 0; m < t.M; m++)
                    {
                        TallyPeaks(t.PeakRho[m], t.PeakNegative[m], t.PeakHole[m]);
                        if (HasStages) TallyStages(t.Ionised, m * t.Channels);
                        if (Channels.Any(c => c.Rate is MoAdkRate)) TallyMoAdk(t.PeakIntensity, omega0);
                        if (ElectronTemperature != null) _peakTe = Math.Max(_peakTe, t.PeakTe[m]);
                    }
            };
            s.LnRate = LnRateTables(Channels.Select(ch => ch.Rate).ToArray());
            // closed-form rate parameters (WP MB4): the spatial device path evaluates MPI and Keldysh exactly, other models from the table
            int S = PlasmaDeviceSpec.RateStride;
            s.RateParameters = new double[S * Math.Max(1, Channels.Count)];
            for (int k = 0; k < Channels.Count; k++)
            {
                int o = k * S; var rate = Channels[k].Rate;
                if (rate is MpiRate m) { s.RateParameters[o] = PlasmaDeviceSpec.RateKindMpi; s.RateParameters[o + 1] = m.SigmaK; s.RateParameters[o + 2] = m.K; }
                else if (rate is KeldyshRate kr)
                {
                    s.RateParameters[o] = PlasmaDeviceSpec.RateKindKeldysh; s.RateParameters[o + 3] = kr.Omega; s.RateParameters[o + 4] = kr.Mass;
                    s.RateParameters[o + 5] = kr.BandGapJ; s.RateParameters[o + 6] = kr.NeutralDensity; s.RateParameters[o + 7] = kr.N0;
                }
                else s.RateParameters[o] = PlasmaDeviceSpec.RateKindTable;
                s.RateParameters[o + 20] = Au.E; s.RateParameters[o + 21] = Au.Hbar; s.RateParameters[o + 22] = Au.Eps0; s.RateParameters[o + 23] = PhysicalConstants.SpeedOfLightMPerS;
                if (rate is PptRate ppt) ppt.DeviceParameters(s.RateParameters, o);
                if (rate is AdkRate adk) adk.DeviceParameters(s.RateParameters, o);
            }
            if (FrequencyResolved && Channels.Any(ch => BirthPhase.Applies(ch.Rate)))
            {
                s.DriftLnF = new double[BirthPhase.TableN * Channels.Count];
                for (int k = 0; k < Channels.Count; k++) { var tab = DriftTable(k); if (tab != null) Array.Copy(tab, 0, s.DriftLnF, k * BirthPhase.TableN, BirthPhase.TableN); }
                s.DriftCoefficient = (s.Drude + s.HoleDrude) / c / (2 * k0);
            }
            if (FrequencyResolved)
            {
                s.SpectralRate = new Complex[omegaAbsolute.Length];
                for (int j = 0; j < omegaAbsolute.Length; j++)
                {
                    double w = omegaAbsolute[j];
                    if (w > 0) s.SpectralRate[j] = Complex.ImaginaryOne * (w / c) * Spectral(w, omega0);
                }
                if (Holes)
                {
                    s.HoleSpectralRate = new Complex[omegaAbsolute.Length];
                    for (int j = 0; j < omegaAbsolute.Length; j++)
                        if (omegaAbsolute[j] > 0) s.HoleSpectralRate[j] = Complex.ImaginaryOne * (omegaAbsolute[j] / c) * Spectral(1, omegaAbsolute[j], omega0);
                }
            }
            return s;
        }

        /// <summary>
        /// Conservative upper bound of what this plasma term can do in an element, from the entry pulse: peak intensity I_pk, effective
        /// duration T = E / P_pk. Every rate is taken at M I_pk (M = <see cref="NegligibleMargin"/>) over M T, with avalanche growth
        /// exp(sigma M^2 I_pk T / U) (the bounds hold for rates that grow at least linearly with I, as MPI, PPT and Keldysh do). The density
        /// bound rho gives the largest Drude phase k0 |dn| L (dn = -rho / (2 n0 rho_c) with the collision factor) and the largest absorbed
        /// fraction (rho U plus inverse bremsstrahlung) L A / E. Negligible when the phase is below 1e-6 rad and the fraction below 1e-9: the
        /// field then changes by less than the stepper's tolerance. A prepared plasma (electronDensityM3 &gt; 0) is never negligible.
        /// </summary>
        public bool NegligibleAt(double peakIntensityWPerM2, double energyJ, double peakPowerW, double lengthM, double areaM2, double omega0, out double rhoBoundM3, out double phaseRad, out double lossFraction)
        {
            double c = PhysicalConstants.SpeedOfLightMPerS, M = NegligibleMargin;
            double rhoC = CriticalDensityM3(omega0), wt = omega0 * CollisionTimeS, k0 = omega0 / c;
            double drude = 1 / (2 * N0 * rhoC) / (1 + 1 / (wt * wt));
            double T = peakPowerW > 0 ? energyJ / peakPowerW : 0, I = M * peakIntensityWPerM2;
            double rho = 0, uMean = MeanEnergyJ, absorbedPerVolume = 0;
            foreach (var ch in Channels)
            {
                double frac = Math.Min(1, Math.Max(0, ch.Rate.Rate(I)) * M * T);
                if (double.IsNaN(frac)) frac = 1;
                rho += frac * ch.DensityM3;
                absorbedPerVolume += frac * ch.DensityM3 * ch.Rate.EnergyJ;
            }
            if (Avalanche)
            {
                double sigma = k0 * omega0 * CollisionTimeS / (N0 * rhoC * (1 + wt * wt));
                double g = sigma * I * M * T / uMean;
                rho *= g < 700 ? Math.Exp(g) : double.PositiveInfinity;
            }
            rhoBoundM3 = rho + InitialDensityM3;
            // with holes their term adds at most |dn_h| = rho / (2 n0 rho_c,h)
            if (Holes) drude += 1 / (2 * N0 * rhoC * (HoleMassRatio / DrudeMassRatio)) * Math.Max(1, wt / (omega0 * HoleTau));
            phaseRad = k0 * drude * rhoBoundM3 * Math.Max(1, 1 / wt) * lengthM;
            // inverse bremsstrahlung: absorbed power 2 k0 Im(dn) I per volume over the time M T
            double ib = Absorption ? 2 * k0 * drude * rhoBoundM3 / wt * I * M * T : 0;
            lossFraction = energyJ > 0 ? (absorbedPerVolume + ib) * lengthM * areaM2 / energyJ : double.PositiveInfinity;
            // a user ionisation rate may depend on time, position or signals, and need not grow with I: the bound does not hold for it
            return InitialDensityM3 <= 0 && Persistence == null && !HasUserRate && (Hooks == null || Hooks.IsEmpty) && !HasIndexHooks && Populations.Count == 0 && phaseRad < 1e-6 && lossFraction < 1e-9;
        }

        /// <summary>Plasma response for a material: gases from GasData (air = N2 + O2), dielectrics from their
        /// SolidIonizationData; spec keys override (model, densities, times, avalanche).</summary>
        public static PlasmaResponse For(Material m, double omega0, Serialization.JsonObject spec, out string note)
        {
            spec = spec ?? new Serialization.JsonObject();
            string model = spec.GetString("model", m.IsGas ? "ppt" : "keldysh").ToLowerInvariant();
            double n0 = m.IndexAt(omega0);
            var r = new PlasmaResponse { N0 = n0, Avalanche = spec.GetBool("avalanche", !m.IsGas || spec.Has("collisionTimeS")), Absorption = spec.GetBool("absorption", true),
                InitialDensityM3 = spec.GetDouble("electronDensityM3", 0), FrequencyResolved = spec.GetBool("frequencyResolved", true), SkipNegligible = spec.GetBool("skipNegligible", true), Integrator = RateSystem.Parse(spec.GetString("integrator", null)) };
            note = null;
            int stages = spec.GetInt("stages", 1);
            if (stages < 1) throw new Serialization.JsonException("ionization.stages is the number of charge stages (1 or more)");
            string subCycle = spec.GetString("subCycle", "quasiStatic");
            bool yi = string.Equals(subCycle, "yudinIvanov", StringComparison.OrdinalIgnoreCase);
            if (!yi && !string.Equals(subCycle, "quasiStatic", StringComparison.OrdinalIgnoreCase))
                throw new Serialization.JsonException("ionization.subCycle: \"quasiStatic\" (default) or \"yudinIvanov\", not \"" + subCycle + "\"");
            if (yi && model != "ppt") note = "ionization.subCycle \"yudinIvanov\" acts on the ppt rate only; the " + model + " rate keeps its own birth phase";
            if (stages > 1 && r.Integrator == RateIntegrator.Exponential)
                throw new Serialization.JsonException("ionization.stages > 1 integrates with \"euler\" or \"rk4\"; the exponential integrator relaxes each channel alone");
            if (stages > 1 && !m.IsGas)
                throw new Serialization.JsonException("multi-stage ionisation (ionization.stages > 1) is for atoms (He, Ne, Ar, Kr, Xe) in a gas, not for the solid " + m.Name);
            if (m.IsGas)
            {
                double p = double.IsNaN(m.GasPressureBar) ? 1.0 : m.GasPressureBar, T = double.IsNaN(m.GasTemperatureK) ? 293.15 : m.GasTemperatureK;
                double ntot = spec.GetDouble("neutralDensityM3", p * 1e5 / (1.380649e-23 * T) * m.GasDensityRatio);
                var mix = m.GasMixture != null ? m.GasMixture : string.Equals(m.GasSpecies, "air", StringComparison.OrdinalIgnoreCase) || (m.GasSpecies == null && m.Name.StartsWith("Air", StringComparison.OrdinalIgnoreCase))
                    ? GasData.AirComposition.Where(x => x.Species != "Ar").ToArray() : new[] { (m.GasSpecies ?? spec.GetString("species", "Ar"), 1.0) };
                foreach (var (sp, f) in mix)
                {
                    var g = GasData.Get(sp) ?? throw new Serialization.JsonException("ionization: no data for gas '" + sp + "' (give ionizationEv)");
                    if (stages > 1 && g.StageIonizationEv.Length == 0)
                        throw new Serialization.JsonException("multi-stage ionisation is for atoms (He, Ne, Ar, Kr, Xe): a molecular ion dissociates (" + sp + ")");
                    if (stages > 1 + g.StageIonizationEv.Length)
                        throw new Serialization.JsonException("ionization.stages: " + sp + " has at most " + (1 + g.StageIonizationEv.Length) + " stages in the catalogue");
                    double[] sigma = model == "mpi" ? StageSigmaK(spec, stages) : null;
                    int parent = -1;
                    for (int q = 1; q <= stages; q++)
                    {
                        double ip = q == 1 ? spec.GetDouble("ionizationEv", g.IonizationEv) : g.StageIonizationEv[q - 2];
                        double z = q == 1 ? spec.GetDouble("zEff", g.ZEff) : q;
                        int l = q == 1 ? g.L : g.StageL[q - 2];
                        IIonizationRate rate = model == "adk" ? new AdkRate(ip, z, l, n0)
                            : model == "mpi" ? (IIonizationRate)new MpiRate(sigma[q - 1], q == 1 ? spec.GetInt("photons", Photons(ip, omega0)) : Photons(ip, omega0), ip)
                            : model == "ppt" ? Ppt(ip, omega0, z, l, n0, yi)
                            : model == "moadk" ? MoAdk(sp, g, spec, n0)
                            : throw new Serialization.JsonException("ionization model for gases: ppt, adk, moadk or mpi");
                        var gd = g; var spec0 = spec; int stage = q; double ipStage = ip, zStage = z; int lStage = l; double sigmaStage = sigma != null ? sigma[q - 1] : 0;
                        r.Channels.Add(new Channel { Name = q == 1 ? sp : sp + (q == 2 ? "" : (q - 1).ToString(CultureInfo.InvariantCulture)) + "+", Rate = rate, DensityM3 = ntot * f, Parent = parent, BuiltIn = (kind, mj) =>
                        {
                            // stage 1 reads the keys of the ionization object after those of the rule; a higher stage has its own catalogue data
                            double D(string key, double def) => mj != null && mj.Has(key) ? mj.GetDouble(key, def) : stage == 1 ? spec0.GetDouble(key, def) : def;
                            double ipk = D("ionizationEv", stage == 1 ? gd.IonizationEv : ipStage);
                            double zk = D("zEff", stage == 1 ? gd.ZEff : zStage);
                            switch (kind)
                            {
                                case "ppt": return Ppt(ipk, omega0, zk, lStage, n0, yi);
                                case "adk": return new AdkRate(ipk, zk, lStage, n0);
                                case "mpi": return new MpiRate(mj != null && mj.Has("sigmaK") ? mj.GetDouble("sigmaK", 0) : stage == 1 && !(spec0.Has("sigmaK") && spec0["sigmaK"].Kind == Serialization.JsonKind.Array) ? spec0.GetDouble("sigmaK", 0) : sigmaStage, (int)D("photons", Photons(ipk, omega0)), ipk);
                                default: throw new Models.ModelException("ionizationRate of gas channel " + sp + ": unknown kind \"" + kind + "\". Kinds: constant, table, expression, callback, ppt, adk, mpi.");
                            }
                        } });
                        parent = r.Channels.Count - 1;
                    }
                }
                r.CollisionTimeS = spec.GetDouble("collisionTimeS", 350e-15 / p);
                r.RecombinationBetaM3PerS = spec.GetDouble("recombinationBetaM3PerS", 0);
                r.RecombinationTimeS = spec.GetDouble("recombinationTimeS", double.PositiveInfinity);
            }
            else r.ConfigureSolid(m.Name, m.Ionization ?? SolidIonizationData.For(m.Name), omega0, n0, spec, model);
            string holeNote = ConfigureCarriers(r, spec, model);
            if (holeNote != null) note = note == null ? holeNote : note + "; " + holeNote;
            r.AttachmentRatePerS = NonNegative(spec, "attachmentRatePerS");
            r.IonIonRecombinationM3PerS = NonNegative(spec, "ionIonRecombinationM3PerS");
            r.InitialNegativeIonDensityM3 = NonNegative(spec, "negativeIonDensityM3");
            if (r.HasIons && r.Integrator == RateIntegrator.Exponential)
                throw new Serialization.JsonException("ionization attachment and ion-ion recombination integrate with \"euler\" or \"rk4\"; the exponential integrator relaxes the electrons alone");
            r.Persistence = PlasmaPersistence.Parse(spec);
            return r;
        }

        /// <summary>The keys of holes, the Drude mass and the hot-electron temperature; returns a note or null.</summary>
        private static string ConfigureCarriers(PlasmaResponse r, Serialization.JsonObject spec, string model)
        {
            double Positive(Serialization.JsonObject o, string where, string key, double def)
            {
                if (!o.Has(key)) return def;
                double v = o.GetDouble(key, def);
                if (!(v > 0)) throw new Serialization.JsonException(where + "." + key + " must be positive; got " + v.ToString("R", CultureInfo.InvariantCulture));
                return v;
            }
            double drudeMass = Positive(spec, "ionization", "drudeMassRatio", r.DrudeMassRatio);
            r.DrudeMassRatio = drudeMass;
            r.Holes = spec.GetBool("holes", false);
            if (!r.Holes)
            {
                foreach (var key in new[] { "holeDensityM3", "electronMassRatio", "holeMassRatio", "holeCollisionTimeS", "electronTrappingTimeS", "holeTrappingTimeS" })
                    if (spec.Has(key)) throw new Serialization.JsonException("ionization." + key + " needs ionization.holes true");
            }
            else
            {
                if (spec.Has("drudeMassRatio")) throw new Serialization.JsonException("ionization.drudeMassRatio is the single-carrier (reduced) Drude mass: with ionization.holes give electronMassRatio and holeMassRatio instead");
                if (!spec.Has("holeMassRatio")) throw new Serialization.JsonException("holes needs holeMassRatio (m_h / m_e) from a source");
                if (spec.GetDouble("attachmentRatePerS", 0) > 0 || spec.GetDouble("ionIonRecombinationM3PerS", 0) > 0 || spec.GetDouble("negativeIonDensityM3", 0) > 0)
                    throw new Serialization.JsonException("ionization.holes (electrons and holes in a solid) cannot be combined with attachment or negative ions");
                r.DrudeMassRatio = Positive(spec, "ionization", "electronMassRatio", 1);
                r.HoleMassRatio = Positive(spec, "ionization", "holeMassRatio", 1);
                r.HoleCollisionTimeS = Positive(spec, "ionization", "holeCollisionTimeS", double.NaN);
                if (spec.Has("holeDensityM3")) r.InitialHoleDensityM3 = NonNegative(spec, "holeDensityM3");
                r.ElectronTrappingTimeS = Positive(spec, "ionization", "electronTrappingTimeS", double.PositiveInfinity);
                r.HoleTrappingTimeS = Positive(spec, "ionization", "holeTrappingTimeS", double.PositiveInfinity);
                if (r.Integrator == RateIntegrator.Exponential) throw new Serialization.JsonException("ionization.holes integrates with \"euler\" or \"rk4\"");
            }
            var t = spec.Has("electronTemperature") ? spec["electronTemperature"] : null;
            if (t == null || t.IsNull || (t.Kind == Serialization.JsonKind.Bool && !t.AsBool())) return null;
            const string where = "ionization.electronTemperature";
            if (t.Kind != Serialization.JsonKind.Object) throw new Serialization.JsonException(where + " is false or an object with electronPhononTimeS");
            var o = t.AsObject();
            foreach (var kv in o)
                if (kv.Key != "electronPhononTimeS" && kv.Key != "latticeTemperatureK" && kv.Key != "birthTemperatureK" && kv.Key != "avalancheHeatFraction")
                    throw new Serialization.JsonException(where + ": unknown key \"" + kv.Key + "\" (electronPhononTimeS, latticeTemperatureK, birthTemperatureK, avalancheHeatFraction)");
            if (!o.Has("electronPhononTimeS")) throw new Serialization.JsonException(where + " needs electronPhononTimeS (the electron-phonon energy relaxation time) from a source");
            double lattice = Positive(o, where, "latticeTemperatureK", 293.15);
            double heat = 0;
            if (o.Has("avalancheHeatFraction"))
            {
                var v = o["avalancheHeatFraction"];
                if (v.Kind == Serialization.JsonKind.String && v.AsString() == "ladder") heat = ElectronTemperatureModel.LadderHeatFraction;
                else if (v.Kind == Serialization.JsonKind.Number && v.AsDouble() >= 0 && v.AsDouble() < 1) heat = v.AsDouble();
                else throw new Serialization.JsonException(where + ".avalancheHeatFraction is the share of the inverse-bremsstrahlung power that heats the electrons, in [0, 1), or \"ladder\" (1 - ln 2); got " + v.ToJson(false));
            }
            r.ElectronTemperature = new ElectronTemperatureModel(Positive(o, where, "electronPhononTimeS", 1), lattice, Positive(o, where, "birthTemperatureK", lattice), heat);
            string integ = spec.GetString("integrator", null);
            if (integ != null && RateSystem.Parse(integ) != RateIntegrator.Rk4) throw new Serialization.JsonException(where + " integrates with \"rk4\"");
            if (integ != null) return null;
            r.Integrator = RateIntegrator.Rk4;
            return where + ": the plasma is integrated with rk4";
        }

        private static double NonNegative(Serialization.JsonObject spec, string key)
        {
            double v = spec.GetDouble(key, 0);
            if (!(v >= 0) || double.IsInfinity(v)) throw new Serialization.JsonException("ionization." + key + " must be a finite number >= 0; got " + v.ToString("R", CultureInfo.InvariantCulture));
            return v;
        }

        private static int Photons(double ionizationEv, double omega0) => (int)Math.Ceiling(ionizationEv * Au.Ev / (Au.Hbar * omega0));

        private static IIonizationRate Ppt(double ionizationEv, double omega0, double z, int l, double n0, bool yudinIvanov)
        {
            var ppt = new PptRate(ionizationEv, omega0, z, l, n0);
            return yudinIvanov ? (IIonizationRate)new YudinIvanovRate(ppt) : ppt;
        }

        /// <summary>sigmaK of each stage of an mpi model: a number (one stage) or an array of length stages.</summary>
        private static double[] StageSigmaK(Serialization.JsonObject spec, int stages)
        {
            if (spec.Has("sigmaK") && spec["sigmaK"].Kind == Serialization.JsonKind.Array)
            {
                var a = spec.GetDoubleArray("sigmaK");
                if (a.Length != stages) throw new Serialization.JsonException("ionization.sigmaK: an array of length stages (" + stages + "), one cross-section per charge stage");
                return a;
            }
            if (stages > 1) throw new Serialization.JsonException("ionization.model \"mpi\" with stages > 1: give sigmaK as an array of length stages (" + stages + "), one cross-section per charge stage");
            return new[] { spec.GetDouble("sigmaK", 0) };
        }

        /// <summary>The MO-ADK rate of a gas channel: coefficients "zhao2010" (default) or "tong2002" from the catalogue, or given as an array of
        /// {"l", "m", "c"} objects (keys moadkCoefficients, alignment, occupancy, ionizationEv).</summary>
        private static MoAdkRate MoAdk(string species, GasData g, Serialization.JsonObject spec, double n0)
        {
            var list = new List<MoAdkCoefficient>();
            double ip = g.MoAdkIonizationEv > 0 ? g.MoAdkIonizationEv : g.IonizationEv;
            if (spec.Has("moadkCoefficients") && spec["moadkCoefficients"].Kind == Serialization.JsonKind.Array)
            {
                foreach (var v in spec["moadkCoefficients"].AsArray())
                {
                    var o = v.AsObject();
                    list.Add(new MoAdkCoefficient(o.GetInt("l", -1), o.GetInt("m", 0), o.GetDouble("c", double.NaN)));
                    if (double.IsNaN(list[list.Count - 1].C) || list[list.Count - 1].L < 0) throw new Serialization.JsonException("ionization.moadkCoefficients: each term is {\"l\": ..., \"m\": ..., \"c\": ...}");
                }
            }
            else
            {
                string set = spec.GetString("moadkCoefficients", "zhao2010");
                if (set != "zhao2010" && set != "tong2002") throw new Serialization.JsonException("ionization.moadkCoefficients: \"zhao2010\", \"tong2002\" or an array of {l, m, c}");
                var data = set == "zhao2010" ? g.MoAdkZhao2010 : g.MoAdkTong2002;
                if (data == null)
                    throw new Serialization.JsonException(g.Molecular ? "ionization.model moadk: the catalogue has no \"" + set + "\" coefficients for " + species + "; give moadkCoefficients" + (set == "tong2002" ? " or use \"zhao2010\"" : "")
                        : "ionization.model moadk needs moadkCoefficients for an atom (" + species + "); use adk");
                list.AddRange(data);
            }
            double theta = double.NaN;
            if (spec.Has("alignment"))
            {
                var a = spec["alignment"];
                if (a.Kind == Serialization.JsonKind.Number) theta = a.AsDouble();
                else if (a.Kind != Serialization.JsonKind.String || a.AsString() != "random") throw new Serialization.JsonException("ionization.alignment: \"random\" (default) or the angle theta between the field and the molecular axis in degrees");
            }
            try { return new MoAdkRate(spec.GetDouble("ionizationEv", ip), list, theta, n0, spec.GetDouble("occupancy", 1)); }
            catch (ArgumentException ex) { throw new Serialization.JsonException("ionization: " + ex.Message); }
        }

        /// <summary>The dielectric branch of <see cref="For"/> for a named solid (a glass or a χ(2) crystal) with its <see cref="SolidIonizationData"/>
        /// (null: the run must give bandGapEv, effectiveMass and neutralDensityM3); spec keys override the data.</summary>
        public static PlasmaResponse ForSolid(string name, SolidIonizationData d, double omega0, double n0, Serialization.JsonObject spec)
        {
            spec = spec ?? new Serialization.JsonObject();
            string model = spec.GetString("model", "keldysh").ToLowerInvariant();
            foreach (var key in BulkOnlyKeys)
                if (spec.Has(key)) throw new Serialization.JsonException("ionization." + key + " acts in bulk elements (bulk, gap, plate, window, hollow fibre) only; crystals and coating layers keep one carrier density");
            var r = new PlasmaResponse { N0 = n0, Avalanche = spec.GetBool("avalanche", true), Absorption = spec.GetBool("absorption", true),
                InitialDensityM3 = spec.GetDouble("electronDensityM3", 0), FrequencyResolved = spec.GetBool("frequencyResolved", true), SkipNegligible = spec.GetBool("skipNegligible", true), Integrator = RateSystem.Parse(spec.GetString("integrator", null)) };
            r.ConfigureSolid(name, d, omega0, n0, spec, model);
            return r;
        }

        /// <summary>Keys that the chi(2) crystals' own plasma does not integrate.</summary>
        private static readonly string[] BulkOnlyKeys = { "stages", "subCycle", "attachmentRatePerS", "ionIonRecombinationM3PerS", "negativeIonDensityM3",
            "drudeMassRatio", "holes", "holeDensityM3", "electronMassRatio", "holeMassRatio", "holeCollisionTimeS", "electronTrappingTimeS", "holeTrappingTimeS", "electronTemperature",
            "persist", "diffusionM2PerS", "diffusionColumnRadiusM" };

        private void ConfigureSolid(string name, SolidIonizationData d, double omega0, double n0, Serialization.JsonObject spec, string model)
        {
            if (d == null && !spec.Has("bandGapEv")) throw new Serialization.JsonException("ionization: no band-gap data for material '" + name + "' (give bandGapEv, effectiveMass, neutralDensityM3)");
            d = d ?? new SolidIonizationData();
            double ug = spec.GetDouble("bandGapEv", d.BandGapEv), ms = spec.GetDouble("effectiveMass", d.EffectiveMass), rn = spec.GetDouble("neutralDensityM3", d.NeutralDensityM3);
            IIonizationRate rate = model == "mpi" ? new MpiRate(spec.GetDouble("sigmaK", 0), spec.GetInt("photons", (int)Math.Ceiling(ug * Au.Ev / (Au.Hbar * omega0))), ug)
                : model == "keldysh" ? (IIonizationRate)new KeldyshRate(ug, ms, omega0, rn, n0)
                : throw new Serialization.JsonException("ionization model for solids: keldysh or mpi");
            Channels.Add(new Channel { Name = name, Rate = rate, DensityM3 = rn, BuiltIn = (kind, mj) =>
            {
                double D(string key, double def) => mj != null && mj.Has(key) ? mj.GetDouble(key, def) : spec.GetDouble(key, def);
                double ugk = D("bandGapEv", ug);
                switch (kind)
                {
                    case "keldysh": return new KeldyshRate(ugk, D("effectiveMass", ms), omega0, D("neutralDensityM3", rn), n0);
                    case "mpi": return new MpiRate(D("sigmaK", 0), (int)D("photons", Math.Ceiling(ugk * Au.Ev / (Au.Hbar * omega0))), ugk);
                    default: throw new Models.ModelException("ionizationRate of solid channel " + name + ": unknown kind \"" + kind + "\". Kinds: constant, table, expression, callback, keldysh, mpi.");
                }
            } });
            CollisionTimeS = spec.GetDouble("collisionTimeS", d.CollisionTimeS);
            RecombinationTimeS = spec.GetDouble("recombinationTimeS", d.RecombinationTimeS);
        }
    }
}
