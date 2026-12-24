// CoatingPopulationResponse.cs -- user populations (rate equations with named states, Physics/UserPopulation.cs) in the layers of a coating, in the
// reflection of a mirror or an interface in reflection at Level 1.5 (docs/reference/coatings.md#populations-in-coating-layers).
//
// One state vector per depth sample of the Level 1.5 depth fields (CoatingDepthFields). The drive of a depth is its local linear intensity
//   I_j(t) = (n_j / n0) (|e_x,j(t)|^2 + |e_z,j(t)|^2 [+ the y component]) / A,      e_j(t) = F^-1[S(omega) E(z_j, omega)]     (A: the beam area)
// as for the free carriers (CoatingCarrierResponse); the states run from the start of the time window at every reflection (the stack does not remember
// the pulse, as a bulk element's populations reset at every pass). The population's index change dn_j(t) + i dk_j(t) (index, indexIm, the absorbed
// power as dk = P / (2 k0 I)) at the carrier of the layer enters the first-order reflection formula of the time-varying layers
// (CoatingLayerModulation.Run: d eps_j(t) = EpsilonChange(n_j, dn + i dk) read out with the weight omega at every frequency, the polarisation
// d eps e_j(t)), so a population that gives a depth-uniform dn(t) is the same as a layer override rule with that dn(t).
// The tally of each population is kept per depth sample (PopulationResponse.KeyByDepth), summed in a fixed order, so 1 and N threads agree bit for bit.
// The layers' own index is the real index n_j of the depth fields (the change of an absorbing layer's complex index is not separated).
//
// Main types
//   sealed class CoatingPopulation                  a population response and the layers it acts in (Layers[l]); Label
//   static class CoatingPopulationResponse
//     static Complex[][] DepthEpsilon(f, spectrum, spectrumY, time, tLab, areaM2, pops, layerStartM, out bool[] anyChange)
//                                                   d eps_j(t) per depth sample (null: no change); runs each population's states per depth
//     static CoatingLayerModulationResult Run(...)  DepthEpsilon followed by the first-order term (CoatingLayerModulation.Run per sample)
//     static double[] LayerStartsM(IList<FilmLayer> layers)   distance of each layer's first side from the incident side (m), so depths have distinct z
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Physics
{
    /// <summary>A population (user rate equations) acting in the layers marked in <see cref="Layers"/> of a coating stack.</summary>
    public sealed class CoatingPopulation
    {
        public PopulationResponse Response;
        public bool[] Layers;
        public string Label => Response.Model.Label;
    }

    public static class CoatingPopulationResponse
    {
        /// <summary>Distance (m) of the incident-side face of each layer from the incident side of the stack.</summary>
        public static double[] LayerStartsM(IList<FilmLayer> layers)
        {
            var z = new double[layers.Count]; double s = 0;
            for (int l = 0; l < layers.Count; l++) { z[l] = s; s += layers[l].ThicknessM; }
            return z;
        }

        /// <summary>d eps_j(t) of every depth sample, from the populations of its layer driven by the sample's local intensity; null for a sample without
        /// change (no population in its layer, or dn = dk = 0 at every time). The populations are evaluated serially on the calling thread (user code
        /// may not be reentrant), in the order of <paramref name="pops"/> and of the depth samples.</summary>
        public static Complex[][] DepthEpsilon(CoatingDepthFields f, Complex[] spectrum, Complex[] spectrumY, double[] time, double[] tLab, double areaM2,
            IList<CoatingPopulation> pops, double[] layerStartM, string elementId, CoatingDepthFields fieldsY = null)
        {
            var fy = fieldsY ?? f;
            int N = spectrum.Length, ns = f.Samples, k0 = f.BandFirst;
            var res = new Complex[ns][];
            var bx = new Complex[N]; var bz = new Complex[N]; var byx = new Complex[N]; var byz = new Complex[N];
            double thickness = f.ThicknessM, wc = f.OmegaC, cosA = f.Cos0 > 0 ? f.Cos0 : 1;
            for (int j = 0; j < ns; j++)
            {
                var here = pops.Where(p => p.Layers[f.Layer[j]]).ToList();
                if (here.Count == 0) continue;
                double n = f.LayerIndex[j], ratio = n / f.N0, W = f.WeightM[j];
                var ex = Field(f.Ex[j], k0, spectrum, bx);
                var ez = f.IsP ? Field(f.Ez[j], k0, spectrum, bz) : null;
                var yx = spectrumY != null ? Field(fy.Ex[j], fy.BandFirst, spectrumY, byx) : null;
                var yz = spectrumY != null && fy.IsP ? Field(fy.Ez[j], fy.BandFirst, spectrumY, byz) : null;
                var I = new double[N];
                for (int t = 0; t < N; t++)
                {
                    double v = ex[t].Real * ex[t].Real + ex[t].Imaginary * ex[t].Imaginary;
                    if (ez != null) v += ez[t].Real * ez[t].Real + ez[t].Imaginary * ez[t].Imaginary;
                    if (yx != null) v += yx[t].Real * yx[t].Real + yx[t].Imaginary * yx[t].Imaginary;
                    if (yz != null) v += yz[t].Real * yz[t].Real + yz[t].Imaginary * yz[t].Imaginary;
                    I[t] = ratio * v / areaM2;
                }
                var dn = new double[N]; var dk = new double[N];
                double z = layerStartM[f.Layer[j]] + f.DepthM[j];
                foreach (var p in here)
                {
                    var ctx = new ResponseContext
                    {
                        T = time, TLab = tLab, TArrival = tLab != null && tLab.Length > 0 ? tLab[0] - time[0] : 0, Intensity = I, InstantIntensity = I, Omega0 = wc, N0 = n,
                        Z = z, ElementLength = thickness, EffectiveAreaM2 = W * areaM2 / cosA, ElementId = elementId, Signals = p.Response.Signals
                    };
                    var h = p.Response.Histories(ctx);
                    for (int t = 0; t < N; t++) { dn[t] += h.Dn[t]; dk[t] += h.Dk[t]; }
                }
                Complex[] de = null;
                var nz = new Complex(n, f.LayerExtinction[j]);   // the complex index of the layer: d eps = (N + dN)^2 - N^2 (a metal: N is mostly imaginary)
                for (int t = 0; t < N; t++)
                {
                    if (dn[t] == 0 && dk[t] == 0) continue;
                    de = de ?? new Complex[N];
                    de[t] = CoatingLayerModulation.EpsilonChange(nz, new Complex(dn[t], dk[t]));
                }
                res[j] = de;
            }
            return res;
        }

        /// <summary>The first-order term of the populations on one reflection: <see cref="DepthEpsilon"/>, then the depth sum of
        /// <see cref="CoatingLayerModulation.Run(CoatingDepthFields, Complex[], double[], double, Func{int, Complex[]}, Complex[])"/>. Null when no depth changes.</summary>
        public static CoatingLayerModulationResult Run(CoatingDepthFields f, Complex[] spectrum, Complex[] spectrumY, double[] omegaAbs, double[] time, double[] tLab, double areaM2,
            IList<CoatingPopulation> pops, double[] layerStartM, string elementId, out Complex[][] dEps, CoatingDepthFields fieldsY = null)
        {
            dEps = DepthEpsilon(f, spectrum, spectrumY, time, tLab, areaM2, pops, layerStartM, elementId, fieldsY);
            if (dEps.All(x => x == null)) return null;
            double dt = time.Length > 1 ? time[1] - time[0] : 0;
            var d = dEps;
            if (fieldsY == null) return CoatingLayerModulation.Run(f, spectrum, omegaAbs, dt, j => d[j], spectrumY);
            return CoatingLayerModulation.RunTwoFields(f, spectrum, fieldsY, spectrumY, omegaAbs, dt, j => d[j]);
        }

        private static Complex[] Field(Complex[] e, int k0, Complex[] s, Complex[] buf)
        {
            Array.Clear(buf, 0, buf.Length);
            for (int i = 0; i < e.Length; i++) buf[k0 + i] = s[k0 + i] * e[i];
            return SpectralTransform.FreqToTime(buf);
        }
    }
}
