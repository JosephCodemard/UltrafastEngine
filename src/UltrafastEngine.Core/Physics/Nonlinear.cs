using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;

namespace UltrafastEngine.Physics
{
    /// <summary>The nonlinear properties of one element, after overrides are resolved.</summary>
    public sealed class NonlinearMedium
    {
        public double N2 { get; set; }
        public double RamanFraction { get; set; }
        public IDelayedResponse Raman { get; set; }
        public bool EnableRaman { get; set; } = true;
        public bool EnableSelfSteepening { get; set; } = true;
        /// <summary>Frequency-dependent effective area as the ratio r(omega) = A_eff(omega) / A_eff(omega0) at the absolute angular frequency
        /// omega (rad/s), applied in the photon-number-conserving form of Laegsgaard, Opt. Express 15, 16110 (2007): the field that makes the
        /// intensity is C(omega) = r^(-1/4) A(omega) and the rate is multiplied by r^(-1/4) again (docs/reference/fibers.md#frequency-dependent-effective-area).
        /// Null: a constant area (the area of the beam model alone).</summary>
        public Func<double, double> AreaRatio { get; set; }
        /// <summary>n2 across the spectrum as the ratio n2(omega) / n2(omega0) at the absolute angular frequency omega (rad/s), omega0 the
        /// element's carrier; null: constant. Applied to the chi(3) group (Kerr, Raman, cubic anisotropy, rotational Raman) in the form of
        /// <see cref="AreaRatio"/>: the group is evaluated from B = q A and its rate multiplied by q, q = ratio^(1/4), which keeps the photon number
        /// with self-steepening and the energy without it (docs/reference/nonlinear.md#n2-across-the-spectrum). Where the ratio is not positive q = 0.</summary>
        public Func<double, double> KerrSpectrum { get; set; }
        /// <summary>The lowest and highest angular frequency of an n2 table (rad/s), for the run notes; NaN for other spectra.</summary>
        public double KerrSpectrumTableMin { get; set; } = double.NaN;
        public double KerrSpectrumTableMax { get; set; } = double.NaN;
        /// <summary>True when the chi(3) group is weighted by <see cref="KerrSpectrum"/>.</summary>
        public bool HasKerrSpectrum => KerrSpectrum != null && !ReplaceKerr && (N2 != 0 || Rotational != null);
        /// <summary>True when the medium also holds terms that the spectral weight does not act on (n4, n6, user and plasma responses).</summary>
        internal bool HasUnweightedTerms => ExtraResponses.Count > 0 || (!ReplaceKerr && (N4 != 0 || N6 != 0));

        /// <summary>The chi(3) group alone (Kerr, Raman, cubic anisotropy, rotational Raman), with the spectral shape.</summary>
        internal NonlinearMedium WeightedGroup()
        {
            var m = Copy();
            m.N4 = 0; m.N6 = 0; m.ExtraResponses.Clear();
            return m;
        }

        /// <summary>The terms outside the chi(3) group: n4, n6 and the extra responses, without the spectral shape.</summary>
        internal NonlinearMedium UnweightedGroup()
        {
            var m = Copy();
            m.KerrSpectrum = null; m.N2 = 0; m.Raman = null; m.Rotational = null; m.KerrAnisotropy = 0;
            return m;
        }

        /// <summary>The weights q(omega) = (n2(omega) / n2(omega0))^(1/4) at the given absolute angular frequencies (0 where the ratio is not
        /// positive; at omega = 0 the value of the lowest positive frequency).</summary>
        internal double[] KerrSpectrumWeights(double[] omegaAbsolute)
        {
            double lowest = double.PositiveInfinity;
            foreach (double w in omegaAbsolute) if (Math.Abs(w) > 0 && Math.Abs(w) < lowest) lowest = Math.Abs(w);
            var q = new double[omegaAbsolute.Length];
            for (int i = 0; i < q.Length; i++)
            {
                double w = Math.Abs(omegaAbsolute[i]);
                double r = KerrSpectrum(w > 0 ? w : lowest);
                if (double.IsNaN(r) || double.IsInfinity(r)) throw new InvalidOperationException("n2Spectrum gives " + r + " at omega = " + w + " rad/s; it must be finite over the frequency grid");
                q[i] = r > 0 ? Math.Pow(r, 0.25) : 0.0;
            }
            return q;
        }

        /// <summary>Refuses a spectrum with more than 1e-6 of its energy where n2 changes sign (q = 0 at omega &gt; 0): the
        /// photon-number-conserving form needs one sign over the pulse spectrum. <paramref name="energy"/>: |A|^2 per bin.</summary>
        internal static void CheckKerrSpectrumSupport(double[] q, double[] omegaAbsolute, double[] energy)
        {
            double all = 0, bad = 0, lo = double.PositiveInfinity, hi = 0;
            for (int i = 0; i < q.Length; i++)
            {
                all += energy[i];
                if (q[i] > 0 || !(omegaAbsolute[i] > 0)) continue;
                bad += energy[i];
                if (energy[i] > 0) { lo = Math.Min(lo, omegaAbsolute[i]); hi = Math.Max(hi, omegaAbsolute[i]); }
            }
            if (!(all > 0) || bad <= 1e-6 * all) return;
            double c = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS;
            throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "the n2 spectrum changes sign at lambda = {0:G4} to {1:G4} m, inside the pulse spectrum ({2:G3} of the energy); the photon-number-conserving form needs one sign over the pulse spectrum", c / hi, c / lo, bad / all));
        }

        private NonlinearMedium Copy()
        {
            var m = new NonlinearMedium { N2 = N2, RamanFraction = RamanFraction, Raman = Raman, EnableRaman = EnableRaman, EnableSelfSteepening = EnableSelfSteepening,
                AreaRatio = AreaRatio, ShockTimeS = ShockTimeS, SpectralWeight = SpectralWeight, ReplaceKerr = ReplaceKerr, Rotational = Rotational, KerrAnisotropy = KerrAnisotropy, CubicAxes = CubicAxes,
                N4 = N4, N6 = N6, KerrSaturationIntensityWPerM2 = KerrSaturationIntensityWPerM2, KerrSpectrum = KerrSpectrum };
            m.ExtraResponses.AddRange(ExtraResponses);
            return m;
        }

        /// <summary>User-set shock time tau (s): the self-steepening factor is 1 + tau (omega - omega0) instead of omega / omega0. NaN (default): 1 / omega0.</summary>
        public double ShockTimeS { get; set; } = double.NaN;
        /// <summary>WP K8a: a real spectral weight g(omega) of the Kerr term at the absolute angular frequency omega (rad/s): the frequency-dependent Kerr
        /// coefficient of a thin coating path, n2 Leff(omega) / n2 Leff(omega_c). It enters in the Hermitian form N = (G M + M G) / 2 (M: multiplication by the
        /// index change n2 I(t) in time, G: multiplication by g in frequency), so the phase at omega is g(omega) n2 I to first order in the variation of g
        /// over the pulse band and the pulse energy is conserved exactly (without self-steepening). Null: 1. Only for a Kerr (+ Raman) medium on the 1-D
        /// envelope path (no extra or rotational responses, no frequency-dependent area): the problem rejects it otherwise.</summary>
        public Func<double, double> SpectralWeight { get; set; }
        /// <summary>When true the built-in Kerr (+Raman) response is switched off and only <see cref="ExtraResponses"/> act.</summary>
        public bool ReplaceKerr { get; set; }
        public List<ITimeDomainResponse> ExtraResponses { get; } = new List<ITimeDomainResponse>();
        /// <summary>Orientational (rotational Raman) response of molecular gases: an anisotropic, delayed index tensor
        /// (docs/reference/gases.md). Null for atoms and solids.</summary>
        public IAnisotropicResponse Rotational { get; set; }
        /// <summary>Cubic (m3m) anisotropy sigma = (chi1111 - 3 chi1122) / chi1111 of the electronic Kerr response (docs/reference/nonlinear.md#cubic-anisotropy);
        /// 0 = isotropic. With sigma != 0 the Kerr index change is n2 [(1 - sigma) isotropic + sigma sum_a u_a |u_a.A|^2 (u_a.A)] and a linearly polarised
        /// pulse makes an orthogonal wave (XPW).</summary>
        public double KerrAnisotropy { get; set; }
        /// <summary>Transverse (lab x, y) components of the three cubic axes [100], [010], [001], [axis, 0/1] (set with <see cref="KerrAnisotropy"/>).</summary>
        public double[,] CubicAxes { get; set; }
        public bool HasCubicAnisotropy => KerrAnisotropy != 0 && CubicAxes != null && !ReplaceKerr && N2 != 0;
        /// <summary>Fifth-order index coefficient n4 (m^4/W^2): Delta n also holds n4 I^2 (instantaneous, no Raman share;
        /// docs/reference/nonlinear.md#higher-order-and-saturating-kerr).</summary>
        public double N4 { get; set; }
        /// <summary>Seventh-order index coefficient n6 (m^6/W^3): Delta n also holds n6 I^3.</summary>
        public double N6 { get; set; }
        /// <summary>Saturation intensity I_sat (W/m^2) of the instantaneous electronic Kerr term, n2 I / (1 + I / I_sat); NaN: none.</summary>
        public double KerrSaturationIntensityWPerM2 { get; set; } = double.NaN;
        public bool HasKerrSaturation => !double.IsNaN(KerrSaturationIntensityWPerM2);
        /// <summary>True when the built-in Kerr term is present (n2, n4 or n6 non-zero and not replaced).</summary>
        public bool HasKerrTerm => !ReplaceKerr && (N2 != 0 || N4 != 0 || N6 != 0);
        /// <summary>True when the built-in Kerr term is more than n2 I: n4, n6 or a saturating law.</summary>
        public bool HasHigherOrderKerr => !ReplaceKerr && (N4 != 0 || N6 != 0 || (HasKerrSaturation && N2 != 0));
        /// <summary>The factor 1 / (1 + I / I_sat) of the instantaneous electronic Kerr term (1 without saturation).</summary>
        public double KerrSaturation(double intensity) => HasKerrSaturation ? 1.0 / (1.0 + intensity / KerrSaturationIntensityWPerM2) : 1.0;
        /// <summary>The index change of the built-in Kerr law for linear light of intensity <paramref name="intensity"/> (W/m^2): the grid planner's
        /// B-integral estimate.</summary>
        public double KerrIndexChange(double intensity)
            => N2 * intensity * KerrSaturation(intensity) + N4 * intensity * intensity + N6 * intensity * intensity * intensity;

        /// <summary>The n4 and n6 terms of the isotropic, Kleinman-symmetric instantaneous polarisation (e.e)^k e, k = 2, 3, cycle averaged and
        /// normalised to linear light: rate_j = i k0 (alpha A_j + beta A_j*), with I = sum |A_j|^2 and P = sum A_j^2 as intensities (W/m^2):
        /// alpha = n4 (4 I^2 + 2 |P|^2) / 10 + n6 (8 I^3 + 12 I |P|^2) / 35, beta = n4 4 I P / 10 + n6 (12 I^2 P + 3 P |P|^2) / 35.
        /// Linear light gets n4 I^2 + n6 I^3, circular light (2/5) n4 I^2 + (8/35) n6 I^3.</summary>
        public static void HigherOrderKerrCoefficients(double n4, double n6, double i, Complex p, out double alpha, out Complex beta)
        {
            double p2 = p.Real * p.Real + p.Imaginary * p.Imaginary, i2 = i * i;
            alpha = n4 * (4 * i2 + 2 * p2) / 10.0 + n6 * (8 * i2 * i + 12 * i * p2) / 35.0;
            beta = (n4 * 4 * i / 10.0 + n6 * (12 * i2 + 3 * p2) / 35.0) * p;
        }

        /// <summary>The n2 (m^2/W) that sets the critical power for a pulse of this polarisation, taken at its peak-power sample (WP fix-8a):
        /// the bare n2 of an isotropic medium; in a cubic crystal n2 [1 - (1 - fR) sigma (1 - sum_a |u_a.e|^4 / iso(e))], with e the unit
        /// polarisation and iso(e) = 2/3 + |e.e|^2 / 3 the isotropic tensor's factor (1 for linear light). For linear light in a [001] cut at
        /// beta to [100] this is n2 [1 - (1 - fR)(sigma / 2) sin^2 2 beta], the same factor the propagation applies. The isotropic polarisation
        /// factor itself (2/3 for circular light) stays out, as for isotropic media.</summary>
        public double SelfFocusingN2(PulseField p)
        {
            if (!HasCubicAnisotropy || p == null) return N2;
            var ax = p.TemporalAx(); var ay = p.TemporalAy();
            int k = 0; double best = -1;
            for (int i = 0; i < ax.Length; i++) { double v = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary; if (v > best) { best = v; k = i; } }
            if (!(best > 0)) return N2;
            double norm = Math.Sqrt(best);
            Complex ex = ax[k] / norm, ey = ay[k] / norm;
            double ee = (ex * ex + ey * ey).Magnitude, iso = 2.0 / 3.0 + ee * ee / 3.0, sum = 0;
            for (int a = 0; a < CubicAxes.GetLength(0); a++) { double m = (CubicAxes[a, 0] * ex + CubicAxes[a, 1] * ey).Magnitude; sum += m * m * m * m; }
            return N2 * (1 - (1 - EffectiveRamanFraction) * KerrAnisotropy * (1 - sum / iso));
        }
        public bool NeedsCarrierResolution => ExtraResponses.Any(r => r.NeedsCarrierResolution);
        public bool IsActive => HasKerrTerm || ExtraResponses.Count > 0 || Rotational != null;

        /// <summary>True when an extra response may absorb: every user or built-in response except a time-varying index override whose
        /// attenuation does not vary (a real Delta n(t) does not absorb).</summary>
        public bool ResponsesMayAbsorb => ExtraResponses.Any(r => !(r is TimeVaryingIndexResponse tv) || tv.Absorbs);

        /// <summary>The mechanism the energy change of a nonlinear segment of this medium is booked to: "absorption" when
        /// <paramref name="linearAbsorbs"/> or a response may absorb; otherwise the parts that change the energy, joined by "+":
        /// "time-varying index" (a real Delta n(t) shifts the frequency: the modulation does work on the light), "raman" (energy given to
        /// the medium), then "numerical" (solver error).</summary>
        public string EnergyMechanism(bool linearAbsorbs)
        {
            if (linearAbsorbs || ResponsesMayAbsorb) return "absorption";
            var parts = new List<string>();
            if (ExtraResponses.Any(r => r is TimeVaryingIndexResponse)) parts.Add("time-varying index");
            if (EffectiveRamanFraction > 0) parts.Add("raman");
            parts.Add("numerical");
            return string.Join("+", parts);
        }
        public double EffectiveRamanFraction => EnableRaman && Raman != null ? RamanFraction : 0.0;

        /// <summary>A copy of this medium without one of its extra responses (the executor drops a negligible plasma term).</summary>
        public NonlinearMedium WithoutResponse(ITimeDomainResponse response)
        {
            var m = Copy();
            m.ExtraResponses.RemoveAll(r => ReferenceEquals(r, response));
            return m;
        }
    }

    /// <summary>
    /// A delayed anisotropic (orientational) response: Δn_∥(t) = ∫ R(t - t') I(t') dt' for a field polarised along the
    /// pump, -1/2 of it perpendicular. For general fields the index tensor is
    /// Δn_ij = R ⊛ [ (3/2) Re(A_i A_j*) - (1/2) δ_ij |A|² ] (so circular light sees 1/4 of the linear response).
    /// </summary>
    public interface IAnisotropicResponse
    {
        string Description { get; }
        /// <summary>Linear, causal convolution (R ⊛ x)(t) on a uniform grid of step dt (units of R: m^2/W/s).</summary>
        double[] Convolve(double[] x, double dt);
        /// <summary>∫ R dt (m^2/W): the adiabatic (long-pulse) nonlinear index of the response.</summary>
        double AdiabaticN2 { get; }
    }

    /// <summary>
    /// An <see cref="IAnisotropicResponse"/> whose <see cref="IAnisotropicResponse.Convolve"/> is the zero-padded linear
    /// convolution y[i] = Re IFFT_m(K · FFT_m(x))[i] (x padded with zeros to m = <see cref="AnisotropicKernels.PaddedLength"/>(n),
    /// forward transform with exponent sign -1 and no normalisation, inverse with +1 and 1/m, x and y in the engine's
    /// centred time order). A device back-end (GPU) evaluates it with the kernel spectrum K itself.
    /// </summary>
    public interface IPaddedKernelResponse
    {
        /// <summary>The kernel spectrum K (length m) for n samples of step dt. Shared: callers must not modify it.</summary>
        Complex[] PaddedKernelSpectrum(int n, double dt);
    }

    /// <summary>Helpers for <see cref="IPaddedKernelResponse"/>.</summary>
    public static class AnisotropicKernels
    {
        /// <summary>The padded transform length of an n-sample linear convolution: the smallest power of two at least 2n.</summary>
        public static int PaddedLength(int n) { int m = 1; while (m < 2 * n) m <<= 1; return m; }
    }

    /// <summary>An <see cref="IAnisotropicResponse"/> multiplied by a constant (the element's <c>n2Scale</c>): the convolution and the adiabatic n2 scale together.</summary>
    public sealed class ScaledAnisotropicResponse : IAnisotropicResponse, IPaddedKernelResponse
    {
        private readonly IAnisotropicResponse _inner; private readonly double _scale;
        public IAnisotropicResponse Inner => _inner;
        public ScaledAnisotropicResponse(IAnisotropicResponse inner, double scale) { _inner = inner; _scale = scale; }
        public string Description => _inner.Description + string.Format(System.Globalization.CultureInfo.InvariantCulture, " x {0:G5}", _scale);
        public double[] Convolve(double[] x, double dt) { var y = _inner.Convolve(x, dt); for (int i = 0; i < y.Length; i++) y[i] *= _scale; return y; }
        public double AdiabaticN2 => _scale * _inner.AdiabaticN2;
        /// <summary>The inner kernel times the scale (null when the inner response has no padded kernel).</summary>
        public Complex[] PaddedKernelSpectrum(int n, double dt)
        {
            if (!(_inner is IPaddedKernelResponse p)) return null;
            var k = p.PaddedKernelSpectrum(n, dt);
            if (k == null) return null;
            var r = new Complex[k.Length];
            for (int i = 0; i < k.Length; i++) r[i] = k[i] * _scale;
            return r;
        }
    }

    /// <summary>
    /// What a stepper integrates: dA/dz = L(omega) A + N(A, z), with L diagonal in frequency (the
    /// frame-referenced linear operator of the element per unit length) and N the nonlinear operator.
    /// </summary>
    public interface IPropagationProblem
    {
        int Length { get; }
        double LengthM { get; }
        /// <summary>L per unit length (1/m), complex, one per state entry.</summary>
        Complex[] LinearRate { get; }
        /// <summary>Nonlinear rate dA/dz|_NL at position z (m from element start). Returns the peak of
        /// k0 * Re(Delta n) (1/m), used for the B-integral and step control.</summary>
        double Nonlinear(Complex[] state, double z, Complex[] rateOut);
        double AreaAt(double z);
    }

    /// <summary>Optional: a problem whose time-domain responses read signals, sampled once for the element (callbacks: on the calling thread,
    /// before any parallel loop). The CPU steppers copy the set's sampling notes and warnings into the step statistics.</summary>
    public interface ISampledSignals
    {
        Models.SignalSet SampledSignals { get; }
    }

    /// <summary>Optional: a problem that reports, after each <see cref="IPropagationProblem.Nonlinear"/> call, the ratio of the power-weighted
    /// mean index change over the pulse to its peak (for the pulse-averaged B-integral).</summary>
    public interface IMeanIndexChange
    {
        double LastMeanToPeak { get; }
    }

    /// <summary>Optional: a problem whose nonlinear rate is discontinuous at known positions (e.g. QPM domain walls).
    /// The adaptive stepper lands exactly on each breakpoint, so every step sees a smooth right-hand side.</summary>
    public interface IBreakpoints
    {
        /// <summary>The first breakpoint strictly after <paramref name="z"/> (m), or +infinity.</summary>
        double NextBreakpoint(double z);
    }

    /// <summary>Statistics of one nonlinear element's integration (reported per element).</summary>
    public sealed class StepStatistics
    {
        public string Method { get; set; }
        public int Accepted { get; set; }
        public int Rejected { get; set; }
        public double MinStepM { get; set; } = double.PositiveInfinity;
        public double MaxStepM { get; set; }
        public double BIntegralRad { get; set; }
        /// <summary>B-integral with the index change weighted by the power over the pulse at each step (sum_t P dn / sum_t P), on axis;
        /// NaN when the problem does not report it (then the executor estimates it). For an unchanged Gaussian pulse with an instantaneous
        /// Kerr response it is BIntegralRad / sqrt(2). The default is NaN ("not reported"): the managed CPU steppers set it to 0 when they
        /// start and accumulate it; a stepper that does not (the GPU device steppers) leaves NaN, and the executor then estimates it from the
        /// entry and exit pulse shapes. (A default of 0 made the GPU path report 0, which the executor took as a measured value.)</summary>
        public double BIntegralPulseAveragedRad { get; set; } = double.NaN;
        public string Representation { get; set; } = "envelope";
        public List<string> Notes { get; } = new List<string>();
        /// <summary>Warnings of the integration (without the element id; the executor adds it and puts them in the run's warnings).</summary>
        public List<string> Warnings { get; } = new List<string>();
        /// <summary>Optional (CPU steppers): positions (m, ascending, the last may be the element length) at which <see cref="OnSnapshot"/> is called with the
        /// propagated state (a copy; the lab-frame solution at that z, as RK4IP step ends are); the steppers end a step exactly on each position.</summary>
        public double[] SnapshotZ { get; set; }
        /// <summary>Called as (index into <see cref="SnapshotZ"/>, z, state copy).</summary>
        public Action<int, double, Complex[]> OnSnapshot { get; set; }
        /// <summary>Optional (CPU steppers): when set, the positions (m) of the accepted step ends are appended.</summary>
        public List<double> AcceptedZ { get; set; }
    }

    // ============================================================================== envelope problem

    /// <summary>
    /// Two-polarisation envelope NLSE in the co-moving frame (state = [Ax; Ay] spectra, sqrt(W) units):
    /// N_x = i k0 [ (dn_x + dn_user) A_x + n2 (1-fR)/3 A_y^2 A_x* / Aeff ] (x)(1 + Omega/omega0),
    /// dn_x = n2 [ (1-fR)(I_x + 2/3 I_y) + fR (h_R * I) ], the isotropic chi(3) vector coupling in the linear
    /// basis (XPM 2/3 plus the coherent term, so circular light correctly sees 2/3 of the linear SPM).
    /// When the input is purely x-polarised and the medium is isotropic, only Ax is propagated.
    /// </summary>
    public sealed class EnvelopeProblem : IPropagationProblem, IMeanIndexChange, ISampledSignals
    {
        public Models.SignalSet SampledSignals => _signals;
        /// <summary>Power-weighted mean over peak of the index change in the last <see cref="Nonlinear"/> call.</summary>
        public double LastMeanToPeak { get; private set; }
        private readonly FrequencyGrid _g;
        private readonly NonlinearMedium _m;
        private readonly IBeamModel _beam;
        private readonly Complex[] _ramanKernelFreq, _ramanAnisoFreq;
        private readonly double _k0;
        private readonly bool _scalar;
        private readonly double _tArrival0, _tauElement;
        private readonly string _id;
        private readonly double[] _tLab;
        /// <summary>The signals the extra responses read, callback signals sampled once here (Models/Signals.cs); null when none.</summary>
        private readonly Models.SignalSet _signals;
        /// <summary>Laegsgaard area weights w(omega) = [A_eff(omega0) / A_eff(omega)]^(1/4) per frequency bin, or null (constant area).</summary>
        private readonly double[] _areaW;
        /// <summary>With <see cref="NonlinearMedium.KerrSpectrum"/> and terms it does not act on: the chi(3) group (weighted by q) and the rest, as two
        /// problems whose rates add; null otherwise (the weight q is then part of <see cref="_areaW"/>).</summary>
        private readonly EnvelopeProblem _chi3, _rest;
        /// <summary>q(omega) of the n2 spectrum, checked against the pulse spectrum at the first evaluation; null without one.</summary>
        private readonly double[] _kerrQ;
        private bool _kerrQChecked;
        /// <summary>WP K8a: the spectral weight g(omega) of the rate per frequency bin (0 at omega &lt;= 0), or null.</summary>
        private readonly double[] _specW;
        /// <summary>WP P11: indices of the bins at absolute omega &lt;= 0, where the nonlinear drive is set to zero (the
        /// positive-frequency projection P+), or null when the grid has none. The real field has no light there: on a grid
        /// reaching zero frequency the envelope at omega &gt; 0 is the analytic signal, and with P+ the element propagates
        /// the positive-frequency equation, which keeps the energy (photon number with self-steepening) instead of
        /// losing what the drive puts below zero frequency.</summary>
        private readonly int[] _nonPositive;
        /// <summary>The bins at absolute omega &lt;= 0 that get no nonlinear drive (null: none on this grid).</summary>
        public IReadOnlyList<int> NonPositiveBins => _nonPositive;

        public int Length { get; }
        public double LengthM { get; }
        public Complex[] LinearRate { get; }
        public bool Scalar => _scalar;

        public EnvelopeProblem(FrequencyGrid grid, NonlinearMedium medium, IBeamModel beam, double lengthM,
            double[] phX, double[] ampX, double[] phY, double[] ampY, bool scalar, double tArrivalAtStart, double elementCarrierGroupDelay, string elementId)
        {
            if (scalar && medium.HasCubicAnisotropy) throw new InvalidOperationException("A cubic-anisotropic Kerr medium needs vector (x, y) propagation: the orthogonal wave (XPW) would be lost.");
            if (!scalar && Materials.RotationalRamanResponse.Unwrap(medium.Rotational) is Materials.RotationalRamanResponse vr && vr.VibrationalLineCount > 0)
                throw new InvalidOperationException("Element '" + elementId + "': the vibrational (Q-branch) Raman response of a gas is scalar: it is not defined for two polarisation components. Use a linearly polarised pulse (polarization linear, transverse.polarization \"scalar\") or switch it off (vibrationalRaman: false).");
            _g = grid; _m = medium; _beam = beam; LengthM = lengthM; _scalar = scalar; _id = elementId;
            _tArrival0 = tArrivalAtStart; _tauElement = elementCarrierGroupDelay;
            _k0 = grid.ReportOmega / PhysicalConstants.SpeedOfLightMPerS;   // the requested carrier: the pulse is built there, not at the snapped lattice centre
            int n = grid.N;
            Length = scalar ? n : 2 * n;
            LinearRate = new Complex[Length];
            for (int i = 0; i < n; i++)
            {
                LinearRate[i] = Rate(phX[i], ampX[i], lengthM);
                if (!scalar) LinearRate[n + i] = Rate((phY ?? phX)[i], (ampY ?? ampX)[i], lengthM);
            }
            if (medium.EffectiveRamanFraction > 0)
                (_ramanKernelFreq, _ramanAnisoFreq) = RamanKernels(medium.Raman, grid, !scalar);
            _tLab = new double[n];
            _signals = Models.SignalSet.ForResponses(medium.ExtraResponses, grid.Time, _tArrival0, _tArrival0 + _tauElement);
            _areaW = AreaWeights(medium.AreaRatio, grid.OmegaAbsolute);
            if (medium.HasKerrSpectrum)
            {
                if (medium.SpectralWeight != null) throw new InvalidOperationException("n2Spectrum does not combine with the spectral weight of a coating Kerr path");
                if (medium.HasUnweightedTerms)
                {
                    _chi3 = new EnvelopeProblem(grid, medium.WeightedGroup(), beam, lengthM, phX, ampX, phY, ampY, scalar, tArrivalAtStart, elementCarrierGroupDelay, elementId);
                    _rest = new EnvelopeProblem(grid, medium.UnweightedGroup(), beam, lengthM, phX, ampX, phY, ampY, scalar, tArrivalAtStart, elementCarrierGroupDelay, elementId);
                }
                else
                {
                    _kerrQ = medium.KerrSpectrumWeights(grid.OmegaAbsolute);
                    var w = (double[])_kerrQ.Clone();
                    if (_areaW != null) for (int i = 0; i < w.Length; i++) w[i] *= _areaW[i];
                    _areaW = w;
                }
            }
            _nonPositive = NonPositiveIndices(grid.OmegaAbsolute);
            _specW = SpectralWeights(medium, grid.OmegaAbsolute);
            // two polarisations (WP B1): the isotropic instantaneous Kerr term is multiplication by a Hermitian 2x2 matrix in time, so (G M + M G) / 2 stays
            // Hermitian; a Raman or cubic term would need its own weighted form
            if (_specW != null && !scalar && (medium.EffectiveRamanFraction > 0 || medium.HasCubicAnisotropy))
                throw new InvalidOperationException("a spectral weight of the Kerr term (a coating path) with two polarisations takes the isotropic instantaneous Kerr response only (no Raman, no cubic anisotropy)");
        }

        /// <summary>The spectral weight g(omega) per bin (0 at omega &lt;= 0), or null without one; rejects a medium the weight would be ambiguous for.</summary>
        internal static double[] SpectralWeights(NonlinearMedium medium, double[] omegaAbsolute)
        {
            if (medium.SpectralWeight == null) return null;
            if (medium.ExtraResponses.Count > 0 || medium.Rotational != null || medium.AreaRatio != null)
                throw new InvalidOperationException("a spectral weight of the nonlinear rate is defined for a Kerr (+ Raman) medium only (no extra, rotational or plasma responses and no frequency-dependent area)");
            var w = new double[omegaAbsolute.Length];
            for (int i = 0; i < w.Length; i++)
            {
                double v = omegaAbsolute[i] > 0 ? medium.SpectralWeight(omegaAbsolute[i]) : 0;
                if (double.IsNaN(v) || double.IsInfinity(v)) throw new InvalidOperationException("the spectral weight of the nonlinear rate must be finite; got " + v + " at omega = " + omegaAbsolute[i] + " rad/s");
                w[i] = v;
            }
            return w;
        }

        /// <summary>The indices with omega &lt;= 0, or null when there are none.</summary>
        internal static int[] NonPositiveIndices(double[] omegaAbsolute)
        {
            var l = new List<int>();
            for (int i = 0; i < omegaAbsolute.Length; i++) if (omegaAbsolute[i] <= 0) l.Add(i);
            return l.Count > 0 ? l.ToArray() : null;
        }

        /// <summary>P+: no nonlinear drive at omega &lt;= 0 (both polarisations).</summary>
        private void ProjectPositive(Complex[] rate)
        {
            if (_nonPositive == null) return;
            int n = _g.N;
            foreach (int i in _nonPositive) { rate[i] = Complex.Zero; if (!_scalar) rate[n + i] = Complex.Zero; }
        }

        /// <summary>The Laegsgaard weights [A_eff(omega0) / A_eff(omega)]^(1/4) at the given absolute frequencies, or null for a constant area.</summary>
        internal static double[] AreaWeights(Func<double, double> ratio, double[] omegaAbsolute)
        {
            if (ratio == null) return null;
            var w = new double[omegaAbsolute.Length];
            for (int i = 0; i < w.Length; i++)
            {
                double r = ratio(omegaAbsolute[i]);
                if (!(r > 0) || double.IsInfinity(r)) throw new InvalidOperationException("the effective-area ratio A_eff(omega) / A_eff(omega0) must be positive and finite; got " + r + " at omega = " + omegaAbsolute[i] + " rad/s");
                w[i] = Math.Pow(r, -0.25);
            }
            return w;
        }

        /// <summary>The self-steepening factor at absolute frequency w: w / w_ref, or 1 + tau (w - w_ref) with a user-set shock time tau.</summary>
        internal static double SteepeningFactor(double w, double wRef, double shockTimeS)
            => double.IsNaN(shockTimeS) ? w / wRef : 1.0 + shockTimeS * (w - wRef);

        /// <summary>The Raman kernel (unit sum on the grid) in the frequency domain, and -- for two polarisations and a
        /// response with a polarisation structure -- its anisotropic part h_b on the same normalisation (else null).</summary>
        internal static (Complex[] Total, Complex[] Aniso) RamanKernels(IDelayedResponse r, FrequencyGrid grid, bool vector)
        {
            int n = grid.N;
            var raw = SampledResponse(r.Evaluate, grid);
            double s = 0; for (int i = 0; i < n; i++) s += raw[i];
            s *= grid.DTime;
            double scale = s > 0 && Math.Abs(s - 1) > 1e-12 ? 1 / s : 1;
            var hc = new Complex[n];
            for (int i = 0; i < n; i++) hc[i] = raw[i] * scale;
            var total = SpectralTransform.TimeToFreq(hc);
            Complex[] aniso = null;
            if (vector && r is IVectorDelayedResponse v && v.AnisotropicFraction > 0)
            {
                var hb = SampledResponse(v.EvaluateAnisotropic, grid);
                var bc = new Complex[n];
                for (int i = 0; i < n; i++) bc[i] = hb[i] * scale;
                aniso = SpectralTransform.TimeToFreq(bc);
            }
            return (total, aniso);
        }

        /// <summary>
        /// Vector Raman index changes (Hellwarth; Lin &amp; Agrawal 2004): with h = h_a + h_b,
        /// dn_x = fR [h_a * I + h_b * I_x], dn_y = fR [h_a * I + h_b * I_y], and a coupling dn_xy = fR h_b * Re(A_x A_y^*)
        /// acting as dn_xy A_y on x and dn_xy A_x on y (all in units of n2 x intensity).
        /// </summary>
        internal static void VectorRaman(double[] ix, double[] iy, double[] it, double[] rxy, Complex[] total, Complex[] aniso, double dt,
            out double[] rx, out double[] ry, out double[] rcross)
        {
            int n = it.Length;
            var all = Convolution.CircularConvolveWithKernelFreq(it, total, dt);
            var allB = Convolution.CircularConvolveWithKernelFreq(it, aniso, dt);
            var bx = Convolution.CircularConvolveWithKernelFreq(ix, aniso, dt);
            var by = Convolution.CircularConvolveWithKernelFreq(iy, aniso, dt);
            rcross = Convolution.CircularConvolveWithKernelFreq(rxy, aniso, dt);
            rx = new double[n]; ry = new double[n];
            for (int i = 0; i < n; i++) { double iso = all[i] - allB[i]; rx[i] = iso + bx[i]; ry[i] = iso + by[i]; }
        }

        /// <summary>The largest nonlinear index change seen by the pulse, from the power-weighted effective index
        /// Re(sum_c A_c^* N_c / (i k0)) / sum_c |A_c|^2 (N_c: the nonlinear rate of component c): every coupling term
        /// is included, so circular light gives 2/3 of the linear value, as it should.</summary>
        internal static double PeakIndexChange(Complex[] ax, Complex[] ay, Complex[] nx, Complex[] ny, double k0) => PeakIndexChange(ax, ay, nx, ny, k0, out _);

        /// <summary>As <see cref="PeakIndexChange(Complex[], Complex[], Complex[], Complex[], double)"/>, also giving the power-weighted mean
        /// index change sum P |dn| / sum P over the same samples.</summary>
        internal static double PeakIndexChange(Complex[] ax, Complex[] ay, Complex[] nx, Complex[] ny, double k0, out double mean)
        {
            int n = ax.Length; double pmax = 0; mean = 0;
            for (int i = 0; i < n; i++) { double p = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + (ay != null ? ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary : 0); if (p > pmax) pmax = p; }
            if (!(pmax > 0)) return 0;
            double peak = 0, sp = 0, spd = 0;
            for (int i = 0; i < n; i++)
            {
                double p = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + (ay != null ? ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary : 0);
                if (p < 1e-6 * pmax) continue;
                var s = Complex.Conjugate(ax[i]) * nx[i];
                if (ay != null && ny != null) s += Complex.Conjugate(ay[i]) * ny[i];
                double dn = Math.Abs(s.Imaginary / (k0 * p));   // Re(s / i) = Im(s)
                if (dn > peak) peak = dn;
                sp += p; spd += p * dn;
            }
            mean = sp > 0 ? spd / sp : 0;
            return peak;
        }

        /// <summary>Finest sub-step (s) at which a delayed response is evaluated before it is sampled on a coarser grid.</summary>
        internal const double ResponseSubStepS = 0.5e-15;

        /// <summary>
        /// The response h(t) on the grid's time samples, band-limited to the grid. A grid coarser than the response's
        /// oscillation (dt of 5-25 fs for a 100 fs - 1 ps pulse, against the 12 fs / 13 THz period of the silica Raman
        /// response) aliases the sampled kernel: its spectrum is not H(w) near w = 0, and the Raman shift, which follows
        /// the slope of Im H there, came out 3 % too fast at dt = 6.5 fs and 43 % at dt = 23.5 fs (soliton self-frequency
        /// shift against Gordon, Opt. Lett. 11, 662 (1986);). So for dt above the sub-step, h is
        /// evaluated on a grid M times finer, its spectrum cut at the coarse grid's Nyquist frequency and every M-th sample
        /// kept: the kernel's discrete spectrum is then H(w) itself at every frequency of the grid. Fine grids are unchanged.
        /// </summary>
        internal static double[] SampledResponse(Func<double[], double[]> evaluate, FrequencyGrid grid)
        {
            int n = grid.N; double dt = grid.DTime;
            int m = (int)Math.Ceiling(dt / ResponseSubStepS - 1e-9);
            while (m > 1 && (long)n * m > (1L << 23)) m--;
            if (m <= 1) return evaluate(grid.Time);
            int nf = n * m; double df = dt / m, t0 = grid.Time[0];
            var tf = new double[nf];
            for (int j = 0; j < nf; j++) tf[j] = t0 + j * df;
            var hf = evaluate(tf);
            var c = new Complex[nf];
            for (int j = 0; j < nf; j++) c[j] = hf[j];
            var spec = UltrafastEngine.Numerics.ComplexFft.Forward(c);
            // keep |k| < n/2 (the coarse grid's band); +n/2 and -n/2 fold onto the same coarse bin: half each
            int half = n / 2;
            for (int k = half + 1; k < nf - half; k++) spec[k] = Complex.Zero;
            if (n % 2 == 0) { spec[half] *= 0.5; spec[nf - half] *= 0.5; }
            var lp = UltrafastEngine.Numerics.ComplexFft.Inverse(spec);
            var h = new double[n];
            for (int i = 0; i < n; i++) h[i] = lp[i * m].Real;
            return h;
        }

        /// <summary>The sampled Raman kernel scaled to unit sum on the grid, so the delayed fraction is exactly fR
        /// whatever the time step (an analytic normalisation is off by a few % when dt is not much smaller than the oscillation period).</summary>
        internal static double[] NormalizedKernel(double[] h, double dt)
        {
            double s = 0; for (int i = 0; i < h.Length; i++) s += h[i];
            s *= dt;
            if (s > 0 && Math.Abs(s - 1) > 1e-12) for (int i = 0; i < h.Length; i++) h[i] /= s;
            return h;
        }

        /// <summary>A delayed response on the grid's time samples as every propagation path uses it: band-limited to the grid
        /// (<see cref="SampledResponse"/>) and scaled to unit sum (<see cref="NormalizedKernel"/>). The carrier-resolved path
        /// uses it directly; <see cref="RamanKernels"/> does the same for the envelope paths (1-D and transverse) and their
        /// anisotropic part.</summary>
        internal static double[] ResponseKernel(IDelayedResponse r, FrequencyGrid grid) => NormalizedKernel(SampledResponse(r.Evaluate, grid), grid.DTime);

        internal static Complex Rate(double phase, double amp, double lengthM)
        {
            double la = amp > 1e-300 ? Math.Log(amp) : -690.0;
            return new Complex(la / lengthM, phase / lengthM);
        }

        public double AreaAt(double z) => _beam.EffectiveArea(Math.Max(0, Math.Min(LengthM, z)));

        private IReadOnlyList<ITimeDomainResponse> _labResponses;
        /// <summary>True when an extra response depends on lab time: it turns along the element (<see cref="LabModulationStepCap"/>).</summary>
        public bool HasLabModulation => LabModulation.Enabled && (_labResponses ??= LabModulation.Of(_m.ExtraResponses)).Count > 0 && LengthM > 0 && _tauElement > 0;

        /// <summary>The smallest lab-modulation cap given to the steps by <see cref="WithLabModulationCap"/> (m; infinity: none), and the first.</summary>
        public double LabCapLeastM { get; private set; } = double.PositiveInfinity;
        public double LabCapEntranceM { get; private set; } = double.NaN;

        /// <summary><paramref name="st"/> with <see cref="LabModulationStepCap"/> as its state step cap (adaptive method, lab-time responses;
        /// unchanged otherwise), evaluated every <paramref name="every"/> accepted steps; the caps given are kept in <see cref="LabCapLeastM"/>.</summary>
        public StepperSettings WithLabModulationCap(StepperSettings st, int every = 1)
        {
            if (!HasLabModulation || string.Equals(st.Method, "rk4ip", StringComparison.OrdinalIgnoreCase) || string.Equals(st.Method, "fixed", StringComparison.OrdinalIgnoreCase)) return st;
            double tol = st.Tolerance;
            return st.WithStateStepCap((s, r, z, fraction) =>
            {
                double c = LabModulationStepCap(s, z, tol * fraction);
                if (fraction < 1) { if (double.IsNaN(LabCapEntranceM)) LabCapEntranceM = c; LabCapLeastM = Math.Min(LabCapLeastM, c); }
                return c;
            }, every);
        }

        /// <summary>The longest adaptive step whose Simpson error on the lab-time responses at <paramref name="state"/>, position
        /// <paramref name="z"/>, is within <paramref name="tolerance"/> (Physics/LabModulationStepCap.cs); infinity without such responses.</summary>
        public double LabModulationStepCap(Complex[] state, double z, double tolerance)
        {
            if (!HasLabModulation) return double.PositiveInfinity;
            return _labCache.Cap(state, z, Prepare, tolerance, LengthM);
            LabModulation.Prepared Prepare()
            {
                int n = _g.N;
                double aeff = AreaAt(z);
                var ax = SpectralTransform.FreqToTime(state.Take(n).ToArray());
                var ay = _scalar ? null : SpectralTransform.FreqToTime(state.Skip(n).Take(n).ToArray());
                var ix = new double[n]; var iy = new double[n]; var it = new double[n]; var tl = new double[n];
                double tArr = _tArrival0 + _tauElement * (z / LengthM);
                for (int i = 0; i < n; i++)
                {
                    ix[i] = (ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary) / aeff;
                    if (ay != null) iy[i] = (ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary) / aeff;
                    it[i] = ix[i] + iy[i];
                    tl[i] = _g.Time[i] + tArr;
                }
                // the responses at this state with the lab time shifted by s (s): how they read further along the step (z + s / g)
                Complex[] Dn(double sh)
                {
                    var tls = new double[n];
                    for (int i = 0; i < n; i++) tls[i] = tl[i] + sh;
                    var ctx = new ResponseContext
                    {
                        T = _g.Time, TArrival = tArr + sh, TLab = tls, Z = z + sh * LengthM / _tauElement, ElementLength = LengthM, Intensity = it, IntensityX = ix, IntensityY = iy,
                        InstantIntensity = it, Field = null, Omega0 = _g.ReportOmega, CarrierResolved = false, EffectiveAreaM2 = aeff, ElementId = _id, Signals = _signals
                    };
                    var d = new Complex[n]; var re = new double[n]; var im = new double[n];
                    foreach (var r in _labResponses)
                    {
                        Array.Clear(re, 0, n); Array.Clear(im, 0, n);
                        r.Evaluate(ctx, re, im);
                        for (int i = 0; i < n; i++) d[i] += new Complex(re[i], im[i]);
                    }
                    return d;
                }
                // the drive is i k0 S(omega) F[dn A] with S = omega / omega0 (self-steepening) or 1, or i (omega / c) F[dn A] for a time-varying
                // index: at most max(omega, omega0) / c per bin, times the area weight; none at omega <= 0 (the positive-frequency projection)
                var w = new double[n];
                for (int i = 0; i < n; i++)
                {
                    double om = _g.OmegaAbsolute[i];
                    w[i] = om > 0 ? Math.Max(om, _g.ReportOmega) / PhysicalConstants.SpeedOfLightMPerS * (_areaW != null ? _areaW[i] * _areaW[i] : 1) : 0;
                }
                return new LabModulation.Prepared(Dn, ay != null ? new[] { ax, ay } : new[] { ax }, w, _g.DTime, _tauElement / LengthM);
            }
        }
        private readonly LabModulation.Cache _labCache = new LabModulation.Cache();

        /// <summary>Per-thread work arrays of the fast path (the problem object may be shared by parallel runs).</summary>
        private sealed class Work
        {
            public int N;
            public Complex[] Ax, Ay, C, Nx, Ny;
            public double[] Ix, Iy, It, Rxy, Ram, RamX, RamY, RamXY, AllB;
            public Work(int n)
            {
                N = n; Ax = new Complex[n]; Ay = new Complex[n]; C = new Complex[n]; Nx = new Complex[n]; Ny = new Complex[n];
                Ix = new double[n]; Iy = new double[n]; It = new double[n]; Rxy = new double[n]; Ram = new double[n];
                RamX = new double[n]; RamY = new double[n]; RamXY = new double[n]; AllB = new double[n];
            }
        }
        [ThreadStatic] private static Work _work;

        /// <summary>Kerr + Raman + self-steepening without user responses or rotational Raman: the same arithmetic as the
        /// general path, in place on reused arrays (no allocation per evaluation; large arrays would otherwise go to the
        /// large-object heap at every stage).</summary>
        public bool FastPath => UseFastPath && _m.Rotational == null && _m.ExtraResponses.Count == 0;

        /// <summary>Process-wide switch for the in-place fast path (tests compare it with the general path).</summary>
        public static bool UseFastPath = true;

        /// <summary>The device reason of a medium with an n2 spectrum and terms the spectrum does not act on (two weighted problems on the CPU;
        /// a spectrum on the chi(3) group alone runs on a device).</summary>
        internal const string KerrSpectrumDeviceReason = "n2Spectrum together with responses it does not act on (n4, n6, user or plasma responses)";

        /// <summary>Why <see cref="DeviceSpec"/> returns null (null when it does not).</summary>
        public string DeviceUnsupportedReason
        {
            get
            {
                if (_chi3 != null) return KerrSpectrumDeviceReason;
                if (_specW != null && (!_scalar || _m.EffectiveRamanFraction > 0 || _m.HasCubicAnisotropy)) return "a frequency-dependent Kerr coefficient (coating) with two polarisations or a Raman response";
                if (_m.Rotational != null && (_m.Rotational as IPaddedKernelResponse)?.PaddedKernelSpectrum(_g.N, _g.DTime) == null) return "a rotational response without a padded kernel";
                if (_m.ExtraResponses.OfType<PlasmaResponse>().Count() > 1) return "more than one plasma response";
                var plasmaWhy = _m.ExtraResponses.OfType<PlasmaResponse>().Select(p => p.DeviceReason).FirstOrDefault(x => x != null);
                if (plasmaWhy != null) return plasmaWhy;
                var others = _m.ExtraResponses.Where(r => !(r is PlasmaResponse)).ToList();
                if (others.Count != 0 && DeviceResponses.Build(others, out var why) == null) return why;
                return null;
            }
        }

        /// <summary>The data a device back-end (GPU) needs to evaluate this problem's nonlinear operator itself; null when
        /// the problem uses features only the CPU path implements (<see cref="DeviceUnsupportedReason"/>: callbacks, frequency-resolved
        /// responses, a rotational response without a padded kernel).</summary>
        public EnvelopeDeviceSpec DeviceSpec()
        {
            if (_chi3 != null) return null;
            if (_specW != null && (!_scalar || _m.EffectiveRamanFraction > 0 || _m.HasCubicAnisotropy)) return null;
            Complex[] rot = null;
            if (_m.Rotational != null)
            {
                rot = (_m.Rotational as IPaddedKernelResponse)?.PaddedKernelSpectrum(_g.N, _g.DTime);
                if (rot == null) return null;
            }
            DeviceResponseCode user = null;
            var plasmas = _m.ExtraResponses.OfType<PlasmaResponse>().ToList();
            if (plasmas.Count > 1 || plasmas.Any(p => p.DeviceReason != null)) return null;
            var others = _m.ExtraResponses.Where(r => !(r is PlasmaResponse)).ToList();
            if (others.Count != 0) { user = DeviceResponses.Build(others, out _); if (user == null) return null; }
            var plasma = plasmas.Count == 1 ? plasmas[0].DeviceForm(_g.ReportOmega, _g.OmegaAbsolute) : null;
            bool kerr = !_m.ReplaceKerr && _m.N2 != 0;
            return new EnvelopeDeviceSpec
            {
                RotationalKernelFreq = rot,
                Responses = user, Plasma = plasma, Time = _g.Time, TArrivalAtStart = _tArrival0, ElementCarrierGroupDelay = _tauElement, ResponseOmega0 = _g.ReportOmega,   // the carrier of _k0 (the device kernels pair them)
                N = _g.N, Scalar = _scalar, K0 = _k0, N2 = kerr ? _m.N2 : 0, RamanFraction = kerr ? _m.EffectiveRamanFraction : 0,
                RamanKernelFreq = kerr && _m.EffectiveRamanFraction > 0 ? _ramanKernelFreq : null,
                RamanAnisoFreq = kerr && _m.EffectiveRamanFraction > 0 && !_scalar ? _ramanAnisoFreq : null,
                SelfSteepening = _m.EnableSelfSteepening, OmegaOffset = _g.OmegaOffsetFromReport(),
                OmegaCenter = double.IsNaN(_m.ShockTimeS) ? _g.ReportOmega : 1.0 / _m.ShockTimeS,   // the device factor is 1 + OmegaOffset / OmegaCenter
                DTime = _g.DTime, LinearRate = LinearRate, LengthM = LengthM, AreaAt = AreaAt,
                N4 = _m.ReplaceKerr ? 0 : _m.N4, N6 = _m.ReplaceKerr ? 0 : _m.N6,
                KerrSaturationIntensityWPerM2 = _m.HasHigherOrderKerr ? _m.KerrSaturationIntensityWPerM2 : double.NaN,
                AreaWeight = _areaW == null ? null : (double[])_areaW.Clone(), CheckInitialState = CheckInitialState, EntryPeakIntensityWPerM2 = EntryPeakIntensity,
                PositiveMask = PositiveMask(), KerrWeight = _specW == null ? null : (double[])_specW.Clone(),
                CubicAnisotropy = _m.HasCubicAnisotropy && !_scalar ? _m.KerrAnisotropy : 0.0, CubicAxes = _m.HasCubicAnisotropy && !_scalar ? FlatAxes(_m.CubicAxes) : null
            };
        }

        /// <summary>The n2-spectrum sign check of the first CPU evaluation, for a device (which does not call <see cref="Nonlinear"/>).</summary>
        private void CheckInitialState(Complex[] state)
        {
            if (_kerrQ == null || _kerrQChecked) return;
            NonlinearMedium.CheckKerrSpectrumSupport(_kerrQ, _g.OmegaAbsolute, BinEnergy(state, _g.N)); _kerrQChecked = true;
        }

        /// <summary>The peak of |A|^2 / A_eff (W/m^2) of a state (centred spectra, weighted as the operator weights it): the scale a
        /// single-precision device kernel divides the intensity by before squaring and cubing it (float overflows at I^3 above 7e12 W/m^2).</summary>
        private double EntryPeakIntensity(Complex[] state)
        {
            int n = _g.N;
            var sum = new double[n];
            for (int off = 0; off < state.Length; off += n)
            {
                var a = new Complex[n]; Array.Copy(state, off, a, 0, n);
                if (_areaW != null) for (int i = 0; i < n; i++) a[i] *= _areaW[i];
                SpectralTransform.FreqToTimeInPlace(a);
                for (int i = 0; i < n; i++) sum[i] += a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary;
            }
            return sum.Max() / AreaAt(0);
        }

        /// <summary>The cubic axes [axis, 0/1] as a flat array (ux0, uy0, ux1, uy1, ux2, uy2) for a device.</summary>
        internal static double[] FlatAxes(double[,] u) => new[] { u[0, 0], u[0, 1], u[1, 0], u[1, 1], u[2, 0], u[2, 1] };

        /// <summary>1 at omega &gt; 0, 0 at omega &lt;= 0 (centred order), or null when the grid has no bin at omega &lt;= 0.</summary>
        private double[] PositiveMask()
        {
            if (_nonPositive == null) return null;
            var m = Enumerable.Repeat(1.0, _g.N).ToArray();
            foreach (int i in _nonPositive) m[i] = 0;
            return m;
        }

        private static void ConvolveInPlace(double[] signal, Complex[] kFreq, double dt, Complex[] c, double[] result)
        {
            int n = signal.Length;
            for (int i = 0; i < n; i++) c[i] = signal[i];
            SpectralTransform.TimeToFreqInPlace(c);
            for (int i = 0; i < n; i++) c[i] = c[i] * kFreq[i];
            SpectralTransform.FreqToTimeInPlace(c);
            for (int i = 0; i < n; i++) result[i] = c[i].Real * dt;
        }

        private double NonlinearFast(Complex[] state, double z, Complex[] rate)
        {
            int n = _g.N;
            var w = _work;
            if (w == null || w.N != n) _work = w = new Work(n);
            double aeff = AreaAt(z);
            var ax = w.Ax; var ay = _scalar ? null : w.Ay;
            Array.Copy(state, 0, ax, 0, n);
            if (_areaW != null) for (int i = 0; i < n; i++) ax[i] *= _areaW[i];   // the pseudo-field C = [A_eff(w0)/A_eff(w)]^(1/4) A
            SpectralTransform.FreqToTimeInPlace(ax);
            if (!_scalar)
            {
                Array.Copy(state, n, ay, 0, n);
                if (_areaW != null) for (int i = 0; i < n; i++) ay[i] *= _areaW[i];
                SpectralTransform.FreqToTimeInPlace(ay);
            }
            var ix = w.Ix; var iy = w.Iy; var it = w.It;
            for (int i = 0; i < n; i++)
            {
                ix[i] = (ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary) / aeff;
                iy[i] = _scalar ? 0 : (ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary) / aeff;
                it[i] = ix[i] + iy[i];
            }
            double fR = _m.EffectiveRamanFraction;
            bool kerr = _m.HasKerrTerm, higher = kerr && (_m.N4 != 0 || _m.N6 != 0);
            bool vecRaman = false;
            if (kerr && fR > 0)
            {
                if (!_scalar && _ramanAnisoFreq != null)
                {
                    vecRaman = true;
                    for (int i = 0; i < n; i++) w.Rxy[i] = (ax[i] * Complex.Conjugate(ay[i])).Real / aeff;
                    ConvolveInPlace(it, _ramanKernelFreq, _g.DTime, w.C, w.Ram);
                    ConvolveInPlace(it, _ramanAnisoFreq, _g.DTime, w.C, w.AllB);
                    ConvolveInPlace(ix, _ramanAnisoFreq, _g.DTime, w.C, w.RamX);
                    ConvolveInPlace(iy, _ramanAnisoFreq, _g.DTime, w.C, w.RamY);
                    ConvolveInPlace(w.Rxy, _ramanAnisoFreq, _g.DTime, w.C, w.RamXY);
                    for (int i = 0; i < n; i++) { double iso = w.Ram[i] - w.AllB[i]; w.RamX[i] = iso + w.RamX[i]; w.RamY[i] = iso + w.RamY[i]; }
                }
                else ConvolveInPlace(it, _ramanKernelFreq, _g.DTime, w.C, w.Ram);
            }
            var nx = w.Nx; var ny = _scalar ? null : w.Ny;
            double[] dnX = _specW != null && _scalar ? new double[n] : null, dnY = null;   // the weighted scalar form needs dn per bin; the vector form (WeightedHalfVector) rebuilds M from the fields
            bool cubic = kerr && _m.HasCubicAnisotropy && !_scalar;
            double elec = (1 - fR) * (1 - (_m.HasCubicAnisotropy ? _m.KerrAnisotropy : 0.0));   // isotropic share of the electronic Kerr response
            double cc = kerr ? _m.N2 * elec / (3.0 * aeff) : 0.0;
            for (int i = 0; i < n; i++)
            {
                double dnx = 0, dny = 0;
                if (kerr)
                {
                    double rx = fR > 0 ? fR * (vecRaman ? w.RamX[i] : w.Ram[i]) : 0.0;
                    double ry = fR > 0 ? fR * (vecRaman ? w.RamY[i] : w.Ram[i]) : 0.0;
                    double s = _m.KerrSaturation(it[i]);
                    dnx = _m.N2 * (elec * s * (ix[i] + 2.0 / 3.0 * iy[i]) + rx);
                    dny = _m.N2 * (elec * s * (iy[i] + 2.0 / 3.0 * ix[i]) + ry);
                    if (higher && _scalar) dnx += it[i] * it[i] * (_m.N4 + _m.N6 * it[i]);
                }
                if (dnX != null) { dnX[i] = dnx; if (dnY != null) dnY[i] = dny; }
                nx[i] = Complex.ImaginaryOne * _k0 * new Complex(dnx, 0) * ax[i];
                if (!_scalar)
                {
                    ny[i] = Complex.ImaginaryOne * _k0 * new Complex(dny, 0) * ay[i];
                    if (cc != 0)
                    {
                        double s = _m.KerrSaturation(it[i]);
                        nx[i] += Complex.ImaginaryOne * _k0 * cc * s * ay[i] * ay[i] * Complex.Conjugate(ax[i]);
                        ny[i] += Complex.ImaginaryOne * _k0 * cc * s * ax[i] * ax[i] * Complex.Conjugate(ay[i]);
                    }
                    if (higher) AddHigherOrder(_k0, _m.N4, _m.N6, it[i], (ax[i] * ax[i] + ay[i] * ay[i]) / aeff, ax[i], ay[i], ref nx[i], ref ny[i]);
                    if (vecRaman) { double d = _m.N2 * fR * w.RamXY[i]; nx[i] += Complex.ImaginaryOne * _k0 * d * ay[i]; ny[i] += Complex.ImaginaryOne * _k0 * d * ax[i]; }
                    if (cubic) AddCubic(ax[i], ay[i], aeff, (1 - fR) * _m.KerrSaturation(it[i]), ref nx[i], ref ny[i]);
                }
            }
            double peak = PeakIndexChange(ax, ay, nx, ny, _k0, out double meanDn);
            LastMeanToPeak = peak > 0 ? meanDn / peak : 0;
            Complex[] hx = null, hy = null;
            if (_specW != null) (hx, hy) = _scalar ? WeightedHalf(state, ax, ay, dnX, dnY, nx, ny) : WeightedHalfVector(state, ax, ay, ix, iy, aeff, nx, ny);
            SpectralTransform.TimeToFreqInPlace(nx);
            if (!_scalar) SpectralTransform.TimeToFreqInPlace(ny);
            if (_specW != null)
                for (int i = 0; i < n; i++)
                {
                    nx[i] = _specW[i] * nx[i] + hx[i];
                    if (ny != null) ny[i] = _specW[i] * ny[i] + hy[i];
                }
            if (_m.EnableSelfSteepening || _areaW != null)
                for (int i = 0; i < n; i++)
                {
                    double f = _m.EnableSelfSteepening ? SteepeningFactor(_g.OmegaAbsolute[i], _g.ReportOmega, _m.ShockTimeS) : 1.0;
                    if (_areaW != null) f *= _areaW[i];
                    nx[i] *= f;
                    if (ny != null) ny[i] *= f;
                }
            Array.Copy(nx, 0, rate, 0, n);
            if (!_scalar) Array.Copy(ny, 0, rate, n, n);
            ProjectPositive(rate);
            return _k0 * peak;
        }

        /// <summary>
        /// WP K8a, the Hermitian weighted Kerr term (G M + M G) / 2: the index part i k0 dn a of the time-domain rate <paramref name="nx"/> is halved in place
        /// (it is then transformed and multiplied by g by the caller, which keeps the coherent and cubic terms whole under g), and the returned spectra are
        /// (1/2) F[i k0 dn F^-1[g A]] per polarisation.
        /// </summary>
        private (Complex[] hx, Complex[] hy) WeightedHalf(Complex[] state, Complex[] ax, Complex[] ay, double[] dnX, double[] dnY, Complex[] nx, Complex[] ny)
        {
            int n = _g.N;
            Complex[] Half(int off, Complex[] a, double[] dn, Complex[] r)
            {
                var b = new Complex[n];
                for (int i = 0; i < n; i++) b[i] = _specW[i] * state[off + i];
                SpectralTransform.FreqToTimeInPlace(b);
                for (int i = 0; i < n; i++)
                {
                    var d = Complex.ImaginaryOne * (0.5 * _k0 * dn[i]);
                    r[i] -= d * a[i];   // half of i k0 dn a stays in the rate, under g
                    b[i] = d * b[i];
                }
                SpectralTransform.TimeToFreqInPlace(b);
                return b;
            }
            var hx = Half(0, ax, dnX, nx);
            var hy = _scalar ? null : Half(n, ay, dnY, ny);
            return (hx, hy);
        }

        /// <summary>
        /// WP B1, the Hermitian weighted Kerr term (G M + M G) / 2 with two polarisations (isotropic instantaneous Kerr, no Raman, no cubic term): the whole
        /// time-domain rate i k0 M A in <paramref name="nx"/>, <paramref name="ny"/> is halved in place (the caller transforms it and multiplies by g), and the
        /// returned spectra are (1/2) F[i k0 M F^-1[g A]]. M is the Hermitian matrix n2 [I 1 - (S3 / 3) sigma_y] / A_eff, I = |Ax|^2 + |Ay|^2,
        /// S3 = 2 Im(Ax* Ay) (here the opposite sign of the Stokes s3 the engine reports, PulseMetrics: 2 Im(Ax Ay*)): M A = n2 [(|Ax|^2 + 2/3 |Ay|^2) Ax + 1/3 Ay^2 Ax*] / A_eff, the core vector Kerr term (in the circular basis M is diagonal,
        /// n2 (2/3)(|A+-|^2 + 2 |A-+|^2) / A_eff; Boyd, Nonlinear Optics, sec. 4.2). g is the same for both components, so the energy is conserved exactly.
        /// <paramref name="ix"/>, <paramref name="iy"/> are the intensities |A|^2 / <paramref name="aeff"/>.
        /// </summary>
        private (Complex[] hx, Complex[] hy) WeightedHalfVector(Complex[] state, Complex[] ax, Complex[] ay, double[] ix, double[] iy, double aeff, Complex[] nx, Complex[] ny)
        {
            int n = _g.N;
            var bx = new Complex[n]; var by = new Complex[n];
            for (int i = 0; i < n; i++) { bx[i] = _specW[i] * state[i]; by[i] = _specW[i] * state[n + i]; }
            SpectralTransform.FreqToTimeInPlace(bx); SpectralTransform.FreqToTimeInPlace(by);
            for (int i = 0; i < n; i++)
            {
                nx[i] *= 0.5; ny[i] *= 0.5;
                double it = ix[i] + iy[i];
                double s3 = 2 * (Complex.Conjugate(ax[i]) * ay[i]).Imaginary / (3 * aeff);   // S3 / (3 A_eff)
                double k = _m.ReplaceKerr ? 0 : 0.5 * _k0 * _m.N2;
                var x = bx[i]; var y = by[i];
                bx[i] = Complex.ImaginaryOne * k * (it * x + Complex.ImaginaryOne * s3 * y);
                by[i] = Complex.ImaginaryOne * k * (it * y - Complex.ImaginaryOne * s3 * x);
            }
            SpectralTransform.TimeToFreqInPlace(bx); SpectralTransform.TimeToFreqInPlace(by);
            return (bx, by);
        }

        /// <summary>The cubic-anisotropy term of the Kerr response: dA_x,y += i k0 n2 sigma electronic sum_a u_a,x|y |u_a.A|^2 (u_a.A) / A_eff, with u_a the
        /// transverse components of the cubic axes [100], [010], [001] (the delta_ijkl part of chi(3) of an m3m crystal; the isotropic part is
        /// scaled by 1 - sigma elsewhere, so that n2 is the index change for light polarised along [100]).</summary>
        private void AddCubic(Complex axi, Complex ayi, double aeff, double electronicShare, ref Complex nxi, ref Complex nyi)
            => AddCubicTerm(_k0 * _m.N2 * electronicShare * _m.KerrAnisotropy / aeff, _m.CubicAxes, axi, ayi, ref nxi, ref nyi);

        /// <summary>dA_x,y += i k0 (alpha A_x,y + beta A_x,y*) of <see cref="NonlinearMedium.HigherOrderKerrCoefficients"/> at one sample: i the
        /// intensity (W/m^2), p = (A.A) on the same normalisation. Shared by the 1-D and the spatial problems.</summary>
        internal static void AddHigherOrder(double k0, double n4, double n6, double i, Complex p, Complex axi, Complex ayi, ref Complex nxi, ref Complex nyi)
        {
            NonlinearMedium.HigherOrderKerrCoefficients(n4, n6, i, p, out double alpha, out Complex beta);
            var ik = Complex.ImaginaryOne * k0;
            nxi += ik * (alpha * axi + beta * Complex.Conjugate(axi));
            nyi += ik * (alpha * ayi + beta * Complex.Conjugate(ayi));
        }

        /// <summary>dA_x,y += i k sum_a u_a,x|y |u_a.A|^2 (u_a.A) at one sample. Shared by the 1-D problem (A in sqrt(W),
        /// k = k0 n2 (1 - fR) sigma / A_eff in 1/(m W)) and the spatial problem (E in sqrt(W/m^2), k = k0 n2 s (1 - fR) sigma in m/W,
        /// s the local n2 scale).</summary>
        internal static void AddCubicTerm(double k, double[,] u, Complex axi, Complex ayi, ref Complex nxi, ref Complex nyi)
        {
            for (int a = 0; a < 3; a++)
            {
                double ux = u[a, 0], uy = u[a, 1];
                Complex ca = ux * axi + uy * ayi;
                Complex t = Complex.ImaginaryOne * (k * (ca.Real * ca.Real + ca.Imaginary * ca.Imaginary)) * ca;
                nxi += ux * t; nyi += uy * t;
            }
        }

        /// <summary>The energy per frequency bin of the states (both polarisations), for the n2-spectrum sign check.</summary>
        internal static double[] BinEnergy(Complex[] state, int n)
        {
            var e = new double[n];
            for (int i = 0; i < state.Length; i++) e[i % n] += state[i].Real * state[i].Real + state[i].Imaginary * state[i].Imaginary;
            return e;
        }

        public double Nonlinear(Complex[] state, double z, Complex[] rate)
        {
            if (_chi3 != null)
            {
                double b = _chi3.Nonlinear(state, z, rate);
                var other = new Complex[rate.Length];
                b += _rest.Nonlinear(state, z, other);
                for (int i = 0; i < rate.Length; i++) rate[i] += other[i];
                LastMeanToPeak = Math.Abs(_m.N2) > 0 ? _chi3.LastMeanToPeak : _rest.LastMeanToPeak;
                return b;
            }
            if (_kerrQ != null && !_kerrQChecked) { NonlinearMedium.CheckKerrSpectrumSupport(_kerrQ, _g.OmegaAbsolute, BinEnergy(state, _g.N)); _kerrQChecked = true; }
            if (FastPath || _specW != null) return NonlinearFast(state, z, rate);   // a spectral weight implies a Kerr (+ Raman) medium: the fast path's arithmetic
            int n = _g.N;
            double aeff = AreaAt(z);
            Complex[] axF = new Complex[n], ayF = null;
            Array.Copy(state, 0, axF, 0, n);
            if (_areaW != null) for (int i = 0; i < n; i++) axF[i] *= _areaW[i];   // the pseudo-field C (Laegsgaard)
            Complex[] ax = null, ay = null;
            if (_scalar) ax = SpectralTransform.FreqToTime(axF);
            else
            {
                ayF = new Complex[n]; Array.Copy(state, n, ayF, 0, n);
                if (_areaW != null) for (int i = 0; i < n; i++) ayF[i] *= _areaW[i];
                if (ParallelismSettings.MaxDegreeOfParallelism > 1 && n >= ParallelismSettings.MinLengthToParallelize)
                    Parallel.Invoke(() => ax = SpectralTransform.FreqToTime(axF), () => ay = SpectralTransform.FreqToTime(ayF));
                else { ax = SpectralTransform.FreqToTime(axF); ay = SpectralTransform.FreqToTime(ayF); }
            }

            var ix = new double[n]; var iy = new double[n]; var it = new double[n];
            for (int i = 0; i < n; i++)
            {
                ix[i] = (ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary) / aeff;
                if (!_scalar) iy[i] = (ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary) / aeff;
                it[i] = ix[i] + iy[i];
            }

            var dnx = new double[n]; var dny = new double[n];
            double fR = _m.EffectiveRamanFraction;
            bool kerr = _m.HasKerrTerm, higher = kerr && (_m.N4 != 0 || _m.N6 != 0);
            double elec = (1 - fR) * (1 - (_m.HasCubicAnisotropy ? _m.KerrAnisotropy : 0.0));   // isotropic share of the electronic Kerr response
            double[] ram = null, ramX = null, ramY = null, ramXY = null;
            if (kerr)
            {
                if (fR > 0)
                {
                    if (!_scalar && _ramanAnisoFreq != null)
                    {
                        var rxy = new double[n];
                        for (int i = 0; i < n; i++) rxy[i] = (ax[i] * Complex.Conjugate(ay[i])).Real / aeff;
                        VectorRaman(ix, iy, it, rxy, _ramanKernelFreq, _ramanAnisoFreq, _g.DTime, out ramX, out ramY, out ramXY);
                    }
                    else ram = Convolution.CircularConvolveWithKernelFreq(it, _ramanKernelFreq, _g.DTime);
                }
                for (int i = 0; i < n; i++)
                {
                    double rx = fR > 0 ? fR * (ramX != null ? ramX[i] : ram[i]) : 0.0;
                    double ry = fR > 0 ? fR * (ramY != null ? ramY[i] : ram[i]) : 0.0;
                    double s = _m.KerrSaturation(it[i]);
                    dnx[i] = _m.N2 * (elec * s * (ix[i] + 2.0 / 3.0 * iy[i]) + rx);
                    dny[i] = _m.N2 * (elec * s * (iy[i] + 2.0 / 3.0 * ix[i]) + ry);
                    if (higher && _scalar) dnx[i] += it[i] * it[i] * (_m.N4 + _m.N6 * it[i]);
                }
            }
            double[] dnxy = null;
            if (_m.Rotational != null)
            {
                if (_scalar) { var c0 = _m.Rotational.Convolve(ix, _g.DTime); for (int i = 0; i < n; i++) dnx[i] += c0[i]; }
                else
                {
                    var qx = new double[n]; var qy = new double[n]; var qxy = new double[n];
                    for (int i = 0; i < n; i++) { qx[i] = 1.5 * ix[i] - 0.5 * it[i]; qy[i] = 1.5 * iy[i] - 0.5 * it[i]; qxy[i] = 1.5 * (ax[i] * Complex.Conjugate(ay[i])).Real / aeff; }
                    var cx = _m.Rotational.Convolve(qx, _g.DTime); var cy = _m.Rotational.Convolve(qy, _g.DTime); dnxy = _m.Rotational.Convolve(qxy, _g.DTime);
                    for (int i = 0; i < n; i++) { dnx[i] += cx[i]; dny[i] += cy[i]; }
                }
            }
            double[] uRe = null, uIm = null; List<DispersiveTerm> disp = null;
            if (_m.ExtraResponses.Count > 0)
            {
                uRe = new double[n]; uIm = new double[n];
                double tArr = _tArrival0 + _tauElement * (z / LengthM);
                for (int i = 0; i < n; i++) _tLab[i] = _g.Time[i] + tArr;
                var ctx = new ResponseContext
                {
                    T = _g.Time, TArrival = tArr, TLab = _tLab, Z = z, ElementLength = LengthM, Intensity = it, IntensityX = ix, IntensityY = iy,
                    InstantIntensity = it, Field = null, Omega0 = _g.ReportOmega, CarrierResolved = false, EffectiveAreaM2 = aeff, ElementId = _id, Signals = _signals
                };
                disp = DispersiveResponses.Evaluate(ctx, _m.ExtraResponses, uRe, uIm, false);
            }

            var nx = new Complex[n];
            Complex[] ny = _scalar ? null : new Complex[n];
            bool cubic = kerr && _m.HasCubicAnisotropy && !_scalar;
            double cc = kerr ? _m.N2 * elec / (3.0 * aeff) : 0.0;
            for (int i = 0; i < n; i++)
            {
                double ux = uRe != null ? uRe[i] : 0, ui = uIm != null ? uIm[i] : 0;
                var dX = new Complex(dnx[i] + ux, ui);
                nx[i] = Complex.ImaginaryOne * _k0 * dX * ax[i];
                if (!_scalar)
                {
                    var dY = new Complex(dny[i] + ux, ui);
                    ny[i] = Complex.ImaginaryOne * _k0 * dY * ay[i];
                    if (cc != 0)
                    {
                        double s = _m.KerrSaturation(it[i]);
                        nx[i] += Complex.ImaginaryOne * _k0 * cc * s * ay[i] * ay[i] * Complex.Conjugate(ax[i]);
                        ny[i] += Complex.ImaginaryOne * _k0 * cc * s * ax[i] * ax[i] * Complex.Conjugate(ay[i]);
                    }
                    if (higher) AddHigherOrder(_k0, _m.N4, _m.N6, it[i], (ax[i] * ax[i] + ay[i] * ay[i]) / aeff, ax[i], ay[i], ref nx[i], ref ny[i]);
                    if (dnxy != null) { nx[i] += Complex.ImaginaryOne * _k0 * dnxy[i] * ay[i]; ny[i] += Complex.ImaginaryOne * _k0 * dnxy[i] * ax[i]; }
                    if (ramXY != null) { double d = _m.N2 * fR * ramXY[i]; nx[i] += Complex.ImaginaryOne * _k0 * d * ay[i]; ny[i] += Complex.ImaginaryOne * _k0 * d * ax[i]; }
                    if (cubic) AddCubic(ax[i], ay[i], aeff, (1 - fR) * _m.KerrSaturation(it[i]), ref nx[i], ref ny[i]);
                }
            }
            Complex[] nxP = nx, nyP = ny;
            if (disp != null)
            {
                nxP = (Complex[])nx.Clone(); DispersiveResponses.AddToTime(disp, ax, _k0, nxP);
                if (!_scalar) { nyP = (Complex[])ny.Clone(); DispersiveResponses.AddToTime(disp, ay, _k0, nyP); }
            }
            double peak = PeakIndexChange(ax, _scalar ? null : ay, nxP, nyP, _k0, out double meanDn);
            LastMeanToPeak = peak > 0 ? meanDn / peak : 0;

            var nxF = SpectralTransform.TimeToFreq(nx);
            var nyF = _scalar ? null : SpectralTransform.TimeToFreq(ny);
            if (_m.EnableSelfSteepening)
            {
                for (int i = 0; i < n; i++)
                {
                    double f = SteepeningFactor(_g.OmegaAbsolute[i], _g.ReportOmega, _m.ShockTimeS);
                    nxF[i] *= f;
                    if (nyF != null) nyF[i] *= f;
                }
            }
            if (disp != null)
            {
                DispersiveResponses.AddRate(disp, ax, _g.OmegaAbsolute, nxF, 0, 0, double.PositiveInfinity);
                if (!_scalar) DispersiveResponses.AddRate(disp, ay, _g.OmegaAbsolute, nyF, 0, 0, double.PositiveInfinity);
            }
            if (_areaW != null)   // the output weight of the Laegsgaard form, on every term
                for (int i = 0; i < n; i++) { nxF[i] *= _areaW[i]; if (nyF != null) nyF[i] *= _areaW[i]; }
            Array.Copy(nxF, 0, rate, 0, n);
            if (!_scalar) Array.Copy(nyF, 0, rate, n, n);
            ProjectPositive(rate);
            return _k0 * peak;
        }
    }

    /// <summary>What a device back-end needs to evaluate an <see cref="EnvelopeProblem"/> itself (arrays in the engine's
    /// centred order: <see cref="FrequencyGrid.OmegaOffset"/> ascending, time centred). See
    /// <see cref="EnvelopeProblem.DeviceSpec"/>.</summary>
    public sealed class EnvelopeDeviceSpec
    {
        public int N;
        public bool Scalar;
        public double K0, N2, RamanFraction, OmegaCenter, DTime, LengthM;
        /// <summary>With <see cref="OmegaCenter"/>: the self-steepening factor 1 + OmegaOffset / OmegaCenter of the rate (OmegaCenter = 1 / tau for a
        /// user-set shock time tau, else the reference frequency).</summary>
        public bool SelfSteepening;
        /// <summary>WP P11: 1 at omega &gt; 0 and 0 at omega &lt;= 0 (centred order), multiplied into the rate factor; null when the grid has no bin at omega &lt;= 0.</summary>
        public double[] PositiveMask;
        /// <summary>WP K8a: the spectral weight g(omega) of the Kerr term (centred order, 0 at omega &lt;= 0; <see cref="NonlinearMedium.SpectralWeight"/>), applied in
        /// the Hermitian form (G M + M G) / 2, or null. Only with one polarisation and no Raman, cubic, rotational, user or plasma terms.</summary>
        public double[] KerrWeight;
        /// <summary>Cubic (m3m) Kerr anisotropy sigma (0 = none; WP X3) and the transverse components of the three cubic axes (ux0, uy0, ux1, uy1, ux2, uy2):
        /// the device adds <see cref="EnvelopeProblem.AddCubicTerm"/> with k = k0 n2 (1 - fR) sigma / Aeff and scales the isotropic share by 1 - sigma.</summary>
        public double CubicAnisotropy;
        public double[] CubicAxes;
        /// <summary>Higher-order Kerr (docs/reference/nonlinear.md#higher-order-and-saturating-kerr): n4 (m^4/W^2) and n6 (m^6/W^3), and the
        /// saturation intensity (W/m^2) of the instantaneous electronic n2 term (NaN: none).</summary>
        public double N4, N6, KerrSaturationIntensityWPerM2 = double.NaN;
        /// <summary>True when n4, n6 or a saturating law is present.</summary>
        public bool HasHigherOrderKerr => N4 != 0 || N6 != 0 || !double.IsNaN(KerrSaturationIntensityWPerM2);
        /// <summary>The weight per frequency bin (centred order) of the Laegsgaard effective area and / or n2Spectrum, applied to the field the operator
        /// reads and again to its rate (every term, including the frequency-resolved ones), or null.</summary>
        public double[] AreaWeight;
        /// <summary>Called once with the initial state (centred spectra) before the device runs; throws for a state the CPU path would refuse.</summary>
        public Action<Complex[]> CheckInitialState;
        /// <summary>The peak intensity (W/m^2) of a state, the scale of the single-precision higher-order terms.</summary>
        public Func<Complex[], double> EntryPeakIntensityWPerM2;
        public Complex[] RamanKernelFreq, RamanAnisoFreq, LinearRate;
        /// <summary>Orientational (gas rotational Raman) response: the padded kernel spectrum of
        /// <see cref="IPaddedKernelResponse"/> (length <see cref="AnisotropicKernels.PaddedLength"/>(N)), or null.</summary>
        public Complex[] RotationalKernelFreq;
        /// <summary>Extra time-domain responses (user expressions, two-photon absorption, extra Kerr) as C source, or null. The
        /// response variables: t = <see cref="Time"/> (centred order), t_lab = t + t_arrival with t_arrival = TArrivalAtStart +
        /// ElementCarrierGroupDelay z / L, omega0 = <see cref="ResponseOmega0"/>, intensities |A|^2 / Aeff.</summary>
        public DeviceResponseCode Responses;
        /// <summary>The plasma term (ionisation, Drude index, avalanche), or null. Evaluated after <see cref="Responses"/> and added to them.</summary>
        public PlasmaDeviceSpec Plasma;
        public double[] Time;
        public double TArrivalAtStart, ElementCarrierGroupDelay, ResponseOmega0;
        public double[] OmegaOffset;
        public Func<double, double> AreaAt;
    }

    // ============================================================================== field (carrier-resolved)

    /// <summary>
    /// Maps between the envelope grid and a finer carrier-resolved REAL-field grid with the same time window.
    /// The envelope carrier must sit on a multiple of the frequency step (the grid planner snaps it).
    /// e(t) = sqrt(2) Re[a(t) exp(-i w0 t)], so the cycle-average of e^2 is the power |a|^2.
    /// </summary>
    public sealed class FieldGridMapping
    {
        public FrequencyGrid Envelope { get; }
        public FrequencyGrid Field { get; }
        public int Oversample { get; }
        public int CarrierBin { get; }
        public int DroppedBins { get; }

        public FieldGridMapping(FrequencyGrid env, double highestHarmonic = 3.0, int minOversample = 2)
        {
            Envelope = env;
            double w = env.N / 2 * env.DOmega;
            int m = Math.Max(minOversample, (int)Math.Ceiling((highestHarmonic * env.OmegaCenter + w) / w));
            int p = 1; while (p < m) p <<= 1;
            Oversample = p;
            if ((env.N / 2 - 1 + CarrierBinOf(env)) >= env.N * p / 2) throw new InvalidOperationException("internal: the field grid does not reach the top of the envelope band");
            Field = FrequencyGrid.Create(env.N * p, env.DTime / p, 0.0);
            CarrierBin = (int)Math.Round(env.OmegaCenter / env.DOmega);
            if (Math.Abs(CarrierBin * env.DOmega - env.OmegaCenter) > 1e-6 * env.DOmega)
                throw new InvalidOperationException("Carrier-resolved mode needs the carrier on a multiple of the frequency step (grid.snapCarrier = true; a cw source needs it written out).");
            int dropped = 0;
            for (int i = 0; i < env.N; i++) if (FieldIndex(i) <= Field.N / 2) dropped++;
            DroppedBins = dropped;
        }

        private static int CarrierBinOf(FrequencyGrid env) => (int)Math.Round(env.OmegaCenter / env.DOmega);

        public int FieldIndex(int envIndex) => Field.N / 2 + CarrierBin + (envIndex - Envelope.N / 2);

        public Complex[] ToField(Complex[] envSpectrum)
        {
            int nf = Field.N;
            var e = new Complex[nf];
            double s = Oversample / Math.Sqrt(2.0);
            for (int i = 0; i < Envelope.N; i++)
            {
                int j = FieldIndex(i);
                if (j <= nf / 2 || j >= nf) continue;
                e[j] = s * envSpectrum[i];
                e[nf - j] = Complex.Conjugate(e[j]);
            }
            return e;
        }

        /// <summary>The share of sum |a|^2 that <see cref="ToField"/> leaves out at absolute omega &lt;= 0 (the field grid always reaches above the envelope band).</summary>
        public double DroppedFraction(Complex[] envSpectrum)
        {
            double tot = 0, d = 0; int nf = Field.N;
            for (int i = 0; i < Envelope.N; i++)
            {
                double e2 = envSpectrum[i].Real * envSpectrum[i].Real + envSpectrum[i].Imaginary * envSpectrum[i].Imaginary;
                tot += e2; if (FieldIndex(i) <= nf / 2) d += e2;
            }
            return tot > 0 ? d / tot : 0;
        }

        public Complex[] ToEnvelope(Complex[] fieldSpectrum)
        {
            var a = new Complex[Envelope.N];
            double s = Math.Sqrt(2.0) / Oversample;
            for (int i = 0; i < Envelope.N; i++)
            {
                int j = FieldIndex(i);
                if (j <= Field.N / 2 || j >= Field.N) continue;
                a[i] = s * fieldSpectrum[j];
            }
            return a;
        }

        /// <summary>Positive-frequency axis of the field grid (omega &gt; 0), carrier at CarrierBin - 1; its frame is the envelope's (the pulse carrier).</summary>
        public OmegaAxis PositiveAxis()
        {
            int nf = Field.N;
            var w = new double[nf / 2 - 1];
            for (int k = 0; k < w.Length; k++) w[k] = Field.OmegaAbsolute[nf / 2 + 1 + k];
            return new OmegaAxis(w, CarrierBin + Envelope.CarrierIndex - Envelope.N / 2 - 1, Envelope.FrameOmega);
        }
    }

    /// <summary>
    /// Carrier-resolved scalar (x) propagation of the real field e(t) (unidirectional, full-field Kerr):
    /// dE(w)/dz = L(w) E + i (w/c) F[dn_re e] - (|w|/c) F[dn_im e], with
    /// dn = n2 [ (1-fR) (2/3) e^2 / Aeff + fR h_R * I_env ] + user responses. The (2/3) makes the
    /// cycle-averaged SPM identical to the envelope model; third-harmonic generation and self-steepening come
    /// out automatically. User responses see t_lab with optical-cycle resolution.
    /// Vector form (WP X2, state = [E_x; E_y], used for a cubic-anisotropic (m3m) Kerr medium, where a linearly polarised pulse
    /// makes the orthogonal wave, XPW): the electronic polarisation of the real field is
    /// P_i = n2 (1-fR) (2/3) [ (1-sigma) (e_x^2 + e_y^2) e_i + sigma sum_a u_a,i (u_a.e)^3 ] / Aeff (the m3m chi(3) with
    /// chi1111 (1-sigma) = 3 chi1122), whose fundamental is the envelope vector Kerr term with its 2/3 cross-phase, the coherent
    /// A_y^2 A_x* / 3 term and <see cref="EnvelopeProblem.AddCubicTerm"/>; the Raman part is cycle-averaged as in the scalar form,
    /// with the Hellwarth tensor: n2 fR [ (h_a * I + h_b * I_x) e_x + (h_b * Re(a_x a_y^*)) e_y ] (<see cref="EnvelopeProblem.VectorRaman"/>).
    /// </summary>
    public sealed class FieldProblem : IPropagationProblem, ISampledSignals
    {
        public Models.SignalSet SampledSignals => _signals;
        /// <summary>Index at the carrier (handed to responses, e.g. chi(2)).</summary>
        public double N0
        {
            get => _n0;
            set { _n0 = value; _deviceSpec = null; if (_chi3 != null) { _chi3.N0 = value; _rest.N0 = value; } }
        }
        /// <summary>THz bins: for 0 &lt; omega &lt; the THz split, the factor n0 / n(omega) of the nonlinear rate, else 0 (no bin there) -- per field-grid
        /// bin, or null. The exact source is i omega P / (2 eps0 c n(omega)); the engine's responses are referred to n0 at the carrier. Below the
        /// split the drive also uses omega itself, whatever the self-steepening setting.</summary>
        public double[] LowFrequencyScale
        {
            get => _low;
            set { _low = value; _deviceSpec = null; if (_chi3 != null) { _chi3.LowFrequencyScale = value; _rest.LowFrequencyScale = value; } }
        }
        private double[] _low;
        private FieldDeviceSpec _deviceSpec;
        private double _n0 = double.NaN;
        // n2Spectrum with terms outside the chi(3) group: two problems whose rates add (as EnvelopeProblem); else q is part of _areaW
        private readonly FieldProblem _chi3, _rest;
        private readonly double[] _kerrQ;
        private bool _kerrQChecked;
        private bool _dealias => _m.ExtraResponses.Any(r => r is Chi2Response);
        private readonly FieldGridMapping _map;
        private readonly NonlinearMedium _m;
        private readonly IBeamModel _beam;
        private readonly Complex[] _ramanKernelFreq;
        private readonly double _tArrival0, _tauElement;
        private readonly string _id;
        private readonly double[] _tLab;
        /// <summary>The signals the extra responses read, callback signals sampled once here (Models/Signals.cs); null when none.</summary>
        private readonly Models.SignalSet _signals;
        /// <summary>Laegsgaard area weights per field-grid bin (at |omega|), or null.</summary>
        private readonly double[] _areaW;
        public int Length { get; }
        public double LengthM { get; }
        public Complex[] LinearRate { get; }
        /// <summary>True for the two-component (x, y) form (WP X2): the state is [E_x; E_y], 2 N_field entries.</summary>
        public bool Vector => _vector;
        private readonly bool _vector;
        /// <summary>Vector form: the Raman kernel and its anisotropic part h_b on the field grid (<see cref="EnvelopeProblem.RamanKernels"/>), or null.</summary>
        private readonly Complex[] _ramanTotalV, _ramanAnisoV;

        /// <param name="phY">Vector form: the y linear phase on the positive axis (null: as x).</param>
        /// <param name="ampY">Vector form: the y linear amplitude (null: as x).</param>
        /// <param name="vector">Propagate E_x and E_y (state length 2 N_field). The extra (user, plasma, chi(2)) and rotational
        /// responses are scalar in this mode and are refused.</param>
        public FieldProblem(FieldGridMapping map, NonlinearMedium medium, IBeamModel beam, double lengthM, double[] phPos, double[] ampPos,
            double tArrivalAtStart, double elementCarrierGroupDelay, string elementId, double[] phY = null, double[] ampY = null, bool vector = false)
        {
            if (!vector && medium.HasCubicAnisotropy) throw new InvalidOperationException("A cubic-anisotropic Kerr medium needs vector (x, y) carrier-resolved propagation: the orthogonal wave (XPW) would be lost.");
            if (vector && VectorResponseReason(medium) is string why)
                throw new InvalidOperationException("Vector carrier-resolved propagation takes the Kerr and Raman responses only, plus the built-in plasma; " + why + ".");
            _map = map; _m = medium; _beam = beam; LengthM = lengthM; _id = elementId; _vector = vector;
            _tArrival0 = tArrivalAtStart; _tauElement = elementCarrierGroupDelay;
            var g = map.Field;
            int nf = g.N;
            _signals = Models.SignalSet.ForResponses(medium.ExtraResponses, g.Time, _tArrival0, _tArrival0 + _tauElement);
            if (medium.SpectralWeight != null) throw new InvalidOperationException("a spectral weight of the nonlinear rate (a coating Kerr path) is defined for the 1-D envelope problem only, not the carrier-resolved one");
            _areaW = medium.AreaRatio == null ? null : EnvelopeProblem.AreaWeights(medium.AreaRatio, g.OmegaAbsolute.Select(Math.Abs).ToArray());
            if (medium.HasKerrSpectrum)
            {
                if (medium.HasUnweightedTerms)
                {
                    _chi3 = new FieldProblem(map, medium.WeightedGroup(), beam, lengthM, phPos, ampPos, tArrivalAtStart, elementCarrierGroupDelay, elementId, phY, ampY, vector);
                    _rest = new FieldProblem(map, medium.UnweightedGroup(), beam, lengthM, phPos, ampPos, tArrivalAtStart, elementCarrierGroupDelay, elementId, phY, ampY, vector);
                }
                else
                {
                    _kerrQ = medium.KerrSpectrumWeights(g.OmegaAbsolute);
                    var w = (double[])_kerrQ.Clone();
                    if (_areaW != null) for (int i = 0; i < w.Length; i++) w[i] *= _areaW[i];
                    _areaW = w;
                }
            }
            Length = vector ? 2 * nf : nf;
            LinearRate = new Complex[Length];
            for (int k = 0; k < phPos.Length; k++)
            {
                int j = nf / 2 + 1 + k;
                var r = EnvelopeProblem.Rate(phPos[k], ampPos[k], lengthM);
                LinearRate[j] = r;
                LinearRate[nf - j] = Complex.Conjugate(r);
                if (vector)
                {
                    var ry = EnvelopeProblem.Rate((phY ?? phPos)[k], (ampY ?? ampPos)[k], lengthM);
                    LinearRate[nf + j] = ry;
                    LinearRate[nf + nf - j] = Complex.Conjugate(ry);
                }
            }
            if (vector)
            {
                if (medium.EffectiveRamanFraction > 0) (_ramanTotalV, _ramanAnisoV) = EnvelopeProblem.RamanKernels(medium.Raman, g, true);
                _tLab = new double[nf];
                return;
            }
            if (medium.EffectiveRamanFraction > 0)
            {
                var h = EnvelopeProblem.ResponseKernel(medium.Raman, g);   // band-limited like the envelope paths (a mid-IR carrier allows dt of several fs)
                var hc = new Complex[nf];
                for (int i = 0; i < nf; i++) hc[i] = h[i];
                _ramanKernelFreq = SpectralTransform.TimeToFreq(hc);
            }
            _tLab = new double[nf];
        }

        /// <summary>Why the vector (x, y) carrier-resolved form cannot run this medium's extra responses (null when it can): only the built-in
        /// plasma (built-in rate channels, Drude, avalanche, recombination) is isotropic and local in |E|^2 and so acts on both components alike.</summary>
        public static string VectorResponseReason(NonlinearMedium medium)
        {
            if (medium.Rotational != null) return "rotational Raman is scalar in this mode";
            foreach (var r in medium.ExtraResponses)
            {
                if (!(r is PlasmaResponse pl)) return "the " + r.Description + " response is scalar in this mode";
                if (pl.HasUserRate) return "a user ionisation rate reads the signed field of one component";
                if (pl.Hooks != null && !pl.Hooks.IsEmpty) return "user recombination / trapping / avalanche rates are scalar in this mode";
                if (pl.HasIndexHooks) return "a user plasma index is scalar in this mode";
                if (pl.Populations.Count > 0) return "populations coupled to the plasma are scalar in this mode";
            }
            return null;
        }

        /// <summary>True when the vector (x, y) form is needed and possible for a pulse with a y component: the medium has a plasma (the scalar
        /// path would ionise with the x field alone) and every extra response is vector-capable.</summary>
        public static bool UsesVectorForPlasma(NonlinearMedium medium) =>
            !medium.HasCubicAnisotropy && medium.ExtraResponses.Any(r => r is PlasmaResponse) && VectorResponseReason(medium) == null;

        public double AreaAt(double z) => _beam.EffectiveArea(Math.Max(0, Math.Min(LengthM, z)));

        private IReadOnlyList<ITimeDomainResponse> _labResponses;
        /// <summary>True when an extra response depends on lab time: it turns along the element (<see cref="LabModulationStepCap"/>).</summary>
        public bool HasLabModulation => LabModulation.Enabled && (_labResponses ??= LabModulation.Of(_m.ExtraResponses)).Count > 0 && LengthM > 0 && _tauElement > 0;

        /// <summary>The longest adaptive step whose Simpson error on the lab-time responses at <paramref name="state"/>, position
        /// <paramref name="z"/>, is within <paramref name="tolerance"/> (Physics/LabModulationStepCap.cs); infinity without such responses. The extra responses are scalar (x) in
        /// this representation (the vector form refuses them), so only the x field is read.</summary>
        public double LabModulationStepCap(Complex[] state, double z, double tolerance)
        {
            if (!HasLabModulation) return double.PositiveInfinity;
            return _labCache.Cap(state, z, Prepare, tolerance, LengthM);
            LabModulation.Prepared Prepare()
            {
                var g = _map.Field;
                int nf = g.N;
                double aeff = AreaAt(z);
                var an = new Complex[nf];
                an[nf / 2] = state[nf / 2];
                for (int j = nf / 2 + 1; j < nf; j++) an[j] = 2.0 * state[j];
                if (_areaW != null) for (int j = nf / 2; j < nf; j++) an[j] *= _areaW[j];
                var a = SpectralTransform.FreqToTime(an);
                var e = new double[nf]; var ienv = new double[nf]; var iinst = new double[nf]; var tl = new double[nf];
                double tArr = _tArrival0 + _tauElement * (z / LengthM);
                for (int i = 0; i < nf; i++)
                {
                    e[i] = a[i].Real;
                    ienv[i] = (a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary) / (2 * aeff);
                    iinst[i] = e[i] * e[i] / aeff;
                    tl[i] = g.Time[i] + tArr;
                }
                // the responses at this state with the lab time shifted by s (s): how they read further along the step (z + s / g)
                Complex[] Dn(double sh)
                {
                    var tls = new double[nf];
                    for (int i = 0; i < nf; i++) tls[i] = tl[i] + sh;
                    var ctx = new ResponseContext
                    {
                        T = g.Time, TArrival = tArr + sh, TLab = tls, Z = z + sh * LengthM / _tauElement, ElementLength = LengthM, Intensity = ienv, IntensityX = ienv, IntensityY = new double[nf],
                        InstantIntensity = iinst, Field = e, Omega0 = _map.Envelope.ReportOmega, CarrierResolved = true, EffectiveAreaM2 = aeff, ElementId = _id, N0 = N0, Signals = _signals
                    };
                    var d = new Complex[nf]; var re = new double[nf]; var im = new double[nf];
                    foreach (var r in _labResponses)
                    {
                        Array.Clear(re, 0, nf); Array.Clear(im, 0, nf);
                        r.Evaluate(ctx, re, im);
                        for (int i = 0; i < nf; i++) d[i] += new Complex(re[i], im[i]);
                    }
                    return d;
                }
                // the drive i (omega / c) F[dn e] on the propagated (positive) bins up to the dealiasing limit, times the area weight and the THz
                // factor n0 / n; a user shock time makes it w0 (1 + tau (w - w0)), at most omega / c above omega0 (the larger of the two is taken)
                double wCut = _dealias ? (2.0 / 3.0) * g.OmegaAbsolute[nf - 1] : double.PositiveInfinity, w0 = _map.Envelope.ReportOmega;
                var w = new double[nf];
                var ec = new Complex[nf];
                for (int i = 0; i < nf; i++) ec[i] = e[i];
                for (int j = nf / 2 + 1; j < nf; j++)
                {
                    double om = g.OmegaAbsolute[j];
                    if (om > wCut) continue;
                    double ws = Math.Max(om, w0);
                    if (_m.EnableSelfSteepening && !double.IsNaN(_m.ShockTimeS)) ws = Math.Max(ws, Math.Abs(w0 * EnvelopeProblem.SteepeningFactor(om, w0, _m.ShockTimeS)));
                    w[j] = ws / PhysicalConstants.SpeedOfLightMPerS * (_areaW != null ? _areaW[j] * _areaW[j] : 1) * (_low != null && _low[j] > 0 ? _low[j] : 1);
                }
                return new LabModulation.Prepared(Dn, new[] { ec }, w, g.DTime, _tauElement / LengthM);
            }
        }
        private readonly LabModulation.Cache _labCache = new LabModulation.Cache();

        /// <summary>Why <see cref="DeviceSpec"/> returns null (null when it does not).</summary>
        public string DeviceUnsupportedReason
        {
            get
            {
                if (_vector) return "vector (x, y) carrier-resolved propagation (a cubic Kerr anisotropy, or a plasma with a y component), which the device field stepper does not have";
                if (_chi3 != null) return EnvelopeProblem.KerrSpectrumDeviceReason;
                if (_m.Rotational != null && (_m.Rotational as IPaddedKernelResponse)?.PaddedKernelSpectrum(_map.Field.N, _map.Field.DTime) == null) return "a rotational response without a padded kernel";
                if (_m.ExtraResponses.OfType<PlasmaResponse>().Any(p => p.Channels.Any(ch => ch.Rate is YudinIvanovRate)))
                    return "ionization.subCycle \"yudinIvanov\", whose carrier-resolved field is too sensitive to rounding to check a device run against (the CPU's own output moves by 1 % under a 1e-13 change of the input energy)";
                var others = _m.ExtraResponses.Where(r => !(r is Chi2Response) && !(r is PlasmaResponse)).ToList();
                if (others.Count != 0 && DeviceResponses.Build(others, out var why, true) == null) return why;
                return null;
            }
        }

        /// <summary>The problem in the form a device evaluates it, or null (<see cref="DeviceUnsupportedReason"/>).</summary>
        public FieldDeviceSpec DeviceSpec()
        {
            if (_deviceSpec != null) return _deviceSpec;
            if (DeviceUnsupportedReason != null) return null;
            var g = _map.Field;
            int nf = g.N, h = nf / 2;
            double c = PhysicalConstants.SpeedOfLightMPerS, w0 = _map.Envelope.ReportOmega;
            var an = new double[nf]; var rf = new double[nf];
            an[h] = 1;
            for (int j = h + 1; j < nf; j++) an[j] = 2;
            if (_areaW != null) for (int j = h; j < nf; j++) an[j] *= _areaW[j];
            double wCut = _dealias ? (2.0 / 3.0) * g.OmegaAbsolute[nf - 1] : double.PositiveInfinity;
            for (int j = h + 1; j < nf; j++)
            {
                double w = g.OmegaAbsolute[j];
                if (w > wCut) continue;
                double ws = _m.EnableSelfSteepening ? (double.IsNaN(_m.ShockTimeS) ? w : Math.Max(0.0, w0 * EnvelopeProblem.SteepeningFactor(w, w0, _m.ShockTimeS))) : Math.Sign(w) * w0;
                if (_low != null && _low[j] > 0) ws = w;
                double f = ws / c;
                if (_areaW != null) f *= _areaW[j];
                if (_low != null && _low[j] > 0) f *= _low[j];
                rf[j] = f;
            }
            double fR = _m.EffectiveRamanFraction;
            bool kerr = _m.HasKerrTerm;
            var chi2 = _m.ExtraResponses.OfType<Chi2Response>().ToList();
            var others = _m.ExtraResponses.Where(r => !(r is Chi2Response) && !(r is PlasmaResponse)).ToList();
            var spec = new FieldDeviceSpec
            {
                N = nf, DTime = g.DTime, LengthM = LengthM, Omega0 = w0, N0 = N0, LinearRate = LinearRate, Time = g.Time,
                TArrivalAtStart = _tArrival0, ElementCarrierGroupDelay = _tauElement, AreaAt = AreaAt, AnalyticWeight = an, RateFactor = rf,
                Kerr = kerr, N2 = _m.N2, RamanFraction = fR, N4 = kerr ? _m.N4 : 0, N6 = kerr ? _m.N6 : 0,
                KerrSaturationIntensityWPerM2 = kerr && _m.HasKerrSaturation ? _m.KerrSaturationIntensityWPerM2 : double.NaN,
                RamanKernelFreq = kerr && fR > 0 ? _ramanKernelFreq : null,
                RotationalKernelFreq = _m.Rotational == null ? null : ((IPaddedKernelResponse)_m.Rotational).PaddedKernelSpectrum(nf, g.DTime),
                Responses = others.Count == 0 ? null : DeviceResponses.Build(others, out _, true),
                LowFrequency = _low != null,
                CheckInitialState = CheckInitialState, EntryPeakInstantIntensity = EntryPeakInstantIntensity
            };
            if (chi2.Count > 0) spec.Chi2Coefficient = (z, aeff) => { double k = 0; foreach (var r in chi2) k += r.Coefficient(z, aeff, N0); return k; };
            var plasma = _m.ExtraResponses.Where(r => r is PlasmaResponse).ToList();
            if (plasma.Count > 0) spec.Host = HostResponses(plasma, wCut);
            return _deviceSpec = spec;
        }

        private FieldHostResponses HostResponses(IList<ITimeDomainResponse> plasma, double wCut)
        {
            var g = _map.Field;
            int nf = g.N;
            double c = PhysicalConstants.SpeedOfLightMPerS, w0 = _map.Envelope.ReportOmega;
            var factors = new List<Complex[]>();
            foreach (PlasmaResponse p in plasma)
            {
                if (!p.FrequencyResolved) continue;
                for (int t = 0; t < p.TermCount; t++)
                {
                    var s = new Complex[nf];
                    for (int j = nf / 2 + 1; j < nf; j++)
                    {
                        double w = g.OmegaAbsolute[j];
                        if (!(w > 0) || w > wCut) continue;
                        var v = Complex.ImaginaryOne * (w / c) * (p.TermCount > 1 ? p.Spectral(t, w, w0) : p.Spectral(w, w0));
                        if (_areaW != null) v *= _areaW[j];
                        if (_low != null && _low[j] > 0) v *= _low[j];
                        s[j] = v;
                    }
                    factors.Add(s);
                }
            }
            double[] e = new double[nf], ienv = new double[nf], iinst = new double[nf], zero = new double[nf], tLab = new double[nf];
            return new FieldHostResponses(factors.ToArray(), (aRe, aIm, z, aeff, dnRe, dnIm, termRe, termIm) =>
            {
                for (int i = 0; i < nf; i++)
                {
                    e[i] = aRe[i];
                    ienv[i] = (aRe[i] * aRe[i] + aIm[i] * aIm[i]) / (2 * aeff);
                    iinst[i] = e[i] * e[i] / aeff;
                }
                double tArr = _tArrival0 + _tauElement * (z / LengthM);
                for (int i = 0; i < nf; i++) tLab[i] = g.Time[i] + tArr;
                var ctx = new ResponseContext
                {
                    T = g.Time, TArrival = tArr, TLab = tLab, Z = z, ElementLength = LengthM, Intensity = ienv, IntensityX = ienv, IntensityY = zero,
                    InstantIntensity = iinst, Field = e, Omega0 = w0, CarrierResolved = true, EffectiveAreaM2 = aeff, ElementId = _id, N0 = N0, Signals = _signals
                };
                Array.Clear(dnRe, 0, nf); Array.Clear(dnIm, 0, nf);
                var terms = DispersiveResponses.Evaluate(ctx, plasma, dnRe, dnIm, false);
                double peak = 0;
                for (int t = 0; t < factors.Count; t++)
                {
                    Array.Copy(terms[t].Re, termRe[t], nf); Array.Copy(terms[t].Im, termIm[t], nf);
                    for (int i = 0; i < nf; i++) peak = Math.Max(peak, Math.Abs(terms[t].Re[i]));
                }
                return peak;
            });
        }

        /// <summary>The n2-spectrum sign check of the first evaluation (the positive frequencies only).</summary>
        private void CheckInitialState(Complex[] state)
        {
            if (_kerrQ == null || _kerrQChecked) return;
            var g0 = _map.Field;
            var en = EnvelopeProblem.BinEnergy(state, g0.N);
            for (int j = 0; j <= g0.N / 2; j++) en[j] = 0;   // the propagated (positive) frequencies only
            NonlinearMedium.CheckKerrSpectrumSupport(_kerrQ, g0.OmegaAbsolute, en); _kerrQChecked = true;
        }

        private double EntryPeakInstantIntensity(Complex[] state)
        {
            int nf = _map.Field.N, h = nf / 2;
            var an = new Complex[nf];
            an[h] = state[h];
            for (int j = h + 1; j < nf; j++) an[j] = 2.0 * state[j];
            if (_areaW != null) for (int j = h; j < nf; j++) an[j] *= _areaW[j];
            var a = SpectralTransform.FreqToTime(an);
            double m = 0;
            for (int i = 0; i < nf; i++) m = Math.Max(m, a[i].Real * a[i].Real);
            return m / AreaAt(0);
        }

        public double Nonlinear(Complex[] state, double z, Complex[] rate)
        {
            if (_chi3 != null)
            {
                double b = _chi3.Nonlinear(state, z, rate);
                var other = new Complex[rate.Length];
                b += _rest.Nonlinear(state, z, other);
                for (int i = 0; i < rate.Length; i++) rate[i] += other[i];
                return b;
            }
            CheckInitialState(state);
            if (_vector) return NonlinearVector(state, z, rate);
            var g = _map.Field;
            int nf = g.N;
            double aeff = AreaAt(z);
            // analytic signal: 2x positive frequencies, DC once, negatives dropped
            var an = new Complex[nf];
            an[nf / 2] = state[nf / 2];
            for (int j = nf / 2 + 1; j < nf; j++) an[j] = 2.0 * state[j];
            if (_areaW != null) for (int j = nf / 2; j < nf; j++) an[j] *= _areaW[j];   // the pseudo-field C (Laegsgaard)
            var a = SpectralTransform.FreqToTime(an);
            var e = new double[nf]; var ienv = new double[nf]; var iinst = new double[nf];
            for (int i = 0; i < nf; i++)
            {
                e[i] = a[i].Real;
                ienv[i] = (a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary) / (2 * aeff);
                iinst[i] = e[i] * e[i] / aeff;
            }
            var dnRe = new double[nf]; var dnIm = new double[nf]; List<DispersiveTerm> disp = null;
            double fR = _m.EffectiveRamanFraction;
            // the n4, n6 part of dnRe (instantaneous) and its cycle-averaged replacement for the B-integral
            double[] hoInst = null, hoEnv = null;
            if (_m.HasKerrTerm)
            {
                double[] ram = fR > 0 ? Convolution.CircularConvolveWithKernelFreq(ienv, _ramanKernelFreq, g.DTime) : null;
                for (int i = 0; i < nf; i++) dnRe[i] = _m.N2 * ((1 - fR) * (2.0 / 3.0) * iinst[i] * _m.KerrSaturation(ienv[i]) + (fR > 0 ? fR * ram[i] : 0));
                if (_m.N4 != 0 || _m.N6 != 0)
                {
                    hoInst = new double[nf]; hoEnv = new double[nf];
                    for (int i = 0; i < nf; i++)
                    {
                        // c_k = 2^k / C(2k+1, k): the fundamental of (e^2)^k e is that of the envelope law n_2k I^k
                        hoInst[i] = iinst[i] * iinst[i] * (2.0 / 5.0 * _m.N4 + 8.0 / 35.0 * _m.N6 * iinst[i]);
                        hoEnv[i] = 4.0 / 3.0 * ienv[i] * ienv[i] * (_m.N4 + _m.N6 * ienv[i]);
                        dnRe[i] += hoInst[i];
                    }
                }
            }
            if (_m.Rotational != null) { var cr = _m.Rotational.Convolve(ienv, g.DTime); for (int i = 0; i < nf; i++) dnRe[i] += cr[i]; }
            if (_m.ExtraResponses.Count > 0)
            {
                double tArr = _tArrival0 + _tauElement * (z / LengthM);
                for (int i = 0; i < nf; i++) _tLab[i] = g.Time[i] + tArr;
                var ctx = new ResponseContext
                {
                    T = g.Time, TArrival = tArr, TLab = _tLab, Z = z, ElementLength = LengthM, Intensity = ienv, IntensityX = ienv, IntensityY = new double[nf],
                    InstantIntensity = iinst, Field = e, Omega0 = _map.Envelope.ReportOmega, CarrierResolved = true, EffectiveAreaM2 = aeff, ElementId = _id, N0 = N0, Signals = _signals
                };
                disp = DispersiveResponses.Evaluate(ctx, _m.ExtraResponses, dnRe, dnIm, false);
            }
            double peak = 0;
            var gr = new Complex[nf]; var gi = new Complex[nf];
            bool anyIm = false;
            for (int i = 0; i < nf; i++)
            {
                gr[i] = dnRe[i] * e[i];
                if (dnIm[i] != 0) { gi[i] = dnIm[i] * e[i]; anyIm = true; }
                // B-integral uses the cycle-averaged index change (2/3 of the instantaneous peak for Kerr)
                double pk = Math.Abs(hoInst == null ? dnRe[i] : dnRe[i] - hoInst[i] + hoEnv[i]);
                if (pk > peak) peak = pk;
            }
            if (disp != null) foreach (var t in disp) for (int i = 0; i < nf; i++) { double pk = Math.Abs(t.Re[i]); if (pk > peak) peak = pk; }
            var GR = SpectralTransform.TimeToFreq(gr);
            var GI = anyIm ? SpectralTransform.TimeToFreq(gi) : null;
            double c = PhysicalConstants.SpeedOfLightMPerS, w0 = _map.Envelope.ReportOmega;
            for (int j = 0; j < nf / 2; j++) rate[j] = Complex.Zero;   // negative frequencies are not propagated (analytic signal)
            // quadratic (chi(2)) products alias around the Nyquist frequency and break energy conservation: drop the
            // nonlinear drive above 2/3 of the grid's bandwidth (the "2/3 rule"); raise physics.fieldHarmonic for more room
            double wCut = _dealias ? (2.0 / 3.0) * g.OmegaAbsolute[nf - 1] : double.PositiveInfinity;
            for (int j = nf / 2 + 1; j < nf; j++)
            {
                if (g.OmegaAbsolute[j] > wCut) { rate[j] = Complex.Zero; continue; }
                double w = g.OmegaAbsolute[j];
                // a user shock time: w0 (1 + tau (w - w0)), clamped at 0 (it would change sign below w0 - 1/tau, which the field grid reaches)
                double ws = _m.EnableSelfSteepening ? (double.IsNaN(_m.ShockTimeS) ? w : Math.Max(0.0, w0 * EnvelopeProblem.SteepeningFactor(w, w0, _m.ShockTimeS))) : Math.Sign(w) * w0;
                if (_low != null && _low[j] > 0) ws = w;
                var v = Complex.ImaginaryOne * (ws / c) * GR[j];
                if (GI != null) v -= (Math.Abs(ws) / c) * GI[j];
                rate[j] = v;
            }
            rate[nf / 2] = Complex.Zero;
            if (disp != null)
            {
                var ec = new Complex[nf]; for (int i = 0; i < nf; i++) ec[i] = e[i];
                DispersiveResponses.AddRate(disp, ec, g.OmegaAbsolute, rate, 0, nf / 2 + 1, wCut);
            }
            if (_areaW != null) for (int j = nf / 2 + 1; j < nf; j++) rate[j] *= _areaW[j];   // the output weight of the Laegsgaard form, on every term
            if (_low != null) for (int j = nf / 2 + 1; j < nf; j++) if (_low[j] > 0) rate[j] *= _low[j];
            return peak * w0 / c * 0.75; // cycle-average of (2/3)*2*I -> I : report envelope-equivalent peak
        }

        /// <summary>The vector (x, y) nonlinear rate (WP X2): Kerr with the m3m cubic term and Hellwarth Raman on the real fields (class summary).
        /// The returned peak index uses dn_eff = (e_x P_x + e_y P_y) / (e_x^2 + e_y^2), which is the scalar dn for linear polarisation at any
        /// azimuth, scaled by 3/4 to the cycle average like the scalar form (for elliptical light this is approximate).</summary>
        private double NonlinearVector(Complex[] state, double z, Complex[] rate)
        {
            var g = _map.Field;
            int nf = g.N, h = nf / 2;
            double aeff = AreaAt(z);
            var anx = new Complex[nf]; var any = new Complex[nf];
            anx[h] = state[h]; any[h] = state[nf + h];
            for (int j = h + 1; j < nf; j++) { anx[j] = 2.0 * state[j]; any[j] = 2.0 * state[nf + j]; }
            if (_areaW != null) for (int j = h; j < nf; j++) { anx[j] *= _areaW[j]; any[j] *= _areaW[j]; }
            Complex[] a = null, b = null;
            if (ParallelismSettings.MaxDegreeOfParallelism > 1 && nf >= ParallelismSettings.MinLengthToParallelize)
                Parallel.Invoke(() => a = SpectralTransform.FreqToTime(anx), () => b = SpectralTransform.FreqToTime(any));
            else { a = SpectralTransform.FreqToTime(anx); b = SpectralTransform.FreqToTime(any); }
            var ex = new double[nf]; var ey = new double[nf];
            for (int i = 0; i < nf; i++) { ex[i] = a[i].Real; ey[i] = b[i].Real; }
            var grx = new double[nf]; var gry = new double[nf];
            double fR = _m.EffectiveRamanFraction;
            bool cubic = _m.HasCubicAnisotropy;
            double[] hoInstV = null, hoEnvV = null;   // the n4, n6 index change and its cycle-averaged replacement for the B-integral
            if (_m.HasKerrTerm)
            {
                bool higher = _m.N4 != 0 || _m.N6 != 0;
                if (higher) { hoInstV = new double[nf]; hoEnvV = new double[nf]; }
                double[] rx = null, ry = null, rc = null;
                if (fR > 0)
                {
                    // cycle-averaged intensities from the analytic signals: |a_an|^2 / 2 = <e^2>
                    var ix = new double[nf]; var iy = new double[nf]; var it = new double[nf]; var rxy = new double[nf];
                    for (int i = 0; i < nf; i++)
                    {
                        ix[i] = (a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary) / (2 * aeff);
                        iy[i] = (b[i].Real * b[i].Real + b[i].Imaginary * b[i].Imaginary) / (2 * aeff);
                        it[i] = ix[i] + iy[i];
                        rxy[i] = (a[i].Real * b[i].Real + a[i].Imaginary * b[i].Imaginary) / (2 * aeff);
                    }
                    if (_ramanAnisoV != null) EnvelopeProblem.VectorRaman(ix, iy, it, rxy, _ramanTotalV, _ramanAnisoV, g.DTime, out rx, out ry, out rc);
                    else rx = ry = Convolution.CircularConvolveWithKernelFreq(it, _ramanTotalV, g.DTime);
                }
                double kIso = _m.N2 * (1 - fR) * (1 - (cubic ? _m.KerrAnisotropy : 0.0)) * (2.0 / 3.0) / aeff;
                double kCub = cubic ? _m.N2 * (1 - fR) * _m.KerrAnisotropy * (2.0 / 3.0) / aeff : 0.0;
                var u = _m.CubicAxes;
                for (int i = 0; i < nf; i++)
                {
                    double e2 = ex[i] * ex[i] + ey[i] * ey[i];
                    double ienv = (a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary + b[i].Real * b[i].Real + b[i].Imaginary * b[i].Imaginary) / (2 * aeff);
                    double sat = _m.KerrSaturation(ienv);
                    double px = kIso * sat * e2 * ex[i], py = kIso * sat * e2 * ey[i];
                    if (higher)
                    {
                        double ii = e2 / aeff;
                        hoInstV[i] = ii * ii * (2.0 / 5.0 * _m.N4 + 8.0 / 35.0 * _m.N6 * ii);
                        hoEnvV[i] = 4.0 / 3.0 * ienv * ienv * (_m.N4 + _m.N6 * ienv);
                        px += hoInstV[i] * ex[i]; py += hoInstV[i] * ey[i];
                    }
                    if (fR > 0)
                    {
                        px += _m.N2 * fR * (rx[i] * ex[i] + (rc != null ? rc[i] * ey[i] : 0.0));
                        py += _m.N2 * fR * (ry[i] * ey[i] + (rc != null ? rc[i] * ex[i] : 0.0));
                    }
                    if (cubic)
                        for (int k = 0; k < 3; k++)
                        {
                            double p = u[k, 0] * ex[i] + u[k, 1] * ey[i], t = kCub * sat * p * p * p;
                            px += u[k, 0] * t; py += u[k, 1] * t;
                        }
                    grx[i] = px; gry[i] = py;
                }
            }
            // the plasma (isotropic, local in |E|^2): one scalar index change on the total field, applied to both components
            double[] pRe = null, pIm = null; List<DispersiveTerm> disp = null;
            if (_m.ExtraResponses.Count > 0)
            {
                pRe = new double[nf]; pIm = new double[nf];
                double tArr = _tArrival0 + _tauElement * (z / LengthM);
                for (int i = 0; i < nf; i++) _tLab[i] = g.Time[i] + tArr;
                var itot = new double[nf]; var ixp = new double[nf]; var iyp = new double[nf]; var iinst = new double[nf];
                for (int i = 0; i < nf; i++)
                {
                    ixp[i] = (a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary) / (2 * aeff);
                    iyp[i] = (b[i].Real * b[i].Real + b[i].Imaginary * b[i].Imaginary) / (2 * aeff);
                    itot[i] = ixp[i] + iyp[i];
                    iinst[i] = (ex[i] * ex[i] + ey[i] * ey[i]) / aeff;
                }
                var ctx = new ResponseContext
                {
                    T = g.Time, TArrival = tArr, TLab = _tLab, Z = z, ElementLength = LengthM, Intensity = itot, IntensityX = ixp, IntensityY = iyp,
                    InstantIntensity = iinst, Field = ex, Omega0 = _map.Envelope.ReportOmega, CarrierResolved = true, EffectiveAreaM2 = aeff, ElementId = _id, N0 = N0, Signals = _signals
                };
                disp = DispersiveResponses.Evaluate(ctx, _m.ExtraResponses, pRe, pIm, false);
            }
            double peak = 0;
            for (int i = 0; i < nf; i++)
            {
                double e2 = ex[i] * ex[i] + ey[i] * ey[i];
                double d = e2 > 0 ? (ex[i] * grx[i] + ey[i] * gry[i]) / e2 : 0.0;
                if (hoInstV != null) d += hoEnvV[i] - hoInstV[i];
                if (pRe != null) d += pRe[i];
                d = Math.Abs(d); if (d > peak) peak = d;
            }
            if (disp != null) foreach (var t in disp) for (int i = 0; i < nf; i++) { double pk = Math.Abs(t.Re[i]); if (pk > peak) peak = pk; }
            var cx = new Complex[nf]; var cy = new Complex[nf];
            bool anyIm = false;
            Complex[] ix2 = null, iy2 = null;
            if (pRe != null)
            {
                for (int i = 0; i < nf; i++) { grx[i] += pRe[i] * ex[i]; gry[i] += pRe[i] * ey[i]; if (pIm[i] != 0) anyIm = true; }
                if (anyIm)
                {
                    ix2 = new Complex[nf]; iy2 = new Complex[nf];
                    for (int i = 0; i < nf; i++) { ix2[i] = pIm[i] * ex[i]; iy2[i] = pIm[i] * ey[i]; }
                }
            }
            for (int i = 0; i < nf; i++) { cx[i] = grx[i]; cy[i] = gry[i]; }
            Complex[] GX = null, GY = null;
            if (ParallelismSettings.MaxDegreeOfParallelism > 1 && nf >= ParallelismSettings.MinLengthToParallelize)
                Parallel.Invoke(() => GX = SpectralTransform.TimeToFreq(cx), () => GY = SpectralTransform.TimeToFreq(cy));
            else { GX = SpectralTransform.TimeToFreq(cx); GY = SpectralTransform.TimeToFreq(cy); }
            Complex[] IX = null, IY = null;
            if (anyIm)
            {
                if (ParallelismSettings.MaxDegreeOfParallelism > 1 && nf >= ParallelismSettings.MinLengthToParallelize)
                    Parallel.Invoke(() => IX = SpectralTransform.TimeToFreq(ix2), () => IY = SpectralTransform.TimeToFreq(iy2));
                else { IX = SpectralTransform.TimeToFreq(ix2); IY = SpectralTransform.TimeToFreq(iy2); }
            }
            double c = PhysicalConstants.SpeedOfLightMPerS, w0 = _map.Envelope.ReportOmega;
            for (int j = 0; j <= h; j++) { rate[j] = Complex.Zero; rate[nf + j] = Complex.Zero; }   // negative frequencies and DC are not driven (analytic signal)
            for (int j = h + 1; j < nf; j++)
            {
                double w = g.OmegaAbsolute[j];
                double ws = _m.EnableSelfSteepening ? (double.IsNaN(_m.ShockTimeS) ? w : Math.Max(0.0, w0 * EnvelopeProblem.SteepeningFactor(w, w0, _m.ShockTimeS))) : w0;
                if (_low != null && _low[j] > 0) ws = w;
                var f = Complex.ImaginaryOne * (ws / c);
                rate[j] = f * GX[j]; rate[nf + j] = f * GY[j];
                if (anyIm) { double aw = Math.Abs(ws) / c; rate[j] -= aw * IX[j]; rate[nf + j] -= aw * IY[j]; }
                if (_areaW != null) { rate[j] *= _areaW[j]; rate[nf + j] *= _areaW[j]; }
            }
            if (disp != null)
            {
                var cax = new Complex[nf]; var cay = new Complex[nf];
                for (int i = 0; i < nf; i++) { cax[i] = ex[i]; cay[i] = ey[i]; }
                var tx = new Complex[nf]; var ty = new Complex[nf];
                DispersiveResponses.AddRate(disp, cax, g.OmegaAbsolute, tx, 0, h + 1, double.PositiveInfinity);
                DispersiveResponses.AddRate(disp, cay, g.OmegaAbsolute, ty, 0, h + 1, double.PositiveInfinity);
                for (int j = h + 1; j < nf; j++)
                {
                    if (_areaW != null) { tx[j] *= _areaW[j]; ty[j] *= _areaW[j]; }
                    rate[j] += tx[j]; rate[nf + j] += ty[j];
                }
            }
            if (_low != null) for (int j = h + 1; j < nf; j++) if (_low[j] > 0) { rate[j] *= _low[j]; rate[nf + j] *= _low[j]; }
            return peak * w0 / c * 0.75;
        }
    }

    // ============================================================================== steppers

    public sealed class StepperSettings
    {
        /// <summary>"adaptive" (ERK4(3)-IP, default) or "rk4ip" (fixed steps).</summary>
        public string Method { get; set; } = "adaptive";
        /// <summary>Local relative error tolerance for the adaptive method.</summary>
        public double Tolerance { get; set; } = 1e-6;
        /// <summary>Fixed method: maximum nonlinear phase per step (rad). Adaptive: initial-step guess.</summary>
        public double MaxNonlinearPhasePerStepRad { get; set; } = 0.01;
        public double MaxAreaChangePerStep { get; set; } = 0.05;
        public double MinStepM { get; set; } = 1e-9;
        public double MaxStepM { get; set; } = double.PositiveInfinity;
        public int MaxSteps { get; set; } = 2_000_000;
        /// <summary>Fixed method: optional explicit step count (0 = choose automatically).</summary>
        public int FixedSteps { get; set; }

        /// <summary>A copy whose largest step is at most <paramref name="maxStepM"/>.</summary>
        public StepperSettings WithMaxStep(double maxStepM)
        {
            var c = (StepperSettings)MemberwiseClone();
            c.MaxStepM = Math.Min(MaxStepM, maxStepM);
            return c;
        }

        /// <summary>Adaptive method: an optional cap on the step that depends on the state and its nonlinear rate N(a) (both in centred
        /// engine order; the rate is the stepper's own FSAL value, so nothing is evaluated twice) and on the fraction of its budget to use
        /// (1: the largest admissible step). The adaptive steppers (CPU and device) take it at z = 0 with <see cref="Steppers.StepSafety"/>
        /// and, on every <see cref="StateStepCapEvery"/>-th step, read it on the end state of the step: a step longer than the full cap
        /// there is rejected and retried at the safety fraction of it, an accepted one lowers the cap of the next steps. The cap does not
        /// grow back within the element: it reads the content of bins the steps leave unsampled, which the steps themselves alias, so a cap
        /// that followed it up and down made the step sequence depend on rounding (the CPU and the GPU steppers of a 0.5 mm plate with n6
        /// parted by 1.4 % in step size after 40 steps; with the cap held at its smallest value they agree to 1e-12). Used for the
        /// carrier-resolved mismatch cap (<see cref="Steppers.MismatchStepCap"/>), whose driven bands widen as the field broadens.</summary>
        public Func<Complex[], Complex[], double, double, double> StateStepCap { get; private set; }
        /// <summary>Accepted steps between two evaluations of <see cref="StateStepCap"/>.</summary>
        public int StateStepCapEvery { get; private set; } = 1;

        /// <summary>A copy that re-evaluates <paramref name="cap"/>(state, rate, z, fraction) on the state every <paramref name="every"/> accepted
        /// steps (adaptive method); z (m) is the position of the state in the element.</summary>
        public StepperSettings WithStateStepCap(Func<Complex[], Complex[], double, double, double> cap, int every)
        {
            var c = (StepperSettings)MemberwiseClone();
            c.StateStepCap = cap; c.StateStepCapEvery = Math.Max(1, every);
            return c;
        }
    }

    /// <summary>Interaction-picture Runge-Kutta integrators (Hult 2007; Balac &amp; Mahe 2013).</summary>
    /// <summary>A problem with linear position-dependent terms in its N operator (index / absorption profiles): their
    /// rate limits the step like a nonlinear phase but is not counted in the B-integral.</summary>
    public interface IStaticRate { double StaticPhaseRate { get; } }

    public static class Steppers
    {
        /// <summary>Note of a fixed-step run over a rate with breakpoints (QPM domain walls): the steps do not land on them.</summary>
        public const string FixedStepsIgnoreBreakpoints = "fixed steps do not land on the breakpoints of this element (QPM domain walls): steps that straddle a wall integrate a discontinuous rate (a 1 mm PPLN SHG crystal at 0.5 domain per step is 1 % off in energy); use the adaptive stepper";

        /// <summary>Safety factor of the adaptive step control: a new step aims at this fraction of what the acceptance test allows (the
        /// error estimate against the tolerance, the state cap against its full budget), so that a smoothly varying field is not rejected
        /// step after step.</summary>
        public const double StepSafety = 0.9;

        /// <summary>
        /// The largest adaptive step whose stages sample every phase mismatch the nonlinear term drives strongly enough to matter at the
        /// step tolerance (carrier-resolved fields).
        /// In the interaction picture the drive of state entry j turns at its mismatch D_j = |Im L_j - (omega_j / omega_c) Im L_c| (the linear
        /// rate of the entry against that of a wave moving with the carrier's phase: harmonics and other mixing products of waves near the
        /// carrier carry the latter). The ERK4(3)-IP stages sit at 0, h/2 and h, so where D_j h / 2 reaches a multiple of 2 pi they see the turning
        /// drive as constant, and the embedded error estimate misses the step's error: a carrier-resolved fibre (third harmonic D = 2e5 rad/m)
        /// accepted steps of 7.1e-5 m with an estimate of 6e-8 that were 30 % shorter than steps the estimate rejected, and ended 2e-3 away
        /// from its converged field at a tolerance of 1e-6. An entry is sampled when D_j h &lt;= pi (four stage samples per turn, half the
        /// stage Nyquist limit).
        ///
        /// Which entries must be sampled is judged by the error an unsampled one can put into the step, not by whether it is driven at all.
        /// The stage combination of a step is h times a weighted mean of the stage rates (weights 1/6, 1/3, 1/3, 1/6, all positive), so its
        /// increment of entry j is at most |N_j| h; the true increment, the integral of N_j e^(i D_j z) over the step, is at most
        /// 2 |N_j| / D_j &lt; (2 / pi) |N_j| h once D_j h &gt; pi. An unsampled entry therefore errs by at most (1 + 2 / pi) |N_j| h, and the
        /// embedded estimate does not see it. The step accepts a local error of <paramref name="tolerance"/> x ||a|| (relative 2-norm over
        /// the state, as the error estimate), so the unsampled entries are harmless when (1 + 2 / pi) h ||N_unsampled|| &lt;= tolerance ||a||,
        /// the same local error the step accepts from its own truncation. This returns the largest h for which that holds, with
        /// unsampled = {j : D_j h &gt; pi}; infinity when nothing turns. A weak wave generated far out (the seventh harmonic of a silica plate,
        /// 112 nm, D = 5e9 rad/m, at 5e-12 of the field) is then not sampled, because what it could add in a step is far below the tolerance,
        /// while the third harmonic of a fibre (|N_3| h / ||a|| about 5e-4) is. The rate is the operator's own N(a), so bins the problem
        /// does not drive (the negative-frequency half of a real field, bands above the dealiasing limit) carry no weight. A criterion on
        /// the drive alone (every bin driven above tolerance x its peak) followed the weakest lit band: 491779 steps for 0.5 mm of silica
        /// with n4, where this criterion takes 1442 and ends 3e-8 from the converged field.
        /// </summary>
        /// <param name="nonlinearRate">N(a) at the state, per entry (the stepper's FSAL rate).</param>
        /// <param name="stateNorm">||a||, the 2-norm of the state.</param>
        /// <param name="omegaOfEntry">Absolute angular frequency of state entry j (rad/s).</param>
        /// <param name="carrierEntry">The state entry of the carrier.</param>
        public static double MismatchStepCap(Complex[] linearRate, Complex[] nonlinearRate, double stateNorm, Func<int, double> omegaOfEntry, int carrierEntry, double tolerance)
            => new MismatchCap(linearRate, omegaOfEntry, carrierEntry).Cap(nonlinearRate, stateNorm, tolerance);

        /// <summary><see cref="MismatchStepCap"/> for one element: the mismatches D_j depend on the linear rate only, so they are sorted
        /// once here, and each evaluation is one pass over the entries (largest mismatch first, stopping where no larger step can follow).</summary>
        public sealed class MismatchCap
        {
            private readonly int[] _entry;      // entries with D > 0, largest D first
            private readonly double[] _d;

            public MismatchCap(Complex[] linearRate, Func<int, double> omegaOfEntry, int carrierEntry)
            {
                double wc = omegaOfEntry(carrierEntry), imC = linearRate[carrierEntry].Imaginary;
                var d = new List<double>(); var e = new List<int>();
                if (wc > 0)
                    for (int j = 0; j < linearRate.Length; j++)
                    {
                        double dj = Math.Abs(linearRate[j].Imaginary - omegaOfEntry(j) / wc * imC);
                        if (dj > 0) { d.Add(-dj); e.Add(j); }   // negated: ascending sort = largest mismatch first
                    }
                _d = d.ToArray(); _entry = e.ToArray();
                Array.Sort(_d, _entry);
                for (int k = 0; k < _d.Length; k++) _d[k] = -_d[k];
            }

            /// <summary>The cap for the rate N(a) of a state of 2-norm <paramref name="stateNorm"/> at the step tolerance.</summary>
            public double Cap(Complex[] nonlinearRate, double stateNorm, double tolerance)
            {
                if (!(stateNorm > 0)) return double.PositiveInfinity;
                // with the unsampled entries those of the largest mismatches so far (their ||N|| = sqrt(s)), h may reach pi / D of the
                // next driven one and the error bound; every such h is admissible and every admissible h is one of them, so the cap is the
                // largest. The error bound only falls as entries join, so once it is below the best step none that follows can be longer.
                double budget = tolerance * stateNorm / (1 + 2 / Math.PI), s = 0, best = 0;
                bool driven = false;
                for (int k = 0; k < _d.Length; k++)
                {
                    var r = nonlinearRate[_entry[k]];
                    double m2 = r.Real * r.Real + r.Imaginary * r.Imaginary;
                    if (!(m2 > 0)) continue;   // not driven (the negative-frequency half of a real field): no weight
                    driven = true;
                    double byError = s > 0 ? budget / Math.Sqrt(s) : double.PositiveInfinity;
                    if (byError <= best) return best;
                    best = Math.Max(best, Math.Min(Math.PI / _d[k], byError));
                    s += m2;
                }
                if (!driven) return double.PositiveInfinity;
                return Math.Max(best, budget / Math.Sqrt(s));
            }
        }

        private static double StaticLimit(IPropagationProblem p, StepperSettings st)
            => p is IStaticRate s && s.StaticPhaseRate > 0 ? 0.2 / s.StaticPhaseRate : double.PositiveInfinity;   // linear terms: RK4 is accurate to ~1e-5 at 0.2 rad per step

        private static Complex[] ExpL(Complex[] L, double h) { var r = new Complex[L.Length]; ComplexKernels.Exp(L, h, r); return r; }

        private static void Mul(Complex[] a, Complex[] b, Complex[] dst) => ComplexKernels.Multiply(a, b, dst);
        private static Complex[] Axpy(Complex[] y, double s, Complex[] x) { var r = new Complex[y.Length]; ComplexKernels.Axpy(y, s, x, r); return r; }

        private static double Norm(Complex[] a) { double s = 0; for (int i = 0; i < a.Length; i++) s += a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary; return Math.Sqrt(s); }

        /// <summary>Propagate with the current compute back-end (CPU unless the run selected another that supports the problem).</summary>
        public static Complex[] Propagate(IPropagationProblem p, Complex[] a0, StepperSettings st, StepStatistics stats, Action<double> progress = null)
        {
            var b = ComputeBackends.Current;
            if (b != null && !(b is CpuBackend) && stats.OnSnapshot != null)
            {
                stats.Notes.Add(b.Name + ": z snapshots (outputs.zSnapshots) are taken by the CPU stepper; ran on the CPU");
                return PropagateCpu(p, a0, st, stats, progress);
            }
            if (b != null && !(b is CpuBackend))
            {
                if (b is AutoBackend) return b.Propagate(p, a0, st, stats, progress);
                if (b.Supports(p)) { stats.Notes.Add("compute back-end: " + b.Name); return b.Propagate(p, a0, st, stats, progress); }
                string why = (b as IDeviceBackend)?.WhyNot(p);
                if (why != null && why.StartsWith(ComputeSettings.GpuMemoryLimitReason, StringComparison.Ordinal))   // an explicit back-end does not quietly fall back from a limit the user set
                    throw new Models.ModelException("compute.gpuMemoryLimitBytes: the " + b.Name + " back-end refuses this element: " + why.Substring(ComputeSettings.GpuMemoryLimitReason.Length + 1).TrimStart()
                        + " Raise compute.gpuMemoryLimitBytes, use compute.backend \"auto\" (runs the element on the CPU) or \"cpu\", or shrink the grid (grid.maxN, the bandwidth, transverse points).");
                stats.Notes.Add(b.Name + ": " + (why ?? "this element is not supported") + "; ran on the CPU");
            }
            return PropagateCpu(p, a0, st, stats, progress);
        }

        /// <summary>The managed CPU steppers.</summary>
        public static Complex[] PropagateCpu(IPropagationProblem p, Complex[] a0, StepperSettings st, StepStatistics stats, Action<double> progress = null)
        {
            if (p is ISampledSignals ss && ss.SampledSignals != null && stats != null)
            {
                foreach (var n in ss.SampledSignals.SamplingNotes) if (!stats.Notes.Contains(n)) stats.Notes.Add(n);
                foreach (var w in ss.SampledSignals.SamplingWarnings) if (!stats.Warnings.Contains(w)) stats.Warnings.Add(w);
            }
            if (string.Equals(st.Method, "rk4ip", StringComparison.OrdinalIgnoreCase) || string.Equals(st.Method, "fixed", StringComparison.OrdinalIgnoreCase))
                return FixedRk4Ip(p, a0, st, stats, progress);
            return AdaptiveErk43Ip(p, a0, st, stats, progress);
        }

        /// <summary>Step limit from the beam-size variation: |ln A(z+h)/A(z)| &lt;= limit.</summary>
        private static double AreaLimitedStep(IPropagationProblem p, double z, double h, double limit)
        {
            for (int it = 0; it < 40; it++)
            {
                double a0 = p.AreaAt(z), a1 = p.AreaAt(z + h), am = p.AreaAt(z + 0.5 * h);
                if (a0 <= 0 || a1 <= 0) return h;
                double v = Math.Abs(Math.Log(am / a0)) + Math.Abs(Math.Log(a1 / am));
                if (v <= limit) return h;
                h *= 0.5;
            }
            return h;
        }

        /// <summary>Classic RK4IP with a fixed step count chosen from the estimated B-integral and beam variation.</summary>
        public static Complex[] FixedRk4Ip(IPropagationProblem p, Complex[] a0, StepperSettings st, StepStatistics stats, Action<double> progress)
        {
            int n = p.Length;
            var tmp = new Complex[n];
            double peakRate = p.Nonlinear(a0, 0, tmp);
            int steps = st.FixedSteps;
            if (steps <= 0)
            {
                double b = 2.0 * peakRate * p.LengthM;
                long fromB = (long)Math.Ceiling(b / Math.Max(1e-9, st.MaxNonlinearPhasePerStepRad));
                double logVar = 0; int samples = 1001; double prev = p.AreaAt(0);
                for (int i = 1; i < samples; i++) { double ar = p.AreaAt(p.LengthM * i / (samples - 1)); if (ar > 0 && prev > 0) logVar += Math.Abs(Math.Log(ar / prev)); prev = ar; }
                long fromA = (long)Math.Ceiling(logVar / Math.Max(1e-6, st.MaxAreaChangePerStep));
                long fromMax = double.IsInfinity(st.MaxStepM) ? 1 : (long)Math.Ceiling(p.LengthM / st.MaxStepM);
                double hs = StaticLimit(p, st); if (!double.IsInfinity(hs)) fromMax = Math.Max(fromMax, (long)Math.Ceiling(p.LengthM / hs));
                steps = (int)Math.Min(st.MaxSteps, Math.Max(1, Math.Max(fromB, Math.Max(fromA, fromMax))));
            }
            int nSnap = stats.OnSnapshot != null && stats.SnapshotZ != null ? stats.SnapshotZ.Length : 0;
            int perSnap = 0;
            if (nSnap > 0)
            {
                // equally spaced snapshots: a whole number of steps between them, so every snapshot lies on a step boundary
                // (rounded up so the step count the estimate asked for is kept, but never beyond MaxSteps: then rounded down; with more
                // snapshots than MaxSteps one step per interval is the least that can place them, and it is noted)
                perSnap = Math.Max(1, (int)Math.Ceiling(steps / (double)nSnap));
                if (st.FixedSteps <= 0 && perSnap * (long)nSnap > st.MaxSteps) perSnap = Math.Max(1, st.MaxSteps / nSnap);
                steps = perSnap * nSnap;
                if (st.FixedSteps <= 0 && steps > st.MaxSteps)
                    stats.Notes.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} z snapshots need at least {0} steps, more than stepper.maxSteps = {1}: used {0} steps. Raise stepper.maxSteps or ask for fewer snapshots.", nSnap, st.MaxSteps));
            }
            double h = p.LengthM / steps;
            var half = ExpL(p.LinearRate, 0.5 * h);
            var a = (Complex[])a0.Clone();
            var k = new Complex[n];
            int every = Math.Max(1, steps / 200);
            stats.Method = "rk4ip (fixed)";
            stats.BIntegralPulseAveragedRad = 0;   // accumulated below (NaN when the problem does not report its mean-to-peak ratio)
            if (p is IBreakpoints bpf && bpf.NextBreakpoint(0) < p.LengthM) stats.Notes.Add(FixedStepsIgnoreBreakpoints);
            // B-integral per step by Simpson's rule (BIntegralStep): start and middle rates from the step's own stages, the end rate from the
            // next step's first stage (after the last step: one extra evaluation of the output state)
            double open0 = 0, open0R = 0, openM = 0, openMR = 0;
            void CloseStep(double pkEnd, double rkEnd)
            {
                stats.BIntegralRad += BIntegralStep(open0, openM, pkEnd, h);
                stats.BIntegralPulseAveragedRad += BIntegralStep(open0R, openMR, pkEnd * rkEnd, h);
            }
            for (int s = 0; s < steps; s++)
            {
                double z = s * h;
                var aI = new Complex[n]; Mul(half, a, aI);
                double pk = p.Nonlinear(a, z, k);
                double rk = MeanToPeak(p);
                if (s > 0) CloseStep(pk, rk);   // the start of this step is the end of the previous one
                var k1 = new Complex[n]; Mul(half, k, k1);
                double pk2 = p.Nonlinear(Axpy(aI, 0.5 * h, k1), z + 0.5 * h, k); double rk2 = MeanToPeak(p); var k2 = (Complex[])k.Clone();
                double pk3 = p.Nonlinear(Axpy(aI, 0.5 * h, k2), z + 0.5 * h, k); double rk3 = MeanToPeak(p); var k3 = (Complex[])k.Clone();
                var t4 = Axpy(aI, h, k3); Mul(half, t4, t4);
                p.Nonlinear(t4, z + h, k); var k4 = k;
                var beta = new Complex[n];
                for (int i = 0; i < n; i++) beta[i] = aI[i] + h / 6.0 * (k1[i] + 2.0 * k2[i] + 2.0 * k3[i]);
                Mul(half, beta, beta);
                for (int i = 0; i < n; i++) a[i] = beta[i] + h / 6.0 * k4[i];
                k = new Complex[n];
                stats.AcceptedZ?.Add(z + h);
                stats.Accepted++; open0 = pk; open0R = pk * rk; openM = 0.5 * (pk2 + pk3); openMR = 0.5 * (pk2 * rk2 + pk3 * rk3);   // closed by the next start
                stats.MinStepM = Math.Min(stats.MinStepM, h); stats.MaxStepM = Math.Max(stats.MaxStepM, h);
                if (nSnap > 0 && (s + 1) % perSnap == 0) { int ks = (s + 1) / perSnap - 1; stats.OnSnapshot(ks, stats.SnapshotZ[ks], (Complex[])a.Clone()); }
                if (progress != null && ((s + 1) % every == 0 || s == steps - 1)) progress((s + 1.0) / steps);
            }
            { double pkEnd = p.Nonlinear(a, p.LengthM, tmp); CloseStep(pkEnd, MeanToPeak(p)); }
            return a;
        }

        /// <summary>
        /// Embedded ERK4(3)-IP with first-same-as-last (Balac &amp; Mahe, Comput. Phys. Commun. 184, 1211 (2013)):
        /// the 4th-order RK4IP solution A4 and a 3rd-order companion A3 = beta + h/30 (2 k4 + 3 k5), k5 = N(A4),
        /// share all stages; the relative difference |A4 - A3| / |A4| controls the step
        /// (h_new = h min(2, max(0.5, 0.9 (tol/err)^(1/4)))). k5 is reused as the next step's k1 (FSAL).
        /// </summary>
        /// <summary>An adaptive step whose end falls within this fraction of a step before a breakpoint (QPM domain wall) is stretched onto
        /// the wall, so no sliver step is left (the next step starts at least this fraction of a step away from the wall).</summary>
        public const double WallSnapFraction = 0.1;

        /// <summary>
        /// The B-integral of one step, Simpson's rule h/6 (r0 + 4 rMid + r1) over the peak rates at the start, the middle and the end of the step.
        /// rMid is the mean of the second and third RK stages, both at mid-step: for a step of nonlinear phase phi their |A|^2 is
        /// (1 + phi^2/4) and (1 - phi^2/4 + ...) times the true value, so the mean is exact to O(phi^4) (either stage alone biases B by
        /// phi^2/6). The trapezoid rule used before missed the curvature of a focused beam's 1/A_eff(z) near the waist, where the area-limited
        /// step is longest: a 0.55 m argon cell with z_R = 62 mm read B 0.05 % low at the default tolerance (the field was right; only the
        /// reported B was low). The rates come from stages the stepper evaluates anyway: no extra nonlinear evaluation.
        /// </summary>
        public static double BIntegralStep(double r0, double rMid, double r1, double h) => h / 6.0 * (r0 + 4.0 * rMid + r1);

        /// <summary>Mean-to-peak index ratio of the last nonlinear evaluation, NaN when the problem does not report it.</summary>
        private static double MeanToPeak(IPropagationProblem p) => p is IMeanIndexChange m ? m.LastMeanToPeak : double.NaN;

        public static Complex[] AdaptiveErk43Ip(IPropagationProblem p, Complex[] a0, StepperSettings st, StepStatistics stats, Action<double> progress)
        {
            int n = p.Length;
            double L = p.LengthM;
            var a = (Complex[])a0.Clone();
            var kN = new Complex[n];
            double pk = p.Nonlinear(a, 0, kN); // N(A) at z = 0 (FSAL seed)
            double rk = MeanToPeak(p);
            double h = pk > 0 ? Math.Min(L, st.MaxNonlinearPhasePerStepRad / pk) : L;
            h = Math.Min(h, st.MaxStepM);
            double z = 0;
            var bp = p as IBreakpoints;
            Complex[] half = new Complex[n], aI = new Complex[n], k1 = new Complex[n], k2 = new Complex[n], k3 = new Complex[n], k4 = new Complex[n],
                      k5 = new Complex[n], tmp = new Complex[n], beta = new Complex[n], a4 = new Complex[n];
            stats.Method = "erk4(3)-ip (adaptive, tol " + st.Tolerance.ToString("G2", System.Globalization.CultureInfo.InvariantCulture) + ")";
            stats.BIntegralPulseAveragedRad = 0;   // accumulated below (NaN when the problem does not report its mean-to-peak ratio)
            int guard = 0;
            double lastReport = 0;
            var snapZ = stats.OnSnapshot != null ? stats.SnapshotZ : null; int snapIdx = 0;
            double stateCap = st.StateStepCap != null ? st.StateStepCap(a, kN, 0, StepSafety) : double.PositiveInfinity; int sinceCap = 0;   // StepperSettings.StateStepCap
            h = Math.Min(h, stateCap);
            while (z < L * (1 - 1e-12))
            {
                if (++guard > st.MaxSteps) { stats.Notes.Add("maximum step count reached at z = " + z.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " m; finished with the last step size"); }
                h = Math.Min(h, L - z);
                h = Math.Min(h, st.MaxStepM);
                h = Math.Min(h, stateCap);
                h = Math.Min(h, StaticLimit(p, st));
                h = AreaLimitedStep(p, z, h, st.MaxAreaChangePerStep);
                h = Math.Max(h, Math.Min(st.MinStepM, L - z));
                if (snapZ != null && snapIdx < snapZ.Length)
                {
                    // end the step exactly on the next snapshot position (stretching it by up to WallSnapFraction rather than leaving a sliver)
                    double zs = snapZ[snapIdx];
                    if (zs < z + h * (1 + WallSnapFraction)) h = zs - z;
                }
                bool onWall = false;
                if (bp != null)
                {
                    double zb = bp.NextBreakpoint(z + 1e-12 * L);
                    // land on the wall, stretching the step by up to WallSnapFraction: a step that ended just short of a wall left a
                    // sliver step before it (down to 1e-9 m), and the result depended on the last bits of the step size
                    if (zb < z + h * (1 + WallSnapFraction)) { h = zb - z; onWall = true; }
                }
                if (snapZ != null && snapIdx < snapZ.Length && snapZ[snapIdx] < z + h * (1 - 1e-9)) { h = snapZ[snapIdx] - z; onWall = false; }   // a wall stretch must not carry the step past a snapshot
                double zEnd = onWall ? z + h * (1 - 1e-9) : z + h; // evaluate end-of-step stages on this side of a wall
                ComplexKernels.Exp(p.LinearRate, 0.5 * h, half);
                Mul(half, a, aI);
                Mul(half, kN, k1);
                ComplexKernels.Axpy(aI, 0.5 * h, k1, tmp); double pk2 = p.Nonlinear(tmp, z + 0.5 * h, k2); double rk2 = MeanToPeak(p);
                ComplexKernels.Axpy(aI, 0.5 * h, k2, tmp); double pk3 = p.Nonlinear(tmp, z + 0.5 * h, k3); double rk3 = MeanToPeak(p);
                double pkM = 0.5 * (pk2 + pk3), pkMR = 0.5 * (pk2 * rk2 + pk3 * rk3);   // mid-step rates for the Simpson B-integral (BIntegralStep)
                ComplexKernels.Axpy(aI, h, k3, tmp); Mul(half, tmp, tmp);
                p.Nonlinear(tmp, zEnd, k4);
                for (int i = 0; i < n; i++) beta[i] = aI[i] + h / 6.0 * (k1[i] + 2.0 * k2[i] + 2.0 * k3[i]);
                Mul(half, beta, beta);
                for (int i = 0; i < n; i++) a4[i] = beta[i] + h / 6.0 * k4[i];
                double pk5 = p.Nonlinear(a4, zEnd, k5);
                double rk5 = MeanToPeak(p);
                double num = 0;
                for (int i = 0; i < n; i++)
                {
                    var a3 = beta[i] + h / 30.0 * (2.0 * k4[i] + 3.0 * k5[i]);
                    var d = a4[i] - a3;
                    num += d.Real * d.Real + d.Imaginary * d.Imaginary;
                }
                double den = Norm(a4);
                double err = den > 0 ? Math.Sqrt(num) / den : 0.0;
                bool forced = h <= st.MinStepM * 1.0000001 || guard > st.MaxSteps;
                // the state cap holds over the step, not only at its start: a wave born inside the step (the third harmonic of the
                // entrance field) drives further bands (the fifth) that the start state cannot show, so the cap is also read on the
                // end state and its rate (a4, k5 = N(a4)), and a step longer than it is rejected (StepperSettings.StateStepCap)
                bool capCheck = st.StateStepCap != null && sinceCap + 1 >= st.StateStepCapEvery;
                bool capOk = !capCheck || forced || h <= st.StateStepCap(a4, k5, zEnd, 1.0);
                if ((err <= st.Tolerance || forced) && capOk)
                {
                    stats.Accepted++;
                    stats.BIntegralRad += BIntegralStep(pk, pkM, pk5, h);
                    stats.BIntegralPulseAveragedRad += BIntegralStep(pk * rk, pkMR, pk5 * rk5, h);
                    stats.MinStepM = Math.Min(stats.MinStepM, h); stats.MaxStepM = Math.Max(stats.MaxStepM, h);
                    stats.AcceptedZ?.Add(zEnd);
                    z += h; pk = pk5; rk = rk5;
                    { var t = a; a = a4; a4 = t; t = kN; kN = k5; k5 = t; }   // a <- a4, kN <- k5 (buffers swapped, not copied)
                    if (onWall && z < L * (1 - 1e-12)) { pk = p.Nonlinear(a, z + 1e-9 * h, kN); rk = MeanToPeak(p); } // the other side of the wall
                    if (capCheck) { stateCap = Math.Min(stateCap, st.StateStepCap(a, kN, z, StepSafety)); sinceCap = 0; } else if (st.StateStepCap != null) sinceCap++;   // kN = N(a) at z (FSAL)
                    if (forced && err > st.Tolerance && !stats.Notes.Contains("tolerance not met at minimum step")) stats.Notes.Add("tolerance not met at minimum step");
                    while (snapZ != null && snapIdx < snapZ.Length && z >= snapZ[snapIdx] - 1e-9 * L)
                    {
                        // the state a is the solution at z (taken after the wall re-evaluation above changes only the rate, not a)
                        stats.OnSnapshot(snapIdx, snapZ[snapIdx], (Complex[])a.Clone()); snapIdx++;
                    }
                    if (progress != null && (z / L - lastReport >= 0.005 || z >= L * (1 - 1e-12))) { lastReport = z / L; progress(Math.Min(1.0, z / L)); }
                }
                else stats.Rejected++;
                double factor = err > 0 ? StepSafety * Math.Pow(st.Tolerance / err, 0.25) : 2.0;
                h *= Math.Min(2.0, Math.Max(0.5, factor));
                if (!capOk) h = Math.Min(h, st.StateStepCap(a4, k5, zEnd, StepSafety));   // the retry: at most the cap of the rejected step's end
                if (guard > st.MaxSteps + 10) break;
            }
            return a;
        }
    }
}
