using System;
using System.IO;
using System.Linq;
using UltrafastEngine.Instruments;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Polarisation: waveplates, Brewster windows, basis transport")]
    public class PolarizationTests
    {
        private static RunResult Through(string pol, params JsonObject[] els) =>
            Go(Sys(els), Spec(O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 50e-15, "energyJ", 1e-9, "polarization", pol)));

        [Test(Reference = "Jones calculus", Tolerance = "1e-09, 1e-06, 0.1 %")]
        public void Waveplates_RotateAndCirculariseAsExpected()
        {
            var hwp = Through("x", O("id", "hwp", "type", "waveplate", "plate", "half", "axisDeg", 22.5));
            var s = PulseMetrics.Summarize(hwp.Output);
            Assert.Close(1.0, s.S2, 1e-3, 0, "HWP at 22.5 deg: x -> +45 deg (S2 ~ 1; zero-order plate retardance varies across the spectrum)");
            var qwp = Through("x", O("id", "qwp", "type", "waveplate", "plate", "quarter", "axisDeg", 45.0));
            Assert.Close(1.0, Math.Abs(PulseMetrics.Summarize(qwp.Output).S3), 1e-3, 0, "QWP at 45 deg: circular");
            var rcp = Through("rcp");
            Assert.Close(1.0, PulseMetrics.Summarize(rcp.Output).S3, 1e-9, 0, "rcp input has S3 = +1");
            var pol = Through("x", O("id", "p", "type", "polarizer", "axisDeg", 90.0, "extinctionRatio", 1e4));
            Assert.Close(1e-4, pol.Output.TotalEnergyJ() / pol.Input.TotalEnergyJ(), 1e-6, 0, "crossed polariser leaks 1/ER");
            Assert.True(pol.Records[0].LossJ.ContainsKey("polarization"), "loss attributed to polarization");
        }

        [Test(Reference = "Fresnel equations (Born & Wolf 1.5): r_s = (cos i - n cos t)/(cos i + n cos t), r_p = (n cos i - cos t)/(n cos i + cos t); circular light reflected keeps the 90 deg phase but its amplitudes become |r_p|, |r_s|: |S3| = 2|r_s r_p|/(r_s^2 + r_p^2), |S1| = |r_s^2 - r_p^2|/(r_s^2 + r_p^2)", Tolerance = "1e-9")]
        public void CircularLight_ReflectedAtAnAngle_BecomesElliptical_AsFresnelSays()
        {
            // a question from a user: does circular light become elliptical on a mirror at non-zero incidence? Yes, when the mirror is a real
            // surface (here bare glass, n = 1.5); an ideal mirror (no coating) has r_s = r_p and keeps it circular
            var mats = O("g", O("index", O("kind", "constant", "value", 1.5)), "vac", O("index", O("kind", "constant", "value", 1.0)));
            foreach (double aoiDeg in new[] { 20.0, 45.0, 70.0 })
            {
                var s = O("format", "ultrafast-system", "version", 2, "name", "m", "materials", mats);
                s.Set("elements", A(O("id", "m", "type", "mirror", "aoiDeg", aoiDeg, "before", "vac", "after", "g")));
                var pulse = O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 200e-15, "energyJ", 1e-9, "polarization", "rcp");
                var r = Go(SystemDescription.FromJson(s), Spec(pulse));
                double i = aoiDeg * Math.PI / 180, t = Math.Asin(Math.Sin(i) / 1.5);
                double rs = (Math.Cos(i) - 1.5 * Math.Cos(t)) / (Math.Cos(i) + 1.5 * Math.Cos(t)), rp = (1.5 * Math.Cos(i) - Math.Cos(t)) / (1.5 * Math.Cos(i) + Math.Cos(t));
                double s0 = rs * rs + rp * rp;
                var o = PulseMetrics.Summarize(r.Output);
                Assert.Close(2 * Math.Abs(rs * rp) / s0, Math.Abs(o.S3), 1e-9, 0, aoiDeg + " deg: |S3| (ellipticity)");
                Assert.Close(Math.Abs(rs * rs - rp * rp) / s0, Math.Abs(o.S1), 1e-9, 0, aoiDeg + " deg: |S1| (axes along s and p)");
                Assert.Close(s0 / 2, r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ(), 1e-9, 0, aoiDeg + " deg: reflectance (R_s + R_p) / 2");
            }
            // the ideal mirror keeps circular light circular
            var ideal = Go(Sys(O("id", "m", "type", "mirror", "aoiDeg", 45.0)), Spec(O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 200e-15, "energyJ", 1e-9, "polarization", "rcp")));
            Assert.Close(1.0, Math.Abs(PulseMetrics.Summarize(ideal.Output).S3), 1e-12, 0, "ideal mirror: still circular");
        }

        [Test(Reference = "Fresnel equations at Brewster's angle", Tolerance = "1e-10, 1e-09")]
        public void BrewsterWindow_TransmitsPOnly()
        {
            double th = Math.Atan(1.5);
            var mats = O("glass", O("index", 1.5));
            var s = O("format", "ultrafast-system", "materials", mats);
            // fold in the x-z plane (default): s is y, so x is p-polarised
            s.Set("elements", A(O("id", "w1", "type", "interface", "before", "Vacuum", "after", "glass", "aoiRad", th)));
            var sys = SystemDescription.FromJson(s);
            var px = Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 50e-15, "energyJ", 1e-9, "polarization", "x")));
            var py = Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 50e-15, "energyJ", 1e-9, "polarization", "y")));
            Assert.Close(1.0, px.Output.TotalEnergyJ() / px.Input.TotalEnergyJ(), 1e-10, 0, "p transmission at Brewster");
            double rs = Math.Pow((Math.Cos(th) - 1.5 * Math.Cos(Math.Asin(Math.Sin(th) / 1.5))) / (Math.Cos(th) + 1.5 * Math.Cos(Math.Asin(Math.Sin(th) / 1.5))), 2);
            Assert.Close(1 - rs, py.Output.TotalEnergyJ() / py.Input.TotalEnergyJ(), 1e-9, 0, "s transmission at Brewster");
            Assert.True(px.Records[0].LossJ.Count == 0 || px.Records[0].LossJ.Values.All(v => Math.Abs(v) < 1e-20), "no loss for p");
        }

        [Test]
        public void BasisTracker_PeriscopeRotatesTheTransportedBasis()
        {
            var t = new BasisTracker();
            double r = 1 / Math.Sqrt(2);
            var b1 = t.Surface(new Vec3(0, 0, 1), new Vec3(0, 1, 0), new Vec3(0, -r, r));
            Assert.Close(1, Math.Abs(b1[0]), 1e-12, 0, "x is s-polarised at the first mirror");
            var b2 = t.Surface(new Vec3(0, 1, 0), new Vec3(1, 0, 0), new Vec3(r, -r, 0));
            Assert.Close(1, Math.Abs(b2[2]), 1e-12, 0, "transported x is p-polarised at the second mirror");
            Assert.Close(1, Math.Abs(t.U.Y), 1e-12, 0, "transported x now points along global y (image rotation)");
            Assert.Close(1, t.K.X, 1e-12, 0, "beam travels along +x");
        }
    }

    [TestArea("Loss budget and overrides")]
    public class LossAndOverrideTests
    {
        [Test(Reference = "clip 1 − exp(−2a²/w²), Fresnel 4 %", Tolerance = "1e-12, 1e-09, 3 %")]
        public void LossBudget_ClipFresnelScatterAddUp()
        {
            var mats = O("glass", O("index", 1.5));
            var s = O("format", "ultrafast-system", "materials", mats);
            double a = 1e-3, w = 1e-3;
            s.Set("elements", A(
                O("id", "ap", "type", "aperture", "radiusM", a, "beamRadiusM", w),
                O("id", "s1", "type", "interface", "before", "Vacuum", "after", "glass", "roughnessRmsM", 5e-9),
                O("id", "s2", "type", "interface", "before", "glass", "after", "Vacuum"),
                O("id", "f", "type", "filter", "filter", O("kind", "gaussian", "centerWavelengthM", 800e-9, "fwhmM", 40e-9))));
            var r = Go(SystemDescription.FromJson(s), Spec(Gauss(800e-9, 30e-15, 1e-6)));
            Assert.Close(1 - Math.Exp(-2 * a * a / (w * w)), r.Records[0].EnergyOutJ / r.Records[0].EnergyInJ, 1e-12, 0, "Gaussian clip");
            double total = r.Records.Sum(x => x.LossJ.Values.Sum());
            Assert.Close(r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ(), total, 1e-9, 0, "loss budget closes");
            var budget = r.SummaryJson().GetObject("lossBudget");
            foreach (var m in new[] { "clip", "fresnel", "scatter", "filter" }) Assert.True(budget.Has(m), "budget has " + m);
            Assert.Close(0.04, budget.GetObject("fresnel").GetDouble("energyJ", 0) / r.Records[1].EnergyInJ / 2, 0.03, 0, "~4 % per uncoated surface");
        }

        [Test]
        public void Overrides_PriorityAndProvenance()
        {
            var s = O("format", "ultrafast-system", "materials", O());
            s.Set("elements", A(O("id", "plate", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "constant", "radiusM", 1e-4))));
            s.Set("overrides", A(O("target", "element:plate", "property", "n2", "value", 1e-20)));
            var sys = SystemDescription.FromJson(s);
            var extra = O(); extra.Set("overrides", A(O("target", "element:plate", "property", "n2", "value", 3e-20), O("target", "element:typo", "property", "n2", "value", 1.0)));
            var c = Engine.Compiler.Compile(sys, Spec(Gauss(800e-9, 30e-15, 1e-9), extra));
            Assert.Close(3e-20, c.Elements[0].Nonlinear.Medium.N2, 0, 0, "run override wins");
            var p = c.Provenance.Entries.First(e => e.Target == "element:plate" && e.Property == "n2");
            Assert.Equal(ModelSource.RunOverride, p.Source, "n2 provenance");
            Assert.True(c.Warnings.Any(w => w.Contains("element:typo")), "unused override reported");
            // without overrides the built-in value is used and reported as a material default
            var c2 = Engine.Compiler.Compile(SystemDescription.FromJson(O("format", "ultrafast-system", "elements", A(O("id", "plate", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "constant", "radiusM", 1e-4))))), Spec(Gauss(800e-9, 30e-15, 1e-9)));
            Assert.Equal(ModelSource.MaterialDefault, c2.Provenance.Entries.First(e => e.Property == "n2").Source, "default provenance");
        }

        [Test]
        public void Overrides_MaterialIndexOverrideBeatsTracedData()
        {
            var wl = new[] { 1000e-9, 1030e-9, 1060e-9, 1090e-9 };
            var s = O("format", "ultrafast-system", "sampling", O("wavelengthsM", wl));
            s.Set("elements", A(O("id", "g", "type", "bulk", "material", "N-BK7", "lengthM", 0.01, "groupDelayS", new[] { 1e-10, 1e-10, 1e-10, 1e-10 })));
            var sys = SystemDescription.FromJson(s);
            var c1 = Engine.Compiler.Compile(sys, Spec(Gauss(1030e-9, 100e-15, 1e-9)));
            Assert.True(c1.Elements[0].Pre[0] is SampledGroupDelayTerm, "traced data used by default");
            var extra = O(); extra.Set("overrides", A(O("target", "material:N-BK7", "property", "index", "model", O("kind", "constant", "value", 1.6))));
            var c2 = Engine.Compiler.Compile(sys, Spec(Gauss(1030e-9, 100e-15, 1e-9), extra));
            Assert.True(c2.Elements[0].Pre[0] is BulkTerm, "material override -> material model");
            Assert.True(c2.Provenance.Entries.Any(e => e.Target == "material:N-BK7" && e.Property == "index" && e.Source == ModelSource.RunOverride), "material provenance");
        }

        [Test]
        public void SystemFile_RoundTripAndValidation()
        {
            var sys = PropagationTests.FlatKerrSystem(0.01);
            string path = Path.Combine(Path.GetTempPath(), "uf_" + Guid.NewGuid().ToString("N") + ".ufs");
            sys.Save(path);
            var back = SystemDescription.Load(path);
            File.Delete(path);
            Assert.Equal(sys.ToJson().ToJson(false), back.ToJson().ToJson(false), "round trip");
            Assert.True(Simulation.Validate(back).Ok, "valid system");
            var bad = Sys(O("id", "a", "type", "bulk", "material", "Unobtainium", "lengthM", 1.0), O("id", "a", "type", "warpDrive"));
            var rep = Simulation.Validate(bad);
            Assert.False(rep.Ok, "invalid system");
            Assert.True(rep.Errors.Any(e => e.Contains("duplicate")), "duplicate id reported");
            Assert.True(rep.Errors.Any(e => e.Contains("warpDrive")), "unknown type reported");
        }
    }

    [TestArea("Instruments: autocorrelators, spectrometer, compressor, polarimeter, d-scan")]
    public class InstrumentTests
    {
        private static InstrumentOutput Measure(string kind, RunResult r, JsonObject spec = null)
        {
            spec = spec ?? O(); spec.Set("kind", kind);
            var inst = InstrumentFactory.Create(spec);
            var o = new InstrumentOutput { Name = kind, Kind = kind, Location = "end" };
            inst.Measure(new InstrumentContext { Pulse = r.Output, Location = "end", Run = r, Spec = spec }, o);
            return o;
        }

        private static RunResult Free(JsonObject pulse) => Go(Sys(O("id", "p", "type", "probe")), Spec(pulse));

        private static InstrumentOutput MeasurePulse(string kind, RunResult r, System.Numerics.Complex[] ax, JsonObject spec)
        {
            spec.Set("kind", kind);
            var o = new InstrumentOutput { Name = kind, Kind = kind, Location = "end" };
            InstrumentFactory.Create(spec).Measure(new InstrumentContext { Pulse = r.Output.WithSpectrum(ax, r.Output.Ay), Location = "end", Run = r, Spec = spec }, o);
            return o;
        }

        private static double[] Arr(InstrumentOutput o, string name) => o.Arrays.First(a => a.Name == name || a.Name.EndsWith("_" + name)).Data;

        [Test(Reference = "the automatic spectrometer range ends where the tails beyond hold 5e-7 of the energy each (plus 8 bins and 10 %): a whole-bin quantity", Tolerance = "axis: one grid bin; readings on a common axis 1e-4")]
        public void Spectrometer_AutoRange_MovesByOneBinWhenTheWingCrossesTheThreshold_TheReadingDoesNot()
        {
            // Tutorial 8: a Metal single-precision run changed the -60 dB wing of the spectrum by about 1.6 %; the cumulative wing energy then
            // crossed the range threshold one grid bin earlier, the automatic axis moved by one bin (0.26 nm) and a point-by-point comparison of
            // the two readings differed by 1.5 % (L1), while on a common wavelength axis they agree to 3e-5. Here the low-frequency wing is
            // raised just enough to move the threshold by one bin.
            var r = Free(O("shape", "sech2", "centerWavelengthM", 1030e-9, "durationFwhmS", 220e-15, "energyJ", 1e-6));
            var a0 = r.Output.Ax; var sp = a0.Select(z => z.Real * z.Real + z.Imaginary * z.Imaginary).ToArray();
            int lo0 = PulseMetrics.SupportRange(sp, 1e-6, 8).Lo, cross = lo0 + 8;
            System.Numerics.Complex[] a1 = null; double raise = 1.0;
            for (int k = 0; k < 400 && a1 == null; k++)
            {
                raise *= 1.002;
                var trial = (System.Numerics.Complex[])a0.Clone(); var spT = (double[])sp.Clone();
                for (int i = 0; i <= cross; i++) { trial[i] *= Math.Sqrt(raise); spT[i] *= raise; }
                if (PulseMetrics.SupportRange(spT, 1e-6, 8).Lo != lo0) a1 = trial;
            }
            Assert.True(a1 != null && raise < 2.5, "a wing change below a factor 2.5 at -60 dB moves the range by a bin (raise " + raise.ToString("G4") + ")");
            var spec = O("resolutionM", 0.2e-9);
            var m0 = MeasurePulse("spectrometer", r, a0, Clone(spec)); var m1 = MeasurePulse("spectrometer", r, a1, Clone(spec));
            double[] l0 = Arr(m0, "wavelength_m"), y0 = Arr(m0, "spectrum"), l1 = Arr(m1, "wavelength_m"), y1 = Arr(m1, "spectrum");
            double binNm = 1030e-9 * 1030e-9 * r.Output.Grid.DOmega / (2 * Math.PI * C), shift = Math.Max(Math.Abs(l1[0] - l0[0]), Math.Abs(l1[l1.Length - 1] - l0[l0.Length - 1]));
            Assert.Greater(shift, 0.5 * binNm, "the automatic axis moves");
            Assert.Less(shift, 2.0 * binNm, "by about one grid bin");
            double pointwise = 0, common = 0, norm = 0;
            for (int i = 0; i < y0.Length; i++)
            {
                pointwise += Math.Abs(y1[i] - y0[i]); norm += Math.Abs(y0[i]);
                if (l0[i] >= l1[0] && l0[i] <= l1[l1.Length - 1]) common += Math.Abs(Tools.Interp(l1, y1, l0[i]) - y0[i]);
            }
            Assert.Greater(pointwise / norm, 1e-3, "point by point the two readings differ (different axes)");
            Assert.Less(common / norm, 1e-4, "on a common axis they agree (the floor, 4e-5, is the linear re-interpolation of one 2048-point reading onto the other axis)");
            var fixedRange = O("resolutionM", 0.2e-9, "rangeM", new[] { 1000e-9, 1060e-9 });
            var f0 = MeasurePulse("spectrometer", r, a0, Clone(fixedRange)); var f1 = MeasurePulse("spectrometer", r, a1, Clone(fixedRange));
            Assert.True(Arr(f0, "wavelength_m").SequenceEqual(Arr(f1, "wavelength_m")), "with rangeM the axis is fixed");
        }

        private static JsonObject Clone(JsonObject o) => JsonValue.Parse(o.ToJson(false)).AsObject();

        [Test(Reference = "autocorrelation widths: √2 x FWHM (Gaussian), sech² deconvolution; interferometric AC peak-to-background 8:1", Tolerance = "1 %, 2 %")]
        public void Autocorrelator_DeconvolutionFactors()
        {
            var g = Measure("autocorrelator", Free(Gauss(800e-9, 40e-15, 1e-9)));
            Assert.Close(40e-15 * Math.Sqrt(2), g.Values.GetDouble("acFwhmS", 0), 0.01, 0, "Gaussian AC = sqrt2 x FWHM");
            var s = Measure("autocorrelator", Free(O("shape", "sech2", "centerWavelengthM", 800e-9, "durationFwhmS", 40e-15, "energyJ", 1e-9)));
            Assert.Close(40e-15, s.Values.GetDouble("pulseFwhmSech2S", 0), 0.01, 0, "sech2 deconvolution");
            var iac = Measure("autocorrelator", Free(Gauss(800e-9, 20e-15, 1e-9)), O("type", "interferometric"));
            Assert.Close(8.0, iac.Values.GetDouble("peakToBackground", 0), 0.02, 0, "IAC 8:1");
        }

        [Test]
        public void Spectrometer_CompressorPolarimeterEnergy()
        {
            var r = Free(O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 100e-15, "energyJ", 2e-6, "repRateHz", 1e5, "chirp", O("gddS2", 20000e-30), "polarization", "rcp"));
            var sp = Measure("spectrometer", r, O("resolutionM", 0.0));
            double dnu = 0.441 / 100e-15, dl = 1030e-9 * 1030e-9 * dnu / C;
            Assert.Close(dl, sp.Values.GetDouble("fwhmM", 0), 0.01, 0, "spectral FWHM");
            Assert.Close(1030e-9, sp.Values.GetDouble("peakWavelengthM", 0), 2e-4, 0, "peak wavelength");
            var cp = Measure("compressor", r);
            Assert.Close(-20000e-30, cp.Values.GetDouble("compressorGddS2", 0), 0.01, 0, "compressor finds -GDD");
            Assert.Close(100e-15, cp.Values.GetDouble("compressedFwhmS", 0), 0.01, 0, "compressed to the transform limit");
            var pm = Measure("polarimeter", r);
            Assert.Close(1.0, pm.Values.GetDouble("s3", 0), 1e-9, 0, "S3");
            var em = Measure("energyMeter", r);
            Assert.Close(0.2, em.Values.GetDouble("averagePowerW", 0), 1e-9, 0, "average power");
        }

        /// <summary>After B = 40 rad of pure SPM the GDD-compressed pulse is ~25 times shorter than the input. The compressor
        /// searches on a compact copy whose time step only resolves the spectrum (a fifth of the compressed FWHM here);
        /// the reported FWHM must come from the pulse on its own grid. Before the fix it was 3.8 % short (38.9 vs 40.4 fs).
        /// The compression factor is also Escoto's fit C = 0.59 B + 1, which holds to 5 % up to B = 40 for GDD-only
        /// compression (arXiv:2201.05836v1, Sec. 2.1, Eq. 2;).</summary>
        [Test(Reference = "Escoto et al., JOSA B 39, 1694 (2022), Eq. 2: C = 0.59 B + 1 within 5 % to B = 40", Tolerance = "0.5 %, 5 %")]
        public void Compressor_AfterStrongSpm_ReportsTheFwhmOnTheFullGrid()
        {
            double tau = 1e-12, lam = 1030e-9, n2 = 2.5e-20, len = 1e-3, area = 1e-8, bInt = 40;
            double p0 = bInt * area / (2 * Math.PI / lam * n2 * len), e = p0 * tau / (2 * Math.Sqrt(Math.Log(2) / Math.PI));
            var s = Sys(O("id", "plate", "type", "bulk", "material", "flat", "lengthM", len, "beam", O("kind", "constant", "areaM2", area)));
            s.Materials.Set("flat", FlatMaterial(n2));
            var r = Go(s, Spec(Gauss(lam, tau, e), O("grid", O("n", 8192, "windowS", 12e-12, "auto", false), "physics", O("raman", false, "selfSteepening", false))));
            Assert.Close(bInt, r.Records[0].BIntegralRad, 1e-3, 0, "B-integral of the plate");
            var cp = Measure("compressor", r, O("optimizeTod", false));
            double gdd = -cp.Values.GetDouble("compressorGddS2", 0), fwhm = cp.Values.GetDouble("compressedFwhmS", 0);
            // the reference: the run's output with that GDD, on the run's own grid (dt = 1.46 fs, 27 samples per FWHM)
            var g = r.Output.Grid;
            var ax = r.Output.Ax.Select((c, i) => c * System.Numerics.Complex.FromPolarCoordinates(1, -gdd * g.OmegaOffset[i] * g.OmegaOffset[i] / 2)).ToArray();
            var ay = r.Output.Ay.Select((c, i) => c * System.Numerics.Complex.FromPolarCoordinates(1, -gdd * g.OmegaOffset[i] * g.OmegaOffset[i] / 2)).ToArray();
            double reference = PulseMetrics.Fwhm(g.Time, PulseMetrics.TemporalPower(new UltrafastEngine.Pulses.PulseField(g, ax, ay)));
            Assert.Close(reference, fwhm, 0.005, 0, "compressed FWHM vs the same pulse on the run's grid");
            Assert.Close(0.59 * bInt + 1, tau / fwhm, 0.05, 0, "Escoto Eq. 2, GDD only");
        }

        [Test(Reference = "GDD of 1.5 mm fused silica at 800 nm", Tolerance = "2 %, 5 %")]
        public void DScan_FindsGlassThatCompensatesTheChirp()
        {
            // pre-chirp equal to -(GDD of 1.5 mm fused silica at 800 nm): the optimum insertion is +1.5 mm
            var fs = Materials.MaterialLibrary.BuiltIn("FusedSilica");
            var d = new BulkTerm(fs, 1.5e-3).DispersionAt(W(800e-9));
            var r = Free(O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 20e-15, "energyJ", 1e-9, "chirp", O("gddS2", -d.GddS2, "todS3", -d.TodS3)));
            var o = Measure("dscan", r, O("insertionM", new[] { 0.0, 3e-3 }, "steps", 121));
            Assert.Close(1.5e-3, o.Values.GetDouble("optimalInsertionM", 0), 0.02, 0, "optimal insertion");
            var frog = Measure("frog", Free(Gauss(800e-9, 30e-15, 1e-9)), O("points", 128));
            Assert.Close(30e-15 * Math.Sqrt(2), frog.Values.GetDouble("delayMarginalFwhmS", 0), 0.05, 0, "SHG-FROG delay marginal = intensity AC");
        }
    }
}
