// FidDiagnostics.cs -- free-induction-decay (FID) and line-response diagnostics of a HITRAN air path (WP MB6).
//
// Command "hitran.fid" (JSON in, JSON out; CLI, uf_command and ultrafast.command reach it through the plugin's command registry):
//   {air: {kind: "hitran", ...}, lengthM, pulse: {centerWavelengthM, durationFwhmS, ...}, windowS = 1e-9, dtS = auto,
//    windowsS: [[t0, t1], ...], fitWindowS: [t0, t1], bands: [{name, rangeNm | rangeCm1}], byMolecule = true,
//    pressuresPa: [...], topLines = 10, returnTrace = false}
//   -> windows (energy behind the pulse), components (per band and per molecule: energy, share, absorbed fraction), decay (fitted
//      e-fold), lines (the lines that drive the FID, with their Lorentz decay times), pressureScan, notes.
//
// Main members:
//   FidDiagnostics.Run(req)                 the command.
//   FidDiagnostics.Analyse(...)             the maths on a given air, pulse and grid (used by the tests).
//
// Physics (exp(-i w t) convention, as the engine): the lines multiply the pulse spectrum by H(w) = exp(i w Dn L / c - alpha L / 2).
// The FID is the field the lines add, fid(t) = IFT[ A(w) (H(w) - 1) ]; the smooth index (Ciddor) and the co-moving frame are not
// part of it. For one Lorentzian line (HWHM g, Gamma = 2 pi c g) in the thin limit alpha0 L << 1 and a pulse short against 1/Gamma
// it is |fid(t)| = (alpha0 L Gamma / 2) |A~(w0)| exp(-Gamma t), t > 0 after the pulse: the amplitude decays with 1/Gamma and the
// power with 1/(2 Gamma); the initial amplitude is independent of the width, (alpha0 Gamma / 2) = 1e4 c S (S in cm-2). A Doppler
// width multiplies the decay by exp(-(Gamma_D t)^2 / (4 ln 2)). Docs: docs/plugins/hitran.md ("FID and line-response diagnostics").
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Hitran
{
    /// <summary>The FID of one air (or one band or molecule of it): the field the lines add, in time, for both polarisation components.</summary>
    public sealed class FidField
    {
        public Complex[] X, Y;
        /// <summary>Fraction of the pulse energy removed by the lines (spectral overlap of the pulse with the line set): sum |A|^2 (1 - exp(-alpha L)) / sum |A|^2.</summary>
        public double AbsorbedFraction;
    }

    public static class FidDiagnostics
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        public const string CommandName = "hitran.fid";
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------------------------------------ the maths

        /// <summary>The FID of <paramref name="air"/> over <paramref name="lengthM"/> for the pulse on its grid.</summary>
        public static FidField Fid(HitranAirIndex air, PulseField pulse, double lengthM)
        {
            var g = pulse.Grid; int n = g.N;
            var omega = g.OmegaAbsolute;
            var (dn, alpha) = air.Compute(omega);
            var h = new Complex[n];
            double absorbed = 0, total = 0;
            for (int i = 0; i < n; i++)
            {
                double a = alpha[i] * lengthM;
                h[i] = Complex.Exp(new Complex(-0.5 * a, omega[i] * dn[i] * lengthM / C)) - Complex.One;
                double p = pulse.Ax[i].Magnitude * pulse.Ax[i].Magnitude + pulse.Ay[i].Magnitude * pulse.Ay[i].Magnitude;
                total += p; absorbed += p * (1.0 - Math.Exp(-a));
            }
            var fx = new Complex[n]; var fy = new Complex[n];
            for (int i = 0; i < n; i++) { fx[i] = pulse.Ax[i] * h[i]; fy[i] = pulse.Ay[i] * h[i]; }
            return new FidField { X = SpectralTransform.FreqToTime(fx), Y = SpectralTransform.FreqToTime(fy), AbsorbedFraction = total > 0 ? absorbed / total : 0 };
        }

        /// <summary>sum |field|^2 dt over the samples with t - t0 in [from, to) (J when the field is in sqrt(W)).</summary>
        public static double WindowEnergy(FidField f, FrequencyGrid g, double centroidS, double fromS, double toS)
        {
            double e = 0;
            for (int i = 0; i < g.N; i++)
            {
                double t = g.Time[i] - centroidS;
                if (t < fromS || t >= toS) continue;
                e += f.X[i].Real * f.X[i].Real + f.X[i].Imaginary * f.X[i].Imaginary + f.Y[i].Real * f.Y[i].Real + f.Y[i].Imaginary * f.Y[i].Imaginary;
            }
            return e * g.DTime;
        }

        /// <summary>Re sum conj(a) b dt over a window: the overlap of one component's FID with the total, for its share.</summary>
        private static double WindowOverlap(FidField a, FidField b, FrequencyGrid g, double centroidS, double fromS, double toS)
        {
            double e = 0;
            for (int i = 0; i < g.N; i++)
            {
                double t = g.Time[i] - centroidS;
                if (t < fromS || t >= toS) continue;
                e += (Complex.Conjugate(a.X[i]) * b.X[i]).Real + (Complex.Conjugate(a.Y[i]) * b.Y[i]).Real;
            }
            return e * g.DTime;
        }

        /// <summary>Power-weighted least-squares line through ln(power) against time over the window: the intensity e-fold time (s), and the weighted rms of
        /// the residual of ln(power). Samples below 1e-24 of the largest FID power in the window are left out (numerical floor); the weight (the power)
        /// keeps beat nulls of several lines from dominating the fit.</summary>
        public static (double IntensityEfoldS, double RmsLogResidual, int Samples) FitDecay(FidField f, FrequencyGrid g, double centroidS, double fromS, double toS)
        {
            var ts = new List<double>(); var ls = new List<double>(); var ws = new List<double>(); double pmax = 0;
            for (int i = 0; i < g.N; i++)
            {
                double t = g.Time[i] - centroidS;
                if (t < fromS || t >= toS) continue;
                double p = f.X[i].Real * f.X[i].Real + f.X[i].Imaginary * f.X[i].Imaginary + f.Y[i].Real * f.Y[i].Real + f.Y[i].Imaginary * f.Y[i].Imaginary;
                pmax = Math.Max(pmax, p);
                ts.Add(t - fromS); ws.Add(p); ls.Add(p > 0 ? Math.Log(p) : double.NaN);
            }
            double sw = 0, sx = 0, sy = 0, sxx = 0, sxy = 0; int m = 0;
            for (int i = 0; i < ts.Count; i++)
            {
                if (!(ws[i] > 1e-24 * pmax) || !(ws[i] > 1e-300)) continue;
                double w = ws[i]; sw += w; sx += w * ts[i]; sy += w * ls[i]; sxx += w * ts[i] * ts[i]; sxy += w * ts[i] * ls[i]; m++;
            }
            if (m < 3) return (double.NaN, double.NaN, m);
            double den = sw * sxx - sx * sx;
            if (!(Math.Abs(den) > 0)) return (double.NaN, double.NaN, m);
            double slope = (sw * sxy - sx * sy) / den, icpt = (sy - slope * sx) / sw, r = 0;
            for (int i = 0; i < ts.Count; i++)
            {
                if (!(ws[i] > 1e-24 * pmax) || !(ws[i] > 1e-300)) continue;
                double d = ls[i] - (icpt + slope * ts[i]); r += ws[i] * d * d;
            }
            return (slope < 0 ? -1.0 / slope : double.PositiveInfinity, Math.Sqrt(r / sw), m);
        }

        // ------------------------------------------------------------------------------------------------ the command

        public static JsonObject Run(JsonObject req, string baseDirectory = null)
        {
            var air = req.GetObject("air") ?? throw new JsonException("hitran.fid: \"air\" is required: the hitran air block, e.g. {\"kind\": \"hitran\", \"humidity\": 0.4, \"species\": {\"H2O\": true}}.");
            double L = req.GetDouble("lengthM", double.NaN);
            if (!(L > 0)) throw new JsonException("hitran.fid: \"lengthM\" (path length through the air, m) must be positive.");
            var pj = req.GetObject("pulse") ?? throw new JsonException("hitran.fid: \"pulse\" is required, e.g. {\"centerWavelengthM\": 1.03e-6, \"durationFwhmS\": 100e-15}.");
            var pj2 = pj.Has("energyJ") || pj.Has("peakPowerW") || pj.Has("averagePowerW") ? pj : Clone(pj).Set("energyJ", 1e-6);
            var spec = PulseSpec.FromJson(pj2, baseDirectory ?? ".");
            double tau = double.IsNaN(spec.DurationFwhmS) ? 100e-15 : spec.DurationFwhmS;
            double windowS = req.GetDouble("windowS", 1e-9);
            double dt = req.GetDouble("dtS", tau / 6.0);
            if (!(windowS > 0) || !(dt > 0)) throw new JsonException("hitran.fid: windowS and dtS must be positive.");
            int n = 2; while (n * dt < windowS && n < (1 << 23)) n *= 2;
            double wc = 2 * Math.PI * C / spec.ResolveCenterWavelengthM();
            var grid = FrequencyGrid.Create(n, dt, wc);
            var pulse = spec.Build(grid, false);
            double half = 0.5 * n * dt;

            var windows = new List<double[]>();
            var wa = req.GetArray("windowsS");
            if (wa != null) foreach (var w in wa) { var a = w.AsDoubleArray(); if (a.Length != 2 || !(a[1] > a[0])) throw new JsonException("hitran.fid: each entry of windowsS is [t0, t1] in s after the pulse, t1 > t0."); windows.Add(a); }
            else { windows.Add(new[] { Math.Min(10e-12, 0.01 * half), Math.Min(100e-12, 0.1 * half) }); windows.Add(new[] { Math.Min(100e-12, 0.1 * half), 0.9 * half }); }
            foreach (var w in windows) if (w[1] > 0.95 * half) throw new JsonException("hitran.fid: the window [" + w[0].ToString("G4", Ic) + ", " + w[1].ToString("G4", Ic) + "] s reaches the grid edge (half window "
                + half.ToString("G4", Ic) + " s): enlarge windowS, or the FID of the lines wraps round onto the pulse.");
            var fitW = req.GetDoubleArray("fitWindowS") ?? windows[0];

            int top0 = Math.Max(1, req.GetInt("topLines", 10)); int top = top0;
            var notes = new List<string>();
            var notesIn = new List<string>();
            var tAxis = grid.Time; var pt = pulse.TemporalAx(); var pty = pulse.TemporalAy();
            double ein = 0, tc = 0;
            for (int i = 0; i < n; i++) { double p = pt[i].Real * pt[i].Real + pt[i].Imaginary * pt[i].Imaginary + pty[i].Real * pty[i].Real + pty[i].Imaginary * pty[i].Imaginary; ein += p; tc += p * tAxis[i]; }
            double peakAmp = 0; for (int i = 0; i < n; i++) peakAmp = Math.Max(peakAmp, Math.Sqrt(pt[i].Real * pt[i].Real + pt[i].Imaginary * pt[i].Imaginary + pty[i].Real * pty[i].Real + pty[i].Imaginary * pty[i].Imaginary));
            tc /= Math.Max(ein, 1e-300); ein *= dt;

            var total = FromAir(air, null);
            var fidTotal = Fid(total, pulse, L);
            var o = new JsonObject();
            o.Set("lengthM", L).Set("windowS", n * dt).Set("dtS", dt).Set("samples", n).Set("cutoffCm1", total.CutoffCm1).Set("air", total.Description);
            o.Set("pulseEnergyJ", ein).Set("pulseCentroidS", tc).Set("absorbedFraction", fidTotal.AbsorbedFraction);

            var wl = new JsonArray(); double[] eTot = new double[windows.Count];
            for (int k = 0; k < windows.Count; k++)
            {
                eTot[k] = WindowEnergy(fidTotal, grid, tc, windows[k][0], windows[k][1]);
                wl.Add(new JsonObject().Set("fromS", windows[k][0]).Set("toS", windows[k][1]).Set("energyJ", eTot[k]).Set("energyFraction", eTot[k] / Math.Max(ein, 1e-300)));
            }
            o.Set("windows", wl);

            // components: bands and molecules, each alone; the share is the projection on the total (they add in the thin limit)
            var comps = new JsonArray(); var specs = new List<(string Name, string Kind, HitranAirIndex Air)>();
            var bands = req.GetArray("bands");
            if (bands != null) foreach (var bv in bands)
            {
                var b = bv.AsObject(); double lo, hi;
                if (b.Has("rangeNm")) { var r = b.GetDoubleArray("rangeNm"); lo = 1e7 / r[1]; hi = 1e7 / r[0]; }
                else if (b.Has("rangeCm1")) { var r = b.GetDoubleArray("rangeCm1"); lo = r[0]; hi = r[1]; }
                else throw new JsonException("hitran.fid: a band needs rangeNm or rangeCm1.");
                string name = b.GetString("name", (1e7 / hi).ToString("F0", Ic) + "-" + (1e7 / lo).ToString("F0", Ic) + " nm");
                specs.Add((name, "band", FromAir(air, o2 => { var cur = o2.GetDoubleArray("rangeCm1") ?? new[] { 6500.0, 14000.0 }; o2.Set("rangeCm1", JsonValue.FromArray(new[] { Math.Max(lo, cur[0]), Math.Min(hi, cur[1]) })); })));
            }
            if (req.GetBool("byMolecule", true))
            {
                var sp = air.GetObject("species") ?? new JsonObject().Set("H2O", true);
                if (sp.Count > 1) foreach (var kv in sp) { var key = kv.Key; specs.Add((key, "molecule", FromAir(air, o2 => { var one = new JsonObject(); one.Set(key, o2.GetObject("species")[key]); o2.Set("species", one); }))); }
            }
            foreach (var (name, kind, idx) in specs)
            {
                var f = Fid(idx, pulse, L);
                var cj = new JsonObject().Set("name", name).Set("kind", kind).Set("lines", idx.LineCount).Set("absorbedFraction", f.AbsorbedFraction);
                var cw = new JsonArray();
                for (int k = 0; k < windows.Count; k++)
                {
                    double e = WindowEnergy(f, grid, tc, windows[k][0], windows[k][1]);
                    double share = eTot[k] > 0 ? WindowOverlap(f, fidTotal, grid, tc, windows[k][0], windows[k][1]) / eTot[k] : 0;
                    cw.Add(new JsonObject().Set("energyJ", e).Set("energyFraction", e / Math.Max(ein, 1e-300)).Set("share", share));
                }
                cj.Set("windows", cw);
                comps.Add(cj);
            }
            if (comps.Count > 0)
            {
                // the shares of the components that partition the total (all bands, or all molecules) add to 1 when the lines are optically thin
                notes.Add("share = overlap of the component's FID with the total FID, over the window; the shares of bands (or of molecules) that cover all the lines add to 1 in the optically thin limit (alpha L << 1); energyFraction of components does not add (interference).");
            }
            o.Set("components", comps);

            // decay
            var fit = FitDecay(fidTotal, grid, tc, fitW[0], fitW[1]);
            o.Set("decay", new JsonObject().Set("fitFromS", fitW[0]).Set("fitToS", fitW[1]).Set("intensityEfoldS", fit.IntensityEfoldS).Set("fieldEfoldS", 2.0 * fit.IntensityEfoldS)
                .Set("rmsLogResidual", fit.RmsLogResidual).Set("samples", fit.Samples));
            var topRows = Lines(total, pulse, L, peakAmp, top0);
            foreach (var tr in topRows) if (tr.AsObject().GetDouble("lorentzFieldEfoldS", 0) > 0.2 * half) { notes.Add("a line's field e-fold (" + tr.AsObject().GetDouble("lorentzFieldEfoldS", 0).ToString("G3", Ic) + " s) is longer than a fifth of the half window (" + half.ToString("G3", Ic) + " s): the FID wraps round or is not resolved; enlarge windowS."); break; }
            if (fit.RmsLogResidual > 0.5) notes.Add("the FID in the fit window is not a single exponential (rms of ln(power) about the fit " + fit.RmsLogResidual.ToString("G3", Ic) + "): several lines beat; read the decay of single lines from \"lines\".");

            // lines that drive the FID
            o.Set("lines", Lines(total, pulse, L, peakAmp, top));

            // pressure scan
            var ps = req.GetDoubleArray("pressuresPa");
            if (ps != null && ps.Length > 0)
            {
                var rows = new JsonArray();
                foreach (var p in ps)
                {
                    var ap = FromAir(air, o2 => o2.Set("pressurePa", p));
                    var f = Fid(ap, pulse, L);
                    var ft = FitDecay(f, grid, tc, fitW[0], fitW[1]);
                    double e0 = WindowEnergy(f, grid, tc, windows[0][0], windows[0][1]);
                    var ln = Lines(ap, pulse, L, peakAmp, 1);
                    double t2 = ln.Count > 0 ? ln[0].AsObject().GetDouble("lorentzFieldEfoldS", double.NaN) : double.NaN;
                    rows.Add(new JsonObject().Set("pressurePa", p).Set("intensityEfoldS", ft.IntensityEfoldS).Set("fieldEfoldS", 2.0 * ft.IntensityEfoldS)
                        .Set("firstWindowEnergyFraction", e0 / Math.Max(ein, 1e-300)).Set("strongestLineLorentzFieldEfoldS", t2));
                }
                o.Set("pressureScan", rows);
            }
            if (req.GetBool("returnTrace", false))
            {
                // decimation (block maximum, linear in time) of the FID power, relative to the pulse peak power
                var ts = new List<double>(); var pw = new List<double>(); int step = Math.Max(1, n / 4096);
                for (int i = 0; i < n; i += step)
                {
                    double mx = 0; for (int j = i; j < Math.Min(n, i + step); j++) mx = Math.Max(mx, fidTotal.X[j].Real * fidTotal.X[j].Real + fidTotal.X[j].Imaginary * fidTotal.X[j].Imaginary + fidTotal.Y[j].Real * fidTotal.Y[j].Real + fidTotal.Y[j].Imaginary * fidTotal.Y[j].Imaginary);
                    ts.Add(tAxis[i] - tc); pw.Add(mx / Math.Max(peakAmp * peakAmp, 1e-300));
                }
                o.Set("traceTimeS", JsonValue.FromArray(ts)).Set("traceFidPowerRelPeak", JsonValue.FromArray(pw));
            }
            notes.Add("time is measured from the intensity centroid of the input pulse; the FID is the field the lines add (the smooth index of the air is not part of it). The default cutoff (25 cm-1) truncates the wings of strong lines; "
                + "the plugin reports the cutoff used.");
            o.Set("notes", JsonValue.FromArray(notes));
            return o;
        }

        /// <summary>The lines with the largest FID amplitude, strongest first: centre, Lorentz and Doppler widths, the initial field of the
        /// line's FID relative to the pulse's peak field, and the Lorentz e-fold times 1/Gamma (field) and 1/(2 Gamma) (power), Gamma = 2 pi c gamma_L.</summary>
        public static JsonArray Lines(HitranAirIndex air, PulseField pulse, double lengthM, double peakAmp, int top)
        {
            var g = pulse.Grid; var ls = air.Lines;
            var rows = new List<(double amp, JsonObject row)>();
            double lo = g.OmegaAbsolute[0], hi = g.OmegaAbsolute[g.N - 1];
            for (int j = 0; j < ls.Count; j++)
            {
                var l = ls.LineAt(j);
                double w = 2 * Math.PI * C * 100.0 * l.CentreCm1;
                if (w < lo || w > hi) continue;
                int k = (int)Math.Round((w - lo) / g.DOmega); if (k < 0 || k >= g.N) continue;
                double spec = Math.Sqrt(pulse.Ax[k].Magnitude * pulse.Ax[k].Magnitude + pulse.Ay[k].Magnitude * pulse.Ay[k].Magnitude) * g.DTime;   // |A~(w)|, continuous transform
                double amp = 1e4 * C * l.StrengthCm2 * lengthM * spec / Math.Max(peakAmp, 1e-300);
                double gamma = 2 * Math.PI * C * 100.0 * l.GammaLCm1;
                rows.Add((amp, new JsonObject().Set("centreCm1", l.CentreCm1).Set("wavelengthNm", 1e7 / l.CentreCm1).Set("lorentzHwhmCm1", l.GammaLCm1).Set("dopplerHwhmCm1", l.GammaDCm1)
                    .Set("strengthCm2", l.StrengthCm2).Set("opticalDepthAtCentre", 100.0 * l.StrengthCm2 / (Math.PI * l.GammaLCm1) * lengthM)
                    .Set("initialFieldRelPeak", amp).Set("lorentzFieldEfoldS", 1.0 / gamma).Set("lorentzPowerEfoldS", 0.5 / gamma)));
            }
            var arr = new JsonArray();
            foreach (var r in rows.OrderByDescending(x => x.amp).Take(Math.Max(0, top))) arr.Add(r.row);
            return arr;
        }

        private static HitranAirIndex FromAir(JsonObject air, Action<JsonObject> change)
        {
            var j = Clone(air);
            if (!j.Has("kind")) j.Set("kind", "hitran");
            change?.Invoke(j);
            return HitranAirIndex.FromSpec(new ModelSpec("hitran", j, ModelSource.EngineDefault, "hitran.fid air"));
        }

        private static JsonObject Clone(JsonObject o) => JsonValue.Parse(o.ToJson(false)).AsObject();
    }
}
