// CoatingLayerModulation.cs -- a time-dependent index of coating layers (override rules with "layer" that read t, t_lab, a signal of time or a
// model function with "timeDependent") in the reflection of a mirror or an interface in reflection, as a first-order term on the reflected pulse
// (docs/reference/coatings.md#time-dependent-layers, docs/reference/models.md#layer-overrides).
//
// The transfer matrix (the surface's r(omega)) takes each layer at the reference t = 0, t_lab = 0. The change from it,
//   Delta n_j(t) = [n_j(omega0, t) - n_j(omega0, ref)] + i [k_j(omega0, t) - k_j(omega0, ref)]     (positive imaginary part: absorption, e^{-i omega t})
// enters the first-order reflection formula of a thin film, d r(omega) = i k0^2 / (2 beta0) int d eps E^2 dz, with
//   d eps_j(t) = 2 n_j Delta n_j(t),
// as the polarisation P_j(t) = eps0 d eps_j(t) e_j(t) of the linear internal field e_j(t) = F^-1[S(omega) E(z_j, omega)] at every sample depth z_j
// of the changed layers (the Gauss-Legendre depths of CoatingDepthFields), read out at every frequency with that frequency's field:
//   dA(omega) = (i omega / (2 c n0 cos theta0)) sum_j W_j sum_c s_c E_c(z_j, omega) F[d eps_j e_c,j](omega),   A_out = a + F^-1[dA / r]
// (s_x = +1, s_z = -1 for p light; the Level 1.5 read-out of CoatingCarrierResponse with omega R(omega) = omega). Level 1 (carriers.model "level1")
// uses the carrier standing wave instead of each frequency's field (CoatingDepthFields.InstantaneousLimit). For a change that is constant in time
// the term is d r / r of the static transfer matrix at first order. The work of the induced current on the field,
// (kappa / (n0 c cos theta0)) sum_j W_j sum_c sum_omega Im[e_c,j(omega)^* omega P_c,j(omega)], is split into the part of Im d eps (absorption)
// and the part of Re d eps (energy exchanged with the modulation).
//
// Validity: first order in Delta n (the change of the reflected field is small: the run warns above 5 %); the envelope must resolve the change
// (slower than a tenth of the carrier frequency: the run warns otherwise); Level 1 also needs a change slow against the stack's response time.
// User code (model functions, callback signals) is evaluated once per reflection, vectorised over the layers and the time axis, on the calling
// thread before any parallel loop; the depth sum runs in fixed chunks summed in order (the same result on 1 and on N threads).
//
// Main classes
//   LayerModulationBooking            what one reflection's time-varying part did: AbsorbedJ (Im part), WorkJ (Re part), EnergyChangeJ (before r), Before
//   CoatingLayerModulationResult      the envelope after the term (time domain), absorbed and exchanged energy, first-order size, weak bins
//   static class CoatingLayerModulation
//     const string UserCodeKey                                     provenance key of a layer material whose rules call user code
//     static bool UsesTime(Material m)                             a layer rule of m depends on time (index, exprIm, extinction)
//     static bool[] TimeVaryingLayers(IReadOnlyList<FilmLayer>)     per layer, or null when none
//     static bool CallsUserCode(IReadOnlyList<FilmLayer>)           a layer's index or attenuation runs user code (not cached, evaluated serially)
//     static void Evaluate(Material m, double omega0, double[] t, double[] tLab, double[] dnRe, double[] dnIm)      Delta n, Delta k of one layer
//     static Complex[][] DeltaEpsilon(layers, mask, omega0, t, tLab, double sign)                                  d eps_j(t) per layer (null: unchanged)
//     static CoatingLayerModulationResult Run(CoatingDepthFields f, Complex[] spectrum, double[] omegaAbs, double dtS, Complex[][] dEps, Complex[] spectrumY)
//     static double RelativeRate(Complex[][] dEps, double[] t, double[] power)   largest |d dEps/dt| / |dEps| where the pulse has power (1/s)
//     static void For(bool serial, int from, int to, Action<int> body)          Parallel.For, or a loop on the calling thread for user code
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
    /// <summary>What the time-varying layer index did on one reflection (filled by <see cref="CoatingNonlinearSegment.Run"/>).</summary>
    public sealed class LayerModulationBooking
    {
        /// <summary>True when the term acted (a layer changes in time and its change is not 0).</summary>
        public bool Applied;
        /// <summary>Energy absorbed by the imaginary part of the change, and energy given to the modulation by the real part (J; first order).</summary>
        public double AbsorbedJ, WorkJ;
        /// <summary>Energy of the field before the surface's r(omega) before the term minus after it (J).</summary>
        public double EnergyChangeJ;
        /// <summary>The field just before the term.</summary>
        public PulseField Before;
    }

    /// <summary>The result of <see cref="CoatingLayerModulation.Run"/>.</summary>
    public sealed class CoatingLayerModulationResult
    {
        /// <summary>The envelope after the term, before the stack's linear reflection (time domain); y: the second component (null for x only).</summary>
        public Complex[] Temporal, TemporalY;
        /// <summary>Energy absorbed (Im d eps) and exchanged with the modulation (Re d eps), J, first order.</summary>
        public double AbsorbedJ, WorkJ;
        /// <summary>Largest |change| / largest |a|: the size of the first-order term.</summary>
        public double FirstOrderSize;
        public int WeakBins; public double WeakFraction;
    }

    /// <summary>A time-dependent index of coating layers as a first-order term on the reflected pulse (see the file header).</summary>
    public static class CoatingLayerModulation
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        /// <summary>Provenance key set on a layer material whose rules call user code (Physics/LayerOverrides.cs).</summary>
        public const string UserCodeKey = "layerUserCode";

        private static bool IsLayer(ModifierContext c) => c != null && c.Layer >= 0;

        private static bool IndexUsesTime(Material m) => m?.Index is ModifiedIndex mi && mi.UsesTime && IsLayer(mi.Context);

        private static bool AttenuationUsesTime(IAttenuation a)
        {
            switch (a)
            {
                case ModifiedIndex ai: return ai.ChangesAttenuation && ai.UsesTime && IsLayer(ai.Context);
                case LayerExtinction le: return (IsLayer(le.Context) && le.Modifiers.Any(x => x.UsesTime)) || AttenuationUsesTime(le.Base);
                default: return false;
            }
        }

        /// <summary>True when a layer rule of <paramref name="m"/> depends on time (its index, its k through exprIm, or its extinction).</summary>
        public static bool UsesTime(Material m) => m != null && (IndexUsesTime(m) || AttenuationUsesTime(m.Attenuation));

        /// <summary>The layers whose index changes in time, or null when none does.</summary>
        public static bool[] TimeVaryingLayers(IReadOnlyList<FilmLayer> layers)
        {
            if (layers == null) return null;
            var mask = layers.Select(l => UsesTime(l.Material)).ToArray();
            return mask.Any(x => x) ? mask : null;
        }

        private static bool UserCode(IRefractiveIndex n) => n is ModifiedIndex mi && (mi.Modifiers.Any(x => x.CallsUserCode) || UserCode(mi.Base));
        private static bool UserCode(IAttenuation a) =>
            a is ModifiedIndex mi ? UserCode((IRefractiveIndex)mi) : a is LayerExtinction le ? le.Modifiers.Any(x => x.CallsUserCode) || UserCode(le.Base)
            : a is ModifiedAttenuation ma && (ma.Modifiers.Any(x => x.CallsUserCode) || UserCode(ma.Base));

        /// <summary>True when the index or attenuation of a layer runs user code (a model function, a callback model or signal): the coating's
        /// caches then skip it and its loops over frequencies run on the calling thread.</summary>
        public static bool CallsUserCode(IReadOnlyList<FilmLayer> layers) =>
            layers != null && layers.Any(l => l.Material != null && (l.Material.Provenance.ContainsKey(UserCodeKey) || UserCode(l.Material.Index) || UserCode(l.Material.Attenuation)));

        /// <summary>Parallel.For over [from, to), or a plain loop on the calling thread when <paramref name="serial"/> (user code is never called from
        /// a pool thread).</summary>
        public static void For(bool serial, int from, int to, Action<int> body)
        {
            if (serial) { for (int i = from; i < to; i++) body(i); return; }
            Parallel.For(from, to, Options, body);
        }

        /// <summary>The run's thread limit (compute.threads; Numerics/ParallelismSettings.cs).</summary>
        private static ParallelOptions Options => new ParallelOptions { MaxDegreeOfParallelism = ParallelismSettings.MaxDegreeOfParallelism };

        private static IAttenuation Rebind(IAttenuation a, Func<ModifierContext, ModifierContext> f)
        {
            switch (a)
            {
                case ModifiedIndex mi: return mi.Context != null ? (IAttenuation)mi.WithContext(f(mi.Context)) : a;
                case LayerExtinction le: return new LayerExtinction(Rebind(le.Base, f), le.Modifiers, le.Context != null ? f(le.Context) : null);
                case ModifiedAttenuation ma: return ma.Context != null ? ma.WithContext(f(ma.Context)) : a;
                default: return a;
            }
        }

        /// <summary>Delta n(t) and Delta k(t) of one layer at <paramref name="omega0"/>: the layer's value at the times <paramref name="t"/>,
        /// <paramref name="tLab"/> (s) minus its value at the reference (t = 0, t_lab = 0, as the transfer matrix took it). Runs user code: call it on
        /// the calling thread.</summary>
        public static void Evaluate(Material m, double omega0, double[] t, double[] tLab, double[] dnRe, double[] dnIm)
        {
            int n = t.Length;
            Array.Clear(dnRe, 0, n); Array.Clear(dnIm, 0, n);
            var om = new double[n]; for (int i = 0; i < n; i++) om[i] = omega0;
            var w1 = new[] { omega0 };
            Func<ModifierContext, ModifierContext> timed = c => c.AtTimes(t, tLab);
            if (IndexUsesTime(m))
            {
                var mi = (ModifiedIndex)m.Index;
                var v = new double[n]; mi.WithContext(timed(mi.Context)).Evaluate(om, v);
                var r = new double[1]; mi.Evaluate(w1, r);
                for (int i = 0; i < n; i++) dnRe[i] = v[i] - r[0];
            }
            if (AttenuationUsesTime(m.Attenuation) && omega0 > 0)
            {
                var a = new double[n]; Rebind(m.Attenuation, timed).Evaluate(om, a);
                var r = new double[1]; m.Attenuation.Evaluate(w1, r);
                double s = C / (2 * omega0);   // k = alpha c / (2 omega)
                for (int i = 0; i < n; i++) dnIm[i] = (a[i] - r[0]) * s;
            }
        }

        /// <summary>d eps_j(t) = 2 n_j (Delta n_j + i Delta k_j) times <paramref name="sign"/> of every layer in <paramref name="mask"/> (null for the
        /// others, and for a layer whose change is 0 at every time); n_j is the layer's index at <paramref name="omega0"/>. Runs user code: call it on
        /// the calling thread, before any parallel loop.</summary>
        public static Complex[][] DeltaEpsilon(IReadOnlyList<FilmLayer> layers, bool[] mask, double omega0, double[] t, double[] tLab, double sign = 1)
        {
            int N = t.Length;
            var res = new Complex[layers.Count][];
            var done = new Dictionary<Material, Complex[]>();
            for (int l = 0; l < layers.Count; l++)
            {
                if (mask == null || !mask[l]) continue;
                var m = layers[l].Material;
                if (!done.TryGetValue(m, out var de))
                {
                    var re = new double[N]; var im = new double[N];
                    Evaluate(m, omega0, t, tLab, re, im);
                    double n = m.IndexAt(omega0);
                    de = null;
                    for (int i = 0; i < N; i++)
                        if (re[i] != 0 || im[i] != 0)
                        {
                            de = new Complex[N];
                            for (int k = 0; k < N; k++) de[k] = sign * 2 * n * new Complex(re[k], im[k]);
                            break;
                        }
                    done[m] = de;
                }
                res[l] = de;
            }
            return res;
        }

        /// <summary>Largest relative rate |d dEps/dt| / max |dEps| (1/s) over the samples where the pulse has power above 1e-4 of its peak.</summary>
        public static double RelativeRate(Complex[][] dEps, double[] t, double[] power)
        {
            int n = t.Length; if (n < 3) return 0;
            double pk = power.Max(), dt = t[1] - t[0], rate = 0;
            foreach (var d in dEps)
            {
                if (d == null) continue;
                double amp = 0, r = 0;
                for (int i = 1; i < n - 1; i++)
                {
                    if (!(power[i] > 1e-4 * pk)) continue;
                    amp = Math.Max(amp, d[i].Magnitude);
                    r = Math.Max(r, (d[i + 1] - d[i - 1]).Magnitude / (2 * dt));
                }
                if (amp > 0) rate = Math.Max(rate, r / amp);
            }
            return rate;
        }

        /// <summary>The first-order term of the time-varying layers on one reflection (see the file header). <paramref name="dEps"/>: d eps per stack
        /// layer (from <see cref="DeltaEpsilon"/>, null where unchanged); <paramref name="f"/>: the fields of those layers (their sample depths).
        /// <paramref name="spectrumY"/>: a second component (near-normal incidence: the same stack fields), or null.</summary>
        public static CoatingLayerModulationResult Run(CoatingDepthFields f, Complex[] spectrum, double[] omegaAbs, double dtS, Complex[][] dEps, Complex[] spectrumY = null)
        {
            int N = spectrum.Length, ns = f.Samples, k0 = f.BandFirst;
            var a = SpectralTransform.FreqToTime(spectrum);
            var ay = spectrumY != null ? SpectralTransform.FreqToTime(spectrumY) : null;
            double dt = dtS, et = 0, es = 0;
            for (int t = 0; t < N; t++) et += a[t].Real * a[t].Real + a[t].Imaginary * a[t].Imaginary + (ay == null ? 0 : ay[t].Real * ay[t].Real + ay[t].Imaginary * ay[t].Imaginary);
            for (int k = 0; k < N; k++) es += spectrum[k].Real * spectrum[k].Real + spectrum[k].Imaginary * spectrum[k].Imaginary + (spectrumY == null ? 0 : spectrumY[k].Real * spectrumY[k].Real + spectrumY[k].Imaginary * spectrumY[k].Imaginary);
            // Parseval: int f* g dt = kappa sum_k F_k* G_k
            double kappa = es > 0 ? et * dt / es : 0;
            // fixed chunks of depths, summed in chunk order: the result does not depend on the number of threads (no user code runs here)
            const int chunk = 8;
            int nc = (ns + chunk - 1) / chunk;
            var cA = new Complex[nc][]; var cAy = new Complex[nc][]; var cRe = new double[nc]; var cIm = new double[nc];
            Parallel.For(0, nc, Options, ci =>
            {
                var local = new Complex[N]; var localY = ay != null ? new Complex[N] : null;
                double wRe = 0, wIm = 0;
                var buf = new Complex[N]; var bRe = new Complex[N]; var bIm = new Complex[N];
                for (int j = ci * chunk; j < Math.Min(ns, (ci + 1) * chunk); j++)
                {
                    var de = dEps[f.Layer[j]];
                    if (de == null) continue;
                    double W = f.WeightM[j];
                    var rx = (f.ReadX ?? f.Ex)[j]; var rz = f.IsP ? (f.ReadZ ?? f.Ez)[j] : null;
                    One(local, rx, f.Ex[j], k0, spectrum, de, omegaAbs, W, +1, buf, bRe, bIm, ref wRe, ref wIm);
                    if (f.IsP) One(local, rz, f.Ez[j], k0, spectrum, de, omegaAbs, W, -1, buf, bRe, bIm, ref wRe, ref wIm);
                    if (ay != null)
                    {
                        One(localY, rx, f.Ex[j], k0, spectrumY, de, omegaAbs, W, +1, buf, bRe, bIm, ref wRe, ref wIm);
                        if (f.IsP) One(localY, rz, f.Ez[j], k0, spectrumY, de, omegaAbs, W, -1, buf, bRe, bIm, ref wRe, ref wIm);
                    }
                }
                cA[ci] = local; cAy[ci] = localY; cRe[ci] = wRe; cIm[ci] = wIm;
            });
            var dA = new Complex[N]; var dAy = ay != null ? new Complex[N] : null; double sRe = 0, sIm = 0;
            for (int ci = 0; ci < nc; ci++)
            {
                for (int k = 0; k < N; k++) { dA[k] += cA[ci][k]; if (dAy != null) dAy[k] += cAy[ci][k]; }
                sRe += cRe[ci]; sIm += cIm[ci];
            }
            double pref = 1 / (2 * C * f.N0 * f.Cos0);
            var res = new CoatingLayerModulationResult { WorkJ = 2 * kappa * pref * sRe, AbsorbedJ = 2 * kappa * pref * sIm };
            int weak = 0; double dropped = 0, all = 0;
            res.Temporal = Apply(f, a, dA, pref, ref weak, ref dropped, ref all, out double size);
            res.FirstOrderSize = size;
            if (ay != null) { res.TemporalY = Apply(f, ay, dAy, pref, ref weak, ref dropped, ref all, out double sy); res.FirstOrderSize = Math.Max(size, sy); }
            res.WeakBins = weak; res.WeakFraction = all > 0 ? dropped / all : 0;
            return res;
        }

        /// <summary>local(omega) += W sign E_read(omega) omega F[d eps e](omega) over the band; the work W sum Im[e(omega)^* omega F[x e](omega)] for
        /// x = Re d eps and x = i Im d eps.</summary>
        private static void One(Complex[] local, Complex[] read, Complex[] gen, int k0, Complex[] s, Complex[] de, double[] omegaAbs, double W, double sign,
            Complex[] buf, Complex[] bRe, Complex[] bIm, ref double wRe, ref double wIm)
        {
            int N = s.Length;
            Array.Clear(buf, 0, N);
            for (int i = 0; i < gen.Length; i++) buf[k0 + i] = s[k0 + i] * gen[i];
            var e = SpectralTransform.FreqToTime(buf);
            for (int t = 0; t < N; t++) { bRe[t] = de[t].Real * e[t]; bIm[t] = Complex.ImaginaryOne * de[t].Imaginary * e[t]; }
            var pRe = SpectralTransform.TimeToFreq(bRe); var pIm = SpectralTransform.TimeToFreq(bIm);
            double aRe = 0, aIm = 0;
            for (int i = 0; i < read.Length; i++)
            {
                int k = k0 + i; double w = omegaAbs[k];
                var x = w * (pRe[k] + pIm[k]);
                if (read[i] != Complex.Zero) local[k] += W * sign * read[i] * x;
                var ec = Complex.Conjugate(s[k] * gen[i]);
                aRe += (ec * (w * pRe[k])).Imaginary; aIm += (ec * (w * pIm[k])).Imaginary;
            }
            wRe += W * aRe; wIm += W * aIm;
        }

        /// <summary>A = a + F^-1[i dA / (2 c n0 cos theta0 r)]; bins with |r|^2 below <see cref="CoatingCarrierResponse.WeakReflectance"/> are dropped.</summary>
        private static Complex[] Apply(CoatingDepthFields f, Complex[] a, Complex[] dA, double pref, ref int weak, ref double dropped, ref double all, out double size)
        {
            int N = a.Length;
            var d1 = new Complex[N];
            for (int k = 0; k < N; k++)
            {
                if (dA[k] == Complex.Zero) continue;
                double m2 = dA[k].Real * dA[k].Real + dA[k].Imaginary * dA[k].Imaginary; all += m2;
                var r = f.R[k];
                if (r.Real * r.Real + r.Imaginary * r.Imaginary < CoatingCarrierResponse.WeakReflectance) { weak++; dropped += m2; continue; }
                d1[k] = Complex.ImaginaryOne * pref * dA[k] / r;
            }
            var delta = SpectralTransform.FreqToTime(d1);
            double amax = 0, dmax = 0; foreach (var z in a) amax = Math.Max(amax, z.Magnitude); foreach (var z in delta) dmax = Math.Max(dmax, z.Magnitude);
            size = amax > 0 ? dmax / amax : 0;
            var outT = new Complex[N];
            for (int t = 0; t < N; t++) outT[t] = a[t] + delta[t];
            return outT;
        }
    }
}
