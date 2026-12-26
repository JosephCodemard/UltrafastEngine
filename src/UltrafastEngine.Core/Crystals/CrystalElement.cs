using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using UltrafastEngine.Transverse;

namespace UltrafastEngine.Crystals
{
    /// <summary>
    /// A chi(2) crystal acting on the main beam (docs/reference/crystals.md):
    /// <code>
    /// { "id": "nopa", "type": "crystal", "crystal": "BBO", "lengthM": 3e-3, "temperatureC": 20,
    ///   "cut": {"thetaDeg": 22.0, "phiDeg": 90} | "auto",
    ///   "interaction": {"process": "opa", "type": "I", "noncollinearDeg": 2.56 | "magic",
    ///                   "qpm": {"periodM": 6.9e-6, "model": "averaged" | "domains", "periodExpr": "6.9e-6 + 1e-4*z"}},
    ///   "mainRole": "signal", "aux": [ {aux beam} ], "output": "signal", "record": ["idler", "pump"],
    ///   "deffPmPerV": 2.0, "beam": {...}, "transverse": {...}, "seedNoise": false, "chi3": true, "fourWaveMixing": true }
    /// </code>
    /// </summary>
    public sealed class CrystalElement : IActiveElement, Engine.IReportsCarrierPhase
    {
        public string Id;
        public CrystalModel Crystal;
        public double LengthM;
        public string Process;           // shg, sfg, opa
        public bool Dfg;
        public string Type = "I";
        public string[] Roles;           // waves 1, 2, 3 by frequency
        public bool RolesFromPolarizations;
        public double ThetaRad, PhiRad;
        public string Plane;
        public double NoncollinearRad;
        /// <summary>Angle between the inputs outside the crystal (rad): from <c>externalAngleDeg</c> or the arms' tilts. SFG: used by the
        /// geometry; OPA / DFG: the pump's angle to the signal, refracted at the pump's carrier (<see cref="NoncollinearRad"/>, the internal
        /// angle at the nominal carrier, then marks the geometry as crossing).</summary>
        public double ExternalRad;
        /// <summary>Lab tilts (rad, x) of the main and fed beams on entry, from the arms.</summary>
        public double MainTiltXRad, FedTiltXRad;
        /// <summary>The angle between the beams came from the arms' tilts (not from the interaction).</summary>
        public bool AngleFromArms;
        /// <summary>Lab tilt (rad, x) of each output port of a crossing geometry, known at compilation ("out" included).</summary>
        public Dictionary<string, double> PortTiltXRad { get; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public double QpmPeriodM = double.NaN;
        public string QpmModel = "averaged";
        public Func<double, double> QpmPeriodOfZ;
        public bool Qpm;
        public string MainRole;
        public List<AuxBeamSpec> Aux = new List<AuxBeamSpec>();
        public string Output;
        public HashSet<string> Record;
        public double DeffOverride = double.NaN;
        public IBeamModel Beam;
        /// <summary>True when <see cref="Beam"/> is the compile-time tracked beam (no beam of the element's own): the compiler then moves its start
        /// behind a tilted or curved front face (Compiler.PatchBeamInside), with the index <see cref="TrackedIndex"/> it was made for.</summary>
        public bool BeamFromTracking;
        public double TrackedIndex = 1;
        /// <summary>Index the Gaussian <see cref="Beam"/>'s Rayleigh range was computed with when the user gave no "n" (the x principal index,
        /// known at parse time); <see cref="Run"/> rescales zR to the main field's mode index (WP fix-8a). NaN: the user's n or zR.</summary>
        public double BeamIndexAssumed = double.NaN;
        /// <summary>Carrier (rad/s) the default wavelengthM of that beam was taken at (the compile-time carrier); NaN: the user's wavelength or zR.</summary>
        public double BeamOmegaAssumed = double.NaN;
        public TransverseSpec Transverse = new TransverseSpec();
        public bool SeedNoise;
        public int NoiseSeed = 12345;
        public bool Chi3 = true;
        /// <summary>Four-wave mixing between the fields (the phase-sensitive chi(3) terms, collinear only).</summary>
        public bool FourWaveMixing = true;
        /// <summary>Photo-ionisation and plasma (Keldysh / MPI, Drude): on, and the optional <c>ionization</c> object (docs/reference/ionization.md).</summary>
        public bool IonizationOn;
        public JsonObject IonizationSpec;
        public double N2;
        public double PolarizationAxisRad = double.NaN; // azimuth of the crystal's slow axis in the lab (NaN = auto)
        public double NominalOmegaMain;
        public bool SelfSteepening = true;
        public bool Paraxial;
        /// <summary>1-D coupling model: "gaussian" (overlap of Gaussian modes, default), "planeWave" (on-axis plane-wave
        /// coupling at the reference radius, as many textbook/pyNLO estimates) or "area" (waveguide: one mode area).</summary>
        public string OverlapModel = "gaussian";
        /// <summary>Internal window half-width as a multiple of the widest input/generated half-bandwidth (high gain and
        /// back-conversion broaden the spectra; the outer 10 % of the window is an absorbing boundary).</summary>
        public double SpectralMargin = 2.5;
        /// <summary>Domain-resolved QPM: grating phase at z = 0 (d ~ sign cos(K z - phase)); 90 deg starts with a full positive domain.</summary>
        public double QpmPhaseRad;
        public double OverlapRadiusM = double.NaN, OverlapAreaM2 = double.NaN;

        public string Kind => "crystal";
        public string Description => string.Format(CultureInfo.InvariantCulture, "{0} {1:G4} mm, {2}{3} type {4}, theta {5:F3} deg, phi {6:F2} deg{7}{8}",
            Crystal.Name, LengthM * 1e3, Dfg ? "dfg" : Process, NoncollinearRad != 0 ? " (non-collinear " + (NoncollinearRad * 180 / Math.PI).ToString("F3", CultureInfo.InvariantCulture) + " deg)" : "",
            Type, ThetaRad * 180 / Math.PI, PhiRad * 180 / Math.PI, Qpm ? ", QPM " + (QpmPeriodM * 1e6).ToString("G5", CultureInfo.InvariantCulture) + " um" : "",
            Transverse.IsSpatial ? ", " + Transverse.Model : "");
        public double OutputOmega0 { get; set; } = double.NaN;
        /// <summary>Nominal carrier of each output port (rad/s), so that a link from a by-product port continues at its own colour.</summary>
        public Dictionary<string, double> PortOmega { get; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public bool TransverseAware => Transverse.IsSpatial;

        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private const double Eps0 = 8.8541878128e-12;
        private const double Hbar = 1.054571817e-34;

        /// <summary>Field names of the process: index by wave (1, 2, 3 by frequency).</summary>
        internal string[] WaveNames(double wMain, double wAux)
        {
            switch (Process)
            {
                case "shg": return Roles[0] == Roles[1] ? new[] { "fundamental", "fundamental", "sh" } : new[] { "fundamental_" + Roles[0], "fundamental_" + Roles[1], "sh" };
                case "sfg": return wMain <= wAux ? new[] { "a", "b", "sum" } : new[] { "b", "a", "sum" };
                default: return null; // opa: decided from frequencies
            }
        }

        internal ThreeWave Geometry(int referenceWave) => new ThreeWave
        {
            Crystal = Crystal, Process = Process, Roles = Roles, ThetaRad = ThetaRad, PhiRad = PhiRad,
            TuningAngle = Plane == "XY" ? "phi" : "theta", NoncollinearRad = NoncollinearRad, ExternalRad = ExternalRad,
            QpmK = 0, ReferenceWave = referenceWave
        };

        /// <summary>Beams crossing in the crystal: a stated or arm-derived angle (sfg), or a non-collinear pump (opa, dfg).</summary>
        internal bool Crossed => (Process == "sfg" && (NoncollinearRad != 0 || ExternalRad != 0)) || (Process == "opa" && NoncollinearRad != 0);

        /// <summary>Carriers of waves 1 and 2 (by frequency), the field names, the main beam's name and wave, and the reference wave.</summary>
        internal void Carriers(double wMain, out double w1, out double w2, out string[] names, out string mainName, out int mainWave, out int refWave)
        {
            double wAux = Aux.Count > 0 ? Aux[0].CenterOmega() : double.NaN;
            switch (Process)
            {
                case "shg":
                    w1 = w2 = wMain; names = WaveNames(wMain, 0); mainName = "fundamental"; mainWave = 0; refWave = 1;
                    break;
                case "sfg":
                    if (Aux.Count == 0) throw new InvalidOperationException("sfg needs an auxiliary beam (role \"b\")");
                    if (wMain <= wAux) { w1 = wMain; w2 = wAux; refWave = 1; } else { w1 = wAux; w2 = wMain; refWave = 2; }
                    names = WaveNames(wMain, wAux); mainName = "a"; mainWave = refWave - 1;
                    break;
                default:
                {
                    // opa / dfg: main is signal, idler or pump; aux beams supply the others
                    double ws, wi, wp;
                    string mr = MainRole ?? (Dfg ? "pump" : "signal");
                    var auxBy = Aux.ToDictionary(a => a.Role, a => a.CenterOmega());
                    if (mr == "signal") { ws = wMain; wp = auxBy.TryGetValue("pump", out var x) ? x : throw new InvalidOperationException("opa with the signal as main beam needs an aux beam with role \"pump\""); wi = wp - ws; }
                    else if (mr == "idler") { wi = wMain; wp = auxBy.TryGetValue("pump", out var x) ? x : throw new InvalidOperationException("opa with the idler as main beam needs an aux \"pump\""); ws = wp - wi; }
                    else if (mr == "pump") { wp = wMain; ws = auxBy.TryGetValue("signal", out var x) ? x : auxBy.TryGetValue("idler", out var y) ? wp - y : throw new InvalidOperationException("dfg with the pump as main beam needs an aux \"signal\" (or \"idler\")"); wi = wp - ws; }
                    else throw new InvalidOperationException("mainRole must be signal, idler or pump");
                    if (wi <= 0 || ws <= 0) throw new InvalidOperationException("pump frequency must exceed the signal frequency");
                    if (ws <= wi) { w1 = ws; w2 = wi; names = new[] { "signal", "idler", "pump" }; refWave = 1; } else { w1 = wi; w2 = ws; names = new[] { "idler", "signal", "pump" }; refWave = 2; }
                    mainName = mr; mainWave = Array.IndexOf(names, mr);
                    break;
                }
            }
        }

        /// <summary>
        /// Lab x tilt (rad) of each wave leaving a crossing geometry, by field name. SFG: inputs keep their arms' directions (or, with a
        /// stated angle, refract from a face normal to the main beam's arm), and the sum leaves by tangential momentum. OPA / DFG: the face is
        /// normal to the signal, and each wave leaves at Snell's angle of its internal direction, sin e = n sin(angle to the signal); the
        /// idler's then obeys w_i sin e_i = w_p sin e_p - w_s sin e_s because the internal geometry conserves transverse momentum.
        /// </summary>
        internal Dictionary<string, double> LabTilts(ThreeWave.Geometry geo, string[] names, string mainName)
        {
            var t = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (Process == "sfg")
            {
                int ia = Array.IndexOf(names, "a"), ib = Array.IndexOf(names, "b");
                double sinA = Math.Sin(geo.AngleToRefRad[ia]) * geo.N[ia], sinB = Math.Sin(geo.AngleToRefRad[ib]) * geo.N[ib];
                // with no tilts from the arms the crystal's normal is the axis; tangential momentum sets the sum's, and each input keeps its own
                bool fromArms = MainTiltXRad != FedTiltXRad;
                double tiltA = fromArms ? MainTiltXRad : MainTiltXRad + Math.Asin(sinA), tiltB = fromArms ? FedTiltXRad : MainTiltXRad + Math.Asin(sinB);
                t["a"] = tiltA; t["b"] = tiltB;
                t["sum"] = Math.Asin((geo.Omega[ia] * Math.Sin(tiltA) + geo.Omega[ib] * Math.Sin(tiltB)) / (geo.Omega[ia] + geo.Omega[ib]));
                return t;
            }
            // a stated or arm-derived external angle is the pump's own (the internal one was refracted from it at the nominal carrier)
            int jp = Array.IndexOf(names, "pump");
            double Ext(int j) => j == jp && ExternalRad != 0 ? ExternalRad : Math.Asin(Math.Max(-1, Math.Min(1, geo.N[j] * Math.Sin(geo.AngleToRefRad[j]))));
            // the main beam enters at its arm's tilt; with the angle from the arms that puts the normal on the signal's arm
            double normal = MainTiltXRad - Ext(Array.IndexOf(names, mainName));
            for (int j = 0; j < 3; j++) t[names[j]] = normal + Ext(j);
            return t;
        }

        /// <summary>Largest phase (rad) the mismatch exp(i dk z) may advance in one integration step.</summary>
        public const double MaxMismatchPhasePerStepRad = 0.5;

        public PulseField Execute(ActiveContext ctx, PulseField p) => Run(ctx, p, double.NaN, out _);

        /// <summary>The main beam with its Rayleigh range in the index of the main field's mode <paramref name="nMode"/> (zR = pi w0^2 n / lambda),
        /// when the user gave neither n nor zR; otherwise <see cref="Beam"/> as stated.</summary>
        internal IBeamModel BeamInMainMode(double nMode, double omegaMain)
        {
            if (!(Beam is GaussianBeam gb) || double.IsNaN(BeamIndexAssumed) || !(nMode > 0)) return Beam;
            double f = nMode / BeamIndexAssumed * (BeamOmegaAssumed > 0 && omegaMain > 0 ? omegaMain / BeamOmegaAssumed : 1);   // zR ~ n / lambda
            return new GaussianBeam { W0X = gb.W0X, W0Y = gb.W0Y, ZwX = gb.ZwX, ZwY = gb.ZwY, ZrX = gb.ZrX * f, ZrY = gb.ZrY * f };
        }

        /// <summary>The Kerr-lensed beam carried from an earlier kerrLens element (Engine/CarriedBeam.cs), behind the front face, as this crystal's
        /// main beam: only when <see cref="Beam"/> is the compile-time tracked one (an element's own "beam" is kept). Null: no carried beam.</summary>
        private IBeamModel CarriedBeamInside(ActiveContext ctx)
        {
            var carried = ctx?.Path?.CarriedBeam;
            if (carried == null || !BeamFromTracking || ctx.Element == null) return null;
            var inside = Engine.CarriedBeam.Inside(ctx.Element, carried);
            if (ctx.Element.BeamInside == null && ctx.Element.BeamIn != null && Beam is GaussianBeam tb)
            {
                // flat front face at normal incidence: the carried state is the one at the entrance, outside. A BeamState holds the reduced
                // q^ = q / n, which a flat face leaves unchanged, so ToModel(TrackedIndex) gives the beam inside; the tracked entrance beam,
                // converted the same way, must be this crystal's compile-time beam (Compiler: Track.ToModel(TrackingIndex)), or the convention broke
                var chk = ctx.Element.BeamIn.ToModel(TrackedIndex);
                double mis = Math.Max(Math.Abs(chk.ZrX / tb.ZrX - 1), Math.Max(Math.Abs(chk.ZrY / tb.ZrY - 1), Math.Max(Math.Abs(chk.ZwX - tb.ZwX) / tb.ZrX, Math.Abs(chk.ZwY - tb.ZwY) / tb.ZrY)));
                if (!(mis < 1e-9))
                    throw new InvalidOperationException("element '" + ctx.Element.Id + "': internal inconsistency: the tracked entrance beam converted with the crystal's tracking index (" + TrackedIndex.ToString("G6", CultureInfo.InvariantCulture) + ") does not reproduce its compile-time beam (mismatch " + mis.ToString("G3", CultureInfo.InvariantCulture) + "), so the carried Kerr-lensed beam cannot be converted; please report this.");
            }
            ctx.Record?.Notes.Add("beam: the Kerr-lensed beam carried from '" + ctx.Path.CarriedBeamFrom + "' (" + inside.Describe() + " behind the front face), not the compile-time tracked beam");
            return inside.ToModel(TrackedIndex);
        }

        /// <summary>Run the crystal; <paramref name="delayOverride"/> replaces the aux beams' delay (delay scans).</summary>
        public PulseField Run(ActiveContext ctx, PulseField p, double delayOverride, out Dictionary<string, PulseField> fieldsOut)
        {
            var notes = ctx.Record.Notes;
            var g0 = p.Grid; int n0 = g0.N;
            double wMain = g0.CarrierOmega;
            bool spatial = Transverse.IsSpatial;
            // ---------------------------------------------------------------- field carriers and names
            double wAux = Aux.Count > 0 ? Aux[0].CenterOmega() : double.NaN;
            Carriers(wMain, out double w1, out double w2, out string[] names, out string mainName, out int mainWave, out int refWave);
            // ---------------------------------------------------------------- internal grid
            var tw = Geometry(refWave);
            var geo = tw.At(w1, w2);
            double vRefInv = tw.GroupIndex(mainWave, w1, w2) / C;
            var (gLo, gHi) = GridPlanner.SpectralExtent(p);
            double hMain = Math.Max(wMain - gLo, gHi - wMain);
            double hAux = 0, extAux = 0, delayAux = 0;
            foreach (var a in Aux)
            {
                double tl = a.DurationEstimateS();
                hAux = Math.Max(hAux, 2 * 2 * Math.PI * 0.441 / Math.Max(tl, 1e-16));
                extAux = Math.Max(extAux, a.ExtentEstimateS());
                if (!a.DelayAuto) delayAux = Math.Max(delayAux, Math.Abs(double.IsNaN(delayOverride) ? a.DelayS : delayOverride));
            }
            double hGen = Process == "shg" ? 2 * hMain : hMain + hAux;
            double hMax = Math.Max(hMain, Math.Max(hAux, hGen)) * SpectralMargin;
            double dtNeed = Math.PI / (1.1 * hMax);
            var mainPw = PulseMetrics.TemporalPower(p); var (tlo, thi) = PulseMetrics.SupportRange(mainPw, 1e-5);
            double extMain = (thi - tlo) * g0.DTime;
            double gvmSpread = 0;
            for (int j = 0; j < 3; j++) gvmSpread = Math.Max(gvmSpread, Math.Abs(tw.GroupIndex(j, w1, w2) / C - vRefInv) * LengthM);
            double needW = Math.Max(n0 * g0.DTime, 2.5 * (Math.Max(extMain, extAux) / 2 + delayAux + gvmSpread));
            double W0 = n0 * g0.DTime;
            int aPow = Math.Max(0, (int)Math.Ceiling(Math.Log(needW / W0, 2) - 1e-9));
            int bPow = (int)Math.Floor(Math.Log(dtNeed / g0.DTime, 2) + 1e-9);
            bPow = Math.Min(bPow, 0); // never coarser than the incoming grid
            int maxN = ctx.Run.Run.Grid.MaxN;
            while (W0 * Math.Pow(2, aPow) / (g0.DTime * Math.Pow(2, bPow)) > Math.Min(maxN, spatial ? (1 << 16) : maxN)) bPow++;
            var gMain = GridResampler.Derive(g0, aPow, bPow, wMain).WithFrameOf(g0);   // the main colour keeps the run's frame (WP P9)
            int n = gMain.N; double dwInt = gMain.DOmega;
            FrequencyGrid GridAt(double w) => FrequencyGrid.Create(n, gMain.DTime, Math.Round(w / dwInt) * dwInt);
            // carriers snapped so that w3 = w1 + w2 exactly
            double s1, s2, s3;
            if (Process == "shg") { s1 = s2 = gMain.CarrierOmega; s3 = 2 * s1; }
            else
            {
                double sm = gMain.CarrierOmega;
                double[] ws = { w1, w2, w1 + w2 };
                var snapped = ws.Select(x => Math.Round(x / dwInt) * dwInt).ToArray();
                snapped[mainWave] = sm;
                // re-derive the generated one exactly
                var auxNames = new HashSet<string>(Aux.Select(a => a.Role == "partner" ? "b" : a.Role));
                int gen = Enumerable.Range(0, 3).First(j => j != mainWave && !auxNames.Contains(names[j]));
                if (gen == 2) snapped[2] = snapped[0] + snapped[1]; else snapped[gen] = snapped[2] - snapped[1 - gen];
                s1 = snapped[0]; s2 = snapped[1]; s3 = snapped[2];
            }
            // ---------------------------------------------------------------- the fields
            var pM = GridResampler.Resample(p, gMain, out double lostIn);
            if (lostIn > 1e-6) notes.Add(string.Format(CultureInfo.InvariantCulture, "crystal grid: {0:P3} of the input energy fell outside the internal grid", lostIn));
            int K = Process == "shg" && Roles[0] == Roles[1] ? 2 : 3;
            var fields = new Chi2Field[K];
            double[] wc = { s1, s2, s3 };
            int[] waveOf = K == 2 ? new[] { 0, 2 } : new[] { 0, 1, 2 };
            // beam radii (1-D overlaps; spatial grid sizing)
            var beam = CarriedBeamInside(ctx) ?? BeamInMainMode(geo.N[mainWave], wMain);
            double wMainBeam = beam != null ? 0.5 * (beam.RadiusX(LengthM / 2) + beam.RadiusY(LengthM / 2)) : double.NaN;
            if (p.Profile != null && double.IsNaN(wMainBeam)) { var (a, b) = p.Profile.SecondMomentRadius(); wMainBeam = Math.Sqrt(a * b); }
            if (double.IsNaN(wMainBeam) && !spatial && OverlapModel == "planewave" && !double.IsNaN(OverlapRadiusM)) wMainBeam = OverlapRadiusM;
            if (double.IsNaN(wMainBeam) && !spatial && OverlapModel == "area") wMainBeam = Math.Sqrt(2 * OverlapAreaM2 / Math.PI);
            if (double.IsNaN(wMainBeam)) throw new InvalidOperationException("crystal '" + Id + "' needs a \"beam\" for the main beam (or a carried transverse profile, or an overlap with a radius/area)");
            for (int k = 0; k < K; k++)
            {
                int wv = waveOf[k];
                var f = new Chi2Field { Name = names[wv], Role = Roles[wv], Omega0 = wc[wv], Grid = Math.Abs(wc[wv] - gMain.CarrierOmega) < 1e-9 * wc[wv] ? gMain : GridAt(wc[wv]) };
                f.AngleRad = geo.AngleToRefRad[wv];
                f.N0 = geo.N[wv]; f.Ng = tw.GroupIndex(wv, w1, w2);
                f.Kz = new double[n];
                var dir = geo.Directions[wv];
                bool isIdlerNc = Process == "opa" && NoncollinearRad != 0 && wv != 2 && wv != refWave - 1;
                double kpT = Process == "opa" && NoncollinearRad != 0 ? geo.N[2] * wc[2] / C * Math.Sin(geo.AngleToRefRad[2]) : 0;
                for (int i = 0; i < n; i++)
                {
                    double w = f.Grid.OmegaAbsolute[i];
                    if (w <= 0) { f.Kz[i] = double.NaN; continue; }
                    double nn = Crystal.Mode(w, dir, f.Role).N, kk = nn * w / C;
                    if (isIdlerNc) { double q = kk * kk - kpT * kpT; f.Kz[i] = q > 0 ? Math.Sqrt(q) : double.NaN; }
                    else f.Kz[i] = kk * Math.Cos(f.AngleRad);
                }
                if (Crystal.Absorption != null) { f.Alpha = new double[n]; Crystal.Absorption.Evaluate(f.Grid.OmegaAbsolute, f.Alpha); }
                fields[k] = f;
            }
            // which fields come from where
            var auxFor = new Dictionary<int, AuxBeamSpec>();
            foreach (var a in Aux)
            {
                string role = a.Role == "partner" ? "b" : a.Role;
                int idx = Array.FindIndex(fields, f => f.Name == role);
                if (idx < 0) throw new InvalidOperationException("aux beam role \"" + a.Role + "\" is not a field of this " + Process + " (fields: " + string.Join(", ", fields.Select(f => f.Name)) + ")");
                auxFor[idx] = a;
            }
            int mainIdx = K == 2 ? 0 : Array.FindIndex(fields, f => f.Name == mainName || (Process == "shg" && f.Name.StartsWith("fundamental")));
            // radii
            foreach (var kv in auxFor) { double ae = kv.Value.EffectiveAreaM2(); fields[kv.Key].RadiusM = Math.Sqrt(2 * ae / Math.PI); }
            if (Process == "shg")
            {
                for (int k = 0; k < K - 1; k++) fields[k].RadiusM = wMainBeam;
                fields[K - 1].RadiusM = wMainBeam / Math.Sqrt(2);
            }
            else
            {
                fields[mainIdx].RadiusM = wMainBeam;
                for (int k = 0; k < K; k++)
                    if (fields[k].RadiusM == 0)
                    {
                        double s = 0; for (int q = 0; q < K; q++) if (q != k && fields[q].RadiusM > 0) s += 1 / (fields[q].RadiusM * fields[q].RadiusM);
                        fields[k].RadiusM = 1 / Math.Sqrt(s);
                        fields[k].Generated = true;
                    }
            }
            if (Process == "shg") fields[K - 1].Generated = true;
            // ---------------------------------------------------------------- coupling constants
            double deff = !double.IsNaN(DeffOverride) ? DeffOverride : tw.Deff(geo);
            if (Qpm && QpmModel == "averaged") deff *= 2 / Math.PI;
            double gamma = K == 2
                ? deff * Math.Sqrt(2 / (Eps0 * C * C * C * geo.N[0] * geo.N[0] * geo.N[2]))
                : deff * Math.Sqrt(2 / (Eps0 * C * C * C * geo.N[0] * geo.N[1] * geo.N[2]));
            double overlap;
            if (spatial) overlap = 1.0;
            else if (OverlapModel == "area")
            {
                overlap = 1 / Math.Sqrt(OverlapAreaM2);
                double wEq = Math.Sqrt(2 * OverlapAreaM2 / Math.PI);
                foreach (var f in fields) f.RadiusM = wEq;
                notes.Add(string.Format(CultureInfo.InvariantCulture, "coupling: waveguide mode area {0:G4} um^2 for all fields", OverlapAreaM2 * 1e12));
            }
            else if (OverlapModel == "planewave")
            {
                double wref = OverlapRadiusM;
                if (double.IsNaN(wref))
                {
                    var inputs = fields.Where(f => !f.Generated).ToList();
                    var top = inputs.OrderByDescending(f => f.Omega0).First();
                    wref = top.RadiusM;
                }
                overlap = Math.Sqrt(2 / (Math.PI * wref * wref));
                foreach (var f in fields) f.RadiusM = wref;
                notes.Add(string.Format(CultureInfo.InvariantCulture, "coupling: plane wave at the on-axis intensity of a {0:G4} um Gaussian (all fields)", wref * 1e6));
            }
            else
            {
                double w1r = fields[0].RadiusM, w2r = K == 2 ? fields[0].RadiusM : fields[1].RadiusM, w3r = fields[K - 1].RadiusM;
                overlap = Math.Pow(2 / Math.PI, 1.5) / (w1r * w2r * w3r) * Math.PI / (1 / (w1r * w1r) + 1 / (w2r * w2r) + 1 / (w3r * w3r));
            }
            // crossing beams meet at mid-crystal; the 1-D model scales the coupling by how far apart they are at z
            // (sfg: the two inputs; opa / dfg: the main beam and the first aux beam, signal and pump in a NOPA; the idler they make follows)
            bool crossed = Crossed;
            int inA = mainIdx, inB = auxFor.Keys.Where(k => k != mainIdx).DefaultIfEmpty(-1).First();
            if (crossed && inB < 0) crossed = false;
            double crossSlope = crossed ? Math.Tan(geo.AngleToRefRad[waveOf[inA]]) - Math.Tan(geo.AngleToRefRad[waveOf[inB]]) : 0;
            Func<double, double> crossing = null;
            if (crossed && !spatial && OverlapModel == "gaussian" && crossSlope != 0)
            {
                double w2sum = fields[inA].RadiusM * fields[inA].RadiusM + fields[inB].RadiusM * fields[inB].RadiusM, slope = crossSlope, mid = LengthM / 2;
                crossing = z => Math.Exp(-Math.Pow((z - mid) * slope, 2) / w2sum);
            }
            double dk0 = fields.Length == 2
                ? 2 * fields[0].Kz[fields[0].Grid.CarrierIndex] - fields[1].Kz[fields[1].Grid.CarrierIndex]
                : fields[0].Kz[fields[0].Grid.CarrierIndex] + fields[1].Kz[fields[1].Grid.CarrierIndex] - fields[2].Kz[fields[2].Grid.CarrierIndex];
            Func<double, double> qpmPhase = null, domainSign = null; double maxStep = double.PositiveInfinity; double[] walls = null;
            if (Qpm)
            {
                double period = double.IsNaN(QpmPeriodM) ? 2 * Math.PI / Math.Abs(dk0) : QpmPeriodM;
                double sgn = dk0 >= 0 ? 1.0 : -1.0;
                Func<double, double> phase;
                if (QpmPeriodOfZ != null)
                {
                    int nz = 4096; var tab = new double[nz + 1]; double dz = LengthM / nz;
                    for (int q = 1; q <= nz; q++) tab[q] = tab[q - 1] + 0.5 * dz * (2 * Math.PI / QpmPeriodOfZ((q - 1) * dz) + 2 * Math.PI / QpmPeriodOfZ(q * dz));
                    phase = z => { double x = Math.Max(0, Math.Min(nz, z / dz)); int q = Math.Min(nz - 1, (int)x); double t = x - q; return sgn * (tab[q] * (1 - t) + tab[q + 1] * t); };
                    double pmin = double.PositiveInfinity; for (int q = 0; q <= 64; q++) pmin = Math.Min(pmin, QpmPeriodOfZ(LengthM * q / 64));
                    period = pmin;
                }
                else phase = z => sgn * 2 * Math.PI / period * z;
                if (QpmModel == "domains")
                {
                    // walls where cos(Phi(z) - phi0) changes sign: Phi = phi0 + pi/2 + m pi (phi0 = grating phase at z = 0)
                    var wl = new List<double>();
                    double phEnd = phase(LengthM) * sgn, ph0 = QpmPhaseRad;
                    for (int m = (int)Math.Ceiling((-ph0 - Math.PI / 2) / Math.PI); ph0 + Math.PI / 2 + m * Math.PI < phEnd; m++)
                    {
                        double target = ph0 + Math.PI / 2 + m * Math.PI, lo = 0, hi = LengthM;
                        if (target <= 0) continue;
                        for (int it = 0; it < 80 && hi - lo > 1e-15 * LengthM; it++) { double mid = 0.5 * (lo + hi); if (phase(mid) * sgn < target) lo = mid; else hi = mid; }
                        wl.Add(0.5 * (lo + hi));
                        if (wl.Count > 2000000) throw new InvalidOperationException("crystal '" + Id + "': too many QPM domains for the domain-resolved model (use \"averaged\")");
                    }
                    walls = wl.ToArray();
                    var wallsLocal = walls;
                    double first = wallsLocal.Length > 0 ? Math.Min(wallsLocal[0], LengthM) : LengthM;
                    double s0 = Math.Cos(phase(0.5 * first) * sgn - QpmPhaseRad) >= 0 ? 1.0 : -1.0;
                    domainSign = z => { int i = Array.BinarySearch(wallsLocal, z); i = i >= 0 ? i + 1 : ~i; return (i & 1) == 0 ? s0 : -s0; };
                    maxStep = period / 4;
                    notes.Add(string.Format(CultureInfo.InvariantCulture, "QPM: domain-resolved, {0} domain walls (the integrator lands on every wall)", walls.Length));
                }
                else qpmPhase = phase;
                ctx.Record.Values["qpmPeriodM"] = period;
            }
            ctx.Record.Values["deffPmPerV"] = deff * 1e12;
            ctx.Record.Values["deltaK0PerM"] = dk0;
            ctx.Record.Values["thetaDeg"] = ThetaRad * 180 / Math.PI;
            ctx.Record.Values["phiDeg"] = PhiRad * 180 / Math.PI;
            if (NoncollinearRad != 0 && !crossed) ctx.Record.Values["noncollinearDeg"] = NoncollinearRad * 180 / Math.PI;
            if (crossed)
            {
                double SinIn(int k) => Math.Sin(geo.AngleToRefRad[waveOf[k]]) * geo.N[waveOf[k]];
                if (Process == "sfg")
                {
                    int ia = Array.IndexOf(names, "a"), ib = Array.IndexOf(names, "b");
                    double angA = geo.AngleToRefRad[ia], angB = geo.AngleToRefRad[ib];
                    ctx.Record.Values["noncollinearDeg"] = Math.Abs(angA - angB) * 180 / Math.PI;
                    ctx.Record.Values["externalAngleDeg"] = Math.Abs(Math.Asin(SinIn(ia)) - Math.Asin(SinIn(ib))) * 180 / Math.PI;
                    ctx.Record.Values["angleToSumDeg_a"] = angA * 180 / Math.PI;
                    ctx.Record.Values["angleToSumDeg_b"] = angB * 180 / Math.PI;
                }
                else
                {
                    // signed: the pump's angle to the signal inside and outside (a face normal to the signal), and each wave's internal angle
                    int ip = Array.IndexOf(names, "pump"), isg = Array.IndexOf(names, "signal"), ii = Array.IndexOf(names, "idler");
                    ctx.Record.Values["noncollinearDeg"] = geo.AngleToRefRad[ip] * 180 / Math.PI;
                    ctx.Record.Values["externalAngleDeg"] = (ExternalRad != 0 ? ExternalRad : Math.Asin(Math.Max(-1, Math.Min(1, SinIn(ip))))) * 180 / Math.PI;
                    ctx.Record.Values["angleToSignalDeg_pump"] = geo.AngleToRefRad[ip] * 180 / Math.PI;
                    ctx.Record.Values["angleToSignalDeg_idler"] = geo.AngleToRefRad[ii] * 180 / Math.PI;
                    foreach (int j in new[] { isg, ii, ip }) ctx.Record.Values["wavelengthM_" + names[j]] = 2 * Math.PI * C / geo.Omega[j];
                }
                if (!spatial)
                {
                    // delay across the overlap of the two inputs, FWHM of I_A I_B along x: what a Cartesian run would add to a delay scan
                    double wa = fields[inA].RadiusM, wb = fields[inB].RadiusM, fwhmX = 2 * Math.Sqrt(Math.Log(2) / (2 * (1 / (wa * wa) + 1 / (wb * wb))));
                    double smear = fwhmX * Math.Abs(SinIn(inA) - SinIn(inB)) / C;
                    ctx.Record.Values["geometricSmearingS"] = smear;
                    if (smear > 0.3 * PulseMetrics.Fwhm(p.Grid.Time, PulseMetrics.TemporalPower(p)))
                        ctx.Result.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}': crossing beams have a geometric smearing of {1:G3} fs, which the 1-D model does not include; use \"transverse\": {{\"model\": \"cartesian\"}} or a smaller angle.", Id, smear * 1e15));
                }
                // lab directions of every wave leaving the crystal; each port's path carries its own
                foreach (var kv in LabTilts(geo, names, mainName))
                {
                    ctx.Record.Values["outputTiltDeg_" + kv.Key] = kv.Value * 180 / Math.PI;
                    ctx.ByproductTiltXRad[kv.Key] = kv.Value;
                }
            }
            // ---------------------------------------------------------------- transverse setup
            ITransverseBasis basis = null; TransverseProfile mainProfile = null;
            if (spatial)
            {
                double wmax = wMainBeam;
                foreach (var a in Aux) wmax = Math.Max(wmax, Math.Max(a.RadiusXM, a.RadiusYM) * (a.Beam.GetString("kind", "gaussian").ToLowerInvariant() == "gaussian" ? 1 : 1.2));
                basis = Transverse.CreateBasis(wmax);
                Func<double, double> idxMain = w => Crystal.Mode(w, geo.Directions[waveOf[mainIdx]], fields[mainIdx].Role).N;
                mainProfile = TransverseStart.Initial(Transverse, basis, pM, beam, idxMain, Id, notes);
                basis = mainProfile.Basis;
                // walk-off / lateral drift (cartesian only)
                for (int k = 0; k < K; k++)
                {
                    var mode = geo.Modes[waveOf[k]];
                    // lateral drift along x: non-collinear tilt + Poynting walk-off (zero for ordinary waves, E || D)
                    double drift = Math.Tan(fields[k].AngleRad) + mode.WalkOffRad;
                    fields[k].KxDrift = basis is CartesianBasis ? drift : 0;
                    if (basis is RadialBasis && mode.WalkOffRad > 1e-3)
                        notes.Add(string.Format(CultureInfo.InvariantCulture, "field {0}: walk-off {1:G3} mrad ignored by the radial model (walk-off length w/rho = {2:G3} mm vs crystal {3:G3} mm) -- use transverse.model = cartesian", fields[k].Name, mode.WalkOffRad * 1e3, fields[k].RadiusM / mode.WalkOffRad * 1e3, LengthM * 1e3));
                }
            }
            // ---------------------------------------------------------------- initial spectra
            int M = basis?.M ?? 1;
            Complex[] Spatialize(Complex[] a, FrequencyGrid g, TransverseProfile prof, int crossingWave = -1)
            {
                if (basis == null) return a;
                var e = TransverseOps.Expand(a, g.OmegaAbsolute, prof);
                // a crossing beam: the pulse front tilts by the face's tangential k(w), which is what smears a non-collinear correlator
                // (Cartesian only: a radial grid has no x axis to tilt along)
                bool tilts = crossingWave >= 0 && basis is CartesianBasis;
                double angleRad = tilts ? geo.AngleToRefRad[crossingWave] : 0, sinExt = tilts ? Math.Sin(angleRad) * geo.N[crossingWave] : 0;
                if (sinExt != 0)
                    for (int m = 0; m < M; m++)
                        for (int i = 0; i < n; i++) e[m * n + i] *= Complex.FromPolarCoordinates(1, g.CarrierOffset[i] * sinExt * basis.X[m] / C);
                basis.ToK(e, n);
                // and starts to the side, by what it drifts in half the crystal
                if (angleRad != 0 && basis is CartesianBasis)
                {
                    double x0 = -Math.Tan(angleRad) * LengthM / 2;
                    for (int m = 0; m < M; m++)
                    {
                        var f = Complex.FromPolarCoordinates(1, -basis.Kx[m] * x0);
                        for (int i = 0; i < n; i++) e[m * n + i] *= f;
                    }
                }
                return e;
            }
            // main beam projected on the crystal's eigen-polarisation(s)
            var jIn = MainJones(pM);
            Complex[] mainA, leftover = null;
            if (double.IsNaN(PolarizationAxisRad))
            {
                mainA = new Complex[n];
                for (int i = 0; i < n; i++) mainA[i] = Complex.Conjugate(jIn.Ex) * pM.Ax[i] + Complex.Conjugate(jIn.Ey) * pM.Ay[i];
            }
            else
            {
                double ca = Math.Cos(PolarizationAxisRad), sa = Math.Sin(PolarizationAxisRad);
                bool mainSlow = fields[mainIdx].Role == "slow";
                var sl = new Complex[n]; var fa = new Complex[n];
                for (int i = 0; i < n; i++) { sl[i] = ca * pM.Ax[i] + sa * pM.Ay[i]; fa[i] = -sa * pM.Ax[i] + ca * pM.Ay[i]; }
                mainA = mainSlow ? sl : fa; leftover = mainSlow ? fa : sl;
            }
            if (Process == "shg" && K == 3)
            {
                // type II: the main beam feeds both fundamental fields (slow and fast components)
                Complex[] a0, a1;
                if (double.IsNaN(PolarizationAxisRad)) { a0 = mainA.Select(z => z / Math.Sqrt(2)).ToArray(); a1 = (Complex[])a0.Clone(); notes.Add("type-II SHG with automatic crystal azimuth: the main beam is split equally between the slow and fast axes (45 deg)"); }
                else { double ca = Math.Cos(PolarizationAxisRad), sa = Math.Sin(PolarizationAxisRad); a0 = Enumerable.Range(0, n).Select(i => ca * pM.Ax[i] + sa * pM.Ay[i]).ToArray(); a1 = Enumerable.Range(0, n).Select(i => -sa * pM.Ax[i] + ca * pM.Ay[i]).ToArray(); if (Roles[0] != "slow") { var t = a0; a0 = a1; a1 = t; } leftover = null; }
                fields[0].Initial = Spatialize(a0, gMain, mainProfile); fields[1].Initial = Spatialize(a1, gMain, mainProfile);
            }
            else fields[mainIdx].Initial = Spatialize(mainA, gMain, mainProfile, crossed ? waveOf[mainIdx] : -1);
            double mainCentroid = PulseMetrics.Moments(gMain.Time, PulseMetrics.TemporalPower(pM)).Mean;
            var auxEnergyIn = new Dictionary<string, double>();
            foreach (var kv in auxFor)
            {
                var f = fields[kv.Key]; var spec = kv.Value;
                var keepDelay = spec.DelayS; var keepAuto = spec.DelayAuto;
                if (!double.IsNaN(delayOverride)) { spec.DelayS = delayOverride; spec.DelayAuto = false; }
                var ap = spec.Build(f.Grid, mainCentroid, notes);
                spec.DelayS = keepDelay; spec.DelayAuto = keepAuto;
                var a = new Complex[n]; for (int i = 0; i < n; i++) a[i] = ap.Ax[i] + ap.Ay[i];
                auxEnergyIn[f.Name] = ap.TotalEnergyJ();
                ctx.Record.Aux[f.Name] = spec.Describe();
                TransverseProfile prof = null;
                if (basis != null)
                {
                    double R = spec.CurvatureRadiusM;
                    var bins = TransverseOps.SampleBins(ap.SpectralIntensity());
                    var mode = geo.Modes[waveOf[kv.Key]];
                    prof = TransverseOps.FromShape(basis, spec.Beam, spec.RadiusXM, spec.RadiusYM, R, w => mode.N, bins.Select(b => f.Grid.OmegaAbsolute[b]).ToArray(), Id + "#" + f.Name);
                }
                f.Initial = Spatialize(a, f.Grid, prof, crossed ? waveOf[kv.Key] : -1);
            }
            var rng = new Random(NoiseSeed);
            for (int k = 0; k < K; k++)
            {
                if (fields[k].Initial != null) continue;
                var init = new Complex[M * n];
                if (SeedNoise)
                {
                    var g = fields[k].Grid;
                    for (int m = 0; m < M; m++)
                        for (int i = 0; i < n; i++)
                        {
                            double w = g.OmegaAbsolute[i]; if (w <= 0) continue;
                            double area = basis == null ? 1.0 : basis.Weights[m];
                            double amp = Math.Sqrt(Hbar * w * n / (g.DTime * area));
                            init[m * n + i] = Complex.FromPolarCoordinates(amp, 2 * Math.PI * rng.NextDouble());
                        }
                    if (basis != null) basis.ToK(init, n);
                    fields[k].Generated = true;
                }
                fields[k].Initial = init;
            }
            if (SeedNoise) notes.Add("quantum-noise seeding: one photon per mode in the generated field(s) (parametric superfluorescence)");
            // ---------------------------------------------------------------- propagate
            var state = new Complex[K * M * n];
            for (int k = 0; k < K; k++) Array.Copy(fields[k].Initial, 0, state, k * M * n, M * n);
            double eTot0 = 0; for (int k = 0; k < K; k++) eTot0 += FieldEnergy(fields[k].Initial, fields[k].Grid, basis);
            var prob = new Chi2Problem(fields, K == 2, gamma, overlap, dk0, LengthM, basis, qpmPhase, domainSign, Chi3 ? N2 : 0, SelfSteepening, vRefInv, Paraxial, maxStep, FourWaveMixing && !crossed && NoncollinearRad == 0) { Walls = walls, Crossing = crossing };
            if (Chi3 && N2 != 0 && FourWaveMixing)
            {
                if (crossed || NoncollinearRad != 0) notes.Add("chi(3): four-wave mixing between the fields is left out for non-collinear beams (self- and cross-phase modulation are included)");
                else
                {
                    ctx.Record.Values["fwmTerms"] = prob.FourWaveTerms;
                    ctx.Record.Values["fwmTermsDropped"] = prob.FourWaveDropped;
                    if (prob.FourWaveTerms > 0) notes.Add(string.Format(CultureInfo.InvariantCulture, "chi(3): {0} four-wave-mixing terms between the fields; {1} more generate light outside the modelled bands and are left out", prob.FourWaveTerms, prob.FourWaveDropped));
                }
            }
            bool plasmaOn = IonizationOn;
            if (plasmaOn)
            {
                // one rate model per field, at that field's carrier and driven by its own intensity; the densities add (mixed-colour multiphoton terms are left out)
                var data = SolidIonizationData.For(Crystal.Name);
                prob.Plasmas = fields.Select(f => PlasmaResponse.ForSolid(Crystal.Name, data, f.Omega0, f.N0, IonizationSpec)).ToArray();
                for (int k = 1; k < prob.Plasmas.Length; k++) prob.Plasmas[k].InitialDensityM3 = 0;   // a prepared plasma is counted once, in field 0
                notes.Add("ionization: " + prob.Plasmas[0].Description + " per field at its own carrier (" + string.Join(", ", fields.Select(f => (2 * Math.PI * 299792458.0 / f.Omega0 * 1e9).ToString("F0", CultureInfo.InvariantCulture) + " nm")) +
                    "), densities added; Drude index and loss on each field at its own carrier");
            }
            var st = ctx.Run.Run.Stepper;
            // The coupled-wave rates carry exp(i phi(z)) with phi' = dk0 (less the QPM grating wave). The adaptive error estimate is relative to the
            // (huge) fundamental, so a 1e-9 generated amplitude never limits the step and the integrator can step over many mismatch periods
            // (0.8 mm quartz SHG, dk L = 370 rad: second-harmonic energy 150-960 x the plane-wave law). Keep the oscillation of the coupling
            // to at most MaxMismatchPhasePerStepRad per step.
            double dkNet = Math.Abs(dk0);
            bool dkCapped = true;
            if (Qpm) { if (QpmPeriodOfZ != null || QpmModel == "domains") dkCapped = false; else { double per = double.IsNaN(QpmPeriodM) ? 2 * Math.PI / Math.Abs(dk0) : QpmPeriodM; dkNet = Math.Abs(dk0 - Math.Sign(dk0 == 0 ? 1 : dk0) * 2 * Math.PI / per); } }
            double mismatchStep = dkCapped && dkNet > 0 ? MaxMismatchPhasePerStepRad / dkNet : double.PositiveInfinity;
            // four-wave mixing: every kept term is sampled (no threshold on its size), before the check of the step budget below
            double dkStep = dkCapped ? dkNet : 0;
            if (prob.FourWaveMaxMismatchPerM > dkStep)
            {
                dkStep = prob.FourWaveMaxMismatchPerM;
                mismatchStep = MaxMismatchPhasePerStepRad / dkStep;
            }
            if (st.FixedSteps == 0 && mismatchStep < LengthM / Math.Max(1, st.MaxSteps) * 1.0001)
                notes.Add(string.Format(CultureInfo.InvariantCulture, "phase mismatch dk L = {0:G3} rad needs more than the {1} steps allowed (stepper.maxSteps): the generated field is under-resolved. Raise stepper.maxSteps.", dkStep * LengthM, st.MaxSteps));
            var settings = new StepperSettings
            {
                Method = st.Method, Tolerance = st.Tolerance, MaxNonlinearPhasePerStepRad = st.MaxNonlinearPhasePerStepRad, MaxAreaChangePerStep = st.MaxAreaChangePerStep,
                MinStepM = st.MinStepM, MaxSteps = st.MaxSteps, FixedSteps = st.FixedSteps,
                MaxStepM = st.FixedSteps > 0 ? Math.Min(st.MaxStepM, Math.Min(maxStep, LengthM / 20)) : Math.Min(Math.Min(st.MaxStepM, Math.Min(maxStep, LengthM / 20)), mismatchStep)
            };
            var stats = new StepStatistics();
            var outS = LengthM > 0 ? Steppers.Propagate(prob, state, settings, stats, ctx.Progress) : state;
            ctx.Record.Steps = stats; ctx.Record.BIntegralRad = stats.BIntegralRad;
            stats.Representation = (basis == null ? "1-D coupled waves" : basis.Describe()) + string.Format(CultureInfo.InvariantCulture, ", {0} fields x {1} samples", K, n);
            ctx.Record.Representation = stats.Representation;
            foreach (var s in stats.Notes) notes.Add(s);
            if (plasmaOn) ctx.Record.Values["peakElectronDensityM3"] = prob.PeakElectronDensityM3;
            // ---------------------------------------------------------------- results per field
            var fo = new Dictionary<string, PulseField>(StringComparer.OrdinalIgnoreCase);
            fieldsOut = fo;
            var outJonesOf = new Dictionary<string, JonesVector>();
            double eTot1 = 0;
            for (int k = 0; k < K; k++)
            {
                var f = fields[k];
                var a = new Complex[M * n]; Array.Copy(outS, k * M * n, a, 0, M * n);
                eTot1 += FieldEnergy(a, f.Grid, basis);
                TransverseProfile prof = null;
                if (basis != null) { basis.ToSpace(a, n); a = TransverseOps.Collapse(a, basis, f.Grid.OmegaAbsolute, Id, out prof); if (k != mainIdx) prof.Origin = Id; }
                var jv = OutputJones(f.Role, fields[mainIdx].Role, jIn);
                var ax = a.Select(z => z * jv.Ex).ToArray(); var ay = a.Select(z => z * jv.Ey).ToArray();
                fo[f.Name] = new PulseField(f.Grid, ax, ay, p.RepRateHz) { Profile = prof };
            }
            // the leftover (orthogonal) part of the main beam: linear propagation with its own index
            string outName = (Output ?? DefaultOutput()).ToLowerInvariant();
            if (Process == "shg" && (outName == "fundamental") && K == 3) outName = fields[0].Name;
            if (!fo.ContainsKey(outName)) throw new InvalidOperationException("crystal '" + Id + "': output \"" + outName + "\" is not a field (" + string.Join(", ", fo.Keys) + ")");
            var outP = fo[outName];
            if (leftover != null && leftover.Any(z => z != Complex.Zero))
            {
                string otherRole = fields[mainIdx].Role == "slow" ? "fast" : "slow";
                var dir = geo.Directions[waveOf[mainIdx]];
                var lf = new Complex[n];
                double kc = Crystal.Mode(gMain.CarrierOmega, dir, otherRole).N * gMain.CarrierOmega / C;
                for (int i = 0; i < n; i++)
                {
                    double w = gMain.OmegaAbsolute[i]; if (w <= 0) continue;
                    double k = Crystal.Mode(w, dir, otherRole).N * w / C;
                    lf[i] = leftover[i] * Complex.FromPolarCoordinates(1, (k - kc - (w - gMain.CarrierOmega) * vRefInv) * LengthM);
                }
                double ca = Math.Cos(PolarizationAxisRad), sa = Math.Sin(PolarizationAxisRad);
                var axisOther = otherRole == "slow" ? new JonesVector(ca, sa) : new JonesVector(-sa, ca);
                var leftP = new PulseField(gMain, lf.Select(z => z * axisOther.Ex).ToArray(), lf.Select(z => z * axisOther.Ey).ToArray(), p.RepRateHz);
                if (ReferenceEquals(outP.Grid, gMain))
                    outP = new PulseField(gMain, outP.Ax.Zip(leftP.Ax, (x, y) => x + y).ToArray(), outP.Ay.Zip(leftP.Ay, (x, y) => x + y).ToArray(), p.RepRateHz) { Profile = outP.Profile };
                else fo[fields[mainIdx].Name + "_unconverted"] = leftP;
                notes.Add("the main-beam component on the crystal's other axis was propagated linearly (no interaction)");
            }
            // ---------------------------------------------------------------- energy budget
            double eIn = p.TotalEnergyJ();
            double eOut = outP.TotalEnergyJ();
            foreach (var kv in auxEnergyIn) ctx.Energy("from " + kv.Key + " (aux)", -kv.Value);
            foreach (var kv in fo) if (kv.Key != outName) ctx.Energy("to " + kv.Key, kv.Value.TotalEnergyJ());
            double resid = eIn - eOut + auxEnergyIn.Values.Sum() - fo.Where(kv => kv.Key != outName).Sum(kv => kv.Value.TotalEnergyJ());
            ctx.Energy(Crystal.Absorption != null ? "absorption" : plasmaOn ? "ionisation and plasma absorption" : "numerical", resid);
            double totIn = eIn + auxEnergyIn.Values.Sum();
            if (Crystal.Absorption == null && !plasmaOn && resid > 1e-3 * totIn)
            {
                string msg = string.Format(CultureInfo.InvariantCulture, "crystal '{0}': {1:P2} of the energy reached the edge of the internal spectral window and was absorbed -- raise \"spectralMargin\" (now {2:G3})", Id, resid / totIn, SpectralMargin);
                notes.Add(msg);
                if (!ctx.Result.Warnings.Contains(msg)) ctx.Result.Warnings.Add(msg);
            }
            ctx.Record.Values["conversionEfficiency"] = eOut / Math.Max(1e-300, eIn + auxEnergyIn.Values.Sum());
            foreach (var kv in fo) ctx.Record.Values["energy_" + kv.Key + "_J"] = kv.Value.TotalEnergyJ();
            // photon bookkeeping (Manley-Rowe check), lossless case
            if (Crystal.Absorption == null && !plasmaOn && !SeedNoise)
            {
                // spectrally resolved photon numbers: sum |A(w)|^2 / (hbar w)
                double Ph(string nm, bool start)
                {
                    int k = Array.FindIndex(fields, f => f.Name == nm); if (k < 0) return 0; var f = fields[k];
                    if (start) return PhotonCount(f.Initial, f.Grid, basis);
                    var po = fo[nm]; return PhotonCount(po.Ax, po.Grid, null) + PhotonCount(po.Ay, po.Grid, null);
                }
                if (K == 3) ctx.Record.Values["manleyRoweResidual"] = ((Ph(fields[0].Name, false) - Ph(fields[0].Name, true)) - (Ph(fields[1].Name, false) - Ph(fields[1].Name, true))) / Math.Max(1e-300, Ph(fields[2].Name, true) + Ph(fields[0].Name, true) + Ph(fields[1].Name, true));
            }
            // ---------------------------------------------------------------- by-products and output grid
            if (crossed && ctx.Path != null && ctx.ByproductTiltXRad.TryGetValue(outName, out double tiltOut)) ctx.Path.TiltXRad = tiltOut;
            var rec = Record ?? new HashSet<string>(fo.Keys.Where(k => k != outName), StringComparer.OrdinalIgnoreCase);
            foreach (var kv in fo) if (kv.Key != outName && rec.Contains(kv.Key)) ctx.Byproduct(kv.Key, kv.Value);
            // own dispersion of the output field through the crystal (frame group delay = L / v_ref)
            {
                int ko = Array.FindIndex(fields, f => f.Name == outName); if (ko < 0) ko = mainIdx;
                var f = fields[ko]; var gq = f.Grid; int c = gq.CarrierIndex;
                double dwq = gq.DOmega, k1 = (f.Kz[c + 1] - f.Kz[c - 1]) / (2 * dwq), k2 = (f.Kz[c + 1] - 2 * f.Kz[c] + f.Kz[c - 1]) / (dwq * dwq);
                double k3 = (f.Kz[c + 2] - 2 * f.Kz[c + 1] + 2 * f.Kz[c - 1] - f.Kz[c - 2]) / (2 * dwq * dwq * dwq);
                ctx.Own = new DispersionPoint { GroupDelayS = vRefInv * LengthM, GddS2 = k2 * LengthM, TodS3 = k3 * LengthM, FramePhaseRad = f.Kz[c] * LengthM, FrameDelayS = vRefInv * LengthM };
                // a harmonic or sum carries the phases of what made it; an idler's depends on the pump's, which is not on this path
                if (ko != mainIdx)
                {
                    if (Process == "shg") ctx.PathPhaseFactor = 2;
                    else if (Process == "sfg") ctx.PathPhaseFactor = Aux.Any(a => a.Supplied != null) ? 2 : 1;
                    else ctx.PhaseLost = true;
                }
            }
            var downstream = (ctx.DownstreamGrid?.Invoke(outP) ?? outP.Grid).WithFrameOf(g0);   // a new carrier keeps its own centre (reach test)
            var final = GridResampler.Resample(outP, downstream, out double lostOut);
            if (lostOut > 1e-4) notes.Add(string.Format(CultureInfo.InvariantCulture, "{0:P3} of the output field's energy fell outside the downstream grid", lostOut));
            final.Profile = outP.Profile;
            // the energy the resampling dropped (outside the downstream window) is booked, so that the budget closes element by element
            ctx.Energy("grid boundary", eOut - final.TotalEnergyJ());
            return final;
        }

        private string DefaultOutput()
        {
            switch (Process)
            {
                case "shg": return "sh";
                case "sfg": return "sum";
                default: return Dfg ? "idler" : (MainRole ?? "signal");
            }
        }

        private static double PhotonCount(Complex[] a, FrequencyGrid g, ITransverseBasis basis)
        {
            int n = g.N; double s = 0;
            Complex[] b = a; if (basis != null) { b = (Complex[])a.Clone(); basis.ToSpace(b, n); }
            int M = basis?.M ?? 1;
            for (int m = 0; m < M; m++)
            {
                double wt = basis?.Weights[m] ?? 1.0;
                for (int i = 0; i < n; i++) { double w = g.OmegaAbsolute[i]; if (w <= 0) continue; var z = b[m * n + i]; s += wt * (z.Real * z.Real + z.Imaginary * z.Imaginary) / (Hbar * w); }
            }
            return s / n * g.DTime;
        }

        private static double FieldEnergy(Complex[] a, FrequencyGrid g, ITransverseBasis basis)
        {
            int n = g.N; double s = 0;
            if (basis == null) { for (int i = 0; i < n; i++) s += a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary; return s / n * g.DTime; }
            var b = (Complex[])a.Clone(); basis.ToSpace(b, n);
            for (int m = 0; m < basis.M; m++) { double w = basis.Weights[m]; for (int i = 0; i < n; i++) { var z = b[m * n + i]; s += w * (z.Real * z.Real + z.Imaginary * z.Imaginary); } }
            return s / n * g.DTime;
        }

        /// <summary>Dominant polarisation of the main beam (energy-weighted Jones vector).</summary>
        private static JonesVector MainJones(PulseField p)
        {
            double ex = 0, ey = 0; Complex cxy = Complex.Zero;
            for (int i = 0; i < p.Grid.N; i++) { ex += p.Ax[i].Magnitude * p.Ax[i].Magnitude; ey += p.Ay[i].Magnitude * p.Ay[i].Magnitude; cxy += p.Ax[i] * Complex.Conjugate(p.Ay[i]); }
            if (ex + ey == 0) return JonesVector.LinearX;
            // principal eigenvector of the coherency matrix [[ex, cxy],[cxy*, ey]]
            double tr = ex + ey, det = ex * ey - cxy.Magnitude * cxy.Magnitude, l = tr / 2 + Math.Sqrt(Math.Max(0, tr * tr / 4 - det));
            Complex vx, vy;
            if (cxy.Magnitude > 1e-30 * tr) { vx = cxy; vy = l - ex; } else if (ex >= ey) { vx = 1; vy = 0; } else { vx = 0; vy = 1; }
            return new JonesVector(vx, vy).Normalized();
        }

        private JonesVector OutputJones(string role, string mainRole, JonesVector jIn)
        {
            if (double.IsNaN(PolarizationAxisRad))
                return role == mainRole ? jIn : new JonesVector(-Complex.Conjugate(jIn.Ey), Complex.Conjugate(jIn.Ex));
            double ca = Math.Cos(PolarizationAxisRad), sa = Math.Sin(PolarizationAxisRad);
            return role == "slow" ? new JonesVector(ca, sa) : new JonesVector(-sa, ca);
        }
    }

    /// <summary>Compiles "type": "crystal" elements.</summary>
    public static class CrystalCompiler
    {
        public static void Compile(CompilerServices c, SystemElement e, CompiledElement ce)
        {
            var j = e.Json;
            double T = c.Num(e, "temperatureC", double.NaN);
            var cv = c.Find(e, "crystal")?.RawValue ?? j["crystal"] ?? throw new JsonException("crystal element needs \"crystal\" (a name like \"BBO\" or a user-crystal object)");
            CrystalModel crystal;
            if (cv.Kind == JsonKind.String)
            {
                string nm = cv.AsString();
                var userDef = c.System.Materials.Has(nm) ? c.System.Materials.GetObject(nm)?.GetObject("crystal") : null;
                crystal = userDef != null ? CrystalLibrary.FromJson(userDef, c.Registry, T, "materials." + nm + ".crystal") : CrystalLibrary.Get(nm, T);
            }
            else crystal = CrystalLibrary.FromJson(cv.AsObject(), c.Registry, T, "element " + e.Id + ".crystal");
            var el = new CrystalElement { Id = e.Id, Crystal = crystal };
            el.LengthM = c.Num(e, "lengthM", double.NaN);
            if (double.IsNaN(el.LengthM) || el.LengthM < 0) throw new JsonException("crystal needs lengthM");
            ce.LengthM = el.LengthM;
            var it = j.GetObject("interaction") ?? new JsonObject();
            string proc = it.GetString("process", j.GetString("process", "shg")).ToLowerInvariant();
            el.Dfg = proc == "dfg"; el.Process = el.Dfg ? "opa" : proc;
            if (el.Process != "shg" && el.Process != "sfg" && el.Process != "opa") throw new JsonException("interaction.process must be shg, sfg, opa or dfg");
            el.Type = it.GetString("type", it.Has("qpm") && !it["qpm"].IsNull && !(it["qpm"].Kind == JsonKind.Bool && !it["qpm"].AsBool()) ? "0" : "I");
            el.Roles = ThreeWave.RolesForType(el.Type);
            el.MainRole = j.GetString("mainRole", null)?.ToLowerInvariant();
            el.Output = j.GetString("output", null);
            if (j.Has("record")) el.Record = new HashSet<string>(j["record"].AsStringArray(), StringComparer.OrdinalIgnoreCase);
            el.DeffOverride = j.Has("deffPmPerV") ? c.Num(e, "deffPmPerV", 0) * 1e-12 : double.NaN;
            if (!double.IsNaN(el.DeffOverride)) { crystal.DeffOverrideMPerV = el.DeffOverride; crystal.Used.Remove("d"); }
            el.SeedNoise = j.GetBool("seedNoise", false);
            el.SpectralMargin = c.Num(e, "spectralMargin", 2.5);
            if (!(el.SpectralMargin >= 1.2)) throw new JsonException("crystal '" + e.Id + "': spectralMargin must be >= 1.2");
            el.NoiseSeed = j.GetInt("noiseSeed", 12345);
            bool Flag(string key) { var ov3 = c.Find(e, key); return ov3 != null ? ov3.RawValue.AsBool() : j.GetBool(key, true); }
            el.Chi3 = Flag("chi3") && c.Run.Physics.Nonlinear;
            el.FourWaveMixing = Flag("fourWaveMixing");
            el.N2 = j.Has("n2") ? c.Num(e, "n2", crystal.N2) : crystal.N2;
            var ionOv = c.Find(e, "ionization");
            JsonValue ionV = ionOv != null ? ionOv.RawValue : j.Has("ionization") ? j["ionization"] : null;   // element-level only: run-level physics.ionization is for bulk elements
            el.IonizationOn = c.Run.Physics.Nonlinear && ionV != null && !ionV.IsNull && (ionV.Kind == JsonKind.Object || (ionV.Kind == JsonKind.Bool && ionV.AsBool()));
            el.IonizationSpec = el.IonizationOn && ionV.Kind == JsonKind.Object ? ionV.AsObject() : null;
            if (el.IonizationOn)
            {
                var iq = SolidIonizationData.CatalogueQuantityOf(crystal.Name);
                if (iq == null && !(el.IonizationSpec?.Has("bandGapEv") ?? false)) throw new JsonException("crystal '" + e.Id + "': ionization needs band-gap data; '" + crystal.Name + "' has none in the catalogue (give ionization.bandGapEv, effectiveMass, neutralDensityM3)");
                if (iq != null && !(el.IonizationSpec?.Has("bandGapEv") ?? false)) c.Provenance.UseCatalogue("element:" + e.Id, "ionization", iq, crystal.Name, c.Notes);
            }
            el.SelfSteepening = c.Run.Physics.SelfSteepening;
            el.PolarizationAxisRad = j.Has("polarizationAxisDeg") ? c.Num(e, "polarizationAxisDeg", 0) * Math.PI / 180 : double.NaN;
            el.Transverse = TransverseSpec.FromJson(c.Find(e, "transverse")?.RawValue ?? (j.Has("transverse") ? j["transverse"] : c.Run.Physics.Transverse));
            el.Paraxial = el.Transverse.Paraxial;
            if (j.TryGet("overlap", out var ov) && !ov.IsNull)
            {
                if (ov.Kind == JsonKind.String) el.OverlapModel = ov.AsString().ToLowerInvariant();
                else
                {
                    var oo = ov.AsObject();
                    el.OverlapModel = oo.Has("areaM2") ? "area" : oo.GetString("model", "planeWave").ToLowerInvariant();
                    el.OverlapRadiusM = oo.GetDouble("radiusM", double.NaN);
                    el.OverlapAreaM2 = oo.GetDouble("areaM2", double.NaN);
                }
                if (el.OverlapModel != "gaussian" && el.OverlapModel != "planewave" && el.OverlapModel != "area") throw new JsonException("overlap must be \"gaussian\", \"planeWave\" or {\"areaM2\": ...}");
            }
            var auxArr = c.Find(e, "aux")?.RawValue?.AsArray() ?? j.GetArray("aux") ?? new JsonArray();
            foreach (var a in auxArr) el.Aux.Add(AuxBeamSpec.FromJson(a.AsObject(), c.System.BaseDirectory ?? c.Run.BaseDirectory, "element " + e.Id + ".aux"));
            // a fed port with no link can hold a virtual beam ("inputs": {"<role>": {pulse...}}): it keeps its own carrier, and enters along the lab axis
            var virtualIn = j.GetObject("inputs");
            var virtualRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in el.Aux.Where(x => x.FromPort))
            {
                a.Pulse = c.Run.Pulse; a.NominalOmega = c.FedCarrier(e.Id, a.Role);
                var vo = virtualIn?.GetObject(a.Role);
                if (vo == null || vo.GetBool("virtual", false) || !double.IsNaN(a.NominalOmega)) continue;
                var spec = AuxBeamSpec.FromJson(vo, c.System.BaseDirectory ?? c.Run.BaseDirectory, "element " + e.Id + ".inputs." + a.Role);
                spec.Role = a.Role;
                ce.VirtualInputs[a.Role] = new VirtualInput { Spec = spec, PhaseRad = vo.GetDouble("phaseRad", 0), CoherentWith = vo.GetString("coherentWith"), OwnCarrier = true };
                if (spec.Pulse != null) a.Pulse = spec.Pulse;
                a.DelayAuto = spec.DelayAuto; // "auto": centred on the main beam in the crystal, whatever the paths' delays
                a.NominalOmega = spec.CenterOmega();
                virtualRoles.Add(a.Role);
            }
            // the arms' tilts give the angle between the beams, unless the interaction states it
            el.MainTiltXRad = el.FedTiltXRad = c.TiltXRad;
            var fedBeam = el.Aux.FirstOrDefault(x => x.FromPort);
            if (fedBeam != null && virtualRoles.Contains(fedBeam.Role)) el.FedTiltXRad = 0;
            else if (fedBeam != null && !double.IsNaN(c.FedTiltX(e.Id, fedBeam.Role))) el.FedTiltXRad = c.FedTiltX(e.Id, fedBeam.Role);
            // polarisations
            var pol = it.GetObject("polarizations");
            // beam
            ce.TrackingIndex = CrystalModel.Idx(crystal.Nx, c.Omega0);
            // faces and their ghost: one isotropic index; the crystal's absorption attenuates the ghost's two extra passes (and gives the faces k)
            ce.InsideMaterial = new Material { Name = crystal.Name + " (x index)", Index = crystal.Nx, Attenuation = crystal.Absorption };
            var tracked = j.Has("beam") ? null : c.TrackedBeam(ce.TrackingIndex);
            if (tracked != null) { el.Beam = tracked; el.BeamFromTracking = true; el.TrackedIndex = ce.TrackingIndex; ce.Notes.Add("beam: the tracked Gaussian beam (" + tracked.Description + ")"); }
            var bspec = j.Has("beam") ? ModelSpec.FromJson(j["beam"], ModelSource.SystemData, "element " + e.Id + ".beam") : tracked == null && c.InputBeam != null ? ModelSpec.FromJson(c.InputBeam, ModelSource.SystemData, "inputBeam") : null;
            if (bspec != null && Lasers.CellModeBeam.Is(bspec.Json)) bspec = ModelSpec.WithGaussianBeamDefaults(bspec, c.Omega0, null, () => c.InputPeakPowerW);
            if (bspec != null)
            {
                if (bspec.Kind == "gaussian")
                {
                    // the defaults go on a copy: the system's JSON is left as written, so a second run of the same description (another
                    // carrier, another back-end) is parsed the same way (as ModelSpec.WithGaussianBeamDefaults for the other elements)
                    var copy = new JsonObject(); foreach (var kv in bspec.Json) copy.Set(kv.Key, kv.Value);
                    bspec = new ModelSpec(bspec.Kind, copy, bspec.Source, bspec.Origin);
                }
                if (bspec.Kind == "gaussian" && !bspec.Json.Has("wavelengthM") && !bspec.Json.Has("zRayleighM")) { bspec.Json.Set("wavelengthM", 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / c.Omega0); el.BeamOmegaAssumed = c.Omega0; }
                if (bspec.Kind == "gaussian" && !bspec.Json.Has("n") && !bspec.Json.Has("zRayleighM") && !bspec.Json.Has("zRayleighXM"))
                {
                    el.BeamIndexAssumed = CrystalModel.Idx(crystal.Nx, c.Omega0);
                    bspec.Json.Set("n", el.BeamIndexAssumed);
                }
                el.Beam = c.Registry.Create<IBeamModel>("beam", bspec);
            }
            // QPM
            if (it.TryGet("qpm", out var qv) && !qv.IsNull)
            {
                el.Qpm = qv.Kind != JsonKind.Bool || qv.AsBool();
                if (qv.Kind == JsonKind.Object)
                {
                    var qo = qv.AsObject();
                    el.QpmPeriodM = qo.GetDouble("periodM", double.NaN);
                    el.QpmModel = qo.GetString("model", "averaged").ToLowerInvariant();
                    if (el.QpmModel != "averaged" && el.QpmModel != "domains") throw new JsonException("qpm.model must be \"averaged\" or \"domains\"");
                    el.QpmPhaseRad = qo.GetDouble("phaseDeg", 0) * Math.PI / 180;
                    if (qo.Has("periodExpr"))
                    {
                        var ex = CompiledExpression.Compile(qo.GetString("periodExpr"), new[] { "z" }, new Dictionary<string, double> { { "L", el.LengthM } });
                        el.QpmPeriodOfZ = z => ex.Evaluate(new Dictionary<string, double[]> { { "z", new[] { z } } }, 1)[0];
                    }
                }
            }
            // nominal wavelengths for the cut
            double wMain = c.Omega0;
            double wAuxN = el.Aux.Count > 0 ? el.Aux[0].CenterOmega() : double.NaN;
            var req = new JsonObject().Set("crystal", "x").Set("process", el.Dfg ? "dfg" : el.Process).Set("type", el.Type).Set("lengthM", el.LengthM);
            var wl = new JsonObject();
            double C0 = PhysicalConstants.SpeedOfLightMPerS;
            string mr = el.MainRole;
            if (mr == null && el.Process == "opa")
            {
                // infer the main beam from the aux roles: aux pump -> main signal (or idler if a signal is also given); otherwise main pump
                bool hasPump = el.Aux.Any(a => a.Role == "pump"), hasSig = el.Aux.Any(a => a.Role == "signal");
                mr = hasPump ? (hasSig ? "idler" : "signal") : "pump";
                el.MainRole = mr;
            }
            mr = mr ?? "signal";
            if (el.Process == "opa")
            {
                bool needPump = mr != "pump";
                if (needPump && !el.Aux.Any(a => a.Role == "pump")) throw new JsonException("crystal '" + e.Id + "': " + (el.Dfg ? "dfg" : "opa") + " with the " + mr + " as main beam needs an aux beam with role \"pump\"");
                if (!needPump && !el.Aux.Any(a => a.Role == "signal" || a.Role == "idler")) throw new JsonException("crystal '" + e.Id + "': with the pump as main beam an aux beam with role \"signal\" (or \"idler\") is needed");
            }
            else if (el.Process == "sfg" && el.Aux.Count == 0) throw new JsonException("crystal '" + e.Id + "': sfg needs an aux beam");
            switch (el.Process)
            {
                case "shg": wl.Set("fundamental", 2 * Math.PI * C0 / wMain); break;
                case "sfg": wl.Set("a", 2 * Math.PI * C0 / wMain).Set("b", 2 * Math.PI * C0 / wAuxN); break;
                default:
                    if (mr == "signal") wl.Set("signal", 2 * Math.PI * C0 / wMain).Set("pump", 2 * Math.PI * C0 / el.Aux.First(a => a.Role == "pump").CenterOmega());
                    else if (mr == "idler") wl.Set("idler", 2 * Math.PI * C0 / wMain).Set("pump", 2 * Math.PI * C0 / el.Aux.First(a => a.Role == "pump").CenterOmega());
                    else { wl.Set("pump", 2 * Math.PI * C0 / wMain); var sAux = el.Aux.FirstOrDefault(a => a.Role == "signal"); if (sAux != null) wl.Set("signal", 2 * Math.PI * C0 / sAux.CenterOmega()); else wl.Set("idler", 2 * Math.PI * C0 / el.Aux.First(a => a.Role == "idler").CenterOmega()); }
                    break;
            }
            req.Set("wavelengthsM", wl);
            if (pol != null) req.Set("polarizations", pol);
            if (el.Qpm) req.Set("qpm", double.IsNaN(el.QpmPeriodM) ? (JsonValue)true : new JsonObject().Set("periodM", el.QpmPeriodM));
            if (it.Has("plane")) req.Set("plane", it.GetString("plane"));
            if (it.TryGet("noncollinearDeg", out var nc)) req.Set("noncollinearDeg", nc);
            el.ExternalRad = it.GetDouble("externalAngleDeg", 0) * Math.PI / 180;
            if (el.ExternalRad == 0 && nc == null && el.Process == "sfg") { el.ExternalRad = el.MainTiltXRad - el.FedTiltXRad; el.AngleFromArms = el.ExternalRad != 0; }
            if (el.ExternalRad == 0 && nc == null && el.Process == "opa" && el.MainTiltXRad != el.FedTiltXRad)
            {
                // the face is normal to the signal's arm, so the angle is the pump's tilt from it: E = tilt(pump) - tilt(signal)
                string fedRole = fedBeam?.Role;
                if (!((mr == "signal" && fedRole == "pump") || (mr == "pump" && fedRole == "signal")))
                    throw new JsonException("crystal '" + e.Id + "': the angle from the arms needs the signal and the pump as the two inputs (main " + mr + ", fed " + (fedRole ?? "none") +
                        "); call the seeded wave \"signal\", or state interaction.noncollinearDeg or externalAngleDeg");
                el.ExternalRad = mr == "pump" ? el.MainTiltXRad - el.FedTiltXRad : el.FedTiltXRad - el.MainTiltXRad;
                el.AngleFromArms = true;
            }
            if (el.ExternalRad != 0) req.Set("externalAngleDeg", el.ExternalRad * 180 / Math.PI);
            var cut = j["cut"];
            bool autoCut = cut == null || (cut.Kind == JsonKind.String && cut.AsString().Equals("auto", StringComparison.OrdinalIgnoreCase));
            if (!autoCut)
            {
                var co = cut.AsObject();
                if (co.Has("thetaDeg")) req.Set("thetaDeg", co.GetDouble("thetaDeg", 90));
                if (co.Has("phiDeg")) req.Set("phiDeg", co.GetDouble("phiDeg", 0));
            }
            else if (el.Qpm) { req.Set("thetaDeg", 90).Set("phiDeg", 0); }
            // solve with the actual crystal object
            var sol = SolveWith(crystal, req, c.Registry);
            var best = sol.GetObject("best");
            if (best == null)
            {
                if (autoCut) throw new JsonException("crystal '" + e.Id + "': cut \"auto\" found no phase matching for " + crystal.Name + " (" + el.Process + " type " + el.Type + ") at the nominal wavelengths");
                // fixed angles that are not phase matched: still fine (just mismatched)
                var co = cut.AsObject();
                el.ThetaRad = co.GetDouble("thetaDeg", 90) * Math.PI / 180; el.PhiRad = co.GetDouble("phiDeg", 0) * Math.PI / 180;
                el.Plane = it.GetString("plane", crystal.IsUniaxial ? "uniaxial" : "XZ");
                el.NoncollinearRad = nc != null && nc.Kind == JsonKind.Number ? nc.AsDouble() * Math.PI / 180 : 0;
            }
            else
            {
                el.ThetaRad = best.GetDouble("thetaDeg", 90) * Math.PI / 180; el.PhiRad = best.GetDouble("phiDeg", 0) * Math.PI / 180;
                el.Plane = best.GetString("plane", "uniaxial");
                el.NoncollinearRad = best.GetDouble("noncollinearDeg", 0) * Math.PI / 180;
                el.Roles = best["roles"].AsStringArray();
                if (el.Qpm && double.IsNaN(el.QpmPeriodM)) el.QpmPeriodM = best.GetDouble("qpmPeriodM", double.NaN);
                if (!autoCut)
                {
                    var co = cut.AsObject();
                    if (co.Has("thetaDeg")) el.ThetaRad = co.GetDouble("thetaDeg", 90) * Math.PI / 180;
                    if (co.Has("phiDeg")) el.PhiRad = co.GetDouble("phiDeg", 0) * Math.PI / 180;
                }
            }
            // the detune moves the tuning angle: theta, or phi in the XY plane of a biaxial crystal (as phaseMatchingCurve does)
            double detuneRad = (!autoCut && cut.AsObject().Has("detuneDeg") ? cut.AsObject().GetDouble("detuneDeg", 0) : 0) * Math.PI / 180
                + (autoCut && j.Has("detuneDeg") ? j.GetDouble("detuneDeg", 0) : 0) * Math.PI / 180;
            if (el.Plane == "XY") el.PhiRad += detuneRad; else el.ThetaRad += detuneRad;
            // output carrier (compile-time tracking)
            string outName = (el.Output ?? (el.Process == "shg" ? "sh" : el.Process == "sfg" ? "sum" : el.Dfg ? "idler" : mr)).ToLowerInvariant();
            double wOut = wMain;
            if (el.Process == "shg" && outName == "sh") wOut = 2 * wMain;
            else if (el.Process == "sfg" && outName == "sum") wOut = wMain + wAuxN;
            else if (el.Process == "sfg" && outName == "b") wOut = wAuxN;
            else if (el.Process == "opa")
            {
                double wp = mr == "pump" ? wMain : el.Aux.First(a => a.Role == "pump").CenterOmega();
                double ws = mr == "signal" ? wMain : mr == "idler" ? wp - wMain : (el.Aux.FirstOrDefault(a => a.Role == "signal")?.CenterOmega() ?? wp - el.Aux.First(a => a.Role == "idler").CenterOmega());
                wOut = outName == "pump" ? wp : outName == "signal" ? ws : wp - ws;
                el.PortOmega["pump"] = wp; el.PortOmega["signal"] = ws; el.PortOmega["idler"] = wp - ws;
            }
            el.OutputOmega0 = Math.Abs(wOut - wMain) > 1e-6 * wMain ? wOut : double.NaN;
            el.PortOmega["out"] = wOut;
            if (el.Process == "shg") { el.PortOmega["fundamental"] = wMain; el.PortOmega["sh"] = 2 * wMain; }
            else if (el.Process == "sfg") { el.PortOmega["a"] = wMain; el.PortOmega["b"] = wAuxN; el.PortOmega["sum"] = wMain + wAuxN; }
            el.NominalOmegaMain = wMain;
            if (el.Crossed)
            {
                // each output port's lab tilt at the nominal carriers, so that elements linked to it see their arm's direction
                el.Carriers(wMain, out double n1, out double n2, out var nm, out var mn, out _, out int rw);
                var tilts = el.LabTilts(el.Geometry(rw).At(n1, n2), nm, mn);
                foreach (var kv in tilts) el.PortTiltXRad[kv.Key] = kv.Value;
                if (tilts.TryGetValue(outName, out double tOut)) el.PortTiltXRad["out"] = tOut;
            }
            ce.Active = el;
            c.Provenance.Record("element:" + e.Id, "crystal", crystal.Describe() + "; " + crystal.References, ModelSource.MaterialDefault, "crystal library");
            foreach (var q in crystal.Used.Values) c.Provenance.UseCatalogue("element:" + e.Id, q.Name, q, crystal.Name, c.Notes);
            c.Provenance.Record("element:" + e.Id, "cut", string.Format(CultureInfo.InvariantCulture, "theta {0:F4} deg, phi {1:F3} deg{2}, roles {3}", el.ThetaRad * 180 / Math.PI, el.PhiRad * 180 / Math.PI,
                el.NoncollinearRad != 0 ? string.Format(CultureInfo.InvariantCulture, ", non-collinear {0:F3} deg", el.NoncollinearRad * 180 / Math.PI) : "", string.Join("/", el.Roles)),
                autoCut ? ModelSource.EngineDefault : ModelSource.SystemData, autoCut ? "phase matched at the nominal wavelengths (cut \"auto\")" : "system file");
            foreach (var a in el.Aux) c.Provenance.Record("element:" + e.Id, "aux " + a.Role, a.Describe(), ModelSource.SystemData, "system file");
            foreach (var nt in crystal.Notes) ce.Notes.Add(nt);
            if (!double.IsNaN(crystal.ValidMaxUm))
            {
                foreach (var wv in new[] { wMain, wOut, wAuxN }.Where(w => !double.IsNaN(w)))
                {
                    double lu = 2 * Math.PI * C0 / wv * 1e6;
                    if (lu < crystal.ValidMinUm || lu > crystal.ValidMaxUm) ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1:G4} um is outside the Sellmeier range {2:G3}-{3:G3} um (extrapolated)", crystal.Name, lu, crystal.ValidMinUm, crystal.ValidMaxUm));
                }
            }
        }

        private static JsonObject SolveWith(CrystalModel crystal, JsonObject req, ModelRegistry reg) => PhaseMatchCalculator.Solve(req, reg, crystal);
    }
}
