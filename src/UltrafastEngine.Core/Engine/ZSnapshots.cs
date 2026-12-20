// ZSnapshots.cs -- field snapshots along z inside a nonlinear propagating element (outputs.zSnapshots: N).
//
// The CPU steppers (Physics/Nonlinear.cs) end a step exactly on each of N equally spaced positions z_k = k L / N (k = 1..N) and hand a
// copy of the propagated state to this sink, which turns it into the envelope spectrum on the pulse grid. After the element (its Post
// terms included) the last snapshot, z = L, is replaced by the element's output, so it equals the output exactly. The arrays go to the
// element's record and so to result.npz as el_<id>_zsnap_*.
//
//   class ZSnapshotSink
//     static ZSnapshotSink For(CompiledRun cr, CompiledElement el, double lengthM, RunResult res)   null unless outputs.zSnapshots selects el
//     void Attach(StepStatistics stats, Func<Complex[], (Complex[] ax, Complex[] ay)> convert)        hooks the stepper
//     void Finish(ElementRecord rec, PulseField output)                                               writes the arrays
//     static long BytesPerElement(int gridN, int snapshots)                                            memory estimate (40 B per sample)
//
// Reference: docs/reference/outputs.md (z snapshots), docs/reference/memory.md.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;

namespace UltrafastEngine.Engine
{
    internal sealed class ZSnapshotSink
    {
        /// <summary>Bytes held per snapshot sample: the converted complex spectrum (16) and the exported re, im, power arrays (24).</summary>
        public const int BytesPerSample = 40;

        private readonly int _n; private readonly double[] _z;
        private readonly List<Complex[]> _ax = new List<Complex[]>(), _ay = new List<Complex[]>();

        private ZSnapshotSink(int n, double lengthM) { _n = n; _z = Enumerable.Range(1, n).Select(k => lengthM * k / n).ToArray(); _z[n - 1] = lengthM; }

        public static long BytesPerElement(int gridN, int snapshots) => (long)BytesPerSample * gridN * snapshots;

        /// <summary>True when outputs.zSnapshots / zSnapshotElements select this element.</summary>
        public static bool Selects(Specs.OutputOptions o, string id)
            => o != null && o.ZSnapshots > 0 && (o.ZSnapshotElements.Count == 0 || o.ZSnapshotElements.Contains(id, StringComparer.OrdinalIgnoreCase));

        public static ZSnapshotSink For(CompiledRun cr, CompiledElement el, double lengthM, RunResult res)
            => Selects(cr.Run.Outputs, el.Id) && lengthM > 0 ? new ZSnapshotSink(cr.Run.Outputs.ZSnapshots, lengthM) : null;

        /// <summary>As <see cref="Attach(StepStatistics, Func{Complex[], ValueTuple{Complex[], Complex[]}})"/>, the converter also gets the snapshot position z (m).</summary>
        public void Attach(StepStatistics stats, Func<double, Complex[], (Complex[] ax, Complex[] ay)> convert)
        {
            stats.SnapshotZ = _z;
            stats.OnSnapshot = (k, z, s) => { var (x, y) = convert(z, s); _ax.Add(x); _ay.Add(y); };
        }

        public void Attach(StepStatistics stats, Func<Complex[], (Complex[] ax, Complex[] ay)> convert)
        {
            stats.SnapshotZ = _z;
            stats.OnSnapshot = (k, z, s) => { var (x, y) = convert(s); _ax.Add(x); _ay.Add(y); };
        }

        public void Finish(ElementRecord rec, PulseField output)
        {
            if (_ax.Count != _n) { rec.Notes.Add("outputs.zSnapshots: the stepper returned " + _ax.Count + " of " + _n + " snapshots; none are written"); return; }
            if (_ax[0].Length != output.Ax.Length) { rec.Notes.Add("outputs.zSnapshots: the element changed the grid; no snapshots are written"); return; }
            // z = L is the element output (after the Post terms): exact by construction
            _ax[_n - 1] = (Complex[])output.Ax.Clone();
            bool y = _ay.Any(a => a != null);
            if (y) _ay[_n - 1] = (Complex[])output.Ay.Clone();
            int gn = output.Grid.N;
            rec.AddArray("zsnap_z_m", _z, "m", "z snapshot positions along the element", _n);
            rec.AddArray("zsnap_time_s", output.Grid.Time, "s", "time axis of zsnap_power_w", gn);
            rec.AddArray("zsnap_omega_radPerS", output.Grid.OmegaAbsolute, "rad/s", "absolute angular frequency of zsnap_ax_re / zsnap_ax_im", gn);
            Flat("zsnap_ax_re", "real part of the spectral envelope Ax at each z (grid order)", _ax, c => c.Real, gn, rec);
            Flat("zsnap_ax_im", "imaginary part of the spectral envelope Ax at each z", _ax, c => c.Imaginary, gn, rec);
            if (y)
            {
                Flat("zsnap_ay_re", "real part of the spectral envelope Ay at each z", _ay, c => c.Real, gn, rec);
                Flat("zsnap_ay_im", "imaginary part of the spectral envelope Ay at each z", _ay, c => c.Imaginary, gn, rec);
            }
            var pw = new double[_n * gn];
            for (int k = 0; k < _n; k++)
            {
                var p = output.WithSpectrum(_ax[k], y ? _ay[k] ?? new Complex[gn] : new Complex[gn]);
                Array.Copy(PulseMetrics.TemporalPower(p), 0, pw, k * gn, gn);
            }
            rec.AddArray("zsnap_power_w", pw, "W", "temporal power at each z", _n, gn);
            _ax.Clear(); _ay.Clear();
        }

        private void Flat(string name, string desc, List<Complex[]> src, Func<Complex, double> f, int gn, ElementRecord rec)
        {
            var d = new double[_n * gn];
            for (int k = 0; k < _n; k++) { var a = src[k]; if (a == null) continue; for (int i = 0; i < gn; i++) d[k * gn + i] = f(a[i]); }
            rec.AddArray(name, d, "sqrt(W) per bin", desc + " (grid units, as output_ax_re)", _n, gn);
        }
    }
}
