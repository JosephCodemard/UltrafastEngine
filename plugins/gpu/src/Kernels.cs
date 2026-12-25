namespace UltrafastEngine.Plugins.Gpu
{
    /// <summary>
    /// The device kernels: one source compiled at run time as OpenCL C (-D UF_OPENCL) or CUDA C++ (NVRTC, -D UF_CUDA).
    /// Every kernel loops over its items with a grid stride, so any launch size is valid; reductions write one partial
    /// result per work group (the host finishes them). Complex numbers are pairs (re, im) of <c>real</c>: double in the default
    /// program, float in the single-precision program (<see cref="SingleSuffix"/>; compute.precision single and mixed). All arrays are in
    /// natural FFT order (index 0 = zero frequency / the first time sample after the swap of halves): the host swaps
    /// halves when it uploads and downloads, so the engine's centred spectral transforms become plain FFTs here.
    /// </summary>
    public static class Kernels
    {
        /// <summary>The whole kernel source (header + body), compiled once per device context.</summary>
        public const string Source = Header + Body + RateKernels.Body + GainPass.Body;   // RateKernels.cs, GainPass.cs: the gain kernels (double only)

        /// <summary>Suffix of the kernels of the single-precision program (the same <see cref="Body"/> compiled with -D UF_SINGLE:
        /// real = float, no double anywhere, so it builds on FP32-only devices such as Apple GPUs).</summary>
        public const string SingleSuffix = "_f32";
        /// <summary>The compiler define of the single-precision program.</summary>
        public const string SingleDefine = "UF_SINGLE";

        /// <summary>Macros and complex helpers shared by every program (the built-in kernels and the per-problem kernels
        /// generated for user responses, <see cref="UserResponseKernel"/>).</summary>
        public const string Header = @"
#ifdef UF_OPENCL
#ifndef UF_SINGLE
#pragma OPENCL EXTENSION cl_khr_fp64 : enable
#else
#pragma OPENCL FP_CONTRACT OFF
#endif
#define KERNEL __kernel
#define G __global
#define LOC __local
#define GID ((int)get_global_id(0))
#define GSZ ((int)get_global_size(0))
#define LID ((int)get_local_id(0))
#define LSZ ((int)get_local_size(0))
#define GRP ((int)get_group_id(0))
#define NGRP ((int)get_num_groups(0))
#define SYNC() barrier(CLK_LOCAL_MEM_FENCE)
#define DEVFN inline
#ifdef UF_SINGLE
typedef float real;
typedef float2 cplx;
#define C2(a, b) ((float2)((a), (b)))
#else
typedef double real;
typedef double2 cplx;
#define C2(a, b) ((double2)((a), (b)))
#endif
typedef float2 cplxf;
#define F2(a, b) ((float2)((a), (b)))
#else
#define KERNEL extern ""C"" __global__
#define G
#define LOC __shared__
#define GID ((int)(blockIdx.x * blockDim.x + threadIdx.x))
#define GSZ ((int)(gridDim.x * blockDim.x))
#define LID ((int)threadIdx.x)
#define LSZ ((int)blockDim.x)
#define GRP ((int)blockIdx.x)
#define NGRP ((int)gridDim.x)
#define SYNC() __syncthreads()
#define DEVFN __device__ inline
#ifdef UF_SINGLE
typedef float real;
struct alignas(8) uf_cplx { float x, y; };
#else
typedef double real;
struct alignas(16) uf_cplx { double x, y; };
#endif
typedef uf_cplx cplx;
DEVFN cplx uf_c2(real a, real b) { cplx r; r.x = a; r.y = b; return r; }
#define C2(a, b) uf_c2((a), (b))
struct alignas(8) uf_cplxf { float x, y; };
typedef uf_cplxf cplxf;
DEVFN cplxf uf_f2(float a, float b) { cplxf r; r.x = a; r.y = b; return r; }
#define F2(a, b) uf_f2((a), (b))
#endif

/* One source, two programs: real = double (the default program) or float (-D UF_SINGLE: compute.precision single and mixed).
   RL(x) writes a literal in the program's precision (x or xf), so the single program has no double anywhere (Apple GPUs have
   no FP64); UF(name) names a kernel of the program (name, or name_f32 in the single program, so both live in one context). */
#ifdef UF_SINGLE
#define RL(x) x##f
#define UF(n) n##_f32
#else
#define RL(x) x
#define UF(n) n
#endif
/* compensated (Kahan) accumulation: s += v with the lost low part carried in c */
#define KAHAN(s, c, v) { real y_ = (v) - (c); real t_ = (s) + y_; (c) = (t_ - (s)) - y_; (s) = t_; }

DEVFN cplx cmul(cplx a, cplx b) { return C2(a.x * b.x - a.y * b.y, a.x * b.y + a.y * b.x); }
DEVFN cplx cadd(cplx a, cplx b) { return C2(a.x + b.x, a.y + b.y); }
DEVFN cplx csub(cplx a, cplx b) { return C2(a.x - b.x, a.y - b.y); }
DEVFN cplx csc(cplx a, real s) { return C2(a.x * s, a.y * s); }
DEVFN cplx cconj(cplx a) { return C2(a.x, -a.y); }
DEVFN cplx cimul(cplx a, real s) { return C2(-a.y * s, a.x * s); }   /* i s a */
DEVFN real cabs2(cplx a) { return a.x * a.x + a.y * a.y; }
";

        /// <summary>The built-in kernels.</summary>
        public const string Body = @"

/* ---------------------------------------------------------------- element-wise */

/* The linear propagator e = exp(L h) of the interaction picture. In single precision the rounded pair (m cos, m sin) has
   |e|^2 = exp(2 Re(L) h) (1 + q) with |q| up to 1e-7, the same q for a sample at every step of the same h: applied twice per
   step it would change the energy coherently (6e-6 over the 3500 steps of a 20-pass cell). So uf_exp also stores the norm
   correction hr = (exp(2 Re L h) - |e|^2) / (2 |e|^2), computed with error-free products, at dst[len + i].x, and every product
   with the propagator (LINMUL: uf_mul, uf_axpy_mul, uf_rk_beta, whose first argument is always the propagator in this program)
   adds e hr v inside fused multiply-adds before the last rounding, so |e| is right to O(1e-14). The phase keeps the float
   rounding of Im(L) h (relative 6e-8 of the linear phase per step, the same sign every step: about 1e-7 of the accumulated
   dispersion phase, e.g. 1e-3 rad at a window edge with 1e4 rad); it does not change the energy or the spectrum of a linear
   step. The double program has neither (e is exact to 1e-16). */
#ifdef UF_SINGLE
DEVFN cplx cmul_lin(cplx e, real hr, cplx v)
{
    real cx = (v.x * e.x - v.y * e.y) * hr, cy = (v.x * e.y + v.y * e.x) * hr;
    return C2(fma(v.x, e.x, fma(-v.y, e.y, cx)), fma(v.x, e.y, fma(v.y, e.x, cy)));
}
#define LINMUL(E, i, len, v) cmul_lin(E[i], E[(len) + (i)].x, (v))
#else
#define LINMUL(E, i, len, v) cmul(E[i], (v))
#endif

KERNEL void UF(uf_exp)(G const cplx* L, real h, G cplx* dst, int len)
{
    for (int i = GID; i < len; i += GSZ) {
        real re = L[i].x * h, im = L[i].y * h;
        real m = re < -RL(700.0) ? RL(0.0) : exp(re);
        real ex = m * cos(im), ey = m * sin(im);
        dst[i] = C2(ex, ey);
#ifdef UF_SINGLE
        real hr = 0.0f;
        real ch = ex * ex, cl = fma(ex, ex, -ch), sh = ey * ey, sl = fma(ey, ey, -sh);
        real big = fmax(ch, sh), sm = fmin(ch, sh);
        /* only where |e|^2 >= 1/2: there big - 1 is exact (Sterbenz) and q = |e|^2 - 1 is exact to O(1e-14). A sample losing more
           than half its energy in a half step (strong absorption, or a bin the linear rate switches off, ln = -690) keeps hr = 0:
           its norm error is 1e-7 of an energy that is already small, and the formula would give 0/0 when |e|^2 rounds below 1e-7 */
        if (m > 0.0f && big >= 0.5f) {
            real q = ((big - 1.0f) + sm) + (cl + sl);
            hr = 0.5f * (expm1(2.0f * re) - q) / (1.0f + q);
        }
        dst[len + i] = C2(hr, 0.0f);
#endif
    }
}

/* dst = e b, e the propagator (uf_exp) */
KERNEL void UF(uf_mul)(G const cplx* a, G const cplx* b, G cplx* dst, int len)
{
    for (int i = GID; i < len; i += GSZ) dst[i] = LINMUL(a, i, len, b[i]);
}

/* dst = y + s x */
KERNEL void UF(uf_axpy)(G const cplx* y, real s, G const cplx* x, G cplx* dst, int len)
{
    for (int i = GID; i < len; i += GSZ) dst[i] = C2(y[i].x + s * x[i].x, y[i].y + s * x[i].y);
}

/* dst = e (y + s x), e the propagator */
KERNEL void UF(uf_axpy_mul)(G const cplx* e, G const cplx* y, real s, G const cplx* x, G cplx* dst, int len)
{
    for (int i = GID; i < len; i += GSZ) dst[i] = LINMUL(e, i, len, C2(y[i].x + s * x[i].x, y[i].y + s * x[i].y));
}

KERNEL void UF(uf_scale)(G cplx* a, real s, int len)
{
    for (int i = GID; i < len; i += GSZ) a[i] = csc(a[i], s);
}

/* a[i] *= f[i mod n] (real factor per frequency, shared by all components) */
KERNEL void UF(uf_scale_real)(G cplx* a, G const real* f, int n, int len)
{
    for (int i = GID; i < len; i += GSZ) a[i] = csc(a[i], f[i % n]);
}

/* beta = half (aI + h/6 (k1 + 2 k2 + 2 k3)), half the propagator */
KERNEL void UF(uf_rk_beta)(G const cplx* hf, G const cplx* aI, G const cplx* k1, G const cplx* k2, G const cplx* k3, real h, G cplx* beta, int len)
{
    real c = h / RL(6.0);
    for (int i = GID; i < len; i += GSZ) {
        cplx s = C2(aI[i].x + c * (k1[i].x + RL(2.0) * k2[i].x + RL(2.0) * k3[i].x), aI[i].y + c * (k1[i].y + RL(2.0) * k2[i].y + RL(2.0) * k3[i].y));
        beta[i] = LINMUL(hf, i, len, s);
    }
}

/* the embedded error of ERK4(3)-IP: per group sum |a4 - a3|^2 -> part[o + g], |a4|^2 -> part[o + NGRP + g],
   with a3 = beta + h/30 (2 k4 + 3 k5). Since a4 = beta + h/6 k4, a4 - a3 = h/10 (k4 - k5) exactly: the single-precision program
   uses that form (the difference of two states would cancel to the 1e-7 rounding floor of |a|, so a tolerance below it could
   never be met) and compensated (Kahan) sums; the double program keeps the CPU's arithmetic. */
KERNEL void UF(uf_rk_err)(G const cplx* beta, G const cplx* a4, G const cplx* k4, G const cplx* k5, real h, int len, G real* part, int o)
{
    LOC real sa[256];
    LOC real sb[256];
    real na = RL(0.0), nb = RL(0.0);
#ifdef UF_SINGLE
    real ca = 0.0f, cb = 0.0f, c = h / 10.0f;
    for (int i = GID; i < len; i += GSZ) {
        real dx = c * (k4[i].x - k5[i].x), dy = c * (k4[i].y - k5[i].y);
        KAHAN(na, ca, dx * dx + dy * dy);
        KAHAN(nb, cb, cabs2(a4[i]));
    }
#else
    real c = h / 30.0;
    for (int i = GID; i < len; i += GSZ) {
        real dx = a4[i].x - (beta[i].x + c * (2.0 * k4[i].x + 3.0 * k5[i].x));
        real dy = a4[i].y - (beta[i].y + c * (2.0 * k4[i].y + 3.0 * k5[i].y));
        na += dx * dx + dy * dy;
        nb += cabs2(a4[i]);
    }
#endif
    sa[LID] = na; sb[LID] = nb;
    SYNC();
    for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) { sa[LID] += sa[LID + s]; sb[LID] += sb[LID + s]; } SYNC(); }
    if (LID == 0) { part[o + GRP] = sa[0]; part[o + NGRP + GRP] = sb[0]; }
}

/* RK4IP final combination: a = half (aI + h/6 (k1 + 2 k2 + 2 k3)) + h/6 k4 */
KERNEL void UF(uf_rk_final)(G const cplx* beta, G const cplx* k4, real h, G cplx* a, int len)
{
    real c = h / RL(6.0);
    for (int i = GID; i < len; i += GSZ) a[i] = C2(beta[i].x + c * k4[i].x, beta[i].y + c * k4[i].y);
}

#ifdef UF_SINGLE
/* Compensated state (single precision only). The state is the unevaluated sum a + alo of two float pairs: rounding the state to
   float at every step is a random walk of about 3e-8 / sqrt(spectral samples) per step in the energy (8e-7 after 1200 steps of
   a pure Kerr plate, whose exact energy is constant), so the three state updates of a step -- aI = e A, beta = e (aI + S),
   a = beta + T -- are done with error-free transformations (Knuth's two-sum, fma two-product; Ogita, Rump and Oishi, SIAM J. Sci.
   Comput. 26, 1955 (2005)), as Kahan's compensated summation of the increments: the state stays exact to O(1e-14) while the
   stages k and every other kernel are plain float. */
#define TWO_SUM(a, b, s, e) { s = (a) + (b); real bb_ = s - (a); e = ((a) - (s - bb_)) + ((b) - bb_); }

/* (hi, lo) = e (u + ul) (1 + hr): the product e u error-free, the small terms e ul and e u hr in float */
DEVFN void lin_dd(cplx e, real hr, cplx u, cplx ul, G cplx* hi, G cplx* lo, int i)
{
    real p1 = e.x * u.x, q1 = fma(e.x, u.x, -p1), p2 = e.y * u.y, q2 = fma(e.y, u.y, -p2);
    real p3 = e.x * u.y, q3 = fma(e.x, u.y, -p3), p4 = e.y * u.x, q4 = fma(e.y, u.x, -p4);
    real sx, ex, sy, ey;
    TWO_SUM(p1, -p2, sx, ex); TWO_SUM(p3, p4, sy, ey);
    real wx = (e.x * ul.x - e.y * ul.y) + sx * hr, wy = (e.x * ul.y + e.y * ul.x) + sy * hr;
    real lx = ((ex + q1) - q2) + wx, ly = ((ey + q3) + q4) + wy;
    real hx, hy, tx, ty;
    TWO_SUM(sx, lx, hx, tx); TWO_SUM(sy, ly, hy, ty);
    hi[i] = C2(hx, hy); lo[i] = C2(tx, ty);
}

/* (dst, dlo) = e (a + alo), e the propagator (uf_exp) */
KERNEL void uf_lin_c_f32(G const cplx* e, G const cplx* a, G const cplx* alo, G cplx* dst, G cplx* dlo, int len)
{
    for (int i = GID; i < len; i += GSZ) lin_dd(e[i], e[len + i].x, a[i], alo[i], dst, dlo, i);
}

/* (beta, blo) = half ((aI + aIlo) + h/6 (k1 + 2 k2 + 2 k3)) */
KERNEL void uf_rk_beta_c_f32(G const cplx* hf, G const cplx* aI, G const cplx* aIlo, G const cplx* k1, G const cplx* k2, G const cplx* k3, float h,
                             G cplx* beta, G cplx* blo, int len)
{
    float c = h / 6.0f;
    for (int i = GID; i < len; i += GSZ) {
        float sx = c * (k1[i].x + 2.0f * k2[i].x + 2.0f * k3[i].x) + aIlo[i].x, sy = c * (k1[i].y + 2.0f * k2[i].y + 2.0f * k3[i].y) + aIlo[i].y;
        float ux, uy, tx, ty;
        TWO_SUM(aI[i].x, sx, ux, tx); TWO_SUM(aI[i].y, sy, uy, ty);
        lin_dd(hf[i], hf[len + i].x, C2(ux, uy), C2(tx, ty), beta, blo, i);
    }
}

/* (a, alo) = (beta + blo) + h/6 k4 */
KERNEL void uf_rk_final_c_f32(G const cplx* beta, G const cplx* blo, G const cplx* k4, float h, G cplx* a, G cplx* alo, int len)
{
    float c = h / 6.0f;
    for (int i = GID; i < len; i += GSZ) {
        float sx = c * k4[i].x + blo[i].x, sy = c * k4[i].y + blo[i].y, hx, hy, tx, ty;
        TWO_SUM(beta[i].x, sx, hx, tx); TWO_SUM(beta[i].y, sy, hy, ty);
        a[i] = C2(hx, hy); alo[i] = C2(tx, ty);
    }
}
#endif

/* ---------------------------------------------------------------- FFT (radix-4 Stockham, as StockhamFft.cs) */

/* Element q of transform b sits at (b / inner) * os + (b % inner) + q * st: contiguous rows (inner 1, os n, st 1)
   or a strided axis of a multi-dimensional array (inner > 1). bfast: neighbouring work items take neighbouring
   transforms (coalesced for strided axes) instead of neighbouring elements. */
DEVFN int faddr(int b, int q, int inner, int os, int st) { return (b / inner) * os + (b % inner) + q * st; }

/* one radix-4 pass over batch transforms of length n: sub-transforms of length len, stride s; twiddle W^k = tw[k]
   (k < n); sg = +1 for the exp(-i ...) transform, -1 for exp(+i ...); scale multiplies the output (1/N on the last
   pass) */
KERNEL void UF(uf_fft4)(G const cplx* x, G cplx* y, G const cplx* tw, int n, int len, int s, int step, real sg, int batch, real scale,
                    int inner, int os, int st, int bfast)
{
    int quarter = n >> 2, m = len >> 2, total = quarter * batch;
    for (int g = GID; g < total; g += GSZ) {
        int b, j;
        if (bfast) { b = g % batch; j = g / batch; } else { b = g / quarter; j = g - b * quarter; }
        int p = j / s, q = j - p * s;
        int k1 = p * step;
        cplx w1 = tw[k1], w2 = tw[2 * k1], w3 = tw[3 * k1];
        w1.y *= sg; w2.y *= sg; w3.y *= sg;
        cplx a = x[faddr(b, q + s * p, inner, os, st)], bb = x[faddr(b, q + s * (p + m), inner, os, st)];
        cplx c = x[faddr(b, q + s * (p + 2 * m), inner, os, st)], d = x[faddr(b, q + s * (p + 3 * m), inner, os, st)];
        cplx apc = cadd(a, c), amc = csub(a, c), bpd = cadd(bb, d), bmd = csub(bb, d);
        cplx jb = C2(sg * bmd.y, -sg * bmd.x);
        int o0 = q + s * 4 * p;
        y[faddr(b, o0, inner, os, st)] = csc(cadd(apc, bpd), scale);
        y[faddr(b, o0 + s, inner, os, st)] = csc(cmul(w1, cadd(amc, jb)), scale);
        y[faddr(b, o0 + 2 * s, inner, os, st)] = csc(cmul(w2, csub(apc, bpd)), scale);
        y[faddr(b, o0 + 3 * s, inner, os, st)] = csc(cmul(w3, csub(amc, jb)), scale);
    }
}

/* final radix-2 pass (log2 n odd): s = n/2 */
KERNEL void UF(uf_fft2)(G const cplx* x, G cplx* y, int n, int batch, real scale, int inner, int os, int st, int bfast)
{
    int hn = n >> 1, total = hn * batch;
    for (int g = GID; g < total; g += GSZ) {
        int b, q;
        if (bfast) { b = g % batch; q = g / batch; } else { b = g / hn; q = g - b * hn; }
        int i0 = faddr(b, q, inner, os, st), i1 = faddr(b, q + hn, inner, os, st);
        cplx p0 = x[i0], p1 = x[i1];
        y[i0] = csc(cadd(p0, p1), scale);
        y[i1] = csc(csub(p0, p1), scale);
    }
}

/* copy the elements of a strided batch (for the odd-pass case of strided transforms) */
KERNEL void UF(uf_fft_copy)(G const cplx* x, G cplx* y, int n, int batch, int inner, int os, int st)
{
    int total = n * batch;
    for (int g = GID; g < total; g += GSZ) { int b = g % batch, q = g / batch; int i = faddr(b, q, inner, os, st); y[i] = x[i]; }
}

/* multiply element q of each transform by (-1)^q: the swap of halves of an even-length transform */
KERNEL void UF(uf_alt_sign)(G cplx* x, int n, int batch, int inner, int os, int st)
{
    int total = (n >> 1) * batch;
    for (int g = GID; g < total; g += GSZ) { int b = g % batch, q = 2 * (g / batch) + 1; int i = faddr(b, q, inner, os, st); x[i] = C2(-x[i].x, -x[i].y); }
}

/* ---------------------------------------------------------------- 1-D envelope nonlinearity (EnvelopeProblem) */

/* Raman inputs as complex signals (imaginary part 0), each n long: C0 = I, and for the vector anisotropic model
   C1 = I, C2 = Ix, C3 = Iy, C4 = Re(Ax Ay*) (all / Aeff). T holds Ax (and Ay at offset n) in time. */
KERNEL void UF(uf_env_raman_in)(G const cplx* T, int n, int scalar, int nsig, real invA, G cplx* C)
{
    for (int i = GID; i < n; i += GSZ) {
        cplx ax = T[i];
        cplx ay = scalar ? C2(RL(0.0), RL(0.0)) : T[n + i];
        real ix = cabs2(ax) * invA, iy = cabs2(ay) * invA;
        C[i] = C2(ix + iy, RL(0.0));
        if (nsig > 1) {
            C[n + i] = C2(ix + iy, RL(0.0));
            C[2 * n + i] = C2(ix, RL(0.0));
            C[3 * n + i] = C2(iy, RL(0.0));
            C[4 * n + i] = C2((ax.x * ay.x + ax.y * ay.y) * invA, RL(0.0));
        }
    }
}

/* multiply spectrum 0 by the Raman kernel K and spectra 1.. by the anisotropic kernel Kb */
KERNEL void UF(uf_env_raman_mul)(G cplx* C, G const cplx* K, G const cplx* Kb, int n, int nsig)
{
    int total = n * nsig;
    for (int g = GID; g < total; g += GSZ) {
        int s = g / n, i = g - s * n;
        C[g] = cmul(C[g], s == 0 ? K[i] : Kb[i]);
    }
}

/* Kerr + Raman rate in time (EnvelopeProblem.NonlinearFast): R = N(A) (x at 0, y at n); P = |Ax|^2 + |Ay|^2,
   D = |Im(Ax* Nx + Ay* Ny)| / (k0 P) for the B-integral; per-group max of P -> part[po + g].
   raman: 0 none, 1 scalar (C0), 2 vector (C0..C4); C already convolved (multiply by dt).
   rot: 0 none, 1 scalar, 2 vector -- the orientational index changes (EnvelopeProblem.Nonlinear), Q already convolved
   (centred order, padded length m): dnx += Q0, dny += Q1, coupling dnxy = Q2.
   Cubic (m3m) Kerr anisotropy (EnvelopeProblem.AddCubicTerm): sg = sigma scales the isotropic electronic share by 1 - sigma,
   kc = k0 n2 (1 - fR) sigma / Aeff (0 = off) and cu = the transverse components of the three cubic axes (ux0, uy0, ux1, uy1, ux2, uy2). */
KERNEL void UF(uf_env_kerr)(G const cplx* T, G const cplx* C, int n, int scalar, int raman, real invA, real k0, real n2,
                        real fR, real dt, real cc, G cplx* R, G real* P, G real* D, G real* part, int po,
                        G const cplx* Q, int rot, int m, G const cplx* U, int user, G const cplx* Dd, int disp,
                        real sg, real kc, G const real* cu, real invSat, real h4, real h6, real invI)
{
    real el = (RL(1.0) - fR) * (RL(1.0) - sg);   /* isotropic share of the electronic Kerr response */
    int higher = h4 != RL(0.0) || h6 != RL(0.0);
    LOC real sm[256];
    real pm = RL(0.0);
    int h = n >> 1;
    for (int i = GID; i < n; i += GSZ) {
        cplx ax = T[i];
        cplx ay = scalar ? C2(RL(0.0), RL(0.0)) : T[n + i];
        real ix = cabs2(ax) * invA, iy = cabs2(ay) * invA;
        real rx = RL(0.0), ry = RL(0.0), rxy = RL(0.0);
        if (raman == 1) { rx = fR * C[i].x * dt; ry = rx; }
        else if (raman == 2) {
            real iso = (C[i].x - C[n + i].x) * dt;
            rx = fR * (iso + C[2 * n + i].x * dt);
            ry = fR * (iso + C[3 * n + i].x * dt);
            rxy = C[4 * n + i].x * dt;
        }
        /* saturation 1 / (1 + I / I_sat) of the instantaneous electronic term (invSat = 1 / I_sat, 0: none) */
        real sat = invSat != RL(0.0) ? RL(1.0) / (RL(1.0) + (ix + iy) * invSat) : RL(1.0);
        real dnx = n2 * (el * sat * (ix + RL(2.0) / RL(3.0) * iy) + rx);
        real dny = n2 * (el * sat * (iy + RL(2.0) / RL(3.0) * ix) + ry);
        real qxy = RL(0.0);
        /* n4 I^2 + n6 I^3 of the scalar field: h4 = n4 Iref^2, h6 = n6 Iref^3, invI = 1 / Iref (Iref 1 in double; in single precision the
           entry peak intensity, so that no power of I overflows) */
        if (higher && scalar) { real x = (ix + iy) * invI; dnx += x * x * (h4 + h6 * x); }
        if (rot != 0) {
            int c = i + h; if (c >= n) c -= n;
            dnx += Q[c].x;
            if (rot == 2) { dny += Q[m + c].x; qxy = Q[2 * m + c].x; }
        }
        /* extra time-domain responses (user expressions, ...): complex dn = U, the same for x and y */
        real ui = RL(0.0);
        if (user) { cplx u = U[i]; dnx += u.x; dny += u.x; ui = u.y; }
        cplx nx = user ? cmul(C2(-k0 * ui, k0 * dnx), ax) : cimul(ax, k0 * dnx);
        cplx ny = C2(RL(0.0), RL(0.0));
        if (!scalar) {
            ny = user ? cmul(C2(-k0 * ui, k0 * dny), ay) : cimul(ay, k0 * dny);
            if (cc != RL(0.0)) {
                nx = cadd(nx, cimul(cmul(cmul(ay, ay), cconj(ax)), k0 * cc * sat));
                ny = cadd(ny, cimul(cmul(cmul(ax, ax), cconj(ay)), k0 * cc * sat));
            }
            if (higher) {
                /* EnvelopeProblem.AddHigherOrder: rate = i k0 (alpha A + beta A*), P = (A . A) on the intensity normalisation */
                real x = (ix + iy) * invI, sc4 = invA * invI;
                cplx p = C2((ax.x * ax.x - ax.y * ax.y + ay.x * ay.x - ay.y * ay.y) * sc4, (RL(2.0) * (ax.x * ax.y + ay.x * ay.y)) * sc4);
                real p2 = cabs2(p), x2 = x * x;
                real alpha = h4 * (RL(4.0) * x2 + RL(2.0) * p2) / RL(10.0) + h6 * (RL(8.0) * x2 * x + RL(12.0) * x * p2) / RL(35.0);
                cplx beta = csc(p, h4 * RL(4.0) * x / RL(10.0) + h6 * (RL(12.0) * x2 + RL(3.0) * p2) / RL(35.0));
                nx = cadd(nx, cimul(cadd(csc(ax, alpha), cmul(beta, cconj(ax))), k0));
                ny = cadd(ny, cimul(cadd(csc(ay, alpha), cmul(beta, cconj(ay))), k0));
            }
            if (rot == 2) {
                nx = cadd(nx, cimul(ay, k0 * qxy));
                ny = cadd(ny, cimul(ax, k0 * qxy));
            }
            if (raman == 2) {
                real d = n2 * fR * rxy;
                nx = cadd(nx, cimul(ay, k0 * d));
                ny = cadd(ny, cimul(ax, k0 * d));
            }
            if (kc != RL(0.0)) {
                for (int a = 0; a < 3; a++) {
                    real ux = cu[2 * a], uy = cu[2 * a + 1];
                    cplx ca = C2(ux * ax.x + uy * ay.x, ux * ax.y + uy * ay.y);
                    cplx t = cimul(ca, kc * sat * cabs2(ca));
                    nx = cadd(nx, C2(ux * t.x, ux * t.y));
                    ny = cadd(ny, C2(uy * t.x, uy * t.y));
                }
            }
            R[n + i] = ny;
        }
        R[i] = nx;
        real p = cabs2(ax) + cabs2(ay);
        /* the peak index change includes the frequency-resolved Drude term (applied to the rate in the spectral domain) */
        cplx nxp = nx, nyp = ny;
        if (disp) { cplx dd = Dd[i]; cplx f = C2(-k0 * dd.y, k0 * dd.x); nxp = cadd(nx, cmul(f, ax)); if (!scalar) nyp = cadd(ny, cmul(f, ay)); }
        cplx s = cmul(cconj(ax), nxp);
        if (!scalar) s = cadd(s, cmul(cconj(ay), nyp));
        P[i] = p;
        D[i] = p > RL(0.0) ? fabs(s.y / (k0 * p)) : RL(0.0);
        pm = fmax(pm, p);
    }
    sm[LID] = pm;
    SYNC();
    for (int s2 = LSZ / 2; s2 > 0; s2 >>= 1) { if (LID < s2) sm[LID] = fmax(sm[LID], sm[LID + s2]); SYNC(); }
    if (LID == 0) part[po + GRP] = sm[0];
}

/* Carrier-resolved (real-field) rate product (FieldProblem.Nonlinear, scalar form). T: analytic signal a(t), C: the Raman
   convolution of |a|^2 / (2 A) (multiply by dt), Q: the orientational index change (centred order, padded length m), U: the
   extra responses, Uh: responses evaluated on the host. invA2 = 1 / (2 A_eff), invAi = 1 / A_eff; e = Re a,
   dn = n2 ((1 - fR) (2/3) e^2/A sat + fR h_R * I) + the n4, n6 terms of the instantaneous intensity (x = e^2 / (A Iref)) + ...
   + kchi e (chi(2)). R = i (dn_re + i dn_im) e; per-group max of the cycle-averaged |dn_re| -> part[po + GRP]. */
KERNEL void UF(uf_fld_kerr)(G const cplx* T, G const cplx* C, int n, int kerr, int raman, real invA2, real invAi, real n2, real fR, real dt,
                        real invSat, real c4, real c6, real e4, real e6, real invI, G const cplx* Q, int rot, G const cplx* U, int user,
                        G const cplx* Uh, int host, real kchi, G cplx* R, G real* part, int po)
{
    LOC real sm[256];
    real pm = RL(0.0);
    int h = n >> 1;
    for (int i = GID; i < n; i += GSZ) {
        cplx a = T[i];
        real e = a.x, ienv = cabs2(a) * invA2, iinst = e * e * invAi;
        real dnre = RL(0.0), dnim = RL(0.0), hoi = RL(0.0), hoe = RL(0.0);
        if (kerr) {
            real sat = invSat != RL(0.0) ? RL(1.0) / (RL(1.0) + ienv * invSat) : RL(1.0);
            dnre = n2 * ((RL(1.0) - fR) * (RL(2.0) / RL(3.0)) * iinst * sat + (raman ? fR * C[i].x * dt : RL(0.0)));
            if (c4 != RL(0.0) || c6 != RL(0.0)) {
                real x = iinst * invI, y = ienv * invI;
                hoi = x * x * (c4 + c6 * x);
                hoe = (RL(4.0) / RL(3.0)) * y * y * (e4 + e6 * y);
                dnre += hoi;
            }
        }
        if (rot) { int c = i + h; if (c >= n) c -= n; dnre += Q[c].x; }
        if (user) { dnre += U[i].x; dnim += U[i].y; }
        if (host) { dnre += Uh[i].x; dnim += Uh[i].y; }
        dnre += kchi * e;
        R[i] = C2(-dnim * e, dnre * e);
        pm = fmax(pm, fabs(dnre - hoi + hoe));
    }
    sm[LID] = pm;
    SYNC();
    for (int s2 = LSZ / 2; s2 > 0; s2 >>= 1) { if (LID < s2) sm[LID] = fmax(sm[LID], sm[LID + s2]); SYNC(); }
    if (LID == 0) part[po + GRP] = sm[0];
}

/* Frequency-resolved Drude term of the carrier-resolved plasma (DispersiveResponses.AddRate): P = Dd(t) e(t) with e = Re a,
   and after its transform R += S(omega) P. */
KERNEL void UF(uf_fld_dprod)(G const cplx* T, G const cplx* Dd, int n, G cplx* P)
{
    for (int i = GID; i < n; i += GSZ) P[i] = csc(Dd[i], T[i].x);
}

KERNEL void UF(uf_fld_dadd)(G cplx* R, G const cplx* P, G const cplx* S, int n)
{
    for (int i = GID; i < n; i += GSZ) R[i] = cadd(R[i], cmul(S[i], P[i]));
}

/* The second half of the Hermitian weighted Kerr term (EnvelopeProblem.WeightedHalf), one polarisation: R[i] = i k0 dn T2[i] / 2 with
   dn = n2 |T[i]|^2 invA from the unweighted field T and T2 = F^-1[g A]. */
KERNEL void UF(uf_env_kerr_w)(G const cplx* T, G const cplx* T2, int n, real invA, real k0, real n2, G cplx* R)
{
    for (int i = GID; i < n; i += GSZ) R[i] = cimul(T2[i], RL(0.5) * k0 * n2 * cabs2(T[i]) * invA);
}

/* peak of D over samples with P >= 1e-6 max P (PeakIndexChange); pmax from part[po .. po + npg); result per group
   -> part[ko + g] */
KERNEL void UF(uf_peak)(G const real* P, G const real* D, int n, G real* part, int po, int npg, int ko)
{
    LOC real sm[256];
    real pmax = RL(0.0);
    for (int g = 0; g < npg; g++) pmax = fmax(pmax, part[po + g]);
    real thr = RL(1e-6) * pmax, best = RL(0.0);
    if (pmax > RL(0.0)) for (int i = GID; i < n; i += GSZ) if (P[i] >= thr) best = fmax(best, D[i]);
    sm[LID] = best;
    SYNC();
    for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) sm[LID] = fmax(sm[LID], sm[LID + s]); SYNC(); }
    if (LID == 0) part[ko + GRP] = sm[0];
}

/* power-weighted mean of D over the same samples (EnvelopeProblem.PeakIndexChange, out mean): per group sum P and sum P D over
   P >= 1e-6 max P -> part[ko + g] and part[ko + npg + g]; the host divides (the pulse-averaged B-integral). Single precision:
   compensated (Kahan) sums per work item, then the pairwise tree of the group. */
KERNEL void UF(uf_pmean)(G const real* P, G const real* D, int n, G real* part, int po, int npg, int ko)
{
    LOC real sa[256];
    LOC real sb[256];
    real pmax = RL(0.0);
    for (int g = 0; g < npg; g++) pmax = fmax(pmax, part[po + g]);
    real thr = RL(1e-6) * pmax, a = RL(0.0), b = RL(0.0);
#ifdef UF_SINGLE
    real ca = 0.0f, cb = 0.0f;
    if (pmax > 0.0f) for (int i = GID; i < n; i += GSZ) if (P[i] >= thr) { KAHAN(a, ca, P[i]); KAHAN(b, cb, P[i] * D[i]); }
#else
    if (pmax > 0.0) for (int i = GID; i < n; i += GSZ) if (P[i] >= thr) { a += P[i]; b += P[i] * D[i]; }
#endif
    sa[LID] = a; sb[LID] = b;
    SYNC();
    for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) { sa[LID] += sa[LID + s]; sb[LID] += sb[LID + s]; } SYNC(); }
    if (LID == 0) { part[ko + GRP] = sa[0]; part[ko + npg + GRP] = sb[0]; }
}

/* ---------------------------------------------------------------- chi(2) coupled waves (Crystals.Chi2Problem, 1-D) */

/* T: the K fields in time (field j at j n). Three-wave: dA1 = i w1 g0 A3 A2* e-, dA2 = i w2 g0 A3 A1* e-, dA3 = i w3 g0 A1 A2 e+;
   degenerate SHG (shg = 1, K = 2): dAF = i wF g0 AH AF* e-, dAH = i wF g0 AF^2 e+; e+ = (epx, epy), e- its conjugate.
   chi(3) (n2 != 0): dA_a += i (w_a / c) dn_a A_a, dn_a = n2 sum_b xf[a K + b] |A_b|^2 / xa[a K + b]; per-group max of
   (w_a / c) dn_a -> part[po + g]. */
KERNEL void UF(uf_chi2)(G const cplx* T, int n, int K, int shg, real g0, real epx, real epy, real w0, real w1, real w2,
                    real n2, real k0a, real k0b, real k0c, G const real* xf, G const real* xa, G cplx* R, G real* part, int po)
{
    LOC real sm[256];
    real pm = RL(0.0);
    cplx ep = C2(epx, epy), em = C2(epx, -epy);
    for (int i = GID; i < n; i += GSZ) {
        cplx t0 = T[i], t1 = T[n + i], t2 = K > 2 ? T[2 * n + i] : C2(RL(0.0), RL(0.0));
        cplx r0, r1, r2 = C2(RL(0.0), RL(0.0));
        if (shg) {
            cplx c = C2(RL(0.0), w0 * g0);
            r0 = cmul(cmul(cmul(c, t1), cconj(t0)), em);
            r1 = cmul(cmul(cmul(c, t0), t0), ep);
        } else {
            r0 = cmul(cmul(cmul(C2(RL(0.0), w0 * g0), t2), cconj(t1)), em);
            r1 = cmul(cmul(cmul(C2(RL(0.0), w1 * g0), t2), cconj(t0)), em);
            r2 = cmul(cmul(cmul(C2(RL(0.0), w2 * g0), t0), t1), ep);
        }
        if (n2 != RL(0.0)) {
            real p0 = cabs2(t0), p1 = cabs2(t1), p2 = cabs2(t2);
            for (int a = 0; a < K; a++) {
                real dn = xf[a * K] * (p0 / xa[a * K]) + xf[a * K + 1] * (p1 / xa[a * K + 1]);
                if (K > 2) dn += xf[a * K + 2] * (p2 / xa[a * K + 2]);
                dn *= n2;
                real ka = a == 0 ? k0a : (a == 1 ? k0b : k0c);
                cplx ta = a == 0 ? t0 : (a == 1 ? t1 : t2);
                cplx add = cmul(C2(RL(0.0), ka * dn), ta);
                if (a == 0) r0 = cadd(r0, add); else if (a == 1) r1 = cadd(r1, add); else r2 = cadd(r2, add);
                pm = fmax(pm, ka * dn);
            }
        }
        R[i] = r0; R[n + i] = r1;
        if (K > 2) R[2 * n + i] = r2;
    }
    sm[LID] = pm;
    SYNC();
    for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) sm[LID] = fmax(sm[LID], sm[LID + s]); SYNC(); }
    if (LID == 0) part[po + GRP] = sm[0];
}

/* Four-wave mixing between the fields (Crystals/Chi2FourWave.cs, AddFourWave), up to 8 terms per launch, added to R after uf_chi2:
   R[D] += (g car A) (B C*), g = i coefficient e^{i dphi z} evaluated by the host for this z (g0 .. g7), car = e^{-i offset t}.
   T, R: field j at j block (block = M n; natural time order). prm: 5 integers per term (A, B, C, D, carrier row or -1), stored as
   reals; car: carrier rows of n samples. */
KERNEL void UF(uf_chi2_fwm)(G const cplx* T, G const real* prm, G const cplx* car, int n, int block, int first, int count,
                        real g0r, real g0i, real g1r, real g1i, real g2r, real g2i, real g3r, real g3i,
                        real g4r, real g4i, real g5r, real g5i, real g6r, real g6i, real g7r, real g7i, G cplx* R)
{
    cplx g[8];
    g[0] = C2(g0r, g0i); g[1] = C2(g1r, g1i); g[2] = C2(g2r, g2i); g[3] = C2(g3r, g3i);
    g[4] = C2(g4r, g4i); g[5] = C2(g5r, g5i); g[6] = C2(g6r, g6i); g[7] = C2(g7r, g7i);
    for (int i = GID; i < block; i += GSZ) {
        for (int k = 0; k < count; k++) {
            int o = 5 * (first + k);
            int a = (int)prm[o], b = (int)prm[o + 1], c = (int)prm[o + 2], d = (int)prm[o + 3], e = (int)prm[o + 4];
            cplx x = cmul(g[k], T[a * block + i]);
            if (e >= 0) x = cmul(x, car[e * n + i % n]);
            R[d * block + i] = cadd(R[d * block + i], cmul(x, cmul(T[b * block + i], cconj(T[c * block + i]))));
        }
    }
}

/* a[i] *= f[i mod flen] */
KERNEL void UF(uf_scale_real_mod)(G cplx* a, G const real* f, int flen, int len)
{
    for (int i = GID; i < len; i += GSZ) a[i] = csc(a[i], f[i % flen]);
}

/* ---------------------------------------------------------------- spatial (SpatialEnvelopeProblem; Crystals.Chi2Problem on a transverse basis) */
/* layout: component c, transverse point m, sample i at c * block + m * n + i (block = M n). In both programs (the spatial
   mixed / single precision one too); the double program computes exactly what it did before. */

/* a[idx] *= scale[row mod M] (or / scale when inv), row = idx / n */
KERNEL void UF(uf_rowscale)(G cplx* a, G const real* scale, int n, int M, int len, int inv)
{
    for (int i = GID; i < len; i += GSZ) { real s = scale[(i / n) % M]; a[i] = csc(a[i], inv ? RL(1.0) / s : s); }
}

/* real row-major product C = A B, A: rows x K, B: K x ncols (reals), offsets in reals */
KERNEL void UF(uf_matmul)(G const real* A, G const real* B, G real* C, int rows, int K, int ncols, int bOff, int cOff)
{
    int total = rows * ncols;
    for (int g = GID; g < total; g += GSZ) {
        int a = g / ncols, j = g - a * ncols;
        real acc = RL(0.0);
        for (int b = 0; b < K; b++) acc += A[a * K + b] * B[bOff + b * ncols + j];
        C[cOff + g] = acc;
    }
}


KERNEL void UF(uf_sp_raman_in)(G const cplx* T, int block, int vector, int nsig, G cplx* C)
{
    for (int i = GID; i < block; i += GSZ) {
        cplx ax = T[i];
        cplx ay = vector ? T[block + i] : C2(RL(0.0), RL(0.0));
        real ix = cabs2(ax), iy = cabs2(ay);
        C[i] = C2(ix + iy, RL(0.0));
        if (nsig > 1) {
            C[block + i] = C2(ix + iy, RL(0.0));
            C[2 * block + i] = C2(ix, RL(0.0));
            C[3 * block + i] = C2(iy, RL(0.0));
            C[4 * block + i] = C2(ax.x * ay.x + ax.y * ay.y, RL(0.0));
        }
    }
}

KERNEL void UF(uf_sp_raman_mul)(G cplx* C, G const cplx* K, G const cplx* Kb, int n, int block, int nsig)
{
    int total = block * nsig;
    for (int g = GID; g < total; g += GSZ) { int s = g / block, i = g % n; C[g] = cmul(C[g], s == 0 ? K[i] : Kb[i]); }
}

/* Kerr + Raman rate per (point, time) as SpatialEnvelopeProblem.Nonlinear (of the position-dependent properties only a static n2 scale):
   R = N(E); P = |Ex|^2 + |Ey|^2, D = |Im(Ex* Nx + Ey* Ny)| / (k0 P).
   rot: 0 none, 1 scalar, 2 vector orientational index changes from Q (uf_rot_in layout, already convolved; rows of n).
   hasNs: ns[point] scales the Kerr, Raman and orientational terms of that point (SpatialProperties.N2Scale, e.g. the glass thickness
   t(x, y) / d between curved faces); the user and plasma responses are not scaled, as on the CPU. */
KERNEL void UF(uf_sp_kerr)(G const cplx* T, G const cplx* C, int block, int vector, int raman, real k0, real n2, real fR, real dt,
                       real cc, G cplx* R, G real* P, G real* D, G const cplx* Q, int rot, int m, int n, int M,
                       G const cplx* U, int user, real sg, real kc, G const real* cu, G const cplx* Dd, int disp, G const real* ns, int hasNs,
                       real invSat, real h4, real h6, real invI, G const cplx* Dh)
{
    int higher = h4 != RL(0.0) || h6 != RL(0.0);
    int h = n >> 1;
    real el = (RL(1.0) - fR) * (RL(1.0) - sg);   /* isotropic share of the electronic Kerr response (sg = cubic anisotropy sigma) */
    for (int i = GID; i < block; i += GSZ) {
        cplx ax = T[i];
        cplx ay = vector ? T[block + i] : C2(RL(0.0), RL(0.0));
        real ix = cabs2(ax), iy = cabs2(ay);
        real rx = RL(0.0), ry = RL(0.0), rxy = RL(0.0);
        if (raman == 1) { rx = fR * C[i].x * dt; ry = rx; }
        else if (raman == 2) {
            real iso = (C[i].x - C[block + i].x) * dt;
            rx = fR * (iso + C[2 * block + i].x * dt);
            ry = fR * (iso + C[3 * block + i].x * dt);
            rxy = C[4 * block + i].x * dt;
        }
        real sc = hasNs ? ns[i / n] : RL(1.0);   /* per-point n2 scale (1 without position-dependent properties) */
        real sat = invSat != RL(0.0) ? RL(1.0) / (RL(1.0) + (ix + iy) * invSat) : RL(1.0);   /* as uf_env_kerr */
        real dnx = sc * n2 * (el * sat * (ix + (vector ? RL(2.0) / RL(3.0) * iy : RL(0.0))) + rx);
        real dny = vector ? sc * n2 * (el * sat * (iy + RL(2.0) / RL(3.0) * ix) + ry) : RL(0.0);
        real qxy = RL(0.0);
        if (higher && !vector) { real x = ix * invI; dnx += sc * x * x * (h4 + h6 * x); }
        if (rot != 0) {
            int r = i / n, t = i - r * n, c = t + h; if (c >= n) c -= n;
            int q = r * m + c, total = M * m;
            dnx += sc * Q[q].x;
            if (rot == 2) { dny += sc * Q[total + q].x; qxy = sc * Q[2 * total + q].x; }
        }
        real ui = RL(0.0);
        if (user) { cplx u = U[i]; dnx += u.x; dny += u.x; ui = u.y; }
        cplx nx = user ? cmul(C2(-k0 * ui, k0 * dnx), ax) : cimul(ax, k0 * dnx);
        cplx ny = C2(RL(0.0), RL(0.0));
        if (vector) {
            ny = user ? cmul(C2(-k0 * ui, k0 * dny), ay) : cimul(ay, k0 * dny);
            if (cc != RL(0.0)) {
                nx = cadd(nx, cimul(cmul(cmul(ay, ay), cconj(ax)), k0 * sc * cc * sat));
                ny = cadd(ny, cimul(cmul(cmul(ax, ax), cconj(ay)), k0 * sc * cc * sat));
            }
            if (higher) {
                /* as uf_env_kerr, intensities |E|^2, scaled by the point's n2 scale */
                real x = (ix + iy) * invI;
                cplx p = C2((ax.x * ax.x - ax.y * ax.y + ay.x * ay.x - ay.y * ay.y) * invI, (RL(2.0) * (ax.x * ax.y + ay.x * ay.y)) * invI);
                real p2 = cabs2(p), x2 = x * x;
                real alpha = sc * (h4 * (RL(4.0) * x2 + RL(2.0) * p2) / RL(10.0) + h6 * (RL(8.0) * x2 * x + RL(12.0) * x * p2) / RL(35.0));
                cplx beta = csc(p, sc * (h4 * RL(4.0) * x / RL(10.0) + h6 * (RL(12.0) * x2 + RL(3.0) * p2) / RL(35.0)));
                nx = cadd(nx, cimul(cadd(csc(ax, alpha), cmul(beta, cconj(ax))), k0));
                ny = cadd(ny, cimul(cadd(csc(ay, alpha), cmul(beta, cconj(ay))), k0));
            }
            if (rot == 2) {
                nx = cadd(nx, cimul(ay, k0 * qxy));
                ny = cadd(ny, cimul(ax, k0 * qxy));
            }
            if (raman == 2) {
                real d = sc * n2 * fR * rxy;
                nx = cadd(nx, cimul(ay, k0 * d));
                ny = cadd(ny, cimul(ax, k0 * d));
            }
            if (kc != RL(0.0)) {   /* cubic (m3m) anisotropy: the delta_ijkl term of EnvelopeProblem.AddCubicTerm, kc = k0 n2 s (1 - fR) sigma */
                for (int a = 0; a < 3; a++) {
                    real ux = cu[2 * a], uy = cu[2 * a + 1];
                    cplx ca = C2(ux * ax.x + uy * ay.x, ux * ax.y + uy * ay.y);
                    cplx t = cimul(ca, sc * kc * sat * cabs2(ca));
                    nx = cadd(nx, C2(ux * t.x, ux * t.y));
                    ny = cadd(ny, C2(uy * t.x, uy * t.y));
                }
            }
            R[block + i] = ny;
        }
        R[i] = nx;
        real p = ix + iy;
        /* the peak index change includes the frequency-resolved Drude term (applied to the rate in the spectral domain) */
        cplx nxp = nx, nyp = ny;
        if (disp) { cplx dd = Dd[i]; if (disp == 2) dd = cadd(dd, Dh[i]); cplx f = C2(-k0 * dd.y, k0 * dd.x); nxp = cadd(nx, cmul(f, ax)); if (vector) nyp = cadd(ny, cmul(f, ay)); }
        cplx sx = cmul(cconj(ax), nxp);
        if (vector) sx = cadd(sx, cmul(cconj(ay), nyp));
        P[i] = p;
        D[i] = p > RL(0.0) ? fabs(sx.y / (k0 * p)) : RL(0.0);
    }
}

/* per transverse point m: max of D over samples with P >= 1e-6 x (max P of that point) -> out[m] */
KERNEL void UF(uf_rowpeak)(G const real* P, G const real* D, int n, int M, G real* out)
{
    LOC real sm[256];
    for (int m = GRP; m < M; m += NGRP) {
        real pm = RL(0.0);
        for (int i = LID; i < n; i += LSZ) pm = fmax(pm, P[m * n + i]);
        sm[LID] = pm;
        SYNC();
        for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) sm[LID] = fmax(sm[LID], sm[LID + s]); SYNC(); }
        real pmax = sm[0];
        SYNC();
        real best = RL(0.0), thr = RL(1e-6) * pmax;
        if (pmax > RL(0.0)) for (int i = LID; i < n; i += LSZ) if (P[m * n + i] >= thr) best = fmax(best, D[m * n + i]);
        sm[LID] = best;
        SYNC();
        for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) sm[LID] = fmax(sm[LID], sm[LID + s]); SYNC(); }
        if (LID == 0) out[m] = sm[0];
        SYNC();
    }
}
/* ---------------------------------------------------------------- running fluence and orientational inputs (both programs) */

/* Running fluence of the total intensity per row (the response variable F, ExpressionTimeResponse.Fluence):
   F(c) = sum_{k=1..c} (I(k) + I(k-1)) dt / 2 over the CENTRED time order; I = (|Ax|^2 + |Ay|^2) / A (1-D: A = Aeff;
   spatial: 1). Stored at the natural index of sample c. One work group per row: each item sums a contiguous chunk, item 0
   turns the chunk sums into offsets, then each item writes its chunk. The single program compensates the running sums. */
KERNEL void UF(uf_fluence)(G const cplx* T, int n, int M, int block, int scalar, real A, real dt, G real* F)
{
    LOC real sm[256];
    int h = n >> 1;
    int chunk = (n + LSZ - 1) / LSZ;
    for (int r = GRP; r < M; r += NGRP) {
        int c0 = LID * chunk, c1 = c0 + chunk; if (c1 > n) c1 = n;
        real s = RL(0.0), sc = RL(0.0), prev = RL(0.0);
        for (int c = c0; c < c1; c++) {
            int d = c + h; if (d >= n) d -= n;
            real I = (cabs2(T[r * n + d]) + (scalar ? RL(0.0) : cabs2(T[block + r * n + d]))) / A;
            if (c > 0) {
                if (c == c0) { int e = c - 1 + h; if (e >= n) e -= n; prev = (cabs2(T[r * n + e]) + (scalar ? RL(0.0) : cabs2(T[block + r * n + e]))) / A; }
                real v = RL(0.5) * (I + prev) * dt;
#ifdef UF_SINGLE
                KAHAN(s, sc, v);
#else
                s += v;
#endif
            }
            prev = I;
        }
        sm[LID] = s;
        SYNC();
        if (LID == 0) { real acc = RL(0.0); for (int k = 0; k < LSZ; k++) { real v = sm[k]; sm[k] = acc; acc += v; } }
        SYNC();
        real acc = sm[LID], cc = RL(0.0);
        for (int c = c0; c < c1; c++) {
            int d = c + h; if (d >= n) d -= n;
            real I = (cabs2(T[r * n + d]) + (scalar ? RL(0.0) : cabs2(T[block + r * n + d]))) / A;
            if (c > 0) {
                if (c == c0) { int e = c - 1 + h; if (e >= n) e -= n; prev = (cabs2(T[r * n + e]) + (scalar ? RL(0.0) : cabs2(T[block + r * n + e]))) / A; }
                real v = RL(0.5) * (I + prev) * dt;
#ifdef UF_SINGLE
                KAHAN(acc, cc, v);
#else
                acc += v;
#endif
            }
            prev = I;
            F[r * n + d] = acc;
        }
        SYNC();
    }
}

/* Orientational (gas rotational Raman) inputs, IAnisotropicResponse.Convolve: a zero-padded linear convolution in the
   engine's CENTRED time order, so centred sample c reads the natural sample (c + n/2) mod n. Rows r < M of n samples
   (row r of component y at block + r n; 1-D: M = 1, block = n). Padded signals of length m, signal s of row r at
   (s M + r) m: scalar Q0 = Ix; vector Q0 = 3/2 Ix - 1/2 I, Q1 = 3/2 Iy - 1/2 I, Q2 = 3/2 Re(Ax Ay*) (all x invA,
   1 / Aeff in 1-D); zero for c >= n. */
KERNEL void UF(uf_rot_in)(G const cplx* T, int n, int M, int block, int scalar, real invA, int m, G cplx* Q)
{
    int h = n >> 1, total = M * m;
    for (int g = GID; g < total; g += GSZ) {
        int r = g / m, c = g - r * m;
        if (c >= n) {
            Q[g] = C2(RL(0.0), RL(0.0));
            if (!scalar) { Q[total + g] = C2(RL(0.0), RL(0.0)); Q[2 * total + g] = C2(RL(0.0), RL(0.0)); }
            continue;
        }
        int d = c + h; if (d >= n) d -= n;
        cplx ax = T[r * n + d];
        real ix = cabs2(ax) * invA;
        if (scalar) { Q[g] = C2(ix, RL(0.0)); continue; }
        cplx ay = T[block + r * n + d];
        real iy = cabs2(ay) * invA, it = ix + iy;
        Q[g] = C2(RL(1.5) * ix - RL(0.5) * it, RL(0.0));
        Q[total + g] = C2(RL(1.5) * iy - RL(0.5) * it, RL(0.0));
        Q[2 * total + g] = C2(RL(1.5) * (ax.x * ay.x + ax.y * ay.y) * invA, RL(0.0));
    }
}

/* every one of the nsig padded spectra (length m) times the kernel spectrum K */
KERNEL void UF(uf_rot_mul)(G cplx* Q, G const cplx* K, int m, int nsig)
{
    int total = m * nsig;
    for (int g = GID; g < total; g += GSZ) Q[g] = cmul(Q[g], K[g % m]);
}

#ifndef UF_SINGLE
/* ---------------------------------------------------------------- double precision only (not in the single-precision program) */


/* ---- plasma (PlasmaResponse, envelope mode; Physics.PlasmaDeviceSpec) ----
   the intensity and the rates of every path come from uf_sp_plasma_rate (1-D: one point, invA = 1 / A_eff). */

#endif
/* W(I) from a ln W / ln I table (Catmull-Rom, as PlasmaDeviceSpec.RateFromTable): 0 below the table, linear in ln-ln above it */
/*<lnrate>*/
DEVFN real UF(uf_lnrate)(G const real* lnw, int tn, real lnI0, real dlnI, real it)
{
#ifdef UF_SINGLE
    /* ln(I / I0) from the ratio (lnI0 is ln of the table's first intensity): ln I - ln I0 in float would lose the last digits of numbers near 40 */
    real x = log(it * 1.0e-8f) / dlnI;
    (void)lnI0;
#else
    real x = (log(it) - lnI0) / dlnI;
#endif
    if (!(x >= RL(0.0))) return RL(0.0);
    if (x >= (real)(tn - 1)) { real sl = lnw[tn - 1] - lnw[tn - 2]; return exp(lnw[tn - 1] + sl * (x - (real)(tn - 1))); }
    int j = (int)x; real f = x - (real)j;
    real p1 = lnw[j], p2 = lnw[j + 1];
    real p0 = j > 0 ? lnw[j - 1] : RL(2.0) * p1 - p2;
    real p3 = j + 2 < tn ? lnw[j + 2] : RL(2.0) * p2 - p1;
    return exp(p1 + RL(0.5) * f * (p2 - p0 + f * (RL(2.0) * p0 - RL(5.0) * p1 + RL(4.0) * p2 - p3 + f * (RL(3.0) * (p1 - p2) + p3 - p0))));
}
/*</lnrate>*/

/* avalanche rate sigma I / U of the exponential step (0 without avalanche) */
DEVFN real UF(uf_av0)(int aval, real sigma, real it, real umean) { return aval ? sigma * it / umean : RL(0.0); }
#ifndef UF_SINGLE

/* uf_plasma_scan: one work-item walks the pulse in time order (centred index c = natural d - n/2) and integrates the electron density
   exactly as PlasmaResponse.Run: depletion per channel, avalanche, recombination; writes the index change U (carrier part; added to U when
   accumulate) and, when fres, the Drude part to Dd (it is applied at every frequency afterwards). ion: K doubles of work space; peak[0]:
   running maximum of the density. */
KERNEL void uf_plasma_scan(G const double* I, G const double* W, int n, int K, G const double* dens, G const double* uj, double dt,
                           double drude, double wt, double k0, double sigma, double umean, int aval, int absorb, double recRate, double recBeta,
                           double rho0, int fres, G cplx* U, int accumulate, G cplx* Dd, G double* ion, G double* peak,
                           int drift, G const double* D, double dcoef, int expo)
{
    if (GID != 0) return;
    int h = n >> 1;
    double rho = rho0, pk = rho0;
    for (int k = 0; k < K; k++) ion[k] = 0.0;
    for (int c = 0; c < n; c++) {
        int d = c + h; if (d >= n) d -= n;
        double it = I[d], gen = 0.0, loss = 0.0, def = 0.0;
        for (int k = 0; k < K; k++) {
            double avail = fmax(0.0, dens[k] - ion[k]);
            double g = W[k * n + d] * avail;
            gen += g; loss += g * uj[k];
            if (drift && g > 0.0) def += g * D[k * n + d];
            if (!expo) ion[k] = fmin(dens[k], ion[k] + g * dt);   /* exponential: the depletion is advanced below, after the sample is booked */
        }
        double av = aval ? sigma * it / umean * rho : 0.0;
        double dre = -drude * rho, dim = 0.0, cim = drift ? -def * dcoef : 0.0;   /* the drift energy the crests do not give (PlasmaResponse.Run) */
        if (absorb) { dim = drude * rho / wt; if (it > 0.0) cim += loss / it / (2.0 * k0); }
        cplx u = accumulate ? U[d] : C2(0.0, 0.0);
        if (fres) { Dd[d] = C2(dre, dim); u = C2(u.x, u.y + cim); }
        else u = C2(u.x + dre, u.y + dim + cim);
        U[d] = u;
        if (expo) {   /* RateSystem PlasmaRates.Exponential: depletion at the mean rate of the two samples, exact avalanche / loss, exact two-body step */
            if (c + 1 < n) {
                int dn = d + 1; if (dn >= n) dn -= n;
                double dion = 0.0;
                for (int k = 0; k < K; k++) {
                    double left = fmax(0.0, dens[k] - ion[k]);
                    double nx = dens[k] - left * exp(-0.5 * (W[k * n + d] + W[k * n + dn]) * dt);
                    dion += nx - ion[k]; ion[k] = fmin(dens[k], nx);
                }
                double a = 0.5 * (UF(uf_av0)(aval, sigma, it, umean) + UF(uf_av0)(aval, sigma, I[dn], umean)) - recRate, x = a * dt;
                double e = exp(x), big = fabs(x) < 1e-8 ? dt : (e - 1.0) / a;
                rho += 0.5 * dion;
                rho = rho * e / (1.0 + recBeta * rho * big);
                rho = fmax(0.0, rho + 0.5 * dion);
                pk = fmax(pk, rho);
            }
            continue;
        }
        double drho = gen + av - rho * recRate - recBeta * rho * rho;
        rho = fmax(0.0, rho + drho * dt);
        pk = fmax(pk, rho);
    }
    peak[0] = fmax(peak[0], pk);
}

/* frequency-resolved Drude term: P = Dd A (each component), then after the forward transform rate += S P (S = i omega/c R(omega)) */
KERNEL void uf_plasma_dprod(G const cplx* T, G const cplx* Dd, int n, int len, G cplx* P)
{
    for (int i = GID; i < len; i += GSZ) P[i] = cmul(Dd[i % n], T[i]);
}

#endif   /* double only */
KERNEL void UF(uf_plasma_dadd)(G cplx* R, G const cplx* P, G const cplx* S, int n, int len)
{
    for (int i = GID; i < len; i += GSZ) R[i] = cadd(R[i], cmul(S[i % n], P[i]));
}
#ifndef UF_SINGLE

/* ---- plasma in chi(2) crystals (Crystals.Chi2Problem.Nonlinear; Crystals.Chi2PlasmaDeviceSpec: 24 doubles per field in prm) ----
   The rates in closed form with the CPU models' arithmetic (no table): MPI W = sigma_K I^K (MpiRate.Rate); Keldysh (KeldyshRate.Rate,
   IonizationMath.Elliptic and Dawson). Slots: 0 kind, 1 sigma_K, 2 K, 3 omega, 4 m*, 5 Ug, 6 rho_n, 7 n0 (rate), 8 A_eff, 9 density,
   10 U, 11 avalanche sigma, 12 U mean, 13 rho0, 14 Drude d, 15 omega tau_c, 16 k, 17 avalanche, 18 tau_rec, 19 beta, 20 e, 21 hbar,
   22 eps0, 23 c. */
/*<ionrates>*/
DEVFN void uf_elliptic(double m, double* K, double* E)
{
    if (m >= 1.0) { *K = 1.0e308; *E = 1.0; return; }   /* not reached: the rate returns 0 before (gamma >= 1e6) */
    double a = 1.0, b = sqrt(1.0 - m), c = sqrt(m), sum = 0.5 * c * c, pw = 0.5;
    for (int i = 0; i < 60 && fabs(c) > 1e-16; i++) {
        double an = 0.5 * (a + b), bn = sqrt(a * b);
        c = 0.5 * (a - b); pw *= 2.0; sum += pw * c * c;
        a = an; b = bn;
    }
    *K = 3.141592653589793 / (2.0 * a);
    *E = *K * (1.0 - sum);
}

DEVFN double uf_dawson(double x)
{
    const double H = 0.4, A1 = 2.0 / 3.0, A2 = 0.4, A3 = 2.0 / 7.0;
    double xx = fabs(x);
    if (xx < 0.2) { double x2 = x * x; return x * (1.0 - A1 * x2 * (1.0 - A2 * x2 * (1.0 - A3 * x2))); }
    int n0 = 2 * (int)(0.5 * xx / H + 0.5);
    double xp = xx - n0 * H, e1 = exp(2.0 * xp * H), e2 = e1 * e1, d1 = n0 + 1, d2 = d1 - 2.0, sum = 0.0;
    for (int i = 0; i < 6; i++, d1 += 2.0, d2 -= 2.0, e1 *= e2) { double t = (2 * i + 1) * H; sum += exp(-t * t) * (e1 / d1 + 1.0 / (d2 * e1)); }
    return 0.5641895835 * (x > 0.0 ? 1.0 : (x < 0.0 ? -1.0 : 0.0)) * exp(-xp * xp) * sum;
}

/* PptRate.Rate (Physics/Ionization.cs), same terms in the same order; slots of PlasmaDeviceSpec.RateParameters */
DEVFN double uf_ppt_rate(G const double* q, double I)
{
    const double PI_ = 3.141592653589793;
    double F = sqrt(2.0 * fmax(I, 0.0) / (q[2] * q[23] * q[22])) / q[7];
    if (F <= 0.0) return 0.0;
    double l = q[1], w = q[3], ip = q[4], c2 = q[5], ns = q[6], kappa = sqrt(2.0 * ip);
    double k3 = kappa * kappa * kappa, g = w * kappa / F;
    if (g >= 1e100) return 0.0;
    double asg = log(g + sqrt(1.0 + g * g)), sq = sqrt(1.0 + g * g);
    double gg = 3.0 / (2.0 * g) * ((1.0 + 1.0 / (2.0 * g * g)) * asg - sq / (2.0 * g));
    double alpha = 2.0 * (asg - g / sq), beta = 2.0 * g / sq, nu = ip / w * (1.0 + 1.0 / (2.0 * g * g));
    double sum = 0.0, k0 = ceil(nu);
    for (int j = 0; j < 20000; j++) {
        double d = k0 + j - nu, term = exp(-alpha * d) * uf_dawson(sqrt(beta * d));
        sum += term;
        if (j > 10 && term < 1e-10 * sum) break;
    }
    double A0 = 4.0 / sqrt(3.0 * PI_) * g * g / (1.0 + g * g) * sum;
    double logW = 0.5 * log(6.0 / PI_) + log(c2 * (2.0 * l + 1.0) * ip) + (2.0 * ns - 1.5) * log(2.0 * k3 / F) + 0.75 * log(1.0 + g * g) + log(fmax(A0, 1e-300))
        - 2.0 * k3 / (3.0 * F) * gg - 2.0 * ns * log(1.0 + 2.0 * g / 2.718281828459045);
    return exp(logW) / q[20];
}

/* AdkRate.Rate: the static rate at the peak field times sqrt(3 F / (pi kappa^3)) */
DEVFN double uf_adk_rate(G const double* q, double I)
{
    double E = sqrt(2.0 * fmax(I, 0.0) / (q[2] * q[23] * q[22])), F = E / q[7];
    if (F <= 0.0) return 0.0;
    double l = q[1], ip = q[4], c2 = q[5], ns = q[6], k3 = pow(2.0 * ip, 1.5);
    double w = exp(log(c2 * (2.0 * l + 1.0) * ip) + (2.0 * ns - 1.0) * log(2.0 * k3 / F) - 2.0 * k3 / (3.0 * F)) / q[20];
    return sqrt(3.0 * F / (3.141592653589793 * k3)) * w;
}

DEVFN double uf_ion_rate(G const double* q, double I)
{
    if (q[0] == 3.0) return uf_ppt_rate(q, I);
    if (q[0] == 4.0) return uf_adk_rate(q, I);
    if (q[0] == 0.0) return q[1] * pow(fmax(I, 0.0), q[2]);
    const double PI_ = 3.141592653589793;
    double Ef = sqrt(2.0 * fmax(I, 0.0) / (q[7] * q[23] * q[22]));
    if (Ef <= 0.0) return 0.0;
    double w = q[3], ms = q[4], ug = q[5], hb = q[21];
    double g = w * sqrt(ms * ug) / (q[20] * Ef);
    if (!(g < 1e6)) return 0.0;
    double Gm = g * g / (1.0 + g * g), X = 1.0 / (1.0 + g * g), kG, eG, kX, eX;
    uf_elliptic(Gm, &kG, &eG);
    uf_elliptic(X, &kX, &eX);
    double x = 2.0 / PI_ * ug / (hb * w) * eX / sqrt(Gm);
    double nx = floor(x + 1.0);
    double dec = PI_ * (kG - eG) / eX;
    double sum = 0.0;
    for (int k = 0; k < 20000; k++) {
        double t = exp(-k * dec) * uf_dawson(sqrt(PI_ * PI_ * (2.0 * nx - 2.0 * x + k) / (4.0 * kX * eX)));
        sum += t;
        if (k > 10 && t < 1e-12 * sum) break;
    }
    double Q = sqrt(PI_ / (2.0 * kX)) * sum;
    double logW = log(2.0 * w / (9.0 * PI_)) + 1.5 * log(w * ms / (hb * sqrt(Gm))) + log(fmax(Q, 1e-300)) - nx * dec;
    return exp(logW) / q[6];
}
/*</ionrates>*/

#endif   /* double only */
/* uf_chi2_plasma_rate: per sample (natural order) the intensity I_j = |A_j|^2 / A_j and the rate W_j of every field, and the total
   intensity It = (0 + I_0) + I_1 (+ I_2), as Chi2Problem.Nonlinear. */
KERNEL void UF(uf_chi2_plasma_rate)(G const cplx* T, int n, int K, G const real* prm, G const real* lnw, int tn, real lnI0, real dlnI,
                                   G real* I, G real* W, G real* It)
{
    for (int i = GID; i < n; i += GSZ) {
        real s = RL(0.0);
        for (int j = 0; j < K; j++) {
            G const real* q = prm + 24 * j;
            real ij = cabs2(T[j * n + i]) / q[8];
            I[j * n + i] = ij; s += ij;
#ifndef UF_SINGLE
            W[j * n + i] = uf_ion_rate(q, ij);
#else
            W[j * n + i] = ij > 0.0f ? UF(uf_lnrate)(lnw + j * tn, tn, lnI0, dlnI, ij) : 0.0f;
#endif
        }
        It[i] = s;
    }
}

/* uf_chi2_plasma_scan: one work-item per row (M rows: the transverse points of a spatial crystal, 1 in the 1-D model; field j of row m
   at j M n + m n); per field the density history of PlasmaResponse.History (one channel: depletion, avalanche with the field's own
   intensity and density, recombination) in time order (centred c = natural d - n/2). rho[m n + d], loss[m n + d]: the sums over the
   fields of the density made before sample d and of the ionisation power density there. peak[m]: running maximum of rho in row m. */
KERNEL void UF(uf_chi2_plasma_scan)(G const real* I, G const real* W, int n, int M, int K, G const real* prm, real dt, G real* rho, G real* loss, G real* peak, int expo)
{
    int h = n >> 1;
    long fs = (long)M * n;
    for (int m = GID; m < M; m += GSZ) {
        long o = (long)m * n;
        for (int j = 0; j < K; j++) {
            G const real* q = prm + 24 * j;
            real dens = q[9], uj = q[10], sigma = q[11], umean = q[12], r = q[13], tr = q[18], beta = q[19], ion = RL(0.0);
            int aval = q[17] != RL(0.0);
#ifdef UF_SINGLE
            int rec = tr < 1.0e38f;                           /* tau_rec infinite: no recombination (PlasmaResponse.History) */
            real rc = RL(0.0), ionc = RL(0.0);                /* compensations of the density sums */
#else
            int rec = tr < 1.0e308;                           /* tau_rec infinite: no recombination (PlasmaResponse.History) */
#endif
            for (int c = 0; c < n; c++) {
                int d = c + h; if (d >= n) d -= n;
                real it = I[j * fs + o + d];
                real avail = fmax(RL(0.0), dens - ion);
                real g = W[j * fs + o + d] * avail;
#ifdef UF_SINGLE
                if (!expo) { KAHAN(ion, ionc, g * dt); if (ion > dens) { ion = dens; ionc = 0.0f; } }
#else
                if (!expo) ion = fmin(dens, ion + g * dt);
#endif
                real av = aval ? sigma * it / umean * r : RL(0.0);
                if (j == 0) { rho[o + d] = RL(0.0) + r; loss[o + d] = RL(0.0) + g * uj; }
                else { rho[o + d] += r; loss[o + d] += g * uj; }
                if (expo) {   /* the exponential step of PlasmaRates.Exponential (one channel per field) */
                    if (c + 1 < n) {
                        int dn = d + 1; if (dn >= n) dn -= n;
                        real left = fmax(RL(0.0), dens - ion);
                        real nx = dens - left * exp(-RL(0.5) * (W[j * fs + o + d] + W[j * fs + o + dn]) * dt);
                        real dion = nx - ion; ion = fmin(dens, nx);
                        real a = RL(0.5) * (UF(uf_av0)(aval, sigma, it, umean) + UF(uf_av0)(aval, sigma, I[j * fs + o + dn], umean)) - (rec ? RL(1.0) / tr : RL(0.0)), x = a * dt;
                        real e = exp(x);
#ifdef UF_SINGLE
                        real big = fabs(x) < RL(1e-8) ? dt : expm1(x) / a;
#else
                        real big = fabs(x) < 1e-8 ? dt : (e - 1.0) / a;
#endif
                        r += RL(0.5) * dion;
                        r = r * e / (RL(1.0) + beta * r * big);
                        r = fmax(RL(0.0), r + RL(0.5) * dion);
                    }
                    continue;
                }
                real drho = g + av - (rec ? r / tr : RL(0.0)) - beta * r * r;
#ifdef UF_SINGLE
                KAHAN(r, rc, drho * dt);
                if (r < 0.0f) { r = 0.0f; rc = 0.0f; }
#else
                r = fmax(0.0, r + drho * dt);
#endif
            }
        }
        real pk = RL(0.0);
        for (int d = 0; d < n; d++) pk = fmax(pk, rho[o + d]);
        peak[m] = fmax(peak[m], pk);
    }
}

/* uf_chi2_plasma_add: the Drude index and the loss on every field at its own carrier (Chi2Problem.Nonlinear, PlasmaResponse.Drude):
   dn = -d rho + i (d rho / (omega tau_c) + loss / It / (2 k)) (imaginary parts only with absorb), R_a += i k dn A_a; per-group maximum
   of k (|Re dn| + Im dn) -> part[GRP]. */
KERNEL void UF(uf_chi2_plasma_add)(G const cplx* T, int n, int K, G const real* prm, int absorb, G const real* rho, G const real* loss,
                               G const real* It, G cplx* R, G real* part)
{
    LOC real sm[256];
    real pm = RL(0.0);
    for (int i = GID; i < n; i += GSZ) {
        real r = rho[i], l = loss[i], it = It[i];
        if (!(r > RL(0.0) || l > RL(0.0))) continue;
        for (int a = 0; a < K; a++) {
            G const real* q = prm + 24 * a;
            real d = q[14], ka = q[16];
            real re = -d * r, im = absorb ? d * r / q[15] : RL(0.0);
            if (absorb && it > RL(0.0)) im += l / it / (RL(2.0) * ka);
            R[a * n + i] = cadd(R[a * n + i], cmul(C2(-ka * im, ka * re), T[a * n + i]));
            pm = fmax(pm, ka * (fabs(re) + im));
        }
    }
    sm[LID] = pm;
    SYNC();
    for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) sm[LID] = fmax(sm[LID], sm[LID + s]); SYNC(); }
    if (LID == 0) part[GRP] = sm[0];
}

/* ---- plasma in spatial envelope elements (Transverse.SpatialEnvelopeProblem.Nonlinear with PlasmaResponse.Run per transverse point;
   Physics.PlasmaDeviceSpec). Layout: point m, sample i at m n + i (block = M n); the intensity is |Ex|^2 + |Ey|^2 (W/m^2, no area).
   uf_sp_plasma_rate: per (point, sample) the intensity (|E|^2 invA) and the rate of each channel: closed form for MPI, Keldysh, PPT and ADK
   (uf_ion_rate, prm: 24 doubles per channel, slot 0 = kind 0 MPI / 1 Keldysh / 2 table / 3 PPT / 4 ADK), else and in single precision the
   ln W / ln I table (Catmull-Rom, as PlasmaDeviceSpec.RateFromTable); with drift
   the birth-phase deficit 1 - f(I) per channel (Physics.BirthPhase.FromTable). */
KERNEL void UF(uf_sp_plasma_rate)(G const cplx* T, int block, int vector, real invA, int K, G const real* prm, G const real* lnw, int tn, real lnI0, real dlnI,
                              G real* I, G real* W, int drift, G const real* lnf, int fn, real dlnf, G real* D)
{
    for (int i = GID; i < block; i += GSZ) {
        real it = (cabs2(T[i]) + (vector ? cabs2(T[block + i]) : RL(0.0))) * invA;
        I[i] = it;
        for (int k = 0; k < K; k++) {
            G const real* q = prm + 24 * k;
            real w = RL(0.0);
#ifndef UF_SINGLE   /* the closed forms exist in double only: the single program takes every channel from the table */
            if (q[0] != 2.0) w = it > 0.0 ? uf_ion_rate(q, it) : 0.0;
            else
#endif
            if (it > RL(0.0)) w = UF(uf_lnrate)(lnw + k * tn, tn, lnI0, dlnI, it);
            W[(long)k * block + i] = w;
            if (drift) {
                int o = k * fn; real lf = lnf[o];
                if (it > RL(0.0)) {
                    real x = (log(it) - lnI0) / dlnf;
                    if (x >= (real)(fn - 1)) lf = lnf[o + fn - 1];
                    else if (x > RL(0.0)) { int j = (int)x; real t = x - (real)j; lf = lnf[o + j] + t * (lnf[o + j + 1] - lnf[o + j]); }
                }
                #ifdef UF_SINGLE
                D[(long)k * block + i] = -expm1(lf);
#else
                D[(long)k * block + i] = 1.0 - exp(lf);
#endif
            }
        }
    }
}

/* uf_sp_maxI1 / 2: the largest |E|^2 over all points and samples of one evaluation (ref[0]) and the largest of all evaluations (ref[1]):
   the reference of the field-can-pay floor (SpatialEnvelopeProblem.Nonlinear) and the MO-ADK peak */
KERNEL void UF(uf_sp_maxI1)(G const cplx* T, int block, int vector, int ng, G real* part)
{
    for (int g = GID; g < ng; g += GSZ) {
        real m = RL(0.0);
        for (int i = g; i < block; i += ng) m = fmax(m, cabs2(T[i]) + (vector ? cabs2(T[block + i]) : RL(0.0)));
        part[g] = m;
    }
}

KERNEL void UF(uf_sp_maxI2)(G const real* part, int ng, G real* refI)
{
    if (GID == 0) {
        real m = RL(0.0);
        for (int g = 0; g < ng; g++) m = fmax(m, part[g]);
        refI[0] = m; refI[1] = fmax(refI[1], m);
    }
}

#ifndef UF_SINGLE
/*<rk4>*/
/* the rate of channel k at intensity I: closed form, or the ln W table for a kind 2 rate */
DEVFN double uf_pl_rate(G const double* prm, G const double* lnw, int tn, double lnI0, double dlnI, int k, double I)
{
    if (!(I > 0.0)) return 0.0;
    G const double* q = prm + 24 * k;
    return q[0] != 2.0 ? uf_ion_rate(q, I) : uf_lnrate(lnw + k * tn, tn, lnI0, dlnI, I);
}

/* PlasmaRates.Derivative (envelope, no hooks, no populations). y: rho, K depletions, rho_neg or rho_h, then u and the heat h. c as in
   uf_sp_plasma_ext, then 15 lattice K, 16 birth K, 17 tau electron-phonon, 18 avalanche share, 19 heating per electron. */
DEVFN void uf_pl_deriv(const double* y, double* dy, double I, int K, int ions, int holes, int hot, int aval, int ex, int iu,
                       G const double* c, G const double* ch, G const double* prm, G const double* lnw, int tn, double lnI0, double dlnI
#ifdef UF_POP
                       , const double* dr, int p0, int* err
#endif
                       )
{
    double r = y[0], gen = 0.0, rn = ions ? y[1 + K] : 0.0, pos = holes ? y[1 + K] : r + rn;
    for (int k = 0; k < K; k++) {
        double dens = ch[3 * k]; int parent = (int)ch[3 * k + 2];
        double avail = fmax(0.0, (parent < 0 ? dens : y[1 + parent]) - y[1 + k]);
        double g = uf_pl_rate(prm, lnw, tn, lnI0, dlnI, k, I) * avail;
        dy[1 + k] = g; gen += g;
    }
    double av = aval ? c[4] * I / c[5] * r : 0.0;
    if (hot && c[18] != 1.0) av *= c[18];
    double rec = r * c[6] + c[7] * r * pos, lost = rec;
    if (holes) { lost += r * c[10]; dy[1 + K] = gen + av - rec - y[1 + K] * c[11]; }
    if (ions) { lost += c[8] * r; dy[1 + K] = c[8] * r - c[9] * rn * (r + rn); }
    if (hot) {
        double te = r > 0.0 ? fmax(c[15], y[iu] / (1.5 * 1.380649e-23 * r)) : c[15];
        double relax = 1.5 * 1.380649e-23 * r * (te - c[15]) / c[17];
        dy[iu + 1] = relax;
        dy[iu] = c[19] * r * I - relax - c[5] * av - 1.5 * 1.380649e-23 * te * lost + 1.5 * 1.380649e-23 * c[16] * gen;
    }
    dy[0] = gen + av - lost;
#ifdef UF_POP
    /* the coupled populations: an electron one takes carries its (3/2) kB Te, one it gives back arrives at the birth temperature */
    double add = uf_pop_derivs(dr, y + p0, dy + p0, r, gen, av, err);
    if (hot && add != 0.0) {
        double te2 = r > 0.0 ? fmax(c[15], y[iu] / (1.5 * 1.380649e-23 * r)) : c[15];
        dy[iu] += 1.5 * 1.380649e-23 * (add < 0.0 ? te2 : c[16]) * add;
    }
    dy[0] = gen + av - lost + add;
#endif
}

/* uf_sp_plasma_rk4: the classical RK4 path (PlasmaRates.Rk4 / MaxRate / Clamp and RateSystem.Rk4Interval), one work-item per transverse
   point; the outputs and the index assembly are those of uf_sp_plasma_ext, with the electron temperature peak in tally[3] (tally M x (4 + K),
   the depletion from 4) and, with a temperature, heat[m] = {end energy, heat} of this evaluation. */
#ifndef UF_PL_N
#define UF_PL_N 16
#endif
KERNEL void uf_sp_plasma_rk4(G const double* I, G const double* W, int n, int M, int K, G const double* c, G const double* ch, int aval, int absorb,
                             int fres, int accumulate, int drift, int ions, int holes, int hot, G cplx* U, G cplx* Dd, G cplx* Dh,
                             G const double* init, G double* ends, G double* tally, G double* heat, G const double* D, G const double* refI,
                             G const double* prm, G const double* lnw, int tn, double lnI0, double dlnI
#ifdef UF_POP
                             , G const double* time, double tArr, double z, double omega0, double k0, G const double* px, G const double* py, G double* rec, G double* errs
#endif
                             )
{
    int h = n >> 1, S = 5 + K, ex = (ions || holes) ? 1 : 0, iu = 1 + K + ex, ns_ = 1 + K + ex + (hot ? 2 : 0);
#ifdef UF_POP
    int p0 = ns_;
    ns_ += UF_POP;
#endif
    long block = (long)M * n;
    double floorI = 1e-6 * refI[0];
    for (int m = GID; m < M; m += GSZ) {
        long o = (long)m * n;
        double y[UF_PL_N], k1[UF_PL_N], k2[UF_PL_N], k3[UF_PL_N], k4[UF_PL_N], tmp[UF_PL_N];
        for (int q = 0; q < UF_PL_N; q++) y[q] = 0.0;
        y[0] = init[(long)m * S];
        for (int k = 0; k < K; k++) y[1 + k] = init[(long)m * S + 5 + k];
        if (ions) y[1 + K] = init[(long)m * S + 1];
        if (holes) y[1 + K] = init[(long)m * S + 2];
        if (hot) y[iu] = init[(long)m * S + 3];
        double pk = y[0], pkn = ions ? y[1 + K] : 0.0, pkh = holes ? y[1 + K] : 0.0, pkTe = hot ? c[15] : 0.0;
#ifdef UF_POP
        double d0[15], d1[15], dd[15], F = 0.0, Iprev = 0.0;
        int err = 0;
        uf_pop_init(y + p0);
#define UF_POP_LOAD(S_, D_) { int q_ = (S_) + h; if (q_ >= n) q_ -= n; double I_ = I[o + q_]; F += ((S_) > 0 ? 0.5 * (I_ + Iprev) : 0.0) * c[0]; Iprev = I_; \
        D_[0] = I_; D_[1] = I_; D_[2] = 0.0; D_[3] = F; D_[4] = time[S_]; D_[5] = time[S_] + tArr; D_[6] = omega0; D_[7] = k0; D_[8] = 0.0; D_[9] = px[m]; D_[10] = py[m]; D_[11] = z; D_[12] = 0.0; D_[13] = 0.0; D_[14] = 0.0; }
#define UF_POP_AT(D_, S_) uf_pop_lin(d0, d1, S_, D_);
#define UF_POP_PASS(D_) , D_, p0, &err
        UF_POP_LOAD(0, d0)
#else
#define UF_POP_AT(D_, S_)
#define UF_POP_PASS(D_)
#endif
        for (int s = 0; s < n; s++) {
            int d = s + h; if (d >= n) d -= n;
            long x = o + d;
            double it = I[x], loss = 0.0, def = 0.0;
            for (int k = 0; k < K; k++) {
                double dens = ch[3 * k]; int parent = (int)ch[3 * k + 2];
                double avail = fmax(0.0, (parent < 0 ? dens : y[1 + parent]) - y[1 + k]);
                double g = W[k * block + x] * avail;
                loss += g * ch[3 * k + 1];
                if (drift && g > 0.0) def += g * D[k * block + x];
            }
            double r = y[0], rh = holes ? y[1 + K] : 0.0;
            if (hot) pkTe = fmax(pkTe, r > 0.0 ? fmax(c[15], y[iu] / (1.5 * 1.380649e-23 * r)) : c[15]);
            double dre = -c[1] * r, dim = 0.0, cim = drift ? -def * c[14] : 0.0, hre = holes ? -c[12] * rh : 0.0, him = 0.0;
            if (absorb) {
                dim = c[1] * r / c[2];
                if (holes) him = c[12] * rh / c[13];
                if (it > 0.0 && it >= floorI) cim += loss / it / (2.0 * c[3]);
            }
            cplx u = accumulate ? U[x] : C2(0.0, 0.0);
            if (fres) { Dd[x] = C2(dre, dim); u = C2(u.x, u.y + cim); if (holes) Dh[x] = C2(hre, him); }
            else u = C2(u.x + dre + hre, u.y + dim + him + cim);
            U[x] = u;
#ifdef UF_POP
            {
                /* the electron density, the generation and avalanche rates and the population states at the sample */
                G double* rc = rec + (o + s) * (3 + UF_POP);
                double gen = 0.0;
                for (int k = 0; k < K; k++) {
                    double dens = ch[3 * k]; int parent = (int)ch[3 * k + 2];
                    gen += W[k * block + x] * fmax(0.0, (parent < 0 ? dens : y[1 + parent]) - y[1 + k]);
                }
                double av = aval ? c[4] * it / c[5] * y[0] : 0.0;
                if (hot && c[18] != 1.0) av *= c[18];
                rc[0] = y[0]; rc[1] = gen; rc[2] = av;
                for (int q = 0; q < UF_POP; q++) rc[3 + q] = y[p0 + q];
            }
#endif
            if (s + 1 < n) {
                int dn = d + 1; if (dn >= n) dn -= n;
#ifdef UF_POP
                UF_POP_LOAD(s + 1, d1)
#endif
                double it1 = I[o + dn], hi = fmax(it, it1), mx = 0.0;
                for (int k = 0; k < K; k++) mx = fmax(mx, uf_pl_rate(prm, lnw, tn, lnI0, dlnI, k, hi));
                double extra = 0.0;
                if (hot) extra = 1.0 / c[17];
                if (holes) extra += c[10] + c[11] + c[7] * fmax(0.0, y[1 + K]);
                double rr = (aval ? c[4] * hi / c[5] : 0.0) + c[6] + 2.0 * c[7] * fmax(0.0, y[0]);
                rr += extra;
#ifdef UF_POP
                rr += uf_pop_bounds(d0, d1, y + p0, y[0], &err);
#endif
                if (ions) rr += c[8] + (c[7] + c[9]) * (fmax(0.0, y[0]) + 2.0 * fmax(0.0, y[1 + K]));
                double xs = fabs((mx + rr) * c[0]) / 0.05;
                int nsub = !(xs > 1.0) ? 1 : (!(xs < 1048576.0) ? 1048576 : (int)ceil(xs * (1.0 - 1e-12)));
                double hs = c[0] / nsub, ds = 1.0 / nsub;
                for (int j = 0; j < nsub; j++) {
                    double s0 = j * ds, sm = (j + 0.5) * ds, s1 = j + 1 == nsub ? 1.0 : (j + 1) * ds;
                    double i0 = s0 > 0.0 ? it + s0 * (it1 - it) : it, im = it + sm * (it1 - it), i1 = it + s1 * (it1 - it);
                    UF_POP_AT(dd, s0)
                    uf_pl_deriv(y, k1, i0, K, ions, holes, hot, aval, ex, iu, c, ch, prm, lnw, tn, lnI0, dlnI UF_POP_PASS(dd));
                    for (int q = 0; q < ns_; q++) tmp[q] = y[q] + 0.5 * hs * k1[q];
                    UF_POP_AT(dd, sm)
                    uf_pl_deriv(tmp, k2, im, K, ions, holes, hot, aval, ex, iu, c, ch, prm, lnw, tn, lnI0, dlnI UF_POP_PASS(dd));
                    for (int q = 0; q < ns_; q++) tmp[q] = y[q] + 0.5 * hs * k2[q];
                    uf_pl_deriv(tmp, k3, im, K, ions, holes, hot, aval, ex, iu, c, ch, prm, lnw, tn, lnI0, dlnI UF_POP_PASS(dd));
                    for (int q = 0; q < ns_; q++) tmp[q] = y[q] + hs * k3[q];
                    UF_POP_AT(dd, s1)
                    uf_pl_deriv(tmp, k4, i1, K, ions, holes, hot, aval, ex, iu, c, ch, prm, lnw, tn, lnI0, dlnI UF_POP_PASS(dd));
                    for (int q = 0; q < ns_; q++) y[q] += hs / 6.0 * (k1[q] + 2.0 * k2[q] + 2.0 * k3[q] + k4[q]);
                    /* Clamp */
                    y[0] = fmax(0.0, y[0]);   /* population states are not clamped */
                    if (ex) y[1 + K] = fmax(0.0, y[1 + K]);
                    if (hot) y[iu] = fmax(0.0, y[iu]);
                    for (int k = 0; k < K; k++) {
                        double dens = ch[3 * k]; int parent = (int)ch[3 * k + 2];
                        y[1 + k] = fmin(parent < 0 ? dens : y[1 + parent], fmax(0.0, y[1 + k]));
                    }
                }
            }
            pk = fmax(pk, y[0]);
            if (ions) pkn = fmax(pkn, y[1 + K]);
            if (holes) pkh = fmax(pkh, y[1 + K]);
#ifdef UF_POP
            for (int q = 0; q < 15; q++) d0[q] = d1[q];
#endif
        }
#ifdef UF_POP
        errs[m] = err;
#endif
        G double* e = ends + (long)m * S;
        e[0] = y[0]; e[1] = ions ? y[1 + K] : 0.0; e[2] = holes ? y[1 + K] : 0.0; e[3] = hot ? y[iu] : 0.0; e[4] = 0.0;
        for (int k = 0; k < K; k++) e[5 + k] = y[1 + k];
        G double* t = tally + (long)m * (4 + K);
        t[0] = fmax(t[0], pk); t[1] = fmax(t[1], pkn); t[2] = fmax(t[2], pkh); t[3] = fmax(t[3], pkTe);
        for (int k = 0; k < K; k++) t[4 + k] = fmax(t[4 + k], y[1 + k]);
        if (hot) { heat[2 * m] = y[iu]; heat[2 * m + 1] = y[iu + 1]; }
    }
}
/*</rk4>*/
#endif

#ifndef UF_SINGLE
/* uf_sp_plasma_ext: uf_sp_plasma_scan with the spatial extensions, one work-item per transverse point (PlasmaRates.Euler / Exponential and the
   index assembly of PlasmaResponse.Run, term by term, double only). c: 0 dt, 1 drude, 2 omega tau_c, 3 k0, 4 sigma, 5 U mean, 6 1/tau_rec,
   7 beta_rec, 8 attachment rate, 9 ion-ion beta, 10 electron trapping rate, 11 hole trapping rate, 12 hole drude, 13 hole omega tau,
   14 drift coefficient (15 to 19: see uf_pl_deriv). ch: per channel density, energy, parent. init / ends: M x (5 + K), the layout of PlasmaPersistence (rho, rho_neg,
   rho_h, u, w^2, depletion). tally: M x (4 + K) running maxima (rho, rho_neg, rho_h, T_e, depletion). */
KERNEL void uf_sp_plasma_ext(G const double* I, G const double* W, int n, int M, int K, G const double* c, G const double* ch, int aval, int absorb,
                             int fres, int accumulate, int drift, int expo, int ions, int holes, G cplx* U, G cplx* Dd, G cplx* Dh,
                             G const double* init, G double* ends, G double* tally, G const double* D, G const double* refI)
{
    int h = n >> 1, S = 5 + K;
    long block = (long)M * n;
    double dt = c[0], drude = c[1], wt = c[2], k0 = c[3], sigma = c[4], umean = c[5], recRate = c[6], recBeta = c[7], eta = c[8], betaNp = c[9],
           trapE = c[10], trapH = c[11], drudeH = c[12], wtH = c[13], dcoef = c[14];
    double floorI = 1e-6 * refI[0];
    for (int m = GID; m < M; m += GSZ) {
        long o = (long)m * n;
        double io[16], before[16];
        double r = init[(long)m * S], rn = init[(long)m * S + 1], rh = init[(long)m * S + 2];
        for (int k = 0; k < K; k++) io[k] = init[(long)m * S + 5 + k];
        double pk = r, pkn = rn, pkh = rh;
        for (int s = 0; s < n; s++) {
            int d = s + h; if (d >= n) d -= n;
            long x = o + d;
            double it = I[x], gen = 0.0, loss = 0.0, def = 0.0;
            for (int k = 0; k < K; k++) before[k] = io[k];
            for (int k = 0; k < K; k++) {
                double dens = ch[3 * k]; int parent = (int)ch[3 * k + 2];
                double avail = fmax(0.0, (parent < 0 ? dens : before[parent]) - before[k]);
                double g = W[k * block + x] * avail;
                gen += g; loss += g * ch[3 * k + 1];
                if (drift && g > 0.0) def += g * D[k * block + x];
                if (!expo) io[k] = fmin(parent < 0 ? dens : io[parent], before[k] + g * dt);
            }
            double av = aval ? sigma * it / umean * r : 0.0;
            double dre = -drude * r, dim = 0.0, cim = drift ? -def * dcoef : 0.0, hre = 0.0, him = 0.0;
            if (holes) hre = -drudeH * rh;
            if (absorb) {
                dim = drude * r / wt;
                if (holes) him = drudeH * rh / wtH;
                if (it > 0.0 && it >= floorI) cim += loss / it / (2.0 * k0);
            }
            cplx u = accumulate ? U[x] : C2(0.0, 0.0);
            if (fres) { Dd[x] = C2(dre, dim); u = C2(u.x, u.y + cim); if (holes) Dh[x] = C2(hre, him); }
            else u = C2(u.x + dre + hre, u.y + dim + him + cim);
            U[x] = u;
            if (expo) {   /* PlasmaRates.Exponential: no ions, holes or stages */
                if (s + 1 < n) {
                    int dn = d + 1; if (dn >= n) dn -= n;
                    long xn = o + dn;
                    double dion = 0.0;
                    for (int k = 0; k < K; k++) {
                        double dens = ch[3 * k];
                        double left = fmax(0.0, dens - io[k]);
                        double nx = dens - left * exp(-0.5 * (W[k * block + x] + W[k * block + xn]) * dt);
                        dion += nx - io[k]; io[k] = fmin(dens, nx);
                    }
                    double a = 0.5 * ((aval ? sigma * it / umean : 0.0) + (aval ? sigma * I[xn] / umean : 0.0)) - recRate, xx = a * dt;
                    double e = exp(xx), big = fabs(xx) < 1e-8 ? dt : (e - 1.0) / a;
                    r += 0.5 * dion;
                    r = r * e / (1.0 + recBeta * r * big);
                    r = fmax(0.0, r + 0.5 * dion);
                    pk = fmax(pk, r);
                }
                continue;
            }
            double pos = holes ? rh : r + rn;
            double linear = r * recRate, pairwise = recBeta * r * pos, pair = linear + pairwise;
            double drho = gen + av - linear - pairwise;
            if (holes) {
                rh = fmax(0.0, rh + (gen + av - pair - rh * trapH) * dt);
                drho -= r * trapE;
                pkh = fmax(pkh, rh);
            }
            if (ions) {
                drho -= eta * r;
                rn = fmax(0.0, rn + (eta * r - betaNp * rn * (r + rn)) * dt);
                pkn = fmax(pkn, rn);
            }
            r = fmax(0.0, r + drho * dt);
            pk = fmax(pk, r);
        }
        G double* e = ends + (long)m * S;
        e[0] = r; e[1] = rn; e[2] = rh; e[3] = 0.0; e[4] = 0.0;
        for (int k = 0; k < K; k++) e[5 + k] = io[k];
        G double* t = tally + (long)m * (4 + K);
        t[0] = fmax(t[0], pk); t[1] = fmax(t[1], pkn); t[2] = fmax(t[2], pkh);
        for (int k = 0; k < K; k++) t[4 + k] = fmax(t[4 + k], io[k]);
    }
}
#endif

/* uf_sp_plasma_scan: one work-item per transverse point walks its row in time order (centred c = natural d - n/2) with the arithmetic of
   uf_plasma_scan (PlasmaResponse.History and Run): depletion per channel, avalanche, recombination. Writes the carrier part of the index
   change to U (added to U when accumulate: the user responses are there) and, when fres, the Drude part to Dd. ion: K M doubles of work
   space; peak[m]: running maximum of the density of point m. */
KERNEL void UF(uf_sp_plasma_scan)(G const real* I, G const real* W, int n, int M, int K, G const real* dens, G const real* uj, real dt,
                              real drude, real wt, real k0, real sigma, real umean, int aval, int absorb, real recRate, real recBeta,
                              real rho0, int fres, G cplx* U, int accumulate, G cplx* Dd, G real* ion, G real* peak,
                              int drift, G const real* D, real dcoef, int expo, G const real* refI)
{
    real floorI = RL(1e-6) * refI[0];   /* PlasmaResponse.UnpaidFloor x the peak intensity of the evaluation (uf_sp_maxI) */
    int h = n >> 1;
    long block = (long)M * n;
    for (int m = GID; m < M; m += GSZ) {
        long o = (long)m * n;
        G real* io = ion + (long)m * K;
        real rho = rho0, pk = rho0;
        for (int k = 0; k < K; k++) io[k] = RL(0.0);
#ifdef UF_SINGLE
        real rhoc = RL(0.0);
        G real* ic = ion + (long)M * K + (long)m * K;   /* the compensations of the ion densities */
        for (int k = 0; k < K; k++) ic[k] = RL(0.0);
#endif
        for (int c = 0; c < n; c++) {
            int d = c + h; if (d >= n) d -= n;
            long x = o + d;
            real it = I[x], gen = RL(0.0), loss = RL(0.0), def = RL(0.0);
            for (int k = 0; k < K; k++) {
                real avail = fmax(RL(0.0), dens[k] - io[k]);
                real g = W[k * block + x] * avail;
                gen += g; loss += g * uj[k];
                if (drift && g > RL(0.0)) def += g * D[k * block + x];
#ifdef UF_SINGLE
                if (!expo) { KAHAN(io[k], ic[k], g * dt); if (io[k] > dens[k]) { io[k] = dens[k]; ic[k] = RL(0.0); } }
#else
                if (!expo) io[k] = fmin(dens[k], io[k] + g * dt);
#endif
            }
            real av = aval ? sigma * it / umean * rho : RL(0.0);
            real dre = -drude * rho, dim = RL(0.0), cim = drift ? -def * dcoef : RL(0.0);
            if (absorb) { dim = drude * rho / wt; if (it > RL(0.0) && it >= floorI) cim += loss / it / (RL(2.0) * k0); }
            cplx u = accumulate ? U[x] : C2(RL(0.0), RL(0.0));
            if (fres) { Dd[x] = C2(dre, dim); u = C2(u.x, u.y + cim); }
            else u = C2(u.x + dre, u.y + dim + cim);
            U[x] = u;
            if (expo) {   /* as uf_plasma_scan: the exponential step of PlasmaRates.Exponential */
                if (c + 1 < n) {
                    int dn = d + 1; if (dn >= n) dn -= n;
                    long xn = o + dn;
                    real dion = RL(0.0);
                    for (int k = 0; k < K; k++) {
                        real left = fmax(RL(0.0), dens[k] - io[k]);
                        real nx = dens[k] - left * exp(-RL(0.5) * (W[k * block + x] + W[k * block + xn]) * dt);
                        dion += nx - io[k]; io[k] = fmin(dens[k], nx);
                    }
                    real a = RL(0.5) * (UF(uf_av0)(aval, sigma, it, umean) + UF(uf_av0)(aval, sigma, I[xn], umean)) - recRate, xx = a * dt;
                    real e = exp(xx);
#ifdef UF_SINGLE
                    real big = fabs(xx) < RL(1e-8) ? dt : expm1(xx) / a;
#else
                    real big = fabs(xx) < 1e-8 ? dt : (e - 1.0) / a;
#endif
                    rho += RL(0.5) * dion;
                    rho = rho * e / (RL(1.0) + recBeta * rho * big);
                    rho = fmax(RL(0.0), rho + RL(0.5) * dion);
                    pk = fmax(pk, rho);
                }
                continue;
            }
            real drho = gen + av - rho * recRate - recBeta * rho * rho;
#ifdef UF_SINGLE
            KAHAN(rho, rhoc, drho * dt);
            if (rho < 0.0f) { rho = 0.0f; rhoc = 0.0f; }
#else
            rho = fmax(0.0, rho + drho * dt);
#endif
            pk = fmax(pk, rho);
        }
        peak[m] = fmax(peak[m], pk);
    }
}

/* frequency-resolved Drude term on a spatial state: P = Dd E (each component; Dd per point and sample, block = M n) */
KERNEL void UF(uf_sp_plasma_dprod)(G const cplx* T, G const cplx* Dd, int block, int len, G cplx* P)
{
    for (int i = GID; i < len; i += GSZ) P[i] = cmul(Dd[i % block], T[i]);
}
#ifndef UF_SINGLE

/* ---------------------------------------------------------------- ensembles of 1-D envelope problems (EnsembleStepper) */
/* B members, component-major: component c, member b, sample i at (c B + b) n + i, so member b = (g / n) mod B. Per-member values
   come from prm: h at prm[b]; the factor f multiplies it (0.5 for half steps). */

KERNEL void uf_ens_exp(G const cplx* L, G const double* prm, double f, G cplx* dst, int len, int n, int B)
{
    for (int i = GID; i < len; i += GSZ) {
        double h = f * prm[(i / n) % B];
        double re = L[i].x * h, im = L[i].y * h;
        double m = re < -700.0 ? 0.0 : exp(re);
        dst[i] = C2(m * cos(im), m * sin(im));
    }
}

KERNEL void uf_ens_axpy(G const cplx* y, G const double* prm, double f, G const cplx* x, G cplx* dst, int len, int n, int B)
{
    for (int i = GID; i < len; i += GSZ) { double s = f * prm[(i / n) % B]; dst[i] = C2(y[i].x + s * x[i].x, y[i].y + s * x[i].y); }
}

KERNEL void uf_ens_axpy_mul(G const cplx* e, G const cplx* y, G const double* prm, G const cplx* x, G cplx* dst, int len, int n, int B)
{
    for (int i = GID; i < len; i += GSZ) { double s = prm[(i / n) % B]; dst[i] = cmul(e[i], C2(y[i].x + s * x[i].x, y[i].y + s * x[i].y)); }
}

KERNEL void uf_ens_rk_beta(G const cplx* hf, G const cplx* aI, G const cplx* k1, G const cplx* k2, G const cplx* k3, G const double* prm,
                           G cplx* beta, int len, int n, int B)
{
    for (int i = GID; i < len; i += GSZ) {
        double c = prm[(i / n) % B] / 6.0;
        cplx s = C2(aI[i].x + c * (k1[i].x + 2.0 * k2[i].x + 2.0 * k3[i].x), aI[i].y + c * (k1[i].y + 2.0 * k2[i].y + 2.0 * k3[i].y));
        beta[i] = cmul(hf[i], s);
    }
}

KERNEL void uf_ens_rk_final(G const cplx* beta, G const cplx* k4, G const double* prm, G cplx* a, int len, int n, int B)
{
    for (int i = GID; i < len; i += GSZ) { double c = prm[(i / n) % B] / 6.0; a[i] = C2(beta[i].x + c * k4[i].x, beta[i].y + c * k4[i].y); }
}

/* per member b (one group at a time): sum |a4 - a3|^2 -> out[o + b], |a4|^2 -> out[o + B + b] over its comp rows */
KERNEL void uf_ens_rk_err(G const cplx* beta, G const cplx* a4, G const cplx* k4, G const cplx* k5, G const double* prm,
                          int n, int B, int comp, G double* out, int o)
{
    LOC double sa[256];
    LOC double sb[256];
    for (int b = GRP; b < B; b += NGRP) {
        double na = 0.0, nb = 0.0, c = prm[b] / 30.0;
        for (int cc = 0; cc < comp; cc++)
            for (int i = LID; i < n; i += LSZ) {
                int g = (cc * B + b) * n + i;
                double dx = a4[g].x - (beta[g].x + c * (2.0 * k4[g].x + 3.0 * k5[g].x));
                double dy = a4[g].y - (beta[g].y + c * (2.0 * k4[g].y + 3.0 * k5[g].y));
                na += dx * dx + dy * dy;
                nb += cabs2(a4[g]);
            }
        sa[LID] = na; sb[LID] = nb;
        SYNC();
        for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) { sa[LID] += sa[LID + s]; sb[LID] += sb[LID + s]; } SYNC(); }
        if (LID == 0) { out[o + b] = sa[0]; out[o + B + b] = sb[0]; }
        SYNC();
    }
}

/* accepted members (mask prm[mo + b] != 0): a = a4, kN = k5 */
KERNEL void uf_ens_select(G cplx* a, G const cplx* a4, G cplx* kN, G const cplx* k5, G const double* prm, int mo, int len, int n, int B)
{
    for (int i = GID; i < len; i += GSZ) if (prm[mo + (i / n) % B] != 0.0) { a[i] = a4[i]; kN[i] = k5[i]; }
}

/* Kerr + Raman + orientational rate of every member (as uf_env_kerr); intensities times the member's 1 / Aeff = prm[ia + b],
   coherent coupling cc = prm[ic + b]; per-member constants k0, n2, fR at mc[b], mc[B + b], mc[2 B + b]. C (Raman, from
   uf_sp_raman_in: |A|^2 not divided by Aeff) and Q (orientational, uf_rot_in with invA 1) are scaled by 1 / Aeff here. */
KERNEL void uf_ens_kerr(G const cplx* T, G const cplx* C, G const cplx* Q, int n, int B, int scalar, int raman, int rot, int m,
                        G const double* prm, int ia, int ic, G const double* mc, double dt, G cplx* R, G double* P, G double* D)
{
    int block = B * n, h = n >> 1;
    for (int g = GID; g < block; g += GSZ) {
        int b = g / n, i = g - b * n;
        double invA = prm[ia + b], k0 = mc[b], n2 = mc[B + b], fR = mc[2 * B + b], cc = prm[ic + b];
        cplx ax = T[g];
        cplx ay = scalar ? C2(0.0, 0.0) : T[block + g];
        double ix = cabs2(ax) * invA, iy = cabs2(ay) * invA;
        double rx = 0.0, ry = 0.0, rxy = 0.0;
        if (raman == 1) { rx = fR * (C[g].x * invA) * dt; ry = rx; }
        else if (raman == 2) {
            double iso = (C[g].x - C[block + g].x) * invA * dt;
            rx = fR * (iso + C[2 * block + g].x * invA * dt);
            ry = fR * (iso + C[3 * block + g].x * invA * dt);
            rxy = C[4 * block + g].x * invA * dt;
        }
        double dnx = n2 * ((1.0 - fR) * (ix + 2.0 / 3.0 * iy) + rx);
        double dny = n2 * ((1.0 - fR) * (iy + 2.0 / 3.0 * ix) + ry);
        double qxy = 0.0;
        if (rot != 0) {
            int c = i + h; if (c >= n) c -= n;
            int q = b * m + c, total = B * m;
            dnx += Q[q].x * invA;
            if (rot == 2) { dny += Q[total + q].x * invA; qxy = Q[2 * total + q].x * invA; }
        }
        cplx nx = cimul(ax, k0 * dnx);
        cplx ny = C2(0.0, 0.0);
        if (!scalar) {
            ny = cimul(ay, k0 * dny);
            if (cc != 0.0) {
                nx = cadd(nx, cimul(cmul(cmul(ay, ay), cconj(ax)), k0 * cc));
                ny = cadd(ny, cimul(cmul(cmul(ax, ax), cconj(ay)), k0 * cc));
            }
            if (rot == 2) { nx = cadd(nx, cimul(ay, k0 * qxy)); ny = cadd(ny, cimul(ax, k0 * qxy)); }
            if (raman == 2) { double d = n2 * fR * rxy; nx = cadd(nx, cimul(ay, k0 * d)); ny = cadd(ny, cimul(ax, k0 * d)); }
            R[block + g] = ny;
        }
        R[g] = nx;
        double p = cabs2(ax) + cabs2(ay);
        cplx s = cmul(cconj(ax), nx);
        if (!scalar) s = cadd(s, cmul(cconj(ay), ny));
        P[g] = p;
        D[g] = p > 0.0 ? fabs(s.y / (k0 * p)) : 0.0;
    }
}

/* per member: k0 x max of D over samples with P >= 1e-6 max P (PeakIndexChange) -> out[o + b] */
KERNEL void uf_ens_peak(G const double* P, G const double* D, int n, int B, G const double* mc, G double* out, int o)
{
    LOC double sm[256];
    for (int b = GRP; b < B; b += NGRP) {
        double pm = 0.0;
        for (int i = LID; i < n; i += LSZ) pm = fmax(pm, P[b * n + i]);
        sm[LID] = pm;
        SYNC();
        for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) sm[LID] = fmax(sm[LID], sm[LID + s]); SYNC(); }
        double pmax = sm[0];
        SYNC();
        double best = 0.0, thr = 1e-6 * pmax;
        if (pmax > 0.0) for (int i = LID; i < n; i += LSZ) if (P[b * n + i] >= thr) best = fmax(best, D[b * n + i]);
        sm[LID] = best;
        SYNC();
        for (int s = LSZ / 2; s > 0; s >>= 1) { if (LID < s) sm[LID] = fmax(sm[LID], sm[LID + s]); SYNC(); }
        if (LID == 0) out[o + b] = mc[b] * sm[0];
        SYNC();
    }
}

/* ---------------------------------------------------------------- mixed precision (compute.precision = mixed): conversions between the double state and the
   single-precision operator, which runs the kernels of the single-precision program (names ending in _f32) */

KERNEL void uf_d2f(G const cplx* a, G cplxf* b, int len)
{
    for (int i = GID; i < len; i += GSZ) b[i] = F2((float)a[i].x, (float)a[i].y);
}

KERNEL void uf_f2d(G const cplxf* a, G cplx* b, int len)
{
    for (int i = GID; i < len; i += GSZ) b[i] = C2((double)a[i].x, (double)a[i].y);
}

#endif
";
    }
}
