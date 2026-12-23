// KerrSpectrum.cs -- an n2 that varies across the spectrum (material / element key "n2Spectrum", model category "n2Spectrum";
// docs/reference/nonlinear.md#n2-across-the-spectrum). The spectrum sets the shape only: the propagation uses the ratio n2(omega) / n2(omega0)
// with the element's n2 at the carrier omega0 (Physics/Nonlinear.cs: q = ratio^(1/4) on both sides of the chi(3) group).
// Classes:
//   IKerrSpectrum         double Value(double omega); string Description; bool IsAbsolute (m^2/W, comparable with n2); LitRangeNote
//   TableKerrSpectrum     (wavelengthsM, n2M2PerW): linear in omega, constant beyond the ends
//   ExpressionKerrSpectrum(expr, params): variables lambda (m), omega (rad/s)
//   TwoBandKerrSpectrum   (bandGapEv): Sheik-Bahae two-band dispersion G2(hbar omega / Eg)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Materials
{
    /// <summary>The spectral shape of n2: values at absolute angular frequencies (rad/s), up to one common factor unless
    /// <see cref="IsAbsolute"/>.</summary>
    public interface IKerrSpectrum
    {
        string Description { get; }
        /// <summary>True when <see cref="Value"/> is n2 in m^2/W (a table), so it can be compared with the element's n2.</summary>
        bool IsAbsolute { get; }
        double Value(double omega);
    }

    /// <summary>A table of n2 (m^2/W) against vacuum wavelength: linear in omega between the points, constant beyond the ends.</summary>
    public sealed class TableKerrSpectrum : IKerrSpectrum
    {
        private readonly double[] _w, _n2;
        public TableKerrSpectrum(double[] wavelengthsM, double[] n2)
        {
            if (wavelengthsM == null || n2 == null || wavelengthsM.Length != n2.Length || wavelengthsM.Length < 2)
                throw new ArgumentException("an n2Spectrum table needs wavelengthsM and n2M2PerW of the same length, at least 2");
            if (wavelengthsM.Any(l => !(l > 0) || double.IsInfinity(l)) || n2.Any(v => double.IsNaN(v) || double.IsInfinity(v)))
                throw new ArgumentException("an n2Spectrum table needs positive wavelengths and finite n2 values");
            var order = Enumerable.Range(0, n2.Length).OrderByDescending(i => wavelengthsM[i]).ToArray();
            _w = order.Select(i => 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / wavelengthsM[i]).ToArray();
            _n2 = order.Select(i => n2[i]).ToArray();
            for (int i = 1; i < _w.Length; i++) if (!(_w[i] > _w[i - 1])) throw new ArgumentException("an n2Spectrum table has a wavelength twice");
        }
        public bool IsAbsolute => true;
        /// <summary>The lowest and highest angular frequency of the table (rad/s).</summary>
        public double OmegaMin => _w[0];
        public double OmegaMax => _w[_w.Length - 1];
        public double Value(double omega) => Interpolation.Linear(_w, _n2, omega);
        public string Description => "n2 table (" + _n2.Length.ToString(CultureInfo.InvariantCulture) + " points)";
    }

    /// <summary>n2 from an expression of lambda (m) and omega (rad/s).</summary>
    public sealed class ExpressionKerrSpectrum : IKerrSpectrum
    {
        private readonly CompiledExpression _e;
        public ExpressionKerrSpectrum(string expr, IReadOnlyDictionary<string, double> parameters)
        {
            _e = CompiledExpression.Compile(expr, new[] { "lambda", "omega" }, parameters);
        }
        public bool IsAbsolute => false;
        public double Value(double omega) => _e.EvaluateScalar(new Dictionary<string, double> { { "lambda", 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / omega }, { "omega", omega } });
        public string Description => "n2 expression " + _e.Text;
    }

    /// <summary>The two-band model of the electronic Kerr dispersion of a solid with band gap Eg (Sheik-Bahae, Hagan and Van Stryland,
    /// Phys. Rev. Lett. 65, 96 (1990), eq. 6): n2 proportional to G2(hbar omega / Eg). Refraction only: it adds no two-photon absorption.</summary>
    public sealed class TwoBandKerrSpectrum : IKerrSpectrum
    {
        private const double Hbar = 1.054571817e-34, ElectronChargeC = 1.602176634e-19;
        public double BandGapEv { get; }
        public TwoBandKerrSpectrum(double bandGapEv)
        {
            if (!(bandGapEv > 0) || double.IsInfinity(bandGapEv)) throw new ArgumentException("an n2Spectrum of kind twoBand needs a positive bandGapEv");
            BandGapEv = bandGapEv;
        }
        public bool IsAbsolute => false;
        public double Value(double omega) => G2(Hbar * omega / (BandGapEv * ElectronChargeC));
        public string Description => "two-band n2 dispersion, Eg = " + BandGapEv.ToString("G4", CultureInfo.InvariantCulture) + " eV";

        /// <summary>G2(x) = [-2 + 6x - 3x^2 - x^3 - (3/4) x^4 - (3/4) x^5 + 2 (1 - 2x)^(3/2) theta(1 - 2x)] / (64 x^6). The polynomial cancels
        /// the first six terms of the square root's series, so below x = 0.2 the series is summed from its x^6 term (G2(0) = 7/512).</summary>
        public static double G2(double x)
        {
            x = Math.Abs(x);
            if (x < 0.2)
            {
                // 2 C(3/2, k) (-2 x)^k, k >= 6, over 64 x^6
                double term = 1.0;
                for (int k = 1; k <= 6; k++) term *= (1.5 - (k - 1)) / k * -2.0;
                term *= 2.0 / 64.0;   // the k = 6 coefficient at x^0
                double sum = 0;
                for (int k = 6; k < 80; k++)
                {
                    sum += term;
                    if (Math.Abs(term) < 1e-18 * Math.Abs(sum)) break;
                    term *= (1.5 - k) / (k + 1) * -2.0 * x;
                }
                return sum;
            }
            double x2 = x * x, x3 = x2 * x, root = 1 - 2 * x > 0 ? Math.Pow(1 - 2 * x, 1.5) : 0.0;
            return (-2 + 6 * x - 3 * x2 - x3 - 0.75 * x2 * x2 - 0.75 * x2 * x3 + 2 * root) / (64 * x3 * x3);
        }
    }
}
