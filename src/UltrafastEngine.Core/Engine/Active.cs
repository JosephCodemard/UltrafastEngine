using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Transverse;

namespace UltrafastEngine.Engine
{
    /// <summary>
    /// An element that is more than "linear terms + one nonlinear segment": a spatial bulk element, a chi(2)
    /// crystal, a user callback, a lens acting on the transverse profile, (2.2) a gain medium... It receives the
    /// main beam and returns the main beam -- possibly on a new grid with a new carrier -- and may record
    /// by-products and energy-budget entries through the <see cref="ActiveContext"/>.
    /// </summary>
    public interface IActiveElement
    {
        string Kind { get; }
        string Description { get; }
        /// <summary>Nominal carrier of the beam leaving the element (rad/s), NaN if unchanged. Used at compile time
        /// so that later elements (waveplates, chirped mirrors, Gaussian beams) default to the right wavelength.</summary>
        double OutputOmega0 { get; }
        /// <summary>True if the element keeps the carried transverse profile physically valid (it propagates or
        /// transforms it itself, or does not change it).</summary>
        bool TransverseAware { get; }
        PulseField Execute(ActiveContext ctx, PulseField input);
    }

    /// <summary>What an active element can see and report during execution.</summary>
    public sealed class ActiveContext
    {
        public CompiledRun Run { get; set; }
        public CompiledElement Element { get; set; }
        public ElementRecord Record { get; set; }
        public RunResult Result { get; set; }
        public int Index { get; set; }
        /// <summary>The input port the pulse is on (null: the default port).</summary>
        public string InputPort { get; set; }
        /// <summary>Oblique coated faces whose angle-resolved factor the element applies to its own field (a spatial bulk element; null: none).</summary>
        public List<(InterfaceTerm Term, bool Scalar)> EntryFaces { get; set; }
        public List<(InterfaceTerm Term, bool Scalar)> ExitFaces { get; set; }
        /// <summary>The path this pulse is on; null outside the graph scheduler is not used, the executor always sets it.</summary>
        public PathLedger Path { get; set; }
        /// <summary>The carrier phase of the output is this multiple of the input's (2 for a second harmonic).</summary>
        public double PathPhaseFactor { get; set; } = 1;
        /// <summary>The output's carrier phase cannot be stated on this path.</summary>
        public bool PhaseLost { get; set; }
        /// <summary>True in a Branched system, where the scheduler routes by-products and books unused ports.</summary>
        public bool InGraph { get; set; }
        /// <summary>Lab arrival time of the co-moving frame at the element entrance (s).</summary>
        public double ArrivalS { get; set; }
        public Action<double> Progress { get; set; }
        public CancellationToken Cancel { get; set; }
        /// <summary>Linear dispersion of the element for the main beam (adds to arrival time and system dispersion).</summary>
        public DispersionPoint Own { get; set; }
        /// <summary>Returns a grid sized for the elements after this one, related exactly to the given pulse's grid.</summary>
        public Func<PulseField, FrequencyGrid> DownstreamGrid { get; set; }
        public Dictionary<string, PulseField> Byproducts { get; } = new Dictionary<string, PulseField>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The background a solver uses instead of its own, when the executor has taken its narrow lines out.</summary>
        public List<Physics.LinearTerm> BackgroundOverride { get; set; }
        /// <summary>Tilt (rad, x) of each by-product, where it differs from the path's.</summary>
        public Dictionary<string, double> ByproductTiltXRad { get; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Energy leaving (positive) or entering (negative) the main beam, by mechanism.</summary>
        public void Energy(string mechanism, double joules)
        {
            if (Math.Abs(joules) < 1e-30 || Math.Abs(joules) < 1e-12 * Math.Abs(Record.EnergyInJ)) return;
            Record.LossJ.TryGetValue(mechanism, out double v);
            Record.LossJ[mechanism] = v + joules;
        }

        public void Byproduct(string field, PulseField p) => Byproducts[field] = p;
        public void Note(string s) => Record.Notes.Add(s);
    }

    // ============================================================================================ user element

    /// <summary>
    /// What a user element callback sees: the main beam's spectrum (absolute omega, ascending) with writable
    /// real/imaginary parts of Ax and Ay (sqrt(W) per bin, the engine's spectral convention), the co-moving time
    /// axis, and the element's JSON parameters. Write the new spectrum into the same arrays.
    /// </summary>
    public sealed class UserElementContext
    {
        public double[] Omega { get; set; }
        public double[] T { get; set; }
        public double Omega0 { get; set; }
        public double DtS { get; set; }
        public double[] AxRe { get; set; }
        public double[] AxIm { get; set; }
        public double[] AyRe { get; set; }
        public double[] AyIm { get; set; }
        public double ArrivalS { get; set; }
        public string ElementId { get; set; }
        public string ParamsJson { get; set; }
        /// <summary>True in the second, diagnostic call the engine makes when the callback changes the group delay: the grid is up to eight times
        /// finer about the spectral peak (the time window as many times longer) and the returned field is only used to look for a wrapped
        /// delay. A callback that keeps state, counts calls or records data must leave it unchanged when this is true.</summary>
        public bool IsProbe { get; set; }
        public int N => Omega?.Length ?? 0;
    }

    public sealed class UserElement : IActiveElement
    {
        private readonly ElementCallback _cb; private readonly string _name, _params;
        public UserElement(string name, ElementCallback cb, string paramsJson) { _name = name; _cb = cb; _params = paramsJson ?? "{}"; }
        public string Kind => "user";
        public string Description => "user element @" + _name;
        public double OutputOmega0 => double.NaN;
        public bool TransverseAware => false;

        public PulseField Execute(ActiveContext ctx, PulseField p)
        {
            int n = p.Grid.N;
            var c = new UserElementContext
            {
                Omega = (double[])p.Grid.OmegaAbsolute.Clone(), T = (double[])p.Grid.Time.Clone(), Omega0 = p.Grid.OmegaCenter, DtS = p.Grid.DTime,
                AxRe = p.Ax.Select(z => z.Real).ToArray(), AxIm = p.Ax.Select(z => z.Imaginary).ToArray(),
                AyRe = p.Ay.Select(z => z.Real).ToArray(), AyIm = p.Ay.Select(z => z.Imaginary).ToArray(),
                ArrivalS = ctx.ArrivalS, ElementId = ctx.Element.Id, ParamsJson = _params
            };
            double e0 = p.TotalEnergyJ();
            _cb(c);
            var ax = new Complex[n]; var ay = new Complex[n];
            for (int i = 0; i < n; i++) { ax[i] = new Complex(c.AxRe[i], c.AxIm[i]); ay[i] = new Complex(c.AyRe[i], c.AyIm[i]); }
            var q = p.WithSpectrum(ax, ay);
            if (ax.Concat(ay).Any(z => double.IsNaN(z.Real) || double.IsNaN(z.Imaginary)))
                throw new InvalidOperationException("user element '" + ctx.Element.Id + "' returned NaN values");
            ctx.Energy("user", e0 - q.TotalEnergyJ());
            CheckDelay(ctx, p, c, ax, ay);
            return q;
        }

        /// <summary>A delay outside the time window wraps, and on the run's own frequency samples it cannot be told from a shorter one.
        /// When the callback changes the group delay, it is called once more on a grid up to eight times finer about the spectral peak (window
        /// as many times longer; four or two for a spectrum wider than n/8 bins); a delay beyond half the run's window is reported, of the
        /// pulse as a whole or of more than 1e-3 of its energy (a strong chirp). The result of the run is not changed.</summary>
        private void CheckDelay(ActiveContext ctx, PulseField p, UserElementContext first, Complex[] ax, Complex[] ay)
        {
            int n = p.Grid.N;
            if (ctx.Record == null || n < 16) return;
            double dt = p.Grid.DTime, window = n * dt, dw = 2 * Math.PI / window;
            double Power(Complex[] a) => a.Sum(z => z.Real * z.Real + z.Imaginary * z.Imaginary);
            bool useY = Power(p.Ay) > Power(p.Ax);
            var input = useY ? p.Ay : p.Ax;
            // group delay of the transfer function H = out / in: A(t) = sum A(W) exp(-i W t), so a delay tau is exp(+i W tau)
            double Delay(Complex[] a, Complex[] o, double step)
            {
                Complex sum = Complex.Zero; Complex last = Complex.Zero;
                for (int i = 0; i < a.Length; i++)
                {
                    var h = o[i] * Complex.Conjugate(a[i]);
                    sum += h * Complex.Conjugate(last); last = h;
                }
                return sum.Magnitude > 0 ? sum.Phase / step : 0;
            }
            // rms group delay over the spectrum, weighted by |H_k| |H_k-1|: a chirp with no mean delay changes the delay too
            double Spread(Complex[] a, Complex[] o)
            {
                double sum = 0, weight = 0;
                for (int i = 1; i < a.Length; i++)
                {
                    var h = o[i] * Complex.Conjugate(a[i]) * Complex.Conjugate(o[i - 1] * Complex.Conjugate(a[i - 1]));
                    double m = h.Magnitude, tauI = h.Phase / dw;
                    sum += m * tauI * tauI; weight += m;
                }
                return weight > 0 ? Math.Sqrt(sum / weight) : 0;
            }
            var output = useY ? ay : ax;
            if (Math.Abs(Delay(input, output, dw)) <= 2 * dt && Spread(input, output) <= 2 * dt) return;

            int peak = 0; double top = 0;
            for (int i = 0; i < n; i++) if (input[i].Magnitude > input[peak].Magnitude) peak = i;
            top = input[peak].Magnitude * input[peak].Magnitude;
            // the finest probe (up to 8 times) whose n samples still cover the spectrum above 1e-4 of its peak
            int reach = 0;
            for (int i = 0; i < n; i++) if (input[i].Magnitude * input[i].Magnitude > 1e-4 * top) reach = Math.Max(reach, Math.Abs(i - peak));
            int fineness = reach <= n / 16 ? 8 : reach <= n / 8 ? 4 : 2;
            var w = p.Grid.OmegaAbsolute;
            var fine = new double[n]; var re = new[] { new double[n], new double[n] }; var im = new[] { new double[n], new double[n] };
            for (int i = 0; i < n; i++)
            {
                double at = Math.Max(0, Math.Min(n - 1, peak + (i - n / 2) / (double)fineness));
                int k = Math.Min(n - 2, (int)Math.Floor(at)); double u = at - k;
                fine[i] = w[peak] + (i - n / 2) * dw / fineness;
                var x = p.Ax[k] * (1 - u) + p.Ax[k + 1] * u; var y = p.Ay[k] * (1 - u) + p.Ay[k + 1] * u;
                re[0][i] = x.Real; im[0][i] = x.Imaginary; re[1][i] = y.Real; im[1][i] = y.Imaginary;
            }
            var probe = new UserElementContext
            {
                Omega = fine, T = p.Grid.Time.Select(t => fineness * t).ToArray(), Omega0 = first.Omega0, DtS = fineness * dt,
                AxRe = (double[])re[0].Clone(), AxIm = (double[])im[0].Clone(), AyRe = (double[])re[1].Clone(), AyIm = (double[])im[1].Clone(),
                ArrivalS = first.ArrivalS, ElementId = first.ElementId, ParamsJson = first.ParamsJson, IsProbe = true
            };
            _cb(probe);
            string called = "the user callback @" + _name + " changes the group delay, so it was called a second time on a finer frequency grid to look for a delay that wraps round the time window (ctx.IsProbe / ctx.is_probe is true in that call); the result is not changed";
            if (!ctx.Record.Notes.Contains(called)) ctx.Record.Notes.Add(called);
            int c = useY ? 1 : 0;
            var before = new Complex[n]; var after = new Complex[n];
            for (int i = 0; i < n; i++)
            {
                before[i] = new Complex(re[c][i], im[c][i]);
                after[i] = useY ? new Complex(probe.AyRe[i], probe.AyIm[i]) : new Complex(probe.AxRe[i], probe.AxIm[i]);
            }
            double step = dw / fineness, tau = Delay(before, after, step);
            // the delay of each pair of samples: a delay that varies with frequency (a chirp) wraps the wings while the mean stays inside
            var each = new double[n]; var power = new double[n]; double total = 0, outside = 0, largest = 0;
            for (int i = 1; i < n; i++)
            {
                var h = after[i] * Complex.Conjugate(before[i]) * Complex.Conjugate(after[i - 1] * Complex.Conjugate(before[i - 1]));
                each[i] = h.Phase / step;
                power[i] = after[i].Real * after[i].Real + after[i].Imaginary * after[i].Imaginary;
                total += power[i];
                // an isolated jump (a phase step or a sign change) is not a delay: the neighbouring pair must agree
                if (i > 1 && Math.Abs(each[i] - each[i - 1]) < window / 4 && Math.Abs(each[i]) > window / 2) { outside += power[i]; largest = Math.Max(largest, Math.Abs(each[i])); }
            }
            string msg;
            if (Math.Abs(tau) > window / 2)
                msg = string.Format(CultureInfo.InvariantCulture, "the user callback @{0} delays the pulse by about {1:G3} ps, more than half the {2:G3} ps time window, so it has wrapped round to the wrong time; set grid.windowS to at least {3:G3} (seconds)",
                    _name, tau * 1e12, window * 1e12, 2.5 * Math.Abs(tau));
            else if (outside > 1e-3 * total)
                msg = string.Format(CultureInfo.InvariantCulture, "the user callback @{0} spreads the pulse over group delays up to {1:G3} ps: {2:G3} % of the energy is delayed by more than half the {3:G3} ps time window, so it has wrapped round to the wrong time; set grid.windowS to at least {4:G3} (seconds)",
                    _name, largest * 1e12, 100 * outside / total, window * 1e12, 2.5 * largest);
            else return;
            if (!ctx.Record.TermWarnings.Contains(msg)) { ctx.Record.TermWarnings.Add(msg); ctx.Record.Notes.Add(msg); }
        }
    }

    // ============================================================================================ lens

    /// <summary>
    /// Thin lens (or curved mirror, f = R/2) acting on the carried transverse profile: phase -k r^2 / 2f. With a
    /// lens material the focal length follows (n(omega0) - 1) / (n(omega) - 1) (chromatic focal shift). Without
    /// a carried profile it only records a note (1-D elements take their beam size from their own beam models).
    /// </summary>
    public sealed class LensElement : IActiveElement, IReportsCarrierPhase
    {
        private readonly double _f, _w0; private readonly Material _lensMat, _medium;
        public LensElement(double focalLengthM, Material lensMaterial, Material medium, double referenceOmega)
        { _f = focalLengthM; _lensMat = lensMaterial; _medium = medium; _w0 = referenceOmega; }
        public string Kind => "lens";
        public string Description => string.Format(CultureInfo.InvariantCulture, "thin lens f = {0:G5} m{1}", _f, _lensMat != null ? " (" + _lensMat.Name + ", chromatic)" : "");
        public double OutputOmega0 => double.NaN;
        public bool TransverseAware => true;

        public double FocalLengthAt(double w)
        {
            if (_lensMat == null) return _f;
            double n0 = _lensMat.IndexAt(_w0), n = _lensMat.IndexAt(w), m0 = _medium?.IndexAt(_w0) ?? 1, m = _medium?.IndexAt(w) ?? 1;
            return _f * (n0 - m0) / (n - m);
        }

        public PulseField Execute(ActiveContext ctx, PulseField p)
        {
            if (p.Profile == null) { ctx.Note("lens: no transverse profile carried (1-D beam) -- the lens only matters to spatial elements downstream"); return p; }
            var q = p.WithSpectrum(p.Ax, p.Ay);
            q.Profile = TransverseOps.ApplyLens(p.Profile, FocalLengthAt, w => _medium?.IndexAt(w) ?? 1.0);
            return q;
        }
    }
}
