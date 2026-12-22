// Variables.cs -- optimisation variables and their mapping between physical values and the unit interval (docs/reference/optimisation.md).
//
//   VariableScale   Linear | Log (positive bounds, uniform in ln x) | Logit (a fraction: 0 < min < max < 1, uniform in ln(x / (1 - x)))
//   Variable        Name, Min, Max, X0 (NaN: the middle of the scaled range), Scale; FromUnit(u), ToUnit(x), StartUnit;
//                   ParseScale(string), Validate()
// A study parameter (Engine/Studies.cs, StudyParameter) maps through the same functions, so studies, the C# API and the
// Python package agree on what "log" and "logit" mean. Integer variables are not supported in v1.0.0.
using System;
using System.Globalization;

namespace UltrafastEngine.Optimisation
{
    /// <summary>How a variable's range maps to the unit interval.</summary>
    public enum VariableScale { Linear, Log, Logit }

    /// <summary>One bounded optimisation variable.</summary>
    public sealed class Variable
    {
        public string Name;
        public double Min, Max;
        /// <summary>Start value (physical); NaN = the middle of the scaled range.</summary>
        public double X0 = double.NaN;
        public VariableScale Scale = VariableScale.Linear;

        public Variable() { }
        public Variable(string name, double min, double max, double x0 = double.NaN, VariableScale scale = VariableScale.Linear)
        { Name = name; Min = min; Max = max; X0 = x0; Scale = scale; Validate(); }

        public static VariableScale ParseScale(string s)
        {
            switch ((s ?? "linear").Trim().ToLowerInvariant())
            {
                case "linear": return VariableScale.Linear;
                case "log": return VariableScale.Log;
                case "logit": return VariableScale.Logit;
                default: throw new ArgumentException("scale must be linear, log or logit (got \"" + s + "\")");
            }
        }

        public void Validate()
        {
            string who = "variable " + (Name ?? "?");
            if (double.IsNaN(Min) || double.IsNaN(Max) || double.IsInfinity(Min) || double.IsInfinity(Max) || !(Max > Min))
                throw new ArgumentException(who + ": needs finite bounds with max > min (got " + Min.ToString("R", CultureInfo.InvariantCulture) + ", " + Max.ToString("R", CultureInfo.InvariantCulture) + ")");
            if (Scale == VariableScale.Log && !(Min > 0)) throw new ArgumentException(who + ": log scale needs positive bounds");
            if (Scale == VariableScale.Logit && !(Min > 0 && Max < 1)) throw new ArgumentException(who + ": logit scale is for fractions and needs 0 < min < max < 1");
        }

        /// <summary>Physical value of unit coordinate u (0 = Min, 1 = Max), for any scale.</summary>
        public double FromUnit(double u) => FromUnit(u, Min, Max, Scale);

        /// <summary>Unit coordinate of physical value x (not clamped).</summary>
        public double ToUnit(double x) => ToUnit(x, Min, Max, Scale);

        /// <summary>Unit coordinate of the start value.</summary>
        public double StartUnit => double.IsNaN(X0) ? 0.5 : ToUnit(X0);

        public static double FromUnit(double u, double min, double max, VariableScale scale)
        {
            switch (scale)
            {
                case VariableScale.Log: return Math.Exp(Math.Log(min) + u * (Math.Log(max) - Math.Log(min)));
                case VariableScale.Logit:
                {
                    double a = Logit(min), b = Logit(max), z = a + u * (b - a);
                    return 1 / (1 + Math.Exp(-z));
                }
                default: return min + u * (max - min);
            }
        }

        public static double ToUnit(double x, double min, double max, VariableScale scale)
        {
            switch (scale)
            {
                case VariableScale.Log: return (Math.Log(x) - Math.Log(min)) / (Math.Log(max) - Math.Log(min));
                case VariableScale.Logit: { double a = Logit(min), b = Logit(max); return (Logit(x) - a) / (b - a); }
                default: return (x - min) / (max - min);
            }
        }

        private static double Logit(double p) => Math.Log(p / (1 - p));
    }
}
