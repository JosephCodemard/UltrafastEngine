// DeviceResponses.cs -- time-domain responses written as C source, so a device back-end (the gpu plugin) can evaluate them in a kernel.
//
// The envelope propagators add the index change of every extra time-domain response (ITimeDomainResponse) of an element,
// summed in list order, uRe = (0 + re_1) + re_2 + ..., to the Kerr index change. A response that is pure arithmetic of the
// response variables (ExpressionTimeResponse.Vars) can implement IDeviceTimeResponse and give its re and im parts as C
// expressions; DeviceResponses.Build sums them in the same order. Callbacks (user code), frequency-resolved (Drude) responses
// expressions with a non-finite constant and the time-varying part of an index or attenuation override (TimeVaryingIndexResponse) have
// no C form: the element then stays on the CPU. Signals (Models/Signals.cs) are
// inlined: a constant as its literal, an expression signal as its C source in the argument; a table or callback signal read with a
// time argument keeps the element on the CPU, and the reason names the signal.
//
// Variables in the C source are "v_" + the expression variable name (v_t, v_t_lab, v_I, v_Ix, v_F, ...); the kernel defines
// them per sample. "F" (the running fluence, a prefix sum over time) is the only one that is not local to a sample:
// DeviceResponseCode.UsesFluence says whether the kernel must compute it.
//
// Classes: IDeviceTimeResponse (TryDeviceCode), DeviceResponseCode (Re, Im, UsesFluence, Key), DeviceResponses
//   Build(responses, out why) -> code or null
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Models;

namespace UltrafastEngine.Physics
{
    /// <summary>A time-domain response that can be evaluated in a device kernel (see <see cref="DeviceResponses"/>).</summary>
    public interface IDeviceTimeResponse
    {
        /// <summary>The index change as C expressions of the response variables (each written as <paramref name="variable"/>(name));
        /// either may be null (no real / no imaginary part). False when the response has no C form.</summary>
        bool TryDeviceCode(Func<string, string> variable, ISet<string> used, out string re, out string im);

        /// <summary>The index change of <paramref name="n"/> samples of the response variables, in double, or (<paramref name="single"/>) with every
        /// value rounded to float as a single-precision device kernel computes it; adds to nothing, writes <paramref name="re"/> and <paramref name="im"/>.</summary>
        void Probe(IReadOnlyDictionary<string, double[]> variables, int n, bool single, double[] re, double[] im);
    }

    /// <summary>The summed index change of an element's extra time-domain responses as C source.</summary>
    public sealed class DeviceResponseCode
    {
        /// <summary>C expressions for the real and imaginary index change (double), in the variables v_name.</summary>
        public string Re, Im;
        /// <summary>True when the source reads v_F, the running fluence (J/m^2) of the total intensity.</summary>
        public bool UsesFluence;
        /// <summary>A short stable key of the source (for naming and caching the compiled kernel).</summary>
        public string Key;
        /// <summary>The responses the source was built from, in order.</summary>
        public IDeviceTimeResponse[] Sources;

        /// <summary>Largest relative difference between a response in float and in double that a single-precision run accepts.</summary>
        public const double SingleTolerance = 1e-4;

        /// <summary>Headroom of the single-precision probe above the entry peak intensity. The intensity can grow inside an element (self-compression
        /// of a soliton or a hollow-fibre stage, self-focusing up to plasma clamping), typically by one to two orders of magnitude; a response such as
        /// I^3 that fits a float at the entry would then overflow mid-run. 100 covers that range; beyond it a float run is not protected. The cost
        /// of a false refusal is small (the element runs in double).</summary>
        public const double SingleHeadroom = 100;

        /// <summary>Null when the responses can be evaluated in single precision at <see cref="SingleHeadroom"/> times the entry peak intensity
        /// <paramref name="peakWPerM2"/>, at the peak and at 1e-6 of it: every response is evaluated in float emulation and in double; a non-finite
        /// value or a difference above <see cref="SingleTolerance"/> of the largest value of the response gives the reason. The intensity is probed
        /// all in x, all in y and split, and once with a real field E = +-sqrt(2 I Aeff) (0 in the envelope kernels, so this is conservative there).
        /// The device's own transcendental functions are not emulated.</summary>
        public string SinglePrecisionReason(double peakWPerM2, double omega0, double aeff, double lengthM, double[] time, double tArrivalS, bool spatial)
        {
            if (Sources == null || !(peakWPerM2 > 0) || double.IsInfinity(peakWPerM2)) return null;
            const int n = 16;
            var t = new double[n]; var tl = new double[n];
            double t0 = time != null && time.Length > 0 ? time[0] : 0, t1 = time != null && time.Length > 0 ? time[time.Length - 1] : 0;
            for (int i = 0; i < n; i++) { t[i] = t0 + (t1 - t0) * i / (n - 1.0); tl[i] = t[i] + tArrivalS; }
            foreach (double factor in new[] { 1.0, SingleHeadroom, 1e-6 })
            // the polarisation states of the intensity (shares of x and y), then the real field with its instantaneous intensity 2 I
            foreach (var (sx, sy, field) in new[] { (1.0, 0.0, false), (0.0, 1.0, false), (0.5, 0.5, false), (1.0, 0.0, true) })
            {
                double I = factor * peakWPerM2;
                double[] All(double v) { var a = new double[n]; for (int i = 0; i < n; i++) a[i] = v; return a; }
                var zero = All(0.0);
                var e = new double[n];
                if (field) for (int i = 0; i < n; i++) e[i] = (i % 2 == 0 ? 1 : -1) * Math.Sqrt(2 * I * aeff);
                var v_ = new Dictionary<string, double[]>
                {
                    { "t", t }, { "t_lab", tl }, { "t_arrival", All(tArrivalS) }, { "z", All(0.5 * lengthM) }, { "L", All(lengthM) },
                    { "I", All(I) }, { "Ix", All(sx * I) }, { "Iy", All(sy * I) }, { "I_inst", All(field ? 2 * I : I) }, { "E", e },
                    { "omega0", All(omega0) }, { "lambda0", All(2 * Math.PI * Numerics.PhysicalConstants.SpeedOfLightMPerS / omega0) }, { "Aeff", All(aeff) },
                    { "x", zero }, { "y", zero }, { "r", zero }, { "theta", zero }, { "spatial", All(spatial ? 1 : 0) }, { "F", All(0.1 * I * (t1 - t0)) }
                };
                foreach (var s in Sources)
                {
                    var dr = new double[n]; var di = new double[n]; var fr = new double[n]; var fi = new double[n];
                    s.Probe(v_, n, false, dr, di); s.Probe(v_, n, true, fr, fi);
                    double scale = 0;
                    for (int i = 0; i < n; i++) scale = Math.Max(scale, Math.Max(Math.Abs(dr[i]), Math.Abs(di[i])));
                    for (int i = 0; i < n; i++)
                    {
                        bool bad = double.IsNaN(fr[i]) || double.IsInfinity(fr[i]) || double.IsNaN(fi[i]) || double.IsInfinity(fi[i]);
                        double diff = Math.Max(Math.Abs(fr[i] - dr[i]), Math.Abs(fi[i] - di[i]));
                        if (bad || diff > SingleTolerance * scale)
                            return "the response " + ((ITimeDomainResponse)s).Description + (bad ? " overflows single precision" : " loses more than " + SingleTolerance.ToString("G1", System.Globalization.CultureInfo.InvariantCulture)
                                + " of its value in single precision") + " at " + I.ToString("G3", System.Globalization.CultureInfo.InvariantCulture) + " W/m^2"
                                + (factor > 1 ? " (" + SingleHeadroom.ToString("G3", System.Globalization.CultureInfo.InvariantCulture) + " times the entry peak, the headroom for compression and self-focusing)" : "");
                    }
                }
            }
            return null;
        }
    }

    /// <summary>
    /// The plasma term (<see cref="PlasmaResponse"/>) in a form a device kernel evaluates: the ionisation rate of each channel tabulated
    /// as ln W against ln I (Catmull-Rom cubic between nodes; <see cref="RateFromTable"/> is the host mirror of the kernel), the constants of
    /// the rate equation and the Drude term, and for the frequency-resolved Drude index the spectral factor i (omega / c) R(omega) in the
    /// engine's centred order. The device runs the same time scan as <c>PlasmaResponse.Run</c> (envelope mode only).
    /// </summary>
    public sealed class PlasmaDeviceSpec
    {
        public const int TableN = 16384;
        /// <summary>Table range of ln I (I in W/m^2): 1e8 to 1e22 W/m^2. Below it the rate is 0; above it ln W is extrapolated linearly.</summary>
        public const double LnIMin = 18.420680743952367, LnIMax = 50.65687204586901;
        public int Channels;
        public double[] DensityM3, EnergyJ;
        /// <summary>ln W at TableN nodes per channel (channel-major).</summary>
        public double[] LnRate;
        public double Drude, OmegaTauC, K0, Sigma, UMean, RecombinationRatePerS, RecombinationBetaM3PerS, InitialDensityM3;
        public bool Avalanche, Absorption, FrequencyResolved;
        /// <summary>True for <c>ionization.integrator "exponential"</c>: the kernels take the exponential step of <c>PlasmaRates.Exponential</c> (false: forward Euler, as <c>PlasmaResponse.Run</c>).</summary>
        public bool Exponential;
        /// <summary>i (omega / c) R(omega, omega0) per bin, centred order (0 for omega &lt;= 0); null unless <see cref="FrequencyResolved"/>.</summary>
        public System.Numerics.Complex[] SpectralRate;
        /// <summary>Birth phase (<see cref="BirthPhase"/>): ln f on <see cref="BirthPhase.TableN"/> nodes per channel (channel-major; 0 for a rate without a
        /// static limit), or null when no channel has one or the Drude term is at the carrier. <see cref="DriftCoefficient"/> = drude / (2 k0 c): the
        /// carrier loss is reduced by DriftCoefficient sum_s g_s (1 - f_s), as in PlasmaResponse.Run.</summary>
        public double[] DriftLnF;
        public double DriftCoefficient;
        /// <summary>Called by the device back-end with the peak electron density it found (the CPU path records it itself).</summary>
        public Action<double> ReportPeakDensity;

        /// <summary>The rate of each channel on a device: <see cref="RateStride"/> doubles per channel (slot 0 kind; for MPI and Keldysh the slot
        /// layout of <c>Crystals.Chi2PlasmaDeviceSpec</c>: 1 sigma_K, 2 K, 3 omega, 4 m*, 5 Ug, 6 rho_n, 7 n0, 20 e, 21 hbar, 22 eps0, 23 c; for
        /// PPT and ADK: 1 l, 2 n0, 3 omega (a.u., PPT), 4 Ip (a.u.), 5 C^2, 6 n*, 7 atomic field unit, 20 atomic time unit, 22 eps0, 23 c).
        /// Every kind but <see cref="RateKindTable"/> (user rates, MO-ADK) is evaluated in closed form in double with the CPU's arithmetic, so the
        /// device equals the CPU rate to rounding. The single-precision kernels take every channel from <see cref="LnRate"/>; that table is not
        /// accurate enough for PPT (square-root kinks where a multiphoton channel closes: 1.2e-3 in the peak density), which is refused there.</summary>
        public double[] RateParameters;
        public const int RateStride = 24;
        public const double RateKindMpi = 0, RateKindKeldysh = 1, RateKindTable = 2, RateKindPpt = 3, RateKindAdk = 4;

        /// <summary>The spatial device kernels' state size per point: electrons, negative ions, holes, energy, column, then each channel's depletion
        /// (the layout of <see cref="PlasmaPersistence"/>).</summary>
        public const int MaxChannels = 16;
        public int StateSize => PlasmaPersistence.Depletion + Channels;
        /// <summary>Spatial-only extensions (charge stages, attachment, holes, persistence, the MO-ADK table); <see cref="UsesExtensions"/> picks the
        /// extended kernel, which runs in double precision only.</summary>
        public int[] Parent;
        public bool HasStages, Persist, TableRate, Ions, Holes;
        public double AttachmentRatePerS, IonIonRecombinationM3PerS, InitialNegativeIonDensityM3;
        public double HoleDrude, HoleOmegaTauC, ElectronTrappingRatePerS, HoleTrappingRatePerS, InitialHoleDensityM3;
        /// <summary>i (omega / c) R_holes(omega) in the engine's centred order (with holes and a frequency-resolved Drude index).</summary>
        public System.Numerics.Complex[] HoleSpectralRate;
        /// <summary>The rk4 integrator and the electron temperature (which forces it): the constants of PlasmaRates.Derivative.</summary>
        public bool Rk4, HotElectrons;
        public double LatticeK, BirthK, ElectronPhononTimeS, AvalancheShare = 1, HeatingPerElectron;
        /// <summary>Set by the spatial problem with a temperature: per point {end electron energy, lattice heat} of one evaluation at depth z.</summary>
        public Action<double, double[]> ReportHeat;
        /// <summary>The populations coupled to this plasma, whose states extend the rk4 state, or null.</summary>
        public PopulationDeviceSpec[] Populations;
        public bool UsesExtensions => HasStages || Ions || Holes || Persist || TableRate || Rk4 || HotElectrons || Populations != null;
        /// <summary>Set by the spatial problem with <see cref="Persist"/>: the state at the start of the window for every transverse point
        /// (M x <see cref="StateSize"/>) at depth z, and the end states of one evaluation to keep.</summary>
        public Func<double, double[]> PersistInitial;
        public Action<double, double[]> PersistRecord;
        /// <summary>Called by the device back-end with the largest values it saw over all evaluations.</summary>
        public Action<SpatialPlasmaTally> ReportTallies;

        public double DLnI => (LnIMax - LnIMin) / (TableN - 1);

        /// <summary>The rate of channel <paramref name="k"/> at intensity I from the table, exactly as the kernel computes it.</summary>
        public double RateFromTable(int k, double intensity)
        {
            if (!(intensity > 0)) return 0;
            double x = (Math.Log(intensity) - LnIMin) / DLnI;
            if (x < 0) return 0;
            int o = k * TableN;
            if (x >= TableN - 1) { double s = LnRate[o + TableN - 1] - LnRate[o + TableN - 2]; return Math.Exp(LnRate[o + TableN - 1] + s * (x - (TableN - 1))); }
            int i = (int)x; double f = x - i;
            double p1 = LnRate[o + i], p2 = LnRate[o + i + 1];
            double p0 = i > 0 ? LnRate[o + i - 1] : 2 * p1 - p2, p3 = i + 2 < TableN ? LnRate[o + i + 2] : 2 * p2 - p1;
            double v = p1 + 0.5 * f * (p2 - p0 + f * (2 * p0 - 5 * p1 + 4 * p2 - p3 + f * (3 * (p1 - p2) + p3 - p0)));
            return Math.Exp(v);
        }
    }

    /// <summary>The report values of a spatial plasma found on a device: per transverse point the peak electron, negative-ion and hole densities
    /// and the largest density ionised by each channel (M x K), and the peak intensity.</summary>
    public sealed class SpatialPlasmaTally
    {
        public int M, Channels;
        public double[] PeakRho, PeakNegative, PeakHole, PeakTe, Ionised;
        public double PeakIntensity;
    }

    public static class DeviceResponses
    {
        /// <summary>The name of a response variable in the generated C source.</summary>
        public static string VariableName(string name) => "v_" + name;

        /// <summary>The C source of the sum of <paramref name="responses"/> (same order as the CPU), or null with the reason.
        /// <paramref name="carrierResolved"/>: the device field stepper, where responses that need the carrier run.</summary>
        public static DeviceResponseCode Build(IList<ITimeDomainResponse> responses, out string why, bool carrierResolved = false)
        {
            why = null;
            string re = "0.0", im = "0.0";
            var used = new HashSet<string>();
            var sources = new List<IDeviceTimeResponse>();
            foreach (var r in responses)
            {
                if (r.NeedsCarrierResolution && !carrierResolved) { why = "a carrier-resolved response (" + r.Description + ")"; return null; }
                if (r is PopulationResponse pop) { why = pop.DeviceReason; return null; }
                if (r is TimeVaryingIndexResponse)
                {
                    why = "a time-varying index or attenuation override (" + r.Description + "): it is evaluated through the material's index on the CPU";
                    return null;
                }
                if (r is IDispersiveResponse d && d.FrequencyResolved) { why = "a frequency-resolved response (" + r.Description + ")"; return null; }
                if (r is ExpressionTimeResponse er && er.CpuOnlySignals.Count > 0)
                {
                    why = "signal " + string.Join(", ", er.CpuOnlySignals) + " in " + r.Description + ": table and callback signals are evaluated on the CPU only (constant and expression signals run on the device)";
                    return null;
                }
                if (!(r is IDeviceTimeResponse dr) || !dr.TryDeviceCode(VariableName, used, out var a, out var b))
                {
                    why = "a response without a device form (" + r.Description + ")"; return null;
                }
                sources.Add(dr);
                re = "(" + re + " + " + (a ?? "0.0") + ")";
                im = "(" + im + " + " + (b ?? "0.0") + ")";
            }
            var code = new DeviceResponseCode { Re = re, Im = im, UsesFluence = used.Contains("F"), Sources = sources.ToArray() };
            code.Key = Hash(re + "|" + im);
            return code;
        }

        /// <summary>FNV-1a 64 of the text, as 16 hex digits.</summary>
        internal static string Hash(string s)
        {
            ulong h = 14695981039346656037UL;
            foreach (char ch in s) { h ^= ch; h *= 1099511628211UL; }
            return h.ToString("x16");
        }
    }
}
