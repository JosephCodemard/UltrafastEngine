// SubstrateAnalysis.cs -- a thick substrate between a front stack and a back face (incoherent sum), for `coatings.response`.
//
// What it does: a substrate much thicker than the coherence length does not interfere with itself. The front stack and the back face are
// each solved coherently with the core transfer matrix (ThinFilmFields), and the light that bounces between them is added in intensity.
//
// Main classes
//   SubstrateSlab   Parse(request key "substrateSlab", front stack) and Evaluate(omega, theta, pol) -> SlabPoint (R, T, A and the pieces).
//
// Model. Front stack: reflectance R1, transmittance T1 from outside; R1', T1' from inside the substrate (the reversed stack). Back face: R2, T2
// from inside (a bare face, or the layers of "back" listed from the substrate side, into the medium "medium", default the incident medium).
// One pass through the substrate transmits tau = exp(-alpha d / cos(theta_s)), alpha = 4 pi k / lambda, with k the extinction coefficient of the
// substrate material. Summing the bounces:
//     R = R1 + T1 T1' R2 tau^2 / (1 - R1' R2 tau^2),   T = T1 T2 tau / (1 - R1' R2 tau^2),   A = 1 - R - T.
// The interface coefficients are computed with the substrate's index n only (k = 0): the absorption sits in tau. Valid for k << n.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    public struct SlabPoint
    {
        public double Reflectance, Transmittance, Absorptance;
        public double FrontReflectance, FrontTransmittance, FrontReflectanceFromSubstrate, FrontTransmittanceFromSubstrate;
        public double BackReflectance, BackTransmittance, SinglePassTransmission;
    }

    public sealed class SubstrateSlab
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        public double ThicknessM { get; private set; }
        public List<FilmLayer> BackLayers { get; private set; } = new List<FilmLayer>();
        public Material BackMedium { get; private set; }
        private Stack _front;

        /// <summary>Reads {"thicknessM": 1e-3, "back": {"layers": [...] | "kind": "quarterWave", ..., "medium": "Air"}} (back absent: a bare back face into the incident medium).</summary>
        public static SubstrateSlab Parse(JsonObject o, Stack front)
        {
            var s = new SubstrateSlab { _front = front };
            s.ThicknessM = o.GetRequiredDouble("thicknessM", "substrateSlab");
            if (!(s.ThicknessM > 0)) throw new JsonException("substrateSlab.thicknessM must be > 0 (m).");
            s.BackMedium = front.Incident;
            var back = o.GetObject("back");
            if (back != null)
            {
                if (back.Has("medium")) s.BackMedium = Stack.ResolveMaterial(back["medium"], "substrateSlab.back medium");
                var b = Stack.FromJson(back, "substrateSlab.back");
                s.BackLayers = b.Layers;
            }
            return s;
        }

        private static Material Lossless(Material m) { var c = m.Clone(); c.Attenuation = null; return c; }

        public SlabPoint Evaluate(double wavelengthM, double thetaRad, bool p)
        {
            double w = 2 * Math.PI * C / wavelengthM;
            double xi = StackAnalysis.Xi(_front, w, thetaRad);
            var subN = Lossless(_front.Substrate);
            var f = ThinFilmFields.Solve(_front.Incident, subN, _front.Layers, w, xi, p);
            var rev = _front.Layers.AsEnumerable().Reverse().ToList();
            var fr = ThinFilmFields.Solve(subN, _front.Incident, rev, w, xi, p);
            var bk = ThinFilmFields.Solve(subN, BackMedium, BackLayers, w, xi, p);
            double ns = subN.IndexAt(w);
            double sin2 = xi * xi / (ns * ns);
            double cosS = Math.Sqrt(Math.Max(1e-12, 1 - sin2));
            double k = ThinFilm.ComplexIndex(_front.Substrate, w).Imaginary;
            double tau = Math.Exp(-4 * Math.PI * k / wavelengthM * ThicknessM / cosS);
            double r1 = f.Reflectance, t1 = f.Transmittance, r1p = fr.Reflectance, t1p = fr.Transmittance, r2 = bk.Reflectance, t2 = bk.Transmittance;
            double den = 1 - r1p * r2 * tau * tau;
            double R = r1 + t1 * t1p * r2 * tau * tau / den;
            double T = t1 * t2 * tau / den;
            return new SlabPoint { Reflectance = R, Transmittance = T, Absorptance = 1 - R - T, FrontReflectance = r1, FrontTransmittance = t1,
                FrontReflectanceFromSubstrate = r1p, FrontTransmittanceFromSubstrate = t1p, BackReflectance = r2, BackTransmittance = t2, SinglePassTransmission = tau };
        }
    }
}
