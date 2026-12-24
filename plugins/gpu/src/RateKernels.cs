// RateKernels.cs -- device kernels and host side of the rate-equation gain jobs (core: Numerics/RateEquationDevice.cs).
//
// What it does. The jobs of FiberRateEquations and GainCrystal run here with the same arithmetic as the CPU code, in double precision
// (the block is compiled only into the default program, not the single-precision one, so FP32-only devices and Metal never see it):
//   uf_fre_sweep    one Gauss-Seidel sweep of the fibre rate equations: ONE work group walks the slices in order; per slice all items
//                   step their channels exactly (uf_fre_step = FiberRateEquations.Step, with its Taylor branch) and reduce R and W in
//                   local memory; every item then takes the same Illinois regula falsi decision (SolveSlice), so the slice's N2 is the CPU's
//                   to rounding (only the order of the channel sums differs).
//   uf_fre_march    every channel stepped through the fibre at frozen N2 (one work group per inversion profile of a batch: Newton's residual,
//                   or the S perturbed profiles of its Jacobian in one launch); per step a local reduction of R and W per slice.
//   uf_gc_pump      a whole cw pumping interval (mode 0) or decay with ASE (mode 1) of a gain crystal in ONE work group: pump sweep per
//                   cell, the inter-pulse ASE of AseModel (every (cell, frequency, direction) column marched at frozen N2 by its own item,
//                   the per-slice sums in the CPU's order: frequency, then direction), the sub-step count from max W, the exact
//                   exponential inversion update.
//   uf_gc_fastpass  one energy-model pass (GainCrystal.FastPass): items compute the bin exponents, item 0 sums in the CPU's order,
//                   Frantz-Nodvik scale, depletion.
// RateKernels.Run(stream, job) uploads a job, launches, and downloads its outputs.
using System;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Plugins.Gpu
{
    public static class RateKernels
    {
        /// <summary>The kernels (appended to <see cref="Kernels.Source"/>; double precision only).</summary>
        public const string Body = @"
#ifndef UF_SINGLE
/* ---------------------------------------------------------------- rate-equation gain: double precision only */
#ifdef UF_OPENCL
#define LPTR __local
#define GSYNC() barrier(CLK_LOCAL_MEM_FENCE | CLK_GLOBAL_MEM_FENCE)
#else
#define LPTR
#define GSYNC() __syncthreads()
#endif

/* FiberRateEquations.Step: Q after a slice of length dz at constant gamma and source, and int Q dz (integral) */
DEVFN double uf_fre_step(double qIn, double gamma, double source, double dz, double* integral)
{
    double x = gamma * dz, e1, e2;
    if (fabs(x) < 0.1) {
        double t = 1.0, f1 = 0.0, f2 = 0.0, fac = 1.0;
        for (int m = 0; m <= 10; m++) { fac *= m + 1; f1 += t / fac; f2 += t / (fac * (m + 2)); t *= x; }
        e1 = f1; e2 = f2;
        *integral = qIn * dz * e1 + source * dz * dz * e2;
        return qIn * (1.0 + x * e1) + source * dz * e1;
    }
    double ex = exp(x);
    e1 = (ex - 1.0) / x; e2 = (e1 - 1.0) / x;
    *integral = qIn * dz * e1 + source * dz * dz * e2;
    return qIn * ex + source * dz * e1;
}

/* channel k at inversion n2: gamma and the spontaneous source (P: 8 values per channel, RateEquationDevice.cs FiberRateTable) */
DEVFN double uf_fre_gamma(G const double* P, int k, double n2, double Nt)
{
    return P[8 * k + 1] * (P[8 * k + 3] * n2 - P[8 * k + 2] * (Nt - n2)) - P[8 * k + 4];
}
DEVFN double uf_fre_source(G const double* P, int k, double n2)
{
    return P[8 * k + 6] > 0.0 ? P[8 * k + 7] * P[8 * k + 1] * P[8 * k + 3] * n2 * P[8 * k + 6] : 0.0;
}

/* F(n2) = n2 (R + W + 1/tau) - Nt R of slice j at the entry fluxes in Q (SolveSlice); with write, also the exits of the channels that
   travel the sweep's way. All items return the same value (broadcast through sr[0], sw[0]). */
DEVFN double uf_fre_F(double x, int j, int forward, int write, G const double* P, int K, int S, double dz, double A, double Nt, double tau,
                      G double* Q, LPTR double* sr, LPTR double* sw, double* scale)
{
    int S1 = S + 1;
    double r = 0.0, w = 0.0;
    for (int k = LID; k < K; k += LSZ) {
        int fwd = P[8 * k] > 0.0;
        double qin = fwd ? Q[k * S1 + j] : Q[k * S1 + j + 1], integral;
        double q = uf_fre_step(qin, uf_fre_gamma(P, k, x, Nt), uf_fre_source(P, k, x), dz, &integral);
        double qb = integral / dz;
        r += P[8 * k + 2] * P[8 * k + 1] * qb; w += P[8 * k + 3] * P[8 * k + 1] * qb;
        if (write && fwd == forward) Q[k * S1 + (fwd ? j + 1 : j)] = q;
    }
    sr[LID] = r; sw[LID] = w;
    SYNC();
    for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) { sr[LID] += sr[LID + s]; sw[LID] += sw[LID + s]; } SYNC(); }
    double R = sr[0] / A, W = sw[0] / A;
    SYNC();
    *scale = Nt * (R + W + 1.0 / tau);
    return x * (R + W + 1.0 / tau) - Nt * R;
}

/* one sweep (launch with ONE work group): N2[S] and Q[K (S + 1)] updated; out[0] = largest |change| / Nt */
KERNEL void uf_fre_sweep(G const double* P, int K, int S, double dz, double A, double Nt, double tau, int forward,
                         G double* N2, G double* Q, G double* out)
{
    LOC double sr[256];
    LOC double sw[256];
    double change = 0.0, sc = 0.0;
    for (int jj = 0; jj < S; jj++) {
        int j = forward ? jj : S - 1 - jj;
        double guess = N2[j];
        double lo = 0.0, hi = Nt, root;
        double flo = uf_fre_F(lo, j, forward, 0, P, K, S, dz, A, Nt, tau, Q, sr, sw, &sc);
        if (flo >= 0.0) root = 0.0;
        else {
            double fhi = uf_fre_F(hi, j, forward, 0, P, K, S, dz, A, Nt, tau, Q, sr, sw, &sc);
            double x = fmax(lo, fmin(hi, guess));
            double fx = uf_fre_F(x, j, forward, 0, P, K, S, dz, A, Nt, tau, Q, sr, sw, &sc);
            root = x;
            if (!(fabs(fx) <= 1e-14 * sc)) {
                if (fx < 0.0) { lo = x; flo = fx; } else { hi = x; fhi = fx; }
                int side = 0, done = 0;
                for (int it = 0; it < 300; it++) {
                    double xn = (lo * fhi - hi * flo) / (fhi - flo);
                    if (!(xn > lo && xn < hi)) xn = 0.5 * (lo + hi);
                    double fn = uf_fre_F(xn, j, forward, 0, P, K, S, dz, A, Nt, tau, Q, sr, sw, &sc);
                    root = xn;
                    if (fabs(fn) <= 1e-14 * sc || hi - lo <= 1e-15 * Nt) { done = 1; break; }
                    if (fn < 0.0) { lo = xn; flo = fn; if (side == -1) fhi *= 0.5; side = -1; }
                    else { hi = xn; fhi = fn; if (side == 1) flo *= 0.5; side = 1; }
                }
                if (!done) root = 0.5 * (lo + hi);
            }
        }
        uf_fre_F(root, j, forward, 1, P, K, S, dz, A, Nt, tau, Q, sr, sw, &sc);   /* the exits at the value returned */
        change = fmax(change, fabs(root - guess) / Nt);
        GSYNC();
        if (LID == 0) N2[j] = root;
        GSYNC();
    }
    if (LID == 0) out[0] = change;
}

/* every channel through the fibre at frozen N2 (one work group per profile b of the batch): R, W [B S] (1/s per ion), Q when writeQ */
KERNEL void uf_fre_march(G const double* P, int K, int S, double dz, double A, double Nt, int B,
                         G const double* N2, G double* R, G double* W, G double* Q, int writeQ)
{
    LOC double rf[256];
    LOC double wf[256];
    LOC double rb[256];
    LOC double wb[256];
    int S1 = S + 1;
    for (int b = GRP; b < B; b += NGRP) {
        G const double* n2 = N2 + (long)b * S;
        for (int i = LID; i < S; i += LSZ) { R[(long)b * S + i] = 0.0; W[(long)b * S + i] = 0.0; }
        GSYNC();
        for (int k0 = 0; k0 < K; k0 += LSZ) {
            int k = k0 + LID, on = k < K;
            int fwd = on ? P[8 * k] > 0.0 : 1;
            double q = on ? P[8 * k + 5] : 0.0;
            if (on && writeQ) Q[k * S1 + (fwd ? 0 : S)] = q;
            for (int t = 0; t < S; t++) {
                double cr = 0.0, cw = 0.0;
                if (on) {
                    int j = fwd ? t : S - 1 - t;
                    double integral;
                    q = uf_fre_step(q, uf_fre_gamma(P, k, n2[j], Nt), uf_fre_source(P, k, n2[j]), dz, &integral);
                    if (writeQ) Q[k * S1 + (fwd ? j + 1 : j)] = q;
                    double qb = integral / dz;
                    cr = P[8 * k + 2] * P[8 * k + 1] * qb / A; cw = P[8 * k + 3] * P[8 * k + 1] * qb / A;
                }
                rf[LID] = fwd ? cr : 0.0; wf[LID] = fwd ? cw : 0.0; rb[LID] = fwd ? 0.0 : cr; wb[LID] = fwd ? 0.0 : cw;
                SYNC();
                for (int s = LSZ / 2; s > 0; s >>= 1) {
                    if (LID < s) { rf[LID] += rf[LID + s]; wf[LID] += wf[LID + s]; rb[LID] += rb[LID + s]; wb[LID] += wb[LID + s]; }
                    SYNC();
                }
                if (LID == 0) {
                    R[(long)b * S + t] += rf[0]; W[(long)b * S + t] += wf[0];
                    R[(long)b * S + S - 1 - t] += rb[0]; W[(long)b * S + S - 1 - t] += wb[0];
                }
                SYNC();
            }
        }
        GSYNC();
    }
}

/* AseModel.Slice: I after a slice at constant gamma and source; stim = I_out - I_in - source dz */
DEVFN double uf_ase_slice(double iIn, double gamma, double source, double dz, double* stim)
{
    double x = gamma * dz, e = exp(x);
    double iOut = iIn * e + source * dz * (fabs(x) < 1e-8 ? 1.0 + 0.5 * x : (e - 1.0) / x);
    *stim = iOut - iIn - source * dz;
    return iOut;
}

/* AseModel.Rates inside one work group: W[k] = stimulated ASE photons per ion per second at N2; returns max W (all items) */
DEVFN double uf_gc_rates(int Nz, int C, int Kf, double dz, double dnu, double pol, G const double* ase, G const double* Nt, G const double* N2,
                         G double* scr, G double* W, LPTR double* sm)
{
    int cols = C * Kf * 2;
    for (int col = LID; col < cols; col += LSZ) {
        int c = col / (2 * Kf), r = col % (2 * Kf), i = r / 2, dir = r % 2;
        double hv = ase[4 * i], q = ase[4 * i + 1], se = ase[4 * i + 2], sa = ase[4 * i + 3], I = 0.0;
        for (int jj = 0; jj < Nz; jj++) {
            int j = dir == 0 ? jj : Nz - 1 - jj, k = j * C + c;
            double n2 = N2[k], n1 = Nt[k] - n2, stim;
            I = uf_ase_slice(I, se * n2 - sa * n1, pol * hv * se * n2 * q, dz, &stim);
            scr[(long)col * Nz + j] = dnu * stim / (hv * dz);
        }
    }
    GSYNC();
    double mx = -1.0e308;
    for (int k = LID; k < Nz * C; k += LSZ) {
        int j = k / C, c = k % C;
        double ph = 0.0;
        for (int r = 0; r < 2 * Kf; r++) ph += scr[((long)c * 2 * Kf + r) * Nz + j];
        double v = N2[k] > 0.0 ? ph / N2[k] : 0.0;
        W[k] = v; mx = fmax(mx, v);
    }
    sm[LID] = mx;
    SYNC();
    for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) sm[LID] = fmax(sm[LID], sm[LID + s]); SYNC(); }
    double m = sm[0];
    SYNC();
    GSYNC();
    return m;
}

/* mode 0: GainCrystal.PumpCw(T, steps, tally) for a cw pump; mode 1: GainCrystal.Decay(T) with ASE (steps given). ONE work group.
   prm: [0] dz, [1] T, [2] tau, [3] sap, [4] sep, [5] hv pump, [6] pump power, [7] ASE bin width, [8] polarisations */
KERNEL void uf_gc_pump(int mode, int Nz, int C, int steps, int tally, int passes, int Kf, G const double* prm,
                       G const double* Nt, G const double* area, G const double* shape, G const double* ase,
                       G double* N2, G double* phiF, G double* phiB, G double* W, G double* tal, G double* scr)
{
    LOC double sm[256];
    double dz = prm[0], T = prm[1], tau = prm[2], sap = prm[3], sep = prm[4], hv = prm[5], pw = prm[6], dnu = prm[7], pol = prm[8];
    int NC = Nz * C;
    if (mode == 0) {
        double dt = T / steps;
        for (int s = 0; s < steps; s++) {
            for (int c = LID; c < C; c += LSZ) {
                double I = pw * shape[c];
                for (int j = 0; j < Nz; j++) {
                    int k = j * C + c; double a = sap * (Nt[k] - N2[k]) - sep * N2[k], t = exp(-a * dz);
                    phiF[k] = I * (1.0 - t) / fmax(1e-300, a * dz) / hv;
                    if (tally) tal[k] += I * (1.0 - t) * area[c] * dt;
                    I *= t;
                }
                if (passes == 2)
                    for (int j = Nz - 1; j >= 0; j--) {
                        int k = j * C + c; double a = sap * (Nt[k] - N2[k]) - sep * N2[k], t = exp(-a * dz);
                        phiB[k] = I * (1.0 - t) / fmax(1e-300, a * dz) / hv;
                        if (tally) tal[k] += I * (1.0 - t) * area[c] * dt;
                        I *= t;
                    }
            }
            GSYNC();
            int sub = 1;
            if (Kf > 0) { double mw = uf_gc_rates(Nz, C, Kf, dz, dnu, pol, ase, Nt, N2, scr, W, sm); sub = (int)fmin(40.0, fmax(1.0, ceil(dt * mw / 0.3))); }
            for (int q = 0; q < sub; q++) {
                if (Kf > 0 && q > 0) uf_gc_rates(Nz, C, Kf, dz, dnu, pol, ase, Nt, N2, scr, W, sm);
                double h = dt / sub;
                for (int k = LID; k < NC; k += LSZ) {
                    double phi = phiF[k] + phiB[k];
                    double Av = sap * Nt[k] * phi, Bv = (sap + sep) * phi + 1.0 / tau + (Kf > 0 ? W[k] : 0.0);
                    Bv = fmax(Bv, 1e-3 / tau);
                    double ninf = Av / Bv;
                    N2[k] = ninf + (N2[k] - ninf) * exp(-Bv * h);
                }
                GSYNC();
            }
        }
    } else {
        double h = T / steps;
        for (int s = 0; s < steps; s++) {
            double mw = fmax(1e-30, uf_gc_rates(Nz, C, Kf, dz, dnu, pol, ase, Nt, N2, scr, W, sm));
            int sub = (int)fmin(40.0, fmax(1.0, ceil(h * mw / 0.3)));
            for (int q = 0; q < sub; q++) {
                if (q > 0) uf_gc_rates(Nz, C, Kf, dz, dnu, pol, ase, Nt, N2, scr, W, sm);
                double f = exp(-h / sub / tau);
                for (int k = LID; k < NC; k += LSZ) N2[k] *= f * exp(-W[k] * h / sub);
                GSYNC();
            }
        }
    }
}

/* GainCrystal.FrantzNodvikScale */
DEVFN double uf_fn_scale(double fluence, double fsat, double g0)
{
    if (!(g0 > 0.0) || fabs(log(g0)) < 1e-12 || !(fsat > 0.0)) return 1.0;
    double x = fluence / fsat;
    if (!(x > 0.0)) return 1.0;
    double lnArg = x < 700.0 ? log1p(g0 * expm1(x)) : x + log(g0);   /* log1p / expm1: no cancellation for small x (as the CPU) */
    if (!(lnArg > 0.0)) return 1.0;
    double lnG = log(lnArg / x);
    double s = lnG / log(g0);
    return fmax(0.0, fmin(1.0, s));
}

/* GainCrystal.FastPass through cell c (ONE work group). prm: [0] dz, [1] area, [2] hbar. out[0] = energy gained */
KERNEL void uf_gc_fastpass(int Nz, int C, int c, int reverse, int nb, G const double* prm, G const double* Nt, G double* N2,
                           G double* e, G const double* bse, G const double* bsa, G const double* bom, G double* gx, G double* ex, G double* out)
{
    LOC double sv[2];
    double dz = prm[0], area = prm[1], hbar = prm[2], gained = 0.0;
    for (int jj = 0; jj < Nz; jj++) {
        int j = reverse ? Nz - 1 - jj : jj, k = j * C + c;
        double n2 = N2[k], nt = Nt[k];
        for (int q = LID; q < nb; q += LSZ) { gx[q] = (bse[q] * n2 - bsa[q] * (nt - n2)) * dz; ex[q] = exp(gx[q]); }
        GSYNC();
        if (LID == 0) {
            double E0 = 0.0, Ess = 0.0, sig = 0.0, hv = 0.0;
            for (int q = 0; q < nb; q++) { E0 += e[q]; Ess += e[q] * ex[q]; sig += e[q] * (bse[q] + bsa[q]); hv += e[q] * hbar * bom[q]; }
            int skip = E0 <= 0.0 || sig <= 0.0;
            sv[0] = skip ? 0.0 : 1.0;
            sv[1] = skip ? 1.0 : uf_fn_scale(E0 / area, hv / sig, Ess / E0);
        }
        SYNC();
        int run = sv[0] > 0.0; double s = sv[1];
        SYNC();
        if (run) {
            for (int q = LID; q < nb; q += LSZ) ex[q] = e[q] * (exp(gx[q] * s) - 1.0);
            GSYNC();
            if (LID == 0) {
                double photons = 0.0;
                for (int q = 0; q < nb; q++) { double de = ex[q]; e[q] += de; gained += de; photons += de / (hbar * bom[q]); }
                N2[k] = fmax(0.0, fmin(nt, n2 - photons / (area * dz)));
            }
        }
        GSYNC();
    }
    if (LID == 0) out[0] = gained;
}
#endif
";

        /// <summary>Run <paramref name="job"/> on the stream's device (throws <see cref="GpuException"/> on a device error).</summary>
        public static void Run(GpuStream s, RateJob job)
        {
            switch (job)
            {
                case FiberSweepJob j: Sweep(s, j); break;
                case FiberMarchJob j: March(s, j); break;
                case CrystalPumpJob j: Pump(s, j); break;
                case CrystalPassJob j: Pass(s, j); break;
                case CrystalFullPassJob j: GainPass.Run(s, j); break;
                default: throw new GpuException("unknown rate-equation job " + job.GetType().Name);
            }
        }

        private static GpuBuffer Up(GpuStream s, double[] a)
        {
            var b = s.Context.Alloc(8L * Math.Max(1, a.Length));
            if (a.Length > 0) s.Write(b, a);
            return b;
        }

        private static void Sweep(GpuStream s, FiberSweepJob j)
        {
            var t = j.T; var o = new double[1];
            using (var p = Up(s, t.Channels)) using (var n2 = Up(s, j.N2)) using (var q = Up(s, j.Q)) using (var outB = Up(s, o))
            {
                s.Launch("uf_fre_sweep", 1, p, t.K, t.S, t.Dz, t.AreaM2, t.Nt, t.TauS, j.Forward ? 1 : 0, n2, q, outB);
                s.Read(n2, j.N2); s.Read(q, j.Q); s.Read(outB, o);
            }
            j.Change = o[0];
        }

        private static void March(GpuStream s, FiberMarchJob j)
        {
            var t = j.T; bool wq = j.Q != null && j.Batch == 1;
            using (var p = Up(s, t.Channels)) using (var n2 = Up(s, j.N2))
            using (var r = s.Context.Alloc(8L * j.Batch * t.S)) using (var w = s.Context.Alloc(8L * j.Batch * t.S))
            using (var q = s.Context.Alloc(wq ? 8L * t.K * (t.S + 1) : 8))
            {
                s.Launch("uf_fre_march", Math.Min(j.Batch, s.Context.MaxGroups), p, t.K, t.S, t.Dz, t.AreaM2, t.Nt, j.Batch, n2, r, w, q, wq ? 1 : 0);
                s.Read(r, j.R); s.Read(w, j.W);
                if (wq) s.Read(q, j.Q);
            }
        }

        private static void Pump(GpuStream s, CrystalPumpJob j)
        {
            var t = j.T; int nc = t.Nz * t.Cells, kf = t.AsePoints;
            if (j.Mode == 1 && kf == 0) throw new GpuException("decay job without ASE");
            var prm = new[] { t.Dz, j.DurationS, t.TauS, t.PumpSigmaA, t.PumpSigmaE, t.PumpPhotonJ, t.PumpPowerW, t.AseBinHz, (double)t.AsePolarizations };
            var zeros = new double[nc];
            using (var pb = Up(s, prm)) using (var nt = Up(s, t.Nt)) using (var area = Up(s, t.CellArea)) using (var shape = Up(s, t.PumpShape ?? new double[t.Cells]))
            using (var ase = Up(s, t.Ase ?? new double[4])) using (var n2 = Up(s, j.N2))
            using (var phiF = Up(s, zeros)) using (var phiB = Up(s, zeros)) using (var w = Up(s, zeros)) using (var tal = Up(s, zeros))
            using (var scr = s.Context.Alloc(8L * Math.Max(1, 2L * kf * nc)))
            {
                s.Launch("uf_gc_pump", 1, j.Mode, t.Nz, t.Cells, j.Steps, j.Tally ? 1 : 0, t.PumpPasses, kf, pb, nt, area, shape, ase, n2, phiF, phiB, w, tal, scr);
                s.Read(n2, j.N2);
                if (j.Tally && j.Absorbed != null) s.Read(tal, j.Absorbed);
            }
        }

        private static void Pass(GpuStream s, CrystalPassJob j)
        {
            var t = j.T; int nb = j.E.Length; var o = new double[1];
            using (var pb = Up(s, new[] { t.Dz, j.AreaM2, j.Hbar })) using (var nt = Up(s, t.Nt)) using (var n2 = Up(s, j.N2)) using (var e = Up(s, j.E))
            using (var se = Up(s, j.SigmaE)) using (var sa = Up(s, j.SigmaA)) using (var om = Up(s, j.Omega))
            using (var gx = s.Context.Alloc(8L * nb)) using (var ex = s.Context.Alloc(8L * nb)) using (var outB = Up(s, o))
            {
                s.Launch("uf_gc_fastpass", 1, t.Nz, t.Cells, j.Cell, j.Reverse ? 1 : 0, nb, pb, nt, n2, e, se, sa, om, gx, ex, outB);
                s.Read(n2, j.N2); s.Read(e, j.E); s.Read(outB, o);
            }
            j.Gained = o[0];
        }
    }
}
