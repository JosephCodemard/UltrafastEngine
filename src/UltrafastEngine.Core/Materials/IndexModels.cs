using System;
using System.Globalization;
using System.Numerics;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Materials
{
    /// <summary>Helpers shared by index models.</summary>
    internal static class Wl
    {
        public const double C = PhysicalConstants.SpeedOfLightMPerS;
        public static double OmegaToLambdaM(double w) => w > 0 ? 2.0 * Math.PI * C / w : double.NaN;
        public static double OmegaToLambdaUm(double w) => OmegaToLambdaM(w) * 1e6;
    }

    /// <summary>Constant index (e.g. vacuum = 1, or a quick "n = 1.45" estimate).</summary>
    public sealed class ConstantIndex : IRefractiveIndex
    {
        public double Value { get; }
        public ConstantIndex(double n) { Value = n; }
        public string Description => "constant n = " + Value.ToString("G8", System.Globalization.CultureInfo.InvariantCulture);
        public void Evaluate(double[] omega, double[] nOut) { for (int i = 0; i < omega.Length; i++) nOut[i] = Value; }
    }

    /// <summary>
    /// Sellmeier: n^2 = A + sum_i B_i lambda^2 / (lambda^2 - C_i), lambda in micrometres (C_i in um^2),
    /// the form used by Schott, Malitson, refractiveindex.info "formula 2". JSON:
    /// <c>{"kind":"sellmeier","B":[...],"C":[...],"A":1}</c>. A defaults to 1.
    /// </summary>
    public sealed class SellmeierIndex : IRefractiveIndex
    {
        public double A { get; }
        public double[] B { get; }
        public double[] C { get; }
        public string Name { get; }
        public SellmeierIndex(double[] b, double[] c, double a = 1.0, string name = null)
        {
            if (b == null || c == null || b.Length != c.Length) throw new ArgumentException("Sellmeier B and C must have equal length.");
            A = a; B = b; C = c; Name = name;
        }
        public string Description => "sellmeier" + (Name != null ? " (" + Name + ")" : "") + " B=[" + string.Join(",", B.Select(x => x.ToString("G6", System.Globalization.CultureInfo.InvariantCulture))) + "]";
        public void Evaluate(double[] omega, double[] nOut)
        {
            for (int i = 0; i < omega.Length; i++)
            {
                double l2 = Wl.OmegaToLambdaUm(omega[i]); l2 *= l2;
                double n2 = A;
                for (int k = 0; k < B.Length; k++) n2 += B[k] * l2 / (l2 - C[k]);
                nOut[i] = n2 > 0 ? Math.Sqrt(n2) : double.NaN;
            }
        }
    }

    /// <summary>Sellmeier with an infrared correction term (common for crystals):
    /// n^2 = A + sum B_k lambda^2 / (lambda^2 - C_k) - D lambda^2 (lambda in um).</summary>
    public sealed class SellmeierIrIndex : IRefractiveIndex
    {
        public double A { get; } public double[] B { get; } public double[] C { get; } public double D { get; }
        public string Name { get; }
        public SellmeierIrIndex(double a, double[] b, double[] c, double d, string name = null) { A = a; B = b; C = c; D = d; Name = name; }
        public string Description => "sellmeier + IR term" + (Name != null ? " (" + Name + ")" : "");
        public void Evaluate(double[] omega, double[] nOut)
        {
            for (int i = 0; i < omega.Length; i++)
            {
                double l2 = Wl.OmegaToLambdaUm(omega[i]); l2 *= l2;
                double n2 = A - D * l2;
                for (int k = 0; k < B.Length; k++) n2 += B[k] * l2 / (l2 - C[k]);
                nOut[i] = n2 > 0 ? Math.Sqrt(n2) : double.NaN;
            }
        }
    }

    /// <summary>
    /// Tabulated complex index n + ik of an absorbing material (a metal), linear in wavelength, end values held outside the table.
    /// It is both the real index and the absorption: alpha = 4 pi k / lambda (1/m), so ThinFilm.ComplexIndex recovers n + ik and a mirror
    /// whose "after" is this material gets the complex Fresnel coefficients (physics convention exp(-i omega t), k &gt; 0).
    /// Catalogue form: {"model": "tabulatedNk", "wavelengthsUm": [...], "n": [...], "k": [...]} with ascending wavelengths.
    /// </summary>
    public sealed class TabulatedNkIndex : IRefractiveIndex, IAttenuation
    {
        private readonly double[] _l, _n, _k; private readonly string _d;
        public TabulatedNkIndex(double[] wavelengthsUm, double[] n, double[] k, string name)
        {
            if (wavelengthsUm == null || wavelengthsUm.Length < 2 || n == null || k == null || n.Length != wavelengthsUm.Length || k.Length != wavelengthsUm.Length)
                throw new ModelException("tabulatedNk needs wavelengthsUm, n and k of equal length (at least 2).");
            for (int i = 1; i < wavelengthsUm.Length; i++)
                if (!(wavelengthsUm[i] > wavelengthsUm[i - 1])) throw new ModelException("tabulatedNk: wavelengthsUm must be strictly ascending (row " + i + ").");
            _l = wavelengthsUm; _n = n; _k = k;
            _d = name + " (n + ik table, " + wavelengthsUm[0].ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + "-" + wavelengthsUm[wavelengthsUm.Length - 1].ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " um)";
        }
        public string Description => _d;
        private static double At(double[] x, double[] y, double v)
        {
            if (v <= x[0]) return y[0];
            if (v >= x[x.Length - 1]) return y[y.Length - 1];
            int lo = 0, hi = x.Length - 1;
            while (hi - lo > 1) { int m = (lo + hi) / 2; if (x[m] <= v) lo = m; else hi = m; }
            return y[lo] + (v - x[lo]) / (x[hi] - x[lo]) * (y[hi] - y[lo]);
        }
        public void Evaluate(double[] omega, double[] nOut)
        {
            for (int i = 0; i < omega.Length; i++) nOut[i] = omega[i] > 0 ? At(_l, _n, Wl.OmegaToLambdaUm(omega[i])) : double.NaN;
        }
        void IAttenuation.Evaluate(double[] omega, double[] alpha)
        {
            for (int i = 0; i < omega.Length; i++)
            {
                double lm = Wl.OmegaToLambdaM(omega[i]);
                alpha[i] = omega[i] > 0 ? 4 * Math.PI * At(_l, _k, lm * 1e6) / lm : 0;
            }
        }
    }

    /// <summary>Cauchy: n = A + B/lambda^2 + C/lambda^4 + ... (lambda in um). JSON: {"kind":"cauchy","coefficients":[A,B,C,...]}</summary>
    public sealed class CauchyIndex : IRefractiveIndex
    {
        public double[] Coefficients { get; }
        public CauchyIndex(double[] coefficients) { Coefficients = coefficients; }
        public string Description => "cauchy";
        public void Evaluate(double[] omega, double[] nOut)
        {
            for (int i = 0; i < omega.Length; i++)
            {
                double l2 = Wl.OmegaToLambdaUm(omega[i]); l2 *= l2;
                double n = 0, p = 1;
                foreach (var c in Coefficients) { n += c / p; p *= l2; }
                nOut[i] = n;
            }
        }
    }

    /// <summary>
    /// Tabulated n(lambda), cubic-spline interpolated in omega; outside the table it continues with constant
    /// slope dn/domega (so group index stays finite) -- flagged in the provenance report. This is the form the
    /// Zemax binding exports (OpticStudio's own index at each sample wavelength). JSON:
    /// <c>{"kind":"table","wavelengthsM":[...],"n":[...]}</c> (or "wavelengthsUm"/"wavelengthsNm").
    /// </summary>
    public sealed class TableIndex : IRefractiveIndex
    {
        private readonly double[] _w, _n;
        private readonly NaturalCubicSpline _spline;
        private readonly LinearInterpolator _lin;
        public TableIndex(double[] wavelengthsM, double[] n)
        {
            if (wavelengthsM.Length != n.Length || n.Length == 0) throw new ArgumentException("Index table: wavelength and n arrays must have equal, non-zero length.");
            var pts = wavelengthsM.Select((l, i) => (w: 2 * Math.PI * Wl.C / l, n: n[i])).OrderBy(p => p.w).ToArray();
            _w = pts.Select(p => p.w).ToArray();
            _n = pts.Select(p => p.n).ToArray();
            if (_w.Length >= 4) _spline = new NaturalCubicSpline(_w, _n);
            else if (_w.Length >= 2) _lin = new LinearInterpolator(_w, _n);
        }
        public double MinOmega => _w[0];
        public double MaxOmega => _w[_w.Length - 1];
        public string Description => "table (" + _w.Length + " points, " + (Wl.OmegaToLambdaM(MaxOmega) * 1e9).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "-" + (Wl.OmegaToLambdaM(MinOmega) * 1e9).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " nm)";
        public void Evaluate(double[] omega, double[] nOut)
        {
            for (int i = 0; i < omega.Length; i++)
            {
                double w = omega[i];
                if (_spline != null) nOut[i] = _spline.EvaluateLinearExtrapolate(w);
                else if (_lin != null)
                {
                    double slope = (_n[_n.Length - 1] - _n[0]) / (_w[_w.Length - 1] - _w[0]);
                    nOut[i] = w < _w[0] ? _n[0] + slope * (w - _w[0]) : w > _w[_w.Length - 1] ? _n[_n.Length - 1] + slope * (w - _w[_w.Length - 1]) : _lin.Evaluate(w);
                }
                else nOut[i] = _n[0];
            }
        }
    }

    /// <summary>n from an expression in omega, lambda (m), lambda_um, lambda_nm, nu (Hz). JSON:
    /// <c>{"kind":"expression","expr":"sqrt(1 + 0.6961663*lambda_um^2/(lambda_um^2-0.0684043^2))","params":{}}</c></summary>
    public sealed class ExpressionIndex : IRefractiveIndex
    {
        public static readonly string[] Vars = { "omega", "lambda", "lambda_um", "lambda_nm", "nu" };
        private readonly CompiledExpression _e;
        /// <summary><paramref name="signals"/>: the run's signals (a bare name is the signal at t = 0; V(x) applies it to x).</summary>
        public ExpressionIndex(string expr, IReadOnlyDictionary<string, double> p, ISignalResolver signals = null) { _e = CompiledExpression.Compile(expr, Vars, p, signals); }
        public string Description => "expression \"" + _e.Text + "\"";
        public void Evaluate(double[] omega, double[] nOut)
        {
            int n = omega.Length;
            var l = new double[n]; var lu = new double[n]; var ln = new double[n]; var nu = new double[n];
            for (int i = 0; i < n; i++) { l[i] = Wl.OmegaToLambdaM(omega[i]); lu[i] = l[i] * 1e6; ln[i] = l[i] * 1e9; nu[i] = omega[i] / (2 * Math.PI); }
            var r = _e.Evaluate(new Dictionary<string, double[]> { { "omega", omega }, { "lambda", l }, { "lambda_um", lu }, { "lambda_nm", ln }, { "nu", nu } }, n);
            Array.Copy(r, nOut, n);
        }
    }

    /// <summary>A complex index n + i k from two expressions in omega, lambda (m), lambda_um, lambda_nm, nu (Hz): <c>expr</c> gives n,
    /// <c>exprIm</c> the extinction coefficient k (positive = absorption, E ~ e^{-i omega t}). As an attenuation it gives the power
    /// absorption coefficient alpha = 2 omega k / c (1/m), so a material with this index absorbs exp(-4 pi k L / lambda).
    /// JSON: <c>{"kind":"expression","expr":"1.45","exprIm":"1e-6"}</c></summary>
    public sealed class ComplexExpressionIndex : IRefractiveIndex, IAttenuation
    {
        private readonly ExpressionIndex _re, _im;
        public ComplexExpressionIndex(string expr, string exprIm, IReadOnlyDictionary<string, double> p, ISignalResolver signals = null) { _re = new ExpressionIndex(expr, p, signals); _im = new ExpressionIndex(exprIm, p, signals); }
        public string Description => _re.Description + " + i " + _im.Description;
        string IAttenuation.Description => "2 omega k / c, k = " + _im.Description;
        public void Evaluate(double[] omega, double[] nOut) => _re.Evaluate(omega, nOut);
        /// <summary>The extinction coefficient k at each frequency.</summary>
        public void EvaluateK(double[] omega, double[] kOut) => _im.Evaluate(omega, kOut);
        void IAttenuation.Evaluate(double[] omega, double[] alphaPerMOut)
        {
            _im.Evaluate(omega, alphaPerMOut);
            for (int i = 0; i < omega.Length; i++) alphaPerMOut[i] *= 2 * omega[i] / Wl.C;
        }
    }

    /// <summary>A sum of Lorentz oscillators, the complex index of a resonant medium (phonons in the THz band):
    /// eps(w) = eps_inf + sum_j S_j w_j^2 / (w_j^2 - w^2 - i g_j w), n + i k = sqrt(eps) with k &gt;= 0 (e^(-i w t): absorbing).
    /// Keys: <c>epsInf</c>, <c>oscillators</c> (<c>frequencyHz</c> = w_j / 2 pi, <c>strength</c> = S_j, <c>linewidthHz</c> = g_j / 2 pi).
    /// As an attenuation it gives alpha = 2 w k / c (1/m).</summary>
    public sealed class LorentzOscillatorIndex : IRefractiveIndex, IAttenuation
    {
        public readonly struct Oscillator
        {
            public readonly double OmegaRad, Strength, GammaRad;
            public Oscillator(double frequencyHz, double strength, double linewidthHz) { OmegaRad = 2 * Math.PI * frequencyHz; Strength = strength; GammaRad = 2 * Math.PI * linewidthHz; }
        }

        private readonly double _epsInf;
        private readonly Oscillator[] _osc;
        /// <summary>The catalogue quantity the numbers come from ("thzCatalogue"), or null.</summary>
        public CatalogueQuantity Source { get; private set; }
        /// <summary>The lowest frequency (Hz) of the data behind <see cref="Source"/>; below it the Lorentz form is an extrapolation. 0 without a source.</summary>
        public double ValidFromHz { get; private set; }

        /// <summary>A far-infrared entry of the catalogue (kind "thz", e.g. "GaP"): wavenumbers (cm^-1) converted with f = c * wavenumber.</summary>
        public static LorentzOscillatorIndex FromThzCatalogue(string material)
        {
            var entry = Catalogue.Entries("thz").FirstOrDefault(x => string.Equals(x.Id, material, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Id, material + "-THz", StringComparison.OrdinalIgnoreCase));
            if (entry == null)
                throw new ArgumentException("thzCatalogue: no far-infrared data for \"" + material + "\". The catalogue has: " + string.Join(", ", Catalogue.Entries("thz").Select(x => x.Id.EndsWith("-THz", StringComparison.Ordinal) ? x.Id.Substring(0, x.Id.Length - 4) : x.Id)) + "; give other materials a \"lorentzOscillators\" index.");
            var q = entry.Q("index");
            const double cCmPerS = 100 * Wl.C;
            var list = new List<Oscillator>();
            foreach (var x in q.Json["oscillators"].AsArray())
            {
                var o = x.AsObject();
                list.Add(new Oscillator(o.GetDouble("frequencyPerCm", double.NaN) * cCmPerS, o.GetDouble("strength", double.NaN), o.GetDouble("linewidthPerCm", 0) * cCmPerS));
            }
            return new LorentzOscillatorIndex(q.Number("epsInf"), list) { Source = q, ValidFromHz = q.Array("validRangeHz")[0] };
        }

        public LorentzOscillatorIndex(double epsInf, IReadOnlyList<Oscillator> oscillators)
        {
            if (!(epsInf > 0)) throw new ArgumentException("lorentzOscillators: epsInf must be > 0");
            _epsInf = epsInf; _osc = new List<Oscillator>(oscillators ?? new Oscillator[0]).ToArray();
            foreach (var o in _osc)
                if (!(o.OmegaRad > 0) || !(o.Strength >= 0) || !(o.GammaRad >= 0)) throw new ArgumentException("lorentzOscillators: each oscillator needs frequencyHz > 0, strength >= 0 and linewidthHz >= 0");
        }

        public string Description => "Lorentz oscillators (eps_inf = " + _epsInf.ToString("G4", CultureInfo.InvariantCulture) + ", " + _osc.Length + " resonance(s))";
        string IAttenuation.Description => "2 omega k / c of the Lorentz oscillators";

        /// <summary>The complex permittivity at angular frequency omega (rad/s).</summary>
        public Complex Permittivity(double omega)
        {
            Complex e = _epsInf;
            foreach (var o in _osc) e += o.Strength * o.OmegaRad * o.OmegaRad / new Complex(o.OmegaRad * o.OmegaRad - omega * omega, -o.GammaRad * omega);
            return e;
        }

        private Complex Index(double omega) => Complex.Sqrt(Permittivity(omega));
        public void Evaluate(double[] omega, double[] nOut) { for (int i = 0; i < omega.Length; i++) nOut[i] = Index(omega[i]).Real; }
        void IAttenuation.Evaluate(double[] omega, double[] alphaPerMOut) { for (int i = 0; i < omega.Length; i++) alphaPerMOut[i] = 2 * omega[i] * Math.Abs(Index(omega[i]).Imaginary) / Wl.C; }
    }

    /// <summary>Two index models joined at a crossover frequency: <c>below</c> for |omega| / 2 pi &lt; crossoverHz, <c>above</c> otherwise. It gives a
    /// THz band its own model; the crossover also sets the THz split frequency of carrier-resolved propagation. The index is discontinuous at
    /// the crossover, so keep the field away from it.</summary>
    public sealed class SplitIndex : IRefractiveIndex, IAttenuation
    {
        private readonly IRefractiveIndex _below, _above;
        /// <summary>The model under the crossover.</summary>
        public IRefractiveIndex Below => _below;
        public double CrossoverHz { get; }
        public double CrossoverRad => 2 * Math.PI * CrossoverHz;
        public SplitIndex(double crossoverHz, IRefractiveIndex below, IRefractiveIndex above)
        {
            if (!(crossoverHz > 0)) throw new ArgumentException("split: crossoverHz must be > 0");
            CrossoverHz = crossoverHz; _below = below ?? throw new ArgumentException("split: \"below\" is missing"); _above = above ?? throw new ArgumentException("split: \"above\" is missing");
        }
        public string Description => "split at " + (CrossoverHz * 1e-12).ToString("G4", CultureInfo.InvariantCulture) + " THz (below: " + _below.Description + "; above: " + _above.Description + ")";
        string IAttenuation.Description => "absorption of the split index parts";

        private void Apply(double[] omega, double[] outv, Action<IRefractiveIndex, double[], double[]> eval)
        {
            var lo = new List<int>(); var hi = new List<int>();
            for (int i = 0; i < omega.Length; i++) (Math.Abs(omega[i]) < CrossoverRad ? lo : hi).Add(i);
            foreach (var (list, model) in new[] { (lo, _below), (hi, _above) })
            {
                if (list.Count == 0) continue;
                var w = new double[list.Count]; var v = new double[list.Count];
                for (int k = 0; k < w.Length; k++) w[k] = omega[list[k]];
                eval(model, w, v);
                for (int k = 0; k < w.Length; k++) outv[list[k]] = v[k];
            }
        }

        public void Evaluate(double[] omega, double[] nOut) => Apply(omega, nOut, (m, w, v) => m.Evaluate(w, v));
        void IAttenuation.Evaluate(double[] omega, double[] alphaPerMOut) => Apply(omega, alphaPerMOut, (m, w, v) => { if (m is IAttenuation a) a.Evaluate(w, v); });
    }

    /// <summary>Index from a registered <see cref="IndexCallback"/> (C#, Python or C).</summary>
    public sealed class CallbackIndex : IRefractiveIndex
    {
        private readonly IndexCallback _cb; private readonly string _name;
        public CallbackIndex(string name, IndexCallback cb) { _name = name; _cb = cb ?? throw new ArgumentNullException(nameof(cb)); }
        public string Description => "callback @" + _name;
        public void Evaluate(double[] omega, double[] nOut) => _cb(omega, nOut);
    }

    /// <summary>n_abs = n_rel * n_air: converts a catalogue index quoted relative to air (Schott/Zemax convention)
    /// to the absolute (vacuum-referenced) index the engine propagates with.</summary>
    public sealed class AirReferencedIndex : IRefractiveIndex
    {
        private readonly IRefractiveIndex _rel, _air;
        public AirReferencedIndex(IRefractiveIndex relativeToAir, IRefractiveIndex air) { _rel = relativeToAir; _air = air; }
        public string Description => _rel.Description + " x n_air";
        public void Evaluate(double[] omega, double[] nOut)
        {
            var a = new double[omega.Length];
            _rel.Evaluate(omega, nOut);
            _air.Evaluate(omega, a);
            for (int i = 0; i < omega.Length; i++) nOut[i] *= a[i];
        }
    }

    /// <summary>
    /// Refractive index of air, Ciddor (Appl. Opt. 35, 1566, 1996) -- the standard used by metrology and by
    /// the NIST "Engineering Metrology Toolbox". Valid 300 nm - 1.7 um (extrapolates smoothly beyond).
    /// JSON: <c>{"kind":"ciddor","temperatureC":20,"pressurePa":101325,"humidity":0.0,"co2ppm":450}</c>.
    /// </summary>
    public sealed class CiddorAirIndex : IRefractiveIndex
    {
        /// <summary>The constants of Ciddor's formulas, from the catalogue entry Air (quantities standardAirDispersion, co2Dependence, waterVaporDispersion, thermodynamics, saturationVapourPressure,
        /// enhancementFactor, compressibility, referenceStates), read once per loaded catalogue.</summary>
        private sealed class Constants
        {
            public double K0, K1, K2, K3, Co2Slope, Co2Ref, MaMolar, MaSlope, MaRef, Cf, R, Mw, Pstd, Tstd, Pw, Tw;
            public double[] W, Svp, Enh, Zc;
            public double T0C, P0Pa, Rh0, Co20Ppm;
        }

        private static Constants K => Catalogue.Cached("ciddor.constants", () =>
        {
            var air = Catalogue.Get("Air", "gas");
            var sd = air.Q("standardAirDispersion"); var co = air.Q("co2Dependence"); var wv = air.Q("waterVaporDispersion"); var th = air.Q("thermodynamics"); var rs = air.Q("referenceStates"); var ix = air.Q("index");
            return new Constants
            {
                K0 = sd.Number("k0PerUm2"), K1 = sd.Number("k1PerUm2"), K2 = sd.Number("k2PerUm2"), K3 = sd.Number("k3PerUm2"),
                Co2Slope = co.Number("co2SlopeFractionPerPpm"), Co2Ref = co.Number("co2ReferencePpm"), MaMolar = co.Number("airMolarMassGPerMol"), MaSlope = co.Number("airMolarMassSlopeGPerMolPerPpm"), MaRef = co.Number("airMolarMassReferencePpm"),
                W = wv.Array("polynomialCoefficients"), Cf = wv.Number("correctionFactor"), R = th.Number("gasConstantJPerMolK"), Mw = th.Number("waterMolarMassKgPerMol"),
                Svp = air.Q("saturationVapourPressure").Array("coefficients"), Enh = air.Q("enhancementFactor").Array("coefficients"), Zc = air.Q("compressibility").Array("coefficients"),
                Pstd = rs.Number("standardAirPressurePa"), Tstd = rs.Number("standardAirTemperatureK"), Pw = rs.Number("waterVaporPressurePa"), Tw = rs.Number("waterVaporTemperatureK"),
                T0C = ix.Number("temperatureC"), P0Pa = ix.Number("pressurePa"), Rh0 = ix.Number("relativeHumidityPercent"), Co20Ppm = ix.Number("co2Ppm")
            };
        });

        public double TemperatureC { get; }
        public double PressurePa { get; }
        public double RelativeHumidity { get; }
        public double Co2Ppm { get; }

        private static double Svp(Constants k, double T) => Math.Exp(k.Svp[0] * T * T + k.Svp[1] * T + k.Svp[2] + k.Svp[3] / T);
        /// <summary>Saturation vapour pressure of water (Pa) at <paramref name="temperatureK"/> (the CIPM-2007 / Ciddor formula of the catalogue).</summary>
        public static double SaturationVapourPressurePa(double temperatureK) => Svp(K, temperatureK);
        private static double Enhancement(Constants k, double p, double t) => k.Enh[0] + k.Enh[1] * p + k.Enh[2] * t * t;

        /// <summary>Mole fraction of water vapour: enhancement factor x RH x saturation vapour pressure / pressure (CIPM-2007 / Ciddor).</summary>
        public double WaterVaporMoleFraction
        {
            get
            {
                var k = K; double T = TemperatureC + 273.15, p = PressurePa, t = TemperatureC;
                return Enhancement(k, p, t) * RelativeHumidity * Svp(k, T) / p;
            }
        }

        /// <summary>Air at the given state; parameters not given (NaN) take the standard environment of the catalogue entry Air (20 C, 101325 Pa, dry, 450 ppm CO2).</summary>
        public CiddorAirIndex(double temperatureC = double.NaN, double pressurePa = double.NaN, double relativeHumidity = double.NaN, double co2Ppm = double.NaN)
        {
            var k = K;
            TemperatureC = double.IsNaN(temperatureC) ? k.T0C : temperatureC; PressurePa = double.IsNaN(pressurePa) ? k.P0Pa : pressurePa;
            RelativeHumidity = double.IsNaN(relativeHumidity) ? k.Rh0 : relativeHumidity; Co2Ppm = double.IsNaN(co2Ppm) ? k.Co20Ppm : co2Ppm;
        }

        public string Description => string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "ciddor air ({0:G4} C, {1:G6} Pa, RH {2:G3}, CO2 {3:G4} ppm)", TemperatureC, PressurePa, RelativeHumidity, Co2Ppm);

        private static double Z(Constants k, double p, double T, double xw)
        {
            double a0 = k.Zc[0], a1 = k.Zc[1], a2 = k.Zc[2], b0 = k.Zc[3], b1 = k.Zc[4], c0 = k.Zc[5], c1 = k.Zc[6], d = k.Zc[7], e = k.Zc[8];
            double t = T - 273.15;
            return 1 - (p / T) * (a0 + a1 * t + a2 * t * t + (b0 + b1 * t) * xw + (c0 + c1 * t) * xw * xw) + (p / T) * (p / T) * (d + e * xw * xw);
        }

        public void Evaluate(double[] omega, double[] nOut)
        {
            var kc = K;
            double k0 = kc.K0, k1 = kc.K1, k2 = kc.K2, k3 = kc.K3;
            double w0 = kc.W[0], w1 = kc.W[1], w2 = kc.W[2], w3 = kc.W[3], cf = kc.Cf;
            double R = kc.R, Mw = kc.Mw;
            double T = TemperatureC + 273.15, p = PressurePa, t = TemperatureC;
            double Ma = 1e-3 * (kc.MaMolar + kc.MaSlope * (Co2Ppm - kc.MaRef));
            double svp = Svp(kc, T);
            double f = Enhancement(kc, p, t);
            double xw = f * RelativeHumidity * svp / p;
            double Za = Z(kc, kc.Pstd, kc.Tstd, 0), Zw = Z(kc, kc.Pw, kc.Tw, 1), Zm = Z(kc, p, T, xw);
            double rhoAxs = kc.Pstd * Ma / (Za * R * kc.Tstd);
            double rhoWs = kc.Pw * Mw / (Zw * R * kc.Tw);
            double rhoA = p * Ma * (1 - xw) / (Zm * R * T);
            double rhoW = p * Mw * xw / (Zm * R * T);
            for (int i = 0; i < omega.Length; i++)
            {
                double s2 = 1.0 / Wl.OmegaToLambdaUm(omega[i]); s2 *= s2;
                double nas = 1e-8 * (k1 / (k0 - s2) + k3 / (k2 - s2));
                double naxs = nas * (1 + kc.Co2Slope * (Co2Ppm - kc.Co2Ref));
                double nws = 1e-8 * cf * (w0 + w1 * s2 + w2 * s2 * s2 + w3 * s2 * s2 * s2);
                nOut[i] = 1 + (rhoA / rhoAxs) * naxs + (rhoW / rhoWs) * nws;
            }
        }
    }

    /// <summary>
    /// Gas index, Borzsonyi et al., Appl. Opt. 47, 4856 (2008):
    /// n^2 - 1 = (p/p0)(T0/T) [B1 l^2/(l^2 - C1) + B2 l^2/(l^2 - C2)], l in um, p0 = 1 bar, T0 = 273 K.
    /// Fitted 400-1000 nm. JSON: <c>{"kind":"gas","species":"Ar","pressureBar":1,"temperatureK":293}</c>.
    /// </summary>
    public sealed class GasIndex : IRefractiveIndex
    {
        /// <summary>The four Borzsonyi coefficients of each gas (n^2 - 1 = f (B1 l^2 / (l^2 - C1) + B2 l^2 / (l^2 - C2)), l in um), from the catalogue.</summary>
        public static Dictionary<string, double[]> Coefficients => Catalogue.Cached("gasindex.coefficients", () =>
        {
            var d = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Catalogue.Entries("gas"))
            {
                var q = e.TryQ("index");
                if (q == null) continue;
                if (q.Text("model") == "borzsonyi") d[e.Id] = q.Array("coefficients");
                else if (q.Has("borzsonyiCoefficients")) d[e.Id] = q.Array("borzsonyiCoefficients");
            }
            return d;
        });

        public string Species { get; }
        public double PressureBar { get; }
        public double TemperatureK { get; }
        private readonly double[] _k;

        public GasIndex(string species, double pressureBar, double temperatureK = 293.15)
        {
            if (!Coefficients.TryGetValue(species, out _k)) throw new ArgumentException("Unknown gas species '" + species + "' (known: " + string.Join(", ", Coefficients.Keys) + ").");
            Species = species; PressureBar = pressureBar; TemperatureK = temperatureK;
        }

        public double DensityFactor => PressureBar * 273.0 / TemperatureK;
        public string Description => string.Format(System.Globalization.CultureInfo.InvariantCulture, "gas {0} ({1:G4} bar, {2:G4} K, Borzsonyi 2008)", Species, PressureBar, TemperatureK);

        public void Evaluate(double[] omega, double[] nOut)
        {
            double f = DensityFactor;
            for (int i = 0; i < omega.Length; i++)
            {
                double l2 = Wl.OmegaToLambdaUm(omega[i]); l2 *= l2;
                double s = _k[0] * l2 / (l2 - _k[1]) + _k[2] * l2 / (l2 - _k[3]);
                double n2m1 = f * s;
                nOut[i] = n2m1 > -1 ? Math.Sqrt(1 + n2m1) : double.NaN;
            }
        }
    }

    // ------------------------------------------------------------------------------ attenuation models

    /// <summary>Constant attenuation alpha (1/m). JSON: a number, or {"kind":"constant","value":...}.</summary>
    public sealed class ConstantAttenuation : IAttenuation
    {
        public double Alpha { get; }
        public ConstantAttenuation(double alphaPerM) { Alpha = alphaPerM; }
        public string Description => "constant alpha = " + Alpha.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " /m";
        public void Evaluate(double[] omega, double[] a) { for (int i = 0; i < omega.Length; i++) a[i] = Alpha; }
    }

    /// <summary>Tabulated alpha(lambda) or internal transmittance over a thickness (Schott-style):
    /// {"kind":"table","wavelengthsM":[...],"alphaPerM":[...]} or {..., "internalTransmission":[...], "thicknessM":0.01}.</summary>
    public sealed class TableAttenuation : IAttenuation
    {
        private readonly LinearInterpolator _i; private readonly double[] _w, _a;
        public TableAttenuation(double[] wavelengthsM, double[] alphaPerM)
        {
            var pts = wavelengthsM.Select((l, k) => (w: 2 * Math.PI * Wl.C / l, a: alphaPerM[k])).OrderBy(p => p.w).ToArray();
            _w = pts.Select(p => p.w).ToArray(); _a = pts.Select(p => p.a).ToArray();
            if (_w.Length >= 2) _i = new LinearInterpolator(_w, _a);
        }
        public string Description => "table attenuation (" + _w.Length + " points)";
        public void Evaluate(double[] omega, double[] a)
        {
            for (int k = 0; k < omega.Length; k++)
                a[k] = _i == null ? _a[0] : omega[k] <= _w[0] ? _a[0] : omega[k] >= _w[_w.Length - 1] ? _a[_a.Length - 1] : _i.Evaluate(omega[k]);
        }
    }

    /// <summary>alpha from an expression (same variables as <see cref="ExpressionIndex"/>), or from a callback.</summary>
    public sealed class FunctionAttenuation : IAttenuation
    {
        private readonly IRefractiveIndex _f; // reuses the index evaluators: the value is alpha instead of n
        public FunctionAttenuation(IRefractiveIndex f) { _f = f; }
        public string Description => _f.Description + " (alpha, 1/m)";
        public void Evaluate(double[] omega, double[] a) => _f.Evaluate(omega, a);
    }
}
