// FiberRateEquations.cs -- saturated rate-equation gain of a doped fibre with spectrally resolved forward and backward ASE (WP W3).
//
// What it does. A rare-earth-doped single-mode fibre (two-level model: Yb3+, or Er3+ pumped at 1480 nm) in the steady state of a
// pulse train whose period is much shorter than the upper-state lifetime: the inversion is set by the average powers. Every
// beam is a channel k (pump, the signal bins of the pulse spectrum, ASE bins in both directions) with photon flux Q_k (1/s),
// direction u_k = +-1, overlap Gamma_k with the doped core of area A_d, cross sections sigma_a,k, sigma_e,k and background loss l_k:
//     u_k dQ_k/dz = gamma_k Q_k + s_k,    gamma_k = Gamma_k (sigma_e,k N2 - sigma_a,k (N_t - N2)) - l_k,
//     s_k = p Gamma_k sigma_e,k N2 dnu_k   (ASE channels only: p polarisations, bin width dnu_k),
//     N2 / N_t = R / (R + W + 1/tau),   R = sum_k sigma_a,k Gamma_k Qbar_k / A_d,   W = sum_k sigma_e,k Gamma_k Qbar_k / A_d
// (Giles and Desurvire, J. Lightwave Technol. 9, 271 (1991): the overlap form of the two-level model, ASE as m = 2 modes per bin).
// The fibre is cut into slices with N2 constant in each. A channel crosses a slice exactly (exponential of gamma, with its source),
// and N2 of the slice is solved from the *slice-averaged* fluxes Qbar_k = int Q dz / dz of the same exact step. With that choice
// the photon balance of the whole fibre holds exactly for any slice count at the fixed point:
//     sum_k (Q_in - Q_out) + int sum_k s_k dz = int A_d N2 / tau dz + int sum_k l_k Q_k dz,
// and without ASE and background loss the outputs obey the closed form (derived from the two equations, both linear in N2)
//     Q_k,out = Q_k,in exp(-alpha_k L + (Q_in,tot - Q_out,tot) / Q_k,IS),  alpha_k = Gamma_k sigma_a,k N_t,
//     Q_k,IS = A_d / (tau Gamma_k (sigma_a,k + sigma_e,k)),
// which is the saturated-gain relation of Saleh et al., IEEE Photon. Technol. Lett. 2, 714 (1990) (that paper not re-read here: the
// relation is derived in docs/reference/fibers.md#rate-equation-gain and checked by FiberRateEquationTests).
// The two-point boundary problem (forward channels start at z = 0, backward ones at z = L) is solved by alternating forward and
// backward sweeps (relaxation) until N2 changes by less than the tolerance.
// On a GPU back-end the sweeps and the marches (Newton's residual and Jacobian) run on the device (FiberRateEquations.Device.cs, WP G5).
//
// Classes:
//   FiberChannel        -- one beam: frequency, direction, overlap, cross sections, loss, input flux, ASE bin width.
//   FiberRateEquations  -- the solver: Solve(); N2 per slice; fluxes at the slice boundaries; PhotonBalance; GainIntegral(...).
//   FiberRateSpec       -- the fibre's "rateEquations" object (medium, doped core, pumps, ASE, slices).
//   FiberAmplifierElement -- the fibre element with that gain: solves the steady state for the pulse's spectrum and repetition rate,
//                          then propagates the pulse slice by slice through the full fibre NLSE with each slice's gain spectrum.
// Key signatures:
//   public FiberRateEquations(double lengthM, double dopedAreaM2, double ntM3, double tauS, int slices)
//   public bool Solve(double tolerance, int maxSweeps)
//   public double GainIntegral(double sigmaA, double sigmaE, double overlap, int sliceFrom, int sliceTo)   -> int Gamma (sigma_e N2 - sigma_a N1) dz
//   public static double Step(double qIn, double gamma, double source, double dz, out double integral)   -> Q after one slice; integral = int Q dz
// Not modelled: the inversion ripple between pulses and the saturation within one pulse (the steady state of the average powers;
// a warning says when the pulse energy approaches the saturation energy or the period approaches the lifetime), the transverse
// shape of the inversion (overlap factors), excited-state absorption, quenching / clustering, Rayleigh back-scatter and end-face reflections.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Gain
{
    /// <summary>One beam of the fibre rate equations (photon flux in 1/s).</summary>
    public sealed class FiberChannel
    {
        public string Kind;            // "pump", "signal", "aseForward", "aseBackward"
        public double NuHz;
        public int Direction = 1;      // +1 forward (enters at z = 0), -1 backward (enters at z = L)
        public double Overlap = 1;
        public double SigmaA, SigmaE;  // m^2
        public double LossPerM;        // background (power) loss, 1/m
        public double InputPhotonsPerS;
        /// <summary>ASE: bin width (Hz) and polarisations; 0 = no spontaneous source.</summary>
        public double SourceBandwidthHz;
        public int Polarizations = 2;
        public double PowerToPhotons => 1 / (GainMedium.H * NuHz);
    }

    public sealed partial class FiberRateEquations
    {
        public double LengthM { get; }
        public double DopedAreaM2 { get; }
        public double Nt { get; }
        public double TauS { get; }
        public int Slices { get; }
        public double Dz => LengthM / Slices;
        public List<FiberChannel> Channels { get; } = new List<FiberChannel>();
        /// <summary>Upper-state density in each slice (1/m^3).</summary>
        public double[] N2 { get; private set; }
        /// <summary>Photon flux of every channel at the slice boundaries [k][0..Slices] (1/s).</summary>
        public double[][] Q { get; private set; }
        public int Sweeps { get; private set; }
        public bool Converged { get; private set; }
        public double LastChange { get; private set; }

        public FiberRateEquations(double lengthM, double dopedAreaM2, double ntM3, double tauS, int slices)
        {
            if (!(lengthM > 0)) throw new ArgumentException("fibre rate equations: lengthM must be > 0");
            if (!(dopedAreaM2 > 0)) throw new ArgumentException("fibre rate equations: the doped area must be > 0");
            if (!(ntM3 > 0) || !(tauS > 0)) throw new ArgumentException("fibre rate equations: the doping density and the lifetime must be > 0");
            if (slices < 1) throw new ArgumentException("fibre rate equations: slices must be at least 1");
            LengthM = lengthM; DopedAreaM2 = dopedAreaM2; Nt = ntM3; TauS = tauS; Slices = slices;
        }

        /// <summary>Q after one slice of length dz at constant gamma and source (exact), and int Q dz over the slice.</summary>
        public static double Step(double qIn, double gamma, double source, double dz, out double integral)
        {
            double x = gamma * dz, e1, e2;   // e1 = (e^x - 1) / x, e2 = (e^x - 1 - x) / x^2, both without cancellation
            if (Math.Abs(x) < 0.1)
            {
                // Taylor series to x^10 (truncation below 1e-17 relative for |x| < 0.1)
                double t = 1, f1 = 0, f2 = 0, fac = 1;
                for (int m = 0; m <= 10; m++) { fac *= m + 1; f1 += t / fac; f2 += t / (fac * (m + 2)); t *= x; }
                e1 = f1; e2 = f2;
            }
            else
            {
                double ex = Math.Exp(x);
                e1 = (ex - 1) / x; e2 = (e1 - 1) / x;
                integral = qIn * dz * e1 + source * dz * dz * e2;
                return qIn * ex + source * dz * e1;   // not qIn (1 + x e1): that cancels for a strongly absorbed beam
            }
            integral = qIn * dz * e1 + source * dz * dz * e2;
            return qIn * (1 + x * e1) + source * dz * e1;
        }

        private double Gamma(FiberChannel ch, double n2) => ch.Overlap * (ch.SigmaE * n2 - ch.SigmaA * (Nt - n2)) - ch.LossPerM;
        private double Source(FiberChannel ch, double n2) => ch.SourceBandwidthHz > 0 ? ch.Polarizations * ch.Overlap * ch.SigmaE * n2 * ch.SourceBandwidthHz : 0;

        /// <summary>Solve slice j at the given entry fluxes (forward channels at z_j, backward at z_{j+1}): N2 such that the rate balance
        /// holds with the slice-averaged fluxes. Writes the exit fluxes into <paramref name="qExit"/> and the averages into <paramref name="qBar"/>.</summary>
        private double SolveSlice(double[] qEntry, double[] qExit, double[] qBar, double guess, double relax = 1)
        {
            int K = Channels.Count; double dz = Dz, A = DopedAreaM2;
            // F(n2) = n2 (R + W + 1/tau) - Nt R: F(0) <= 0 < F(Nt) (R, W >= 0); scale = Nt (R + W + 1/tau) for the stopping test
            double scale = 0;
            double F(double n2)
            {
                double R = 0, W = 0;
                for (int k = 0; k < K; k++)
                {
                    var ch = Channels[k];
                    qExit[k] = Step(qEntry[k], Gamma(ch, n2), Source(ch, n2), dz, out double integral);
                    double qb = integral / dz; qBar[k] = qb;
                    R += ch.SigmaA * ch.Overlap * qb; W += ch.SigmaE * ch.Overlap * qb;
                }
                R /= A; W /= A;
                scale = Nt * (R + W + 1 / TauS);
                return n2 * (R + W + 1 / TauS) - Nt * R;
            }
            double lo = 0, hi = Nt, flo = F(lo);
            if (flo >= 0) { F(0); return 0; }
            double fhi = F(hi);
            double x = Math.Max(lo, Math.Min(hi, guess)), fx = F(x);
            double root = x;
            if (Math.Abs(fx) <= 1e-14 * scale) { F(root); return root; }
            if (fx < 0) { lo = x; flo = fx; } else { hi = x; fhi = fx; }
            // Illinois regula falsi (bisection when the secant leaves the bracket); stops on |F| <= 1e-14 of its scale or a closed bracket
            int side = 0; bool done = false;
            for (int it = 0; it < 300; it++)
            {
                double xn = (lo * fhi - hi * flo) / (fhi - flo);
                if (!(xn > lo && xn < hi)) xn = 0.5 * (lo + hi);
                double fn = F(xn);
                root = xn;
                if (Math.Abs(fn) <= 1e-14 * scale || hi - lo <= 1e-15 * Nt) { done = true; break; }
                if (fn < 0) { lo = xn; flo = fn; if (side == -1) fhi *= 0.5; side = -1; }
                else { hi = xn; fhi = fn; if (side == 1) flo *= 0.5; side = 1; }
            }
            if (!done) root = 0.5 * (lo + hi);
            if (relax < 1) root = guess + relax * (root - guess);   // under-relaxed while the sweeps oscillate; relax -> converged root unchanged
            F(root);   // leaves qExit / qBar at the value returned
            return root;
        }

        /// <summary>Solve the boundary-value problem: alternating forward / backward sweeps (Gauss-Seidel in z, each slice solved
        /// for its own N2), and, where those oscillate (a strongly saturated, counter-pumped fibre), damped fixed-point iterations of the
        /// whole fibre. Converged when N2 of every slice equals, to <paramref name="tolerance"/> x N_t, the steady state of its own
        /// slice-averaged fluxes. <paramref name="maxSweeps"/> bounds the sweeps and, separately, ten times as many damped iterations.</summary>
        public bool Solve(double tolerance = 1e-12, int maxSweeps = 400)
        {
            _deviceOn = true; _deviceRefused = false;
            try { return SolveAll(tolerance, maxSweeps); }
            finally { _deviceOn = false; _table = null; }
        }

        private bool SolveAll(double tolerance, int maxSweeps)
        {
            if (SolveOnce(tolerance, maxSweeps)) return true;
            // continuation: raise the pumps from 10 % to 100 %, each solve starting from the last inversion
            var full = Channels.Select(c => c.InputPhotonsPerS).ToArray();
            int total = Sweeps;
            bool ok = false;
            foreach (double f in new[] { 0.1, 0.2, 0.35, 0.5, 0.7, 0.85, 1.0 })
            {
                for (int k = 0; k < Channels.Count; k++) if (Channels[k].Kind == "pump") Channels[k].InputPhotonsPerS = full[k] * f;
                ok = SolveOnce(tolerance, maxSweeps);
                total += Sweeps;
            }
            for (int k = 0; k < Channels.Count; k++) Channels[k].InputPhotonsPerS = full[k];
            Sweeps = total; Converged = ok;
            return ok;
        }

        private bool SolveOnce(double tolerance, int maxSweeps)
        {
            int K = Channels.Count, S = Slices;
            _table = null;   // the inputs may have changed (continuation): the device table is rebuilt
            Q = new double[K][];
            for (int k = 0; k < K; k++)
            {
                Q[k] = new double[S + 1];
                if (Channels[k].Direction > 0) Q[k][0] = Channels[k].InputPhotonsPerS; else Q[k][S] = Channels[k].InputPhotonsPerS;
            }
            N2 = N2 != null && N2.Length == S ? N2 : new double[S];
            var entry = new double[K]; var exit = new double[K]; var bar = new double[K];
            Converged = false; Sweeps = 0;
            // 1. sweeps: each marches the channels that travel its way exactly, slice by slice, every slice solved for its N2 with the
            //    other direction held at its stored profile. Fast for co-pumped and weakly saturated fibres; a counter-pumped, saturated
            //    fibre makes them oscillate with period 2 (more pump -> more signal -> a more absorbing core -> less pump), because the
            //    loop gain of that exchange is above 1 at the fixed point. Then they stop and Newton's method takes over.
            double pairPrev = double.PositiveInfinity, pair = 0; int stalls = 0;
            var lastF = new double[S]; var lastB = new double[S];
            for (int sweep = 0; sweep < maxSweeps; sweep++)
            {
                double change = 0;
                bool forward = sweep % 2 == 0;
                if (!DeviceSweep(forward, ref change))   // the same sweep on a device (FiberRateEquations.Device.cs), else here
                for (int jj = 0; jj < S; jj++)
                {
                    int j = forward ? jj : S - 1 - jj;
                    for (int k = 0; k < K; k++) entry[k] = Channels[k].Direction > 0 ? Q[k][j] : Q[k][j + 1];
                    double n2 = SolveSlice(entry, exit, bar, N2[j]);
                    change = Math.Max(change, Math.Abs(n2 - N2[j]) / Nt);
                    N2[j] = n2;
                    for (int k = 0; k < K; k++) if (Channels[k].Direction > 0 == forward) Q[k][forward ? j + 1 : j] = exit[k];
                }
                Array.Copy(N2, forward ? lastF : lastB, S);
                Sweeps = sweep + 1; LastChange = change;
                if (sweep >= 1 && change < tolerance) { Converged = true; break; }
                pair = Math.Max(pair, change);
                if (!forward)
                {
                    if (sweep >= 5 && pair > 0.7 * pairPrev) stalls++; else stalls = 0;
                    pairPrev = pair; pair = 0;
                    if (stalls >= 3) break;
                }
            }
            // 2. Newton's method on x_j = N2_j / N_t with the residual r_j = x_j - R_j / (R_j + W_j + 1/tau) of the fluxes of all channels
            //    at the current N2 (r = 0 is the convergence criterion of the sweeps). Start between the two states of the oscillation;
            //    Jacobian by finite differences (one march per slice), reused while the residual falls by 3x per step; backtracking.
            if (!Converged)
            {
                for (int j = 0; j < S; j++) N2[j] = 0.5 * (lastF[j] + lastB[j]);
                Converged = Newton(tolerance, 200);
            }
            March(null, null);   // every flux consistent with its own entry at the final N2
            return Converged;
        }

        public int NewtonIterations { get; private set; }

        /// <summary>Residual r_j = N2_j / N_t - R_j / (R_j + W_j + 1/tau) of every slice at the current N2 (marches all channels).</summary>
        private double[] Residual(double[] R, double[] W)
        {
            March(R, W);
            var r = new double[Slices];
            for (int j = 0; j < Slices; j++) r[j] = N2[j] / Nt - R[j] / (R[j] + W[j] + 1 / TauS);
            return r;
        }

        private bool Newton(double tolerance, int maxIt)
        {
            int S = Slices; var R = new double[S]; var W = new double[S];
            var r = Residual(R, W); double norm = r.Max(Math.Abs);
            double[,] J = null; bool fresh = false;
            NewtonIterations = 0;
            for (int it = 0; it < maxIt && norm >= tolerance; it++)
            {
                NewtonIterations = it + 1;
                if (J == null || !fresh) { J = Jacobian(r, R, W); fresh = true; }
                var dx = SolveLinear(J, r.Select(v => -v).ToArray());
                if (dx == null) { J = null; fresh = false; continue; }
                var x0 = N2.Select(v => v / Nt).ToArray();
                double lam = 1, newNorm = double.PositiveInfinity; double[] rNew = null;
                for (int ls = 0; ls < 40; ls++)
                {
                    for (int j = 0; j < S; j++) N2[j] = Nt * Math.Max(0, Math.Min(1, x0[j] + lam * dx[j]));
                    rNew = Residual(R, W); newNorm = rNew.Max(Math.Abs);
                    if (newNorm < (1 - 1e-4 * lam) * norm) break;
                    lam *= 0.5;
                }
                if (!(newNorm < norm))
                {
                    for (int j = 0; j < S; j++) N2[j] = Nt * x0[j];
                    if (fresh && it > 0) { fresh = false; r = Residual(R, W); continue; }   // a stale Jacobian: rebuild once
                    r = Residual(R, W); break;
                }
                fresh = newNorm < 0.3 * norm && lam == 1;   // keep the Jacobian (chord step) while it still converges fast
                r = rNew; norm = newNorm;
                Sweeps++; LastChange = norm;
            }
            LastChange = norm;
            return norm < tolerance;
        }

        /// <summary>d r_i / d x_j by forward differences (step 1e-7 in x, away from the bounds).</summary>
        private double[,] Jacobian(double[] r0, double[] R, double[] W)
        {
            int S = Slices;
            var Jd = DeviceJacobian(r0); if (Jd != null) return Jd;   // the S perturbed marches in one device launch
            var J = new double[S, S];
            for (int j = 0; j < S; j++)
            {
                double x = N2[j] / Nt, h = x > 0.5 ? -1e-7 : 1e-7;
                double keep = N2[j];
                N2[j] = Nt * (x + h);
                var r1 = Residual(R, W);
                N2[j] = keep;
                for (int i = 0; i < S; i++) J[i, j] = (r1[i] - r0[i]) / h;
            }
            March(R, W);   // fluxes back at the unperturbed N2
            return J;
        }

        /// <summary>Gaussian elimination with partial pivoting; null if singular.</summary>
        private static double[] SolveLinear(double[,] a0, double[] b0)
        {
            int n = b0.Length; var a = (double[,])a0.Clone(); var b = (double[])b0.Clone();
            for (int c = 0; c < n; c++)
            {
                int p = c; double best = Math.Abs(a[c, c]);
                for (int i = c + 1; i < n; i++) if (Math.Abs(a[i, c]) > best) { best = Math.Abs(a[i, c]); p = i; }
                if (!(best > 0)) return null;
                if (p != c) { for (int k = 0; k < n; k++) { double t = a[c, k]; a[c, k] = a[p, k]; a[p, k] = t; } double tb = b[c]; b[c] = b[p]; b[p] = tb; }
                for (int i = c + 1; i < n; i++)
                {
                    double f = a[i, c] / a[c, c]; if (f == 0) continue;
                    for (int k = c; k < n; k++) a[i, k] -= f * a[c, k];
                    b[i] -= f * b[c];
                }
            }
            var x = new double[n];
            for (int i = n - 1; i >= 0; i--) { double sum = b[i]; for (int k = i + 1; k < n; k++) sum -= a[i, k] * x[k]; x[i] = sum / a[i, i]; }
            return x;
        }

        /// <summary>Step every channel through the fibre at the current N2 (forward channels from z = 0, backward from z = L); optionally
        /// accumulate the pump and stimulated-emission rates per ion of every slice from the slice-averaged fluxes.</summary>
        private void March(double[] R, double[] W)
        {
            int K = Channels.Count, S = Slices; double dz = Dz;
            if (DeviceMarch(R, W)) return;
            if (R != null) { Array.Clear(R, 0, S); Array.Clear(W, 0, S); }
            for (int k = 0; k < K; k++)
            {
                var ch = Channels[k];
                for (int jj = 0; jj < S; jj++)
                {
                    int j = ch.Direction > 0 ? jj : S - 1 - jj;
                    double qIn = ch.Direction > 0 ? Q[k][j] : Q[k][j + 1];
                    double q = Step(qIn, Gamma(ch, N2[j]), Source(ch, N2[j]), dz, out double integral);
                    if (ch.Direction > 0) Q[k][j + 1] = q; else Q[k][j] = q;
                    if (R != null) { double qb = integral / dz; R[j] += ch.SigmaA * ch.Overlap * qb / DopedAreaM2; W[j] += ch.SigmaE * ch.Overlap * qb / DopedAreaM2; }
                }
            }
        }

        /// <summary>Photon flux leaving channel k (1/s).</summary>
        public double OutputPhotons(int k) => Channels[k].Direction > 0 ? Q[k][Slices] : Q[k][0];
        public double OutputPowerW(int k) => OutputPhotons(k) / Channels[k].PowerToPhotons;
        public double InputPowerW(int k) => Channels[k].InputPhotonsPerS / Channels[k].PowerToPhotons;

        /// <summary>int_0^L Gamma (sigma_e N2 - sigma_a (N_t - N2)) dz over slices [from, to) (no background loss): ln of the power gain of a weak beam.</summary>
        public double GainIntegral(double sigmaA, double sigmaE, double overlap, int sliceFrom = 0, int sliceTo = -1)
        {
            if (sliceTo < 0) sliceTo = Slices;
            double s = 0;
            for (int j = sliceFrom; j < sliceTo; j++) s += overlap * (sigmaE * N2[j] - sigmaA * (Nt - N2[j]));
            return s * Dz;
        }

        public double MeanInversion => N2.Average() / Nt;

        /// <summary>The relaxation rate R + W + 1/tau of the inversion in every slice (1/s), at the converged fluxes.</summary>
        public double[] RecoveryRates()
        {
            var R = new double[Slices]; var W = new double[Slices];
            March(R, W);
            return Enumerable.Range(0, Slices).Select(j => R[j] + W[j] + 1 / TauS).ToArray();
        }

        /// <summary>The photon balance of the converged state (1/s): in - out + captured spontaneous = decays + background loss.</summary>
        public (double In, double Out, double Captured, double Decays, double Lost, double Residual) PhotonBalance()
        {
            int K = Channels.Count; double dz = Dz;
            double pin = 0, pout = 0, cap = 0, dec = 0, lost = 0;
            for (int k = 0; k < K; k++) { pin += Channels[k].InputPhotonsPerS; pout += OutputPhotons(k); }
            for (int j = 0; j < Slices; j++)
            {
                dec += DopedAreaM2 * N2[j] / TauS * dz;
                for (int k = 0; k < K; k++)
                {
                    var ch = Channels[k];
                    double qIn = ch.Direction > 0 ? Q[k][j] : Q[k][j + 1];
                    Step(qIn, Gamma(ch, N2[j]), Source(ch, N2[j]), dz, out double integral);
                    cap += Source(ch, N2[j]) * dz;
                    lost += ch.LossPerM * integral;
                }
            }
            double scale = Math.Max(pin, Math.Max(dec, 1e-300));
            return (pin, pout, cap, dec, lost, (pin - pout + cap - dec - lost) / scale);
        }
    }

    /// <summary>A pump of the fibre rate equations.</summary>
    public sealed class FiberPumpSpec
    {
        public double PowerW, WavelengthM;
        public int Direction = 1;
        public double Overlap = double.NaN;     // NaN: from claddingDiameterM (a^2 / b^2) or the core mode
    }

    /// <summary>The fibre's <c>rateEquations</c> object (docs/reference/fibers.md#rate-equation-gain).</summary>
    public sealed class FiberRateSpec
    {
        public GainMedium Medium;
        public double DopedCoreDiameterM = double.NaN;
        public double CladdingDiameterM = double.NaN;
        public double SignalOverlap = double.NaN;
        public List<FiberPumpSpec> Pumps = new List<FiberPumpSpec>();
        public double RepRateHz = double.NaN;
        public int Slices = 200;
        public int PulseSlices = 16;
        public bool Ase = true;
        public int AsePoints = 100;
        public int AsePolarizations = 2;
        public double AseBandLowerM = double.NaN, AseBandUpperM = double.NaN;
        public double Tolerance = 1e-12;
        public int MaxSweeps = 400;
        public List<string> MediumNotes = new List<string>();

        public static FiberRateSpec FromJson(JsonObject o, ModelRegistry reg, string id)
        {
            string origin = "fiber '" + id + "' rateEquations";
            var s = new FiberRateSpec();
            s.Medium = o.Has("medium") ? GainMedium.FromJson(o["medium"], reg, origin + ".medium") : GainMedium.Get("Yb:silica");
            // measured emission AND absorption tables already contain both spectra everywhere: the McCumber image of a base medium's zero
            // line would add each band to the other a second time, so it is dropped unless the object sets zeroLineWavelengthM itself
            if (o.Has("medium") && o["medium"].Kind == JsonKind.Object)
            {
                var mo = o["medium"].AsObject();
                if (mo.Has("emission") && mo.Has("absorption") && !mo.Has("zeroLineWavelengthM") && !double.IsNaN(s.Medium.ZeroLineM))
                {
                    s.Medium.ZeroLineM = double.NaN; s.Medium.Used.Remove("zeroLine");
                    s.MediumNotes.Add("medium: emission and absorption both given; the base medium's McCumber zero line is not used (each table is taken as the full spectrum)");
                }
            }
            if (o.Has("dopingDensityM3")) s.Medium.DopingDensityM3 = o.GetDouble("dopingDensityM3", s.Medium.DopingDensityM3);
            if (o.Has("lifetimeS")) s.Medium.LifetimeS = o.GetDouble("lifetimeS", s.Medium.LifetimeS);
            s.DopedCoreDiameterM = o.GetDouble("dopedCoreDiameterM", double.NaN);
            if (!(s.DopedCoreDiameterM > 0)) throw new JsonException(origin + " needs \"dopedCoreDiameterM\" > 0 (the diameter of the doped region)");
            s.CladdingDiameterM = o.GetDouble("claddingDiameterM", double.NaN);
            s.SignalOverlap = o.GetDouble("signalOverlap", double.NaN);
            if (!double.IsNaN(s.SignalOverlap) && !(s.SignalOverlap > 0 && s.SignalOverlap <= 1)) throw new JsonException(origin + ": signalOverlap must be in (0, 1]");
            s.RepRateHz = o.GetDouble("repRateHz", double.NaN);
            s.Slices = o.GetInt("slices", 200);
            s.PulseSlices = o.GetInt("pulseSlices", 16);
            if (s.Slices < 1 || s.PulseSlices < 1) throw new JsonException(origin + ": slices and pulseSlices must be at least 1");
            if (s.Slices % s.PulseSlices != 0) s.Slices = (s.Slices / s.PulseSlices + 1) * s.PulseSlices;   // each pulse slice covers whole rate-equation slices
            s.Tolerance = o.GetDouble("tolerance", 1e-12);
            s.MaxSweeps = o.GetInt("maxSweeps", 400);
            var pv = o.Has("pumps") ? o["pumps"] : o.Has("pump") ? o["pump"] : null;
            if (pv != null)
            {
                var items = pv.Kind == JsonKind.Array ? pv.AsArray().Select(x => x.AsObject()).ToList() : new List<JsonObject> { pv.AsObject() };
                foreach (var p in items)
                {
                    var ps = new FiberPumpSpec { PowerW = p.GetDouble("powerW", double.NaN), WavelengthM = p.GetDouble("wavelengthM", double.NaN), Overlap = p.GetDouble("overlap", double.NaN) };
                    string dir = p.GetString("direction", "forward");
                    if (dir != "forward" && dir != "backward") throw new JsonException(origin + ": pump direction must be \"forward\" or \"backward\" (got \"" + dir + "\")");
                    ps.Direction = dir == "forward" ? 1 : -1;
                    if (!(ps.PowerW >= 0) || !(ps.WavelengthM > 0)) throw new JsonException(origin + ": every pump needs \"powerW\" >= 0 and \"wavelengthM\" > 0");
                    if (!double.IsNaN(ps.Overlap) && !(ps.Overlap > 0 && ps.Overlap <= 1)) throw new JsonException(origin + ": pump overlap must be in (0, 1]");
                    s.Pumps.Add(ps);
                }
            }
            var av = o.Has("ase") ? o["ase"] : null;
            if (av != null && av.Kind == JsonKind.Bool) s.Ase = av.AsBool();
            else if (av != null && av.Kind == JsonKind.Object)
            {
                var a = av.AsObject();
                s.Ase = a.GetBool("enabled", true);
                s.AsePoints = a.GetInt("points", 100);
                s.AsePolarizations = a.GetInt("polarizations", 2);
                s.AseBandLowerM = a.GetDouble("bandLowerM", double.NaN); s.AseBandUpperM = a.GetDouble("bandUpperM", double.NaN);
                if (s.AsePoints < 2) throw new JsonException(origin + ": ase.points must be at least 2");
                if (s.AsePolarizations != 1 && s.AsePolarizations != 2) throw new JsonException(origin + ": ase.polarizations must be 1 or 2");
            }
            if (!(s.Medium.LifetimeS > 0) || !(s.Medium.DopingDensityM3 > 0)) throw new JsonException(origin + ": the medium needs lifetimeS > 0 and dopingDensityM3 > 0");
            return s;
        }

        public double DopedAreaM2 => Math.PI * DopedCoreDiameterM * DopedCoreDiameterM / 4;

        /// <summary>Overlap of a Gaussian mode of effective area A_eff = pi w^2 with a doped disc of radius a: 1 - exp(-2 a^2 / w^2).</summary>
        public static double GaussianOverlap(double dopedRadiusM, double effectiveAreaM2) => 1 - Math.Exp(-2 * dopedRadiusM * dopedRadiusM * Math.PI / effectiveAreaM2);
    }

    /// <summary>
    /// The fibre element with saturated rate-equation gain. At run time: (1) the steady state of the rate equations for the pulse
    /// train (the pulse's spectrum x repetition rate as signal channels, the pumps, ASE in both directions); (2) the pulse crosses the
    /// fibre in <see cref="FiberRateSpec.PulseSlices"/> steps of the full fibre NLSE (dispersion, Kerr, Raman, self-steepening as the
    /// fibre element), each with the gain spectrum int Gamma_s (sigma_e N2 - sigma_a N1) dz of its own stretch of fibre.
    /// </summary>
    public sealed class FiberAmplifierElement : IActiveElement
    {
        public string Id;
        public FiberRateSpec Spec;
        public double LengthM, EffectiveAreaM2;
        public Func<double, double> LossPerM;            // background loss of the fibre (1/m) at omega
        public CompiledElement Owner;                    // its Nonlinear segment (null: linear fibre) is read at run time
        public List<LinearTerm> LinearBackground;        // the linear fibre's terms (when there is no nonlinear segment)

        public string Kind => "fiberAmplifier";
        public string Description => "fibre with rate-equation gain (" + Spec.Medium.Name + ", " + Spec.Pumps.Count + " pump(s)" + (Spec.Ase ? ", forward and backward ASE" : "") + ")";
        public double OutputOmega0 => double.NaN;
        public bool TransverseAware => false;

        /// <summary>The steady state of the last run (tests).</summary>
        public FiberRateEquations LastSolution { get; private set; }
        public int[] LastSignalBins { get; private set; }

        public double SignalOverlap => !double.IsNaN(Spec.SignalOverlap) ? Spec.SignalOverlap : FiberRateSpec.GaussianOverlap(Spec.DopedCoreDiameterM / 2, EffectiveAreaM2);
        private double PumpOverlap(FiberPumpSpec p) => !double.IsNaN(p.Overlap) ? p.Overlap
            : Spec.CladdingDiameterM > 0 ? Math.Pow(Spec.DopedCoreDiameterM / Spec.CladdingDiameterM, 2) : SignalOverlap;

        /// <summary>Build and solve the steady state for a pulse train with this spectrum (W per bin at the repetition rate).</summary>
        public FiberRateEquations Solve(PulseField p, double repRateHz, List<string> warnings)
        {
            var g = p.Grid; var med = Spec.Medium; int n = g.N;
            var re = new FiberRateEquations(LengthM, Spec.DopedAreaM2, med.DopingDensityM3, med.LifetimeS, Spec.Slices);
            double gs = SignalOverlap;
            foreach (var pp in Spec.Pumps)
            {
                double w = GainMedium.Omega(pp.WavelengthM);
                re.Channels.Add(new FiberChannel { Kind = "pump", NuHz = w / (2 * Math.PI), Direction = pp.Direction, Overlap = PumpOverlap(pp), SigmaA = med.SigmaA(w), SigmaE = med.SigmaE(w), LossPerM = LossPerM(w) });
                re.Channels[re.Channels.Count - 1].InputPhotonsPerS = pp.PowerW * re.Channels[re.Channels.Count - 1].PowerToPhotons;
            }
            // signal: every bin of the pulse spectrum with a share above 1e-14 of the energy (the rest cannot move the inversion)
            var S = p.SpectralIntensity(); double tot = S.Sum(), e = p.TotalEnergyJ();
            var bins = new List<int>();
            for (int i = 0; i < n; i++)
            {
                double w = g.OmegaAbsolute[i];
                if (!(w > 0) || !(S[i] > 1e-14 * tot)) continue;
                double powerW = e * S[i] / tot * repRateHz;
                bins.Add(i);
                re.Channels.Add(new FiberChannel { Kind = "signal", NuHz = w / (2 * Math.PI), Direction = 1, Overlap = gs, SigmaA = med.SigmaA(w), SigmaE = med.SigmaE(w), LossPerM = LossPerM(w), InputPhotonsPerS = powerW / (GainMedium.H * w / (2 * Math.PI)) });
            }
            LastSignalBins = bins.ToArray();
            if (Spec.Ase)
            {
                double lo, hi; AseBand(g.ReportOmega, out lo, out hi);
                int m = Spec.AsePoints; double nuLo = GainMedium.C / hi, nuHi = GainMedium.C / lo, dnu = (nuHi - nuLo) / m;
                for (int dir = 1; dir >= -1; dir -= 2)
                    for (int i = 0; i < m; i++)
                    {
                        double nu = nuLo + (i + 0.5) * dnu, w = 2 * Math.PI * nu;
                        re.Channels.Add(new FiberChannel { Kind = dir > 0 ? "aseForward" : "aseBackward", NuHz = nu, Direction = dir, Overlap = gs, SigmaA = med.SigmaA(w), SigmaE = med.SigmaE(w), LossPerM = LossPerM(w), SourceBandwidthHz = dnu, Polarizations = Spec.AsePolarizations });
                    }
            }
            if (!re.Solve(Spec.Tolerance, Spec.MaxSweeps))
                warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{2}': the fibre rate equations did not converge ({0} sweeps and Newton steps, largest residual of N2/N_t {1:G3}); the gain and the ASE are not the steady state. Raise rateEquations.maxSweeps or slices, or check the pump and the length.", re.Sweeps, re.LastChange, Id));
            LastSolution = re;
            return re;
        }

        /// <summary>ASE band (wavelengths, m): the given limits, else where sigma_e is above 1e-3 of its largest value between 0.75 and 1.35 x the signal wavelength.</summary>
        public void AseBand(double omega0, out double loM, out double hiM)
        {
            double l0 = 2 * Math.PI * GainMedium.C / omega0, a = 0.75 * l0, b = 1.35 * l0;
            int nn = 2000; double mx = 0;
            var sig = new double[nn + 1];
            for (int i = 0; i <= nn; i++) { sig[i] = Spec.Medium.SigmaE(GainMedium.Omega(a + (b - a) * i / nn)); mx = Math.Max(mx, sig[i]); }
            int first = 0, last = nn;
            while (first < nn && sig[first] < 1e-3 * mx) first++;
            while (last > 0 && sig[last] < 1e-3 * mx) last--;
            loM = !double.IsNaN(Spec.AseBandLowerM) ? Spec.AseBandLowerM : a + (b - a) * first / nn;
            hiM = !double.IsNaN(Spec.AseBandUpperM) ? Spec.AseBandUpperM : a + (b - a) * last / nn;
            if (!(hiM > loM)) throw new ModelException("fiber '" + Id + "' rateEquations: empty ASE band (" + loM + " .. " + hiM + " m); give ase.bandLowerM and ase.bandUpperM");
        }

        public PulseField Execute(ActiveContext ctx, PulseField p)
        {
            RateEquationDevices.Begin();
            var rec = ctx.Record; var notes = rec.Notes; var g = p.Grid; int n = g.N;
            var seg = Owner?.Nonlinear;
            if (seg != null && seg.CarrierResolved)
                throw new ModelException("fiber '" + Id + "': rateEquations gain runs with the envelope model only; remove physics.fieldMode \"carrier\" (or the response that needs it) for this element");
            double rep = !double.IsNaN(Spec.RepRateHz) ? Spec.RepRateHz : p.RepRateHz;
            if (!(rep > 0)) throw new ModelException("fiber '" + Id + "': rateEquations needs a repetition rate (the inversion is set by the average powers): give rateEquations.repRateHz or the pulse's repRateHz");
            double e0 = p.TotalEnergyJ();
            var re = Solve(p, rep, ctx.Result.Warnings);
            { var dn = RateEquationDevices.Note(); if (dn != null) notes.Add(dn); }   // where the steady state was solved (WP G5)
            var med = Spec.Medium; double gs = SignalOverlap;

            // ---- linear operator of the fibre (frame-referenced), split over the pulse slices
            var axis = OmegaAxis.FromGrid(g);
            var bg = ctx.BackgroundOverride ?? seg?.Background ?? LinearBackground ?? new List<LinearTerm>();
            Executor.Combine(bg, axis, out var phX, out var ampX, out var phY, out var ampY);
            var own = new DispersionPoint(); foreach (var b in bg) { own += Executor.Reported(b, g); rec.Terms.Add(b.Description); }
            ctx.Own = own;
            int M = Spec.PulseSlices, per = Spec.Slices / M; double frac = 1.0 / M, dzP = LengthM / M;
            var sa = new double[n]; var se = new double[n];
            for (int i = 0; i < n; i++) { double w = g.OmegaAbsolute[i]; sa[i] = med.SigmaA(w); se[i] = med.SigmaE(w); }
            double tauEl = bg.Sum(b => b.GroupDelayAt(g.FrameOmega));
            var ax = (Complex[])p.Ax.Clone(); var ay = (Complex[])p.Ay.Clone();
            bool scalar = seg != null && phY == null && ay.All(c => c == Complex.Zero) && !seg.Medium.HasCubicAnisotropy;
            double bSum = 0, bAvg = 0; bool bAvgKnown = true; int acc = 0, rej = 0;
            double gainJ = 0, absJ = 0, otherJ = 0;
            var pslX = new double[n]; var aslX = new double[n]; double[] pslY = phY != null ? new double[n] : null, aslY = ampY != null ? new double[n] : null;
            for (int m = 0; m < M; m++)
            {
                ctx.Cancel.ThrowIfCancellationRequested();
                // gain of this stretch at every bin (power exponent), and the slice's linear operator
                var G = new double[n];
                for (int i = 0; i < n; i++) G[i] = g.OmegaAbsolute[i] > 0 ? re.GainIntegral(sa[i], se[i], gs, m * per, (m + 1) * per) : 0;
                for (int i = 0; i < n; i++)
                {
                    double gf = Math.Exp(0.5 * G[i]);
                    pslX[i] = phX[i] * frac; aslX[i] = Math.Pow(ampX[i], frac) * gf;
                    if (pslY != null) pslY[i] = phY[i] * frac;
                    if (aslY != null) aslY[i] = Math.Pow(ampY[i], frac) * gf;
                }
                // energy of the linear prediction: gain, then background loss (the remainder is the nonlinear exchange: Raman, numerical)
                double sIn = 0, sGain = 0, sLin = 0;
                for (int i = 0; i < n; i++)
                {
                    double e2 = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary;
                    double gi = Math.Exp(G[i]), ti = Math.Pow(ampX[i], 2 * frac) * gi;
                    sIn += e2; sGain += e2 * gi; sLin += e2 * ti;
                }
                var cur = p.WithSpectrum(ax, ay); double eIn = cur.TotalEnergyJ(), k = sIn > 0 ? eIn / sIn : 0;
                PulseField next;
                if (seg != null)
                {
                    var stats = new StepStatistics();
                    var prob = new EnvelopeProblem(g, seg.Medium, seg.Beam, dzP, pslX, aslX, pslY, aslY, scalar, ctx.ArrivalS + tauEl * m * frac, tauEl * frac, Id);
                    var state = new Complex[prob.Length];
                    Array.Copy(ax, 0, state, 0, n); if (!scalar) Array.Copy(ay, 0, state, n, n);
                    var outS = Steppers.Propagate(prob, state, prob.WithLabModulationCap(ctx.Run.Run.Stepper), stats, null);   // a lab-time response: Physics/LabModulationStepCap.cs
                    var nx = new Complex[n]; var ny = scalar ? (Complex[])ay.Clone() : new Complex[n];
                    Array.Copy(outS, 0, nx, 0, n); if (!scalar) Array.Copy(outS, n, ny, 0, n);
                    ax = nx; ay = ny;
                    bSum += stats.BIntegralRad; if (double.IsNaN(stats.BIntegralPulseAveragedRad)) bAvgKnown = false; else bAvg += stats.BIntegralPulseAveragedRad;
                    acc += stats.Accepted; rej += stats.Rejected;
                    foreach (var s in stats.Notes) if (!notes.Contains(s)) notes.Add(s);
                }
                else
                {
                    for (int i = 0; i < n; i++)
                    {
                        ax[i] *= Complex.FromPolarCoordinates(aslX[i], pslX[i]);
                        ay[i] *= Complex.FromPolarCoordinates(aslY != null ? aslY[i] : aslX[i], pslY != null ? pslY[i] : pslX[i]);
                    }
                }
                next = p.WithSpectrum(ax, ay);
                double eOut = next.TotalEnergyJ();
                gainJ += k * (sGain - sIn); absJ += k * (sGain - sLin); otherJ += k * sLin - eOut;
                ctx.Progress?.Invoke((m + 1.0) / M);
            }
            ctx.Energy("gain (from inversion)", -gainJ);
            // the inversion was solved for the entering spectrum: SPM / Raman move energy into bins of other gain, which shows up here
            rec.Values["gainReshapingEnergyJ"] = -otherJ;
            if (Math.Abs(otherJ) > 1e-3 * p.WithSpectrum(ax, ay).TotalEnergyJ())
                notes.Add(string.Format(CultureInfo.InvariantCulture, "fiber rate equations: spectral reshaping inside the fibre changed the output by {0:G3} J ({1:G2} of it) against the gain of the entering spectrum; booked with the nonlinear exchange (the inversion was solved for the entering spectrum)", -otherJ, -otherJ / p.WithSpectrum(ax, ay).TotalEnergyJ()));
            ctx.Energy("absorption", absJ);
            if (seg != null) ctx.Energy(seg.Medium.EffectiveRamanFraction > 0 ? "raman+numerical" : "numerical", otherJ);
            else ctx.Energy("numerical", otherJ);
            if (seg != null)
            {
                rec.BIntegralRad = bSum;
                rec.BIntegralPulseAveragedRad = bAvgKnown ? bAvg : bSum * Executor.KerrShapeFactor(p.WithSpectrum(ax, ay));
                rec.BIntegralBeamAveragedRad = 0.5 * rec.BIntegralPulseAveragedRad;
                rec.Steps = new StepStatistics { Accepted = acc, Rejected = rej, BIntegralRad = bSum, BIntegralPulseAveragedRad = rec.BIntegralPulseAveragedRad, Representation = (scalar ? "envelope (x only)" : "envelope (x, y)") + ", " + M + " gain slices" };
            }
            var output = p.WithSpectrum(ax, ay);
            Report(ctx, re, p, output, rep, e0);
            return output;
        }

        private void Report(ActiveContext ctx, FiberRateEquations re, PulseField pin, PulseField pout, double rep, double e0)
        {
            var r = ctx.Record; var v = r.Values; var notes = r.Notes; var med = Spec.Medium;
            double pumpIn = 0, pumpOut = 0, sigIn = 0, sigOut = 0, aseF = 0, aseB = 0;
            for (int k = 0; k < re.Channels.Count; k++)
            {
                var ch = re.Channels[k];
                switch (ch.Kind)
                {
                    case "pump": pumpIn += re.InputPowerW(k); pumpOut += re.OutputPowerW(k); break;
                    case "signal": sigIn += re.InputPowerW(k); sigOut += re.OutputPowerW(k); break;
                    case "aseForward": aseF += re.OutputPowerW(k); break;
                    case "aseBackward": aseB += re.OutputPowerW(k); break;
                }
            }
            double w0 = pin.Grid.ReportOmega, gs = SignalOverlap;
            double g0 = re.GainIntegral(med.SigmaA(w0), med.SigmaE(w0), gs) - LossPerM(w0) * LengthM;
            var bal = re.PhotonBalance();
            v["rateGainDb"] = g0 * 10 / Math.Log(10);
            v["pumpInputPowerW"] = pumpIn; v["pumpOutputPowerW"] = pumpOut;
            v["signalInputPowerW"] = sigIn; v["signalOutputPowerW"] = sigOut;
            v["aseForwardPowerW"] = aseF; v["aseBackwardPowerW"] = aseB;
            v["meanInversionFraction"] = re.MeanInversion;
            v["signalOverlap"] = gs;
            v["photonBalanceResidual"] = bal.Residual;
            v["rateEquationSweeps"] = re.Sweeps;
            v["repRateHz"] = rep;
            // inversion along z and the ASE spectra
            var z = Enumerable.Range(0, re.Slices).Select(j => (j + 0.5) * re.Dz).ToArray();
            r.AddArray("inversionZM", z, "m", "positions of the inversion samples (slice centres)");
            r.AddArray("inversionFraction", re.N2.Select(x => x / re.Nt).ToArray(), "", "N2 / N_t along the fibre (steady state of the average powers)");
            if (Spec.Ase)
            {
                var fw = re.Channels.Select((c, k) => (c, k)).Where(t => t.c.Kind == "aseForward").ToList();
                var bw = re.Channels.Select((c, k) => (c, k)).Where(t => t.c.Kind == "aseBackward").ToList();
                r.AddArray("aseWavelengthM", fw.Select(t => GainMedium.C / t.c.NuHz).ToArray(), "m", "wavelength axis of the fibre ASE spectra");
                r.AddArray("aseForwardSpectrumWPerHz", fw.Select(t => re.OutputPowerW(t.k) / t.c.SourceBandwidthHz).ToArray(), "W/Hz", "forward ASE leaving the fibre end (both polarisations)");
                r.AddArray("aseBackwardSpectrumWPerHz", bw.Select(t => re.OutputPowerW(t.k) / t.c.SourceBandwidthHz).ToArray(), "W/Hz", "backward ASE leaving the fibre input");
                double ePulseOut = pout.TotalEnergyJ();
                if (ePulseOut > 0)
                {
                    v["asePedestalEnergyJ"] = aseF / rep;
                    v["asePedestalEnergyFraction"] = aseF / rep / ePulseOut;
                }
            }
            notes.Add(string.Format(CultureInfo.InvariantCulture,
                "fiber rate equations ({0}): gain {1:G4} dB at the carrier, signal {2:G4} -> {3:G4} W at {4:G4} MHz, pump {5:G4} -> {6:G4} W, ASE {7:G4} W forward / {8:G4} W backward, mean N2/N_t {9:G3}, Gamma_s {10:G3}, {11} sweeps; photon balance closes to {12:G2}",
                med.Name, v["rateGainDb"], sigIn, sigOut, rep / 1e6, pumpIn, pumpOut, aseF, aseB, re.MeanInversion, gs, re.Sweeps, bal.Residual));
            // validity of the average-power steady state
            double esat = GainMedium.H * w0 / (2 * Math.PI) * Spec.DopedAreaM2 / Math.Max(1e-60, gs * (med.SigmaA(w0) + med.SigmaE(w0)));
            double eOut = pout.TotalEnergyJ();
            v["saturationEnergyJ"] = esat;
            if (eOut > 0.1 * esat)
                ctx.Result.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}': the output pulse energy {1:G3} J is {2:G2} of the saturation energy {3:G3} J; the rate-equation gain holds the inversion fixed during the pulse (average-power steady state), so the pulse's own saturation is missing. Use a higher repetition rate per pulse energy, or the gain element with Frantz-Nodvik saturation.", Id, eOut, eOut / esat, esat));
            // the inversion relaxes at R + W + 1/tau (pumped and stimulated rates included), not at 1/tau alone
            double rateMax = re.RecoveryRates().Max();
            v["inversionRecoveryTimeS"] = 1 / rateMax;
            if (rep < 10 * rateMax)
                ctx.Result.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}': the inversion recovers in {1:G3} us (1 / (R + W + 1/tau) where the pump is strongest), which is {2:G2} of the pulse period; it changes between pulses, which the average-power steady state does not model (it needs repRateHz >> R + W + 1/tau).", Id, 1e6 / rateMax, rep / rateMax));
            if (Math.Abs(bal.Residual) > 1e-6)
                ctx.Result.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}': the photon balance of the rate equations closes only to {1:G2}; lower rateEquations.tolerance or raise maxSweeps.", Id, bal.Residual));
        }
    }
}
