// Optimiser.cs -- the ask / tell optimiser interface, the iterator base every built-in solver derives from, the result types, the
// registry of named solvers and the driver loop with budget, checkpoint and resume (docs/reference/optimisation.md).
//
//   IOptimiser             Name; Start(Problem, OptimiserSettings, Budget); IReadOnlyList<double[]> Ask() (empty when Done);
//                          Tell(points, EvalResult[]); Done; Report (SolverReport); ChecksEvaluationBudget; SaveState() / LoadState(JsonObject)
//   IteratedOptimiser      base class: a solver is written as a sequential iterator, IEnumerable<double[][]> Steps(), that yields the
//                          points it needs and reads Results after the yield. Arithmetic and evaluation order stay those of the
//                          sequential algorithm, so same seed = same history whatever the threads. SaveState = the told batches (bit
//                          exact); LoadState replays them (Ask must give the recorded points again, else a mismatch error).
//   SolverReport           BestX, BestF, Trace (the solver's own best-cost history), Iterations, Converged, StopReason, Notes, Warnings,
//                          Minima (multistart), Evaluations
//   Evaluation             Index, Batch, X, Result (EvalResult), Replayed
//   OptimResult            Method, X, F, Best (EvalResult), Evaluations, Batches, History, StopReason, Converged, Iterations, Trace,
//                          Minima, Notes, Warnings, ElapsedS; ToJson()
//   MinimiseOptions        Checkpoint (path), CheckpointEvery (batches), Resume (state JSON), Key (must match on resume), OnBatch,
//                          Progress (return false to stop)
//   Optimisers             Register(name, factory, description, aliases), Create(name), Names, Describe(name);
//                          Minimise(Problem, string method, settings, budget, options) (wraps constrained problems);
//                          Minimise(Problem, IOptimiser, settings, budget, options); ReadState(path)
//   OptimState             Write / Check / Batches: the JSON state (format "ultrafast-optimiser-state"; doubles as 64-bit hex patterns)
//   OptimStateMismatchException   a state that does not fit (other key, method, n, seed, or different asks on replay)
// Determinism: one System.Random(seed) per solver; batches are told in ask order. Threads only evaluate the points of one batch.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Optimisation
{
    /// <summary>Why an optimisation stopped.</summary>
    public static class StopReasons
    {
        public const string Converged = "converged", MaxEvaluations = "maxEvaluations", MaxIterations = "maxIterations", MaxSeconds = "maxSeconds",
            Target = "target", Stall = "stall", Stopped = "stopped", NoProgress = "noProgress", Finished = "finished";
    }

    /// <summary>A local or global minimum found by a solver (multistart lists the distinct ones).</summary>
    public sealed class Minimum
    {
        public double[] X;
        public double F;
        /// <summary>Number of starts that ended in this minimum.</summary>
        public int Count = 1;
    }

    /// <summary>What a solver reports about its own search.</summary>
    public sealed class SolverReport
    {
        public double[] BestX;
        public double BestF = double.PositiveInfinity;
        /// <summary>The solver's own cost history (best cost per iteration, as the fitting plugin reports it).</summary>
        public List<double> Trace = new List<double>();
        public int Iterations;
        public bool Converged;
        public string StopReason;
        public List<string> Notes = new List<string>(), Warnings = new List<string>();
        public List<Minimum> Minima;
        public int Evaluations;
    }

    /// <summary>
    /// An ask / tell optimiser. The caller asks for a batch of points, evaluates all of them (in any order, on any number of threads) and
    /// tells the results back in the order of the points. <see cref="Optimisers.Minimise(Problem, IOptimiser, OptimiserSettings, Budget, MinimiseOptions)"/>
    /// is the usual driver; a host (Python, a lab loop) may drive an optimiser itself.
    /// </summary>
    public interface IOptimiser
    {
        string Name { get; }
        void Start(Problem problem, OptimiserSettings settings, Budget budget);
        /// <summary>The next points to evaluate; empty once <see cref="Done"/>. Asking again before telling returns the same points.</summary>
        IReadOnlyList<double[]> Ask();
        void Tell(IReadOnlyList<double[]> points, EvalResult[] results);
        bool Done { get; }
        SolverReport Report { get; }
        /// <summary>True when the solver stops by itself at Budget.MaxEvaluations (the driver then does not cut an iteration short).</summary>
        bool ChecksEvaluationBudget { get; }
        /// <summary>Everything needed to restore the solver after <see cref="Start"/> with the same problem and settings.</summary>
        JsonObject SaveState();
        void LoadState(JsonObject state);
    }

    /// <summary>
    /// Base of the built-in solvers: <see cref="Steps"/> is the sequential algorithm, written as an iterator that yields the points it
    /// needs (one batch) and reads <see cref="Results"/> after the yield. The state of a solver is the list of batches told so far:
    /// <see cref="LoadState"/> replays them bit for bit.
    /// </summary>
    public abstract class IteratedOptimiser : IOptimiser
    {
        protected Problem P;
        protected OptimiserSettings S;
        protected Budget B;
        /// <summary>Results of the last yielded batch, in the order of its points.</summary>
        protected EvalResult[] Results;
        private IEnumerator<double[][]> _it;
        private double[][] _pending;
        private bool _done;
        private readonly List<(double[][] X, EvalResult[] R)> _told = new List<(double[][], EvalResult[])>();

        public abstract string Name { get; }
        public SolverReport Report { get; private set; } = new SolverReport();
        public bool Done => _done;
        public virtual bool ChecksEvaluationBudget => true;
        /// <summary>True when the solver handles constraints G itself (no augmented-Lagrangian wrapper needed).</summary>
        public virtual bool HandlesConstraints => false;
        protected int Evaluations => Report.Evaluations;

        public virtual void Start(Problem problem, OptimiserSettings settings, Budget budget)
        {
            problem.Complete();
            P = problem; S = settings ?? new OptimiserSettings(); B = budget ?? Budget.Unlimited;
            Report = new SolverReport(); _told.Clear(); _pending = null; _done = false; Results = null;
            _it = Steps().GetEnumerator();
        }

        protected abstract IEnumerable<double[][]> Steps();

        public IReadOnlyList<double[]> Ask()
        {
            if (_it == null) throw new InvalidOperationException(Name + ": Ask before Start");
            if (_done) return new double[0][];
            if (_pending != null) return _pending;
            if (!_it.MoveNext()) { _done = true; _it.Dispose(); return new double[0][]; }
            var b = _it.Current;
            if (b == null || b.Length == 0) throw new InvalidOperationException(Name + ": the solver asked for an empty batch");
            _pending = b;
            return b;
        }

        public void Tell(IReadOnlyList<double[]> points, EvalResult[] results)
        {
            if (_pending == null) throw new InvalidOperationException(Name + ": Tell without a pending Ask");
            if (results == null || results.Length != _pending.Length) throw new ArgumentException(Name + ": " + (results?.Length ?? 0) + " results told for " + _pending.Length + " points");
            if (!ReferenceEquals(points, _pending) && !SameBits(points, _pending)) throw new ArgumentException(Name + ": the told points are not the asked points");
            for (int i = 0; i < results.Length; i++) if (results[i] == null) results[i] = EvalResult.Failed("no result");
            _told.Add((_pending.Select(x => (double[])x.Clone()).ToArray(), results.Select(r => r.Clone()).ToArray()));
            Report.Evaluations += results.Length;
            Results = results;
            _pending = null;
        }

        internal static bool SameBits(IReadOnlyList<double[]> a, IReadOnlyList<double[]> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Length != b[i].Length) return false;
                for (int k = 0; k < a[i].Length; k++) if (BitConverter.DoubleToInt64Bits(a[i][k]) != BitConverter.DoubleToInt64Bits(b[i][k])) return false;
            }
            return true;
        }

        public JsonObject SaveState() => OptimState.Write(Name, P.N, S.Seed, _told);

        public void LoadState(JsonObject state)
        {
            if (_it == null) throw new InvalidOperationException(Name + ": LoadState before Start");
            OptimState.Check(state, Name, P.N, S.Seed);
            int k = 0;
            foreach (var (x, r) in OptimState.Batches(state))
            {
                var ask = Ask();
                if (Done || !SameBits(ask, x)) throw new OptimStateMismatchException(Name + ": the saved state does not match this problem (batch " + k + " differs); start afresh or restore the original settings");
                Tell(ask, r);
                k++;
            }
        }

        // ------------------------------------------------------------------------------------------ helpers for solvers

        /// <summary>One point as a batch.</summary>
        protected static double[][] One(double[] x) => new[] { x };

        /// <summary>True (and the stop reason set) when the evaluation budget is used.</summary>
        protected bool OutOfBudget()
        {
            if (B.HasEvaluationLimit && Evaluations >= B.MaxEvaluations) { Report.StopReason = StopReasons.MaxEvaluations; return true; }
            return false;
        }

        /// <summary>Runs another optimiser inside this one: its asks are yielded, its tells get <see cref="Results"/> (or the transformed ones).</summary>
        protected IEnumerable<double[][]> Run(IOptimiser inner, Func<double[][], EvalResult[], EvalResult[]> transform = null)
        {
            while (true)
            {
                P.Cancel.ThrowIfCancellationRequested();
                var ask = inner.Ask();
                if (inner.Done) yield break;
                var pts = ask as double[][] ?? ask.ToArray();
                yield return pts;
                inner.Tell(ask, transform == null ? Results : transform(pts, Results));
            }
        }

        /// <summary>Records x as the best point if its value is lower.</summary>
        protected void Offer(double[] x, double f)
        {
            if (Report.BestX == null || f < Report.BestF) { Report.BestX = (double[])x.Clone(); Report.BestF = f; }
        }
    }

    /// <summary>One evaluated point of an optimisation.</summary>
    public sealed class Evaluation
    {
        public int Index, Batch;
        public double[] X;
        public EvalResult Result;
        /// <summary>True when the result came from a checkpoint (not evaluated in this run).</summary>
        public bool Replayed;
    }

    /// <summary>The result of an optimisation.</summary>
    public sealed class OptimResult
    {
        public string Method;
        /// <summary>The best point (optimiser coordinates): the lowest feasible F of the history (the solver's choice among equal values).</summary>
        public double[] X;
        public double F = double.PositiveInfinity;
        public EvalResult Best;
        public int Evaluations, Batches, Iterations, Replayed;
        public List<Evaluation> History = new List<Evaluation>();
        public string StopReason;
        public bool Converged;
        public List<double> Trace = new List<double>();
        public List<Minimum> Minima;
        public List<string> Notes = new List<string>(), Warnings = new List<string>();
        public double ElapsedS;

        public JsonObject ToJson(bool history = true)
        {
            var o = new JsonObject().Set("method", Method).Set("x", JsonValue.FromArray(X ?? new double[0])).Set("f", F).Set("evaluations", Evaluations)
                .Set("batches", Batches).Set("iterations", Iterations).Set("stopReason", StopReason).Set("converged", Converged).Set("elapsedS", ElapsedS)
                .Set("notes", JsonValue.FromArray(Notes)).Set("warnings", JsonValue.FromArray(Warnings));
            if (Replayed > 0) o.Set("replayed", Replayed);
            if (Best?.G != null) o.Set("g", JsonValue.FromArray(Best.G));
            if (Minima != null)
            {
                var m = new JsonArray();
                foreach (var mi in Minima) m.Add(new JsonObject().Set("x", JsonValue.FromArray(mi.X)).Set("f", mi.F).Set("count", mi.Count));
                o.Set("minima", m);
            }
            if (history)
            {
                var h = new JsonArray();
                foreach (var e in History)
                {
                    var r = new JsonObject().Set("x", JsonValue.FromArray(e.X)).Set("f", e.Result.F);
                    if (e.Result.G != null) r.Set("g", JsonValue.FromArray(e.Result.G));
                    if (e.Result.Error != null) r.Set("error", e.Result.Error);
                    h.Add(r);
                }
                o.Set("history", h);
            }
            return o;
        }
    }

    /// <summary>Options of the driver loop.</summary>
    public sealed class MinimiseOptions
    {
        /// <summary>File the state is written to (atomically) every <see cref="CheckpointEvery"/> batches and at the end; null = none.</summary>
        public string Checkpoint;
        public int CheckpointEvery = 1;
        /// <summary>A saved state to resume from (its batches are replayed without evaluating them).</summary>
        public JsonObject Resume;
        /// <summary>Identifies the problem (a hash of the inputs); a checkpoint with another key is refused.</summary>
        public string Key;
        /// <summary>Called after every batch (replayed ones too), in order, on the calling thread.</summary>
        public Action<IReadOnlyList<double[]>, EvalResult[], bool> OnBatch;
        /// <summary>Called after every batch with the result so far; return false to stop (stop reason "stopped").</summary>
        public Func<OptimResult, bool> Progress;
    }

    /// <summary>The registry of named optimisers and the driver loop.</summary>
    public static class Optimisers
    {
        private sealed class Entry { public string Name, Description; public Func<IOptimiser> Factory; }
        private static readonly Dictionary<string, Entry> Map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static Optimisers()
        {
            Register("nelderMead", () => new NelderMeadOptimiser(), "Nelder-Mead simplex (local, derivative-free; the default)", "nm", "simplex");
            Register("cmaes", () => new CmaEsOptimiser(), "CMA-ES (global, derivative-free, copes with noise; many evaluations)", "cma", "cma-es");
            Register("de", () => new DifferentialEvolutionOptimiser(), "differential evolution, jDE (global, derivative-free; native feasibility-first constraints)", "jde", "differentialEvolution");
            Register("lbfgsb", () => new LbfgsbOptimiser(), "L-BFGS-B, bound-constrained quasi-Newton with central-difference gradients (local, smooth objectives)", "lbfgs", "l-bfgs-b", "bfgs");
            Register("multistart", () => new MultistartOptimiser(), "multistart: Sobol starts, a local solver from each, distinct minima listed", "ms");
            Register("bayesian", () => new BayesianGpOptimiser(), "Bayesian optimisation (Gaussian process, expected improvement; few evaluations)", "bo", "gp", "bayesianOptimisation", "bayesianOptimization");
            Register("levenbergMarquardt", () => new LevenbergMarquardtOptimiser(), "Levenberg-Marquardt (local least squares; needs residuals)", "lm");
        }

        /// <summary>Adds (or replaces) a named optimiser. Thread-safe.</summary>
        public static void Register(string name, Func<IOptimiser> factory, string description = "", params string[] aliases)
        {
            if (string.IsNullOrEmpty(name) || factory == null) throw new ArgumentException("Optimisers.Register: a name and a factory are needed");
            lock (Map)
            {
                Map[name] = new Entry { Name = name, Description = description ?? "", Factory = factory };
                foreach (var a in aliases ?? new string[0]) Aliases[Norm(a)] = name;
                Aliases[Norm(name)] = name;
            }
        }

        private static string Norm(string s) => (s ?? "").Replace("-", "").Replace("_", "").Replace(" ", "").ToLowerInvariant();

        public static IReadOnlyList<string> Names { get { lock (Map) return Map.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList(); } }

        /// <summary>The canonical name of a solver name or alias, or null.</summary>
        public static string Resolve(string name)
        {
            lock (Map)
            {
                if (name != null && Map.ContainsKey(name)) return Map[name].Name;
                return Aliases.TryGetValue(Norm(name), out var n) ? n : null;
            }
        }

        public static string Describe(string name) { lock (Map) { var n = Resolve(name); return n == null ? null : Map[n].Description; } }

        public static IOptimiser Create(string name)
        {
            var n = Resolve(name) ?? throw new ArgumentException("unknown optimiser \"" + name + "\" (" + string.Join(", ", Names) + ")");
            lock (Map) return Map[n].Factory();
        }

        /// <summary>
        /// Minimises with a named solver. A problem with constraints (Problem.Constraints &gt; 0) is solved by the solver itself when it
        /// handles them (differential evolution, feasibility-first), else through an augmented-Lagrangian or penalty wrapper.
        /// </summary>
        public static OptimResult Minimise(Problem problem, string method, OptimiserSettings settings = null, Budget budget = null, MinimiseOptions options = null)
        {
            settings = settings ?? new OptimiserSettings();
            var opt = Create(method ?? "nelderMead");
            if (problem.Constraints > 0)
            {
                bool native = opt is IteratedOptimiser it && it.HandlesConstraints && (settings.ConstraintMode == ConstraintMode.Auto || settings.ConstraintMode == ConstraintMode.FeasibilityFirst);
                if (!native)
                {
                    if (settings.ConstraintMode == ConstraintMode.FeasibilityFirst) throw new ArgumentException("constraint mode feasibilityFirst needs the de solver (" + opt.Name + " does not support it); use augmentedLagrangian or penalty");
                    string m = method ?? "nelderMead";
                    opt = new ConstrainedOptimiser(() => Create(m), settings.ConstraintMode == ConstraintMode.Penalty);
                }
            }
            return Minimise(problem, opt, settings, budget, options);
        }

        /// <summary>The driver loop: asks, evaluates the whole batch through Problem.Objective, tells, until the solver is done or the budget is used.</summary>
        public static OptimResult Minimise(Problem problem, IOptimiser opt, OptimiserSettings settings = null, Budget budget = null, MinimiseOptions options = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            settings = settings ?? new OptimiserSettings(); budget = budget ?? Budget.Unlimited; options = options ?? new MinimiseOptions();
            problem.Complete();
            opt.Start(problem, settings, budget);
            var res = new OptimResult { Method = opt.Name };
            double tol = problem.ConstraintTolerance;
            int bestIdx = -1; double stallRef = double.PositiveInfinity; int stall = 0;
            bool Better(EvalResult a, EvalResult b)
            {
                double va = a.Violation(tol), vb = b.Violation(tol);
                if (va == 0 && vb == 0) return a.Value < b.Value;
                if (va == 0 || vb == 0) return va == 0;
                return va < vb;
            }
            void Record(IReadOnlyList<double[]> pts, EvalResult[] r, bool replayed)
            {
                for (int i = 0; i < pts.Count; i++)
                {
                    var e = new Evaluation { Index = res.History.Count, Batch = res.Batches, X = (double[])pts[i].Clone(), Result = r[i], Replayed = replayed };
                    res.History.Add(e);
                    if (bestIdx < 0 || Better(r[i], res.History[bestIdx].Result)) bestIdx = e.Index;
                }
                res.Batches++; res.Evaluations = res.History.Count;
                if (replayed) res.Replayed += pts.Count;
                double fb = res.History[bestIdx].Result.Value;
                if (res.History[bestIdx].Result.Violation(tol) == 0 && fb < stallRef - budget.Tolerance * Math.Abs(stallRef)) { stallRef = fb; stall = 0; } else stall++;
                options.OnBatch?.Invoke(pts, r, replayed);
            }
            void Checkpoint()
            {
                if (options.Checkpoint == null) return;
                var st = opt.SaveState();
                if (options.Key != null) st.Set("key", options.Key);
                st.Set("evaluations", res.Evaluations);
                WriteAtomic(options.Checkpoint, st.ToJson(true));
            }
            if (options.Resume != null)
            {
                if (options.Key != null && options.Resume.GetString("key", null) != options.Key) throw new OptimStateMismatchException("checkpoint: it belongs to another problem (inputs changed); delete it or point checkpoint elsewhere");
                opt.LoadState(options.Resume);
                foreach (var (x, r) in OptimState.Batches(options.Resume)) Record(x, r, true);
                if (res.Replayed > 0) res.Notes.Add("resumed from a checkpoint: " + res.Replayed + " evaluations replayed without running them");
            }
            string stop = null;
            int sinceCheckpoint = 0;
            while (true)
            {
                problem.Cancel.ThrowIfCancellationRequested();
                bool feasibleBest = bestIdx >= 0 && res.History[bestIdx].Result.Violation(tol) == 0;
                if (budget.MaxSeconds > 0 && !double.IsInfinity(budget.MaxSeconds) && sw.Elapsed.TotalSeconds >= budget.MaxSeconds) { stop = StopReasons.MaxSeconds; break; }
                if (!double.IsNaN(budget.TargetF) && feasibleBest && res.History[bestIdx].Result.Value <= budget.TargetF) { stop = StopReasons.Target; break; }
                if (budget.Stall > 0 && stall >= budget.Stall) { stop = StopReasons.Stall; break; }
                if (!opt.ChecksEvaluationBudget && budget.HasEvaluationLimit && res.Evaluations >= budget.MaxEvaluations) { stop = StopReasons.MaxEvaluations; break; }
                var pts = opt.Ask();
                if (opt.Done) break;
                var r = new EvalResult[pts.Count];
                problem.Objective.Evaluate(pts, r);
                for (int i = 0; i < r.Length; i++) if (r[i] == null) r[i] = EvalResult.Failed("the objective gave no result");
                opt.Tell(pts, r);
                Record(pts, r, false);
                if (++sinceCheckpoint >= Math.Max(1, options.CheckpointEvery)) { Checkpoint(); sinceCheckpoint = 0; }
                if (options.Progress != null)
                {
                    Fill(res, opt, bestIdx, tol); res.ElapsedS = sw.Elapsed.TotalSeconds;
                    if (!options.Progress(res)) { stop = StopReasons.Stopped; break; }
                }
            }
            Checkpoint();
            Fill(res, opt, bestIdx, tol);
            var rep = opt.Report;
            res.StopReason = stop ?? rep.StopReason ?? (rep.Converged ? StopReasons.Converged : StopReasons.Finished);
            res.Converged = stop == null && rep.Converged;
            res.Notes.AddRange(rep.Notes); res.Warnings.AddRange(rep.Warnings);
            if (res.Best != null && res.Best.Violation(tol) > 0) res.Warnings.Add("no feasible point found: the result is the point of least constraint violation (" + res.Best.Violation(tol).ToString("G3", CultureInfo.InvariantCulture) + ")");
            res.ElapsedS = sw.Elapsed.TotalSeconds;
            return res;
        }

        private static void Fill(OptimResult res, IOptimiser opt, int bestIdx, double tol)
        {
            var rep = opt.Report;
            res.Iterations = rep.Iterations; res.Trace = rep.Trace; res.Minima = rep.Minima;
            if (bestIdx < 0) return;
            var best = res.History[bestIdx];
            res.X = best.X; res.Best = best.Result; res.F = best.Result.Value;
            // the solver's choice among equal values (e.g. the Nelder-Mead simplex best)
            if (rep.BestX != null && rep.BestF == res.F && best.Result.G == null)
            {
                var hit = res.History.FirstOrDefault(e => IteratedOptimiser.SameBits(new[] { e.X }, new[] { rep.BestX }));
                if (hit != null && hit.Result.Value == res.F) { res.X = hit.X; res.Best = hit.Result; }
            }
        }

        internal static void WriteAtomic(string path, string text)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            File.WriteAllText(tmp, text);
            if (File.Exists(path)) File.Replace(tmp, path, null);   // one step: the old file stays until the new one is in place
            else File.Move(tmp, path);
        }

        /// <summary>A saved optimiser state (checkpoint file), or null when the file does not exist.</summary>
        public static JsonObject ReadState(string path) => File.Exists(path) ? JsonValue.ParseFile(path).AsObject() : null;
    }

    /// <summary>A saved optimiser state that does not fit the run it is loaded into (other problem, method, seed, or a solver that asks
    /// other points than were saved).</summary>
    public sealed class OptimStateMismatchException : InvalidOperationException
    {
        public OptimStateMismatchException(string message) : base(message) { }
    }

    /// <summary>The JSON form of an optimiser's state: its told batches with every double as its 64-bit pattern (hex), so a replay is exact.</summary>
    public static class OptimState
    {
        public const string Format = "ultrafast-optimiser-state";

        private static string Hex(double v) => BitConverter.DoubleToInt64Bits(v).ToString("x16");
        private static double Dbl(string h) => BitConverter.Int64BitsToDouble(long.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        private static string Hexes(double[] a) => a == null ? null : string.Join(",", a.Select(Hex));
        private static double[] Dbls(string s) => s == null ? null : s.Length == 0 ? new double[0] : s.Split(',').Select(Dbl).ToArray();

        public static JsonObject Write(string method, int n, int seed, IEnumerable<(double[][] X, EvalResult[] R)> batches)
        {
            var arr = new JsonArray();
            foreach (var (x, r) in batches)
            {
                var res = new JsonArray();
                foreach (var e in r)
                {
                    var o = new JsonObject().Set("f", Hex(e.F));
                    if (e.R != null) o.Set("r", Hexes(e.R));
                    if (e.G != null) o.Set("g", Hexes(e.G));
                    if (e.Error != null) o.Set("error", e.Error);
                    if (e.Outputs != null) o.Set("outputs", Hexes(e.Outputs));
                    res.Add(o);
                }
                arr.Add(new JsonObject().Set("x", JsonValue.FromArray(x.Select(Hexes))).Set("results", res));
            }
            return new JsonObject().Set("format", Format).Set("method", method).Set("n", n).Set("seed", seed).Set("batches", arr);
        }

        public static void Check(JsonObject state, string method, int n, int seed)
        {
            if (state.GetString("format", "") != Format) throw new OptimStateMismatchException("optimiser state: not an " + Format + " document");
            if (!string.Equals(state.GetString("method", ""), method, StringComparison.OrdinalIgnoreCase) || state.GetInt("n", -1) != n || state.GetInt("seed", int.MinValue) != seed)
                throw new OptimStateMismatchException("optimiser state: saved for method " + state.GetString("method", "?") + ", n = " + state.GetInt("n", -1) + ", seed " + state.GetInt("seed", 0)
                    + "; this run is " + method + ", n = " + n + ", seed " + seed);
        }

        public static IEnumerable<(double[][] X, EvalResult[] R)> Batches(JsonObject state)
        {
            foreach (var b in state.GetArray("batches") ?? new JsonArray())
            {
                var bo = b.AsObject();
                var x = bo.GetArray("x").Select(v => Dbls(v.AsString())).ToArray();
                var r = bo.GetArray("results").Select(v =>
                {
                    var o = v.AsObject();
                    return new EvalResult { F = Dbl(o.GetString("f")), R = Dbls(o.GetString("r", null)), G = Dbls(o.GetString("g", null)), Error = o.GetString("error", null), Outputs = Dbls(o.GetString("outputs", null)) };
                }).ToArray();
                yield return (x, r);
            }
        }
    }
}
