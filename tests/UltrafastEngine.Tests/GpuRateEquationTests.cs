// GpuRateEquationTests.cs -- WP G5: rate-equation gain on the device (Numerics/RateEquationDevice.cs, plugins/gpu/src/RateKernels.cs) against the
// CPU code it mirrors: the fibre rate equations with forward / backward pumps and two-way ASE (sweeps, Newton), the gain crystal's cw pumping
// interval with the spectrally resolved inter-pulse ASE, its decay, the energy-model pass and the full-model pass, a regenerative-amplifier scan, and the fall-backs
// (busy slot, FP32-only device, Metal, the auto size threshold) that leave the CPU result unchanged.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Gain;
using UltrafastEngine.Numerics;
using UltrafastEngine.Plugins.Gpu;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("GPU back-ends: rate-equation gain against the CPU")]
    public class GpuRateEquationTests
    {
        const double H = GainMedium.H, C = GainMedium.C;

        private static GpuBackend Device()
        {
            foreach (GpuBackend b in new GpuBackend[] { GpuPlugin.Cuda, GpuPlugin.OpenCl })
                if (b.Unavailable == null && b.Devices.Any(d => d.Usable)) return b;
            Assert.Skip("no CUDA or OpenCL device with double precision (" + GpuPlugin.OpenCl.Unavailable + ")");
            return null;
        }

        private static int Fp64Index(GpuBackend b) => b.Devices.First(d => d.Usable).Index;

        private static JsonObject On(GpuBackend b, JsonObject extra = null)
        {
            var o = O("backend", b.Name, "gpuMinPoints", 1);
            if (extra != null) foreach (var kv in extra) o.Set(kv.Key, kv.Value);
            return o;
        }

        /// <summary>Run <paramref name="body"/> with the calling thread's compute back-end set as a run would set it.</summary>
        private static T With<T>(IComputeBackend backend, ComputeSettings settings, Func<T> body)
        {
            var pb = ComputeBackends.Current; var ps = ComputeBackends.Settings;
            ComputeBackends.Current = backend; ComputeBackends.Settings = settings;
            try { return body(); } finally { ComputeBackends.Current = pb; ComputeBackends.Settings = ps; }
        }

        private static string AllNotes(RunResult r) => string.Join(" | ", r.Records.SelectMany(x => x.Notes));

        private static double FieldDiff(RunResult a, RunResult b)
        {
            double e = 0, m = 0;
            foreach (var (x, y) in new[] { (a.Output.TemporalAx(), b.Output.TemporalAx()), (a.Output.TemporalAy(), b.Output.TemporalAy()) })
                for (int i = 0; i < x.Length; i++) { e = Math.Max(e, (x[i] - y[i]).Magnitude); m = Math.Max(m, y[i].Magnitude); }
            return m > 0 ? e / m : e;
        }

        /// <summary>Largest relative difference of two arrays, against the largest magnitude of the reference.</summary>
        private static double ArrayDiff(double[] a, double[] b)
        {
            Assert.Equal(a.Length, b.Length, "array length");
            double e = 0, m = 0;
            for (int i = 0; i < a.Length; i++) { e = Math.Max(e, Math.Abs(a[i] - b[i])); m = Math.Max(m, Math.Abs(b[i])); }
            return m > 0 ? e / m : e;
        }

        // ------------------------------------------------------------------------------------------ fibre rate equations

        const double Core = 6e-6, Nt = 6e25, Tau = 0.84e-3;
        static double Ad => Math.PI * Core * Core / 4;

        static FiberChannel Ch(string kind, double lambda, int dir, double gamma, double sa, double se, double powerW)
            => new FiberChannel { Kind = kind, NuHz = C / lambda, Direction = dir, Overlap = gamma, SigmaA = sa, SigmaE = se, InputPhotonsPerS = powerW * lambda / (H * C) };

        /// <summary>The cases of FiberRateEquationTests: a counter-pumped saturated fibre (the sweeps oscillate, Newton finishes), two pumps both ways
        /// with two strong signals, and a counter-pumped fibre with 40 + 40 ASE bins and background loss.</summary>
        static IEnumerable<(string Name, Func<FiberRateEquations> Make)> FiberCases()
        {
            yield return ("counter-pumped 976 nm, 4 m, 1.5 W (Newton)", () =>
            {
                var re = new FiberRateEquations(4.0, Ad, Nt, Tau, 200);
                re.Channels.Add(Ch("pump", 976e-9, -1, 0.75, 2.6e-24, 2.6e-24, 1.5));
                re.Channels.Add(Ch("signal", 1035e-9, 1, 0.8, 0.03e-24, 0.55e-24, 1e-3));
                return re;
            });
            yield return ("pumps both ways, two saturated signals", () =>
            {
                var re = new FiberRateEquations(2.0, Ad, Nt, Tau, 200);
                re.Channels.Add(Ch("pump", 976e-9, 1, 0.75, 2.6e-24, 2.6e-24, 0.5));
                re.Channels.Add(Ch("pump", 915e-9, -1, 0.75, 0.7e-24, 0.02e-24, 0.8));
                re.Channels.Add(Ch("signal", 1030e-9, 1, 0.8, 0.04e-24, 0.6e-24, 0.05));
                re.Channels.Add(Ch("signal", 1064e-9, 1, 0.8, 0.005e-24, 0.25e-24, 0.02));
                return re;
            });
            foreach (int m in new[] { 40, 160 })
            yield return ("counter-pumped with " + m + " + " + m + " ASE bins and loss", () =>
            {
                var re = new FiberRateEquations(4.0, Ad, Nt, Tau, m > 100 ? 60 : 120);
                re.Channels.Add(Ch("pump", 976e-9, -1, 0.75, 2.6e-24, 2.6e-24, 1.5));
                re.Channels.Add(Ch("signal", 1035e-9, 1, 0.8, 0.03e-24, 0.55e-24, 1e-3));
                var med = GainMedium.Get("Yb:silica");
                double nuLo = C / 1120e-9, nuHi = C / 990e-9; double dnu = (nuHi - nuLo) / m;   // 160 + 160: more channels than a work group has items
                foreach (int dir in new[] { 1, -1 })
                    for (int i = 0; i < m; i++)
                    {
                        double nu = nuLo + (i + 0.5) * dnu, w = 2 * Math.PI * nu;
                        re.Channels.Add(new FiberChannel { Kind = dir > 0 ? "aseForward" : "aseBackward", NuHz = nu, Direction = dir, Overlap = 0.8, SigmaA = med.SigmaA(w), SigmaE = med.SigmaE(w), LossPerM = 0.01, SourceBandwidthHz = dnu });
                    }
                return re;
            });
        }

        [Test(Category = "gpu", Reference = "cross-check: the CPU solver of FiberRateEquations (sweeps with SolveSlice, Newton with the finite-difference Jacobian); W3's closed forms hold for both", Tolerance = "1e-9")]
        public void FiberRateEquations_SweepsNewtonAndAse_OnTheDevice_EqualTheCpu()
        {
            var b = Device();
            var set = new ComputeSettings { GpuMinPoints = 1 };
            foreach (var (name, make) in FiberCases())
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var cpu = make(); Assert.True(With(ComputeBackends.Get("cpu"), new ComputeSettings(), () => cpu.Solve(1e-13, 400)), name + ": CPU converged");
                double tCpu = sw.Elapsed.TotalSeconds; sw.Restart();
                long d0 = RateEquationDevices.DeviceCalls, c0 = RateEquationDevices.CpuCalls;
                var dev = make(); bool ok = With(b, set, () => dev.Solve(1e-13, 400));
                double tDev = sw.Elapsed.TotalSeconds;
                Assert.True(ok, name + ": device converged (" + RateEquationDevices.LastReason + ")");
                Assert.Greater(RateEquationDevices.DeviceCalls - d0, 2, name + ": sweeps and marches ran on the device");
                Assert.Equal(0L, RateEquationDevices.CpuCalls - c0, name + ": none handed back to the CPU (" + RateEquationDevices.LastReason + ")");
                Assert.Equal(cpu.NewtonIterations > 0, dev.NewtonIterations > 0, name + ": the same path (sweeps / Newton)");
                Assert.Less(cpu.N2.Zip(dev.N2, (x, y) => Math.Abs(x - y)).Max() / Nt, 1e-9, name + ": N2 / N_t");
                for (int k = 0; k < cpu.Channels.Count; k++)
                    Assert.Close(cpu.OutputPhotons(k), dev.OutputPhotons(k), 1e-9, 1e-12 * cpu.Channels.Max(c => c.InputPhotonsPerS), name + ": output of channel " + k + " (" + cpu.Channels[k].Kind + ")");
                Assert.Less(Math.Abs(dev.PhotonBalance().Residual), 1e-9, name + ": photon balance of the device solution");
                Console.WriteLine("    " + name + ": " + (dev.NewtonIterations > 0 ? "Newton " + dev.NewtonIterations : dev.Sweeps + " sweeps") + ", " + (RateEquationDevices.DeviceCalls - d0) + " device jobs; CPU " + tCpu.ToString("F2") + " s, " + b.Name + " " + tDev.ToString("F2") + " s");
            }
            Assert.True(FiberCases().Take(1).Select(c => { var r = c.Make(); r.Solve(1e-13, 400); return r.NewtonIterations; }).First() > 0, "the first case reaches Newton's method");
        }

        static SystemDescription FiberSys(JsonObject rate) => Sys(O("id", "amp", "type", "fiber", "lengthM", 2.5, "betasPsKm", new JsonArray(new JsonValue[] { 0.023 }),
            "modeFieldDiameterM", 7e-6, "n2", 2.6e-20, "lossDbPerKm", 20.0, "raman", false, "nonlinear", false, "rateEquations", rate));

        static JsonObject Rate(double pumpW, string dir) => O("medium", "Yb:silica", "dopedCoreDiameterM", 6e-6, "slices", 160, "pulseSlices", 8, "tolerance", 1e-13,
            "pumps", new JsonArray(new JsonValue[] { O("powerW", pumpW, "wavelengthM", 976e-9, "direction", dir) }), "ase", true);

        static JsonObject Seed(double energyJ) => O("shape", "sech2", "centerWavelengthM", 1035e-9, "durationFwhmS", 300e-15, "energyJ", energyJ, "repRateHz", 40e6);

        [Test(Category = "gpu", Reference = "cross-check: the CPU run of the fibre element with rateEquations (W3), forward and backward pump, two-way ASE", Tolerance = "1e-9")]
        public void FiberElement_RateEquations_OnTheDevice_EqualsTheCpu()
        {
            var b = Device();
            foreach (var dir in new[] { "forward", "backward" })
            {
                var sys = FiberSys(Rate(0.4, dir));
                var cpu = Go(sys, Spec(Seed(25e-12), O("physics", O("nonlinear", false), "compute", O("backend", "cpu"))));
                var dev = Go(sys, Spec(Seed(25e-12), O("physics", O("nonlinear", false), "compute", On(b))));
                Assert.False(AllNotes(cpu).Contains("rate equations on"), "the cpu back-end adds no note");
                Assert.True(AllNotes(dev).Contains("rate equations on the device") && !AllNotes(dev).Contains(" on the CPU"), dir + ": solved on the device: " + AllNotes(dev));
                Assert.Less(FieldDiff(dev, cpu), 1e-9, dir + ": output field");
                var vc = cpu.Records[0].Values; var vd = dev.Records[0].Values;
                foreach (var key in new[] { "rateGainDb", "signalOutputPowerW", "pumpOutputPowerW", "aseForwardPowerW", "aseBackwardPowerW", "meanInversionFraction" })
                    Assert.Close(vc[key], vd[key], 1e-9, 0, dir + ": " + key);
                foreach (var arr in new[] { "inversionFraction", "aseForwardSpectrumWPerHz", "aseBackwardSpectrumWPerHz" })
                    Assert.Less(ArrayDiff(dev.Records[0].Arrays.First(a => a.Name.EndsWith(arr)).Data, cpu.Records[0].Arrays.First(a => a.Name.EndsWith(arr)).Data), 1e-9, dir + ": " + arr);
            }
        }

        // ------------------------------------------------------------------------------------------ gain crystal and amplifiers

        /// <summary>A Yb:YAG crystal on a cartesian basis (several cells), cw pumped from both sides, with inter-pulse ASE.</summary>
        static GainCrystal Crystal(ITransverseBasis basis, bool ase = true, int passes = 2, int pol = 2)
        {
            var med = GainMedium.Get("Yb:YAG");
            var pump = new PumpSpec { Kind = "cw", PowerW = 250, WavelengthM = 940e-9, RadiusM = 0.4e-3, Profile = "tophat", Passes = passes };
            var gc = new GainCrystal(med, 0.008, 16, pump, 0.4e-3 * Math.Sqrt(2), basis, null);
            if (ase) gc.AseDepletion = new AseModel(gc, new AseSpec { Enabled = true, Points = 24, Polarizations = pol }, 1.82, 2 * Math.PI * C / 1030e-9);
            return gc;
        }

        [Test(Category = "gpu", Reference = "cross-check: GainCrystal.PumpCw (pump sweeps both ways, AseModel.Rates in both directions, sub-steps), Decay with ASE and FastPass on the CPU, 1-D and on a 6 x 6 cartesian basis", Tolerance = "1e-9")]
        public void GainCrystal_PumpAseDecayAndPass_OnTheDevice_EqualTheCpu()
        {
            var b = Device();
            var set = new ComputeSettings { GpuMinPoints = 1 };
            foreach (var (basis, ase, passes, pol) in new (ITransverseBasis, bool, int, int)[] { (null, true, 2, 2), (new CartesianBasis(6, 6, 0.6e-3, 0.6e-3), true, 2, 2), (null, false, 1, 2), (null, true, 1, 1) })
            {
                string what = (basis == null ? "1-D" : "cartesian 6 x 6") + (ase ? ", ASE " + pol + " pol." : ", no ASE") + ", " + passes + " pump pass(es)";
                var cpu = Crystal(basis, ase, passes, pol); var dev = Crystal(basis, ase, passes, pol);
                long d0 = RateEquationDevices.DeviceCalls;
                cpu.PumpCw(2e-3, 60, true);
                With(b, set, () => { dev.PumpCw(2e-3, 60, true); return 0; });
                Assert.Less(ArrayDiff(dev.N2, cpu.N2), 1e-9, what + ": N2 after cw pumping with ASE");
                Assert.Less(ArrayDiff(dev.AbsorbedPumpJ, cpu.AbsorbedPumpJ), 1e-9, what + ": absorbed pump per slice");
                cpu.Decay(0.5e-3);
                With(b, set, () => { dev.Decay(0.5e-3); return 0; });   // without ASE the plain exponential decay stays on the host
                Assert.Less(ArrayDiff(dev.N2, cpu.N2), 1e-9, what + ": N2 after the decay with ASE");
                var bins = cpu.MakeBins(Enumerable.Range(0, 64).Select(i => 2 * Math.PI * C / (1020e-9 + 0.3e-9 * i)).ToArray(), Enumerable.Range(0, 64).Select(i => 1e-4 * Math.Exp(-Math.Pow((i - 32) / 10.0, 2))).ToArray(), 48);
                int cell = basis == null ? 0 : cpu.AxisCell;
                double area = basis == null ? cpu.CellArea[0] : 1e-7;
                var ec = (double[])bins.Energy.Clone(); var ed = (double[])bins.Energy.Clone();
                double gc = cpu.FastPass(ec, bins, cell, area, true);
                double gd = With(b, set, () => dev.FastPass(ed, bins, cell, area, true));
                Assert.Greater(gc, 0, what + ": the pass gains energy");
                Assert.Close(gc, gd, 1e-9, 0, what + ": energy gained in the pass");
                Assert.Less(ArrayDiff(ed, ec), 1e-9, what + ": bin energies after the pass");
                Assert.Less(ArrayDiff(dev.N2, cpu.N2), 1e-9, what + ": N2 after the pass");
                Assert.Equal(ase ? 3L : 2L, RateEquationDevices.DeviceCalls - d0, what + ": the three jobs ran on the device (" + RateEquationDevices.LastReason + ")");
            }
        }

        [Test(Category = "gpu", Reference = "cross-check: GainCrystal.FastPass on the CPU, whose Frantz-Nodvik scale uses log1p / expm1 (GainBIntegralTests.FrantzNodvikScale_AtSmallFluence_MatchesItsSeries); a weak seed puts x = F / F_sat of the 16 slices between 1e-12 and 1e-5, where the plain ln(1 + G0 (e^x - 1)) and the old x < 1e-9 cut-off of uf_fn_scale were wrong by up to 3e-6 in the scale (the old kernel: 1.2e-7 of the energy gained at seed x 1e-7, measured; now 1e-15)", Tolerance = "1e-9 relative on the energy gained and the bin energies")]
        public void GainCrystal_FastPassAtSmallFluence_OnTheDevice_EqualsTheCpu()
        {
            var b = Device();
            var set = new ComputeSettings { GpuMinPoints = 1 };
            foreach (double scale in new[] { 1e-4, 1e-7, 1e-10 })
            {
                var cpu = Crystal(null, false, 1, 2); var dev = Crystal(null, false, 1, 2);
                cpu.PumpCw(2e-3, 60, true);
                With(b, set, () => { dev.PumpCw(2e-3, 60, true); return 0; });
                var bins = cpu.MakeBins(Enumerable.Range(0, 64).Select(i => 2 * Math.PI * C / (1020e-9 + 0.3e-9 * i)).ToArray(), Enumerable.Range(0, 64).Select(i => scale * 1e-4 * Math.Exp(-Math.Pow((i - 32) / 10.0, 2))).ToArray(), 48);
                double area = cpu.CellArea[0];
                var ec = (double[])bins.Energy.Clone(); var ed = (double[])bins.Energy.Clone();
                long d0 = RateEquationDevices.DeviceCalls;
                double gc = cpu.FastPass(ec, bins, 0, area, true);
                double gd = With(b, set, () => dev.FastPass(ed, bins, 0, area, true));
                Assert.Equal(1L, RateEquationDevices.DeviceCalls - d0, "seed x " + scale + ": the pass ran on the device (" + RateEquationDevices.LastReason + ")");
                Assert.Greater(gc, 0, "seed x " + scale + ": the pass gains energy");
                Console.WriteLine("    seed x " + scale.ToString("E0") + ": gained " + gc.ToString("E4") + " J, device vs CPU " + Math.Abs(gd / gc - 1).ToString("E2"));
                Assert.Close(gc, gd, 1e-9, 0, "seed x " + scale + ": energy gained in the pass");
                Assert.Less(ArrayDiff(ed, ec), 1e-9, "seed x " + scale + ": bin energies after the pass");
            }
        }

        static SystemDescription Regen(double pumpW) => Sys(O("id", "rg", "type", "amplifier", "geometry", "regenerative", "roundTrips", 14, "medium", "Yb:YAG", "lengthM", 0.006,
            "slices", 16, "modeRadiusM", 0.35e-3, "spm", false, "thermalLens", false, "repRateHz", 5e4,
            "pump", O("kind", "cw", "powerW", pumpW, "wavelengthM", 940e-9, "radiusM", 0.4e-3, "passes", 2),
            "cavity", O("lossPerRoundTrip", 0.06), "aseModel", O("enabled", true, "points", 24)));

        static Specs.RunSpec RegenRun(JsonObject compute) => Spec(Gauss(1030e-9, 1e-12, 1e-9), O("grid", O("auto", false, "n", 1024, "windowS", 40e-12), "compute", compute));

        [Test(Category = "gpu", Reference = "acceptance of G5: a regenerative-amplifier scan over the pump power (cw pump, steady state of the pulse train, inter-pulse ASE both ways, Frantz-Nodvik energy model) equals the CPU scan", Tolerance = "1e-9")]
        public void RegenerativeAmplifierScan_OnTheDevice_EqualsTheCpu()
        {
            var b = Device();
            // one point in full: field, values and arrays, and the note
            var cpu1 = Go(Regen(120), RegenRun(O("backend", "cpu")));
            long d0 = RateEquationDevices.DeviceCalls, c0 = RateEquationDevices.CpuCalls;
            var dev1 = Go(Regen(120), RegenRun(On(b)));
            Assert.Greater(RateEquationDevices.DeviceCalls - d0, 10, "pumping intervals and passes ran on the device");
            Assert.Equal(0L, RateEquationDevices.CpuCalls - c0, "none on the CPU (" + RateEquationDevices.LastReason + ")");
            Assert.True(AllNotes(dev1).Contains("rate equations on the device"), "the record says where: " + AllNotes(dev1));
            Assert.Greater(cpu1.Output.TotalEnergyJ(), 100 * cpu1.Input.TotalEnergyJ(), "a real amplifier");
            Assert.Greater(cpu1.Records[0].Values["aseDepletionFraction"], 1e-6, "the ASE depletes the inversion");
            Assert.Less(FieldDiff(dev1, cpu1), 1e-9, "output field");
            foreach (var key in new[] { "gain", "steadyStatePulses", "inversionFractionBefore", "inversionFractionAfter", "aseForwardPowerW", "absorbedPumpPowerW", "extractedEnergyJ" })
                Assert.Close(cpu1.Records[0].Values[key], dev1.Records[0].Values[key], 1e-9, 0, key);
            foreach (var arr in new[] { "energyVsPulse", "inversionBefore", "aseForwardSpectrumWPerHz" })
                Assert.Less(ArrayDiff(dev1.Records[0].Arrays.First(a => a.Name.EndsWith(arr)).Data, cpu1.Records[0].Arrays.First(a => a.Name.EndsWith(arr)).Data), 1e-9, arr);
            // the scan
            var study = Engine.StudySpec.FromJson(O("mode", "scan", "sampling", "grid", "parallel", 2, "outputs", new JsonArray(new JsonValue[] { "record:rg/gain", "record:rg/inversionFractionBefore", "record:rg/aseForwardPowerW", "pulse:end/peakPowerW" }),
                "parameters", new JsonArray(new JsonValue[] { O("path", "element:rg/pump/powerW", "min", 80.0, "max", 200.0, "points", 4) })));
            var sc = Engine.Studies.Run(Regen(120), RegenRun(O("backend", "cpu")), study);
            d0 = RateEquationDevices.DeviceCalls;
            var sd = Engine.Studies.Run(Regen(120), RegenRun(On(b)), study);
            Assert.Greater(RateEquationDevices.DeviceCalls - d0, 40, "the scan's points ran on the device");
            double worst = 0;
            for (int i = 0; i < 4; i++)
            {
                Assert.True(sc.Errors[i] == null && sd.Errors[i] == null, "point " + i + ": " + sc.Errors[i] + " / " + sd.Errors[i]);
                for (int k = 0; k < sc.Outputs[i].Length; k++)
                {
                    worst = Math.Max(worst, Math.Abs(sd.Outputs[i][k] - sc.Outputs[i][k]) / Math.Abs(sc.Outputs[i][k]));
                    Assert.Close(sc.Outputs[i][k], sd.Outputs[i][k], 1e-9, 0, "point " + i + " (" + sc.Parameters[i][0] + " W) " + sc.OutputNames[k]);
                }
            }
            Assert.Greater(sc.Outputs[3][0], sc.Outputs[0][0], "more pump, more gain");
            Console.WriteLine("    regenerative scan: worst relative difference " + worst.ToString("E2"));
        }

        // ------------------------------------------------------------------------------------------ full-model pass (M2)

        static (Complex[] X, Complex[] Y) Seed(Pulses.FrequencyGrid g, double scale, bool both)
        {
            var t = new Complex[g.N]; var u = new Complex[g.N];
            for (int i = 0; i < g.N; i++)
            {
                double x = (i - g.N / 2) * g.DTime / 0.6e-12;
                t[i] = Complex.FromPolarCoordinates(scale * Math.Exp(-x * x), 3.0 * x * x);      // chirped: the arrival groups differ
                u[i] = 0.4 * t[i];
            }
            return (SpectralTransform.TimeToFreq(t), both ? SpectralTransform.TimeToFreq(u) : null);
        }

        private static double Diff(Complex[] a, Complex[] b)
        {
            double e = 0, m = 0;
            for (int i = 0; i < a.Length; i++) { e = Math.Max(e, (a[i] - b[i]).Magnitude); m = Math.Max(m, b[i].Magnitude); }
            return m > 0 ? e / m : e;
        }

        [Test(Category = "gpu", Reference = "cross-check: GainCrystal.Pass1D and PassSpatial on the CPU (dispersive host, time-ordered Frantz-Nodvik gain of four arrival groups, ASE seed from the crystal's random sequence, SPM sub-steps; radial and cartesian transverse grids with an index and loss profile); the device kernels are unverified on CUDA", Tolerance = "1e-9")]
        public void FullModelPass_1DAndSpatial_MatchTheCpu()
        {
            var b = Device();
            var set = new ComputeSettings { GpuMinPoints = 1 };
            var host = Materials.MaterialLibrary.BuiltIn("YAG");
            var g = Pulses.FrequencyGrid.FromWavelengthWindow(1030e-9, 20e-12, 2048);
            // weak seed (log1p branch of the Frantz-Nodvik scale) and a saturating one, one and two polarisations, forwards and backwards
            foreach (var (scale, both, segments, ase, spm, reverse) in new[] { (1e-2, false, 1, false, false, false), (3e3, true, 4, true, true, false), (3e3, false, 4, false, true, true) })
            {
                string what = "1-D, seed " + scale + (both ? ", two polarisations" : "") + ", " + segments + " groups" + (ase ? ", ASE" : "") + (spm ? ", SPM" : "") + (reverse ? ", backwards" : "");
                var cpu = Crystal(null, false, 2); var dev = Crystal(null, false, 2);
                cpu.PumpCw(2e-3, 60, true); dev.PumpCw(2e-3, 60, true);
                if (ase) { cpu.Ase = new Random(5); dev.Ase = new Random(5); }
                var d = cpu.Prepare(g, host);
                var (cx, cy) = Seed(g, scale, both); var (dx, dy) = Seed(g, scale, both);
                double n2 = spm ? 6e-20 : 0;
                var sc = cpu.Pass1D(cx, cy, d, n2, segments, reverse);
                long d0 = RateEquationDevices.DeviceCalls;
                var sd = With(b, set, () => dev.Pass1D(dx, dy, d, n2, segments, reverse));
                Assert.Equal(1L, RateEquationDevices.DeviceCalls - d0, what + ": the pass ran on the device (" + RateEquationDevices.LastReason + ")");
                Assert.Less(Diff(dx, cx), 1e-9, what + ": x spectrum");
                if (both) Assert.Less(Diff(dy, cy), 1e-9, what + ": y spectrum");
                Assert.Less(ArrayDiff(dev.N2, cpu.N2), 1e-9, what + ": N2");
                Assert.Close(sc.EnergyGainedJ, sd.EnergyGainedJ, 1e-9, 1e-30, what + ": energy gained");
                Assert.Close(sc.PhotonsGained, sd.PhotonsGained, 1e-9, 1e-30, what + ": photons");
                // the seed energy is a sum of |a + z|^2 - |a|^2 over the bins: the difference of two numbers of the pulse's own size, so its rounding
                // scales with the pulse energy (eps E), not with the seed energy
                double pulseJ = 0; foreach (var z in cx) pulseJ += z.Magnitude * z.Magnitude * g.DTime / g.N;
                Console.WriteLine("      ASE seed " + sc.AseSeedJ.ToString("E3") + " J of a pulse of " + pulseJ.ToString("E3") + " J, device - CPU " + (sd.AseSeedJ - sc.AseSeedJ).ToString("E2") + " J");
                Assert.Close(sc.AseSeedJ, sd.AseSeedJ, 1e-9, 1e-14 * pulseJ, what + ": ASE seed energy");
                Assert.Close(sc.BIntegralRad, sd.BIntegralRad, 1e-9, 1e-12, what + ": B-integral");
                Console.WriteLine("    " + what + ": gain " + sc.EnergyGainedJ.ToString("E3") + " J, B " + sc.BIntegralRad.ToString("G3") + ", field difference " + Diff(dx, cx).ToString("E2"));
                // a second pass continues the random sequence on both sides
                cpu.Pass1D(cx, cy, d, n2, segments, reverse);
                With(b, set, () => dev.Pass1D(dx, dy, d, n2, segments, reverse));
                Assert.Less(Diff(dx, cx), 1e-9, what + ": second pass");
            }
            var gs = Pulses.FrequencyGrid.FromWavelengthWindow(1030e-9, 20e-12, 256);
            foreach (var basis in new ITransverseBasis[] { new CartesianBasis(16, 16, 1.5e-3, 1.5e-3), new RadialBasis(24, 1.5e-3) })
            {
                string what = basis.GetType().Name;
                var cpu = Crystal(basis, false, 2); var dev = Crystal(basis, false, 2);
                cpu.PumpCw(2e-3, 60, true); dev.PumpCw(2e-3, 60, true);
                var d = cpu.Prepare(gs, host);
                var (row, _) = Seed(gs, 3e8, false);
                var E = new Complex[basis.M * gs.N];
                for (int m = 0; m < basis.M; m++)
                {
                    double r2 = basis.X[m] * basis.X[m] + basis.Y[m] * basis.Y[m], a = Math.Exp(-r2 / (0.5e-3 * 0.5e-3));
                    for (int i = 0; i < gs.N; i++) E[m * gs.N + i] = a * row[i];
                }
                basis.ToK(E, gs.N);
                var half = new Complex[E.Length];
                for (int m = 0; m < basis.M; m++)
                    for (int i = 0; i < gs.N; i++) half[m * gs.N + i] = Complex.FromPolarCoordinates(1, (d.KRel[i] - basis.K2[m] / (2 * d.K0)) * cpu.Dz / 2);
                var props = new Models.SpatialProperties { IndexChange = new RadialZTableField(new[] { 0, 1e-3, 2e-3 }, new[] { 0.0 }, new[] { 2e-6, 1e-6, 0.0 }, "lens"), Absorption = new RadialZTableField(new[] { 0, 2e-3 }, new[] { 0.0 }, new[] { 3.0, 3.0 }, "loss") };
                var ec = (Complex[])E.Clone(); var ed = (Complex[])E.Clone();
                var sc = cpu.PassSpatial(ec, d, half, 6e-22, props, 3, false);
                long d0 = RateEquationDevices.DeviceCalls;
                var sd = With(b, set, () => dev.PassSpatial(ed, d, half, 6e-22, props, 3, false));
                Assert.Equal(1L, RateEquationDevices.DeviceCalls - d0, what + ": the pass ran on the device (" + RateEquationDevices.LastReason + ")");
                Assert.Less(Diff(ed, ec), 1e-9, what + ": field");
                Assert.Less(ArrayDiff(dev.N2, cpu.N2), 1e-9, what + ": N2");
                Assert.Close(sc.EnergyGainedJ, sd.EnergyGainedJ, 1e-9, 0, what + ": energy gained");
                Assert.Close(sc.PhotonsGained, sd.PhotonsGained, 1e-9, 0, what + ": photons");
                Assert.Close(sc.BIntegralRad, sd.BIntegralRad, 1e-9, 1e-12, what + ": B-integral");
                Assert.Greater(sc.BIntegralRad, 1e-4, what + ": SPM acts");
                Console.WriteLine("    " + what + ": gain " + sc.EnergyGainedJ.ToString("E3") + " J, B " + sc.BIntegralRad.ToString("G3") + ", field difference " + Diff(ed, ec).ToString("E2"));
            }
        }

        [Test(Category = "gpu", Slow = true, Reference = "cross-check and timing: the Ti:sapphire regenerative amplifier example (N = 524288, full-model passes) on the CPU and on the device; the device kernels are unverified on CUDA", Tolerance = "1e-9")]
        public void FullModelPass_TiSapphireRegenExample_MatchesTheCpuAndIsTimed()
        {
            var b = Device();
            string dir = System.IO.Path.Combine(SchemaTests.RepoRoot(), "docs", "examples", "LaserSystems", "ti-sapphire-regen");
            var sys = SystemDescription.Load(System.IO.Path.Combine(dir, "regen.ufs"));
            RunResult Run(JsonObject compute, out double seconds)
            {
                var run = (JsonObject)JsonValue.ParseFile(System.IO.Path.Combine(dir, "run.json"));
                run.Set("instruments", new JsonArray()); run.Set("compute", compute);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var r = Simulation.Run(sys, Specs.RunSpec.FromJson(run, dir));
                seconds = sw.Elapsed.TotalSeconds; return r;
            }
            var cpu = Run(O("backend", "cpu"), out double tc);
            long d0 = RateEquationDevices.DeviceCalls;
            var dev = Run(On(b), out double td);
            Assert.Greater(RateEquationDevices.DeviceCalls - d0, 0, "jobs ran on the device (" + RateEquationDevices.LastReason + "): " + AllNotes(dev));
            Assert.Less(FieldDiff(dev, cpu), 1e-9, "output field");
            var c = cpu.Records.First(x => x.Values.ContainsKey("gain")).Values; var v = dev.Records.First(x => x.Values.ContainsKey("gain")).Values;
            Assert.Close(c["gain"], v["gain"], 1e-9, 0, "gain");
            Console.WriteLine("    Ti:sapphire regen: CPU " + tc.ToString("F1") + " s, " + b.Name + " " + td.ToString("F1") + " s; " + AllNotes(dev));
        }

        // ------------------------------------------------------------------------------------------ fall-backs

        /// <summary>A GPU back-end with one fake FP32-only device (no hardware): it lists the device and never creates a context.</summary>
        private sealed class FakeFp32Backend : GpuBackend
        {
            public override string Name => "fakefp32g5";
            public override int Priority => 1;
            protected override string Discover(List<ComputeDeviceInfo> devices, List<string> notes)
            {
                devices.Add(new ComputeDeviceInfo { Backend = Name, Index = 0, Name = "Fake integrated GPU", MemoryBytes = 4L << 30, DoublePrecision = false, Usable = false });
                return null;
            }
            protected override bool SingleOnly(int index) => index == 0;
            protected override GpuContext CreateContext(int index) => throw new InvalidOperationException("fake device: no context");
        }

        private static void SameBits(RunResult a, RunResult b, string label)
        {
            var x = a.Output.TemporalAx(); var y = b.Output.TemporalAx();
            for (int i = 0; i < x.Length; i++) Assert.True(x[i] == y[i], label + ": the CPU result, bit for bit (sample " + i + ")");
            Assert.True(a.Records[0].Values["gain"] == b.Records[0].Values["gain"], label + ": gain, bit for bit");
        }

        [Test(Category = "gpu", Reference = "G5 fall-backs: a busy slot under auto, the auto size threshold, an FP32-only device and Metal (single only) leave the job to the CPU (the CPU result bit for bit) and say why; compute.precision mixed runs the jobs in double on the device and says so", Tolerance = "exact (fall-backs), 1e-9 (mixed)")]
        public void FallBacks_BusySlotFp32MetalAndAutoThreshold_RunOnTheCpu_MixedRunsInDouble()
        {
            var cpu = Go(Regen(120), RegenRun(O("backend", "cpu")));
            // an FP32-only device (fake, no hardware): a single run asks it and is told no
            var fake = new FakeFp32Backend();
            ComputeBackends.Register(fake);
            var f = Go(Regen(120), RegenRun(O("backend", fake.Name, "gpuMinPoints", 1, "precision", "single")));
            Assert.True(AllNotes(f).Contains("rate equations on the CPU") && AllNotes(f).Contains("has no double precision"), "FP32-only device: " + AllNotes(f));
            SameBits(f, cpu, "FP32-only device");
            var fd = Go(Regen(120), RegenRun(O("backend", fake.Name, "gpuMinPoints", 1)));
            Assert.True(AllNotes(fd).Contains("no device with double precision"), "a double run names the missing FP64: " + AllNotes(fd));
            SameBits(fd, cpu, "FP32-only device, double run");
            // Metal: single precision only, never takes the jobs silently
            var metal = GpuPlugin.Metal;
            if (metal.Unavailable == null)
            {
                var m = Go(Regen(120), RegenRun(O("backend", "metal", "gpuMinPoints", 1, "precision", "single")));
                Assert.True(AllNotes(m).Contains("rate equations on the CPU") && AllNotes(m).Contains("double precision"), "Metal: " + AllNotes(m));
                SameBits(m, cpu, "Metal");
            }
            else Console.WriteLine("    Metal not available here: " + metal.Unavailable);

            var b = Device(); int dev = Fp64Index(b);
            // a real FP32-only OpenCL device (the Apple GPU), when there is one
            int apple = b.Devices.Where(d => !d.DoublePrecision && b.SingleCapable(d.Index)).Select(d => d.Index).DefaultIfEmpty(-1).First();
            if (apple >= 0)
            {
                var a = Go(Regen(120), RegenRun(On(b, O("device", apple, "precision", "single"))));
                Assert.True(AllNotes(a).Contains("has no double precision"), "Apple GPU: " + AllNotes(a));
                SameBits(a, cpu, "Apple GPU (OpenCL)");
            }
            // auto with the FP64 device named: the 1-D amplifier is below the default size threshold
            var small = Go(Regen(120), RegenRun(O("backend", "auto", "device", dev)));
            Assert.True(AllNotes(small).Contains("small problem"), "auto threshold: " + AllNotes(small));
            SameBits(small, cpu, "auto, small");
            // a busy slot under auto (one slot, held by the test): the CPU runs every job
            // (every usable device of every back-end is held: with CUDA and OpenCL on one card, auto moves on to the second back-end
            // when the first is busy, which is right and not what this case tests; found on the RTX 3060 Ti, session 3c)
            var held = new List<IDisposable>();
            try
            {
                foreach (GpuBackend hb in new GpuBackend[] { GpuPlugin.Cuda, GpuPlugin.OpenCl })
                    if (hb.Unavailable == null)
                        foreach (var hd in hb.Devices.Where(x => x.Usable)) held.Add(hb.HoldSlot(hd.Index));
                var busy = Go(Regen(120), RegenRun(O("backend", "auto", "device", dev, "gpuMinPoints", 1, "deviceSlots", 1)));
                Assert.True(AllNotes(busy).Contains("all device slots busy") && AllNotes(busy).Contains("rate equations on the CPU"), "busy slot: " + AllNotes(busy));
                SameBits(busy, cpu, "busy slot");
            }
            finally { foreach (var h in held) h.Dispose(); }
            // the slot free again: the same auto run takes the device
            var auto = Go(Regen(120), RegenRun(O("backend", "auto", "device", dev, "gpuMinPoints", 1, "deviceSlots", 1)));
            Assert.True(AllNotes(auto).Contains("rate equations on the device"), "auto with a free slot: " + AllNotes(auto));
            Assert.Less(FieldDiff(auto, cpu), 1e-9, "auto on the device: output field");
            // mixed: the jobs run in double on the FP64 device, and the note says so
            var mixed = Go(Regen(120), RegenRun(On(b, O("device", dev, "precision", "mixed"))));
            Assert.True(AllNotes(mixed).Contains("rate equations on the device") && AllNotes(mixed).Contains("in double precision"), "mixed: " + AllNotes(mixed));
            Assert.Less(FieldDiff(mixed, cpu), 1e-9, "mixed: output field");
            Assert.Close(cpu.Records[0].Values["gain"], mixed.Records[0].Values["gain"], 1e-9, 0, "mixed: gain");
        }
    }
}
