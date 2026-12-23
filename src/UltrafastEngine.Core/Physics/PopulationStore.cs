// PopulationStore.cs -- the states of persisting populations ("persist" on a population model, docs/reference/ionization.md#populations-that-persist-
// between-passes), kept between the passes of one execution of a system.
//
// One store belongs to one execution (Engine/Executor.cs makes it), so study points and threads never share it. For each scope key ("element:ID" or
// "label:NAME") and transverse point it holds a table over the normalised depth zeta = z / L of the element: the states at the end of the time window
// and the lab time of that sample. A pass reads the table of the previous one (cubic interpolation in zeta, limited to the range of the two
// neighbouring samples, constant beyond the ends); at the end of the pass the states of the accepted step positions replace it
// (Physics/UserPopulation.cs, PopulationResponse.Freeze). Tables are read concurrently during a pass and written only between passes.
//
// Main type:
//   sealed class PopulationStore
//     void Join(string key, double lengthM, string[] states)        checks that the members of a scope fit together (ModelException)
//     bool TryState(string key, (double, double) point, double zeta, double[] y, out double tEndS)   false before the first pass
//     void Set(string key, (double, double) point, double[] zeta, double[][] y, double[] tEndS)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Models;

namespace UltrafastEngine.Physics
{
    /// <summary>The states of persisting populations between the passes of one execution (see the file header).</summary>
    public sealed class PopulationStore
    {
        private sealed class Table { public double[] Zeta; public double[][] Y; public double[] TEnd; }

        private sealed class Scope
        {
            public double LengthM; public string[] States;
            public readonly Dictionary<(double, double), Table> Points = new Dictionary<(double, double), Table>();
        }

        private readonly Dictionary<string, Scope> _scopes = new Dictionary<string, Scope>(StringComparer.Ordinal);

        /// <summary>Declares that a population of an element of length <paramref name="lengthM"/> belongs to <paramref name="key"/>.</summary>
        public void Join(string key, double lengthM, string[] states)
        {
            if (!_scopes.TryGetValue(key, out var s)) { _scopes[key] = new Scope { LengthM = lengthM, States = states }; return; }
            if (Math.Abs(s.LengthM - lengthM) > 1e-9 * Math.Max(s.LengthM, lengthM))
                throw new ModelException(string.Format(CultureInfo.InvariantCulture, "persist scope \"{0}\": the elements that share it differ in lengthM ({1:G6} m and {2:G6} m). The states are kept against the depth in one medium: give the elements the same lengthM, or give each its own population label.", key, s.LengthM, lengthM));
            if (!s.States.SequenceEqual(states))
                throw new ModelException("persist scope \"" + key + "\": the populations that share it have different states (" + string.Join(", ", s.States) + " and " + string.Join(", ", states) + "). Give them the same states, or each its own label.");
        }

        /// <summary>The states at depth <paramref name="zeta"/> at the end of the previous pass into <paramref name="y"/> and the lab time of that
        /// window end; false before the first pass through this scope.</summary>
        public bool TryState(string key, (double, double) point, double zeta, double[] y, out double tEndS)
        {
            tEndS = 0;
            if (!_scopes.TryGetValue(key, out var s) || s.Points.Count == 0) return false;
            if (!s.Points.TryGetValue(point, out var t))
                throw new ModelException("persist scope \"" + key + "\": the transverse grids of the passes differ (no stored states at this point). Give the elements the same \"transverse\" grid (points and radiusM).");
            var z = t.Zeta; int n = z.Length;
            if (n == 1 || zeta <= z[0]) { Array.Copy(t.Y[0], y, y.Length); tEndS = t.TEnd[0]; return true; }
            if (zeta >= z[n - 1]) { Array.Copy(t.Y[n - 1], y, y.Length); tEndS = t.TEnd[n - 1]; return true; }
            int hi = Array.BinarySearch(z, zeta);
            if (hi >= 0) { Array.Copy(t.Y[hi], y, y.Length); tEndS = t.TEnd[hi]; return true; }
            hi = ~hi;
            int lo = hi - 1, first = Math.Max(0, Math.Min(lo - 1, n - 4)), count = Math.Min(4, n);
            for (int q = 0; q < y.Length; q++)
            {
                double v = 0;
                for (int a = 0; a < count; a++)
                {
                    double w = 1;
                    for (int b = 0; b < count; b++) if (b != a) w *= (zeta - z[first + b]) / (z[first + a] - z[first + b]);
                    v += w * t.Y[first + a][q];
                }
                double u = t.Y[lo][q], h = t.Y[hi][q];
                y[q] = Math.Max(Math.Min(u, h), Math.Min(Math.Max(u, h), v));
            }
            tEndS = t.TEnd[lo] + (t.TEnd[hi] - t.TEnd[lo]) * (zeta - z[lo]) / (z[hi] - z[lo]);
            return true;
        }

        /// <summary>Replaces the table of one point with the states of the pass just done (zeta ascending).</summary>
        public void Set(string key, (double, double) point, double[] zeta, double[][] y, double[] tEndS)
        {
            _scopes[key].Points[point] = new Table { Zeta = zeta, Y = y, TEnd = tEndS };
        }
    }
}
