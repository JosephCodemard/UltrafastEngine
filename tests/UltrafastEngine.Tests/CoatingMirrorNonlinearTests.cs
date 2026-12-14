// CoatingMirrorNonlinearTests.cs -- the nonlinear coating on a core mirror / interface (`coating.nonlinear`, Engine/CompilerCoatingNonlinear.cs,
// Engine/CoatingFaceSegment.cs, Physics/CoatingNonlinearSegment.cs): the core mirror against the fitting plugin's `coating` operator on the same
// stack (Level 1 Kerr, Level 1 and Level 1.5 carriers, s and p), a run of the core alone without any plugin, the linear mirror when n2 = 0, one stack
// solution and one warning for identical copies, the input errors, a mirror with a substrate model, the backward round trip of the Kerr part and
// B = k0 n2 Leff P / A with n2 Leff from the core weights solved here.
// References: the fitting operator (an independent JSON route to the same physics, validated against the sliced transfer matrix and the FDTD in
// CoatingNonlinearTests / CoatingCarrierReferenceTests); B = k0 n2 Leff P_peak / A (definition of the Level 1 B-integral); Kerr phase with -n2 is the
// inverse of +n2 (exact for the dispersionless segment).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: nonlinear coating on a core mirror or interface (coating.nonlinear)")]
    public class CoatingMirrorNonlinearTests
    {
        private const double Lam = 1030e-9, Area = 1e-8;

        /// <summary>12-pair quarter-wave layers at 1030 nm: H (n 2.1) and L (n 1.45), named.</summary>
        private static JsonArray Layers() => new JsonArray(Enumerable.Range(0, 25).Select(i => (JsonValue)(i % 2 == 0 ? O("n", 2.1, "name", "H", "qwot", 1.0) : O("n", 1.45, "name", "L", "qwot", 1.0))).ToArray());
        private static JsonObject N2() => O("H", 7e-19, "L", 2.5e-20);
        private static JsonObject Mats() => O("inc", O("index", O("kind", "constant", "value", 1.0)), "sub", O("index", O("kind", "constant", "value", 1.45)));
        private static JsonObject Carriers(string model) => O("material", "H", "order", 3, "sigmaK", 3e-37, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15, "model", model);

        private static SystemDescription Sys(JsonObject coatings, params JsonObject[] elements)
        {
            var s = O("format", "ultrafast-system", "version", 2, "name", "nonlinear mirror", "materials", Mats());
            if (coatings != null) s.Set("coatings", coatings);
            s.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(s);
        }
        private static JsonObject NlCoating(JsonObject nonlinear) { var c = O("kind", "stack", "designWavelengthM", Lam, "layers", Layers()); if (nonlinear != null) c.Set("nonlinear", nonlinear); return c; }
        private static JsonObject Nl(JsonObject carriers = null, bool ss = true) { var o = O("n2M2PerW", N2(), "areaM2", Area, "selfSteepening", ss); if (carriers != null) o.Set("carriers", carriers); return o; }
        private static JsonObject Mirror(string id, JsonValue coating, double aoiDeg, double poiDeg) =>
            O("id", id, "type", "mirror", "before", "inc", "after", "sub", "aoiDeg", aoiDeg, "planeOfIncidenceDeg", poiDeg, "coating", coating);
        private static JsonObject Operator(double aoiDeg, string pol, JsonObject carriers, bool ss = true, JsonObject n2 = null)
        {
            var op = O("kind", "coating", "stack", O("incident", "inc", "substrate", "sub", "designWavelengthM", Lam, "layers", Layers()), "n2M2PerW", n2 ?? N2(), "areaM2", Area,
                "aoiDeg", aoiDeg, "polarization", pol, "selfSteepening", ss);
            if (carriers != null) op.Set("carriers", carriers);
            var t = O("id", "m", "type", "transform"); t.Set("operators", A(op)); return t;
        }
        private static RunSpec Run(double peakW, int n = 4096, double window = 8e-12, JsonObject extra = null)
        {
            var e = O("grid", O("auto", false, "n", n, "windowS", window), "physics", O("raman", false), "stepper", O("tolerance", 1e-11));
            if (extra != null) foreach (var kv in extra) e.Set(kv.Key, kv.Value);
            return Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", peakW), e);
        }
        private static double MaxRel(Complex[] a, Complex[] b) { double m = a.Max(z => z.Magnitude), d = 0; for (int i = 0; i < a.Length; i++) d = Math.Max(d, (a[i] - b[i]).Magnitude); return d / m; }

        /// <summary>n2 Leff (m^3/W) of the stack at the carrier from the core weights, solved here from explicit layers.</summary>
        private static double N2Leff(double aoiDeg, bool p)
        {
            var H = FilmStack.Constant(2.1); var L = FilmStack.Constant(1.45); var layers = new List<FilmLayer>();
            for (int i = 0; i < 25; i++) { var m = i % 2 == 0 ? H : L; layers.Add(new FilmLayer { Material = m, ThicknessM = Lam / (4 * m.IndexAt(W(Lam))) }); }
            var n2 = Enumerable.Range(0, 25).Select(i => i % 2 == 0 ? 7e-19 : 2.5e-20).ToArray();
            return CoatingNonlinearity.Weights(FilmStack.Constant(1.0), FilmStack.Constant(1.45), layers, n2, aoiDeg * Math.PI / 180, p, W(Lam), new[] { W(Lam) }).N2LeffAtCarrier;
        }
        /// <summary>The peak power for a B of <paramref name="b"/> rad on the stack at normal incidence.</summary>
        private static double PeakFor(double b) => b * Area / (W(Lam) / C * N2Leff(0, false));

        [Test(Category = "coatings", Reference = "equivalence: the fitting plugin's coating operator (stack, n2M2PerW, carriers, aoiDeg, polarization) followed by its linear reflection, on the same stack, angle, n2 and carriers; x is s (planeOfIncidenceDeg 0) or p (90); Level 1 Kerr alone, Level 1 carriers, Level 1.5 carriers. At oblique incidence the two routes reference the frame (carrier phase, delay) to r_s + r_p and r_x: the ratio of their linear mirrors (n2 = 0) is applied", Tolerance = "1e-12 of the peak field; loss budget closes to 1e-12")]
        public void CoreMirror_EqualsTheFittingCoatingOperator_LevelOneAndOneAndAHalf_SAndP()
        {
            double p0 = PeakFor(0.4);
            var cases = new List<(string name, double aoi, string pol, JsonObject carriers)>
            {
                ("Kerr, normal incidence", 0, "s", null), ("Kerr, s at 45 deg", 45, "s", null), ("Kerr, p at 45 deg", 45, "p", null),
                ("Level 1 carriers, s at 0 deg", 0, "s", Carriers("level1")), ("Level 1.5 carriers, s at 45 deg", 45, "s", Carriers("level1.5")),
                ("Level 1.5 carriers, p at 45 deg", 45, "p", Carriers("level1.5")), ("Level 1 carriers, p at 30 deg", 30, "p", Carriers("level1")),
            };
            foreach (var (name, aoi, pol, carriers) in cases)
            {
                double poi = pol == "p" ? 90.0 : 0.0;
                var fit = Go(Sys(null, Operator(aoi, pol, carriers)), Run(p0));
                var core = Go(Sys(null, Mirror("m", NlCoating(Nl(carriers)), aoi, poi)), Run(p0));
                // the frame: a core mirror references its carrier phase and delay to the trace r_s + r_p (JonesTerm), the transform to r_x; at oblique
                // incidence the two frames differ by a constant phase and a delay, which the linear mirrors (n2 = 0) of both routes give exactly
                var fitLin = Go(Sys(null, Operator(aoi, pol, null, true, O("H", 0.0, "L", 0.0))), Run(p0));
                var coreLin = Go(Sys(null, Mirror("m", NlCoating(null), aoi, poi)), Run(p0));
                double pkLin = fitLin.Output.Ax.Max(z => z.Magnitude);
                var framed = new Complex[fit.Output.Grid.N];
                for (int i = 0; i < framed.Length; i++) framed[i] = fitLin.Output.Ax[i].Magnitude > 1e-6 * pkLin ? fit.Output.Ax[i] * coreLin.Output.Ax[i] / fitLin.Output.Ax[i] : core.Output.Ax[i];
                if (aoi == 0) Assert.Less(MaxRel(fit.Output.Ax, core.Output.Ax), 1e-12, name + ": the same frame at normal incidence, no correction");
                double d = Math.Max(MaxRel(framed, core.Output.Ax), core.Output.Ay.Max(z => z.Magnitude) / core.Output.Ax.Max(z => z.Magnitude));
                Console.WriteLine("    " + name + ": B = " + core.Records[0].BIntegralRad.ToString("G4") + ", field difference " + d.ToString("E2"));
                Assert.Greater(core.Records[0].BIntegralRad, 0.1, name + ": a real Kerr phase");
                Assert.Less(d, 1e-12, name + ": core mirror = fitting operator + its reflection");
                Assert.Close(fit.Records[0].BIntegralRad, core.Records[0].BIntegralRad, 1e-12, 0, name + ": B");
                foreach (var k in new[] { "coatingN2LeffM3PerW", "peakCarrierDensityM3", "freeCarrierAbsorbedJ" })
                    if (fit.Records[0].Values.ContainsKey(k)) Assert.Close(fit.Records[0].Values[k], core.Records[0].Values[k], 1e-12, 1e-300, name + ": " + k);
                double lost = core.Records[0].EnergyInJ - core.Output.TotalEnergyJ(), booked = core.Records[0].LossJ.Values.Sum();
                Assert.Close(lost, booked, 1e-12, 1e-12 * core.Records[0].EnergyInJ, name + ": loss budget closes");
                if (carriers != null) Assert.True(core.Records[0].LossJ.ContainsKey("absorption"), name + ": carrier absorption booked");
            }
        }

        [Test(Category = "coatings", Reference = "a coatings-only install: the core engine loaded on its own (an isolated load context, ULTRAFAST_NO_PLUGINS=1, no plugin assembly) runs a mirror with coating.nonlinear and gives the field of the full install", Tolerance = "identical (0)")]
        public void CoreMirror_RunsWithoutTheFittingPlugin()
        {
#if NET
            string dir = Path.Combine(Path.GetTempPath(), "uf-nlmirror-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var sysJ = O("format", "ultrafast-system", "version", 2, "name", "nonlinear mirror", "materials", Mats());
            sysJ.Set("elements", A(Mirror("m", NlCoating(Nl(Carriers("level1.5"))), 45, 0)));
            double p0 = PeakFor(0.4);
            var runJ = O("format", "ultrafast-run", "pulse", O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", p0),
                "grid", O("auto", false, "n", 2048, "windowS", 6e-12), "physics", O("raman", false), "stepper", O("tolerance", 1e-11));
            File.WriteAllText(Path.Combine(dir, "s.ufs"), sysJ.ToJson(true)); File.WriteAllText(Path.Combine(dir, "r.json"), runJ.ToJson(true));
            string prev = Environment.GetEnvironmentVariable("ULTRAFAST_NO_PLUGINS");
            var alc = new System.Runtime.Loader.AssemblyLoadContext("core-only", isCollectible: true);
            try
            {
                Environment.SetEnvironmentVariable("ULTRAFAST_NO_PLUGINS", "1");
                var core = alc.LoadFromAssemblyPath(typeof(Compiler).Assembly.Location);
                var sim = core.GetType("UltrafastEngine.Simulation") ?? core.GetTypes().First(t => t.Name == "Simulation" && t.GetMethod("RunFiles") != null);
                object res = sim.GetMethod("RunFiles").Invoke(null, new object[] { Path.Combine(dir, "s.ufs"), Path.Combine(dir, "r.json"), null, null, null });
                var pm = core.GetTypes().First(t => t.Name == "PluginManager");
                var plugins = (System.Collections.IEnumerable)pm.GetProperty("Plugins").GetValue(null);
                Assert.Equal(0, plugins.Cast<object>().Count(), "no plugin is loaded in the core-only engine");
                Assert.False(alc.Assemblies.Any(a => a.GetName().Name.IndexOf("Plugins", StringComparison.Ordinal) >= 0), "no plugin assembly in the core-only load context");
                var output = res.GetType().GetProperty("Output").GetValue(res);
                var ax = (Complex[])output.GetType().GetProperty("Ax").GetValue(output);
                var recs = (System.Collections.IList)res.GetType().GetProperty("Records").GetValue(res);
                double b = (double)recs[0].GetType().GetField("BIntegralRad").GetValue(recs[0]);
                var full = Go(SystemDescription.FromJson(sysJ), RunSpec.FromJson(runJ));
                Assert.Close(full.Records[0].BIntegralRad, b, 0, 0, "the same B");
                Assert.Close(0, MaxRel(full.Output.Ax, ax), 0, 0, "the same field");
                Assert.Greater(b, 0.1, "the coating's Kerr phase ran");
            }
            finally
            {
                Environment.SetEnvironmentVariable("ULTRAFAST_NO_PLUGINS", prev);
                alc.Unload();
                try { Directory.Delete(dir, true); } catch { }
            }
#else
            throw new SkipException("needs AssemblyLoadContext (net10.0)");
#endif
        }

        [Test(Category = "coatings", Reference = "no nonlinearity, no change: n2M2PerW 0 (and no carriers) gives the linear mirror bit for bit, without a segment; no \"nonlinear\" likewise", Tolerance = "exact")]
        public void ZeroN2_OrNoNonlinear_IsTheLinearMirrorBitForBit()
        {
            double p0 = PeakFor(0.4);
            var lin = Go(Sys(null, Mirror("m", NlCoating(null), 45, 0)), Run(p0));
            var zero = Go(Sys(null, Mirror("m", NlCoating(O("n2M2PerW", 0.0, "areaM2", Area)), 45, 0)), Run(p0));
            var cr = Compiler.Compile(Sys(null, Mirror("m", NlCoating(O("n2M2PerW", 0.0, "areaM2", Area)), 45, 0)), Run(p0));
            Assert.Equal(0, cr.Elements[0].FaceSegments.Count, "no segment for n2 = 0");
            for (int i = 0; i < lin.Output.Grid.N; i++) Assert.True(lin.Output.Ax[i] == zero.Output.Ax[i] && lin.Output.Ay[i] == zero.Output.Ay[i], "bin " + i);
            Assert.Close(0, zero.Records[0].BIntegralRad, 0, 0, "no B");
            var crN = Compiler.Compile(Sys(null, Mirror("m", NlCoating(Nl()), 45, 0)), Run(p0));
            Assert.Equal(1, crN.Elements[0].FaceSegments.Count, "a segment with n2");
            Assert.True(crN.Elements[0].Pre[crN.Elements[0].FaceSegments[0].AtPre] is InterfaceTerm, "the segment runs just before the reflection");
        }

        [Test(Category = "coatings", Reference = "consistency: 12 copies of one named nonlinear coating solve the stack once (core counter) and give the two-polarisation warning once (pulse at 30 deg between s and p, aoi 3 deg)", Tolerance = "exact counts")]
        public void IdenticalCopies_SolveTheStackOnce_AndWarnOnce()
        {
            var els = Enumerable.Range(0, 12).Select(i => Mirror("m" + i, (JsonValue)"hr", 3, 0)).ToArray();
            var pulse = O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", PeakFor(0.05), "polarization", O("angleDeg", 30.0));
            var spec = Spec(pulse, O("grid", O("auto", false, "n", 2048, "windowS", 6e-12), "physics", O("raman", false)));
            long s0 = CoatingNonlinearSegment.SolveCount, a0 = CoatingNonlinearSegment.AoiSolveCount;
            var r = Go(Sys(O("hr", NlCoating(Nl())), els), spec);
            Assert.Equal(1L, CoatingNonlinearSegment.SolveCount - s0, "one stack solution for 12 copies");
            Assert.Equal(1L, CoatingNonlinearSegment.AoiSolveCount - a0, "one s-p solution");
            Assert.Equal(1, r.Warnings.Count(w => w.Contains("two polarisations at aoiDeg")), "one two-polarisation warning: " + string.Join(" | ", r.Warnings));
            Assert.Greater(r.Records.Sum(x => x.BIntegralRad), 12 * 0.04, "every copy adds its B");
        }

        private static string CompileError(SystemDescription s)
        {
            try { Compiler.Compile(s, Run(1e3)); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        [Test(Category = "coatings", Reference = "input errors name the key, the kind or the mode; strict options refuse an unknown key inside coating.nonlinear", Tolerance = "exact (messages)")]
        public void Errors_NameTheKindTheModeAndTheKey()
        {
            string m = CompileError(Sys(null, Mirror("m", O("kind", "ideal", "R", 0.99, "nonlinear", Nl()), 0, 0)));
            Assert.True(m != null && m.Contains("nonlinear") && m.Contains("\"ideal\""), "ideal coating: " + m);
            m = CompileError(Sys(null, O("id", "s", "type", "interface", "before", "inc", "after", "sub", "mode", "refract", "coating", NlCoating(Nl()))));
            Assert.True(m != null && m.Contains("nonlinear") && m.Contains("\"refract\""), "refracting interface: " + m);
            m = CompileError(Sys(O("hr", NlCoating(Nl())), O("id", "b", "type", "bulk", "material", "sub", "lengthM", 1e-3, "faces", O("coating", "hr"))));
            Assert.True(m != null && m.Contains("nonlinear") && m.Contains("reflection"), "a face coating: " + m);
            m = CompileError(Sys(null, Mirror("m", NlCoating(O("n2M2PerW", O("X", 1e-19), "areaM2", Area)), 0, 0)));
            Assert.True(m != null && m.Contains("n2M2PerW") && m.Contains("\"X\"") && m.Contains("H"), "unknown layer: " + m);
            m = CompileError(Sys(null, Mirror("m", NlCoating(Nl(O("order", 3, "sigmaK", 1e-37))), 0, 0)));
            Assert.True(m != null && m.Contains("carriers") && m.Contains("material"), "carriers without material: " + m);
            m = CompileError(Sys(null, Mirror("m", NlCoating(Nl(O("material", "H", "order", 2.5, "sigmaK", 1e-37))), 0, 0)));
            Assert.True(m != null && m.Contains("order"), "fractional order: " + m);
            m = CompileError(Sys(null, Mirror("m", NlCoating(Nl(O("material", "H", "order", 3, "sigmaK", 1e-37, "model", "level2"))), 0, 0)));
            Assert.True(m != null && m.Contains("level1.5"), "unknown carrier model: " + m);
            // strict options: an unknown key inside nonlinear and inside carriers
            var bad = Nl(O("material", "H", "order", 3, "sigmaK", 1e-37, "sigma3", 1.0)); bad.Set("n2", 1e-19);
            var w = UltrafastEngine.Schema.Validator.CheckSystem(Sys(null, Mirror("m", NlCoating(bad), 0, 0)));
            Assert.True(w.Any(x => x.Contains("\"n2\"")) && w.Any(x => x.Contains("\"sigma3\"")), "unknown keys reported: " + string.Join("; ", w));
            var ok = UltrafastEngine.Schema.Validator.CheckSystem(Sys(null, Mirror("m", NlCoating(Nl(Carriers("level1.5"))), 0, 0)));
            Assert.False(ok.Any(x => x.Contains("nonlinear") || x.Contains("carriers") || x.Contains("\"name\"")), "declared keys accepted: " + string.Join("; ", ok));
        }

        [Test(Category = "coatings", Reference = "equivalence: a mirror with a substrate model (front stack, substrate echoes) and coating.nonlinear = the fitting operator's Kerr segment alone (linear false, the stack on the substrate material) followed by the linear mirror with the same substrate model: the reflectance R(omega) and its echoes are the linear mirror's", Tolerance = "1e-12 of the peak field")]
        public void MirrorWithSubstrateModel_KeepsTheLinearReflectance()
        {
            double p0 = PeakFor(0.4);
            var sub = O("material", "FusedSilica", "thicknessM", 1e-3, "backCoating", O("kind", "ideal", "R", 0.04));
            JsonObject M(JsonObject coating) { var m = O("id", "m", "type", "mirror", "before", "inc", "aoiDeg", 0.0, "coating", coating); m.Set("substrate", sub); return m; }
            var spec = Run(p0, 8192, 30e-12);
            var core = Go(Sys(null, M(NlCoating(Nl()))), spec);
            var op = O("kind", "coating", "stack", O("incident", "inc", "substrate", "FusedSilica", "designWavelengthM", Lam, "layers", Layers()), "n2M2PerW", N2(), "areaM2", Area, "linear", false);
            var t = O("id", "k", "type", "transform"); t.Set("operators", A(op));
            var reference = Go(Sys(null, t, M(NlCoating(null))), spec);
            double d = MaxRel(reference.Output.Ax, core.Output.Ax);
            Console.WriteLine("    field difference " + d.ToString("E2") + ", B " + core.Records[0].BIntegralRad.ToString("G4"));
            Assert.Greater(core.Records[0].BIntegralRad, 0.1, "a real Kerr phase");
            Assert.Less(d, 1e-12, "Kerr segment, then the linear mirror with its substrate");
            var cr = Compiler.Compile(Sys(null, M(NlCoating(Nl()))), spec);
            var crLin = Compiler.Compile(Sys(null, M(NlCoating(null))), spec);
            Assert.Equal(crLin.Elements[0].Pre.Count, cr.Elements[0].Pre.Count, "the same linear terms");
        }

        [Test(Category = "coatings", Reference = "the Kerr segment with -n2 Leff(omega) undoes the segment with +n2 Leff(omega) (dispersionless, energy-conserving rate; the stepper at tolerance 1e-12), and backward propagation of the whole mirror recovers the input", Tolerance = "1e-9 of the peak field (segment, same grid); whole mirror: 1e-6 in energy, 1e-4 in rms bandwidth (the backward route rebuilds the pulse from the output, whose reported carrier, the reference of the Level 1 weights, is the broadened output's; measured 2.5e-8 and 3e-5)")]
        public void BackwardKerr_RoundTrip_RecoversTheField()
        {
            double p0 = PeakFor(1.0);
            var spec = Run(p0, 4096, 8e-12, O("stepper", O("tolerance", 1e-12)));
            var sys = Sys(null, Mirror("m", NlCoating(Nl()), 30, 90));
            var cr = Compiler.Compile(sys, spec);
            var seg = cr.Elements[0].FaceSegments[0].Segment;
            var host = seg.Host(new Dictionary<string, double>(), new List<string>(), new List<string>());
            var ctx = new ActiveContext { Run = cr };
            var p = cr.Input;
            var q = seg.Execute(ctx, p, host, out _);
            Assert.Close(1.0 * N2Leff(30, true) / N2Leff(0, false), host.BIntegralRad, 1e-6, 0, "B of the forward segment (p at 30 deg)");
            var back = seg.Invert(q, host, ctx);
            Assert.Greater(MaxRel(p.Ax, q.Ax), 0.1, "the forward segment changed the field");
            Assert.Less(MaxRel(p.Ax, back.Ax), 1e-9, "segment round trip");
            // the whole mirror: forward, then backward from the output
            var fw = Go(sys, spec);
            var bspec = O("format", "ultrafast-run");
            bspec.Set("pulse", UltrafastEngine.Plugins.Fitting.BackwardPropagation.PulseJson(fw.Output, "end"));
            bspec.Set("backward", O("regularization", 1e-14));
            bspec.Set("grid", O("auto", false, "n", fw.Output.Grid.N, "windowS", fw.Output.Grid.N * fw.Output.Grid.DTime));
            bspec.Set("stepper", O("tolerance", 1e-12)); bspec.Set("physics", O("raman", false));
            var bw = Go(sys, RunSpec.FromJson(bspec));
            Assert.True(bw.Records[0].Notes.Any(n => n.Contains("nonlinear coating: Kerr phase undone")), "the backward record names the coating");
            // the backward route rebuilds the pulse from the output ("end") and inverts r(omega) with a Tikhonov filter; compared here by frame-free numbers
            double dE = Math.Abs(bw.Input.TotalEnergyJ() / fw.Input.TotalEnergyJ() - 1), dW = Math.Abs(RmsSpectralWidth(bw.Input) / RmsSpectralWidth(fw.Input) - 1);
            Console.WriteLine("    whole mirror: energy recovered to " + dE.ToString("E2") + ", rms spectral width to " + dW.ToString("E2") + " (forward broadening " + (RmsSpectralWidth(fw.Output) / RmsSpectralWidth(fw.Input)).ToString("G4") + "); reported carrier forward / backward - 1 = " + (bw.Input.Grid.ReportOmega / fw.Input.Grid.ReportOmega - 1).ToString("E2"));
            Assert.Greater(RmsSpectralWidth(fw.Output) / RmsSpectralWidth(fw.Input), 1.2, "the forward mirror broadened the spectrum");
            // the backward route rebuilds the pulse from the output, whose reported carrier (the reference of the Level 1 weights eta(z, omega_c)) is the
            // broadened output's: n2 Leff(omega) then differs slightly from the forward's, so the whole mirror is undone to a few 1e-5 (the segment alone, on
            // the same grid, to 1e-9 above)
            Assert.Less(dE, 1e-6, "input energy recovered");
            Assert.Less(dW, 1e-4, "input bandwidth recovered (the 81 % broadening undone)");
        }

        [Test(Category = "coatings", Reference = "definition of the Level 1 B-integral: B = k0 n2 Leff(omega_c) P_peak / A, n2 Leff from CoatingNonlinearity.Weights on explicit layers solved here; s and p at 45 deg", Tolerance = "1e-10")]
        public void BIntegral_IsK0N2LeffPeakPowerOverArea()
        {
            double p0 = PeakFor(0.3);
            foreach (var (aoi, pol) in new[] { (0.0, "s"), (45.0, "s"), (45.0, "p") })
            {
                var r = Go(Sys(null, Mirror("m", NlCoating(Nl()), aoi, pol == "p" ? 90.0 : 0.0)), Run(p0));
                double pk = PulseMetrics.TemporalPower(r.Input).Max();
                double expected = W(Lam) / C * N2Leff(aoi, pol == "p") * pk / Area;
                Assert.Close(expected, r.Records[0].BIntegralRad, 1e-10, 0, "B, " + pol + " at " + aoi + " deg");
                Assert.Close(N2Leff(aoi, pol == "p"), r.Records[0].Values["coatingN2LeffM3PerW"], 1e-10, 0, "n2 Leff reported");
            }
        }
    }
}
