// ThzLedger.cs -- the THz field that travels on to later elements (physics.carryThz; 1-D, carrier-resolved generation).
//
// What it does: holds the spectrum S(Omega_k), k = 1..m, of the low-frequency field behind the optical pulse, in sqrt(W) s and in
// the retarded frame of the optical group delay (the normalisation of the lowFrequencySpectrum record: energy = sum 2 |S|^2 df,
// no zero frequency). Every field grid of a run has the envelope's time window, so bin N_field / 2 + k is Omega_k = k domega in
// every carrier-resolved element. A carrier-resolved element takes the field into its own grid (Enter, Inject, Exit); any other
// element acts on it through the action the compiler gave it (Apply: a medium, faces, a stated transmission, or block).
// |S|^2 is power in the medium the field is in. A carrier-resolved element's state is the real field referred to the carrier index
// n0 (E = e / sqrt(n0 c eps0 A_eff) at every frequency), so Enter multiplies by sqrt(n0 / n(Omega)) and Exit by its inverse, where
// the element has a THz split (its drive then takes n0 / n(Omega)); without a split both take n0 and the factor is 1.
// Each element books what happens to the THz in its loss table, so input - output = sum of the losses still holds:
// "THz brought in (carried)" (negative) + the THz losses + "THz output (carried)" = 0 for a linear element.
//
// Classes:
//   ThzAction   what an element does to a carried THz field (decided at compile time, CompilerThz.cs)
//   ThzLedger   Active, EnergyJ, HasY
//               void Apply(ThzAction, ElementRecord, frameDelayS, List<string> warnings)     linear elements
//               void Enter(ThzAction, ElementRecord, grid, jLo, vector, low)  -> Complex[] per bin for the element's field
//               void Exit(ThzAction, ElementRecord, NonlinearSegment, grid, exit field, jLo, vector, low)
//               (low: the element's drive factor n0 / n(Omega) per field bin, or null)
//
// Reference: docs/reference/thz.md#carrying-the-thz-to-later-elements.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;

namespace UltrafastEngine.Engine
{
    /// <summary>What an element does to a carried THz field.</summary>
    public sealed class ThzAction
    {
        /// <summary>"inject" (the element propagates it), "medium", "pass", "transmission", "filter" or "block".</summary>
        public string Kind { get; set; }
        /// <summary>The material of a medium or of a carrier-resolved element (index, absorption and faces).</summary>
        public Material Material { get; set; }
        public double LengthM { get; set; }
        /// <summary>A gas: the frequency (rad/s) at which its index model is evaluated for every THz frequency; 0 otherwise.</summary>
        public double GasOmega { get; set; }
        public bool FrontFace { get; set; }
        public bool BackFace { get; set; }
        public double PowerTransmission { get; set; } = 1.0;
        public double PhaseRad { get; set; }
        public ISpectralFilter Filter { get; set; }
        /// <summary>A note added to the element's record when a THz field reaches it.</summary>
        public string Note { get; set; }
    }

    /// <summary>The carried THz field (see the file header).</summary>
    public sealed class ThzLedger
    {
        public const string BroughtIn = "THz brought in (carried)", Output = "THz output (carried)", Fresnel = "THz Fresnel reflection",
            Absorption = "THz absorption", Blocked = "THz blocked (no THz description)", Stated = "THz transmission (thz key)";

        private Complex[] _x, _y;                  // index k = 1..m-1 (0 unused); null: nothing carried
        private FrequencyGrid _grid;               // the field grid of the element that made the field last
        private double _areaM2 = double.NaN, _radiusM = double.NaN;
        private Func<double, double> _index = _ => 1.0;   // index of the medium the field is in now (peak field)

        public bool Active => _x != null;
        public bool HasY => _y != null && Peak(_y) > 0;
        private double Df => _grid.DOmega / (2 * Math.PI);

        public double EnergyJ => Active ? Energy(_x, _y) : 0;

        private double Energy(Complex[] x, Complex[] y)
        {
            double e = 0;
            for (int k = 1; k < x.Length; k++) e += Sq(x[k]) + (y == null ? 0 : Sq(y[k]));
            return 2 * e * Df;
        }

        private static double Sq(Complex v) => v.Real * v.Real + v.Imaginary * v.Imaginary;
        private static double Peak(Complex[] a) { double m = 0; foreach (var v in a) m = Math.Max(m, Sq(v)); return m; }

        /// <summary>Adds to the element's loss table without the round-off floor of the optical ledger (a THz field is weak).</summary>
        private static void Book(ElementRecord rec, string mechanism, double energyJ)
        {
            if (energyJ == 0) return;
            rec.LossJ.TryGetValue(mechanism, out double v);
            rec.LossJ[mechanism] = v + energyJ;
        }

        private double[] Omega()
        {
            var w = new double[_x.Length - 1];
            for (int k = 1; k < _x.Length; k++) w[k - 1] = k * _grid.DOmega;
            return w;
        }

        /// <summary>The complex index n + i k of the action's material at every carried frequency.</summary>
        private Complex[] Index(ThzAction a, double[] w)
        {
            var n = new double[w.Length];
            var index = new Complex[w.Length];
            if (a.GasOmega > 0)
            {
                var one = new double[1]; a.Material.Index.Evaluate(new[] { a.GasOmega }, one);
                for (int i = 0; i < w.Length; i++) index[i] = one[0];
                return index;
            }
            a.Material.Index.Evaluate(w, n);
            var alpha = new double[w.Length];
            (a.Material.Index as IAttenuation)?.Evaluate(w, alpha);
            for (int i = 0; i < w.Length; i++) index[i] = new Complex(n[i], alpha[i] * PhysicalConstants.SpeedOfLightMPerS / (2 * w[i]));
            return index;
        }

        /// <summary>Multiplies bins 1.. of both components by h[k - 1] and returns the energy taken away.</summary>
        private double Multiply(Complex[] h)
        {
            double before = Energy(_x, _y);
            for (int k = 1; k < _x.Length; k++) { _x[k] *= h[k - 1]; if (_y != null) _y[k] *= h[k - 1]; }
            return before - Energy(_x, _y);
        }

        /// <summary>A normal-incidence face against vacuum or air (n = 1): the field factor times sqrt(Re n) at entry and over it at exit, so
        /// that |S|^2 is power on both sides; through both faces the factor is the Fresnel product 4 n / (1 + n)^2.</summary>
        private double Face(ThzAction a, bool entry)
        {
            var n = Index(a, Omega());
            var h = new Complex[n.Length];
            for (int i = 0; i < n.Length; i++) h[i] = entry ? 2.0 / (1 + n[i]) * Math.Sqrt(n[i].Real) : 2.0 * n[i] / (n[i] + 1) / Math.Sqrt(n[i].Real);
            return Multiply(h);
        }

        private void Clear() { _x = null; _y = null; }

        /// <summary>A linear element (or one that does not describe the THz) acts on the carried field. <paramref name="frameDelayS"/>: the group
        /// delay the element's optical terms took out of the frame.</summary>
        public void Apply(ThzAction a, ElementRecord rec, double frameDelayS, List<string> warnings)
        {
            if (!Active) return;
            double ein = EnergyJ;
            rec.Values["thzEnergyInJ"] = ein;
            Book(rec, BroughtIn, -ein);
            string kind = a?.Kind ?? "block";
            if (a?.Note != null) rec.Notes.Add(a.Note);
            if (kind == "block")
            {
                Book(rec, Blocked, ein);
                rec.Values["thzEnergyOutJ"] = 0;
                Clear();
                return;
            }
            var w = Omega();
            if (kind == "medium")
            {
                WarnDiffraction(a, rec, warnings);
                if (a.FrontFace) Book(rec, Fresnel, Face(a, true));
                var n = Index(a, w);
                var h = new Complex[w.Length];
                for (int i = 0; i < w.Length; i++)
                {
                    double l = a.LengthM / PhysicalConstants.SpeedOfLightMPerS;
                    h[i] = Complex.FromPolarCoordinates(Math.Exp(-w[i] * n[i].Imaginary * l), w[i] * (n[i].Real * l - frameDelayS));
                }
                Book(rec, Absorption, Multiply(h));
                if (a.BackFace) { Book(rec, Fresnel, Face(a, false)); _index = _ => 1.0; }
                else
                {
                    var m = a;
                    _index = om => Index(m, new[] { om })[0].Real;
                }
            }
            else if (kind == "transmission")
            {
                var h = Complex.FromPolarCoordinates(Math.Sqrt(a.PowerTransmission), a.PhaseRad);
                var all = new Complex[w.Length];
                for (int i = 0; i < w.Length; i++) all[i] = h;
                Book(rec, Stated, Multiply(all));
            }
            else if (kind == "filter")
            {
                CheckCovered(a.Filter, rec.Id, w);
                var t = new double[w.Length]; var ph = new double[w.Length];
                a.Filter.Evaluate(w, t, ph);
                var h = new Complex[w.Length];
                for (int i = 0; i < w.Length; i++) h[i] = Complex.FromPolarCoordinates(Math.Sqrt(Math.Max(0, Math.Min(1, t[i]))), ph[i]);
                Book(rec, Stated, Multiply(h));
            }
            double eout = EnergyJ;
            Book(rec, Output, eout);
            rec.Values["thzEnergyOutJ"] = eout;
            Arrays(rec);
        }

        /// <summary>A filter with measured data must cover the frequencies where the THz field is lit (above 1e-6 of its peak).</summary>
        private void CheckCovered(ISpectralFilter f, string id, double[] w)
        {
            if (!(f is TableFilter table)) return;
            double peak = Math.Max(Peak(_x), _y == null ? 0 : Peak(_y));
            double lo = double.NaN, hi = double.NaN;
            for (int k = 1; k < _x.Length; k++)
                if (Sq(_x[k]) + (_y == null ? 0 : Sq(_y[k])) > 1e-6 * peak) { if (double.IsNaN(lo)) lo = w[k - 1]; hi = w[k - 1]; }
            if (lo < table.MinOmega || hi > table.MaxOmega)
                throw new ModelException(string.Format(CultureInfo.InvariantCulture, "element '{0}': the thz filter's table does not cover the carried THz ({1:G3} to {2:G3} THz); give data that reach it, or a powerTransmission.",
                    id, lo / (2e12 * Math.PI), hi / (2e12 * Math.PI)));
        }

        private void WarnDiffraction(ThzAction a, ElementRecord rec, List<string> warnings)
        {
            if (!(_radiusM > 0) || !(a.LengthM > 0)) return;
            int top = 1;
            for (int k = 2; k < _x.Length; k++) if (Sq(_x[k]) > Sq(_x[top])) top = k;
            double f = top * Df, range = Math.PI * _radiusM * _radiusM * f / PhysicalConstants.SpeedOfLightMPerS;
            if (a.LengthM > range)
                warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}': THz diffraction over this element is not modelled: {1:G3} m is longer than the Rayleigh range {2:G3} m of a {3:G3} um beam at {4:G3} THz; the 1-D THz field is a plane wave.",
                    rec.Id, a.LengthM, range, _radiusM * 1e6, f * 1e-12));
        }

        /// <summary>Before a carrier-resolved element: the entry face, and the checks that the carried field fits its grid. Returns the
        /// spectrum of each component in the element's field bins (null when nothing is carried).</summary>
        public (Complex[] X, Complex[] Y)? Enter(ThzAction a, ElementRecord rec, FrequencyGrid field, int jLo, bool vector, double[] low = null)
        {
            if (!Active) return null;
            double ein = EnergyJ;
            rec.Values["thzEnergyInJ"] = ein;
            Book(rec, BroughtIn, -ein);
            if (a?.Note != null) rec.Notes.Add(a.Note);
            if (Math.Abs(field.DOmega - _grid.DOmega) > 1e-9 * _grid.DOmega)
                throw new ModelException("element '" + rec.Id + "': the carried THz was made on a different time window than this element's; keep one time window, or set physics.carryThz false.");
            if (HasY && !vector)
                throw new ModelException("element '" + rec.Id + "': the carried THz has a y component; this element runs scalar. Rotate to x before it, or set physics.carryThz false.");
            if (a != null && a.FrontFace) Book(rec, Fresnel, Face(a, true));
            int half = field.N / 2;
            double peak = Math.Max(Peak(_x), _y == null ? 0 : Peak(_y)), top = 0, dropped = 0;
            for (int k = 1; k < _x.Length; k++)
            {
                if (half + k < jLo) continue;
                double e = Sq(_x[k]) + (_y == null ? 0 : Sq(_y[k]));
                if (e > 1e-6 * peak) top = k * Df;
                dropped += 2 * e * Df;
            }
            if (top > 0)
                throw new ModelException(string.Format(CultureInfo.InvariantCulture, "element '{0}': the carried THz reaches {1:G3} THz, inside the envelope band of this element; set thzSplitHz on it.", rec.Id, top * 1e-12));
            Book(rec, Blocked, dropped);   // bins above the split that hold less than 1e-6 of the peak
            var x = new Complex[field.N]; var y = vector ? new Complex[field.N] : null;
            for (int k = 1; k < _x.Length && half + k < jLo; k++)
            {
                double toField = low != null && low[half + k] > 0 ? Math.Sqrt(low[half + k]) : 1.0;   // power in the medium -> field referred to n0
                x[half + k] = _x[k] * toField / field.DTime; x[half - k] = Complex.Conjugate(x[half + k]);
                if (y != null && _y != null) { y[half + k] = _y[k] * toField / field.DTime; y[half - k] = Complex.Conjugate(y[half + k]); }
            }
            return (x, y);
        }

        /// <summary>After a carrier-resolved element: the field below the split (bins N/2 + 1 up to jLo) becomes the carried one, through the
        /// exit face. Returns its energy inside the element.</summary>
        public double Exit(ThzAction a, ElementRecord rec, NonlinearSegment seg, FrequencyGrid field, Complex[] state, bool vector, int jLo, double[] low = null)
        {
            int nf = field.N, half = nf / 2, m = jLo - half;
            if (m <= 1) { Clear(); rec.Values["thzEnergyOutJ"] = 0; return 0; }
            _grid = field;
            _x = new Complex[m]; _y = vector ? new Complex[m] : null;
            for (int k = 1; k < m; k++)
            {
                double toPower = low != null && low[half + k] > 0 ? 1.0 / Math.Sqrt(low[half + k]) : 1.0;   // field referred to n0 -> power in the medium
                _x[k] = state[half + k] * toPower * field.DTime;
                if (_y != null) _y[k] = state[nf + half + k] * toPower * field.DTime;
            }
            _areaM2 = seg.Beam.EffectiveArea(seg.LengthM);
            _radiusM = seg.Beam.RadiusX(seg.LengthM);
            var material = seg.Material;
            double inside = EnergyJ;
            if (a != null && a.BackFace) { Book(rec, Fresnel, Face(a, false)); _index = _ => 1.0; }
            else _index = om => { var n = new double[1]; material.Index.Evaluate(new[] { om }, n); return n[0]; };
            double eout = EnergyJ;
            Book(rec, Output, eout);
            rec.Values["thzEnergyOutJ"] = eout;
            Arrays(rec);
            return inside;
        }

        /// <summary>Peak field (V/m) of the carried field with the generating element's effective area and the index n(Omega) of the medium it is
        /// in, taken per frequency: E(Omega) = S(Omega) / sqrt(n(Omega) c eps0 A_eff).</summary>
        public double PeakFieldVPerM(out double[] time, out double[] ex, out double[] ey)
        {
            int nf = _grid.N, half = nf / 2, m = _x.Length;
            double peak = 0;
            var toField = new double[m];
            double norm = PhysicalConstants.SpeedOfLightMPerS * PlasmaResponse.RateConstants.Eps0FPerM * _areaM2;
            for (int k = 1; k < m; k++) { double nk = _index(k * _grid.DOmega); toField[k] = nk > 0 ? 1.0 / Math.Sqrt(nk * norm) : 0; }
            int step = Math.Max(1, (int)Math.Floor(Math.PI / (2 * Math.Max((m - 1) * _grid.DOmega, _grid.DOmega) * _grid.DTime)));
            time = new double[(nf + step - 1) / step];
            ex = new double[time.Length]; ey = _y == null ? null : new double[time.Length];
            foreach (var (s, outv) in new[] { (_x, ex), (_y, ey) })
            {
                if (s == null) continue;
                var full = new Complex[nf]; var volts = new Complex[nf];
                for (int k = 1; k < m; k++)
                {
                    full[half + k] = s[k] / _grid.DTime; full[half - k] = Complex.Conjugate(full[half + k]);
                    volts[half + k] = full[half + k] * toField[k]; volts[half - k] = Complex.Conjugate(volts[half + k]);
                }
                var t = SpectralTransform.FreqToTime(full);
                var tv = SpectralTransform.FreqToTime(volts);
                for (int i = 0; i < nf; i++) peak = Math.Max(peak, Math.Abs(tv[i].Real));
                for (int k = 0; k < time.Length; k++) outv[k] = t[k * step].Real;
            }
            for (int k = 0; k < time.Length; k++) time[k] = _grid.Time[k * step];
            return peak;
        }

        /// <summary>The carried field as it leaves the element, on the element's record.</summary>
        private void Arrays(ElementRecord rec)
        {
            int m = _x.Length;
            var freq = new double[m];
            for (int k = 0; k < m; k++) freq[k] = k * Df;
            rec.AddArray("thzFrequencyHz", freq, "Hz", "frequency axis of the carried THz field");
            foreach (var (s, suffix) in new[] { (_x, ""), (_y, "Y") })
            {
                if (s == null) continue;
                var spec = new double[2 * m];
                for (int k = 1; k < m; k++) { spec[2 * k] = s[k].Real; spec[2 * k + 1] = s[k].Imaginary; }
                rec.AddArray("thzSpectrum" + suffix, spec, "sqrt(W) s", "carried THz field leaving the element (re, im), as lowFrequencySpectrum; zero at zero frequency", m, 2);
            }
            double peak = PeakFieldVPerM(out var time, out var ex, out var ey);
            rec.Values["thzPeakFieldVPerM"] = peak;
            rec.AddArray("thzTimeS", time, "s", "time axis of the carried THz field (retarded frame of the optical group delay)");
            rec.AddArray("thzField", ex, "sqrt(W)", "carried THz field e(t) (the transform of thzSpectrum); V/m = e / sqrt(n c eps0 A_eff) with the generating element's A_eff where the index n of the medium it is in is flat over the THz band (in air after an exit face)");
            if (ey != null) rec.AddArray("thzFieldY", ey, "sqrt(W)", "carried THz field e(t), y component");
        }
    }
}
