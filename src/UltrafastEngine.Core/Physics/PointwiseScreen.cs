// PointwiseScreen.cs -- a thin nonlinear layer (a nonlinear coating, the fitting plugin's kerr / freeCarriers) on a pulse that carries an exact
// transverse profile, as a pointwise thin screen (work package S3.2): the field E_m(omega) = A(omega) P_m(omega) at every transverse grid point, with
// |E_m|^2 an intensity (sqrt(W/m^2), so each point runs the unchanged 1-D path with a beam area of 1 m^2), then collapsed back to a 1-D envelope and a
// profile marked exact (at least 48 stored frequencies: SPM gives every radius its own spectrum), with origin = this element. A coating is a few um thick against Rayleigh lengths of mm to m (L / z_R ~ 1e-5), so no
// diffraction inside it: the pointwise screen is the exact model. It gives the coating Kerr lens phi(r) = B0 I(r) / I0, the radial B and the radial
// carrier density.
//
// Main classes
//   PointHost       ICoatingSegmentHost of one grid point: names and caches of the element's host, no once-per-run owner (Report deduplicates the most
//                   loaded point's warnings per run, so they do not depend on the thread schedule); its own notes, warnings and values.
//   PointwiseScreen Expand(p, host, ctx) (null when the pulse has no exact profile); Map(run) (Parallel.For over the points, CPU only: each point's 1-D
//                   run is independent, the results are combined in index order afterwards, so the result does not depend on the thread count);
//                   Collapse(origin) (TransverseOps.Collapse / CollapseVector: the 1-D envelope and the new profile); Report(host, ctx, what)
//                   (values: energies per area summed with the area weights into J, everything else the largest over the points; warnings and notes
//                   of the most loaded point); ReportKerr(host, n2L, b0, nMedium) (kerrBRad on axis, coatingBeamAveragedBRad, coatingKerrLensFocalLengthM
//                   = k w^2 / (4 B0)); ReportCarriers(host) (peakCarrierDensityM3 the largest over the points, carrierRadiusM); AreaFromProfile(source).
//
// Conventions: E = Re{A exp(-i w0 t)}, |A|^2 in W, |E_m|^2 in W/m^2. A focusing phase is phi = -k r^2 / (2 f) (TransverseOps.ApplyLens); the Kerr screen
// phi(r) = B0 exp(-2 r^2 / w^2) ~ B0 - 2 B0 r^2 / w^2 near the axis, so f = k w^2 / (4 B0), k = n omega_0 / c with n the index of the medium the beam goes on in (the incident medium after a reflection, the substrate after a
// face in transmission). B0 uses the peak-intensity area
// (pi w^2 / 2 for a Gaussian, the S0 convention). Docs: docs/reference/transverse.md#nonlinear-thin-screens, docs/plugins/coatings.md#the-coating-on-a-transverse-profile.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Transverse;

namespace UltrafastEngine.Physics
{
    /// <summary>The host of one transverse grid point of a <see cref="PointwiseScreen"/> (see the file header).</summary>
    public sealed class PointHost : ICoatingSegmentHost
    {
        private readonly ICoatingSegmentHost _parent;
        public PointHost(ICoatingSegmentHost parent) { _parent = parent; }
        public Dictionary<string, double> Values { get; } = new Dictionary<string, double>();
        /// <summary>Keys added with sum = true.</summary>
        public HashSet<string> Summed { get; } = new HashSet<string>();
        public double BIntegralRad { get; private set; }
        public string ElementId => _parent.ElementId;
        public string Label(string what) => _parent.Label(what);
        public string Where(string what) => _parent.Where(what);
        public string SpecWhere(string what) => _parent.SpecWhere(what);
        public object CacheOwner => _parent.CacheOwner;
        /// <summary>Null: a point always warns (the once-per-run deduplication is done by <see cref="PointwiseScreen.Report"/> on the element's host, with
        /// the warnings of the most loaded point, so the output does not depend on which thread ran which point first).</summary>
        public object WarnOwner => null;
        public string TimingKey => _parent.TimingKey;
        public List<string> Notes { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public void AddValue(string key, double v, bool sum = false)
        {
            if (sum) Summed.Add(key);
            if (Values.TryGetValue(key, out var old)) Values[key] = sum ? old + v : Math.Max(old, v);
            else Values[key] = v;
        }
        public bool TryGetValue(string key, out double v) => Values.TryGetValue(key, out v);
        public void AddB(double bRad) => BIntegralRad += bRad;
        public Func<string, Material> Materials => _parent.Materials;
    }

    /// <summary>A thin nonlinear layer applied pointwise on an exact transverse profile (see the file header).</summary>
    public sealed class PointwiseScreen
    {
        /// <summary>The area source the beam-area lookups give for a carried profile (the screen runs only then: an explicit area keeps the 1-D path).</summary>
        public const string ProfileAreaSource = "the carried transverse profile (peak-intensity area: integral of I dA over the peak intensity)";

        /// <summary>True when the area came from the carried profile and the profile is exact: the layer then runs as a pointwise screen.</summary>
        public static bool AreaFromProfile(PulseField p, string areaSource) =>
            areaSource == ProfileAreaSource && p?.Profile != null && p.Profile.Exact && p.Profile.Basis != null && p.Profile.Data != null;

        public PulseField Input { get; private set; }
        public TransverseProfile Profile { get; private set; }
        public ITransverseBasis Basis => Profile.Basis;
        public int M => Profile.Basis.M;
        /// <summary>The 1-D pulse of each grid point (spectrum E_m in sqrt(W/m^2), no profile); replaced by <see cref="Map"/>.</summary>
        public PulseField[] Points { get; private set; }
        public PointHost[] Hosts { get; private set; }
        /// <summary>Fluence (J/m^2) of each point before the screen and after <see cref="Collapse"/>.</summary>
        public double[] FluenceIn { get; private set; }
        public double[] FluenceOut { get; private set; }
        /// <summary>Peak intensity (W/m^2) of each point before the screen.</summary>
        public double[] PeakIntensityIn { get; private set; }
        /// <summary>Absorbed energy per area (J/m^2) a stage reported for each point (summed over the stages; NaN when no stage gave one).</summary>
        public double[] AbsorbedJPerM2 { get; private set; }
        /// <summary>Index of the point with the largest peak intensity (its warnings and notes stand for the beam).</summary>
        public int MostLoaded { get; private set; }
        /// <summary>Wall time of the stages (s).</summary>
        public double Seconds { get; private set; }
        public bool TwoComponents { get; private set; }
        private ActiveContext _ctx;

        /// <summary>The per-point run of a stage: the point's 1-D pulse in, its new pulse out; <paramref name="absorbedJPerM2"/> NaN when not known.</summary>
        public delegate PulseField PointRun(int m, PulseField point, PointHost host, ActiveContext ctx, out double absorbedJPerM2);

        /// <summary>Expand the pulse at every grid point of its profile (null when it carries no exact profile).</summary>
        public static PointwiseScreen Expand(PulseField p, ActiveContext ctx)
        {
            var prof = p?.Profile;
            if (prof == null || !prof.Exact || prof.Basis == null || prof.Data == null) return null;
            int M = prof.Basis.M, n = p.Grid.N;
            var om = p.Grid.OmegaAbsolute;
            bool two = p.Ay.Any(z => z != Complex.Zero);
            var ex = TransverseOps.Expand(p.Ax, om, prof);
            var ey = two ? TransverseOps.ExpandY(p.Ay, om, prof) : null;
            var s = new PointwiseScreen { Input = p, Profile = prof, TwoComponents = two, Points = new PulseField[M], Hosts = new PointHost[M], FluenceIn = new double[M], PeakIntensityIn = new double[M], AbsorbedJPerM2 = new double[M] };
            // the points' context: the run's stepper and the arrival time, no result (a point never flags on the run: the screen does, once)
            s._ctx = ctx == null ? null : new ActiveContext { Run = ctx.Run, Element = ctx.Element, Index = ctx.Index, ArrivalS = ctx.ArrivalS, InputPort = ctx.InputPort, Cancel = ctx.Cancel };
            for (int m = 0; m < M; m++)
            {
                var ax = new Complex[n]; Array.Copy(ex, m * n, ax, 0, n);
                var ay = new Complex[n]; if (two) Array.Copy(ey, m * n, ay, 0, n);
                s.Points[m] = new PulseField(p.Grid, ax, ay, p.RepRateHz);
                s.AbsorbedJPerM2[m] = double.NaN;
            }
            Parallel.For(0, M, new ParallelOptions { MaxDegreeOfParallelism = ParallelismSettings.MaxDegreeOfParallelism }, m =>
            {
                s.FluenceIn[m] = s.Points[m].TotalEnergyJ();
                s.PeakIntensityIn[m] = s.FluenceIn[m] > 0 ? Results.PulseMetrics.TemporalPower(s.Points[m]).Max() : 0;
            });
            int best = 0; for (int m = 1; m < M; m++) if (s.PeakIntensityIn[m] > s.PeakIntensityIn[best]) best = m;
            s.MostLoaded = best;
            return s;
        }

        /// <summary>Run one stage at every point (CPU, Parallel.For; a point without light is passed unchanged). The points' hosts are kept across stages.</summary>
        public void Map(ICoatingSegmentHost host, PointRun run)
        {
            var sw = Stopwatch.StartNew();
            Exception fail = null; int failAt = int.MaxValue;
            bool skipLongWindow = ThinLayerSegment.SkipLongWindowWarning;   // the thread-static test switch of the caller, carried to the workers
            Parallel.For(0, M, new ParallelOptions { MaxDegreeOfParallelism = ParallelismSettings.MaxDegreeOfParallelism }, m =>
            {
                if (Hosts[m] == null) Hosts[m] = new PointHost(host);
                if (!(FluenceIn[m] > 0)) return;
                bool keep = ThinLayerSegment.SkipLongWindowWarning;
                ThinLayerSegment.SkipLongWindowWarning = skipLongWindow;
                try
                {
                    Points[m] = run(m, Points[m], Hosts[m], _ctx, out double a);
                    if (!double.IsNaN(a)) AbsorbedJPerM2[m] = double.IsNaN(AbsorbedJPerM2[m]) ? a : AbsorbedJPerM2[m] + a;
                }
                catch (Exception e) { lock (Hosts) if (m < failAt) { failAt = m; fail = e; } }
                finally { ThinLayerSegment.SkipLongWindowWarning = keep; }
            });
            Seconds += sw.Elapsed.TotalSeconds;
            if (fail != null) { if (fail is AggregateException ag && ag.InnerExceptions.Count == 1) fail = ag.InnerExceptions[0]; throw fail; }
        }

        /// <summary>The least number of stored frequencies of the collapsed profile: the transverse default. The layer's SPM gives every radius its own
        /// spectrum, so the profile after the screen changes with frequency even when the input's did not (a 1-sample input profile collapsed to 1 sample
        /// loses 7.5 % of the fluence shape at B0 = 1 and 57 % at B0 = 3; 48 samples: 0.16 % and 0.5 %).</summary>
        public const int MinCollapseSamples = 48;
        /// <summary>Interpolation error of the collapsed profile's stored frequencies (<see cref="TransverseOps.InterpolationError"/>), set by <see cref="Collapse"/>.</summary>
        public double SpectralSamplingError { get; private set; } = double.NaN;
        /// <summary>Interpolation error above which <see cref="Report"/> warns that the stored frequencies do not resolve the profile's change with frequency
        /// (a Gaussian beam after a Kerr screen with 48 stored frequencies: 0.048 at B0 = 1, 0.082 at 2, 0.13 at 3, where the re-expanded fluence is 0.5 % of
        /// the peak off and the second-moment radius 0.3 %).</summary>
        public const double SamplingWarnError = 0.1;

        /// <summary>Collapse the points to the 1-D envelope and a profile (marked exact, origin <paramref name="origin"/>) with the input's number of stored
        /// frequencies, at least <see cref="MinCollapseSamples"/>. The profile is exact at the stored frequencies and interpolated linearly between them:
        /// <see cref="SpectralSamplingError"/> measures how well they resolve it.</summary>
        public PulseField Collapse(string origin)
        {
            int M = this.M, n = Input.Grid.N;
            var ox = new Complex[M * n]; var oy = TwoComponents ? new Complex[M * n] : null;
            FluenceOut = new double[M];
            for (int m = 0; m < M; m++)
            {
                Array.Copy(Points[m].Ax, 0, ox, m * n, n);
                if (TwoComponents) Array.Copy(Points[m].Ay, 0, oy, m * n, n);
            }
            Parallel.For(0, M, new ParallelOptions { MaxDegreeOfParallelism = ParallelismSettings.MaxDegreeOfParallelism }, m => FluenceOut[m] = Points[m].TotalEnergyJ());
            var om = Input.Grid.OmegaAbsolute; int samples = Math.Max(MinCollapseSamples, Profile.Omega.Length);
            TransverseProfile prof; Complex[] ax, ay;
            if (TwoComponents) (ax, ay) = TransverseOps.CollapseVector(ox, oy, Basis, om, origin, out prof, samples);
            else { ax = TransverseOps.Collapse(ox, Basis, om, origin, out prof, samples); ay = new Complex[n]; }
            prof.Exact = true;
            SpectralSamplingError = TransverseOps.InterpolationError(prof);
            return new PulseField(Input.Grid, ax, ay, Input.RepRateHz) { Profile = prof };
        }

        /// <summary>The full output field of the points (layout [m * n + i], sqrt(W/m^2)), before the collapse: x (or, with y, the y component).</summary>
        public Complex[] Field(bool y = false)
        {
            int n = Input.Grid.N; var e = new Complex[M * n];
            for (int m = 0; m < M; m++) Array.Copy(y ? Points[m].Ay : Points[m].Ax, 0, e, m * n, n);
            return e;
        }

        /// <summary>Total energy (J) absorbed: the area-weighted sum of the points' absorbed energy per area (NaN when no stage gave one).</summary>
        public double AbsorbedJ()
        {
            double s = 0; bool any = false;
            for (int m = 0; m < M; m++) if (!double.IsNaN(AbsorbedJPerM2[m])) { s += Basis.Weights[m] * AbsorbedJPerM2[m]; any = true; }
            return any ? s : double.NaN;
        }

        /// <summary>The points' values on the element's host (energies per area, the summed keys ending in "J", as the area-weighted sum in J; the timing as
        /// the screen's wall time; every other key the largest over the points), the most loaded point's warnings (the free-carrier density flag on the run
        /// when there is a run) and notes, and one note on the screen.</summary>
        public void Report(ICoatingSegmentHost host, ActiveContext ctx, string what)
        {
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var h in Hosts) if (h != null) foreach (var k in h.Values.Keys) keys.Add(k);
            foreach (var key in keys)
            {
                if (key == host.TimingKey) continue;
                bool summed = Hosts.Any(h => h != null && h.Summed.Contains(key));
                if (summed && key.EndsWith("J", StringComparison.Ordinal))
                {
                    double s = 0; for (int m = 0; m < M; m++) if (Hosts[m] != null && Hosts[m].Values.TryGetValue(key, out var v)) s += Basis.Weights[m] * v;
                    host.AddValue(key, s, sum: true);
                }
                else
                {
                    double mx = double.NegativeInfinity; for (int m = 0; m < M; m++) if (Hosts[m] != null && Hosts[m].Values.TryGetValue(key, out var v)) mx = Math.Max(mx, v);
                    if (!double.IsNegativeInfinity(mx)) host.AddValue(key, mx, summed);
                }
            }
            host.AddValue(host.TimingKey, Seconds, sum: true);
            if (!double.IsNaN(SpectralSamplingError))
            {
                host.AddValue("spectralSamplingError", SpectralSamplingError);
                if (SpectralSamplingError > SamplingWarnError)
                {
                    string msg = string.Format(CultureInfo.InvariantCulture, "{0}: the {1} stored frequencies of the profile after the pointwise screen do not resolve how its shape changes across the broadened spectrum (interpolation error {2:G2} of the field norm, limit {3:G2}): the beam's fluence and radius after this element are approximate. Raise transverse.spectralSamples of the source and compare",
                        host.Where(what), Profile.Omega.Length < MinCollapseSamples ? MinCollapseSamples : Profile.Omega.Length, SpectralSamplingError, SamplingWarnError);
                    if (!host.Warnings.Contains(msg)) host.Warnings.Add(msg);
                }
            }
            var top = Hosts[MostLoaded];
            double rTop = Basis.Kind == "radial" ? Basis.Radius[MostLoaded] : Math.Sqrt(Basis.X[MostLoaded] * Basis.X[MostLoaded] + Basis.Y[MostLoaded] * Basis.Y[MostLoaded]);
            if (top != null)
            {
                string densityStart = "Element '" + host.ElementId + "': the free-carrier density in the coating reaches";
                foreach (var w in top.Warnings)
                {
                    if (ctx?.Result != null && w.StartsWith(densityStart, StringComparison.Ordinal))
                    {
                        double rho = top.Values.TryGetValue("peakLayerCarrierDensityM3", out var l) ? l : top.Values.TryGetValue("peakCarrierDensityM3", out var d) ? d : double.NaN;
                        ctx.Result.Flag("freeCarrierDensity", host.ElementId, rho, ThinLayerSegment.WarnDensityM3, w);
                    }
                    else if (!host.Warnings.Contains(w) && FirstForOwner(host.WarnOwner, w)) host.Warnings.Add(w);
                }
                foreach (var nt in top.Notes) host.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0} [most loaded grid point, r = {1:G4} mm]", nt, rTop * 1e3));
                int others = 0; string first = null;
                for (int m = 0; m < M; m++)
                {
                    if (m == MostLoaded || Hosts[m] == null) continue;
                    foreach (var w in Hosts[m].Warnings) if (!top.Warnings.Contains(w)) { others++; if (first == null) first = w; break; }
                }
                if (others > 0) host.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1} other grid point(s) gave warnings the most loaded point did not; the first: {2}", host.Label(what), others, first));
            }
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                "{0}: pointwise thin screen on the carried {1} profile from '{2}' ({3} grid points x {4} frequencies, CPU): each point runs the 1-D layer at its own intensity, so the beam gets the radial B (the Kerr lens) and the radial carrier density; the profile stays exact at its {6} stored frequencies (interpolation error {7:G2}); {5:G3} s",
                host.Label(what), Basis.Kind, Profile.Origin, M, Input.Grid.N, Seconds, Math.Max(MinCollapseSamples, Profile.Omega.Length), SpectralSamplingError));
            if (ComputeBackends.Current != null && !(ComputeBackends.Current is CpuBackend))
                host.Notes.Add(host.Label(what) + ": the pointwise screen ran on the CPU, not on the " + ComputeBackends.Current.Name + " back-end, which has no kernel for a thin screen at every grid point; the result is the CPU result, and the other nonlinear elements of the run still use " + ComputeBackends.Current.Name);
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, HashSet<string>> PerOwnerWarnings = new System.Runtime.CompilerServices.ConditionalWeakTable<object, HashSet<string>>();

        /// <summary>True the first time <paramref name="warning"/> is given for <paramref name="owner"/> (the element host's once-per-run owner; null: always).
        /// The points warn every time (<see cref="PointHost.WarnOwner"/> is null); this keeps a warning once per run, as on the 1-D path, deterministically.</summary>
        private static bool FirstForOwner(object owner, string warning)
        {
            // only the warnings that say they are given once per run ("stated once for all identical copies ..."); the others as the 1-D path gives them
            if (owner == null || warning.IndexOf("once for all identical copies", StringComparison.OrdinalIgnoreCase) < 0) return true;
            var d = PerOwnerWarnings.GetOrCreateValue(owner);
            lock (d) return d.Add(warning);
        }

        /// <summary>Spectrally weighted second-moment (1/e^2) radius of the input profile (m): x and y (equal on a radial grid).</summary>
        public (double Wx, double Wy) InputRadius() => Profile.SecondMomentRadius();

        /// <summary>The Kerr report: kerrBRad = <paramref name="b0"/> (on axis), coatingBeamAveragedBRad = k0 n2L sum w F I / sum w F (the fluence-weighted
        /// peak B over the points: B0 / 2 for a Gaussian), coatingKerrLensFocalLengthM = k w^2 / (4 B0) with k = n omega_0 / c (n = <paramref name="nMedium"/>, the index of the
        /// medium the beam goes on in: the incident medium after a reflection, the substrate after a face in transmission) and w the second-moment
        /// radius (on a cartesian grid w_x, and coatingKerrLensFocalLengthYM with w_y). Returns the focal length (x).</summary>
        public double ReportKerr(ICoatingSegmentHost host, double n2L, double b0, double nMedium, string what)
        {
            double w0 = Input.Grid.ReportOmega, k0 = w0 / PhysicalConstants.SpeedOfLightMPerS;
            double num = 0, den = 0;
            for (int m = 0; m < M; m++) { double wf = Basis.Weights[m] * FluenceIn[m]; num += wf * PeakIntensityIn[m]; den += wf; }
            double bAvg = den > 0 ? k0 * n2L * num / den : 0;
            var (wx, wy) = InputRadius();
            double k = nMedium * k0;
            double fx = b0 != 0 ? k * wx * wx / (4 * b0) : double.PositiveInfinity, fy = b0 != 0 ? k * wy * wy / (4 * b0) : double.PositiveInfinity;
            host.AddValue("kerrBRad", b0);
            host.AddValue("coatingBeamAveragedBRad", bAvg);
            if (!double.IsInfinity(fx) && !double.IsNaN(fx)) host.AddValue("coatingKerrLensFocalLengthM", fx);
            if (Basis.Kind != "radial" && !double.IsInfinity(fy) && !double.IsNaN(fy)) host.AddValue("coatingKerrLensFocalLengthYM", fy);
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                "{0}: B on axis {1:G4} rad, beam-averaged (fluence-weighted) {2:G4} rad; Kerr lens near the axis at the pulse peak f = k w^2 / (4 B0) = {3:G4} m (w = {4:G4} mm, n = {5:G6}){6}; the beam's second moment sees a weaker lens: about {7:G4} m for a Gaussian beam and a Gaussian pulse (4 sqrt(2) f: the Gaussian phase is flatter than its parabola away from the axis, and the pulse's wings see less than its peak)",
                host.Label(what), b0, bAvg, fx, wx * 1e3, nMedium, Basis.Kind != "radial" ? string.Format(CultureInfo.InvariantCulture, ", y: {0:G4} m (w_y = {1:G4} mm)", fy, wy * 1e3) : "", 4 * Math.Sqrt(2) * fx));
            return fx;
        }

        /// <summary>The carrier report: peakCarrierDensityM3 the largest over the points (Report already gives it), carrierRadiusM = sqrt(sum w rho / (pi rho_max)),
        /// the 1/e radius of a Gaussian density (w / sqrt(2 K) for K-photon carriers of a Gaussian beam of 1/e^2 radius w).</summary>
        public double ReportCarriers(ICoatingSegmentHost host, string key = "peakCarrierDensityM3")
        {
            double mx = 0, s = 0;
            for (int m = 0; m < M; m++)
            {
                if (Hosts[m] == null || !Hosts[m].Values.TryGetValue(key, out var v) || double.IsNaN(v)) continue;
                mx = Math.Max(mx, v); s += Basis.Weights[m] * v;
            }
            if (!(mx > 0)) return double.NaN;
            double r = Math.Sqrt(s / (Math.PI * mx));
            host.AddValue("carrierRadiusM", r);
            return r;
        }

        /// <summary>The value <paramref name="key"/> of each point (NaN where it gave none).</summary>
        public double[] PointValues(string key) => Hosts.Select(h => h != null && h.Values.TryGetValue(key, out var v) ? v : double.NaN).ToArray();
    }
}
