// Sfa.cs -- single-atom high-harmonic dipole in the strong-field approximation (Lewenstein model), a post-processor of a
// real field e(t). It is NOT coupled to propagation: no back-action on the pump and no phase matching of the harmonics.
//
// Main classes and key signatures:
//   SfaDipoleElement                     delegate Complex (double kineticMomentumAu, double ipAu): bound-free dipole d(k), atomic units
//   SfaOptions                           CentralWavelengthM, Gate / GateFlatCycles / GateRampCycles, MaxDelayCycles,
//                                        GroundStateAmplitude (per sample, optional), RegularisationAu, DipoleElement, StartTimeS
//   SfaResult                            TimeS, PositionM (x(t)), DipoleMomentCm (-e x), AngularFrequencyRadPerS, HarmonicOrder,
//                                        DipoleSpectrumMS (x(w)), EmissionSpectrum (|x(w)|^2 w^4)
//   SfaDipole.Compute(double[] fieldVPerM, double dtS, double ipEv, SfaOptions) -> SfaResult      (SI in, SI out)
//   SfaDipole.PositionAu(double[] fieldAu, double dtAu, double ipAu, ...)        -> double[]       (the kernel, atomic units)
//   SfaDipole.HydrogenLike(k, ipAu); SfaDipole.Gate(tauCycles, flat, ramp)
//   SfaDipole.PonderomotiveEnergyEv(peakFieldVPerM, w0); SfaDipole.ClassicalCutoffEv(ipEv, upEv)
//   SfaDipole.CutoffKnee(SfaResult, plateauFromOrder, plateauToOrder, ..., bandEnergies)   (the cut-off definition used by the tests: plateau meets the fall;
//     bandEnergies uses the energy per harmonic band, SfaDipole.OddHarmonicBandEnergies, instead of the line peak)
//   SfaDipole.CutoffHarmonic(SfaResult, fraction, plateauFromOrder, plateauToOrder)  (alternative: level where the envelope falls below a fraction)
//
// Equations (Lewenstein, Balcou, Ivanov, L'Huillier and Corkum, Phys. Rev. A 49, 2117 (1994), as implemented in Luna.jl
// src/SFA.jl, sfa_dipole), atomic units, field along x:
//   A(t)      = -integral_{t0}^{t} E dt'                        (vector potential, E = -dA/dt)
//   p_st(t,tau) = (1/tau) integral_{t-tau}^{t} A dt'            (stationary canonical momentum)
//   S_st(t,tau) = Ip tau + tau p_st^2 / 2 - p_st integral A dt' + (1/2) integral A^2 dt'
//               = integral_{t-tau}^{t} [ (p_st - A)^2 / 2 + Ip ] dt'
//   x(t) = i integral_0^tau_max d tau (pi / (eps + i tau / 2))^{3/2} d*(p_st - A(t)) d(p_st - A(t - tau)) E(t - tau)
//            exp(-i S_st) g(tau) a(t) a(t - tau)  + c.c.
// with g the optional sin^2 gate on the excursion time (removes long trajectories) and a the optional ground-state amplitude.
// The result is invariant under A -> -A (d is odd in k, S_st is quadratic), so the sign convention of A does not matter;
// E -> -E flips x. x(t) is the expectation value of the electron coordinate; the dipole moment is -e x.
// Hydrogen-like (1s) bound-free dipole: d(k) = i (2^{7/2} (2 Ip)^{5/4} / pi) k / (k^2 + 2 Ip)^3.
// Spectrum: x(w) = integral x(t) exp(+i w t) dt (the engine's convention E(t) = Re{A exp(-i w t)}, docs/concepts.md);
// the emitted single-atom spectrum is |x(w)|^2 w^4 (dipole acceleration, up to constant factors).
// Depletion convention: the integrand carries the ground-state AMPLITUDES at birth and at return, a(t) a(t - tau), with
// a = exp(-1/2 integral W dt) (population |a|^2 = exp(-integral W)); GroundStateAmplitudeFromRate builds it from the engine's
// quasi-static ADK / PPT rate. Luna.jl (SFA.jl) instead multiplies the POPULATIONS exp(-integral W) at birth and return (read from
// its source 2026-12-21), which is the amplitude convention with W doubled; it is available as exponent = 1.
// Cost: O(N_t N_delay) complex exponentials; the time integral is direct (no saddle-point approximation). The tau^{-3/2}
// prefactor is integrable only in the regularised form; with eps = 0 the integral starts at tau = dt (as Luna does),
// which changes the low-frequency (linear) response but not the harmonic plateau or the cut-off.
using System;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Physics
{
    /// <summary>Bound-free transition dipole d(k) of the ground state, atomic units: kinetic momentum k (a.u.), ionisation potential (hartree).</summary>
    public delegate Complex SfaDipoleElement(double kineticMomentumAu, double ipAu);

    /// <summary>Options of the strong-field-approximation dipole.</summary>
    public sealed class SfaOptions
    {
        /// <summary>Central wavelength of the driver (m): sets the cycle used by the gate and the delay limit, and the harmonic order axis.</summary>
        public double CentralWavelengthM { get; set; } = 800e-9;
        /// <summary>Apply the sin^2 gate on the excursion time (keeps the short trajectories). Default true (as Luna).</summary>
        public bool Gate { get; set; } = true;
        /// <summary>Excursion time (in driver cycles) over which the gate is fully open. Default 0.5.</summary>
        public double GateFlatCycles { get; set; } = 0.5;
        /// <summary>Excursion time (in driver cycles) over which the gate falls from 1 to 0 as sin^2. Default 0.25.</summary>
        public double GateRampCycles { get; set; } = 0.25;
        /// <summary>Longest excursion time (driver cycles) when <see cref="Gate"/> is false (hard cut). Default 3.</summary>
        public double MaxDelayCycles { get; set; } = 3.0;
        /// <summary>Optional ground-state amplitude a(t) per field sample (1 = undepleted; for a rate W, a = exp(-1/2 integral W dt)).
        /// The integrand is multiplied by a(t) a(t - tau). Null: no depletion.</summary>
        public double[] GroundStateAmplitude { get; set; }
        /// <summary>Regularisation eps (atomic units of time) of the prefactor (pi / (eps + i tau / 2))^{3/2}. Default 0.</summary>
        public double RegularisationAu { get; set; }
        /// <summary>Bound-free dipole; null: <see cref="SfaDipole.HydrogenLike"/>.</summary>
        public SfaDipoleElement DipoleElement { get; set; }
        /// <summary>Time of the first field sample (s); only sets the phase of the spectrum.</summary>
        public double StartTimeS { get; set; }
    }

    /// <summary>Output of <see cref="SfaDipole.Compute"/>.</summary>
    public sealed class SfaResult
    {
        /// <summary>Sample times (s).</summary>
        public double[] TimeS { get; internal set; }
        /// <summary>Expectation value of the electron coordinate along the field, x(t) (m).</summary>
        public double[] PositionM { get; internal set; }
        /// <summary>Single-atom dipole moment -e x(t) (C m).</summary>
        public double[] DipoleMomentCm { get; internal set; }
        /// <summary>Angular frequencies of the spectrum, 0 ... pi / dt (rad/s).</summary>
        public double[] AngularFrequencyRadPerS { get; internal set; }
        /// <summary>Angular frequency over the driver's (harmonic order).</summary>
        public double[] HarmonicOrder { get; internal set; }
        /// <summary>x(w) = integral x(t) exp(+i w t) dt (m s).</summary>
        public Complex[] DipoleSpectrumMS { get; internal set; }
        /// <summary>|x(w)|^2 w^4 (m^2 s^-2): proportional to the emitted single-atom spectrum.</summary>
        public double[] EmissionSpectrum { get; internal set; }
        /// <summary>Driver angular frequency (rad/s).</summary>
        public double CarrierAngularFrequencyRadPerS { get; internal set; }
    }

    /// <summary>Strong-field-approximation (Lewenstein) single-atom dipole: kernel in atomic units, SI wrapper, cut-off helpers.</summary>
    public static class SfaDipole
    {
        /// <summary>Atomic unit of time (s), CODATA 2018.</summary>
        public const double AuTimeS = 2.4188843265857e-17;
        /// <summary>Atomic unit of electric field (V/m), CODATA 2018.</summary>
        public const double AuFieldVPerM = 5.14220674763e11;
        /// <summary>Bohr radius (m), CODATA 2018.</summary>
        public const double AuLengthM = 5.29177210903e-11;
        /// <summary>Hartree (eV), CODATA 2018.</summary>
        public const double HartreeEv = 27.211386245988;
        /// <summary>Elementary charge (C).</summary>
        public const double ElementaryChargeC = 1.602176634e-19;
        private const double HbarEvS = 6.582119569e-16;

        /// <summary>Hydrogen-like 1s bound-free dipole, d(k) = i (2^{7/2} (2 Ip)^{5/4} / pi) k / (k^2 + 2 Ip)^3 (a.u.).</summary>
        public static Complex HydrogenLike(double k, double ipAu)
        {
            double alpha = 2 * ipAu, q = k * k + alpha;
            return new Complex(0, Math.Pow(2, 3.5) * Math.Pow(alpha, 1.25) / Math.PI * k / (q * q * q));
        }

        /// <summary>sin^2 gate of the excursion time: 1 up to <paramref name="flatCycles"/>, sin^2 down to 0 at flat + ramp, 0 beyond
        /// (Luna.jl sine_squared_gate).</summary>
        public static double Gate(double tauCycles, double flatCycles, double rampCycles)
        {
            if (tauCycles <= flatCycles) return 1.0;
            if (tauCycles >= flatCycles + rampCycles) return 0.0;
            double s = Math.Cos(0.5 * Math.PI * (tauCycles - flatCycles) / rampCycles);
            return s * s;
        }

        /// <summary>Ponderomotive energy U_p = e^2 E0^2 / (4 m w0^2) (eV) of a field of peak amplitude E0 (V/m) at w0 (rad/s).</summary>
        public static double PonderomotiveEnergyEv(double peakFieldVPerM, double angularFrequencyRadPerS)
        {
            double e0 = peakFieldVPerM / AuFieldVPerM, w = angularFrequencyRadPerS * AuTimeS;
            return e0 * e0 / (4 * w * w) * HartreeEv;
        }

        /// <summary>Semi-classical cut-off photon energy Ip + 3.17 U_p (eV) (Corkum 1993).</summary>
        public static double ClassicalCutoffEv(double ipEv, double upEv) => ipEv + 3.17 * upEv;

        /// <summary>Kernel: x(t) (bohr) for a real field (a.u.) sampled every <paramref name="dtAu"/>; field zero before the first sample.</summary>
        public static double[] PositionAu(double[] fieldAu, double dtAu, double ipAu, double cycleAu, bool gate, double flatCycles,
            double rampCycles, double maxDelayCycles, double[] amplitude, double epsAu, SfaDipoleElement dipole)
        {
            if (fieldAu == null || fieldAu.Length < 2) throw new ArgumentException("SFA: the field needs at least 2 samples.");
            if (!(dtAu > 0) || !(ipAu > 0) || !(cycleAu > 0)) throw new ArgumentException("SFA: the time step, ionisation potential and driver period must be positive.");
            if (amplitude != null && amplitude.Length != fieldAu.Length)
                throw new ArgumentException($"SFA: the ground-state amplitude has {amplitude.Length} samples, the field {fieldAu.Length}; give one value per field sample.");
            dipole ??= HydrogenLike;
            int n = fieldAu.Length;
            // A = -integral E, and the running integrals of A and A^2 (trapezoid)
            var a = new double[n]; var ia = new double[n]; var ia2 = new double[n];
            for (int i = 1; i < n; i++)
            {
                a[i] = a[i - 1] - 0.5 * dtAu * (fieldAu[i] + fieldAu[i - 1]);
                ia[i] = ia[i - 1] + 0.5 * dtAu * (a[i] + a[i - 1]);
                ia2[i] = ia2[i - 1] + 0.5 * dtAu * (a[i] * a[i] + a[i - 1] * a[i - 1]);
            }
            double maxTau = gate ? (flatCycles + rampCycles) * cycleAu : maxDelayCycles * cycleAu;
            int m = Math.Max(1, (int)Math.Floor(maxTau / dtAu));
            // per-delay prefactor (pi / (eps + i tau / 2))^{3/2} g(tau) dt, trapezoid weight 1/2 at the far end
            var pref = new Complex[m + 1];
            for (int j = 1; j <= m; j++)
            {
                double tau = j * dtAu;
                Complex b = Complex.Pow(Math.PI / new Complex(epsAu, 0.5 * tau), 1.5);
                double g = gate ? Gate(tau / cycleAu, flatCycles, rampCycles) : 1.0;
                pref[j] = b * g * dtAu * (j == m ? 0.5 : 1.0);
            }
            var x = new double[n];
            Parallel.For(1, n, k =>
            {
                Complex sum = Complex.Zero;
                double ak = amplitude == null ? 1.0 : amplitude[k];
                int jMax = Math.Min(k, m);
                for (int j = 1; j <= jMax; j++)
                {
                    if (pref[j] == Complex.Zero) continue;
                    int b = k - j; double tau = j * dtAu;
                    double intA = ia[k] - ia[b], intA2 = ia2[k] - ia2[b];
                    double p = intA / tau;
                    double s = ipAu * tau + 0.5 * tau * p * p - p * intA + 0.5 * intA2;
                    Complex dr = Complex.Conjugate(dipole(p - a[k], ipAu)), db = dipole(p - a[b], ipAu);
                    double weight = fieldAu[b] * (amplitude == null ? 1.0 : ak * amplitude[b]);
                    sum += pref[j] * dr * db * weight * new Complex(Math.Cos(s), -Math.Sin(s));
                }
                // x = i * integral + c.c. = 2 Re(i * integral) = -2 Im(integral)
                x[k] = -2 * sum.Imaginary;
            });
            return x;
        }

        /// <summary>SFA dipole of a real field (V/m) sampled every <paramref name="dtS"/> (s) for an atom of ionisation potential
        /// <paramref name="ipEv"/> (eV); returns x(t), -e x(t) and the spectrum |x(w)|^2 w^4.</summary>
        public static SfaResult Compute(double[] fieldVPerM, double dtS, double ipEv, SfaOptions options = null)
        {
            options ??= new SfaOptions();
            if (!(options.CentralWavelengthM > 0)) throw new ArgumentException("SFA: CentralWavelengthM must be positive (m).");
            if (!(dtS > 0)) throw new ArgumentException("SFA: the time step dtS must be positive (s).");
            if (!(ipEv > 0)) throw new ArgumentException("SFA: the ionisation potential ipEv must be positive (eV).");
            int n = fieldVPerM.Length;
            double w0 = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / options.CentralWavelengthM;
            var eAu = new double[n];
            for (int i = 0; i < n; i++) eAu[i] = fieldVPerM[i] / AuFieldVPerM;
            double dtAu = dtS / AuTimeS, cycleAu = 2 * Math.PI / (w0 * AuTimeS);
            var xAu = PositionAu(eAu, dtAu, ipEv / HartreeEv, cycleAu, options.Gate, options.GateFlatCycles, options.GateRampCycles,
                options.MaxDelayCycles, options.GroundStateAmplitude, options.RegularisationAu, options.DipoleElement);

            var t = new double[n]; var xm = new double[n]; var dm = new double[n];
            for (int i = 0; i < n; i++)
            {
                t[i] = options.StartTimeS + i * dtS;
                xm[i] = xAu[i] * AuLengthM;
                dm[i] = -ElementaryChargeC * xm[i];
            }
            // x(w) = integral x(t) exp(+i w t) dt on w_k = 2 pi k / (N dt), k = 0 ... N/2
            var buf = new Complex[n];
            for (int i = 0; i < n; i++) buf[i] = xm[i];
            ComplexFft.TransformInPlace(buf, exponentSign: +1, normalize: false);
            int nw = n / 2 + 1;
            var w = new double[nw]; var h = new double[nw]; var xs = new Complex[nw]; var em = new double[nw];
            for (int k = 0; k < nw; k++)
            {
                w[k] = 2 * Math.PI * k / (n * dtS);
                h[k] = w[k] / w0;
                xs[k] = buf[k] * dtS * Complex.Exp(new Complex(0, w[k] * options.StartTimeS));
                double w2 = w[k] * w[k];
                em[k] = xs[k].Magnitude * xs[k].Magnitude * w2 * w2;
            }
            return new SfaResult
            {
                TimeS = t, PositionM = xm, DipoleMomentCm = dm, AngularFrequencyRadPerS = w, HarmonicOrder = h,
                DipoleSpectrumMS = xs, EmissionSpectrum = em, CarrierAngularFrequencyRadPerS = w0,
            };
        }

        /// <summary>Ground-state amplitude a(t) = exp(-<paramref name="exponent"/> integral_0^t W dt') per field sample, built from the engine's
        /// quasi-static ionisation rate W(|E(t)|) (<see cref="IIonizationRate.StaticRate"/>, 1/s per neutral; ADK or the static limit of PPT),
        /// integrated by the trapezoid rule from the first sample. exponent = 1/2 (default) gives the amplitude the kernel needs, so the
        /// population is |a|^2 = exp(-integral W). exponent = 1 reproduces Luna.jl's convention (population exp(-integral W) used as the
        /// factor at each end, i.e. the dipole carries exp(-integral W) at birth and at return, the square of the amplitude convention).</summary>
        public static double[] GroundStateAmplitudeFromRate(double[] fieldVPerM, double dtS, IIonizationRate rate, double exponent = 0.5)
        {
            if (fieldVPerM == null || rate == null) throw new ArgumentException("SFA: the field and the ionisation rate are required.");
            int n = fieldVPerM.Length; var a = new double[n];
            double cum = 0, prev = rate.StaticRate(Math.Abs(fieldVPerM[0]));
            if (double.IsNaN(prev)) throw new ArgumentException("SFA: the ionisation rate has no quasi-static limit (" + rate.Description + "); use ADK or PPT.");
            a[0] = 1.0;
            for (int i = 1; i < n; i++)
            {
                double w = rate.StaticRate(Math.Abs(fieldVPerM[i]));
                cum += 0.5 * dtS * (w + prev); prev = w;
                a[i] = Math.Exp(-exponent * cum);
            }
            return a;
        }

        /// <summary>Peak of the emission spectrum in the band [q - 1, q + 1] of harmonic order around each odd order q (index q).</summary>
        public static double[] OddHarmonicPeaks(SfaResult r, int maxOrder)
        {
            var peaks = new double[maxOrder + 2];
            for (int q = 1; q <= maxOrder; q += 2)
            {
                double best = 0;
                for (int k = 0; k < r.HarmonicOrder.Length; k++)
                    if (r.HarmonicOrder[k] >= q - 1 && r.HarmonicOrder[k] < q + 1) best = Math.Max(best, r.EmissionSpectrum[k]);
                peaks[q] = best;
            }
            return peaks;
        }

        /// <summary>Cut-off harmonic order: the plateau level is the geometric mean of the odd-harmonic peaks (<see cref="OddHarmonicPeaks"/>)
        /// with orders in [<paramref name="plateauFromOrder"/>, <paramref name="plateauToOrder"/>]; the cut-off is the highest order
        /// where the peak envelope falls below <paramref name="fraction"/> times that level, interpolated linearly in log(peak)
        /// between the last odd order above and the next one below.</summary>
        public static double CutoffHarmonic(SfaResult r, double fraction, double plateauFromOrder, double plateauToOrder)
        {
            int maxOrder = (int)Math.Floor(r.HarmonicOrder[r.HarmonicOrder.Length - 1]) - 2;
            var peaks = OddHarmonicPeaks(r, maxOrder);
            double logSum = 0; int count = 0;
            for (int q = 1; q <= maxOrder; q += 2)
                if (q >= plateauFromOrder && q <= plateauToOrder && peaks[q] > 0) { logSum += Math.Log(peaks[q]); count++; }
            if (count == 0) throw new ArgumentException("SFA: no harmonic in the plateau range.");
            double level = Math.Log(fraction) + logSum / count;
            int last = -1;
            for (int q = 1; q <= maxOrder; q += 2) if (peaks[q] > 0 && Math.Log(peaks[q]) >= level) last = q;
            if (last < 0 || last + 2 > maxOrder) return double.NaN;
            double l1 = Math.Log(peaks[last]), l2 = Math.Log(Math.Max(peaks[last + 2], 1e-300));
            return last + 2 * (l1 - level) / (l1 - l2);
        }

        /// <summary>Emitted energy of the emission spectrum summed over the band [q - 1, q + 1) of harmonic order around each odd order q (index q).
        /// Unlike the peak (<see cref="OddHarmonicPeaks"/>) it does not depend on the width of the harmonic line, and it is additive: the band
        /// energies of a sum of spectra are the sums of their band energies.</summary>
        public static double[] OddHarmonicBandEnergies(SfaResult r, int maxOrder)
        {
            var bands = new double[maxOrder + 2];
            for (int q = 1; q <= maxOrder; q += 2)
                for (int k = 0; k < r.HarmonicOrder.Length; k++)
                    if (r.HarmonicOrder[k] >= q - 1 && r.HarmonicOrder[k] < q + 1) bands[q] += r.EmissionSpectrum[k];
            return bands;
        }

        /// <summary>Cut-off as the KNEE of the spectrum: the harmonic order where the plateau level (geometric mean of the odd-order peaks
        /// in [<paramref name="plateauFromOrder"/>, <paramref name="plateauToOrder"/>]) meets a straight line fitted to log(peak) against
        /// order over the exponential fall, taken as the odd orders whose peak lies between <paramref name="fallUpperFraction"/> and
        /// <paramref name="fallLowerFraction"/> of the plateau level (after the first order that drops below the upper fraction).
        /// With <paramref name="bandEnergies"/> the level of each order is its band energy (<see cref="OddHarmonicBandEnergies"/>) instead of
        /// its peak: for a pulse whose intensity changes in time the harmonic lines broaden, which lowers the peaks near the cut-off but not the
        /// band energies (docs/reference/instruments.md, `sfaSpectrum`).</summary>
        public static double CutoffKnee(SfaResult r, double plateauFromOrder, double plateauToOrder,
            double fallUpperFraction = 0.1, double fallLowerFraction = 1e-5, bool bandEnergies = false)
        {
            int maxOrder = (int)Math.Floor(r.HarmonicOrder[r.HarmonicOrder.Length - 1]) - 2;
            return CutoffKnee(bandEnergies ? OddHarmonicBandEnergies(r, maxOrder) : OddHarmonicPeaks(r, maxOrder), plateauFromOrder, plateauToOrder, fallUpperFraction, fallLowerFraction);
        }

        /// <summary>The knee of <see cref="CutoffKnee(SfaResult, double, double, double, double, bool)"/> from levels already reduced to one
        /// value per odd order (index q, as <see cref="OddHarmonicPeaks"/> or <see cref="OddHarmonicBandEnergies"/> return them).</summary>
        public static double CutoffKnee(double[] levels, double plateauFromOrder, double plateauToOrder,
            double fallUpperFraction = 0.1, double fallLowerFraction = 1e-5)
        {
            int maxOrder = levels.Length - 2;
            var peaks = levels;
            double logSum = 0; int count = 0;
            for (int q = 1; q <= maxOrder; q += 2)
                if (q >= plateauFromOrder && q <= plateauToOrder && peaks[q] > 0) { logSum += Math.Log(peaks[q]); count++; }
            if (count == 0) throw new ArgumentException("SFA: no harmonic in the plateau range.");
            double plateau = logSum / count, hi = plateau + Math.Log(fallUpperFraction), lo = plateau + Math.Log(fallLowerFraction);
            // first odd order above the plateau window whose peak is below the upper level; the fall is monotone from there
            int start = -1;
            for (int q = (int)plateauToOrder | 1; q <= maxOrder; q += 2) if (peaks[q] > 0 && Math.Log(peaks[q]) < hi) { start = q; break; }
            if (start < 0) return double.NaN;
            double sx = 0, sy = 0, sxx = 0, sxy = 0; int m = 0;
            for (int q = start; q <= maxOrder; q += 2)
            {
                if (!(peaks[q] > 0)) break;
                double y = Math.Log(peaks[q]);
                if (y < lo) break;
                sx += q; sy += y; sxx += (double)q * q; sxy += q * y; m++;
            }
            if (m < 3) return double.NaN;
            double slope = (m * sxy - sx * sy) / (m * sxx - sx * sx), icpt = (sy - slope * sx) / m;
            if (!(slope < 0)) return double.NaN;
            return (plateau - icpt) / slope;
        }

        /// <summary>Photon energy (eV) of harmonic order q of a driver of central wavelength <paramref name="wavelengthM"/>.</summary>
        public static double HarmonicEnergyEv(double q, double wavelengthM)
            => q * HbarEvS * 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / wavelengthM;
    }
}
