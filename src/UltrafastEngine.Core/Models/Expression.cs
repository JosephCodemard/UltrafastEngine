using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UltrafastEngine.Models
{
    /// <summary>
    /// A compiled, vectorised math expression, e.g. <c>"n2*I + 1e-4*sin(2*pi*t_lab/3e-15)"</c>.
    ///
    /// Used for the "expression" form of every overridable model (refractive index, time-domain response,
    /// aberrations, transmission curves...). Expressions are stored as text in the system file / run spec,
    /// so they travel with the data, and they are evaluated over whole arrays at once (one call per solver
    /// step), so they are fast enough for the inner loop. Implemented as a small parser + tree evaluator --
    /// no Reflection.Emit / LINQ-expression compilation, so it works identically under NativeAOT.
    ///
    /// Syntax: numbers (1, 2.5, 1e-3), variables, parameters, + - * / and ^ or ** (power, right-assoc),
    /// unary minus, comparisons (&lt; &lt;= &gt; &gt;= == !=, giving 1 or 0), &amp;&amp; ||, and functions:
    /// sin cos tan asin acos atan atan2 sinh cosh tanh exp log log10 sqrt abs sign floor ceil round
    /// pow min max hypot step(x) (Heaviside) if(cond, a, b) gauss(x, sigma) sech(x) clamp(x, lo, hi),
    /// log1p(x) = ln(1 + x) and expm1(x) = e^x - 1 (accurate for small x).
    /// Constants: pi, e, c (speed of light, m/s), eps0, mu0, h, hbar, kB, qe.
    ///
    /// Signals (Models/Signals.cs, compiled with an <see cref="ISignalResolver"/>): a bare signal name V is the signal on the expression's
    /// own time axis (t_lab, or t for a co-moving signal, when the expression declares t_lab; t = 0 otherwise); V(x) applies the signal to
    /// x (s). A constant signal is a number. A perPass signal reads the pass number (bare: V(pass); V(k): the value of pass k) and a
    /// byElement signal the element the value is for (bare only); both need an expression that declares the variable pass (index and
    /// attenuation overrides), and an expression elsewhere that reads one is an error.
    /// <see cref="UsedVariables"/> and <see cref="UsedSignals"/> say what the expression reads.
    ///
    /// <see cref="ToScalarProgram"/> compiles the tree into a <see cref="ScalarProgram"/>: a flat stack machine that evaluates one sample
    /// without allocating (rate equations evaluated per sample inside a time loop), with the same arithmetic as <see cref="Evaluate(IReadOnlyDictionary{string, double[]}, int)"/>.
    /// </summary>
    public sealed class CompiledExpression
    {
        public string Text { get; }
        public IReadOnlyList<string> Variables { get; }
        /// <summary>The declared variables the expression reads (a bare signal reads its time variable).</summary>
        public IReadOnlyCollection<string> UsedVariables { get; }
        /// <summary>The signals the expression reads.</summary>
        public IReadOnlyCollection<string> UsedSignals { get; }
        private readonly Node _root;

        private CompiledExpression(string text, IReadOnlyList<string> variables, Node root, IReadOnlyCollection<string> usedVariables, IReadOnlyCollection<string> usedSignals)
        {
            Text = text;
            Variables = variables;
            _root = root;
            UsedVariables = usedVariables;
            UsedSignals = usedSignals;
        }

        /// <summary>Compile <paramref name="text"/>. Identifiers that are neither declared variables, signals, parameters
        /// nor built-in constants are an error that lists the declared variables and signals (caught at load time, not mid-run).</summary>
        public static CompiledExpression Compile(string text, IEnumerable<string> variables, IReadOnlyDictionary<string, double> parameters = null) => Compile(text, variables, parameters, null);

        /// <summary>As above, with the signals of <paramref name="signals"/> readable as V or V(x).</summary>
        public static CompiledExpression Compile(string text, IEnumerable<string> variables, IReadOnlyDictionary<string, double> parameters, ISignalResolver signals)
        {
            var vars = variables?.ToList() ?? new List<string>();
            var parser = new Parser(text, vars, parameters ?? new Dictionary<string, double>(), signals);
            var root = parser.ParseAll();
            return new CompiledExpression(text, vars, root, parser.UsedVars.OrderBy(x => x, StringComparer.Ordinal).ToList(), parser.UsedSignals.OrderBy(x => x, StringComparer.Ordinal).ToList());
        }

        /// <summary>True for the names of built-in functions and constants (a signal may not take one).</summary>
        public static bool IsReservedName(string name) => Parser.IsReserved(name);

        /// <summary>Evaluate over <paramref name="n"/> points. <paramref name="bindings"/> maps each declared
        /// variable to either an array of length n or a 1-element array (broadcast scalar).</summary>
        public double[] Evaluate(IReadOnlyDictionary<string, double[]> bindings, int n) => Evaluate(bindings, n, null);

        /// <summary>As above; <paramref name="signals"/> (may be null) replaces the compiled signals of the same name, such as the
        /// callback signals a propagator sampled once for the element (<see cref="SignalSet.SampleCallbacks"/>).</summary>
        public double[] Evaluate(IReadOnlyDictionary<string, double[]> bindings, int n, ISignalResolver signals)
        {
            var ctx = new Ctx(bindings, n, Variables) { Signals = signals };
            var v = _root.Eval(ctx);
            if (v.Length == n) return v;
            var r = new double[n];
            for (int i = 0; i < n; i++) r[i] = v[0];
            return r;
        }

        /// <summary>The expression with every operand and intermediate value rounded to float (subnormals to zero, as a GPU flushes them):
        /// what a single-precision device kernel computes, used to refuse coefficients outside the float range.</summary>
        public double[] EvaluateSinglePrecision(IReadOnlyDictionary<string, double[]> bindings, int n, ISignalResolver signals = null)
        {
            var c = new Ctx(bindings, n, Variables) { Signals = signals, Single = true };
            var v = _root.Eval(c);
            var r = new double[n];
            for (int i = 0; i < n; i++) r[i] = ToSingle(v.Length == 1 ? v[0] : v[i]);
            return r;
        }

        /// <summary><paramref name="v"/> as a float holds it: overflow to infinity, subnormals to zero.</summary>
        public static double ToSingle(double v)
        {
            double f = (float)v;
            return Math.Abs(f) < 1.1754943508222875e-38 ? 0 : f;
        }

        private static double[] Rounded(Ctx c, double[] v)
        {
            if (!c.Single) return v;
            var r = new double[v.Length];
            for (int i = 0; i < v.Length; i++) r[i] = ToSingle(v[i]);
            return r;
        }

        /// <summary>Scalar convenience evaluation.</summary>
        public double EvaluateScalar(IReadOnlyDictionary<string, double> values)
        {
            var b = new Dictionary<string, double[]>();
            foreach (var kv in values) b[kv.Key] = new[] { kv.Value };
            return Evaluate(b, 1)[0];
        }

        public override string ToString() => Text;

        /// <summary>The expression as an allocation-free single-sample evaluator (<see cref="ScalarProgram"/>); the values are given in the
        /// order of <see cref="Variables"/>. <paramref name="signals"/> (may be null) replaces the compiled signals of the same name, as in
        /// <see cref="Evaluate(IReadOnlyDictionary{string, double[]}, int, ISignalResolver)"/>.</summary>
        public ScalarProgram ToScalarProgram(ISignalResolver signals = null)
        {
            var b = new ScalarProgram.Builder(Text, Variables.Count, signals);
            _root.Emit(b);
            return b.Build();
        }

        // ------------------------------------------------------------------ evaluation context
        private sealed class Ctx
        {
            public readonly int N;
            public readonly double[][] Vars;
            public ISignalResolver Signals;
            /// <summary>True while the parser folds constants: a byElement signal has no value yet.</summary>
            public bool Folding;
            /// <summary>Round every value to float (<see cref="EvaluateSinglePrecision"/>).</summary>
            public bool Single;
            public Ctx(IReadOnlyDictionary<string, double[]> bindings, int n, IReadOnlyList<string> names)
            {
                N = n;
                Vars = new double[names.Count][];
                for (int i = 0; i < names.Count; i++)
                {
                    if (bindings == null || !bindings.TryGetValue(names[i], out var arr) || arr == null)
                        throw new InvalidOperationException("Expression variable '" + names[i] + "' was not supplied.");
                    if (arr.Length != n && arr.Length != 1)
                        throw new InvalidOperationException("Expression variable '" + names[i] + "' has length " + arr.Length + ", expected " + n + " or 1.");
                    Vars[i] = arr;
                }
            }
        }

        // ------------------------------------------------------------------ AST
        private abstract class Node
        {
            /// <summary>Returns an array of length N, or of length 1 for a scalar result (broadcast).</summary>
            public abstract double[] Eval(Ctx c);
            /// <summary>The node as a C expression in double precision (OpenCL C and CUDA alike), or null when it has no C form.</summary>
            public abstract string C(CEmit e);
            /// <summary>Appends the node's instructions (operands first, postfix order) to a scalar program.</summary>
            public abstract void Emit(ScalarProgram.Builder b);
        }

        /// <summary>State of <see cref="ToC"/>: the C name of each variable and the variables used.</summary>
        private sealed class CEmit
        {
            public Func<string, string> Var;
            public IReadOnlyList<string> Names;
            public HashSet<string> Used = new HashSet<string>();
            /// <summary>Signals without a C form (table, callback) met while emitting.</summary>
            public List<string> CpuSignals = new List<string>();
        }

        /// <summary>A C double literal that reads back to exactly <paramref name="v"/> (null for infinities and NaN).</summary>
        public static string CLiteral(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return null;
            string t = v.ToString("G17", CultureInfo.InvariantCulture);
            if (t.IndexOf('.') < 0 && t.IndexOf('E') < 0) t += ".0";
            return v < 0 || t.StartsWith("-") ? "(" + t + ")" : t;
        }

        /// <summary>
        /// The expression as C source for a device kernel (double precision; the same in OpenCL C and CUDA), with every
        /// variable written as <paramref name="variableName"/>(name). Null when a part has no C form (a non-finite constant).
        /// The arithmetic is the same as <see cref="Evaluate(IReadOnlyDictionary{string, double[]}, int)"/>; transcendental functions of the device library may differ
        /// from .NET's in the last bits. <paramref name="used"/> receives the variables the expression reads.
        /// </summary>
        public string ToC(Func<string, string> variableName, ISet<string> used = null)
        {
            var e = new CEmit { Var = variableName, Names = Variables };
            var c = _root.C(e);
            if (c != null && used != null) foreach (var u in e.Used) used.Add(u);
            return c;
        }

        /// <summary>The signals that keep this expression off a device kernel (table and callback signals with a non-constant argument);
        /// empty when <see cref="ToC"/> can inline every signal it reads.</summary>
        public IReadOnlyList<string> CpuOnlySignals()
        {
            var e = new CEmit { Var = n => "v_" + n, Names = Variables };
            _root.C(e);
            return e.CpuSignals.Distinct().ToList();
        }

        /// <summary>A signal applied to an argument (s): the compiled signal, or the one of the same name in the evaluation's resolver.</summary>
        private sealed class SignalNode : Node
        {
            private readonly string _name; private readonly Signal _signal; private readonly Node _arg;
            public SignalNode(string name, Signal signal, Node arg) { _name = name; _signal = signal; _arg = arg; }
            public override double[] Eval(Ctx c)
            {
                if (c.Folding && _signal.Kind == SignalKind.ByElement) throw new InvalidOperationException("a byElement signal is resolved per element");
                var a = _arg.Eval(c);
                var s = c.Signals != null && c.Signals.TryGetSignal(_name, out var p) ? p : _signal;
                return Rounded(c, s.Evaluate(a));
            }
            public override string C(CEmit e)
            {
                var a = _arg.C(e);
                if (a == null) return null;
                var r = _signal.ToC(a);
                if (r == null) e.CpuSignals.Add(_name + " (" + _signal.Kind.ToString().ToLowerInvariant() + ")");
                return r;
            }
            public override void Emit(ScalarProgram.Builder b) { _arg.Emit(b); b.ApplySignal(_name, _signal); }
        }

        private sealed class ConstNode : Node
        {
            private readonly double[] _v;
            public ConstNode(double v) { _v = new[] { v }; }
            public override double[] Eval(Ctx c) => Rounded(c, _v);
            public override string C(CEmit e) => CLiteral(_v[0]);
            public double Value => _v[0];
            public override void Emit(ScalarProgram.Builder b) => b.Const(_v[0]);
        }

        private sealed class VarNode : Node
        {
            private readonly int _i;
            public VarNode(int i) { _i = i; }
            public override double[] Eval(Ctx c) => Rounded(c, c.Vars[_i]);
            public override string C(CEmit e) { var n = e.Names[_i]; e.Used.Add(n); return e.Var(n); }
            public override void Emit(ScalarProgram.Builder b) => b.Var(_i);
        }

        private sealed class MapNode : Node
        {
            private readonly Node[] _args;
            private readonly Func<double[], double> _f; // receives one value per argument
            private readonly Func<string[], string> _c; // the C form from the arguments' C forms
            public MapNode(Func<double[], double> f, Func<string[], string> c, params Node[] args) { _f = f; _c = c; _args = args; }
            /// <summary>C form from a format string ({0}, {1}, ... = the arguments).</summary>
            public static Func<string[], string> Fmt(string fmt) => a => string.Format(CultureInfo.InvariantCulture, fmt, a);
            /// <summary>C form of a variadic function as a left fold of a two-argument one: f(f(a, b), c).</summary>
            public static Func<string[], string> Fold(string fn) => a => { var r = a[0]; for (int i = 1; i < a.Length; i++) r = fn + "(" + r + ", " + a[i] + ")"; return r; };
            public override string C(CEmit e)
            {
                if (_c == null) return null;
                var a = new string[_args.Length];
                for (int k = 0; k < a.Length; k++) { a[k] = _args[k].C(e); if (a[k] == null) return null; }
                return _c(a);
            }
            public override void Emit(ScalarProgram.Builder b) { foreach (var a in _args) a.Emit(b); b.Map(_f, _args.Length); }
            public override double[] Eval(Ctx c)
            {
                var vals = new double[_args.Length][];
                int len = 1;
                for (int k = 0; k < _args.Length; k++) { vals[k] = _args[k].Eval(c); if (vals[k].Length > 1) len = vals[k].Length; }
                var r = new double[len];
                var tmp = new double[_args.Length];
                for (int i = 0; i < len; i++)
                {
                    for (int k = 0; k < _args.Length; k++) tmp[k] = vals[k].Length == 1 ? vals[k][0] : vals[k][i];
                    r[i] = _f(tmp);
                }
                return Rounded(c, r);
            }
        }

        // Fast paths for the binary arithmetic that dominates real expressions.
        private sealed class BinNode : Node
        {
            private readonly Node _a, _b; private readonly char _op;
            public BinNode(char op, Node a, Node b) { _op = op; _a = a; _b = b; }
            public override string C(CEmit e)
            {
                var x = _a.C(e); var y = _b.C(e);
                if (x == null || y == null) return null;
                return _op == '^' ? "pow(" + x + ", " + y + ")" : "(" + x + " " + _op + " " + y + ")";
            }
            public override void Emit(ScalarProgram.Builder b) { _a.Emit(b); _b.Emit(b); b.Bin(_op); }
            public override double[] Eval(Ctx c)
            {
                var x = _a.Eval(c); var y = _b.Eval(c);
                int len = Math.Max(x.Length, y.Length);
                var r = new double[len];
                bool xs = x.Length == 1, ys = y.Length == 1;
                switch (_op)
                {
                    case '+': for (int i = 0; i < len; i++) r[i] = (xs ? x[0] : x[i]) + (ys ? y[0] : y[i]); break;
                    case '-': for (int i = 0; i < len; i++) r[i] = (xs ? x[0] : x[i]) - (ys ? y[0] : y[i]); break;
                    case '*': for (int i = 0; i < len; i++) r[i] = (xs ? x[0] : x[i]) * (ys ? y[0] : y[i]); break;
                    case '/': for (int i = 0; i < len; i++) r[i] = (xs ? x[0] : x[i]) / (ys ? y[0] : y[i]); break;
                    case '^': for (int i = 0; i < len; i++) r[i] = Math.Pow(xs ? x[0] : x[i], ys ? y[0] : y[i]); break;
                    default: throw new InvalidOperationException("bad op");
                }
                return Rounded(c, r);
            }
        }

        // ------------------------------------------------------------------ parser
        private sealed class Parser
        {
            private readonly string _s;
            private readonly List<string> _vars;
            private readonly IReadOnlyDictionary<string, double> _params;
            private readonly ISignalResolver _signals;
            private int _p;
            public readonly HashSet<string> UsedVars = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> UsedSignals = new HashSet<string>(StringComparer.Ordinal);

            private static readonly HashSet<string> Functions = new HashSet<string>(StringComparer.Ordinal)
            {
                "sin", "cos", "tan", "asin", "acos", "atan", "atan2", "sinh", "cosh", "tanh", "sech", "exp", "log", "log10", "sqrt", "abs", "sign",
                "floor", "ceil", "round", "step", "pow", "hypot", "min", "max", "if", "clamp", "gauss", "log1p", "expm1"
            };

            public static bool IsReserved(string name) => name != null && (Functions.Contains(name) || Constants.ContainsKey(name));

            private static readonly Dictionary<string, double> Constants = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                { "pi", Math.PI }, { "e", Math.E }, { "c", 299792458.0 }, { "eps0", 8.8541878128e-12 },
                { "mu0", 1.25663706212e-6 }, { "h", 6.62607015e-34 }, { "hbar", 1.054571817e-34 },
                { "kB", 1.380649e-23 }, { "qe", 1.602176634e-19 }
            };

            public Parser(string s, List<string> vars, IReadOnlyDictionary<string, double> parameters, ISignalResolver signals = null)
            {
                _s = s ?? throw new ArgumentNullException(nameof(s));
                _vars = vars;
                _params = parameters;
                _signals = signals;
            }

            private string Declared() =>
                "declared variables: " + (_vars.Count == 0 ? "none" : string.Join(", ", _vars))
                + "; declared signals: " + (_signals == null || _signals.SignalNames.Count == 0 ? "none" : string.Join(", ", _signals.SignalNames));

            private bool TrySignal(string id, out Signal signal)
            {
                signal = null;
                return _signals != null && _signals.TryGetSignal(id, out signal) && signal != null;
            }

            /// <summary>A perPass or byElement signal needs the pass variable (an index or attenuation override).</summary>
            private void CheckContextual(string id, Signal sig)
            {
                if (sig.IsContextual && !_vars.Contains("pass"))
                    throw Error("signal '" + id + "' is " + (sig.Kind == SignalKind.PerPass ? "perPass" : "byElement") + ": it has a value per pass or per element, which only index and attenuation overrides know (the expressions with the variable pass); here use a signal of time (" + Declared() + ")");
            }

            /// <summary>A bare signal: a constant is a number; perPass reads pass; byElement is resolved per element; a signal of time is on
            /// t_lab (lab) or t (co-moving) when the expression declares t_lab, else at t = 0.</summary>
            private Node BareSignal(string id, Signal sig)
            {
                UsedSignals.Add(id);
                CheckContextual(id, sig);
                if (sig.Kind == SignalKind.Constant) return Fold(new SignalNode(id, sig, new ConstNode(0)));
                if (sig.Kind == SignalKind.PerPass) { UsedVars.Add("pass"); return new SignalNode(id, sig, new VarNode(_vars.IndexOf("pass"))); }
                if (sig.Kind == SignalKind.ByElement) return new SignalNode(id, sig, new ConstNode(0));
                if (_vars.Contains("t_lab"))
                {
                    string axis = sig.Time == SignalTime.Comoving && _vars.Contains("t") ? "t" : "t_lab";
                    UsedVars.Add(axis);
                    return new SignalNode(id, sig, new VarNode(_vars.IndexOf(axis)));
                }
                return Fold(new SignalNode(id, sig, new ConstNode(0)));
            }

            private Exception Error(string msg) => new FormatException("Expression error at position " + (_p + 1) + " in \"" + _s + "\": " + msg + ".");

            public Node ParseAll()
            {
                var n = ParseOr();
                SkipWs();
                if (_p < _s.Length) throw Error("unexpected '" + _s[_p] + "'");
                return n;
            }

            private void SkipWs() { while (_p < _s.Length && char.IsWhiteSpace(_s[_p])) _p++; }
            private bool Peek(string tok) { SkipWs(); return string.CompareOrdinal(_s, _p, tok, 0, tok.Length) == 0; }
            private bool Accept(string tok) { if (Peek(tok)) { _p += tok.Length; return true; } return false; }

            private Node ParseOr()
            {
                var a = ParseAnd();
                while (Accept("||")) { var b = ParseAnd(); a = new MapNode(v => (v[0] != 0 || v[1] != 0) ? 1 : 0, MapNode.Fmt("(({0}) != 0.0 || ({1}) != 0.0 ? 1.0 : 0.0)"), a, b); }
                return a;
            }

            private Node ParseAnd()
            {
                var a = ParseCompare();
                while (Accept("&&")) { var b = ParseCompare(); a = new MapNode(v => (v[0] != 0 && v[1] != 0) ? 1 : 0, MapNode.Fmt("(({0}) != 0.0 && ({1}) != 0.0 ? 1.0 : 0.0)"), a, b); }
                return a;
            }

            private Node ParseCompare()
            {
                var a = ParseAdd();
                while (true)
                {
                    if (Accept("<=")) { var b = ParseAdd(); a = new MapNode(v => v[0] <= v[1] ? 1 : 0, MapNode.Fmt("(({0}) <= ({1}) ? 1.0 : 0.0)"), a, b); }
                    else if (Accept(">=")) { var b = ParseAdd(); a = new MapNode(v => v[0] >= v[1] ? 1 : 0, MapNode.Fmt("(({0}) >= ({1}) ? 1.0 : 0.0)"), a, b); }
                    else if (Accept("==")) { var b = ParseAdd(); a = new MapNode(v => v[0] == v[1] ? 1 : 0, MapNode.Fmt("(({0}) == ({1}) ? 1.0 : 0.0)"), a, b); }
                    else if (Accept("!=")) { var b = ParseAdd(); a = new MapNode(v => v[0] != v[1] ? 1 : 0, MapNode.Fmt("(({0}) != ({1}) ? 1.0 : 0.0)"), a, b); }
                    else if (Accept("<")) { var b = ParseAdd(); a = new MapNode(v => v[0] < v[1] ? 1 : 0, MapNode.Fmt("(({0}) < ({1}) ? 1.0 : 0.0)"), a, b); }
                    else if (Accept(">")) { var b = ParseAdd(); a = new MapNode(v => v[0] > v[1] ? 1 : 0, MapNode.Fmt("(({0}) > ({1}) ? 1.0 : 0.0)"), a, b); }
                    else return a;
                }
            }

            private Node ParseAdd()
            {
                var a = ParseMul();
                while (true)
                {
                    if (Accept("+")) a = Fold(new BinNode('+', a, ParseMul()));
                    else if (Accept("-")) a = Fold(new BinNode('-', a, ParseMul()));
                    else return a;
                }
            }

            private Node ParseMul()
            {
                var a = ParseUnary();
                while (true)
                {
                    if (Peek("**")) return a; // handled in ParsePow
                    if (Accept("*")) a = Fold(new BinNode('*', a, ParseUnary()));
                    else if (Accept("/")) a = Fold(new BinNode('/', a, ParseUnary()));
                    else return a;
                }
            }

            private Node ParseUnary()
            {
                if (Accept("-")) return Fold(new BinNode('-', new ConstNode(0), ParseUnary()));
                if (Accept("+")) return ParseUnary();
                if (Accept("!")) { var x = ParseUnary(); return new MapNode(v => v[0] == 0 ? 1 : 0, MapNode.Fmt("(({0}) == 0.0 ? 1.0 : 0.0)"), x); }
                return ParsePow();
            }

            private Node ParsePow()
            {
                var a = ParsePrimary();
                if (Accept("^") || Accept("**")) return Fold(new BinNode('^', a, ParseUnary())); // right-assoc
                return a;
            }

            private static Node Fold(Node n)
            {
                // Constant folding keeps parameter-only sub-expressions out of the inner loop.
                try
                {
                    var ctx = new Ctx(new Dictionary<string, double[]>(), 1, new string[0]) { Folding = true };
                    var v = n.Eval(ctx);
                    if (v.Length == 1) return new ConstNode(v[0]);
                }
                catch (InvalidOperationException) { }
                catch (IndexOutOfRangeException) { }
                return n;
            }

            private Node ParsePrimary()
            {
                SkipWs();
                if (_p >= _s.Length) throw Error("unexpected end");
                char ch = _s[_p];
                if (ch == '(')
                {
                    _p++;
                    var inner = ParseOr();
                    if (!Accept(")")) throw Error("missing ')'");
                    return inner;
                }
                if (char.IsDigit(ch) || ch == '.')
                {
                    int start = _p;
                    while (_p < _s.Length && (char.IsDigit(_s[_p]) || _s[_p] == '.')) _p++;
                    if (_p < _s.Length && (_s[_p] == 'e' || _s[_p] == 'E'))
                    {
                        int save = _p;
                        _p++;
                        if (_p < _s.Length && (_s[_p] == '+' || _s[_p] == '-')) _p++;
                        if (_p < _s.Length && char.IsDigit(_s[_p])) { while (_p < _s.Length && char.IsDigit(_s[_p])) _p++; }
                        else _p = save;
                    }
                    string tok = _s.Substring(start, _p - start);
                    if (!double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) throw Error("bad number '" + tok + "'");
                    return new ConstNode(d);
                }
                if (char.IsLetter(ch) || ch == '_')
                {
                    int start = _p;
                    while (_p < _s.Length && (char.IsLetterOrDigit(_s[_p]) || _s[_p] == '_')) _p++;
                    string id = _s.Substring(start, _p - start);
                    if (Accept("("))
                    {
                        var args = new List<Node>();
                        if (!Accept(")"))
                        {
                            do { args.Add(ParseOr()); } while (Accept(","));
                            if (!Accept(")")) throw Error("missing ')' after arguments of " + id);
                        }
                        if (!Functions.Contains(id) && TrySignal(id, out var fs))
                        {
                            CheckContextual(id, fs);
                            if (fs.Kind == SignalKind.ByElement) throw Error("signal " + id + " is byElement: write it bare (" + id + "), it takes the value of the element");
                            if (args.Count != 1) throw Error("signal " + id + "() takes 1 argument (" + (fs.Kind == SignalKind.PerPass ? "a pass number" : "a time in s") + "), got " + args.Count);
                            UsedSignals.Add(id);
                            return Fold(new SignalNode(id, fs, args[0]));
                        }
                        return Fold(MakeCall(id, args));
                    }
                    int vi = _vars.IndexOf(id);
                    if (vi >= 0)
                    {
                        if (TrySignal(id, out _)) throw Error("'" + id + "' is both a variable of this expression and a signal; rename the signal");
                        UsedVars.Add(id);
                        return new VarNode(vi);
                    }
                    if (TrySignal(id, out var sig)) return BareSignal(id, sig);
                    if (_params.TryGetValue(id, out double pv)) return new ConstNode(pv);
                    if (Constants.TryGetValue(id, out double cv)) return new ConstNode(cv);
                    throw Error("unknown name '" + id + "' (" + Declared() + ")");
                }
                throw Error("unexpected '" + ch + "'");
            }

            private Node MakeCall(string name, List<Node> a)
            {
                void Arity(int k) { if (a.Count != k) throw Error(name + "() takes " + k + " argument(s), got " + a.Count); }
                switch (name)
                {
                    case "sin": Arity(1); return new MapNode(v => Math.Sin(v[0]), MapNode.Fmt("sin({0})"), a[0]);
                    case "cos": Arity(1); return new MapNode(v => Math.Cos(v[0]), MapNode.Fmt("cos({0})"), a[0]);
                    case "tan": Arity(1); return new MapNode(v => Math.Tan(v[0]), MapNode.Fmt("tan({0})"), a[0]);
                    case "asin": Arity(1); return new MapNode(v => Math.Asin(v[0]), MapNode.Fmt("asin({0})"), a[0]);
                    case "acos": Arity(1); return new MapNode(v => Math.Acos(v[0]), MapNode.Fmt("acos({0})"), a[0]);
                    case "atan": Arity(1); return new MapNode(v => Math.Atan(v[0]), MapNode.Fmt("atan({0})"), a[0]);
                    case "atan2": Arity(2); return new MapNode(v => Math.Atan2(v[0], v[1]), MapNode.Fmt("atan2({0}, {1})"), a[0], a[1]);
                    case "sinh": Arity(1); return new MapNode(v => Math.Sinh(v[0]), MapNode.Fmt("sinh({0})"), a[0]);
                    case "cosh": Arity(1); return new MapNode(v => Math.Cosh(v[0]), MapNode.Fmt("cosh({0})"), a[0]);
                    case "tanh": Arity(1); return new MapNode(v => Math.Tanh(v[0]), MapNode.Fmt("tanh({0})"), a[0]);
                    case "sech": Arity(1); return new MapNode(v => 1.0 / Math.Cosh(v[0]), MapNode.Fmt("(1.0 / cosh({0}))"), a[0]);
                    case "exp": Arity(1); return new MapNode(v => Math.Exp(v[0]), MapNode.Fmt("exp({0})"), a[0]);
                    case "log": Arity(1); return new MapNode(v => Math.Log(v[0]), MapNode.Fmt("log({0})"), a[0]);
                    case "log1p": Arity(1); return new MapNode(v => UltrafastEngine.Gain.GainCrystal.Log1p(v[0]), MapNode.Fmt("log1p({0})"), a[0]);
                    case "expm1": Arity(1); return new MapNode(v => UltrafastEngine.Gain.GainCrystal.Expm1(v[0]), MapNode.Fmt("expm1({0})"), a[0]);
                    case "log10": Arity(1); return new MapNode(v => Math.Log10(v[0]), MapNode.Fmt("log10({0})"), a[0]);
                    case "sqrt": Arity(1); return new MapNode(v => Math.Sqrt(v[0]), MapNode.Fmt("sqrt({0})"), a[0]);
                    case "abs": Arity(1); return new MapNode(v => Math.Abs(v[0]), MapNode.Fmt("fabs({0})"), a[0]);
                    case "sign": Arity(1); return new MapNode(v => Math.Sign(v[0]), MapNode.Fmt("(({0}) > 0.0 ? 1.0 : (({0}) < 0.0 ? -1.0 : 0.0))"), a[0]);
                    case "floor": Arity(1); return new MapNode(v => Math.Floor(v[0]), MapNode.Fmt("floor({0})"), a[0]);
                    case "ceil": Arity(1); return new MapNode(v => Math.Ceiling(v[0]), MapNode.Fmt("ceil({0})"), a[0]);
                    case "round": Arity(1); return new MapNode(v => Math.Round(v[0]), MapNode.Fmt("rint({0})"), a[0]);
                    case "step": Arity(1); return new MapNode(v => v[0] >= 0 ? 1 : 0, MapNode.Fmt("(({0}) >= 0.0 ? 1.0 : 0.0)"), a[0]);
                    case "pow": Arity(2); return new BinNode('^', a[0], a[1]);
                    case "hypot": Arity(2); return new MapNode(v => Math.Sqrt(v[0] * v[0] + v[1] * v[1]), MapNode.Fmt("sqrt(({0}) * ({0}) + ({1}) * ({1}))"), a[0], a[1]);
                    case "min": if (a.Count < 2) throw Error("min() needs at least 2 arguments"); return new MapNode(v => v.Min(), MapNode.Fold("fmin"), a.ToArray());
                    case "max": if (a.Count < 2) throw Error("max() needs at least 2 arguments"); return new MapNode(v => v.Max(), MapNode.Fold("fmax"), a.ToArray());
                    case "if": Arity(3); return new MapNode(v => v[0] != 0 ? v[1] : v[2], MapNode.Fmt("(({0}) != 0.0 ? ({1}) : ({2}))"), a[0], a[1], a[2]);
                    case "clamp": Arity(3); return new MapNode(v => Math.Max(v[1], Math.Min(v[2], v[0])), MapNode.Fmt("fmax({1}, fmin({2}, {0}))"), a[0], a[1], a[2]);
                    case "gauss": Arity(2); return new MapNode(v => Math.Exp(-0.5 * v[0] * v[0] / (v[1] * v[1])), MapNode.Fmt("exp(-0.5 * ({0}) * ({0}) / (({1}) * ({1})))"), a[0], a[1]);
                    default: throw Error("unknown function '" + name + "'" + (_signals != null ? " (" + Declared() + ")" : ""));
                }
            }
        }
    }
}
