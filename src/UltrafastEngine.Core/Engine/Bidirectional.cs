// The "bidirectional" element: forward and backward waves inside a nonlinear medium (nonlinear coupled-mode equations). Two solvers: the
// characteristic grid here (group velocity only, "dispersion": "none") and the split-step boundary-value solver of
// BidirectionalSpectral.cs ("full": the material index at every frequency). Compiled by CompilerBidirectional.cs;
// docs/reference/bidirectional.md.
//
//   class BidirectionalElement : IActiveElement
//       PulseField Execute(ActiveContext ctx, PulseField input)
//   static class CharacteristicGrid
//       Complex[] Evaluate(Complex[] spectrum, FrequencyGrid grid, double dtS, double startS, int count)    band-limited field at any time step
//       Complex[] Project(IReadOnlyList<Complex> samples, FrequencyGrid grid, double dtS, double startS)     samples back onto the grid's bins
//
// Equations (envelopes A_f ~ e^{i(k0 z - w0 t)}, A_b ~ e^{i(-k0 z - w0 t)}, |A|^2 in W):
//   ( d/dz + (1/v) d/dt) A_f = i g (|A_f|^2 + 2 |A_b|^2) A_f + i kappa e^{-2 i delta z} A_b
//   (-d/dz + (1/v) d/dt) A_b = i g (|A_b|^2 + 2 |A_f|^2) A_b + i kappa e^{+2 i delta z} A_f
// The medium is cut into Nz cells of length dz = v dt'. A step moves A_f one cell up and A_b one cell down (exact), sets the values
// entering at the two faces, then applies the Kerr phase and the grating coupling in every cell (Strang: half Kerr, coupling, half Kerr).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;

namespace UltrafastEngine.Engine
{
    /// <summary>A uniform medium (group velocity only, or its full dispersion), instantaneous Kerr, an optional sinusoidal (chirped, apodised) Bragg grating, reflecting end faces
    /// and an optional counter-propagating input pulse. One polarisation (x), one transverse mode.</summary>
    public sealed class BidirectionalElement : IActiveElement
    {
        public const string CpuNote = "the bidirectional element runs on the CPU";
        /// <summary>Round trips after the input window at which the march stops with a warning.</summary>
        public const int MaxRoundTrips = 64;
        /// <summary>Stored energy (relative to the energy that entered) below which the march stops early.</summary>
        private const double StopLevel = 1e-26;

        public Func<double, double> Index;
        public double LengthM;
        /// <summary>Effective area at the entrance (m^2); 0 for a linear element.</summary>
        public double EffectiveAreaM2;
        public double N2;
        public double OutsideIndex = 1;
        /// <summary>Power reflectances of the faces; NaN: Fresnel at the carrier.</summary>
        public double FrontReflectance = double.NaN, BackReflectance = double.NaN;
        /// <summary>The Bragg grating; null: none.</summary>
        public BraggGratingSpec Grating;
        public PulseSpec Counter;
        /// <summary>Time the counter pulse's peak enters the back face, after the main pulse's peak enters the front face (s).</summary>
        public double CounterDelayS;
        public bool ReflectedOutput;
        /// <summary>The dispersive solver ("dispersion": "full"); else group velocity only.</summary>
        public bool Dispersive;
        /// <summary>Nodes of the dispersive solver; 0: chosen from the run.</summary>
        public int ZNodes;
        /// <summary>The index at many frequencies, the index without its narrow lines (null: none) and the outside index, for the
        /// dispersive solver.</summary>
        public Action<double[], double[]> IndexArray;
        public Func<double, double> SmoothIndex, OutsideIndexAt;
        /// <summary>Largest memory of the dispersive solver's planes.</summary>
        private const double MaxBytes = 2.0 * 1024 * 1024 * 1024;

        /// <summary>An upper bound of the memory (bytes) of the time-domain solver: the cell arrays (88 bytes a cell), the sampled input and counter
        /// pulse with their chirp-z work arrays, the two output lists at their largest (end + 2 MaxRoundTrips cells samples, twice that for the
        /// growth of a list) and the chirp-z projection of one of them onto the grid.</summary>
        internal static double MarchBytes(double cells, double inSteps, double lastInput, int n, bool counter)
        {
            double Pow2(double x) => Math.Pow(2, Math.Ceiling(Math.Log(Math.Max(2, x), 2)));
            double cap = lastInput + 2.0 * MaxRoundTrips * cells;
            double input = (counter ? 2 : 1) * (16 * inSteps + 32 * Pow2(n + inSteps));
            return 88 * cells + input + 2 * 2 * 16 * cap + 16 * cap + 32 * Pow2(cap + n) + 16.0 * n;
        }
        /// <summary>Estimate of the dispersive solver's error above which a warning is given.</summary>
        private const double SolverErrorLevel = 1e-4;

        public bool HasGrating => Grating != null;
        public bool IsNonlinear => N2 != 0 && EffectiveAreaM2 > 0;

        public string Kind => "bidirectional";
        public string Description => string.Format(CultureInfo.InvariantCulture, "bidirectional medium, {0:G4} mm{1}{2}{3}, {4} port",
            LengthM * 1e3, IsNonlinear ? ", Kerr" : "", HasGrating ? ", Bragg grating" : "", Counter != null ? ", counter-propagating pulse" : "",
            ReflectedOutput ? "reflected" : "transmitted");
        public double OutputOmega0 => double.NaN;
        public bool TransverseAware => false;

        /// <summary>Group velocity (m/s) at a frequency, from the index by a five-point derivative of n w.</summary>
        public static double GroupVelocity(Func<double, double> n, double w)
        {
            double h = w * 1e-4;
            double K(double x) => n(x) * x;
            double ng = (K(w - 2 * h) - 8 * K(w - h) + 8 * K(w + h) - K(w + 2 * h)) / (12 * h);
            return PhysicalConstants.SpeedOfLightMPerS / ng;
        }

        /// <summary>Group-velocity dispersion beta2 = d^2 k / d w^2 (s^2/m).</summary>
        public static double Beta2(Func<double, double> n, double w)
        {
            double h = w * 1e-3;
            double K(double x) => n(x) * x / PhysicalConstants.SpeedOfLightMPerS;
            return (-K(w - 2 * h) + 16 * K(w - h) - 30 * K(w) + 16 * K(w + h) - K(w + 2 * h)) / (12 * h * h);
        }

        /// <summary>Third-order dispersion beta3 = d^3 k / d w^3 (s^3/m).</summary>
        public static double Beta3(Func<double, double> n, double w)
        {
            double h = w * 3e-3;
            double K(double x) => n(x) * x / PhysicalConstants.SpeedOfLightMPerS;
            return (K(w + 2 * h) - 2 * K(w + h) + 2 * K(w - h) - K(w - 2 * h)) / (2 * h * h * h);
        }

        /// <summary>The counter-propagating pulse on a grid, on the grid's carrier.</summary>
        private PulseField BuildCounter(FrequencyGrid g, List<string> notes)
        {
            double wc = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / Counter.ResolveCenterWavelengthM();
            if (Math.Abs(wc - g.CarrierOmega) > g.DOmega)
                throw new ModelException(string.Format(CultureInfo.InvariantCulture, "counterPulse: its centre wavelength {0:F3} nm differs from the carrier {1:F3} nm of the pulse; the bidirectional element has one carrier for both waves (leave centerWavelengthM out of counterPulse, or give the carrier's)",
                    2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / wc * 1e9, 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / g.CarrierOmega * 1e9));
            return Counter.Build(g, notes);
        }

        /// <summary>Time of the power peak, refined by a parabola through the three samples about it.</summary>
        private static double PeakTime(Complex[] a, double[] t)
        {
            int best = 0; double max = -1;
            for (int i = 0; i < a.Length; i++) { double p = Norm(a[i]); if (p > max) { max = p; best = i; } }
            if (best <= 0 || best >= a.Length - 1) return t[best];
            double l = Norm(a[best - 1]), r = Norm(a[best + 1]), d = l - 2 * max + r;
            return d < 0 ? t[best] + 0.5 * (l - r) / d * (t[1] - t[0]) : t[best];
        }

        private static double Norm(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;

        public PulseField Execute(ActiveContext ctx, PulseField p)
        {
            var ci = CultureInfo.InvariantCulture;
            string id = ctx.Element.Id;
            var g = p.Grid; int n = g.N;
            double eIn = p.TotalEnergyJ();
            if (p.Profile != null)
                throw new ModelException("element '" + id + "': the bidirectional element is a 1-D model, but the pulse carries a transverse profile from an earlier element; remove the transverse model before it.");
            double ey = EnergyNormalization.ComputeEnergyJFromFreqDomain(p.Ay, new Complex[n], g);
            if (ey > 1e-12 * eIn)
                throw new ModelException(string.Format(ci, "element '{0}': the bidirectional element is scalar only (x polarisation), but {1:P3} of the pulse energy is in y; put a polariser before it, or turn the polarisation to x.", id, ey / eIn));

            double w0 = g.ReportOmega, wc = g.OmegaCenter, c0 = PhysicalConstants.SpeedOfLightMPerS;
            var carrierIndex = Dispersive && SmoothIndex != null ? SmoothIndex : Index;
            double index = carrierIndex(w0), v = GroupVelocity(carrierIndex, w0);
            // wavenumber at the envelope's reference frequency; the dispersive solver takes k there exactly, as a bulk element does
            double k0 = Dispersive ? carrierIndex(wc) * wc / c0 : index * w0 / c0 + (wc - w0) / v;
            double gamma = IsNonlinear ? w0 * N2 / (c0 * EffectiveAreaM2) : 0; // vacuum wavenumber: phase n2 I w L / c
            double L = LengthM;

            // grating
            double kappa = 0, delta = 0, maxDetuning = 0;
            BraggProfile profile = null;                                     // chirped or apodised only
            if (HasGrating)
            {
                var shape = new BraggProfile(Grating, Index, w0, L);
                kappa = Grating.IndexModulation * w0 / (2 * c0);             // pi dn / lambda0
                if (Grating.IsUniform) { delta = k0 - Math.PI / shape.CentrePeriodM; maxDetuning = Math.Abs(delta); }
                else
                {
                    profile = shape;
                    kappa = profile.MaxKappa;
                    delta = profile.Detuning(0.5 * L, k0);
                    maxDetuning = profile.MaxAbsDetuning(k0);
                }
                ctx.Record.Values["gratingCouplingPerM"] = kappa;
                ctx.Record.Values["gratingDetuningPerM"] = delta;
            }

            // faces: r is the amplitude reflectance seen from inside; from outside it is -r
            double fresnel = (index - OutsideIndex) / (index + OutsideIndex);
            double rf = double.IsNaN(FrontReflectance) ? fresnel : Math.Sqrt(FrontReflectance);
            double rb = double.IsNaN(BackReflectance) ? fresnel : Math.Sqrt(BackReflectance);
            double tf = Math.Sqrt(1 - rf * rf), tb = Math.Sqrt(1 - rb * rb);

            var input = p.Ax;
            var inputT = p.TemporalAx();
            double inPeak = inputT.Max(z => Norm(z));
            if (Math.Max(Norm(inputT[0]), Norm(inputT[n - 1])) > 1e-8 * inPeak)
                ctx.Result.Warnings.Add("Element '" + id + "': the input pulse does not fall to zero at the edges of the time window, which the bidirectional element needs (it treats the window as the whole input); set a longer grid.windowS.");

            PulseField counter = null;
            double eCtr = 0, shift = 0;
            double ctrPeak = 0;
            if (Counter != null)
            {
                var notes = new List<string>();
                counter = BuildCounter(g, notes);
                foreach (var s in notes) ctx.Note("counterPulse: " + s);
                eCtr = counter.TotalEnergyJ();
                var ct = counter.TemporalAx();
                if (EnergyNormalization.ComputeEnergyJFromFreqDomain(counter.Ay, new Complex[n], g) > 1e-12 * eCtr)
                    throw new ModelException("element '" + id + "': counterPulse must be polarised along x (the bidirectional element is scalar).");
                ctrPeak = ct.Max(z => Norm(z));
                double edge = Math.Max(Norm(counter.Ax[0]), Norm(counter.Ax[n - 1])), top = counter.Ax.Max(z => Norm(z));
                if (edge > 1e-6 * top)
                    ctx.Result.Warnings.Add("Element '" + id + "': the counterPulse spectrum does not fit in the grid's band; use a shorter time step (grid.n or grid.windowS).");
                shift = PeakTime(inputT, g.Time) + CounterDelayS - PeakTime(ct, g.Time);
            }

            // dispersion: left out by the characteristic grid, and it sizes the nodes of the dispersive solver
            double beta2 = Beta2(carrierIndex, w0);
            double fwhm = Results.PulseMetrics.Fwhm(g.Time, Results.PulseMetrics.TransformLimitedPower(p));
            double t0Pulse = fwhm / (2 * Math.Sqrt(Math.Log(2)));
            double ld = t0Pulse * t0Pulse / Math.Abs(beta2);
            if (!Dispersive && ld < 10 * L)
                ctx.Result.Warnings.Add(string.Format(ci, "Element '{0}': the bidirectional element neglects group-velocity dispersion: dispersion length {1:G3} m against {2:G3} m of medium (beta2 = {3:G3} s^2/m, transform-limited half-width {4:G3} s). Use a bulk element where the dispersion matters, or a shorter medium or longer pulse, or set dispersion \"full\".",
                    id, ld, L, beta2, t0Pulse));
            ctx.Record.Values["referenceWavenumberPerM"] = k0;
            ctx.Record.Values["groupVelocityMPerS"] = v;

            Waves waves;
            if (Dispersive)
            {
                var spectral = new SpectralSetup
                {
                    LengthM = L, K0 = k0, Gamma = gamma, Input = input, Grating = HasGrating ? new BraggProfile(Grating, Index, w0, L) : null,
                    UniformGrating = HasGrating && Grating.IsUniform, Cancel = ctx.Cancel, Progress = ctx.Progress,
                };
                // the counter pulse as it arrives at the back face: its spectrum delayed by the shift
                if (Counter != null) spectral.Counter = counter.Ax.Select((c, i) => c * Complex.FromPolarCoordinates(1, g.OmegaOffset[i] * shift)).ToArray();
                double shortest = counter == null ? fwhm : Math.Min(fwhm, Results.PulseMetrics.Fwhm(g.Time, Results.PulseMetrics.TransformLimitedPower(counter)));
                waves = SolveDispersive(ctx, g, spectral, v, k0, rf, rb, beta2, carrierIndex, w0, fwhm, shortest, inPeak, ctrPeak, eIn + eCtr);
            }
            else waves = March(ctx, g, v, k0, kappa, delta, maxDetuning, profile, gamma, rf, rb, input, inputT, counter, shift, inPeak, ctrPeak, eIn + eCtr);

            var zero = new Complex[n];
            var transmitted = p.WithSpectrum(waves.Transmitted, zero);
            var reflected = p.WithSpectrum(waves.Reflected, (Complex[])zero.Clone());
            double eT = transmitted.TotalEnergyJ(), eR = reflected.TotalEnergyJ(), storedJ = waves.StoredJ;

            var main = ReflectedOutput ? reflected : transmitted;
            double other = ReflectedOutput ? eT : eR;
            ctx.Energy((ReflectedOutput ? "transmitted" : "reflected") + " (bidirectional)", other);
            if (Counter != null) ctx.Energy("counter pulse (bidirectional)", -eCtr);
            ctx.Energy("stored in the medium (bidirectional)", storedJ);
            ctx.Energy("numerical (bidirectional)", eIn + eCtr - eT - eR - storedJ);

            ctx.Record.Values["transmittedEnergyJ"] = eT;
            ctx.Record.Values["reflectedEnergyJ"] = eR;
            if (Counter != null) ctx.Record.Values["counterEnergyJ"] = eCtr;
            ctx.Record.Values["frontReflectance"] = rf * rf;
            ctx.Record.Values["backReflectance"] = rb * rb;
            foreach (var kv in waves.Values) ctx.Record.Values[kv.Key] = kv.Value;
            double[] Bins(PulseField q) => q.Ax.Select(z => Norm(z) * g.DTime / n).ToArray();
            ctx.Record.AddArray("angularFrequencyRadPerS", (double[])g.OmegaAbsolute.Clone(), "rad/s", "frequency axis of the port spectra");
            ctx.Record.AddArray("transmittedSpectrum", Bins(transmitted), "J", "energy per frequency bin leaving the back face");
            ctx.Record.AddArray("reflectedSpectrum", Bins(reflected), "J", "energy per frequency bin leaving the front face");
            if (IsNonlinear)
            {
                ctx.Record.BIntegralRad = waves.BIntegralRad;
                ctx.Record.PeakIntensityWPerM2 = waves.PeakPowerW / EffectiveAreaM2;
            }
            if (!ReflectedOutput)
            {
                var own = new DispersionPoint { GroupDelayS = L / v, FrameDelayS = L / v, PhaseUnknown = true };
                if (Dispersive) { own.GddS2 = beta2 * L; own.TodS3 = Beta3(carrierIndex, w0) * L; }
                ctx.Own = own;
            }
            return main;
        }

        /// <summary>The two ports as grid spectra (the transmitted one in the co-moving frame: L / v removed) and what the solver reports.</summary>
        private sealed class Waves
        {
            public Complex[] Transmitted, Reflected;
            public double BIntegralRad, PeakPowerW, StoredJ;
            public readonly List<KeyValuePair<string, double>> Values = new List<KeyValuePair<string, double>>();
            public void Value(string name, double value) => Values.Add(new KeyValuePair<string, double>(name, value));
        }

        /// <summary>The dispersive solver: faces per frequency, the node count, and Richardson extrapolation over two node counts.</summary>
        private Waves SolveDispersive(ActiveContext ctx, FrequencyGrid g, SpectralSetup s, double v, double k0, double rf, double rb, double beta2,
            Func<double, double> carrierIndex, double w0, double fwhm, double shortestFwhm, double inPeak, double ctrPeak, double energyIn)
        {
            var ci = CultureInfo.InvariantCulture;
            string id = ctx.Element.Id;
            int n = g.N; double L = s.LengthM, c0 = PhysicalConstants.SpeedOfLightMPerS;
            var index = new double[n]; IndexArray(g.OmegaAbsolute, index);
            s.D = new double[n]; s.FrameK = new double[n];
            s.Rf = new double[n]; s.Rb = new double[n]; s.Tf = new double[n]; s.Tb = new double[n];
            for (int i = 0; i < n; i++)
            {
                double w = g.OmegaAbsolute[i];
                s.FrameK[i] = g.OmegaOffset[i] / v;
                double d = index[i] * w / c0 - k0;
                s.D[i] = double.IsNaN(d) || double.IsInfinity(d) ? s.FrameK[i] : d;
                double outside = OutsideIndexAt(w), fresnel = (index[i] - outside) / (index[i] + outside);
                if (double.IsNaN(fresnel) || Math.Abs(fresnel) >= 1) fresnel = 0;
                s.Rf[i] = double.IsNaN(FrontReflectance) ? fresnel : rf;
                s.Rb[i] = double.IsNaN(BackReflectance) ? fresnel : rb;
                s.Tf[i] = Math.Sqrt(1 - s.Rf[i] * s.Rf[i]); s.Tb[i] = Math.Sqrt(1 - s.Rb[i] * s.Rb[i]);
            }

            bool kerr = s.Gamma != 0;
            double nodes = ZNodes;
            if (nodes == 0 && kerr)
            {
                double step = double.PositiveInfinity, peak = Math.Max(inPeak, ctrPeak), t0 = fwhm / (2 * Math.Sqrt(Math.Log(2)));
                if (peak > 0) step = Math.Min(step, 1 / (Math.Abs(s.Gamma) * peak) / 40);
                double beta3 = Beta3(carrierIndex, w0);
                if (beta2 != 0) step = Math.Min(step, t0 * t0 / Math.Abs(beta2) / 40);
                if (beta3 != 0) step = Math.Min(step, t0 * t0 * t0 / Math.Abs(beta3) / 40);
                if (rf != 0 || rb != 0 || HasGrating || Counter != null)
                    step = Math.Min(step, v * shortestFwhm / 4);
                if (HasGrating && s.Grating.MaxKappa > 0) step = Math.Min(step, 0.05 / s.Grating.MaxKappa);
                nodes = Math.Max(8, Math.Ceiling(L / step * (1 - 1e-12)));
                nodes += nodes % 2;
            }
            if (nodes == 0) nodes = 1;   // linear: one segment is exact

            double bytes = (nodes + 1) * n * 80 + (s.Grating != null && !s.UniformGrating ? nodes * n * 64 : 0);
            if (bytes > MaxBytes)
                throw new ModelException(string.Format(ci, "element '{0}': the dispersive bidirectional solver needs {1:G3} GiB ({2:G3} nodes of {3} frequencies), above 2 GiB; use a smaller zNodes, a shorter time window or a coarser grid (grid.n), or dispersion \"none\".",
                    id, bytes / (1024.0 * 1024 * 1024), nodes, n));
            int m = (int)nodes;

            SpectralResult Solve(int count)
            {
                var r = SpectralBidirectional.Solve(s, count);
                if (!r.Converged)
                {
                    double pass = Math.Abs(s.Gamma) * Math.Max(inPeak, ctrPeak) * L;
                    string resonance = string.Format(ci, "face reflectances {0:G3} / {1:G3}", rf * rf, rb * rb)
                        + (HasGrating ? string.Format(ci, ", grating kappa L {0:G3}", s.Grating.MaxKappa * L) : "");
                    throw new ModelException(string.Format(ci, "element '{0}': the dispersive bidirectional solver did not converge after {1} iterations (last change {2:G3}): the nonlinear phase is too strong for this resonance (B-integral of one pass {3:G3} rad, {4}). Use dispersion \"none\" (the time-domain solver, exact for strong nonlinear resonances but without dispersion), a lower energy, or weaker reflections.",
                        id, r.Iterations, r.LastChange, pass, resonance));
                }
                return r;
            }

            var coarse = kerr ? Solve(m / 2) : null;
            var fine = Solve(m);
            var waves = new Waves { Transmitted = fine.Transmitted, Reflected = fine.Reflected, BIntegralRad = fine.BIntegralRad, PeakPowerW = fine.PeakPowerW };
            double error = 0;
            if (coarse != null)
            {
                double difference = 0, top = 0;
                Complex[] Extrapolate(Complex[] a, Complex[] b)
                {
                    var delta = new Complex[n];
                    for (int i = 0; i < n; i++) delta[i] = (a[i] - b[i]) / 3;
                    var sum = new Complex[n];
                    for (int i = 0; i < n; i++) sum[i] = a[i] + delta[i];
                    foreach (var z in SpectralTransform.FreqToTime(delta)) difference = Math.Max(difference, Norm(z));
                    foreach (var z in SpectralTransform.FreqToTime(sum)) top = Math.Max(top, Norm(z));
                    return sum;
                }
                waves.Transmitted = Extrapolate(fine.Transmitted, coarse.Transmitted);
                waves.Reflected = Extrapolate(fine.Reflected, coarse.Reflected);
                error = top > 0 ? Math.Sqrt(difference / top) : 0;
                if (error > SolverErrorLevel)
                    ctx.Result.Warnings.Add(string.Format(ci, "Element '{0}': the dispersive solver's error estimate is {1:G3} of the peak output field ({2} nodes); raise zNodes.", id, error, m));
            }

            // the window is periodic: light at its edges has wrapped, or is about to
            double edge = 0;
            foreach (var port in new[] { waves.Transmitted, waves.Reflected })
            {
                var t = SpectralTransform.FreqToTime(port);
                for (int i = 0; i < n / 64; i++) edge += (Norm(t[i]) + Norm(t[n - 1 - i])) * g.DTime;
            }
            if (edge > 1e-9 * energyIn)
                ctx.Result.Warnings.Add(string.Format(ci, "Element '{0}': {1:G3} of the energy is at the edges of the time window in the output pulses; the dispersive solver treats the window as periodic, so light that wraps also meets the other pulses nonlinearly: set a longer grid.windowS.",
                    id, edge / energyIn));
            waves.Value("zNodes", m);
            waves.Value("iterations", fine.Iterations);
            waves.Value("dispersiveSolverError", error);
            return waves;
        }

        /// <summary>The solver without dispersion: forward and backward waves on a characteristic grid with dz = v dt'.</summary>
        private Waves March(ActiveContext ctx, FrequencyGrid g, double v, double k0, double kappa, double delta, double maxDetuning, BraggProfile profile,
            double gamma, double rf, double rb, Complex[] input, Complex[] inputT, PulseField counter, double shift, double inPeak, double ctrPeak, double energyIn)
        {
            var ci = CultureInfo.InvariantCulture;
            string id = ctx.Element.Id;
            int n = g.N; double L = LengthM;
            double tf = Math.Sqrt(1 - rf * rf), tb = Math.Sqrt(1 - rb * rb);
            var backPhase = Complex.FromPolarCoordinates(1, 2 * ((k0 * L) % (2 * Math.PI)));


            // the characteristic grid: dz = v dt', dt' <= the run's time step, fine enough for the grating and the Kerr phase
            double cells = Math.Ceiling(L / (v * g.DTime) * (1 - 1e-12));
            cells = Math.Max(cells, Math.Ceiling(Math.Abs(kappa) * L / 1e-3));
            if (HasGrating) cells = Math.Max(cells, Math.Ceiling(maxDetuning * L / 0.05));
            cells = Math.Max(cells, Math.Ceiling(Math.Abs(gamma) * Math.Max(inPeak, ctrPeak) * L / 0.05));
            cells = Math.Max(1, cells);
            double dzs = L / cells, dt = dzs / v;
            double window = n * g.DTime, tStartGrid = g.Time[0];
            bool hasCounter = counter != null;
            double inSteps = Math.Ceiling(window / dt - 1e-9);
            double lead = shift < 0 ? Math.Ceiling(-shift / dt) : 0;
            double ctrFirst = hasCounter ? Math.Ceiling(shift / dt - 1e-9) + lead : 0;
            double lastInput = lead + Math.Max(inSteps, hasCounter ? ctrFirst - lead + inSteps : 0);
            if (cells * (lastInput + 2 * cells) > 2e10 || lastInput + 2 * MaxRoundTrips * cells > 5e7)
                throw new ModelException(string.Format(ci, "element '{0}': the characteristic grid is too large ({1:G3} cells and at least {2:G3} time steps). Use a longer time step (a smaller grid.n for the same grid.windowS), a shorter medium, or a weaker or less detuned grating.",
                    id, cells, lastInput));
            double marchBytes = MarchBytes(cells, inSteps, lastInput, n, hasCounter);
            if (marchBytes > MaxBytes)
                throw new ModelException(string.Format(ci, "element '{0}': the time-domain bidirectional solver needs {1:G3} GiB ({2:G3} cells, {3:G3} time steps), above 2 GiB; use a shorter counterPulse.delayS, a shorter time window, a longer time step (a smaller grid.n for the same grid.windowS) or a shorter medium.",
                    id, marchBytes / (1024.0 * 1024 * 1024), cells, lastInput + 2.0 * MaxRoundTrips * cells));
            int nz = (int)cells, mIn = (int)inSteps, k = (int)lead, ctr0 = (int)ctrFirst;
            int end = (int)lastInput;

            var aIn = CharacteristicGrid.Evaluate(input, g, dt, tStartGrid, mIn);
            var aCtr = hasCounter ? CharacteristicGrid.Evaluate(counter.Ax, g, dt, tStartGrid + (ctr0 - k) * dt - shift, mIn) : null;
            double tStart = tStartGrid - k * dt;

            // coupling over one step, per cell
            var cs = new double[nz];
            var up = new Complex[nz]; var down = new Complex[nz];   // i sin e^{-+i phi(z)} at the cell centre; phi = 2 delta z if uniform
            if (kappa != 0)
                for (int j = 0; j < nz; j++)
                {
                    double zc = (j + 0.5) * dzs, kc = profile == null ? kappa : profile.Kappa(zc), sn = Math.Sin(kc * dzs);
                    var ph = Complex.FromPolarCoordinates(1, profile == null ? 2 * delta * (j + 0.5) * dzs : profile.Phi(zc, k0) % (2 * Math.PI));
                    cs[j] = Math.Cos(kc * dzs);
                    up[j] = Complex.ImaginaryOne * sn * Complex.Conjugate(ph);
                    down[j] = Complex.ImaginaryOne * sn * ph;
                }
            double kerr = gamma * dzs * (kappa != 0 ? 0.5 : 1);

            var f = new Complex[nz]; var b = new Complex[nz];
            // nonlinear phase carried with each wave, for the B-integral: that of the most intense forward sample leaving the back face
            var phiF = new double[nz]; var phiB = new double[nz];
            var outT = new List<Complex>(end + 4 * nz); var outR = new List<Complex>(end + 4 * nz);
            long cap = end + 2L * MaxRoundTrips * nz;
            double entered = energyIn / dt;       // in units of the sum of |A|^2 over cells
            double stored = 0, bint = 0, fPeak = 0, exitPeak = 0;
            bool capped = false;
            int checkEvery = Math.Max(16, Math.Min(nz, 4096));
            for (long m = 0; ; m++)
            {
                var fOut = f[nz - 1]; var bOut = b[0];
                long ii = m - k, ic = m - ctr0;
                var a = ii >= 0 && ii < mIn ? aIn[ii] : Complex.Zero;
                var cIn = aCtr != null && ic >= 0 && ic < mIn ? aCtr[ic] : Complex.Zero;
                outT.Add(tb * fOut - rb * Complex.Conjugate(backPhase) * cIn);
                outR.Add(tf * bOut - rf * a);
                if (Norm(fOut) > exitPeak) { exitPeak = Norm(fOut); bint = phiF[nz - 1]; }
                Complex fromBack = rf * bOut, fromFront = rb * backPhase * fOut;
                double phiIn = Share(fromBack, tf * a) * phiB[0], phiRe = Share(fromFront, tb * cIn) * phiF[nz - 1];
                Array.Copy(f, 0, f, 1, nz - 1);
                Array.Copy(b, 1, b, 0, nz - 1);
                Array.Copy(phiF, 0, phiF, 1, nz - 1);
                Array.Copy(phiB, 1, phiB, 0, nz - 1);
                f[0] = tf * a + fromBack;
                b[nz - 1] = fromFront + tb * cIn;
                phiF[0] = phiIn; phiB[nz - 1] = phiRe;

                for (int j = 0; j < nz; j++)
                {
                    var x = f[j]; var y = b[j];
                    if (gamma != 0)
                    {
                        double sx = Norm(x), sy = Norm(y);
                        phiF[j] += gamma * dzs * (sx + 2 * sy);
                        phiB[j] += gamma * dzs * (sy + 2 * sx);
                    }
                    if (kerr != 0) KerrPhase(ref x, ref y, kerr);
                    if (kappa != 0)
                    {
                        var x1 = cs[j] * x + up[j] * y;
                        y = down[j] * x + cs[j] * y;
                        x = x1;
                        if (kerr != 0) KerrPhase(ref x, ref y, kerr);
                    }
                    f[j] = x; b[j] = y;
                    double px = Norm(x); if (px > fPeak) fPeak = px;
                }

                if (m % checkEvery == 0)
                {
                    ctx.Cancel.ThrowIfCancellationRequested();
                    ctx.Progress?.Invoke(Math.Min(1.0, (double)m / (end + 4.0 * nz)));
                }
                if (m + 1 >= end + 2L * nz && (m % checkEvery == 0 || m + 1 >= cap))
                {
                    stored = 0; for (int j = 0; j < nz; j++) stored += Norm(f[j]) + Norm(b[j]);
                    if (stored <= StopLevel * entered) break;
                    if (m + 1 >= cap) { capped = true; break; }
                }
            }
            double storedJ = stored * dt;
            if (capped && storedJ > 1e-12 * energyIn)
                ctx.Result.Warnings.Add(string.Format(ci, "Element '{0}': {1} round trips after the input the medium still holds {2:G3} J ({3:G3} of the energy that entered); it is left out of both outputs. Lower the face reflectances or the grating strength.",
                    id, MaxRoundTrips, storedJ, storedJ / energyIn));

            // light that emerges outside the time window wraps round it
            double Outside(List<Complex> s, double start)
            {
                double e = 0;
                for (int i = 0; i < s.Count; i++) { double t = start + i * dt; if (t < tStartGrid - 0.5 * dt || t > tStartGrid + window) e += Norm(s[i]); }
                return e * dt;
            }
            double wrapped = Math.Max(Outside(outT, tStart - nz * dt), Outside(outR, tStart));
            if (wrapped > 1e-9 * energyIn)
                ctx.Result.Warnings.Add(string.Format(ci, "Element '{0}': {1:G3} of the energy leaves after (or before) the time window and wraps round it in the output pulses; set grid.windowS to at least {2:G3} s.",
                    id, wrapped / energyIn, Math.Max(outT.Count, outR.Count) * dt));

            var waves = new Waves
            {
                Transmitted = CharacteristicGrid.Project(outT, g, dt, tStart - nz * dt),   // co-moving frame: L / v removed
                Reflected = CharacteristicGrid.Project(outR, g, dt, tStart),
                BIntegralRad = bint, PeakPowerW = fPeak, StoredJ = storedJ,
            };
            waves.Value("cells", nz);
            waves.Value("timeSteps", outT.Count);
            return waves;
        }

        /// <summary>The part of the power at a face that is the reflected wave.</summary>
        private static double Share(Complex reflected, Complex injected)
        {
            double r = Norm(reflected), sum = r + Norm(injected);
            return sum > 0 ? r / sum : 0;
        }

        private static void KerrPhase(ref Complex x, ref Complex y, double k)
        {
            double px = Norm(x), py = Norm(y);
            double a = k * (px + 2 * py), b = k * (py + 2 * px);
            x *= new Complex(Math.Cos(a), Math.Sin(a));
            y *= new Complex(Math.Cos(b), Math.Sin(b));
        }
    }

    /// <summary>Exact transfer of a band-limited field between the run's time step and another one (chirp-z transforms).</summary>
    public static class CharacteristicGrid
    {
        /// <summary>The field of a grid spectrum at the times startS + m dtS, m = 0 .. count - 1: (1/N) sum_k A_k e^{-i W_k t}.</summary>
        public static Complex[] Evaluate(Complex[] spectrum, FrequencyGrid grid, double dtS, double startS, int count)
        {
            int n = grid.N;
            double q = dtS / (n * grid.DTime);
            var x = new Complex[n];
            for (int i = 0; i < n; i++) x[i] = spectrum[i] * Complex.FromPolarCoordinates(1.0 / n, -grid.OmegaOffset[i] * startS);
            var y = ChirpZ(x, count, -q);
            for (int m = 0; m < count; m++) y[m] *= Turn(q * (n / 2), m);
            return y;
        }

        /// <summary>The grid spectrum of samples taken at startS + m dtS: sum_m a_m e^{i W_k t_m} dtS / dt.</summary>
        public static Complex[] Project(IReadOnlyList<Complex> samples, FrequencyGrid grid, double dtS, double startS)
        {
            int n = grid.N, m = samples.Count;
            double q = dtS / (n * grid.DTime);
            var x = new Complex[m];
            for (int i = 0; i < m; i++) x[i] = samples[i] * Turn(-q * (n / 2), i);
            var y = ChirpZ(x, n, q);
            for (int k = 0; k < n; k++) y[k] *= Complex.FromPolarCoordinates(dtS / grid.DTime, grid.OmegaOffset[k] * startS);
            return y;
        }

        /// <summary>Y_k = sum_m x_m e^{2 pi i q k m}, k = 0 .. count - 1 (Bluestein).</summary>
        private static Complex[] ChirpZ(Complex[] x, int count, double q)
        {
            int m = x.Length, size = 1;
            while (size < m + count - 1) size <<= 1;
            var a = new Complex[size]; var h = new Complex[size];
            for (int i = 0; i < m; i++) a[i] = x[i] * Turn(0.5 * q, (double)i * i);
            for (int i = 0; i < count; i++) h[i] = Turn(-0.5 * q, (double)i * i);
            for (int i = 1; i < m; i++) h[size - i] = Turn(-0.5 * q, (double)i * i);
            Fft.Provider.TransformInPlace(a, +1, false);
            Fft.Provider.TransformInPlace(h, +1, false);
            for (int i = 0; i < size; i++) a[i] *= h[i];
            Fft.Provider.TransformInPlace(a, -1, true);
            var y = new Complex[count];
            for (int k = 0; k < count; k++) y[k] = a[k] * Turn(0.5 * q, (double)k * k);
            return y;
        }

        /// <summary>e^{2 pi i r n} with the product r n taken exactly (Dekker), so large n keep full phase accuracy.</summary>
        private static Complex Turn(double r, double n)
        {
            double p = r * n;
            Split(r, out double rh, out double rl); Split(n, out double nh, out double nl);
            double err = ((rh * nh - p) + rh * nl + rl * nh) + rl * nl;
            double a = 2 * Math.PI * ((p - Math.Round(p)) + err);
            return new Complex(Math.Cos(a), Math.Sin(a));
        }

        private static void Split(double a, out double hi, out double lo)
        {
            double c = 134217729.0 * a;
            hi = c - (c - a);
            lo = a - hi;
        }
    }
}
