// PopulationStore.cs -- the states of persisting populations ("persist" on a population model, docs/reference/ionization.md#populations-that-persist-
// between-passes) and of a persisting plasma (ionization.persist, Physics/PlasmaPersist.cs), kept between the passes of one execution of a system.
//
// One store belongs to one execution (Engine/Executor.cs makes it), so study points and threads never share it. For each scope key ("element:ID" or
// "label:NAME") and transverse point it holds a table over the normalised depth zeta = z / L of the element: the states at the end of the time window
// and the lab time of that sample. A pass relaxes the table of the previous one over the dark gap, once, and reads it (cubic interpolation in zeta, limited to the range
// of the two neighbouring samples, constant beyond the ends); at the end of the pass the states of the accepted step positions replace it
// (Physics/UserPopulation.cs, PopulationResponse.Freeze). Tables are read concurrently during a pass and written only between passes.
//
// Main type:
//   sealed class PopulationStore
//     void Join(string key, double lengthM, string[] states)        checks that the members of a scope fit together (ModelException)
//     void Tie(string populationLabel, string plasmaKey)            one plasma group per label of a coupled population
//     bool TryTable(string key, (double, double) point, out zeta, out y, out tEndS)   false before the first pass
//     static double Interpolate(double[] zeta, double[][] y, double[] tEndS, double at, double[] state)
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

        private readonly Dictionary<string, string> _ties = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>A coupled population is kept with its plasma: elements that give it one label must give their plasma one too.</summary>
        internal void Tie(string populationLabel, string plasmaKey)
        {
            if (!_ties.TryGetValue(populationLabel, out var key)) _ties[populationLabel] = plasmaKey;
            else if (key != plasmaKey)
                throw new ModelException("persist scope \"label:" + populationLabel + "\": the elements that share this coupled population keep their plasma under different ionization.persist labels. A coupled population is kept with its plasma: give them one persist.label, or the populations different labels.");
        }

        /// <summary>Declares that a population of an element of length <paramref name="lengthM"/> belongs to <paramref name="key"/>.</summary>
        public void Join(string key, double lengthM, string[] states)
        {
            if (!_scopes.TryGetValue(key, out var s)) { _scopes[key] = new Scope { LengthM = lengthM, States = states }; return; }
            if (Math.Abs(s.LengthM - lengthM) > 1e-9 * Math.Max(s.LengthM, lengthM))
                throw new ModelException(string.Format(CultureInfo.InvariantCulture, "persist scope \"{0}\": the elements that share it differ in lengthM ({1:G6} m and {2:G6} m). The states are kept against the depth in one medium: give the elements the same lengthM, or give each its own population label.", key, s.LengthM, lengthM));
            if (!s.States.SequenceEqual(states))
                throw new ModelException("persist scope \"" + key + "\": the populations that share it have different states (" + string.Join(", ", s.States) + " and " + string.Join(", ", states) + "). Give them the same states, or each its own label.");
        }

        /// <summary>The stored table of one point (depths ascending, the states and the lab time of each window end); false before the first pass
        /// through this scope. The arrays are read only.</summary>
        public bool TryTable(string key, (double, double) point, out double[] zeta, out double[][] y, out double[] tEndS)
        {
            zeta = null; y = null; tEndS = null;
            if (!_scopes.TryGetValue(key, out var s) || s.Points.Count == 0) return false;
            if (!s.Points.TryGetValue(point, out var t))
                throw new ModelException("persist scope \"" + key + "\": the transverse grids of the passes differ (no stored states at this point). Give the elements the same \"transverse\" grid (points and radiusM).");
            zeta = t.Zeta; y = t.Y; tEndS = t.TEnd;
            return true;
        }

        /// <summary>The states at depth <paramref name="zeta"/> of a table (depths <paramref name="z"/>) into <paramref name="y"/>: cubic in zeta,
        /// limited to the range of the two neighbouring samples, constant beyond the ends. Returns <paramref name="tEnd"/> there (linear).</summary>
        public static double Interpolate(double[] z, double[][] table, double[] tEnd, double zeta, double[] y)
        {
            int n = z.Length;
            if (n == 1 || zeta <= z[0]) { Array.Copy(table[0], y, y.Length); return tEnd[0]; }
            if (zeta >= z[n - 1]) { Array.Copy(table[n - 1], y, y.Length); return tEnd[n - 1]; }
            int hi = Array.BinarySearch(z, zeta);
            if (hi >= 0) { Array.Copy(table[hi], y, y.Length); return tEnd[hi]; }
            hi = ~hi;
            int lo = hi - 1, first = Math.Max(0, Math.Min(lo - 1, n - 4)), count = Math.Min(4, n);
            for (int q = 0; q < y.Length; q++)
            {
                double v = 0;
                for (int a = 0; a < count; a++)
                {
                    double w = 1;
                    for (int b = 0; b < count; b++) if (b != a) w *= (zeta - z[first + b]) / (z[first + a] - z[first + b]);
                    v += w * table[first + a][q];
                }
                double u = table[lo][q], h = table[hi][q];
                y[q] = Math.Max(Math.Min(u, h), Math.Min(Math.Max(u, h), v));
            }
            return tEnd[lo] + (tEnd[hi] - tEnd[lo]) * (zeta - z[lo]) / (z[hi] - z[lo]);
        }

        /// <summary>The table of one point from the states at the window end of the evaluations of a pass (<paramref name="ends"/>, by depth
        /// in metres; the last evaluation of a depth wins): the accepted step positions, or every evaluated one without them.</summary>
        internal void SetFromEnds(string key, (double, double) point, Dictionary<double, (long Order, double[] Y, double TEnd)> ends, IReadOnlyList<double> acceptedZ, double length)
        {
            var zs = ends.Keys.OrderBy(z => z).ToArray();
            var chosen = new SortedDictionary<double, (long Order, double[] Y, double TEnd)>();
            if (acceptedZ != null && acceptedZ.Count > 1)
            {
                double eps = 1e-9 * length;
                foreach (var z in acceptedZ)
                {
                    int i = Array.BinarySearch(zs, z - eps); if (i < 0) i = ~i;
                    (long Order, double[] Y, double TEnd) best = (-1, null, 0);
                    for (; i < zs.Length && zs[i] <= z + eps; i++) if (ends[zs[i]].Order > best.Order) best = ends[zs[i]];
                    if (best.Y != null) chosen[length > 0 ? Math.Min(1, z / length) : 0] = best;
                }
            }
            if (chosen.Count == 0) foreach (var z in zs) chosen[length > 0 ? Math.Min(1, z / length) : 0] = ends[z];
            Set(key, point, chosen.Keys.ToArray(), chosen.Values.Select(v => v.Y).ToArray(), chosen.Values.Select(v => v.TEnd).ToArray());
        }

        /// <summary>Replaces the table of one point with the states of the pass just done (zeta ascending).</summary>
        public void Set(string key, (double, double) point, double[] zeta, double[][] y, double[] tEndS)
        {
            _scopes[key].Points[point] = new Table { Zeta = zeta, Y = y, TEnd = tEndS };
        }
    }
}
