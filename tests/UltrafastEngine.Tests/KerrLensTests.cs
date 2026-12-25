using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Lasers;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Self-focusing of the 1-D Gaussian beam by the pulse's Kerr lens (kerrLens; docs/reference/nonlinear.md).</summary>
    [TestArea("Kerr lens of the 1-D beam")]
    public class KerrLensTests
    {
        private const double Lam = 1030e-9;

        private static GaussianBeam Beam(double w0, double n) { double zr = Math.PI * w0 * w0 * n / Lam; return new GaussianBeam { W0X = w0, W0Y = w0, ZwX = 0, ZwY = 0, ZrX = zr, ZrY = zr }; }

        // model critical power: diffraction w'' = Lambda^2 / w^3 balances the lens K w, K = 2 c n2 P / (pi w^4)  ->  P_c = lambda^2 / (2 pi c n n2)
        private static double ModelCriticalPowerW(double n2, double n, double c) => Lam * Lam / (2 * Math.PI * c * n * n2);

        [Test(Reference = "Ermakov equation w'' = w0^4 (1 - P/P_c) / (zR^2 w^3): w^2 = w0^2 [1 + (1 - P/P_c)(z/zR)^2]", Tolerance = "1e-6 (RK4)")]
        public void Integrate_RoundBeamAtItsWaist_FollowsTheExactSolution()
        {
            double n = 1.45, n2 = 2.7e-20, w0 = 100e-6, L = 0.06;
            var b = Beam(w0, n);
            foreach (var (c, name) in new[] { (1.0, "secondMoment"), (4.0, "paraxial") })
                foreach (double frac in new[] { 0.0, 0.5, 1.0, 2.0 })
                {
                    double pc = ModelCriticalPowerW(n2, n, c), p = frac * pc;
                    var lensed = KerrLens.Integrate(b, n2, n, p, L, c, out double collapse);
                    // frac = 2: the beam collapses at z = zR / sqrt(P/Pc - 1)
                    double zCollapse = frac > 1 ? b.ZrX / Math.Sqrt(frac - 1) : double.PositiveInfinity;
                    foreach (double z in new[] { 0.01, 0.03, 0.06 })
                    {
                        if (z >= 0.9 * zCollapse) continue;
                        double expected = w0 * Math.Sqrt(1 + (1 - frac) * Math.Pow(z / b.ZrX, 2));
                        if (frac == 1.0) expected = w0;   // self-trapped: the radius does not change at all
                        Assert.Close(expected, lensed.RadiusX(z), 2e-5, 0, name + ", P/Pc = " + frac + ", z = " + z);
                    }
                    if (frac > 1) Assert.True(!double.IsNaN(collapse) && Math.Abs(collapse / zCollapse - 1) < 0.02, name + ": collapse distance zR / sqrt(P/Pc - 1) (found " + collapse + ", expected " + zCollapse + ")");
                    else Assert.True(double.IsNaN(collapse), name + ": no collapse below the critical power");
                }
        }

        [Test(Reference = "Marburger, Prog. Quantum Electron. 4, 35 (1975): P_cr = 3.77 lambda^2 / (8 pi n0 n2)", Tolerance = "1 % (the ratio 4/3.77 of the second-moment model)")]
        public void ModelCriticalPower_IsWithinSixPercentOfMarburger()
        {
            double n = 1.45, n2 = 2.7e-20;
            double marburger = PhysicalConstants.CriticalPowerFactor * Lam * Lam / (8 * Math.PI * n * n2);
            Assert.Close(4.0 / PhysicalConstants.CriticalPowerFactor, ModelCriticalPowerW(n2, n, 1.0) / marburger, 0.01, 0, "P_c(second moment) / P_cr(Marburger)");
        }

        private static (double exitX, double powerW, double b, double peakI) Run(string lens, double energyJ, double w0, double n, double L, double n2)
        {
            var el = O("id", "k", "type", "bulk", "material", "FusedSilica", "lengthM", L, "n2", n2, "selfSteepening", false,
                       "beam", O("kind", "gaussian", "w0M", w0, "zWaistM", 0.0, "wavelengthM", Lam, "n", n));
            if (lens != null) el.Set("kerrLens", lens);
            var r = Go(Sys(el), Spec(Gauss(Lam, 300e-15, energyJ)));
            var rec = r.Records[0];
            rec.Values.TryGetValue("kerrLensExitRadiusXM", out double wx); rec.Values.TryGetValue("kerrLensPowerW", out double pw);
            return (wx, pw, rec.BIntegralRad, rec.PeakIntensityWPerM2);
        }

        [Test(Reference = "Ermakov solution with the pulse's own peak power", Tolerance = "0.1 %")]
        public void KerrLens_InAnElement_ReproducesTheExactBeamAndRaisesTheB()
        {
            double w0 = 100e-6, L = 0.04, n2 = 2.7e-20;
            double n = MaterialLibrary.BuiltIn("FusedSilica").IndexAt(2 * Math.PI * C / Lam);
            double pc = ModelCriticalPowerW(n2, n, 1.0);
            double energy = 0.5 * pc * 300e-15 / 0.94;   // peak power of a Gaussian pulse is 0.94 E / tau
            var off = Run(null, energy, w0, n, L, n2);
            var on = Run("peak", energy, w0, n, L, n2);
            double zr = Math.PI * w0 * w0 * n / Lam;
            double expected = w0 * Math.Sqrt(1 + (1 - on.powerW / pc) * Math.Pow(L / zr, 2));
            Assert.Close(0.5, on.powerW / pc, 0.03, 0, "test power is about half the critical power");
            Assert.Close(expected, on.exitX, 1e-3, 0, "exit radius = Ermakov solution for the engine's peak power");
            Assert.Less(on.exitX, w0 * Math.Sqrt(1 + Math.Pow(L / zr, 2)) * 0.99, "the lens makes the exit radius smaller than the free beam's");
            Assert.Greater(on.b, off.b * 1.01, "a smaller beam has a higher intensity and a larger B");
        }

        [Test(Reference = "P -> 0: the lens vanishes", Tolerance = "1e-5")]
        public void KerrLens_AtLowPower_ChangesNothing()
        {
            double w0 = 100e-6, L = 0.04, n2 = 2.7e-20;
            double n = MaterialLibrary.BuiltIn("FusedSilica").IndexAt(2 * Math.PI * C / Lam);
            var off = Run(null, 1e-13, w0, n, L, n2); var on = Run("peak", 1e-13, w0, n, L, n2);
            Assert.Close(off.b, on.b, 1e-5, 0, "B at 1e-13 J (P / P_c = 1e-7)");
            double zr = Math.PI * w0 * w0 * n / Lam;
            Assert.Close(w0 * Math.Sqrt(1 + Math.Pow(L / zr, 2)), on.exitX, 1e-5, 0, "free-beam radius");
        }

        [Test(Reference = "B = k0 n2 I L is linear in n2; the element key n2 overrides the material's (docs/reference/system-file.md)", Tolerance = "1e-3 (the pulse reshapes slightly at B = 0.1)")]
        public void ElementN2_OverridesTheMaterial()
        {
            // bug found while writing the Kerr-lens tests: the element's own "n2" was ignored (only run-spec overrides were read)
            double B(double? n2)
            {
                var el = O("id", "k", "type", "bulk", "material", "FusedSilica", "lengthM", 0.01, "selfSteepening", false, "beam", O("kind", "constant", "areaM2", 1e-8));
                if (n2 != null) el.Set("n2", n2.Value);
                return Go(Sys(el), Spec(Gauss(Lam, 300e-15, 1e-7))).Records[0].BIntegralRad;
            }
            double n2Material = MaterialLibrary.BuiltIn("FusedSilica").N2, b0 = B(null);
            Assert.Greater(b0, 1e-3, "reference B");
            Assert.Close(2 * b0, B(2 * n2Material), 1e-3, 0, "n2 on the element doubles B");
        }

        [Test(Reference = "weighted power sum(P^2)/sum(P) <= peak power", Tolerance = "exact")]
        public void PulseWeightedPower_IsBelowThePeakAndEqualsItForAFlatPulse()
        {
            Assert.Close(5.0, KerrLens.EffectivePowerW(new[] { 5.0, 5.0, 5.0, 5.0 }, "pulseWeighted"), 1e-12, 0, "flat pulse");
            var gauss = Enumerable.Range(-200, 401).Select(i => Math.Exp(-i * i / 3000.0)).ToArray();
            double peak = KerrLens.EffectivePowerW(gauss, "peak"), w = KerrLens.EffectivePowerW(gauss, "pulseWeighted");
            Assert.Close(1.0, peak, 1e-12, 0, "peak");
            Assert.Close(1 / Math.Sqrt(2), w, 1e-3, 0, "Gaussian pulse: sum P^2 / sum P = peak / sqrt 2");
        }
            // ============================================================== the Kerr-lensed beam carried to later elements (Engine/CarriedBeam.cs)

        // A Herriott cell unfolded into a sequence: from just after mirror 1, vacuum gap, fused-silica plate (kerrLens) at the centre, vacuum gap,
        // mirror 2, and back; roundTrips times. The plate's n2 is set on the element, so cellMode can use the same number.
        private const double CellR = 0.35, CellD = 0.68, PlateT = 3e-3, PlateN2 = 2.7e-20;

        private static Systems.SystemDescription Herriott(int roundTrips, string lens)
        {
            var els = new List<JsonObject>();
            double gap = CellD / 2 - PlateT / 2;
            JsonObject Gap(string id) => O("id", id, "type", "gap", "material", "Vacuum", "lengthM", gap);
            JsonObject Plate(string id)
            {
                var o = O("id", id, "type", "bulk", "material", "FusedSilica", "lengthM", PlateT, "n2", PlateN2, "selfSteepening", false, "raman", false);
                if (lens != null) o.Set("kerrLens", lens);
                return o;
            }
            JsonObject Mirror(string id) => O("id", id, "type", "mirror", "radiusOfCurvatureM", CellR, "before", "Vacuum");
            for (int k = 0; k < roundTrips; k++)
            {
                els.Add(Gap("a" + k)); els.Add(Plate("p" + k)); els.Add(Gap("b" + k)); els.Add(Mirror("m2_" + k));
                els.Add(Gap("c" + k)); els.Add(Plate("q" + k)); els.Add(Gap("d" + k)); els.Add(Mirror("m1_" + k));
            }
            return Sys(els.ToArray());
        }

        private static RunResult RunCell(int roundTrips, string lens, double energyJ, double w0, double zWaist) =>
            Go(Herriott(roundTrips, lens), Spec(Gauss(Lam, 1e-12, energyJ), O("inputBeam", O("kind", "gaussian", "w0M", w0, "zWaistM", zWaist), "physics", O("beamTracking", "on"))));

        private static JsonObject CellMode(double powerW)
        {
            double n = MaterialLibrary.BuiltIn("FusedSilica").IndexAt(2 * Math.PI * C / Lam);
            return Commands.Execute(O("command", "cellMode", "wavelengthM", Lam, "mirrorRadiusM", CellR, "separationM", CellD, "peakPowerW", powerW, "slices", 400,
                                      "plates", A(O("thicknessM", PlateT, "index", n, "n2M2PerW", PlateN2))));
        }

        [Test(Reference = "the Kerr-matched eigenmode of the cell (CellModeSolver: self-consistent round trip with thin Kerr slices; Kogelnik-Li at P = 0); it must reproduce itself pass after pass", Tolerance = "2e-3 (spot radius on every mirror, 5 round trips; acceptance 1 %)")]
        public void CarriedBeam_HerriottCellWithAKerrPlatePerPass_StaysOnTheKerrMatchedMode()
        {
            // the pulse's peak power, read from a first run (it does not depend on the beam): 1 ps, 16 uJ: P = 15 MW, 3.5 x P_c of the plate (no collapse in 3 mm: the collapse length is ~ 5 cm)
            const double energy = 16e-6; const int trips = 5;
            var empty = Mode(CellMode(0), "emptyCell");
            double p = Records(RunCell(1, "peak", energy, empty.GetDouble("waistRadiusM", 0), empty.GetDouble("waistDistanceFromLaunchM", 0))).First(x => x.Id == "p0").Values["kerrLensPowerW"];
            var cm = CellMode(p);
            Assert.True(cm.GetBool("matched", false), "cellMode finds a matched mode");
            var mode = Mode(cm, "mode");
            double shift = cm.GetDouble("shiftOfWaistRadius", 0);
            Assert.True(Math.Abs(shift) > 0.05, "the Kerr lens moves the matched waist by more than 5 % (found " + shift + "), so 1 % is a real test");
            var r = RunCell(trips, "peak", energy, mode.GetDouble("waistRadiusM", 0), mode.GetDouble("waistDistanceFromLaunchM", 0));
            double w1 = mode.GetDouble("radiusAtMirror1M", 0), w2 = mode.GetDouble("radiusAtMirror2M", 0);
            double worstCompiled = 0, worstCarried = 0;
            foreach (var rec in r.Records)
            {
                if (rec.Type == "bulk") Assert.Close(p, rec.Values["kerrLensPowerW"], 0.01, 0, rec.Id + ": the peak power stays that of the first plate (SPM and dispersion lower it by 0.1 % per round trip; a 1 % weaker lens moves the mode by < 0.1 %)");
                if (rec.Type != "mirror") continue;
                double expected = rec.Id.StartsWith("m1", StringComparison.Ordinal) ? w1 : w2;
                worstCarried = Math.Max(worstCarried, Math.Abs(rec.Values["trackedBeamRadiusXM"] / expected - 1));
                Assert.Close(expected, rec.Values["trackedBeamRadiusXM"], 2e-3, 0, rec.Id + ": spot radius on the mirror (x)");
                Assert.Close(expected, rec.Values["trackedBeamRadiusYM"], 2e-3, 0, rec.Id + ": spot radius on the mirror (y)");
                // what the beam would be without the carried lens: the compile-time tracked beam
                var compiled = r.Compiled.Elements.First(e => e.Id == rec.Id).BeamOut;
                worstCompiled = Math.Max(worstCompiled, Math.Abs(compiled.RadiusX / expected - 1));
            }
            // observed: carried beam within 2e-4 of the matched mode on every mirror; the compile-time beam misses it by up to 16 %; waist shift 7.4 %
            Assert.Less(worstCarried, 2e-3, "worst mirror radius of the carried beam (tighter than the 1 % acceptance: a 10 % error in the lens strength moves the mode by ~1 %)");
            Assert.Greater(worstCompiled, 0.03, "the compile-time tracked beam (no carried lens) misses the matched mode by more than 3 % somewhere");
        }

        [Test(Reference = "P -> 0: the carried beam is the tracked beam (exit q from the lensed radius and slope, then each element's ray matrix)", Tolerance = "1e-7 (RK4 against the ABCD law)")]
        public void CarriedBeam_AtLowPower_IsTheTrackedBeam()
        {
            var empty = Mode(CellMode(0), "emptyCell");
            var r = RunCell(2, "peak", 1e-16, empty.GetDouble("waistRadiusM", 0), empty.GetDouble("waistDistanceFromLaunchM", 0));
            Assert.True(r.CarriedBeams.Count > 0, "a beam is carried");
            foreach (var rec in r.Records.Skip(1))
            {
                var compiled = r.Compiled.Elements.First(e => e.Id == rec.Id).BeamOut;
                Assert.Close(compiled.RadiusX, rec.Values["trackedBeamRadiusXM"], 1e-7, 0, rec.Id + ": radius");
                Assert.Close(1 / compiled.CurvatureX, 1 / rec.Values["trackedCurvatureXM"], 1e-6, 1e-9, rec.Id + ": curvature");
            }
        }

        [Test(Reference = "round beam at its waist: w^2 = w0^2 [1 + (1 - p)(z/zR)^2], so the Gouy phase of the two axes is -atan(sqrt(1 - p) L / zR) / sqrt(1 - p) (-L / zR at p = 1)", Tolerance = "1e-6")]
        public void CarriedBeam_GouyPhaseOfTheLensedElement_IsTheAnalyticOne()
        {
            double n = 1.45, n2 = 2.7e-20, w0 = 100e-6, L = 0.06;
            var b = Beam(w0, n);
            foreach (double frac in new[] { 0.0, 0.5, 1.0 })
            {
                double p = frac * ModelCriticalPowerW(n2, n, 1.0);
                KerrLens.Integrate(b, n2, n, p, L, 1.0, out _, out KerrLensExit exit);
                double a = 1 - frac, x = L / b.ZrX;
                double expected = a > 0 ? -Math.Atan(Math.Sqrt(a) * x) / Math.Sqrt(a) : -x;
                Assert.Close(expected, exit.GouyRad, 1e-6, 0, "Gouy phase at P/Pc = " + frac);
            }
        }

        [Test(Reference = "P -> 0: the carried beam's accumulated Gouy phase (the path's carrier phase) is the tracker's", Tolerance = "1e-6 rad")]
        public void CarriedBeam_AtLowPower_HasTheTrackersGouyPhase()
        {
            var empty = Mode(CellMode(0), "emptyCell");
            var r = RunCell(2, "peak", 1e-16, empty.GetDouble("waistRadiusM", 0), empty.GetDouble("waistDistanceFromLaunchM", 0));
            foreach (var kv in r.CarriedBeams)
            {
                var compiled = r.Compiled.Elements.First(e => e.Id == kv.Key).BeamOut;
                Assert.Close(compiled.GouyRad, kv.Value.GouyRad, 0, 1e-6, kv.Key + ": Gouy phase");
            }
            Assert.True(r.CarriedBeams.Count >= 15, "the beam is carried through the cell");
        }

        [Test(Reference = "no Kerr lens: the run is the one without kerrLens, bit for bit", Tolerance = "exact")]
        public void CarriedBeam_KerrLensOff_OrNoPower_IsBitIdentical()
        {
            var empty = Mode(CellMode(0), "emptyCell");
            double w0 = empty.GetDouble("waistRadiusM", 0), zw = empty.GetDouble("waistDistanceFromLaunchM", 0);
            // kerrLens off, and kerrLens on at zero power (a pulse of no energy), against the run without the key
            foreach (var (lens, energy) in new[] { ("off", 16e-6), ("peak", 0.0) })
            {
                var plain = RunCell(2, null, energy, w0, zw);
                var other = RunCell(2, lens, energy, w0, zw);
                string tag = "kerrLens " + lens + ", " + energy + " J: ";
                Assert.True(plain.CarriedBeams.Count == 0 && other.CarriedBeams.Count == 0, tag + "nothing is carried");
                for (int i = 0; i < plain.Output.Ax.Length; i++)
                    Assert.True(plain.Output.Ax[i] == other.Output.Ax[i], tag + "output field sample " + i);
                for (int k = 0; k < plain.Records.Count; k++)
                {
                    var a = plain.Records[k]; var b = other.Records[k];
                    var compiled = plain.Compiled.Elements.First(e => e.Id == a.Id).BeamOut;
                    Assert.True(a.Values["trackedBeamRadiusXM"] == compiled.RadiusX && b.Values["trackedBeamRadiusXM"] == compiled.RadiusX
                                && a.Values["trackedCurvatureXM"] == b.Values["trackedCurvatureXM"] && a.BIntegralRad == b.BIntegralRad, tag + a.Id + ": the same beam and B, bit for bit");
                }
            }
        }

        /// <summary>1/q^ = n w'/w - i n Lambda / w^2 from radius and slope, propagated by a reduced matrix; returns the radius and slope again.</summary>
        private static (double w, double slope) ByMatrix(double w, double slope, double lambdaM, double n, double[] m)
        {
            var q = 1 / new System.Numerics.Complex(n * slope / w, -n * lambdaM / (w * w));
            var inv = (m[2] * q + m[3]) / (m[0] * q + m[1]);
            double wOut = Math.Sqrt(-n * lambdaM / inv.Imaginary);
            return (wOut, inv.Real * wOut / n);
        }

        [Test(Reference = "the Ermakov equation w'' = Lambda^2 / w^3 - K(z) w is the envelope equation of x'' = -K(z) x: the fundamental matrix of the latter maps the entrance q to the exit radius and slope", Tolerance = "1e-6 (RK4)")]
        public void KerrLensMatrix_ReproducesTheErmakovExit()
        {
            double n = 1.45, n2 = 2.7e-20, L = 0.06, p = 0.3 * ModelCriticalPowerW(n2, n, 1.0);
            foreach (var (w0x, w0y) in new[] { (100e-6, 100e-6), (100e-6, 180e-6) })
            {
                var bx = Beam(w0x, n); var by = Beam(w0y, n);
                var b = new GaussianBeam { W0X = w0x, W0Y = w0y, ZwX = 0.02, ZwY = 0.035, ZrX = bx.ZrX, ZrY = by.ZrY };
                KerrLens.Integrate(b, n2, n, p, L, 1.0, out _, out KerrLensExit exit);
                foreach (var (w0, zr, zw, m, wExit, vExit, lam, axis) in new[] {
                    (w0x, b.ZrX, b.ZwX, exit.MatrixX, exit.RadiusXM, exit.SlopeX, exit.LambdaXM, "x"),
                    (w0y, b.ZrY, b.ZwY, exit.MatrixY, exit.RadiusYM, exit.SlopeY, exit.LambdaYM, "y") })
                {
                    double wIn = w0 * Math.Sqrt(1 + zw * zw / (zr * zr));
                    var (w, slope) = ByMatrix(wIn, w0 * w0 * -zw / (zr * zr * wIn), lam, n, m);
                    Assert.Close(wExit, w, 1e-6, 0, axis + ": radius, w0y = " + w0y);
                    Assert.Close(vExit, slope, 1e-6, 1e-12, axis + ": slope, w0y = " + w0y);
                    Assert.Close(1, m[0] * m[3] - m[1] * m[2], 1e-9, 0, axis + ": unit determinant");
                }
            }
        }

        [Test(Reference = "round beam at its waist: w^2 = w0^2 [1 + (1 - P/P_c)(z/zR)^2], here from the matrix-propagated q", Tolerance = "1e-6")]
        public void KerrLensMatrix_RoundWaist_IsTheClosedForm()
        {
            double n = 1.45, n2 = 2.7e-20, w0 = 100e-6, L = 0.06;
            var b = Beam(w0, n);
            foreach (double frac in new[] { 0.0, 0.3, 1.0 })
            {
                KerrLens.Integrate(b, n2, n, frac * ModelCriticalPowerW(n2, n, 1.0), L, 1.0, out _, out KerrLensExit exit);
                var (w, _) = ByMatrix(w0, 0, exit.LambdaXM, n, exit.MatrixX);
                Assert.Close(w0 * Math.Sqrt(1 + (1 - frac) * Math.Pow(L / b.ZrX, 2)), w, 1e-6, 0, "exit radius at P/Pc = " + frac);
            }
        }

        private static RunResult OwnBeamRun(JsonObject beam, double lengthM, double energyJ, double w0In)
        {
            var cell = O("id", "cell", "type", "bulk", "material", "flat", "lengthM", lengthM, "n2", 2.7e-20, "selfSteepening", false, "raman", false, "kerrLens", "peak");
            if (beam != null) cell.Set("beam", beam);
            var o = O("format", "ultrafast-system", "version", 2, "name", "own beam lens", "materials", O("flat", FlatMaterial(0, 1.45)));
            o.Set("elements", new JsonArray(new JsonValue[] { cell }));
            return Go(Systems.SystemDescription.FromJson(o), Spec(Gauss(Lam, 300e-15, energyJ), O("inputBeam", O("kind", "gaussian", "w0M", w0In), "physics", O("beamTracking", "on"))));
        }

        private static JsonObject BeamJson(GaussianBeam b) =>
            O("kind", "gaussian", "w0XM", b.W0X, "w0YM", b.W0Y, "zWaistXM", b.ZwX, "zWaistYM", b.ZwY, "zRayleighXM", b.ZrX, "zRayleighYM", b.ZrY);

        [Test(Reference = "an element's own beam equal to the tracked beam: the ray-matrix path gives the carried q and Gouy phase of the Ermakov path", Tolerance = "1e-9")]
        public void OwnBeamEqualToTracked_CarriesAsWithout()
        {
            var tracked = OwnBeamRun(null, 0.04, 0.5e-6, 100e-6);
            var beam = (GaussianBeam)tracked.Compiled.Elements[0].Nonlinear.Beam;
            var own = OwnBeamRun(BeamJson(beam), 0.04, 0.5e-6, 100e-6);
            var a = tracked.CarriedBeams["cell"]; var b = own.CarriedBeams["cell"];
            var free = tracked.Compiled.Elements[0].BeamOut;
            Assert.Greater((a.Qx - free.Qx).Magnitude / free.Qx.Magnitude, 1e-2, "set-up: the lens changes the beam");
            Assert.Less((a.Qx - b.Qx).Magnitude / a.Qx.Magnitude, 1e-9, "q, x");
            Assert.Less((a.Qy - b.Qy).Magnitude / a.Qy.Magnitude, 1e-9, "q, y");
            Assert.Close(a.GouyRad, b.GouyRad, 0, 1e-9, "Gouy phase");
            Assert.True(own.Records[0].Notes.Any(nt => nt.Contains("own beam") && nt.Contains("arrives")), "a note says which lens acts on which beam");
        }

        [Test(Reference = "thin Kerr lens of the own beam on the arriving beam: change of the wavefront curvature 1/R against free propagation = -1/f, 1/f = c n2 L I0 / (n w_own^2), I0 = 2 P / (pi w_own^2)", Tolerance = "1e-3 (O(L / zR))")]
        public void OwnBeam_ThinElement_IsAThinKerrLensOnTheArrivingBeam()
        {
            double n = 1.45, n2 = 2.7e-20, wOwn = 100e-6, L = 20e-6;
            var r = OwnBeamRun(O("kind", "gaussian", "w0M", wOwn, "zWaistM", 0.0), L, 0.5e-6, 200e-6);
            var ce = r.Compiled.Elements[0];
            double p = r.Records[0].Values["kerrLensPowerW"], i0 = 2 * p / (Math.PI * wOwn * wOwn);
            double invF = n2 * L * i0 / (n * wOwn * wOwn);
            var free = ce.BeamIn.Qx + L / n;
            double change = ((1 / r.CarriedBeams["cell"].Qx).Real - (1 / free).Real) / n;
            Assert.Close(-invF, change, 1e-3, 0, "change of 1/R");
        }

        private static IEnumerable<Engine.ElementRecord> Records(RunResult r) => r.Records;
        private static JsonObject Mode(JsonObject r, string key) => r.GetObject(key);
    }
}
