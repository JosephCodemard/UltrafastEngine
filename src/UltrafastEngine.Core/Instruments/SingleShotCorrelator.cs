// SingleShotCorrelator.cs -- the single-shot (time-to-space) cross-correlator: instrument "singleShotCorrelator".
//
// What it does: two beams cross at an angle in a nonlinear crystal, the pulse under test (PT) and a clean sampling pulse (by default its
// own second harmonic, or the pulse itself for an autocorrelator). The sum-frequency (or second-harmonic) signal at position x across
// the overlap is generated where the two pulse envelopes meet, i.e. it measures the correlation S(tau) = integral I_PT(t) I_S(t - tau) dt
// at the delay tau(x) = tau0 + x * (n_T sin a + n_S sin b) / c, so a camera or a position axis reads a delay trace in one shot
// (Ma et al., High Power Laser Sci. Eng. 6, e61 (2018), eqs. (1) and (2)). The instrument reports
//   - the delay window T = W * slope, slope = (n_T sin a + n_S sin b) / c, and the geometric resolution dtau = L / c |n_T cos a - n_S cos b|
//     (a, b: the angles of the two inputs to the signal direction, fixed by transverse momentum conservation of the phase indices n; with
//     "delayIndex": "group" (default) the group index of the crystal enters the resolution through dk_z/d omega, see SingleShotGeometry.Solve),
//   - the trace on the position axis x_m and on the delay axis delay_s, as a camera of "points" pixels of width W / points would record it.
// Model: the correlation is that of the temporal intensities at the instrument's location (a flat-top overlap of width W, uniform
// across the beam), convolved with a rectangle of width dtau (each position collects light from all depths of the crystal, whose
// delay spans dtau) and averaged over the pixel. The two beams are NOT propagated through the crystal on a spatial grid: the
// conversion efficiency, depletion, walk-off and the beam profile across the overlap are not simulated. Area conservation: the integral of the raw signal over delay equals
// (integral I_PT dt) (integral I_S dt) when the delay window contains the whole correlation ("windowCoverage" = 1).
//
// "beamProfile" / "samplingBeamProfile" (SingleShotProfile.cs) replace the flat top over W x H: a factor on the trace (analytic) or rows
// in y per column (propagated). "phaseMatchingType" takes the mode indices of the crystal (ThreeWave) instead of the ordinary one.
//
// "model": "propagated" replaces this trace by the crossed beams propagated through the crystal with the chi(2) stepper
// (SingleShotPropagation.cs): conversion efficiency, depletion and the walk along the depth come out of the propagation; the outputs add
// signal_energy_j (per pixel) and signalEnergyJ, conversionEfficiency, steps (signal_raw is then left out).
//
// Detection effects of both models (WP S2, SingleShotDetection.cs): "faceReflections" (ghost pre- and post-pulses of delay 2 n_g L /
// (c cos a) and intensity R^2; "ghostOrders" for higher orders, "extraGhosts" for other surfaces), "stripeWidthM" (a neutral-density
// stripe on the camera), "airScatterFraction" (an even floor of that fraction of the signal energy), "scatterKernel" (scattered light that
// follows the signal; a measured shape: "scatterTable"), a measured "ghostTable" in place of the computed ghosts, and "fibreCount" (a fibre array in place of the camera: fibre_* outputs; "fibreCouplingEfficiency", "fibreCrossTalk").
//
// Main classes and signatures:
//   SingleShotGeometry.Solve(nT, nS, ngT, ngS, omegaT, omegaS, crossingInsideRad)   (a, b, slope, resolution per length)
//   SingleShotCorrelator : IInstrument                                                          (Measure)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Crystals;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Instruments
{
    /// <summary>Geometry of two beams crossing inside a crystal and a signal leaving where their transverse momenta cancel.</summary>
    public struct SingleShotGeometry
    {
        public double AngleTRad, AngleSRad;            // a, b: angles of the PT and sampling beams to the signal direction
        public double SlopeSPerM;                      // d tau / d x: (n_T sin a + n_S sin b) / c with the delay indices
        public double ResolutionSPerM;                 // d tau / d z across the crystal: |n_T cos a - n_S cos b| / c

        /// <param name="nT">Phase index at the PT frequency.</param><param name="nS">Phase index at the sampling frequency.</param>
        /// <param name="ngT">Group index at the PT frequency (set equal to nT for the form of Ma et al.'s eq. (2)).</param>
        /// <param name="ngS">The same for the sampling pulse.</param>
        /// <param name="crossingInsideRad">Full angle between the two beams inside the crystal.</param>
        /// <remarks>
        /// The beams enter from air at fixed angles through a face perpendicular to the signal. Each frequency keeps its tangential wave
        /// number k_x = omega sin(phi) / c, so an envelope arrives at x at t = x dk_x/d omega = x n sin(a) / c: the PHASE index enters the
        /// slope (eq. (1) exactly). Along the depth z the arrival time is z dk_z/d omega with k_z = sqrt(n^2 omega^2 / c^2 - k_x^2), which gives
        /// (n_g - n sin^2 a) / (c cos a); for n_g = n this is n cos a / c, the form of eq. (2). The difference between the two beams is the
        /// resolution.
        /// </remarks>
        public static SingleShotGeometry Solve(double nT, double nS, double ngT, double ngS, double omegaT, double omegaS, double crossingInsideRad)
        {
            // k_T + k_S = k_signal: the transverse parts cancel about the signal axis, k_T sin a = k_S sin b, a + b = crossing angle
            double kT = nT * omegaT, kS = nS * omegaS;       // c cancels
            double a = Math.Atan2(kS * Math.Sin(crossingInsideRad), kT + kS * Math.Cos(crossingInsideRad));
            double b = crossingInsideRad - a;
            double c = PhysicalConstants.SpeedOfLightMPerS;
            double dzT = (ngT - nT * Math.Sin(a) * Math.Sin(a)) / Math.Cos(a), dzS = (ngS - nS * Math.Sin(b) * Math.Sin(b)) / Math.Cos(b);
            return new SingleShotGeometry
            {
                AngleTRad = a, AngleSRad = b,
                SlopeSPerM = (nT * Math.Sin(a) + nS * Math.Sin(b)) / c,
                ResolutionSPerM = Math.Abs(dzT - dzS) / c
            };
        }
    }

    public sealed class SingleShotCorrelator : IInstrument
    {
        public string Kind => "singleShotCorrelator";

        private static double Index(Models.IRefractiveIndex n, double omega) { var o = new double[1]; n.Evaluate(new[] { omega }, o); return o[0]; }
        private static double GroupIndex(Models.IRefractiveIndex n, double omega)
        {
            double h = omega * 1e-4; var w = new[] { omega - 2 * h, omega - h, omega, omega + h, omega + 2 * h }; var v = new double[5];
            n.Evaluate(w, v);
            return v[2] + omega * (v[0] - 8 * v[1] + 8 * v[3] - v[4]) / (12 * h);
        }

        /// <summary>The index of one mode of the crystal along a fixed direction, as a function of the frequency.</summary>
        private static Models.IRefractiveIndex ModeIndex(CrystalModel crystal, Vec3 direction, string role) => new FixedMode { Crystal = crystal, Direction = direction, Role = role };

        private sealed class FixedMode : Models.IRefractiveIndex
        {
            public CrystalModel Crystal; public Vec3 Direction; public string Role;
            public string Description => Crystal.Name + " " + Role + " mode at a fixed direction";
            public void Evaluate(double[] omega, double[] n)
            {
                for (int i = 0; i < omega.Length; i++) n[i] = Crystal.Mode(omega[i], Direction, Role).N;
            }
        }

        /// <summary>The sum-frequency geometry of the two inputs for a phase-matching type: the cut given by thetaDeg / phiDeg, else the
        /// phase-matching angle at the carriers (the phase-matching calculator). The sum wave is on the axis, the PT is wave "a".</summary>
        private static ThreeWave PhaseMatched(CrystalModel crystal, string type, double omegaT, double omegaS, bool external, double angleRad, JsonObject s)
        {
            double c = PhysicalConstants.SpeedOfLightMPerS;
            var req = new JsonObject().Set("process", "sfg").Set("type", type)
                .Set("wavelengthsM", new JsonObject().Set("a", 2 * Math.PI * c / omegaT).Set("b", 2 * Math.PI * c / omegaS))
                .Set(external ? "externalAngleDeg" : "noncollinearDeg", angleRad * 180 / Math.PI);
            if (s.Has("thetaDeg")) req.Set("thetaDeg", s.GetDouble("thetaDeg", 0));
            if (s.Has("phiDeg")) req.Set("phiDeg", s.GetDouble("phiDeg", 0));
            var best = PhaseMatchCalculator.Solve(req, null, crystal).GetObject("best");
            if (best == null) throw new InvalidOperationException("singleShotCorrelator: " + crystal.Name + " has no type " + type + " phase matching for these wavelengths and this crossing angle: give thetaDeg (and phiDeg), another type or another crystal.");
            return new ThreeWave
            {
                Crystal = crystal, Process = "sfg", Roles = ThreeWave.RolesForType(type), ReferenceWave = omegaT <= omegaS ? 1 : 2,
                ThetaRad = best.GetDouble("thetaDeg", 90) * Math.PI / 180, PhiRad = best.GetDouble("phiDeg", 0) * Math.PI / 180,
                TuningAngle = best.GetString("plane", "") == "XY" ? "phi" : "theta",
                NoncollinearRad = external ? 0 : angleRad, ExternalRad = external ? angleRad : 0
            };
        }

        public void Measure(InstrumentContext ctx, InstrumentOutput o)
        {
            var p = ctx.Pulse; var s = ctx.Spec; var g = p.Grid; int n = g.N;
            Tools.NoteCollapsedField(p, o);
            double dt = g.DTime;
            string sampKind = s.GetString("samplingPulse", "secondHarmonic");
            if (sampKind != "secondHarmonic" && sampKind != "fundamental") throw new InvalidOperationException("singleShotCorrelator: samplingPulse is \"secondHarmonic\" or \"fundamental\".");
            double omegaT = g.CarrierOmega, omegaS = sampKind == "secondHarmonic" ? 2 * omegaT : omegaT;

            // ---- indices
            double nT, nS, ngT, ngS; string how;
            bool phaseDelay = s.GetString("delayIndex", "group") == "phase";
            if (s.Has("indexPt") || s.Has("indexSampling"))
            {
                nT = s.GetDouble("indexPt", s.GetDouble("indexSampling", 1)); nS = s.GetDouble("indexSampling", nT);
                ngT = s.GetDouble("groupIndexPt", nT); ngS = s.GetDouble("groupIndexSampling", nS); how = "given indices";
            }
            else
            {
                var cr = CrystalLibrary.Get(s.GetString("crystal", "BBO"));
                nT = Index(cr.Nx, omegaT); nS = Index(cr.Nx, omegaS); ngT = GroupIndex(cr.Nx, omegaT); ngS = GroupIndex(cr.Nx, omegaS);
                how = cr.Name + " (ordinary / x index)";
            }
            string pmType = s.GetString("phaseMatchingType", "none");
            if (pmType != "none" && pmType != "I" && pmType != "II" && pmType != "IIb") throw new InvalidOperationException("singleShotCorrelator: phaseMatchingType is \"none\", \"I\", \"II\" or \"IIb\".");
            if (pmType == "none" && (s.Has("thetaDeg") || s.Has("phiDeg"))) o.Notes.Add("thetaDeg and phiDeg apply with phaseMatchingType only");

            // ---- crossing angle
            double crossIn = 0, externalRad = 0;
            bool external = s.Has("externalCrossingAngleDeg");
            if (external)
            {
                // the face is perpendicular to the signal: omega_T sin(phi_T) = omega_S sin(phi_S) (tangential continuity of the sum frequency)
                // with phi_T + phi_S the external angle; the beams then refract with Snell's law at that face
                externalRad = s.GetDouble("externalCrossingAngleDeg", 0) * Math.PI / 180;
                double rr = omegaS / omegaT;
                double phiT = Math.Atan2(rr * Math.Sin(externalRad), 1 + rr * Math.Cos(externalRad)), phiS = externalRad - phiT;
                crossIn = Math.Asin(Math.Sin(phiT) / nT) + Math.Asin(Math.Sin(phiS) / nS);
            }
            else if (s.Has("crossingAngleDeg")) crossIn = s.GetDouble("crossingAngleDeg", 0) * Math.PI / 180;
            else throw new InvalidOperationException("singleShotCorrelator needs crossingAngleDeg (inside the crystal) or externalCrossingAngleDeg.");
            if (!(crossIn > 0) || crossIn >= Math.PI) throw new InvalidOperationException("singleShotCorrelator: the crossing angle must be between 0 and 180 degrees.");

            // ---- extraordinary indices of a phase-matching type: the mode indices with the directions fixed at the carriers
            ThreeWave tw = null; ThreeWave.Geometry pm = null; CrystalModel pmCrystal = null; int iPt = 0;
            if (pmType != "none")
            {
                if (s.Has("indexPt") || s.Has("indexSampling")) throw new InvalidOperationException("singleShotCorrelator: phaseMatchingType takes the indices from the crystal: remove indexPt / indexSampling, or set phaseMatchingType to \"none\".");
                pmCrystal = CrystalLibrary.Get(s.GetString("crystal", "BBO"));
                tw = PhaseMatched(pmCrystal, pmType, omegaT, omegaS, external, external ? externalRad : crossIn, s);
                iPt = tw.ReferenceWave - 1;
                pm = tw.At(Math.Min(omegaT, omegaS), Math.Max(omegaT, omegaS));
                nT = pm.N[iPt]; nS = pm.N[1 - iPt];
                ngT = GroupIndex(ModeIndex(pmCrystal, pm.Directions[iPt], tw.Roles[iPt]), omegaT);
                ngS = GroupIndex(ModeIndex(pmCrystal, pm.Directions[1 - iPt], tw.Roles[1 - iPt]), omegaS);
                crossIn = Math.Abs(pm.AngleToRefRad[iPt]) + Math.Abs(pm.AngleToRefRad[1 - iPt]);
                how = pmCrystal.Name + " (type " + pmType + " modes at theta " + (tw.ThetaRad * 180 / Math.PI).ToString("G4", CultureInfo.InvariantCulture) + " deg)";
            }
            double ngT0 = ngT, ngS0 = ngS;   // the dispersion of the propagated model (delayIndex only changes the analytic resolution)
            if (phaseDelay) { ngT = nT; ngS = nS; }

            var geo = SingleShotGeometry.Solve(nT, nS, ngT, ngS, omegaT, omegaS, crossIn);
            double W = s.GetDouble("beamWidthM", double.NaN);
            if (!(W > 0)) throw new InvalidOperationException("singleShotCorrelator needs beamWidthM (the width of the beam overlap, perpendicular to the signal).");
            double L = s.GetDouble("crystalLengthM", 0);
            int points = s.GetInt("points", 256);
            double tau0 = s.GetDouble("delayOffsetS", 0);
            double window = W * geo.SlopeSPerM, resGeo = L * geo.ResolutionSPerM;
            double pixel = W / points, pixDelay = pixel * geo.SlopeSPerM;

            // ---- temporal intensities of the pulse under test and of the sampling pulse
            var ax = p.TemporalAx(); var ay = p.TemporalAy();
            var gx = ctx.GatePulse != null ? ctx.GatePulse.TemporalAx() : ax; var gy = ctx.GatePulse != null ? ctx.GatePulse.TemporalAy() : ay;
            // face reflections (WP S2) and further ghosts: delayed copies of the pulse under test and of the sampling pulse (SingleShotDetection)
            bool ghosts = s.GetBool("faceReflections", false);
            var ghostsT = new List<(double DelayS, double Amplitude)>(); var ghostsS = new List<(double DelayS, double Amplitude)>();
            double ghostAmpT = 0, ghostAmpS = 0, ghostDelayT = 0, ghostDelayS = 0;
            int ghostOrders = s.GetInt("ghostOrders", 1);
            if (ghostOrders < 1) throw new InvalidOperationException("singleShotCorrelator: ghostOrders must be 1 or more.");
            // a measured ghost table replaces the computed face ghosts and the extra ghosts
            List<(string Beam, double DelayS, double Intensity)> table = null;
            if (s.Has("ghostTable"))
            {
                var clash = new[] { "faceReflections", "faceReflectancePt", "faceReflectanceSampling", "ghostDelayPtS", "ghostDelaySamplingS", "ghostOrders", "extraGhosts" }.Where(s.Has).ToArray();
                if (clash.Length > 0) throw new InvalidOperationException("singleShotCorrelator: ghostTable replaces " + string.Join(", ", clash) + ": remove " + (clash.Length > 1 ? "them" : "it") + " or the table.");
                table = SingleShotDetection.GhostsFromTable(s["ghostTable"], ctx.BaseDirectory);
                foreach (var row in table)
                {
                    if (row.DelayS > 0.5 * n * dt) throw new InvalidOperationException("singleShotCorrelator: the ghostTable delay " + row.DelayS.ToString("G4", CultureInfo.InvariantCulture)
                        + " s lies beyond half the time window: set grid.windowS to at least " + (2 * row.DelayS).ToString("G4", CultureInfo.InvariantCulture) + " s.");
                    (row.Beam == "pt" ? ghostsT : ghostsS).Add((row.DelayS, Math.Sqrt(row.Intensity)));
                }
            }
            if (ghosts)
            {
                ghostAmpT = s.GetDouble("faceReflectancePt", SingleShotDetection.FresnelReflectance(nT));
                ghostAmpS = s.GetDouble("faceReflectanceSampling", SingleShotDetection.FresnelReflectance(nS));
                if (ghostAmpT < 0 || ghostAmpT >= 1 || ghostAmpS < 0 || ghostAmpS >= 1) throw new InvalidOperationException("singleShotCorrelator: faceReflectancePt / faceReflectanceSampling must be in [0, 1).");
                ghostDelayT = s.GetDouble("ghostDelayPtS", 2 * ngT0 * L / (PhysicalConstants.SpeedOfLightMPerS * Math.Cos(geo.AngleTRad)));
                ghostDelayS = s.GetDouble("ghostDelaySamplingS", 2 * ngS0 * L / (PhysicalConstants.SpeedOfLightMPerS * Math.Cos(geo.AngleSRad)));
                if (!(ghostDelayT > 0)) throw new InvalidOperationException("singleShotCorrelator: faceReflections needs crystalLengthM > 0 or ghostDelayPtS.");
                for (int k = 1; k <= ghostOrders; k++)
                {
                    if (ghostAmpT > 0) ghostsT.Add((k * ghostDelayT, Math.Pow(ghostAmpT, k)));
                    if (ghostAmpS > 0) ghostsS.Add((k * ghostDelayS, Math.Pow(ghostAmpS, k)));
                }
            }
            else if (s.Has("ghostOrders")) o.Notes.Add("ghostOrders applies with faceReflections only");
            var extra = s.GetArray("extraGhosts");
            if (extra != null)
                for (int k = 0; k < extra.Count; k++)
                {
                    var eg = extra[k].AsObject(); string where = "singleShotCorrelator: extraGhosts[" + k + "]";
                    string beam = eg.GetString("beam", null);
                    double delay = eg.GetDouble("delayS", double.NaN), intensity = eg.GetDouble("intensity", double.NaN);
                    if (beam != "pt" && beam != "sampling") throw new InvalidOperationException(where + ".beam is \"pt\" or \"sampling\".");
                    if (!(delay > 0) || double.IsInfinity(delay)) throw new InvalidOperationException(where + ".delayS must be positive (the ghost follows its main pulse).");
                    if (!(intensity >= 0 && intensity < 1)) throw new InvalidOperationException(where + ".intensity (relative to the main pulse) must be in [0, 1).");
                    (beam == "pt" ? ghostsT : ghostsS).Add((delay, Math.Sqrt(intensity)));
                }
            if (ghostsT.Concat(ghostsS).Any(x => x.DelayS > 0.5 * n * dt)) o.Notes.Add("a ghost lies beyond half the time window: it is cut or wrapped; widen the grid window");
            if (ghostsT.Count > 0) { ax = SingleShotDetection.GhostSeries(ax, dt, ghostsT); ay = SingleShotDetection.GhostSeries(ay, dt, ghostsT); }
            double[] I = new double[n];
            for (int i = 0; i < n; i++) I[i] = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary;
            double ex = gx.Sum(z => z.Magnitude * z.Magnitude), ey = gy.Sum(z => z.Magnitude * z.Magnitude);
            var e = ex >= ey ? gx : gy;
            if (Math.Min(ex, ey) > 1e-3 * Math.Max(ex, ey)) o.Notes.Add("pulse is not linearly polarised: the sampling pulse is made from the dominant component, the signal from the total intensity");
            var sampMain = new Complex[n];
            for (int i = 0; i < n; i++) sampMain[i] = sampKind == "secondHarmonic" ? e[i] * e[i] : e[i];
            var sampField = ghostsS.Count > 0 ? SingleShotDetection.GhostSeries(sampMain, dt, ghostsS) : sampMain;
            var G = new double[n];
            for (int i = 0; i < n; i++) G[i] = sampField[i].Real * sampField[i].Real + sampField[i].Imaginary * sampField[i].Imaginary;

            // ---- S(tau) = sum_t I(t) G(t - tau) dt by zero-padded FFT; c[k] with k >= 0 the lag k dt, negative lags wrap to the end
            int m = 2 * n;
            var fi = new Complex[m]; var fg = new Complex[m];
            for (int i = 0; i < n; i++) { fi[i] = I[i]; fg[i] = G[i]; }
            var FI = ComplexFft.Forward(fi); var FG = ComplexFft.Forward(fg);
            for (int k = 0; k < m; k++) FI[k] *= Complex.Conjugate(FG[k]);
            var c = ComplexFft.Inverse(FI);
            // lags -n+1 .. n-1 (those beyond are zero)
            int nl = 2 * n - 1; var lag = new double[nl]; var S = new double[nl];
            for (int j = 0; j < nl; j++) { int k = j - (n - 1); lag[j] = k * dt; S[j] = c[k >= 0 ? k : m + k].Real * dt; }
            double areaI = I.Sum() * dt, areaG = G.Sum() * dt;

            // ---- a rectangle of width dtau (depth of the crystal), then the pixel
            double[] S1 = BoxAverage(lag, S, resGeo, dt);
            var cum1 = Cumulative(S1, dt);
            double H = s.GetDouble("beamHeightM", W);
            var profT = SingleShotProfile.Parse(s, "beamProfile", W / 2, H / 2); var profS = SingleShotProfile.Parse(s, "samplingBeamProfile", W / 2, H / 2);
            bool profiled = profT != null || profS != null;
            if (profiled)
            {
                if (!(H > 0)) throw new InvalidOperationException("singleShotCorrelator: beamHeightM must be positive.");
                profT = profT ?? SingleShotProfile.Flat(W / 2, H / 2); profS = profS ?? SingleShotProfile.Flat(W / 2, H / 2);
                double reach = L * Math.Max(Math.Tan(geo.AngleTRad), Math.Tan(geo.AngleSRad)), narrow = Math.Min(profT.RadiusXM, profS.RadiusXM);
                if (reach > 0.1 * narrow) o.Notes.Add("the beams walk " + (reach * 1e3).ToString("G3", CultureInfo.InvariantCulture) + " mm across the crystal, more than a tenth of the narrower beam radius: the profiles are held fixed with depth");
            }
            var xs = new double[points]; var taus = new double[points]; var raw = new double[points];
            for (int k = 0; k < points; k++)
            {
                xs[k] = -W / 2 + (k + 0.5) * pixel; taus[k] = tau0 + xs[k] * geo.SlopeSPerM;
                raw[k] = BoxAt(lag, S1, cum1, taus[k], pixDelay, dt);
            }
            double areaMeasured = raw.Sum() * pixDelay, areaExpected = areaI * areaG;
            if (profiled)   // the beam profiles: each pixel by the mean over it of integral c_T c_S dy / H
                for (int k = 0; k < points; k++)
                {
                    double g0 = 0;
                    for (int j = 0; j < 16; j++) g0 += SingleShotProfile.OverlapFactor(profT, profS, -W / 2 + (k + (j + 0.5) / 16) * pixel, W, H);
                    raw[k] *= g0 / 16;
                }
            // ---- the propagated model: the crossed beams through the crystal with the chi(2) stepper (SingleShotPropagation)
            string model = s.GetString("model", "analytic");
            if (model != "analytic" && model != "propagated") throw new InvalidOperationException("singleShotCorrelator: model is \"analytic\" or \"propagated\".");
            double[] energyPerPixel = null;
            if (model == "propagated")
            {
                double deff = s.GetDouble("deffPmPerV", 2.0) * 1e-12;
                if (pm != null && !s.Has("deffPmPerV")) deff = Math.Abs(tw.Deff(pm));
                if (!(deff > 0)) throw new InvalidOperationException("singleShotCorrelator: the effective nonlinear coefficient of this cut is zero: give deffPmPerV or another thetaDeg / phiDeg.");
                double eSamp = s.GetDouble("samplingEnergyJ", p.TotalEnergyJ());
                double eMain = 0, eWith = 0;   // the ghost is extra light: the sampling energy is that of the main pulse
                for (int i = 0; i < n; i++) { eMain += sampMain[i].Real * sampMain[i].Real + sampMain[i].Imaginary * sampMain[i].Imaginary; eWith += sampField[i].Real * sampField[i].Real + sampField[i].Imaginary * sampField[i].Imaginary; }
                double ghostEnergyScale = eMain > 0 ? eWith / eMain : 1;
                if (!(H > 0) || !(eSamp > 0)) throw new InvalidOperationException("singleShotCorrelator: beamHeightM and samplingEnergyJ must be positive.");
                // the pulse under test: the component the crystal accepts (the dominant one, as the sampling pulse)
                var pt = ex >= ey ? ax : ay;
                var samp = sampField;
                Func<double, double> idxT, idxS, idx3;
                if (pm != null)
                {
                    var mT = ModeIndex(pmCrystal, pm.Directions[iPt], tw.Roles[iPt]); var mS = ModeIndex(pmCrystal, pm.Directions[1 - iPt], tw.Roles[1 - iPt]); var m3 = ModeIndex(pmCrystal, pm.Directions[2], tw.Roles[2]);
                    idxT = w => Index(mT, w); idxS = w => Index(mS, w); idx3 = w => Index(m3, w);
                }
                else if (s.Has("indexPt") || s.Has("indexSampling"))
                {
                    // given indices: n(w) linear in w with the given group index at the carrier (n_g = n + w dn/dw); the signal dispersion-free
                    double a1 = nT, b1 = (ngT0 - nT) / omegaT, a2 = nS, b2 = (ngS0 - nS) / omegaS;
                    idxT = w => a1 + b1 * (w - omegaT); idxS = w => a2 + b2 * (w - omegaS);
                    double k3 = (nT * omegaT * Math.Cos(geo.AngleTRad) + nS * omegaS * Math.Cos(geo.AngleSRad)) / (omegaT + omegaS);
                    idx3 = w => k3;
                }
                else
                {
                    var crm = CrystalLibrary.Get(s.GetString("crystal", "BBO"));
                    idxT = w => Index(crm.Nx, w); idxS = idxT; idx3 = idxT;
                }
                if (phaseDelay) o.Notes.Add("delayIndex \"phase\" applies to the analytic model only: the propagated model uses the dispersion of the index");
                int sp = s.Has("samplesPerPixel") ? s.GetInt("samplesPerPixel", 1) : (int)Math.Max(1, Math.Min(16, Math.Ceiling(2 * pixDelay / Math.Max(PulseMetrics.Fwhm(g.Time, I), dt))));
                if (sp < 1) throw new InvalidOperationException("singleShotCorrelator: samplesPerPixel must be at least 1.");
                var dl = new double[points * sp];
                for (int k = 0; k < points; k++) for (int j = 0; j < sp; j++) dl[k * sp + j] = tau0 + (-W / 2 + (k + (j + 0.5) / sp) * pixel) * geo.SlopeSPerM;
                // one run per column, or per column and row of the beam profiles
                double[] rowY = { 0 }, rowW = { H }; double[] delays = dl, scaleT = null, scaleS = null;
                if (profiled)
                {
                    int rows = s.GetInt("profileRowsY", 8);
                    if (rows < 1) throw new InvalidOperationException("singleShotCorrelator: profileRowsY must be at least 1.");
                    (rowY, rowW) = SingleShotProfile.Nodes(profT, profS, rows);
                    int nr = rowY.Length; delays = new double[dl.Length * nr]; scaleT = new double[delays.Length]; scaleS = new double[delays.Length];
                    for (int c0 = 0; c0 < dl.Length; c0++)
                    {
                        double x = -W / 2 + (c0 / sp + (c0 % sp + 0.5) / sp) * pixel;
                        for (int r = 0; r < nr; r++)
                        {
                            delays[c0 * nr + r] = dl[c0];
                            scaleT[c0 * nr + r] = Math.Sqrt(profT.Density(x, rowY[r], W * H));
                            scaleS[c0 * nr + r] = Math.Sqrt(profS.Density(x, rowY[r], W * H));
                        }
                    }
                }
                var pr = SingleShotPropagation.Run(new SingleShotPropagation.Setup
                {
                    Grid = g, PtTime = pt, SamplingTime = samp, OmegaT = omegaT, OmegaS = omegaS, SamplingEnergyJ = eSamp * ghostEnergyScale,
                    IndexT = idxT, IndexS = idxS, IndexSignal = idx3, AngleTRad = geo.AngleTRad, AngleSRad = geo.AngleSRad,
                    LengthM = L, DeffMPerV = deff, AreaM2 = W * H, Steps = s.GetInt("steps", 0),
                    ScaleT = scaleT, ScaleS = scaleS, DeltaK0 = pm?.DeltaK ?? 0, SignalIndexGiven = pm != null, FrequencyFactor = s.GetBool("frequencyFactor", true)
                }, delays);
                energyPerPixel = new double[points];
                for (int k = 0; k < points; k++)
                {
                    double f = 0;
                    for (int j = 0; j < sp; j++)
                    {
                        if (!profiled) f += pr.FluenceJPerM2[k * sp + j];
                        else for (int r = 0; r < rowY.Length; r++) f += rowW[r] / H * pr.FluenceJPerM2[(k * sp + j) * rowY.Length + r];   // the mean over the height H
                    }
                    raw[k] = f / sp; energyPerPixel[k] = raw[k] * pixel * H;
                }
                double eSig = energyPerPixel.Sum(), ePt = 0;
                foreach (var z in pt) ePt += (z.Real * z.Real + z.Imaginary * z.Imaginary) * dt;
                Tools.Put(o, "signalEnergyJ", eSig); Tools.Put(o, "samplingEnergyJ", eSamp); Tools.Put(o, "conversionEfficiency", eSig / (ePt + eSamp));
                Tools.Put(o, "steps", pr.Steps); Tools.Put(o, "samplesPerPixel", sp); Tools.Put(o, "timeStepRefinement", pr.Refinement);
                Tools.Put(o, "indexSignal", pr.Index3); Tools.Put(o, "relativeWalkS", pr.RelativeWalkS);
                if (!double.IsNaN(pr.PhotonBalanceResidual)) Tools.Put(o, "photonBalanceResidual", pr.PhotonBalanceResidual);
                foreach (var nt in pr.Notes) o.Notes.Add(nt);
                o.Notes.Add(string.Format(CultureInfo.InvariantCulture, "propagated model: {0} runs x {1} fixed RK4IP steps through {2:G3} mm; sum-frequency signal, {6}, d_eff {3:G3} pm/V, {7} over {4:G3} x {5:G3} mm; no chi(3)",
                    delays.Length, pr.Steps, L * 1e3, deff * 1e12, W * 1e3, H * 1e3,
                    pm == null ? "phase matched at the carriers" : "dk = " + pm.DeltaK.ToString("G3", CultureInfo.InvariantCulture) + " /m at the carriers",
                    profiled ? "beam profiles (" + profT.Kind + " / " + profS.Kind + ", " + rowY.Length + " rows)" : "flat-top beams"));
            }
            else if ((s.Has("beamHeightM") && !profiled) || s.Has("deffPmPerV") || s.Has("samplingEnergyJ") || s.Has("steps") || s.Has("samplesPerPixel") || s.Has("frequencyFactor") || s.Has("profileRowsY"))
                o.Notes.Add("beamHeightM (without beam profiles), deffPmPerV, samplingEnergyJ, steps, samplesPerPixel, frequencyFactor and profileRowsY apply to model \"propagated\" only");
            // ---- stripe filter, air scatter (WP S2): what the detector sees. "det" is the signal behind the filter, "seen" adds the scatter floor
            var det = (double[])raw.Clone(); double[] stripeT = null;
            if (s.Has("stripeWidthM"))
            {
                double sw = s.GetDouble("stripeWidthM", 0), st = s.GetDouble("stripeTransmission", 0.01);
                if (!(sw > 0) || !(st > 0) || st > 1) throw new InvalidOperationException("singleShotCorrelator: stripeWidthM must be positive and stripeTransmission in (0, 1].");
                stripeT = SingleShotDetection.StripeTransmission(points, pixel, s.GetDouble("stripeCentreM", 0), sw, st);
                for (int k = 0; k < points; k++) det[k] *= stripeT[k];
            }
            double scatterF = s.GetDouble("airScatterFraction", 0);
            if (scatterF < 0 || scatterF >= 1) throw new InvalidOperationException("singleShotCorrelator: airScatterFraction must be in [0, 1).");
            double scatterLevel = scatterF * det.Sum() / points;
            var seen = new double[points];
            // scattered light that follows the signal
            double[] kernelScatter = null; var sk = s.GetObject("scatterKernel"); var st0 = s.GetObject("scatterTable");
            if (sk != null && st0 != null) throw new InvalidOperationException("singleShotCorrelator: scatterKernel and scatterTable describe the same effect: give one of them.");
            if (st0 != null)
            {
                double fk = st0.GetDouble("fraction", double.NaN);
                if (!(fk >= 0 && fk < 1)) throw new InvalidOperationException("singleShotCorrelator: scatterTable.fraction is required, in [0, 1).");
                var (cdf, range) = SingleShotDetection.KernelFromTable(st0, ctx.BaseDirectory);
                if (range < pixel) o.Notes.Add("the scatterTable kernel is narrower than one pixel: it acts as a delta");
                if (fk > 0)
                {
                    kernelScatter = SingleShotDetection.KernelScatter(det, pixel, cdf, fk);
                    Tools.Put(o, "scatterKernelOnCamera", kernelScatter.Sum() / (fk * det.Sum()));
                }
            }
            if (sk != null)
            {
                double fk = sk.GetDouble("fraction", double.NaN), width = sk.GetDouble("widthM", double.NaN);
                if (!(fk >= 0 && fk < 1)) throw new InvalidOperationException("singleShotCorrelator: scatterKernel.fraction is required, in [0, 1).");
                if (!(width > 0) || double.IsInfinity(width)) throw new InvalidOperationException("singleShotCorrelator: scatterKernel.widthM (m) is required and positive.");
                var cdf = SingleShotDetection.KernelCdf(sk.GetString("kind", null), width);
                if (fk > 0)
                {
                    kernelScatter = SingleShotDetection.KernelScatter(det, pixel, cdf, fk);
                    Tools.Put(o, "scatterKernelOnCamera", kernelScatter.Sum() / (fk * det.Sum()));
                }
            }
            bool correct = stripeT != null && s.GetBool("stripeCorrection", false);
            for (int k = 0; k < points; k++) seen[k] = det[k] + scatterLevel;
            if (kernelScatter != null) for (int k = 0; k < points; k++) seen[k] += kernelScatter[k];
            if (correct) for (int k = 0; k < points; k++) { det[k] /= stripeT[k]; seen[k] /= stripeT[k]; }   // the stripe divided out (the scatter floor is amplified there)
            double smax = det.Max();
            if (!(smax > 0)) throw new InvalidOperationException("singleShotCorrelator: no signal inside the delay window (the pulse does not overlap the sampling pulse at any position).");
            double floor = s.Has("noiseFloor") ? s.GetDouble("noiseFloor", 1e-6) : Math.Pow(10, -s.GetDouble("dynamicRangeDb", 60) / 10);
            bool noise = s.GetBool("noise", true); var rnd = new Random(s.GetInt("seed", 1));
            var meas = new double[points]; var ideal = new double[points];
            for (int k = 0; k < points; k++)
            {
                ideal[k] = det[k] / smax;
                double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
                meas[k] = seen[k] / smax + (noise ? floor * Math.Abs(Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2)) : floor);
            }
            if (ghosts)
            {
                if (ghostOrders > 1) Tools.Put(o, "ghostOrders", ghostOrders);
                Tools.Put(o, "faceReflectancePt", ghostAmpT); Tools.Put(o, "faceReflectanceSampling", ghostAmpS);
                Tools.Put(o, "ghostDelayPtS", ghostDelayT); Tools.Put(o, "ghostDelaySamplingS", ghostDelayS);
                Tools.Put(o, "ghostIntensityPt", ghostAmpT * ghostAmpT); Tools.Put(o, "ghostIntensitySampling", ghostAmpS * ghostAmpS);
            }
            if (table != null)
            {
                o.Values.Set("ghostTableDelayS", JsonValue.FromArray(table.Select(r => r.DelayS)));
                o.Values.Set("ghostTableIntensity", JsonValue.FromArray(table.Select(r => r.Intensity)));
                o.Values.Set("ghostTableBeam", JsonValue.FromArray(table.Select(r => r.Beam)));
            }
            if (scatterF > 0) Tools.Put(o, "scatterFloorRelative", scatterLevel / smax);
            if (stripeT != null) Tools.Put(o, "stripeTransmissionMin", stripeT.Min());
            // ---- fibre array in place of the camera
            int nFib = s.GetInt("fibreCount", 0);
            if (nFib <= 0 && (s.Has("fibreCouplingEfficiency") || s.Has("fibreCrossTalk"))) o.Notes.Add("fibreCouplingEfficiency and fibreCrossTalk apply with fibreCount only");
            if (nFib > 0)
            {
                double pitch = s.GetDouble("fibrePitchM", double.NaN), core = s.GetDouble("fibreCoreM", double.NaN);
                if (!(pitch > 0) || !(core > 0)) throw new InvalidOperationException("singleShotCorrelator: fibreCount needs fibrePitchM and fibreCoreM.");
                if (core > pitch) o.Notes.Add("the fibre cores overlap (core diameter above the pitch): neighbouring fibres share light");
                double fc = s.GetDouble("fibreCentreM", 0);
                var fIdeal = SingleShotDetection.FibreAverages(det, pixel, fc, nFib, pitch, core, out var fx);
                var fSeen = SingleShotDetection.FibreAverages(seen, pixel, fc, nFib, pitch, core, out _);
                var eta = s.GetDoubleArray("fibreCouplingEfficiency") ?? new[] { 1.0 };
                if (eta.Length == 1) eta = Enumerable.Repeat(eta[0], nFib).ToArray();
                if (eta.Length != nFib || eta.Any(v => !(v >= 0 && v <= 1))) throw new InvalidOperationException("singleShotCorrelator: fibreCouplingEfficiency is a number or one value per fibre (fibreCount), each in [0, 1].");
                double chi = s.GetDouble("fibreCrossTalk", 0);
                if (!(chi >= 0 && chi < 0.5)) throw new InvalidOperationException("singleShotCorrelator: fibreCrossTalk must be in [0, 0.5).");
                if (chi > 0 || eta.Any(v => v != 1))
                {
                    fIdeal = SingleShotDetection.FibreResponse(fIdeal, eta, chi);
                    fSeen = SingleShotDetection.FibreResponse(fSeen, eta, chi);
                }
                double fmax = fIdeal.Max();
                if (!(fmax > 0)) throw new InvalidOperationException("singleShotCorrelator: no fibre lies on the signal (check fibreCentreM, fibrePitchM, beamWidthM).");
                var fm = new double[nFib]; var fd = new double[nFib]; var fOut = new double[nFib];
                for (int j = 0; j < nFib; j++)
                {
                    double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
                    fOut[j] = fIdeal[j] / fmax; fm[j] = fSeen[j] / fmax + (noise ? floor * Math.Abs(Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2)) : floor);
                    fd[j] = tau0 + fx[j] * geo.SlopeSPerM;
                }
                double fmm = fm.Max();
                o.Add("fibre_signal_raw", fIdeal.Select(v => v * core).ToArray(), energyPerPixel == null ? "W^2 s m" : "J/m", "light of each fibre before normalisation (without noise, floor or scatter): the camera values integrated over the core, with coupling efficiency and cross-talk");
                o.Add("fibre_x_m", fx, "m", "centre of each fibre across the overlap");
                o.Add("fibre_delay_s", fd, "s", "delay at each fibre centre");
                o.Add("fibre_signal", fm.Select(v => v / fmm).ToArray(), "", "normalised signal of each fibre (with the floor)");
                o.Add("fibre_signal_ideal", fOut, "", "fibre signal without noise or floor, normalised to the strongest fibre");
                Tools.Put(o, "fibreCoreDelayS", core * geo.SlopeSPerM); Tools.Put(o, "fibrePitchDelayS", pitch * geo.SlopeSPerM);
            }
            double mm = meas.Max();
            o.Add("x_m", xs, "m", "position across the overlap (positive: later delay)");
            o.Add("delay_s", taus, "s", "delay at each position, tau0 + x * slope (positive: PT feature after the main pulse)");
            o.Add("signal", meas.Select(v => v / mm).ToArray(), "", "normalised signal (with the camera floor)");
            o.Add("signal_db", meas.Select(v => 10 * Math.Log10(Math.Max(v / mm, 1e-300))).ToArray(), "dB", "normalised signal");
            o.Add("signal_ideal", ideal, "", "signal without noise or floor");
            if (energyPerPixel == null) o.Add("signal_raw", raw, "W^2 s", "S(tau) = integral I_PT(t) I_S(t - tau) dt before normalisation (W^2 s for powers in W)");
            else o.Add("signal_energy_j", energyPerPixel, "J", "sum-frequency energy collected by each pixel (propagated model)");
            if (pm != null)
            {
                Tools.Put(o, "thetaDeg", tw.ThetaRad * 180 / Math.PI); Tools.Put(o, "phiDeg", tw.PhiRad * 180 / Math.PI); Tools.Put(o, "deltaKPerM", pm.DeltaK);
                if (model == "propagated") Tools.Put(o, "deffPmPerV", (s.Has("deffPmPerV") ? s.GetDouble("deffPmPerV", 2) : Math.Abs(tw.Deff(pm)) * 1e12));
            }
            Tools.Put(o, "indexPt", nT); Tools.Put(o, "indexSampling", nS); Tools.Put(o, "groupIndexPt", ngT); Tools.Put(o, "groupIndexSampling", ngS);
            Tools.Put(o, "angleToSignalPtDeg", geo.AngleTRad * 180 / Math.PI); Tools.Put(o, "angleToSignalSamplingDeg", geo.AngleSRad * 180 / Math.PI);
            Tools.Put(o, "crossingAngleInsideDeg", crossIn * 180 / Math.PI);
            Tools.Put(o, "delayPerPositionSPerM", geo.SlopeSPerM);
            Tools.Put(o, "windowS", window);
            Tools.Put(o, "resolutionGeometricS", resGeo);
            Tools.Put(o, "resolutionPixelS", pixDelay);
            Tools.Put(o, "resolutionS", Math.Sqrt(resGeo * resGeo + pixDelay * pixDelay));
            Tools.Put(o, "areaMeasuredWSquaredS", areaMeasured); Tools.Put(o, "areaExpectedWSquaredS", areaExpected);
            Tools.Put(o, "windowCoverage", areaMeasured / areaExpected);
            Tools.Put(o, "dynamicRangeDb", -10 * Math.Log10(floor));
            Tools.Put(o, "fwhmS", PulseMetrics.Fwhm(taus, ideal));
            // the strongest feature outside +-guardS of the main peak
            int jp = Array.IndexOf(ideal, 1.0);
            double guard = s.GetDouble("windowAroundPeakS", 5 * PulseMetrics.Fwhm(taus, ideal));
            double pre = 0, post = 0;
            for (int k = 0; k < points; k++)
            {
                if (taus[k] < taus[jp] - guard && ideal[k] > pre) pre = ideal[k];
                if (taus[k] > taus[jp] + guard && ideal[k] > post) post = ideal[k];
            }
            Tools.Put(o, "prePulseContrastDb", 10 * Math.Log10(Math.Max(pre, floor))); Tools.Put(o, "postPulseContrastDb", 10 * Math.Log10(Math.Max(post, floor)));
            o.Notes.Add("single-shot geometry: indices from " + how + (phaseDelay ? "; resolution from phase indices (the form of the paper's eq. (2))" : "; resolution with the crystal's group index")
                + "; window " + (window * 1e12).ToString("G4", CultureInfo.InvariantCulture) + " ps for W = " + (W * 1e3).ToString("G3", CultureInfo.InvariantCulture)
                + " mm, geometric resolution " + (resGeo * 1e12).ToString("G3", CultureInfo.InvariantCulture) + " ps, pixel " + (pixDelay * 1e12).ToString("G3", CultureInfo.InvariantCulture)
                + (model == "analytic" ? " ps; the beams are not propagated through the crystal (" + (profiled ? "beam profiles as a factor on the trace" : "flat-top overlap") + ", no efficiency or depletion)" : " ps (analytic values; the propagated trace makes its own smearing)"));
            if (areaMeasured < 0.98 * areaExpected) o.Notes.Add("the delay window cuts the correlation: " + ((1 - areaMeasured / areaExpected) * 100).ToString("G3", CultureInfo.InvariantCulture) + " % of its area lies outside it");
            if (resGeo > 0 && resGeo < dt) o.Notes.Add("the geometric resolution is below the simulation time step");
        }

        /// <summary>Running mean of y over a rectangle of width w (centred): (C(t + w/2) - C(t - w/2)) / w with C the integral of y; w below the step: y itself.</summary>
        private static double[] BoxAverage(double[] x, double[] y, double w, double dx)
        {
            if (w <= dx) return (double[])y.Clone();
            var r = new double[y.Length];
            var cum = Cumulative(y, dx);
            for (int i = 0; i < y.Length; i++) r[i] = (CumAt(x, cum, x[i] + w / 2) - CumAt(x, cum, x[i] - w / 2)) / w;
            return r;
        }

        private static double BoxAt(double[] x, double[] y, double[] cum, double t, double w, double dx)
        {
            if (w <= dx) return Tools.Interp(x, y, t) * (t < x[0] || t > x[x.Length - 1] ? 0 : 1);
            return (CumAt(x, cum, t + w / 2) - CumAt(x, cum, t - w / 2)) / w;
        }

        private static double[] Cumulative(double[] y, double dx)
        {
            var c = new double[y.Length];
            for (int i = 1; i < y.Length; i++) c[i] = c[i - 1] + 0.5 * (y[i] + y[i - 1]) * dx;
            return c;
        }

        private static double CumAt(double[] x, double[] c, double t)
        {
            if (t <= x[0]) return 0; if (t >= x[x.Length - 1]) return c[c.Length - 1];
            double f = (t - x[0]) / (x[1] - x[0]); int i = (int)f; return c[i] + (f - i) * (c[i + 1] - c[i]);
        }
    }
}
