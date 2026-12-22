// SingleShotPropagation.cs -- the crystal of the single-shot cross-correlator propagated with the chi(2) stepper ("model": "propagated" of
// instrument "singleShotCorrelator"; design: docs/design/architecture.md).
//
// What it does: the pulse under test (PT, carrier w_T) and the sampling pulse (S, w_S) cross inside the crystal at the angles a and b to the
// signal direction z. Each camera column x (a line along z) is an independent 1-D three-wave sum-frequency problem (Chi2Problem, no
// transverse basis) of PT, S and the signal at w_3 = w_T + w_S, stepped with fixed-step RK4IP over the crystal length L:
//   - each input keeps its tangential wave number through the entrance face (normal to z): k_x,j(w) = (w / w_j) k_j(w_j) sin(angle_j),
//     k_z,j(w) = sqrt(k_j(w)^2 - k_x,j(w)^2), so dk_z/dw = (n_g - n sin^2 a) / (c cos a) (the depth term of SingleShotGeometry); the
//     signal travels along z, k_z,3 = k_3(w); the frame moves with the signal's group velocity;
//   - the sampling pulse is delayed by tau(x) at mid-depth (each input starts shifted back by half its walk relative to the signal);
//   - phase mismatch dk0 at the carriers (0 without a phase-matching type: the crystal is taken as angle-tuned), coupling G = d_eff sqrt(2 / (eps0 c^3 n_T n_S n_3)) / sqrt(cos a cos b) (the fields carry
//     the flux through the z plane, I cos(angle)), n_3 = |k_T + k_S| c / w_3 (or the signal's own index), beams flat over W x H unless
//     per-run amplitude factors give their profiles; the (1 + Omega / w) factor on the coupling (frequencyFactor); no chi(3), no plasma.
//     The signal's transverse wave number off its carrier is taken as zero.
// The thin, undepleted limit gives the signal fluence F_3(tau) = (w_3 G L)^2 integral F_T(t) F_S(t - tau) dt / (cos a cos b), with F_j the
// power per overlap area: the analytic correlation.
// The grid is the instrument's, padded to 2N (a linear correlation) and refined by 2 or 4 until the sum-frequency spectrum fits.
//
// Main classes and signatures:
//   SingleShotPropagation.Setup                                  (inputs: fields, carriers, index functions, angles, L, d_eff, area, steps)
//   SingleShotPropagation.Run(Setup s, double[] delaysS) -> Result   (signal fluence per delay, steps, refinement, photon balance, notes)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Crystals;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;

namespace UltrafastEngine.Instruments
{
    /// <summary>The crossed beams of a single-shot correlator propagated through the crystal, one 1-D sum-frequency run per delay.</summary>
    public static class SingleShotPropagation
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS, Eps0 = 8.8541878128e-12;

        /// <summary>What one propagated trace needs.</summary>
        public sealed class Setup
        {
            /// <summary>Instrument grid (the PT envelope's grid).</summary>
            public FrequencyGrid Grid;
            /// <summary>Temporal envelopes on <see cref="Grid"/> (sqrt(W)): the pulse under test, and the sampling field about <see cref="OmegaS"/>
            /// (already E^2 for a second-harmonic sampling pulse; any scale: it is rescaled to <see cref="SamplingEnergyJ"/>).</summary>
            public Complex[] PtTime, SamplingTime;
            public double OmegaT, OmegaS;
            /// <summary>Energy of the sampling pulse over the overlap (J).</summary>
            public double SamplingEnergyJ;
            /// <summary>Phase index of the PT, the sampling pulse and the signal as functions of the angular frequency.</summary>
            public Func<double, double> IndexT, IndexS, IndexSignal;
            /// <summary>Angles of the PT and the sampling beam to the signal inside the crystal (rad).</summary>
            public double AngleTRad, AngleSRad;
            public double LengthM;
            public double DeffMPerV;
            /// <summary>Overlap area W x H (m^2): the beams are flat-top over it.</summary>
            public double AreaM2;
            /// <summary>Fixed RK4IP steps (0: chosen from the walk and the coupling).</summary>
            public int Steps;
            /// <summary>Amplitude factor of the PT and of the sampling field for each delay (transverse beam profiles: the square root of the
            /// local fluence over that of a flat top over <see cref="AreaM2"/>); null: 1.</summary>
            public double[] ScaleT, ScaleS;
            /// <summary>Phase mismatch at the carriers, k_Tz + k_Sz - k_3 (rad/m).</summary>
            public double DeltaK0;
            /// <summary>True: the signal index is <see cref="IndexSignal"/> at the sum frequency (an extraordinary signal); false: |k_T + k_S| c / w_3.</summary>
            public bool SignalIndexGiven;
            /// <summary>The (1 + Omega / w) factor of the coupling of every wave.</summary>
            public bool FrequencyFactor = true;
            /// <summary>Keep the signal's power spectrum for each delay (<see cref="Result.SignalSpectra"/>).</summary>
            public bool KeepSpectra;
        }

        public sealed class Result
        {
            /// <summary>Signal fluence at the crystal exit for each delay (J/m^2).</summary>
            public double[] FluenceJPerM2;
            public int Steps;
            /// <summary>Time-step refinement used (1, 2 or 4).</summary>
            public int Refinement;
            /// <summary>Largest |photons lost by an input (PT or sampling) - signal photons| / signal photons over the delays with a signal above 1e-6 of the input photons; NaN if none.</summary>
            public double PhotonBalanceResidual = double.NaN;
            public double GammaPerVolt, Index3;
            /// <summary>Relative walk of the PT and the sampling pulse across the crystal (s): the geometric resolution of the propagated model.</summary>
            public double RelativeWalkS;
            /// <summary>With <see cref="Setup.KeepSpectra"/>: |A_3|^2 per frequency bin for each delay, on <see cref="SignalGrid"/>.</summary>
            public double[][] SignalSpectra;
            public FrequencyGrid SignalGrid;
            public List<string> Notes = new List<string>();
        }

        /// <summary>Spectral zero-padding by <paramref name="u"/> (finer time step), then zero-padding in time to twice the window.</summary>
        private static Complex[] Refine(Complex[] a, int u)
        {
            int n = a.Length, nu = n * u;
            Complex[] fine;
            if (u == 1) fine = (Complex[])a.Clone();
            else
            {
                var f = SpectralTransform.TimeToFreq(a);
                var big = new Complex[nu];
                int off = nu / 2 - n / 2;
                for (int i = 0; i < n; i++) big[off + i] = f[i];
                fine = SpectralTransform.FreqToTime(big);
                for (int i = 0; i < nu; i++) fine[i] *= u;   // the inverse divides by nu, not n
            }
            var r = new Complex[2 * nu];
            for (int i = 0; i < nu; i++) r[nu / 2 + i] = fine[i];
            return r;
        }

        /// <summary>Fraction of the energy of <paramref name="t"/> (time domain) whose frequency offset lies beyond <paramref name="edge"/> of the half window.</summary>
        private static double OuterFraction(Complex[] t, double edge)
        {
            var f = SpectralTransform.TimeToFreq(t); int n = f.Length; double all = 0, outer = 0;
            for (int i = 0; i < n; i++) { double p = f[i].Real * f[i].Real + f[i].Imaginary * f[i].Imaginary; all += p; if (Math.Abs(i - n / 2) > edge * n / 2) outer += p; }
            return all > 0 ? outer / all : 0;
        }

        private static double Energy(Complex[] t, double dt) { double s = 0; foreach (var z in t) s += z.Real * z.Real + z.Imaginary * z.Imaginary; return s * dt; }

        public static Result Run(Setup s, double[] delaysS)
        {
            var res = new Result();
            var g0 = s.Grid; double dt0 = g0.DTime;
            if (!(s.LengthM > 0)) throw new InvalidOperationException("singleShotCorrelator: the propagated model needs crystalLengthM > 0.");
            if (!(s.AreaM2 > 0)) throw new InvalidOperationException("singleShotCorrelator: the propagated model needs a positive overlap area (beamWidthM x beamHeightM).");
            // ---- refine the time step until the sum-frequency spectrum lies inside 0.8 of the half window (Chi2Problem damps the outer 10 %)
            int u = 1; Complex[] aT = null, aS = null;
            for (; ; u *= 2)
            {
                aT = Refine(s.PtTime, u); aS = Refine(s.SamplingTime, u);
                // the sum-frequency product at zero delay and at the two extreme delays (a chirped pulse moves its spectrum with the delay)
                double worst = Math.Max(OuterFraction(aT, 0.8), OuterFraction(aS, 0.8));
                var gq = FrequencyGrid.Create(aT.Length, dt0 / u, s.OmegaS);
                var aSf = SpectralTransform.TimeToFreq(aS);
                foreach (double tq in new[] { 0.0, delaysS.Length > 0 ? delaysS.Min() : 0, delaysS.Length > 0 ? delaysS.Max() : 0 })
                {
                    if (Math.Abs(tq) >= g0.N * dt0) continue;
                    var sh = new Complex[aT.Length];
                    for (int i = 0; i < sh.Length; i++) sh[i] = aSf[i] * Complex.FromPolarCoordinates(1, gq.OmegaOffset[i] * tq);
                    sh = SpectralTransform.FreqToTime(sh);
                    var prod = new Complex[aT.Length]; for (int i = 0; i < prod.Length; i++) prod[i] = aT[i] * sh[i];
                    if (Energy(prod, 1) > 1e-30 * Energy(aT, 1) * Energy(aS, 1)) worst = Math.Max(worst, OuterFraction(prod, 0.8));
                }
                if (worst < 1e-10 || u == 4)
                {
                    if (worst >= 1e-10) res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "propagated model: {0:G3} of the sum-frequency spectrum lies in the outer 20 % of the window even with the time step / 4; shorten grid dt", worst));
                    break;
                }
            }
            res.Refinement = u;
            int N = aT.Length; double dt = dt0 / u;
            double wT = s.OmegaT, wS = s.OmegaS, w3 = wT + wS;
            var gT = FrequencyGrid.Create(N, dt, wT); var gS = FrequencyGrid.Create(N, dt, wS); var g3 = FrequencyGrid.Create(N, dt, w3);
            // ---- wave numbers along z
            double nT0 = s.IndexT(wT), nS0 = s.IndexS(wS);
            double kT0 = nT0 * wT / C, kS0 = nS0 * wS / C;
            double kxT0 = kT0 * Math.Sin(s.AngleTRad), kxS0 = kS0 * Math.Sin(s.AngleSRad);
            double k3z = kT0 * Math.Cos(s.AngleTRad) + kS0 * Math.Cos(s.AngleSRad);   // |k_T + k_S| (the transverse parts cancel)
            double n3 = s.SignalIndexGiven ? s.IndexSignal(w3) : k3z * C / w3;
            res.Index3 = n3;
            double[] KzOf(FrequencyGrid g, Func<double, double> n, double kx0, double w0)
            {
                var kz = new double[N];
                for (int i = 0; i < N; i++)
                {
                    double w = g.OmegaAbsolute[i];
                    if (w <= 0) { kz[i] = double.NaN; continue; }
                    double nn = n(w);
                    if (double.IsNaN(nn) || nn <= 0) { kz[i] = double.NaN; continue; }
                    double k = nn * w / C, kx = kx0 * w / w0, q = k * k - kx * kx;
                    kz[i] = q > 0 ? Math.Sqrt(q) : double.NaN;
                }
                return kz;
            }
            var fT = new Chi2Field { Name = "pt", Role = "slow", Omega0 = wT, Grid = gT, AngleRad = s.AngleTRad, Kz = KzOf(gT, s.IndexT, kxT0, wT), N0 = nT0 };
            var fS = new Chi2Field { Name = "sampling", Role = "slow", Omega0 = wS, Grid = gS, AngleRad = s.AngleSRad, Kz = KzOf(gS, s.IndexS, kxS0, wS), N0 = nS0 };
            var f3 = new Chi2Field { Name = "signal", Role = "fast", Omega0 = w3, Grid = g3, AngleRad = 0, Kz = KzOf(g3, s.IndexSignal, 0, w3), N0 = n3, Generated = true };
            int c = N / 2; double dw = gT.DOmega;
            double Slope(double[] kz) => (kz[c + 1] - kz[c - 1]) / (2 * dw);   // dk_z/dw at the carrier (s/m)
            double vRefInv = Slope(f3.Kz);
            double walkT = Slope(fT.Kz) - vRefInv, walkS = Slope(fS.Kz) - vRefInv;   // delay per metre relative to the signal frame
            res.RelativeWalkS = s.LengthM * Math.Abs(walkS - walkT);
            // the fields carry the flux through the z plane (|a_j|^2 = I_j cos(angle_j), the energy over W x H); along z the coupling of
            // obliquely travelling inputs is G / sqrt(cos a cos b) for every wave (dA_j/ds_j along each ray, ds = dz / cos)
            double gamma = s.DeffMPerV * Math.Sqrt(2 / (Eps0 * C * C * C * nT0 * nS0 * n3)) / Math.Sqrt(Math.Cos(s.AngleTRad) * Math.Cos(s.AngleSRad));
            res.GammaPerVolt = gamma;
            // ---- fields in sqrt(W/m^2): flat-top over the overlap; the sampling pulse scaled to its energy
            double area = s.AreaM2, sq = Math.Sqrt(area);
            for (int i = 0; i < N; i++) aT[i] /= sq;
            double eS = Energy(aS, dt);
            if (!(eS > 0)) throw new InvalidOperationException("singleShotCorrelator: the sampling pulse is zero.");
            double kS = Math.Sqrt(s.SamplingEnergyJ / area / eS);
            for (int i = 0; i < N; i++) aS[i] *= kS;
            // ---- steps: relative walk per step below a fifth of the shortest input FWHM, coupling phase per step below 0.05 rad
            int steps = s.Steps;
            if (steps <= 0)
            {
                var tAx = gT.Time;
                double fwT = PulseMetrics.Fwhm(tAx, aT.Select(z => z.Magnitude * z.Magnitude).ToArray()), fwS = PulseMetrics.Fwhm(tAx, aS.Select(z => z.Magnitude * z.Magnitude).ToArray());
                double tau = Math.Min(double.IsNaN(fwT) ? double.PositiveInfinity : fwT, double.IsNaN(fwS) ? double.PositiveInfinity : fwS);
                if (double.IsInfinity(tau)) tau = 10 * dt;
                double walk = Math.Max(Math.Abs(walkT - walkS), Math.Max(Math.Abs(walkT), Math.Abs(walkS)));
                double hWalk = walk > 0 ? 0.2 * tau / walk : double.PositiveInfinity;
                double amax = Math.Max(aT.Max(z => z.Magnitude) * (s.ScaleT == null ? 1 : s.ScaleT.DefaultIfEmpty(1).Max()), aS.Max(z => z.Magnitude) * (s.ScaleS == null ? 1 : s.ScaleS.DefaultIfEmpty(1).Max()));
                double kappa = Math.Max(w3, Math.Max(wT, wS)) * gamma * amax;
                double hKappa = kappa > 0 ? 0.05 / kappa : double.PositiveInfinity;
                double h = Math.Min(hWalk, hKappa);
                steps = (int)Math.Max(4, Math.Min(100000, Math.Ceiling(s.LengthM / h)));
            }
            res.Steps = steps;
            // ---- the window must hold the walk and the delays (linear correlation in a 2N window)
            double halfWin = 0.5 * N * dt, extent = 0.5 * g0.N * dt0;
            double reach = 0.5 * s.LengthM * Math.Max(Math.Abs(walkT), Math.Abs(walkS));
            if (reach > 0.5 * (halfWin - extent))
                res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "propagated model: the inputs walk {0:G3} ps relative to the signal over half the crystal, more than half of the padding ({1:G3} ps): widen grid.windowS", reach * 1e12, (halfWin - extent) * 1e12));
            var prob = new Chi2Problem(new[] { fT, fS, f3 }, false, gamma, 1.0, s.DeltaK0, s.LengthM, null, null, null, 0.0, s.FrequencyFactor, vRefInv, true, double.PositiveInfinity);
            // ---- spectra of the inputs, pre-shifted by minus half of their walk (centred at mid-depth)
            var AT = SpectralTransform.TimeToFreq(aT); var AS = SpectralTransform.TimeToFreq(aS);
            double dT = -0.5 * s.LengthM * walkT, dS = -0.5 * s.LengthM * walkS;
            for (int i = 0; i < N; i++) { AT[i] *= Complex.FromPolarCoordinates(1, gT.OmegaOffset[i] * dT); }
            // photons of a spectrum: with the frequency factor the conserved number is sum |A(w)|^2 / w, without it sum |A|^2 / w_carrier
            double Photons(Complex[] x, int from, FrequencyGrid g, double wc)
            {
                double sum = 0;
                for (int i = 0; i < N; i++)
                {
                    var z = x[from + i]; double p = z.Real * z.Real + z.Imaginary * z.Imaginary;
                    double w = s.FrequencyFactor ? g.OmegaAbsolute[i] : wc;
                    if (w > 0) sum += p / w;
                }
                return sum * dt / N;   // discrete Parseval: sum |a|^2 = sum |A|^2 / N
            }
            double nPt0 = Photons(AT, 0, gT, wT), nS0p = Photons(AS, 0, gS, wS);
            var flu = new double[delaysS.Length]; var resid = new double[delaysS.Length];
            if (s.KeepSpectra) { res.SignalSpectra = new double[delaysS.Length][]; res.SignalGrid = g3; }
            var settings = new StepperSettings { Method = "rk4ip", FixedSteps = steps };
            Parallel.For(0, delaysS.Length, k =>
            {
                double tau = delaysS[k];
                resid[k] = double.NaN;
                if (s.KeepSpectra) res.SignalSpectra[k] = new double[N];
                double cT = s.ScaleT == null ? 1 : s.ScaleT[k], cS = s.ScaleS == null ? 1 : s.ScaleS[k];
                if (cT == 0 || cS == 0) return;   // outside one of the beams
                if (Math.Abs(tau) >= g0.N * dt0) return;   // beyond every lag of the window: no overlap (as the analytic correlation)
                var state = new Complex[3 * N];
                for (int i = 0; i < N; i++) state[i] = AT[i] * cT;
                for (int i = 0; i < N; i++) state[N + i] = AS[i] * Complex.FromPolarCoordinates(cS, gS.OmegaOffset[i] * (dS + tau));
                var outS = Steppers.PropagateCpu(prob, state, settings, new StepStatistics());
                double s3 = 0;
                for (int i = 0; i < N; i++) { var y = outS[2 * N + i]; double p = y.Real * y.Real + y.Imaginary * y.Imaginary; s3 += p; if (s.KeepSpectra) res.SignalSpectra[k][i] = p; }
                flu[k] = s3 * dt / N;
                double n3p = Photons(outS, 2 * N, g3, w3);
                if (n3p > 1e-6 * Math.Min(nPt0 * cT * cT, nS0p * cS * cS))   // each input loses one photon per signal photon
                    resid[k] = Math.Max(Math.Abs(nPt0 * cT * cT - Photons(outS, 0, gT, wT) - n3p), Math.Abs(nS0p * cS * cS - Photons(outS, N, gS, wS) - n3p)) / n3p;
            });
            res.FluenceJPerM2 = flu;
            var rr = resid.Where(v => !double.IsNaN(v)).ToArray();
            if (rr.Length > 0) res.PhotonBalanceResidual = rr.Max();
            return res;
        }
    }
}
