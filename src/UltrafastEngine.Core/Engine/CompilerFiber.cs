using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    /// <summary>
    /// The <c>fiber</c> element (docs/reference/fibers.md): a single-mode fibre or waveguide described the way fibre
    /// codes describe it -- Taylor coefficients beta_k (or a dispersion curve D(lambda), or a material), the nonlinear
    /// coefficient gamma (constant or gamma(z)), loss in dB/km, and gain (flat in dB/m, or a gain spectrum scaled to
    /// reach an output energy) -- compiled into a nonlinear bulk element with an effective area. Raman (Blow-Wood,
    /// Lin-Agrawal, Hollenbeck-Cantrell), self-steepening and the adaptive interaction-picture solver apply as for any
    /// medium. At run time the element reports the soliton number, dispersion and nonlinear lengths, the fission length
    /// and the dispersive-wave resonance for the pulse that actually enters it.
    /// </summary>
    public static partial class Compiler
    {
        private static void CompileFiber(Ctx c, SystemElement e, CompiledElement ce)
        {
            double L = Num(c, e, "lengthM", double.NaN);
            if (double.IsNaN(L) || L < 0) throw new JsonException("fiber needs a non-negative \"lengthM\".");
            if (e.Json.Has("taper") && TaperPlan(c, e) != null)
                throw new JsonException("fiber '" + e.Id + "': a non-uniform \"taper\" is expanded into segments by the main compile loop; it is not available for an element nested inside another (a cavity): give a uniform fibre there.");
            double w0 = c.Omega0;
            double wRef = e.Json.Has("referenceWavelengthM") ? 2 * Math.PI * Cl / Num(c, e, "referenceWavelengthM", 0) : w0;
            double nEff = Num(c, e, "effectiveIndex", 1.45);

            // ---- dispersion: Taylor coefficients, a D(lambda) / beta2(lambda) curve, or a material (a gas fill, optionally guided by a hollow capillary)
            IRefractiveIndex index; string dispDesc; Func<double, double> beta2At;
            double[] betas = null;
            Material fill = null; Capillary cap = null;
            var capJ = e.Json.GetObject("capillary");
            if (e.Json.Has("capillary") && capJ == null) throw new JsonException("fiber '" + e.Id + "': \"capillary\" is an object {coreRadiusM, mode, claddingMaterial | claddingIndex}.");
            if (capJ != null && !e.Json.Has("material"))
                throw new JsonException("fiber '" + e.Id + "': a \"capillary\" needs the gas that fills it as \"material\" (for example \"Ar\" or a material with a gas block); its dispersion is the gas's plus the Marcatili-Schmeltzer waveguide term, so do not give \"betasSkPerM\", \"betasPsKm\" or \"dispersion\".");
            if (capJ != null && (e.Json.Has("betasSkPerM") || e.Json.Has("betas") || e.Json.Has("betasPsKm") || e.Json.Has("dispersion")))
                throw new JsonException("fiber '" + e.Id + "': with a \"capillary\" the dispersion comes from the gas (\"material\") and the Marcatili-Schmeltzer mode; remove \"betasSkPerM\" / \"betasPsKm\" / \"dispersion\".");
            if (capJ == null && (e.Json.Has("betasSkPerM") || e.Json.Has("betas") || e.Json.Has("betasPsKm")))
            {
                // "betas" is the old name of "betasSkPerM"; files are migrated on load (Schema/Migrations.cs), a hand-built element may still carry it
                string sk = e.Json.Has("betasSkPerM") ? "betasSkPerM" : "betas";
                bool ps = !e.Json.Has(sk);
                var raw = e.Json.GetDoubleArray(ps ? "betasPsKm" : sk);
                betas = new double[raw.Length];
                for (int k = 0; k < raw.Length; k++) betas[k] = ps ? raw[k] * Math.Pow(1e-12, k + 2) / 1e3 : raw[k];   // ps^n/km -> s^n/m
                // an override of "betasSkPerM" (or of the old "betas") replaces the array (fits and studies vary single coefficients through it)
                var bo = Find(c, e, "betasSkPerM") ?? Find(c, e, "betas"); if (bo != null) betas = bo.RawValue.AsDoubleArray();
                index = new TaylorFiberIndex(wRef, nEff, betas);
                var bb = betas;
                beta2At = w => { double d = w - wRef, s = 0, f = 1; for (int k = 0; k < bb.Length; k++) { s += bb[k] * Math.Pow(d, k) / f; f *= k + 1; } return s; };
                dispDesc = "Taylor beta_2..beta_" + (betas.Length + 1) + " at " + (2 * Math.PI * Cl / wRef * 1e9).ToString("G6", CultureInfo.InvariantCulture) + " nm";
            }
            else if (capJ == null && e.Json.Has("dispersion"))
            {
                var d = e.Json.GetObject("dispersion") ?? throw new JsonException("fiber \"dispersion\": an object {wavelengthsM, dPsNmKm | beta2S2PerM}");
                var wl = d.GetDoubleArray("wavelengthsM") ?? d.GetDoubleArray("wavelengthsNm")?.Select(x => x * 1e-9).ToArray() ?? throw new JsonException("fiber dispersion needs wavelengthsM");
                double[] b2;
                if (d.Has("dPsNmKm")) { var D = d.GetDoubleArray("dPsNmKm"); b2 = wl.Select((l, i) => -l * l * D[i] * 1e-6 / (2 * Math.PI * Cl)).ToArray(); }   // ps/(nm km) = 1e-6 s/m^2
                else b2 = d.GetDoubleArray("beta2S2PerM") ?? throw new JsonException("fiber dispersion needs dPsNmKm or beta2S2PerM");
                var fi = new TabulatedFiberIndex(w0, nEff, wl, b2);
                index = fi; beta2At = fi.Beta2At;
                dispDesc = "dispersion curve (" + wl.Length + " points, " + (wl.Min() * 1e9).ToString("G4", CultureInfo.InvariantCulture) + "-" + (wl.Max() * 1e9).ToString("G4", CultureInfo.InvariantCulture) + " nm)";
            }
            else if (e.Json.Has("material"))
            {
                var m0 = GetMaterial(c, Str(c, e, "material", null));
                fill = m0;
                index = m0.Index;
                dispDesc = "material " + m0.Name;
                if (capJ != null)
                {
                    cap = CapillarySpec(c, e, capJ, m0, w0);
                    index = new CapillaryIndex(m0.Index, cap.A, cap.U, cap.Mode);
                    dispDesc = index.Description;
                }
                var ix = index;
                beta2At = w => { double h = w * 1e-3; var o = new[] { w - h, w, w + h }; var n = new double[3]; ix.Evaluate(o, n); return (n[2] * o[2] - 2 * n[1] * o[1] + n[0] * o[0]) / (Cl * h * h); };
            }
            else throw new JsonException("fiber needs its dispersion: \"betasSkPerM\" (s^n/m from beta2), \"betasPsKm\" (ps^n/km), \"dispersion\" {wavelengthsM, dPsNmKm} or \"material\".");

            // ---- nonlinearity: gamma (number or expression in z) or n2 + effective area
            double aeff = e.Json.Has("effectiveAreaM2") ? Num(c, e, "effectiveAreaM2", 1e-11)
                : e.Json.Has("modeFieldDiameterM") ? Math.PI * Math.Pow(Num(c, e, "modeFieldDiameterM", 0) / 2, 2) : double.NaN;
            // frequency-dependent effective area (Laegsgaard form): a table A_eff(lambda) or MFD(lambda); its value at the carrier is the area
            Func<double, double> areaRatio = null; string areaDesc = null;
            var areaTable = e.Json.GetObject("effectiveArea");
            if (areaTable != null)
            {
                if (e.Json.Has("effectiveAreaM2") || e.Json.Has("modeFieldDiameterM"))
                    throw new JsonException("fiber '" + e.Id + "': give the effective area once: either \"effectiveArea\" (a table) or \"effectiveAreaM2\" / \"modeFieldDiameterM\" (a number), not both.");
                var at = AreaTable(areaTable, e.Id);
                double a0 = at(w0);
                aeff = a0;
                areaRatio = w => at(w) / a0;
                areaDesc = string.Format(CultureInfo.InvariantCulture, "A_eff(lambda) table: {0:G4} um^2 at the carrier, {1:G4} um^2 at its shortest and {2:G4} um^2 at its longest wavelength",
                    a0 * 1e12, at(double.PositiveInfinity) * 1e12, at(0) * 1e12);
            }
            if (cap != null && double.IsNaN(aeff)) aeff = HollowCapillaryMode.AreaFactor(cap.U) * cap.A * cap.A;   // the J0 mode: 1.4972 a^2 for EH11
            double shockTime = Num(c, e, "shockTimeS", double.NaN);
            if (double.IsInfinity(shockTime) || (e.Json.Has("shockTimeS") && double.IsNaN(shockTime)))
                throw new JsonException("fiber '" + e.Id + "': \"shockTimeS\" must be a finite number of seconds (1/omega0 = " + (1 / w0).ToString("G4", CultureInfo.InvariantCulture) + " s is the default).");
            double n2; double gamma0; string gammaExpr = null;
            if (e.Json.Has("gamma"))
            {
                var gv = Find(c, e, "gamma")?.RawValue ?? e.Json["gamma"];
                if (gv.Kind == JsonKind.String)
                {
                    gammaExpr = gv.AsString();
                    gamma0 = CompiledExpression.Compile(gammaExpr, new[] { "z" }, null).EvaluateScalar(new Dictionary<string, double> { { "z", 0.0 } });
                }
                else gamma0 = gv.AsDouble();
                if (double.IsNaN(aeff)) aeff = 1e-11;   // only gamma matters: the area is a bookkeeping choice
                n2 = gamma0 * Cl * aeff / w0;
            }
            else
            {
                // a gas fill brings its own (pressure-scaled) n2; otherwise silica's
                n2 = Num(c, e, "n2", fill != null && fill.IsGas ? fill.N2 : 2.6e-20);
                if (double.IsNaN(aeff)) throw new JsonException("fiber needs \"gamma\" (1/(W m)), or \"n2\" with \"effectiveAreaM2\" / \"modeFieldDiameterM\".");
                gamma0 = n2 * w0 / (Cl * aeff);
            }

            // ---- loss and gain (power coefficients, 1/m; negative = gain)
            Func<double, double> loss = PerWavelengthOrNumber(e.Json, "lossDbPerKm", "loss", "dbPerKm", 0);
            double flatGain = Num(c, e, "gainDbPerM", 0);
            JsonObject gainSpec = e.Json.GetObject("gain");
            Func<double, double> gainShape = null;
            if (gainSpec != null)
            {
                var gw = gainSpec.GetDoubleArray("wavelengthsM") ?? gainSpec.GetDoubleArray("wavelengthsNm")?.Select(x => x * 1e-9).ToArray() ?? throw new JsonException("fiber gain needs wavelengthsM");
                var gd = gainSpec.GetDoubleArray("dbPerM") ?? gainSpec.GetDoubleArray("relative") ?? throw new JsonException("fiber gain needs dbPerM (or a relative shape)");
                var ow = gw.Select(l => 2 * Math.PI * Cl / l).ToArray(); var ord = Enumerable.Range(0, ow.Length).OrderBy(i => ow[i]).ToArray();
                var xs = ord.Select(i => ow[i]).ToArray(); var ys = ord.Select(i => gd[i]).ToArray();
                gainShape = w => w < xs[0] || w > xs[xs.Length - 1] ? 0 : Interpolation.Linear(xs, ys, w);
            }
            var att = new FiberLossGain(loss, flatGain, gainShape);

            // ---- the material and the inner bulk element
            IAttenuation attenuation = att.HasAny ? att : null;
            if (cap != null) attenuation = new CapillaryLoss(fill.Index, cap.Cladding, cap.A, cap.U, attenuation, fill.Attenuation);
            var mat = new Material { Name = "fiber:" + e.Id, Index = index, N2 = n2, Attenuation = attenuation };
            bool gas = fill != null && fill.IsGas;
            if (gas)
            {
                // a gas fill keeps what makes it a gas: the orientational (rotational Raman) response, and the species and state the
                // ionisation model reads; the electronic Kerr response of a gas has no vibrational Raman part (raman "none" by default)
                // "raman": false switches off every delayed response, the rotational one included (as on any other element)
                bool ramanOff = e.Json.TryGet("raman", out var rOff) && rOff.Kind == JsonKind.Bool && !rOff.AsBool();
                mat.N4 = fill.N4; mat.N6 = fill.N6; mat.KerrSaturationIntensityWPerM2 = fill.KerrSaturationIntensityWPerM2; mat.N2Spectrum = fill.N2Spectrum;
                mat.IsGas = true; mat.Rotational = ramanOff ? null : fill.Rotational; mat.GasSpecies = fill.GasSpecies; mat.GasPressureBar = fill.GasPressureBar; mat.GasTemperatureK = fill.GasTemperatureK; mat.GasDensityRatio = fill.GasDensityRatio; mat.GasDensityModel = fill.GasDensityModel;
                foreach (var kv in fill.Used) mat.Used[kv.Key] = kv.Value;
                if (!e.Json.Has("gamma") && !e.Json.Has("n2") && fill.Provenance.TryGetValue("n2", out var pn2)) mat.Provenance["n2"] = pn2;
            }
            string ramanKind = gas ? "none" : "silica";
            if (e.Json.TryGet("raman", out var rj) && rj.Kind == JsonKind.String) ramanKind = rj.AsString();
            if (e.Json.TryGet("raman", out rj) && rj.Kind == JsonKind.Bool && !rj.AsBool()) ramanKind = "none";
            if (rj != null && rj.Kind == JsonKind.Object)
            {
                var spec = ModelSpec.FromJson(rj, ModelSource.SystemData, "element " + e.Id + ".raman");
                mat.Raman = c.Reg.Create<IDelayedResponse>("delayedResponse", spec);
                double fr = MaterialLibrary.DefaultRamanFraction(spec.Kind);
                mat.RamanFraction = mat.Raman == null ? 0 : spec.Json.GetDouble("fR", Num(c, e, "ramanFraction", double.IsNaN(fr) ? 0.18 : fr));
            }
            else
            {
                var spec = ModelSpec.FromJson(new JsonObject().Set("kind", ramanKind), ModelSource.SystemData, "element " + e.Id + ".raman");
                mat.Raman = c.Reg.Create<IDelayedResponse>("delayedResponse", spec);
                double fr = MaterialLibrary.DefaultRamanFraction(ramanKind);
                mat.RamanFraction = mat.Raman == null ? 0 : Num(c, e, "ramanFraction", double.IsNaN(fr) ? 0.18 : fr);
            }
            mat.Provenance["index"] = (dispDesc, ModelSource.SystemData, "element " + e.Id);
            c.Out.Materials[mat.Name] = mat;

            var j = new JsonObject().Set("id", e.Id).Set("type", "bulk").Set("material", mat.Name).Set("lengthM", L);
            foreach (var k in new[] { "nonlinear", "selfSteepening", "timeResponse", "replaceKerr", "transverse", "ionization" }) if (e.Json.Has(k)) j.Set(k, e.Json[k]);
            if (gammaExpr != null)
                j.Set("beam", new JsonObject().Set("kind", "expression").Set("radius", "sqrt(2*a0*g0/(pi*(" + gammaExpr + ")))")
                    .Set("params", new JsonObject().Set("a0", aeff).Set("g0", gamma0)));
            else j.Set("beam", new JsonObject().Set("kind", "constant").Set("areaM2", aeff));
            var saved = c.Track;
            CompileBulk(c, new SystemElement { Id = e.Id, Type = "bulk", Label = e.Label, Json = j, Surfaces = e.Surfaces }, ce, false);
            ce.LengthM = L;
            if (areaRatio != null || !double.IsNaN(shockTime))
            {
                if (ce.Active != null && ce.Nonlinear == null)
                    throw new ModelException("fiber '" + e.Id + "': \"effectiveArea\" (a table) and \"shockTimeS\" act on the 1-D fibre mode; with a transverse (spatial) model the mode is the propagated field itself: remove them or the \"transverse\" setting.");
                if (ce.Nonlinear?.Medium != null) { ce.Nonlinear.Medium.AreaRatio = areaRatio; ce.Nonlinear.Medium.ShockTimeS = shockTime; }
                if (areaDesc != null) ce.Notes.Add(areaDesc + " (Laegsgaard 2007: photon number conserved)");
                if (!double.IsNaN(shockTime)) ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "shock time {0:G4} fs (1/omega0 = {1:G4} fs){2}", shockTime * 1e15, 1e15 / w0,
                    areaRatio != null ? "; with an effectiveArea table as well: a published shock time that already includes the area slope counts it twice" : ""));
            }
            if (cap != null)
            {
                if (ce.Active != null && ce.Nonlinear == null)
                    throw new ModelException("fiber '" + e.Id + "': the \"capillary\" mode is a 1-D model of the EH_1m mode (its loss and dispersion); a transverse (spatial) model would propagate a free beam instead: remove the \"transverse\" setting.");
                double ng = fill.IndexAt(w0), ncl = HollowCapillaryMode.IndexAt(cap.Cladding, w0);
                double aLoss = 2 * HollowCapillaryMode.FieldAttenuationPerM(w0, ng, ncl, cap.A, cap.U);
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                    "capillary {0}: core radius {1:G4} um, cladding n = {2:G6} ({3}); at the carrier: loss {4:G4} dB/m (transmission {5:G4} over {6:G4} m), waveguide beta2 {7:G4} fs^2/m, total beta2 {8:G4} fs^2/m, A_eff {9:G4} a^2 (Marcatili-Schmeltzer 1964)",
                    cap.Mode, cap.A * 1e6, ncl, cap.CladdingName, aLoss * 10 / Math.Log(10), Math.Exp(-aLoss * L), L,
                    HollowCapillaryMode.WaveguideBeta2(w0, ng, cap.A, cap.U) * 1e30, beta2At(w0) * 1e30, aeff / (cap.A * cap.A)));
            }
            ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "fiber: {0}; gamma {1:G4} /(W m){2}; A_eff {3:G3} um^2; {4}", dispDesc, gamma0,
                gammaExpr != null ? " at z = 0 (gamma(z) = " + gammaExpr + ")" : "", aeff * 1e12, cap != null ? "loss: the capillary mode's (above)" + (att.HasAny ? " + " + att.Description : "") : att.Description));
            // the beam leaves the fibre as its mode: restart beam tracking at a waist of the mode radius at the end face
            if (saved != null)
            {
                // a capillary's EH11 mode couples best to a Gaussian of waist 0.6435 a (Abrams, IEEE JQE 8, 838 (1972)); other modes: sqrt(A_eff / pi)
                double wMode = cap != null && cap.Mode == "EH11" ? 0.6435 * cap.A : Math.Sqrt(aeff / Math.PI), lam = 2 * Math.PI * Cl / w0;
                var q = new Complex(0, Math.PI * wMode * wMode / lam);
                c.Track = new Optics.BeamState(q, q, lam);
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "beam tracking restarts at the fibre end: mode radius {0:G3} um", wMode * 1e6));
            }

            // ---- saturated rate-equation gain with ASE (Gain/FiberRateEquations.cs, docs/reference/fibers.md#rate-equation-gain)
            var rateJ = e.Json.GetObject("rateEquations");
            if (rateJ != null)
            {
                string pre = "fiber '" + e.Id + "' rateEquations: ";
                if (flatGain != 0 || gainSpec != null) throw new JsonException(pre + "the gain comes from the rate equations; remove \"gainDbPerM\" / \"gain\".");
                if (gammaExpr != null) throw new JsonException(pre + "gamma as an expression in z is not supported with rate-equation gain; give a constant gamma or n2 with the effective area.");
                if (ce.Active != null) throw new ModelException(pre + "the gain runs with the 1-D fibre mode; remove the \"transverse\" setting of this element.");
                var spec = Gain.FiberRateSpec.FromJson(rateJ, c.Reg, e.Id);
                bool areaGiven = e.Json.Has("effectiveAreaM2") || e.Json.Has("modeFieldDiameterM") || areaTable != null;
                if (!areaGiven && double.IsNaN(spec.SignalOverlap))
                    throw new JsonException(pre + "the signal overlap with the doped core needs the mode size: give \"effectiveAreaM2\" or \"modeFieldDiameterM\" on the fibre, or rateEquations.signalOverlap.");
                var fa = new Gain.FiberAmplifierElement { Id = e.Id, Spec = spec, LengthM = L, EffectiveAreaM2 = aeff, LossPerM = loss, Owner = ce };
                // a linear fibre's dispersion and loss go through the slices with the gain (the executor carries a delayed-light tail over them)
                if (ce.Nonlinear == null) { fa.LinearBackground = new List<Physics.LinearTerm>(ce.Pre); ce.Pre.Clear(); }
                foreach (var n in spec.MediumNotes) ce.Notes.Add(n);
                ce.Active = fa;
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "fiber rate equations: {0}, doped core {1:G4} um, Gamma_s {2:G3}, {3} pump(s), ASE {4}, {5} slices ({6} for the pulse)",
                    spec.Medium.Describe(), spec.DopedCoreDiameterM * 1e6, fa.SignalOverlap, spec.Pumps.Count, spec.Ase ? spec.AsePoints + " bins each way" : "off", spec.Slices, spec.PulseSlices));
                c.Out.Provenance.Record("element:" + e.Id, "gainMedium", spec.Medium.Describe() + (string.IsNullOrEmpty(spec.Medium.References) ? "" : " [" + spec.Medium.References + "]"), ModelSource.SystemData, "gain-medium library / system file");
                foreach (var q in spec.Medium.Used.Values)
                    if (q.Name != "thermal" && q.Name != "stress") c.Out.Provenance.UseCatalogue("element:" + e.Id, q.Name, q, spec.Medium.Name, c.Out.Notes);
            }

            // ---- run-time: scale a gain spectrum to the requested output, and report the fibre-optics numbers
            var gainGoal = gainSpec != null && (gainSpec.Has("outputEnergyJ") || gainSpec.Has("outputPowerW")) ? gainSpec : null;
            var b2fun = beta2At;
            ce.Prepare = (pulse, rec) =>
            {
                if (gainGoal != null) att.ScaleToGoal(pulse, L, gainGoal, rec.Notes);
                FiberMetrics(pulse, gamma0, b2fun, betas, wRef, L, rec);
            };
        }

        /// <summary>A_eff(omega) (m^2) from an <c>effectiveArea</c> table {wavelengthsM | wavelengthsNm, areasM2 | modeFieldDiametersM}: linear in omega,
        /// the end values held outside the table (and at omega &lt;= 0).</summary>
        internal static Func<double, double> AreaTable(JsonObject t, string id)
        {
            var wl = t.GetDoubleArray("wavelengthsM") ?? t.GetDoubleArray("wavelengthsNm")?.Select(x => x * 1e-9).ToArray()
                ?? throw new JsonException("fiber '" + id + "' effectiveArea needs \"wavelengthsM\" (or \"wavelengthsNm\").");
            var a = t.GetDoubleArray("areasM2") ?? t.GetDoubleArray("modeFieldDiametersM")?.Select(d => Math.PI * d * d / 4).ToArray()
                ?? throw new JsonException("fiber '" + id + "' effectiveArea needs \"areasM2\" or \"modeFieldDiametersM\".");
            if (a.Length != wl.Length || wl.Length == 0) throw new JsonException("fiber '" + id + "' effectiveArea: " + wl.Length + " wavelengths but " + a.Length + " values; give one value per wavelength.");
            for (int i = 0; i < wl.Length; i++)
                if (!(wl[i] > 0) || !(a[i] > 0) || double.IsInfinity(a[i])) throw new JsonException("fiber '" + id + "' effectiveArea: wavelengths and areas must be positive and finite (row " + i + ").");
            var w = wl.Select(l => 2 * Math.PI * Cl / l).ToArray(); var o = Enumerable.Range(0, w.Length).OrderBy(i => w[i]).ToArray();
            var xs = o.Select(i => w[i]).ToArray(); var ys = o.Select(i => a[i]).ToArray();
            return x => x <= xs[0] ? ys[0] : x >= xs[xs.Length - 1] ? ys[ys.Length - 1] : Interpolation.Linear(xs, ys, x);
        }

        private static Func<double, double> PerWavelengthOrNumber(JsonObject j, string numberKey, string tableKey, string valueKey, double fallback)
        {
            if (j.Has(numberKey)) { double v = j.GetDouble(numberKey, fallback) * Math.Log(10) / 10 / 1000; return _ => v; }   // dB/km -> 1/m
            var t = j.GetObject(tableKey);
            if (t == null) return _ => fallback;
            var wl = t.GetDoubleArray("wavelengthsM") ?? t.GetDoubleArray("wavelengthsNm")?.Select(x => x * 1e-9).ToArray() ?? throw new JsonException("fiber " + tableKey + " needs wavelengthsM");
            var v2 = t.GetDoubleArray(valueKey) ?? throw new JsonException("fiber " + tableKey + " needs " + valueKey);
            var w = wl.Select(l => 2 * Math.PI * Cl / l).ToArray(); var o = Enumerable.Range(0, w.Length).OrderBy(i => w[i]).ToArray();
            var xs = o.Select(i => w[i]).ToArray(); var ys = o.Select(i => v2[i] * Math.Log(10) / 10 / 1000).ToArray();
            return x => x <= xs[0] ? ys[0] : x >= xs[xs.Length - 1] ? ys[ys.Length - 1] : Interpolation.Linear(xs, ys, x);
        }

        /// <summary>Soliton number, dispersion / nonlinear / fission lengths and the dispersive-wave resonance for the
        /// pulse entering the fibre (sech^2 convention T0 = FWHM / 1.763).</summary>
        private static void FiberMetrics(PulseField pulse, double gamma, Func<double, double> beta2At, double[] betas, double wRef, double L, ElementRecord rec)
        {
            var power = PulseMetrics.TemporalPower(pulse);   // the 1-D field the fibre propagates, not a beam reading
            double w0 = pulse.Grid.ReportOmega, b2 = beta2At(w0), p0 = power.Max(), t0 = PulseMetrics.Fwhm(pulse.Grid.Time, power) / 1.763;
            if (double.IsNaN(b2) || !(t0 > 0) || !(p0 > 0)) return;
            double ld = t0 * t0 / Math.Abs(b2), lnl = 1 / (gamma * p0), N = Math.Sqrt(ld / lnl);
            rec.Values["beta2S2PerM"] = b2; rec.Values["dispersionLengthM"] = ld; rec.Values["nonlinearLengthM"] = lnl; rec.Values["solitonNumber"] = N;
            if (b2 < 0 && N > 1)
            {
                rec.Values["fissionLengthM"] = ld / N;
                // dispersive-wave phase matching: sum_{k>=2} beta_k dw^k / k! = gamma P0 / 2 (soliton peak power ~ P0 for N ~ 1..)
                if (betas != null && betas.Length >= 2)
                {
                    double off = w0 - wRef;
                    Func<double, double> D = dw =>
                    {
                        // Taylor expansion about the pulse carrier, from the coefficients about the reference
                        double sum = 0;
                        for (int k = 2; k <= betas.Length + 1; k++)
                        {
                            double bk = 0, f = 1; // beta_k at w0 = sum_j beta_{k+j}(ref) off^j / j!
                            for (int jj = 0; k + jj - 2 < betas.Length; jj++) { bk += betas[k + jj - 2] * Math.Pow(off, jj) / f; f *= jj + 1; }
                            double kf = 1; for (int q = 2; q <= k; q++) kf *= q;
                            sum += bk * Math.Pow(dw, k) / kf;
                        }
                        return sum - gamma * p0 / 2;
                    };
                    double best = double.NaN;
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        double prev = D(0), step = 0.002 * w0;
                        for (int i = 1; i <= 400; i++)
                        {
                            double x = sgn * i * step, v = D(x);
                            if (Math.Sign(v) != Math.Sign(prev))
                            {
                                double a = sgn * (i - 1) * step, bnd = x;
                                for (int it = 0; it < 60; it++) { double m = 0.5 * (a + bnd); if (Math.Sign(D(m)) == Math.Sign(D(a))) a = m; else bnd = m; }
                                double root = 0.5 * (a + bnd);
                                if (double.IsNaN(best) || Math.Abs(root) < Math.Abs(best)) best = root;
                                break;
                            }
                            prev = v;
                        }
                    }
                    if (!double.IsNaN(best)) rec.Values["dispersiveWaveWavelengthM"] = 2 * Math.PI * Cl / (w0 + best);
                }
            }
            rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, "fiber: N = {0:G3}, L_D = {1:G3} m, L_NL = {2:G3} m{3}{4}", N, ld, lnl,
                rec.Values.ContainsKey("fissionLengthM") ? string.Format(CultureInfo.InvariantCulture, ", fission ~ {0:G3} m", rec.Values["fissionLengthM"]) : "",
                rec.Values.ContainsKey("dispersiveWaveWavelengthM") ? string.Format(CultureInfo.InvariantCulture, ", dispersive wave ~ {0:G5} nm", rec.Values["dispersiveWaveWavelengthM"] * 1e9) : ""));
        }
    }

    /// <summary>n(omega) of a fibre mode from Taylor coefficients about a reference frequency: beta(w) = n_eff w_r / c +
    /// n_eff (w - w_r) / c + sum_k beta_k (w - w_r)^k / k!, n = c beta / w (the constant and linear parts only set the
    /// carrier phase and group delay, which the engine removes).</summary>
    public sealed class TaylorFiberIndex : IRefractiveIndex
    {
        private readonly double _wr, _n; private readonly double[] _b;
        public TaylorFiberIndex(double wRef, double nEff, double[] betas) { _wr = wRef; _n = nEff; _b = betas; }
        public string Description => "fiber mode, Taylor series (" + _b.Length + " coefficients from beta_2)";
        public void Evaluate(double[] omega, double[] nOut)
        {
            double c = PhysicalConstants.SpeedOfLightMPerS;
            for (int i = 0; i < omega.Length; i++)
            {
                double d = omega[i] - _wr, beta = _n * _wr / c + _n * d / c, f = 2, p = d * d;
                for (int k = 0; k < _b.Length; k++) { beta += _b[k] * p / f; p *= d; f *= k + 3; }
                nOut[i] = omega[i] > 0 ? c * beta / omega[i] : double.NaN;
            }
        }
    }

    /// <summary>n(omega) of a fibre mode from a tabulated beta2(omega): beta is integrated twice from the carrier (natural cubic
    /// spline of beta2 in omega, constant beyond the data). A linear interpolation was off by h^2 beta2'' / 8 between the points: up to
    /// 0.8 % of beta2 for a 53-point D(lambda) table near D = 0.</summary>
    public sealed class TabulatedFiberIndex : IRefractiveIndex
    {
        private readonly double _w0, _n; private readonly double[] _w, _b2, _gw, _beta; private readonly IInterpolator _b2Spline, _betaSpline;
        public TabulatedFiberIndex(double w0, double nEff, double[] wavelengthsM, double[] beta2)
        {
            _w0 = w0; _n = nEff;
            double c = PhysicalConstants.SpeedOfLightMPerS;
            var w = wavelengthsM.Select(l => 2 * Math.PI * c / l).ToArray();
            var o = Enumerable.Range(0, w.Length).OrderBy(i => w[i]).ToArray();
            _w = o.Select(i => w[i]).ToArray(); _b2 = o.Select(i => beta2[i]).ToArray();
            _b2Spline = _w.Length >= 4 ? (IInterpolator)new NaturalCubicSpline(_w, _b2) : new LinearInterpolator(_w, _b2);
            // integrate on a fine grid spanning the data and +-60 % around the carrier, with the carrier on a node
            double lo = Math.Min(_w[0], 0.4 * w0), hi = Math.Max(_w[_w.Length - 1], 1.6 * w0);
            int n = 20001; double dw = (hi - lo) / (n - 1);
            int i0 = (int)Math.Ceiling((w0 - lo) / dw); lo = w0 - i0 * dw; n = Math.Max(n, i0 + 2);
            _gw = new double[n]; _beta = new double[n];
            var b1 = new double[n];
            for (int i = 0; i < n; i++) _gw[i] = lo + i * dw;
            for (int i = i0 + 1; i < n; i++) b1[i] = b1[i - 1] + 0.5 * (Beta2At(_gw[i - 1]) + Beta2At(_gw[i])) * dw;
            for (int i = i0 - 1; i >= 0; i--) b1[i] = b1[i + 1] - 0.5 * (Beta2At(_gw[i + 1]) + Beta2At(_gw[i])) * dw;
            for (int i = i0 + 1; i < n; i++) _beta[i] = _beta[i - 1] + 0.5 * (b1[i - 1] + b1[i]) * dw;
            for (int i = i0 - 1; i >= 0; i--) _beta[i] = _beta[i + 1] - 0.5 * (b1[i + 1] + b1[i]) * dw;
            _betaSpline = new NaturalCubicSpline(_gw, _beta);   // beta(w) is read by finite differences for the reported GDD: a piecewise-linear beta gives noisy second derivatives
        }
        public double Beta2At(double w) => w <= _w[0] ? _b2[0] : w >= _w[_w.Length - 1] ? _b2[_b2.Length - 1] : _b2Spline.Evaluate(w);
        public string Description => "fiber mode, tabulated dispersion (" + _w.Length + " points)";
        public void Evaluate(double[] omega, double[] nOut)
        {
            double c = PhysicalConstants.SpeedOfLightMPerS;
            for (int i = 0; i < omega.Length; i++)
            {
                double w = omega[i];
                if (w <= 0) { nOut[i] = double.NaN; continue; }
                double b = w < _gw[0] || w > _gw[_gw.Length - 1] ? double.NaN : _betaSpline.Evaluate(w);
                nOut[i] = double.IsNaN(b) ? double.NaN : c * (_n * _w0 / c + _n * (w - _w0) / c + b) / w;
            }
        }
    }

    public static partial class Compiler
    {
        /// <summary>A fibre's hollow-capillary block, resolved: core radius a, the J0 zero u of the EH_1m mode, the cladding index.</summary>
        private sealed class Capillary { public double A, U; public string Mode, CladdingName; public IRefractiveIndex Cladding; }

        private static Capillary CapillarySpec(Ctx c, SystemElement e, JsonObject j, Material gas, double w0)
        {
            string pre = "fiber '" + e.Id + "' capillary: ";
            var ov = Find(c, e, "capillary.coreRadiusM");
            double a = ov != null ? ov.RawValue.AsDouble() : j.GetDouble("coreRadiusM", double.NaN);
            if (!(a > 0) || double.IsInfinity(a)) throw new JsonException(pre + "\"coreRadiusM\" (the bore radius in m, for example 125e-6) is required and must be positive.");
            string mode = j.GetString("mode", "EH11");
            int m = 0;
            if (mode.Length == 4 && mode.StartsWith("EH1", StringComparison.OrdinalIgnoreCase)) int.TryParse(mode.Substring(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out m);
            if (m < 1 || m > HollowCapillaryMode.J0Zeros.Length)
                throw new JsonException(pre + "\"mode\" '" + mode + "' is not supported: give EH11 (the fundamental mode, default) to EH1" + HollowCapillaryMode.J0Zeros.Length + ".");
            var cap = new Capillary { A = a, U = HollowCapillaryMode.J0Zeros[m - 1], Mode = "EH1" + m };
            if (j.Has("claddingIndex") && j.Has("claddingMaterial")) throw new JsonException(pre + "give the cladding once: \"claddingMaterial\" or \"claddingIndex\", not both.");
            if (j.Has("claddingIndex")) { double n = j.GetDouble("claddingIndex", 1.45); cap.Cladding = new ConstantIndex(n); cap.CladdingName = "constant"; }
            else { var cm = GetMaterial(c, j.GetString("claddingMaterial", "FusedSilica")); cap.Cladding = cm.Index; cap.CladdingName = cm.Name; }
            double ng = gas.IndexAt(w0), nc = HollowCapillaryMode.IndexAt(cap.Cladding, w0);
            if (!(nc > ng)) throw new JsonException(pre + string.Format(CultureInfo.InvariantCulture, "the cladding index {0:G6} must exceed the gas index {1:G6} at the carrier (Marcatili-Schmeltzer leaky modes need nu > 1).", nc, ng));
            if (!gas.IsGas) c.Out.Notes.Add("fiber '" + e.Id + "': the capillary is filled with '" + gas.Name + "', which is not a gas; the Marcatili-Schmeltzer mode holds for any core index below the cladding's, but check the n2 and Raman defaults.");
            if (a < 20 * 2 * Math.PI * Cl / w0)
                c.Out.Notes.Add(string.Format(CultureInfo.InvariantCulture, "fiber '{0}': core radius {1:G3} um is under 20 wavelengths; Marcatili-Schmeltzer is first order in lambda / a, so loss and dispersion are approximate.", e.Id, a * 1e6));
            return cap;
        }
    }

    /// <summary>Power loss (1/m) minus gain: flat gain in dB/m, and a gain spectrum (dB/m shape) that can be scaled at
    /// run time so the output reaches a requested energy or average power.</summary>
    public sealed class FiberLossGain : IAttenuation
    {
        private readonly Func<double, double> _loss, _shape; private readonly double _flat;
        private double _scale = 1;
        public FiberLossGain(Func<double, double> lossPerM, double flatGainDbPerM, Func<double, double> gainShapeDbPerM)
        { _loss = lossPerM; _flat = flatGainDbPerM * Math.Log(10) / 10; _shape = gainShapeDbPerM; }
        public bool HasAny => _flat != 0 || _shape != null || _loss(1e15) != 0 || _loss(2e15) != 0;
        public string Description => (_flat != 0 ? "gain " + (_flat * 10 / Math.Log(10)).ToString("G4", CultureInfo.InvariantCulture) + " dB/m, " : "") +
            (_shape != null ? "gain spectrum x" + _scale.ToString("G4", CultureInfo.InvariantCulture) + ", " : "") + "loss " + (_loss(1.8e15) * 10 / Math.Log(10) * 1000).ToString("G4", CultureInfo.InvariantCulture) + " dB/km";
        public void Evaluate(double[] omega, double[] alphaOut)
        {
            for (int i = 0; i < omega.Length; i++)
            {
                double g = _flat + (_shape != null ? _scale * _shape(omega[i]) * Math.Log(10) / 10 : 0);
                alphaOut[i] = _loss(omega[i]) - g;
            }
        }

        /// <summary>Scale the gain spectrum so the linear output (input spectrum x exp(g L)) has the requested energy
        /// (as pyNLO's propagate-to-gain-goal estimate).</summary>
        public void ScaleToGoal(PulseField p, double L, JsonObject goal, List<string> notes)
        {
            if (_shape == null) return;
            double target = goal.Has("outputEnergyJ") ? goal.GetDouble("outputEnergyJ", 0) : goal.GetDouble("outputPowerW", 0) / Math.Max(p.RepRateHz, 1e-300);
            if (!(target > 0)) { notes.Add("fiber gain: outputPowerW needs the pulse's repRateHz"); return; }
            var g = p.Grid; var S = p.SpectralIntensity(); double norm = g.DTime / g.N;
            Func<double, double> E = k =>
            {
                double e = 0;
                for (int i = 0; i < g.N; i++)
                {
                    double gg = _flat + k * _shape(g.OmegaAbsolute[i]) * Math.Log(10) / 10, al = _loss(g.OmegaAbsolute[i]) - gg;
                    e += S[i] * Math.Exp(-al * L);
                }
                return e * norm;
            };
            double lo = -50, hi = 50;
            if (E(hi) < target || E(lo) > target) { notes.Add("fiber gain: the requested output cannot be reached with this gain spectrum"); return; }
            for (int it = 0; it < 200; it++) { double m = 0.5 * (lo + hi); if (E(m) < target) lo = m; else hi = m; }
            _scale = 0.5 * (lo + hi);
            notes.Add(string.Format(CultureInfo.InvariantCulture, "fiber gain spectrum scaled x{0:G4} for {1:G4} J out (linear estimate from the input spectrum)", _scale, target));
        }
    }
}
