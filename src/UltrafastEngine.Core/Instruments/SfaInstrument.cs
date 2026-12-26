// SfaInstrument.cs -- the "sfaSpectrum" instrument: single-atom high-harmonic spectrum of the pulse at its location, computed in
// the strong-field approximation (Physics/Sfa.cs). A post-processor: it never changes the pulse and gives no phase matching.
//
// Main classes and key signatures:
//   SfaInstrument : IInstrument          Measure(InstrumentContext, InstrumentOutput)
//   SfaInstrument.RealField(PulseField, double peakIntensityWPerM2, double samplesPerCycle, int maxSamples, out double dtS, out double t0S)
//                                         the real field E(t) = s Re{A(t) exp(-i w0 t)} (V/m, x polarisation) on a fine time grid
//
// The envelope A (sqrt(W)) is cropped to its temporal support and upsampled by zero-padding its spectrum (exact for a band-limited
// envelope); the carrier is restored with the absolute time of the run grid, so the carrier-envelope phase is kept. The scale s
// sets the peak of the envelope intensity to "intensityScaleWPerM2" (n = 1): E_peak = sqrt(2 I / (c eps0)). A 1-D run has no beam
// area, so the intensity must be given. Harmonic orders, Up, the gate and the wavelength use the true carrier (FrequencyGrid.ReportOmega),
// not the snapped lattice centre. The segment length (hence the padded length) is forced even. Keys: gas or ionisationPotentialEv, intensityScaleWPerM2, gate, maxDelayCycles, depletion
// (ground-state amplitude from the ADK rate of the gas), harmonicsMax, samplesPerCycle, maxSamples.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;

namespace UltrafastEngine.Instruments
{
    /// <summary>"sfaSpectrum" (virtual): single-atom harmonic spectrum |x(w)|^2 w^4 of the pulse in the strong-field approximation.</summary>
    public sealed class SfaInstrument : IInstrument
    {
        public string Kind => "sfaSpectrum";
        private const double Eps0 = 8.8541878128e-12;

        public static double[] RealField(PulseField p, double peakIntensityWPerM2, double samplesPerCycle, int maxSamples, out double dtS, out double t0S)
        {
            var g = p.Grid; var a = p.TemporalAx(); var pw = PulseMetrics.TemporalPower(p);
            var (lo, hi) = PulseMetrics.SupportRange(pw, 1e-7, 4);
            if (((hi - lo + 1) & 1) == 1) { if (hi + 1 < g.N) hi++; else lo--; }   // an even segment (kept so that results are unchanged; the centred transforms are exact for odd lengths too since the ArrayShift fix)
            int m = hi - lo + 1;
            double period = 2 * Math.PI / g.OmegaCenter, target = period / samplesPerCycle;
            int up = Math.Max(1, (int)Math.Ceiling(g.DTime / target - 1e-9));
            long total = (long)m * up;
            if (total > maxSamples)
                throw new ArgumentException($"sfaSpectrum: resolving the carrier needs {total} samples (pulse support {m} samples x {up}), above maxSamples = {maxSamples}. Lower samplesPerCycle, raise maxSamples, or use a shorter pulse.");
            int n = (int)total;
            var seg = new Complex[m]; Array.Copy(a, lo, seg, 0, m);
            var spec = SpectralTransform.TimeToFreq(seg);
            var big = new Complex[n]; int off = n / 2 - m / 2;
            for (int i = 0; i < m; i++) big[i + off] = spec[i];
            SpectralTransform.FreqToTimeInPlace(big);
            dtS = g.DTime / up; double tc = g.Time[lo + m / 2]; t0S = tc - (n / 2) * dtS;
            var e = new double[n];
            for (int i = 0; i < n; i++)
            {
                double t = t0S + i * dtS;
                e[i] = (big[i] * up * Complex.FromPolarCoordinates(1, -g.OmegaCenter * t)).Real;
            }
            double peakEnv = 0; for (int i = 0; i < n; i++) peakEnv = Math.Max(peakEnv, big[i].Magnitude * up);
            double e0 = Math.Sqrt(2 * peakIntensityWPerM2 / (PhysicalConstants.SpeedOfLightMPerS * Eps0));
            double s = peakEnv > 0 ? e0 / peakEnv : 0;
            for (int i = 0; i < n; i++) e[i] *= s;
            return e;
        }

        public void Measure(InstrumentContext ctx, InstrumentOutput o)
        {
            var spec = ctx.Spec; var p = ctx.Pulse; var g = p.Grid;
            Tools.NoteCollapsedField(p, o);
            double intensity = spec.GetDouble("intensityScaleWPerM2", double.NaN);
            if (!(intensity > 0)) throw new ArgumentException("sfaSpectrum: give intensityScaleWPerM2 > 0 (W/m^2), the peak intensity of the pulse at this location; a 1-D run has no beam area to derive it from.");
            string gas = spec.GetString("gas", null); GasData gd = gas != null ? GasData.Get(gas) : null;
            if (gas != null && gd == null) throw new ArgumentException($"sfaSpectrum: gas \"{gas}\" has no ionisation data (known: {string.Join(", ", GasData.Table.Keys.OrderBy(k => k))}).");
            double ip = spec.GetDouble("ionisationPotentialEv", gd != null ? gd.IonizationEv : double.NaN);
            if (!(ip > 0)) throw new ArgumentException("sfaSpectrum: give a gas or ionisationPotentialEv (eV).");
            double w0 = g.ReportOmega, lambda = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / w0;
            double qMax = spec.GetDouble("harmonicsMax", 50);
            var e = RealField(p, intensity, spec.GetDouble("samplesPerCycle", 1024), spec.GetInt("maxSamples", 1 << 21), out double dt, out double t0);
            var opt = new SfaOptions
            {
                CentralWavelengthM = lambda, Gate = spec.GetBool("gate", true), MaxDelayCycles = spec.GetDouble("maxDelayCycles", 3.0), StartTimeS = t0,
            };
            if (spec.GetBool("depletion", false))
            {
                if (gd == null && spec.GetString("gas", null) == null) throw new ArgumentException("sfaSpectrum: depletion needs a gas (its ADK rate).");
                opt.GroundStateAmplitude = SfaDipole.GroundStateAmplitudeFromRate(e, dt, new AdkRate(ip, gd.ZEff, gd.L, 1));
            }
            var r = SfaDipole.Compute(e, dt, ip, opt);
            int nk = 0; while (nk < r.HarmonicOrder.Length && r.HarmonicOrder[nk] <= qMax) nk++;
            o.Add("time_s", r.TimeS, "s", "time of the real-field samples");
            o.Add("field_vpm", e, "V/m", "real driver field (x polarisation) scaled to intensityScaleWPerM2");
            o.Add("dipole_position_m", r.PositionM, "m", "single-atom x(t)");
            o.Add("harmonic_order", r.HarmonicOrder.Take(nk).ToArray(), "", "angular frequency over the carrier's");
            o.Add("emission_spectrum", r.EmissionSpectrum.Take(nk).ToArray(), "m^2/s^2", "|x(w)|^2 w^4 (single atom, proportional to the emitted spectrum)");
            double up = SfaDipole.PonderomotiveEnergyEv(Math.Sqrt(2 * intensity / (PhysicalConstants.SpeedOfLightMPerS * Eps0)), w0);
            Tools.Put(o, "ponderomotiveEnergyEv", up);
            Tools.Put(o, "classicalCutoffOrder", SfaDipole.ClassicalCutoffEv(ip, up) / SfaDipole.HarmonicEnergyEv(1, lambda));
            double cls = SfaDipole.ClassicalCutoffEv(ip, up) / SfaDipole.HarmonicEnergyEv(1, lambda);
            double knee = double.NaN;
            try { knee = SfaDipole.CutoffKnee(r, 13, 0.8 * cls); } catch (ArgumentException) { }
            Tools.Put(o, "cutoffOrder", knee);
            if (double.IsNaN(knee)) o.Notes.Add("cutoffOrder is null: no plateau-and-fall found (a short pulse, a weak field, or a spectrum that ends before the cut-off).");
            if (opt.GroundStateAmplitude != null) Tools.Put(o, "groundStateAmplitudeAtEnd", opt.GroundStateAmplitude[opt.GroundStateAmplitude.Length - 1]);
            o.Values.Set("virtual", true);
        }
    }
}
