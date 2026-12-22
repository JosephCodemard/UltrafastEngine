// CoatingChi2PropagationTests.cs -- the second harmonic of a coating's chi2 in the main field (`coating.nonlinear.chi2.secondHarmonic` "mainField",
// the default): the grid planner's second band, the harmonic acting on later elements, its transverse profile and the energy ledger.
// References: linear superposition and the elements' own transfer functions; the dispersion phase 2 k(omega) L - k(2 omega) L between a second
// harmonic and a fundamental in a slab (Boyd, Nonlinear Optics, sec. 2.3); I_2(r) proportional to I(r)^2 for a thin second-harmonic source.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: the second harmonic of chi2 propagated in the main field")]
    public class CoatingChi2PropagationTests
    {
        private const double Lam = 1030e-9, Area = 1e-8, W0 = 0.5e-3;
        private static readonly double Wc = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / Lam;

        private static JsonObject Mirror(string id, bool chi2, string mode = null, bool area = true)
        {
            var coating = O("kind", "stack", "designWavelengthM", Lam, "layers", A(O("n", 2.1, "name", "H", "qwot", 1.0), O("n", 1.45, "name", "L", "qwot", 1.0), O("n", 2.1, "name", "H", "qwot", 1.0)));
            if (chi2)
            {
                var c = O("layers", O("H", O("symmetry", "cinfv", "zzzMPerV", 2e-12, "zxxMPerV", 1e-12, "xzxMPerV", 1e-12)));
                if (mode != null) c.Set("secondHarmonic", mode);
                var nl = O("chi2", c);
                if (area) nl.Set("areaM2", Area);
                coating.Set("nonlinear", nl);
            }
            return O("id", id, "type", "mirror", "aoiDeg", 45.0, "planeOfIncidenceDeg", 90.0, "coating", coating);
        }

        private static JsonObject Slab(string id, double lengthM) => O("id", id, "type", "bulk", "material", "FusedSilica", "lengthM", lengthM);

        private static Specs.RunSpec Run1(int n = 1024, double windowS = 1e-12, int maxN = 0, double peakW = 1e15 * Area)
        {
            var grid = O("auto", false, "n", n, "windowS", windowS);
            if (maxN > 0) grid.Set("maxN", maxN);
            return Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", peakW),
                O("grid", grid, "physics", O("nonlinear", true, "selfSteepening", false, "raman", false)));
        }

        /// <summary>The bins of the second-harmonic band.</summary>
        private static List<int> Band(FrequencyGrid g) => Enumerable.Range(0, g.N).Where(i => g.OmegaAbsolute[i] >= CoatingChi2.BandSplit * g.CarrierOmega).ToList();
        private static double Peak(PulseField p, IEnumerable<int> bins) => bins.Max(i => Math.Max(p.Ax[i].Magnitude, p.Ay[i].Magnitude));
        private static double BandJ(PulseField p)
        {
            var b = new HashSet<int>(Band(p.Grid));
            return p.WithSpectrum(p.Ax.Select((z, i) => b.Contains(i) ? z : Complex.Zero).ToArray(), p.Ay.Select((z, i) => b.Contains(i) ? z : Complex.Zero).ToArray()).TotalEnergyJ();
        }
        private static void Closes(RunResult r)
        {
            foreach (var rec in r.Records)
                Assert.Close(rec.EnergyInJ - rec.EnergyOutJ, rec.LossJ.Values.Sum(), 0, 1e-11 * rec.EnergyInJ, "ledger of " + rec.Id);
        }

        [Test(Category = "coatings", Reference = "a linear plate multiplies the second harmonic by its own transfer function at 2 omega", Tolerance = "1e-12 of the second harmonic's largest amplitude")]
        public void SecondHarmonic_ThroughADispersivePlate_HasThePlatesTransfer()
        {
            var alone = Go(Sys(Mirror("m", true)), Run1()).Output;
            var through = Go(Sys(Mirror("m", true), Slab("w", 1e-3)), Run1()).Output;
            // the plate's transfer on this grid, from a linear run of the plate on the harmonic itself
            var g = alone.Grid;
            var silica = MaterialLibrary.BuiltIn("FusedSilica");
            var h = new BulkTerm(silica, 1e-3).Evaluate(OmegaAxis.FromGrid(g));
            var band = Band(g); double top = Peak(alone, band), worst = 0;
            Assert.Greater(top, 0, "there is a second harmonic");
            foreach (int i in band)
            {
                h.Get(i, out var xx, out var xy, out var yx, out var yy);
                worst = Math.Max(worst, (through.Ax[i] - (xx * alone.Ax[i] + xy * alone.Ay[i])).Magnitude / top);
                worst = Math.Max(worst, (through.Ay[i] - (yx * alone.Ax[i] + yy * alone.Ay[i])).Magnitude / top);
            }
            Console.WriteLine($"    worst {worst:E2}");
            Assert.Less(worst, 1e-12, "second harmonic times the plate at 2 omega");
        }

        [Test(Category = "coatings", Reference = "the same second-harmonic field whether it joins the main field or is kept as the by-product sh, also on a grid whose centre the planner moved", Tolerance = "1e-10 of the largest amplitude")]
        public void MainField_AndByProduct_GiveTheSameSecondHarmonic()
        {
            foreach (var (window, moved) in new[] { (1e-12, false), (2.048e-12, true) })
            {
                var main = Go(Sys(Mirror("m", true)), Run1(1024, window));
                var by = Go(Sys(Mirror("m", true, "byproduct")), Run1(1024, window)).At["m#sh"];
                var q = main.Output; var g = q.Grid;
                Assert.True(g.CarrierShifted == moved, "centre moved: " + moved);
                Assert.Close(Wc, g.ReportOmega, 1e-12, 0, "the carrier stays the fundamental");
                Assert.Close(g.DOmega, by.Grid.DOmega, 1e-12, 0, "same step");
                var band = Band(g); double top = Peak(q, band), worst = 0;
                Assert.Greater(top, 0, "there is a second harmonic");
                foreach (int j in band)
                {
                    int i = (int)Math.Round((g.OmegaAbsolute[j] - by.Grid.OmegaCenter) / g.DOmega) + g.N / 2;
                    Complex bx = i >= 0 && i < g.N ? by.Ax[i] : 0, byy = i >= 0 && i < g.N ? by.Ay[i] : 0;
                    worst = Math.Max(worst, Math.Max((q.Ax[j] - bx).Magnitude, (q.Ay[j] - byy).Magnitude) / top);
                }
                Console.WriteLine($"    N = {g.N}, centre moved {moved}: worst {worst:E2}");
                Assert.Less(worst, 1e-10, "same field");
                Closes(main);
                // the fundamental: the linear mirror's times sqrt(1 - share)
                var lin = Go(Sys(Mirror("m", false)), Run1(1024, window)).Output;
                double eta = main.Records[0].Values["coatingSecondHarmonicEfficiency"];
                Assert.Close(lin.TotalEnergyJ() * (1 - eta), q.TotalEnergyJ() - BandJ(q), 1e-9, 0, "fundamental");
            }
        }

        [Test(Category = "coatings", Reference = "two chi2 mirrors: the second harmonics add as fields; the second is driven by the fundamental the first left, |a|^2 (1 - eta_1)", Tolerance = "1e-10 of the largest amplitude; the ledger closes")]
        public void TwoMirrors_AddTheirSecondHarmonicsAsFields()
        {
            var both = Go(Sys(Mirror("a", true), Mirror("b", true)), Run1());
            var first = Go(Sys(Mirror("a", true), Mirror("b", false)), Run1());
            var second = Go(Sys(Mirror("a", false), Mirror("b", true)), Run1()).Output;
            double k2 = 1 - first.Records[0].Values["coatingSecondHarmonicEfficiency"];
            var g = both.Output.Grid; var band = Band(g);
            double top = Peak(both.Output, band), worst = 0;
            foreach (int i in band)
            {
                worst = Math.Max(worst, (both.Output.Ax[i] - (first.Output.Ax[i] + k2 * second.Ax[i])).Magnitude / top);
                worst = Math.Max(worst, (both.Output.Ay[i] - (first.Output.Ay[i] + k2 * second.Ay[i])).Magnitude / top);
            }
            Console.WriteLine($"    worst {worst:E2}");
            Assert.Less(worst, 1e-10, "coherent sum");
            Closes(both);
        }

        [Test(Category = "coatings", Reference = "between two second-harmonic sources a slab of length L turns their relative phase by (2 k(omega0) - k(2 omega0)) L (Boyd, Nonlinear Optics, sec. 2.3)", Tolerance = "2e-3 rad (the dispersion of the 100 fs pulse over 10 um is left out)")]
        public void RelativePhaseOfTwoSources_FollowsTheSlabsDispersion()
        {
            const double l = 10e-6;
            Complex Ratio(double length)
            {
                JsonObject[] Chain(bool first, bool second) => length > 0 ? new[] { Mirror("a", first), Slab("w", length), Mirror("b", second) } : new[] { Mirror("a", first), Mirror("b", second) };
                var one = Go(Sys(Chain(true, false)), Run1()).Output; var two = Go(Sys(Chain(false, true)), Run1()).Output;
                var g = one.Grid;
                int i = Enumerable.Range(0, g.N).OrderBy(j => Math.Abs(g.OmegaAbsolute[j] - 2 * g.CarrierOmega)).First();
                return two.Ay[i] / one.Ay[i];
            }
            var silica = MaterialLibrary.BuiltIn("FusedSilica");
            double want = 4 * Math.PI * l * (silica.IndexAt(Wc) - silica.IndexAt(2 * Wc)) / Lam;
            double got = (Ratio(l) / Ratio(0)).Phase;
            double diff = Math.IEEERemainder(got - want, 2 * Math.PI);
            Console.WriteLine($"    relative phase {got:F5} rad, (2 k(w) - k(2w)) L = {want:F5} rad");
            Assert.Greater(Math.Abs(Math.IEEERemainder(want, 2 * Math.PI)), 0.5, "the slab makes a visible phase");
            Assert.Close(0, diff, 0, 2e-3, "phase");
        }

        [Test(Category = "coatings", Reference = "later elements act on the second harmonic: a Kerr slab (envelope, carrier-resolved and radial) and a second mirror on a grid whose centre was moved; the thin slab leaves the harmonic's energy as the mirrors made it and the ledger closes", Tolerance = "harmonic energy 2 %; ledger 1e-11 of the input energy per element")]
        public void LaterNonlinearElements_TakeTheTwoBandField_AndTheLedgerCloses()
        {
            double Harmonic(PulseField p) => Enumerable.Range(0, p.Grid.N).Where(i => Math.Abs(p.Grid.OmegaAbsolute[i] / Wc - 2) < 0.2)
                .Sum(i => Math.Pow(p.Ax[i].Magnitude, 2) + Math.Pow(p.Ay[i].Magnitude, 2));
            var bare = Go(Sys(Mirror("m", true), Mirror("n", false)), Run1(2048, 4e-12));
            Assert.True(bare.Output.Grid.CarrierShifted, "the centre moved");
            foreach (var kind in new[] { "envelope", "carrier", "radial" })
            {
                var slab = Slab("w", 1e-5).Set("beam", O("kind", "constant", "areaM2", 1e-6));
                var run = Run1(2048, 4e-12);
                if (kind == "carrier") run = Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", 1e15 * Area),
                    O("grid", O("auto", false, "n", 2048, "windowS", 4e-12), "physics", O("nonlinear", true, "fieldMode", "carrier", "raman", false)));
                if (kind == "radial") slab = Slab("w", 1e-5).Set("transverse", O("model", "radial", "points", 24, "radiusM", 3e-3, "initialProfile", O("kind", "gaussian", "radiusM", W0)));
                var r = Go(Sys(Mirror("m", true), slab, Mirror("n", false)), run);
                Closes(r);
                Console.WriteLine($"    {kind}: harmonic {Harmonic(r.Output) / Harmonic(bare.Output):F5} of that without the slab");
                Assert.Close(Harmonic(bare.Output), Harmonic(r.Output), 2e-2, 0, kind + ": harmonic");
                Assert.True(r.At.ContainsKey("m#shBack") && !r.At.ContainsKey("m#sh"), "only the substrate-side harmonic is a by-product");
            }
        }

        [Test(Category = "coatings", Reference = "a thin second-harmonic source on a Gaussian beam: I_2(r) is proportional to I(r)^2, and its energy is that of one amplitude on a beam of half the area", Tolerance = "1e-8 of the on-axis amplitude for the shape; 1e-6 for the energy")]
        public void OnACarriedProfile_TheSecondHarmonicHasTheSquareOfTheFundamentalsShape()
        {
            var source = O("id", "src", "type", "gap", "lengthM", 0.0, "material", "Vacuum",
                "transverse", O("model", "radial", "points", 96, "radiusM", 4 * W0, "spectralSamples", 1, "initialProfile", O("kind", "gaussian", "radiusM", W0)));
            double peakW = 1e15 * Math.PI * W0 * W0 / 2;
            var input = Go(Sys(source), Run1(peakW: peakW)).Output;
            var main = Go(Sys(source, Mirror("m", true, area: false)), Run1(peakW: peakW));
            var by = Go(Sys(source, Mirror("m", true, "byproduct", area: false)), Run1(peakW: peakW)).At["m#sh"];
            var p = main.Output.Profile; int M = p.Basis.M, nf = p.Omega.Length;
            Assert.True(p.Exact && by.Profile.Exact, "exact profiles");
            var sh = Enumerable.Range(0, nf).Where(f => p.Omega[f] >= CoatingChi2.BandSplit * Wc).ToList();
            Assert.Greater(sh.Count, 7.5, "stored samples in the second-harmonic band");
            int fsh = sh.OrderBy(f => Math.Abs(p.Omega[f] - 2 * Wc)).First(), f1 = Enumerable.Range(0, nf).OrderBy(f => Math.Abs(p.Omega[f] - Wc)).First();
            var pb = by.Profile; int fb = Enumerable.Range(0, pb.Omega.Length).OrderBy(f => Math.Abs(pb.Omega[f] - 2 * Wc)).First();
            var pi = input.Profile; int fi = Enumerable.Range(0, pi.Omega.Length).OrderBy(f => Math.Abs(pi.Omega[f] - Wc)).First(), ni = pi.Omega.Length;
            double worst = 0;
            for (int m = 0; m < M; m++)
            {
                double f = pi.Data[m * ni + fi].Magnitude / pi.Data[fi].Magnitude, want = f * f;
                worst = Math.Max(worst, Math.Abs(p.Data[m * nf + fsh].Magnitude / p.Data[fsh].Magnitude - want));
                worst = Math.Max(worst, Math.Abs(pb.Data[m * pb.Omega.Length + fb].Magnitude / pb.Data[fb].Magnitude - want));
                worst = Math.Max(worst, Math.Abs(p.Data[m * nf + f1].Magnitude / p.Data[f1].Magnitude - f));
            }
            Console.WriteLine($"    shape: worst {worst:E2}; {sh.Count} samples in the second band");
            Assert.Less(worst, 1e-8, "shape");
            var flat = Go(Sys(Mirror("m", true)), Run1()).Records[0].Values["coatingSecondHarmonicJ"];   // 1e15 W/m^2 on 1e-8 m^2
            Assert.Close(flat / Area * (Math.PI * W0 * W0 / 2), main.Records[1].Values["coatingSecondHarmonicJ"], 1e-6, 0, "energy");
            Closes(main);
        }

        [Test(Category = "coatings", Reference = "stored transverse samples cover every separated band, whatever its share of the power", Tolerance = "at least 8 samples in a band that holds 1e-12 of the power; unchanged without a second band")]
        public void SampleBins_KeepsAWeakSecondBand()
        {
            var s = new double[1024];
            for (int i = 0; i < 1024; i++) s[i] = Math.Exp(-Math.Pow((i - 200) / 20.0, 2)) + 1e-12 * Math.Exp(-Math.Pow((i - 800) / 20.0, 2));
            var bins = TransverseOps.SampleBins(s, 48, 500);
            Assert.Greater(bins.Count(b => b >= 500), 7.5, "second band");
            Assert.Greater(bins.Count(b => b < 500), 30, "first band");
            Assert.True(TransverseOps.SampleBins(s, 48, -1).SequenceEqual(TransverseOps.SampleBins(s, 48)), "no split");
            Assert.True(TransverseOps.SampleBins(s, 48).All(b => b < 500), "without the split the weak band is not sampled");
        }

        [Test(Category = "coatings", Reference = "without chi2 (or with a zero one) the grid and the field are those of the linear mirror, bit for bit", Tolerance = "exact")]
        public void WithoutChi2_NothingChanges()
        {
            var zero = Mirror("m", false);
            zero.GetObject("coating").Set("nonlinear", O("areaM2", Area, "chi2", O("layers", O("H", O("symmetry", "cinfv")))));
            var a = Go(Sys(Mirror("m", false)), Run1(1024, 2.048e-12)).Output; var b = Go(Sys(zero), Run1(1024, 2.048e-12)).Output;
            Assert.True(!a.Grid.CarrierShifted && !b.Grid.CarrierShifted && a.Grid.SecondBandFromRad == 0 && a.Grid.CarrierOmega == a.Grid.OmegaCenter && b.Grid.OmegaCenter == a.Grid.OmegaCenter, "grid");
            Assert.True(a.Ax.SequenceEqual(b.Ax) && a.Ay.SequenceEqual(b.Ay), "field");
        }

        [Test(Category = "coatings", Reference = "the refusals of the propagated second harmonic: a grid above maxN, a fixed grid too coarse, the port sh", Tolerance = "messages")]
        public void Refusals()
        {
            string Message(SystemDescription s, Specs.RunSpec r)
            {
                try { Go(s, r); }
                catch (Exception ex) { return ex.Message; }
                throw new AssertionException("no refusal");
            }
            var auto = Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", 1e15 * Area), O("grid", O("maxN", 1024, "windowS", 20e-12)));
            var m1 = Message(Sys(Mirror("m", true)), auto);
            Assert.True(m1.Contains("the second harmonic needs the grid to reach") && m1.Contains("grid.maxN = 1024") && m1.Contains("\"byproduct\""), m1);
            var m2 = Message(Sys(Mirror("m", true)), Run1(1024, 4e-12));
            Assert.True(m2.Contains("grid.auto is false"), m2);
            var s = O("format", "ultrafast-system", "version", 2, "name", "chi2", "topology", "branched");
            s.Set("elements", A(Mirror("m", true).Set("next", O("out", "end", "sh", "w")), Slab("w", 1e-3).Set("next", "virtual")));
            var m3 = Message(SystemDescription.FromJson(s), Run1());
            Assert.True(m3.Contains("port \"sh\""), m3);
        }
    }
}
