// MeasuredField.cs -- the measuredField element: replaces the beam at a point of the system by a measured (or prescribed) field.
//
// A measured spectrum, a spectral phase (flat, a chirp, a file such as a retrieval result, or the simulated one) and an energy (a
// value or the simulated one) define the field leaving the element; the polarisation follows the arriving beam unless one is given.
// Placed first it is an initial condition; placed anywhere else it restarts the simulation from a measurement at that point.
//
//   class MeasuredFieldElement : IActiveElement
//     static MeasuredFieldElement FromJson(JsonObject spectrum, string phaseMode, JsonObject chirp, JsonObject phaseData,
//         JsonValue polarization, double energyJ, double referenceOmega, double delayS, string baseDirectory, string origin)
//     PulseField Execute(ActiveContext ctx, PulseField p)      builds the new field on the arriving beam's grid
//     PulseField Apply(PulseField p, List<string> notes)       the same without a run (tests, tools)
//     double ChirpGddS2                                        GDD of the chirp phase (the grid planner gives it room)
//     PulseSpec Spectrum; string PhaseMode                     the parsed spectrum (null: keep the simulated amplitude); the phase source
//
// Reference: docs/reference/measured-data.md#measured-field-element.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Engine
{
    /// <summary>
    /// The <c>measuredField</c> element. The field leaving it is, at every frequency bin,
    /// <c>A(omega) = sqrt(S(omega)) exp(i phi(omega)) J(omega)</c>, scaled to the energy:
    /// <list type="bullet">
    /// <item><c>S</c>: the measured spectrum (per unit wavelength in the file, converted to per unit frequency with
    /// <c>S(omega) = S(lambda) lambda^2 / (2 pi c)</c>; cleaned and optionally deconvolved as the input pulse's spectrum), or the
    /// arriving beam's spectrum when no spectrum is given;</item>
    /// <item><c>phi</c>: "simulated" (the arriving beam's phase), "flat", "chirp" (Taylor terms about the carrier, the sign of
    /// <c>pulse.chirp</c>) or "file" (the phase column of the spectrum, or <c>phaseData</c>: a CSV such as a retrieval's
    /// <c>retrieved_spectrum.csv</c>, or inline arrays), plus <c>delayS</c>;</item>
    /// <item><c>J</c>: the arriving beam's Jones vector in that bin (with its phase taken out), or a given polarisation;</item>
    /// <item>energy: <c>energyJ</c>, or the arriving beam's energy.</item>
    /// </list>
    /// With the arriving spectrum, phase and energy kept, the element returns the arriving field unchanged.
    /// </summary>
    public sealed class MeasuredFieldElement : IActiveElement
    {
        /// <summary>The measured spectrum (null: the arriving beam's amplitude is kept).</summary>
        public PulseSpec Spectrum { get; private set; }
        /// <summary>"simulated", "flat", "chirp" or "file".</summary>
        public string PhaseMode { get; private set; }
        public double ChirpGddS2 { get; private set; }
        public double ChirpTodS3 { get; private set; }
        public double ChirpFodS4 { get; private set; }
        /// <summary>Energy of the field leaving the element (J); NaN: the arriving beam's energy.</summary>
        public double EnergyJ { get; private set; } = double.NaN;
        /// <summary>Expansion frequency of the chirp (rad/s); NaN: the grid's carrier.</summary>
        public double ReferenceOmega { get; private set; } = double.NaN;
        public double DelayS { get; private set; }
        /// <summary>Given polarisation; null: the arriving beam's, bin by bin.</summary>
        public JonesVector? Polarization { get; private set; }
        private double[] _phaseOmega, _phaseRad;   // phase data, ascending omega, unwrapped
        private string _phaseSource = "";

        public string Kind => "measuredField";
        public double OutputOmega0 => double.NaN;
        public bool TransverseAware => false;
        public string Description
        {
            get
            {
                var ci = CultureInfo.InvariantCulture;
                string amp = Spectrum == null ? "simulated spectrum" : "measured spectrum (" + Spectrum.Prepared().WavelengthsM.Length + " points)";
                string ph = PhaseMode == "chirp" ? string.Format(ci, "chirp GDD {0:G4} fs^2, TOD {1:G4} fs^3", ChirpGddS2 * 1e30, ChirpTodS3 * 1e45) : PhaseMode == "file" ? "phase from " + _phaseSource : PhaseMode + " phase";
                string en = double.IsNaN(EnergyJ) ? "simulated energy" : string.Format(ci, "{0:G4} J", EnergyJ);
                return "measured field: " + amp + ", " + ph + ", " + en + (Polarization == null ? "" : ", given polarisation");
            }
        }

        /// <summary>Parse the element. <paramref name="spectrum"/>: a pulse-spectrum object (wavelengthsM + intensity [+ phaseRad], or csv) or
        /// null; <paramref name="phaseMode"/>: null picks "chirp" when a chirp is given, else "file" when phase data or a phase column exist,
        /// else "simulated".</summary>
        public static MeasuredFieldElement FromJson(JsonObject spectrum, string phaseMode, JsonObject chirp, JsonObject phaseData, JsonValue polarization,
            double energyJ, double referenceOmega, double delayS, string baseDirectory, string origin)
        {
            var m = new MeasuredFieldElement { EnergyJ = energyJ, ReferenceOmega = referenceOmega, DelayS = delayS };
            if (!double.IsNaN(energyJ) && !(energyJ > 0)) throw new JsonException(origin + ": energyJ must be positive (leave it out to keep the arriving beam's energy).");
            if (spectrum != null)
            {
                var pj = new JsonObject().Set("shape", "spectrum").Set("energyJ", 1.0).Set("spectrum", spectrum);
                m.Spectrum = PulseSpec.FromJson(pj, baseDirectory, origin);
            }
            if (chirp != null)
            {
                m.ChirpGddS2 = chirp.GetDouble("gddS2", chirp.GetDouble("gddFs2", 0) * 1e-30);
                m.ChirpTodS3 = chirp.GetDouble("todS3", chirp.GetDouble("todFs3", 0) * 1e-45);
                m.ChirpFodS4 = chirp.GetDouble("fodS4", chirp.GetDouble("fodFs4", 0) * 1e-60);
            }
            bool specPhase = m.Spectrum?.Prepared()?.PhaseRad != null;
            string mode = (phaseMode ?? (chirp != null ? "chirp" : phaseData != null || specPhase ? "file" : "simulated")).Trim().ToLowerInvariant();
            if (mode != "simulated" && mode != "flat" && mode != "chirp" && mode != "file")
                throw new JsonException(origin + ": phase must be \"simulated\", \"flat\", \"chirp\" or \"file\" (got \"" + phaseMode + "\").");
            if (mode == "chirp" && chirp == null) throw new JsonException(origin + ": phase \"chirp\" needs a chirp object (gddS2, todS3, fodS4 or gddFs2, todFs3, fodFs4).");
            if (mode != "chirp" && chirp != null) throw new JsonException(origin + ": a chirp is given but phase is \"" + mode + "\"; set phase to \"chirp\" or remove the chirp.");
            if (mode != "file" && phaseData != null) throw new JsonException(origin + ": phaseData is given but phase is \"" + mode + "\"; set phase to \"file\" or remove phaseData.");
            m.PhaseMode = mode;
            if (mode == "file")
            {
                double[] wl, ph;
                if (phaseData != null) { ReadPhaseData(phaseData, baseDirectory, origin, out wl, out ph); m._phaseSource = phaseData.Has("csv") ? Path.GetFileName(phaseData.GetString("csv")) : "phaseData"; }
                else if (specPhase) { var pr = m.Spectrum.Prepared(); wl = pr.WavelengthsM; ph = pr.PhaseRad; m._phaseSource = "the spectrum's phase column"; }
                else throw new JsonException(origin + ": phase \"file\" needs phaseData, or a spectrum with a phase column (phaseRad, or a third CSV column).");
                m.SetPhaseData(wl, ph, origin);
            }
            if (polarization != null && !polarization.IsNull && !(polarization.Kind == JsonKind.String && polarization.AsString().Trim().Equals("simulated", StringComparison.OrdinalIgnoreCase)))
                m.Polarization = PulseSpec.ParsePolarization(polarization, origin + ".polarization").Normalized();
            return m;
        }

        /// <summary>Phase data: a CSV (wavelength, intensity, phase as a retrieval writes it; or wavelength, phase) or wavelengthsM / wavelengthsNm + phaseRad.</summary>
        private static void ReadPhaseData(JsonObject d, string baseDirectory, string origin, out double[] wl, out double[] ph)
        {
            if (d.Has("csv"))
            {
                string path = d.GetString("csv");
                if (!Path.IsPathRooted(path) && baseDirectory != null) path = Path.Combine(baseDirectory, path);
                PulseSpec.LoadCsv(path, out wl, out var col2, out var col3, d.GetString("wavelengthUnit", "nm"));
                ph = col3 ?? col2;   // three columns: the retrieval layout; two: wavelength, phase
            }
            else
            {
                wl = d.GetDoubleArray("wavelengthsM") ?? d.GetDoubleArray("wavelengthsNm")?.Select(x => x * 1e-9).ToArray();
                ph = d.GetDoubleArray("phaseRad");
            }
            if (wl == null || ph == null) throw new JsonException(origin + ".phaseData needs a csv, or wavelengthsM (or wavelengthsNm) and phaseRad.");
            if (wl.Length != ph.Length) throw new JsonException(origin + ".phaseData: wavelengths and phaseRad differ in length.");
        }

        /// <summary>Sort the phase data by frequency, drop non-finite rows and repeated frequencies, unwrap.</summary>
        private void SetPhaseData(double[] wl, double[] ph, string origin)
        {
            double c = PhysicalConstants.SpeedOfLightMPerS;
            var rows = Enumerable.Range(0, wl.Length).Where(i => wl[i] > 0 && !double.IsNaN(wl[i]) && !double.IsInfinity(wl[i]) && !double.IsNaN(ph[i]) && !double.IsInfinity(ph[i]))
                .Select(i => (W: 2 * Math.PI * c / wl[i], P: ph[i])).OrderBy(r => r.W).ToList();
            var w = new List<double>(); var p = new List<double>();
            foreach (var r in rows) { if (w.Count > 0 && r.W == w[w.Count - 1]) continue; w.Add(r.W); p.Add(r.P); }
            if (w.Count < 2) throw new JsonException(origin + ": the phase data need at least two rows with a positive wavelength and a finite phase.");
            // wrapped data (every value within +-pi) are unwrapped; data that are already continuous are kept as given, because a steep
            // phase (a large group delay on coarse rows) steps by more than pi between rows and unwrapping would reverse its slope
            bool wrapped = p.All(v => Math.Abs(v) <= Math.PI + 1e-9);
            _phaseOmega = w.ToArray(); _phaseRad = wrapped ? PhaseUnwrap.Unwrap(p.ToArray()) : p.ToArray();
        }

        /// <summary>The phase data on the grid: a natural cubic spline in omega (linear below four rows); outside the data the phase
        /// continues linearly with the group delay of a straight line fitted to the outer tenth of the rows at that end (at least two),
        /// so one noisy edge row does not set the delay of all the light beyond the data.</summary>
        private double[] PhaseFromData(FrequencyGrid g)
        {
            var w = _phaseOmega; var p = _phaseRad; int m = w.Length;
            IInterpolator ip = m >= 4 ? (IInterpolator)new NaturalCubicSpline(w, p) : new LinearInterpolator(w, p);
            int k = Math.Max(2, m / 10);
            double s0 = Slope(w, p, 0, k), s1 = Slope(w, p, m - k, k);
            var r = new double[g.N];
            for (int i = 0; i < g.N; i++)
            {
                double x = g.OmegaAbsolute[i];
                r[i] = x < w[0] ? p[0] + s0 * (x - w[0]) : x > w[m - 1] ? p[m - 1] + s1 * (x - w[m - 1]) : ip.Evaluate(x);
            }
            return r;
        }

        /// <summary>Least-squares slope of rows [from, from + count).</summary>
        private static double Slope(double[] x, double[] y, int from, int count)
        {
            double mx = 0, my = 0; for (int i = from; i < from + count; i++) { mx += x[i]; my += y[i]; }
            mx /= count; my /= count;
            double sxy = 0, sxx = 0; for (int i = from; i < from + count; i++) { sxy += (x[i] - mx) * (y[i] - my); sxx += (x[i] - mx) * (x[i] - mx); }
            return sxx > 0 ? sxy / sxx : 0;
        }

        public PulseField Execute(ActiveContext ctx, PulseField p)
        {
            double eIn = p.TotalEnergyJ();
            var q = Apply(p, ctx.Record.Notes);
            ctx.Energy("measuredField", eIn - q.TotalEnergyJ());
            if (p.Profile != null) ctx.Note("measuredField: the transverse profile is kept as it arrived; only the spectrum, phase and energy are replaced");
            return q;
        }

        /// <summary>The field leaving the element for the arriving field <paramref name="p"/>; notes (spectrum cut off by the grid, light
        /// where the arriving beam had none) go to <paramref name="notes"/>.</summary>
        public PulseField Apply(PulseField p, List<string> notes)
        {
            var g = p.Grid; int n = g.N;
            var ax = p.Ax; var ay = p.Ay;
            // the arriving beam: dominant polarisation (eigenvector of the coherency matrix), its phase phi_in and Jones vector per bin
            double a = 0, d = 0; Complex b = Complex.Zero;
            for (int i = 0; i < n; i++) { a += ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary; d += ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary; b += ax[i] * Complex.Conjugate(ay[i]); }
            var jm = DominantPolarization(a, d, b);
            var simAmp = new double[n]; var simPhase = new double[n];
            for (int i = 0; i < n; i++)
            {
                simAmp[i] = Math.Sqrt(ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary);
                var proj = Complex.Conjugate(jm.Ex) * ax[i] + Complex.Conjugate(jm.Ey) * ay[i];
                // a bin (nearly) orthogonal to the dominant polarisation: its phase is taken from its own larger component, so the
                // Jones vector below carries no phase of its own
                if (proj.Magnitude < 1e-6 * simAmp[i]) proj = ax[i].Magnitude >= ay[i].Magnitude ? ax[i] : ay[i];
                simPhase[i] = proj == Complex.Zero ? 0 : proj.Phase;
            }
            // amplitude
            double[] amp;
            if (Spectrum == null) amp = simAmp;
            else
            {
                PulseField built;
                lock (Spectrum)   // the parsed spectrum belongs to the compiled element; runs sharing it set the carrier in turn
                {
                    Spectrum.CenterWavelengthM = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / g.CarrierOmega;
                    Spectrum.RepRateHz = p.RepRateHz;
                    built = Spectrum.Build(g, false, notes);
                }
                amp = new double[n];
                for (int i = 0; i < n; i++) amp[i] = Math.Sqrt(built.Ax[i].Real * built.Ax[i].Real + built.Ax[i].Imaginary * built.Ax[i].Imaginary + built.Ay[i].Real * built.Ay[i].Real + built.Ay[i].Imaginary * built.Ay[i].Imaginary);
            }
            // phase
            double[] phase;
            // the chirp is expanded about referenceWavelengthM, else the measured spectrum's centroid (as pulse.chirp on a measured
            // spectrum), else the grid's carrier
            double wr = !double.IsNaN(ReferenceOmega) ? ReferenceOmega : Spectrum != null ? SpectrumCentroidOmega() : g.ReportOmega;
            switch (PhaseMode)
            {
                case "simulated": phase = simPhase; break;
                case "flat": phase = new double[n]; break;
                case "chirp":
                    phase = new double[n];
                    for (int i = 0; i < n; i++) { double x = g.OmegaAbsolute[i] - wr; phase[i] = ChirpGddS2 * x * x / 2 + ChirpTodS3 * x * x * x / 6 + ChirpFodS4 * x * x * x * x / 24; }
                    break;
                default: phase = PhaseFromData(g); break;
            }
            if (DelayS != 0) for (int i = 0; i < n; i++) phase[i] += (g.OmegaAbsolute[i] - g.ReportOmega) * DelayS;
            // new field; the Jones vector of each bin is the arriving one with phi_in taken out (or the given polarisation)
            var nx = new Complex[n]; var ny = new Complex[n];
            double newWithoutOld = 0, newTotal = 0, peakSim = simAmp.Max();
            for (int i = 0; i < n; i++)
            {
                if (amp[i] == 0) continue;
                Complex jx, jy;
                if (Polarization.HasValue) { jx = Polarization.Value.Ex; jy = Polarization.Value.Ey; }
                else if (simAmp[i] > 0 && (Spectrum == null || simAmp[i] > 1e-12 * peakSim))   // a noise-level bin's Jones vector is not trusted under a measured spectrum
                {
                    var rot = Complex.FromPolarCoordinates(1 / simAmp[i], -simPhase[i]);
                    jx = ax[i] * rot; jy = ay[i] * rot;
                }
                else { jx = jm.Ex; jy = jm.Ey; }
                if (!Polarization.HasValue && !(simAmp[i] > 1e-12 * peakSim)) newWithoutOld += amp[i] * amp[i];
                newTotal += amp[i] * amp[i];
                var f = Complex.FromPolarCoordinates(amp[i], phase[i]);
                nx[i] = f * jx; ny[i] = f * jy;
            }
            if (!(newTotal > 0)) throw new InvalidOperationException("measuredField: the field has no light on this grid (is the spectrum inside the grid's band, and does the beam arrive?).");
            if (!Polarization.HasValue && newWithoutOld > 1e-6 * newTotal)
                notes?.Add(string.Format(CultureInfo.InvariantCulture, "measuredField: {0:G3} % of the injected spectrum lies where the arriving beam has no light; it takes the arriving beam's dominant polarisation{1}", 100 * newWithoutOld / newTotal, PhaseMode == "simulated" ? " and zero phase" : ""));
            var q = new PulseField(g, nx, ny, p.RepRateHz) { Profile = p.Profile };
            double target = double.IsNaN(EnergyJ) ? p.TotalEnergyJ() : EnergyJ;
            if (!(target > 0)) throw new InvalidOperationException("measuredField: the arriving beam has no energy; give energyJ.");
            double e0 = q.TotalEnergyJ();
            if (Spectrum == null && PhaseMode == "simulated" && !Polarization.HasValue && double.IsNaN(EnergyJ)) return q;   // nothing replaced: no rescaling round-off
            double sc = Math.Sqrt(target / e0);
            for (int i = 0; i < n; i++) { nx[i] *= sc; ny[i] *= sc; }
            return q;
        }

        /// <summary>Angular frequency of the intensity-weighted mean wavelength of the measured spectrum (PulseSpec.ResolveCenterWavelengthM).</summary>
        private double SpectrumCentroidOmega()
        {
            var pr = Spectrum.Prepared(); double num = 0, den = 0;
            for (int i = 0; i < pr.WavelengthsM.Length; i++) { num += pr.WavelengthsM[i] * pr.Intensity[i]; den += pr.Intensity[i]; }
            return 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (num / den);
        }

        /// <summary>Unit eigenvector of the larger eigenvalue of the coherency matrix [[a, b], [b*, d]], its larger component made real positive.</summary>
        internal static JonesVector DominantPolarization(double a, double d, Complex b)
        {
            if (!(a + d > 0)) return JonesVector.LinearX;
            Complex vx, vy;
            if (b.Magnitude <= 1e-15 * (a + d)) { if (a >= d) { vx = 1; vy = 0; } else { vx = 0; vy = 1; } }
            else
            {
                double lam = 0.5 * (a + d) + Math.Sqrt(0.25 * (a - d) * (a - d) + b.Magnitude * b.Magnitude);
                vx = b; vy = lam - a;
            }
            double norm = Math.Sqrt(vx.Magnitude * vx.Magnitude + vy.Magnitude * vy.Magnitude);
            var big = vx.Magnitude >= vy.Magnitude ? vx : vy;
            var rot = Complex.FromPolarCoordinates(1 / norm, -big.Phase);
            return new JonesVector(vx * rot, vy * rot);
        }
    }
}
