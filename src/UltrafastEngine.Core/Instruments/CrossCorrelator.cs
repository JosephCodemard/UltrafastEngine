using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Instruments
{
    /// <summary>
    /// Third-order cross-correlator, the standard high-dynamic-range contrast diagnostic: the pulse is frequency doubled
    /// to make a short, clean gate G(t) = |E(t)²|² (optionally through the SHG crystal's acceptance bandwidth), and the
    /// third harmonic of gate x pulse is detected as a function of delay:
    /// <code>S(τ) = ∫ I(t) G(t - τ) dt</code>
    /// so a feature of the pulse at +T (after the peak) appears at τ = +T. Because the gate is made from the pulse itself,
    /// a real post-pulse of relative intensity ε also leaves an artefact of order ε² at -T, as in real devices. The reading
    /// includes the detector noise floor (dynamic range 10^10 .. 10^12 typical), extra temporal resolution, the delay scan
    /// grid (coarse + fine steps) and the polarisation the device accepts.
    /// </summary>
    public sealed class CrossCorrelator : IInstrument
    {
        public string Kind => "crossCorrelator";

        public void Measure(InstrumentContext ctx, InstrumentOutput o)
        {
            var p = ctx.Pulse; var s = ctx.Spec; var g = p.Grid; int n = g.N;
            Tools.NoteCollapsedField(p, o);
            // ---- the field the device accepts (input polariser)
            var ax = p.TemporalAx(); var ay = p.TemporalAy();
            var axGate = ax; var ayGate = ay;   // the gate is made from the unfiltered field
            // probe response: a spectral weight on the detected fundamental (an intensity curve over the fundamental wavelength, same forms as "response"):
            // a feature that is spectrally apart from the main pulse (an FID line, a Raman band) is read through it, so its level against the peak changes
            if (s.Has("probeResponse") && !s["probeResponse"].IsNull)
            {
                var hp = ToccAnalysis.ResponseAmplitude(s["probeResponse"], g.OmegaOffset, g.OmegaCenter, out string pdesc, out double pfwhm);
                Complex[] Filt(Complex[] a) { var f = new Complex[n]; for (int i = 0; i < n; i++) f[i] = a[i] * hp[i]; return SpectralTransform.FreqToTime(f); }
                ax = p.Ax.All(z => z == Complex.Zero) ? ax : Filt(p.Ax); ay = p.Ay.All(z => z == Complex.Zero) ? ay : Filt(p.Ay);
                Tools.Put(o, "probeResponseFwhmM", pfwhm); o.Values.Set("probeResponseShape", pdesc);
            }
            // gate field: with a delayed-light tail the SHG gate comes from the main field only (the probe channel is linear
            // in intensity, so main + tail is right there)
            var gx = ctx.GatePulse != null ? ctx.GatePulse.TemporalAx() : axGate; var gy = ctx.GatePulse != null ? ctx.GatePulse.TemporalAy() : ayGate;
            var e = new Complex[n];
            string pol = s.Has("polarization") ? (s["polarization"].Kind == JsonKind.Number ? s["polarization"].AsDouble().ToString(CultureInfo.InvariantCulture) : s.GetString("polarization", "total")) : "total";
            double[] I = new double[n];
            if (pol == "total")
            {
                for (int i = 0; i < n; i++) I[i] = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary;
                // the SHG gate needs one field: use the dominant component (and note it)
                double ex = gx.Sum(z => z.Magnitude * z.Magnitude), ey = gy.Sum(z => z.Magnitude * z.Magnitude);
                e = ex >= ey ? gx : gy;
                if (Math.Min(ex, ey) > 1e-3 * Math.Max(ex, ey)) o.Notes.Add("pulse is not linearly polarised: the gate is made from the dominant component, the signal from the total intensity");
            }
            else
            {
                double ang = pol == "x" ? 0 : pol == "y" ? Math.PI / 2 : double.Parse(pol, CultureInfo.InvariantCulture) * Math.PI / 180;
                double c = Math.Cos(ang), sn = Math.Sin(ang);
                for (int i = 0; i < n; i++) { e[i] = c * gx[i] + sn * gy[i]; var pr = c * ax[i] + sn * ay[i]; I[i] = pr.Real * pr.Real + pr.Imaginary * pr.Imaginary; }
            }
            // ---- gate: second harmonic of the same field (through the crystal acceptance, if given)
            var e2 = new Complex[n];
            for (int i = 0; i < n; i++) e2[i] = e[i] * e[i];
            // gate response: "response" (number = Gaussian FWHM in m, or {shape, fwhmM, detuningM, wavelengthsM, values}; a fit parameter,
            // instrument:NAME/response) or the older shgAcceptanceFwhmM (Gaussian)
            JsonValue resp = null;
            if (s.Has("response") && !s["response"].IsNull) resp = s["response"];
            else if (s.GetDouble("shgAcceptanceFwhmM", 0) > 0) resp = s["shgAcceptanceFwhmM"];
            if (resp != null)
            {
                if (s.Has("response") && !s["response"].IsNull && s.GetDouble("shgAcceptanceFwhmM", 0) > 0) o.Notes.Add("both response and shgAcceptanceFwhmM are given: response is used");
                var f = (Complex[])e2.Clone(); BatchTransforms.TimeToFreqRows(f, 1, n);
                var h = ToccAnalysis.ResponseAmplitude(resp, g.OmegaOffset, 2 * g.OmegaCenter, out string rdesc, out double rfwhm);
                for (int i = 0; i < n; i++) f[i] *= h[i];
                BatchTransforms.FreqToTimeRows(f, 1, n); e2 = f;
                Tools.Put(o, "responseFwhmM", rfwhm); o.Values.Set("responseShape", rdesc);
            }
            if (s.Has("gateArm") && s["gateArm"].Kind == JsonKind.Object) e2 = PropagateGateArm(ctx, s.GetObject("gateArm"), e2, o);
            var G = e2.Select(z => z.Real * z.Real + z.Imaginary * z.Imaginary).ToArray();
            // ---- S(tau) = sum_t I(t) G(t - tau), linear correlation by zero-padded FFT
            int m = 2 * n;
            // the two spectra are rows of one batch, the product goes back in a second transform (device when there is one: BatchTransforms)
            var both = new Complex[2 * m];
            for (int i = 0; i < n; i++) { both[i] = I[i]; both[m + i] = G[i]; }
            BatchTransforms.TimeToFreqRows(both, 2, m);
            var corr = new Complex[m];
            for (int k = 0; k < m; k++) corr[k] = both[k] * Complex.Conjugate(both[m + k]);
            BatchTransforms.FreqToTimeRows(corr, 1, m);
            // corr is centred (FFT-shifted convention of SpectralTransform): find the lag axis by locating zero lag
            var lags = new double[m]; var S = new double[m];
            // SpectralTransform works on centred arrays: element index j <-> lag (j - m/2) dt
            for (int j = 0; j < m; j++) { lags[j] = (j - m / 2) * g.DTime; S[j] = Math.Max(0, corr[j].Real); }
            double smax = S.Max();
            // kappa = S_max / (I_max sum G): I(tau) / I_max = kappa S(tau) / S_max away from the peak (PedestalTrace.ToccKappa). The FFT scale is fixed
            // by the zero-lag sum of I x G.
            double toccKappa = double.NaN;
            {
                double sIG = 0, sG = 0, iMax = I.Max();
                for (int i = 0; i < n; i++) { sIG += I[i] * G[i]; sG += G[i]; }
                double s0 = Math.Max(0, corr[m / 2].Real);
                if (s0 > 0 && sG > 0 && iMax > 0) toccKappa = sIG * (smax / s0) / (iMax * sG);
            }
            if (!(smax > 0)) throw new InvalidOperationException("crossCorrelator: no signal");
            for (int j = 0; j < m; j++) S[j] /= smax;
            double res = s.GetDouble("resolutionS", 0);
            if (res > 0)
            {
                // the finite delay resolution smears the main peak and every other feature alike; the trace, the noise floor and the
                // reported contrast are all relative to the peak of the RESOLUTION-LIMITED trace, so renormalise after smoothing
                S = Tools.GaussianSmooth(S, g.DTime, res);
                double smax2 = S.Max();
                if (smax2 > 0) for (int j = 0; j < m; j++) S[j] /= smax2;
            }
            int jp = Array.IndexOf(S, S.Max());
            double tPeak = lags[jp];
            // ---- scan grid
            double floor = s.Has("noiseFloor") ? s.GetDouble("noiseFloor", 1e-11) : Math.Pow(10, -s.GetDouble("dynamicRangeDb", 110) / 10);
            var range = s.GetDoubleArray("rangeS") ?? new[] { lags[0] * 0.98, lags[m - 1] * 0.98 };
            if (range.Length == 1) range = new[] { -Math.Abs(range[0]), Math.Abs(range[0]) };
            double step = s.GetDouble("stepS", double.NaN);
            int points = s.GetInt("points", 2001);
            if (double.IsNaN(step)) step = (range[1] - range[0]) / Math.Max(1, points - 1);
            var delays = new List<double>();
            for (double t = range[0]; t <= range[1] + 1e-9 * step; t += step) delays.Add(t);
            double fineStep = s.GetDouble("fineStepS", double.NaN), fineRange = s.GetDouble("fineRangeS", double.NaN);
            if (!double.IsNaN(fineStep) && !double.IsNaN(fineRange))
            {
                for (double t = -fineRange; t <= fineRange; t += fineStep) delays.Add(t);
                delays = delays.Distinct().OrderBy(x => x).ToList();
            }
            double lo = lags[0], hi = lags[m - 1];
            int outside = delays.Count(x => x - tPeak < lo || x - tPeak > hi);
            if (outside > 0) o.Notes.Add(outside + " scan delays lie outside the simulated window (" + (lo * 1e12).ToString("G4", CultureInfo.InvariantCulture) + " .. " + (hi * 1e12).ToString("G4", CultureInfo.InvariantCulture) + " ps): reported at the noise floor; widen grid.windowS to simulate them");
            // ---- detection: signal + noise floor (positive detector background with fluctuations, seeded)
            bool noise = s.GetBool("noise", true);
            var rnd = new Random(s.GetInt("seed", 1));
            var meas = new double[delays.Count]; var ideal = new double[delays.Count];
            // generic detector: saturation and attenuation-range stitching (a list of delay ranges, each measured through its own
            // attenuation and divided by it afterwards -- the user configures them; no instrument-specific numbers are built in)
            double sat = s.GetDouble("saturationLevel", 0);
            var segs = new List<(double From, double To, double Att, double Floor)>();
            if (s["segments"] != null && s["segments"].Kind == JsonKind.Array)
                foreach (var sg in s["segments"].AsArray())
                {
                    var so = sg.AsObject();
                    double att = so.Has("attenuation") ? so.GetDouble("attenuation", 1) : so.Has("gain") ? so.GetDouble("gain", 1) : 1.0;
                    if (!(att > 0)) throw new InvalidOperationException("crossCorrelator: a segment's attenuation / gain must be positive.");
                    segs.Add((so.GetDouble("fromS", double.NegativeInfinity), so.GetDouble("toS", double.PositiveInfinity), att, so.Has("noiseFloor") ? so.GetDouble("noiseFloor", floor) : floor));
                }
            int nSat = 0;
            for (int k = 0; k < delays.Count; k++)
            {
                double x = delays[k] + tPeak;   // the scan is centred on the correlation peak (zero delay)
                double v = x < lo || x > hi ? 0 : Tools.Interp(lags, S, x);
                ideal[k] = v;
                double att = 1.0, fl = floor;
                foreach (var sg in segs) if (delays[k] >= sg.From && delays[k] <= sg.To) { att = sg.Att; fl = sg.Floor; break; }
                double nz = noise ? fl * Math.Abs(Gauss(rnd)) : fl;
                double reading = v * att + nz;
                if (sat > 0 && reading > sat) { reading = sat; nSat++; }
                meas[k] = reading / att;
            }
            if (sat > 0) o.Notes.Add(nSat + " of " + delays.Count + " scan points saturate the detector (clipped at " + sat.ToString("G3", CultureInfo.InvariantCulture) + " of the peak)");
            if (segs.Count > 0) o.Notes.Add("attenuation-range stitching: " + segs.Count + " segment(s); each reading is divided by its attenuation, so its noise floor is the detector floor / attenuation");
            var mmax = meas.Max();
            o.Add("delay_s", delays.ToArray(), "s", "delay (positive: after the main pulse)");
            o.Add("signal", meas.Select(v => v / mmax).ToArray(), "", "normalised third-order correlation (with noise floor)");
            o.Add("signal_db", meas.Select(v => 10 * Math.Log10(Math.Max(v / mmax, 1e-300))).ToArray(), "dB", "normalised signal");
            o.Add("signal_ideal", ideal, "", "correlation without noise or floor");
            Tools.Put(o, "noiseFloor", floor);
            Tools.Put(o, "dynamicRangeDb", -10 * Math.Log10(floor));
            double fwhmTrace = PulseMetrics.Fwhm(lags, S);
            Tools.Put(o, "toccKappa", toccKappa);
            if (s.Has("satellites") && !(s["satellites"].Kind == JsonKind.Bool && !s["satellites"].AsBool()))
            {
                // noise floor measured from the readings where no signal is expected (ideal below a tenth of the nominal floor)
                var quiet = Enumerable.Range(0, delays.Count).Where(k => ideal[k] < 0.1 * floor).Select(k => meas[k] / mmax).ToArray();
                double fl = noise && segs.Count == 0 ? ToccAnalysis.EstimateFloor(quiet) : double.NaN;
                if (noise && segs.Count > 0) o.Notes.Add("satellites: the noise floor is not estimated with attenuation segments (each has its own floor); the nominal floor is the threshold");
                if (!double.IsNaN(fl)) { Tools.Put(o, "noiseFloorMeasured", fl); Tools.Put(o, "dynamicRangeMeasuredDb", -10 * Math.Log10(fl)); }
                double stepMed = delays.Count > 1 ? (delays[delays.Count - 1] - delays[0]) / (delays.Count - 1) : 0;
                var op = ToccAnalysis.ReadOptions(s["satellites"], double.IsNaN(fl) ? floor : fl, toccKappa, fwhmTrace, Math.Abs(stepMed));
                var sats = ToccAnalysis.FindSatellites(delays.ToArray(), meas.Select(v => v / mmax).ToArray(), op);
                o.Values.Set("satellites", ToccAnalysis.ToJson(sats));
                o.Add("satellite_delay_s", sats.Select(x => x.DelayS).ToArray(), "s", "satellite delays (positive: after the main pulse)");
                o.Add("satellite_level", sats.Select(x => x.Level).ToArray(), "", "satellite level in the normalised trace");
                o.Add("satellite_is_ghost", sats.Select(x => x.IsGhost ? 1.0 : 0.0).ToArray(), "", "1 where the satellite is the gate artefact of the satellite at the mirrored delay");
                foreach (var x in sats)
                    o.Notes.Add(string.Format(CultureInfo.InvariantCulture, "satellite at {0:G5} ps, level {1:G3} ({2:F1} dB){3}{4}; its gate artefact would sit at {5:G5} ps with level {6:G3}{7}",
                        x.DelayS * 1e12, x.Level, 10 * Math.Log10(x.Level), x.IsGhost ? ", a ghost of the feature at " + (x.GhostOfDelayS * 1e12).ToString("G5", CultureInfo.InvariantCulture) + " ps" : "", x.Source.Length > 0 ? ", matches " + x.Source : "",
                        x.ExpectedGhostDelayS * 1e12, x.ExpectedGhostLevel, x.ExpectedGhostVisible ? "" : " (under the noise floor)"));
            }
            Tools.Put(o, "fwhmS", fwhmTrace);
            // contrast at requested delays and the strongest pre / post features
            foreach (var dv in s.GetDoubleArray("probeDelaysS") ?? new double[0])
            {
                double x = dv + tPeak;
                double v = x < lo || x > hi ? double.NaN : Tools.Interp(lags, S, x);
                Tools.Put(o, "contrastAt_" + (dv * 1e12).ToString("G4", CultureInfo.InvariantCulture).Replace("-", "m") + "ps_db", 10 * Math.Log10(Math.Max(v, floor)));
            }
            double win = s.GetDouble("windowS", 5 * PulseMetrics.Fwhm(lags, S));
            double pre = 0, post = 0, tpre = double.NaN, tpost = double.NaN;
            for (int k = 0; k < delays.Count; k++)
            {
                if (delays[k] < -win && ideal[k] > pre) { pre = ideal[k]; tpre = delays[k]; }
                if (delays[k] > win && ideal[k] > post) { post = ideal[k]; tpost = delays[k]; }
            }
            Tools.Put(o, "prePulseContrastDb", 10 * Math.Log10(Math.Max(pre, floor))); Tools.Put(o, "prePulseDelayS", tpre);
            Tools.Put(o, "postPulseContrastDb", 10 * Math.Log10(Math.Max(post, floor))); Tools.Put(o, "postPulseDelayS", tpost);
            o.Notes.Add("third-order correlation: a post-pulse at +T of relative intensity e also gives an artefact ~e^2 at -T (gate replica)");
        }

        /// <summary>
        /// Elements in the gate arm only. The second-harmonic field <paramref name="e2"/> (envelope about 2 w0, on the instrument's time grid) is
        /// sent through the listed elements (<c>gateArm.elements</c>, optional <c>gateArm.materials</c>; any linear element: plate with ghosts, filter,
        /// dispersion, ...), compiled at the second-harmonic carrier so materials and coatings are evaluated at lambda0/2. The fundamental (probe)
        /// channel does not see them. The window is the instrument's: it must hold the replicas (grid.windowS, or grid.tail).
        /// The field is scaled to the energy of the fundamental for the run (the conversion is taken as lossless) and unscaled afterwards.
        /// </summary>
        private static Complex[] PropagateGateArm(InstrumentContext ctx, JsonObject arm, Complex[] e2, InstrumentOutput o)
        {
            var g = ctx.Pulse.Grid; int n = g.N;
            if (!arm.Has("elements")) throw new InvalidOperationException("crossCorrelator: gateArm needs an \"elements\" list (the elements the second-harmonic gate passes).");
            var sysJson = new JsonObject().Set("format", "ultrafast-system").Set("version", 2).Set("name", "gate-arm").Set("elements", arm["elements"]);
            if (arm.Has("materials")) sysJson.Set("materials", arm["materials"]);
            var sys = Systems.SystemDescription.FromJson(sysJson);
            double w2 = 2 * g.CarrierOmega, lam2 = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / w2;
            var runJson = new JsonObject().Set("format", "ultrafast-run").Set("version", 2)
                .Set("pulse", new JsonObject().Set("shape", "gaussian").Set("centerWavelengthM", lam2).Set("durationFwhmS", 50 * g.DTime).Set("energyJ", 1e-9))
                .Set("grid", new JsonObject().Set("auto", false).Set("n", n).Set("windowS", n * g.DTime));
            var cr = Engine.Compiler.Compile(sys, Specs.RunSpec.FromJson(runJson), ctx.Registry);
            if (cr.Grid.N != n || Math.Abs(cr.Grid.DTime / g.DTime - 1) > 1e-9)
                throw new InvalidOperationException("crossCorrelator: the gate-arm grid (" + cr.Grid.N + " points, dt " + cr.Grid.DTime + ") differs from the instrument grid (" + n + ", " + g.DTime + ").");
            double eIn = e2.Sum(z => z.Real * z.Real + z.Imaginary * z.Imaginary) * g.DTime;
            double eFund = ctx.Pulse.TotalEnergyJ();
            double k = eIn > 0 && eFund > 0 ? Math.Sqrt(eFund / eIn) : 1.0;
            var scaled = e2.Select(z => z * k).ToArray();
            cr.Input = new Pulses.PulseField(cr.Grid, SpectralTransform.TimeToFreq(scaled), new Complex[n], ctx.Pulse.RepRateHz);
            var res = Engine.Executor.Execute(cr);
            foreach (var w in res.Warnings) o.Notes.Add("gate arm: " + w);
            if (res.Output.Grid.N != n) throw new InvalidOperationException("crossCorrelator: the gate-arm elements changed the grid; use elements that keep it.");
            o.Notes.Add("gate arm: the second-harmonic gate passes " + sys.Elements.Count + " element(s) at " + (lam2 * 1e9).ToString("G4", CultureInfo.InvariantCulture) + " nm before the sum-frequency step; the probe channel does not");
            return res.Output.TemporalAx().Select(z => z / k).ToArray();
        }

        private static double Gauss(Random r) { double u1 = 1 - r.NextDouble(), u2 = r.NextDouble(); return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2); }
    }
}
