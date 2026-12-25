// An allocation-free single-sample evaluator of a compiled expression: a flat stack machine in postfix order, made by
// CompiledExpression.ToScalarProgram. Rate equations whose rate depends on the state (recombination, avalanche, population
// rates) evaluate their expression once per sample and sub-step inside the time loop, where the vectorised tree evaluator
// (one array per node) would allocate at every call.
//
// Main types:
//   sealed class ScalarProgram
//     double Evaluate(double[] values, ScalarScratch scratch)     values in the order of CompiledExpression.Variables
//     ScalarScratch NewScratch()                                   one per worker thread (the program itself is immutable and shared)
//     int VariableCount, MaxStack, Length; string Text
//   sealed class ScalarScratch                                     the stack and the argument arrays of one worker
//   sealed class ScalarProgram.Builder (internal)                  Const, Var, Bin, Map, ApplySignal, Build (used by the expression nodes)
//
// The arithmetic is the expression tree's own (the same operators and the same function delegates), so a scalar result equals the
// vectorised one bit for bit. No Span (net48 target). Signals: constant, byElement, perPass, table and sampled callback signals are read
// without allocation (Signal.ValueAt); an expression signal or an unsampled callback allocates a one-element array per call.
using System;
using System.Collections.Generic;

namespace UltrafastEngine.Models
{
    /// <summary>The work arrays of one worker evaluating a <see cref="ScalarProgram"/> (not thread-safe: one per thread).</summary>
    public sealed class ScalarScratch
    {
        internal readonly double[] Stack;
        internal readonly double[][] Args;
        internal ScalarScratch(int maxStack, int maxArity)
        {
            Stack = new double[Math.Max(1, maxStack)];
            Args = new double[maxArity + 1][];
            for (int k = 0; k <= maxArity; k++) Args[k] = new double[k];
        }
    }

    /// <summary>A compiled expression as a flat stack machine that evaluates one sample without allocating
    /// (<see cref="CompiledExpression.ToScalarProgram"/>). Immutable: share it between threads, each with its own <see cref="ScalarScratch"/>.</summary>
    public sealed class ScalarProgram
    {
        private const byte OpConst = 0, OpVar = 1, OpAdd = 2, OpSub = 3, OpMul = 4, OpDiv = 5, OpPow = 6, OpMap = 7, OpSignal = 8;
        private readonly byte[] _op;
        private readonly double[] _const;
        private readonly int[] _arg;
        private readonly Func<double[], double>[] _func;
        private readonly Signal[] _signal;
        private readonly int _maxArity;

        /// <summary>The expression text.</summary>
        public string Text { get; }
        /// <summary>The number of values <see cref="Evaluate"/> reads (the declared variables of the expression).</summary>
        public int VariableCount { get; }
        /// <summary>The largest stack depth the program reaches.</summary>
        public int MaxStack { get; }
        /// <summary>The number of instructions.</summary>
        public int Length => _op.Length;

        private ScalarProgram(string text, int nVars, byte[] op, double[] cst, int[] arg, Func<double[], double>[] func, Signal[] signal, int maxStack, int maxArity)
        {
            Text = text; VariableCount = nVars; _op = op; _const = cst; _arg = arg; _func = func; _signal = signal; MaxStack = maxStack; _maxArity = maxArity;
        }

        /// <summary>Work arrays for one worker thread.</summary>
        public ScalarScratch NewScratch() => new ScalarScratch(MaxStack, _maxArity);

        /// <summary>The expression at one sample: <paramref name="values"/>[i] is the value of the i-th declared variable.</summary>
        public double Evaluate(double[] values, ScalarScratch scratch)
        {
            var st = scratch.Stack;
            int sp = 0;
            for (int pc = 0; pc < _op.Length; pc++)
            {
                switch (_op[pc])
                {
                    case OpConst: st[sp++] = _const[pc]; break;
                    case OpVar: st[sp++] = values[_arg[pc]]; break;
                    case OpAdd: sp--; st[sp - 1] = st[sp - 1] + st[sp]; break;
                    case OpSub: sp--; st[sp - 1] = st[sp - 1] - st[sp]; break;
                    case OpMul: sp--; st[sp - 1] = st[sp - 1] * st[sp]; break;
                    case OpDiv: sp--; st[sp - 1] = st[sp - 1] / st[sp]; break;
                    case OpPow: sp--; st[sp - 1] = Math.Pow(st[sp - 1], st[sp]); break;
                    case OpMap:
                        {
                            int k = _arg[pc];
                            var a = scratch.Args[k];
                            sp -= k;
                            for (int q = 0; q < k; q++) a[q] = st[sp + q];
                            st[sp++] = _func[pc](a);
                            break;
                        }
                    case OpSignal: st[sp - 1] = _signal[pc].ValueAt(st[sp - 1]); break;
                    default: throw new InvalidOperationException("scalar program: bad instruction");
                }
            }
            return st[0];
        }

        /// <summary>Collects the instructions of a program (the expression nodes call it in postfix order).</summary>
        internal sealed class Builder
        {
            private readonly string _text;
            private readonly int _nVars;
            private readonly ISignalResolver _signals;
            private readonly List<byte> _op = new List<byte>();
            private readonly List<double> _const = new List<double>();
            private readonly List<int> _arg = new List<int>();
            private readonly List<Func<double[], double>> _func = new List<Func<double[], double>>();
            private readonly List<Signal> _signal = new List<Signal>();
            private int _depth, _maxDepth, _maxArity;

            public Builder(string text, int nVars, ISignalResolver signals) { _text = text; _nVars = nVars; _signals = signals; }

            private void Add(byte op, double c, int arg, Func<double[], double> f, Signal s, int depthChange)
            {
                _op.Add(op); _const.Add(c); _arg.Add(arg); _func.Add(f); _signal.Add(s);
                _depth += depthChange;
                if (_depth > _maxDepth) _maxDepth = _depth;
            }

            public void Const(double v) => Add(OpConst, v, 0, null, null, +1);
            public void Var(int index) => Add(OpVar, 0, index, null, null, +1);
            public void Bin(char op)
            {
                byte code = op == '+' ? OpAdd : op == '-' ? OpSub : op == '*' ? OpMul : op == '/' ? OpDiv : op == '^' ? OpPow : throw new InvalidOperationException("scalar program: operator " + op);
                Add(code, 0, 0, null, null, -1);
            }
            /// <summary>A function of <paramref name="arity"/> arguments (the top of the stack, first argument deepest).</summary>
            public void Map(Func<double[], double> f, int arity)
            {
                if (arity > _maxArity) _maxArity = arity;
                Add(OpMap, 0, arity, f, null, 1 - arity);
            }
            /// <summary>A signal applied to the top of the stack; the resolver's signal of the same name replaces the compiled one.</summary>
            public void ApplySignal(string name, Signal compiled)
            {
                var s = _signals != null && _signals.TryGetSignal(name, out var p) && p != null ? p : compiled;
                Add(OpSignal, 0, 0, null, s, 0);
            }

            public ScalarProgram Build()
            {
                if (_depth != 1) throw new InvalidOperationException("scalar program of \"" + _text + "\": the stack ends at depth " + _depth);
                return new ScalarProgram(_text, _nVars, _op.ToArray(), _const.ToArray(), _arg.ToArray(), _func.ToArray(), _signal.ToArray(), _maxDepth, _maxArity);
            }
        }
    }
}
