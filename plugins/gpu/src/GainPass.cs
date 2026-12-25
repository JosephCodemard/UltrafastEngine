// GainPass.cs -- the full-model pass of a gain crystal on a device (core: CrystalFullPassJob, GainCrystal.Pass1D and PassSpatial).
//
// What it does. The same arithmetic as the CPU code, in double precision (FP32-only devices are refused: the Frantz-Nodvik scale needs
// log1p / expm1 below FP32 rounding). Spectra are held in natural FFT order (the host swaps halves on upload and download).
// 1-D (GainPass.Run1D): the host drives the slices; per slice the half step (uf_mul), per arrival group two reductions (uf_gp_gain_sums,
// uf_gp_gain_apply) with the Frantz-Nodvik scale and the inversion N2 on the host, the ASE seed (unit noise drawn on the host from the
// crystal's random sequence, uploaded, scaled by uf_gp_ase), the energy reduction, and every few slices the self-phase modulation
// (FFT pair and uf_gp_spm). The reductions keep one partial sum per work group; the host adds them.
// Spatial (GainPass.RunSpatial): per slice the half step in k space, the transform to space (DeviceTransverse), one work group per
// transverse cell for the index / absorption phase and the time-ordered gain (uf_gp_cell), the batched FFT pair and SPM (uf_gp_rows_spm),
// and the transform back. The ASE seed is 1-D only, as on the CPU.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Gain;
using UltrafastEngine.Numerics;
using UltrafastEngine.Transverse;

namespace UltrafastEngine.Plugins.Gpu
{
    internal static class GainPass
    {
        /// <summary>The kernels (appended to <see cref="Kernels.Source"/>; double precision only).</summary>
        public const string Body = @"
#ifndef UF_SINGLE
/* ---------------------------------------------------------------- gain crystal, full-model pass */
KERNEL void uf_gp_energy(G const cplx* a, G const cplx* b, int hasB, int n, G double* part)
{
    double s = 0.0;
    for (int i = GID; i < n; i += GSZ) s += cabs2(a[i]) + (hasB ? cabs2(b[i]) : 0.0);
    LOC double sm[256];
    sm[LID] = s; SYNC();
    for (int k = LSZ / 2; k > 0; k >>= 1) { if (LID < k) sm[LID] += sm[LID + k]; SYNC(); }
    if (LID == 0) part[GRP] = sm[0];
}

/* E0, Ess, sigma and h nu weighted sums of one arrival group (GainCrystal.GainStep) */
KERNEL void uf_gp_gain_sums(G const cplx* ax, G const cplx* ay, int hasY, G const int* idx, int off, int cnt, G const double* se, G const double* sa,
                            G const double* om, double n2, double ntot, double dz, double norm, double hbar, G double* part)
{
    double E0 = 0.0, Ess = 0.0, sig = 0.0, hv = 0.0;
    for (int q = GID; q < cnt; q += GSZ) {
        int i = idx[off + q];
        double e = se[i], a = sa[i], w = om[i];
        if ((e == 0.0 && a == 0.0) || w <= 0.0) continue;
        double e0 = (cabs2(ax[i]) + (hasY ? cabs2(ay[i]) : 0.0)) * norm;
        if (e0 == 0.0) continue;
        double gz = (e * n2 - a * (ntot - n2)) * dz;
        E0 += e0; Ess += e0 * exp(gz); sig += e0 * (e + a); hv += e0 * hbar * w;
    }
    LOC double s0[256];
    LOC double s1[256];
    LOC double s2[256];
    LOC double s3[256];
    s0[LID] = E0; s1[LID] = Ess; s2[LID] = sig; s3[LID] = hv; SYNC();
    for (int k = LSZ / 2; k > 0; k >>= 1) { if (LID < k) { s0[LID] += s0[LID + k]; s1[LID] += s1[LID + k]; s2[LID] += s2[LID + k]; s3[LID] += s3[LID + k]; } SYNC(); }
    if (LID == 0) { part[4 * GRP] = s0[0]; part[4 * GRP + 1] = s1[0]; part[4 * GRP + 2] = s2[0]; part[4 * GRP + 3] = s3[0]; }
}

/* amplify one arrival group by the scaled exponents; part[2 g] photons gained, part[2 g + 1] energy gained */
KERNEL void uf_gp_gain_apply(G cplx* ax, G cplx* ay, int hasY, G const int* idx, int off, int cnt, G const double* se, G const double* sa,
                             G const double* om, double n2, double ntot, double dz, double norm, double scale, double hbar, G double* part)
{
    double gained = 0.0, eg = 0.0;
    for (int q = GID; q < cnt; q += GSZ) {
        int i = idx[off + q];
        double e = se[i], a = sa[i], w = om[i];
        if ((e == 0.0 && a == 0.0) || w <= 0.0) continue;
        double gz = (e * n2 - a * (ntot - n2)) * dz;
        double f = exp(0.5 * gz * scale);
        double e0 = (cabs2(ax[i]) + (hasY ? cabs2(ay[i]) : 0.0)) * norm;
        ax[i] = csc(ax[i], f); if (hasY) ay[i] = csc(ay[i], f);
        gained += e0 * (f * f - 1.0) / (hbar * w); eg += e0 * (f * f - 1.0);
    }
    LOC double s0[256];
    LOC double s1[256];
    s0[LID] = gained; s1[LID] = eg; SYNC();
    for (int k = LSZ / 2; k > 0; k >>= 1) { if (LID < k) { s0[LID] += s0[LID + k]; s1[LID] += s1[LID + k]; } SYNC(); }
    if (LID == 0) { part[2 * GRP] = s0[0]; part[2 * GRP + 1] = s1[0]; }
}

/* spontaneous emission into the signal mode (GainCrystal.AddAse); z = unit noise */
KERNEL void uf_gp_ase(G cplx* a, G const cplx* z, G const double* se, G const double* om, double n2, double dz, double hbar, double norm, int n, G double* part)
{
    double tot = 0.0;
    for (int i = GID; i < n; i += GSZ) {
        double w = om[i], e = se[i];
        if (w <= 0.0 || e <= 0.0) continue;
        double amp = sqrt(hbar * w * e * n2 * dz / norm);
        double before = cabs2(a[i]);
        a[i] = cadd(a[i], csc(z[i], amp));
        tot += (cabs2(a[i]) - before) * norm;
    }
    LOC double sm[256];
    sm[LID] = tot; SYNC();
    for (int k = LSZ / 2; k > 0; k >>= 1) { if (LID < k) sm[LID] += sm[LID + k]; SYNC(); }
    if (LID == 0) part[GRP] = sm[0];
}

/* SPM of a sub-step: phase = c (sPrev + P inv), c = k0 n2 / A * W / 2; P is |tx|^2 + |ty|^2 (usePin 0) or Pin (the shape after the
   second half step of dispersion). part[g] = the largest phase. */
KERNEL void uf_gp_spm(G cplx* tx, G cplx* ty, int hasY, G const cplx* px, G const cplx* py, int usePin, G double* sPrev, double inv, double c, int n, G double* part)
{
    double pk = 0.0;
    for (int i = GID; i < n; i += GSZ) {
        double P = usePin ? cabs2(px[i]) + (hasY ? cabs2(py[i]) : 0.0) : cabs2(tx[i]) + (hasY ? cabs2(ty[i]) : 0.0);
        double sEnd = P * inv;
        double ph = c * (sPrev[i] + sEnd);
        pk = fmax(pk, ph);
        sPrev[i] = sEnd;
        cplx r = C2(cos(ph), sin(ph));
        tx[i] = cmul(tx[i], r); if (hasY) ty[i] = cmul(ty[i], r);
    }
    LOC double sm[256];
    sm[LID] = pk; SYNC();
    for (int k = LSZ / 2; k > 0; k >>= 1) { if (LID < k) sm[LID] = fmax(sm[LID], sm[LID + k]); SYNC(); }
    if (LID == 0) part[GRP] = sm[0];
}

/* one transverse cell per work group: index / absorption phase, the time-ordered gain of the arrival groups, depletion.
   out[4 m]: photons / m^2, energy gained / m^2, spectral energy before and after. */
KERNEL void uf_gp_cell(G cplx* E, int n, int M, int j, int usePhase, G const double* dn, G const double* al, G const double* omc, G const double* Nt, G double* N2,
                       G const int* idx, G const int* goff, int nG, G const double* se, G const double* sa, G const double* om, double dz, double norm, double hbar, G double* out)
{
    LOC double s0[256];
    LOC double s1[256];
    LOC double s2[256];
    LOC double s3[256];
    for (int m = GRP; m < M; m += NGRP) {
        G cplx* row = E + (long)m * n;
        int k = j * M + m;
        double eIn = 0.0;
        for (int i = LID; i < n; i += LSZ) eIn += cabs2(row[i]);
        s0[LID] = eIn; SYNC();
        for (int r = LSZ / 2; r > 0; r >>= 1) { if (LID < r) s0[LID] += s0[LID + r]; SYNC(); }
        eIn = s0[0]; SYNC();
        if (usePhase) {
            for (int i = LID; i < n; i += LSZ) {
                double mag = exp(-0.5 * al[m] * dz), ph = omc[i] * dn[m] * dz;
                row[i] = cmul(row[i], C2(mag * cos(ph), mag * sin(ph)));
            }
            GSYNC();
        }
        double ntot = Nt[k], n2 = N2[k], photons = 0.0, energy = 0.0;
        for (int g = 0; g < nG; g++) {
            int off = goff[g], cnt = goff[g + 1] - off;
            double E0 = 0.0, Ess = 0.0, sig = 0.0, hv = 0.0;
            for (int q = LID; q < cnt; q += LSZ) {
                int i = idx[off + q];
                double e = se[i], a = sa[i], w = om[i];
                if ((e == 0.0 && a == 0.0) || w <= 0.0) continue;
                double e0 = cabs2(row[i]) * norm;
                if (e0 == 0.0) continue;
                double gz = (e * n2 - a * (ntot - n2)) * dz;
                E0 += e0; Ess += e0 * exp(gz); sig += e0 * (e + a); hv += e0 * hbar * w;
            }
            s0[LID] = E0; s1[LID] = Ess; s2[LID] = sig; s3[LID] = hv; SYNC();
            for (int r = LSZ / 2; r > 0; r >>= 1) { if (LID < r) { s0[LID] += s0[LID + r]; s1[LID] += s1[LID + r]; s2[LID] += s2[LID + r]; s3[LID] += s3[LID + r]; } SYNC(); }
            double scale = s0[0] > 0.0 ? uf_fn_scale(s0[0], s3[0] / s2[0], s1[0] / s0[0]) : 1.0;   /* area 1: the field is sqrt(W/m^2) */
            SYNC();
            double gained = 0.0, eg = 0.0;
            for (int q = LID; q < cnt; q += LSZ) {
                int i = idx[off + q];
                double e = se[i], a = sa[i], w = om[i];
                if ((e == 0.0 && a == 0.0) || w <= 0.0) continue;
                double gz = (e * n2 - a * (ntot - n2)) * dz;
                double f = exp(0.5 * gz * scale);
                double e0 = cabs2(row[i]) * norm;
                row[i] = csc(row[i], f);
                gained += e0 * (f * f - 1.0) / (hbar * w); eg += e0 * (f * f - 1.0);
            }
            GSYNC();
            s0[LID] = gained; s1[LID] = eg; SYNC();
            for (int r = LSZ / 2; r > 0; r >>= 1) { if (LID < r) { s0[LID] += s0[LID + r]; s1[LID] += s1[LID + r]; } SYNC(); }
            n2 = fmax(0.0, fmin(ntot, n2 - s0[0] / dz));
            photons += s0[0]; energy += s1[0];
            SYNC();
        }
        double eOut = 0.0;
        for (int i = LID; i < n; i += LSZ) eOut += cabs2(row[i]);
        s0[LID] = eOut; SYNC();
        for (int r = LSZ / 2; r > 0; r >>= 1) { if (LID < r) s0[LID] += s0[LID + r]; SYNC(); }
        if (LID == 0) { N2[k] = n2; out[4 * m] = photons; out[4 * m + 1] = energy; out[4 * m + 2] = eIn; out[4 * m + 3] = s0[0]; }
        SYNC();
        GSYNC();
    }
}

/* SPM of every transverse cell in time (GainCrystal.PassSpatial): leff from the cell's energies before and after (stat, uf_gp_cell);
   pk[g] = the largest phase of the group's cells */
KERNEL void uf_gp_rows_spm(G cplx* T, int n, int M, double k0, double n2, G const double* sc, double dz, G const double* stat, G double* pk)
{
    double mx = 0.0;
    int len = n * M;
    for (int q = GID; q < len; q += GSZ) {
        int m = q / n;
        double eIn = stat[4 * m + 2], eOut = stat[4 * m + 3], leff = dz;
        if (eOut > 0.0) {
            double lm;
            if (!(eIn > 0.0)) lm = 0.5 * (fmax(0.0, eIn) + fmax(0.0, eOut));
            else {
                double x = eOut / eIn - 1.0;
                lm = fabs(x) < 1e-4 ? eIn * (1.0 + x / 2.0 - x * x / 12.0 + x * x * x / 24.0) : (eOut - eIn) / log(eOut / eIn);
            }
            leff = dz * lm / eOut;
        }
        double ph = k0 * sc[m] * n2 * cabs2(T[q]) * leff;
        T[q] = cmul(T[q], C2(cos(ph), sin(ph)));
        mx = fmax(mx, ph);
    }
    LOC double sm[256];
    sm[LID] = mx; SYNC();
    for (int k = LSZ / 2; k > 0; k >>= 1) { if (LID < k) sm[LID] = fmax(sm[LID], sm[LID + k]); SYNC(); }
    if (LID == 0) pk[GRP] = sm[0];
}
#endif
";

        private sealed class Pool : IDisposable
        {
            private readonly List<IDisposable> _all = new List<IDisposable>();
            private readonly GpuStream _s;
            public Pool(GpuStream s) { _s = s; }
            public GpuBuffer Alloc(long bytes) { var b = _s.Context.Alloc(Math.Max(16, bytes)); _all.Add(b); return b; }
            public GpuBuffer Real(double[] a) { var b = Alloc(8L * a.Length); _s.Write(b, a); return b; }
            public GpuBuffer Cplx(Complex[] a) { var b = Alloc(16L * a.Length); _s.Write(b, a); return b; }
            public unsafe GpuBuffer Int(int[] a) { var b = Alloc(4L * a.Length); fixed (int* p = a) _s.Write(b, 0, p, 4L * a.Length); return b; }
            public T Keep<T>(T d) where T : IDisposable { _all.Add(d); return d; }
            public void Dispose() { for (int i = _all.Count - 1; i >= 0; i--) _all[i].Dispose(); }
        }

        /// <summary>The bins of the arrival groups (all bins in one group when null) in natural order, and where each group starts.</summary>
        private static (int[] Index, int[] Offset) Indices(int[][] groups, int n)
        {
            if (groups == null) return (Enumerable.Range(0, n).ToArray(), new[] { 0, n });
            var idx = new List<int>(n); var off = new List<int> { 0 };
            foreach (var g in groups) { foreach (int i in g) idx.Add((i + n - n / 2) % n); off.Add(idx.Count); }   // centred bin i sits at raw bin (i - n/2) mod n (ifftshift; any n)
            return (idx.ToArray(), off.ToArray());
        }

        private static double[] Partials(GpuStream s, GpuBuffer part, int groups, int per)
        {
            var a = new double[groups * per]; s.Read(part, a);
            var sum = new double[per];
            for (int g = 0; g < groups; g++) for (int q = 0; q < per; q++) sum[q] += a[g * per + q];
            return sum;
        }

        private static double PartialMax(GpuStream s, GpuBuffer part, int groups)
        {
            var a = new double[groups]; s.Read(part, a);
            double m = 0; foreach (double v in a) m = Math.Max(m, v);
            return m;
        }

        public static void Run(GpuStream s, CrystalFullPassJob j)
        {
            if ((j.Samples & 1) != 0) throw new GpuException("odd grid length " + j.Samples);
            if (j.Basis == null) Run1D(s, j); else RunSpatial(s, j);
        }

        private static void Run1D(GpuStream s, CrystalFullPassJob j)
        {
            var t = j.T; var ctx = s.Context; int n = j.Samples, nz = j.Nz; bool hasY = j.Ay != null, spm = j.N2Kerr != 0;
            double dz = t.Dz, area = j.CellArea[0], norm = j.DTime / n;
            var (idx, off) = Indices(j.Groups, n);
            int ng = ctx.Groups(n);
            var ax = EnvelopeStepper.Natural(j.Ax, 1); var ay = hasY ? EnvelopeStepper.Natural(j.Ay, 1) : null;
            var n2s = (double[])j.N2.Clone();
            double photons = 0, egain = 0, aseJ = 0, bInt = 0, eNow = j.EnergyNow, stepW = 0, passW = j.PassWeight;
            using var p = new Pool(s);
            var fft = p.Keep(new GpuFft(s, n, 1));
            var gx = p.Cplx(ax); var gy = hasY ? p.Cplx(ay) : gx;
            var half = p.Cplx(EnvelopeStepper.Natural(j.Half, 1));
            var se = p.Real(EnvelopeStepper.Natural(j.SigmaE)); var sa = p.Real(EnvelopeStepper.Natural(j.SigmaA)); var om = p.Real(EnvelopeStepper.Natural(j.OmegaAbs));
            var gidx = p.Int(idx);
            var part = p.Alloc(8L * 4 * ng);
            GpuBuffer noise = j.Noise != null ? p.Alloc(16L * n) : null;
            GpuBuffer tx = null, ty = null, px = null, py = null, sPrev = null;
            if (spm)
            {
                sPrev = p.Real(EnvelopeStepper.Natural(j.SPrev));
                if (j.SpmEvery > 0)
                {
                    tx = p.Alloc(16L * n); ty = hasY ? p.Alloc(16L * n) : tx;
                    if (j.Dispersive) { px = p.Alloc(16L * n); py = hasY ? p.Alloc(16L * n) : px; }
                }
            }
            void Half() { s.Launch("uf_mul", ng, half, gx, gx, n); if (hasY) s.Launch("uf_mul", ng, half, gy, gy, n); }
            double Energy() { s.Launch("uf_gp_energy", ng, gx, gy, hasY ? 1 : 0, n, part); return Partials(s, part, ng, 1)[0]; }

            int since = 0;
            for (int jj = 0; jj < nz; jj++)
            {
                int slice = j.Reverse ? nz - 1 - jj : jj;
                Half();
                double ntot = t.Nt[slice];
                double sliceEg = 0;
                for (int g = 0; g + 1 < off.Length; g++)
                {
                    int cnt = off[g + 1] - off[g]; if (cnt == 0) continue;
                    double n2 = n2s[slice]; int m = ctx.Groups(cnt);
                    s.Launch("uf_gp_gain_sums", m, gx, gy, hasY ? 1 : 0, gidx, off[g], cnt, se, sa, om, n2, ntot, dz, norm, j.Hbar, part);
                    var v = Partials(s, part, m, 4);
                    double scale = v[0] > 0 ? GainCrystal.FrantzNodvikScale(v[0] / area, v[3] / v[2], v[1] / v[0]) : 1;
                    s.Launch("uf_gp_gain_apply", m, gx, gy, hasY ? 1 : 0, gidx, off[g], cnt, se, sa, om, n2, ntot, dz, norm, scale, j.Hbar, part);
                    var w2 = Partials(s, part, m, 2);
                    n2s[slice] = Math.Max(0, Math.Min(ntot, n2 - w2[0] / (area * dz)));
                    photons += w2[0]; sliceEg += w2[1];
                }
                egain += sliceEg;
                if (noise != null)
                {
                    s.Write(noise, EnvelopeStepper.Natural(j.Noise(), 1));
                    s.Launch("uf_gp_ase", ng, gx, noise, se, om, n2s[slice], dz, j.Hbar, norm, n, part);
                    aseJ += Partials(s, part, ng, 1)[0];
                }
                double eNext = Energy(), weight = dz * GainCrystal.LogMean(eNow, eNext);
                stepW += weight; passW += weight; eNow = eNext;
                since++;
                if (j.SpmEvery > 0 && (since == j.SpmEvery || jj == nz - 1))
                {
                    double W = stepW; since = 0; stepW = 0;
                    s.Copy(gx, 0, tx, 0, 16L * n); fft.Transform(tx, -1, true);
                    if (hasY) { s.Copy(gy, 0, ty, 0, 16L * n); fft.Transform(ty, -1, true); }
                    if (j.Dispersive)
                    {
                        s.Launch("uf_mul", ng, half, gx, px, n); fft.Transform(px, -1, true);
                        if (hasY) { s.Launch("uf_mul", ng, half, gy, py, n); fft.Transform(py, -1, true); }
                    }
                    double inv = eNow > 0 ? 1 / eNow : 0;
                    s.Launch("uf_gp_spm", ng, tx, ty, hasY ? 1 : 0, j.Dispersive ? px : tx, j.Dispersive ? py : ty, j.Dispersive ? 1 : 0, sPrev, inv, j.Kerr * W * 0.5, n, part);
                    bInt += PartialMax(s, part, ng);
                    fft.Transform(tx, +1, false); s.Copy(tx, 0, gx, 0, 16L * n);
                    if (hasY) { fft.Transform(ty, +1, false); s.Copy(ty, 0, gy, 0, 16L * n); }
                }
                Half();
            }
            s.Read(gx, ax); if (hasY) s.Read(gy, ay);
            // all downloads before any output is written, so that a device error leaves the job as it was
            double[] shape = null;
            if (spm) { var nat = new double[n]; s.Read(sPrev, nat); shape = EnvelopeStepper.Natural(nat); }
            j.Ax = EnvelopeStepper.Natural(ax, 1); if (hasY) j.Ay = EnvelopeStepper.Natural(ay, 1);
            j.N2 = n2s; j.SPrev = shape;
            j.Photons = photons; j.EnergyGained = egain; j.AseSeedJ = aseJ; j.BIntegral = bInt; j.EnergyNow = eNow; j.PassWeight = passW;
        }

        private static void RunSpatial(GpuStream s, CrystalFullPassJob j)
        {
            var t = j.T; var ctx = s.Context; var b = j.Basis; int n = j.Samples, M = j.Cells, nz = j.Nz, len = n * M;
            double dz = t.Dz, norm = j.DTime / n;
            using var p = new Pool(s);
            double[] matrix = null, scale = null; int nx = 0, ny = 0; bool cart = b is CartesianBasis;
            if (b is RadialBasis rb) { matrix = rb.Matrix; scale = rb.Scale; }
            else if (b is CartesianBasis cb) { nx = cb.Nx; ny = cb.Ny; }
            else throw new GpuException("unknown transverse basis " + b.GetType().Name);
            var tr = p.Keep(new DeviceTransverse(s, p.Alloc, n, M, 1, cart, nx, ny, matrix, scale, false));
            var fft = p.Keep(new GpuFft(s, n, M));
            var e = p.Cplx(EnvelopeStepper.Natural(j.Ek, M));
            var half = p.Cplx(EnvelopeStepper.Natural(j.HalfStepK, M));
            var space = p.Alloc(16L * len);
            var se = p.Real(EnvelopeStepper.Natural(j.SigmaE)); var sa = p.Real(EnvelopeStepper.Natural(j.SigmaA)); var om = p.Real(EnvelopeStepper.Natural(j.OmegaAbs));
            var omc = p.Real(EnvelopeStepper.Natural(j.OmegaAbs).Select(w => w / GainMedium.C).ToArray());
            var nt = p.Real(t.Nt); var n2 = p.Real(j.N2);
            var dn = p.Alloc(8L * M); var al = p.Alloc(8L * M); var sc = p.Alloc(8L * M);
            var stat = p.Alloc(32L * M); var pk = p.Alloc(8L * ctx.Groups(len));
            var cellStats = new double[4 * M];
            GpuBuffer gidx = null, goff = null; int nG = 0;
            double photons = 0, egain = 0, bInt = 0;
            int cellGroups = Math.Min(M, ctx.MaxGroups);
            var ones = Enumerable.Repeat(1.0, M).ToArray(); var zero = new double[M];
            for (int jj = 0; jj < nz; jj++)
            {
                int slice = j.Reverse ? nz - 1 - jj : jj; double z = (slice + 0.5) * dz;
                s.Launch("uf_mul", ctx.Groups(len), half, e, e, len);
                tr.ToSpace(e, space);
                if (jj == 0)
                {
                    var host = new Complex[len]; s.Read(space, host);
                    var (idx, off) = Indices(j.ArrivalOf(EnvelopeStepper.Natural(host, M)), n);
                    gidx = p.Int(idx); goff = p.Int(off); nG = off.Length - 1;
                }
                var dnv = j.IndexChange?.Invoke(z); var alv = j.Absorption?.Invoke(z); var sv = j.N2Scale?.Invoke(z);
                bool phase = dnv != null || alv != null;
                if (phase) { s.Write(dn, dnv ?? zero); s.Write(al, alv ?? zero); }
                s.Launch("uf_gp_cell", cellGroups, space, n, M, slice, phase ? 1 : 0, dn, al, omc, nt, n2, gidx, goff, nG, se, sa, om, dz, norm, j.Hbar, stat);
                if (j.N2Kerr != 0)
                {
                    fft.Transform(space, -1, true);
                    s.Write(sc, sv ?? ones);
                    int g = ctx.Groups(len);
                    s.Launch("uf_gp_rows_spm", g, space, n, M, j.CarrierK, j.N2Kerr, sc, dz, stat, pk);
                    bInt += PartialMax(s, pk, g);
                    fft.Transform(space, +1, false);
                }
                s.Read(stat, cellStats);
                for (int m = 0; m < M; m++) { photons += cellStats[4 * m] * j.CellArea[m]; egain += cellStats[4 * m + 1] * j.CellArea[m]; }
                tr.ToK(space, e);
                s.Launch("uf_mul", ctx.Groups(len), half, e, e, len);
            }
            var res = new Complex[len]; s.Read(e, res);
            var n2out = new double[j.N2.Length]; s.Read(n2, n2out);
            j.Ek = EnvelopeStepper.Natural(res, M); j.N2 = n2out;
            j.Photons = photons; j.EnergyGained = egain; j.BIntegral = bInt;
        }
    }
}
