// SingleShotDetection.cs -- the non-ideal parts of the single-shot cross-correlator: face reflections, stripe filter, air scatter,
// fibre-array detection (WP S2; used by SingleShotCorrelator.Measure for both of its models).
//
// What it does:
//   Ghost       a pulse that bounces twice between the two faces of the crystal (or of a window in the beam) follows the main pulse by
//               Td = 2 n_g L / (c cos a), n_g the group index, a the angle to the face normal, with the AMPLITUDE r^2 = R (R the
//               intensity reflectance of one face) and so the INTENSITY R^2. Uncoated faces: Fresnel R = ((n - 1) / (n + 1))^2 at normal
//               incidence. A ghost of the sampling pulse delays the gate and shows up as a PRE-pulse (delay -Td) of relative height R_S^2;
//               a ghost of the pulse under test is a post-pulse at +Td of height R_T^2. The ghost enters as a field (envelope delayed, carrier
//               phase ignored: Td is far longer than the pulse, so the two do not interfere).
//   Stripe      a neutral-density stripe of width w and transmission T across the camera, exact pixel overlap at its edges.
//   Scatter     a fraction f of the signal energy scatters in the air on the way to the camera and lights every pixel evenly:
//               floor = f * (sum of the pixel values) / points.
//   Fibres      a linear array of M fibres (pitch p, core diameter d) takes the signal in place of the camera: each fibre integrates the
//               pixel values over its core (exact overlap with the pixels), so its delay resolution is d * slope.
//
// Main signatures:
//   SingleShotDetection.Ghost(field, dt, delayS, amplitude)       field + amplitude * field(t - delayS)
//   SingleShotDetection.StripeTransmission(points, pixelM, centreM, widthM, transmission)   per pixel mean transmission
//   SingleShotDetection.FibreAverages(values, pixelM, centreM, count, pitchM, coreM)        mean over each fibre core
//   SingleShotDetection.FresnelReflectance(n)
using System;
using System.Numerics;

namespace UltrafastEngine.Instruments
{
    internal static class SingleShotDetection
    {
        /// <summary>Intensity reflectance of an uncoated surface at normal incidence.</summary>
        public static double FresnelReflectance(double n) => (n - 1) * (n - 1) / ((n + 1) * (n + 1));

        /// <summary>field(t) + amplitude * field(t - delayS) on the same grid, by four-point (cubic Lagrange) interpolation of the envelope; zero outside the window.</summary>
        public static Complex[] Ghost(Complex[] field, double dt, double delayS, double amplitude)
        {
            int n = field.Length; var r = new Complex[n];
            double shift = delayS / dt;
            for (int i = 0; i < n; i++)
            {
                double f = i - shift; int i1 = (int)Math.Floor(f); double u = f - i1;
                Complex Get(int j) => j < 0 || j >= n ? Complex.Zero : field[j];
                double wm = -u * (u - 1) * (u - 2) / 6, w0 = (u + 1) * (u - 1) * (u - 2) / 2, w1 = -(u + 1) * u * (u - 2) / 2, w2 = (u + 1) * u * (u - 1) / 6;
                r[i] = field[i] + amplitude * (wm * Get(i1 - 1) + w0 * Get(i1) + w1 * Get(i1 + 1) + w2 * Get(i1 + 2));
            }
            return r;
        }

        /// <summary>Mean transmission of each pixel (pixels of width pixelM centred on 0) for a stripe [centreM - widthM/2, centreM + widthM/2] of transmission T.</summary>
        public static double[] StripeTransmission(int points, double pixelM, double centreM, double widthM, double transmission)
        {
            var t = new double[points]; double lo = centreM - widthM / 2, hi = centreM + widthM / 2;
            for (int k = 0; k < points; k++)
            {
                double a = (k - points / 2.0) * pixelM, b = a + pixelM;
                double cover = Math.Max(0, Math.Min(b, hi) - Math.Max(a, lo)) / pixelM;
                t[k] = 1 - (1 - transmission) * cover;
            }
            return t;
        }

        /// <summary>Mean of the pixel values over each fibre core: fibre j is centred at centreM + (j - (count - 1)/2) pitchM; a core
        /// covers pixels with the exact overlap. Light outside the camera counts as zero.</summary>
        public static double[] FibreAverages(double[] values, double pixelM, double centreM, int count, double pitchM, double coreM, out double[] centres)
        {
            int points = values.Length; var r = new double[count]; centres = new double[count];
            for (int j = 0; j < count; j++)
            {
                double c = centreM + (j - (count - 1) / 2.0) * pitchM; centres[j] = c;
                double lo = c - coreM / 2, hi = c + coreM / 2, sum = 0;
                for (int k = 0; k < points; k++)
                {
                    double a = (k - points / 2.0) * pixelM, b = a + pixelM;
                    double ov = Math.Max(0, Math.Min(b, hi) - Math.Max(a, lo));
                    sum += ov * values[k];
                }
                r[j] = sum / coreM;
            }
            return r;
        }
    }
}
