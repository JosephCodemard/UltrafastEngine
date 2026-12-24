// GpuFieldTests.cs -- the carrier-resolved (real-field) element on a device (plugins/gpu/src/FieldStepper.cs) against the CPU
// (Physics.FieldProblem): parity in double, the refusals, and the single-precision criteria. Part of GpuTests.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Plugins.Gpu;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    public partial class GpuTests
    {
        /// <summary>A silica plate in carrier-resolved mode: 800 nm, 3 uJ in a 100 um beam, 20 fs.</summary>
        private static RunResult FieldPlate(JsonObject compute, JsonObject keys = null, double fwhmS = 20e-15, bool rk4 = false,
            bool steepening = true, double energyJ = 3e-6)
        {
            var el = O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-4, "beam", O("kind", "constant", "radiusM", 100e-6));
            if (keys != null) foreach (var kv in keys) el.Set(kv.Key, kv.Value);
            var sys = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "field", "elements", A(el)));
            var run = O("format", "ultrafast-run", "version", 2,
                "pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", fwhmS, "energyJ", energyJ),
                "grid", O("auto", false, "n", 2048, "windowS", 1e-12), "compute", compute,
                "physics", O("fieldMode", "carrier", "selfSteepening", steepening));
            if (rk4) run.Set("stepper", O("method", "rk4ip"));
            return Simulation.Run(sys, Specs.RunSpec.FromJson(run));
        }

        /// <summary>Carrier-resolved chi(2) in a dispersionless crystal (n = 2): quasi-phase matched, or with a THz split.</summary>
        private static RunResult FieldChi2(JsonObject compute, bool thz, bool chi2 = true)
        {
            var el = O("id", "x", "type", "bulk", "material", "m", "lengthM", thz ? 1e-3 : 2e-4, "beam", O("kind", "constant", "areaM2", 4e-9));
            if (chi2) el.Set("timeResponse", thz ? O("kind", "chi2", "deffPmPerV", 2.0) : O("kind", "chi2", "deffPmPerV", 2.0, "periodM", 6e-5));
            var sys = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "chi2",
                "materials", O("m", FlatMaterial(thz ? 0 : 2e-20, 2.0)), "elements", A(el)));
            var physics = O("fieldMode", "carrier", "raman", false, "selfSteepening", true);
            if (thz) physics.Set("thzSplitHz", 10e12);
            var run = O("format", "ultrafast-run", "version", 2,
                "pulse", O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", thz ? 200e-15 : 50e-15, "energyJ", thz ? 2e-6 : 4e-7),
                "grid", O("auto", false, "n", thz ? 4096 : 2048, "windowS", thz ? 8e-12 : 1.5e-12), "compute", compute, "physics", physics);
            return Simulation.Run(sys, Specs.RunSpec.FromJson(run));
        }

        private static JsonObject FieldExpression() => O("timeResponse", O("kind", "expression",
            "expr", "4e-21*I_inst + 1e-30*E*abs(E)/Aeff*cos(2e14*(t_lab - t_arrival)) + 2e-21*I + 1e-7*F", "carrierResolved", true));

        private static RunResult FieldGas(JsonObject compute)
        {
            var sys = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "gas",
                "materials", O("g", O("gas", O("species", "N2", "pressureBar", 1.0))),
                "elements", A(O("id", "cell", "type", "bulk", "material", "g", "lengthM", 1.0, "beam", O("kind", "constant", "areaM2", 2e-8)))));
            var run = O("format", "ultrafast-run", "version", 2,
                "pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 100e-15, "energyJ", 60e-6),
                "grid", O("auto", false, "n", 2048, "windowS", 4e-12), "compute", compute, "physics", O("fieldMode", "carrier", "selfSteepening", true));
            return Simulation.Run(sys, Specs.RunSpec.FromJson(run));
        }

        private static RunResult FieldAreaFibre(JsonObject compute, bool table, double shockTimeS = 0)
        {
            var el = O("id", "f", "type", "fiber", "lengthM", 0.02, "betasPsKm", new[] { -20.0, 0.1 }, "n2", 2.6e-20, "raman", "silica");
            if (table) el.Set("effectiveArea", O("wavelengthsM", new[] { 1000e-9, 1300e-9, 1550e-9, 1800e-9, 2500e-9 }, "areasM2", new[] { 25e-12, 36e-12, 50e-12, 66e-12, 120e-12 }));
            else el.Set("effectiveAreaM2", 50e-12);
            if (shockTimeS > 0) el.Set("shockTimeS", shockTimeS);
            var sys = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "f", "elements", A(el)));
            var run = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "sech2", "centerWavelengthM", 1550e-9, "durationFwhmS", 60e-15, "peakPowerW", 20000.0),
                "grid", O("auto", false, "n", 2048, "windowS", 3e-12), "compute", compute, "physics", O("fieldMode", "carrier", "selfSteepening", true),
                // fixed steps: the adaptive step path of this case differs by 5e-4 from its converged result on the CPU, which would hide the arithmetic
                "stepper", O("method", "rk4ip"));
            return Simulation.Run(sys, Specs.RunSpec.FromJson(run));
        }

        /// <summary>Name, run, and the run without the term under test (null: the Kerr plate itself), so that the comparison can tell.</summary>
        private static (string name, Func<JsonObject, RunResult> run, Func<JsonObject, RunResult> without)[] FieldCases()
        {
            var cases = new List<(string, Func<JsonObject, RunResult>, Func<JsonObject, RunResult>)>
            {
                ("SPM, Raman, self-steepening", c => FieldPlate(c), null),
                ("no self-steepening", c => FieldPlate(c, steepening: false), c => FieldPlate(c)),
                ("fibre with a shock time", c => FieldAreaFibre(c, false, 2e-15), c => FieldAreaFibre(c, false)),
                ("one-cycle pulse, rk4ip", c => FieldPlate(c, fwhmS: 5e-15, rk4: true, energyJ: 1e-6), null),
                ("expression of E, I_inst, t_lab, F", c => FieldPlate(c, FieldExpression()), c => FieldPlate(c)),
                ("chi(2), quasi-phase matched", c => FieldChi2(c, false), c => FieldChi2(c, false, false)),
                ("chi(2) with a THz split", c => FieldChi2(c, true), c => FieldChi2(c, true, false)),
                ("fibre effectiveArea", c => FieldAreaFibre(c, true), c => FieldAreaFibre(c, false)),
                ("n2Spectrum", c => FieldPlate(c, O("n2Spectrum", N2Table())), c => FieldPlate(c)),
                ("N2 rotational Raman", c => FieldGas(c), null)
            };
            foreach (var (name, keys) in HigherOrderCases) cases.Add((name, c => FieldPlate(c, keys()), c => FieldPlate(c)));
            return cases.ToArray();
        }

        [Test(Category = "gpu", Reference = "cross-check: the CPU solver (FieldProblem.Nonlinear: SPM, Raman, self-steepening and shock time, one-cycle pulse, user expression, chi(2) with QPM and with a THz split, effectiveArea, n2Spectrum, rotational Raman, n4, n6, saturation). CUDA unverified", Tolerance = "1e-09")]
        public void CarrierResolved_OnTheDevice_MatchesTheCpu()
        {
            foreach (var b in AllDevices())
                foreach (var (name, run, without) in FieldCases())
                {
                    var c = run(O("backend", "cpu")); var d = run(On(b));
                    string label = b.Name + " " + name;
                    Assert.True(OnDevice(d), label + " ran on the device: " + Notes(d));
                    double diff = Diff(d, c);
                    Console.WriteLine("    " + label + ": B " + c.Records[0].BIntegralRad.ToString("F3") + " rad, device vs CPU " + diff.ToString("E2") + ", steps " + c.Records[0].Steps.Accepted + " / " + d.Records[0].Steps.Accepted);
                    if (without != null) Assert.Greater(Diff(without(O("backend", "cpu")), c), 1e-6, label + ": the term changes the result, so the comparison can tell");
                    Assert.Less(diff, 1e-9, label + ": output field");
                    Assert.Close(c.Output.TotalEnergyJ(), d.Output.TotalEnergyJ(), 1e-9, 0, label + ": energy");
                    Assert.Close(c.Records[0].BIntegralRad, d.Records[0].BIntegralRad, 1e-9, 0, label + ": B-integral");
                    Assert.Equal(c.Records[0].Steps.Accepted, d.Records[0].Steps.Accepted, label + ": same steps");
                    if (c.Records[0].Values.TryGetValue("lowFrequencyEnergyJ", out double low))
                        Assert.Close(low, d.Records[0].Values["lowFrequencyEnergyJ"], 1e-9, 0, label + ": low-frequency energy");
                }
        }

        [Test(Category = "gpu", Reference = "definition: a term without a device form keeps the carrier-resolved element on the CPU, bit for bit, with the reason", Tolerance = "bit identical")]
        public void CarrierResolved_Refusals_RunOnTheCpuWithANote()
        {
            var b = AllDevices()[0];
            var cases = new (string reason, Func<JsonObject, RunResult> run)[]
            {
                ("vector (x, y) carrier-resolved", c => FieldPlate(c, O("kerrAnisotropy", -1.2, "kerrCutAxis", A(0.0, 1.0, 1.0), "kerrAzimuthDeg", 17.0))),
                ("yudinIvanov", c => FieldPlasma(c, "argon", O("model", "ppt", "subCycle", "yudinIvanov", "skipNegligible", false))),
                ("n2Spectrum together with responses", c => FieldPlate(c, O("n4M4PerW2", -2e-37, "n2Spectrum", N2Table())))
            };
            foreach (var (reason, run) in cases)
            {
                var c = run(O("backend", "cpu")); var d = run(On(b));
                Assert.False(OnDevice(d), reason + ": stays on the CPU: " + Notes(d));
                Assert.True(Notes(d).Contains(reason), reason + ": the note says why: " + Notes(d));
                Assert.Less(Diff(d, c), 1e-15, reason + ": the CPU result");
            }
            // "auto" keeps a carrier-resolved plasma on the CPU (the gain is small); an explicit back-end runs it (the plasma tests)
            int device = b.Devices.First(x => x.Usable).Index;
            Func<JsonObject, RunResult> plasma = c => FieldPlasma(c, "argon", O("model", "ppt", "skipNegligible", false));
            var auto = plasma(O("backend", "auto", "device", device, "gpuMinPoints", 1));
            Assert.False(OnDevice(auto), "auto stays on the CPU: " + Notes(auto));
            Assert.True(Notes(auto).Contains("evaluated on the host"), "auto says why: " + Notes(auto));
            Assert.Less(Diff(auto, plasma(O("backend", "cpu"))), 1e-15, "auto: the CPU result");
        }

        [Test(Category = "gpu", Reference = "acceptance of single precision (energy 1e-6, spectrum L1 1e-4, B 1e-3 against the double CPU run) for carrier-resolved Kerr, Raman, n4 + n6 and saturation, chi(2), effectiveArea and n2Spectrum; a THz split is refused. CUDA unverified", Tolerance = "1e-6, 1e-4, 1e-3")]
        public void CarrierResolved_SinglePrecision_MeetsTheFp32Criteria()
        {
            var failures = new List<string>();
            foreach (var (name, run, _) in FieldCases())
            {
                if (name.Contains("expression") || name.Contains("rotational") || name.Contains("THz")) continue;
                MeetsFp32(run, name, failures);
            }
            Assert.True(failures.Count == 0, string.Join("; ", failures));
            foreach (var (b, dev) in SingleDevicesAndMetal())
            {
                var thz = FieldChi2(On(b, O("precision", "single", "device", dev)), true);
                bool fp64 = b.Devices.First(x => x.Index == dev).DoublePrecision;
                if (fp64) Assert.True(Notes(thz).Contains("precision not available for this carrier-resolved element"), b.Name + ": a THz split runs in double: " + Notes(thz));
                else Assert.True(!OnDevice(thz) && Notes(thz).Contains("needs double precision"), b.Name + ": a THz split runs on the CPU: " + Notes(thz));
            }
        }

        /// <summary>A carrier-resolved ionising element: fused silica (1 mm... 0.2 mm) or argon at 1 bar, optionally with a second colour
        /// and a THz split.</summary>
        private static RunResult FieldPlasma(JsonObject compute, string material, JsonObject ionization, bool twoColour = false, double energyJ = 0, double fwhmS = 20e-15)
        {
            bool gas = material == "argon";
            var el = O("id", "p", "type", "bulk", "material", material, "lengthM", gas ? 2e-3 : 2e-4,
                "beam", O("kind", "constant", "areaM2", gas ? 1e-8 : 4e-9), "ionization", ionization);
            var s = O("format", "ultrafast-system", "version", 2, "name", "field plasma", "elements", A(el));
            if (gas) s.Set("materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0))));
            var pulse = O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", fwhmS, "energyJ", energyJ > 0 ? energyJ : gas ? 3e-4 : 9e-6);
            if (twoColour) pulse.Set("secondColour", O("energyFraction", 0.1, "relativePhaseRad", 1.5708));
            var physics = O("fieldMode", "carrier", "selfSteepening", true, "raman", false);
            if (twoColour) physics.Set("thzSplitHz", 50e12);
            var run = O("format", "ultrafast-run", "version", 2, "pulse", pulse, "grid", O("auto", false, "n", 2048, "windowS", 1e-12), "compute", compute, "physics", physics,
                // fixed steps: a strongly ionising case's adaptive step path moves by 2e-6 on the CPU itself under a 1e-13 change of the input energy
                "stepper", O("method", "rk4ip"));
            return Simulation.Run(Systems.SystemDescription.FromJson(s), Specs.RunSpec.FromJson(run));
        }

        private static (string name, bool single, Func<JsonObject, RunResult> run)[] FieldPlasmaCases() => new (string, bool, Func<JsonObject, RunResult>)[]
        {
            ("fused silica Keldysh", true, c => FieldPlasma(c, "FusedSilica", O("model", "keldysh", "skipNegligible", false))),
            ("argon PPT, quasi-static crest booking", true, c => FieldPlasma(c, "argon", O("model", "ppt", "skipNegligible", false))),
            ("argon PPT, Drude at the carrier", true, c => FieldPlasma(c, "argon", O("model", "ppt", "skipNegligible", false, "frequencyResolved", false))),
            ("fused silica electrons and holes", true, c => FieldPlasma(c, "FusedSilica", O("model", "keldysh", "skipNegligible", false, "holes", true, "electronMassRatio", 0.5, "holeMassRatio", 1.5))),
            ("argon two-colour with a THz split", false, c => FieldPlasma(c, "argon", O("model", "adk", "skipNegligible", false, "avalanche", false), true))
        };

        [Test(Category = "gpu", Reference = "acceptance of mixed precision (energy 1e-6, spectrum L1 1e-4, B 1e-3 against the double CPU run) for carrier-resolved Kerr with Raman, n4 + n6 and a plasma; CUDA unverified", Tolerance = "1e-6, 1e-4, 1e-3")]
        public void CarrierResolved_MixedPrecision_MeetsTheCriteria()
        {
            var cases = new (string name, Func<JsonObject, RunResult> run)[]
            {
                ("SPM, Raman, self-steepening", c => FieldPlate(c)),
                ("n4 + n6", c => FieldPlate(c, O("n4M4PerW2", -2e-37, "n6M6PerW3", 6e-54))),
                ("argon PPT plasma", c => FieldPlasma(c, "argon", O("model", "ppt", "skipNegligible", false)))
            };
            foreach (var b in AllDevices())
                foreach (var (name, run) in cases)
                {
                    var dbl = run(O("backend", "cpu")); var mix = run(On(b, O("precision", "mixed")));
                    Assert.True(OnDevice(mix) && Notes(mix).Contains(GpuBackend.MixedNote), b.Name + " " + name + ": mixed on the device: " + Notes(mix));
                    var (e, l1, _, _) = Fp32Metrics(dbl, mix);
                    Console.WriteLine("    " + b.Name + " " + name + ": energy " + e.ToString("E2") + ", L1 " + l1.ToString("E2"));
                    Assert.Less(e, 1e-6, name + ": energy");
                    Assert.Less(l1, 1e-4, name + ": spectrum");
                    Assert.Close(dbl.Records[0].BIntegralRad, mix.Records[0].BIntegralRad, 1e-3, 0, name + ": B-integral");
                }
        }

        [Test(Category = "gpu", Reference = "cross-check: the CPU solver (FieldProblem.Nonlinear with PlasmaResponse); the device computes the fields and the host the plasma with the same code (Keldysh, PPT with crest booking, carrier and frequency-resolved Drude, electrons and holes, two-colour THz). CUDA unverified", Tolerance = "1e-09")]
        public void CarrierResolved_Plasma_OnTheDevice_MatchesTheCpu()
        {
            foreach (var b in AllDevices())
                foreach (var (name, _, run) in FieldPlasmaCases())
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var c = run(O("backend", "cpu")); double tc = sw.Elapsed.TotalSeconds; var d = run(On(b));
                    string label = b.Name + " " + name;
                    Console.WriteLine("    " + label + ": CPU " + tc.ToString("F1") + " s, device " + (sw.Elapsed.TotalSeconds - tc).ToString("F1") + " s");
                    Assert.True(OnDevice(d), label + " ran on the device: " + Notes(d));
                    double rho = c.Records[0].Values["peakElectronDensityM3"], diff = Diff(d, c);
                    Console.WriteLine("    " + label + ": density " + rho.ToString("E3") + ", B " + c.Records[0].BIntegralRad.ToString("F3") + " rad, device vs CPU " + diff.ToString("E2") + ", steps " + c.Records[0].Steps.Accepted + " / " + d.Records[0].Steps.Accepted);
                    Assert.Greater(rho, 1e21, label + ": the pulse ionises");
                    Assert.Less(diff, 1e-9, label + ": output field");
                    Assert.Close(c.Output.TotalEnergyJ(), d.Output.TotalEnergyJ(), 1e-9, 0, label + ": energy");
                    Assert.Close(rho, d.Records[0].Values["peakElectronDensityM3"], 1e-9, 0, label + ": peak electron density");
                    // the union of the keys of both runs: a loss or value that only one side books counts as 0 on the other
                    foreach (var key in c.Records[0].LossJ.Keys.Union(d.Records[0].LossJ.Keys))
                        if (!key.Contains("numerical"))
                            Assert.Close(c.Records[0].LossJ.TryGetValue(key, out double lc) ? lc : 0, d.Records[0].LossJ.TryGetValue(key, out double ld) ? ld : 0,
                                1e-7, 1e-15 * c.Input.TotalEnergyJ(), label + ": loss " + key);
                    bool hasC = c.Records[0].Values.TryGetValue("lowFrequencyEnergyJ", out double lowC), hasD = d.Records[0].Values.TryGetValue("lowFrequencyEnergyJ", out double lowD);
                    if (hasC || hasD) Assert.Close(lowC, lowD, 1e-9, 0, label + ": low-frequency energy");
                    Assert.Equal(c.Records[0].Steps.Accepted, d.Records[0].Steps.Accepted, label + ": same steps");
                }
        }

        [Test(Category = "gpu", Reference = "acceptance of single precision (energy 1e-6, spectrum L1 1e-4, B 1e-3, peak density 1e-4 against the double CPU run) for the carrier-resolved plasma with the plasma on the host; CUDA unverified", Tolerance = "1e-6, 1e-4, 1e-3, 1e-4")]
        public void CarrierResolved_Plasma_SinglePrecision_MeetsTheFp32Criteria()
        {
            var failures = new List<string>();
            foreach (var (name, single, run) in FieldPlasmaCases())
            {
                if (!single) continue;
                var dbl = run(O("backend", "cpu"));
                double rho = dbl.Records[0].Values["peakElectronDensityM3"], bd = dbl.Records.Sum(x => x.BIntegralRad);
                foreach (var (b, dev) in SingleDevicesAndMetal())
                {
                    var one = run(On(b, O("precision", "single", "device", dev)));
                    string label = b.Name + " #" + dev + " " + name;
                    Assert.True(OnDevice(one) && Notes(one).Contains(GpuBackend.SingleNote), label + ": on the device in single precision: " + Notes(one));
                    var (e, l1, _, _) = Fp32Metrics(dbl, one);
                    double bs = one.Records.Sum(x => x.BIntegralRad), r1 = one.Records[0].Values["peakElectronDensityM3"], dr = Math.Abs(r1 - rho) / rho;
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "    {0}: energy {1:E2}, spectrum L1 {2:E2}, B {3:E2}, density {4:E2}", label, e, l1, Math.Abs(bs - bd) / bd, dr));
                    if (!(e < 1e-6 && l1 < 1e-4 && Math.Abs(bs - bd) <= 1e-3 * bd && dr <= 1e-4)) failures.Add(label + ": energy " + e.ToString("E2") + ", L1 " + l1.ToString("E2") + ", B " + bs + " / " + bd + ", density " + dr.ToString("E2"));
                }
            }
            Assert.True(failures.Count == 0, string.Join("; ", failures));
        }
    }
}
