// FieldDeviceSpec.cs -- what a device back-end needs to evaluate a carrier-resolved FieldProblem (scalar form) itself, with the
// same arithmetic as FieldProblem.Nonlinear: the analytic signal a(t) from the state with AnalyticWeight, the Kerr, Raman,
// orientational, user and chi(2) index changes, the product i (dn_re + i dn_im) e(t), and the spectral factor RateFactor.
//
// Classes: FieldDeviceSpec (built by FieldProblem.DeviceSpec(); FieldProblem.DeviceUnsupportedReason says why there is none)
//          FieldHostResponses.Evaluate(aRe, aIm, z, aeff, dnRe, dnIm, termRe, termIm): the plasma on the host
using System;
using System.Numerics;

namespace UltrafastEngine.Physics
{
    /// <summary>A carrier-resolved (real-field, one component) problem in the form a device evaluates it (arrays in the engine's
    /// centred frequency / time order).</summary>
    public sealed class FieldDeviceSpec
    {
        /// <summary>Field samples.</summary>
        public int N;
        /// <summary>Time step (s), element length (m), the envelope's report frequency (self-steepening and responses, rad/s) and the
        /// index at the carrier.</summary>
        public double DTime, LengthM, Omega0, N0;
        /// <summary>The linear rate per bin (1/m).</summary>
        public Complex[] LinearRate;
        /// <summary>Time of the field grid (s).</summary>
        public double[] Time;
        public double TArrivalAtStart, ElementCarrierGroupDelay;
        /// <summary>Effective area A_eff(z) (m^2).</summary>
        public Func<double, double> AreaAt;
        /// <summary>Weight of the state that gives the analytic spectrum: 0 at negative frequencies, w at DC, 2 w above (w: the
        /// area or n2-spectrum weight, else 1).</summary>
        public double[] AnalyticWeight;
        /// <summary>Real factor of the transformed product: (steepening frequency / c) times the output weights on the propagated
        /// bins, 0 at omega &lt;= 0 and above the dealiasing cut.</summary>
        public double[] RateFactor;
        /// <summary>True when the built-in Kerr term is present.</summary>
        public bool Kerr;
        /// <summary>n2 (m^2/W), Raman fraction, n4 (m^4/W^2), n6 (m^6/W^3) and the saturation intensity (W/m^2; NaN: none).</summary>
        public double N2, RamanFraction, N4, N6, KerrSaturationIntensityWPerM2;
        /// <summary>Raman kernel on the field grid (centred), or null.</summary>
        public Complex[] RamanKernelFreq;
        /// <summary>Spectrum of the zero-padded orientational kernel (natural order), or null.</summary>
        public Complex[] RotationalKernelFreq;
        /// <summary>The extra time-domain responses other than chi(2) as C source, or null.</summary>
        public DeviceResponseCode Responses;
        /// <summary>(z, A_eff) -> the chi(2) index change per unit of e(t) (dn = this x e), or null without a chi(2) response.</summary>
        public Func<double, double, double> Chi2Coefficient;
        /// <summary>True with a THz split (a low-frequency drive): single precision refuses it.</summary>
        public bool LowFrequency;
        /// <summary>The checks of the CPU's first evaluation (n2-spectrum sign), or null.</summary>
        public Action<Complex[]> CheckInitialState;
        /// <summary>The largest e(t)^2 / A_eff(0) of a state (W/m^2), for the single-precision scaling of I^2 and I^3.</summary>
        public Func<Complex[], double> EntryPeakInstantIntensity;
        /// <summary>The plasma, evaluated on the host from the device's a(t) with the CPU's own code, or null without one.</summary>
        public FieldHostResponses Host;
    }

    /// <summary>The photo-ionisation and plasma responses of a carrier-resolved element, evaluated on the host from the analytic
    /// signal a(t) a device computed: the call FieldProblem.Nonlinear makes, so every plasma option (and the reports: peak density,
    /// losses, warnings) is the CPU's. The device adds the index change and does the spectral Drude term.</summary>
    public sealed class FieldHostResponses
    {
        private readonly Func<double[], double[], double, double, double[], double[], double[][], double[][], double> _evaluate;

        internal FieldHostResponses(Complex[][] termFactors,
            Func<double[], double[], double, double, double[], double[], double[][], double[][], double> evaluate)
        {
            TermFactors = termFactors; _evaluate = evaluate;
        }

        /// <summary>Spectral factor i (omega / c) R(omega) of each frequency-resolved term, with the output weights (centred order,
        /// zero on the bins the term does not act on). Empty when the Drude index is taken at the carrier.</summary>
        public Complex[][] TermFactors { get; }

        /// <summary>From a(t) (<paramref name="aRe"/>, <paramref name="aIm"/>, centred time order) at z with area <paramref name="aeff"/>:
        /// fills the index change (dnRe, dnIm) and the term arrays; returns the largest |Delta n| of the terms.</summary>
        public double Evaluate(double[] aRe, double[] aIm, double z, double aeff, double[] dnRe, double[] dnIm, double[][] termRe, double[][] termIm)
            => _evaluate(aRe, aIm, z, aeff, dnRe, dnIm, termRe, termIm);
    }
}
