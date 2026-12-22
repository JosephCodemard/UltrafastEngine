// CellModeTests.cs -- the Kerr-matched mode of a two-mirror multi-pass cell (Lasers/CellMode.cs, command "cellMode").
// References: the Kogelnik-Li eigenmode of the empty cell, the Herriott re-entrance condition, the first-order shift of the
// round-trip stability by a thin Kerr lens, and the engine's own radial Kerr propagation for the lens definition.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Results;
using UltrafastEngine.Schema;
using UltrafastEngine.Lasers;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Multi-pass cell modes (Kerr-matched Herriott and quasi-concentric cells)")]
    public class CellModeTests
    {
        private static JsonObject Cell(double lam, double r, double d, params object[] kv)
        {
            var o = O("command", "cellMode", "wavelengthM", lam, "mirrorRadiusM", r, "separationM", d);
            for (int i = 0; i < kv.Length; i += 2)
            {
                var v = kv[i + 1];
                o.Set((string)kv[i], v is JsonValue jv ? jv : v is double dd ? (JsonValue)dd : v is int ii ? (JsonValue)ii : (JsonValue)(string)v);
            }
            return o;
        }
        private static JsonObject Mode(JsonObject r, string key = "emptyCell") => r.GetObject(key);

        [Test(Reference = "Kogelnik & Li, Appl. Opt. 5, 1550 (1966): w0^2 = (lambda d / pi) sqrt(g1 g2 (1 - g1 g2)) / |g1 + g2 - 2 g1 g2|, w1^2 = (lambda d / pi) sqrt(g2 / (g1 (1 - g1 g2)))", Tolerance = "1e-9")]
        public void EmptyCell_MatchesKogelnikLiForSymmetricAndAsymmetricCells()
        {
            double lam = 1030e-9;
            foreach (var (r1, r2, d) in new[] { (0.35, 0.35, 0.54), (1.5, 1.5, 2.4), (1.5, 1.5, 2.9985), (0.5, 0.8, 0.4), (1.0, 1.0, 1.9999) })
            {
                var o = Cell(lam, r1, d);
                o.Set("mirrorRadiiM", JsonValue.FromArray(new[] { r1, r2 })); o.Remove("mirrorRadiusM");
                var res = Commands.Execute(o);
                double g1 = 1 - d / r1, g2 = 1 - d / r2;
                double w0 = Math.Sqrt(lam * d / Math.PI * Math.Sqrt(g1 * g2 * (1 - g1 * g2)) / Math.Abs(g1 + g2 - 2 * g1 * g2));
                double wm1 = Math.Sqrt(lam * d / Math.PI * Math.Sqrt(g2 / (g1 * (1 - g1 * g2)))), wm2 = Math.Sqrt(lam * d / Math.PI * Math.Sqrt(g1 / (g2 * (1 - g1 * g2))));
                var m = Mode(res);
                string tag = " (R = " + r1 + ", " + r2 + ", d = " + d + ")";
                Assert.Close(w0, m.GetDouble("waistRadiusM", 0), 1e-9, 0, "waist" + tag);
                Assert.Close(wm1, m.GetDouble("radiusAtMirror1M", 0), 1e-9, 0, "mirror 1 spot" + tag);
                Assert.Close(wm2, m.GetDouble("radiusAtMirror2M", 0), 1e-9, 0, "mirror 2 spot" + tag);
                Assert.Close(w0, CellModeSolver.EmptyCellWaistM(lam, r1, r2, d), 1e-12, 0, "EmptyCellWaistM" + tag);
                // the launch plane is mirror 1: the waist is d * g2 (1 - g1) / (g1 + g2 - 2 g1 g2) ahead of it
                Assert.Close(d * g2 * (1 - g1) / (g1 + g2 - 2 * g1 * g2), m.GetDouble("waistDistanceFromLaunchM", 0), 1e-9, 1e-12, "waist position" + tag);
            }
        }

        [Test(Reference = "Schulte et al., Opt. Lett. 41, 4511 (2016): empty-cell mode of 540 mm / R = 350 mm: waist 220 um, 459 um on the mirrors (as read in docs/papers/schulte-2016-mpc-fused-silica)", Tolerance = "0.3 %")]
        public void EmptyCell_OfTheSchulteCell_HasThePublishedSpotSizes()
        {
            var res = Commands.Execute(Cell(1030e-9, 0.35, 0.54));
            Assert.Close(220e-6, Mode(res).GetDouble("waistRadiusM", 0), 0.003, 0, "waist");
            Assert.Close(459e-6, Mode(res).GetDouble("radiusAtMirror1M", 0), 0.003, 0, "mirror spot");
        }

        [Test(Reference = "Herriott, Kogelnik & Kompfner, Appl. Opt. 3, 523 (1964): the pattern closes after N round trips when N theta = 2 pi k, cos(theta / 2) = g", Tolerance = "1e-9")]
        public void HerriottSpacing_ClosesThePatternAfterTheChosenRoundTrips()
        {
            foreach (var (n, k) in new[] { (8, 3), (12, 5), (18, 7), (30, 11), (18, 12), (12, 7), (30, 19) })
            {
                var o = Cell(800e-9, 1.5, 3.0);
                o.Remove("separationM"); o.Set("reentrant", O("roundTrips", n, "order", k)); o.Set("passes", 2 * n);
                var res = Commands.Execute(o);
                // round-trip Gouy phase theta = 2 arccos(g) (symmetric cell, g = 1 - d / R, theta > pi when g < 0, e.g. (18, 12): g = -0.5): N theta = 2 pi k
                Assert.Close(2 * Math.PI * k, n * res.GetDouble("roundTripGouyPhaseRad", 0), 1e-9, 0, "N theta for N = " + n + ", k = " + k);
                Assert.Close(CellModeSolver.HerriottSpacingM(1.5, n, k), res.GetDouble("separationM", 0), 1e-12, 0, "spacing");
            }
        }

        [Test(Reference = "first order in a thin Kerr lens: cos(theta') - cos(theta) = -(Phi_total / 2) z_R sin(theta), theta = 2 arccos(g) the round-trip Gouy phase of the symmetric cell, Phi = 2 n2 dz P / (pi w0^4) per pass", Tolerance = "0.3 %")]
        public void WeakKerrPlateAtTheWaist_ShiftsTheRoundTripStabilityAsTheThinLensFormula()
        {
            // a plate at the waist of a symmetric cell is passed twice per round trip; for g > 0 (theta < pi) the focusing lens
            // raises the Gouy phase, for g < 0 (quasi-concentric side, theta > pi) the sign of B flips and it lowers cos(theta)'s sensitivity: both follow the formula
            double lam = 1030e-9, n2 = 2.6e-20, t = 1e-6, P = 1e3;   // t << z_R, P << critical: first order holds to ~ 1e-4
            foreach (var (r, d) in new[] { (1.0, 0.7), (0.35, 0.54), (1.5, 2.9) })
            {
                var o = Cell(lam, r, d, "peakPowerW", P, "slices", 1);
                o.Set("plates", A(O("thicknessM", t, "index", 1.0, "n2M2PerW", n2)));
                var res = Commands.Execute(o);
                Assert.True(res.GetBool("matched", false), "matched");
                double g = 1 - d / r, w0 = CellModeSolver.EmptyCellWaistM(lam, r, r, d), zR = Math.PI * w0 * w0 / lam;
                double theta = 2 * Math.Acos(g);
                double phiTotal = 2 * CellModeSolver.KerrLensPowerPerM(n2, t, P, w0);
                double expected = -phiTotal / 2 * zR * Math.Sin(theta);
                double got = res.GetDouble("stability", 0) - res.GetDouble("emptyCellStability", 0);
                Assert.Close(expected, got, 0.003, 0, "change of (A + D) / 2 for R = " + r + ", d = " + d + " (g = " + g.ToString("G3") + ")");
            }
        }

        [Test(Reference = "self-consistency of the round trip: the matched q reproduces itself with the Kerr lenses it creates (residual < 1e-9); a vanishing power gives the empty-cell mode", Tolerance = "1e-9")]
        public void MatchedMode_ReproducesItselfAndTendsToTheEmptyCellModeAtLowPower()
        {
            double lam = 800e-9;
            var low = Commands.Execute(Cell(lam, 1.5, 2.9, "peakPowerW", 1.0, "gas", O("species", "Ar", "pressureBar", 0.4)));
            Assert.Close(Mode(low, "emptyCell").GetDouble("waistRadiusM", 0), Mode(low, "mode").GetDouble("waistRadiusM", 0), 1e-6, 0, "1 W: the empty-cell mode");
            // 36 m of argon at 0.4 bar, P about 0.4 of the gas critical power: a visible shift
            var hi = Commands.Execute(Cell(lam, 1.5, 2.9, "peakPowerW", 2.0e9, "gas", O("species", "Ar", "pressureBar", 0.4)));
            Assert.True(hi.GetBool("matched", false), "matched at high power: " + hi.GetString("message", ""));
            Assert.Less(hi.GetDouble("residual", 1), 1e-9, "residual of the fixed point");
            Assert.Greater(Math.Abs(hi.GetDouble("shiftOfWaistRadius", 0)), 0.01, "the Kerr lens moves the matched mode");
            Assert.Less(hi.GetDouble("overlapEmptyModeWithMatchedMode", 1), 0.9999, "the empty-cell mode no longer matches");
            Assert.Greater(hi.GetDouble("bIntegralPerRoundTripRad", 0), 0.1, "B per round trip");
        }

        [Test(Reference = "the matched mode ceases to exist when the Kerr lens pushes the round trip out of its stability range; the helper says so instead of returning a mode", Tolerance = "-")]
        public void WhenNoStableMatchedModeExists_TheHelperReportsIt()
        {
            var res = Commands.Execute(Cell(800e-9, 1.5, 3.0 - 1e-4, "peakPowerW", 5.0e11, "gas", O("species", "Ar", "pressureBar", 3.0)));
            Assert.True(!res.GetBool("matched", true), "no matched mode at an absurd power");
            Assert.True(res.GetString("message", "").Length > 0, "a message");
            var unstable = Commands.Execute(Cell(800e-9, 1.5, 4.0));   // d > 2 R: g = -4/3, g1 g2 > 1
            Assert.True(!unstable.GetBool("emptyCellStable", true) && !unstable.GetBool("matched", true), "an unstable empty cell has no mode");
        }

        [Test(Category = "nonlinear", Reference = "Vlasov, Petrishchev & Talanov (1971) moment law: the thin-lens power 1/f = n2 I0 dz / w^2 (I0 = 2P / pi w^2) reproduces the rms-radius evolution of the engine's radial Kerr propagation (first order in P / P_cr); the on-axis parabolic lens (4x) does not", Tolerance = "2 %")]
        public void KerrLensOfTheHelper_ReproducesTheRadialModelsRmsRadius()
        {
            // a Gaussian beam with its waist at the entrance of a 30 mm Kerr slab (n = 1, dispersionless), then 60 mm of vacuum; the
            // time-integrated fluence radius changes by ABCD with one thin Kerr lens per slice. The fluence of a Gaussian pulse weights
            // each time slice by its power, so to first order the effective power is P_peak / sqrt(2) (mean of P^2 over mean of P).
            double lam = 1030e-9, w0 = 100e-6, n2 = 1e-19, L = 0.03, z2 = 0.06, tau = 100e-15, E = 2.4e-8;
            int slices = 60;
            double Run(double n2v, out double peak)
            {
                var so = O("format", "ultrafast-system", "name", "kerr", "materials", O("flat", FlatMaterial(n2v, 1.0)));
                JsonObject Grid() => O("model", "radial", "points", 128, "radiusM", 1.2e-3, "absorbingBoundary", true);
                so.Set("elements", A(O("id", "src", "type", "gap", "lengthM", 0.0, "material", "Vacuum", "transverse", Grid().Set("initialProfile", O("kind", "gaussian", "radiusM", w0))),
                                     O("id", "slab", "type", "bulk", "material", "flat", "lengthM", L, "transverse", Grid(), "beam", O("kind", "gaussian", "w0M", w0)),
                                     O("id", "out", "type", "gap", "lengthM", z2, "material", "Vacuum", "transverse", Grid())));
                var r = Go(UltrafastEngine.Systems.SystemDescription.FromJson(so), Spec(Gauss(lam, tau, E)));
                peak = UltrafastEngine.Results.PulseMetrics.TemporalPower(r.Input).Max();
                return r.Records.First(x => x.Id == "out").BeamRadiusXM;
            }
            double wLin = Run(0, out double pk), wNl = Run(n2, out _);
            double engine = wNl * wNl / (wLin * wLin) - 1;
            double Abcd(string model)
            {
                // 1/q of the linear beam, thin Kerr lenses at the slice centres (linear radii), then the final radius
                double zr = Math.PI * w0 * w0 / lam, dz = L / slices, peff = pk / Math.Sqrt(2);
                var q = new System.Numerics.Complex(0, zr);
                double z = 0;
                for (int j = 0; j < slices; j++)
                {
                    q += dz / 2; double w = Math.Sqrt(lam / Math.PI * (q.Imaginary * q.Imaginary + q.Real * q.Real) / q.Imaginary);
                    q = 1 / (1 / q - CellModeSolver.KerrLensPowerPerM(n2, dz, peff, w, model)); q += dz / 2; z += dz;
                }
                q += z2;
                double wf2 = lam / Math.PI * (q.Imaginary * q.Imaginary + q.Real * q.Real) / q.Imaginary;
                var ql = new System.Numerics.Complex(0, zr) + L + z2;
                double wl2 = lam / Math.PI * (ql.Imaginary * ql.Imaginary + ql.Real * ql.Real) / ql.Imaginary;
                return wf2 / wl2 - 1;
            }
            double second = Abcd("secondMoment"), parax = Abcd("paraxial");
            Assert.Less(engine, 0, "self-focusing narrows the beam");
            Assert.Close(second, engine, 0.02, 0, "second-moment lens vs the radial model");
            Assert.Greater(Math.Abs(parax - engine) / Math.Abs(engine), 1.5, "the on-axis lens (4x) is far from the radial model's rms radius");
        }

        // ------------------------------------------------------------------ angle of incidence (astigmatism) and the beam model

        private static JsonObject Axis(JsonObject r, string key, string axis) => r.GetObject(key).GetObject(axis);

        [Test(Reference = "Kogelnik & Li per axis with the spherical-mirror focal lengths at incidence, f_t = R cos(theta) / 2 and f_s = R / (2 cos(theta)) (Kogelnik et al., IEEE JQE 8, 373 (1972)); tangential plane x, or y at planeOfIncidenceDeg 90", Tolerance = "1e-9")]
        public void AstigmaticEmptyCell_IsKogelnikLiPerAxis()
        {
            double lam = 1030e-9;
            foreach (var (r1, r2, d, a1, a2) in new[] { (1.0, 1.0, 0.7, 10.0, 10.0), (0.35, 0.35, 0.54, 20.0, 20.0), (0.5, 0.8, 0.4, 8.0, 15.0) })
                foreach (double plane in new[] { 0.0, 90.0 })
                {
                    var o = Cell(lam, r1, d, "planeOfIncidenceDeg", plane);
                    o.Remove("mirrorRadiusM"); o.Set("mirrorRadiiM", JsonValue.FromArray(new[] { r1, r2 })); o.Set("aoiDegPerMirror", JsonValue.FromArray(new[] { a1, a2 }));
                    var res = Commands.Execute(o);
                    double c1 = Math.Cos(a1 * Math.PI / 180), c2 = Math.Cos(a2 * Math.PI / 180);
                    double wt = CellModeSolver.EmptyCellWaistM(lam, r1 * c1, r2 * c2, d), ws = CellModeSolver.EmptyCellWaistM(lam, r1 / c1, r2 / c2, d);
                    Assert.Close(plane == 0 ? wt : ws, Axis(res, "emptyCell", "x").GetDouble("waistRadiusM", 0), 1e-9, 0, "x waist, R = " + r1 + ", plane " + plane);
                    Assert.Close(plane == 0 ? ws : wt, Axis(res, "emptyCell", "y").GetDouble("waistRadiusM", 0), 1e-9, 0, "y waist, R = " + r1 + ", plane " + plane);
                }
        }

        [Test(Reference = "normal incidence: aoiDeg = 0 is the round solver, both axes equal", Tolerance = "1e-12")]
        public void ZeroAngle_IsTheRoundSolver()
        {
            var gas = O("species", "Ar", "pressureBar", 0.4);
            var round = Commands.Execute(Cell(800e-9, 1.5, 2.9, "peakPowerW", 2.0e9, "gas", gas));
            var zero = Commands.Execute(Cell(800e-9, 1.5, 2.9, "peakPowerW", 2.0e9, "gas", gas, "aoiDeg", 0.0, "planeOfIncidenceDeg", 90.0));
            foreach (var key in new[] { "stability", "emptyCellStability", "residual", "bIntegralPerRoundTripRad", "kerrLensPowerPerRoundTripPerM", "overlapEmptyModeWithMatchedMode", "shiftOfWaistRadius" })
                Assert.Close(round.GetDouble(key, double.NaN), zero.GetDouble(key, double.NaN), 1e-12, 1e-15, key);
            foreach (var key in new[] { "waistRadiusM", "radiusAtLaunchM", "radiusAtMirror1M", "radiusAtMirror2M", "qReducedImagM" })
            {
                Assert.Close(Mode(round, "mode").GetDouble(key, double.NaN), Mode(zero, "mode").GetDouble(key, double.NaN), 1e-12, 0, key);
                Assert.Close(Axis(zero, "mode", "x").GetDouble(key, double.NaN), Axis(zero, "mode", "y").GetDouble(key, double.NaN), 1e-12, 0, key + " x = y");
            }
        }

        [Test(Reference = "self-consistency of the astigmatic round trip with the Kerr lenses of the elliptical beam (both axes)", Tolerance = "1e-9")]
        public void AstigmaticKerr_ReproducesItself()
        {
            var res = Commands.Execute(Cell(800e-9, 1.5, 2.9, "peakPowerW", 2.0e9, "gas", O("species", "Ar", "pressureBar", 0.4), "aoiDeg", 5.0));
            Assert.True(res.GetBool("matched", false), "matched: " + res.GetString("message", ""));
            Assert.Less(res.GetDouble("residual", 1), 1e-9, "residual of both axes");
            Assert.Greater(Math.Abs(Axis(res, "mode", "x").GetDouble("waistRadiusM", 0) / Axis(res, "mode", "y").GetDouble("waistRadiusM", 1) - 1), 1e-3, "astigmatic");
        }

        [Test(Reference = "first order per axis in a thin Kerr lens at the waist, passed twice per round trip: cos(th'_x) - cos(th_x) = -(2 Phi_x / 2) zR_x sin(th_x), Phi_x = 2 n2 dz P / (pi w0x^3 w0y) per pass", Tolerance = "0.3 %")]
        public void WeakKerr_PerAxisThinLensShift()
        {
            double lam = 1030e-9, n2 = 2.6e-20, t = 1e-6, P = 1e3, aoi = 20;
            foreach (var (r, d) in new[] { (1.0, 0.7), (0.35, 0.54), (1.5, 2.3) })
            {
                var o = Cell(lam, r, d, "peakPowerW", P, "slices", 1, "aoiDeg", aoi);
                o.Set("plates", A(O("thicknessM", t, "index", 1.0, "n2M2PerW", n2)));
                var res = Commands.Execute(o);
                Assert.True(res.GetBool("matched", false), "matched");
                double c = Math.Cos(aoi * Math.PI / 180), rt = r * c, rs = r / c;
                double wx = CellModeSolver.EmptyCellWaistM(lam, rt, rt, d), wy = CellModeSolver.EmptyCellWaistM(lam, rs, rs, d);
                foreach (var (w, other, rr, suffix) in new[] { (wx, wy, rt, ""), (wy, wx, rs, "Y") })
                {
                    double theta = 2 * Math.Acos(1 - d / rr), zR = Math.PI * w * w / lam;
                    double phi = 2 * n2 * t * P / (Math.PI * w * w * w * other);
                    double expected = -(2 * phi) / 2 * zR * Math.Sin(theta);
                    Assert.Close(expected, res.GetDouble("stability" + suffix, 0) - res.GetDouble("emptyCellStability" + suffix, 0), 0.003, 0, "axis " + (suffix == "" ? "x" : "y") + ", R = " + r);
                }
            }
        }

        private const double InjR = 0.35, InjD = 0.68, InjPlateT = 3e-3, InjN2 = 2.7e-20, InjLam = 1030e-9, InjAoi = 5;

        private static JsonObject InjBeam(params object[] kv)
        {
            var o = O("kind", "cellMode", "mirrorRadiusM", InjR, "separationM", InjD, "aoiDeg", InjAoi);
            for (int i = 0; i < kv.Length; i += 2) o.Set((string)kv[i], kv[i + 1] is JsonValue jv ? jv : kv[i + 1] is int n ? (JsonValue)n : (JsonValue)(double)kv[i + 1]);
            return o;
        }

        private static JsonObject InjMirror(string id) => O("id", id, "type", "mirror", "radiusOfCurvatureM", InjR, "aoiDeg", InjAoi, "before", "Vacuum");
        private static JsonObject InjGap(string id, double l) => O("id", id, "type", "gap", "material", "Vacuum", "lengthM", l);

        private static void CloseQ(Complex expected, Complex got, double tol, string what) =>
            Assert.Less((expected - got).Magnitude / expected.Magnitude, tol, what + ": q expected " + expected + ", got " + got);

        [Test(Reference = "two code paths: the q that CellModeSolver injects (kind cellMode, the run's inputBeam override) and the beam tracker's q after one round trip; a traversal-2 position read from the model equals the tracked beam there", Tolerance = "1e-9")]
        public void CellModeBeam_InjectionClosesTheRoundTrip()
        {
            var r = Go(Sys(InjGap("a", InjD), InjMirror("m2"), InjGap("c", 0.3), InjGap("d", InjD - 0.3), InjMirror("m1")),
                       Spec(Gauss(InjLam, 1e-12, 1e-9), O("inputBeam", InjBeam("peakPowerW", 0.0), "physics", O("beamTracking", "on"))));
            var start = r.Compiled.BeamAtInput;
            var end = r.Compiled.Elements.First(e => e.Id == "m1").BeamOut;
            CloseQ(start.Qx, end.Qx, 1e-9, "x"); CloseQ(start.Qy, end.Qy, 1e-9, "y");
            Assert.Greater((start.Qx - start.Qy).Magnitude / start.Qx.Magnitude, 1e-4, "astigmatic mode");
            var mid = r.Compiled.Elements.First(e => e.Id == "c").BeamOut;
            var spec = InjBeam("peakPowerW", 0.0, "pass", 2, "offsetM", 0.3);
            var at = Optics.BeamState.FromGaussianSpec(CellModeBeam.ToGaussian(new ModelSpec("cellMode", spec), 2 * Math.PI * C / InjLam, null), InjLam);
            CloseQ(mid.Qx, at.Qx, 1e-9, "pass 2 x"); CloseQ(mid.Qy, at.Qy, 1e-9, "pass 2 y");
        }

        [Test(Reference = "the carried (Ermakov) Kerr lens of the run and the thin slices of CellModeSolver (200 per plate) describe one matched mode: the carried q after a round trip is the injected q", Tolerance = "1e-4")]
        public void CellModeBeam_KerrLensedPassesStayMatched()
        {
            double n = MaterialLibrary.BuiltIn("FusedSilica").IndexAt(2 * Math.PI * C / InjLam), gap = InjD / 2 - InjPlateT / 2;
            JsonObject Plate(string id) => O("id", id, "type", "bulk", "material", "FusedSilica", "lengthM", InjPlateT, "n2", InjN2, "selfSteepening", false, "raman", false, "kerrLens", "peak");
            RunResult Run(double power)
            {
                var beam = InjBeam("peakPowerW", power, "slices", 200);
                beam.Set("plates", A(O("thicknessM", InjPlateT, "index", n, "n2M2PerW", InjN2)));
                return Go(Sys(InjGap("a", gap), Plate("p"), InjGap("b", gap), InjMirror("m2"), InjGap("c", gap), Plate("q"), InjGap("d", gap), InjMirror("m1")),
                          Spec(Gauss(InjLam, 1e-12, 16e-6), O("inputBeam", beam, "physics", O("beamTracking", "on"))));
            }
            double p = Run(0).Records.First(x => x.Id == "p").Values["kerrLensPowerW"];
            var empty = Run(0).Compiled.BeamAtInput;
            var r = Run(p);
            var start = r.Compiled.BeamAtInput;
            Assert.Greater((start.Qx - empty.Qx).Magnitude / empty.Qx.Magnitude, 0.02, "the Kerr lens moves the matched q, so 1e-4 is a real test");
            var end = r.CarriedBeams["m1"];
            CloseQ(start.Qx, end.Qx, 1e-4, "x"); CloseQ(start.Qy, end.Qy, 1e-4, "y");
        }

        [Test(Reference = "schema: model:beam:cellMode is declared, a system file with it validates, and a cell without a matched mode is a compile error", Tolerance = "exact")]
        public void CellModeBeam_IsDeclaredAndRefusesAnUnstableCell()
        {
            Assert.True(OptionRegistry.Get("model:beam", "cellMode") != null, "declared");
            string message = "";
            try { CellModeBeam.ToGaussian(new ModelSpec("cellMode", O("kind", "cellMode", "mirrorRadiusM", 0.35, "separationM", 0.8)), 2e15, () => 0); }
            catch (ModelException e) { message = e.Message; }
            Assert.True(message.Contains("no matched mode"), "refused with the solver's message: " + message);
        }
    }
}
