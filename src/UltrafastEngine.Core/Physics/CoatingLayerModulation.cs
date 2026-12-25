// CoatingLayerModulation.cs -- a time-dependent index of coating layers (override rules with "layer" that read t, t_lab, a signal of time or a
// model function with "timeDependent") in the reflection of a mirror or an interface in reflection, as a first-order term on the reflected pulse
// (docs/reference/coatings.md#time-dependent-layers, docs/reference/models.md#layer-overrides).
//
// The transfer matrix (the surface's r(omega)) takes each layer at the reference t = 0, t_lab = 0. On a reflection whose pulse arrives at
// t_lab = T_a the change already present at the centre of the window (t = 0, t_lab = T_a) is taken exactly: the spectrum is multiplied by
// r_a(omega) / r(omega), r_a the transfer matrix of the stack frozen at that time (StaticChange), and the first-order term below acts on the
// change from there, with the fields of that stack. A change that is 0 at the arrival keeps the reference stack (and its cached fields). The change
//   Delta N_j(t) = [n_j(omega0, t) - n_j(omega0, ref)] + i [k_j(omega0, t) - k_j(omega0, ref)]     (positive imaginary part: absorption, e^{-i omega t})
// enters the first-order reflection formula of a thin film, d r(omega) = i k0^2 / (2 beta0) int d eps E^2 dz, with the permittivity change about
// the layer's complex index N_j = n_j + i k_j at the reference,
//   d eps_j(t) = (N_j + Delta N_j(t))^2 - N_j^2 = 2 N_j Delta N_j + Delta N_j^2     (EpsilonChange; for an absorbing layer, a metal, the k_j terms dominate),
// as the polarisation P_j(t) = eps0 d eps_j(t) e_j(t) of the linear internal field e_j(t) = F^-1[S(omega) E(z_j, omega)] at every sample depth z_j
// of the changed layers (the Gauss-Legendre depths of CoatingDepthFields), read out at every frequency with that frequency's field:
//   dA(omega) = (i omega / (2 c n0 cos theta0)) sum_j W_j sum_c s_c E_c(z_j, omega) F[d eps_j e_c,j](omega),   A_out = a + F^-1[dA / r]
// (s_x = +1, s_z = -1 for p light; the Level 1.5 read-out of CoatingCarrierResponse with omega R(omega) = omega). Level 1 (carriers.model "level1")
// uses the carrier standing wave instead of each frequency's field (CoatingDepthFields.InstantaneousLimit). For a change that is constant in time
// the term is d r / r of the static transfer matrix at first order. The work of the induced current on the field,
// (kappa / (n0 c cos theta0)) sum_j W_j sum_c sum_omega Im[e_c,j(omega)^* omega P_c,j(omega)], is split into the part of Im d eps (absorption)
// and the part of Re d eps (energy exchanged with the modulation). In a stack with an absorbing layer the change of the field also changes that
// layer's own absorption Im(eps) d|E|^2: TransmittedChange gives the change of the transmitted light by reciprocity (the reversed stack lit from
// the substrate, read at the depths of the change), and the caller books the rest of the term's energy change as absorption.
//
// Validity: first order in the change across the pulse (the change of the reflected field is small: the run warns above 5 %); the envelope must
// resolve the change (slower than a tenth of the carrier frequency: the run warns otherwise); the depth fields are solved on the pulse's band, so
// sidebands of the change beyond it are dropped (OutOfBandFraction: the run warns above 1e-3); Level 1 also needs a change slow against the
// stack's response time. User code (model functions, callback signals) is evaluated once per reflection, vectorised over the layers and the time
// axis, on the calling thread before any parallel loop; the depth sum runs in fixed chunks summed in order (the same result on 1 and on N threads).
//
// Main classes
//   LayerModulationBooking            what one reflection's time-varying part did: AbsorbedJ (Im part), WorkJ (Re part), EnergyChangeJ (before r), Before
//   CoatingLayerModulationResult      the envelope after the term (time domain), absorbed and exchanged energy, first-order size, weak bins
//   static class CoatingLayerModulation
//     const string UserCodeKey                                     provenance key of a layer material whose rules call user code
//     static bool UsesTime(Material m)                             a layer rule of m depends on time (index, exprIm, extinction)
//     static bool[] TimeVaryingLayers(IReadOnlyList<FilmLayer>)     per layer, or null when none
//     static bool CallsUserCode(IReadOnlyList<FilmLayer>)           a layer's index or attenuation runs user code (not cached, evaluated serially)
//     static void Evaluate(Material m, double omega0, double[] t, double[] tLab, double[] dnRe, double[] dnIm, double tLabRef = NaN)
//                                                                  Delta n, Delta k of one layer from the reference (t = 0, t_lab = 0 or tLabRef)
//     static Complex EpsilonChange(Complex n, Complex dn)          (n + dn)^2 - n^2
//     static Complex[][] DeltaEpsilon(layers, mask, omega0, t, tLab, double sign, double tLabRef = 0)       d eps_j(t) per layer (null: unchanged)
//     static double ChangeAt(layers, mask, omega0, double tLab)    largest |Delta N| at t = 0, t_lab (the change present at the arrival)
//     static Material FrozenAt(Material m, double t, double tLab); static List<FilmLayer> FrozenAt(layers, mask, t, tLab)   the static stack of one time
//     static double StaticChange(incident, substrate, from, to, thetaRad, p, omegaAbs, first, last, omegaC, double sign, Complex[] sx, Complex[] sy)
//                                                                  spectrum *= r_to / r_from in place (sign -1: the inverse); returns sum |S|^2 dA
//     static CoatingLayerModulationResult Run(CoatingDepthFields f, Complex[] spectrum, double[] omegaAbs, double dtS, Complex[][] dEps, Complex[] spectrumY)
//     static CoatingLayerModulationResult RunTwoFields(fx, sx, fy, sy, omegaAbs, dtS, dEpsAt)   s and p light at oblique incidence: each with its own fields
//     static double RelativeRate(Complex[][] dEps, double[] t, double[] power)   largest |d dEps/dt| / |dEps| where the pulse has power (1/s)
//     static double OutOfBandFraction(Complex[][] dEps, Complex[] a, int first, int count)   share of F[d eps a] outside the solved band
//     static bool AnyAbsorbingLayer(layers, omega[, omegaAbs, before, after]) (the carrier, or across the lit band); static double TransmittedChange(incident, substrate, layers, thetaRad, p, f, before, after, omegaAbs, dEpsAt)
//                                                                  the change of the transmitted energy (units of sum |S|^2), net of the share r(omega) books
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
        /// <summary>The part of <see cref="AbsorbedJ"/> that went to each population of a layer (label, J): booked as "population LABEL: absorbed".</summary>
        public List<KeyValuePair<string, double>> PopulationAbsorbedJ = new List<KeyValuePair<string, double>>();
        /// <summary>The field just before the term.</summary>
        public PulseField Before;
    }

    /// <summary>The result of <see cref="CoatingLayerModulation.Run(CoatingDepthFields, Complex[], double[], double, Complex[][], Complex[])"/>.</summary>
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
        /// <paramref name="tLab"/> (s) minus its value at the reference: t = 0, t_lab = 0 (as the transfer matrix took it) when
        /// <paramref name="tLabRef"/> is NaN, else t = 0, t_lab = <paramref name="tLabRef"/>. Runs user code: call it on the calling thread.</summary>
        public static void Evaluate(Material m, double omega0, double[] t, double[] tLab, double[] dnRe, double[] dnIm, double tLabRef = double.NaN)
        {
            int n = t.Length;
            Array.Clear(dnRe, 0, n); Array.Clear(dnIm, 0, n);
            var om = new double[n]; for (int i = 0; i < n; i++) om[i] = omega0;
            var w1 = new[] { omega0 };
            bool atRef = !double.IsNaN(tLabRef);
            Func<ModifierContext, ModifierContext> timed = c => c.AtTimes(t, tLab);
            Func<ModifierContext, ModifierContext> reference = c => c.AtTimes(new[] { 0.0 }, new[] { tLabRef });
            if (IndexUsesTime(m))
            {
                var mi = (ModifiedIndex)m.Index;
                var v = new double[n]; mi.WithContext(timed(mi.Context)).Evaluate(om, v);
                var r = new double[1]; (atRef ? mi.WithContext(reference(mi.Context)) : mi).Evaluate(w1, r);
                for (int i = 0; i < n; i++) dnRe[i] = v[i] - r[0];
            }
            if (AttenuationUsesTime(m.Attenuation) && omega0 > 0)
            {
                var a = new double[n]; Rebind(m.Attenuation, timed).Evaluate(om, a);
                var r = new double[1]; (atRef ? Rebind(m.Attenuation, reference) : m.Attenuation).Evaluate(w1, r);
                double s = C / (2 * omega0);   // k = alpha c / (2 omega)
                for (int i = 0; i < n; i++) dnIm[i] = (a[i] - r[0]) * s;
            }
        }

        /// <summary>The permittivity change of a layer of complex index <paramref name="n"/> (n + i k) whose index changes by <paramref name="dn"/>:
        /// (n + dn)^2 - n^2 = 2 n dn + dn^2. Its first-order part 2 (n + i k)(Delta n + i Delta k) carries the base k: for a metal layer the k terms
        /// dominate.</summary>
        public static Complex EpsilonChange(Complex n, Complex dn) => dn * (2 * n + dn);

        /// <summary>d eps_j(t) = (N_j + Delta N_j)^2 - N_j^2 (<see cref="EpsilonChange"/>) times <paramref name="sign"/> of every layer in
        /// <paramref name="mask"/> (null for the others, and for a layer whose change is 0 at every time); N_j = n_j + i k_j is the layer's complex
        /// index at <paramref name="omega0"/> at the reference t = 0, t_lab = <paramref name="tLabRef"/> (0: the transfer matrix's reference), Delta N_j
        /// the change from it. Runs user code: call it on the calling thread, before any parallel loop.</summary>
        public static Complex[][] DeltaEpsilon(IReadOnlyList<FilmLayer> layers, bool[] mask, double omega0, double[] t, double[] tLab, double sign = 1, double tLabRef = 0)
        {
            int N = t.Length;
            var res = new Complex[layers.Count][];
            var done = new Dictionary<Material, Complex[]>();
            double refLab = tLabRef == 0 ? double.NaN : tLabRef;
            for (int l = 0; l < layers.Count; l++)
            {
                if (mask == null || !mask[l]) continue;
                var m = layers[l].Material;
                if (!done.TryGetValue(m, out var de))
                {
                    var re = new double[N]; var im = new double[N];
                    Evaluate(m, omega0, t, tLab, re, im, refLab);
                    de = null;
                    for (int i = 0; i < N; i++)
                        if (re[i] != 0 || im[i] != 0)
                        {
                            var n = ThinFilm.ComplexIndex(tLabRef == 0 ? m : FrozenAt(m, 0, tLabRef), omega0);
                            de = new Complex[N];
                            for (int k = 0; k < N; k++) de[k] = sign * EpsilonChange(n, new Complex(re[k], im[k]));
                            break;
                        }
                    done[m] = de;
                }
                res[l] = de;
            }
            return res;
        }

        /// <summary>The largest |Delta n + i Delta k| at <paramref name="omega0"/> over the layers in <paramref name="mask"/> at t = 0, t_lab =
        /// <paramref name="tLab"/> against the reference t = 0, t_lab = 0: the change already present when the pulse arrives. Runs user code.</summary>
        public static double ChangeAt(IReadOnlyList<FilmLayer> layers, bool[] mask, double omega0, double tLab)
        {
            if (mask == null) return 0;
            double worst = 0; var seen = new HashSet<Material>();
            var t = new[] { 0.0 }; var tl = new[] { tLab }; var re = new double[1]; var im = new double[1];
            for (int l = 0; l < layers.Count; l++)
            {
                if (!mask[l] || !seen.Add(layers[l].Material)) continue;
                Evaluate(layers[l].Material, omega0, t, tl, re, im);
                worst = Math.Max(worst, Math.Sqrt(re[0] * re[0] + im[0] * im[0]));
            }
            return worst;
        }

        /// <summary>The layer material with its time-dependent rules frozen at <paramref name="t"/>, <paramref name="tLab"/> (s): a static material of
        /// that moment for the transfer matrix (every frequency).</summary>
        public static Material FrozenAt(Material m, double t, double tLab)
        {
            Func<ModifierContext, ModifierContext> at = c => c.AtTimes(new[] { t }, new[] { tLab });
            var c2 = m.Clone();
            if (IndexUsesTime(m)) { var mi = (ModifiedIndex)m.Index; c2.Index = mi.WithContext(at(mi.Context)); }
            if (AttenuationUsesTime(m.Attenuation)) c2.Attenuation = Rebind(m.Attenuation, at);
            return c2;
        }

        /// <summary>The layers with those in <paramref name="mask"/> frozen at <paramref name="t"/>, <paramref name="tLab"/> (<see cref="FrozenAt(Material, double, double)"/>).</summary>
        public static List<FilmLayer> FrozenAt(IReadOnlyList<FilmLayer> layers, bool[] mask, double t, double tLab)
        {
            var map = new Dictionary<Material, Material>();
            return layers.Select((l, i) =>
            {
                if (mask == null || !mask[i]) return l;
                if (!map.TryGetValue(l.Material, out var f)) { f = FrozenAt(l.Material, t, tLab); map[l.Material] = f; }
                return new FilmLayer { Material = f, ThicknessM = l.ThicknessM };
            }).ToList();
        }

        /// <summary>
        /// The exact static change of the stack from <paramref name="from"/> to <paramref name="to"/> on the spectrum before r(omega): every bin k in
        /// [<paramref name="first"/>, <paramref name="last"/>] above 0.2 omegaC is multiplied in place by r_to(omega) / r_from(omega) (sign -1: the
        /// inverse), so that r_from applied after it gives r_to; bins where |r_from|^2 is below <see cref="CoatingCarrierResponse.WeakReflectance"/>
        /// keep r_from. Returns, for sign +1, sum_k |S_k|^2 (A_to - A_from |r_to / r_from|^2) (A = 1 - |r|^2 - |t|^2, the absorptance): the absorption
        /// of the changed stack beyond what r_from's term books on the new spectrum, in the units of sum |S|^2. Runs user code serially when a
        /// layer calls it.
        /// </summary>
        public static double StaticChange(Material incident, Material substrate, IReadOnlyList<FilmLayer> from, IReadOnlyList<FilmLayer> to, double thetaRad, bool p,
            double[] omegaAbs, int first, int last, double omegaC, double sign, Complex[] sx, Complex[] sy)
        {
            int nb = last - first + 1;
            var ratio = new Complex[nb]; var dAbs = new double[nb]; var ok = new bool[nb];
            bool serial = CallsUserCode(from) || CallsUserCode(to);
            For(serial, 0, nb, i =>
            {
                double w = omegaAbs[first + i];
                if (!(w > 0.2 * omegaC)) return;
                double xi = incident.IndexAt(w) * Math.Sin(thetaRad);
                PolSolution a, b;
                try { a = ThinFilmFields.Solve(incident, substrate, from, w, xi, p); b = ThinFilmFields.Solve(incident, substrate, to, w, xi, p); }
                catch (ArithmeticException) { return; }
                if (!(a.Reflectance >= CoatingCarrierResponse.WeakReflectance) || double.IsNaN(b.R.Real) || double.IsInfinity(b.R.Real)) return;
                var q = b.R / a.R;
                ratio[i] = sign > 0 ? q : 1 / q; ok[i] = true;
                dAbs[i] = b.Absorptance - a.Absorptance * (q.Real * q.Real + q.Imaginary * q.Imaginary);
            });
            double absorbed = 0;
            for (int i = 0; i < nb; i++)
            {
                if (!ok[i]) continue;
                int k = first + i;
                double e = sx[k].Real * sx[k].Real + sx[k].Imaginary * sx[k].Imaginary + (sy == null ? 0 : sy[k].Real * sy[k].Real + sy[k].Imaginary * sy[k].Imaginary);
                if (sign > 0) absorbed += e * dAbs[i];
                sx[k] *= ratio[i]; if (sy != null) sy[k] *= ratio[i];
            }
            return absorbed;
        }

        /// <summary>The share of the spectrum of d eps_j(t) a(t) (the source of the first-order term) outside the bins [<paramref name="first"/>,
        /// first + <paramref name="count"/>) the depth fields are solved on: those sidebands are dropped. The largest over the changed layers.</summary>
        public static double OutOfBandFraction(Complex[][] dEps, Complex[] a, int first, int count)
        {
            int N = a.Length; double worst = 0;
            var seen = new HashSet<Complex[]>();
            foreach (var de in dEps)
            {
                if (de == null || !seen.Add(de)) continue;
                var x = new Complex[N];
                for (int i = 0; i < N; i++) x[i] = de[i] * a[i];
                var s = SpectralTransform.TimeToFreq(x);
                double all = 0, outside = 0;
                for (int k = 0; k < N; k++)
                {
                    double e = s[k].Real * s[k].Real + s[k].Imaginary * s[k].Imaginary;
                    all += e; if (k < first || k >= first + count) outside += e;
                }
                if (all > 0) worst = Math.Max(worst, outside / all);
            }
            return worst;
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
            => Run(f, spectrum, omegaAbs, dtS, j => dEps[f.Layer[j]], spectrumY);

        /// <summary>As above with d eps given per sample depth (<paramref name="dEpsAt"/>(j): the change at depth sample j, null where none), as a population
        /// that follows the local intensity gives (Physics/CoatingPopulationResponse.cs).</summary>
        public static CoatingLayerModulationResult Run(CoatingDepthFields f, Complex[] spectrum, double[] omegaAbs, double dtS, Func<int, Complex[]> dEpsAt, Complex[] spectrumY)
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
                    var de = dEpsAt(j);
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

        /// <summary>Oblique incidence with s and p light: one component with the fields of its polarisation each. d eps is a scalar and U_s is perpendicular to
        /// U_p, so neither component reads the other and the two terms are those of each alone; the result carries the second in
        /// <see cref="CoatingLayerModulationResult.TemporalY"/> (energies added, sizes the larger).</summary>
        public static CoatingLayerModulationResult RunTwoFields(CoatingDepthFields fx, Complex[] sx, CoatingDepthFields fy, Complex[] sy, double[] omegaAbs, double dtS,
            Func<int, Complex[]> dEpsAt)
        {
            var a = Run(fx, sx, omegaAbs, dtS, dEpsAt, null);
            var b = Run(fy, sy, omegaAbs, dtS, dEpsAt, null);
            double wa = a.WeakFraction, wb = b.WeakFraction;
            a.TemporalY = b.Temporal;
            a.AbsorbedJ += b.AbsorbedJ; a.WorkJ += b.WorkJ;
            a.FirstOrderSize = Math.Max(a.FirstOrderSize, b.FirstOrderSize);
            a.WeakBins += b.WeakBins; a.WeakFraction = Math.Max(wa, wb);
            return a;
        }

        /// <summary>True when a layer of the stack absorbs at <paramref name="omega"/> (Im of its complex index above 0): only then does the change of the field
        /// move the absorption of the static layers, and <see cref="TransmittedChange"/> is needed to split the rest of the energy change.</summary>
        public static bool AnyAbsorbingLayer(IReadOnlyList<FilmLayer> layers, double omega)
        {
            foreach (var l in layers) if (ThinFilm.ComplexIndex(l.Material, omega).Imaginary > 0) return true;
            return false;
        }

        /// <summary>Bins tested by <see cref="AnyAbsorbingLayer(IReadOnlyList{FilmLayer}, double, double[], Complex[], Complex[])"/> across the lit band.</summary>
        public const int AbsorptionTestBins = 65;

        /// <summary>True when a layer absorbs at <paramref name="omega"/> (the carrier) or anywhere in the band where <paramref name="before"/> or
        /// <paramref name="after"/> has light (|S|^2 at least 1e-12 of its largest value): a layer that absorbs only away from the carrier (an absorption
        /// edge inside a broad spectrum) still takes part of the change. Tests the first and last lit bins and up to <see cref="AbsorptionTestBins"/>
        /// evenly spaced between them.</summary>
        public static bool AnyAbsorbingLayer(IReadOnlyList<FilmLayer> layers, double omega, double[] omegaAbs, Complex[] before, Complex[] after)
        {
            if (AnyAbsorbingLayer(layers, omega)) return true;
            if (omegaAbs == null || before == null) return false;
            int n = Math.Min(omegaAbs.Length, before.Length);
            double Power(int k) => before[k].Real * before[k].Real + before[k].Imaginary * before[k].Imaginary
                + (after != null && k < after.Length ? after[k].Real * after[k].Real + after[k].Imaginary * after[k].Imaginary : 0);
            double max = 0; for (int k = 0; k < n; k++) max = Math.Max(max, Power(k));
            if (!(max > 0)) return false;
            int lo = 0, hi = n - 1;
            while (lo < n && Power(lo) < 1e-12 * max) lo++;
            while (hi > lo && Power(hi) < 1e-12 * max) hi--;
            int count = Math.Min(AbsorptionTestBins, hi - lo + 1);
            for (int j = 0; j < count; j++)
            {
                int k = count == 1 ? lo : lo + (int)Math.Round((hi - lo) * (double)j / (count - 1));
                if (omegaAbs[k] > 0 && AnyAbsorbingLayer(layers, omegaAbs[k])) return true;
            }
            return false;
        }

        /// <summary>
        /// The first-order change of the transmitted energy by the time-varying term, minus what the surface's own transmission of the unchanged stack
        /// takes from the changed spectrum (the share booked with r(omega)), in units of sum |S|^2 (times the Parseval factor: J). By Lorentz reciprocity
        /// (as <see cref="CoatingNonlinearity.TransmissionWeights"/>) the polarisation P_c,j(omega) = F[d eps_j e_c,j](omega) changes the tangential
        /// transmitted amplitude by d T(omega) = (i omega s_s^2 / (2 c n_s cos theta_s)) sum_j W_j sum_c E_rev,c(z_j, omega) P_c,j(omega), E_rev the field of
        /// the reversed stack lit from the substrate (heights from the other side, z read with + sign) and s_s = cos theta_s (p) or 1 (s); relative to the
        /// static transmitted amplitude t s0 S, g = d T / (t s0), so the transmitted energy of a bin moves by T0 (|S + g|^2 - |S|^2) (T0 the transmittance).
        /// Returns sum over the band of T0 [(|S + g|^2 - |S|^2) - (|after|^2 - |S|^2)], <paramref name="after"/> the spectrum after the term, before r.
        /// The rest of the term's energy change (what is neither reflected, nor the direct absorption Im d eps |e|^2, nor the work, nor this) is the change
        /// of the static layers' own absorption Im(eps) d|E|^2 through the change of the field. 0 at bins beyond the substrate's critical angle.
        /// </summary>
        public static double TransmittedChange(Material incident, Material substrate, IReadOnlyList<FilmLayer> layers, double thetaRad, bool p, CoatingDepthFields f,
            Complex[] before, Complex[] after, double[] omegaAbs, Func<int, Complex[]> dEpsAt)
        {
            int N = before.Length, ns = f.Samples, k0 = f.BandFirst, nb = f.BandCount, nl = layers.Count;
            var rev = new List<FilmLayer>(layers); rev.Reverse();
            double s0 = p ? Math.Cos(thetaRad) : 1.0;
            var rx = new Complex[ns][]; var rz = p ? new Complex[ns][] : null;
            for (int j = 0; j < ns; j++) { rx[j] = new Complex[nb]; if (p) rz[j] = new Complex[nb]; }
            var fac = new Complex[nb]; var t0 = new double[nb];
            For(CallsUserCode(layers), 0, nb, i =>
            {
                int k = k0 + i; double w = omegaAbs[k];
                if (!(w > 0.2 * f.OmegaC) || f.R[k] == Complex.Zero) return;
                double xi = incident.IndexAt(w) * Math.Sin(thetaRad);
                var nsw = ThinFilm.ComplexIndex(substrate, w); var cs = ThinFilm.CosTheta(nsw, xi); var nsc = nsw * cs;
                if (Math.Abs(nsc.Real) < 1e-9) return;
                PolSolution fw, rv;
                try { fw = ThinFilmFields.Solve(incident, substrate, layers, w, xi, p); rv = ThinFilmFields.Solve(substrate, incident, rev, w, xi, p); }
                catch (ArithmeticException) { return; }
                if (fw.TTangential == Complex.Zero || double.IsNaN(fw.TTangential.Real)) return;
                var ss = p ? cs : Complex.One;
                fac[i] = Complex.ImaginaryOne * w / (2 * C) * ss * ss / (nsc * fw.TTangential * s0);
                t0[i] = fw.Transmittance;
                for (int j = 0; j < ns; j++)
                {
                    var lf = rv.Layers[nl - 1 - f.Layer[j]]; var (b, c) = lf.At(lf.ThicknessM - f.DepthM[j]);
                    rx[j][i] = b; if (p) rz[j][i] = ThinFilmFields.LongitudinalE(c, xi, lf.Nc);
                }
            });
            var g = new Complex[N]; var buf = new Complex[N]; var src = new Complex[N];
            void Add(Complex[] gen, Complex[] read, Complex[] de, double W)
            {
                Array.Clear(buf, 0, N);
                for (int i = 0; i < nb; i++) buf[k0 + i] = before[k0 + i] * gen[i];
                var e = SpectralTransform.FreqToTime(buf);
                for (int t = 0; t < N; t++) src[t] = de[t] * e[t];
                var pw = SpectralTransform.TimeToFreq(src);
                for (int i = 0; i < nb; i++) if (read[i] != Complex.Zero) g[k0 + i] += W * read[i] * pw[k0 + i];
            }
            for (int j = 0; j < ns; j++)
            {
                var de = dEpsAt(j);
                if (de == null) continue;
                Add(f.Ex[j], rx[j], de, f.WeightM[j]);
                if (p) Add(f.Ez[j], rz[j], de, f.WeightM[j]);
            }
            double total = 0;
            for (int i = 0; i < nb; i++)
            {
                if (!(t0[i] > 0)) continue;
                int k = k0 + i; var s = before[k]; var gk = fac[i] * g[k]; var sg = s + gk;
                double s2 = s.Real * s.Real + s.Imaginary * s.Imaginary, a2 = after[k].Real * after[k].Real + after[k].Imaginary * after[k].Imaginary;
                total += t0[i] * ((sg.Real * sg.Real + sg.Imaginary * sg.Imaginary - s2) - (a2 - s2));
            }
            return total;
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
